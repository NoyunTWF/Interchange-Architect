// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>
    /// Names what the planner found, from what it measures in the result (not from the grammar's intent): how many ramps turn
    /// three quarters of a circle and which way their traffic goes, whether a road carries straight on, how many levels, how
    /// the ramps meet the crossroad. Names follow the catalogue (reference/research/data/interchange-catalogue.md 1b, 1c).
    /// </summary>
    internal static class Label
    {
        /// <summary>A ramp turning more than this is a loop.</summary>
        private const float LoopTurn = 2.4f;

        public static string Name(Layout layout, Design design, int levels)
        {
            return layout.Site.Kind == SiteKind.Service4 ? Service(layout, design) : ThreeLegs(layout, levels);
        }

        private static bool IsRamp(Strand strand) =>
            strand.Role == Role.Direct || strand.Role == Role.SemiDirect || strand.Role == Role.Loop || strand.Role == Role.Diagonal;

        private static string ThreeLegs(Layout layout, int levels)
        {
            bool main = false;
            foreach (var strand in layout.Strands) if (strand.Role == Role.Mainline) main = true;
            string service = layout.Site.Kind == SiteKind.Service3 ? " (road)" : "";
            if (!main) return "Directional Y";
            int loops = 0, entryLoops = 0;
            foreach (var strand in layout.Strands)
            {
                if (!IsRamp(strand) || math.abs(strand.Path.Turn) < LoopTurn) continue;
                loops++;
                // A loop that ends on the through road carries traffic onto it (A, as parclo A's loops are on-ramps).
                if (layout.Nodes[strand.EndNode].Kind == NodeKind.Merge) entryLoops++;
            }
            if (loops == 1) return (entryLoops == 1 ? "Trumpet A" : "Trumpet B") + service;
            if (loops >= 2) return "Half cloverleaf" + service;
            return (levels >= 3 ? "Directional T" : "Semi-directional trumpet") + service;
        }

        private static string Service(Layout layout, Design design)
        {
            // Per highway direction: does traffic leave by diagonal, loop or both, and join the same way?
            var mains = new List<int>();
            foreach (var strand in layout.Strands) if (strand.Role == Role.Mainline) mains.Add(strand.Id);
            var offLoop = new bool[2];
            var offDiagonal = new bool[2];
            var onLoop = new bool[2];
            var onDiagonal = new bool[2];
            var terminals = new HashSet<int>();
            int ramps = 0;
            foreach (var strand in layout.Strands)
            {
                if (!IsRamp(strand)) continue;
                ramps++;
                bool loop = math.abs(strand.Path.Turn) >= LoopTurn;
                var start = layout.Nodes[strand.StartNode];
                var end = layout.Nodes[strand.EndNode];
                if (start.Kind == NodeKind.Terminal) terminals.Add(start.Id);
                if (end.Kind == NodeKind.Terminal) terminals.Add(end.Id);
                if (start.Kind == NodeKind.Diverge)
                {
                    int d = mains.IndexOf(start.Host);
                    if (d >= 0) { if (loop) offLoop[d] = true; else offDiagonal[d] = true; }
                }
                if (end.Kind == NodeKind.Merge)
                {
                    int d = mains.IndexOf(end.Host);
                    if (d >= 0) { if (loop) onLoop[d] = true; else onDiagonal[d] = true; }
                }
            }
            if (ramps == 4 && terminals.Count == 1) return "Single-point";
            string Side(int d)
            {
                string off = offLoop[d] && offDiagonal[d] ? "both" : offLoop[d] ? "loop" : "diagonal";
                string on = onLoop[d] && onDiagonal[d] ? "both" : onLoop[d] ? "loop" : "diagonal";
                switch (off + "/" + on)
                {
                    case "diagonal/diagonal": return "diamond";
                    case "diagonal/loop": return "A2";
                    case "loop/diagonal": return "B2";
                    case "diagonal/both": return "A4";
                    case "both/diagonal": return "B4";
                    case "loop/loop": return "AB2";
                    case "both/both": return "cloverleaf";
                    default: return "AB";
                }
            }
            string first = Side(0), second = Side(1);
            if (first == second)
            {
                if (first == "diamond") return design.Spread ? "Diamond (spread)" : "Diamond (tight)";
                if (first == "cloverleaf") return "Cloverleaf (service)";
                return "Parclo " + first;
            }
            // Mixed: the nearest name is the one with the same loop count; say both halves.
            if (first == "diamond" || second == "diamond") return "Parclo " + (first == "diamond" ? second : first) + " (half)";
            return "Parclo hybrid (" + first + " + " + second + ")";
        }
    }
}
