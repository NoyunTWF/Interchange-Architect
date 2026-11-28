// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
// The snapshot idea (copy what the planner needs into plain data on the main thread, with a fingerprint to notice changes
// before a build) follows Stepped Streets' SiteSnapshot, itself adapted from Placemaker's SiteCapture.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.City;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using InterchangeArchitect.Core;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace InterchangeArchitect.Tool
{
    /// <summary>
    /// The roads of the drawn area, copied on the main thread: ECS and the terrain are main-thread only, and the planner runs on
    /// a worker. Immutable once taken.
    /// </summary>
    internal sealed class SiteSnapshot
    {
        public readonly OpenEnd[] Ends;
        public readonly bool LeftHandTraffic;

        /// <summary>Road edges reaching into the area's box.</summary>
        public readonly int RoadEdges;

        /// <summary>Changes when a road reaching into the area is added, removed, moved or replaced.</summary>
        public readonly long Fingerprint;

        private SiteSnapshot(EntityManager entities, World world, float2[] boundary)
        {
            SiteGeometry.Bounds(boundary, out var low, out var high);
            var prefabs = world.GetOrCreateSystemManaged<PrefabSystem>();
            var heights = world.GetOrCreateSystemManaged<TerrainSystem>().GetHeightData();
            LeftHandTraffic = world.GetOrCreateSystemManaged<CityConfigurationSystem>().leftHandTraffic;
            var ends = new List<OpenEnd>();
            long fingerprint = 17;
            // A building's own roads (an Owner) belong to the building, not to the network the player drew.
            using (var query = entities.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Road>(), ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(),
                    ComponentType.ReadOnly<Composition>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Owner>() },
            }))
            using (var edges = query.ToEntityArray(Allocator.Temp))
                foreach (var edge in edges)
                {
                    var curve = entities.GetComponentData<Curve>(edge).m_Bezier;
                    var box = MathUtils.Bounds(curve);
                    if (math.any(box.max.xz < low) || math.any(box.min.xz > high)) continue;
                    RoadEdges++;
                    // A sum, so the order the game lists its edges in doesn't change it.
                    fingerprint += math.hash(new int4((int2)math.round(curve.a.xz), (int2)math.round(curve.d.xz)))
                        + (long)math.hash(new int2(edge.Index, edge.Version)) * 31;
                    var nodes = entities.GetComponentData<Edge>(edge);
                    foreach (bool atStart in new[] { true, false })
                    {
                        var end = OpenEndAt(entities, prefabs, ref heights, boundary, edge, curve, atStart ? nodes.m_Start : nodes.m_End, atStart);
                        if (end != null) ends.Add(end);
                    }
                }
            // By place, so the planner sees the same list whatever order the game keeps its entities in.
            ends.Sort((first, second) => first.Position.x != second.Position.x ? first.Position.x.CompareTo(second.Position.x)
                : first.Position.z.CompareTo(second.Position.z));
            Ends = ends.ToArray();
            Fingerprint = fingerprint;
        }

        internal static SiteSnapshot Capture(EntityManager entities, World world, float2[] boundary)
        {
            try { return new SiteSnapshot(entities, world, boundary); }
            catch (Exception exception)
            {
                Mod.Logger.Error(exception, "Interchange Architect: taking the site snapshot failed");
                throw;
            }
        }

        /// <summary>The edge's end at this node when nothing else joins it there and it lies in the area; otherwise null.</summary>
        private static OpenEnd OpenEndAt(EntityManager entities, PrefabSystem prefabs, ref TerrainHeightData heights, float2[] boundary,
            Entity edge, Bezier4x3 curve, Entity node, bool atStart)
        {
            // An outside connection is the map's own way off the edge of the map, never a gap to fill.
            if (!entities.HasBuffer<ConnectedEdge>(node) || entities.HasComponent<Game.Net.OutsideConnection>(node)) return null;
            foreach (var connected in entities.GetBuffer<ConnectedEdge>(node, true))
                if (connected.m_Edge != edge && !entities.HasComponent<Temp>(connected.m_Edge) && !entities.HasComponent<Deleted>(connected.m_Edge)) return null;
            float3 position = entities.GetComponentData<Node>(node).m_Position;
            if (!SiteGeometry.Contains(boundary, position.xz)) return null;

            var end = new OpenEnd
            {
                Node = Pack(node),
                Edge = Pack(edge),
                Position = position,
                // Out of the road, into the gap.
                Direction = math.normalizesafe(atStart ? -MathUtils.StartTangent(curve) : MathUtils.EndTangent(curve), new float3(1f, 0f, 0f)),
                Elevation = entities.HasComponent<Elevation>(node) ? math.csum(entities.GetComponentData<Elevation>(node).m_Elevation) * 0.5f : 0f,
            };
            float ground = TerrainUtils.SampleHeight(ref heights, position);
            end.HeightAboveGround = math.isfinite(ground) ? position.y - ground : 0f;
            var prefabRef = entities.GetComponentData<PrefabRef>(edge);
            if (prefabs.TryGetPrefab<PrefabBase>(prefabRef, out var prefab) && prefab != null) end.Prefab = prefab.name ?? "";
            end.Highway = entities.HasComponent<RoadData>(prefabRef.m_Prefab)
                && (entities.GetComponentData<RoadData>(prefabRef.m_Prefab).m_Flags & Game.Prefabs.RoadFlags.UseHighwayRules) != 0;
            var composition = entities.GetComponentData<Composition>(edge).m_Edge;
            if (entities.HasComponent<NetCompositionData>(composition)) end.Width = entities.GetComponentData<NetCompositionData>(composition).m_Width;
            CountLanes(entities, edge, curve, position, end);
            return end;
        }

        /// <summary>
        /// The edge's driving lanes, each by which way it runs: a lane's curve runs the way its traffic goes, so one that finishes
        /// at the end brings traffic in and one that starts there takes it away. Read from the lanes the game built rather than
        /// the prefab, so no rule of our own about lane order, left-hand traffic or Road Builder's lanes can get it wrong. A
        /// master lane only stands for the lanes of its group, so it isn't counted, and a lane is counted once per place across
        /// the road: the game cuts a long edge's lanes into pieces along it (two 80 m sub-lanes for each lane of a 160 m edge in
        /// the test city, 27 November 2026), and a lane is the same lane in every piece.
        /// </summary>
        private static void CountLanes(EntityManager entities, Entity edge, Bezier4x3 edgeCurve, float3 position, OpenEnd end)
        {
            if (!entities.HasBuffer<Game.Net.SubLane>(edge)) return;
            var seen = new HashSet<(bool In, int Across)>();
            foreach (var subLane in entities.GetBuffer<Game.Net.SubLane>(edge, true))
            {
                var lane = subLane.m_SubLane;
                if (!DrivingLane(entities, subLane)) continue;
                var curve = entities.GetComponentData<Curve>(lane).m_Bezier;
                bool arrives = math.distancesq(curve.d, position) < math.distancesq(curve.a, position);
                if (!seen.Add((arrives, (int)math.round(Across(edgeCurve, MathUtils.Position(curve, 0.5f)) * 2f)))) continue;
                if (arrives) end.LanesIn++;
                else end.LanesOut++;
            }
        }

        internal static bool DrivingLane(EntityManager entities, Game.Net.SubLane subLane)
        {
            var lane = subLane.m_SubLane;
            if ((subLane.m_PathMethods & Game.Pathfind.PathMethod.Road) == 0) return false;
            if (!entities.HasComponent<Game.Net.CarLane>(lane) || entities.HasComponent<MasterLane>(lane) || !entities.HasComponent<Curve>(lane)) return false;
            return (entities.GetComponentData<Game.Net.CarLane>(lane).m_Flags & (CarLaneFlags.Unsafe | CarLaneFlags.SideConnection)) == 0;
        }

        /// <summary>How far a point lies to the right of the edge's centre line, in metres, where the edge passes nearest to it.</summary>
        internal static float Across(Bezier4x3 edgeCurve, float3 point)
        {
            MathUtils.Distance(edgeCurve.xz, point.xz, out float t);
            float2 along = math.normalizesafe(MathUtils.Tangent(edgeCurve, t).xz);
            return math.dot(point.xz - MathUtils.Position(edgeCurve, t).xz, new float2(along.y, -along.x));
        }

        public static long Pack(Entity entity) => ((long)entity.Version << 32) | (uint)entity.Index;

        public static Entity Unpack(long id) => new Entity { Index = (int)(id & 0xFFFFFFFF), Version = (int)(id >> 32) };
    }
}
