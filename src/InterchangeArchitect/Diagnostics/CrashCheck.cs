// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0. (From Big City Performance's crash check.)
using System;
using System.IO;
using System.Linq;
using Game;
using Game.SceneFlow;
using InterchangeArchitect.Core;
using UnityEngine;
using UnityEngine.Scripting;

namespace InterchangeArchitect.Diagnostics
{
    /// <summary>
    /// The crash check (<see cref="CrashSummary"/>): at each start, if the last session crashed, its summary goes into this
    /// mod's log. While playing, a short diary in ModsData records the city loads and the mods loaded. Nothing leaves the
    /// player's PC.
    /// </summary>
    public sealed partial class CrashCheck : GameSystemBase
    {
        private static string Diary => Path.Combine(Application.persistentDataPath, "ModsData", nameof(InterchangeArchitect), "session.txt");

        private bool modsWritten;

        /// <summary>At mod load, before this session writes anything: the last session's summary if it crashed, then a new diary.</summary>
        internal static void ReportLastSession()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Diary));
            string previousLog = Path.Combine(Application.persistentDataPath, "Player-prev.log");
            if (File.Exists(previousLog))
            {
                string summary = CrashSummary.Build(ReadShared(previousLog), File.GetLastWriteTime(previousLog), File.Exists(Diary) ? ReadShared(Diary) : "");
                if (summary != null) Mod.Logger.Warn(summary);
            }
            var now = DateTime.Now;
            Debug.Log(CrashSummary.Mark(now));
            File.WriteAllText(Diary, CrashSummary.Line(now, $"{CrashSummary.Started}, Interchange Architect {typeof(Mod).Assembly.GetName().Version}") + "\n");
        }

        /// <summary>At a normal exit: a diary that says so never describes a crash (see <see cref="CrashSummary.Build"/>).</summary>
        internal static void CloseSession() => Write(CrashSummary.Closed);

        [Preserve]
        protected override void OnUpdate()
        {
            // From the first update, in the main menu, so a crash there or while the first city loads still has them; every mod
            // has loaded by then.
            if (modsWritten) return;
            modsWritten = true;
            Write($"{CrashSummary.Mods} {LoadedMods()}");
        }

        [Preserve]
        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            if (mode == GameMode.Game) Write(CrashSummary.CityLoaded);
        }

        // Every code mod the game loaded, by assembly name and version, and any it couldn't load. Only real mods: the game also
        // lists each library a mod ships (Big City Performance, 14 November 2026: a dozen copies of Harmony in one test).
        private static string LoadedMods()
        {
            try
            {
                var mods = GameManager.instance.modManager.Where(mod => mod.isValid).ToList();
                var loaded = mods.Where(mod => mod.isLoaded && mod.instances.Count > 0).Select(mod =>
                {
                    var name = new System.Reflection.AssemblyName(mod.assemblyFullName);
                    return $"{name.Name} {name.Version}";
                }).Distinct().OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
                var failed = mods.Where(mod => mod.state > Game.Modding.ModManager.ModInfo.State.Disposed).Select(mod => $"{mod.name} ({mod.state})").ToList();
                return $"{loaded.Count}: {string.Join(", ", loaded)}" + (failed.Count > 0 ? $"; failed to load: {string.Join(", ", failed)}" : "");
            }
            catch (Exception exception)
            {
                return "unknown (" + exception.Message + ")";
            }
        }

        private static void Write(string text)
        {
            try { File.AppendAllText(Diary, CrashSummary.Line(DateTime.Now, text) + "\n"); }
            catch (Exception exception) { Mod.Logger.Warn("The crash check couldn't write its session diary: " + exception.Message); }
        }

        // The game may still hold a log open.
        private static string ReadShared(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
        }
    }
}
