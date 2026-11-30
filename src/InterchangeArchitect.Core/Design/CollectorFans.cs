// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using System.Threading;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    internal static partial class Network
    {
        // A pair of adjacent approaches shares one direction through the stack. A local flyover between
        // the pair's collectors serves the turn that would otherwise need a U-turn in the middle.
        private static bool HasCollectorApproaches(Site site)
        {
            if (!site.DirectionalFans || site.Legs.Count != 8) return false;
            for (int i = 0; i < site.Legs.Count; i++)
            {
                var leg = site.Legs[i];
                if (leg.Class != LegClass.Highway || leg.KeptTwoWay) return false;
                var direction = math.normalizesafe(leg.Mouth - site.Centre);
                var next = math.normalizesafe(site.Legs[(i + 1) % 8].Mouth - site.Centre);
                float apart = math.abs(math.degrees(Plan.Turn(direction, next)));
                if (apart < 25f || apart > 65f || math.dot(direction, leg.Heading) > -0.85f) return false;
            }
            return true;
        }

        private static InterchangePlan TryCollectorStack(Site site, CancellationToken cancel, out int tried, out int passed)
        {
            tried = passed = 0;
            InterchangePlan best = null;
            // Either neighbour can share an approach. Try both braid orders and leave room in the median for their supports.
            foreach (float halfMedian in new[] { 40f, 36f, 44f })
                for (int firstLeg = 0; firstLeg < 2; firstLeg++)
                    foreach (float entryHeight in new[] { 16f, -16f })
                    {
                        cancel.ThrowIfCancellationRequested();
                        tried++;
                        var candidate = CollectorStack(site, firstLeg, entryHeight, halfMedian, cancel);
                        if (candidate == null) continue;
                        passed++;
                        if (Log != null) Note("collector candidate score " + candidate.Score.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                        if (best == null || CompareCollectorStacks(candidate, best) < 0) best = candidate;
                    }
            return best;
        }

        internal static int CompareCollectorStacks(InterchangePlan first, InterchangePlan second)
        {
            int priority = first.Score.CompareTo(second.Score);
            return priority != 0 ? priority : first.Metrics["levels"].CompareTo(second.Metrics["levels"]);
        }

        private static InterchangePlan CollectorStack(Site site, int firstLeg, float entryHeight, float halfMedian, CancellationToken cancel)
        {
            var stack = new Site(site.Request, true) { Kind = SiteKind.System4, Centre = site.Centre };
            var groups = new List<(Leg First, Leg Second)>();
            for (int index = 0; index < 4; index++)
            {
                var first = site.Legs[(2 * index + firstLeg) % 8];
                var second = site.Legs[(2 * index + firstLeg + 1) % 8];
                var outward = math.normalizesafe(first.Mouth + second.Mouth - 2f * site.Centre);
                if (math.lengthsq(outward) < 0.5f) return null;
                float reach = math.min(math.distance(first.Mouth, site.Centre), math.distance(second.Mouth, site.Centre));
                var mouth = site.Centre + outward * (reach * 0.5f);
                Carriageway Port(bool inbound)
                {
                    float side = inbound ? 1f : -1f;
                    var point = mouth + Plan.Left(outward) * (side * halfMedian);
                    int firstLanes = inbound ? first.In.Lanes : first.Out.Lanes;
                    int secondLanes = inbound ? second.In.Lanes : second.Out.Lanes;
                    int lanes = math.min(4, math.max(1, firstLanes - 1) + math.max(1, secondLanes - 1));
                    // Temporary ends let the grammar build the core. Each becomes a real fork or join before the complete layout is graded.
                    return new Carriageway
                    {
                        End = -2 - 2 * index - (inbound ? 0 : 1), Inbound = inbound, Lanes = lanes,
                        Width = Standards.OneWayWidth(lanes), Prefab = Layout.OneWayPrefab(lanes), Point = point, Node = point,
                        NodeHeight = site.Ground(point) + math.max(0f, side * entryHeight), Angle = Plan.Angle(inbound ? -outward : outward),
                    };
                }
                stack.Legs.Add(new Leg { Index = index, Mouth = mouth, Heading = -outward, In = Port(true), Out = Port(false),
                    Highway = true, Class = LegClass.Highway });
                groups.Add((first, second));
            }
            for (int index = 0; index < 4; index++) stack.Legs[index].Partner = stack.Legs[(index + 2) % 4];

            var design = Grammar.Enumerate(stack).Find(candidate => !candidate.Collectors && !candidate.Shared &&
                candidate.Movements.TrueForAll(movement => movement.Through || movement.Form == RampForm.Direct || movement.Form == RampForm.SemiDirect));
            if (design == null) return null;
            var layout = Grammar.Build(stack, design);
            if (layout == null || layout.Failure != null) return null;
            layout.Plain = true;
            layout.GradeCollectorApproaches = true;
            layout.PillarMargin = 2f;
            layout.ExtraDeckGap = 2f;

            int firstApproach = layout.Strands.Count;
            foreach (var port in stack.Legs)
                foreach (bool inbound in new[] { true, false })
                {
                    var carriage = inbound ? port.In : port.Out;
                    int node = layout.EndNode(carriage);
                    layout.Nodes[node].End = -1;
                    layout.Nodes[node].Kind = inbound ? NodeKind.Join : NodeKind.Fork;
                    var pair = groups[port.Index];
                    if (!AddFanApproach(layout, port, pair.First, carriage, node, inbound, entryHeight) ||
                        !AddFanApproach(layout, port, pair.Second, carriage, node, inbound, entryHeight)) return null;
                }
            var collectors = new Dictionary<int, Strand>();
            foreach (var leg in site.Legs)
                foreach (bool inbound in new[] { true, false })
                {
                    var road = inbound ? RoadIn(layout, leg) : RoadOut(layout, leg);
                    var collector = ApproachCollector(layout, road, inbound);
                    if (collector == null) return null;
                    collectors.Add(road.Id, collector);
                }
            foreach (var (first, second) in groups)
            {
                cancel.ThrowIfCancellationRequested();
                if (!JoinCollectors(layout, collectors, first, second) || !JoinCollectors(layout, collectors, second, first)) return null;
            }

            SetCollectorPartings(layout);
            var crossings = Levels.Find(layout);
            if (ShallowFanCrossing(layout, crossings) || CutsAcrossQuadrant(layout, site)) return null;
            SetBraidOrder(layout, crossings, firstApproach);
            foreach (var road in layout.Strands)
                if (layout.Outside(road.Points) != null || layout.AlongExistingRoad(road.Points, road.HalfWidth) != null) return null;
            var weights = Weights.For(site.Request.Priority);
            if (!Levels.Solve(layout, crossings, weights, out _))
            {
                foreach (var road in layout.Strands) road.Grade = math.min(Modes.SteepestGrade(road.Class), road.Grade * 1.5f);
                if (!Levels.Solve(layout, crossings, weights, out _)) return null;
            }
            Levels.MarkBridges(layout, crossings);
            var attempt = new Attempt { Layout = layout, Crossings = crossings, CoreLabel = "Directional stack", CoreKey = "Collector stack" };
            var built = Materialise(site, null, null, attempt);
            built.Size = site.Request.Size;
            if (built.Movements.Count != 56 || !FitsCityLanes(site.Request, built) || !OneStructure(built) || Rules.Check(site.Request, built).Count != 0) return null;
            var metrics = Score.Measure(layout, crossings, design, site.Legs);
            for (int term = 0; term < metrics.Length; term++) built.Metrics[Score.Names[term]] = metrics[term];
            built.Score = Score.Total(metrics, weights);
            built.Label = "Directional stack with collector roads";
            built.Description = "Each approach has a collector beside its highway. Neighbouring roads share a flyover into the central stack.";
            built.Reason = built.Description;
            return built;
        }

        private static bool AddFanApproach(Layout layout, Leg port, Leg leg, Carriageway carriage, int node, bool inbound, float entryHeight)
        {
            var end = inbound ? leg.In : leg.Out;
            float side = math.sign(Plan.Cross(-port.Heading, leg.Mouth - layout.Site.Centre));
            float heading = carriage.Angle + math.radians(16f) * side;
            // A slightly longer tangent at the outside keeps the city end on its own highway.
            const float outerTangentRatio = 12f / 11f;
            var path = inbound ? Path.Biarc(end.Point, end.Angle, carriage.Point, heading, outerTangentRatio)
                : Path.Biarc(carriage.Point, heading, end.Point, end.Angle, 1f / outerTangentRatio);
            if (path == null || path.MinimumRadius < 170f) return false;
            if (end.Approach != null) path = inbound ? Path.From(end.Node, end.Approach.StartAngle).Then(end.Approach).Then(path) : path.Then(end.Approach);
            int city = layout.EndNode(end);
            int corridor = (inbound == (entryHeight > 0f) ? OuterCorridor : -OuterCorridor) + leg.Index;
            var road = layout.AddStrand(Role.Mainline, path, inbound ? city : node, inbound ? node : city, end.Lanes,
                end.BuiltWidth, end.Split ? Layout.OneWayPrefab(end.Lanes) : end.Prefab, corridor);
            if (inbound) { road.SplitStart = end.SplitLength; road.LeadEnd = 55f; }
            else { road.SplitEnd = end.SplitLength; road.LeadStart = 55f; }
            return true;
        }

        private static bool JoinCollectors(Layout layout, Dictionary<int, Strand> collectors, Leg from, Leg to)
        {
            var incoming = collectors[RoadIn(layout, from).Id];
            var outgoing = collectors[RoadOut(layout, to).Id];
            var spec = new RampSpec
            {
                Name = "the flyover between adjacent approaches", Role = Grammar.Turn(from, to) > 0f ? Role.SemiDirect : Role.Direct, Form = RampForm.Direct,
                Lanes = 1, ContinuousTurn = true, MinimumRadius = 180f, Radius = 220f, Candidates = 16,
                Start = Anchor.Exit(incoming.Id, 24f, incoming.Path.Length - 60f), End = Anchor.Entry(outgoing.Id, 60f, outgoing.Path.Length - 24f),
            };
            spec.Start.Splits = spec.End.Splits = true;
            float side = Plan.Cross(from.Heading, to.Mouth - from.Mouth) > 0f ? 1f : -1f;
            foreach (var (departure, arrival) in new[] { (-1f, -1f), (side, side), (-1f, side), (side, -1f) })
            {
                spec.Start.LeadSide = departure;
                spec.End.LeadSide = arrival;
                if (layout.Place(spec) != null) return true;
                layout.Failure = null;
                if (side < 0f) break;
            }
            return false;
        }

        // Outer approach corridors bracket the central grammar's corridor numbers so each braid has a consistent upper deck.
        private const int OuterCorridor = 1000;
        private static bool ThroughRoad(Strand road) => road.Role == Role.Mainline || road.Role == Role.Collector;

        private static bool ShallowFanCrossing(Layout layout, List<Crossing> crossings)
        {
            bool Ramp(Role role) => role == Role.Direct || role == Role.SemiDirect || role == Role.Collector || role == Role.Diagonal;
            // One degree of margin keeps the emitted cubics above 45 degrees as well.
            float minimum = math.sin(math.radians(46f));
            return crossings.Exists(crossing => crossing.B >= 0 && crossing.Sine < minimum &&
                Ramp(layout.Strands[crossing.A].Role) && Ramp(layout.Strands[crossing.B].Role));
        }

        private static void SetBraidOrder(Layout layout, List<Crossing> crossings, int firstApproach)
        {
            foreach (var crossing in crossings)
            {
                if (crossing.B < 0) continue;
                var first = layout.Strands[crossing.A];
                var second = layout.Strands[crossing.B];
                if (ThroughRoad(first) && ThroughRoad(second) && first.Corridor != second.Corridor &&
                    (first.Id >= firstApproach || second.Id >= firstApproach))
                    crossing.DesignedOrder = first.Corridor > second.Corridor;
            }
        }

        private static bool CutsAcrossQuadrant(Layout layout, Site site)
        {
            float reach = float.MaxValue;
            foreach (var leg in site.Legs) reach = math.min(reach, math.distance(site.Centre, leg.Mouth));
            foreach (var road in layout.Strands)
            {
                if (road.Role != Role.Direct && road.Role != Role.SemiDirect) continue;
                float straight = 0f;
                foreach (var segment in road.Path.Segments)
                {
                    for (float at = 0f; at < segment.Length; at += 8f)
                    {
                        float length = math.min(8f, segment.Length - at);
                        var point = segment.PointAt(at + 0.5f * length) - site.Centre;
                        bool outside = math.length(point) > reach * 0.36f && math.abs(segment.Curvature) < 1f / 2600f;
                        if (outside)
                            foreach (var leg in site.Legs)
                            {
                                var axis = math.normalizesafe(leg.Mouth - site.Centre);
                                if (math.dot(point, axis) > 0f && math.abs(Plan.Cross(axis, point)) <= 85f) { outside = false; break; }
                            }
                        straight = outside ? straight + length : 0f;
                        if (straight > 150f) return true;
                    }
                }
            }
            return false;
        }

        // End the first piece only after both decks have cleared one another, including their different widths after a lane drop.
        private static void SetCollectorPartings(Layout layout)
        {
            foreach (var road in layout.Strands)
                foreach (bool start in new[] { true, false })
                {
                    int joint = start ? road.StartNode : road.EndNode;
                    var node = layout.Nodes[joint];
                    bool fork = start ? node.Kind == NodeKind.Diverge || node.Kind == NodeKind.Fork
                        : node.Kind == NodeKind.Merge || node.Kind == NodeKind.Join;
                    if (!fork || node.Host == road.Id) continue;
                    var other = node.Host >= 0 ? layout.Strands[node.Host] :
                        layout.Strands.Find(sibling => sibling != road && (start ? sibling.StartNode : sibling.EndNode) == joint);
                    if (other == null) continue;
                    float station = node.Host >= 0 ? node.HostStation : (start ? 0f : other.Path.Length);
                    float origin = start ? 0f : road.Path.Length;
                    float Along(Strand strand, float from, float distance) => math.clamp(from + (start ? distance : -distance), 0f, strand.Path.Length);
                    float Distance(Strand first, float from, Strand second, float otherFrom, float distance)
                    {
                        var point = first.Path.PointAt(Along(first, from, distance));
                        float least = float.MaxValue;
                        for (float sample = math.max(0f, distance - 50f); sample <= distance + 50f; sample += Layout.Step)
                            least = math.min(least, Plan.DistanceToSegment(point, second.Path.PointAt(Along(second, otherFrom, sample)),
                                second.Path.PointAt(Along(second, otherFrom, sample + Layout.Step)), out _));
                        return least;
                    }
                    float parted = 4f;
                    for (; parted < 140f; parted += 2f)
                    {
                        float clear = 0.5f * (road.WidthAt(Along(road, origin, parted)) + other.WidthAt(Along(other, station, parted))) + 2f;
                        if (Distance(road, origin, other, station, parted) > clear && Distance(other, station, road, origin, parted) > clear) break;
                    }
                    if (start) road.LeadStart = math.max(road.LeadStart, parted + 5f);
                    else road.LeadEnd = math.max(road.LeadEnd, parted + 5f);
                }
        }

        private static Strand ApproachCollector(Layout layout, Strand road, bool inbound)
        {
            var main = road.Path;
            // The collector returns before the two approaches braid at the common port.
            float reserve = math.clamp(main.Length * 0.32f, 200f, 320f);
            float start = inbound ? road.SplitStart + 35f : reserve;
            float end = inbound ? main.Length - reserve : main.Length - road.SplitEnd - 35f;
            float offset = road.HalfWidth + 0.5f * Standards.OneWayWidth(1) + 10f;
            float2 Parallel(float station) => main.PointAt(station) - Plan.Left(Plan.Direction(main.AngleAt(station))) * offset;
            // On a road leaving the interchange the collector brings back the highway's last lane, so it merges into all of its lanes:
            // into four lanes or more the game needs 15° (GameRules.MergeIntoFourDegrees), so the collector comes in a degree steeper.
            float merge = !inbound && road.Lanes >= 4 ? GameRules.MergeIntoFourDegrees + 1f : 14f;
            foreach (float taper in new[] { 110f, 140f, 170f, 200f })
            {
                float first = start + taper, last = end - taper;
                if (last < first + 65f) continue;
                var exit = Path.Biarc(main.PointAt(start), main.AngleAt(start) - math.radians(14f), Parallel(first), main.AngleAt(first));
                var entry = Path.Biarc(Parallel(last), main.AngleAt(last), main.PointAt(end), main.AngleAt(end) + math.radians(merge));
                if (exit == null || entry == null || math.min(exit.MinimumRadius, entry.MinimumRadius) < 155f) continue;
                var path = Path.From(exit.StartPoint, exit.StartAngle).Then(exit);
                float at = 0f;
                foreach (var segment in main.Segments)
                {
                    float length = math.min(last, at + segment.Length) - math.max(first, at);
                    if (length > 0f)
                    {
                        // An offset circular arc turns through the same angle as its highway on a different radius.
                        float scale = 1f + offset * segment.Curvature;
                        if (scale <= 0f) return null;
                        path.Arc(segment.Curvature / scale, length * scale);
                    }
                    at += segment.Length;
                }
                path.Then(entry);
                int off = layout.AddNode(NodeKind.Diverge, main.PointAt(start), road.Id, start).Id;
                int on = layout.AddNode(NodeKind.Merge, main.PointAt(end), road.Id, end).Id;
                var collector = layout.AddStrand(Role.Collector, path, off, on, 1, Standards.OneWayWidth(1), Layout.OneWayPrefab(1), road.Corridor);
                collector.LeadStart = math.min(exit.Length, 85f);
                collector.LeadEnd = math.min(entry.Length, 85f);
                road.WidthFollowsLanes = true;
                if (road.Lanes > 1)
                {
                    if (inbound)
                    {
                        road.LaneChanges.Add((start, road.Lanes - 1));
                        road.EndPrefab = Layout.OneWayPrefab(road.Lanes - 1);
                    }
                    else
                    {
                        road.Lanes--;
                        road.Prefab = Layout.OneWayPrefab(road.Lanes);
                        road.LaneChanges.Add((end, road.Lanes + 1));
                    }
                }
                return collector;
            }
            return null;
        }
    }
}
