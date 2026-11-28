// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using System.Globalization;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>
    /// The open ends in plain words for the panel, before any design: "8 open ends: two highways crossing at 72°". Read from
    /// the planner's own legs (one-way halves paired as the planner pairs them), so the panel and the plan never disagree.
    /// </summary>
    internal static class SiteLine
    {
        public static string Describe(PlanRequest request)
        {
            var ends = request?.Ends ?? new OpenEnd[0];
            if (ends.Length == 0) return "No open road ends";
            var site = new Site(request) { Network = true };
            site.ReadLegs();
            string count = Planner.Count(ends.Length, "open end");
            string shape = Shape(site.Legs);
            return shape.Length > 0 ? count + ": " + shape : count;
        }

        private static string Shape(List<Leg> legs)
        {
            var highways = legs.FindAll(leg => leg.Class == LegClass.Highway);
            var roads = legs.FindAll(leg => Modes.IsStreet(leg.Class));
            var paths = legs.FindAll(leg => Modes.FamilyOf(leg.Class) == Family.Walk);
            var tracks = legs.FindAll(leg => Modes.FamilyOf(leg.Class) == Family.Rail);
            var motor = new List<Leg>(highways);
            motor.AddRange(roads);
            string main = Motor(motor, highways.Count);
            var extras = new List<string>();
            if (main.Length == 0 && roads.Count > 0) extras.Add(Things(roads.Count, "road end"));
            if (paths.Count > 0) extras.Add(Things(paths.Count, "path"));
            if (tracks.Count > 0) extras.Add(tracks.Count == 2 && Facing(tracks[0], tracks[1]) ? "a railway" : Things(tracks.Count, "track"));
            if (extras.Count == 0) return main;
            string rest = extras.Count == 1 ? extras[0] : string.Join(", ", extras.GetRange(0, extras.Count - 1)) + " and " + extras[extras.Count - 1];
            return main.Length > 0 ? main + ", with " + rest : rest;
        }

        /// <summary>The roads: how many, which are highways, and the angle where they cross or meet.</summary>
        private static string Motor(List<Leg> legs, int highways)
        {
            switch (legs.Count)
            {
                case 0: return "";
                case 1: return legs[0].Class == LegClass.Highway ? "one highway end" : "one road end";
                case 2: return Kinds(legs.Count, highways, "two highways", "a highway and a road", "two roads") + " meeting at " + Degrees(Between(legs[0], legs[1]));
                case 3:
                    for (int a = 0; a < 3; a++)
                        for (int b = a + 1; b < 3; b++)
                        {
                            if (!Facing(legs[a], legs[b])) continue;
                            var branch = legs[3 - a - b];
                            float angle = math.min(Between(branch, legs[a]), Between(branch, legs[b]));
                            bool straight = legs[a].Class == LegClass.Highway && legs[b].Class == LegClass.Highway;
                            bool highway = branch.Class == LegClass.Highway;
                            string kind = straight ? (highway ? "a highway ending at another" : "a road ending at a highway")
                                : highway ? "a highway ending at a road" : "a road ending at another";
                            return kind + " at " + Degrees(angle);
                        }
                    return highways == 3 ? "three highways meeting" : "three roads meeting";
            }
            // Pairs facing each other across the gap are roads crossing it.
            var used = new bool[legs.Count];
            var crossing = new List<(Leg A, Leg B)>();
            for (int a = 0; a < legs.Count; a++)
                for (int b = a + 1; b < legs.Count; b++)
                    if (!used[a] && !used[b] && Facing(legs[a], legs[b])) { used[a] = used[b] = true; crossing.Add((legs[a], legs[b])); }
            int through = 0, throughHighways = 0;
            foreach (var (a, b) in crossing) { through++; if (a.Class == LegClass.Highway && b.Class == LegClass.Highway) throughHighways++; }
            if (legs.Count == 4 && through == 2)
            {
                float angle = Between(crossing[0].A, crossing[1].A);
                angle = math.min(angle, 180f - angle);
                string kind = throughHighways == 2 ? "two highways crossing" : throughHighways == 1 ? "a highway crossing a road" : "two roads crossing";
                return kind + " at " + Degrees(angle);
            }
            if (highways == legs.Count) return Number(legs.Count) + " highways meeting";
            return Number(legs.Count) + " roads meeting" + (highways == 0 ? "" : highways == 1 ? ", one a highway" : ", " + Number(highways) + " of them highways");
        }

        private static bool Facing(Leg a, Leg b) => math.dot(a.Heading, b.Heading) < -0.85f;

        private static string Kinds(int count, int highways, string all, string mixed, string none) => highways == count ? all : highways > 0 ? mixed : none;

        /// <summary>The angle between two legs as the player sees them, 0–180°.</summary>
        private static float Between(Leg a, Leg b) => math.degrees(math.acos(math.clamp(math.dot(-a.Heading, -b.Heading), -1f, 1f)));

        private static string Degrees(float angle) => string.Format(CultureInfo.InvariantCulture, "{0:0}°", angle);

        private static string Things(int count, string thing) => (count == 1 ? "one" : Number(count)) + " " + thing + (count == 1 ? "" : "s");

        private static string Number(int count)
        {
            string[] words = { "no", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve" };
            return count < words.Length ? words[count] : count.ToString(CultureInfo.InvariantCulture);
        }

    }
}
