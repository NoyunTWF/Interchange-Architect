// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using InterchangeArchitect.Core;
using static System.FormattableString;

namespace InterchangeArchitect.Tool
{
    /// <summary>What the panel's design picker shows: the list, the pick, why it can't be built or looks cramped, and the editor.</summary>
    public sealed class PickerState
    {
        /// <summary>"" for Auto, "family:&lt;name&gt;", "saved:&lt;name&gt;", or "edit" for the editor's changes.</summary>
        public string Pick = "";
        public DesignFit[] Options = new DesignFit[0];
        public string Failed = "", Cramped = "";
        public string[] Others = new string[0];

        /// <summary>A design is on show that can be saved; it is no named type.</summary>
        public bool CanSave, Custom;

        // The editor: the turns of the design on show (or being changed), in words, and what each may be.
        public string[] Turns = new string[0];
        public TurnForm[] Forms = new TurnForm[0];
        public TurnForm[] Choices = new TurnForm[0];
        public bool CollectorsShown, Collectors;
        public int Levels;
        public bool CanEdit;
    }

    /// <summary>
    /// The design picker: Auto (the planner's best), one named family, a saved design, or the design on show with turns changed
    /// (fixed to this site's legs). The pick belongs to the area: a new area starts on Auto. Saved designs are recipes in
    /// ModsData (<see cref="SavedDesigns"/>).
    /// </summary>
    public sealed partial class InterchangeToolSystem
    {
        private string pick = "";
        private Recipe editRecipe;
        private string[] editTurns = new string[0];
        private List<SavedDesign> saved;

        private List<SavedDesign> Saved => saved ??= SavedDesigns.Load();

        /// <summary>Picks a design ("" for Auto, "family:&lt;name&gt;" or "saved:&lt;name&gt;") and plans the area with it.</summary>
        public void PickDesign(string id)
        {
            if (State.Stage == ToolStage.Building) return;
            id ??= "";
            bool known = id.Length == 0
                || (id.StartsWith("family:", StringComparison.Ordinal) && State.Picker.Options.Any(option => !option.Saved && "family:" + option.Name == id))
                || (id.StartsWith("saved:", StringComparison.Ordinal) && Saved.Any(design => "saved:" + design.Name == id));
            if (!known || id == pick) return;
            pick = id;
            editRecipe = null;
            Picking();
            Log("design picked: " + (pick.Length == 0 ? "Auto" : pick));
            Replan();
        }

        /// <summary>
        /// Changes the design on show: "turn &lt;n&gt; &lt;form&gt;", "collectors on|off" or "levels &lt;n&gt;" (0 for any), and plans
        /// exactly that on this site.
        /// </summary>
        public void EditDesign(string change)
        {
            if (State.Stage == ToolStage.Building || string.IsNullOrEmpty(change)) return;
            var shown = ShownPlan;
            var recipe = pick == "edit" && editRecipe != null ? editRecipe : shown?.Recipe?.Copy();
            if (recipe == null) return;
            if (pick != "edit")
            {
                recipe.Fixed = true;
                recipe.Levels = PlannedRequest?.Recipe?.Levels ?? 0;
                editTurns = shown.RecipeTurns.ToArray();
            }
            var words = change.Trim().Split(' ');
            if (words.Length == 3 && words[0] == "turn" && int.TryParse(words[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int turn)
                && Enum.TryParse(words[2], false, out TurnForm form) && Enum.IsDefined(typeof(TurnForm), form))
                recipe = recipe.With(turn, form);
            else if (words.Length == 2 && words[0] == "collectors" && (words[1] == "on" || words[1] == "off"))
            {
                recipe = recipe.Copy();
                recipe.Collectors = words[1] == "on" && recipe.CollectorsFit;
            }
            else if (words.Length == 2 && words[0] == "levels" && int.TryParse(words[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int levels))
            {
                recipe = recipe.Copy();
                recipe.Levels = Math.Max(0, Math.Min(Recipe.MostLevels, levels));
            }
            else return;
            pick = "edit";
            editRecipe = recipe;
            Picking();
            Log("design changed: " + recipe.ToText());
            Replan();
        }

        /// <summary>Saves the design on show (or being changed) under a name, as a recipe that fits any site of its kind.</summary>
        public void SaveDesign(string name)
        {
            var recipe = (pick == "edit" && editRecipe != null ? editRecipe : ShownPlan?.Recipe)?.Copy();
            if (recipe == null || State.Stage == ToolStage.Building) return;
            recipe.Fixed = false;
            if (pick.StartsWith("saved:", StringComparison.Ordinal) && editRecipe == null) recipe.Levels = PlannedRequest?.Recipe?.Levels ?? 0;
            string clean = SavedDesigns.Name(name);
            if (clean.Length == 0)
                for (int number = Saved.Count + 1; clean.Length == 0 || Saved.Any(design => string.Equals(design.Name, clean, StringComparison.OrdinalIgnoreCase)); number++)
                    clean = Invariant($"My design {number}");
            var designs = Saved.Where(design => !string.Equals(design.Name, clean, StringComparison.OrdinalIgnoreCase)).ToList();
            if (designs.Count >= SavedDesigns.Most) { Message(Invariant($"{SavedDesigns.Most} saved designs at most. Delete one to save another.")); return; }
            designs.Add(new SavedDesign { Name = clean, Recipe = recipe });
            if (!SavedDesigns.Save(designs)) { Message("The design could not be saved. The log has the details."); return; }
            saved = designs;
            // The design on show is the one just saved: it joins the list as fitting here, without planning again (which could
            // turn it round to another leg).
            if (Plan != null)
            {
                Plan.Fits.RemoveAll(fit => fit.Saved && string.Equals(fit.Name, clean, StringComparison.OrdinalIgnoreCase));
                Plan.Fits.Add(new DesignFit { Name = clean, Group = "Custom", Saved = true, Applies = true, Fits = true });
            }
            pick = "saved:" + clean;
            editRecipe = null;
            Log("design saved: " + clean + " = " + recipe.ToText());
            ShowPicker();
        }

        public void DeleteDesign(string name)
        {
            if (State.Stage == ToolStage.Building) return;
            var designs = Saved.Where(design => design.Name != name).ToList();
            if (designs.Count == Saved.Count || !SavedDesigns.Save(designs)) return;
            saved = designs;
            Plan?.Fits.RemoveAll(fit => fit.Saved && fit.Name == name);
            Log("design deleted: " + name);
            if (pick == "saved:" + name) { pick = ""; State.Picker.Pick = pick; Replan(); }
            else ShowPicker();
        }

        /// <summary>A new pick is being planned: the last one's advice goes until the plan says its own.</summary>
        private void Picking()
        {
            State.Picker.Pick = pick;
            State.Picker.Failed = State.Picker.Cramped = "";
            State.Picker.Others = new string[0];
        }

        /// <summary>The pick and the saved designs, onto a request.</summary>
        private void ApplyPick(PlanRequest request)
        {
            request.Saved = Saved.ToArray();
            if (pick.StartsWith("family:", StringComparison.Ordinal)) request.Family = pick.Substring(7);
            else if (pick.StartsWith("saved:", StringComparison.Ordinal))
            {
                var design = Saved.FirstOrDefault(entry => "saved:" + entry.Name == pick);
                if (design != null) { request.Recipe = design.Recipe.Copy(); request.RecipeName = design.Name; }
                else pick = "";
            }
            else if (pick == "edit" && editRecipe != null) request.Recipe = editRecipe.Copy();
        }

        /// <summary>A new area (or city) starts on Auto.</summary>
        private void ResetPick()
        {
            pick = "";
            editRecipe = null;
            editTurns = new string[0];
            State.Picker = new PickerState();
        }

        /// <summary>The picker's part of the panel's state, from the plan and the design on show.</summary>
        private void ShowPicker()
        {
            var picker = new PickerState { Pick = pick };
            var shown = ShownPlan != null && ShownPlan.Buildable && designs.Count > 0 ? ShownPlan : null;
            if (Plan != null)
            {
                picker.Options = Plan.Fits.ToArray();
                picker.Failed = Plan.PickFailed;
                picker.Others = (shown ?? Plan).Others.ToArray();
                picker.Cramped = shown?.Cramped ?? "";
            }
            else picker.Options = State.Picker.Options;
            picker.CanSave = shown?.Recipe != null;
            picker.Custom = shown != null && shown.Label == "Custom design";
            if (pick == "edit" && shown?.Recipe != null && shown.RecipeTurns.Count == shown.Recipe.Turns.Length) editTurns = shown.RecipeTurns.ToArray();
            var recipe = pick == "edit" && editRecipe != null ? editRecipe : shown?.Recipe;
            if (recipe != null)
            {
                var turns = pick == "edit" ? editTurns : shown.RecipeTurns.ToArray();
                picker.CanEdit = true;
                picker.Forms = recipe.Turns.Take(recipe.TurnCount).ToArray();
                picker.Turns = picker.Forms.Select((_, index) => index < turns.Length ? turns[index] : Invariant($"Turn {index + 1}")).ToArray();
                picker.Choices = recipe.Choices;
                picker.CollectorsShown = recipe.Collectors || recipe.CollectorsFit;
                picker.Collectors = recipe.Collectors;
                picker.Levels = pick == "edit" ? recipe.Levels : PlannedRequest?.Recipe?.Levels ?? 0;
            }
            State.Picker = picker;
            Touch();
        }
    }
}
