// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using System.Linq;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using InterchangeArchitect.Core;
using Unity.Entities;
using Unity.Mathematics;
using static System.FormattableString;

namespace InterchangeArchitect.Tool
{
    /// <summary>One city edge a build takes up, as it was: what Remove builds back.</summary>
    internal sealed class OldEdge
    {
        public Entity Edge, Prefab, StartNode, EndNode;
        public Bezier4x3 Curve;
        public float StartElevation, EndElevation;
        public CompositionFlags Upgrades;
    }

    /// <summary>
    /// A road's last stretch inside the drawn area, walked back from its open end: what the build may take up so a proper
    /// interchange has room, the interchange then rebuilding the road from where the stretch starts. It starts where the road
    /// crosses the area's edge (that edge cut there and its outside part built again), or short of it at a junction, where the
    /// road changes, or before a piece the build must not touch: one with buildings, zoning, transit stops or anything joined
    /// along it.
    /// </summary>
    internal sealed class LastStretch
    {
        // A piece shorter than this isn't worth cutting off, or left standing outside the area.
        private const float ShortestPiece = 10f;
        // The new start stays this far inside the area.
        private const float Inside = 2f;
        // A street's kept outside part and the rebuilt street carry on straight with one prefab, so the game merges them, and it
        // folds a part shorter than this (InvalidShape; the planner's own rule for street ends, GameRules.StreetEndPiece). On
        // 30 November a player's street kept 22 m outside and was refused there; another run left a node there that read as an
        // at-grade join.
        private const float StreetKept = 40f;

        /// <summary>The open end's index in the snapshot.</summary>
        public int End;

        /// <summary>Every edge taken up, the open end's first.</summary>
        public readonly List<OldEdge> Edges = new List<OldEdge>();

        /// <summary>The node the stretch starts from, which stays.</summary>
        public Entity Outer;

        /// <summary>
        /// The outermost edge's part outside the area, built again; null when the stretch starts at <see cref="Outer"/>. It runs the
        /// way the old edge ran, which for a one-way road is the way its traffic goes: from <see cref="Outer"/> to the cut when
        /// <see cref="CutAtEnd"/>, else from the cut to <see cref="Outer"/>.
        /// </summary>
        public Bezier4x3? Kept;
        public bool CutAtEnd;
        public float KeptStartElevation, KeptEndElevation;

        /// <summary>
        /// The length of the edge of this road left whole beyond <see cref="Outer"/> when the stretch starts there (one the build
        /// mustn't touch, one too short to cut, or the last before the road ends): a piece carrying the road on merges with it
        /// (GameRules.SteepMerge). 0 when there is none or another road meets there.
        /// </summary>
        public float BeyondLength;

        /// <summary>Where the outermost edge is cut: the rebuilt road's start.</summary>
        public float3 CutPoint => CutAtEnd ? Kept.Value.d : Kept.Value.a;

        /// <summary>The road as the planner may start it instead.</summary>
        public OpenEnd Back;

        /// <summary>Metres of road taken up.</summary>
        public float Length;

        /// <summary>The road's name, or its prefab's when it has none.</summary>
        public string Name = "";

        /// <summary>Why the stretch stops short of the area's edge, in plain words; empty when it doesn't.</summary>
        public string Stopped = "";

        /// <summary>The removed parts of the edges, for the preview.</summary>
        public IEnumerable<Bezier4x3> Removed()
        {
            foreach (var old in Edges)
            {
                if (Kept.HasValue && old == Edges[Edges.Count - 1])
                {
                    // The cut edge: only its inside part goes.
                    MathUtils.Distance(old.Curve.xz, CutPoint.xz, out float t);
                    yield return MathUtils.Cut(old.Curve, CutAtEnd ? new float2(t, 1f) : new float2(0f, t));
                }
                else yield return old.Curve;
            }
        }

        /// <summary>Every node the stretch takes up or joins.</summary>
        public IEnumerable<Entity> Nodes() => Edges.SelectMany(old => new[] { old.StartNode, old.EndNode }).Distinct();

        /// <summary>The stretch behind an open end, or null when there is nothing the build may take up.</summary>
        internal static LastStretch Walk(EntityManager entities, ref TerrainHeightData heights, float2[] boundary, OpenEnd end, int index, System.Func<Entity, string> name)
        {
            var edge = SiteSnapshot.Unpack(end.Edge);
            var node = SiteSnapshot.Unpack(end.Node);
            if (!entities.Exists(edge) || !entities.Exists(node)) return null;
            var prefab = entities.GetComponentData<PrefabRef>(edge).m_Prefab;
            var stretch = new LastStretch { End = index, Outer = node };
            while (true)
            {
                var ends = entities.GetComponentData<Edge>(edge);
                var outer = ends.m_Start == node ? ends.m_End : ends.m_Start;
                string untouchable = Untouchable(entities, edge, outer);
                if (untouchable != null)
                {
                    stretch.Stopped = untouchable;
                    stretch.BeyondLength = MathUtils.Length(entities.GetComponentData<Curve>(edge).m_Bezier);
                    break;
                }
                var old = Old(entities, edge);
                // Leaves the area anywhere along it (a road bowing out of a concave area, or the node beyond outside): cut just
                // inside where it first leaves, the rest built again from the node beyond. The edge's own curve is checked, not
                // only the node beyond: FirstExit walks the sampled curve and catches it leaving and coming back in between two
                // samples, so an edge is taken up whole only when all of it lies inside the area, whatever its nodes.
                var line = Line(old.Curve, old.StartNode == node);
                float exit = SiteGeometry.FirstExit(boundary, line.Points);
                if (exit >= 0f)
                {
                    bool street = end.Class == LegClass.Arterial || end.Class == LegClass.Local || end.Class == LegClass.BusRoad || end.Class == LegClass.BikeRoad;
                    if (Cut(stretch, old, outer, line, exit, street ? StreetKept : ShortestPiece)) stretch.Edges.Add(old);
                    else stretch.BeyondLength = MathUtils.Length(old.Curve);
                    break;
                }
                var others = new List<Entity>();
                foreach (var connected in entities.GetBuffer<ConnectedEdge>(outer, true))
                    if (connected.m_Edge != edge && !entities.HasComponent<Temp>(connected.m_Edge) && !entities.HasComponent<Deleted>(connected.m_Edge)) others.Add(connected.m_Edge);
                // A piece of road loose in the area, open at both ends: nothing behind it to start from.
                if (others.Count == 0) { stretch.BeyondLength = MathUtils.Length(old.Curve); break; }
                stretch.Edges.Add(old);
                stretch.Length += MathUtils.Length(old.Curve);
                stretch.Outer = outer;
                // A junction: the interchange joins it there.
                if (others.Count != 1) break;
                if (entities.GetComponentData<PrefabRef>(others[0]).m_Prefab != prefab) { stretch.Stopped = "the road changes there"; break; }
                node = outer;
                edge = others[0];
            }
            if (stretch.Edges.Count == 0) return null;
            stretch.Name = name(stretch.Edges[0].Edge);
            stretch.Back = Start(stretch, end, ref heights);
            return stretch;
        }

        /// <summary>Why the build must leave this edge as it is, in plain words; null when it may take it up.</summary>
        private static string Untouchable(EntityManager entities, Entity edge, Entity outer)
        {
            if (entities.HasComponent<Owner>(edge)) return "it belongs to a building";
            if (entities.HasBuffer<Game.Buildings.ConnectedBuilding>(edge) && entities.GetBuffer<Game.Buildings.ConnectedBuilding>(edge, true).Length > 0) return "a building stands on it";
            if (entities.HasBuffer<ConnectedNode>(edge) && entities.GetBuffer<ConnectedNode>(edge, true).Length > 0) return "another road or path joins it there";
            if (entities.HasComponent<Game.Net.OutsideConnection>(outer)) return "it is the map's own way off the edge of the map";
            if (entities.HasBuffer<Game.Objects.SubObject>(edge))
                foreach (var sub in entities.GetBuffer<Game.Objects.SubObject>(edge, true))
                    if (entities.HasComponent<Game.Routes.TransportStop>(sub.m_SubObject)) return "a transit stop is on it";
            if (entities.HasBuffer<Game.Zones.SubBlock>(edge))
                foreach (var block in entities.GetBuffer<Game.Zones.SubBlock>(edge, true))
                {
                    if (!entities.HasBuffer<Game.Zones.Cell>(block.m_SubBlock)) continue;
                    foreach (var cell in entities.GetBuffer<Game.Zones.Cell>(block.m_SubBlock, true))
                        if (!cell.m_Zone.Equals(Game.Zones.ZoneType.None)) return "it has zoning along it";
                }
            return null;
        }

        private static OldEdge Old(EntityManager entities, Entity edge)
        {
            var ends = entities.GetComponentData<Edge>(edge);
            float Elevation(Entity node) => entities.HasComponent<Elevation>(node) ? math.csum(entities.GetComponentData<Elevation>(node).m_Elevation) * 0.5f : 0f;
            return new OldEdge
            {
                Edge = edge, Prefab = entities.GetComponentData<PrefabRef>(edge).m_Prefab, StartNode = ends.m_Start, EndNode = ends.m_End,
                Curve = entities.GetComponentData<Curve>(edge).m_Bezier, StartElevation = Elevation(ends.m_Start), EndElevation = Elevation(ends.m_End),
                Upgrades = entities.HasComponent<Upgraded>(edge) ? entities.GetComponentData<Upgraded>(edge).m_Flags : default,
            };
        }

        private const int LineSteps = 64;

        /// <summary>The edge's curve sampled from its inner node (the one nearer the open end) out, with the parameter of each sample.</summary>
        private static (float2[] Points, float[] T) Line(Bezier4x3 curve, bool innerAtStart)
        {
            var points = new float2[LineSteps + 1];
            var parameters = new float[LineSteps + 1];
            for (int step = 0; step <= LineSteps; step++)
            {
                parameters[step] = innerAtStart ? step / (float)LineSteps : 1f - step / (float)LineSteps;
                points[step] = MathUtils.Position(curve, parameters[step]).xz;
            }
            return (points, parameters);
        }

        /// <summary>
        /// Cuts the edge just inside where it first leaves the area (<paramref name="exit"/> metres from its inner node), or further in
        /// so the kept outside part is at least <paramref name="kept"/> long; false when either part would be too short to bother.
        /// </summary>
        private static bool Cut(LastStretch stretch, OldEdge old, Entity outer, (float2[] Points, float[] T) line, float exit, float kept)
        {
            float total = 0f;
            for (int step = 1; step <= LineSteps; step++) total += math.distance(line.Points[step - 1], line.Points[step]);
            float cut = exit - Inside;
            if (kept > ShortestPiece) cut = math.min(cut, total - kept);
            if (cut < ShortestPiece || total - cut < ShortestPiece) return false;
            float left = cut, tCut = line.T[LineSteps];
            for (int step = 1; step <= LineSteps; step++)
                if (SegmentReaches(ref left, math.distance(line.Points[step - 1], line.Points[step]), out float fraction))
                {
                    tCut = math.lerp(line.T[step - 1], line.T[step], fraction);
                    break;
                }
            // In the old edge's own direction: a one-way road's curve runs the way its traffic goes.
            bool outerAtStart = old.StartNode == outer;
            stretch.Kept = MathUtils.Cut(old.Curve, outerAtStart ? new float2(0f, tCut) : new float2(tCut, 1f));
            stretch.CutAtEnd = outerAtStart;
            float cutElevation = math.lerp(old.StartElevation, old.EndElevation, tCut);
            stretch.KeptStartElevation = outerAtStart ? old.StartElevation : cutElevation;
            stretch.KeptEndElevation = outerAtStart ? cutElevation : old.EndElevation;
            stretch.Length += cut;
            stretch.Outer = outer;
            return true;
        }

        /// <summary>Uses up a segment's length from what is left to walk; true, with how far along it, when the walk ends on it.</summary>
        private static bool SegmentReaches(ref float left, float length, out float fraction)
        {
            fraction = length > 1e-4f ? math.saturate(left / length) : 0f;
            if (left <= length) return true;
            left -= length;
            return false;
        }

        /// <summary>The open end moved back to where the stretch starts: its road, heading in, at its height there.</summary>
        private static OpenEnd Start(LastStretch stretch, OpenEnd end, ref TerrainHeightData heights)
        {
            var outermost = stretch.Edges[stretch.Edges.Count - 1];
            bool outerAtStart = outermost.StartNode == stretch.Outer;
            float3 position, direction;
            float elevation;
            if (stretch.Kept.HasValue)
            {
                // Into the area, whichever way the kept part runs.
                var kept = stretch.Kept.Value;
                position = stretch.CutPoint;
                direction = stretch.CutAtEnd ? MathUtils.EndTangent(kept) : -MathUtils.StartTangent(kept);
                elevation = stretch.CutAtEnd ? stretch.KeptEndElevation : stretch.KeptStartElevation;
            }
            else
            {
                position = outerAtStart ? outermost.Curve.a : outermost.Curve.d;
                direction = outerAtStart ? MathUtils.StartTangent(outermost.Curve) : -MathUtils.EndTangent(outermost.Curve);
                elevation = outerAtStart ? outermost.StartElevation : outermost.EndElevation;
            }
            float ground = TerrainUtils.SampleHeight(ref heights, position);
            return new OpenEnd
            {
                // Joined at the node it starts from; a cut start joins the rebuilt outside part by sharing its end point.
                Node = stretch.Kept.HasValue ? 0L : SiteSnapshot.Pack(stretch.Outer),
                Edge = SiteSnapshot.Pack(outermost.Edge),
                // The city edge a piece carrying the road on would merge with: the outside part built again, else the edge left
                // whole beyond the start node (unknown, 0, at a junction or where the road changes).
                EdgeLength = stretch.Kept.HasValue ? MathUtils.Length(stretch.Kept.Value) : stretch.BeyondLength,
                Position = position,
                Direction = SiteGeometry.Heading(direction, end.Direction),
                Elevation = elevation,
                HeightAboveGround = math.isfinite(ground) ? position.y - ground : end.HeightAboveGround,
                Prefab = end.Prefab, Width = end.Width, Highway = end.Highway, LanesIn = end.LanesIn, LanesOut = end.LanesOut, Class = end.Class,
            };
        }

        /// <summary>The stretches a plan takes up: those of the roads it rebuilds from where they could start, no others.</summary>
        internal static LastStretch[] TakenUp(InterchangePlan plan, SiteSnapshot snapshot)
        {
            if (plan == null || snapshot == null) return new LastStretch[0];
            var rebuilt = plan.RebuildsEnds(snapshot.Ends);
            return snapshot.Stretches.Where(stretch => rebuilt[stretch.End]).ToArray();
        }

        /// <summary>"Rebuilds 420 m of Meadow Highway inside your area.", and why any stretch stops short, for the panel.</summary>
        internal static IEnumerable<string> Words(IReadOnlyList<LastStretch> stretches)
        {
            if (stretches.Count == 0) yield break;
            // One short line however many carriageways: the game names each half of a divided highway on its own.
            float low = stretches.Min(stretch => stretch.Length), high = stretches.Max(stretch => stretch.Length);
            string metres = high - low < 10f ? Invariant($"{high:0} m") : Invariant($"{low:0} to {high:0} m");
            var names = stretches.Select(stretch => stretch.Name).Distinct().ToList();
            yield return names.Count <= 2 ? $"Rebuilds {metres} of {Join(names)} inside your area."
                : $"Rebuilds the last {metres} of each of the {names.Count} roads inside your area.";
            foreach (var stopped in stretches.Where(stretch => stretch.Stopped.Length > 0).GroupBy(stretch => (stretch.Name, stretch.Stopped)))
                yield return $"{stopped.Key.Name} is rebuilt only up to where {stopped.Key.Stopped}.";
        }

        private static string Join(IList<string> parts) =>
            parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[parts.Count - 1];
    }
}
