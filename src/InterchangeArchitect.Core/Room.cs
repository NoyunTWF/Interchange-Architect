// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Globalization;
using System.Threading;
using InterchangeArchitect.Core.Design;
using Unity.Mathematics;

namespace InterchangeArchitect.Core
{
    /// <summary>
    /// How much more room a site needs for every turn to fit: the site planned again with its area reaching further out and each
    /// road that may be rebuilt starting that much further back, as a bigger area would give. Run after the first plan is on
    /// show, so it never slows the preview.
    /// </summary>
    public static class Room
    {
        /// <summary>How much further out the area is tried, metres, smallest first: what "Make it bigger" grows it by.</summary>
        public static readonly float[] Steps = { 60f, 120f, 200f };

        /// <summary>
        /// The smallest step that serves as much as the biggest does, with a plain line for the panel ("Every turn fits with the
        /// area about 120 m further out."); (0, "") when the plan already serves every turn or no step helps. One plan when more
        /// room doesn't help; then a halving search over the smaller steps (more room never plans worse), two more for three steps.
        /// </summary>
        public static (float Metres, string Line) Advise(PlanRequest request, InterchangePlan plan, CancellationToken cancel, float[] steps = null)
        {
            steps = steps ?? Steps;
            int now = Shortfall(plan);
            if (request?.Ends == null || request.Ends.Length == 0 || request.Boundary == null || request.Boundary.Length < 3 || now == 0 || steps.Length == 0)
                return (0f, "");
            int best = Shortfall(Planner.Plan(Grown(request, steps[steps.Length - 1]), cancel));
            if (best >= now) return (0f, "");
            int low = 0, high = steps.Length - 1;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (Shortfall(Planner.Plan(Grown(request, steps[middle]), cancel)) <= best) high = middle;
                else low = middle + 1;
            }
            float metres = steps[high];
            string line = best == 0 ? "Every turn fits with the area about {0:0} m further out."
                : !plan.Buildable ? "An interchange fits with the area about {0:0} m further out."
                : "A fuller design fits with the area about {0:0} m further out.";
            return (metres, string.Format(CultureInfo.InvariantCulture, line, metres));
        }

        /// <summary>How far a plan falls short for want of room: <see cref="Planner.Shortfall"/> without the turns no room would serve.</summary>
        internal static int Shortfall(InterchangePlan plan)
        {
            int rules = 0;
            foreach (var line in plan.LeftOut) if (Network.ByRule(line)) rules++;
            return Planner.Shortfall(plan) - 2 * rules;
        }

        /// <summary>
        /// The site with its area <paramref name="metres"/> further out on every side, and each road whose last stretch reaches the
        /// area's edge starting that much further back, straight back along its heading (the ground's height under it, as high
        /// above it as before). A road that stops short of the edge (a junction, zoning, another road) stays as it is.
        /// </summary>
        internal static PlanRequest Grown(PlanRequest request, float metres)
        {
            var grown = request.WithBoundary(Grow(request.Boundary, metres));
            grown.Ends = System.Array.ConvertAll(request.Ends, end =>
            {
                var back = end.Back;
                // A start at a node stopped short of the area's edge; a cut start (no node) carries on out with the area.
                if (back == null || back.Node != 0) return end;
                float2 outward = -math.normalizesafe(back.Direction.xz);
                float reach = Exit(grown.Boundary, back.Position.xz, outward) - 2f;
                if (!(reach > 1f) || float.IsInfinity(reach)) return end;
                var moved = back.Copy();
                float2 at = back.Position.xz + outward * reach;
                float y = request.Terrain != null ? request.Terrain.Sample(at) + back.HeightAboveGround : back.Position.y;
                moved.Position = new float3(at.x, y, at.y);
                var copy = end.Copy();
                copy.Back = moved;
                return copy;
            });
            return grown;
        }

        /// <summary>
        /// The ring with every side moved <paramref name="metres"/> outwards, corners mitred (a very sharp corner reaches at most
        /// four times as far). ponytail: a deep notch grown far can fold over itself; the tool checks the outline and says so.
        /// </summary>
        public static float2[] Grow(float2[] ring, float metres)
        {
            if (ring == null || ring.Length < 3) return ring;
            float area = 0f;
            for (int index = 0; index < ring.Length; index++)
            {
                float2 a = ring[index], b = ring[(index + 1) % ring.Length];
                area += a.x * b.y - b.x * a.y;
            }
            // Outward is to the right of each side on an anticlockwise ring, to the left on a clockwise one.
            float side = area >= 0f ? 1f : -1f;
            var grown = new float2[ring.Length];
            for (int index = 0; index < ring.Length; index++)
            {
                float2 previous = ring[(index + ring.Length - 1) % ring.Length], corner = ring[index], next = ring[(index + 1) % ring.Length];
                float2 before = math.normalizesafe(corner - previous), after = math.normalizesafe(next - corner);
                float2 first = side * new float2(before.y, -before.x), second = side * new float2(after.y, -after.x);
                float2 mitre = (first + second) / math.max(1f + math.dot(first, second), 1e-3f);
                if (math.length(mitre) > 4f) mitre = math.normalizesafe(mitre) * 4f;
                grown[index] = corner + mitre * metres;
            }
            return grown;
        }

        /// <summary>How far from a point inside the ring a ray first meets its edge; infinity when it never does.</summary>
        internal static float Exit(float2[] ring, float2 from, float2 direction)
        {
            float nearest = float.PositiveInfinity;
            for (int index = 0, previous = ring.Length - 1; index < ring.Length; previous = index++)
            {
                float2 start = ring[previous], edge = ring[index] - start;
                float denominator = direction.x * edge.y - direction.y * edge.x;
                if (math.abs(denominator) < 1e-9f) continue;
                float2 offset = start - from;
                float along = (offset.x * edge.y - offset.y * edge.x) / denominator, across = (offset.x * direction.y - offset.y * direction.x) / denominator;
                if (along > 0f && across >= 0f && across <= 1f) nearest = math.min(nearest, along);
            }
            return nearest;
        }
    }
}
