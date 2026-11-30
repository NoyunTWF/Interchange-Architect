// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using System.Linq;
using InterchangeArchitect.Core;
using Unity.Mathematics;

namespace InterchangeArchitect.Tool
{
    /// <summary>
    /// Lanes by hand: the panel shows one road end's lanes at a time with the ways through from it, and the player gives a way
    /// its own number of lanes. The design then splits the road there: the wide road ends and narrower ones carry on side by side.
    /// Choices are kept by the ends' places, like picked ends, so they last through a re-plan or a bigger area.
    /// </summary>
    public sealed partial class InterchangeToolSystem
    {
        private readonly List<(float3 From, float3 To, int Lanes)> laneChoices = new List<(float3, float3, int)>();
        private float3? laneEnd;

        /// <summary>The road end whose lanes are on show in the panel, for the preview's ring; null when none.</summary>
        internal float3? LaneEndShown => State.LaneEnd.Length > 0 ? laneEnd : null;

        /// <summary>Shows the next (or previous) road end that brings traffic in.</summary>
        public void StepLaneEnd(int step)
        {
            var inbound = Inbound();
            if (inbound.Count == 0) return;
            int index = laneEnd.HasValue ? inbound.FindIndex(end => SiteSnapshot.Picked(new[] { laneEnd.Value }, end.Position)) : -1;
            laneEnd = inbound[((math.max(index, 0) + step) % inbound.Count + inbound.Count) % inbound.Count].Position;
            ShowLanes();
        }

        /// <summary>Gives the way on show at <paramref name="way"/> that many lanes (0: the planner's choice) and plans again.</summary>
        public void SetWayLanes(int way, int lanes)
        {
            if (State.Stage == ToolStage.Building || PlannedSnapshot == null || !laneEnd.HasValue) return;
            var from = Inbound().FirstOrDefault(end => SiteSnapshot.Picked(new[] { laneEnd.Value }, end.Position));
            var ways = from == null ? new List<(OpenEnd To, string Words)>() : Ways(from);
            if (way < 0 || way >= ways.Count) return;
            lanes = math.clamp(lanes, 0, from.LanesIn);
            var to = ways[way].To.Position;
            laneChoices.RemoveAll(choice => SiteSnapshot.Picked(new[] { choice.From }, from.Position) && SiteSnapshot.Picked(new[] { choice.To }, to));
            if (lanes > 0) laneChoices.Add((from.Position, to, lanes));
            Log($"lanes by hand: {ways[way].Words} from {State.LaneEnd}: {(lanes > 0 ? lanes.ToString() : "the planner's choice")}");
            Replan();
        }

        /// <summary>The player's lanes as the planner takes them: by the ends' indices in this snapshot.</summary>
        private LaneChoice[] Choices(OpenEnd[] ends)
        {
            int Find(float3 at, bool inbound) => System.Array.FindIndex(ends, end => (inbound ? end.LanesIn : end.LanesOut) > 0 && SiteSnapshot.Picked(new[] { at }, end.Position));
            return laneChoices.Select(choice => new LaneChoice { From = Find(choice.From, true), To = Find(choice.To, false), Lanes = choice.Lanes })
                .Where(choice => choice.From >= 0 && choice.To >= 0).ToArray();
        }

        private List<OpenEnd> Inbound() => (PlannedSnapshot?.Ends ?? new OpenEnd[0]).Where(end => end.LanesIn > 0).ToList();

        /// <summary>
        /// The ways through from an end in the design on show, left turns first (they take the left lanes), each in words: "Left to
        /// the north". U-turns aren't offered.
        /// </summary>
        private List<(OpenEnd To, string Words)> Ways(OpenEnd from)
        {
            var ends = PlannedSnapshot.Ends;
            int index = System.Array.IndexOf(ends, from);
            var plan = ShownPlan;
            if (index < 0 || plan == null) return new List<(OpenEnd, string)>();
            float2 middle = float2.zero;
            foreach (var end in ends) middle += end.Position.xz;
            middle /= math.max(1, ends.Length);
            bool left = PlannedSnapshot.LeftHandTraffic;
            return plan.Movements.Where(movement => movement.From == index && math.abs(movement.TurnDegrees) < 150f)
                .OrderBy(movement => left ? movement.TurnDegrees : -movement.TurnDegrees)
                .Select(movement => (ends[movement.To], (movement.TurnDegrees > 20f ? "Left" : movement.TurnDegrees < -20f ? "Right" : "Straight on")
                    + " to the " + SiteWords.Compass(ends[movement.To].Position.xz, middle)))
                .ToList();
        }

        /// <summary>The end on show and its ways, into the panel's state.</summary>
        private void ShowLanes()
        {
            var inbound = Inbound();
            var from = laneEnd.HasValue ? inbound.FirstOrDefault(end => SiteSnapshot.Picked(new[] { laneEnd.Value }, end.Position)) : null;
            from = from ?? inbound.FirstOrDefault();
            laneEnd = from?.Position;
            var ways = from != null && ShownPlan != null && ShownPlan.Buildable ? Ways(from) : new List<(OpenEnd To, string Words)>();
            if (ways.Count < 2) { State.LaneEnd = ""; State.LaneEndLanes = 0; State.LaneWays = new string[0]; State.WayLanes = new int[0]; Touch(); return; }
            float2 middle = float2.zero;
            foreach (var end in PlannedSnapshot.Ends) middle += end.Position.xz;
            middle /= PlannedSnapshot.Ends.Length;
            State.LaneEnd = "From the " + SiteWords.Compass(from.Position.xz, middle);
            State.LaneEndLanes = from.LanesIn;
            State.LaneWays = ways.Select(way => way.Words).ToArray();
            State.WayLanes = ways.Select(way => laneChoices.Where(choice => SiteSnapshot.Picked(new[] { choice.From }, from.Position) && SiteSnapshot.Picked(new[] { choice.To }, way.To.Position))
                .Select(choice => choice.Lanes).FirstOrDefault()).ToArray();
            Touch();
        }
    }
}
