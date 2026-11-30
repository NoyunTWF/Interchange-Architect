// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
// The snapshot idea (copy what the planner needs into plain data on the main thread, with a fingerprint to notice changes
// before a build) follows Stepped Streets' SiteSnapshot, itself adapted from Placemaker's SiteCapture.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Colossal.Mathematics;
using Game.City;
using Game.Common;
using Game.Net;
using Transform = Game.Objects.Transform;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using InterchangeArchitect.Build;
using InterchangeArchitect.Core;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace InterchangeArchitect.Tool
{
    /// <summary>
    /// The roads, ground and obstacles of the drawn area, copied on the main thread: ECS and the terrain are main-thread only,
    /// and the planner runs on a worker. Immutable once taken.
    /// </summary>
    internal sealed class SiteSnapshot
    {
        // The planner grades up to its corridors' banks and keeps ramps clear of what stands just outside the area.
        private const float Margin = 150f;
        // The planner grades on a 4 m grid; the same grid here keeps its "original" ground the game's own.
        private const float GroundCell = 4f;
        private const int MostGroundSamples = 300000;
        private const float WaterCell = 16f;

        // The planner's class of an end or an obstacle (LegClass), by reflection: tracks and paths go to the planner only once it
        // has the field to tell them apart, and a plan made before then sees roads alone.
        private static readonly FieldInfo EndClass = typeof(OpenEnd).GetField("Class");
        private static readonly FieldInfo ObstacleClass = typeof(Obstacle).GetField("Class");

        public readonly OpenEnd[] Ends;

        /// <summary>Each end's road prefab entity, by index: what a build uses, since Road Builder renames its roads on edit.</summary>
        public readonly Entity[] EndPrefabs;

        /// <summary>Each end's class by index, the planner's LegClass names: Highway, Arterial, Local, BusRoad, BikeRoad, Path, BikePath, Train, Tram, Subway.</summary>
        public readonly string[] EndClasses;

        public readonly bool LeftHandTraffic;
        public readonly HeightGrid Terrain;
        public readonly Obstacle[] Obstacles;

        /// <summary>Road edges reaching into the area's box.</summary>
        public readonly int RoadEdges;

        /// <summary>Open ends whose node carries the Traffic mod's own lane connections or priorities, which a join resets.</summary>
        public readonly int CustomisedEnds;

        /// <summary>Each road's last stretch inside the area that a build may take up for room (its end's Back), by end.</summary>
        public readonly LastStretch[] Stretches;

        /// <summary>Nodes on those stretches that carry the Traffic mod's own lane connections or priorities.</summary>
        public readonly int CustomisedStretchNodes;

        /// <summary>Changes when a road reaching into the area is added, removed, moved, replaced or changes prefab.</summary>
        public readonly long Fingerprint;

        private SiteSnapshot(EntityManager entities, World world, float2[] boundary, IReadOnlyList<float3> only)
        {
            SiteGeometry.Bounds(boundary, out var low, out var high);
            var prefabs = world.GetOrCreateSystemManaged<PrefabSystem>();
            var heights = world.GetOrCreateSystemManaged<TerrainSystem>().GetHeightData();
            LeftHandTraffic = world.GetOrCreateSystemManaged<CityConfigurationSystem>().leftHandTraffic;
            var ends = new List<(OpenEnd End, Entity Prefab, string Class)>();
            var nets = new List<(Entity Edge, Bezier4x3 Curve, string Class)>();
            long fingerprint = 17;
            // A building's own roads (an Owner) belong to the building, not to the network the player drew. Roads, tracks and paths.
            using (var query = entities.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<Composition>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Owner>() },
            }))
            using (var edges = query.ToEntityArray(Allocator.Temp))
                foreach (var edge in edges)
                {
                    var curve = entities.GetComponentData<Curve>(edge).m_Bezier;
                    var box = MathUtils.Bounds(curve);
                    if (math.any(box.max.xz < low - Margin) || math.any(box.min.xz > high + Margin)) continue;
                    var prefabRef = entities.GetComponentData<PrefabRef>(edge);
                    if (!NetClasses.Readable(entities, edge, prefabRef.m_Prefab)) continue;
                    string netClass = NetClasses.Of(entities, edge, prefabRef.m_Prefab);
                    nets.Add((edge, curve, netClass));
                    if (math.any(box.max.xz < low) || math.any(box.min.xz > high)) continue;
                    RoadEdges++;
                    // A sum, so the order the game lists its edges in doesn't change it; the prefab, because Road Builder can
                    // swap a road's prefab under the same edge.
                    fingerprint += math.hash(new int4((int2)math.round(curve.a.xz), (int2)math.round(curve.d.xz)))
                        + (long)math.hash(new int2(edge.Index, edge.Version)) * 31 + (long)math.hash(new int2(prefabRef.m_Prefab.Index, prefabRef.m_Prefab.Version)) * 7;
                    // Track and path ends only once the planner can tell them from roads.
                    if (EndClass == null && !entities.HasComponent<Road>(edge)) continue;
                    var nodes = entities.GetComponentData<Edge>(edge);
                    foreach (bool atStart in new[] { true, false })
                    {
                        var end = OpenEndAt(entities, prefabs, ref heights, boundary, edge, curve, atStart ? nodes.m_Start : nodes.m_End, atStart, only);
                        if (end == null || (only != null && !Picked(only, end.Position))) continue;
                        SetClass(EndClass, end, netClass);
                        ends.Add((end, prefabRef.m_Prefab, netClass));
                    }
                }
            // By place, so the planner sees the same list whatever order the game keeps its entities in.
            ends.Sort((first, second) => first.End.Position.x != second.End.Position.x ? first.End.Position.x.CompareTo(second.End.Position.x)
                : first.End.Position.z.CompareTo(second.End.Position.z));
            Ends = new OpenEnd[ends.Count];
            EndPrefabs = new Entity[ends.Count];
            EndClasses = new string[ends.Count];
            for (int index = 0; index < ends.Count; index++) { Ends[index] = ends[index].End; EndPrefabs[index] = ends[index].Prefab; EndClasses[index] = ends[index].Class; }
            CustomisedEnds = TrafficModCheck.CustomisedNodes(entities, Ends);
            var names = world.GetOrCreateSystemManaged<Game.UI.NameSystem>();
            string Name(Entity edge)
            {
                try
                {
                    if (entities.HasComponent<Aggregated>(edge))
                    {
                        string label = names.GetRenderedLabelName(entities.GetComponentData<Aggregated>(edge).m_Aggregate);
                        if (!string.IsNullOrEmpty(label)) return label;
                    }
                }
                catch (Exception) { }
                return prefabs.TryGetPrefab<PrefabBase>(entities.GetComponentData<PrefabRef>(edge), out var prefab) && prefab != null ? prefab.name : "the road";
            }
            var stretches = new List<LastStretch>();
            for (int index = 0; index < Ends.Length; index++)
            {
                var stretch = LastStretch.Walk(entities, ref heights, boundary, Ends[index], index, Name);
                if (stretch == null) continue;
                Ends[index].Back = stretch.Back;
                stretches.Add(stretch);
            }
            Stretches = stretches.ToArray();
            // The stretches too: zoning painted or a stop placed on one after the preview stops its walk earlier, and the plan's
            // roads start from where it stopped.
            foreach (var stretch in Stretches)
                fingerprint += SiteGeometry.StretchPrint(stretch.End, stretch.Edges.Select(old => (old.Edge.Index, old.Edge.Version)), stretch.Back.Position);
            Fingerprint = fingerprint;
            CustomisedStretchNodes = TrafficModCheck.CustomisedNodes(entities, stretches.SelectMany(stretch => stretch.Nodes()).Distinct());

            Terrain = Ground(ref heights, low - Margin, high + Margin);
            var obstacles = new List<Obstacle>();
            RoadObstacles(entities, nets, obstacles);
            Buildings(entities, low - Margin, high + Margin, obstacles);
            Water(world, low - Margin, high + Margin, obstacles);
            Obstacles = obstacles.ToArray();
        }

        /// <summary>The site inside the boundary; with <paramref name="only"/>, only the open ends at those places (the ends the player picked).</summary>
        internal static SiteSnapshot Capture(EntityManager entities, World world, float2[] boundary, IReadOnlyList<float3> only = null)
        {
            try { return new SiteSnapshot(entities, world, boundary, only); }
            catch (Exception exception)
            {
                Mod.Logger.Error(exception, "Interchange Architect: taking the site snapshot failed");
                throw;
            }
        }

        // A picked end is known by its place: a build or a removal renews the game's entities but puts the ends back where they were.
        internal static bool Picked(IReadOnlyList<float3> picked, float3 position)
        {
            foreach (var at in picked) if (math.distancesq(at.xz, position.xz) < 4f) return true;
            return false;
        }

        /// <summary>
        /// The edge's end at this node when nothing else joins it there and it lies in the area, or one road of a picked junction
        /// (three roads or more meeting at one node) that the interchange replaces; otherwise null.
        /// </summary>
        private static OpenEnd OpenEndAt(EntityManager entities, PrefabSystem prefabs, ref TerrainHeightData heights, float2[] boundary,
            Entity edge, Bezier4x3 curve, Entity node, bool atStart, IReadOnlyList<float3> only)
        {
            // An outside connection is the map's own way off the edge of the map, never a gap to fill.
            if (!entities.HasBuffer<ConnectedEdge>(node) || entities.HasComponent<Game.Net.OutsideConnection>(node)) return null;
            int others = 0;
            foreach (var connected in entities.GetBuffer<ConnectedEdge>(node, true))
                if (connected.m_Edge != edge && !entities.HasComponent<Temp>(connected.m_Edge) && !entities.HasComponent<Deleted>(connected.m_Edge)) others++;
            float3 position = entities.GetComponentData<Node>(node).m_Position;
            bool arm = others >= 2 && only != null && Picked(only, position);
            if (others > 0 && !arm) return null;
            if (!SiteGeometry.Contains(boundary, position.xz)) return null;

            var end = new OpenEnd
            {
                Node = Pack(node),
                Edge = Pack(edge),
                EdgeLength = MathUtils.Length(curve),
                Position = position,
                // Out of the road, into the gap.
                Direction = math.normalizesafe(atStart ? -MathUtils.StartTangent(curve) : MathUtils.EndTangent(curve), new float3(1f, 0f, 0f)),
                Elevation = entities.HasComponent<Elevation>(node) ? math.csum(entities.GetComponentData<Elevation>(node).m_Elevation) * 0.5f : 0f,
                AtJunction = arm,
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

        // ── ground and obstacles ──

        private static HeightGrid Ground(ref TerrainHeightData heights, float2 low, float2 high)
        {
            float cell = GroundCell;
            while ((math.ceil((high.x - low.x) / cell) + 1) * (math.ceil((high.y - low.y) / cell) + 1) > MostGroundSamples) cell *= 1.25f;
            var grid = new HeightGrid
            {
                Origin = low, Cell = cell,
                Columns = (int)math.ceil((high.x - low.x) / cell) + 1,
                Rows = (int)math.ceil((high.y - low.y) / cell) + 1,
            };
            grid.Heights = new float[grid.Columns * grid.Rows];
            for (int row = 0; row < grid.Rows; row++)
                for (int column = 0; column < grid.Columns; column++)
                {
                    float2 point = low + new float2(column, row) * cell;
                    float height = TerrainUtils.SampleHeight(ref heights, new float3(point.x, 0f, point.y));
                    grid.Heights[row * grid.Columns + column] = math.isfinite(height) ? height : 0f;
                }
            return grid;
        }

        /// <summary>
        /// Every road, track and path round the area but the open ends' own (followed out from each end until they leave the box
        /// or branch): the planner crosses the others only by bridge.
        /// </summary>
        private void RoadObstacles(EntityManager entities, List<(Entity Edge, Bezier4x3 Curve, string Class)> nets, List<Obstacle> obstacles)
        {
            var own = new HashSet<Entity>();
            var inBox = new HashSet<Entity>();
            foreach (var net in nets) inBox.Add(net.Edge);
            foreach (var end in Ends)
            {
                var edge = Unpack(end.Edge);
                var node = Unpack(end.Node);
                while (edge != Entity.Null && inBox.Contains(edge) && own.Add(edge))
                {
                    var ends = entities.GetComponentData<Edge>(edge);
                    node = ends.m_Start == node ? ends.m_End : ends.m_Start;
                    var next = Entity.Null;
                    int others = 0;
                    if (entities.HasBuffer<ConnectedEdge>(node))
                        foreach (var connected in entities.GetBuffer<ConnectedEdge>(node, true))
                            if (connected.m_Edge != edge) { others++; next = connected.m_Edge; }
                    edge = others == 1 ? next : Entity.Null;
                }
            }
            foreach (var (edge, curve, netClass) in nets)
            {
                if (own.Contains(edge)) continue;
                bool track = netClass == "Train" || netClass == "Tram" || netClass == "Subway";
                var obstacle = Line(entities, edge, curve, track ? ObstacleKind.Rail : ObstacleKind.Road);
                SetClass(ObstacleClass, obstacle, netClass);
                obstacles.Add(obstacle);
            }
        }

        private static void SetClass(FieldInfo field, object target, string name)
        {
            if (field == null || !field.FieldType.IsEnum) return;
            try { field.SetValue(target, Enum.Parse(field.FieldType, name)); }
            catch (ArgumentException) { }
        }

        private static Obstacle Line(EntityManager entities, Entity edge, Bezier4x3 curve, ObstacleKind kind)
        {
            int steps = math.clamp((int)math.ceil(MathUtils.Length(curve) / 8f), 2, 32);
            var points = new float3[steps + 1];
            for (int step = 0; step <= steps; step++) points[step] = MathUtils.Position(curve, step / (float)steps);
            var composition = entities.GetComponentData<Composition>(edge).m_Edge;
            float width = entities.HasComponent<NetCompositionData>(composition) ? entities.GetComponentData<NetCompositionData>(composition).m_Width : 8f;
            return new Obstacle { Kind = kind, Points = points, HalfWidth = width * 0.5f };
        }

        /// <summary>
        /// Buildings, and the map's other solid objects a road can't run through (ruins, rocks; not trees, which a road clears):
        /// the game refused a ramp through 'RuinsStoneCairns02' in the third build run, 27 November 2026.
        /// </summary>
        private static void Buildings(EntityManager entities, float2 low, float2 high, List<Obstacle> obstacles)
        {
            using (var query = entities.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Transform>(), ComponentType.ReadOnly<PrefabRef>() },
                Any = new[] { ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<Game.Objects.Static>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Owner>() },
            }))
            using (var buildings = query.ToEntityArray(Allocator.Temp))
                foreach (var building in buildings)
                {
                    var transform = entities.GetComponentData<Transform>(building);
                    if (math.any(transform.m_Position.xz < low) || math.any(transform.m_Position.xz > high)) continue;
                    var prefab = entities.GetComponentData<PrefabRef>(building).m_Prefab;
                    if (!entities.HasComponent<ObjectGeometryData>(prefab)) continue;
                    var geometry = entities.GetComponentData<ObjectGeometryData>(prefab);
                    bool isBuilding = entities.HasComponent<Game.Buildings.Building>(building);
                    if (!isBuilding && (geometry.m_Flags & (Game.Objects.GeometryFlags.Overridable | Game.Objects.GeometryFlags.Marker)) != 0) continue;
                    var bounds = geometry.m_Bounds;
                    var outline = new float3[4];
                    var corners = new[] { bounds.min.xz, new float2(bounds.max.x, bounds.min.z), bounds.max.xz, new float2(bounds.min.x, bounds.max.z) };
                    for (int index = 0; index < 4; index++)
                        outline[index] = transform.m_Position + math.rotate(transform.m_Rotation, new float3(corners[index].x, 0f, corners[index].y));
                    obstacles.Add(new Obstacle
                    {
                        Kind = ObstacleKind.Building, Points = outline,
                        Homes = entities.HasComponent<Game.Buildings.ResidentialProperty>(building),
                    });
                }
        }

        /// <summary>Water as strips of the cells it covers, merged along each row.</summary>
        private static void Water(World world, float2 low, float2 high, List<Obstacle> obstacles)
        {
            var water = world.GetOrCreateSystemManaged<WaterSystem>().GetSurfacesData(out var dependencies);
            dependencies.Complete();
            for (float z = low.y; z < high.y; z += WaterCell)
            {
                float start = float.NaN;
                for (float x = low.x; x <= high.x + WaterCell * 0.5f; x += WaterCell)
                {
                    bool wet = x <= high.x && WaterUtils.SampleDepth(ref water, new float3(x + WaterCell * 0.5f, 0f, z + WaterCell * 0.5f)) > 0.2f;
                    if (wet && float.IsNaN(start)) start = x;
                    if (wet || float.IsNaN(start)) continue;
                    obstacles.Add(new Obstacle
                    {
                        Kind = ObstacleKind.Water,
                        Points = new[] { new float3(start, 0f, z), new float3(x, 0f, z), new float3(x, 0f, z + WaterCell), new float3(start, 0f, z + WaterCell) },
                    });
                    start = float.NaN;
                }
            }
        }

        public static long Pack(Entity entity) => ((long)entity.Version << 32) | (uint)entity.Index;

        public static Entity Unpack(long id) => new Entity { Index = (int)(id & 0xFFFFFFFF), Version = (int)(id >> 32) };
    }
}
