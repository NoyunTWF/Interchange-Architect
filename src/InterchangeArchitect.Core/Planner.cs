// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using Unity.Mathematics;

namespace InterchangeArchitect.Core
{
    /// <summary>Everything the planner knows about a site, copied from the game; nothing in it touches the game.</summary>
    public sealed class PlanRequest
    {
        /// <summary>The drawn area, corners in order on the ground plane (x, z).</summary>
        public float2[] Boundary = new float2[0];

        public OpenEnd[] Ends = new OpenEnd[0];

        /// <summary>The city drives on the left: the planner mirrors its designs.</summary>
        public bool LeftHandTraffic;
    }

    /// <summary>One piece of road to build: a cubic curve of one prefab, its ends at their own elevations.</summary>
    public sealed class PlannedPiece
    {
        public string Prefab = "";
        public float3 Start, StartControl, EndControl, End;

        /// <summary>Height over the ground the game holds each end at; 0 lays it on the ground.</summary>
        public float StartElevation, EndElevation;

        /// <summary>An existing node an end joins (packed as in <see cref="OpenEnd.Node"/>); 0 for a new one.</summary>
        public long StartNode, EndNode;
    }

    public sealed class InterchangePlan
    {
        /// <summary>What the player should know; failures land here too, never as exceptions.</summary>
        public readonly List<string> Messages = new List<string>();

        public readonly List<Movement> Movements = new List<Movement>();
        public readonly List<PlannedPiece> Pieces = new List<PlannedPiece>();
        public string SummaryLine = "";
        public double Milliseconds;

        public bool Buildable => Pieces.Count > 0;
    }

    /// <summary>Designs the interchange for a site. Pure and deterministic: the same request always gives the same plan.</summary>
    public static class Planner
    {
        public static InterchangePlan Plan(PlanRequest request, CancellationToken cancel)
        {
            var clock = Stopwatch.StartNew();
            var plan = new InterchangePlan();
            var ends = request?.Ends ?? new OpenEnd[0];
            cancel.ThrowIfCancellationRequested();
            if (ends.Length == 0)
            {
                plan.SummaryLine = "No open road ends in the area.";
                plan.Messages.Add("Draw the area over the open ends of the roads to join.");
            }
            else
            {
                plan.Movements.AddRange(Core.Movements.Between(ends));
                plan.SummaryLine = string.Format(CultureInfo.InvariantCulture, "{0} open road end{1}, {2} way{3} through.",
                    ends.Length, ends.Length == 1 ? "" : "s", plan.Movements.Count, plan.Movements.Count == 1 ? "" : "s");
                plan.Messages.Add("Nothing planned yet: the interchange designer isn't built yet.");
            }
            plan.Milliseconds = clock.Elapsed.TotalMilliseconds;
            return plan;
        }
    }
}
