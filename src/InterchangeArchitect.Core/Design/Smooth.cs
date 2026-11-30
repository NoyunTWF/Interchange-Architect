// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>
    /// The smooth pass on a design's plan, between the layout and the levels, so the levels, the score and the rules all see
    /// the smoothed roads (the way "smooth" works in the game's road tools, done here before anything is built). Its other
    /// halves are in Levels (crests rounded over the decks, the city road's grade carried on, a fork's branches level along
    /// their taper) and Pieces (even pieces on curves, finer ones on raised vertical curves, a split cut where it has parted).
    /// - Transition spirals: wherever a road's curvature jumps (a straight into a loop, one arc into a tighter one) it now
    ///   changes steadily over a spiral, by easing the curvature with a moving average. An average is never sharper than the
    ///   values it averages and keeps the total turn; small wiggles shorter than the spiral average out too.
    /// - Each smoothed stretch then ends exactly where and how it ended before, the way a spiral is set out: the straights
    ///   either side of a curve lengthen or shorten while the curve keeps its radius (a few Gauss-Newton steps; gentle changes
    ///   of curvature only where a stretch has no straight to work with). Everything along the road past a stretch moves
    ///   with it, so nodes and attachments stay where they are on the plan.
    /// - Left as laid: leads (where a ramp parts from or joins the road beside it), a two-way road's split, the stretch round
    ///   every attachment, the first piece the game merges into the city's road (GAME-FACTS 9), and any road whose smoothed
    ///   line would come closer to a road beside it, leave the area or enter a building or water, curve under the rules' least
    ///   radius, or move more than 2.5 m.
    /// </summary>
    internal static class Smooth
    {
        /// <summary>The spirals are written as arcs this long: the curvature steps by a tiny amount at each.</summary>
        private const float Step = 2f;

        /// <summary>A spiral is half as long as the tightest radius in its stretch, within these.</summary>
        private const float ShortestSpiral = 20f, LongestSpiral = 60f;

        /// <summary>
        /// The first piece from an open end: this long, at the city road's own grade (Levels), left as laid in plan and cut there
        /// (Pieces), because the game merges it into the city's road when it carries the same prefab on (GAME-FACTS 9).
        /// </summary>
        public const float CityPiece = 40f;

        /// <summary>Room kept untouched round each node part-way along a road and past each lead.</summary>
        private const float AttachmentRoom = 30f, LeadMargin = 5f;

        /// <summary>How much tighter than the tightest curve it was laid with a smoothed curve may come out.</summary>
        internal const float MostTightening = 1.04f;

        /// <summary>The most a smoothed road may move sideways from where it was laid (the layout kept its gaps with this to spare).</summary>
        private const float MostShift = 2.5f;

        /// <summary>Tests' window into stretches left as they were, and why.</summary>
        internal static System.Action<string> Note;

        /// <summary>
        /// Tests' switch to leave parts of the pass out, by name ("plan", "shoulders", "city", "joins", "cuts", "splitcut",
        /// "citycut", "vertical", "fit"), to see what each does.
        /// </summary>
        internal static string Without = "";

        internal static bool On(string part) => Without.IndexOf(part, System.StringComparison.Ordinal) < 0;

        /// <summary>Roads meeting others at grade keep their shapes (their junction corners were laid for them).</summary>
        private static bool Eligible(Role role) => role != Role.Street && role != Role.Path && role != Role.Track && role != Role.Ring && role != Role.Crossroad;

        /// <summary>Smooths the layout's roads; returns how to put them back as laid (null when nothing changed).</summary>
        public static System.Action Plan(Layout layout)
        {
            if (!On("plan") || layout.Plain) return null;
            // Every road is judged against the others as laid, then all the smoothed ones take their new lines at once.
            var reshaped = new List<(Strand Strand, Path Path, List<(float From, float By)> Moves)>();
            foreach (var strand in layout.Strands)
            {
                if (!Eligible(strand.Role) || strand.StartNode == strand.EndNode) continue;
                var path = strand.Path;
                // A stretch whose straights came out longer or shorter moves everything past it along the road by as much.
                var moves = new List<(float From, float By)>();
                float shift = 0f;
                foreach (var (from, to) in Stretches(layout, strand))
                {
                    var eased = Ease(path, from + shift, to + shift, RadiusFloor(strand));
                    if (eased == null) continue;
                    float longer = eased.Length - path.Length;
                    if (math.abs(longer) > 1e-4f) moves.Add((to + shift, longer));
                    shift += longer;
                    path = eased;
                }
                if (path == strand.Path) continue;
                // Never closer to another road than it was laid, where the two are near: the layout kept its gaps on purpose.
                if (layout.Crowds(strand, path, out string why)) { Note?.Invoke($"{strand.Role} {strand.Id}: closer to another road, {why}"); continue; }
                // Nor out of the area or into a building or water the layout kept it clear of.
                string outside = layout.Outside(path.Sample(Layout.Step, out _));
                if (outside != null) { Note?.Invoke($"{strand.Role} {strand.Id}: {outside}"); continue; }
                foreach (var (from, by) in moves) Restation(layout, strand, from, by);
                reshaped.Add((strand, path, moves));
            }
            if (reshaped.Count == 0) return null;
            foreach (var (strand, path, _) in reshaped) Layout.Reshape(strand, path);
            layout.Reindex();
            return () =>
            {
                foreach (var (strand, _, moves) in reshaped)
                {
                    for (int i = moves.Count - 1; i >= 0; i--) Restation(layout, strand, moves[i].From + moves[i].By, -moves[i].By);
                    Layout.Reshape(strand, strand.Laid);
                    strand.Laid = null;
                }
                layout.Reindex();
            };
        }

        /// <summary>
        /// The tightest a smoothed road may curve: the rules' least radius for it, with a tenth more for the cubic's following
        /// and the rules' sampled radius.
        /// </summary>
        internal static float RadiusFloor(Strand strand) =>
            Rules.LeastRadius(strand.Role, strand.Class, strand.Width) * 1.1f;

        /// <summary>Everything placed along a road from a station on moves along it by so much (its places on the plan stay).</summary>
        private static void Restation(Layout layout, Strand strand, float from, float by)
        {
            for (int i = 0; i < strand.Attachments.Count; i++)
                if (strand.Attachments[i].Station >= from) strand.Attachments[i] = (strand.Attachments[i].Station + by, strand.Attachments[i].Node, strand.Attachments[i].Kind);
            foreach (var node in layout.Nodes)
                if (node.Host == strand.Id && node.HostStation >= from) node.HostStation += by;
            for (int i = 0; i < strand.LaneChanges.Count; i++)
                if (strand.LaneChanges[i].Station >= from) strand.LaneChanges[i] = (strand.LaneChanges[i].Station + by, strand.LaneChanges[i].Lanes);
        }

        /// <summary>The stretches of a road free to smooth: clear of its leads, splits, attachments and any city piece.</summary>
        private static List<(float From, float To)> Stretches(Layout layout, Strand strand)
        {
            float length = strand.Path.Length;
            var fixedZones = new List<(float From, float To)>();
            foreach (var (from, to) in Levels.NoCutZones(layout, strand, new List<Crossing>())) fixedZones.Add((from - LeadMargin, to + LeadMargin));
            foreach (var attachment in strand.Attachments) fixedZones.Add((attachment.Station - AttachmentRoom, attachment.Station + AttachmentRoom));
            // The piece the game merges into the city's road stays as laid: it carries the city road straight on.
            if (Merges(layout, strand, true)) fixedZones.Add((0f, CityPiece));
            if (Merges(layout, strand, false)) fixedZones.Add((length - CityPiece, length));
            fixedZones.Sort((x, y) => x.From.CompareTo(y.From));
            var stretches = new List<(float, float)>();
            float free = 0f;
            foreach (var (from, to) in fixedZones)
            {
                if (from - free >= 3f * ShortestSpiral) stretches.Add((free, math.min(from, length)));
                free = math.max(free, to);
            }
            if (length - free >= 3f * ShortestSpiral) stretches.Add((free, length));
            return stretches;
        }

        /// <summary>Whether the game will merge the road's piece at this end into the city's road it carries on (GAME-FACTS 9).</summary>
        internal static bool Merges(Layout layout, Strand strand, bool start)
        {
            var node = layout.Nodes[start ? strand.StartNode : strand.EndNode];
            if (node.Kind != NodeKind.OpenEnd || node.End < 0 || (start ? strand.SplitStart : strand.SplitEnd) > 0f) return false;
            return string.Equals(layout.Site.Request.Ends[node.End].Prefab, start ? strand.Prefab : strand.EndPrefab, System.StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The path with its curvature eased between two stations, its pose at both kept; null when there is nothing to ease or
        /// it can't be put back.
        /// </summary>
        internal static Path Ease(Path path, float a, float b, float floor = 0f)
        {
            float span = b - a;
            int count = math.max(3, (int)math.ceil(span / Step));
            float ds = span / count;
            var original = new float[count];
            for (int i = 0; i < count; i++) original[i] = path.TurnBetween(a + i * ds, a + (i + 1) * ds) / ds;
            float tightest = 0f;
            bool varies = false;
            for (int i = 0; i < count; i++)
            {
                tightest = math.max(tightest, math.abs(original[i]));
                if (i > 0 && math.abs(original[i] - original[i - 1]) > 1e-6f) varies = true;
            }
            if (!varies) return null;

            // The ease: a moving average a spiral long, padded past the stretch with the curvature the road has there, then
            // blended into exactly that curvature at both edges so nothing jumps where the stretch meets the road kept as laid.
            float before = a > 0.01f ? path.CurvatureAt(a - 0.01f) : original[0];
            float after = b < path.Length - 0.01f ? path.CurvatureAt(b + 0.01f) : original[count - 1];
            float spiral = math.min(math.clamp(0.5f / math.max(tightest, 1e-4f), ShortestSpiral, LongestSpiral), span / 3f);
            int half = math.max(1, (int)math.round(spiral / (2f * ds)));
            float Padded(int i) => i < 0 ? before : i >= count ? after : original[i];
            var eased = new float[count];
            for (int i = 0; i < count; i++)
            {
                float sum = 0f;
                for (int j = i - half; j <= i + half; j++) sum += Padded(j);
                float blend = math.smoothstep(0f, 1f, math.min(i + 0.5f, count - i - 0.5f) / half);
                eased[i] = math.lerp(i < count - 1 - i ? before : after, sum / (2 * half + 1), blend);
            }

            // Put the stretch's end back where it was, as a spiral is set out: the straights either side of each curve lengthen or
            // shorten (the curve keeps its radius), and one gentle change of curvature along the curves takes up what is left of
            // the turn. A stretch with no straights to work with (an S or a loop straight into a loop) changes its curves' shape
            // instead. Gauss-Newton, the heading counted over the stretch's length so metres weigh alike.
            float2 startPoint = path.PointAt(a), targetPoint = path.PointAt(b);
            float startAngle = path.AngleAt(a), targetAngle = path.AngleAt(b);
            var runs = new List<(int From, int To)>();
            for (int i = 0; i < count;)
            {
                if (eased[i] != 0f) { i++; continue; }
                int end = i;
                while (end < count && eased[end] == 0f) end++;
                // Long enough to give or take a few metres without vanishing.
                if ((end - i) * ds >= 20f) runs.Add((i, end));
                i = end;
            }
            // Unknowns: the three curvature changes, then each straight's change of length.
            int unknowns = 3 + runs.Count;
            var modes = new float[3][];
            for (int m = 0; m < 3; m++) modes[m] = new float[count];
            for (int i = 0; i < count; i++)
            {
                float x = (i + 0.5f) / count, envelope = math.sin(math.PI * x) * math.abs(eased[i]), centred = 2f * x - 1f;
                modes[0][i] = envelope;
                modes[1][i] = envelope * centred;
                modes[2][i] = envelope * (centred * centred - 1f / 3f);
            }
            var curvature = new float[count];
            var lengths = new float[count];
            var middles = new float2[count];
            var headings = new float[count];
            var unknown = new float[unknowns];
            bool fits = false;
            float3 last = float3.zero;
            for (int iteration = 0; iteration < 10; iteration++)
            {
                for (int i = 0; i < count; i++)
                {
                    curvature[i] = eased[i] + unknown[0] * modes[0][i] + unknown[1] * modes[1][i] + unknown[2] * modes[2][i];
                    lengths[i] = ds;
                }
                for (int r = 0; r < runs.Count; r++)
                    for (int i = runs[r].From; i < runs[r].To; i++) lengths[i] = math.max(0.05f, ds + unknown[3 + r] / (runs[r].To - runs[r].From));
                float2 point = startPoint;
                float angle = startAngle;
                for (int i = 0; i < count; i++)
                {
                    var cell = new Segment(point, angle, curvature[i], lengths[i]);
                    middles[i] = cell.PointAt(lengths[i] * 0.5f);
                    headings[i] = cell.AngleAt(lengths[i] * 0.5f);
                    point = cell.End;
                    angle = cell.EndAngle;
                }
                var error = new float3((angle - targetAngle) * span, point - targetPoint);
                last = new float3(angle - targetAngle, math.length(point - targetPoint), iteration);
                if (math.abs(angle - targetAngle) < 1e-4f && math.length(error.yz) < 0.01f) { fits = true; break; }
                // A turn at a cell turns the end with it and swings it at right angles to the line from the cell to the end; a
                // straight made longer carries the end on along it.
                var columns = new float3[unknowns];
                for (int m = 0; m < 3; m++)
                    for (int i = 0; i < count; i++)
                    {
                        float2 arm = point - middles[i];
                        columns[m] += modes[m][i] * lengths[i] * new float3(span, -arm.y, arm.x);
                    }
                for (int r = 0; r < runs.Count; r++)
                {
                    int middle = (runs[r].From + runs[r].To) / 2;
                    columns[3 + r] = new float3(0f, math.cos(headings[middle]), math.sin(headings[middle]));
                }
                // The smallest change that puts the end back: least norm, the curvature's share made dear so lengths do the work.
                // A curvature change is a hundred times dearer than metres of straight, scaled to what each moves the end.
                var weights = new float[unknowns];
                for (int u = 0; u < unknowns; u++) weights[u] = u < 3 ? 1e-4f / math.max(1e-6f, math.lengthsq(columns[u])) : 1f;
                var normal = float3x3.zero;
                for (int u = 0; u < unknowns; u++)
                {
                    normal.c0 += columns[u] * (weights[u] * columns[u].x);
                    normal.c1 += columns[u] * (weights[u] * columns[u].y);
                    normal.c2 += columns[u] * (weights[u] * columns[u].z);
                }
                // A touch of ridge keeps a stretch with little to work with from asking for wild changes.
                float scale = (normal.c0.x + normal.c1.y + normal.c2.z) / 3f;
                if (!(scale > 0f)) break;
                normal += float3x3.identity * (1e-7f * scale);
                float3 multiplier = math.mul(math.inverse(normal), error);
                if (!math.all(math.isfinite(multiplier))) break;
                for (int u = 0; u < unknowns; u++) unknown[u] -= weights[u] * math.dot(columns[u], multiplier);
            }
            if (!fits) { Note?.Invoke($"ease {a:0}-{b:0}: no fit ({runs.Count} straights, heading {last.x:0.0000} off, end {last.y:0.000} m off after {last.z + 1} steps)"); return null; }
            // Hardly tighter than the road was laid (with its ends and length kept, a spiral leaves the arc between a little
            // tighter), never past the floor (the rules' least radius with a margin), and never far from where it was laid.
            float allowed = math.max(tightest * 1.002f, math.min(tightest * MostTightening, floor > 0f ? 1f / floor : float.MaxValue));
            float along = a;
            for (int i = 0; i < count; i++)
            {
                // Measured to the nearest point of the road as laid, near the same distance along it (straights that grew push
                // the rest on).
                float moved = float.MaxValue;
                for (float near = -10f; near <= 10f; near += 1f)
                    moved = math.min(moved, math.distance(middles[i], path.PointAt(math.clamp(along + lengths[i] * 0.5f + near, a, b))));
                along += lengths[i];
                if (math.abs(curvature[i]) <= allowed + 1e-7f && moved <= MostShift) continue;
                Note?.Invoke($"ease {a:0}-{b:0}: " + (moved > MostShift ? $"moved {moved:0.0} m" : $"tighter {1f / math.abs(curvature[i]):0} m < {1f / tightest:0} m"));
                return null;
            }

            var smoothed = Path.From(path.StartPoint, path.StartAngle);
            Append(smoothed, path, 0f, a);
            // Cells of one curvature run on as one segment (a straight stays one line).
            float runLength = 0f;
            for (int i = 0; i < count; i++)
            {
                runLength += lengths[i];
                if (i + 1 == count || math.abs(curvature[i + 1] - curvature[i]) > 1e-7f) { smoothed.Arc(curvature[i], runLength); runLength = 0f; }
            }
            Append(smoothed, path, b, path.Length);
            return smoothed;
        }

        /// <summary>A stretch of one path appended to another, segment by segment from the other's end.</summary>
        private static void Append(Path into, Path from, float start, float end)
        {
            float travelled = 0f;
            foreach (var segment in from.Segments)
            {
                float a = math.max(start, travelled), b = math.min(end, travelled + segment.Length);
                if (b > a + 1e-4f) into.Arc(segment.Curvature, b - a);
                travelled += segment.Length;
            }
        }
    }
}
