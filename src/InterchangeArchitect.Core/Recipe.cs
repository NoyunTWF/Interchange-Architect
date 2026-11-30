// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace InterchangeArchitect.Core
{
    /// <summary>The kind of site a recipe is for: three roads meeting, two highways crossing, or a highway crossing a road.</summary>
    public enum RecipeKind { Three, Four, Service }

    /// <summary>
    /// How one turn is served. Left turns between highways: a loop, a flyover through the middle (stack style), a sweeping
    /// flyover round it (turbine style), or a windmill blade; right turns are always direct ramps. A service interchange's
    /// exits and entries: a diagonal ramp, a loop, or both (a diagonal for the right turn and a loop for the left).
    /// </summary>
    public enum TurnForm { Loop, Flyover, Sweep, Diagonal, Both, Windmill }

    /// <summary>
    /// A design as its parts, not its geometry: which kind of ramp each turn gets, collector roads, and the most levels. The
    /// planner lays it out afresh on every site (angle, hills, size, bent roads), as it does a named design. Three roads: the
    /// left turn off the through road, then the one onto it (or the all-fork Y). Two highways crossing: the four left turns in
    /// order round the junction, which the planner may turn round to fit the site best (unless <see cref="Fixed"/>). A highway
    /// crossing a road: exit and entry of each highway direction, or a roundabout or single-point design.
    /// </summary>
    public sealed class Recipe
    {
        public RecipeKind Kind;
        public TurnForm[] Turns = new TurnForm[0];

        /// <summary>Three roads: the all-fork Y, no road carrying straight on.</summary>
        public bool Y;

        /// <summary>Collector roads beside the main lines (two highways crossing with loops; a service parclo AB2 or cloverleaf).</summary>
        public bool Collectors;

        /// <summary>Two highways crossing: every left turn leaves and joins with a right turn (the compact stack).</summary>
        public bool Shared;

        /// <summary>Two highways crossing: carriageways swap sides round a hollow central square (the diverging windmill).</summary>
        public bool Braided;

        /// <summary>A highway crossing a road: the ramps' junctions further out on the road.</summary>
        public bool Spread;

        public bool SinglePoint;

        /// <summary>A highway crossing a road through roundabouts, a diverging diamond or contraflow-left: one of <see cref="Roundabouts"/>; empty for none.</summary>
        public string Roundabout = "";

        /// <summary>The most levels it may stack; 0 for any.</summary>
        public int Levels;

        /// <summary>The turns stay on this site's legs as given (an edit on the site at hand) rather than turning round to fit best.</summary>
        public bool Fixed;

        public const int MostLevels = 6;

        public static readonly string[] Roundabouts = { "dumbbell", "dogbone", "two-bridge", "three-level", "diverging", "contraflow" };

        /// <summary>How many turns the player sets.</summary>
        public int TurnCount => Kind == RecipeKind.Four ? (Braided ? 0 : 4) : Kind == RecipeKind.Three ? (Y ? 0 : 2) : SinglePoint || Roundabout.Length > 0 ? 0 : 4;

        /// <summary>The forms a turn of this kind may take.</summary>
        public TurnForm[] Choices => Kind == RecipeKind.Service ? new[] { TurnForm.Diagonal, TurnForm.Loop, TurnForm.Both }
            : Kind == RecipeKind.Four ? new[] { TurnForm.Loop, TurnForm.Flyover, TurnForm.Sweep, TurnForm.Windmill }
            : new[] { TurnForm.Loop, TurnForm.Flyover, TurnForm.Sweep };

        /// <summary>Collector roads can go with these turns: two highways crossing with two loops or more (no windmill blades), or all loops/both on a service site.</summary>
        public bool CollectorsFit
        {
            get
            {
                int loops = 0, boths = 0, windmills = 0;
                foreach (var form in Turns)
                {
                    if (form == TurnForm.Loop) loops++;
                    if (form == TurnForm.Both) boths++;
                    if (form == TurnForm.Windmill) windmills++;
                }
                if (Kind == RecipeKind.Four) return !Braided && loops >= 2 && windmills == 0;
                return Kind == RecipeKind.Service && TurnCount == 4 && (loops == 4 || boths == 4);
            }
        }

        public Recipe Copy()
        {
            var copy = (Recipe)MemberwiseClone();
            copy.Turns = (TurnForm[])Turns.Clone();
            return copy;
        }

        /// <summary>A copy with one turn changed, dropping parts the new turns can't keep (collector roads need loops, a shared stack flyovers alike).</summary>
        public Recipe With(int turn, TurnForm form)
        {
            var copy = Copy();
            if (turn < 0 || turn >= copy.Turns.Length || Array.IndexOf(Choices, form) < 0) return copy;
            copy.Turns[turn] = form;
            if (!copy.CollectorsFit) copy.Collectors = false;
            if (copy.Shared && Array.Exists(copy.Turns, other => other != copy.Turns[0] || other == TurnForm.Loop || other == TurnForm.Windmill)) copy.Shared = false;
            return copy;
        }

        /// <summary>The turn's form in plain words.</summary>
        public static string Words(TurnForm form)
        {
            switch (form)
            {
                case TurnForm.Loop: return "Loop";
                case TurnForm.Flyover: return "Flyover";
                case TurnForm.Sweep: return "Sweeping flyover";
                case TurnForm.Diagonal: return "Diagonal";
                case TurnForm.Windmill: return "Windmill blade";
                default: return "Diagonal and loop";
            }
        }

        private static readonly string[] FormWords = { "loop", "flyover", "sweep", "diagonal", "both", "windmill" };

        /// <summary>One line of words, e.g. "four loop flyover loop flyover collectors levels 3": what the saved designs file keeps.</summary>
        public string ToText()
        {
            var words = new List<string> { Kind == RecipeKind.Three ? "three" : Kind == RecipeKind.Four ? "four" : "service" };
            if (Kind == RecipeKind.Three && Y) words.Add("y");
            if (Kind == RecipeKind.Four && Braided) words.Add("braided");
            if (Kind == RecipeKind.Service && SinglePoint) words.Add("single-point");
            if (Kind == RecipeKind.Service && Roundabout.Length > 0) words.Add(Roundabout);
            for (int index = 0; index < TurnCount && index < Turns.Length; index++) words.Add(FormWords[(int)Turns[index]]);
            if (Collectors) words.Add("collectors");
            if (Shared) words.Add("shared");
            if (Spread) words.Add("spread");
            if (Fixed) words.Add("fixed");
            if (Levels > 0) { words.Add("levels"); words.Add(Levels.ToString(CultureInfo.InvariantCulture)); }
            return string.Join(" ", words);
        }

        /// <summary>Reads <see cref="ToText"/>'s words back; null for anything it can't read, so a damaged line is skipped, never guessed at.</summary>
        public static Recipe Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var words = text.Trim().ToLowerInvariant().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            var recipe = new Recipe();
            switch (words[0])
            {
                case "three": recipe.Kind = RecipeKind.Three; break;
                case "four": recipe.Kind = RecipeKind.Four; break;
                case "service": recipe.Kind = RecipeKind.Service; break;
                default: return null;
            }
            int at = 1;
            if (at < words.Length && recipe.Kind == RecipeKind.Three && words[at] == "y") { recipe.Y = true; at++; }
            if (at < words.Length && recipe.Kind == RecipeKind.Four && words[at] == "braided") { recipe.Braided = true; at++; }
            if (at < words.Length && recipe.Kind == RecipeKind.Service && words[at] == "single-point") { recipe.SinglePoint = true; at++; }
            if (at < words.Length && recipe.Kind == RecipeKind.Service && Array.IndexOf(Roundabouts, words[at]) >= 0) recipe.Roundabout = words[at++];
            var turns = new TurnForm[recipe.TurnCount];
            for (int index = 0; index < turns.Length; index++)
            {
                int form = at < words.Length ? Array.IndexOf(FormWords, words[at++]) : -1;
                if (form < 0 || Array.IndexOf(recipe.Choices, (TurnForm)form) < 0) return null;
                turns[index] = (TurnForm)form;
            }
            recipe.Turns = turns;
            for (; at < words.Length; at++)
                switch (words[at])
                {
                    case "collectors": recipe.Collectors = true; break;
                    case "shared": recipe.Shared = recipe.Kind == RecipeKind.Four && !recipe.Braided; break;
                    case "spread": recipe.Spread = recipe.Kind == RecipeKind.Service; break;
                    case "fixed": recipe.Fixed = true; break;
                    case "levels":
                        if (++at >= words.Length || !int.TryParse(words[at], NumberStyles.Integer, CultureInfo.InvariantCulture, out int levels)) return null;
                        recipe.Levels = Math.Max(0, Math.Min(MostLevels, levels));
                        break;
                    default: return null;
                }
            if (recipe.Collectors && !recipe.CollectorsFit) return null;
            return recipe;
        }
    }

    /// <summary>A design the player saved under a name.</summary>
    public sealed class SavedDesign
    {
        public string Name = "";
        public Recipe Recipe;
    }

    /// <summary>One entry of the design picker: a named family or a saved design, and whether it fits the site.</summary>
    public sealed class DesignFit
    {
        public string Name = "";

        /// <summary>The kind of site it is for, e.g. "Two highways crossing"; "Custom" for saved designs.</summary>
        public string Group = "";

        /// <summary>Other words to find it by, e.g. "SPUI".</summary>
        public string Also = "";

        public bool Saved;

        /// <summary>Made for this kind of site (three roads, highways crossing, a highway crossing a road).</summary>
        public bool Applies;

        public bool Fits;

        /// <summary>Fits only with the shortest ramps and tightest curves the rules allow.</summary>
        public bool Squeezed;

        /// <summary>Why it doesn't fit, in a few plain words; empty when it fits.</summary>
        public string Reason = "";

        // The family's best design here, for the picker's own advice.
        internal float Score;
        internal float TightestLoop, TightestFlyover;
        internal int Levels;
        internal string Label = "";
    }
}
