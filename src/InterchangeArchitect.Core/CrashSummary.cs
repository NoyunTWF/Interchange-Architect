// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0. (From Big City Performance's crash check.)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace InterchangeArchitect.Core
{
    /// <summary>
    /// After a crash, the next start writes what happened to this mod's log, so a player's report is one file: when the game
    /// crashed, how long after the city loaded, where the game was (its own report in the previous Player.log), and which mods
    /// were on. A native crash ends the game at once and nothing can be written then, so the mod keeps a short diary of the
    /// session as it goes (<see cref="Line"/>) and reads it back at the next start.
    /// </summary>
    public static class CrashSummary
    {
        public const string Started = "game started", CityLoaded = "city loaded", Mods = "mods:", Closed = "game closed";

        private const string TimeFormat = "yyyy-MM-dd HH:mm:ss";

        /// <summary>One diary line: the local time, then what happened.</summary>
        public static string Line(DateTime time, string text) => time.ToString(TimeFormat, CultureInfo.InvariantCulture) + " " + text;

        /// <summary>
        /// The line a session writes to the game's own log as it starts, with the time its diary starts at, so the next start can
        /// tell whether the diary belongs to the session that log describes.
        /// </summary>
        public static string Mark(DateTime started) => "Interchange Architect session " + started.ToString(TimeFormat, CultureInfo.InvariantCulture);

        /// <summary>The summary to log, or null if the previous session didn't crash.</summary>
        public static string Build(string previousPlayerLog, DateTime crashTime, string diary)
        {
            if (string.IsNullOrEmpty(previousPlayerLog)) return null;
            bool native = previousPlayerLog.Contains("Native Crash Reporting");
            if (!native && !previousPlayerLog.Contains("Crash!!!")) return null;

            DateTime? started = null, loaded = null;
            string mods = null;
            bool closed = false;
            foreach (var raw in (diary ?? "").Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length <= TimeFormat.Length
                    || !DateTime.TryParseExact(line.Substring(0, TimeFormat.Length), TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                    continue;
                string text = line.Substring(TimeFormat.Length + 1);
                if (text.StartsWith(Started, StringComparison.Ordinal)) started = started ?? time;
                else if (text.StartsWith(CityLoaded, StringComparison.Ordinal)) loaded = time;
                else if (text.StartsWith(Mods, StringComparison.Ordinal)) mods = text.Substring(Mods.Length).Trim();
                else if (text.StartsWith(Closed, StringComparison.Ordinal)) closed = true;
            }
            // The diary describes the crashed session only if that session's log carries its mark: the mod may have been off
            // then, and the diary left from an earlier run.
            bool ours = started.HasValue && previousPlayerLog.Contains(Mark(started.Value));
            // The game can write a crash report and carry on (Big City Performance, 14 November 2026: one at start-up). A session
            // that then closed normally didn't crash.
            if (ours && closed) return null;
            if (!ours) { loaded = null; mods = null; }

            var frames = Frames(previousPlayerLog);
            var summary = new StringBuilder();
            summary.Append("The game crashed last time: ").Append(crashTime.ToString("d MMMM yyyy HH:mm", CultureInfo.InvariantCulture));
            if (loaded.HasValue)
            {
                var after = crashTime - loaded.Value;
                summary.Append(", ").Append((int)after.TotalMinutes).Append(" min ").Append(after.Seconds).Append(" s after the city loaded");
            }
            else if (ours) summary.Append(", before a city was loaded");
            summary.Append(native ? " (a crash in the game's native code)." : ".");
            if (frames.Any(frame => frame.Contains("EntityCommandBuffer")))
                summary.Append("\nWhere: while the game applied a batch of queued changes to the city. That is usually broken data from a mod or an asset reaching the game, more than a fault in the code that ran.");
            if (!ours) summary.Append("\nInterchange Architect has no notes from that session: it wasn't running then.");
            if (mods != null) summary.Append("\nMods loaded then: ").Append(mods).Append('.');
            if (frames.Count > 0) summary.Append("\nThe game's own report (Player-prev.log):\n  ").Append(string.Join("\n  ", frames));
            summary.Append("\nTo report it: Options, Interchange Architect, Report a bug, with this log.");
            return summary.ToString();
        }

        // The first frames of the game's managed stack, without addresses and the runtime's own glue.
        private static List<string> Frames(string log)
        {
            var frames = new List<string>();
            int start = log.IndexOf("Managed Stacktrace:", StringComparison.Ordinal);
            if (start < 0) return frames;
            foreach (var raw in log.Substring(start).Split('\n').Skip(1))
            {
                string line = raw.Trim();
                if (line.StartsWith("=====", StringComparison.Ordinal))
                {
                    if (frames.Count > 0) break;
                    continue;
                }
                if (!line.StartsWith("at ", StringComparison.Ordinal)) continue;
                int address = line.IndexOf(" <0x", StringComparison.Ordinal);
                if (address > 0) line = line.Substring(0, address);
                if (line.Contains("<unknown>") || line.Contains("wrapper_native") || line.Contains("<Module>:") || line.Contains("runtime_invoke")) continue;
                frames.Add(line.Substring(3));
                if (frames.Count == 12) break;
            }
            return frames;
        }
    }
}
