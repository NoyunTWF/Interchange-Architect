// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>
    /// Cuts every road into the pieces the game builds (PRD FR-16, FR-17, GAME-FACTS 3–6) and writes them into the plan:
    /// - a piece ends at every node (diverge, merge, terminal, lane change) and where the road changes between ground and bridge;
    /// - an elevated piece is at most 80 m, a ground one 200 m, and none turns more than 60° (one cubic stays on the arc);
    /// - the game makes a piece's height a straight line between its ends, so an elevated road also breaks where its profile
    ///   bends by more than <see cref="Standards.HeightTolerance"/>;
    /// - no piece ends over a road below (its pillar would stand on it), nor inside a ramp's lead, where it still runs beside
    ///   the road it leaves (the game exempts only the pieces that share the node).
    /// </summary>
    internal static class Pieces
    {
        private const float MaximumTurn = math.PI / 3f;

        public static void Emit(Layout layout, List<Crossing> crossings, Ground ground, InterchangePlan plan)
        {
            var site = layout.Site;
            float GroundAt(float2 point)
            {
                if (ground == null) return site.Ground(point);
                float value = ground.Sample(point);
                return math.isfinite(value) ? value : site.Ground(point);
            }

            // Joints: one per node, at its solved height.
            var nodeJoint = new int[layout.Nodes.Count];
            foreach (var node in layout.Nodes)
            {
                float height = Levels.NodeHeight(layout, node.Id, -1, out bool known);
                if (!known) height = site.Ground(node.Position);
                node.Height = height;
                nodeJoint[node.Id] = plan.Joints.Count;
                plan.Joints.Add(new PlanJoint
                {
                    Position = site.ToWorld(new float3(node.Position.x, height, node.Position.y)), Kind = (JointKind)(int)node.Kind,
                    End = node.End, Node = node.GameNode, Elevation = height - GroundAt(node.Position),
                });
            }
            // Where a ramp's lead runs beside its host, the host may not break either.
            var hostZones = new Dictionary<int, List<(float From, float To)>>();
            foreach (var strand in layout.Strands)
            {
                var start = layout.Nodes[strand.StartNode];
                var end = layout.Nodes[strand.EndNode];
                if (start.Host >= 0 && start.Kind == NodeKind.Diverge) Zone(hostZones, start.Host, start.HostStation, start.HostStation + strand.LeadStart);
                if (end.Host >= 0 && end.Kind == NodeKind.Merge) Zone(hostZones, end.Host, end.HostStation - strand.LeadEnd, end.HostStation);
            }

            foreach (var strand in layout.Strands)
            {
                int count = strand.Points.Length;
                var elevation = new float[count];
                for (int k = 0; k < count; k++) elevation[k] = strand.Heights[k] - GroundAt(strand.Points[k]);
                float length = strand.Path.Length;
                float minimum = strand.Role == Role.Crossroad ? 8f : Standards.MinimumPiece(strand.Width);

                var hard = new List<float> { 0f, length };
                foreach (var attachment in strand.Attachments) hard.Add(attachment.Station);
                hard.Sort();
                var zones = new List<(float From, float To)>();
                if (hostZones.TryGetValue(strand.Id, out var own)) zones.AddRange(own);
                if (strand.LeadStart > 0f) zones.Add((0f, strand.LeadStart));
                if (strand.LeadEnd > 0f) zones.Add((length - strand.LeadEnd, length));
                if (strand.SplitStart > 0f) zones.Add((0f, strand.SplitStart));
                if (strand.SplitEnd > 0f) zones.Add((length - strand.SplitEnd, length));
                var spans = new List<float>();
                // No node over a road below (its pillar would stand on it); the held stretch's ends are where pieces should end.
                foreach (var crossing in crossings)
                    if (crossing.Over == strand.Id)
                    {
                        float half = crossing.Span(strand, Levels.UnderHalfWidth(layout, crossing));
                        zones.Add((crossing.OverStation - half, crossing.OverStation + half));
                    }
                foreach (var (from, to, _) in Levels.HeldStretches(layout, strand, crossings, false))
                {
                    spans.Add(from);
                    spans.Add(to);
                }
                // Where the plan changes from line to arc or turns the other way: one cubic follows one segment well, not two.
                var bends = new List<float>();
                {
                    float travelled = 0f;
                    var segments = strand.Path.Segments;
                    for (int s = 0; s + 1 < segments.Count; s++)
                    {
                        travelled += segments[s].Length;
                        if (math.abs(segments[s].Curvature - segments[s + 1].Curvature) > 1e-5f) bends.Add(travelled);
                    }
                }

                bool InZone(float station)
                {
                    foreach (var (from, to) in zones) if (station > from + 0.01f && station < to - 0.01f) return true;
                    return false;
                }
                // A crossing's held stretch ends in nodes wherever it can: the deck over the road is then a straight line between
                // two ends at full height.
                foreach (float edge in spans)
                {
                    bool clear = edge > minimum && edge < length - minimum && !InZone(edge);
                    foreach (float other in hard) if (math.abs(other - edge) < minimum) clear = false;
                    if (clear) hard.Add(edge);
                }
                hard.Sort();

                // Soft breaks: split ends, ground and bridge changes, and the bends of an elevated profile.
                var soft = new List<float>();
                if (strand.SplitStart > 0f) soft.Add(strand.SplitStart);
                if (strand.SplitEnd > 0f) soft.Add(length - strand.SplitEnd);
                for (int k = 1; k < count; k++)
                    if ((elevation[k] > 0.75f) != (elevation[k - 1] > 0.75f)) soft.Add(strand.Stations[k]);
                Bends(strand, elevation, soft);
                soft.Sort();

                var cuts = new List<float>();
                for (int h = 0; h + 1 < hard.Count; h++)
                {
                    float a = hard[h], b = hard[h + 1];
                    if (b - a < 0.01f) continue;
                    // Crossing edges first, then the other soft breaks where they leave every piece long enough.
                    var stops = new List<float> { a, b };
                    bool Fits(float station)
                    {
                        if (station <= a + minimum || station >= b - minimum || InZone(station)) return false;
                        foreach (float stop in stops) if (math.abs(stop - station) < minimum) return false;
                        return true;
                    }
                    foreach (float station in spans) if (Fits(station)) stops.Add(station);
                    foreach (float station in bends) if (Fits(station)) stops.Add(station);
                    foreach (float station in soft) if (Fits(station)) stops.Add(station);
                    stops.Sort();
                    for (int s = 0; s + 1 < stops.Count; s++)
                    {
                        cuts.Add(stops[s]);
                        Subdivide(strand, elevation, stops[s], stops[s + 1], minimum, zones, cuts);
                    }
                }
                cuts.Add(length);
                cuts.Sort();

                // The pieces, joined end to end.
                int previousJoint = nodeJoint[strand.StartNode];
                for (int c = 0; c + 1 < cuts.Count; c++)
                {
                    float s0 = cuts[c], s1 = cuts[c + 1];
                    if (s1 - s0 < 0.05f) continue;
                    int endJoint;
                    if (c + 1 == cuts.Count - 1) endJoint = nodeJoint[strand.EndNode];
                    else
                    {
                        int node = NodeAt(strand, s1);
                        if (node >= 0) endJoint = nodeJoint[node];
                        else
                        {
                            float2 point = strand.Path.PointAt(s1);
                            float height = Levels.HeightAt(strand, s1);
                            endJoint = plan.Joints.Count;
                            plan.Joints.Add(new PlanJoint { Position = site.ToWorld(new float3(point.x, height, point.y)), Kind = JointKind.Joint, Elevation = height - GroundAt(point) });
                        }
                    }
                    plan.Pieces.Add(Piece(layout, strand, s0, s1, plan.Joints[previousJoint], plan.Joints[endJoint], previousJoint, endJoint, site));
                    previousJoint = endJoint;
                }
            }
        }

        private static void Zone(Dictionary<int, List<(float, float)>> zones, int host, float from, float to)
        {
            if (!zones.TryGetValue(host, out var list)) zones[host] = list = new List<(float, float)>();
            list.Add((from, to));
        }

        private static int NodeAt(Strand strand, float station)
        {
            foreach (var attachment in strand.Attachments) if (math.abs(attachment.Station - station) < 0.01f) return attachment.Node;
            return -1;
        }

        /// <summary>
        /// Bends of the profile, by Douglas–Peucker on (station, height) at the height tolerance. Every road, not only
        /// bridges: a road below a bridge is also built as straight lines between its piece ends, and a sag left inside one
        /// piece would rise under the bridge.
        /// </summary>
        private static void Bends(Strand strand, float[] elevation, List<float> into) => Simplify(strand, 0, strand.Points.Length - 1, into);

        private static void Simplify(Strand strand, int first, int last, List<float> into)
        {
            if (last - first < 2) return;
            float s0 = strand.Stations[first], s1 = strand.Stations[last], h0 = strand.Heights[first], h1 = strand.Heights[last];
            int worst = -1;
            float most = Standards.HeightTolerance;
            for (int k = first + 1; k < last; k++)
            {
                float line = math.lerp(h0, h1, (strand.Stations[k] - s0) / math.max(1e-3f, s1 - s0));
                float off = math.abs(strand.Heights[k] - line);
                if (off > most) { most = off; worst = k; }
            }
            if (worst < 0) return;
            into.Add(strand.Stations[worst]);
            Simplify(strand, first, worst, into);
            Simplify(strand, worst, last, into);
        }

        /// <summary>Evenly cuts a stretch that is too long or turns too much, moving cuts out of no-break zones.</summary>
        private static void Subdivide(Strand strand, float[] elevation, float a, float b, float minimum, List<(float From, float To)> zones, List<float> cuts)
        {
            bool elevated = false;
            for (int k = 0; k < strand.Points.Length; k++)
                if (strand.Stations[k] >= a - 0.1f && strand.Stations[k] <= b + 0.1f && elevation[k] > 0.75f) elevated = true;
            float longest = elevated ? Standards.MaximumElevatedPiece : Standards.MaximumGroundPiece;
            float turn = math.abs(strand.Path.TurnBetween(a, b));
            int pieces = math.max(1, (int)math.max(math.ceil((b - a) / (longest - 0.5f)), math.ceil(turn / MaximumTurn)));
            float previous = a;
            for (int p = 1; p < pieces; p++)
            {
                float cut = a + (b - a) * p / pieces;
                foreach (var (from, to) in zones)
                {
                    if (cut <= from || cut >= to) continue;
                    // The nearer edge that keeps the piece before it long enough and not too long.
                    bool before = from - previous >= minimum && from > a;
                    bool after = to - previous <= longest && to < b - minimum;
                    cut = before && (!after || cut - from <= to - cut) ? from : after ? to : cut;
                }
                if (cut - previous < minimum || b - cut < minimum) continue;
                cuts.Add(cut);
                previous = cut;
            }
        }

        private static PlannedPiece Piece(Layout layout, Strand strand, float s0, float s1, PlanJoint start, PlanJoint end, int startJoint, int endJoint, Site site)
        {
            float length = s1 - s0;
            float turn = strand.Path.TurnBetween(s0, s1);
            // A cubic follows an arc with handles of 4/3 tan(θ/4) R; as a fraction of the length that is 4/3 tan(θ/4) / θ.
            float handle = math.abs(turn) < 1e-4f ? length / 3f : length * (4f / 3f) * math.tan(turn / 4f) / turn;
            float2 p0 = strand.Path.PointAt(s0), p3 = strand.Path.PointAt(s1);
            float2 t0 = Plan.Direction(strand.Path.AngleAt(math.min(s1, s0 + 0.01f))), t1 = Plan.Direction(strand.Path.AngleAt(math.max(s0, s1 - 0.01f)));
            float y0 = start.Position.y, y1 = end.Position.y;
            float2 c0 = p0 + t0 * handle, c1 = p3 - t1 * handle;
            float mid = (s0 + s1) * 0.5f;
            bool split = (strand.SplitStart > 0f && mid < strand.SplitStart) || (strand.SplitEnd > 0f && mid > strand.Path.Length - strand.SplitEnd);
            int lanes = strand.LanesAt(mid);
            string prefab;
            if (strand.Role == Role.Crossroad) prefab = mid < strand.Path.Length * 0.5f ? strand.Prefab : strand.EndPrefab;
            else if (strand.Role == Role.Mainline || strand.Role == Role.Trunk)
                prefab = lanes == strand.Lanes && mid < strand.Path.Length * 0.5f ? strand.Prefab
                    : lanes == strand.LanesAt(strand.Path.Length) && mid >= strand.Path.Length * 0.5f ? strand.EndPrefab : Layout.OneWayPrefab(lanes);
            else prefab = Layout.OneWayPrefab(lanes);
            var piece = new PlannedPiece
            {
                Prefab = prefab, Role = split ? Role.Split : strand.Role, Lanes = lanes, TwoWay = strand.TwoWay, Strand = strand.Id,
                Start = start.Position, End = end.Position, StartJoint = startJoint, EndJoint = endJoint, Length = length, Width = strand.Width,
                StartControl = site.ToWorld(new float3(c0.x, math.lerp(y0, y1, 1f / 3f), c0.y)),
                EndControl = site.ToWorld(new float3(c1.x, math.lerp(y0, y1, 2f / 3f), c1.y)),
                StartElevation = math.max(0f, start.Elevation), EndElevation = math.max(0f, end.Elevation),
                StartNode = start.Node, EndNode = end.Node,
            };
            // The build forces every end over 0.75 m elevated (NetBuildSystem), so that is what makes a piece a bridge.
            piece.Elevated = math.max(piece.StartElevation, piece.EndElevation) > 0.75f;
            // A same-prefab piece carrying straight on from an open end merges with the old edge (GAME-FACTS 9): mark it.
            var request = site.Request;
            int endIndex = start.End >= 0 ? start.End : end.End;
            if (endIndex >= 0 && string.Equals(request.Ends[endIndex].Prefab, prefab, System.StringComparison.OrdinalIgnoreCase))
            {
                float2 road = math.normalizesafe(request.Ends[endIndex].Direction.xz);
                float2 along = math.normalizesafe((start.End >= 0 ? piece.StartControl - piece.Start : piece.End - piece.EndControl).xz);
                // Inbound ends point into the gap along the piece; outbound ends point into the gap against it.
                piece.MergesWithEnd = math.abs(math.dot(road, along)) > math.cos(math.radians(20f));
            }
            return piece;
        }
    }
}
