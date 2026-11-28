// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>
    /// Many open ends of any mix (highways, streets, roads with bus or bike lanes, paths, tracks): a network, not one
    /// interchange.
    /// 1. The legs are read class by class: a divided road's halves pair only with their own class; paths and tracks, which
    ///    have no driving lanes, are two-way legs; every leg but a highway's stays two-way.
    /// 2. The highways' interchange comes first, from the grammar, searched as for a single interchange: the three or four
    ///    highway legs that make one, or two highway legs and the street crossing between them (a service interchange).
    /// 3. Then links, the least flexible first: tracks pair with their own kind, highway legs left over pair into through
    ///    roads, streets pair with streets and paths with paths, each pair the cheapest by length and turn. A street or path
    ///    left without a partner joins the nearest street or path square on, as a T.
    /// 4. Streets and paths that cross meet at a junction. Everything else that crosses is grade-separated by the level solver:
    ///    a main line keeps its level (a path over it is a footbridge), tracks keep low because they climb so gently.
    /// 5. Levels, ground, pieces and rules for the whole network at once. A link the levels or the rules can't fit is left
    ///    out, the latest placed first, and every end left over is reported with its reason.
    /// Everything runs in a fixed order, so the same request gives the same network.
    /// </summary>
    internal static class Network
    {
        /// <summary>How many of the interchange's best designs a network is built round (the best and two alternatives).</summary>
        private const int CoreDesigns = 3;

        /// <summary>Links dropped before a network gives up on a design.</summary>
        private const int MostDrops = 8;

        /// <summary>A crossing in a link's way costs about this much more road (a bridge or a junction).</summary>
        private const float CrossingCost = 60f;

        /// <summary>Tests' window into how links were placed (null: nothing kept).</summary>
        internal static List<string> Log;

        /// <summary>Junctions on a road stay this far apart, and this far from its ends.</summary>
        private const float JunctionGap = 24f;

        private const float LeastJunctionDegrees = 30f;

        /// <summary>Metres of link a degree of turn is worth when pairing ends.</summary>
        private const float TurnCost = 8f;

        /// <summary>The most a street or path pair turns in the first, straight-on round.</summary>
        private const float StraightDegrees = 35f;

        /// <summary>A straight pair is kept unless it is this many times longer than both ends' runs to a road already there.</summary>
        private const float TeeFactor = 1.5f;

        /// <summary>Whether a request is a network: anything but motor roads, or roads the single-interchange grammar doesn't take.</summary>
        public static bool Needed(PlanRequest request, Site site)
        {
            foreach (var end in request.Ends)
                if (end != null && Modes.FamilyOf(Modes.Of(end)) != Family.Motor) return true;
            return site.Kind == SiteKind.Unsupported;
        }

        private sealed class Link
        {
            public Leg From, To;
            public int Host = -1;
            public readonly List<int> Strands = new List<int>();
            public string Words = "";
        }

        private sealed class Core
        {
            public Site Site;
            public readonly List<Search.Result> Solved = new List<Search.Result>();
            public readonly HashSet<int> Ends = new HashSet<int>();
        }

        /// <summary>One network built round one interchange design (or none).</summary>
        private sealed class Attempt
        {
            public Layout Layout;
            public List<Crossing> Crossings;
            public readonly List<Link> Links = new List<Link>();
            public readonly Dictionary<Leg, string> Left = new Dictionary<Leg, string>();
            public string CoreLabel, CoreDescription, CoreKey = "";
            public float[] CoreMetrics;
            public int Steeper;
        }

        public static void Run(PlanRequest request, InterchangePlan plan, CancellationToken cancel)
        {
            var site = new Site(request) { Network = true };
            site.ReadLegs();
            plan.Messages.AddRange(site.Messages);
            string ends = Planner.Count(request.Ends.Length, "open end");
            if (site.Legs.Count < 2)
            {
                plan.SummaryLine = ends + ": nothing to join.";
                plan.Messages.Add("Draw the area over the open ends of at least two roads, paths or tracks.");
                foreach (var leg in site.Legs) Unconnected(plan, leg, "nothing else in the area to join");
                return;
            }
            var weights = Weights.For(request.Priority);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var core = FindCore(site, cancel, out string coreFailure);
            Log?.Add($"core {clock.ElapsedMilliseconds} ms");
            var designs = new List<Search.Result>();
            if (core != null)
                for (int i = 0; i < core.Solved.Count && designs.Count < CoreDesigns + 2; i++) designs.Add(core.Solved[i]);
            // A network with no interchange at all is the last resort (and the only try when the highways make none).
            designs.Add(null);

            InterchangePlan best = null;
            var labels = new HashSet<string>();
            string failure = null;
            int tried = 0;
            foreach (var design in designs)
            {
                cancel.ThrowIfCancellationRequested();
                if (best != null && (best.Alternatives.Count >= CoreDesigns - 1 || design == null)) break;
                tried++;
                clock.Restart();
                var built = Build(site, core, design, weights, cancel, out string why);
                Log?.Add($"network round {tried}: {clock.ElapsedMilliseconds} ms, {(built == null ? why : built.Label)}");
                if (built == null) { failure = failure ?? why; continue; }
                if (best == null) { best = built; labels.Add(built.Label); }
                else if (labels.Add(built.Label)) best.Alternatives.Add(built);
            }
            plan.DesignsTried = tried + (core?.Solved.Count ?? 0);
            plan.DesignsPassed = core?.Solved.Count ?? 0;
            if (best == null)
            {
                plan.SummaryLine = ends + ": no network fits.";
                plan.Messages.Add("No network passed every rule here (" + (failure ?? "nothing fits") + "). Try a bigger area or another Size.");
                foreach (var leg in site.Legs) Unconnected(plan, leg, "no network fits");
                return;
            }
            if (best.Pieces.Count == 0)
            {
                plan.SummaryLine = ends + ": nothing could be joined.";
                plan.Messages.AddRange(best.Messages);
                plan.Unconnected.AddRange(best.Unconnected);
                return;
            }
            plan.Pieces.AddRange(best.Pieces);
            plan.Joints.AddRange(best.Joints);
            plan.Movements.Clear();
            plan.Movements.AddRange(best.Movements);
            foreach (var pair in best.Metrics) plan.Metrics[pair.Key] = pair.Value;
            plan.Ground = best.Ground;
            plan.Cut = best.Cut;
            plan.Fill = best.Fill;
            plan.Score = best.Score;
            plan.DesignKey = best.DesignKey;
            plan.Label = best.Label;
            plan.Description = best.Description;
            plan.Reason = best.Reason;
            int highways = 0;
            foreach (var leg in site.Legs) if (leg.Class == LegClass.Highway) highways++;
            // Highways that could have met at an interchange but don't: say why.
            if (highways >= 3 && best.Metrics["interchange"] == 0f)
                plan.Messages.Add("The highways cross without an interchange: " + (coreFailure ?? "none of the interchange's designs fits round the rest of the network") + ". Draw a bigger area to join them.");
            plan.Messages.AddRange(best.Messages);
            plan.Unconnected.AddRange(best.Unconnected);
            plan.Alternatives.AddRange(best.Alternatives);
            plan.SummaryLine = string.Format(CultureInfo.InvariantCulture, "{0}, {1}: {2}.", ends, Planner.Count(plan.Movements.Count, "way") + " through", plan.Label);
        }

        // ── the interchange ──

        /// <summary>
        /// The highways' interchange: the highway legs that make one (all of them when three or four do; else the four, or
        /// three, closest together that do), or two highway legs and the two-way street crossing between them.
        /// </summary>
        private static Core FindCore(Site site, CancellationToken cancel, out string failure)
        {
            failure = null;
            var highways = new List<Leg>();
            foreach (var leg in site.Legs) if (leg.Class == LegClass.Highway) highways.Add(leg);
            var options = new List<(float Spread, List<Leg> Legs)>();
            if (highways.Count >= 3)
            {
                foreach (int size in new[] { 4, 3 })
                {
                    if (highways.Count < size) continue;
                    foreach (var subset in Subsets(highways, size))
                        options.Add((Spread(subset) + (size == 3 ? 1000f : 0f), subset));
                    if (highways.Count <= 4) break;
                }
            }
            else if (highways.Count == 2)
            {
                // The street crossing the highway between its two legs, nearest the middle.
                float2 a = highways[0].Mouth, b = highways[1].Mouth;
                for (int i = 0; i < site.Legs.Count; i++)
                    for (int j = i + 1; j < site.Legs.Count; j++)
                    {
                        Leg r0 = site.Legs[i], r1 = site.Legs[j];
                        if (!Modes.IsStreet(r0.Class) || !Modes.IsStreet(r1.Class) || !r0.TwoWay || !r1.TwoWay) continue;
                        if (math.dot(r0.Heading, r1.Heading) > -0.6f || !Plan.Intersect(a, b, r0.Mouth, r1.Mouth, out float along, out _)) continue;
                        options.Add((math.abs(along - 0.5f) * 1000f + math.distance(r0.Mouth, r1.Mouth), new List<Leg> { highways[0], highways[1], r0, r1 }));
                    }
            }
            options.Sort((x, y) => x.Spread.CompareTo(y.Spread));
            // Each option is a full search: only the most promising few.
            for (int i = 0; i < options.Count && i < 4; i++)
            {
                var include = new bool[site.Request.Ends.Length];
                foreach (var leg in options[i].Legs) { include[leg.In.End] = true; include[leg.Out.End] = true; }
                var coreSite = new Site(site.Request) { Include = include };
                coreSite.ReadLegs();
                if (coreSite.Kind != SiteKind.System3 && coreSite.Kind != SiteKind.System4 && coreSite.Kind != SiteKind.Service4) continue;
                var results = Search.Evaluate(coreSite, cancel);
                var core = new Core { Site = coreSite };
                foreach (var result in results) if (result.Failure == null) core.Solved.Add(result);
                if (core.Solved.Count == 0)
                {
                    failure = failure ?? (results.Count > 0 && results[0].Failure != null ? "no design fits (" + results[0].Failure + ")" : "no design fits");
                    continue;
                }
                core.Solved.Sort(Search.Compare);
                foreach (var leg in options[i].Legs) { core.Ends.Add(leg.In.End); core.Ends.Add(leg.Out.End); }
                return core;
            }
            return null;
        }

        private static IEnumerable<List<Leg>> Subsets(List<Leg> legs, int size)
        {
            var chosen = new int[size];
            for (int i = 0; i < size; i++) chosen[i] = i;
            while (true)
            {
                var subset = new List<Leg>();
                foreach (int index in chosen) subset.Add(legs[index]);
                yield return subset;
                int at = size - 1;
                while (at >= 0 && chosen[at] == legs.Count - size + at) at--;
                if (at < 0) yield break;
                chosen[at]++;
                for (int i = at + 1; i < size; i++) chosen[i] = chosen[i - 1] + 1;
            }
        }

        private static float Spread(List<Leg> legs)
        {
            float2 middle = float2.zero;
            foreach (var leg in legs) middle += leg.Mouth;
            middle /= legs.Count;
            float spread = 0f;
            foreach (var leg in legs) spread += math.distance(leg.Mouth, middle);
            return spread;
        }

        // ── one network ──

        private static InterchangePlan Build(Site site, Core core, Search.Result design, Weights weights, CancellationToken cancel, out string why)
        {
            why = null;
            var dropped = new Dictionary<(int, int), string>();
            for (int round = 0; round <= MostDrops; round++)
            {
                cancel.ThrowIfCancellationRequested();
                var attempt = Lay(site, core, design, dropped, out why);
                if (attempt == null) return null;
                // Levels for everything at once, steeper where the land needs it (as for one interchange).
                var timer = System.Diagnostics.Stopwatch.StartNew();
                attempt.Crossings = Levels.Find(attempt.Layout);
                string levels = null;
                int steeper = 0;
                for (; steeper < 3; steeper++)
                {
                    if (steeper > 0)
                        foreach (var strand in attempt.Layout.Strands)
                            strand.Grade = steeper == 1 ? math.min(Modes.SteepestGrade(strand.Class), strand.Grade * 1.5f) : math.min(Modes.SteepestGrade(strand.Class), Standards.SteepestGrade);
                    if (Levels.Solve(attempt.Layout, attempt.Crossings, weights, out levels)) break;
                }
                attempt.Steeper = steeper;
                Log?.Add($"   lay+levels {timer.ElapsedMilliseconds} ms, {attempt.Layout.Strands.Count} roads, {attempt.Crossings.Count} crossings, steeper {steeper}");
                if (steeper == 3)
                {
                    // Leave out the latest link that crosses anything, and try again.
                    var link = Latest(attempt, attempt.Crossings, null);
                    if (link == null) { why = levels; return null; }
                    Drop(attempt, link, dropped, "its levels don't fit (" + levels + ")");
                    continue;
                }
                Levels.MarkBridges(attempt.Layout, attempt.Crossings);
                var built = Materialise(site, core, design, attempt);
                var culprits = new HashSet<int>();
                var broken = Rules.Check(site.Request, built, culprits);
                if (broken.Count == 0) return built;
                var guilty = Latest(attempt, null, culprits);
                if (guilty == null) { why = broken[0]; return null; }
                Drop(attempt, guilty, dropped, broken[0]);
            }
            why = "too many links had to be left out";
            return null;
        }

        /// <summary>The interchange (built afresh), then every link but the dropped ones, then the junctions.</summary>
        private static Attempt Lay(Site site, Core core, Search.Result design, Dictionary<(int, int), string> dropped, out string why)
        {
            why = null;
            var attempt = new Attempt();
            var used = new HashSet<Leg>();
            if (design != null)
            {
                var layout = Grammar.Build(core.Site, design.Design);
                if (layout.Failure != null) { why = layout.Failure; return null; }
                attempt.Layout = layout;
                attempt.CoreLabel = Label.Name(layout, design.Design, (int)design.Metrics[(int)Term.Levels]);
                attempt.CoreDescription = Label.Describe(layout, (int)design.Metrics[(int)Term.Levels]);
                attempt.CoreKey = design.Design.Key;
                attempt.CoreMetrics = design.Metrics;
                foreach (var leg in site.Legs) if (core.Ends.Contains(leg.In.End)) used.Add(leg);
            }
            else attempt.Layout = new Layout(site);
            var layoutNow = attempt.Layout;

            // Tracks first (least flexible), then highways left over, then streets, then paths. Streets and paths first pair
            // only where they carry straight on, the rest join those as Ts; whatever is still free then pairs as it can.
            foreach (var family in new[] { Family.Rail, Family.Motor, Family.Walk })
            {
                if (family == Family.Rail) { Pairs(site, attempt, used, dropped, family, false); continue; }
                Pairs(site, attempt, used, dropped, family, true);
                Tees(site, attempt, used, dropped, family);
                Pairs(site, attempt, used, dropped, family, false);
                Tees(site, attempt, used, dropped, family);
            }
            foreach (var leg in site.Legs)
            {
                if (used.Contains(leg) || attempt.Left.ContainsKey(leg)) continue;
                string reason = null;
                foreach (var pair in dropped)
                    if (pair.Key.Item1 == leg.In.End || pair.Key.Item2 == leg.In.End) { reason = "its link was left out (" + pair.Value + ")"; break; }
                attempt.Left[leg] = reason ?? Why(leg, site.Legs);
            }
            Junctions(layoutNow);
            return attempt;
        }

        private static string Why(Leg leg, List<Leg> legs)
        {
            // Something it could have joined was there: the link didn't fit.
            foreach (var other in legs)
            {
                if (other == leg) continue;
                bool partner = leg.Class == LegClass.Highway ? other.Class == LegClass.Highway : !float.IsNaN(Modes.JoinCost(leg.Class, other.Class));
                if (partner && Modes.FamilyOf(leg.Class) != Family.Rail)
                    return "no link to another " + Words(other.Class) + " fits inside the area at its class's curves without running into other roads";
                if (partner) return "no link to the other " + Words(other.Class) + " fits inside the area at a track's curves without running into other roads";
            }
            switch (Modes.FamilyOf(leg.Class))
            {
                case Family.Rail: return "tracks join only their own kind of track, and no other " + Words(leg.Class) + " can be reached from here";
                case Family.Walk: return "no path or street it can reach without leaving the area or running into other roads";
                default:
                    return leg.Class == LegClass.Highway ? "highways join only highways (or a road crossing them at a service interchange), and none is left to meet it"
                        : leg.TwoWay ? "no street it can reach without leaving the area or running into other roads" : "a divided road joins only another divided road, and none can be reached";
            }
        }

        /// <summary>Pairs a family's free legs end to end, cheapest first.</summary>
        /// <param name="straight">
        /// Streets and paths only where they carry straight on (35° at most), and not where both would sooner run straight into a
        /// road already placed (a long link across everything reads as spaghetti; two Ts make a grid).
        /// </param>
        private static void Pairs(Site site, Attempt attempt, HashSet<Leg> used, Dictionary<(int, int), string> dropped, Family family, bool straight)
        {
            var candidates = new List<(float Cost, int A, int B)>();
            var legs = site.Legs;
            for (int i = 0; i < legs.Count; i++)
                for (int j = i + 1; j < legs.Count; j++)
                {
                    Leg a = legs[i], b = legs[j];
                    if (used.Contains(a) || used.Contains(b) || Modes.FamilyOf(a.Class) != family) continue;
                    if (dropped.ContainsKey((a.In.End, b.In.End))) continue;
                    float join = Modes.JoinCost(a.Class, b.Class);
                    if (float.IsNaN(join) && !(a.Class == LegClass.Highway && b.Class == LegClass.Highway)) continue;
                    if (float.IsNaN(join)) join = 0f;
                    if (a.KeptTwoWay != b.KeptTwoWay) continue;
                    float2 delta = b.Mouth - a.Mouth;
                    float distance = math.length(delta);
                    if (distance < 1f) continue;
                    // Each must lie ahead of the other: roads facing across the gap, not back to back.
                    float aheadA = math.dot(delta, a.Heading) / distance, aheadB = math.dot(-delta, b.Heading) / distance;
                    if (aheadA < 0.2f || aheadB < 0.2f) continue;
                    float turn = math.degrees(math.acos(math.clamp(math.dot(a.Heading, -b.Heading), -1f, 1f)));
                    bool highway = a.Class == LegClass.Highway;
                    float most = family == Family.Rail || highway ? 90f : straight ? StraightDegrees : 120f;
                    if (turn > most) continue;
                    if (straight && !highway && math.abs(Plan.Cross(math.normalizesafe(a.Heading - b.Heading), delta)) > 0.25f * distance) continue;
                    // A road carrying straight on beats a shorter one that turns: each degree of turn costs as much as 8 m.
                    candidates.Add((distance + TurnCost * turn + join, i, j));
                }
            candidates.Sort((x, y) => x.Cost != y.Cost ? x.Cost.CompareTo(y.Cost) : x.A != y.A ? x.A.CompareTo(y.A) : x.B.CompareTo(y.B));
            foreach (var (_, i, j) in candidates)
            {
                Leg a = legs[i], b = legs[j];
                if (used.Contains(a) || used.Contains(b)) continue;
                if (straight && a.Class != LegClass.Highway)
                {
                    float reachA = Ray(attempt.Layout, a), reachB = Ray(attempt.Layout, b);
                    if (reachA < float.MaxValue && reachB < float.MaxValue && math.distance(a.Mouth, b.Mouth) > TeeFactor * (reachA + reachB)) continue;
                }
                var link = a.KeptTwoWay ? TwoWayLink(site, attempt.Layout, a, b) : DividedLink(site, attempt.Layout, a, b);
                Log?.Add($"pair {a.Class} {a.Mouth} - {b.Class} {b.Mouth}: {(link == null ? "no fit" : "placed")}");
                if (link == null) continue;
                used.Add(a);
                used.Add(b);
                attempt.Links.Add(link);
            }
        }

        /// <summary>Joins each free street (or path) leg square on to the nearest road it may meet, as a T.</summary>
        private static void Tees(Site site, Attempt attempt, HashSet<Leg> used, Dictionary<(int, int), string> dropped, Family family)
        {
            foreach (var leg in site.Legs)
            {
                if (used.Contains(leg) || Modes.FamilyOf(leg.Class) != family || leg.Class == LegClass.Highway || !leg.KeptTwoWay) continue;
                if (dropped.ContainsKey((leg.In.End, -1))) continue;
                var link = Tee(site, attempt.Layout, leg);
                if (link == null) continue;
                used.Add(leg);
                attempt.Links.Add(link);
            }
        }

        private static float HalfWidth(Site site, Leg leg)
        {
            var end = site.Request.Ends[leg.In.End];
            int lanes = end.LanesIn + end.LanesOut;
            return (leg.KeptTwoWay ? (end.Width > 0f ? end.Width : Modes.DefaultWidth(leg.Class, lanes)) : Standards.OneWayWidth(leg.In.Lanes)) * 0.5f;
        }

        /// <summary>The cheapest CSC between two poses that the placed roads leave room for, at the largest radius that has one.</summary>
        private static Path Connect(Layout layout, float2 from, float fromAngle, float2 to, float toAngle, LegClass kind, float halfWidth,
            int endHost, float endLead, Path tail, out float radius)
        {
            radius = 0f;
            float design = Modes.DesignRadius(kind, layout.Standards), least = Modes.LeastRadius(kind);
            float expected = Plan.Wrap(toAngle - fromAngle);
            for (float scale = 1f; design * scale >= least * 0.999f; scale *= 0.7f)
            {
                float r = math.max(least, design * scale);
                Path best = null;
                float bestCost = float.MaxValue;
                foreach (var (s0, s1) in Layout.AllKinds)
                {
                    var csc = Path.Csc(from, fromAngle, to, toAngle, s0 * r, s1 * r);
                    if (csc == null || math.abs(csc.Turn - expected) > 0.05f) continue;
                    float turning = 0f;
                    foreach (var segment in csc.Segments) turning += math.abs(segment.Curvature) * segment.Length;
                    if (turning > math.abs(expected) + math.PI * 0.5f) continue;
                    var path = tail != null ? Path.From(from, fromAngle).Then(csc).Then(tail) : csc;
                    string why = layout.Clear(path, halfWidth, -1, -1, 0f, -1, endHost, endLead, out int crossings);
                    if (why != null) { Log?.Add($"   r {r:0} kind {s0},{s1}: {why}"); continue; }
                    float cost = path.Length + crossings * CrossingCost;
                    if (cost < bestCost) { bestCost = cost; best = path; }
                }
                if (best != null) { radius = r; return best; }
                if (r <= least) break;
            }
            return null;
        }

        private static Link TwoWayLink(Site site, Layout layout, Leg a, Leg b)
        {
            float half = HalfWidth(site, a);
            var path = Connect(layout, a.In.Node, a.In.Angle, b.Out.Node, b.Out.Angle, a.Class, half, -1, 0f, null, out float radius);
            if (path == null) return null;
            var strand = AddLink(site, layout, path, layout.EndNode(a.In), layout.EndNode(b.Out), a, b, half * 2f, radius);
            var link = new Link { From = a, To = b, Words = Words(a.Class) };
            link.Strands.Add(strand.Id);
            return link;
        }

        /// <summary>Two divided roads: each carriageway runs on to the other road's carriageway the same way.</summary>
        private static Link DividedLink(Site site, Layout layout, Leg a, Leg b)
        {
            var standards = layout.Standards;
            var role = Modes.RoleOf(a.Class);
            var paths = new Path[2];
            var pairs = new[] { (a.In, b.Out), (b.In, a.Out) };
            for (int k = 0; k < 2; k++)
            {
                var (from, to) = pairs[k];
                float radius = Modes.DesignRadius(a.Class, standards), least = Modes.LeastRadius(a.Class);
                paths[k] = layout.Through(from, to, role, radius, least);
                if (paths[k] == null) return null;
                float half = Standards.OneWayWidth(from.Lanes) * 0.5f;
                if (layout.Clear(paths[k], half, -1, -1, 0f, -1, -1, 0f, out _) != null) return null;
            }
            var link = new Link { From = a, To = b, Words = Words(a.Class) };
            int corridor = layout.Strands.Count + 1000;
            for (int k = 0; k < 2; k++)
            {
                var (from, to) = pairs[k];
                var strand = a.Class == LegClass.Highway ? Grammar.MainlineAlong(layout, from, to, paths[k], corridor)
                    : layout.AddStrand(role, paths[k], layout.EndNode(from), layout.EndNode(to), from.Lanes, Standards.OneWayWidth(from.Lanes), from.Prefab, corridor);
                strand.EndPrefab = to.Prefab;
                strand.Class = a.Class;
                strand.Grade = Modes.DesignGrade(a.Class, standards);
                strand.SplitStart = from.Approach?.Length ?? 0f;
                strand.SplitEnd = to.Approach?.Length ?? 0f;
                link.Strands.Add(strand.Id);
            }
            return link;
        }

        /// <summary>A free leg joined square on to a street or path already placed, at the cheapest point it can reach.</summary>
        private static Link Tee(Site site, Layout layout, Leg leg)
        {
            float half = HalfWidth(site, leg);
            var options = new List<(float Estimate, int Host, float Station, int Side)>();
            foreach (var host in layout.Strands)
            {
                if (!MayJoin(leg.Class, host)) continue;
                float length = host.Path.Length;
                for (float station = JunctionGap; station <= length - JunctionGap; station += 10f)
                {
                    if (!Free(host, station)) continue;
                    float2 point = host.Path.PointAt(station);
                    float distance = math.distance(point, leg.Mouth);
                    if (distance > 700f) continue;
                    int side = Plan.Cross(Plan.Direction(host.Path.AngleAt(station)), leg.Mouth - point) > 0f ? 1 : -1;
                    float2 into = -Plan.Left(Plan.Direction(host.Path.AngleAt(station))) * side;
                    // Turning towards the host costs: a T comes in fairly straight.
                    float turn = math.degrees(math.acos(math.clamp(math.dot(leg.Heading, into), -1f, 1f)));
                    options.Add((distance + 1.5f * turn, host.Id, station, side));
                }
            }
            options.Sort((x, y) => x.Estimate != y.Estimate ? x.Estimate.CompareTo(y.Estimate) : x.Host != y.Host ? x.Host.CompareTo(y.Host) : x.Station.CompareTo(y.Station));
            Path best = null;
            float bestCost = float.MaxValue, bestRadius = 0f;
            int bestHost = -1, checks = 0;
            float bestStation = 0f;
            foreach (var (estimate, hostId, station, side) in options)
            {
                if (checks >= 40 || estimate > bestCost) break;
                checks++;
                var host = layout.Strands[hostId];
                float2 point = host.Path.PointAt(station);
                float into = Plan.Angle(-Plan.Left(Plan.Direction(host.Path.AngleAt(station))) * side);
                float lead = host.HalfWidth + half + 4f;
                float2 start = point - Plan.Direction(into) * lead;
                var tail = Path.From(start, into).Line(lead);
                var path = Connect(layout, leg.In.Node, leg.In.Angle, start, into, leg.Class, half, hostId, lead + 2f, tail, out float radius);
                if (path == null) continue;
                if (path.Length < bestCost) { bestCost = path.Length; best = path; bestHost = hostId; bestStation = station; bestRadius = radius; }
            }
            if (best == null) return null;
            var joinHost = layout.Strands[bestHost];
            var node = layout.AddNode(NodeKind.Junction, joinHost.Path.PointAt(bestStation), bestHost, bestStation);
            var strand = AddLink(site, layout, best, layout.EndNode(leg.In), node.Id, leg, null, half * 2f, bestRadius);
            var link = new Link { From = leg, Host = bestHost, Words = Words(leg.Class) };
            link.Strands.Add(strand.Id);
            return link;
        }

        /// <summary>How far a leg runs straight ahead before it meets a road it may join; MaxValue when it meets none.</summary>
        private static float Ray(Layout layout, Leg leg)
        {
            const float far = 3000f;
            float2 end = leg.Mouth + leg.Heading * far;
            float nearest = float.MaxValue;
            foreach (var strand in layout.Strands)
            {
                if (!MayJoin(leg.Class, strand)) continue;
                for (int k = 0; k + 1 < strand.Points.Length; k++)
                    if (Plan.Intersect(leg.Mouth, end, strand.Points[k], strand.Points[k + 1], out float along, out _)) nearest = math.min(nearest, along * far);
            }
            return nearest;
        }

        /// <summary>A street meets streets (and a crossroad); a path meets paths, else a street.</summary>
        private static bool MayJoin(LegClass kind, Strand host)
        {
            if (Modes.IsStreet(kind)) return host.Role == Role.Street || host.Role == Role.Crossroad;
            if (Modes.FamilyOf(kind) == Family.Walk) return host.Role == Role.Path || host.Role == Role.Street || host.Role == Role.Crossroad;
            return false;
        }

        /// <summary>No junction, terminal or ramp node on the road within the junction gap of this station.</summary>
        private static bool Free(Strand host, float station)
        {
            if (station < JunctionGap || station > host.Path.Length - JunctionGap) return false;
            foreach (var attachment in host.Attachments) if (math.abs(attachment.Station - station) < JunctionGap) return false;
            if (host.SplitStart > 0f && station < host.SplitStart + JunctionGap) return false;
            if (host.SplitEnd > 0f && station > host.Path.Length - host.SplitEnd - JunctionGap) return false;
            return true;
        }

        private static Strand AddLink(Site site, Layout layout, Path path, int startNode, int endNode, Leg from, Leg to, float width, float radius)
        {
            var end = site.Request.Ends[from.In.End];
            int lanes = math.max(1, end.LanesIn + end.LanesOut);
            var strand = layout.AddStrand(Modes.RoleOf(from.Class), path, startNode, endNode, lanes, width, from.Prefab, layout.Strands.Count + 1000);
            strand.TwoWay = true;
            strand.EndPrefab = to?.Prefab ?? from.Prefab;
            strand.Class = from.Class;
            strand.Grade = Modes.DesignGrade(from.Class, layout.Standards);
            strand.DesignRadius = radius;
            return strand;
        }

        /// <summary>Where streets and paths cross each other they meet at grade: a junction node on both.</summary>
        private static void Junctions(Layout layout)
        {
            var crossings = Levels.Find(layout);
            foreach (var crossing in crossings)
            {
                if (crossing.Fixed != null || crossing.A == crossing.B) continue;
                Strand a = layout.Strands[crossing.A], b = layout.Strands[crossing.B];
                if (!Modes.MeetAtGrade(a.Role, b.Role)) continue;
                if (crossing.Sine < math.sin(math.radians(LeastJunctionDegrees))) continue;
                if (!Free(a, crossing.StationA) || !Free(b, crossing.StationB) || Crowded(layout, a, b, a.Path.PointAt(crossing.StationA))) continue;
                layout.Junction(a, crossing.StationA, b, crossing.StationB);
            }
        }

        /// <summary>
        /// Whether a third road passes over or under the point: a junction there would be lifted with the bridge, its pillar on
        /// the road below.
        /// </summary>
        private static bool Crowded(Layout layout, Strand a, Strand b, float2 point)
        {
            float reach = math.max(a.HalfWidth, b.HalfWidth);
            foreach (var other in layout.Strands)
            {
                if (other.Id == a.Id || other.Id == b.Id) continue;
                float near = reach + Standards.PillarClear(other.HalfWidth) + 2f;
                for (int k = 0; k + 1 < other.Points.Length; k++)
                    if (Plan.DistanceToSegment(point, other.Points[k], other.Points[k + 1], out _) < near) return true;
            }
            return false;
        }

        /// <summary>The latest-placed link among those crossing something (levels) or named by the rules.</summary>
        private static Link Latest(Attempt attempt, List<Crossing> crossings, HashSet<int> strands)
        {
            for (int i = attempt.Links.Count - 1; i >= 0; i--)
            {
                var link = attempt.Links[i];
                foreach (int strand in link.Strands)
                {
                    if (strands != null && strands.Contains(strand)) return link;
                    if (crossings != null)
                        foreach (var crossing in crossings)
                            if (crossing.A == strand || crossing.B == strand) return link;
                }
            }
            return null;
        }

        private static void Drop(Attempt attempt, Link link, Dictionary<(int, int), string> dropped, string reason)
        {
            dropped[link.To != null ? (link.From.In.End, link.To.In.End) : (link.From.In.End, -1)] = reason;
            Log?.Add($"dropped {link.From.Class} {link.From.Mouth}: {reason}");
        }

        // ── the plan ──

        private static InterchangePlan Materialise(Site site, Core core, Search.Result design, Attempt attempt)
        {
            var layout = attempt.Layout;
            var request = site.Request;
            var built = new InterchangePlan();
            Ground ground = request.ShapeGround ? Ground.Build(layout) : null;
            Pieces.Emit(layout, attempt.Crossings, ground, built);
            if (ground != null)
            {
                built.Ground = ground.ToRaster(site);
                built.Cut = ground.Cut;
                built.Fill = ground.Fill;
            }
            built.Movements.AddRange(Served(site, core, attempt));
            int streets = 0, paths = 0, tracks = 0, highways = 0, footbridges = 0, junctions = 0;
            foreach (var link in attempt.Links)
                switch (Modes.FamilyOf(link.From.Class))
                {
                    case Family.Rail: tracks++; break;
                    case Family.Walk: paths++; break;
                    default: if (link.From.Class == LegClass.Highway) highways++; else streets++; break;
                }
            foreach (var node in layout.Nodes) if (node.Kind == NodeKind.Junction) junctions++;
            foreach (var strand in layout.Strands)
                if (strand.Role == Role.Path && strand.Bridge != null && Array.IndexOf(strand.Bridge, true) >= 0) footbridges++;
            var parts = new List<string>();
            if (streets > 0) parts.Add(Planner.Count(streets, "street link"));
            if (highways > 0) parts.Add(Planner.Count(highways, "highway link"));
            if (junctions > 0) parts.Add(Planner.Count(junctions, "junction"));
            if (paths > 0) parts.Add(Planner.Count(paths, "path link"));
            if (footbridges > 0) parts.Add(Planner.Count(footbridges, "footbridge"));
            if (tracks > 0) parts.Add(Planner.Count(tracks, "track link"));
            string network = parts.Count > 0 ? string.Join(", ", parts) : "nothing else joined";
            built.Label = attempt.CoreLabel != null ? attempt.CoreLabel + " network" : "Street network";
            if (attempt.CoreLabel == null && streets == 0 && paths == 0 && tracks > 0) built.Label = "Track links";
            built.Description = (attempt.CoreDescription != null ? attempt.CoreDescription + "; " : "") + network;
            built.DesignKey = "Network " + attempt.CoreKey;
            if (attempt.CoreMetrics != null)
                for (int term = 0; term < attempt.CoreMetrics.Length; term++) built.Metrics[Score.Names[term]] = attempt.CoreMetrics[term];
            built.Metrics["street links"] = streets;
            built.Metrics["path links"] = paths;
            built.Metrics["track links"] = tracks;
            built.Metrics["junctions"] = junctions;
            built.Metrics["footbridges"] = footbridges;
            built.Metrics["unconnected"] = attempt.Left.Count;
            built.Metrics["interchange"] = attempt.CoreLabel != null ? 1f : 0f;
            built.Score = (design?.Score ?? 0f) + attempt.Left.Count * 10f + attempt.Steeper;
            foreach (var pair in attempt.Left) Unconnected(built, pair.Key, pair.Value);
            string interchange = attempt.CoreLabel != null ? (attempt.CoreLabel == Label.Custom ? attempt.CoreLabel + " (" + attempt.CoreDescription + ")" : attempt.CoreLabel) + " for the highways" : "no highway interchange";
            built.Reason = string.Format(CultureInfo.InvariantCulture, "{0}: {1}; {2}.{3}", built.Label, interchange, network,
                attempt.Left.Count > 0 ? " " + Planner.Count(attempt.Left.Count, "leg") + " left unconnected." : "");
            built.DesignsTried = 1;
            return built;
        }

        private static void Unconnected(InterchangePlan plan, Leg leg, string reason)
        {
            foreach (int index in leg.In.End == leg.Out.End ? new[] { leg.In.End } : new[] { leg.In.End, leg.Out.End })
            {
                plan.Unconnected.Add(new UnconnectedEnd { End = index, Reason = reason });
            }
            float2 mouth = leg.Mouth;
            plan.Messages.Add(string.Format(CultureInfo.InvariantCulture, "The {0} ending at ({1:0}, {2:0}) is left unconnected: {3}.", Words(leg.Class), mouth.x, mouth.y, reason));
        }

        /// <summary>
        /// The ways through: every way between ends the network joins, within a family (driving lanes for roads, both ways for
        /// paths and tracks), U-turns back down the same road left out.
        /// </summary>
        private static List<Movement> Served(Site site, Core core, Attempt attempt)
        {
            var ends = site.Request.Ends;
            var parent = new int[ends.Length];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            void Union(int x, int y) { x = Find(x); y = Find(y); if (x != y) parent[math.max(x, y)] = math.min(x, y); }
            var strandEnd = new Dictionary<int, int>();
            int coreEnd = -1;
            if (core != null && attempt.CoreLabel != null)
                foreach (int end in core.Ends) { if (coreEnd < 0) coreEnd = end; else Union(coreEnd, end); }
            foreach (var strand in attempt.Layout.Strands)
                if (strand.Role != Role.Street && strand.Role != Role.Path && strand.Role != Role.Track && coreEnd >= 0 && !strandEnd.ContainsKey(strand.Id)) strandEnd[strand.Id] = coreEnd;
            foreach (var link in attempt.Links)
            {
                Union(link.From.In.End, link.From.Out.End);
                if (link.To != null) { Union(link.From.In.End, link.To.In.End); Union(link.To.In.End, link.To.Out.End); }
                foreach (int strand in link.Strands) strandEnd[strand] = link.From.In.End;
            }
            // Ts and junctions join what their roads join; a T's host may itself be a T, so a few rounds.
            for (int round = 0; round < 4; round++)
            {
                foreach (var link in attempt.Links)
                    if (link.Host >= 0 && strandEnd.TryGetValue(link.Host, out int hostEnd)) Union(link.From.In.End, hostEnd);
                foreach (var node in attempt.Layout.Nodes)
                {
                    if (node.Kind != NodeKind.Junction || node.Host < 0 || !strandEnd.TryGetValue(node.Host, out int a)) continue;
                    foreach (var strand in attempt.Layout.Strands)
                        if (strand.Id != node.Host && strand.Touches(node.Id) && strandEnd.TryGetValue(strand.Id, out int b)) Union(a, b);
                }
            }
            var legOf = new int[ends.Length];
            for (int i = 0; i < legOf.Length; i++) legOf[i] = -1;
            foreach (var leg in site.Legs) { legOf[leg.In.End] = leg.Index; legOf[leg.Out.End] = leg.Index; }
            var served = new List<Movement>();
            for (int from = 0; from < ends.Length; from++)
            {
                if (ends[from] == null || legOf[from] < 0) continue;
                var fromFamily = Modes.FamilyOf(Modes.Of(ends[from]));
                for (int to = 0; to < ends.Length; to++)
                {
                    if (to == from || ends[to] == null || legOf[to] < 0 || legOf[to] == legOf[from] || Find(to) != Find(from)) continue;
                    if (Modes.FamilyOf(Modes.Of(ends[to])) != fromFamily) continue;
                    bool lanes = fromFamily == Family.Motor;
                    if (lanes && (ends[from].LanesIn == 0 || ends[to].LanesOut == 0)) continue;
                    served.Add(new Movement(from, to, Movements.Turn(ends[from].Direction, -ends[to].Direction)));
                }
            }
            return served;
        }

        private static string Words(LegClass kind)
        {
            switch (kind)
            {
                case LegClass.Highway: return "highway";
                case LegClass.Arterial: return "main road";
                case LegClass.BusRoad: return "road with bus lanes";
                case LegClass.BikeRoad: return "road with bike lanes";
                case LegClass.Path: return "path";
                case LegClass.BikePath: return "bike path";
                case LegClass.Train: return "train track";
                case LegClass.Tram: return "tram track";
                case LegClass.Subway: return "subway track";
                default: return "street";
            }
        }
    }
}
