// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace InterchangeArchitect.Core
{
    /// <summary>
    /// The planner's messages as the panel shows them: short and plain. The turns left out for want of room go in one line
    /// ("2 turns left out (west to east, south to west): no room for their ramps beside the others."), and the planner's own
    /// detail (places, road roles, measurements) stays in the log.
    /// </summary>
    public static class Plain
    {
        private static readonly Regex Turn = new Regex(@"^(?:from )?the [a-z ]+? from the ([a-z-]+) to the [a-z ]+? to the ([a-z-]+)$");
        private static readonly Regex Place = new Regex(@"\s*(?:ending )?at \(-?\d[^)]*\)");
        private static readonly Regex Technical = new Regex(@"\(\s*-?\d|\d m (?:radius|apart|off)|\b(?:Mainline|SemiDirect|Direct|Loop|Trunk|Collector|Split|Ring|Diagonal|Crossroad|Sweep)\b");

        public static List<string> Lines(IEnumerable<string> lines)
        {
            var plain = new List<string>();
            var turns = new List<string>();
            int turnsAt = -1;
            foreach (var line in lines)
            {
                if (string.IsNullOrEmpty(line)) continue;
                if (line.StartsWith("Left out: ", System.StringComparison.Ordinal) && !Design.Network.ByRule(line))
                {
                    string subject = FirstSentence(line.Substring("Left out: ".Length));
                    var turn = Turn.Match(subject);
                    if (turn.Success)
                    {
                        string words = turn.Groups[1].Value + " to " + turn.Groups[2].Value;
                        if (!turns.Contains(words)) turns.Add(words);
                        if (turnsAt < 0) { turnsAt = plain.Count; plain.Add(""); }
                        continue;
                    }
                    Add(plain, "Left out: " + Clean(subject));
                    continue;
                }
                Add(plain, Clean(line));
            }
            if (turnsAt >= 0)
                plain[turnsAt] = turns.Count == 1
                    ? "1 turn left out (" + turns[0] + "): no room for its ramp beside the others."
                    : turns.Count + " turns left out (" + string.Join(", ", turns) + "): no room for their ramps beside the others.";
            return plain;
        }

        private static void Add(List<string> lines, string line)
        {
            if (line.Length > 0 && !lines.Contains(line)) lines.Add(line);
        }

        private static string FirstSentence(string text)
        {
            int stop = text.IndexOf(". ", System.StringComparison.Ordinal);
            return (stop >= 0 ? text.Substring(0, stop) : text).TrimEnd('.');
        }

        /// <summary>A line with its places taken out and every clause that still names the planner's own detail dropped.</summary>
        private static string Clean(string line)
        {
            line = Place.Replace(line, "");
            line = WithoutTechnicalBrackets(line);
            var sentences = new List<string>();
            foreach (var part in line.Split(new[] { ". " }, System.StringSplitOptions.RemoveEmptyEntries))
            {
                string sentence = part.TrimEnd('.').Trim();
                if (!Technical.IsMatch(sentence)) { sentences.Add(sentence); continue; }
                int colon = sentence.IndexOf(": ", System.StringComparison.Ordinal);
                if (colon > 0 && !Technical.IsMatch(sentence.Substring(0, colon))) sentences.Add(sentence.Substring(0, colon));
            }
            return sentences.Count == 0 ? "" : string.Join(". ", sentences) + ".";
        }

        /// <summary>Takes out every bracketed part (brackets inside brackets included) that holds a number or a road role.</summary>
        private static string WithoutTechnicalBrackets(string line)
        {
            for (int guard = 0; guard < 20; guard++)
            {
                int open = -1, depth = 0, start = -1, end = -1;
                for (int index = 0; index < line.Length && end < 0; index++)
                {
                    if (line[index] == '(') { if (depth++ == 0) open = index; }
                    else if (line[index] == ')' && depth > 0 && --depth == 0)
                    {
                        string inside = line.Substring(open, index - open + 1);
                        if (Technical.IsMatch(inside) || Regex.IsMatch(inside, @"\d")) { start = open; end = index; }
                    }
                }
                if (end < 0) break;
                line = line.Remove(start, end - start + 1);
            }
            return Regex.Replace(Regex.Replace(line, @"\s+([.,;:])", "$1"), @"\s{2,}", " ").Trim();
        }
    }
}
