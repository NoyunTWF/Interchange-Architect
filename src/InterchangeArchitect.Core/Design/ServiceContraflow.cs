// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>
    /// The contraflow-left service interchange (TxDOT RDM ch. 14.11, FL SR 869 / Lyons Road): the highway runs straight
    /// underneath and the crossroad runs straight over it as a two-way street (through traffic never crosses over). Four
    /// diagonal ramps meet the crossroad at two terminals outside the bridge, and two dedicated one-lane contraflow
    /// left-turn roadways leave the crossroad on the left side before the bridge, cross over the highway beside the
    /// crossroad, and join the far-side on-ramps so left turns onto the highway never cross oncoming crossroad traffic.
    /// </summary>
    internal static class ServiceContraflow
    {
        /// <summary>Angle at which each contraflow left-turn roadway peels off the crossroad (above the 25° junction floor).</summary>
        private const float PeelDegrees = 35f;

        public static void Enumerate(List<Design> designs) =>
            designs.Add(new Design { Kind = SiteKind.Service4, Terminal = ServiceTerminal.ContraflowLeft });

        /// <summary>
        /// Contraflow-left, as measured: a two-way crossroad with two one-way left-turn lanes that leave the crossroad
        /// at a terminal, cross the highway, and join a diagonal ramp on the far side.
        /// </summary>
        public static string Name(Layout layout)
        {
            var mains = new List<Strand>();
            foreach (var strand in layout.Strands) if (strand.Role == Role.Mainline) mains.Add(strand);
            if (mains.Count != 2) return null;
            int contraflow = 0;
            foreach (var strand in layout.Strands)
            {
                if (strand.Role != Role.Diagonal) continue;
                var start = layout.Nodes[strand.StartNode];
                var end = layout.Nodes[strand.EndNode];
                if (start.Kind != NodeKind.Terminal || start.Host < 0 || layout.Strands[start.Host].Role != Role.Crossroad || !layout.Strands[start.Host].TwoWay) continue;
                if (end.Kind != NodeKind.Join || end.Host < 0 || layout.Strands[end.Host].Role != Role.Diagonal) continue;
                bool crosses = false;
                foreach (var main in mains) if (Grammar.Crossing(strand, main, out _, out _)) crosses = true;
                if (crosses) contraflow++;
            }
            return contraflow == 2 ? "Contraflow-left" : null;
        }

        public static bool Build(Layout layout, Design design)
        {
            var frame = ServiceRings.Base(layout);
            if (frame == null) return false;
            layout.BaseNodes = layout.Nodes.Count;
            var standards = layout.Standards;
            var cross = frame.Cross;
            var r0 = frame.R0;
            var r1 = frame.R1;
            var crossroad = ServiceRings.Crossroad(layout, cross, layout.EndNode(r0.In), layout.EndNode(r1.Out), r0, r1, r0.Prefab, r1.Prefab);
            float middle = frame.Middle;
            float near = frame.Near + 12f;

            // Each contraflow split sits off the crossroad bridge so it starts on the ground; the outer diamond terminal sits
            // one terminal gap further out so the contraflow bay never shares a five-way junction or crosses the off-ramp.
            float bridgeEnd = (Standards.CrossingGap + 0.4f) / math.max(0.02f, crossroad.Grade);
            float splitOffset = near + math.max(math.lerp(52f, 80f, standards.Size), bridgeEnd);
            float terminalOffset = splitOffset + layout.TerminalGap + 12f;
            if (middle - terminalOffset < Layout.TerminalEndGap + 10f || middle + terminalOffset > cross.Length - Layout.TerminalEndGap - 10f)
            {
                layout.Failure = "contraflow-left: no room on the crossroad for its terminals and left-turn splits";
                return false;
            }

            // Place the four diagonal ramps first at the two outer terminals (index 0 for s < middle, 1 for s > middle).
            var terminalStations = new[] { middle - terminalOffset, middle + terminalOffset };
            var terminals = new[]
            {
                layout.AddNode(NodeKind.Terminal, cross.PointAt(terminalStations[0]), crossroad.Id, terminalStations[0]),
                layout.AddNode(NodeKind.Terminal, cross.PointAt(terminalStations[1]), crossroad.Id, terminalStations[1]),
            };
            var onRamps = new Strand[2];
            for (int d = 0; d < 2; d++)
            {
                var main = frame.Mains[d];
                float station = frame.DirectionAt[d];
                float2 heading = Plan.Direction(main.Path.AngleAt(station));
                // Which half of the crossroad lies on this highway direction's right (slow side): 0 for s < middle, 1 for s > middle.
                bool upper = Plan.Cross(heading, cross.PointAt(middle + 30f) - frame.Centre) < 0f;
                int half = upper ? 1 : 0;
                var terminal = terminals[half];
                float2 crossHeading = Plan.Direction(cross.AngleAt(terminalStations[half]));
                float2 left = Plan.Left(crossHeading);
                // Side of the crossroad facing upstream of the highway (off-ramp arrives from here; on-ramp leaves opposite).
                int upstream = math.dot(-heading, left) > 0f ? 1 : -1;
                float2 rampDirection = -left * upstream;

                var off = ServiceRings.Ramp(layout, "the exit");
                off.Start = Anchor.Exit(main.Id, 0f, station - near);
                off.End = Anchor.At(terminal.Id, Plan.Angle(rampDirection));
                if (layout.Place(off) == null) return false;

                var on = ServiceRings.Ramp(layout, "the entry");
                on.Start = Anchor.At(terminal.Id, Plan.Angle(rampDirection));
                on.End = Anchor.Entry(main.Id, station + near, main.Path.Length);
                onRamps[half] = layout.Place(on);
                if (onRamps[half] == null) return false;
            }

            // Two contraflow left-turn roadways: travelling from half k across the bridge to join the on-ramp on half (1 - k).
            float peel = math.radians(PeelDegrees);
            for (int k = 0; k < 2; k++)
            {
                // k = 0 travels with cross (+1) from middle - splitOffset towards middle + terminalOffset; k = 1 reverses.
                float sign = k == 0 ? 1f : -1f;
                float splitStation = middle - sign * splitOffset;
                var split = layout.AddNode(NodeKind.Terminal, cross.PointAt(splitStation), crossroad.Id, splitStation);
                float travelAngle = cross.AngleAt(splitStation) + (k == 0 ? 0f : math.PI);
                var target = onRamps[1 - k];
                if (target == null) return false;

                var contraflow = ServiceRings.Ramp(layout, "the contraflow left turn");
                contraflow.Start = Anchor.At(split.Id, travelAngle + peel);
                // Joins the far-side on-ramp on its side facing the highway (clean merge before the highway entry lead).
                float from = target.LeadStart + 25f, to = target.Path.Length - target.LeadEnd - 25f;
                if (to - from < 10f) { layout.Failure = "contraflow-left: no room on the on-ramp for the left-turn join"; return false; }
                float2 middlePoint = target.Path.PointAt((from + to) * 0.5f);
                float2 middleHeading = Plan.Direction(target.Path.AngleAt((from + to) * 0.5f));
                contraflow.End = Anchor.Entry(target.Id, from, to);
                contraflow.End.Splits = true;
                contraflow.End.LeadSide = Plan.Cross(middleHeading, frame.Centre - middlePoint) > 0f ? 1f : -1f;
                contraflow.Candidates = 8;
                if (layout.Place(contraflow) == null) return false;
            }
            return true;
        }
    }
}
