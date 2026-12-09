// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Game.Common;
using Game.Net;
using Game.Tools;
using InterchangeArchitect.Core;
using Unity.Entities;
using Unity.Mathematics;
using static System.FormattableString;

namespace InterchangeArchitect.Tool
{
    /// <summary>
    /// Picking, the default way to start: the player clicks the roads to join (or once near the gap for every open end there),
    /// and the tool works out the area round them itself. Also the room search both ways of starting share: after a plan is on
    /// show, how much further out the area must reach for every turn to fit, and Make it bigger.
    /// </summary>
    public sealed partial class InterchangeToolSystem
    {
        /// <summary>The room search is still working on the plan on show.</summary>
        internal bool RoomBusy => roomTask != null;

        /// <summary>The picked ends while picking; null while drawing, when every open end in the area counts.</summary>
        private IReadOnlyList<float3> PickedEnds => State.Picking ? picked : null;

        /// <summary>Switches between picking roads and drawing an area; either way starts again (undoable).</summary>
        public void SetPicking(bool picking)
        {
            if (State.Stage == ToolStage.Building || State.Picking == picking) return;
            if (corners.Count > 0 || picked.Count > 0) Remember();
            corners.Clear();
            picked.Clear();
            pickMargin = PickMargin;
            areaClosed = false;
            dragging = -1;
            State.Picking = picking;
            Replan();
        }

        /// <summary>Grows the area by the step the room search found and plans again (undoable).</summary>
        public void GrowArea()
        {
            float metres = State.RoomMetres;
            if (State.Stage == ToolStage.Building || metres <= 0f || !areaClosed) return;
            Remember();
            Log(Invariant($"making the area {metres:0} m bigger"));
            if (State.Picking)
            {
                pickMargin += metres;
                Footprint();
                return;
            }
            var grown = Room.Grow(corners.ToArray(), metres);
            corners.Clear();
            corners.AddRange(grown);
            Replan();
        }

        /// <summary>
        /// A click while picking: a road adds its open end (and its other carriageway), or the junction it meets a highway at, or
        /// leaves it out when picked already; open ground picks up every open end near it.
        /// </summary>
        private void Pick(Entity hit, float3 point)
        {
            if (State.Stage == ToolStage.Building) return;
            var target = RoadEnd(hit, point);
            float3? end = target?.Position;
            var near = target.HasValue ? target.Value.Junction ? new List<float3> { target.Value.Position } : Group(target.Value.Position)
                : EndsNear(point.xz, PickRadius).Select(other => other.Position).ToList();
            if (near.Count == 0)
            {
                Message(end.HasValue || (hit != Entity.Null && EntityManager.HasComponent<Edge>(hit))
                    ? "That road has no open end to join. Click a road that ends in the gap."
                    : Invariant($"No open road ends within {PickRadius:0} m of there. Click a road that ends in the gap."));
                return;
            }
            Remember();
            bool leaveOut = end.HasValue && SiteSnapshot.Picked(picked, end.Value);
            if (leaveOut) picked.RemoveAll(at => SiteSnapshot.Picked(near, at));
            else picked.AddRange(near.Where(other => !SiteSnapshot.Picked(picked, other)));
            Log(Invariant($"{(leaveOut ? "left out" : "picked")} {near.Count} open end{(near.Count == 1 ? "" : "s")} near ({point.x:0}, {point.z:0}); {picked.Count} picked"));
            Repick();
        }

        /// <summary>A right-click while picking: the nearest picked end within 150 m is left out, with its other carriageway.</summary>
        private void Unpick(float3 point)
        {
            if (State.Stage == ToolStage.Building || picked.Count == 0) return;
            var nearest = picked.OrderBy(at => math.distancesq(at.xz, point.xz)).First();
            if (math.distance(nearest.xz, point.xz) > 150f) return;
            Remember();
            var group = Group(nearest);
            group.Add(nearest);
            picked.RemoveAll(at => SiteSnapshot.Picked(group, at));
            Repick();
        }

        /// <summary>An open end and the other carriageway of its highway (ends close by heading the same way), by place; empty when there is no open end there.</summary>
        private List<float3> Group(float3 end)
        {
            var near = EndsNear(end.xz, PartnerReach);
            var self = near.FirstOrDefault(other => math.distancesq(other.Position.xz, end.xz) < 4f);
            if (self == null) return new List<float3>();
            return near.Where(other => other == self || math.dot(other.Direction.xz, self.Direction.xz) > 0.9f).Select(other => other.Position).ToList();
        }

        /// <summary>A new set of picked ends: the area starts again from the closest fit round them.</summary>
        private void Repick()
        {
            pickMargin = PickMargin;
            autoGrown = false;
            Footprint();
        }

        /// <summary>The area round the picked ends at the current margin, planned.</summary>
        private void Footprint()
        {
            corners.Clear();
            if (picked.Count > 0) corners.AddRange(SiteGeometry.Footprint(picked.Select(at => at.xz).ToList(), pickMargin));
            areaClosed = corners.Count >= 3;
            Replan();
        }

        /// <summary>The open ends within a distance of a point, as the snapshot reads them.</summary>
        private List<OpenEnd> EndsNear(float2 centre, float radius)
        {
            var square = new[] { centre - radius, new float2(centre.x + radius, centre.y - radius), centre + radius, new float2(centre.x - radius, centre.y + radius) };
            return SiteSnapshot.Capture(EntityManager, World, square).Ends.Where(end => math.distance(end.Position.xz, centre) <= radius).ToList();
        }

        /// <summary>
        /// Where the clicked road leads, whichever is nearer the click of its two ways: the open end it runs to with no junction
        /// on the way, or the junction it first meets where a highway crosses at grade (an existing junction the interchange can
        /// replace). Null for the ground, a building's own road, or a road that leads to neither.
        /// </summary>
        private (float3 Position, bool Junction)? RoadEnd(Entity hit, float3 point)
        {
            if (hit == Entity.Null || !EntityManager.Exists(hit) || EntityManager.HasComponent<Owner>(hit)) return null;
            var edge = hit;
            if (EntityManager.HasComponent<Node>(hit))
            {
                var live = Others(hit, Entity.Null);
                if (live.Count == 1) return (EntityManager.GetComponentData<Node>(hit).m_Position, false);
                if (live.Count >= 3 && live.Any(Highway)) return (EntityManager.GetComponentData<Node>(hit).m_Position, true);
                if (live.Count == 0) return null;
                edge = live[0];
            }
            if (!EntityManager.HasComponent<Edge>(edge)) return null;
            (float3 Position, bool Junction)? best = null;
            void Offer(Entity node, bool junction)
            {
                var position = EntityManager.GetComponentData<Node>(node).m_Position;
                if (!best.HasValue || math.distancesq(position.xz, point.xz) < math.distancesq(best.Value.Position.xz, point.xz)) best = (position, junction);
            }
            var ends = EntityManager.GetComponentData<Edge>(edge);
            foreach (var first in new[] { ends.m_Start, ends.m_End })
            {
                var along = edge;
                var node = first;
                // ponytail: 64 edges is about 10 km of highway; a longer run of road with no junction is not worth the walk.
                for (int step = 0; step < 64; step++)
                {
                    var others = Others(node, along);
                    if (others.Count == 0) { Offer(node, false); break; }
                    if (others.Count >= 2)
                    {
                        if (Highway(along) || others.Any(Highway)) Offer(node, true);
                        break;
                    }
                    along = others[0];
                    var next = EntityManager.GetComponentData<Edge>(along);
                    node = next.m_Start == node ? next.m_End : next.m_Start;
                }
            }
            return best;
        }

        /// <summary>The road follows the game's highway rules.</summary>
        private bool Highway(Entity edge)
        {
            if (!EntityManager.HasComponent<Game.Prefabs.PrefabRef>(edge)) return false;
            var prefab = EntityManager.GetComponentData<Game.Prefabs.PrefabRef>(edge).m_Prefab;
            return EntityManager.HasComponent<Game.Prefabs.RoadData>(prefab)
                && (EntityManager.GetComponentData<Game.Prefabs.RoadData>(prefab).m_Flags & Game.Prefabs.RoadFlags.UseHighwayRules) != 0;
        }

        /// <summary>The live edges at a node other than one.</summary>
        private List<Entity> Others(Entity node, Entity except)
        {
            var others = new List<Entity>();
            if (!EntityManager.HasBuffer<ConnectedEdge>(node)) return others;
            foreach (var connected in EntityManager.GetBuffer<ConnectedEdge>(node, true))
                if (connected.m_Edge != except && !EntityManager.HasComponent<Temp>(connected.m_Edge) && !EntityManager.HasComponent<Deleted>(connected.m_Edge)) others.Add(connected.m_Edge);
            return others;
        }

        /// <summary>The room search for a plan on show; it answers through <see cref="AdoptRoom"/>.</summary>
        private void StartRoom(InterchangePlan plan, PlanRequest request)
        {
            roomCancel?.Cancel();
            roomTask = null;
            State.RoomMetres = 0f;
            State.RoomLine = "";
            if (plan == null || request == null || !areaClosed) return;
            var cancel = new CancellationTokenSource();
            roomCancel = cancel;
            roomVersion = requestedVersion;
            var steps = State.Picking ? PickSteps : Room.Steps;
            roomTask = Core.Design.PlannerThreads.Run(() => Room.Advise(request, plan, cancel.Token, steps), cancel.Token);
        }

        private void AdoptRoom()
        {
            var task = roomTask;
            if (task == null || !task.IsCompleted) return;
            roomTask = null;
            if (roomVersion != requestedVersion || task.IsCanceled) return;
            if (task.IsFaulted)
            {
                var error = task.Exception?.GetBaseException();
                if (!(error is System.OperationCanceledException)) Mod.Logger.Error(error, "Interchange Architect: the room search failed");
                return;
            }
            var (metres, line) = task.Result;
            if (metres <= 0f) return;
            Log(Invariant($"room: {line}"));
            State.RoomMetres = metres;
            // Picking leaves the area to the tool: it takes the room the design needs, once per set of picked ends. Anarchy does
            // the same once for a drawn area no design fits in, and the next plan says so (Ctrl+Z takes it back).
            bool anarchy = !State.Picking && Mod.Settings?.AnarchyOn == true && Plan?.Buildable != true;
            if ((State.Picking || anarchy) && !autoGrown && State.Stage != ToolStage.Building)
            {
                autoGrown = true;
                if (anarchy) anarchyNote = Invariant($"Anarchy: no design fitted the area you drew, so it was made {metres:0} m bigger on every side. Ctrl+Z takes it back.");
                GrowArea();
                return;
            }
            State.RoomLine = line;
            Touch();
        }
    }
}
