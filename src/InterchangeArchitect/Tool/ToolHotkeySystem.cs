// Interchange Architect. Original work by TevBenji, 2026-11 (from Footbridge Builder). GPL-3.0.
using System;
using Game;
using Game.Input;
using InterchangeArchitect.Settings;
using UnityEngine.Scripting;

namespace InterchangeArchitect.Tool
{
    // ToolBaseSystem stops updating when another tool is active, so opening needs an always-running listener.
    public sealed partial class ToolHotkeySystem : GameSystemBase
    {
        private ProxyAction hotkey;
        private InterchangeToolSystem tool;
        private float nextErrorLog;

        [Preserve]
        protected override void OnUpdate()
        {
            try
            {
                if (hotkey == null)
                {
                    hotkey = Mod.Settings?.GetAction(InterchangeSettings.ToggleToolAction);
                    if (hotkey != null) hotkey.shouldBeEnabled = true;
                }
                if (tool == null) tool = World.GetOrCreateSystemManaged<InterchangeToolSystem>();
                var input = InputManager.instance;
                if (hotkey != null && hotkey.WasPerformedThisFrame() && input != null && !input.hasInputFieldFocus) tool.Toggle();
            }
            catch (Exception exception)
            {
                float now = UnityEngine.Time.realtimeSinceStartup;
                if (now < nextErrorLog) return;
                nextErrorLog = now + 5f;
                Mod.Logger.Error(exception, "Interchange Architect: the tool hotkey failed");
            }
        }

        [Preserve]
        protected override void OnDestroy()
        {
            try
            {
                if (hotkey != null) hotkey.shouldBeEnabled = false;
                base.OnDestroy();
            }
            catch (Exception exception) { Mod.Logger.Error(exception, "Interchange Architect: removing the tool hotkey failed"); }
        }
    }
}
