// Interchange Architect. Original work by TevBenji, 2026-11 (from Stepped Streets). GPL-3.0.
using System.Collections.Generic;
using Unity.Mathematics;

namespace InterchangeArchitect.Tool
{
    // Plain maths for the drawn area, free of game types: the off-game tests compile this file as it is.
    internal static class SiteGeometry
    {
        internal static float SignedArea(IReadOnlyList<float2> ring)
        {
            float area = 0f;
            for (int index = 0; index < ring.Count; index++)
            {
                float2 current = ring[index], next = ring[(index + 1) % ring.Count];
                area += current.x * next.y - next.x * current.y;
            }
            return area * 0.5f;
        }

        /// <summary>Inside the ring, by crossings; a point on an edge may land either way.</summary>
        internal static bool Contains(IReadOnlyList<float2> ring, float2 point)
        {
            bool inside = false;
            for (int index = 0, previous = ring.Count - 1; index < ring.Count; previous = index++)
            {
                float2 a = ring[index], b = ring[previous];
                if ((a.y > point.y) != (b.y > point.y) && point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
            }
            return inside;
        }

        internal static void Bounds(IReadOnlyList<float2> ring, out float2 low, out float2 high)
        {
            low = new float2(float.MaxValue);
            high = new float2(float.MinValue);
            foreach (var corner in ring) { low = math.min(low, corner); high = math.max(high, corner); }
        }

        internal static float DistanceSquared(float2 point, float2 start, float2 end)
        {
            float2 direction = end - start;
            float lengthSquared = math.lengthsq(direction);
            float fraction = lengthSquared > 0f ? math.saturate(math.dot(point - start, direction) / lengthSquared) : 0f;
            return math.distancesq(point, start + fraction * direction);
        }

        /// <summary>True when two edges of the outline that are not neighbours cross.</summary>
        internal static bool CrossesItself(IReadOnlyList<float2> ring, bool closed)
        {
            int count = ring.Count;
            int edges = closed ? count : count - 1;
            for (int first = 0; first < edges; first++)
                for (int second = first + 1; second < edges; second++)
                {
                    if (second == first + 1 || (closed && first == 0 && second == count - 1)) continue;
                    if (SegmentsCross(ring[first], ring[(first + 1) % count], ring[second], ring[(second + 1) % count])) return true;
                }
            return false;
        }

        private static bool SegmentsCross(float2 a, float2 b, float2 c, float2 d)
        {
            float Cross(float2 origin, float2 first, float2 second) => (first.x - origin.x) * (second.y - origin.y) - (first.y - origin.y) * (second.x - origin.x);
            float d1 = Cross(c, d, a), d2 = Cross(c, d, b), d3 = Cross(a, b, c), d4 = Cross(a, b, d);
            return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
        }
    }
}
