// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
// Game-free: compiled into the tests by link, so keep game types out.
using System.Collections.Generic;
using System.Globalization;
using InterchangeArchitect.Core;
using Unity.Mathematics;

namespace InterchangeArchitect.Tool
{
    /// <summary>
    /// The open ends in plain words for the panel, before any design: "4 open ends: two highways crossing at 72°". One-way ends
    /// side by side and pointing the same way are the two halves of one road, as the player sees it.
    /// </summary>
    public static class SiteWords
    {
        private sealed class Leg
        {
            public float2 Heading, Mouth;
            public bool Highway;
        }

        public static string Describe(IReadOnlyList<OpenEnd> ends)
        {
            if (ends == null || ends.Count == 0) return "No open road ends";
            string count = Count(ends.Count, "open end");
            var legs = Legs(ends);
            string what = Shape(legs);
            return what.Length > 0 ? count + ": " + what : count;
        }

        private static List<Leg> Legs(IReadOnlyList<OpenEnd> ends)
        {
            var legs = new List<Leg>();
            var used = new bool[ends.Count];
            for (int i = 0; i < ends.Count; i++)
            {
                if (used[i]) continue;
                used[i] = true;
                var end = ends[i];
                float2 heading = math.normalizesafe(end.Direction.xz), mouth = end.Position.xz;
                bool highway = end.Highway;
                if (end.OneWay)
                    for (int j = i + 1; j < ends.Count; j++)
                    {
                        var other = ends[j];
                        if (used[j] || !other.OneWay || (other.LanesIn > 0) == (end.LanesIn > 0)) continue;
                        float2 otherHeading = math.normalizesafe(other.Direction.xz);
                        float2 apart = other.Position.xz - end.Position.xz;
                        float across = math.abs(heading.x * apart.y - heading.y * apart.x), along = math.abs(math.dot(heading, apart));
                        if (math.dot(heading, otherHeading) < 0.9f || across > (end.Width + other.Width) * 1.5f + 30f || along > 60f) continue;
                        used[j] = true;
                        heading = math.normalizesafe(heading + otherHeading);
                        mouth = (mouth + other.Position.xz) * 0.5f;
                        highway |= other.Highway;
                        break;
                    }
                legs.Add(new Leg { Heading = heading, Mouth = mouth, Highway = highway });
            }
            return legs;
        }

        private static string Shape(List<Leg> legs)
        {
            int highways = 0;
            foreach (var leg in legs) if (leg.Highway) highways++;
            switch (legs.Count)
            {
                case 1: return legs[0].Highway ? "one highway end" : "one road end";
                case 2:
                    return Kinds(legs, highways, "two highways", "a highway and a road", "two roads") + " meeting at " + Degrees(Between(legs[0], legs[1]));
                case 3:
                    for (int a = 0; a < 3; a++)
                        for (int b = a + 1; b < 3; b++)
                        {
                            if (math.dot(legs[a].Heading, legs[b].Heading) > -0.9f) continue;
                            var branch = legs[3 - a - b];
                            float angle = math.min(Between(branch, legs[a]), Between(branch, legs[b]));
                            bool throughHighway = legs[a].Highway && legs[b].Highway;
                            string kind = throughHighway ? (branch.Highway ? "a highway ending at another" : "a road ending at a highway")
                                : branch.Highway ? "a highway ending at a road" : "a road ending at another";
                            return kind + " at " + Degrees(angle);
                        }
                    return highways == 3 ? "three highways meeting" : "three roads meeting";
                case 4:
                    // Two straight lines through the gap: the angle between them.
                    for (int b = 1; b < 4; b++)
                    {
                        if (math.dot(legs[0].Heading, legs[b].Heading) > -0.9f) continue;
                        int c = b == 1 ? 2 : 1, d = 6 - b - c;
                        if (math.dot(legs[c].Heading, legs[d].Heading) > -0.9f) break;
                        bool first = legs[0].Highway && legs[b].Highway, second = legs[c].Highway && legs[d].Highway;
                        float angle = Between(legs[0], legs[c]);
                        angle = math.min(angle, 180f - angle);
                        string kind = first && second ? "two highways crossing" : first || second ? "a highway crossing a road" : "two roads crossing";
                        return kind + " at " + Degrees(angle);
                    }
                    return highways == 4 ? "four highways meeting" : "four roads meeting";
                default:
                    return Count(legs.Count, "road") + " meeting" + (highways > 0 ? ", " + Count(highways, "highway") : "");
            }
        }

        private static string Kinds(List<Leg> legs, int highways, string all, string mixed, string none) =>
            highways == legs.Count ? all : highways > 0 ? mixed : none;

        /// <summary>The angle between two legs as the player sees them, 0-180°.</summary>
        private static float Between(Leg a, Leg b) => math.degrees(math.acos(math.clamp(math.dot(-a.Heading, -b.Heading), -1f, 1f)));

        private static string Degrees(float angle) => string.Format(CultureInfo.InvariantCulture, "{0:0}°", angle);

        /// <summary>Where a point lies from the middle, in words: "north-east".</summary>
        internal static string Compass(float2 point, float2 middle)
        {
            float2 offset = point - middle;
            float angle = math.degrees(math.atan2(offset.y, offset.x));
            string[] names = { "east", "north-east", "north", "north-west", "west", "south-west", "south", "south-east" };
            return names[(int)math.floor(((angle % 360f + 360f + 22.5f) % 360f) / 45f) % 8];
        }

        private static string Count(int count, string thing) =>
            count.ToString(CultureInfo.InvariantCulture) + " " + thing + (count == 1 ? "" : "s");
    }
}
