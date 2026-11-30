// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Globalization;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>
    /// The design picker's side of the search. Every named family the grammar has, with the kind of site it is for; which of
    /// them (and of the player's saved designs) the site's solved designs come out as, and in plain words why the others don't;
    /// the search narrowed to the picked family (by its label, the name the panel shows) or the picked recipe (by its parts);
    /// and whether the design on show would look cramped next to the Size the player asked for.
    /// </summary>
    internal static class Picker
    {
        private sealed class Family
        {
            public string Name, Group, Also = "";
            public SiteKind[] Kinds;
        }

        private const string ThreeGroup = "Three roads meeting", CrossGroup = "Two highways crossing", ServiceGroup = "A highway crossing a road",
            StreetGroup = "Streets only";
        public const string SavedGroup = "Custom";

        private static readonly SiteKind[] ThreeWay = { SiteKind.System3, SiteKind.Service3 }, Highways3 = { SiteKind.System3 },
            Crossing = { SiteKind.System4 }, Service = { SiteKind.Service4 }, Streets = { SiteKind.Street3, SiteKind.Street4 };

        private static Family Make(string name, string group, SiteKind[] kinds, string also = "") => new Family { Name = name, Group = group, Kinds = kinds, Also = also };

        /// <summary>Every family the grammar enumerates and the labeller names.</summary>
        private static readonly Family[] Catalogue =
        {
            Make("Trumpet A", ThreeGroup, ThreeWay, "trumpet"), Make("Trumpet B", ThreeGroup, ThreeWay, "trumpet"),
            Make("Semi-directional trumpet", ThreeGroup, ThreeWay, "trumpet"), Make("Directional T", ThreeGroup, ThreeWay),
            Make("Semi-directional T", ThreeGroup, ThreeWay), Make("Turbine T", ThreeGroup, ThreeWay),
            Make("Half cloverleaf", ThreeGroup, ThreeWay), Make("Directional Y", ThreeGroup, Highways3, "semi-directional Y"),
            Make("Cloverleaf", CrossGroup, Crossing), Make("Cloverleaf with collector roads", CrossGroup, Crossing, "C-D roads"),
            Make("Cloverleaf with one flyover", CrossGroup, Crossing),
            Make("Cloverleaf with one flyover with collector roads", CrossGroup, Crossing, "C-D roads"),
            Make("Cloverstack", CrossGroup, Crossing), Make("Cloverstack with collector roads", CrossGroup, Crossing, "C-D roads"),
            Make("Clovermill", CrossGroup, Crossing),
            Make("Pretzel", CrossGroup, Crossing), Make("Pretzel with collector roads", CrossGroup, Crossing, "C-D roads"),
            Make("Quarter-clover turbine", CrossGroup, Crossing), Make("Turbine", CrossGroup, Crossing, "whirlpool"),
            Make("Windmill", CrossGroup, Crossing), Make("Diverging windmill", CrossGroup, Crossing, "braided"),
            Make("Stack", CrossGroup, Crossing), Make("Four-level stack", CrossGroup, Crossing),
            Make("Turbine-stack hybrid", CrossGroup, Crossing),
            Make("Diamond (tight)", ServiceGroup, Service), Make("Diamond (spread)", ServiceGroup, Service),
            Make("Single-point", ServiceGroup, Service, "SPUI"), Make("Diverging diamond", ServiceGroup, Service, "DDI"),
            Make("Contraflow-left", ServiceGroup, Service, "CFL"),
            Make("Parclo A2", ServiceGroup, Service, "partial cloverleaf"), Make("Parclo B2", ServiceGroup, Service, "partial cloverleaf"),
            Make("Parclo A4", ServiceGroup, Service, "partial cloverleaf"), Make("Parclo B4", ServiceGroup, Service, "partial cloverleaf"),
            Make("Parclo AB2", ServiceGroup, Service, "partial cloverleaf"),
            Make("Parclo AB2 with collector roads", ServiceGroup, Service, "partial cloverleaf C-D roads"),
            Make("Cloverleaf (service)", ServiceGroup, Service),
            Make("Cloverleaf (service) with collector roads", ServiceGroup, Service, "C-D roads"),
            Make("Dumbbell", ServiceGroup, Service, "roundabout"), Make("Dogbone", ServiceGroup, Service, "roundabout raindrop"),
            Make("Two-bridge roundabout", ServiceGroup, Service, "roundabout"), Make("Three-level roundabout", ServiceGroup, Service, "roundabout"),
            Make(StreetDesigns.FlyoverName, StreetGroup, Streets, "overpass urban diamond"), Make(StreetDesigns.UnderpassName, StreetGroup, Streets, "cutting"),
            Make(StreetDesigns.RoundaboutName, StreetGroup, Streets, "roundabout grade-separated"),
        };

        /// <summary>The families the picker lists, in order.</summary>
        public static IEnumerable<string> Names { get { foreach (var family in Catalogue) yield return family.Name; } }

        /// <summary>A loop or flyover this much under the asked Size's design radius makes a design look cramped.</summary>
        public const float CrampedRadius = 0.85f;

        public static bool Picking(PlanRequest request) => request != null && (request.Recipe != null || !string.IsNullOrEmpty(request.Family));

        /// <summary>The family a label belongs to: a service site's trumpets are the highways' trumpets with " (road)".</summary>
        public static string FamilyOf(string label) => label != null && label.EndsWith(" (road)", StringComparison.Ordinal) ? label.Substring(0, label.Length - 7) : label ?? "";

        private static string LabelOf(Search.Result result) => Label.Name(result.Layout, result.Design, (int)result.Metrics[(int)Term.Levels]);

        // ── what a design aims to be, from its parts (the labeller names what it measures; a squeezed design can come out as another) ──

        private static TurnForm Form(RampForm form) =>
            form == RampForm.Loop ? TurnForm.Loop : form == RampForm.Sweep ? TurnForm.Sweep : form == RampForm.Windmill ? TurnForm.Windmill : TurnForm.Flyover;

        private static TurnForm Form(ServiceForm form) => form == ServiceForm.Loop ? TurnForm.Loop : form == ServiceForm.Both ? TurnForm.Both : TurnForm.Diagonal;

        private static ServiceForm ServiceOf(TurnForm form) => form == TurnForm.Loop ? ServiceForm.Loop : form == TurnForm.Both ? ServiceForm.Both : ServiceForm.Diagonal;

        private static RecipeKind? KindOf(SiteKind kind) =>
            kind == SiteKind.System3 || kind == SiteKind.Service3 ? RecipeKind.Three : kind == SiteKind.System4 ? RecipeKind.Four : kind == SiteKind.Service4 ? RecipeKind.Service : (RecipeKind?)null;

        /// <summary>A design's parts as a recipe: its left turns (three roads: off the through road, then onto it; four legs: by leg), and the rest.</summary>
        public static Recipe RecipeOf(Design design)
        {
            var kind = KindOf(design.Kind);
            if (kind == null) return null;
            var recipe = new Recipe { Kind = kind.Value, Collectors = design.Collectors };
            switch (recipe.Kind)
            {
                case RecipeKind.Three:
                    recipe.Y = design.MainA < 0;
                    if (recipe.Y) break;
                    var turns = new[] { TurnForm.Flyover, TurnForm.Flyover };
                    foreach (var movement in design.Movements)
                    {
                        if (movement.Through || movement.Form == RampForm.Direct) continue;
                        if (movement.To == design.Stem) turns[0] = Form(movement.Form);
                        else if (movement.From == design.Stem) turns[1] = Form(movement.Form);
                    }
                    recipe.Turns = turns;
                    break;
                case RecipeKind.Four:
                    recipe.Braided = design.Braided;
                    if (recipe.Braided) break;
                    var lefts = new TurnForm[4];
                    foreach (var movement in design.Movements)
                        if (!movement.Through && movement.Form != RampForm.Direct && movement.From >= 0 && movement.From < 4) lefts[movement.From] = Form(movement.Form);
                    recipe.Turns = lefts;
                    recipe.Shared = design.Shared;
                    break;
                default:
                    recipe.SinglePoint = design.SinglePoint;
                    recipe.Roundabout = Roundabout(design.Terminal);
                    recipe.Spread = design.Spread;
                    recipe.Turns = recipe.TurnCount == 0 ? new TurnForm[0] : new[] { Form(design.Off[0]), Form(design.On[0]), Form(design.Off[1]), Form(design.On[1]) };
                    break;
            }
            return recipe;
        }

        private static string Roundabout(ServiceTerminal terminal)
        {
            switch (terminal)
            {
                case ServiceTerminal.Dumbbell: return "dumbbell";
                case ServiceTerminal.Dogbone: return "dogbone";
                case ServiceTerminal.TwoBridge: return "two-bridge";
                case ServiceTerminal.ThreeLevel: return "three-level";
                case ServiceTerminal.Diverging: return "diverging";
                case ServiceTerminal.ContraflowLeft: return "contraflow";
                default: return "";
            }
        }

        /// <summary>
        /// The design is the recipe: the same turns (four legs: round the junction from any leg, unless fixed; a service site: either
        /// highway direction first, unless fixed) and the same collector roads and terminals. The levels are checked once solved.
        /// </summary>
        public static bool Matches(Recipe recipe, Design design)
        {
            var own = RecipeOf(design);
            if (own == null || own.Kind != recipe.Kind || own.Collectors != recipe.Collectors) return false;
            switch (recipe.Kind)
            {
                case RecipeKind.Three:
                    return own.Y == recipe.Y && (own.Y || (own.Turns[0] == recipe.Turns[0] && own.Turns[1] == recipe.Turns[1]));
                case RecipeKind.Four:
                    if (own.Braided != recipe.Braided || own.Shared != recipe.Shared) return false;
                    if (own.Braided) return true;
                    for (int turn = 0; turn < (recipe.Fixed ? 1 : 4); turn++)
                    {
                        bool same = true;
                        for (int index = 0; index < 4 && same; index++) same = own.Turns[(index + turn) % 4] == recipe.Turns[index];
                        if (same) return true;
                    }
                    return false;
                default:
                    if (own.SinglePoint != recipe.SinglePoint || own.Roundabout != recipe.Roundabout || own.Spread != recipe.Spread) return false;
                    if (own.TurnCount == 0) return true;
                    bool Same(int shift)
                    {
                        for (int index = 0; index < 4; index++) if (own.Turns[(index + shift) % 4] != recipe.Turns[index]) return false;
                        return true;
                    }
                    return Same(0) || (!recipe.Fixed && Same(2));
            }
        }

        private static bool LevelsFit(Recipe recipe, Search.Result result) => recipe.Levels <= 0 || result.Metrics[(int)Term.Levels] <= recipe.Levels;

        /// <summary>The families a design's parts aim at (two flyovers on a T are a directional T or a semi-directional trumpet, by levels).</summary>
        private static string[] Intended(Design design)
        {
            if (design.Kind == SiteKind.Street3 || design.Kind == SiteKind.Street4)
                return new[] { design.Street == StreetForm.Flyover ? StreetDesigns.FlyoverName : design.Street == StreetForm.Underpass ? StreetDesigns.UnderpassName : StreetDesigns.RoundaboutName };
            var recipe = RecipeOf(design);
            if (recipe == null) return new string[0];
            int loops = 0, flyovers = 0, sweeps = 0, windmills = 0;
            foreach (var form in recipe.Turns)
            {
                if (form == TurnForm.Loop) loops++;
                if (form == TurnForm.Flyover) flyovers++;
                if (form == TurnForm.Sweep) sweeps++;
                if (form == TurnForm.Windmill) windmills++;
            }
            string collectors = recipe.Collectors ? " with collector roads" : "";
            switch (recipe.Kind)
            {
                case RecipeKind.Three:
                    if (recipe.Y) return new[] { "Directional Y" };
                    if (loops == 2) return new[] { "Half cloverleaf" };
                    if (loops == 1) return new[] { recipe.Turns[1] == TurnForm.Loop ? "Trumpet A" : "Trumpet B" };
                    if (sweeps == 2) return new[] { "Turbine T" };
                    if (sweeps == 1) return new[] { "Semi-directional T" };
                    return new[] { "Directional T", "Semi-directional trumpet" };
                case RecipeKind.Four:
                    if (recipe.Braided) return new[] { "Diverging windmill" };
                    if (windmills == 4) return new[] { "Windmill" };
                    if (loops == 2 && windmills == 2 && recipe.Turns[0] == recipe.Turns[2]) return new[] { "Clovermill" };
                    if (windmills > 0) return new string[0];
                    if (loops == 4) return new[] { "Cloverleaf" + collectors };
                    if (loops == 3) return new[] { "Cloverleaf with one flyover" + collectors };
                    if (loops == 2 && flyovers == 2) return new[] { "Cloverstack" + collectors };
                    if (loops == 2 && sweeps == 2) return new[] { "Pretzel" + collectors };
                    if (loops == 1 && sweeps == 3) return new[] { "Quarter-clover turbine" };
                    if (loops == 0 && flyovers == 4) return new[] { "Stack", "Four-level stack" };
                    if (loops == 0 && sweeps == 4) return new[] { "Turbine" };
                    if (loops == 0) return new[] { "Turbine-stack hybrid" };
                    return new string[0];
                default:
                    switch (recipe.Roundabout)
                    {
                        case "dumbbell": return new[] { "Dumbbell" };
                        case "dogbone": return new[] { "Dogbone" };
                        case "two-bridge": return new[] { "Two-bridge roundabout" };
                        case "three-level": return new[] { "Three-level roundabout" };
                        case "diverging": return new[] { "Diverging diamond" };
                        case "contraflow": return new[] { "Contraflow-left" };
                    }
                    if (recipe.SinglePoint) return new[] { "Single-point" };
                    string first = Side(recipe.Turns[0], recipe.Turns[1]), second = Side(recipe.Turns[2], recipe.Turns[3]);
                    if (first != second || first == "AB") return new string[0];
                    if (recipe.Collectors) return first == "cloverleaf" ? new[] { "Cloverleaf (service) with collector roads" } : first == "AB2" ? new[] { "Parclo AB2 with collector roads" } : new string[0];
                    if (first == "diamond") return new[] { recipe.Spread ? "Diamond (spread)" : "Diamond (tight)" };
                    if (first == "cloverleaf") return new[] { "Cloverleaf (service)" };
                    return new[] { "Parclo " + first };
            }
        }

        // As the labeller reads a highway direction's exits and entries (Label.Service).
        private static string Side(TurnForm off, TurnForm on)
        {
            switch (ServiceOf(off) + "/" + ServiceOf(on))
            {
                case "Diagonal/Diagonal": return "diamond";
                case "Diagonal/Loop": return "A2";
                case "Loop/Diagonal": return "B2";
                case "Diagonal/Both": return "A4";
                case "Both/Diagonal": return "B4";
                case "Loop/Loop": return "AB2";
                case "Both/Both": return "cloverleaf";
                default: return "AB";
            }
        }

        // ── the survey: what fits here ──

        /// <summary>A survey of one planning run, shared by the request's copies (the tight and rebuilt tries): each try adds what it found.</summary>
        internal sealed class Survey
        {
            public List<DesignFit> Fits;

            /// <summary>The editor's recipe, when one is picked that isn't saved.</summary>
            public DesignFit Editing;
        }

        public static void Start(PlanRequest request) { if (request != null) request.Survey = null; }

        /// <summary>
        /// Lists every family and saved design for this try: fits (a solved design comes out as it), or why not. Fits found on an
        /// earlier try stay; one found first on a tight try fits squeezed.
        /// </summary>
        public static void Record(Site site, PlanRequest request, InterchangePlan plan, List<Search.Result> results, List<Search.Result> solved,
            System.Threading.CancellationToken cancel = default)
        {
            results = results ?? new List<Search.Result>();
            solved = solved ?? new List<Search.Result>();
            var labels = new Dictionary<Search.Result, string>();
            foreach (var result in solved) labels[result] = FamilyOf(LabelOf(result));
            var fits = new List<DesignFit>();
            var candidates = new List<(DesignFit Fit, List<Search.Result> Results)>();
            foreach (var family in Catalogue)
            {
                var fit = new DesignFit { Name = family.Name, Group = family.Group, Also = family.Also, Applies = Array.IndexOf(family.Kinds, site.Kind) >= 0 };
                fits.Add(fit);
                if (!fit.Applies) { fit.Reason = Needs(family.Kinds); continue; }
                var own = solved.FindAll(result => labels[result] == family.Name);
                if (own.Count > 0) { candidates.Add((fit, own)); continue; }
                var intended = results.FindAll(result => Array.IndexOf(Intended(result.Design), family.Name) >= 0);
                fit.Reason = intended.Count == 0 ? NotInGrammar(family) : Why(site, intended, labels);
            }
            foreach (var saved in request.Saved ?? new SavedDesign[0])
                if (saved?.Recipe != null) fits.Add(Judge(site, saved.Name ?? "", saved.Recipe, results, solved, labels, candidates));
            // A picked recipe the list doesn't have (the editor's, not saved yet): judged the same way, kept apart from the list.
            bool listed = request.Recipe != null && fits.Exists(fit => fit.Saved && fit.Name == request.RecipeName);
            var editing = request.Recipe != null && !listed ? Judge(site, request.RecipeName ?? "", request.Recipe, results, solved, labels, candidates) : null;
            Confirm(site, request, plan, candidates, cancel);
            if (request.Survey == null) { request.Survey = new Survey { Fits = fits, Editing = editing }; return; }
            var kept = request.Survey.Fits;
            for (int index = 0; index < kept.Count && index < fits.Count; index++)
                if (!kept[index].Fits && fits[index].Fits) { fits[index].Squeezed = site.Tight; kept[index] = fits[index]; }
            if (editing != null && editing.Fits && request.Survey.Editing?.Fits != true) { editing.Squeezed = site.Tight; request.Survey.Editing = editing; }
        }

        /// <summary>A recipe on this site: a candidate when solved designs have its parts within its levels (confirmed after), else why not.</summary>
        private static DesignFit Judge(Site site, string name, Recipe recipe, List<Search.Result> results, List<Search.Result> solved, Dictionary<Search.Result, string> labels,
            List<(DesignFit Fit, List<Search.Result> Results)> candidates)
        {
            var fit = new DesignFit { Name = name, Group = SavedGroup, Saved = true, Applies = KindOf(site.Kind) == recipe.Kind };
            if (!fit.Applies) { fit.Reason = "Made for " + Kind(recipe.Kind).ToLowerInvariant(); return fit; }
            var matching = results.FindAll(result => Matches(recipe, result.Design));
            var own = solved.FindAll(result => matching.Contains(result) && LevelsFit(recipe, result));
            if (own.Count > 0) candidates.Add((fit, own));
            else if (matching.Count == 0) fit.Reason = "The planner has no design with these parts here";
            else
            {
                var stacked = matching.Find(result => result.Failure == null);
                fit.Reason = stacked != null
                    ? string.Format(CultureInfo.InvariantCulture, "It would stack {0} levels here; it allows {1}", (int)stacked.Metrics[(int)Term.Levels], recipe.Levels)
                    : Why(site, matching, labels);
            }
            return fit;
        }

        /// <summary>The designs looked at per entry, best first, before it is said not to fit.</summary>
        private const int ConfirmTries = 3;

        /// <summary>
        /// An entry fits only when one of its best few solved designs, built in full, passes every rule (the check a plan itself
        /// must pass), so the list never offers a design the plan would then refuse. Building costs a few hundred milliseconds a
        /// design, so it goes in rounds: every entry's best at once, then the next only for entries whose best broke a rule.
        /// Each design is built once and kept on its result, which the choice that follows reuses.
        /// </summary>
        private static void Confirm(Site site, PlanRequest request, InterchangePlan plan, List<(DesignFit Fit, List<Search.Result> Results)> candidates,
            System.Threading.CancellationToken cancel)
        {
            var movements = plan.Movements;
            var open = new List<(DesignFit Fit, List<Search.Result> Results)>(candidates);
            for (int round = 0; round < ConfirmTries && open.Count > 0; round++)
            {
                var batch = new List<Search.Result>();
                foreach (var (_, results) in open)
                    if (round < results.Count && !batch.Contains(results[round])) batch.Add(results[round]);
                System.Threading.Tasks.Parallel.For(0, batch.Count, new System.Threading.Tasks.ParallelOptions { CancellationToken = cancel },
                    index => Search.Checked(site, request, batch[index], movements, out _));
                cancel.ThrowIfCancellationRequested();
                var next = new List<(DesignFit Fit, List<Search.Result> Results)>();
                foreach (var entry in open)
                {
                    var passing = entry.Results.Find(result => result.Broken != null && result.Broken.Count == 0);
                    if (passing != null) Found(entry.Fit, passing, site);
                    else if (round + 1 < Math.Min(ConfirmTries, entry.Results.Count)) next.Add(entry);
                    else entry.Fit.Reason = "The game would refuse its roads here (" + entry.Results[0].Broken[0] + ")";
                }
                open = next;
            }
        }

        private static void Found(DesignFit fit, Search.Result best, Site site)
        {
            fit.Fits = true;
            fit.Squeezed = site.Tight;
            fit.Score = best.Score;
            fit.Levels = (int)best.Metrics[(int)Term.Levels];
            fit.Label = LabelOf(best);
            Tightest(best.Layout, out fit.TightestLoop, out fit.TightestFlyover);
        }

        /// <summary>The tightest loop's and flyover's radius (0 when it has none).</summary>
        public static void Tightest(Layout layout, out float loop, out float flyover)
        {
            loop = flyover = 0f;
            foreach (var strand in layout.Strands)
            {
                float radius = strand.Path.MinimumRadius;
                if (float.IsInfinity(radius) || float.IsNaN(radius)) continue;
                if (strand.Role == Role.Loop && (loop == 0f || radius < loop)) loop = radius;
                if (strand.Role == Role.SemiDirect && (flyover == 0f || radius < flyover)) flyover = radius;
            }
        }

        private static string Kind(RecipeKind kind) => kind == RecipeKind.Three ? ThreeGroup : kind == RecipeKind.Four ? CrossGroup : ServiceGroup;

        private static string Needs(SiteKind[] kinds) =>
            kinds == Highways3 ? "Needs three highways meeting in a Y"
            : kinds == ThreeWay ? "Needs three roads meeting, two of them highways"
            : kinds == Crossing ? "Needs two highways crossing" : kinds == Streets ? "Needs streets only (no highway): two crossing, or three meeting"
            : "Needs a highway crossing a two-way road";

        private static string NotInGrammar(Family family)
        {
            if (family.Name == "Directional Y") return "Needs a Y: here one road carries straight on";
            if (family.Name.Contains("rumpet") || family.Name.Contains("cloverleaf")) return "The roads meet at an angle a loop can't take";
            return "The planner has no such design for roads meeting like this";
        }

        /// <summary>The most telling reason among a family's designs: one came out as another family, else their commonest failure.</summary>
        private static string Why(Site site, List<Search.Result> intended, Dictionary<Search.Result, string> labels)
        {
            foreach (var result in intended)
                if (result.Failure == null && labels.TryGetValue(result, out string label))
                    return "Here its ramps come out as " + Article(label) + " instead";
            var counts = new Dictionary<string, int>();
            string most = null;
            foreach (var result in intended)
            {
                string cause = Plain(site, result.Failure);
                counts.TryGetValue(cause, out int count);
                counts[cause] = count + 1;
                if (most == null || counts[cause] > counts[most]) most = cause;
            }
            return most ?? "It doesn't fit here";
        }

        /// <summary>A failure in the player's words: room, levels, grades or the roads' angle.</summary>
        private static string Plain(Site site, string failure)
        {
            string text = failure ?? "";
            int stack = text.IndexOf("it would stack ", StringComparison.Ordinal);
            if (stack >= 0) return "I" + text.Substring(stack + 1).Replace(" (the most is ", "; the most is ").TrimEnd(')');
            if (text.Contains("climb") || text.Contains("grade")) return "Its ramps can't climb over each other on this ground";
            if (text.Contains("line up") || text.Contains("pair up") || text.Contains("shallowly") || text.Contains("inside the area")) return "The roads don't meet at an angle it takes";
            if (text.Contains("room") || text.Contains("close") || text.Contains("fit") || text.Contains("reach") || text.Contains("leave"))
                return site.Kind == SiteKind.Street3 || site.Kind == SiteKind.Street4
                    ? string.Format(CultureInfo.InvariantCulture, "Not enough room for its slip roads: the streets reach {0:0} m from the middle", Room(site))
                    : string.Format(CultureInfo.InvariantCulture, "Not enough room for its ramps: the highways reach {0:0} m from the middle", Room(site));
            return "It doesn't fit here";
        }

        /// <summary>How far the shortest highway reaches from the junction's middle, to the nearest 10 m.</summary>
        public static float Room(Site site)
        {
            float room = float.MaxValue;
            bool streets = site.Kind == SiteKind.Street3 || site.Kind == SiteKind.Street4;
            foreach (var leg in site.Legs)
                if (leg.Highway || streets) room = math.min(room, math.distance(leg.Realigned ? leg.OpenMouth : leg.Mouth, site.Centre));
            return room == float.MaxValue ? 0f : math.round(room / 10f) * 10f;
        }

        /// <summary>"a turbine", "an X": a name as the start of a sentence's subject, lower case but for its letters and numbers.</summary>
        public static string Article(string name)
        {
            if (string.IsNullOrEmpty(name)) return "a design";
            string lower = char.ToLowerInvariant(name[0]) + name.Substring(1);
            return ("aeiou".IndexOf(lower[0]) >= 0 ? "an " : "a ") + lower;
        }

        private static string Sentence(string text) => string.IsNullOrEmpty(text) ? "" : char.ToUpperInvariant(text[0]) + text.Substring(1);

        /// <summary>What the pick is called in a sentence.</summary>
        public static string Title(PlanRequest request) => request.Recipe != null ? (string.IsNullOrEmpty(request.RecipeName) ? "this design" : "\"" + request.RecipeName + "\"") : Article(request.Family);

        // ── the search narrowed to the pick ──

        /// <summary>The picked family's or recipe's solved designs, best first.</summary>
        public static List<Search.Result> Picked(PlanRequest request, List<Search.Result> solved)
        {
            if (request.Recipe != null) return solved.FindAll(result => Matches(request.Recipe, result.Design) && LevelsFit(request.Recipe, result));
            return solved.FindAll(result => FamilyOf(LabelOf(result)) == request.Family);
        }

        /// <summary>Why the pick can't be built here, in a sentence or two; the reason also goes to the plan's messages.</summary>
        public static string WhyNot(Site site, PlanRequest request, InterchangePlan plan, string shortOfRoom, List<string> refused)
        {
            string title = Sentence(Title(request));
            DesignFit fit = request.Recipe != null ? request.Survey?.Editing : null;
            foreach (var entry in request.Survey?.Fits ?? new List<DesignFit>())
                if (request.Recipe != null ? entry.Saved && entry.Name == request.RecipeName : !entry.Saved && entry.Name == request.Family) fit = entry;
            if (request.Recipe != null && KindOf(site.Kind) != request.Recipe.Kind)
                return string.Format(CultureInfo.InvariantCulture, "{0} is for {1}; this area has {2}.", title, Kind(request.Recipe.Kind).ToLowerInvariant(), What(plan));
            if (fit != null && !fit.Applies) return string.Format(CultureInfo.InvariantCulture, "{0} {1}; this area has {2}.", title, Lower(fit.Reason), What(plan));
            if (shortOfRoom != null) return title + " doesn't fit. " + shortOfRoom;
            if (refused.Count > 0 && (fit == null || fit.Fits)) return title + " would break a game rule here (" + refused[0].Substring(refused[0].IndexOf(": ", StringComparison.Ordinal) + 2) + "). Draw a bigger area or try another.";
            string reason = fit != null && fit.Reason.Length > 0 ? fit.Reason : request.Recipe != null ? "The planner has no design with these parts here" : "It doesn't fit here";
            return title + " doesn't fit here. " + reason + ".";
        }

        /// <summary>The plan of a pick that can't be built: why, as its summary and messages say.</summary>
        public static void Fail(Site site, PlanRequest request, InterchangePlan plan, string ends, string shortOfRoom, List<string> refused)
        {
            plan.PickFailed = WhyNot(site, request, plan, shortOfRoom, refused);
            plan.SummaryLine = ends + ": " + Title(request) + " doesn't fit here.";
            plan.Messages.Add(plan.PickFailed);
        }

        /// <summary>An earlier try found the pick is for another kind of site.</summary>
        public static bool Settled(PlanRequest request)
        {
            var fits = request.Survey?.Fits;
            if (fits == null) return false;
            if (request.Recipe != null)
            {
                var editing = request.Survey.Editing;
                if (editing != null) return !editing.Applies;
                return fits.Exists(fit => fit.Saved && fit.Name == request.RecipeName && !fit.Applies);
            }
            return fits.Exists(fit => !fit.Saved && fit.Name == request.Family && !fit.Applies);
        }

        private static string Lower(string text) => string.IsNullOrEmpty(text) ? "" : char.ToLowerInvariant(text[0]) + text.Substring(1);

        private static string What(InterchangePlan plan)
        {
            string line = plan.SiteLine ?? "";
            int colon = line.IndexOf(": ", StringComparison.Ordinal);
            return colon >= 0 ? line.Substring(colon + 2) : "other roads";
        }

        /// <summary>The pick on a site only Auto plans (several interchanges, paths or tracks, or ends that don't make one).</summary>
        public static void Refuse(InterchangePlan plan, PlanRequest request)
        {
            plan.PickFailed = Sentence(Title(request)) + " can't be built here: only Auto plans an area like this (" + What(plan) + ").";
            plan.SummaryLine = Sentence(Title(request)) + " doesn't fit here.";
            plan.Messages.Add(plan.PickFailed);
        }

        // ── once every try is done ──

        /// <summary>
        /// Hands the survey to the plan, and for a pick: the families to try instead when it can't be built, or whether the design
        /// on show (and each alternative) would look cramped against the Size the player asked for.
        /// </summary>
        public static void Finish(PlanRequest request, InterchangePlan plan)
        {
            if (request == null) return;
            var fits = request.Survey?.Fits;
            request.Survey = null;
            if (fits != null) plan.Fits.AddRange(fits);
            if (!Picking(request)) return;
            string own = request.Recipe != null ? null : request.Family;
            var others = new List<DesignFit>();
            foreach (var fit in plan.Fits)
                if (fit.Fits && !fit.Saved && fit.Name != own) others.Add(fit);
            // Roomy ones first, then by score; the best of them is what Auto would show.
            others.Sort((a, b) => a.Squeezed != b.Squeezed ? (a.Squeezed ? 1 : -1) : a.Score.CompareTo(b.Score));
            if (!plan.Buildable)
            {
                for (int index = 0; index < others.Count && plan.Others.Count < 3; index++) plan.Others.Add(others[index].Name);
                return;
            }
            DesignFit roomy = others.Find(fit => !fit.Squeezed && Cramped(fit.TightestLoop, fit.TightestFlyover, fit.Levels, fit.Label, false, false, request.Size).Count == 0);
            foreach (var shown in Shown(plan))
            {
                float Metric(string name) => shown.Metrics.TryGetValue(name, out float value) ? value : 0f;
                bool squeezed = shown.Tight || shown.Size < request.Size - 0.05f;
                var reasons = Cramped(Metric(TightestLoopMetric), Metric(TightestFlyoverMetric), (int)Metric("levels"), shown.Label, shown.Tight, squeezed, request.Size);
                if (reasons.Count == 0) continue;
                string list = reasons.Count == 1 ? reasons[0] : string.Join(", ", reasons.GetRange(0, reasons.Count - 1)) + " and " + reasons[reasons.Count - 1];
                shown.Cramped = string.Format(CultureInfo.InvariantCulture, "This {0} would look cramped here: {1}. Make the area bigger{2}.",
                    Lower(shown.Label == Label.Custom ? "design" : FamilyOf(shown.Label)), list, roomy != null ? ", or try " + roomy.Name : "");
                if (roomy != null) shown.Others.Add(roomy.Name);
            }
        }

        private static IEnumerable<InterchangePlan> Shown(InterchangePlan plan)
        {
            yield return plan;
            foreach (var alternative in plan.Alternatives) yield return alternative;
        }

        public const string TightestLoopMetric = "tightest loop m", TightestFlyoverMetric = "tightest flyover m";

        /// <summary>
        /// Why a design looks cramped. Two clear signs: the planner had to squeeze it (shorter lengths than the Size asked for, or
        /// the tight try's close ramp spacing, used only when the area is too small), or it stacks more levels in the middle than
        /// the most real interchanges of its family have (<see cref="RealRanges"/>). A squeezed one also says which curves are
        /// tight: loops or flyovers more than 15% under the asked Size's design radius. (Radii alone are no sign: a roomy design's
        /// curves often sit under the design radius where the angle asks it.)
        /// </summary>
        private static List<string> Cramped(float loop, float flyover, int levels, string label, bool tight, bool squeezed, float askedSize)
        {
            var reasons = new List<string>();
            var asked = new Standards(askedSize);
            if (squeezed)
            {
                reasons.Add(tight ? "its ramps join and leave close together" : "its ramps are cut short");
                if (loop > 0f && loop < CrampedRadius * asked.LoopRadius) reasons.Add("its loops are tight");
                if (flyover > 0f && flyover < CrampedRadius * asked.ConnectorRadius) reasons.Add("its flyovers turn tightly");
            }
            float most = RealRanges.For(label).LevelsMax;
            if (levels > most) reasons.Add(string.Format(CultureInfo.InvariantCulture, "it stacks {0} levels in the middle", levels));
            return reasons;
        }

        // ── the plan on show, for the editor ──

        /// <summary>The design's recipe, its turns in words (as the editor lists them) and its tightest curves, onto a built plan.</summary>
        public static void Describe(Site site, Search.Result result, InterchangePlan built)
        {
            built.Recipe = RecipeOf(result.Design);
            Tightest(result.Layout, out float loop, out float flyover);
            built.Metrics[TightestLoopMetric] = loop;
            built.Metrics[TightestFlyoverMetric] = flyover;
            if (built.Recipe == null) return;
            var design = result.Design;
            string Compass(int leg) => leg >= 0 && leg < site.Legs.Count ? Network.Compass(site, site.Legs[leg]) : "";
            switch (built.Recipe.Kind)
            {
                case RecipeKind.Three:
                    if (built.Recipe.Y) break;
                    string exit = "Off the through road", entry = "Onto the through road";
                    foreach (var movement in design.Movements)
                    {
                        if (movement.Through || movement.Form == RampForm.Direct) continue;
                        if (movement.To == design.Stem) exit = "From the " + Compass(movement.From) + " to the " + Compass(movement.To);
                        else if (movement.From == design.Stem) entry = "From the " + Compass(movement.From) + " to the " + Compass(movement.To);
                    }
                    built.RecipeTurns.Add(exit);
                    built.RecipeTurns.Add(entry);
                    break;
                case RecipeKind.Four:
                    if (built.Recipe.TurnCount == 0) break;
                    var lefts = new string[4];
                    foreach (var movement in design.Movements)
                        if (!movement.Through && movement.Form != RampForm.Direct && movement.From >= 0 && movement.From < 4)
                            lefts[movement.From] = "From the " + Compass(movement.From) + " to the " + Compass(movement.To);
                    for (int index = 0; index < 4; index++) built.RecipeTurns.Add(lefts[index] ?? "Left turn " + (index + 1));
                    break;
                default:
                    if (built.Recipe.TurnCount == 0) break;
                    int first = -1, second = -1;
                    foreach (var leg in site.Legs)
                        if (leg.Highway) { if (first < 0) first = leg.Index; else if (second < 0) second = leg.Index; }
                    built.RecipeTurns.Add("Exit, traffic from the " + Compass(first));
                    built.RecipeTurns.Add("Entry, traffic heading " + Compass(second));
                    built.RecipeTurns.Add("Exit, traffic from the " + Compass(second));
                    built.RecipeTurns.Add("Entry, traffic heading " + Compass(first));
                    break;
            }
        }
    }
}
