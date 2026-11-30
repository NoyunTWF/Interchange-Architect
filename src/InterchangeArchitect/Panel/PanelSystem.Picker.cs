// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Text;
using InterchangeArchitect.Core;
using InterchangeArchitect.Tool;

namespace InterchangeArchitect.Panel
{
    /// <summary>The design picker's triggers and its part of the panel's state (the "picker" object, src/InterchangeArchitect.UI/README.md).</summary>
    public sealed partial class PanelSystem
    {
        private void AddPickerTriggers()
        {
            Trigger<string>("pickDesign", id => _tool.PickDesign(id));
            Trigger<string>("editDesign", change => _tool.EditDesign(change));
            Trigger<string>("saveDesign", name => _tool.SaveDesign(name));
            Trigger<string>("deleteDesign", name => _tool.DeleteDesign(name));
        }

        private static void PickerJson(StringBuilder json, PickerState picker)
        {
            picker ??= new PickerState();
            json.Append("{\"pick\":"); String(json, picker.Pick);
            json.Append(",\"options\":[");
            for (int index = 0; index < picker.Options.Length; index++)
            {
                var option = picker.Options[index];
                if (index > 0) json.Append(',');
                json.Append("{\"name\":"); String(json, option.Name);
                json.Append(",\"group\":"); String(json, option.Group);
                json.Append(",\"also\":"); String(json, option.Also);
                json.Append(",\"saved\":").Append(Flag(option.Saved));
                json.Append(",\"applies\":").Append(Flag(option.Applies));
                json.Append(",\"fits\":").Append(Flag(option.Fits));
                json.Append(",\"squeezed\":").Append(Flag(option.Squeezed));
                json.Append(",\"reason\":"); String(json, option.Reason);
                json.Append('}');
            }
            json.Append("],\"failed\":"); String(json, picker.Failed);
            json.Append(",\"others\":"); Strings(json, picker.Others);
            json.Append(",\"cramped\":"); String(json, picker.Cramped);
            json.Append(",\"canSave\":").Append(Flag(picker.CanSave));
            json.Append(",\"custom\":").Append(Flag(picker.Custom));
            json.Append(",\"canEdit\":").Append(Flag(picker.CanEdit));
            json.Append(",\"turns\":[");
            for (int index = 0; index < picker.Turns.Length && index < picker.Forms.Length; index++)
            {
                if (index > 0) json.Append(',');
                json.Append("{\"label\":"); String(json, picker.Turns[index]);
                json.Append(",\"form\":"); String(json, picker.Forms[index].ToString());
                json.Append('}');
            }
            json.Append("],\"choices\":[");
            for (int index = 0; index < picker.Choices.Length; index++)
            {
                if (index > 0) json.Append(',');
                json.Append("{\"form\":"); String(json, picker.Choices[index].ToString());
                json.Append(",\"label\":"); String(json, Recipe.Words(picker.Choices[index]));
                json.Append('}');
            }
            json.Append("],\"collectorsShown\":").Append(Flag(picker.CollectorsShown));
            json.Append(",\"collectors\":").Append(Flag(picker.Collectors));
            json.Append(",\"levels\":").Append(Integer(picker.Levels));
            json.Append(",\"mostLevels\":").Append(Integer(Recipe.MostLevels));
            json.Append(",\"longestName\":").Append(Integer(SavedDesigns.LongestName));
            json.Append('}');
        }

        private static string Flag(bool value) => value ? "true" : "false";
    }
}
