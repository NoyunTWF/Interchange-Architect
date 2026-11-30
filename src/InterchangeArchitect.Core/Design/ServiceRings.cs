// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>How a service interchange's ramps meet the crossroad (FR-6 terminals).</summary>
    internal enum ServiceTerminal
    {
        /// <summary>At-grade junctions on the crossroad (diamond, parclo, single point): the grammar's own.</summary>
        Junctions,
        /// <summary>Two roundabouts on the crossroad, one each side of the highway, joined by its bridge (CD 122 A3).</summary>
        Dumbbell,
        /// <summary>Two teardrop roundabouts, their points towards the bridge (US "raindrop").</summary>
        Dogbone,
        /// <summary>One roundabout spanning the highway on two bridges, every ramp and the crossroad's legs on it (CD 122 A4).</summary>
        TwoBridge,
        /// <summary>The two-bridge roundabout with the crossroad carried straight over it on a third level, joined to it by link roads.</summary>
        ThreeLevel,
        /// <summary>The diverging diamond: the crossroad's two directions cross over each side of the highway, so every left turn is free (ServiceCrossovers).</summary>
        Diverging,
        /// <summary>The contraflow-left: dedicated left-turn lanes peel left before the bridge and join the far-side on-ramps (ServiceContraflow).</summary>
        ContraflowLeft,
    }

    /// <summary>
    /// Roundabout interchanges between a highway and a crossroad. The roundabouts serve the crossroad's traffic and the
    /// highway's turns; the highway itself always runs straight through underneath (no highway-to-highway traffic ever
    /// circulates). Each roundabout is one closed one-way road (Role.Ring), anticlockwise in the planner's right-hand frame,
    /// that every road meeting it joins at a junction: the crossroad square on, the ramps nearly square on (a roundabout's
    /// entries are deflected only a little). A teardrop is a ring whose point is the junction with the bridge.
    /// </summary>
    internal static class ServiceRings
    {
        /// <summary>How a ramp meets a roundabout: nearly radial, a little with the traffic going round (entry deflection).</summary>
        private const float RampApproach = 70f;

        public static void Enumerate(List<Design> designs)
        {
            designs.Add(new Design { Kind = SiteKind.Service4, Terminal = ServiceTerminal.Diverging });
            foreach (var terminal in new[] { ServiceTerminal.Dumbbell, ServiceTerminal.Dogbone, ServiceTerminal.TwoBridge, ServiceTerminal.ThreeLevel })
                foreach (bool spread in new[] { false, true })
                {
                    // One size of two-bridge and three-level roundabout: the ring's radius follows the highway's width.
                    if (spread && (terminal == ServiceTerminal.TwoBridge || terminal == ServiceTerminal.ThreeLevel)) continue;
                    designs.Add(new Design { Kind = SiteKind.Service4, Terminal = terminal, Spread = spread });
                }
        }

        /// <summary>The roundabouts' own share of turns across traffic: none (everyone yields on entry), one per ring for the weave.</summary>
        public static float Conflicts(Design design) => design.Terminal == ServiceTerminal.TwoBridge || design.Terminal == ServiceTerminal.ThreeLevel ? 1f : 2f;
        // ponytail: the DDI's two crossovers count as the dumbbell's two rings; split when the in-game signals are measured.

        // ── names, from what was built ──

        /// <summary>The roundabout family a layout measures as, or null when it has no ring.</summary>
        public static string Name(Layout layout)
        {
            if (ServiceCrossovers.Diverging(layout)) return "Diverging diamond";
            var rings = new List<Strand>();
            foreach (var strand in layout.Strands) if (strand.Role == Role.Ring) rings.Add(strand);
            if (rings.Count == 0) return null;
            bool overRing = false, onRing = false;
            foreach (var strand in layout.Strands)
            {
                if (strand.Role != Role.Crossroad) continue;
                foreach (var ring in rings)
                {
                    if (Grammar.Crossing(strand, ring, out _, out _) && !ring.Touches(strand.StartNode) && !ring.Touches(strand.EndNode)) overRing = true;
                    if (ring.Touches(strand.StartNode) || ring.Touches(strand.EndNode)) onRing = true;
                }
            }
            if (rings.Count == 2)
            {
                // A teardrop closes in a point (its ends meet at an angle); a circle closes smoothly.
                bool teardrops = true;
                foreach (var ring in rings) teardrops &= math.abs(Plan.Wrap(ring.Path.EndAngle - ring.Path.StartAngle)) > 0.3f;
                return teardrops ? "Dogbone" : "Dumbbell";
            }
            if (rings.Count == 1) return overRing ? "Three-level roundabout" : onRing ? "Two-bridge roundabout" : null;
            return null;
        }

        // ── building ──

        internal sealed class Frame
        {
            public Strand[] Mains = new Strand[2];
            public Path Cross;
            public float Middle;
            public float2 Centre;
            public float Near, HighwayWidth;
            public Leg R0, R1;
            public float[] DirectionAt = new float[2];
            public float[] CrossAt = new float[2];
        }

        /// <summary>The through highway's two carriageways and the crossroad's line, as the grammar's service designs have them.</summary>
        internal static Frame Base(Layout layout)
        {
            var site = layout.Site;
            var standards = layout.Standards;
            Leg h0 = null, h1 = null, r0 = null, r1 = null;
            foreach (var leg in site.Legs)
            {
                if (leg.Highway) { if (h0 == null) h0 = leg; else h1 = leg; }
                else { if (r0 == null) r0 = leg; else r1 = leg; }
            }
            var frame = new Frame { R0 = r0, R1 = r1 };
            frame.Mains[0] = Grammar.ServiceMainline(layout, h0.In, h1.Out);
            frame.Mains[1] = Grammar.ServiceMainline(layout, h1.In, h0.Out);
            if (frame.Mains[0] == null || frame.Mains[1] == null) { layout.Failure = "main line: the highways don't line up"; return null; }
            frame.Cross = layout.Through(r0.In, r1.Out, Role.Crossroad, standards.CrossroadRadius, Standards.MinimumRadius(Role.Crossroad));
            if (frame.Cross == null) { layout.Failure = "main line: the roads don't line up for a crossroad"; return null; }
            // Where the crossroad's line crosses each carriageway (a stand-in strand, not kept).
            var probe = new Layout(site);
            var line = probe.AddStrand(Role.Crossroad, frame.Cross, 0, 0, 1, 8f, "", 0);
            for (int d = 0; d < 2; d++)
            {
                var main = probe.AddStrand(Role.Mainline, frame.Mains[d].Path, 0, 0, 1, 8f, "", 0);
                if (!Grammar.Crossing(line, main, out frame.CrossAt[d], out frame.DirectionAt[d])) { layout.Failure = "main line: the crossroad doesn't cross the highway inside the area"; return null; }
            }
            frame.Middle = (frame.CrossAt[0] + frame.CrossAt[1]) * 0.5f;
            frame.Centre = frame.Cross.PointAt(frame.Middle);
            frame.HighwayWidth = math.max(frame.Mains[0].Width, frame.Mains[1].Width);
            frame.Near = Standards.CarriagewayGap(frame.HighwayWidth) * 0.5f + frame.HighwayWidth * 0.5f;
            return frame;
        }

        /// <summary>The ring road's prefab: the crossroad's own one-way road (Small or Medium; a Large one-way is too wide for a ring).</summary>
        private static string RingPrefab(string crossroad, out float width)
        {
            bool small = (crossroad ?? "").IndexOf("Small", System.StringComparison.OrdinalIgnoreCase) >= 0
                || (crossroad ?? "").IndexOf("Alley", System.StringComparison.OrdinalIgnoreCase) >= 0;
            width = small ? 16f : 24f;
            return small ? "Small Road Oneway" : "Medium Road Oneway";
        }

        /// <summary>The shortest gentle road between two poses: a circle–straight–circle at the largest radius that fits.</summary>
        internal static Path Link(float2 from, float fromAngle, float2 to, float toAngle, float radius, float least)
        {
            for (float r = radius; r >= least * 0.999f; r *= 0.8f)
            {
                Path best = null;
                float expected = Plan.Wrap(toAngle - fromAngle);
                foreach (var (s0, s1) in Layout.AllKinds)
                {
                    var csc = Path.Csc(from, fromAngle, to, toAngle, s0 * r, s1 * r);
                    if (csc == null || math.abs(csc.Turn - expected) > 0.05f) continue;
                    if (best == null || csc.Length < best.Length) best = csc;
                }
                if (best != null) return best;
            }
            return null;
        }

        internal static float Station(float angle, float start, float radius)
        {
            float turn = angle - start;
            turn -= 2f * math.PI * math.floor(turn / (2f * math.PI));
            return turn * radius;
        }

        /// <summary>A closed ring of this radius round a centre, starting (and closing) at the given angle, anticlockwise.</summary>
        internal static Strand Ring(Layout layout, float2 centre, float radius, float start, Strand crossroad, out LayoutNode closure)
        {
            float2 point = centre + Plan.Direction(start) * radius;
            var path = Path.From(point, start + math.PI * 0.5f).Arc(1f / radius, 2f * math.PI * radius);
            closure = layout.AddNode(NodeKind.Junction, point);
            var ring = layout.AddStrand(Role.Ring, path, closure.Id, closure.Id, 2, 0f, "", layout.Strands.Count + 3000);
            Dress(layout, ring, crossroad, radius);
            closure.Host = ring.Id;
            closure.HostStation = 0f;
            return ring;
        }

        internal static void Dress(Layout layout, Strand ring, Strand crossroad, float radius)
        {
            ring.Prefab = ring.EndPrefab = RingPrefab(crossroad.Prefab, out float width);
            ring.Width = width;
            ring.Class = crossroad.Class;
            ring.Grade = layout.Standards.Grade(Role.Crossroad);
            ring.DesignRadius = radius;
        }

        /// <summary>A two-way crossroad strand between two nodes along a path (its prefab and class the crossroad's).</summary>
        internal static Strand Crossroad(Layout layout, Path path, int from, int to, Leg r0, Leg r1, string prefab, string endPrefab)
        {
            var site = layout.Site;
            var end0 = site.Request.Ends[r0.In.End];
            var strand = layout.AddStrand(Role.Crossroad, path, from, to, r0.In.Lanes + r0.Out.Lanes,
                end0.Width > 0f ? end0.Width : 8f + 4f * (r0.In.Lanes + r0.Out.Lanes - 2), prefab, 1);
            strand.EndPrefab = endPrefab;
            strand.TwoWay = true;
            strand.Class = Modes.Of(end0);
            strand.Grade = layout.Standards.Grade(Role.Crossroad);
            return strand;
        }

        internal static RampSpec Ramp(Layout layout, string name) =>
            new RampSpec { Name = name, Role = Role.Diagonal, Form = RampForm.Diagonal, Radius = layout.Standards.Radius(Role.Diagonal) };

        /// <summary>Builds a roundabout design; false (with the layout's failure set) when it doesn't fit.</summary>
        public static bool Build(Layout layout, Design design)
        {
            if (design.Terminal == ServiceTerminal.Diverging) return ServiceCrossovers.Build(layout, design);
            if (design.Terminal == ServiceTerminal.ContraflowLeft) return ServiceContraflow.Build(layout, design);
            var frame = Base(layout);
            if (frame == null) return false;
            layout.BaseNodes = layout.Nodes.Count;
            switch (design.Terminal)
            {
                case ServiceTerminal.Dumbbell:
                case ServiceTerminal.Dogbone:
                    return Pair(layout, design, frame);
                default:
                    return Spanning(layout, design, frame);
            }
        }

        /// <summary>The dumbbell and the dogbone: a ring each side of the highway, the crossroad's bridge between them.</summary>
        private static bool Pair(Layout layout, Design design, Frame frame)
        {
            var standards = layout.Standards;
            var site = layout.Site;
            bool teardrop = design.Terminal == ServiceTerminal.Dogbone;
            float radius = math.lerp(30f, 42f, standards.Size);
            // Far enough out that the bridge between them climbs over the highway at the crossroad's grade (spread: a little more).
            float climb = (Standards.CrossingGap + 1f) / standards.Grade(Role.Crossroad);
            float reach = frame.Near + climb * (design.Spread ? 0.8f : 0.5f) + (teardrop ? radius * 1.9f : radius) + 10f;
            float s0 = frame.Middle - reach, s1 = frame.Middle + reach;
            if (s0 < 60f || s1 > frame.Cross.Length - 60f) { layout.Failure = "roundabouts: no room on the crossroad either side of the highway"; return false; }
            var r0 = frame.R0;
            var r1 = frame.R1;
            string prefab0 = r0.Prefab, prefab1 = r1.Prefab;
            // A stand-in crossroad strand for the rings' dress (prefab, class); the real ones follow.
            var outer0Node = layout.EndNode(r0.In);
            var outer1Node = layout.EndNode(r1.Out);
            var rings = new Strand[2];
            var inner = new LayoutNode[2];
            var outer = new LayoutNode[2];
            var centres = new float2[2];
            float2 middle = frame.Centre;
            for (int k = 0; k < 2; k++)
            {
                float s = k == 0 ? s0 : s1;
                float2 centre = frame.Cross.PointAt(s);
                centres[k] = centre;
                float2 toHighway = math.normalizesafe(middle - centre);
                float inward = Plan.Angle(toHighway), outward = inward + math.PI;
                var dress = new Strand { Prefab = k == 0 ? prefab0 : prefab1, Class = Modes.Of(site.Request.Ends[(k == 0 ? r0 : r1).In.End]) };
                if (!teardrop)
                {
                    rings[k] = Ring(layout, centre, radius, outward, dress, out outer[k]);
                    float station = math.PI * radius;
                    inner[k] = layout.AddNode(NodeKind.Junction, rings[k].Path.PointAt(station), rings[k].Id, station);
                }
                else
                {
                    // The teardrop: from its point P on to the circle, round the far side, back to P.
                    float tip = radius * 0.9f, distance = radius + tip;
                    float2 point = centre + toHighway * distance;
                    float beta = math.acos(radius / distance);
                    float2 onto = centre + Plan.Direction(inward + beta) * radius, off = centre + Plan.Direction(inward - beta) * radius;
                    var path = Path.From(point, Plan.Angle(onto - point)).Line(math.distance(point, onto))
                        .Arc(1f / radius, (2f * math.PI - 2f * beta) * radius).Line(math.distance(off, point));
                    inner[k] = layout.AddNode(NodeKind.Junction, point);
                    rings[k] = layout.AddStrand(Role.Ring, path, inner[k].Id, inner[k].Id, 2, 0f, "", layout.Strands.Count + 3000);
                    Dress(layout, rings[k], dress, radius);
                    inner[k].Host = rings[k].Id;
                    float far = math.distance(point, onto) + (math.PI - beta) * radius;
                    outer[k] = layout.AddNode(NodeKind.Junction, rings[k].Path.PointAt(far), rings[k].Id, far);
                }
            }
            // The crossroad: from its end to the first ring, between the rings over the highway, from the second ring to its end.
            float least = Standards.MinimumRadius(Role.Crossroad);
            Path Join(float2 from, float fromAngle, float2 to, float toAngle) => Link(from, fromAngle, to, toAngle, standards.CrossroadRadius, least);
            float2 In(int k, LayoutNode node) => math.normalizesafe(centres[k] - node.Position);
            var first = Join(r0.In.Point, r0.In.Angle, outer[0].Position, Plan.Angle(In(0, outer[0])));
            var bridge = Join(inner[0].Position, Plan.Angle(-In(0, inner[0])), inner[1].Position, Plan.Angle(In(1, inner[1])));
            var last = Join(outer[1].Position, Plan.Angle(-In(1, outer[1])), r1.Out.Point, r1.Out.Angle);
            if (first == null || bridge == null || last == null) { layout.Failure = "roundabouts: the crossroad can't reach them"; return false; }
            Crossroad(layout, first, outer0Node, outer[0].Id, r0, r1, prefab0, prefab0);
            Crossroad(layout, bridge, inner[0].Id, inner[1].Id, r0, r1, prefab0, prefab1);
            Crossroad(layout, last, outer[1].Id, outer1Node, r0, r1, prefab1, prefab1);

            // Each highway direction's exit and entry meet the ring on its right.
            var specs = new List<RampSpec>();
            for (int d = 0; d < 2; d++)
            {
                var main = frame.Mains[d];
                float station = frame.DirectionAt[d];
                float2 heading = Plan.Direction(main.Path.AngleAt(station));
                int k = Plan.Cross(heading, centres[0] - main.Path.PointAt(station)) < 0f ? 0 : 1;
                var ring = rings[k];
                float r = radius;
                float start = Plan.Angle(ring.Path.StartPoint - centres[k]);
                // On a teardrop the stations run along its lines first; on a circle they are angle × radius from the start.
                float StationAt(float angle) => teardrop ? Teardrop(ring, centres[k], angle) : Station(angle, start, r);
                float up = Plan.Angle(-heading), down = Plan.Angle(heading);
                float spread = math.radians(40f);
                var off = Ramp(layout, "the exit");
                off.Start = Anchor.Exit(main.Id, 0f, station - frame.Near - 12f);
                (float a, float b) = Range(StationAt(up - spread), StationAt(up + spread));
                off.End = Anchor.Terminal(ring.Id, a, b, -1, -1, -1, RampApproach);
                var on = Ramp(layout, "the entry");
                (a, b) = Range(StationAt(down - spread), StationAt(down + spread));
                on.Start = Anchor.Terminal(ring.Id, a, b, -1, -1, 1, RampApproach);
                on.End = Anchor.Entry(main.Id, station + frame.Near + 12f, main.Path.Length);
                specs.Add(off);
                specs.Add(on);
            }
            foreach (var spec in specs)
                if (layout.Place(spec) == null) return false;
            return true;
        }

        private static (float, float) Range(float a, float b) => a <= b ? (a, b) : (b, a);

        /// <summary>The station on a teardrop ring nearest a direction from its circle's centre.</summary>
        private static float Teardrop(Strand ring, float2 centre, float angle)
        {
            float2 direction = Plan.Direction(angle);
            float best = 0f, most = float.MinValue;
            for (int k = 0; k < ring.Points.Length; k++)
            {
                float along = math.dot(math.normalizesafe(ring.Points[k] - centre), direction);
                if (along > most) { most = along; best = ring.Stations[k]; }
            }
            return best;
        }

        /// <summary>
        /// The two-bridge roundabout (a ring round the crossing, over the highway, every road joining it) and the three-level
        /// roundabout (the same ring with the crossroad straight over it, joined to it by two link roads).
        /// </summary>
        private static bool Spanning(Layout layout, Design design, Frame frame)
        {
            var standards = layout.Standards;
            var site = layout.Site;
            bool threeLevel = design.Terminal == ServiceTerminal.ThreeLevel;
            float radius = math.max(math.lerp(70f, 100f, standards.Size), frame.Near + frame.HighwayWidth * 0.5f + 45f);
            float2 centre = frame.Centre;
            var r0 = frame.R0;
            var r1 = frame.R1;
            var end0 = layout.EndNode(r0.In);
            var end1 = layout.EndNode(r1.Out);
            float2 towards0 = math.normalizesafe(frame.Cross.PointAt(frame.Middle - radius) - centre);
            float angle0 = Plan.Angle(towards0);
            var dress = new Strand { Prefab = r0.Prefab, Class = Modes.Of(site.Request.Ends[r0.In.End]) };
            float least = Standards.MinimumRadius(Role.Crossroad);
            Strand ring;
            LayoutNode closure;
            if (!threeLevel)
            {
                ring = Ring(layout, centre, radius, angle0, dress, out closure);
                float half = math.PI * radius;
                var far = layout.AddNode(NodeKind.Junction, ring.Path.PointAt(half), ring.Id, half);
                var first = Link(r0.In.Point, r0.In.Angle, closure.Position, Plan.Angle(-towards0), standards.CrossroadRadius, least);
                var last = Link(far.Position, Plan.Angle(math.normalizesafe(far.Position - centre)), r1.Out.Point, r1.Out.Angle, standards.CrossroadRadius, least);
                if (first == null || last == null) { layout.Failure = "roundabout: the crossroad can't reach it"; return false; }
                Crossroad(layout, first, end0, closure.Id, r0, r1, r0.Prefab, r0.Prefab);
                Crossroad(layout, last, far.Id, end1, r0, r1, r1.Prefab, r1.Prefab);
            }
            else
            {
                // The ring starts on the side away from both links, so neither link junction sits at its closure.
                float2 side = Plan.Left(towards0);
                ring = Ring(layout, centre, radius, Plan.Angle(side), dress, out closure);
                var crossroad = Crossroad(layout, frame.Cross, end0, end1, r0, r1, r0.Prefab, r1.Prefab);
                // Each link leaves the crossroad square on well out from the ring and meets the ring between the crossroad and a ramp.
                float climb = (2f * Standards.CrossingGap + 2f) / standards.Grade(Role.Crossroad);
                for (int k = 0; k < 2; k++)
                {
                    float along = k == 0 ? frame.Middle - radius - climb * 0.75f : frame.Middle + radius + climb * 0.75f;
                    if (along < 50f || along > frame.Cross.Length - 50f) { layout.Failure = "roundabout: no room on the crossroad for its links"; return false; }
                    float2 point = frame.Cross.PointAt(along);
                    float2 road = Plan.Direction(frame.Cross.AngleAt(along));
                    // Off to the crossroad's right going out from the middle: the side the ring's traffic comes round to.
                    float2 outwards = k == 0 ? -road : road;
                    float2 right = -Plan.Left(outwards);
                    float meet = Plan.Angle(k == 0 ? towards0 : -towards0) + (k == 0 ? -1f : -1f) * math.radians(35f);
                    float2 at = centre + Plan.Direction(meet) * radius;
                    var path = Link(point, Plan.Angle(right * 0.8f - outwards * 0.6f), at, Plan.Angle(math.normalizesafe(centre - at)), standards.CrossroadRadius, least);
                    if (path == null) { layout.Failure = "roundabout: its link roads don't fit"; return false; }
                    if (layout.Clear(path, crossroad.HalfWidth, -1, crossroad.Id, 30f, -1, ring.Id, 30f, out _) is string why) { layout.Failure = "roundabout: its link road " + why; return false; }
                    var junction = layout.AddNode(NodeKind.Junction, point, crossroad.Id, along);
                    float station = Station(meet, Plan.Angle(side), radius);
                    var onRing = layout.AddNode(NodeKind.Junction, ring.Path.PointAt(station), ring.Id, station);
                    var link = layout.AddStrand(Role.Street, path, junction.Id, onRing.Id, crossroad.Lanes, crossroad.Width, crossroad.Prefab, 1);
                    link.EndPrefab = crossroad.Prefab;
                    link.TwoWay = true;
                    link.Class = crossroad.Class;
                    link.Grade = standards.Grade(Role.Crossroad);
                }
            }
            // The ramps meet the ring in the four quarters between the highway and the crossroad.
            float ringStart = Plan.Angle(ring.Path.StartPoint - centre);
            var specs = new List<RampSpec>();
            for (int d = 0; d < 2; d++)
            {
                var main = frame.Mains[d];
                float station = frame.DirectionAt[d];
                float2 heading = Plan.Direction(main.Path.AngleAt(station));
                float2 right = -Plan.Left(heading);
                float up = Plan.Angle(-heading + right), down = Plan.Angle(heading + right);
                float spread = math.radians(14f);
                var off = Ramp(layout, "the exit");
                off.Start = Anchor.Exit(main.Id, 0f, station - radius - 20f);
                (float a, float b) = Range(Station(up - spread, ringStart, radius), Station(up + spread, ringStart, radius));
                off.End = Anchor.Terminal(ring.Id, a, b, -1, -1, -1, RampApproach);
                var on = Ramp(layout, "the entry");
                (a, b) = Range(Station(down - spread, ringStart, radius), Station(down + spread, ringStart, radius));
                on.Start = Anchor.Terminal(ring.Id, a, b, -1, -1, 1, RampApproach);
                on.End = Anchor.Entry(main.Id, station + radius + 20f, main.Path.Length);
                specs.Add(off);
                specs.Add(on);
            }
            foreach (var spec in specs)
                if (layout.Place(spec) == null) return false;
            return true;
        }
    }
}
