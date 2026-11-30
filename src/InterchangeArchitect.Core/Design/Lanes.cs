// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>
    /// How many lanes each connector carries, and the lane balance of the main lines they leave and join (AASHTO, WSDOT
    /// 1360.04(1): before an exit, lanes = lanes beyond + exit lanes − 1; after an entry, at least the lanes in − 1).
    /// A two-lane exit drops one of the main line's lanes there (an exit-only lane) and a two-lane entry adds it back, so the
    /// main line never carries more lanes than its own road and never fewer than one less.
    /// </summary>
    internal static class Lanes
    {
        /// <summary>
        /// A connector's lanes: two between highways of three lanes or more, where the traffic between them is heavy
        /// (OpenStreetMap, docs/OSM-TUNING.md: system flyovers and left turns 2 (1-2) lanes, right turns 1 (1-2)); one on a loop,
        /// whose curve caps its flow, and between narrower highways. A crossing's right turns keep one lane: each of its main
        /// lines drops a lane for its left turn's exit, and two exit-only lanes in a row would leave too few for the traffic
        /// going on.
        /// </summary>
        public static int Connector(int fromLanes, int toLanes, RampForm form, bool crossingRightTurn)
        {
            if (form == RampForm.Loop || form == RampForm.Collector || form == RampForm.Diagonal) return 1;
            if (math.min(fromLanes, toLanes) < 3) return 1;
            return crossingRightTurn ? 1 : 2;
        }

        /// <summary>
        /// A stem's road before its fork (or after its join), given the lanes of the two branches: no lane may vanish at the
        /// split (at most the branches' lanes) and the split is balanced (at least one fewer), the leg's own lanes where they fit.
        /// </summary>
        public static int Stem(int legLanes, int branchLanes) => math.clamp(legLanes, math.max(1, branchLanes - 1), branchLanes);

        /// <summary>
        /// Sets the main lines' lanes round their two-lane exits and entries. Returns −1 when every main line keeps its
        /// balance, else the movement of a two-lane ramp that can't (an entry before an exit, a weave, has no lane to add back
        /// into): the design is built again with that ramp one lane wide.
        /// </summary>
        public static int Balance(Layout layout)
        {
            var plans = new List<(Strand Strand, List<(float Station, int Delta)> Steps)>();
            foreach (var strand in layout.Strands)
            {
                if (strand.Role != Role.Mainline && strand.Role != Role.Collector) continue;
                if (strand.Role == Role.Collector && strand.Lanes >= 2) { plans.Add((strand, Fan(layout, strand))); continue; }
                List<(float, int)> steps = null;
                int delta = 0;
                Strand open = null;
                foreach (var (station, node, kind) in strand.Attachments)
                {
                    if (kind != NodeKind.Diverge && kind != NodeKind.Merge) continue;
                    var ramp = RampAt(layout, strand, node, kind == NodeKind.Diverge);
                    if (ramp == null || ramp.Lanes < 2) continue;
                    if (kind == NodeKind.Diverge)
                    {
                        // An exit-only lane needs the road's own lanes there and leaves at least two going on.
                        if (delta != 0 || strand.LanesAt(station) < 3) return Culprit(ramp);
                        delta = -1;
                        open = ramp;
                    }
                    else
                    {
                        if (delta != -1) return Culprit(ramp);
                        delta = 0;
                        open = null;
                    }
                    (steps ??= new List<(float, int)>()).Add((station, delta));
                }
                if (delta != 0) return Culprit(open);
                if (steps != null) plans.Add((strand, steps));
            }
            foreach (var (strand, steps) in plans) Apply(strand, steps);
            return -1;
        }

        /// <summary>
        /// A collector road's fan: its ramps peel off one after another, each exit taking one of its lanes while more than one is
        /// left (an exit-only lane), each entry adding one back up to its own lanes, so it rejoins the main line as wide as it left.
        /// </summary>
        internal static List<(float Station, int Delta)> Fan(Layout layout, Strand strand)
        {
            var steps = new List<(float, int)>();
            int lanes = strand.Lanes;
            foreach (var (station, node, kind) in strand.Attachments)
            {
                if (kind == NodeKind.Diverge && lanes > 1 && RampAt(layout, strand, node, true) != null) lanes--;
                else if (kind == NodeKind.Merge && lanes < strand.Lanes && RampAt(layout, strand, node, false) != null) lanes++;
                else continue;
                steps.Add((station, lanes - strand.Lanes));
            }
            return steps;
        }

        private static int Culprit(Strand ramp) => ramp != null && ramp.Movement >= 0 ? ramp.Movement : -2;

        /// <summary>The ramp leaving (or joining) a road at one of its nodes.</summary>
        private static Strand RampAt(Layout layout, Strand host, int node, bool leaving)
        {
            foreach (var other in layout.Strands)
                if (other.Id != host.Id && (leaving ? other.StartNode : other.EndNode) == node) return other;
            return null;
        }

        /// <summary>Rewrites a road's lane changes with the ramps' steps folded in (its own changes, for unequal ends, kept).</summary>
        private static void Apply(Strand strand, List<(float Station, int Delta)> steps)
        {
            var own = new List<(float Station, int Lanes)>(strand.LaneChanges);
            int OwnAt(float station)
            {
                int lanes = strand.Lanes;
                foreach (var change in own) if (station >= change.Station) lanes = change.Lanes;
                return lanes;
            }
            var stations = new List<float>();
            foreach (var change in own) stations.Add(change.Station);
            foreach (var step in steps) stations.Add(step.Station);
            stations.Sort();
            strand.LaneChanges.Clear();
            foreach (float station in stations)
            {
                int delta = 0;
                foreach (var step in steps) if (station >= step.Station) delta = step.Delta;
                strand.LaneChanges.Add((station, OwnAt(station) + delta));
            }
            strand.RampLaneChanges = steps.Count;
        }
    }
}
