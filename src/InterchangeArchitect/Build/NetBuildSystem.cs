// Placemaker — emitting CreationDefinitions for each plan element (GPL-3.0).
// Net courses follow ParkManager's CreateNetCourseDefinition and GridRoadGenerator's
// CreateGridDefinitions/MakeCoursePos (attach to an existing edge via m_Entity + m_SplitPosition,
// Upgraded composition flags on the definition). Credits: tomkpunkt, Ti4goc,
// KruemelGames (GPL-3.0).
// Adapted from Placemaker (jackwrichards, GPL-3.0). Modified by TevBenji, 2026-11: by way of Stepped Streets' NetBuildSystem
// (the build-tool cadence, the temporaries count before Apply) and Footbridge Builder's NetDefinitions (each end's own
// elevation, the forced-elevation flags, SubElevation so the game prices and charges the pieces); any road prefab by name,
// ends joined to existing nodes, no Apply at all when the game refuses a piece, and the built edges found by their ends.

using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using InterchangeArchitect.Core;
using InterchangeArchitect.Tool;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine.Scripting;

namespace InterchangeArchitect.Build
{
    public sealed class NetBuildReport
    {
        public int Pieces;
        public int Built;
        public int Refused;

        /// <summary>The game's own names and places for what it refused, e.g. "SteepSlope at (120, -40)"; empty when nothing was.</summary>
        public string Refusals = "";

        /// <summary>The edges found built, one per piece that was: what an undo removes.</summary>
        public readonly List<Entity> Edges = new List<Entity>();

        public string Summary = "";
    }

    /// <summary>
    /// Builds a list of road pieces through the game's own net pipeline: one CreationDefinition and NetCourse per piece, all in
    /// one frame, then Apply through the invisible build tool. Pieces that meet share a node because their ends are the very
    /// same point. When the game marks any temporary piece with an error, nothing is applied: half an interchange would leave
    /// traffic stuck at a dead end.
    /// </summary>
    public sealed partial class NetBuildSystem : GameSystemBase
    {
        private const int SettleFrames = 3;
        private const int MostWaitFrames = 90;
        private const int VerifyFrames = 30;
        // The game's own net tool forces nothing; a node this far up is clearly meant to stand in the air (Footbridge Builder).
        private const float RaisedElevation = 0.75f;
        // A built edge's ends sit where the piece's ends were planned; the game may round them slightly.
        private const float EndReach = 1f;

        private readonly List<Entity> _definitions = new List<Entity>();
        // What the build joins on purpose: the nodes and edges its pieces end on, and what touches them. The game may change these.
        private readonly HashSet<Entity> _joined = new HashSet<Entity>();
        private BuildToolSystem _tool;
        private TerrainSystem _terrain;
        private EntityQuery _temporaryEdges, _temporaries, _edges;
        private List<PlannedPiece> _pieces;
        private Action<NetBuildReport> _whenDone;
        private int _activationFrame, _emitFrame = -1, _applyFrame = -1, _clearFrame = -1, _lastTemporaryCount = -1, _stableSince, _refusedCount;
        private string _refusals = "", _clearReason = "";

        public bool Busy { get; private set; }

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            _tool = World.GetOrCreateSystemManaged<BuildToolSystem>();
            _terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            _temporaryEdges = GetEntityQuery(ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Temp>());
            _temporaries = GetEntityQuery(ComponentType.ReadOnly<Temp>());
            _edges = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
        }

        public void Begin(IReadOnlyList<PlannedPiece> pieces, Action<NetBuildReport> whenDone)
        {
            if (Busy) { Mod.Logger.Warn("Interchange Architect roads: Begin ignored while a build is busy."); return; }
            Busy = true;
            _whenDone = whenDone;
            _pieces = new List<PlannedPiece>(pieces ?? new PlannedPiece[0]);
            _emitFrame = _applyFrame = _clearFrame = _lastTemporaryCount = -1;
            _refusedCount = 0;
            _refusals = _clearReason = "";
            _joined.Clear();
            try
            {
                if (_pieces.Count == 0) { Finish("nothing to build"); return; }
                _tool.Activate();
                _activationFrame = UnityEngine.Time.frameCount;
            }
            catch (Exception exception)
            {
                Mod.Logger.Error(exception, "Interchange Architect roads: could not begin");
                Finish("could not begin: " + exception.Message);
            }
        }

        [Preserve]
        protected override void OnUpdate()
        {
            if (!Busy) return;
            try
            {
                int frame = UnityEngine.Time.frameCount;
                if (_clearFrame >= 0)
                {
                    if (frame - _clearFrame >= 2) Finish(_clearReason);
                    return;
                }
                if (!_tool.IsActive && _applyFrame < 0) { _tool.Interrupted = true; Finish("interrupted by a tool change before the roads were applied"); return; }
                if (_emitFrame < 0)
                {
                    if (_tool.Ready)
                    {
                        string problem = Emit();
                        if (problem != null) Finish(problem);
                        else _emitFrame = frame;
                    }
                    else if (frame - _activationFrame >= 8) Finish("build tool did not start within eight frames");
                    return;
                }
                if (_applyFrame < 0)
                {
                    // Wait until the game has turned every definition into temporaries (the count stops changing), then decide.
                    int count = _temporaryEdges.CalculateEntityCount();
                    if (count != _lastTemporaryCount) { _lastTemporaryCount = count; _stableSince = frame; }
                    bool settled = frame - _emitFrame >= 2 && count > 0 && frame - _stableSince >= SettleFrames;
                    if (!settled && frame - _emitFrame < MostWaitFrames) return;
                    _refusedCount = TemporaryErrors.Read(EntityManager, World.GetOrCreateSystemManaged<PrefabSystem>(), out _refusals);
                    bool? verdict = null;
                    ReviewTemporaries(ref verdict);
                    if (verdict == false) { Clear(frame, "cleared after review"); return; }
                    if (_refusedCount > 0 && verdict != true)
                    {
                        Mod.Logger.Warn($"Interchange Architect roads: the game marked {_refusedCount} temporary pieces with an error ({_refusals}); clearing instead of Apply.");
                        Clear(frame, $"the game refused {_refusedCount} pieces, so nothing was built");
                        return;
                    }
                    // No error, but the game would cut or rebuild a road the plan only passes: a crossing too close to it in height
                    // becomes a junction, a piece laid along it replaces it.
                    int changed = TemporaryErrors.Unplanned(EntityManager, World.GetOrCreateSystemManaged<PrefabSystem>(), _joined, out string changes);
                    if (changed > 0 && verdict != true)
                    {
                        _refusedCount += changed;
                        _refusals = (_refusals.Length > 0 ? _refusals + ", " : "") + "would change " + changes;
                        Mod.Logger.Warn($"Interchange Architect roads: the game would change {changed} roads the build doesn't join ({changes}); clearing instead of Apply.");
                        Clear(frame, $"the game would change {changed} roads the plan doesn't join, so nothing was built");
                        return;
                    }
                    // The game's Apply reads each temporary's original without checking it is still there: a road the build
                    // joins, renewed or removed since, crashed the game (Footbridge Builder, a player's crash, 11 November 2026).
                    var gone = MissingOriginal();
                    if (gone != Entity.Null)
                    {
                        Mod.Logger.Warn($"Interchange Architect roads: the build joins {gone}, which is gone; clearing instead of Apply.");
                        Clear(frame, "a road the build joins has changed, so nothing was built");
                        return;
                    }
                    Mod.Logger.Info($"Interchange Architect roads: {count} temporary edges after {frame - _emitFrame} frames; Apply.");
                    _tool.Requested = ApplyMode.Apply;
                    _applyFrame = frame;
                    return;
                }
                if (frame - _applyFrame == 2) DestroyOwnDefinitions();
                if (frame - _applyFrame < VerifyFrames) return;
                Finish(_tool.LastAppliedFrame >= _applyFrame ? "applied" : "the build tool never handed Apply to the game");
            }
            catch (Exception exception)
            {
                Mod.Logger.Error(exception, "Interchange Architect roads: build failed");
                Finish("build failed: " + exception.Message);
            }
        }

        private void Clear(int frame, string reason)
        {
            _tool.Requested = ApplyMode.Clear;
            _clearFrame = frame;
            _clearReason = reason;
        }

        // Seams for the local test runner (its Dev folder): it reads the temporaries here and may say apply (true) or clear
        // (false) whatever the game marked, and may change a course before it goes out. A release build has neither.
        partial void ReviewTemporaries(ref bool? apply);
        partial void ReviewCourse(ref NetCourse course);

        private Entity MissingOriginal()
        {
            using (var temps = _temporaries.ToComponentDataArray<Temp>(Allocator.Temp))
                foreach (var temp in temps)
                    if (temp.m_Original != Entity.Null && (!EntityManager.Exists(temp.m_Original) || EntityManager.HasComponent<Deleted>(temp.m_Original)))
                        return temp.m_Original;
            return Entity.Null;
        }

        /// <summary>Every piece's definition, in one frame; the reason nothing was emitted, or null.</summary>
        private string Emit()
        {
            var prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            var found = new Dictionary<string, Entity>(StringComparer.OrdinalIgnoreCase);
            foreach (var piece in _pieces)
            {
                if (found.ContainsKey(piece.Prefab)) continue;
                var road = RoadCatalog.Find(EntityManager, prefabs, piece.Prefab);
                if (road == null) return $"no road prefab named '{piece.Prefab}'";
                found[piece.Prefab] = road.Prefab;
            }
            // Room in the terrain's road cull list before our nets come (TerrainCullGuard.cs: the CullForCascades crash).
            TerrainCullGuard.Reserve(_terrain, _pieces.Count);
            var random = new Unity.Mathematics.Random(0x1A7E3C0Au);
            foreach (var piece in _pieces)
            {
                var curve = new Bezier4x3(piece.Start, piece.StartControl, piece.EndControl, piece.End);
                bool raised = math.max(piece.StartElevation, piece.EndElevation) > RaisedElevation;
                var definition = EntityManager.CreateEntity();
                _definitions.Add(definition);
                // SubElevation is what the game's net tool sets: the game prices the pieces, shows the cost and charges it on Apply.
                EntityManager.AddComponentData(definition, new CreationDefinition
                {
                    m_Prefab = found[piece.Prefab],
                    m_RandomSeed = random.NextInt(),
                    m_Flags = CreationFlags.SubElevation,
                });
                EntityManager.AddComponent<Updated>(definition);
                var course = new NetCourse
                {
                    m_Curve = curve,
                    m_Length = MathUtils.Length(curve),
                    m_FixedIndex = -1,
                    m_Elevation = float2.zero,
                    m_StartPosition = Position(piece.Start, MathUtils.StartTangent(curve), 0f, CoursePosFlags.IsFirst, piece.StartElevation, raised, piece.StartNode),
                    m_EndPosition = Position(piece.End, MathUtils.EndTangent(curve), 1f, CoursePosFlags.IsLast, piece.EndElevation, raised, piece.EndNode),
                };
                ReviewCourse(ref course);
                EntityManager.AddComponentData(definition, course);
            }
            Mod.Logger.Info($"Interchange Architect roads: emitted {_pieces.Count} courses in one frame.");
            return null;
        }

        // Each end carries its own height above the ground; an end clearly in the air, and both ends of a raised piece, are forced
        // elevated, so the game builds at the planned heights instead of laying the piece on the ground.
        private CoursePos Position(float3 position, float3 tangent, float delta, CoursePosFlags flags, float elevation, bool raisedPiece, long node)
        {
            if (elevation > RaisedElevation) flags |= CoursePosFlags.ForceElevatedNode;
            if (raisedPiece) flags |= CoursePosFlags.ForceElevatedEdge;
            var course = new CoursePos
            {
                m_Entity = Entity.Null,
                m_Position = position,
                m_Rotation = NetUtils.GetNodeRotation(tangent),
                m_CourseDelta = delta,
                m_Elevation = new float2(elevation),
                m_Flags = flags,
                m_ParentMesh = -1,
                m_SplitPosition = 0f,
            };
            if (node == 0) return course;
            var target = SiteSnapshot.Unpack(node);
            // A node or edge gone since the plan: the piece ends beside it rather than on a stranger's road.
            bool isNode = EntityManager.Exists(target) && EntityManager.HasComponent<Node>(target);
            bool isEdge = EntityManager.Exists(target) && EntityManager.HasComponent<Edge>(target) && EntityManager.HasComponent<Curve>(target);
            if (!(isNode || isEdge) || EntityManager.HasComponent<Deleted>(target))
            {
                Mod.Logger.Warn("Interchange Architect roads: a road the build joins has gone; that piece ends beside it instead.");
                return course;
            }
            course.m_Entity = target;
            Joins(target);
            if (isNode)
            {
                course.m_Position = EntityManager.GetComponentData<Node>(target).m_Position;
                return course;
            }
            // An edge is split where it passes nearest the piece's end, the way the game's own net tool joins the middle of a road.
            var road = EntityManager.GetComponentData<Curve>(target).m_Bezier;
            MathUtils.Distance(road.xz, position.xz, out float along);
            course.m_SplitPosition = along;
            course.m_Position = MathUtils.Position(road, along);
            return course;
        }

        // The game rebuilds round a join: a same-prefab piece carrying straight on merges with the old edge and deletes it, and
        // splitting an edge replaces the edges on either side too (test city, 27 November 2026). So the joined node or edge, its
        // nodes and every edge at those nodes may change.
        // ponytail: one ring round each join; a crossing planned within that ring would slip past the check.
        private void Joins(Entity target)
        {
            var nodes = new List<Entity>();
            if (EntityManager.HasComponent<Node>(target)) nodes.Add(target);
            else
            {
                var ends = EntityManager.GetComponentData<Edge>(target);
                nodes.Add(ends.m_Start);
                nodes.Add(ends.m_End);
            }
            _joined.Add(target);
            foreach (var node in nodes)
            {
                _joined.Add(node);
                if (!EntityManager.HasBuffer<ConnectedEdge>(node)) continue;
                foreach (var connected in EntityManager.GetBuffer<ConnectedEdge>(node, true)) _joined.Add(connected.m_Edge);
            }
        }

        /// <summary>For each piece, an edge of its prefab with its two ends where the piece's are; the counts and the edges go in the report.</summary>
        private void FindBuilt(NetBuildReport report)
        {
            var prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            var byStart = new Dictionary<long, List<(Entity Edge, float3 Start, float3 End, string Prefab)>>();
            long Key(float3 point) => ((long)(int)math.floor(point.x / 8f) << 32) ^ (uint)(int)math.floor(point.z / 8f);
            using (var edges = _edges.ToEntityArray(Allocator.Temp))
                foreach (var edge in edges)
                {
                    var curve = EntityManager.GetComponentData<Curve>(edge).m_Bezier;
                    string prefab = prefabs.TryGetPrefab<PrefabBase>(EntityManager.GetComponentData<PrefabRef>(edge), out var found) && found != null ? found.name : "";
                    foreach (var start in new[] { curve.a, curve.d })
                    {
                        long key = Key(start);
                        if (!byStart.TryGetValue(key, out var list)) byStart[key] = list = new List<(Entity, float3, float3, string)>();
                        list.Add((edge, curve.a, curve.d, prefab));
                    }
                }
            var taken = new HashSet<Entity>();
            Entity Built(PlannedPiece piece)
            {
                for (int x = -1; x <= 1; x++)
                    for (int z = -1; z <= 1; z++)
                    {
                        if (!byStart.TryGetValue(Key(piece.Start + new float3(x * 8f, 0f, z * 8f)), out var list)) continue;
                        foreach (var (edge, start, end, prefab) in list)
                        {
                            if (taken.Contains(edge) || !string.Equals(prefab, piece.Prefab, StringComparison.OrdinalIgnoreCase)) continue;
                            bool along = math.distance(start, piece.Start) < EndReach && math.distance(end, piece.End) < EndReach;
                            bool against = math.distance(end, piece.Start) < EndReach && math.distance(start, piece.End) < EndReach;
                            if (along || against) return edge;
                        }
                    }
                return Entity.Null;
            }
            foreach (var piece in _pieces)
            {
                var edge = Built(piece);
                if (edge == Entity.Null) continue;
                taken.Add(edge);
                report.Edges.Add(edge);
                report.Built++;
            }
        }

        private void DestroyOwnDefinitions()
        {
            foreach (var definition in _definitions)
                if (EntityManager.Exists(definition) && !EntityManager.HasComponent<Deleted>(definition))
                    EntityManager.AddComponent<Deleted>(definition);
            _definitions.Clear();
        }

        private void Finish(string details)
        {
            var report = new NetBuildReport { Pieces = _pieces?.Count ?? 0, Refused = _refusedCount, Refusals = _refusals };
            try { if (details == "applied") FindBuilt(report); }
            catch (Exception exception) { Mod.Logger.Warn("Interchange Architect roads: finding the built edges failed: " + exception.Message); }
            try { DestroyOwnDefinitions(); }
            catch (Exception exception) { Mod.Logger.Warn("Interchange Architect roads: definition cleanup failed: " + exception.Message); }
            try { _tool.Restore(); }
            catch (Exception exception) { Mod.Logger.Warn("Interchange Architect roads: restoring the previous tool failed: " + exception.Message); }
            report.Summary = $"Interchange Architect roads: {report.Built} of {report.Pieces} pieces found built, {report.Refused} refused"
                + (report.Refusals.Length > 0 ? $" ({report.Refusals})" : "") + $"; {details}.";
            if (report.Built < report.Pieces) Mod.Logger.Warn(report.Summary); else Mod.Logger.Info(report.Summary);
            var whenDone = _whenDone;
            _whenDone = null;
            _pieces = null;
            Busy = false;
            try { whenDone?.Invoke(report); }
            catch (Exception exception) { Mod.Logger.Error(exception, "Interchange Architect roads: completion callback failed"); }
        }

        [Preserve]
        protected override void OnDestroy()
        {
            if (Busy) Finish("system destroyed before the build completed");
            base.OnDestroy();
        }
    }
}
