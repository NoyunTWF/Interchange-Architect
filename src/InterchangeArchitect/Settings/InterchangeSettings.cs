// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using Colossal.IO.AssetDatabase;
using Colossal.Json;
using Colossal.Localization;
using Game.Input;
using Game.Modding;
using Game.Settings;

namespace InterchangeArchitect.Settings
{
    /// <summary>Saved settings and the Options page. Property names are save format: name them once and keep them.</summary>
    [FileLocation("ModsSettings/InterchangeArchitect/InterchangeArchitect")]
    [SettingsUIKeyboardAction(ToggleToolAction, ActionType.Button)]
    [SettingsUIShowGroupName(HelpGroup)]
    public sealed class InterchangeSettings : ModSetting
    {
        public const string ToggleToolAction = "ToggleInterchangeTool";
        public const string BugReportAddress = "https://github.com/TevBenji/Interchange-Architect/issues/new";
        // TODO: this mod's own Discord thread. While it is empty, the Discord buttons stay hidden here and in the panel.
        public const string DiscordAddress = "https://discord.com/channels/263634513861541888/1577506235677417512";

        private const string Section = "Main";
        private const string ToolGroup = "Tool";
        private const string HelpGroup = "Help";

        public InterchangeSettings(IMod mod) : base(mod)
        {
            SetDefaults();
        }

        // Ctrl+Shift+J: J is free in the game's own key map (I opens info views), and Stepped Streets has Ctrl+Shift+S and
        // Footbridge Builder Ctrl+Shift+F.
        [SettingsUIKeyboardBinding(BindingKeyboard.J, ToggleToolAction, ctrl: true, shift: true)]
        [SettingsUISection(Section, ToolGroup)]
        public ProxyBinding ToggleToolBinding { get; set; }

        // The panel's top-left corner as a fraction of the screen, so a new resolution can't lose it; below 0 is its usual
        // place. Set from the panel, so not on the Options page.
        [SettingsUIHidden] public float PanelX { get; set; }
        [SettingsUIHidden] public float PanelY { get; set; }
        [SettingsUIHidden] public bool PanelCollapsed { get; set; }

        // What the planner favours, how long its ramps run and whether it reshapes the ground: set from the panel, where the
        // plan they change is on show, so not on the Options page.
        [SettingsUIHidden] public Core.Priority Priority { get; set; }

        /// <summary>0 Compact … 1 Realistic.</summary>
        [SettingsUIHidden] public float Size { get; set; }

        [SettingsUIHidden] public bool ShapeGround { get; set; }

        /// <summary>The settings a plan depends on, as one string: a plan made under another one is stale.</summary>
        public string PlanSignature() => Priority + "|" + Size.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "|" + ShapeGround;

        [Exclude]
        [SettingsUIButton]
        [SettingsUISection(Section, HelpGroup)]
        public bool ReportBug { set => UnityEngine.Application.OpenURL(BugReportAddress); }

        [Exclude]
        [SettingsUIButton]
        [SettingsUISection(Section, HelpGroup)]
        [SettingsUIHideByCondition(typeof(InterchangeSettings), nameof(NoDiscordAddress))]
        public bool Discord { set => UnityEngine.Application.OpenURL(DiscordAddress); }

        public bool NoDiscordAddress() => DiscordAddress.Length == 0;

        /// <summary>Interface language: "zh" or "en". Saved with the other panel settings, set by the panel language button.</summary>
        [SettingsUIHidden] public string Language { get; set; }

        // The language a fresh install starts in. The mod is English; a build with IA_ZH_DEFAULT starts in Chinese instead.
#if IA_ZH_DEFAULT
        private const string DefaultLanguage = "zh";
#else
        private const string DefaultLanguage = "en";
#endif

        public override void SetDefaults()        {
            Language = DefaultLanguage;            PanelX = PanelY = -1f;
            PanelCollapsed = false;
            Priority = Core.Priority.Balanced;
            Size = 0.5f;
            ShapeGround = true;
        }

        /// <summary>
        /// English labels for the Options page. The game builds its label ids from type and property names, so without these
        /// the page shows the raw ids.
        /// </summary>
        public MemorySource Labels()
        {
            var labels = new Dictionary<string, string>
            {
                [GetSettingsLocaleID()] = "Interchange Architect",
                [GetOptionTabLocaleID(Section)] = "Interchange Architect",
                [GetOptionGroupLocaleID(ToolGroup)] = "Tool",
                [GetOptionGroupLocaleID(HelpGroup)] = "Help",
                [GetBindingMapLocaleID()] = "Interchange Architect",
                [GetBindingKeyLocaleID(ToggleToolAction)] = "Open Interchange Architect",
            };
            void Label(string property, string label, string description)
            {
                labels[GetOptionLabelLocaleID(property)] = label;
                labels[GetOptionDescLocaleID(property)] = description;
            }

            Label(nameof(ToggleToolBinding), "Open Interchange Architect", "Opens or closes the Interchange Architect tool.");
            Label(nameof(ReportBug), "Report a bug", "Opens a new issue on GitHub. Add a screenshot and your InterchangeArchitect.log.");
            Label(nameof(Discord), "Discord", "Questions, ideas and news.");
            return new MemorySource(labels);
        }
    }
}
