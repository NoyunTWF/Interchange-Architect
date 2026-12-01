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
    internal static partial class Network
    {
        /// <summary>How many of the interchange's best designs a network is built round (the best and two alternatives).</summary>
        private const int CoreDesigns = 2;

        /// <summary>Links dropped before a network gives up on a design.</summary>
        private const int MostDrops = 10;

        /// <summary>A crossing in a link's way costs about this much more road (a bridge or a junction).</summary>
        private const float CrossingCost = 60f;

        /// <summary>A T crossing something just before its junction needs a bridge it can't come down from in time: costly.</summary>
        private const float TeeCrossingCost = 400f;

        /// <summary>Tests' window into how links were placed (null: nothing kept).</summary>
        internal static List<string> Log;

        /// <summary>Adds a line to <see cref="Log"/> when tests keep one (fans are built on several threads at once).</summary>
        private static void Note(string text)
        {
            var log = Log;
            if (log != null) lock (log) log.Add(text);
        }

        /// <summary>Junctions on a road stay this far apart, and this far from its ends.</summary>
        private const float JunctionGap = 24f;

        private const float LeastJunctionDegrees = 30f;

        /// <summary>Metres of link a degree of turn is worth when pairing ends.</summary>
        private const float TurnCost = 8f;

        /// <summary>
        /// Two highways meet at a bend up to this sharp (a player's highway turning a corner in a small area); sharper is a hairpin
        /// that no one would build, and the ends are reported instead.
        /// </summary>
        private const float MostHighwayBend = 135f;

        /// <summary>The most a street or path pair turns in the first, straight-on round.</summary>
        private const float StraightDegrees = 35f;

        /// <summary>A straight pair is kept unless it is this many times longer than both ends' runs to a road already there.</summary>
        private const float TeeFactor = 1.5f;

        /// <summary>Whether a request is a network: anything but motor roads, or roads the single-interchange grammar doesn't take.</summary>
        public static bool Needed(PlanRequest request, Site site)
        {
            foreach (var end in request.Ends)
                if (end != null && !Site.Invisible(end) && Modes.FamilyOf(Modes.Of(end)) != Family.Motor) return true;
            return site.Kind == SiteKind.Unsupported;
        }

        private sealed class Link
        {
            public Leg From, To;
            public int Host = -1;
            public readonly List<int> Strands = new List<int>();
            public string Words = "";

            /// <summary>Which of a hub leg's slip roads (−2 and below); −1 for a link or a T.</summary>
            public int Key = -1;
        }

        private sealed class Core
        {
            public Site Site;
            public InterchangePlan Shared;
            public InterchangePlan Preferred;
            public List<InterchangePlan> FanPlans;
            public int FanTries;
            public string FanFailure;
            public bool TriedShared;
            public readonly List<Search.Result> Solved = new List<Search.Result>();
            public readonly HashSet<int> Ends = new HashSet<int>();
        }

        /// <summary>
        /// What a network is built round: a grammar interchange (when it takes every road leg), a hub (a ring every road leg
        /// joins, with this many highways straight through), or nothing (the last resort: links only).
        /// </summary>
        private sealed class Variant
        {
            public Search.Result Core;
            public int Through = -1;
            public float Scale = 1f;

            /// <summary>Highways meet at a ring: only when no flyover design fits them.</summary>
            public bool Ring;

            /// <summary>How the fans of highway legs beyond the core turn left (None: no fans, spurs instead).</summary>
            public FanStyle Style;

            /// <summary>The last resort: the core interchange alone, every highway leg beyond it reported.</summary>
            public bool CoreOnly;
            // A checked set of shared approaches can gain local turns while it still serves every end.
            public int FanTurnLimit = int.MaxValue;
            public bool KeepFanHosts;
            public bool Hub => Through >= 0;
        }

        /// <summary>One network built round one interchange design (or none).</summary>
        private sealed class Attempt
        {
            public readonly List<string> LeftOut = new List<string>();
            public float2 Centre;
            public float RingRadius;
            public int ThroughHighways, Diamonds;
            public bool Hub;
            public bool KeepFanHosts;
            public Layout Layout;
            public List<Crossing> Crossings;
            public readonly List<Link> Links = new List<Link>();
            public readonly Dictionary<Leg, string> Left = new Dictionary<Leg, string>();
            public string CoreLabel, CoreDescription, CoreKey = "";
            public float[] CoreMetrics;
            public int Steeper;

            /// <summary>Highway legs joined by a fan of their own ramps.</summary>
            public int Fans;
            public FanStyle Style;

            /// <summary>Ways between two ends (by their inbound end) already explained in <see cref="LeftOut"/>.</summary>
            public readonly HashSet<(int, int)> Explained = new HashSet<(int, int)>();
            public readonly Dictionary<(int, int), string> SharedReasons = new Dictionary<(int, int), string>();

            /// <summary>
            /// Highway legs that have no fan in this candidate: they carry straight on through it where
            /// they face another (a through road), else they are left as they are.
            /// </summary>
            public readonly HashSet<Leg> Passing = new HashSet<Leg>();

            /// <summary>One half of a divided leg left unjoined while the other is joined: the end and why.</summary>
            public readonly List<(Leg Leg, int End, string Reason)> HalfLeft = new List<(Leg, int, string)>();
        }

        public static void Run(PlanRequest request, InterchangePlan plan, CancellationToken cancel)
        {
            var site = new Site(request, considerArterials: true) { Network = true };
            site.ReadLegs();
            plan.Messages.AddRange(site.Messages);
            string ends = Planner.Count(request.Ends.Length, "open end");
            if (site.Legs.Count < 2)
            {
                plan.SummaryLine = ends + ": nothing to join.";
                plan.Messages.Add("Draw the area over the open ends of at least two roads, paths or tracks.");
                foreach (var leg in site.Legs) Unconnected(site, plan, leg, "nothing else in the area to join");
                return;
            }
            if (HasCollectorApproaches(site))
            {
                var stack = TryCollectorStack(site, cancel, out int triedStacks, out int passedStacks);
                plan.DesignsTried = triedStacks;
                plan.DesignsPassed = passedStacks;
                if (stack != null) UseNetwork(site, plan, stack, ends, site.Legs.Count, null);
                else
                {
                    plan.Movements.Clear();
                    plan.SummaryLine = ends + ": no collector stack fits at this size.";
                    plan.Messages.Add("The collectors and their flyovers need more room to separate before the crossing.");
                    foreach (var leg in site.Legs) Unconnected(site, plan, leg, "its fan does not fit at this spacing");
                }
                return;
            }
            var weights = Weights.For(request.Priority);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            // The grammar's interchange when it can take every road leg (its designs are the best for up to four highways);
            // otherwise one hub that every road leg joins.
            // The highways' flyover interchange from the grammar (three or four highways, or two and the road crossing between
            // them); highways left over join it by spurs, roads by diamonds where they cross a highway. A ring for highway
            // traffic is the last resort, when no flyover design fits.
            int highways = 0;
            foreach (var leg in site.Legs) if (leg.Class == LegClass.Highway) highways++;
            string coreFailure = null;
            var core = highways >= 2 ? FindCore(site, cancel, out coreFailure) : null;
            // A crossing street can carry the other approaches when the highway-only cores have no usable ramps.
            if (core == null && highways >= 3 && site.Legs.FindAll(leg => Modes.IsStreet(leg.Class)).Count >= 2)
                core = FindCore(site, cancel, out coreFailure, service: true);
            Note($"core {clock.ElapsedMilliseconds} ms");
            var variants = new List<Variant>();
            if (core != null)
                for (int i = 0; i < core.Solved.Count && variants.Count < CoreDesigns + 2; i++) variants.Add(new Variant { Core = core.Solved[i], Style = site.DivideWideArterials && FanLegs(site, core) > 0 ? FanStyle.Shared : FanStyle.None });
            int straight = ThroughPairs(site.Legs, float2.zero, false).Count;
            // One highway: it runs straight through (roads join it by diamonds). Three or more with no flyover design get no ring:
            // highway traffic never goes round one; the plan says why no interchange fits instead.
            if (core == null && highways == 2 && straight > 0) variants.Add(new Variant { Through = 1 });
            if (core == null && highways >= 3)
            {
                plan.SummaryLine = ends + ": no interchange fits.";
                plan.Messages.Add("No interchange fits these highways here (" + (coreFailure ?? "they don't make a three- or four-way interchange") + "). Draw a bigger area, or end the highways further from where they meet.");
                return;
            }
            // Links only, with no interchange, is the last resort.
            variants.Add(new Variant());

            InterchangePlan best = core?.Preferred;
            bool complete = CompleteWideSite(site, best);
            if (complete) variants.Clear();
            var labels = new HashSet<string>();
            var hubs = new List<InterchangePlan>();
            string failure = null;
            int tried = 0;
            // A fifth or sixth highway leg: the core's best designs of different kinds, each with fans of every style, built
            // side by side and scored against each other. Spurs only if none of them builds.
            int fanLegs = core != null ? FanLegs(site, core) : 0;
            if (fanLegs > 0 && core.Site.Kind != SiteKind.Service4 && (!complete || core.FanPlans != null))
            {
                clock.Restart();
                var fanned = core.FanPlans;
                int fanTries = core.FanTries;
                failure = core.FanFailure;
                if (fanned == null) fanned = BuildFans(site, core, weights, cancel, out failure, out fanTries);
                tried += fanTries;
                Note($"fans: {fanTries} designs, {fanned.Count} built, {clock.ElapsedMilliseconds} ms");
                if (fanned.Count > 0)
                {
                    if (best == null || BetterWideSite(fanned[0], best)) best = fanned[0];
                    var kinds = new HashSet<string> { best.Label + best.Description };
                    foreach (var other in fanned)
                        if (other != best && best.Alternatives.Count < Search.Alternatives && kinds.Add(other.Label + other.Description)) best.Alternatives.Add(other);
                    if (!site.DivideWideArterials || best.Unconnected.Count == 0 && best.Movements.Count == highways * (highways - 1)) variants.Clear();
                }
            }
            foreach (var variant in variants)
            {
                cancel.ThrowIfCancellationRequested();
                bool fallback = variant.Core == null && !variant.Hub;
                if (fallback && (best != null || hubs.Count > 0)) break;
                if (best != null && (!site.DivideWideArterials || best.Unconnected.Count == 0 && best.Movements.Count == highways * (highways - 1)) && (best.Alternatives.Count >= CoreDesigns - 1 || tried > CoreDesigns)) break;
                tried++;
                clock.Restart();
                string why = null;
                var built = variant.Style == FanStyle.Shared && core?.TriedShared == true && variant.Core == core.Solved[0]
                    ? core.Shared : Build(site, core, variant, weights, cancel, out why);
                site.Request.LargeSearch?.Remember(built, site.Request);
                Note($"network round {tried}: {clock.ElapsedMilliseconds} ms, {(built == null ? why : built.Label + " " + built.Score)}");
                if (built == null) { failure = failure ?? why; continue; }
                // Hubs are all built and compared; the grammar's designs come best first already.
                if (variant.Hub) { hubs.Add(built); continue; }
                if (best == null || (site.DivideWideArterials && BetterWideSite(built, best)))
                { best = built; labels.Clear(); labels.Add(built.Label); }
                else if (labels.Add(built.Label)) best.Alternatives.Add(built);
            }
            if (hubs.Count > 0)
            {
                hubs.Sort((a, b) => a.Score != b.Score ? a.Score.CompareTo(b.Score) : string.CompareOrdinal(a.DesignKey, b.DesignKey));
                best = hubs[0];
                for (int i = 1; i < hubs.Count && best.Alternatives.Count < CoreDesigns - 1; i++)
                    if (hubs[i].DesignKey != best.DesignKey) best.Alternatives.Add(hubs[i]);
            }
            // Nothing fitted round the core: the core alone, with the highways beyond it reported.
            // (The core's designs are only solved, not built: the first few in score order, until one passes every rule.)
            // A network with no interchange at all is worse than the core with the highways beyond it reported.
            bool none = best == null || (best.Metrics.TryGetValue("interchange", out float joined) && joined == 0f && hubs.Count == 0);
            for (int i = 0; none && core != null && i < core.Solved.Count && i < 6; i++)
            {
                var alone = Build(site, core, new Variant { Core = core.Solved[i], CoreOnly = true }, weights, cancel, out string coreOnly);
                site.Request.LargeSearch?.Remember(alone, site.Request);
                failure = failure ?? coreOnly;
                if (alone != null) { best = alone; none = false; }
            }
            plan.DesignsTried = tried + (core?.Solved.Count ?? 0);
            // The network itself passed when it builds: "1 tried, 0 passed" over a plan with pieces read as a failure (his 21:49:38).
            plan.DesignsPassed = math.max(core?.Solved.Count ?? 0, best != null && best.Pieces.Count > 0 ? 1 : 0);
            if (best == null)
            {
                plan.SummaryLine = ends + ": no network fits.";
                plan.Messages.Add("No network passed every rule here (" + (failure ?? "nothing fits") + "). Try a bigger area or another Size.");
                foreach (var leg in site.Legs) Unconnected(site, plan, leg, "no network fits");
                return;
            }
            if (best.Pieces.Count == 0)
            {
                plan.SummaryLine = ends + ": nothing could be joined.";
                plan.Messages.AddRange(best.Messages);
                plan.Unconnected.AddRange(best.Unconnected);
                return;
            }
            UseNetwork(site, plan, best, ends, highways, coreFailure);
        }

        private static void UseNetwork(Site site, InterchangePlan plan, InterchangePlan best, string ends, int highways, string coreFailure)
        {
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
            if (best.DesignKey.StartsWith("Hub", StringComparison.Ordinal) && best.Label.Contains("otary"))
                plan.Messages.Add("No flyover design fits these highways (" + (coreFailure ?? "they don't make a three- or four-way interchange") + "), so they meet at a ring.");
            // Highways that could have met at an interchange but don't: say why.
            if (highways >= 3 && best.Metrics["interchange"] == 0f)
                plan.Messages.Add("The highways cross without an interchange: " + (coreFailure ?? "none of the interchange's designs fits round the rest of the network") + ". Draw a bigger area to join them.");
            plan.Messages.AddRange(best.Messages);
            plan.Unconnected.AddRange(best.Unconnected);
            plan.LeftOut.AddRange(best.LeftOut);
            plan.Alternatives.AddRange(best.Alternatives);
            plan.SummaryLine = Search.Summary(ends, plan);
            // Next design shows an alternative's own text, so each carries the site's messages and its own summary.
            foreach (var alternative in plan.Alternatives)
            {
                alternative.SummaryLine = Search.Summary(ends, alternative);
                alternative.Messages.InsertRange(0, site.Messages);
            }
        }

        // ── the interchange ──

        /// <summary>
        /// The highways' interchange: the highway legs that make one (all of them when three or four do; else the four, or
        /// three, closest together that do), or two highway legs and the two-way street crossing between them.
        /// </summary>
        private static Core FindCore(Site site, CancellationToken cancel, out string failure, bool service = false)
        {
            failure = null;
            var highways = new List<Leg>();
            foreach (var leg in site.Legs) if (leg.Class == LegClass.Highway) highways.Add(leg);
            var options = new List<(float Spread, List<Leg> Legs)>();
            if (!service && highways.Count >= 3)
            {
                foreach (int size in new[] { 4, 3 })
                {
                    if (highways.Count < size) continue;
                    // Straight through pairs first (two highways crossing, not legs of different highways), then the most compact.
                    foreach (var subset in Subsets(highways, size))
                    {
                        cancel.ThrowIfCancellationRequested();
                        site.Request.LargeSearch?.Spend();
                        float cost = Spread(subset) + 40f * Bends(subset);
                        // Near-perpendicular through roads leave room for both sides of a directional stack.
                        if (site.DirectionalFans && size == 4)
                            for (int a = 0; a < size; a++)
                                for (int b = a + 1; b < size; b++)
                                    if (math.dot(subset[a].Heading, subset[b].Heading) > -0.6f)
                                        cost += 1000f * math.abs(math.dot(subset[a].Heading, subset[b].Heading));
                        // A two-way arterial's two halves share one city node. Keep its split on a through road with two separate carriageways.
                        if (site.DivideWideArterials)
                            foreach (var leg in highways)
                                if (leg.TwoWay && !subset.Contains(leg)) cost += 10000f;
                        options.Add((cost, subset));
                    }
                }
            }
            else if (highways.Count >= 2)
            {
                foreach (var pair in Subsets(highways, 2))
                {
                    cancel.ThrowIfCancellationRequested();
                    site.Request.LargeSearch?.Spend(1L + (long)site.Legs.Count * (site.Legs.Count - 1) / (2 * LargeSiteSearch.BlockSize));
                    // The street crossing the highway between its two legs, nearest the middle.
                    float2 a = pair[0].Mouth, b = pair[1].Mouth;
                    for (int i = 0; i < site.Legs.Count; i++)
                        for (int j = i + 1; j < site.Legs.Count; j++)
                        {
                            Leg r0 = site.Legs[i], r1 = site.Legs[j];
                            if (!Modes.IsStreet(r0.Class) || !Modes.IsStreet(r1.Class) || !r0.TwoWay || !r1.TwoWay) continue;
                            if (math.dot(r0.Heading, r1.Heading) > -0.6f || !Plan.Intersect(a, b, r0.Mouth, r1.Mouth, out float along, out _)) continue;
                            options.Add((math.abs(along - 0.5f) * 1000f + math.distance(r0.Mouth, r1.Mouth), new List<Leg> { pair[0], pair[1], r0, r1 }));
                        }
                }
            }
            // Only the options the grammar takes (read cheaply first), the most legs first, then the most compact; each is a full
            // search, so only the first two are tried.
            var valid = new List<(float Spread, List<Leg> Legs, Site Site)>();
            Core bestWideCore = null;
            // Cheapest first, and only until a few take a design: many highways make thousands of subsets.
            options.Sort((x, y) => x.Legs.Count != y.Legs.Count ? y.Legs.Count.CompareTo(x.Legs.Count) : x.Spread.CompareTo(y.Spread));
            foreach (var (spread, legs) in options)
            {
                if (valid.Count >= (site.DivideWideArterials ? 6 : 3)) break;
                cancel.ThrowIfCancellationRequested();
                site.Request.LargeSearch?.Spend();
                var include = new bool[site.Request.Ends.Length];
                foreach (var leg in legs) { include[leg.In.End] = true; include[leg.Out.End] = true; }
                var coreSite = new Site(site.Request, site.DivideWideArterials) { Include = include };
                coreSite.ReadLegs();
                if ((coreSite.Kind == SiteKind.System3 || coreSite.Kind == SiteKind.System4 || coreSite.Kind == SiteKind.Service4) && Grammar.Enumerate(coreSite).Count > 0)
                {
                    valid.Add((spread, legs, coreSite));
                }
            }
            valid.Sort((x, y) => x.Legs.Count != y.Legs.Count ? y.Legs.Count.CompareTo(x.Legs.Count) : x.Spread.CompareTo(y.Spread));
            // On the tight try a core may leave out a turn (then two) whose ramp can't fit: the network lists the ways it lacks.
            int leaveOuts = valid.Count > 0 && valid[0].Site.Tight ? 2 : 0;
            for (int pass = 0; pass <= leaveOuts; pass++)
            for (int i = 0; i < valid.Count; i++)
            {
                var coreSite = valid[i].Site;
                coreSite.MayLeaveOut = pass;
                if (pass > 0) coreSite.FourLegs = null;
                // Inside a network, a four-way interchange's search takes the designs whose opposite left turns match (stack,
                // turbine, cloverleaf, and their halves): a tenth of the designs, the shapes real ones have.
                Predicate<Design> directional = design => design.Kind != SiteKind.Service4 &&
                    !design.Movements.Exists(movement => movement.Form == RampForm.Loop);
                var results = Search.Evaluate(coreSite, cancel, site.DirectionalFans ? directional : coreSite.Kind == SiteKind.System4 ? Symmetric : (Predicate<Design>)null);
                Note($"core option {i}: {valid[i].Legs.Count} legs, {coreSite.Kind}, {results.Count} designs, {results.FindAll(r => r.Failure == null).Count} solve; legs " + string.Join(" ", coreSite.Legs.ConvertAll(l => $"{math.degrees(Plan.Angle(l.Heading)):0}/{math.degrees(Plan.Angle(l.In.Heading)):0}/{math.degrees(Plan.Angle(l.Out.Heading)):0}")));
                var core = new Core { Site = coreSite };
                foreach (var result in results) if (result.Failure == null) core.Solved.Add(result);
                if (core.Solved.Count == 0)
                {
                    failure = failure ?? (results.Count > 0 && results[0].Failure != null ? "no design fits (" + results[0].Failure + ")" : "no design fits");
                    continue;
                }
                core.Solved.Sort(Search.Compare);
                // Solved isn't built: keep the best few that pass every rule built in full, as one interchange's search does.
                var movements = Search.Served(coreSite);
                var sound = new List<Search.Result>();
                string broken = null;
                for (int k = 0; k < core.Solved.Count && sound.Count < 6 && k < 24; k++)
                {
                    cancel.ThrowIfCancellationRequested();
                    var built = Search.Materialise(coreSite, core.Solved[k], movements, out var rules);
                    rules ??= Rules.Check(site.Request, built);
                    if (rules.Count != 0) { broken = broken ?? rules[0]; continue; }
                    if (sound.Count == 0 && site.Request.LargeSearch != null)
                    {
                        foreach (var leg in site.Legs)
                            if (!valid[i].Legs.Contains(leg)) Unconnected(site, built, leg, "no checked connection to this interchange was found");
                        built.Reason = "The highway interchange fits. The remaining connections could not all be made.";
                        built.Metrics["interchange"] = 1f;
                        built.Metrics["unconnected"] = built.Unconnected.Count;
                        site.Request.LargeSearch.Remember(built, site.Request);
                    }
                    sound.Add(core.Solved[k]);
                }
                Note($"core option {i}: {sound.Count} of the first designs pass the rules built in full");
                if (sound.Count == 0) { failure = failure ?? "no design passes every rule (" + broken + ")"; continue; }
                core.Solved.Clear();
                core.Solved.AddRange(sound);
                foreach (var leg in valid[i].Legs) { core.Ends.Add(leg.In.End); core.Ends.Add(leg.Out.End); }
                if (!site.DivideWideArterials || FanLegs(site, core) == 0) return core;
                core.TriedShared = true;
                var weights = Weights.For(site.Request.Priority);
                core.Shared = Build(site, core, new Variant { Core = core.Solved[0], Style = FanStyle.Shared }, weights, cancel, out _);
                core.Preferred = core.Shared;
                if (site.DirectionalFans && !CompleteWideSite(site, core.Shared))
                    core.Preferred = FitDirectionalFans(site, core, weights, cancel, highways.Count * (highways.Count - 1));
                if (CompleteWideSite(site, core.Preferred)) return core;
                if (bestWideCore == null && FanLegs(site, core) <= MostFans)
                {
                    core.FanPlans = BuildFans(site, core, Weights.For(site.Request.Priority), cancel, out core.FanFailure, out core.FanTries);
                    foreach (var fan in core.FanPlans)
                        if (BetterWideSite(fan, core.Preferred)) core.Preferred = fan;
                    if (CompleteWideSite(site, core.Preferred)) return core;
                }
                if (bestWideCore == null || (core.Preferred != null && BetterWideSite(core.Preferred, bestWideCore.Preferred))) bestWideCore = core;
            }
            return bestWideCore;
        }

        private static bool OneStructure(InterchangePlan plan)
        {
            if (plan.Pieces.Count == 0) return false;
            var parent = new int[plan.Joints.Count];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            int Root(int joint)
            {
                while (joint != parent[joint])
                {
                    parent[joint] = parent[parent[joint]];
                    joint = parent[joint];
                }
                return joint;
            }
            foreach (var piece in plan.Pieces) parent[Root(piece.StartJoint)] = Root(piece.EndJoint);
            int network = Root(plan.Pieces[0].StartJoint);
            foreach (var piece in plan.Pieces) if (Root(piece.StartJoint) != network) return false;
            return true;
        }

        private static bool FitsCityLanes(PlanRequest request, InterchangePlan plan)
        {
            var inward = new int[plan.Joints.Count];
            var outward = new int[plan.Joints.Count];
            var twoWay = new bool[plan.Joints.Count];
            foreach (var piece in plan.Pieces)
            {
                if (piece.TwoWay) twoWay[piece.StartJoint] = twoWay[piece.EndJoint] = true;
                else { inward[piece.StartJoint] += piece.Lanes; outward[piece.EndJoint] += piece.Lanes; }
            }
            for (int joint = 0; joint < plan.Joints.Count; joint++)
            {
                int index = plan.Joints[joint].End;
                if (index < 0 || twoWay[joint]) continue;
                var end = request.Ends[index];
                if (inward[joint] < end.LanesIn || inward[joint] > end.LanesIn + 1 ||
                    outward[joint] < end.LanesOut || outward[joint] > end.LanesOut + 1) return false;
            }
            return true;
        }

        private static bool BetterWideSite(InterchangePlan candidate, InterchangePlan current)
        {
            if (current == null) return true;
            if (candidate.Unconnected.Count != current.Unconnected.Count) return candidate.Unconnected.Count < current.Unconnected.Count;
            if (candidate.Movements.Count != current.Movements.Count) return candidate.Movements.Count > current.Movements.Count;
            return candidate.Score < current.Score;
        }

        private static bool CompleteWideSite(Site site, InterchangePlan plan) =>
            site.DivideWideArterials && plan != null && plan.Buildable && plan.Unconnected.Count == 0;

        /// <summary>The core designs of different kinds a fan is tried round, each with every fan style.</summary>
        private const int FanCores = 3;

        /// <summary>Highway legs the core doesn't take.</summary>
        private static int FanLegs(Site site, Core core)
        {
            int count = 0;
            foreach (var leg in site.Legs) if (leg.Class == LegClass.Highway && !leg.KeptTwoWay && !core.Ends.Contains(leg.In.End)) count++;
            return count;
        }

        /// <summary>Every built fan design, collected in candidate order and ranked best first.</summary>
        private static List<InterchangePlan> BuildFans(Site site, Core core, Weights weights, CancellationToken cancel, out string failure, out int tried)
        {
            var variants = new List<Variant>();
            var kinds = new HashSet<string>();
            foreach (var result in core.Solved)
            {
                if (!kinds.Add(Label.Name(result.Layout, result.Design, (int)result.Metrics[(int)Term.Levels]))) continue;
                foreach (var style in site.DirectionalFans ? new[] { FanStyle.Sweep } : new[] { FanStyle.Sweep, FanStyle.Loops }) variants.Add(new Variant { Core = result, Style = style });
                // Many highways: fewer kinds, each costs more.
                if (kinds.Count >= (FanLegs(site, core) > MostFans ? 2 : FanCores)) break;
            }
            tried = variants.Count;
            var built = new InterchangePlan[variants.Count];
            var why = new string[variants.Count];
            site.ForCandidates(variants.Count, cancel, i =>
            {
                try { built[i] = Build(site, core, variants[i], weights, cancel, out why[i]); }
                catch (Exception exception) when (!(exception is OperationCanceledException) && !(exception is LargeSiteSearch.BudgetExhaustedException))
                { why[i] = "the solver failed (" + exception.GetType().Name + ")"; }
                site.Request.LargeSearch?.Remember(built[i], site.Request);
            });
            cancel.ThrowIfCancellationRequested();
            var plans = new List<InterchangePlan>();
            failure = null;
            for (int i = 0; i < built.Length; i++)
                if (built[i] != null && built[i].Pieces.Count > 0) plans.Add(built[i]);
                else failure = failure ?? why[i];
            plans.Sort((a, b) => a.Score != b.Score ? a.Score.CompareTo(b.Score) : string.CompareOrdinal(a.DesignKey, b.DesignKey));
            return plans;
        }

        /// <summary>A fan design's score: the core's measured terms over the whole structure, and every way it leaves out.</summary>
        private static float FanCost(Attempt attempt, Search.Result design, Weights weights, int levels)
        {
            var metrics = Score.Measure(attempt.Layout, attempt.Crossings, design.Design);
            metrics[(int)Term.Levels] = levels;
            return Score.Total(metrics, weights) + attempt.Explained.Count * 4f + attempt.HalfLeft.Count * 8f + attempt.Left.Count * 10f + attempt.Steeper;
        }

        internal static bool Symmetric(Design design)
        {
            if (design.Braided) return false;
            var forms = new RampForm[4];
            for (int i = 0; i < 4; i++) forms[i] = RampForm.Direct;
            foreach (var movement in design.Movements)
                if (!movement.Through && movement.Turn > 0f && movement.From >= 0 && movement.From < 4) forms[movement.From] = movement.Form;
            return forms[0] == forms[2] && forms[1] == forms[3] && forms[0] != RampForm.Windmill && forms[1] != RampForm.Windmill;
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

        /// <summary>How far the subset's legs that face each other bend from straight through, in degrees summed.</summary>
        private static float Bends(List<Leg> legs)
        {
            float bend = 0f;
            var used = new bool[legs.Count];
            for (int a = 0; a < legs.Count; a++)
            {
                int best = -1;
                float straightest = -0.6f;
                for (int b = 0; b < legs.Count; b++)
                    if (b != a && !used[b] && !used[a] && math.dot(legs[a].Heading, legs[b].Heading) < straightest) { straightest = math.dot(legs[a].Heading, legs[b].Heading); best = b; }
                // A leg facing none of the others carries nothing straight through: as bad as a right angle.
                if (best < 0) { if (!used[a]) bend += 90f; continue; }
                used[a] = used[best] = true;
                bend += math.degrees(math.acos(math.clamp(-straightest, -1f, 1f)));
            }
            return bend;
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

        private static InterchangePlan Build(Site site, Core core, Variant variant, Weights weights, CancellationToken cancel, out string why)
        {
            why = null;
            var design = variant.Core;
            var dropped = new Dictionary<(int, int), string>();
            var retries = new Dictionary<(int, int), int>();
            bool openBanks = false;
            bool spacePillars = false;
            bool liftOver = false;
            int rounds = MostDrops;
            for (int round = 0; round <= rounds; round++)
            {
                cancel.ThrowIfCancellationRequested();
                site.Request.LargeSearch?.Spend();
                // Late rounds leave a ramp out at once rather than trying it again elsewhere.
                if (round == MostDrops / 2) retries.Clear();
                if (round >= MostDrops / 2) retries[(-1, -1)] = 0;
                var layTimer = System.Diagnostics.Stopwatch.StartNew();
                var attempt = Lay(site, core, variant, dropped, retries, out why);
                Note($"   lay {layTimer.ElapsedMilliseconds} ms");
                if (attempt == null) return null;
                // Levels for everything at once, steeper where the land needs it (as for one interchange).
                var timer = System.Diagnostics.Stopwatch.StartNew();
                attempt.Layout.ExtraDeckGap = openBanks ? 1.5f : 0f;
                attempt.Crossings = Levels.Find(attempt.Layout);
                if (site.DirectionalFans && site.Legs.Count == 8 &&
                    (ShallowFanCrossing(attempt.Layout, attempt.Crossings) || CutsAcrossQuadrant(attempt.Layout, site)))
                {
                    why = "the ramps would cross at a shallow angle or cut straight across an approach";
                    return null;
                }
                string levels = null;
                int steeper = 0;
                // A track or path under a road drops into a tunnel or a cutting (the road keeps its level); only if neither fits
                // does the road lift over it, as before. Every way at the design grades before any steeper.
                var modes = liftOver ? new[] { UnderMode.Lift } : UnderModes(attempt);
                bool solved = false;
                var grades = new float[attempt.Layout.Strands.Count];
                for (; steeper < 3 && !solved; steeper++)
                {
                    for (int s = 0; s < grades.Length; s++)
                    {
                        var strand = attempt.Layout.Strands[s];
                        grades[s] = steeper == 0 ? strand.Grade : steeper == 1 ? math.min(Modes.SteepestGrade(strand.Class), grades[s] * 1.5f) : math.min(Modes.SteepestGrade(strand.Class), Standards.SteepestGrade);
                    }
                    foreach (var mode in modes)
                    {
                        attempt.Layout.Under = mode;
                        // A railway dropping into a tunnel or a cutting takes its own steepest (4 % for a train) rather than spread
                        // its cuttings across the whole interchange or have the roads lift over it.
                        for (int s = 0; s < grades.Length; s++)
                        {
                            var strand = attempt.Layout.Strands[s];
                            strand.Grade = mode != UnderMode.Lift && Modes.FamilyOf(strand.Class) == Family.Rail ? math.max(grades[s], Modes.SteepestGrade(strand.Class)) : grades[s];
                        }
                        if (solved = Levels.Solve(attempt.Layout, attempt.Crossings, weights, out levels)) break;
                    }
                }
                if (solved) steeper--;
                attempt.Steeper = steeper;
                Note($"   lay+levels {timer.ElapsedMilliseconds} ms, {attempt.Layout.Strands.Count} roads, {attempt.Crossings.Count} crossings, steeper {steeper}");
                if (steeper == 3)
                {
                    // Leave out the link whose road can't fit (else the latest that crosses anything), and try again.
                    var link = Latest(attempt, null, new HashSet<int> { Levels.FailedStrand }) ?? Crossing(attempt, Levels.FailedStrand) ?? Latest(attempt, attempt.Crossings, null);
                    Note($"   levels failed on {attempt.Layout.Strands[Levels.FailedStrand].Role} {Levels.FailedStrand}");
                    if (link == null) { why = levels; return null; }
                    Drop(attempt, link, dropped, "its levels don't fit (" + levels + ")", retries);
                    continue;
                }
                int stacked = Levels.LevelCount(attempt.Layout, attempt.Crossings);
                Levels.MarkBridges(attempt.Layout, attempt.Crossings, openBanks);
                attempt.Layout.SpaceStreetPillars = spacePillars;
                var built = Materialise(site, core, design, attempt);
                built.Metrics["levels"] = stacked;
                if (variant.Hub) built.Score = HubCost(attempt, stacked, site.Request.Priority);
                else if (variant.Style != FanStyle.None) built.Score = FanCost(attempt, design, weights, stacked);
                var culprits = new HashSet<int>();
                timer.Restart();
                var broken = Rules.Check(site.Request, built, culprits);
                Note($"   rules {timer.ElapsedMilliseconds} ms, {built.Pieces.Count} pieces");
                if (broken.Count == 0)
                {
                    if ((site.DivideWideArterials || site.DirectionalFans) && !OneStructure(built)) { why = "the highways would form separate road networks"; return null; }
                    if ((site.DivideWideArterials || site.DirectionalFans) && !FitsCityLanes(site.Request, built)) { why = "a shared approach cannot carry the lanes at its city road end"; return null; }
                    return built;
                }
                if (site.DivideWideArterials && site.Request.ShapeGround && !openBanks &&
                    broken.Exists(message => message.Contains("laid on the ground at both ends") || message.StartsWith("two roads meet at ", StringComparison.Ordinal)))
                {
                    openBanks = true;
                    round--;
                    continue;
                }
                // A track or path dropped into a cutting that a road on the ground passes over (its tunnel's portal ended under
                // the road): the roads lift over it instead, as before tunnels, rather than a link being left out.
                if (!liftOver && attempt.Layout.Under != UnderMode.Lift && broken.Exists(reason => reason.Contains(" that isn't in a tunnel")))
                {
                    liftOver = true;
                    round--;
                    continue;
                }
                if (!spacePillars && broken.Exists(reason => reason.StartsWith("a pillar at ", StringComparison.Ordinal)))
                {
                    spacePillars = true;
                    continue;
                }
                var guilty = Latest(attempt, null, culprits);
                // The core's own road broke a rule: whatever was laid across it last is the likely cause (it changed its levels).
                if (guilty == null) foreach (int strand in culprits) { guilty = Crossing(attempt, strand); if (guilty != null) break; }
                if (guilty == null) { why = broken[0]; Note("   core breaks: " + broken[0]); return null; }
                Drop(attempt, guilty, dropped, broken[0], retries);
            }
            why = "too many links had to be left out";
            return null;
        }

        /// <summary>
        /// How tracks and paths get under the roads they cross, in the order tried: tunnels first (a path that can't reach one
        /// drops into a cutting instead, a track into a cutting the road bridges), then the roads lifting over them as before.
        /// Only roads when nothing else crosses anything.
        /// </summary>
        private static UnderMode[] UnderModes(Attempt attempt)
        {
            foreach (var crossing in attempt.Crossings)
            {
                if (crossing.Fixed != null) continue;
                foreach (var kind in new[] { attempt.Layout.Strands[crossing.A].Class, attempt.Layout.Strands[crossing.B].Class })
                    if (Modes.Dips(kind)) return new[] { UnderMode.Tunnel, UnderMode.Lift };
            }
            return new[] { UnderMode.Lift };
        }

        /// <summary>The interchange (built afresh), then every link but the dropped ones, then the junctions.</summary>
        private static Attempt Lay(Site site, Core core, Variant variant, Dictionary<(int, int), string> dropped, Dictionary<(int, int), int> retries, out string why)
        {
            why = null;
            var design = variant.Core;
            var attempt = new Attempt { Style = variant.Style, KeepFanHosts = variant.KeepFanHosts };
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
            // A network's streets, paths and junctions keep their shapes: the smooth pass is for one interchange's ramps.
            layoutNow.Plain = true;
            layoutNow.WiderApproaches = variant.FanTurnLimit != int.MaxValue && !variant.KeepFanHosts;
            if (variant.Hub && !LayHub(site, attempt, used, dropped, variant, out why)) return null;
            // Highways the interchange doesn't take: a fan of ramps of their own (a fifth or sixth leg), else they join the
            // nearest highway's approach by spurs (the last resort).
            if (!attempt.Hub && design != null && variant.Style != FanStyle.Shared) Crowd(site, attempt, used);
            if (variant.CoreOnly)
                foreach (var leg in site.Legs)
                    if (leg.Class == LegClass.Highway && !used.Contains(leg))
                    {
                        used.Add(leg);
                        if (!attempt.Left.ContainsKey(leg)) attempt.Left[leg] = "its ramps cannot clear the other roads inside the area";
                    }
            if (!attempt.Hub && variant.Style != FanStyle.None && variant.Style != FanStyle.Shared) Fans(site, attempt, used, dropped, retries, variant.Style);
            if (!attempt.Hub)
            {
                if (variant.Style == FanStyle.Shared || site.DirectionalFans && variant.Style == FanStyle.Sweep)
                {
                    // Keep the two complete fan spines as hosts for the remaining approaches.
                    ShareApproaches(site, attempt, used, dropped, retries);
                    Fill(site, attempt, dropped, retries, variant.Style, variant.FanTurnLimit);
                }
                else Spurs(site, attempt, used, dropped);
            }

            // Tracks first (least flexible), then highways left over, then streets, then paths. Streets and paths first pair
            // only where they carry straight on, the rest join those as Ts; whatever is still free then pairs as it can.
            foreach (var family in new[] { Family.Rail, Family.Motor, Family.Walk })
            {
                if (family == Family.Rail) { Pairs(site, attempt, used, dropped, family, false); continue; }
                // A ring has taken every road leg it can; a street it couldn't take may still meet the streets that join it.
                if (family == Family.Motor && attempt.Hub) { Tees(site, attempt, used, dropped, family); continue; }
                Pairs(site, attempt, used, dropped, family, true);
                // Streets that cross a highway get a diamond onto it: the service connection that joins them to the interchange.
                bool serviceCore = core?.Site.Kind == SiteKind.Service4;
                if (family == Family.Motor && !serviceCore) Diamonds(site, attempt, dropped);
                // A path joins a street or path nearby first; a long walk across the site to one is the last choice.
                Tees(site, attempt, used, dropped, family, family == Family.Walk ? ShortPath : TeeReach);
                Pairs(site, attempt, used, dropped, family, false);
                Tees(site, attempt, used, dropped, family);
                // The feeder street and a second highway may only have joined their ends in the last round.
                if (family == Family.Motor && serviceCore) Diamonds(site, attempt, dropped, true);
            }
            foreach (var leg in site.Legs)
            {
                if (used.Contains(leg) || attempt.Left.ContainsKey(leg)) continue;
                string reason = null;
                foreach (var pair in dropped)
                    if (pair.Key.Item2 != TrackThrough && pair.Key.Item2 != PathUnder && pair.Key.Item2 > AvoidHost
                        && (pair.Key.Item1 == leg.In.End || pair.Key.Item2 == leg.In.End)) { reason = "its link was left out (" + pair.Value + ")"; break; }
                if (reason == null && attempt.Passing.Contains(leg)) reason = Crowded(site);
                attempt.Left[leg] = reason ?? Why(leg, site.Legs);
            }
            // Highways carrying straight on through it without ramps of their own: one line each for the ways they leave out.
            foreach (var leg in attempt.Passing)
            {
                if (!used.Contains(leg)) continue;
                foreach (var other in site.Legs)
                    if (other.Class == LegClass.Highway && other != leg) { attempt.Explained.Add((leg.In.End, other.In.End)); attempt.Explained.Add((other.In.End, leg.In.End)); }
                attempt.LeftOut.Add("Left out: ways between the highway from the " + Compass(site, leg) + " and the other highways. It carries straight on through the interchange; " + Crowded(site) + ".");
            }
            Junctions(layoutNow);
            return attempt;
        }

        /// <summary>Why a highway gets no ramps of its own when too many meet.</summary>
        private static string Crowded(Site site)
        {
            int highways = 0;
            foreach (var leg in site.Legs) if (leg.Class == LegClass.Highway) highways++;
            return Capital(Number(highways)) + " highway legs meet here and this approach has no room for another exit or entry beside the other ramps";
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
                case Family.Walk: return "no street or path near enough to join (a long path straight across the site isn't a route anyone walks)";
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
                    // Two highways may meet at a sharp bend (a player's highway turning a corner in a small area): only a U-turn is too much.
                    float most = highway ? MostHighwayBend : family == Family.Rail ? 90f : straight ? StraightDegrees : 120f;
                    if (family == Family.Walk && !straight && distance > LongestPath) continue;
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
                // A track keeps its own line straight through, under the interchange in a tunnel; when that didn't fit, it shifts a
                // little to one side or the other (clear of the ramp splits it met), and only then goes round the interchange's
                // middle. A path whose footbridge didn't fit goes under in an underpass instead.
                int track = 0;
                if (dropped.ContainsKey((a.In.End, TrackThrough)))
                    for (track = 1; track <= TrackShifts.Length && dropped.ContainsKey((a.In.End, TrackShift - (track - 1))); track++) { }
                bool under = dropped.ContainsKey((a.In.End, PathUnder));
                var link = a.KeptTwoWay ? TwoWayLink(site, attempt.Layout, a, b, track, under) : DividedLink(site, attempt.Layout, a, b);
                Note($"pair {a.Class} {a.Mouth} - {b.Class} {b.Mouth}: {(link == null ? "no fit" : "placed")}");
                if (link == null) continue;
                used.Add(a);
                used.Add(b);
                attempt.Links.Add(link);
            }
        }

        /// <summary>Joins each free street (or path) leg square on to the nearest road it may meet, as a T.</summary>
        /// <summary>How far a T may run from its leg's end to the road it joins; a path's first try is shorter.</summary>
        private const float TeeReach = 700f, ShortPath = 300f;

        /// <summary>How far a path runs on alongside the road it came in beside before it turns, per try.</summary>
        private const float AlongsideStep = 90f;

        /// <summary>
        /// A path runs further than this across open ground only straight on (within <see cref="PathOnDegrees"/> of its own
        /// line): a long diagonal over the site isn't a route anyone walks.
        /// </summary>
        private const float LongestPath = 450f, PathOnDegrees = 25f;

        private static void Tees(Site site, Attempt attempt, HashSet<Leg> used, Dictionary<(int, int), string> dropped, Family family, float reach = TeeReach)
        {
            foreach (var leg in site.Legs)
            {
                if (used.Contains(leg) || Modes.FamilyOf(leg.Class) != family || leg.Class == LegClass.Highway || !leg.KeptTwoWay) continue;
                if (dropped.ContainsKey((leg.In.End, -1))) continue;
                var link = Tee(site, attempt.Layout, leg, reach, dropped);
                if (link == null) continue;
                used.Add(leg);
                attempt.Links.Add(link);
            }
        }

        private static float HalfWidth(Site site, Leg leg)
        {
            var end = site.Request.Ends[leg.In.Missing ? leg.Out.End : leg.In.End];
            int lanes = end.LanesIn + end.LanesOut;
            return (leg.KeptTwoWay ? (end.Width > 0f ? end.Width : Modes.DefaultWidth(leg.Class, lanes)) : Standards.OneWayWidth(leg.In.Lanes)) * 0.5f;
        }

        /// <summary>The cheapest CSC between two poses that the placed roads leave room for, at the largest radius that has one.</summary>
        private static Path Connect(Layout layout, float2 from, float fromAngle, float2 to, float toAngle, LegClass kind, float halfWidth,
            int endHost, float endLead, Path tail, out float radius, float crossingCost = CrossingCost, bool round = false, float head = 0f)
        {
            radius = 0f;
            // Straight on first for this far: the link's curve starts further in.
            var start = head > 0f ? Path.From(from, fromAngle).Line(head) : null;
            if (start != null)
            {
                if (!layout.Site.Inside(start.EndPoint)) return null;
                from = start.EndPoint;
            }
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
                    if (start != null) path = Path.From(start.StartPoint, start.StartAngle).Then(start).Then(path);
                    string why = layout.Clear(path, halfWidth, -1, -1, 0f, -1, endHost, endLead, out int crossings) ?? (Modes.FamilyOf(kind) == Family.Motor ? Intrudes(layout, path) : round ? Middle(layout, path) : null)
                        ?? Approaches(layout, path, halfWidth);
                    if (why != null) { Note($"   r {r:0} kind {s0},{s1}: {why}"); continue; }
                    float cost = path.Length + crossings * crossingCost;
                    if (cost < bestCost) { bestCost = cost; best = path; }
                }
                if (best != null) { radius = r; return best; }
                if (r <= least) break;
            }
            return null;
        }

        /// <param name="track">A track's try: 0 straight through, 1 to <see cref="TrackShifts"/>'s length shifted sideways, then round.</param>
        private static Link TwoWayLink(Site site, Layout layout, Leg a, Leg b, int track = 0, bool under = false)
        {
            float half = HalfWidth(site, a);
            bool rail = Modes.FamilyOf(a.Class) == Family.Rail;
            Path path = null;
            float radius = 0f;
            int key = -1;
            // Once the straight line was refused: the next shift that fits, else round the middle.
            if (rail)
                for (int shift = math.max(track, 1); track >= 1 && shift <= TrackShifts.Length && path == null; shift++)
                {
                    path = Round(layout, a, b, half, out radius, TrackShifts[shift - 1], true);
                    key = TrackShift - (shift - 1);
                }
            if (path == null)
            {
                bool round = rail && track >= 1;
                path = Connect(layout, a.In.Node, a.In.Angle, b.Out.Node, b.Out.Angle, a.Class, half, -1, 0f, null, out radius, round: round);
                key = rail && !round ? TrackThrough : -1;
            }
            // A railway that can't pass under the interchange keeps its own line round it rather than through it.
            if (path == null && rail) path = Round(layout, a, b, half, out radius);
            if (path == null) return null;
            var strand = AddLink(site, layout, path, layout.EndNode(a.In), layout.EndNode(b.Out), a, b, half * 2f, radius);
            strand.Underpass = under && Modes.FamilyOf(a.Class) == Family.Walk;
            var link = new Link { From = a, To = b, Words = Words(a.Class), Key = key };
            link.Strands.Add(strand.Id);
            return link;
        }

        /// <summary>
        /// A track between two ends that can't run straight across without passing through the interchange: two curves
        /// through a point beside it (the nearest side first), at the track's own radii, kept clear of every ramp.
        /// </summary>
        /// <param name="shift">Only this offset, the line still through the middle (a small shift off a split it met).</param>
        private static Path Round(Layout layout, Leg a, Leg b, float half, out float radius, float shift = 0f, bool shifted = false)
        {
            radius = 0f;
            float2 from = a.In.Node, to = b.Out.Node, middle = (from + to) * 0.5f;
            float2 along = math.normalizesafe(to - from), side = Plan.Left(along);
            float heading = Plan.Angle(along);
            float design = Modes.DesignRadius(a.Class, layout.Standards), least = Modes.LeastRadius(a.Class);
            foreach (float offset in shifted ? new[] { shift } : new[] { 150f, -150f, 250f, -250f, 350f, -350f, 450f, -450f, 550f, -550f })
            {
                float2 through = middle + side * offset;
                if (!layout.Site.Inside(through)) continue;
                for (float scale = 1f; design * scale >= least * 0.999f; scale *= 0.7f)
                {
                    float r = math.max(least, design * scale);
                    var first = Shortest(from, a.In.Angle, through, heading, r);
                    var second = Shortest(through, heading, to, b.Out.Angle, r);
                    if (first == null || second == null) continue;
                    var path = Path.From(from, a.In.Angle).Then(first).Then(second);
                    if (layout.Clear(path, half, -1, -1, 0f, -1, -1, 0f, out _) != null || (!shifted && Middle(layout, path) != null) || Approaches(layout, path, half) != null) continue;
                    radius = r;
                    return path;
                }
            }
            return null;
        }

        /// <summary>The shortest CSC between two poses at one radius that turns no more than it must.</summary>
        private static Path Shortest(float2 from, float fromAngle, float2 to, float toAngle, float radius)
        {
            Path best = null;
            float expected = Plan.Wrap(toAngle - fromAngle);
            foreach (var (s0, s1) in Layout.AllKinds)
            {
                var csc = Path.Csc(from, fromAngle, to, toAngle, s0 * radius, s1 * radius);
                if (csc == null || math.abs(csc.Turn - expected) > 0.05f) continue;
                float turning = 0f;
                foreach (var segment in csc.Segments) turning += math.abs(segment.Curvature) * segment.Length;
                if (turning > math.abs(expected) + math.PI * 0.5f) continue;
                if (best == null || csc.Length < best.Length) best = csc;
            }
            return best;
        }

        /// <summary>Two divided roads: each carriageway runs on to the other road's carriageway the same way.</summary>
        private static Link DividedLink(Site site, Layout layout, Leg a, Leg b)
        {
            var standards = layout.Standards;
            var role = Modes.RoleOf(a.Class);
            var paths = new Path[2];
            var pairs = new[] { (a.In, b.Out), (b.In, a.Out) };
            // Two highways that meet at a sharp bend in a small area: where a main line's curve doesn't fit, the link turns at a
            // connector's radius, as an interchange's own ramp between them would.
            bool connector = false;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                connector = attempt == 1;
                if (connector && a.Class != LegClass.Highway) return null;
                bool fits = true;
                for (int k = 0; k < 2 && fits; k++)
                {
                    var (from, to) = pairs[k];
                    float radius = connector ? standards.ConnectorRadius : Modes.DesignRadius(a.Class, standards);
                    float least = connector ? Standards.MinimumRadius(Role.Direct) : Modes.LeastRadius(a.Class);
                    paths[k] = layout.Through(from, to, role, radius, least);
                    float half = from.BuiltWidth * 0.5f;
                    fits = paths[k] != null && layout.Clear(paths[k], half, -1, -1, 0f, -1, -1, 0f, out _) == null;
                }
                // The carriageway outside the bend keeps clear outside the inner one: wider by the gap between them, and more until clear.
                float apart = (pairs[0].Item1.BuiltWidth + pairs[1].Item1.BuiltWidth) * 0.5f;
                if (fits && !Apart(paths[0], paths[1], apart))
                {
                    int outer = paths[0].Length > paths[1].Length ? 0 : 1;
                    var (from, to) = pairs[outer];
                    float inner = paths[1 - outer].MinimumRadius;
                    fits = false;
                    for (float extra = math.distance(a.In.Node, a.Out.Node); extra < 100f && !fits && inner < 1e5f; extra += 10f)
                    {
                        paths[outer] = layout.Through(from, to, role, inner + extra, inner + extra);
                        fits = paths[outer] != null && Apart(paths[0], paths[1], apart)
                            && layout.Clear(paths[outer], from.BuiltWidth * 0.5f, -1, -1, 0f, -1, -1, 0f, out _) == null;
                    }
                }
                if (fits) break;
                if (connector) return null;
            }
            var link = new Link { From = a, To = b, Words = Words(a.Class) };
            int corridor = layout.Strands.Count + 1000;
            for (int k = 0; k < 2; k++)
            {
                var (from, to) = pairs[k];
                var strand = a.Class == LegClass.Highway ? Grammar.MainlineAlong(layout, from, to, paths[k], corridor)
                    : layout.AddStrand(role, paths[k], layout.EndNode(from), layout.EndNode(to), from.Lanes, from.BuiltWidth, from.Prefab, corridor);
                strand.EndPrefab = to.Prefab;
                strand.Class = a.Class;
                strand.Grade = Modes.DesignGrade(a.Class, standards);
                if (connector) { strand.Role = Role.Direct; strand.DesignRadius = standards.ConnectorRadius; strand.Grade = standards.Grade(Role.Direct); }
                strand.SplitStart = from.SplitLength;
                strand.SplitEnd = to.SplitLength;
                link.Strands.Add(strand.Id);
            }
            return link;
        }

        /// <summary>Two roads that never meet stay this far apart, middle to middle, all along.</summary>
        private static bool Apart(Path a, Path b, float distance)
        {
            var pa = a.Sample(Layout.Step, out _);
            var pb = b.Sample(Layout.Step, out _);
            for (int i = 0; i < pa.Length; i++)
                for (int j = 0; j + 1 < pb.Length; j++)
                    if (Plan.DistanceToSegment(pa[i], pb[j], pb[j + 1], out _) < distance) return false;
            return true;
        }

        /// <summary>A free leg joined square on to a street or path already placed, at the cheapest point it can reach.</summary>
        private static Link Tee(Site site, Layout layout, Leg leg, float reach = TeeReach, Dictionary<(int, int), string> dropped = null)
        {
            float half = HalfWidth(site, leg);
            var options = new List<(float Estimate, int Host, float Station, int Side)>();
            foreach (var host in layout.Strands)
            {
                if (!MayJoin(leg.Class, host)) continue;
                // A road its T was left out from once (a pillar on a road, a crossing too low): another one this time.
                if (dropped != null && dropped.ContainsKey((leg.In.End, AvoidHost - host.Id))) continue;
                float length = host.Path.Length;
                for (float station = JunctionGap; station <= length - JunctionGap; station += 10f)
                {
                    if (!Free(layout, host, station)) continue;
                    float2 point = host.Path.PointAt(station);
                    float distance = math.distance(point, leg.Mouth);
                    if (distance > reach) continue;
                    if (Modes.FamilyOf(leg.Class) == Family.Walk && distance > LongestPath
                        && math.dot(math.normalizesafe(point - leg.Mouth), leg.Heading) < math.cos(math.radians(PathOnDegrees))) continue;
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
                var path = Connect(layout, leg.In.Node, leg.In.Angle, start, into, leg.Class, half, hostId, lead + 2f, tail, out float radius, TeeCrossingCost);
                // A path that can't turn off straight away runs on alongside the road it came in beside, then turns to its
                // junction: a footpath beside a highway to the road that crosses it, not a stub left behind.
                for (int step = 1; path == null && Modes.FamilyOf(leg.Class) == Family.Walk && step <= 3; step++)
                    path = Connect(layout, leg.In.Node, leg.In.Angle, start, into, leg.Class, half, hostId, lead + 2f, tail, out radius, TeeCrossingCost, head: step * AlongsideStep);
                if (path == null) continue;
                layout.Clear(path, half, -1, -1, 0f, -1, hostId, lead + 2f, out int crossed);
                float cost = path.Length + crossed * TeeCrossingCost;
                if (cost < bestCost) { bestCost = cost; best = path; bestHost = hostId; bestStation = station; bestRadius = radius; }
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

        /// <summary>
        /// Whether a street would run through the interchange's ramps: it keeps 40 m clear of them, so the interchange stays
        /// one clean structure and no street crosses its ramps on bridges stacked over its own. (Tracks and paths may pass under
        /// or over them.)
        /// </summary>
        private static string Intrudes(Layout layout, Path path)
        {
            var points = path.Sample(8f, out _);
            foreach (var strand in layout.Strands)
            {
                bool ramp = strand.Role == Role.Direct || strand.Role == Role.SemiDirect || strand.Role == Role.Loop || strand.Role == Role.Diagonal
                    || strand.Role == Role.Trunk || strand.Role == Role.Collector;
                if (!ramp) continue;
                float keep = strand.HalfWidth + 40f;
                for (int k = 0; k < strand.Points.Length; k += 2)
                    foreach (var point in points)
                        if (math.distancesq(point, strand.Points[k]) < keep * keep) return "it would run through the interchange's ramps";
            }
            return null;
        }

        /// <summary>
        /// Whether a link would cross the city's road beyond another open end (that road isn't the plan's, so nothing lifts it):
        /// the game would join the two at grade there, a path onto a highway (the 28 November beauty review: "both paths cross a
        /// highway carriageway at grade at the area edges").
        /// </summary>
        private static string Approaches(Layout layout, Path path, float halfWidth)
        {
            var points = path.Sample(8f, out _);
            float2 first = points[0], last = points[points.Length - 1];
            foreach (var leg in layout.Site.Legs)
                foreach (var carriageway in leg.In == leg.Out ? new[] { leg.In } : new[] { leg.In, leg.Out })
                {
                    if (carriageway == null) continue;
                    float2 node = carriageway.Node;
                    // The link's own ends.
                    if (math.distance(node, first) < 2f || math.distance(node, last) < 2f) continue;
                    float2 beyond = node - leg.Heading * ApproachLength;
                    float keep = halfWidth + carriageway.Width * 0.5f + 2f;
                    for (int k = 0; k < points.Length; k++)
                    {
                        // Near the end itself only beyond it: the open end is where links may start beside one another.
                        if (math.dot(points[k] - node, leg.Heading) > 0f) continue;
                        if (Plan.DistanceToSegment(points[k], node, beyond, out _) < keep) return "it would cross the road beyond another open end";
                    }
                }
            return null;
        }

        /// <summary>How far beyond an open end its city road is kept clear: past any drawn area's edge.</summary>
        private const float ApproachLength = 200f;

        /// <summary>
        /// Whether a track would run through the middle of the interchange, where its flyovers stack: it may cross ramps and
        /// main lines further out (on a bridge or under one), but keeps a connector's radius clear of the middle.
        /// </summary>
        private static string Middle(Layout layout, Path path)
        {
            bool interchange = false;
            foreach (var strand in layout.Strands)
                interchange |= strand.Role == Role.Direct || strand.Role == Role.SemiDirect || strand.Role == Role.Loop || strand.Role == Role.Diagonal;
            if (!interchange) return null;
            float keep = layout.Standards.ConnectorRadius;
            foreach (var point in path.Sample(8f, out _))
                if (math.distancesq(point, layout.Site.Centre) < keep * keep) return "it would run through the middle of the interchange";
            return null;
        }

        /// <summary>A street meets streets (and a crossroad); a path meets paths, else a street.</summary>
        private static bool MayJoin(LegClass kind, Strand host)
        {
            if (Modes.IsStreet(kind)) return host.Role == Role.Street || host.Role == Role.Crossroad || host.Role == Role.Ring;
            if (Modes.FamilyOf(kind) == Family.Walk) return host.Role == Role.Path || host.Role == Role.Street || host.Role == Role.Crossroad;
            return false;
        }

        /// <summary>No junction, terminal or ramp node on the road within the junction gap of this station.</summary>
        private static bool Free(Layout layout, Strand host, float station)
        {
            if (station < JunctionGap || station > host.Path.Length - JunctionGap) return false;
            foreach (var attachment in host.Attachments)
            {
                if (math.abs(attachment.Station - station) < JunctionGap) return false;
                // Nor beside a slip road's taper.
                if (layout.SlipZone(attachment.Node, out float from, out float to) && station > from - JunctionGap && station < to + JunctionGap) return false;
            }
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
                if (!Free(layout, a, crossing.StationA) || !Free(layout, b, crossing.StationB) || Crowded(layout, a, b, a.Path.PointAt(crossing.StationA))) continue;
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

        /// <summary>The latest-placed link that crosses a given road (one of the core's that can't fit its levels any more).</summary>
        private static Link Crossing(Attempt attempt, int strand)
        {
            for (int i = attempt.Links.Count - 1; i >= 0; i--)
                foreach (int own in attempt.Links[i].Strands)
                    foreach (var crossing in attempt.Crossings)
                        if ((crossing.A == own && crossing.B == strand) || (crossing.B == own && crossing.A == strand)) return attempt.Links[i];
            return null;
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

        /// <summary>A track's link laid straight through the interchange (<see cref="Link.Key"/>): when it doesn't fit, it shifts, then goes round.</summary>
        private const int TrackThrough = -9;

        /// <summary>
        /// A track's link shifted sideways off its straight line, keyed <see cref="TrackShift"/> less the try (below
        /// <see cref="AvoidHost"/>, so never read as a dropped pair): a split it ran under is often a few tens of metres away.
        /// </summary>
        private static readonly float[] TrackShifts = { 30f, -30f, 60f, -60f };

        private const int TrackShift = -500000;

        /// <summary>A path whose footbridge didn't fit over the highways: tried as an underpass once before it is left out.</summary>
        private const int PathUnder = -10;

        /// <summary>A path's T that broke a rule: its host is avoided once (keyed below this), before the path is left out.</summary>
        private const int AvoidHost = -1000;

        private static void Drop(Attempt attempt, Link link, Dictionary<(int, int), string> dropped, string reason, Dictionary<(int, int), int> retries)
        {
            if (link.To == null && link.Key == -1 && link.Host >= 0 && Modes.FamilyOf(link.From.Class) == Family.Walk)
            {
                bool tried = false;
                foreach (var key in dropped.Keys) tried |= key.Item1 == link.From.In.End && key.Item2 <= AvoidHost;
                if (!tried)
                {
                    dropped[(link.From.In.End, AvoidHost - link.Host)] = reason;
                    Note($"path {link.From.Mouth} tries another road: {reason}");
                    return;
                }
            }
            if (link.To != null && link.Key == -1 && Modes.FamilyOf(link.From.Class) == Family.Walk && !dropped.ContainsKey((link.From.In.End, PathUnder)))
            {
                dropped[(link.From.In.End, PathUnder)] = reason;
                Note($"path {link.From.Mouth} goes under: {reason}");
                return;
            }
            if ((link.Key == TrackThrough || (link.Key <= TrackShift && link.Key > TrackShift - TrackShifts.Length)) && !dropped.ContainsKey((link.From.In.End, link.Key)))
            {
                dropped[(link.From.In.End, link.Key)] = reason;
                Note($"track {link.From.Mouth} shifts: {reason}");
                return;
            }
            // A fan's ramp gets other tries (another road to leave or join, the other kind of flyover) before it is left out.
            if ((link.Key == -8 && link.To != null) || (link.Key == -6 && attempt.Layout.Site.DirectionalFans && !attempt.KeepFanHosts))
            {
                var key = (link.From.In.End, link.To?.In.End ?? link.Key);
                retries.TryGetValue(key, out int tried);
                if (tried < FanRetries && !retries.ContainsKey((-1, -1))) { retries[key] = tried + 1; Note($"retry {tried + 1} for {link.Words}: {reason}"); return; }
            }
            dropped[link.To != null ? (link.From.In.End, link.To.In.End) : (link.From.In.End, link.Key)] = reason;
            Note($"dropped {link.From.Class} {link.From.Mouth}: {reason}");
        }

        // ── spurs and diamonds ──

        /// <summary>
        /// A highway leg the interchange doesn't take joins the nearest highway leg's approach: its inbound half merges onto
        /// that highway's road in (so it reaches everything that road reaches), its outbound half leaves that highway's road
        /// out. Only the way between the two of them is left out (it would need a loop back).
        /// </summary>
        private static void Spurs(Site site, Attempt attempt, HashSet<Leg> used, Dictionary<(int, int), string> dropped)
        {
            var layout = attempt.Layout;
            var standards = layout.Standards;
            foreach (var leg in site.Legs)
            {
                if (leg.Class != LegClass.Highway || used.Contains(leg) || leg.KeptTwoWay || attempt.Passing.Contains(leg)) continue;
                // The highways already built, nearest first: each a road in that starts at an open end and one out that ends at one.
                var hosts = new List<(float Distance, Leg Leg, Strand In, Strand Out)>();
                foreach (var other in site.Legs)
                {
                    if (other == leg || other.Class != LegClass.Highway || !used.Contains(other)) continue;
                    Strand a = null, b = null;
                    foreach (var strand in layout.Strands)
                    {
                        if (strand.Role != Role.Mainline && strand.Role != Role.Trunk) continue;
                        var start = layout.Nodes[strand.StartNode];
                        var end = layout.Nodes[strand.EndNode];
                        if (start.Kind == NodeKind.OpenEnd && start.End == other.In.End) a = strand;
                        if (end.Kind == NodeKind.OpenEnd && end.End == other.Out.End) b = strand;
                    }
                    if (a != null && b != null) hosts.Add((math.distance(leg.Mouth, other.Mouth), other, a, b));
                }
                hosts.Sort((x, y) => x.Distance.CompareTo(y.Distance));
                string words = "the highway from the " + Compass(site, leg);
                string why = null;
                if (dropped.ContainsKey((leg.In.End, -6))) continue;
                // Both halves or neither: a spur that only goes one way would leave the other half a dead end. Each host is
                // tried with the near stretch of its roads first, then the whole of them.
                foreach (var (_, host, roadIn, roadOut) in hosts)
                {
                    Strand placedOn = null, placedOff = null;
                    // Onto the host's road in before the interchange's first exit off it, so its traffic can take every
                    // ramp; off its road out after the last entry onto it, so every ramp's traffic can reach it.
                    float firstExit = roadIn.Path.Length, lastEntry = 0f;
                    foreach (var attachment in roadIn.Attachments) if (attachment.Kind == NodeKind.Diverge) firstExit = math.min(firstExit, attachment.Station);
                    foreach (var attachment in roadOut.Attachments) if (attachment.Kind == NodeKind.Merge) lastEntry = math.max(lastEntry, attachment.Station);
                    // Failing that (the core's ramps start too near the ends to weave with), anywhere along them: the ways it can't
                    // reach then are listed as left out.
                    foreach (var (reach, limited) in new[] { (0.9f, true), (0.45f, false), (0.9f, false) })
                    {
                        if (placedOn == null)
                        {
                            var onto = new RampSpec { Name = words + " onto the highway from the " + Compass(site, host), Form = RampForm.Direct, Role = Role.Direct,
                                Radius = standards.ConnectorRadius, Lanes = 1, CrossingCost = 400f };
                            onto.Start = Anchor.OpenEnd(leg.In);
                            onto.End = Anchor.Entry(roadIn.Id, roadIn.SplitStart + 30f, limited ? math.min(roadIn.Path.Length * reach, firstExit) : roadIn.Path.Length * reach);
                            placedOn = layout.Place(onto);
                            if (placedOn == null) { why = layout.Failure; layout.Failure = null; }
                        }
                        if (placedOff == null)
                        {
                            var off = new RampSpec { Name = "the highway to the " + Compass(site, host) + " off to the " + Compass(site, leg), Form = RampForm.Direct, Role = Role.Direct,
                                Radius = standards.ConnectorRadius, Lanes = 1, CrossingCost = 400f };
                            off.Start = Anchor.Exit(roadOut.Id, limited ? math.max(roadOut.Path.Length * (1f - reach), lastEntry) : roadOut.Path.Length * (1f - reach), roadOut.Path.Length - roadOut.SplitEnd - 30f);
                            off.End = Anchor.OpenEnd(leg.Out);
                            placedOff = layout.Place(off);
                            if (placedOff == null) { why = layout.Failure; layout.Failure = null; }
                        }
                    }
                    if (placedOn == null || placedOff == null)
                    {
                        // ponytail: a half-placed spur stays in the layout unused; the levels and rules see it. Rebuilding the
                        // layout without it is the upgrade if it ever gets in the way.
                        if (placedOn != null || placedOff != null) { why = "only one of its two slip roads fits"; attempt.LeftOut.Add("Left out: " + words + ". Only one of its two slip roads onto the highway from the " + Compass(site, host) + " fits."); }
                        if (placedOn != null || placedOff != null) break;
                        continue;
                    }
                    placedOn.Class = placedOff.Class = LegClass.Highway;
                    var link = new Link { From = leg, Words = words, Key = -6 };
                    link.Strands.Add(placedOn.Id);
                    link.Strands.Add(placedOff.Id);
                    used.Add(leg);
                    attempt.Links.Add(link);
                    attempt.LeftOut.Add("Left out: between " + words + " and the highway from the " + Compass(site, host)
                        + ". They share that highway's approach; a ramp between them would need a loop back, and nobody drives it.");
                    break;
                }
                if (!used.Contains(leg) && why != null) attempt.Left[leg] = Sentence(why).TrimEnd('.').ToLowerInvariant();
            }
        }

        private static void ShareApproaches(Site site, Attempt attempt, HashSet<Leg> used, Dictionary<(int, int), string> dropped, Dictionary<(int, int), int> retries)
        {
            var layout = attempt.Layout;
            var standards = layout.Standards;
            var directional = site.DirectionalFans;
            var waiting = new List<Leg>();
            foreach (var leg in site.Legs)
                if (leg.Class == LegClass.Highway && !used.Contains(leg) && !leg.KeptTwoWay && !dropped.ContainsKey((leg.In.End, -6))) waiting.Add(leg);
            float Apart(Leg a, Leg b) => math.degrees(math.acos(math.clamp(math.dot(a.Heading, b.Heading), -1f, 1f)));
            while (waiting.Count > 0)
            {
                // The waiting leg nearest (by angle) to one already joined goes next, so shared approaches grow outwards.
                Leg leg = null;
                float nearestAngle = float.MaxValue;
                foreach (var candidate in waiting)
                    foreach (var other in site.Legs)
                        if (other != candidate && other.Class == LegClass.Highway && used.Contains(other) && RoadIn(layout, other) != null && Apart(candidate, other) < nearestAngle)
                        { nearestAngle = Apart(candidate, other); leg = candidate; }
                if (leg == null) break;
                waiting.Remove(leg);
                // The highways already joined, nearest in angle first: each with a one-way road in from its open end and one out to it.
                var hosts = new List<(float Distance, Leg Leg, Strand In, Strand Out)>();
                foreach (var other in site.Legs)
                {
                    if (other == leg || other.Class != LegClass.Highway || !used.Contains(other)) continue;
                    Strand a = RoadIn(layout, other), b = RoadOut(layout, other);
                    // A neighbour, not a highway across the site: sharing that one's approach would hairpin round the core.
                    if (a != null && b != null && Apart(leg, other) <= MostShareDegrees) hosts.Add((Apart(leg, other), other, a, b));
                }
                hosts.Sort((x, y) => x.Distance != y.Distance ? x.Distance.CompareTo(y.Distance) : x.Leg.Index.CompareTo(y.Leg.Index));
                string words = "the highway from the " + Compass(site, leg);
                string why = null;
                // Each half takes the nearest neighbour whose road it fits beside (the two halves may share different ones),
                // each first on the plain stretch outside the core's ramps, then further in.
                Strand placedOn = null, placedOff = null;
                // The three nearest neighbours at most (all within MostShareDegrees): further ones cost time and never fitted.
                for (int h = 0; h < hosts.Count && h < 3 && (placedOn == null || placedOff == null); h++)
                {
                    retries.TryGetValue((leg.In.End, -6), out int retry);
                    var (_, host, roadIn, roadOut) = hosts[(h + retry) % hosts.Count];
                    // Onto the host's road in before the interchange's first exit off it, so its traffic can take every
                    // ramp; off its road out after the last entry onto it, so every ramp's traffic can reach it.
                    float firstExit = roadIn.Path.Length, lastEntry = 0f;
                    foreach (var attachment in roadIn.Attachments) if (attachment.Kind == NodeKind.Diverge || attachment.Kind == NodeKind.Fork) firstExit = math.min(firstExit, attachment.Station);
                    foreach (var attachment in roadOut.Attachments) if (attachment.Kind == NodeKind.Merge || attachment.Kind == NodeKind.Join) lastEntry = math.max(lastEntry, attachment.Station);
                    // Two highways merging: the one on the host's left joins its road in from the left (it has crossed the
                    // host's road out already) and leaves its road out on the right; the one on its right the other way round.
                    // Either way only one slip road crosses the host, as a motorway merges with another. Failing that, an
                    // ordinary entry and exit on the slow side.
                    bool onLeft = Plan.Cross(host.Heading, leg.Mouth - host.Mouth) > 0f;
                    // Turned down once already (the rules or levels): plain slip roads only.
                    foreach (bool merging in retries.ContainsKey((leg.In.End, -6)) ? new[] { false } : new[] { true, false })
                        foreach (var (reach, limited) in new[] { (0.9f, true), (0.45f, false), (0.9f, false) })
                        {
                            if (placedOn == null)
                            {
                                var onto = new RampSpec { Name = words + " onto the highway from the " + Compass(site, host), Form = RampForm.Direct, Role = Role.Direct,
                                    Radius = standards.ConnectorRadius, MinimumRadius = directional ? Standards.LeadRadius : 0f,
                                    Lanes = 1, CrossingCost = 400f, Candidates = 6, Climb = SpurClimb(standards),
                                    // No hairpins round the core: a slip road reaches no further than its two roads' mouths are apart.
                                    MostLength = 1.5f * math.distance(leg.Mouth, host.Mouth) + 250f };
                                onto.Start = Anchor.OpenEnd(leg.In);
                                onto.End = Anchor.Entry(roadIn.Id, roadIn.SplitStart + 30f, limited ? math.min(roadIn.Path.Length * reach, firstExit) : roadIn.Path.Length * reach);
                                if (merging) { onto.End.Splits = true; onto.End.LeadSide = onLeft ? 1f : -1f; }
                                placedOn = layout.Place(onto);
                                if (placedOn == null) { why = layout.Failure; layout.Failure = null; }
                            }
                            if (placedOff == null)
                            {
                                var off = new RampSpec { Name = "the highway to the " + Compass(site, host) + " off to the " + Compass(site, leg), Form = RampForm.Direct, Role = Role.Direct,
                                    Radius = standards.ConnectorRadius, MinimumRadius = directional ? Standards.LeadRadius : 0f,
                                    Lanes = 1, CrossingCost = 400f, Candidates = 6, Climb = SpurClimb(standards),
                                    MostLength = 1.5f * math.distance(leg.Mouth, host.Mouth) + 250f };
                                off.Start = Anchor.Exit(roadOut.Id, limited ? math.max(roadOut.Path.Length * (1f - reach), lastEntry) : roadOut.Path.Length * (1f - reach), roadOut.Path.Length - roadOut.SplitEnd - 30f);
                                off.End = Anchor.OpenEnd(leg.Out);
                                if (merging) { off.Start.Splits = true; off.Start.LeadSide = onLeft ? -1f : 1f; }
                                placedOff = layout.Place(off);
                                if (placedOff == null) { why = layout.Failure; layout.Failure = null; }
                            }
                        }
                }
                if (placedOn != null || placedOff != null)
                {
                    // Branches take their lanes at the exits along the approach. Any remaining change uses a
                    // separated lane-change piece before the merge or before joining the city road.
                    if (placedOn != null) placedOn.WidthFollowsLanes = true;
                    if (placedOff != null) placedOff.WidthFollowsLanes = true;
                    var link = new Link { From = leg, Words = words, Key = -6 };
                    foreach (var placed in new[] { placedOn, placedOff })
                        if (placed != null) { placed.Class = LegClass.Highway; link.Strands.Add(placed.Id); }
                    used.Add(leg);
                    attempt.Links.Add(link);
                    // One half joined is still better than none: the other is reported with its reason.
                    if (placedOn == null) attempt.HalfLeft.Add((leg, leg.In.End, "its slip road onto a neighbouring highway doesn't fit (" + Sentence(why ?? "no room").TrimEnd('.').ToLowerInvariant() + ")"));
                    if (placedOff == null) attempt.HalfLeft.Add((leg, leg.Out.End, "its slip road off a neighbouring highway doesn't fit (" + Sentence(why ?? "no room").TrimEnd('.').ToLowerInvariant() + ")"));
                }
                if (!used.Contains(leg) && why != null) { attempt.Left[leg] = Sentence(why).TrimEnd('.').ToLowerInvariant(); Note($"spur {Compass(site, leg)} failed: {why}"); }
            }
        }

        /// <summary>A highway shares the approach of one at most this far round from it (degrees between their headings).</summary>
        private const float MostShareDegrees = 100f;

        /// <summary>
        /// A shared approach's slip roads braid over each other and the host's other carriageway: room from each end to climb a
        /// level at 1.5 times their grade first, or the levels can't fit later.
        /// </summary>
        private static float SpurClimb(Standards standards) => Standards.CrossingGap / (standards.Grade(Role.Direct) * 1.5f);

        /// <summary>
        /// Where a street crosses a highway (both carriageways), a diamond onto it: off each carriageway before the street and
        /// on after it, both meeting the street at one junction on that carriageway's side, as the grammar's service designs do.
        /// </summary>
        private static void Diamonds(Site site, Attempt attempt, Dictionary<(int, int), string> dropped, bool addedHighwaysOnly = false)
        {
            var layout = attempt.Layout;
            var standards = layout.Standards;
            var streets = new List<Strand>();
            foreach (var strand in layout.Strands) if (strand.Role == Role.Street && strand.TwoWay) streets.Add(strand);
            var corridors = new Dictionary<int, List<Strand>>();
            foreach (var strand in layout.Strands)
                if (strand.Role == Role.Mainline)
                {
                    if (!corridors.TryGetValue(strand.Corridor, out var list)) corridors[strand.Corridor] = list = new List<Strand>();
                    list.Add(strand);
                }
            int nextSharedTerminal = 100;
            foreach (var street in streets)
            {
                var link = attempt.Links.Find(l => l.Strands.Contains(street.Id));
                if (link == null || dropped.ContainsKey((link.From.In.End, -7))) continue;
                foreach (var pair in corridors)
                {
                    var mains = pair.Value;
                    if (mains.Count != 2) continue;
                    if (addedHighwaysOnly && !attempt.Links.Exists(road => road.Strands.Contains(mains[0].Id))) continue;
                    var at = new float[2];
                    var on = new float[2];
                    if (!Grammar.Crossing(street, mains[0], out at[0], out on[0]) || !Grammar.Crossing(street, mains[1], out at[1], out on[1])) continue;
                    float middle = (at[0] + at[1]) * 0.5f;
                    float2 centre = street.Path.PointAt(middle);
                    float width = math.max(mains[0].Width, mains[1].Width);
                    float near = Standards.CarriagewayGap(width) * 0.5f + width * 0.5f + 12f;
                    if (middle - near - standards.TightTerminal < JunctionGap || middle + near + standards.TightTerminal > street.Path.Length - JunctionGap) continue;
                    int placed = 0;
                    for (int d = 0; d < 2; d++)
                    {
                        var main = mains[d];
                        float station = on[d];
                        float2 heading = Plan.Direction(main.Path.AngleAt(station));
                        int outward = Plan.Cross(heading, street.Path.PointAt(middle + 30f) - centre) < 0f ? 1 : -1;
                        float2 crossHeading = Plan.Direction(street.Path.AngleAt(middle));
                        int upstreamSide = Plan.Cross(crossHeading, -heading) > 0f ? 1 : -1;
                        float first = near, last = first + standards.TightTerminal;
                        float from = math.min(middle + outward * first, middle + outward * last), to = math.max(middle + outward * first, middle + outward * last);
                        int share = nextSharedTerminal++;
                        var off = new RampSpec { Name = "the exit to the street", Form = RampForm.Diagonal, Role = Role.Diagonal, Radius = standards.ServiceRampRadius };
                        off.Start = Anchor.Exit(main.Id, main.SplitStart + 20f, station - near);
                        off.End = Anchor.Terminal(street.Id, from, to, upstreamSide, share, outward);
                        var onto = new RampSpec { Name = "the entry from the street", Form = RampForm.Diagonal, Role = Role.Diagonal, Radius = standards.ServiceRampRadius };
                        onto.Start = Anchor.Terminal(street.Id, from, to, -upstreamSide, share, outward);
                        onto.End = Anchor.Entry(main.Id, station + near, main.Path.Length - main.SplitEnd - 20f);
                        foreach (var spec in new[] { off, onto })
                        {
                            Grammar.Resolve(layout, street, spec.Start, true);
                            Grammar.Resolve(layout, street, spec.End, false);
                            var ramp = layout.Place(spec);
                            if (ramp == null) { layout.Failure = null; continue; }
                            ramp.Class = LegClass.Highway;
                            var rampLink = new Link { From = link.From, Words = "a diamond ramp", Key = -7 };
                            rampLink.Strands.Add(ramp.Id);
                            attempt.Links.Add(rampLink);
                            placed++;
                        }
                    }
                    if (placed > 0) attempt.Diamonds++;
                    if (placed > 0 && placed < 4)
                        attempt.LeftOut.Add("Left out: " + Planner.Count(4 - placed, "ramp") + " of the diamond where a street crosses the highway. No room for " + (4 - placed == 1 ? "it" : "them") + " beside the other ramps.");
                }
            }
        }

        // ── the hub ──

        /// <summary>Highways that run straight through a hub, at most (each pair is a level of its own).</summary>
        private const int MostThrough = 2;

        /// <summary>Ring length per node on it (a slip's taper and the gap to the next), metres.</summary>
        private const float RingSpacing = 85f;

        /// <summary>
        /// Whether the grammar's interchange can take every road leg: three or four highways and nothing else on wheels, or
        /// two highways and the two-way road crossing between them.
        /// </summary>
        private static bool CoreCanTakeEveryRoad(Site site)
        {
            int highways = 0, streets = 0;
            foreach (var leg in site.Legs)
            {
                if (leg.Class == LegClass.Highway) highways++;
                else if (Modes.FamilyOf(leg.Class) == Family.Motor) streets++;
            }
            return (streets == 0 && (highways == 3 || highways == 4)) || (highways == 2 && streets == 2);
        }

        /// <summary>
        /// Highway legs facing each other across the site that can run straight through, straightest first and nearest the
        /// middle, no leg twice.
        /// </summary>
        private static List<(Leg A, Leg B)> ThroughPairs(List<Leg> legs, float2 centre, bool useCentre)
        {
            var candidates = new List<(float Cost, int A, int B)>();
            for (int i = 0; i < legs.Count; i++)
                for (int j = i + 1; j < legs.Count; j++)
                {
                    Leg a = legs[i], b = legs[j];
                    if (a.Class != LegClass.Highway || b.Class != LegClass.Highway) continue;
                    float2 delta = b.Mouth - a.Mouth;
                    float distance = math.length(delta);
                    if (distance < 1f || math.dot(delta, a.Heading) / distance < 0.6f || math.dot(-delta, b.Heading) / distance < 0.6f) continue;
                    float turn = math.degrees(math.acos(math.clamp(math.dot(a.Heading, -b.Heading), -1f, 1f)));
                    if (turn > 30f) continue;
                    float off = useCentre ? math.abs(Plan.Cross(delta / distance, centre - a.Mouth)) : 0f;
                    candidates.Add((TurnCost * turn + off, i, j));
                }
            candidates.Sort((x, y) => x.Cost != y.Cost ? x.Cost.CompareTo(y.Cost) : x.A != y.A ? x.A.CompareTo(y.A) : x.B.CompareTo(y.B));
            var pairs = new List<(Leg, Leg)>();
            var taken = new HashSet<int>();
            foreach (var (_, i, j) in candidates)
            {
                if (taken.Contains(i) || taken.Contains(j)) continue;
                taken.Add(i);
                taken.Add(j);
                pairs.Add((legs[i], legs[j]));
            }
            return pairs;
        }

        /// <summary>The hub's middle: the point nearest every road leg's line (as for one interchange), kept well inside the area.</summary>
        private static float2 HubCentre(Site site, List<Leg> legs)
        {
            float a11 = 0f, a12 = 0f, a22 = 0f, b1 = 0f, b2 = 0f;
            float2 mean = float2.zero;
            foreach (var leg in legs)
            {
                float2 n = Plan.Left(leg.Heading);
                float c = math.dot(n, leg.Mouth);
                a11 += n.x * n.x; a12 += n.x * n.y; a22 += n.y * n.y; b1 += n.x * c; b2 += n.y * c;
                mean += leg.Mouth;
            }
            mean /= legs.Count;
            float determinant = a11 * a22 - a12 * a12;
            float2 centre = math.abs(determinant) < 1e-3f ? mean : new float2((a22 * b1 - a12 * b2) / determinant, (a11 * b2 - a12 * b1) / determinant);
            float2 low = site.BoundaryMinimum, high = site.BoundaryMaximum, inset = (high - low) * 0.3f;
            return math.clamp(centre, low + inset, high - inset);
        }

        /// <summary>
        /// The hub: up to <see cref="MostThrough"/> highways straight through on their own levels, one one-way ring (anticlockwise
        /// in the planner's right-hand frame) round the middle, a slip road off each through highway onto the ring and one
        /// back on, a slip road from every other divided leg onto the ring and one off it, and every two-way street square on
        /// to the ring at a junction. Every road leg can then reach every other.
        /// </summary>
        private static bool LayHub(Site site, Attempt attempt, HashSet<Leg> used, Dictionary<(int, int), string> dropped, Variant variant, out string why)
        {
            why = null;
            var layout = attempt.Layout;
            var standards = layout.Standards;
            var motor = new List<Leg>();
            foreach (var leg in site.Legs)
                if (Modes.FamilyOf(leg.Class) == Family.Motor && !dropped.ContainsKey((leg.In.End, -1))) motor.Add(leg);
            if (motor.Count < 2) { why = "fewer than two roads to join"; return false; }
            float2 centre = HubCentre(site, motor);
            attempt.Centre = centre;
            attempt.Hub = true;

            // Highways straight through, each pair of carriageways one corridor (they go over or under together).
            var mains = new List<(Leg From, Leg To, Strand Road)>();
            foreach (var (a, b) in ThroughPairs(motor, centre, true))
            {
                if (attempt.ThroughHighways >= variant.Through) break;
                var forward = layout.Through(a.In, b.Out, Role.Mainline, standards.MainlineRadius, Standards.MinimumRadius(Role.Mainline) * 0.5f);
                var back = layout.Through(b.In, a.Out, Role.Mainline, standards.MainlineRadius, Standards.MinimumRadius(Role.Mainline) * 0.5f);
                if (forward == null || back == null) continue;
                if (layout.Clear(forward, Standards.OneWayWidth(a.In.Lanes) * 0.5f, -1, -1, 0f, -1, -1, 0f, out _) != null) continue;
                if (layout.Clear(back, Standards.OneWayWidth(b.In.Lanes) * 0.5f, -1, -1, 0f, -1, -1, 0f, out _) != null) continue;
                int corridor = layout.Strands.Count + 2000;
                mains.Add((a, b, Grammar.MainlineAlong(layout, a.In, b.Out, forward, corridor)));
                mains.Add((b, a, Grammar.MainlineAlong(layout, b.In, a.Out, back, corridor)));
                used.Add(a);
                used.Add(b);
                attempt.ThroughHighways++;
            }

            if (!variant.Ring)
            {
                attempt.Hub = false;
                attempt.CoreLabel = attempt.ThroughHighways > 0 ? "Highway" : null;
                return mains.Count > 0 || (why = "no highway runs straight through") == null;
            }
            // The ring: long enough for every node on it, short enough to leave the legs room to reach it.
            int nodes = mains.Count * 2;
            foreach (var leg in motor) if (!used.Contains(leg)) nodes += leg.KeptTwoWay ? 1 : 2;
            float radius = math.max(standards.LoopRadius * 2f, nodes * RingSpacing / (2f * math.PI)) * variant.Scale;
            float room = float.MaxValue;
            foreach (var leg in motor) room = math.min(room, math.distance(leg.Mouth, centre) - 110f);
            var boundary = site.Boundary;
            for (int i = 0, previous = boundary.Length - 1; i < boundary.Length; previous = i++)
                room = math.min(room, Plan.DistanceToSegment(centre, boundary[previous], boundary[i], out _) - 60f);
            radius = math.min(radius, room);
            if (radius < 50f) { why = "no room for a ring between the roads' ends"; return false; }
            attempt.RingRadius = radius;
            // The ring starts and ends in the widest gap between the roads, away from every node.
            var angles = new List<float>();
            foreach (var leg in motor) angles.Add(Plan.Angle(leg.Mouth - centre));
            angles.Sort();
            float start = angles[0], widest = -1f;
            for (int i = 0; i < angles.Count; i++)
            {
                float next = i + 1 < angles.Count ? angles[i + 1] : angles[0] + 2f * math.PI;
                if (next - angles[i] > widest) { widest = next - angles[i]; start = angles[i] + widest * 0.5f; }
            }
            float circumference = 2f * math.PI * radius;
            var ringPath = Path.From(centre + Plan.Direction(start) * radius, start + math.PI * 0.5f).Arc(1f / radius, circumference);
            int ringLanes = motor.Count > 8 ? 3 : 2;
            float ringHalf = Standards.OneWayWidth(ringLanes) * 0.5f;
            // Checked in halves: a closed ring would otherwise read as a road coming back across itself.
            var half0 = Path.From(ringPath.StartPoint, ringPath.StartAngle).Arc(1f / radius, circumference * 0.5f);
            var half1 = Path.From(half0.EndPoint, half0.EndAngle).Arc(1f / radius, circumference * 0.5f);
            string blocked = layout.Clear(half0, ringHalf, -1, -1, 0f, -1, -1, 0f, out _) ?? layout.Clear(half1, ringHalf, -1, -1, 0f, -1, -1, 0f, out _);
            if (blocked != null) { why = "the ring: " + blocked; return false; }
            var closure = layout.AddNode(NodeKind.Junction, ringPath.StartPoint);
            bool highways = false;
            foreach (var leg in motor) highways |= leg.Class == LegClass.Highway;
            var ring = layout.AddStrand(Role.Ring, ringPath, closure.Id, closure.Id, ringLanes, ringHalf * 2f, Layout.OneWayPrefab(ringLanes), layout.Strands.Count + 3000);
            ring.Class = highways ? LegClass.Highway : LegClass.Arterial;
            ring.Grade = standards.Grade(Role.Mainline);
            ring.DesignRadius = radius;
            closure.Host = ring.Id;
            closure.HostStation = 0f;

            float Station(float angle)
            {
                float turn = angle - start;
                turn -= 2f * math.PI * math.floor(turn / (2f * math.PI));
                return turn * radius;
            }
            // A stretch of the ring between two angles (anticlockwise), clear of its closure.
            (float From, float To) Stretch(float from, float to)
            {
                float a = Station(from), b = a + (to - from) * radius;
                float low = JunctionGap, high = circumference - JunctionGap;
                if (b > circumference)
                {
                    float before = high - a, after = b - circumference - low;
                    return before >= after ? (math.max(a, low), high) : (low, math.min(b - circumference, high));
                }
                return (math.max(a, low), math.min(b, high));
            }
            float Degrees(float d) => math.radians(d);

            // Each slip road looks for its place on the ring near its road first, then further round.
            void Ramp(Leg owner, int key, RampSpec spec, string words, Anchor wider)
            {
                if (dropped.ContainsKey((owner.In.End, key))) { attempt.LeftOut.Add("Left out: " + words + ". " + Sentence(dropped[(owner.In.End, key)])); return; }
                var placed = layout.Place(spec);
                if (placed == null)
                {
                    layout.Failure = null;
                    if (spec.Start.Kind == AnchorKind.Terminal) spec.Start = wider; else spec.End = wider;
                    placed = layout.Place(spec);
                }
                if (placed == null)
                {
                    attempt.LeftOut.Add("Left out: " + words + ". " + Sentence(layout.Failure ?? "it doesn't fit"));
                    layout.Failure = null;
                    return;
                }
                placed.Class = LegClass.Highway;
                var link = new Link { From = owner, Words = words, Key = key };
                link.Strands.Add(placed.Id);
                attempt.Links.Add(link);
            }
            RampSpec Spec(string name, int lanes, bool highway) => new RampSpec
            {
                Name = name, Form = RampForm.Diagonal, Role = Role.Diagonal, Lanes = math.clamp(lanes, 1, 2), CrossingCost = 400f,
                Radius = highway ? standards.ConnectorRadius : standards.ServiceRampRadius,
            };

            // Through highways: off before the ring, on after it.
            foreach (var (from, to, road) in mains)
            {
                var crossings = RingCrossings(road, centre, radius);
                float first = crossings.Count > 0 ? crossings[0] : Nearest(road, centre), last = crossings.Count > 0 ? crossings[crossings.Count - 1] : first;
                float firstAngle = Plan.Angle(road.Path.PointAt(first) - centre), lastAngle = Plan.Angle(road.Path.PointAt(last) - centre);
                float clear = standards.ExitLead + 40f;
                var off = Spec("the slip road off the highway from the " + Compass(site, from) + " onto the ring", 1, true);
                off.Start = Anchor.Exit(road.Id, road.SplitStart + 20f, first - clear);
                var (offFrom, offTo) = Stretch(firstAngle + Degrees(3f), firstAngle + Degrees(80f));
                off.End = Anchor.Terminal(ring.Id, offFrom, offTo, -1, -1, -1, 5f);
                var (offWide, offWideTo) = Stretch(firstAngle, firstAngle + Degrees(150f));
                Ramp(from, -2, off, "a slip road from the highway from the " + Compass(site, from) + " onto the ring", Anchor.Terminal(ring.Id, offWide, offWideTo, -1, -1, -1, 5f));
                var on = Spec("the slip road off the ring onto the highway to the " + Compass(site, to), 1, true);
                var (onFrom, onTo) = Stretch(lastAngle - Degrees(80f), lastAngle - Degrees(3f));
                on.Start = Anchor.Terminal(ring.Id, onFrom, onTo, -1, -1, 1, 5f);
                on.End = Anchor.Entry(road.Id, last + clear, road.Path.Length - road.SplitEnd - 20f);
                var (onWide, onWideTo) = Stretch(lastAngle - Degrees(150f), lastAngle);
                Ramp(to, -3, on, "a slip road from the ring onto the highway to the " + Compass(site, to), Anchor.Terminal(ring.Id, onWide, onWideTo, -1, -1, 1, 5f));
            }

            // Every other divided leg: a slip road onto the ring just after it, one off just before it (its inbound half is on
            // the side the ring runs on to, its outbound half the side the ring comes from, so the two never cross).
            foreach (var leg in motor)
            {
                if (used.Contains(leg) || leg.KeptTwoWay) continue;
                float angle = Plan.Angle(leg.Mouth - centre);
                bool highway = leg.Class == LegClass.Highway;
                var onto = Spec("the road from the " + Compass(site, leg) + " onto the ring", leg.In.Lanes, highway);
                onto.Start = Anchor.OpenEnd(leg.In);
                var (intoFrom, intoTo) = Stretch(angle + Degrees(5f), angle + Degrees(80f));
                onto.End = Anchor.Terminal(ring.Id, intoFrom, intoTo, -1, -1, -1, 5f);
                var off = Spec("the road off the ring to the " + Compass(site, leg), leg.Out.Lanes, highway);
                var (outFrom, outTo) = Stretch(angle - Degrees(80f), angle - Degrees(5f));
                off.Start = Anchor.Terminal(ring.Id, outFrom, outTo, -1, -1, 1, 5f);
                off.End = Anchor.OpenEnd(leg.Out);
                int before = attempt.Links.Count;
                var (intoWide, intoWideTo) = Stretch(angle, angle + Degrees(150f));
                var (outWide, outWideTo) = Stretch(angle - Degrees(150f), angle);
                Ramp(leg, -4, onto, "traffic from the " + Words(leg.Class) + " from the " + Compass(site, leg) + " onto the ring", Anchor.Terminal(ring.Id, intoWide, intoWideTo, -1, -1, -1, 5f));
                Ramp(leg, -5, off, "traffic off the ring onto the " + Words(leg.Class) + " to the " + Compass(site, leg), Anchor.Terminal(ring.Id, outWide, outWideTo, -1, -1, 1, 5f));
                if (attempt.Links.Count > before) used.Add(leg);
            }

            // Two-way streets: square on to the ring (or, failing that, to a street that meets it).
            foreach (var leg in motor)
            {
                if (used.Contains(leg) || !leg.KeptTwoWay || dropped.ContainsKey((leg.In.End, -1))) continue;
                var link = Tee(site, layout, leg);
                if (link == null) continue;
                used.Add(leg);
                attempt.Links.Add(link);
            }
            return true;
        }

        /// <summary>Stations where a road crosses the ring's circle, in order.</summary>
        private static List<float> RingCrossings(Strand road, float2 centre, float radius)
        {
            var found = new List<float>();
            for (int k = 0; k + 1 < road.Points.Length; k++)
            {
                float a = math.distance(road.Points[k], centre) - radius, b = math.distance(road.Points[k + 1], centre) - radius;
                if ((a < 0f) != (b < 0f)) found.Add(math.lerp(road.Stations[k], road.Stations[k + 1], a / (a - b)));
            }
            return found;
        }

        private static float Nearest(Strand road, float2 centre)
        {
            float best = float.MaxValue, station = 0f;
            for (int k = 0; k < road.Points.Length; k++)
            {
                float distance = math.distance(road.Points[k], centre);
                if (distance < best) { best = distance; station = road.Stations[k]; }
            }
            return station;
        }

        /// <summary>A hub's cost: levels and height first (strongly, more so under Low profile), then bridge deck, road length and anything left out.</summary>
        private static float HubCost(Attempt attempt, int levels, Priority priority)
        {
            float low = priority == Priority.LowProfile ? 3f : 1f;
            float highest = 0f, deck = 0f, length = 0f;
            foreach (var strand in attempt.Layout.Strands)
            {
                length += strand.Path.Length;
                for (int k = 1; k < strand.Points.Length; k++)
                {
                    highest = math.max(highest, strand.Heights[k] - strand.Original[k]);
                    if (strand.Bridge != null && strand.Bridge[k]) deck += (strand.Stations[k] - strand.Stations[k - 1]) * strand.Width;
                }
            }
            return levels * 40f * low + highest * 2f * low + deck / 1500f + length / 150f + attempt.Left.Count * 120f + attempt.LeftOut.Count * 60f;
        }

        /// <summary>Where a leg comes from, as seen in the game (x east, z north), from the middle of the area.</summary>
        internal static string Compass(Site site, Leg leg)
        {
            var end = site.Request.Ends[leg.In.Missing ? leg.Out.End : leg.In.End];
            float2 middle = (site.ToWorld(site.BoundaryMinimum) + site.ToWorld(site.BoundaryMaximum)) * 0.5f;
            float angle = math.degrees(Plan.Angle(end.Position.xz - middle));
            string[] names = { "east", "north-east", "north", "north-west", "west", "south-west", "south", "south-east" };
            int index = (int)math.floor(((angle % 360f + 360f + 22.5f) % 360f) / 45f) % 8;
            return names[index];
        }

        private static string Sentence(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            int colon = text.IndexOf(": ", StringComparison.Ordinal);
            if (colon >= 0) text = text.Substring(colon + 2);
            return char.ToUpperInvariant(text[0]) + text.Substring(1) + (text.EndsWith(".") ? "" : ".");
        }

        // ── the plan ──

        private static InterchangePlan Materialise(Site site, Core core, Search.Result design, Attempt attempt)
        {
            var layout = attempt.Layout;
            var request = site.Request;
            var built = new InterchangePlan();
            Ground ground = request.ShapeGround ? Ground.Build(layout) : null;
            Pieces.Emit(layout, attempt.Crossings, ground, built);
            if (site.DivideWideArterials && FitApproachLanes(layout, built))
            {
                // The lane changes use existing nodes. Regrade the wider corridor while keeping the road curves
                // and the supports that already cleared the crossing.
                if (ground != null)
                {
                    ground = Ground.Build(layout);
                    foreach (var joint in built.Joints)
                    {
                        var point = site.Canonical(joint.Position.xz);
                        float height = ground.Sample(point);
                        joint.Elevation = joint.Position.y - (float.IsNaN(height) ? site.Ground(point) : height);
                    }
                    foreach (var piece in built.Pieces)
                    {
                        piece.StartElevation = math.max(0f, built.Joints[piece.StartJoint].Elevation);
                        piece.EndElevation = math.max(0f, built.Joints[piece.EndJoint].Elevation);
                        piece.Elevated = math.max(piece.StartElevation, piece.EndElevation) > 0.75f;
                    }
                }
            }
            if (ground != null)
            {
                built.Ground = ground.ToRaster(site);
                built.Cut = ground.Cut;
                built.Fill = ground.Fill;
            }
            built.Movements.AddRange(Served(site, built, out var unserved));
            if (site.DivideWideArterials) built.Metrics["unserved movements"] = unserved.Count;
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
            // Under the roads: a track's tunnels and cuttings, a path's underpasses (each run of pieces along one road counts once).
            int tunnels = Runs(built, piece => piece.Role == Role.Track && piece.Structure == Structure.Tunnel);
            int cuttings = Runs(built, piece => piece.Role == Role.Track && piece.Structure == Structure.Cutting);
            int underpasses = Runs(built, piece => piece.Role == Role.Path && piece.Structure == Structure.Tunnel);
            var parts = new List<string>();
            if (streets > 0) parts.Add(Planner.Count(streets, "street link"));
            if (highways > 0) parts.Add(Planner.Count(highways, "highway link"));
            if (junctions > 0) parts.Add(Planner.Count(junctions, "junction"));
            if (paths > 0) parts.Add(Planner.Count(paths, "path link"));
            if (footbridges > 0) parts.Add(Planner.Count(footbridges, "footbridge"));
            if (underpasses > 0) parts.Add(Planner.Count(underpasses, "underpass"));
            if (tracks > 0) parts.Add(Planner.Count(tracks, "track link"));
            if (tunnels > 0) parts.Add(Planner.Count(tunnels, "rail tunnel"));
            if (cuttings > 0) parts.Add(Planner.Count(cuttings, "rail cutting"));
            string network = parts.Count > 0 ? string.Join(", ", parts) : "nothing else joined";
            built.Label = attempt.CoreLabel != null ? attempt.CoreLabel + " network" : "Street network";
            if (attempt.CoreLabel == "Highway") built.Label = attempt.Diamonds > 0 ? (attempt.Diamonds == 1 ? "Diamond interchange" : "Diamond interchanges") : "Highway with links";
            if (attempt.CoreLabel == null && streets == 0 && paths == 0 && tracks > 0) built.Label = "Track links";
            // Highways that only carry on into each other (two ends meeting end to end) have no street in them.
            if (attempt.CoreLabel == null && streets == 0 && paths == 0 && tracks == 0 && highways > 0) built.Label = highways == 1 ? "Highway link" : "Highway links";
            built.Description = (attempt.CoreDescription != null ? attempt.CoreDescription + "; " : "") + network;
            built.DesignKey = "Network " + attempt.CoreKey;
            if (attempt.Hub)
            {
                // One structure: a ring every road joins, highways straight through it on their own levels.
                built.Label = attempt.ThroughHighways > 0 ? "Multi-level rotary interchange" : "Rotary interchange";
                attempt.CoreLabel = built.Label;
                int roads = 0;
                foreach (var leg in site.Legs) if (Modes.FamilyOf(leg.Class) == Family.Motor && !attempt.Left.ContainsKey(leg)) roads++;
                built.Description = string.Format(CultureInfo.InvariantCulture, "{0} joining a {1:0} m ring{2}", Planner.Count(roads, "road"), attempt.RingRadius * 2f,
                    attempt.ThroughHighways > 0 ? ", " + Planner.Count(attempt.ThroughHighways, "highway") + " straight through" : "")
                    + (parts.Count > 0 ? "; " + network : "");
                built.DesignKey = string.Format(CultureInfo.InvariantCulture, "Hub through {0} ring {1:0}", attempt.ThroughHighways, attempt.RingRadius);
            }
            if (attempt.CoreMetrics != null)
                for (int term = 0; term < attempt.CoreMetrics.Length; term++) built.Metrics[Score.Names[term]] = attempt.CoreMetrics[term];
            string fanWords = null;
            if (attempt.Fans > 0 && attempt.CoreLabel != null)
            {
                // One flyover interchange for every highway: the core's kind, with a fan of ramps for each leg beyond it.
                int legs = 0;
                foreach (var leg in site.Legs) if (leg.Class == LegClass.Highway && !attempt.Left.ContainsKey(leg)) legs++;
                string kind = attempt.CoreLabel == Label.Custom ? "flyover interchange" : char.ToLowerInvariant(attempt.CoreLabel[0]) + attempt.CoreLabel.Substring(1);
                bool more = streets + paths + tracks > 0;
                built.Label = Capital(Number(legs)) + "-leg " + kind + (more ? " network" : "");
                fanWords = FanWords(attempt, layout);
                built.Description = attempt.CoreDescription + " for the highways that cross; " + fanWords + (more ? "; " + network : "");
                built.DesignKey += " fan " + attempt.Style;
                // The structure's own measure, not the core's alone.
                var whole = Score.Measure(layout, attempt.Crossings, design.Design);
                for (int term = 0; term < whole.Length; term++) built.Metrics[Score.Names[term]] = whole[term];
            }
            built.Metrics["street links"] = streets;
            built.Metrics["path links"] = paths;
            built.Metrics["track links"] = tracks;
            built.Metrics["junctions"] = junctions;
            built.Metrics["footbridges"] = footbridges;
            built.Metrics["underpasses"] = underpasses;
            built.Metrics["tunnels"] = tunnels;
            built.Metrics["cuttings"] = cuttings;
            built.Metrics["unconnected"] = attempt.Left.Count;
            built.Metrics["interchange"] = attempt.CoreLabel != null ? 1f : 0f;
            built.Score = (design?.Score ?? 0f) + attempt.Left.Count * 10f + attempt.Steeper;
            foreach (var pair in attempt.Left) Unconnected(site, built, pair.Key, pair.Value);
            foreach (var (leg, end, reason) in attempt.HalfLeft)
            {
                built.Unconnected.Add(new UnconnectedEnd { End = end, Reason = reason });
                var position = request.Ends[end].Position;
                built.Messages.Add(string.Format(CultureInfo.InvariantCulture, "The highway's {0} half ending at ({1:0}, {2:0}) is left unconnected: {3}.",
                    end == leg.In.End ? "inbound" : "outbound", position.x, position.z, reason));
                built.LeftOut.Add("Left out: traffic " + (end == leg.In.End ? "from" : "to") + " the highway " + (end == leg.In.End ? "from" : "to") + " the " + Compass(site, leg) + ". " + Sentence(reason));
            }
            LeftOut(site, attempt, built, footbridges, underpasses, tunnels + cuttings, unserved);
            string interchange = fanWords != null ? (attempt.CoreLabel == Label.Custom ? attempt.CoreDescription : attempt.CoreLabel) + " for the highways that cross, " + fanWords
                : attempt.Hub ? built.Description
                : attempt.CoreLabel != null ? (attempt.CoreLabel == Label.Custom ? attempt.CoreLabel + " (" + attempt.CoreDescription + ")" : attempt.CoreLabel) + " for the highways" : "no highway interchange";
            built.Reason = string.Format(CultureInfo.InvariantCulture, "{0}: {1}; {2}.{3}", built.Label, interchange, network,
                attempt.Left.Count > 0 ? " " + Planner.Count(attempt.Left.Count, "leg") + " left unconnected." : "");
            built.DesignsTried = 1;
            return built;
        }

        private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text.Substring(1);

        /// <summary>Runs of pieces along one road that match (pieces come road by road, each road's in order).</summary>
        private static int Runs(InterchangePlan plan, Predicate<PlannedPiece> part)
        {
            int runs = 0;
            for (int i = 0; i < plan.Pieces.Count; i++)
                if (part(plan.Pieces[i]) && (i == 0 || plan.Pieces[i - 1].Strand != plan.Pieces[i].Strand || !part(plan.Pieces[i - 1]))) runs++;
            return runs;
        }

        private static string Number(int count)
        {
            string[] words = { "no", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve" };
            return count < words.Length ? words[count] : count.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The fans in words: "a fan of 8 ramps for the fifth leg (2 direct, 4 flyovers, 2 loops)".</summary>
        private static string FanWords(Attempt attempt, Layout layout)
        {
            int direct = 0, flyovers = 0, sweeping = 0, loops = 0;
            float sweep = layout.Standards.ConnectorRadius * (1f + Grammar.SweepScale) * 0.5f;
            foreach (var link in attempt.Links)
            {
                if (link.Key != -8) continue;
                foreach (int id in link.Strands)
                {
                    var strand = layout.Strands[id];
                    if (strand.Role == Role.Loop) loops++;
                    else if (strand.Role == Role.SemiDirect) { if (strand.DesignRadius >= sweep) sweeping++; else flyovers++; }
                    else direct++;
                }
            }
            var parts = new List<string>();
            if (direct > 0) parts.Add(direct + " direct");
            if (flyovers > 0) parts.Add(Planner.Count(flyovers, "flyover"));
            if (sweeping > 0) parts.Add(sweeping + " sweeping");
            if (loops > 0) parts.Add(Planner.Count(loops, "loop"));
            string legs = attempt.Fans == 1 ? "the fifth leg" : "the " + Planner.Count(attempt.Fans, "leg") + " beyond the crossing";
            return "a fan of " + (direct + flyovers + sweeping + loops) + " ramps for " + legs + " (" + string.Join(", ", parts) + ")";
        }

        private static void Unconnected(Site site, InterchangePlan plan, Leg leg, string reason)
        {
            foreach (int index in leg.In.End == leg.Out.End ? new[] { leg.In.End } : new[] { leg.In.End, leg.Out.End })
            {
                plan.Unconnected.Add(new UnconnectedEnd { End = index, Reason = reason });
            }
            // The leg's mouth in the world's own coordinates (left-hand sites are planned mirrored).
            float2 mouth = site.ToWorld(leg.Mouth);
            plan.Messages.Add(string.Format(CultureInfo.InvariantCulture, "The {0} ending at ({1:0}, {2:0}) is left unconnected: {3}.", Words(leg.Class), mouth.x, mouth.y, reason));
        }

        /// <summary>
        /// The ways through, read from the plan's own pieces: from every end, every other end of the same family (roads, paths,
        /// tracks) it can reach, following one-way pieces their way for roads and both ways for paths and tracks; U-turns back
        /// down the same road left out. <paramref name="unserved"/> gets the pairs of joined ends that should reach each other
        /// and can't.
        /// </summary>
        private static List<Movement> Served(Site site, InterchangePlan plan, out List<(int From, int To)> unserved)
        {
            var ends = site.Request.Ends;
            var legOf = new int[ends.Length];
            for (int i = 0; i < legOf.Length; i++) legOf[i] = -1;
            foreach (var leg in site.Legs) { legOf[leg.In.End] = leg.Index; legOf[leg.Out.End] = leg.Index; }
            var jointOf = new Dictionary<int, int>();
            for (int j = 0; j < plan.Joints.Count; j++) if (plan.Joints[j].End >= 0) jointOf[plan.Joints[j].End] = j;
            // Roads follow one-way pieces their way; people walk paths and streets (not highways); trains keep to tracks.
            var directed = new List<int>[plan.Joints.Count];
            var walk = new List<int>[plan.Joints.Count];
            var rail = new List<int>[plan.Joints.Count];
            for (int j = 0; j < plan.Joints.Count; j++) { directed[j] = new List<int>(); walk[j] = new List<int>(); rail[j] = new List<int>(); }
            foreach (var piece in plan.Pieces)
            {
                directed[piece.StartJoint].Add(piece.EndJoint);
                if (piece.TwoWay) directed[piece.EndJoint].Add(piece.StartJoint);
                var family = Modes.FamilyOf(piece.Class);
                var both = family == Family.Rail ? rail : family == Family.Walk || Modes.IsStreet(piece.Class) ? walk : null;
                if (both == null) continue;
                both[piece.StartJoint].Add(piece.EndJoint);
                both[piece.EndJoint].Add(piece.StartJoint);
            }
            bool[] Reach(List<int>[] next, int from)
            {
                var seen = new bool[next.Length];
                var queue = new Queue<int>();
                queue.Enqueue(from);
                seen[from] = true;
                while (queue.Count > 0)
                    foreach (int other in next[queue.Dequeue()])
                        if (!seen[other]) { seen[other] = true; queue.Enqueue(other); }
                return seen;
            }
            var served = new List<Movement>();
            unserved = new List<(int, int)>();
            for (int from = 0; from < ends.Length; from++)
            {
                if (ends[from] == null || legOf[from] < 0 || !jointOf.TryGetValue(from, out int start)) continue;
                var family = Modes.FamilyOf(Modes.Of(ends[from]));
                bool roads = family == Family.Motor;
                if (roads && ends[from].LanesIn == 0) continue;
                var seen = Reach(roads ? directed : family == Family.Rail ? rail : walk, start);
                for (int to = 0; to < ends.Length; to++)
                {
                    if (to == from || ends[to] == null || legOf[to] < 0 || legOf[to] == legOf[from] || !jointOf.TryGetValue(to, out int finish)) continue;
                    if (Modes.FamilyOf(Modes.Of(ends[to])) != family || (roads && ends[to].LanesOut == 0)) continue;
                    if (seen[finish]) served.Add(new Movement(from, to, Movements.Turn(ends[from].Direction, -ends[to].Direction)));
                    else unserved.Add((from, to));
                }
            }
            return served;
        }

        /// <summary>A left-out line no room would serve: the movements no class allows, said by <see cref="LeftOut"/>.</summary>
        internal static bool ByRule(string line) =>
            line.StartsWith("Left out: paths to highways.", StringComparison.Ordinal) || line.StartsWith("Left out: paths onto the ring", StringComparison.Ordinal)
            || line.StartsWith("Left out: tracks to roads.", StringComparison.Ordinal) || line.StartsWith("Left out: U-turns", StringComparison.Ordinal);

        /// <summary>
        /// What the plan chose not to serve, in plain words: the movements no class allows (paths onto highways, tracks onto
        /// roads, U-turns), slip roads that didn't fit, legs left unconnected and pairs of joined ends that can't reach each other.
        /// </summary>
        private static void LeftOut(Site site, Attempt attempt, InterchangePlan built, int footbridges, int underpasses, int dips, List<(int From, int To)> unserved)
        {
            bool highway = false, streets = false, paths = false, tracks = false;
            foreach (var leg in site.Legs)
            {
                highway |= leg.Class == LegClass.Highway;
                streets |= Modes.IsStreet(leg.Class);
                paths |= Modes.FamilyOf(leg.Class) == Family.Walk;
                tracks |= Modes.FamilyOf(leg.Class) == Family.Rail;
            }
            var lines = built.LeftOut;
            if (paths && highway)
                lines.Add("Left out: paths to highways. People can't walk on highways; " + (footbridges > 0 && underpasses > 0 ? "the paths cross them on footbridges and through underpasses instead."
                    : footbridges > 0 ? "the paths cross them on footbridges instead." : underpasses > 0 ? "the paths cross them through underpasses instead." : "the paths keep to their own routes."));
            if (paths && attempt.Hub)
                lines.Add("Left out: paths onto the ring and its slip roads. Paths join paths, and meet streets only at grade.");
            if (tracks && (highway || streets))
                lines.Add("Left out: tracks to roads. Trains, trams and subways join only their own kind of track; " + (dips > 0 ? "the line passes under the roads in tunnels and cuttings, or over them on bridges." : "roads cross the line on bridges."));
            if (highway || streets)
                lines.Add("Left out: U-turns back down the same road. Nobody needs one through an interchange.");
            lines.AddRange(attempt.LeftOut);
            foreach (var pair in attempt.Left)
                lines.Add("Left out: the " + Words(pair.Key.Class) + " from the " + Compass(site, pair.Key) + ". " + Sentence(pair.Value));
            // Pairs of joined ends that can't reach each other, one line per pair of legs.
            var said = new HashSet<(int, int)>();
            var legOf = new Dictionary<int, Leg>();
            foreach (var leg in site.Legs) { legOf[leg.In.End] = leg; legOf[leg.Out.End] = leg; }
            foreach (var (from, to) in unserved)
            {
                Leg a = legOf[from], b = legOf[to];
                if (attempt.Left.ContainsKey(a) || attempt.Left.ContainsKey(b) || attempt.Explained.Contains((a.In.End, b.In.End)) || !said.Add((a.Index, b.Index))) continue;
                if (attempt.HalfLeft.Exists(h => h.End == from || h.End == to)) continue;
                lines.Add("Left out: from the " + Words(a.Class) + " from the " + Compass(site, a) + " to the " + Words(b.Class) + " to the " + Compass(site, b)
                    + ". " + (attempt.SharedReasons.TryGetValue((a.In.End, b.In.End), out string reason) ? reason : "No way through joins them: the ramps that would don't fit beside the others."));
            }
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
