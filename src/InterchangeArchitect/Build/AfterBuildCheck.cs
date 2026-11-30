// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using System.Globalization;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using PathNode = Game.Pathfind.PathNode;
using PathMethod = Game.Pathfind.PathMethod;
using Game.Prefabs;
using Game.Tools;
using InterchangeArchitect.Core;
using InterchangeArchitect.Tool;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace InterchangeArchitect.Build
{
    /// <summary>
    /// What the built interchange really is, read from the game once it applied (PRD FR-19, FR-20): every planned piece there,
    /// no ramp joined at grade to a road it should cross (the game does that silently when heights are close, GAME-FACTS 2),
    /// every crossing as high as the game keeps as planned, and every designed way through drivable on the game's own lanes.
    /// </summary>
    internal static class AfterBuildCheck
    {
        // Where a lane is read to stand for an open end: back along its own road, past the new junction's node area.
        private const float BackFromEnd = 20f;
        // A planned joint and the node the game made for it: the same point, give or take where the game settles a junction's
        // node (4 m off a crossroad's open end in the second build run, 27 November 2026).
        private const float JointReach = 8f;

        public sealed class Result
        {
            public readonly List<string> Lines = new List<string>();
            public int Missing, AtGrade, LowCrossings, Crossings, Unreachable, Movements;

            /// <summary>Planned tunnel pieces, and those the game didn't build as a tunnel.</summary>
            public int Tunnels, NotTunnels;

            /// <summary>Pairs of ends of one kind (roads, paths, a kind of track) the build links, of all such pairs: a whole structure links them all.</summary>
            public int Pairs, PairsLinked;

            /// <summary>Separate pieces the build's own roads form (joined by shared nodes): one interchange is one.</summary>
            public int Structures;
            public float Lowest = float.PositiveInfinity;
            public bool Passed => Missing == 0 && AtGrade == 0 && LowCrossings == 0 && Unreachable == 0 && NotTunnels == 0;
        }

        public static Result Run(EntityManager entities, PrefabSystem prefabs, InterchangePlan plan, OpenEnd[] ends, string[] endClasses, NetBuildReport report)
        {
            var result = new Result();
            float2 low = float.MaxValue, high = float.MinValue;
            foreach (var piece in plan.Pieces)
                foreach (var point in new[] { piece.Start, piece.End, piece.StartControl, piece.EndControl })
                {
                    low = math.min(low, point.xz);
                    high = math.max(high, point.xz);
                }
            low -= 80f;
            high += 80f;
            var ours = new HashSet<Entity>(report.Edges);
            foreach (var merged in report.Merged) ours.UnionWith(merged.Edges);

            var edges = new List<Entity>();
            using (var query = entities.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Owner>() },
            }))
            using (var all = query.ToEntityArray(Allocator.Temp))
                foreach (var edge in all)
                {
                    var box = MathUtils.Bounds(entities.GetComponentData<Curve>(edge).m_Bezier);
                    if (math.any(box.max.xz < low) || math.any(box.min.xz > high)) continue;
                    edges.Add(edge);
                }

            // Every piece: something built runs along it.
            result.Missing = report.Pieces - report.Built;
            result.Lines.Add(result.Missing == 0 ? $"All {report.Pieces} planned pieces are built."
                : $"{result.Missing} of {report.Pieces} planned pieces are missing.");

            Crossings(entities, edges, ours, result);
            Tunnels(entities, edges, ours, plan, result);
            // A city road merged with our first piece runs on into the leg as before: its far node is the city's own, so only our
            // own edges' nodes are looked at; where the game cut a merged edge in two, the merged half isn't a road met at grade.
            AtGrade(entities, edges, new HashSet<Entity>(report.Edges), ours, plan, ends, result);
            Ways(entities, edges, plan, ends, endClasses, result);
            Structures(entities, ours, result);
            foreach (var gone in report.CityRoadsGone) result.Lines.Add("A city road changed: " + gone + ".");
            return result;
        }

        private static void Crossings(EntityManager entities, List<Entity> edges, HashSet<Entity> ours, Result result)
        {
            var roads = new List<BuildChecks.Road>();
            foreach (var edge in edges)
            {
                var curve = entities.GetComponentData<Curve>(edge).m_Bezier;
                var ends = entities.GetComponentData<Edge>(edge);
                var prefab = entities.GetComponentData<PrefabRef>(edge).m_Prefab;
                int steps = math.clamp((int)math.ceil(MathUtils.Length(curve) / 4f), 2, 64);
                var line = new float3[steps + 1];
                for (int step = 0; step <= steps; step++) line[step] = MathUtils.Position(curve, step / (float)steps);
                roads.Add(new BuildChecks.Road
                {
                    Id = roads.Count, Line = line, StartNode = SiteSnapshot.Pack(ends.m_Start), EndNode = SiteSnapshot.Pack(ends.m_End), Ours = ours.Contains(edge),
                    Highway = entities.HasComponent<RoadData>(prefab) && (entities.GetComponentData<RoadData>(prefab).m_Flags & Game.Prefabs.RoadFlags.UseHighwayRules) != 0,
                    Track = entities.HasComponent<TrackData>(prefab), Path = entities.HasComponent<PathwayData>(prefab),
                    Tunnel = (General(entities, edge) & CompositionFlags.General.Tunnel) != 0, Raised = (General(entities, edge) & CompositionFlags.General.Elevated) != 0,
                });
            }
            var crossings = BuildChecks.Crossings(roads);
            result.Crossings = crossings.Count;
            var low = new List<string>();
            foreach (var crossing in crossings)
            {
                result.Lowest = math.min(result.Lowest, crossing.Clearance);
                // Half a decimetre for the game's own rounding of heights.
                if (crossing.Clearance >= crossing.Needed - 0.05f) continue;
                result.LowCrossings++;
                low.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.0} m at ({1:0}, {2:0}), needs {3:0.0} m", crossing.Clearance, crossing.At.x, crossing.At.z, crossing.Needed));
            }
            if (crossings.Count == 0) result.Lines.Add("No road crosses another.");
            else if (low.Count == 0)
                result.Lines.Add(string.Format(CultureInfo.InvariantCulture, "{0}: every one clear, the lowest {1:0.0} m deck to deck.", BuildChecks.Words(crossings.Count, "crossing"), result.Lowest));
            else result.Lines.Add($"{BuildChecks.Words(low.Count, "crossing")} too low: {string.Join("; ", low)}.");
        }

        /// <summary>The game's own composition of an edge (Tunnel, Elevated...); none when it has no composition yet.</summary>
        private static CompositionFlags.General General(EntityManager entities, Entity edge)
        {
            if (!entities.HasComponent<Composition>(edge)) return 0;
            var composition = entities.GetComponentData<Composition>(edge).m_Edge;
            return entities.HasComponent<NetCompositionData>(composition) ? entities.GetComponentData<NetCompositionData>(composition).m_Flags.m_General : 0;
        }

        /// <summary>
        /// Every planned tunnel piece came out as one of the game's tunnels where it is deepest: the game picks the composition from
        /// the ground it finds over the piece (GAME-FACTS 10), so a tunnel built as a cutting means the ground over it isn't
        /// what the plan expects.
        /// </summary>
        private static void Tunnels(EntityManager entities, List<Entity> edges, HashSet<Entity> ours, InterchangePlan plan, Result result)
        {
            var wrong = new List<string>();
            foreach (var piece in plan.Pieces)
            {
                if (piece.Structure != Structure.Tunnel) continue;
                result.Tunnels++;
                // Where the piece is deepest: the end further down, a little in from it (the other end may sit at a portal).
                float3 at = BuildChecks.Bezier(piece.Start, piece.StartControl, piece.EndControl, piece.End, piece.StartElevation <= piece.EndElevation ? 0.25f : 0.75f);
                Entity nearest = Entity.Null;
                float best = 4f;
                foreach (var edge in edges)
                {
                    if (!ours.Contains(edge)) continue;
                    var curve = entities.GetComponentData<Curve>(edge).m_Bezier;
                    float distance = MathUtils.Distance(curve.xz, at.xz, out float t);
                    if (distance >= best || math.abs(MathUtils.Position(curve, t).y - at.y) > 3f) continue;
                    best = distance;
                    nearest = edge;
                }
                if (nearest != Entity.Null && (General(entities, nearest) & CompositionFlags.General.Tunnel) != 0) continue;
                result.NotTunnels++;
                if (wrong.Count < 6) wrong.Add(string.Format(CultureInfo.InvariantCulture, "({0:0}, {1:0})", at.x, at.z));
            }
            if (result.Tunnels == 0) return;
            result.Lines.Add(result.NotTunnels == 0 ? $"{BuildChecks.Words(result.Tunnels, "tunnel piece")}, every one built as a tunnel."
                : $"{result.NotTunnels} of {BuildChecks.Words(result.Tunnels, "tunnel piece")} not built as a tunnel: {string.Join(", ", wrong)}.");
        }

        /// <summary>
        /// A junction the plan didn't ask for: a node where three or more roads meet, or where one of ours meets a city road,
        /// with no planned joint there.
        /// </summary>
        private static void AtGrade(EntityManager entities, List<Entity> edges, HashSet<Entity> ours, HashSet<Entity> oursOrMerged, InterchangePlan plan, OpenEnd[] ends, Result result)
        {
            var nodes = new HashSet<Entity>();
            foreach (var edge in edges)
            {
                if (!ours.Contains(edge)) continue;
                var pair = entities.GetComponentData<Edge>(edge);
                nodes.Add(pair.m_Start);
                nodes.Add(pair.m_End);
            }
            var places = new List<string>();
            foreach (var node in nodes)
            {
                if (!entities.Exists(node) || !entities.HasBuffer<ConnectedEdge>(node)) continue;
                int count = 0, city = 0;
                foreach (var connected in entities.GetBuffer<ConnectedEdge>(node, true))
                {
                    if (entities.HasComponent<Deleted>(connected.m_Edge)) continue;
                    count++;
                    if (!oursOrMerged.Contains(connected.m_Edge)) city++;
                }
                if (count < 3 && city == 0) continue;
                float3 at = entities.GetComponentData<Node>(node).m_Position;
                bool planned = false;
                foreach (var joint in plan.Joints) planned |= math.distance(joint.Position.xz, at.xz) <= JointReach;
                // A wide road's junction settles further from its end (8 m on a Large Road, the fourth build run).
                foreach (var end in ends) planned |= math.distance(end.Position.xz, at.xz) <= math.max(JointReach, end.Width * 0.5f);
                if (planned) continue;
                result.AtGrade++;
                places.Add(string.Format(CultureInfo.InvariantCulture, "({0:0}, {1:0})", at.x, at.z));
            }
            result.Lines.Add(places.Count == 0 ? "No road was joined at grade where it should cross."
                : $"Joined at grade where the plan crosses: {string.Join(", ", places)}.");
        }

        // Bike: a lane for bicycles alone (a bike path's own; every road's car lanes let bicycles share them, GAME-FACTS 10).
        private enum LaneKind { Car, Track, Pedestrian, Bike }

        private static LaneKind KindOf(string endClass) =>
            endClass == "Train" || endClass == "Tram" || endClass == "Subway" ? LaneKind.Track : endClass == "Path" || endClass == "BikePath" ? LaneKind.Pedestrian : LaneKind.Car;

        /// <summary>
        /// Every designed way through, followed on the game's own lane graph from the end it arrives at to the end it leaves by:
        /// car lanes for roads (one way, as they run), track lanes for tracks and pedestrian lanes for paths (both ways).
        /// </summary>
        private static void Ways(EntityManager entities, List<Entity> edges, InterchangePlan plan, OpenEnd[] ends, string[] endClasses, Result result)
        {
            var graph = new BuildChecks.LaneGraph();
            var keys = new Dictionary<PathNode, long>();
            // The game links lanes where one's end path point is the next one's start (Game.Net.Lane), exactly.
            long Key(PathNode node)
            {
                if (!keys.TryGetValue(node, out long key)) keys[node] = key = keys.Count;
                return key;
            }
            var laneOf = new Dictionary<Entity, (LaneKind Kind, int Forward, int Back)>();
            var owners = new HashSet<Entity>();
            foreach (var edge in edges)
            {
                owners.Add(edge);
                var pair = entities.GetComponentData<Edge>(edge);
                owners.Add(pair.m_Start);
                owners.Add(pair.m_End);
            }
            foreach (var owner in owners)
            {
                if (!entities.Exists(owner) || !entities.HasBuffer<Game.Net.SubLane>(owner)) continue;
                foreach (var subLane in entities.GetBuffer<Game.Net.SubLane>(owner, true))
                {
                    var lane = subLane.m_SubLane;
                    if (!entities.HasComponent<Lane>(lane)) continue;
                    var data = entities.GetComponentData<Lane>(lane);
                    if ((subLane.m_PathMethods & PathMethod.Road) != 0 && entities.HasComponent<Game.Net.CarLane>(lane))
                        laneOf[lane] = (LaneKind.Car, graph.Add(Key(data.m_StartNode), Key(data.m_EndNode)), -1);
                    else if ((subLane.m_PathMethods & PathMethod.Bicycle) != 0 && entities.HasComponent<Game.Net.CarLane>(lane))
                        laneOf[lane] = (LaneKind.Bike, graph.Add(Key(data.m_StartNode), Key(data.m_EndNode)), -1);
                    else if (entities.HasComponent<Game.Net.TrackLane>(lane) || entities.HasComponent<Game.Net.PedestrianLane>(lane))
                        laneOf[lane] = (entities.HasComponent<Game.Net.TrackLane>(lane) ? LaneKind.Track : LaneKind.Pedestrian,
                            graph.Add(Key(data.m_StartNode), Key(data.m_EndNode)), graph.Add(Key(data.m_EndNode), Key(data.m_StartNode)));
                }
            }

            var entryLanes = new List<int>[ends.Length];
            var exitLanes = new HashSet<int>[ends.Length];
            for (int index = 0; index < ends.Length; index++)
            {
                entryLanes[index] = new List<int>();
                exitLanes[index] = new HashSet<int>();
                var end = ends[index];
                string endClass = endClasses != null && index < endClasses.Length ? endClasses[index] : "";
                var kind = KindOf(endClass);
                // A bike path is ridden on its bicycle lanes, one way each (a 'TwoWayBikePath' has no other): the first build of a
                // bike path's underpass read its ways as cut off, its bicycle lanes being in no kind (run 20261130-113408).
                bool bikes = endClass == "BikePath";
                float2 heading = math.normalizesafe(end.Direction.xz);
                float2 back = end.Position.xz - heading * BackFromEnd;
                foreach (var edge in edges)
                {
                    var curve = entities.GetComponentData<Curve>(edge).m_Bezier;
                    if (MathUtils.Distance(curve.xz, back, out _) > end.Width * 0.5f + 2f || !entities.HasBuffer<Game.Net.SubLane>(edge)) continue;
                    foreach (var subLane in entities.GetBuffer<Game.Net.SubLane>(edge, true))
                    {
                        if (!laneOf.TryGetValue(subLane.m_SubLane, out var lane) || (lane.Kind != kind && !(bikes && lane.Kind == LaneKind.Bike))) continue;
                        var laneCurve = entities.GetComponentData<Curve>(subLane.m_SubLane).m_Bezier;
                        if (MathUtils.Distance(laneCurve.xz, back, out float t) > end.Width * 0.5f + 1f) continue;
                        if (lane.Kind != LaneKind.Car && lane.Kind != LaneKind.Bike)
                        {
                            // Both ways: a track or path end is entered and left by the same lanes.
                            entryLanes[index].Add(lane.Forward);
                            entryLanes[index].Add(lane.Back);
                            exitLanes[index].Add(lane.Forward);
                            exitLanes[index].Add(lane.Back);
                            continue;
                        }
                        float along = math.dot(math.normalizesafe(MathUtils.Tangent(laneCurve, t).xz), heading);
                        if (along > 0.3f) entryLanes[index].Add(lane.Forward);
                        else if (along < -0.3f) exitLanes[index].Add(lane.Forward);
                    }
                }
            }
            var failed = new List<string>();
            foreach (var movement in plan.Movements)
            {
                result.Movements++;
                if (movement.From < ends.Length && movement.To < ends.Length && graph.Reaches(entryLanes[movement.From], exitLanes[movement.To])) continue;
                result.Unreachable++;
                if (failed.Count < 6)
                {
                    var from = ends[math.min(movement.From, ends.Length - 1)].Position;
                    var to = ends[math.min(movement.To, ends.Length - 1)].Position;
                    failed.Add(string.Format(CultureInfo.InvariantCulture, "from ({0:0}, {1:0}) to ({2:0}, {3:0})", from.x, from.z, to.x, to.z));
                }
            }
            result.Lines.Add(result.Unreachable == 0 ? $"All {BuildChecks.Words(result.Movements, "way")} through can be driven."
                : $"{result.Unreachable} of {BuildChecks.Words(result.Movements, "way")} through can't be driven: {string.Join("; ", failed)}.");

            // Every pair of ends of one kind, designed or not (two halves of one road left out): what the player expects of one
            // interchange is that any end reaches any other it could.
            for (int from = 0; from < ends.Length; from++)
                for (int to = 0; to < ends.Length; to++)
                {
                    if (from == to || entryLanes[from].Count == 0 || exitLanes[to].Count == 0) continue;
                    string fromClass = endClasses != null && from < endClasses.Length ? endClasses[from] : "";
                    string toClass = endClasses != null && to < endClasses.Length ? endClasses[to] : "";
                    if (!Compatible(fromClass, toClass) || SameRoad(ends[from], ends[to])) continue;
                    result.Pairs++;
                    if (graph.Reaches(entryLanes[from], exitLanes[to])) result.PairsLinked++;
                }
            if (result.Pairs > result.Movements)
                result.Lines.Add($"{result.PairsLinked} of {result.Pairs} pairs of ends of one kind are linked.");
        }

        private static bool Compatible(string a, string b)
        {
            var kindA = KindOf(a);
            if (kindA != KindOf(b)) return false;
            return kindA != LaneKind.Track || a == b;
        }

        /// <summary>The two halves of one divided road (side by side, pointing the same way): not a way through.</summary>
        private static bool SameRoad(OpenEnd a, OpenEnd b) =>
            math.dot(math.normalizesafe(a.Direction.xz), math.normalizesafe(b.Direction.xz)) > 0.9f && math.distance(a.Position.xz, b.Position.xz) < (a.Width + b.Width) * 1.5f + 40f;

        /// <summary>How many separate pieces the build's own edges make, joined where they share a node.</summary>
        private static void Structures(EntityManager entities, HashSet<Entity> ours, Result result)
        {
            var parent = new Dictionary<Entity, Entity>();
            Entity Find(Entity node)
            {
                while (parent.TryGetValue(node, out var up) && up != node) node = up;
                return node;
            }
            foreach (var edge in ours)
            {
                if (!entities.Exists(edge) || !entities.HasComponent<Edge>(edge)) continue;
                var pair = entities.GetComponentData<Edge>(edge);
                if (!parent.ContainsKey(pair.m_Start)) parent[pair.m_Start] = pair.m_Start;
                if (!parent.ContainsKey(pair.m_End)) parent[pair.m_End] = pair.m_End;
                parent[Find(pair.m_Start)] = Find(pair.m_End);
            }
            var roots = new HashSet<Entity>();
            foreach (var node in parent.Keys) roots.Add(Find(node));
            result.Structures = roots.Count;
            if (roots.Count > 1) result.Lines.Add($"The build is {roots.Count} separate pieces, not one structure.");
        }
    }
}
