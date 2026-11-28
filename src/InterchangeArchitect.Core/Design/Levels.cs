// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>Two roads crossing in plan: where along each, how squarely, and which goes over.</summary>
    internal sealed class Crossing
    {
        public int A, B;
        public float StationA, StationB;
        public float Sine;
        public int Decision = -1;

        /// <summary>An existing road the plan may only pass over.</summary>
        public SiteObstacle Fixed;
        public float FixedHeight;

        public bool AOver;
        public int Over => AOver ? A : B;
        public int Under => AOver ? B : A;
        public float OverStation => AOver ? StationA : StationB;
        public float UnderStation => AOver ? StationB : StationA;

        /// <summary>Half the length along the upper road whose deck lies over the lower road's whole width (GAME-FACTS 2), plus 0.5 m.</summary>
        public float HalfSpan(Strand over, float underHalfWidth) =>
            (underHalfWidth + 0.5f) / Sine + (over.HalfWidth + 0.5f) * math.sqrt(math.max(0f, 1f - Sine * Sine)) / Sine;

        /// <summary>Half the length along the upper road where no node may stand: its pillar would be on the road below (GAME-FACTS 5).</summary>
        public float PillarSpan(float underHalfWidth) => Standards.PillarClear(underHalfWidth) / Sine;

        /// <summary>
        /// Half the stretch held at the crossing's height: the deck over the road and the no-node zone round it. The piece over
        /// the crossing ends at its edges, both ends at full height, so the straight line the game draws between them clears
        /// the road too (GAME-FACTS 3).
        /// </summary>
        public float Span(Strand over, float underHalfWidth) => math.max(HalfSpan(over, underHalfWidth), PillarSpan(underHalfWidth) + 1f);
    }

    /// <summary>
    /// The vertical design (PRD FR-9): find every crossing in plan, decide which road goes over (one decision per pair of
    /// corridors, tried exhaustively up to 2^8 as the lapsed patent CN103593491B does, greedily above), and solve every road's
    /// profile within its grade so each crossing has its clearance.
    ///
    /// A profile is the ground as nearly as the grade allows, lifted where a crossing needs it: each crossing's required
    /// height casts a cone falling away at the grade, each pinned end a cone either way, and the road keeps to the ground
    /// clamped between the highest lower cone and the lowest upper cone. If they cross, the road can't make it.
    /// </summary>
    internal static class Levels
    {
        private const int ExhaustiveDecisions = 8;

        public static List<Crossing> Find(Layout layout)
        {
            var crossings = new List<Crossing>();
            var strands = layout.Strands;
            var buckets = new SpatialBuckets<(int Strand, int Segment)>(32f);
            foreach (var strand in strands)
                for (int segment = 0; segment + 1 < strand.Points.Length; segment++)
                    buckets.Add(math.min(strand.Points[segment], strand.Points[segment + 1]), math.max(strand.Points[segment], strand.Points[segment + 1]), (strand.Id, segment));
            var near = new List<(int, int)>();
            var seen = new HashSet<long>();
            foreach (var a in strands)
                for (int i = 0; i + 1 < a.Points.Length; i++)
                {
                    near.Clear();
                    buckets.Within((a.Points[i] + a.Points[i + 1]) * 0.5f, Layout.Step, near);
                    foreach (var (other, j) in near)
                    {
                        if (other < a.Id || (other == a.Id && j <= i + 1)) continue;
                        if (!seen.Add(((long)a.Id << 48) ^ ((long)i << 32) ^ ((long)other << 16) ^ j)) continue;
                        var b = strands[other];
                        if (!Plan.Intersect(a.Points[i], a.Points[i + 1], b.Points[j], b.Points[j + 1], out float alongA, out float alongB)) continue;
                        float stationA = math.lerp(a.Stations[i], a.Stations[i + 1], alongA), stationB = math.lerp(b.Stations[j], b.Stations[j + 1], alongB);
                        if (AtSharedNode(layout, a, stationA, b, stationB)) continue;
                        float sine = math.abs(Plan.Cross(math.normalizesafe(a.Points[i + 1] - a.Points[i]), math.normalizesafe(b.Points[j + 1] - b.Points[j])));
                        // One crossing, however many sample segments it touches.
                        bool duplicate = false;
                        foreach (var existing in crossings)
                            if (existing.A == a.Id && existing.B == b.Id && math.abs(existing.StationA - stationA) < 8f && math.abs(existing.StationB - stationB) < 8f) { duplicate = true; break; }
                        if (duplicate) continue;
                        crossings.Add(new Crossing { A = a.Id, B = b.Id, StationA = stationA, StationB = stationB, Sine = math.max(0.05f, sine) });
                    }
                }
            // Existing roads nearby are always below.
            foreach (var road in layout.Site.Obstacles)
            {
                if (road.Kind != ObstacleKind.Road && road.Kind != ObstacleKind.Rail) continue;
                foreach (var a in strands)
                    for (int i = 0; i + 1 < a.Points.Length; i++)
                        for (int j = 0; j + 1 < road.Points.Length; j++)
                            if (Plan.Intersect(a.Points[i], a.Points[i + 1], road.Points[j], road.Points[j + 1], out float alongA, out float alongB))
                            {
                                float sine = math.abs(Plan.Cross(math.normalizesafe(a.Points[i + 1] - a.Points[i]), math.normalizesafe(road.Points[j + 1] - road.Points[j])));
                                crossings.Add(new Crossing
                                {
                                    A = a.Id, B = -1, StationA = math.lerp(a.Stations[i], a.Stations[i + 1], alongA), Sine = math.max(0.05f, sine),
                                    Fixed = road, FixedHeight = math.lerp(road.Heights[j], road.Heights[j + 1], alongB), AOver = true,
                                });
                            }
            }
            return crossings;
        }

        /// <summary>
        /// Roads sharing a node touch there by design; that one point is not a crossing. Anywhere else they cross, even close
        /// to the node (a ramp curling back over the road it left), they need the full gap.
        /// </summary>
        private static bool AtSharedNode(Layout layout, Strand a, float stationA, Strand b, float stationB)
        {
            if (a.Id == b.Id) return math.abs(stationA - stationB) < 30f;
            float2 point = a.Path.PointAt(stationA);
            foreach (var node in layout.Nodes)
                if (a.Touches(node.Id) && b.Touches(node.Id) && math.distance(node.Position, point) < 3f) return true;
            return false;
        }

        /// <summary>
        /// Chooses which road goes over at each crossing and solves the profiles; false when no choice lets every road keep
        /// its grade. Writes the heights into the strands.
        /// </summary>
        public static bool Solve(Layout layout, List<Crossing> crossings, Weights weights, out string failure)
        {
            failure = null;
            var strands = layout.Strands;
            foreach (var strand in strands)
            {
                strand.Original = new float[strand.Points.Length];
                for (int k = 0; k < strand.Points.Length; k++) strand.Original[k] = layout.Site.Ground(strand.Points[k]);
                strand.Heights = new float[strand.Points.Length];
            }
            // One decision per pair of corridors (or one corridor crossing itself).
            var decisions = new Dictionary<long, int>();
            foreach (var crossing in crossings)
            {
                if (crossing.Fixed != null) continue;
                int p = strands[crossing.A].Corridor, q = strands[crossing.B].Corridor;
                long key = ((long)math.min(p, q) << 32) | (uint)math.max(p, q);
                if (!decisions.TryGetValue(key, out int decision)) decisions[key] = decision = decisions.Count;
                crossing.Decision = decision;
            }
            int count = decisions.Count;
            bool[] best = null;
            float bestCost = float.MaxValue;
            string lastFailure = "the ramps can't climb over each other within their grades";
            void Try(bool[] choice)
            {
                Orient(layout, crossings, choice);
                if (!Profiles(layout, crossings, out string why)) { lastFailure = why ?? lastFailure; return; }
                float cost = VerticalCost(layout, crossings, weights);
                if (cost < bestCost - 1e-4f) { bestCost = cost; best = (bool[])choice.Clone(); }
            }
            if (count <= ExhaustiveDecisions)
            {
                for (int mask = 0; mask < (1 << count); mask++)
                {
                    var choice = new bool[count];
                    for (int bit = 0; bit < count; bit++) choice[bit] = (mask & (1 << bit)) != 0;
                    Try(choice);
                }
            }
            else
            {
                // ponytail: greedy flips above 2^8 (0.4's 4-leg stacks); a branch and bound if they leave good designs behind.
                var choice = new bool[count];
                Try(choice);
                for (int pass = 0; pass < 2; pass++)
                    for (int bit = 0; bit < count; bit++)
                    {
                        choice[bit] = !choice[bit];
                        float before = bestCost;
                        Try(choice);
                        if (!(bestCost < before)) choice[bit] = !choice[bit];
                        else choice = (bool[])best.Clone();
                    }
            }
            if (best == null) { failure = lastFailure; return false; }
            Orient(layout, crossings, best);
            Profiles(layout, crossings, out _);
            return true;
        }

        /// <summary>Applies a choice: decision false puts the higher corridor id over (ramps over trunks over main lines).</summary>
        private static void Orient(Layout layout, List<Crossing> crossings, bool[] choice)
        {
            foreach (var crossing in crossings)
            {
                if (crossing.Fixed != null) continue;
                int p = layout.Strands[crossing.A].Corridor, q = layout.Strands[crossing.B].Corridor;
                bool flip = choice[crossing.Decision];
                if (p == q) crossing.AOver = (crossing.StationA > crossing.StationB) != flip;
                else crossing.AOver = (p > q) != flip;
            }
        }

        public static float UnderHalfWidth(Layout layout, Crossing crossing) =>
            crossing.Fixed != null ? crossing.Fixed.HalfWidth : layout.Strands[crossing.Under].HalfWidth;

        /// <summary>Solves every profile, owners before the roads pinned to them, until nothing moves.</summary>
        private static bool Profiles(Layout layout, List<Crossing> crossings, out string failure)
        {
            failure = null;
            var strands = layout.Strands;
            foreach (var strand in strands) Array.Copy(strand.Original, strand.Heights, strand.Original.Length);
            for (int round = 0; round < 8; round++)
            {
                float moved = 0f;
                // Main lines, trunks and the crossroad own the nodes ramps hang off, so they go first.
                for (int pass = 0; pass < 2; pass++)
                    foreach (var strand in strands)
                    {
                        bool owner = strand.Role == Role.Mainline || strand.Role == Role.Trunk || strand.Role == Role.Crossroad || strand.Role == Role.Split;
                        if (owner != (pass == 0)) continue;
                        if (!Profile(layout, strand, crossings, out float change)) { failure = "a road can't climb or drop to where it has to be within its grade"; return false; }
                        moved = math.max(moved, change);
                    }
                if (moved < 0.02f) break;
            }
            return true;
        }

        /// <summary>The height of a node: an open end's own, else the road it sits on.</summary>
        public static float NodeHeight(Layout layout, int node, int asking, out bool known)
        {
            var n = layout.Nodes[node];
            known = true;
            if (!float.IsNaN(n.FixedHeight)) return n.FixedHeight;
            if (n.Host >= 0 && n.Host != asking) return HeightAt(layout.Strands[n.Host], n.HostStation);
            // A fork or join belongs to the trunk that ends there.
            foreach (var strand in layout.Strands)
                if (strand.Role == Role.Trunk && strand.Id != asking && (strand.StartNode == node || strand.EndNode == node))
                    return HeightAt(strand, strand.StartNode == node ? 0f : strand.Path.Length);
            known = false;
            return 0f;
        }

        public static float HeightAt(Strand strand, float station)
        {
            var stations = strand.Stations;
            if (station <= 0f) return strand.Heights[0];
            int last = stations.Length - 1;
            if (station >= stations[last]) return strand.Heights[last];
            float step = stations[last] / last;
            int index = math.min(last - 1, (int)(station / step));
            float fraction = (station - stations[index]) / math.max(1e-4f, stations[index + 1] - stations[index]);
            return math.lerp(strand.Heights[index], strand.Heights[index + 1], math.saturate(fraction));
        }

        public static float GroundAt(Strand strand, float station)
        {
            int last = strand.Stations.Length - 1;
            float step = strand.Stations[last] / last;
            int index = math.clamp((int)math.round(station / step), 0, last);
            return strand.Original[index];
        }

        /// <summary>
        /// Planned a little over the 8 m: both roads are built as straight lines between their piece ends, which can sit a few
        /// centimetres off the profile on either road.
        /// </summary>
        private const float PlanningMargin = 0.4f;

        /// <summary>How high a road must be over a crossing: 8 m deck to deck over the road below (GAME-FACTS 2).</summary>
        public static float Required(Layout layout, Crossing crossing)
        {
            if (crossing.Fixed != null) return crossing.FixedHeight + Standards.CrossingGap + PlanningMargin;
            // The lower road may climb under the deck: its highest point beneath it counts.
            var under = layout.Strands[crossing.Under];
            var over = layout.Strands[crossing.Over];
            float reach = crossing.HalfSpan(under, over.HalfWidth) + 1f;
            float highest = float.MinValue;
            for (float offset = -reach; offset <= reach; offset += 2f)
                highest = math.max(highest, HeightAt(under, crossing.UnderStation + offset));
            return math.max(highest, HeightAt(under, crossing.UnderStation + reach)) + Standards.CrossingGap + PlanningMargin;
        }

        private static bool Profile(Layout layout, Strand strand, List<Crossing> crossings, out float change)
        {
            change = 0f;
            int count = strand.Points.Length;
            var stations = strand.Stations;
            float grade = strand.Grade;
            var lower = new float[count];
            var upper = new float[count];
            for (int k = 0; k < count; k++) { lower[k] = float.MinValue; upper[k] = float.MaxValue; }
            foreach (var crossing in crossings)
            {
                if (crossing.Over != strand.Id) continue;
                float required = Required(layout, crossing);
                // One sample further each way, so the stretch's exact edges (between samples) are at full height too.
                float half = crossing.Span(strand, UnderHalfWidth(layout, crossing)) + Layout.Step;
                float at = crossing.OverStation;
                for (int k = 0; k < count; k++)
                    if (math.abs(stations[k] - at) <= half) lower[k] = math.max(lower[k], required);
            }
            // Cones: no lower bound may need a climb steeper than the grade.
            for (int k = 1; k < count; k++) lower[k] = math.max(lower[k], lower[k - 1] - grade * (stations[k] - stations[k - 1]));
            for (int k = count - 2; k >= 0; k--) lower[k] = math.max(lower[k], lower[k + 1] - grade * (stations[k + 1] - stations[k]));
            float start = NodeHeight(layout, strand.StartNode, strand.Id, out bool pinnedStart);
            float end = NodeHeight(layout, strand.EndNode, strand.Id, out bool pinnedEnd);
            for (int k = 0; k < count; k++)
            {
                if (pinnedStart) { lower[k] = math.max(lower[k], start - grade * stations[k]); upper[k] = math.min(upper[k], start + grade * stations[k]); }
                float toEnd = stations[count - 1] - stations[k];
                if (pinnedEnd) { lower[k] = math.max(lower[k], end - grade * toEnd); upper[k] = math.min(upper[k], end + grade * toEnd); }
                if (lower[k] > upper[k] + 0.05f) return false;
            }
            var heights = strand.Heights;
            var previous = (float[])heights.Clone();
            for (int k = 0; k < count; k++) heights[k] = math.clamp(strand.Original[k], lower[k], math.max(lower[k], upper[k]));
            if (pinnedStart) heights[0] = start;
            if (pinnedEnd) heights[count - 1] = end;
            // Limit the grade between neighbours both ways; the bounds above are themselves within the grade, so this stays inside them.
            for (int pass = 0; pass < 6; pass++)
            {
                bool moved = false;
                for (int k = 1; k < count; k++)
                {
                    if (k == count - 1 && pinnedEnd) continue;
                    float most = grade * (stations[k] - stations[k - 1]);
                    float limited = math.clamp(heights[k], heights[k - 1] - most, heights[k - 1] + most);
                    if (limited != heights[k]) { heights[k] = limited; moved = true; }
                }
                for (int k = count - 2; k >= 0; k--)
                {
                    if (k == 0 && pinnedStart) continue;
                    float most = grade * (stations[k + 1] - stations[k]);
                    float limited = math.clamp(heights[k], heights[k + 1] - most, heights[k + 1] + most);
                    if (limited != heights[k]) { heights[k] = limited; moved = true; }
                }
                if (!moved) break;
            }
            for (int k = 0; k < count; k++) change = math.max(change, math.abs(heights[k] - previous[k]));
            return true;
        }

        /// <summary>Which samples are bridge: over a crossing's footprint, or too high over the ground for a fill.</summary>
        public static void MarkBridges(Layout layout, List<Crossing> crossings)
        {
            foreach (var strand in layout.Strands)
            {
                strand.Bridge = new bool[strand.Points.Length];
                for (int k = 0; k < strand.Points.Length; k++) strand.Bridge[k] = strand.Heights[k] - strand.Original[k] > Standards.FillLimit;
            }
            foreach (var crossing in crossings)
            {
                var over = layout.Strands[crossing.Over];
                float half = crossing.Span(over, UnderHalfWidth(layout, crossing));
                for (int k = 0; k < over.Points.Length; k++)
                    if (math.abs(over.Stations[k] - crossing.OverStation) <= half) over.Bridge[k] = true;
            }
        }

        /// <summary>The cost of a vertical choice: bridge deck, height, earth moved, levels, weighted by the Priority.</summary>
        private static float VerticalCost(Layout layout, List<Crossing> crossings, Weights weights)
        {
            MarkBridges(layout, crossings);
            float deck = 0f, earth = 0f, highest = 0f;
            foreach (var strand in layout.Strands)
                for (int k = 1; k < strand.Points.Length; k++)
                {
                    float run = strand.Stations[k] - strand.Stations[k - 1];
                    float rise = strand.Heights[k] - strand.Original[k];
                    highest = math.max(highest, rise);
                    if (strand.Bridge[k]) deck += run * strand.Width;
                    else earth += math.abs(rise) * (strand.Width + 2f * Standards.Shoulder + math.abs(rise) / Standards.BankGrade) * run;
                }
            return weights[Term.BridgeArea] * deck / Score.Scale(Term.BridgeArea) + weights[Term.Earthwork] * earth / Score.Scale(Term.Earthwork)
                + weights[Term.Height] * highest / Score.Scale(Term.Height) + weights[Term.Levels] * LevelCount(layout, crossings) / Score.Scale(Term.Levels);
        }

        /// <summary>
        /// Road levels at the busiest point (as the catalogue counts them): at each crossing, the distinct heights of every
        /// road passing within a few metres, a band of 5 m apart counting as a level.
        /// </summary>
        public static int LevelCount(Layout layout, List<Crossing> crossings)
        {
            int most = 1;
            var heights = new List<float>();
            foreach (var crossing in crossings)
            {
                if (crossing.Fixed != null) continue;
                float2 point = layout.Strands[crossing.Over].Path.PointAt(crossing.OverStation);
                heights.Clear();
                foreach (var strand in layout.Strands)
                {
                    float nearest = float.MaxValue, height = 0f;
                    for (int k = 0; k < strand.Points.Length; k++)
                    {
                        float distance = math.distancesq(strand.Points[k], point);
                        if (distance < nearest) { nearest = distance; height = strand.Heights[k]; }
                    }
                    if (math.sqrt(nearest) <= strand.HalfWidth + 6f) heights.Add(height);
                }
                heights.Sort();
                int levels = heights.Count > 0 ? 1 : 0;
                for (int i = 1; i < heights.Count; i++) if (heights[i] - heights[i - 1] >= 5f) levels++;
                most = math.max(most, levels);
            }
            return most;
        }
    }
}
