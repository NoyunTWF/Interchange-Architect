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

        /// <summary>
        /// How far along a line (from its first point) it first leaves the ring, to within a centimetre; −1 when it stays inside
        /// all the way. A line that starts outside leaves at 0.
        /// </summary>
        internal static float FirstExit(IReadOnlyList<float2> ring, IReadOnlyList<float2> line)
        {
            if (line.Count == 0) return -1f;
            if (!Contains(ring, line[0])) return 0f;
            float walked = 0f;
            for (int index = 1; index < line.Count; index++)
            {
                float2 a = line[index - 1], b = line[index];
                float length = math.distance(a, b);
                if (Contains(ring, b))
                {
                    // Out and back in between two samples still counts: look for a ring edge crossing the segment.
                    if (!Crosses(ring, a, b, out float fraction)) { walked += length; continue; }
                    return walked + fraction * length;
                }
                float inside = 0f, outside = 1f;
                for (int halving = 0; halving < 20 && (outside - inside) * length > 0.01f; halving++)
                {
                    float middle = (inside + outside) * 0.5f;
                    if (Contains(ring, math.lerp(a, b, middle))) inside = middle; else outside = middle;
                }
                return walked + inside * length;
            }
            return -1f;
        }

        /// <summary>Where along a to b it first crosses one of the ring's edges, as a fraction; false when it crosses none.</summary>
        private static bool Crosses(IReadOnlyList<float2> ring, float2 a, float2 b, out float fraction)
        {
            fraction = 2f;
            float2 direction = b - a;
            for (int index = 0, previous = ring.Count - 1; index < ring.Count; previous = index++)
            {
                float2 c = ring[previous], edge = ring[index] - c;
                float denominator = direction.x * edge.y - direction.y * edge.x;
                if (math.abs(denominator) < 1e-9f) continue;
                float2 offset = c - a;
                float t = (offset.x * edge.y - offset.y * edge.x) / denominator, u = (offset.x * direction.y - offset.y * direction.x) / denominator;
                if (t > 0f && t < 1f && u >= 0f && u <= 1f) fraction = math.min(fraction, t);
            }
            return fraction <= 1f;
        }

        /// <summary>
        /// A road's last stretch for the site's fingerprint: which end, the edges it takes up and where the road would start
        /// instead (to 0.1 m). A sum over stretches, so their order doesn't matter.
        /// </summary>
        internal static long StretchPrint(int end, IEnumerable<(int Index, int Version)> edges, float3 start)
        {
            long print = 1000003L * (end + 1) + math.hash((int3)math.round(start * 10f));
            int position = 0;
            foreach (var (index, version) in edges) print += (long)math.hash(new int3(index, version, ++position)) * 31;
            return print;
        }

        /// <summary>
        /// The way a road heads into the area where a rebuilt stretch starts, its grade kept: the planner carries the city road's
        /// grade on from it, and a highway climbing in over 5 % needs a long first piece (GameRules.SteepMerge).
        /// </summary>
        internal static float3 Heading(float3 tangent, float3 fallback) => math.normalizesafe(tangent, fallback);

        /// <summary>
        /// The area round picked road ends: the outline round them (each a 1 m octagon, so one end or two still make an area, and
        /// round enough that a road leaving it doesn't run out to a long corner), grown by the margin, anticlockwise.
        /// </summary>
        internal static float2[] Footprint(IReadOnlyList<float2> ends, float margin)
        {
            var points = new List<float2>();
            foreach (var end in ends)
                for (int corner = 0; corner < 8; corner++)
                    points.Add(end + new float2(math.cos(corner * math.PI / 4f + math.PI / 8f), math.sin(corner * math.PI / 4f + math.PI / 8f)));
            return points.Count == 0 ? new float2[0] : Core.Room.Grow(Hull(points), margin);
        }

        /// <summary>The convex hull, anticlockwise (Andrew's monotone chain).</summary>
        internal static float2[] Hull(List<float2> points)
        {
            points.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            var hull = new float2[points.Count * 2];
            int count = 0;
            float Turn(float2 origin, float2 a, float2 b) => (a.x - origin.x) * (b.y - origin.y) - (a.y - origin.y) * (b.x - origin.x);
            for (int index = 0; index < points.Count; index++)
            {
                while (count >= 2 && Turn(hull[count - 2], hull[count - 1], points[index]) <= 0f) count--;
                hull[count++] = points[index];
            }
            for (int index = points.Count - 2, lower = count + 1; index >= 0; index--)
            {
                while (count >= lower && Turn(hull[count - 2], hull[count - 1], points[index]) <= 0f) count--;
                hull[count++] = points[index];
            }
            var result = new float2[math.max(0, count - 1)];
            System.Array.Copy(hull, result, result.Length);
            return result;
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
