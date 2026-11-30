// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using InterchangeArchitect.Core;
using UnityEngine;

namespace InterchangeArchitect.Tool
{
    /// <summary>
    /// The player's saved designs, in ModsData so they last across cities: one line each, the name, a tab, then the recipe's
    /// words. Recipes, not geometry, so each fits any site of its kind. A line that can't be read is kept out and logged, never
    /// guessed at.
    /// </summary>
    internal static class SavedDesigns
    {
        public const int Most = 50, LongestName = 32;

        private static string File => Path.Combine(Application.persistentDataPath, "ModsData", nameof(InterchangeArchitect), "Designs.txt");

        public static List<SavedDesign> Load()
        {
            var designs = new List<SavedDesign>();
            try
            {
                if (!System.IO.File.Exists(File)) return designs;
                foreach (string line in System.IO.File.ReadAllLines(File, Encoding.UTF8))
                {
                    if (line.Trim().Length == 0) continue;
                    int tab = line.IndexOf('\t');
                    var recipe = tab > 0 ? Recipe.Parse(line.Substring(tab + 1)) : null;
                    string name = tab > 0 ? Name(line.Substring(0, tab)) : "";
                    if (recipe == null || name.Length == 0 || designs.Count >= Most) { Mod.Logger.Warn("Interchange Architect: skipped a saved design it can't read: " + line); continue; }
                    designs.RemoveAll(design => string.Equals(design.Name, name, StringComparison.OrdinalIgnoreCase));
                    designs.Add(new SavedDesign { Name = name, Recipe = recipe });
                }
            }
            catch (Exception exception) { Mod.Logger.Error(exception, "Interchange Architect: reading the saved designs failed"); }
            return designs;
        }

        public static bool Save(List<SavedDesign> designs)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(File));
                var lines = new List<string>();
                foreach (var design in designs) lines.Add(design.Name + "\t" + design.Recipe.ToText());
                // Written beside and moved over, so a crash mid-write never loses the list.
                string next = File + ".new";
                System.IO.File.WriteAllLines(next, lines, new UTF8Encoding(false));
                if (System.IO.File.Exists(File)) System.IO.File.Replace(next, File, null);
                else System.IO.File.Move(next, File);
                return true;
            }
            catch (Exception exception)
            {
                Mod.Logger.Error(exception, "Interchange Architect: saving the designs failed");
                return false;
            }
        }

        /// <summary>A name as the list keeps it: one line, no tabs, trimmed, at most <see cref="LongestName"/> characters.</summary>
        public static string Name(string name)
        {
            var text = new StringBuilder();
            foreach (char character in name ?? "")
                text.Append(char.IsControl(character) ? ' ' : character);
            string clean = text.ToString().Trim();
            return clean.Length > LongestName ? clean.Substring(0, LongestName).Trim() : clean;
        }
    }
}
