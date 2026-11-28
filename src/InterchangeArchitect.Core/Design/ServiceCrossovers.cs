// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>
    /// The diverging diamond (DDI): the crossroad splits into two one-way carriageways that cross over each other at grade on
    /// each side of the highway, so between the crossovers (over the bridge) traffic keeps to the far side. Every left turn
    /// onto or off the highway is then made without crossing oncoming traffic. Each off-ramp forks to its two turns, the right
    /// one meeting the carriageway beyond the crossover and the left one the carriageway between the crossover and the bridge;
    /// each on-ramp is fed the same way by a join. Carriageways are one-way highways of the crossroad's lanes per direction.
    /// </summary>
    internal static class ServiceCrossovers
    {
        /// <summary>The S-curve that takes a carriageway across the other: its radius and its swing (the two cross at twice it).</summary>
        private const float SwingRadius = 40f, SwingDegrees = 25f;

        /// <summary>How the two carriageways part at the split (each way from the crossroad's line).</summary>
        private const float PartDegrees = 15f;

        /// <summary>A diverging diamond, as measured: two junctions where one-way crossroad carriageways cross over.</summary>
        public static bool Diverging(Layout layout)
        {
            int crossovers = 0;
            foreach (var node in layout.Nodes)
            {
                if (node.Kind != NodeKind.Junction) continue;
                int through = 0;
                foreach (var strand in layout.Strands)
                    if (strand.Role == Role.Crossroad && !strand.TwoWay && strand.StartNode != node.Id && strand.EndNode != node.Id && strand.Touches(node.Id)) through++;
                if (through >= 2) crossovers++;
            }
            return crossovers >= 2;
        }

        private struct Pose
        {
            public float2 Point;
            public float Angle;
            public Pose(float2 point, float angle) { Point = point; Angle = angle; }
        }

        public static bool Build(Layout layout, Design design)
        {
            var frame = ServiceRings.Base(layout);
            if (frame == null) return false;
            layout.BaseNodes = layout.Nodes.Count;
            var site = layout.Site;
            var standards = layout.Standards;
            var cross = frame.Cross;
            float middle = frame.Middle;
            var r0 = frame.R0;
            var r1 = frame.R1;
            int lanes = math.clamp(r0.In.Lanes, 1, 3);
            float width = Standards.OneWayWidth(lanes), e = width * 0.5f + 2f;
            string prefab = Layout.OneWayPrefab(lanes);
            // Between a crossover and the bridge: room for a left turn's junction; beyond it, for a right turn's and the split.
            float inner = frame.Near + math.lerp(100f, 115f, standards.Size) + 8f * (lanes - 1), outer = inner + math.lerp(125f, 170f, standards.Size);
            float a = middle - outer, b = middle + outer, x0 = middle - inner, x1 = middle + inner;
            if (a < 60f || b > cross.Length - 60f) { layout.Failure = "diverging diamond: no room on the crossroad for its crossovers"; return false; }
            float2 Point(float s, float offset) => cross.PointAt(s) + Plan.Left(Plan.Direction(cross.AngleAt(s))) * offset;
            float Heading(float s) => cross.AngleAt(s);
            float least = Standards.MinimumRadius(Role.Crossroad);
            float part = math.radians(PartDegrees);

            // The S-curve across: two arcs and the straight between them, shifting 2e to the given side.
            float swing = math.radians(SwingDegrees), radius = SwingRadius;
            float straight = math.max(0f, (2f * e - 2f * radius * (1f - math.cos(swing))) / math.sin(swing));
            float half = (2f * radius * math.sin(swing) + straight * math.cos(swing)) * 0.5f;
            Path Swing(Pose from, float side) => Path.From(from.Point, from.Angle).Arc(side / radius, radius * swing).Line(straight).Arc(-side / radius, radius * swing);

            // One carriageway: split, run beside, swing across, over the bridge, swing back, run beside, rejoin.
            Path Carriage(bool forward)
            {
                float turn = forward ? 0f : math.PI, sign = forward ? 1f : -1f;
                float s0 = forward ? a : b, s1 = forward ? b : a, c0 = forward ? x0 : x1, c1 = forward ? x1 : x0;
                // Its own right first (offset −e for the forward one, +e for the backward one), the far side between the crossovers.
                float near = -sign * e;
                var poses = new List<(Pose Pose, bool SwingNext)>
                {
                    (new Pose(cross.PointAt(s0), Heading(s0) + turn - part), false),
                    (new Pose(Point(s0 + sign * 50f, near), Heading(s0 + sign * 50f) + turn), false),
                    (new Pose(Point(c0 - sign * half, near), Heading(c0 - sign * half) + turn), true),
                    (new Pose(Point(c1 - sign * half, -near), Heading(c1 - sign * half) + turn), true),
                    (new Pose(Point(s1 - sign * 50f, near), Heading(s1 - sign * 50f) + turn), false),
                    (new Pose(cross.PointAt(s1), Heading(s1) + turn + part), false),
                };
                var path = Path.From(poses[0].Pose.Point, poses[0].Pose.Angle);
                var at = poses[0].Pose;
                for (int i = 1; i < poses.Count; i++)
                {
                    var link = ServiceRings.Link(at.Point, at.Angle, poses[i].Pose.Point, poses[i].Pose.Angle, standards.CrossroadRadius, least);
                    if (link == null) return null;
                    path.Then(link);
                    at = new Pose(path.EndPoint, path.EndAngle);
                    if (!poses[i].SwingNext) continue;
                    // Across to the other side: to the left of its heading when it is on its right, and back.
                    float side = i == 2 ? 1f : -1f;
                    path.Then(Swing(at, side));
                    at = new Pose(path.EndPoint, path.EndAngle);
                }
                return path;
            }
            var forwardPath = Carriage(true);
            var backwardPath = Carriage(false);
            if (forwardPath == null || backwardPath == null) { layout.Failure = "diverging diamond: its carriageways don't fit"; return false; }

            var splitA = layout.AddNode(NodeKind.Junction, cross.PointAt(a));
            var splitB = layout.AddNode(NodeKind.Junction, cross.PointAt(b));
            splitA.FixedHeight = site.Ground(splitA.Position);
            splitB.FixedHeight = site.Ground(splitB.Position);
            var first = ServiceRings.Link(r0.In.Point, r0.In.Angle, splitA.Position, Heading(a), standards.CrossroadRadius, least);
            var last = ServiceRings.Link(splitB.Position, Heading(b), r1.Out.Point, r1.Out.Angle, standards.CrossroadRadius, least);
            if (first == null || last == null) { layout.Failure = "diverging diamond: the crossroad can't reach its split"; return false; }
            ServiceRings.Crossroad(layout, first, layout.EndNode(r0.In), splitA.Id, r0, r1, r0.Prefab, r0.Prefab);
            ServiceRings.Crossroad(layout, last, splitB.Id, layout.EndNode(r1.Out), r0, r1, r1.Prefab, r1.Prefab);
            Strand Way(Path path, int from, int to)
            {
                var strand = ServiceRings.Crossroad(layout, path, from, to, r0, r1, prefab, prefab);
                strand.TwoWay = false;
                strand.Lanes = lanes;
                strand.Width = width;
                return strand;
            }
            var forwardWay = Way(forwardPath, splitA.Id, splitB.Id);
            var backwardWay = Way(backwardPath, splitB.Id, splitA.Id);

            // The two crossovers: where the carriageways cross, away from their split ends.
            int crossovers = 0;
            for (int i = 0; i + 1 < forwardWay.Points.Length; i++)
                for (int j = 0; j + 1 < backwardWay.Points.Length; j++)
                {
                    if (!Plan.Intersect(forwardWay.Points[i], forwardWay.Points[i + 1], backwardWay.Points[j], backwardWay.Points[j + 1], out float alongF, out float alongB)) continue;
                    float sF = math.lerp(forwardWay.Stations[i], forwardWay.Stations[i + 1], alongF), sB = math.lerp(backwardWay.Stations[j], backwardWay.Stations[j + 1], alongB);
                    if (sF < 40f || sF > forwardWay.Path.Length - 40f) continue;
                    layout.Junction(forwardWay, sF, backwardWay, sB);
                    crossovers++;
                }
            if (crossovers != 2) { layout.Failure = "diverging diamond: its carriageways don't cross over twice"; return false; }

            // Where a crossroad station falls on each carriageway (they run along it), and which one is on a side.
            float OnForward(float s) => Nearest(forwardWay, cross.PointAt(s));
            float OnBackward(float s) => Nearest(backwardWay, cross.PointAt(s));
            bool Outer(float s) => s < x0 || s > x1;
            float2 n = Plan.Left(Plan.Direction(Heading(middle)));
            var specs = new List<(RampSpec Right, float From, float To, int Side, bool Exit, int Direction)>();
            for (int d = 0; d < 2; d++)
            {
                var main = frame.Mains[d];
                float station = frame.DirectionAt[d];
                float2 heading = Plan.Direction(main.Path.AngleAt(station));
                float2 right = -Plan.Left(heading);
                // The crossroad's half on this direction's right, and the sides its exit comes from and its entry goes to.
                bool upper = math.dot(cross.PointAt(middle + 30f) - frame.Centre, right) > 0f;
                int up = math.dot(-heading, n) > 0f ? 1 : -1, down = -up;
                float outerFrom = upper ? x1 + 40f : a + 70f, outerTo = upper ? b - 70f : x0 - 40f;
                float innerFrom = upper ? middle + frame.Near + 20f : x0 + 40f, innerTo = upper ? x1 - 40f : middle - frame.Near - 20f;
                if (outerTo - outerFrom < 10f || innerTo - innerFrom < 10f) { layout.Failure = "diverging diamond: no room for its ramp junctions"; return false; }
                Anchor Terminal(float from, float to, int side, bool leaving)
                {
                    float s = (from + to) * 0.5f;
                    // Forward runs at −e outside the crossovers and +e between them; backward the other way round.
                    bool onForward = (Outer(s) ? -1 : 1) * side > 0;
                    var way = onForward ? forwardWay : backwardWay;
                    float p = onForward ? OnForward(from) : OnBackward(from), q = onForward ? OnForward(to) : OnBackward(to);
                    float2 direction = Plan.Direction(way.Path.AngleAt((p + q) * 0.5f));
                    float2 away = upper ? Plan.Direction(Heading(middle)) : -Plan.Direction(Heading(middle));
                    int wayside = math.dot(Plan.Left(direction), n) > 0f ? side : -side;
                    return Anchor.Terminal(way.Id, math.min(p, q), math.max(p, q), wayside, -1, math.dot(direction, away) > 0f ? 1 : -1);
                }
                var off = ServiceRings.Ramp(layout, "the exit");
                off.Start = Anchor.Exit(main.Id, 0f, station - frame.Near - 12f);
                off.End = Terminal(outerFrom, outerTo, up, false);
                var offStrand = layout.Place(off);
                if (offStrand == null) return false;
                // Its left turn forks off it towards the carriageway between the crossover and the bridge.
                var left = ServiceRings.Ramp(layout, "the left turn off the exit");
                left.End = Terminal(innerFrom, innerTo, up, false);
                float2 target = cross.PointAt((innerFrom + innerTo) * 0.5f) + n * up * e;
                left.Start = Branch(layout, offStrand, true, target);
                if (layout.Place(left) == null) return false;

                var on = ServiceRings.Ramp(layout, "the entry");
                on.Start = Terminal(outerFrom, outerTo, down, true);
                on.End = Anchor.Entry(main.Id, station + frame.Near + 12f, main.Path.Length);
                var onStrand = layout.Place(on);
                if (onStrand == null) return false;
                var feed = ServiceRings.Ramp(layout, "the left turn onto the entry");
                feed.Start = Terminal(innerFrom, innerTo, down, true);
                target = cross.PointAt((innerFrom + innerTo) * 0.5f) + n * down * e;
                feed.End = Branch(layout, onStrand, false, target);
                if (layout.Place(feed) == null) return false;
            }
            return true;
        }

        /// <summary>A fork off a placed ramp (or a join onto it) on the side facing a target, clear of its own leads.</summary>
        private static Anchor Branch(Layout layout, Strand host, bool fork, float2 target)
        {
            float length = host.Path.Length;
            float from = host.LeadStart + 30f, to = length - host.LeadEnd - 30f;
            float2 point = host.Path.PointAt((from + to) * 0.5f);
            float2 heading = Plan.Direction(host.Path.AngleAt((from + to) * 0.5f));
            var anchor = fork ? Anchor.Exit(host.Id, from, to) : Anchor.Entry(host.Id, from, to);
            anchor.Splits = true;
            anchor.LeadSide = Plan.Cross(heading, target - point) > 0f ? 1f : -1f;
            return anchor;
        }

        private static float Nearest(Strand strand, float2 point)
        {
            float best = float.MaxValue, station = 0f;
            for (int k = 0; k < strand.Points.Length; k++)
            {
                float distance = math.distancesq(strand.Points[k], point);
                if (distance < best) { best = distance; station = strand.Stations[k]; }
            }
            return station;
        }
    }
}
