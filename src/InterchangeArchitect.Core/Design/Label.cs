// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using System.Globalization;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>
    /// Names what the planner found, from what it measures in the result (not from the grammar's intent): how many ramps turn
    /// three quarters of a circle and which way their traffic goes, how many flyovers turn back across the roads and whether
    /// they cut tight through the middle (stack style) or sweep wide round it (turbine style), whether a road carries straight
    /// on, collector roads, levels, and how the ramps meet a crossroad. Names follow the catalogue
    /// (reference/research/data/interchange-catalogue.md 1a–1c). A design no name fits is a "Custom design", described in words.
    /// </summary>
    internal static class Label
    {
        public const string Custom = "Custom design";

        /// <summary>A ramp turning more than this is a loop.</summary>
        private const float LoopTurn = 2.4f;

        private struct Counts
        {
            public int Loops, EntryLoops, Tight, Sweeping, Windmills, Diagonals, Collectors, Swaps;
            public bool Main, OppositeLoops;
            public float CrossSpread;
        }

        private static bool IsRamp(Strand strand) =>
            strand.Role == Role.Direct || strand.Role == Role.SemiDirect || strand.Role == Role.Loop || strand.Role == Role.Diagonal;

        private static Counts Count(Layout layout)
        {
            var counts = new Counts();
            // A flyover sweeps when its tightest curve is well over the stack-style connector radius (Grammar.SweepScale).
            float sweeping = layout.Standards.ConnectorRadius * (1f + Grammar.SweepScale) * 0.5f;
            // A highway whose carriageways cross each other has swapped sides; how far apart the two highways' own crossings
            // sit distinguishes a hollow central square (diverging windmill) from a compact crossing.
            var crossPoints = new List<float2>();
            foreach (var a in layout.Strands)
                foreach (var b in layout.Strands)
                    if (a.Role == Role.Mainline && b.Role == Role.Mainline && a.Id < b.Id && Grammar.Crossing(a, b, out float atA, out _))
                    {
                        if (a.Corridor == b.Corridor) counts.Swaps++;
                        else crossPoints.Add(a.Path.PointAt(atA));
                    }
            for (int i = 0; i < crossPoints.Count; i++)
                for (int j = i + 1; j < crossPoints.Count; j++)
                    counts.CrossSpread = math.max(counts.CrossSpread, math.distance(crossPoints[i], crossPoints[j]));
            var loopDirections = new List<float2>();
            foreach (var strand in layout.Strands)
            {
                if (strand.Role == Role.Mainline) counts.Main = true;
                if (strand.Role == Role.Collector) counts.Collectors++;
                if (strand.Role == Role.Diagonal) counts.Diagonals++;
                if (!IsRamp(strand)) continue;
                float turn = strand.Path.Turn;
                // A sharp right turn (a stem at a shallow angle) may turn as far as a loop, but it turns the way it goes.
                // A directional flyover between skew highways can turn 140 degrees to the left. A four-way loop turns right.
                if ((layout.Site.Kind == SiteKind.System4 ? -turn : math.abs(turn)) >= LoopTurn && strand.Role != Role.Direct)
                {
                    counts.Loops++;
                    loopDirections.Add(Plan.Direction(strand.Path.StartAngle));
                    // A loop that ends on the through road carries traffic onto it (A, as parclo A's loops are on-ramps).
                    if (layout.Nodes[strand.EndNode].Kind == NodeKind.Merge) counts.EntryLoops++;
                }
                // A windmill's ramp is laid as a loop's (a tight, slow turn) but turns the way its movement does.
                else if (strand.Role == Role.Loop && Windmill(layout, strand)) counts.Windmills++;
                else if (strand.Role == Role.SemiDirect || (strand.Role == Role.Direct && turn > 0.6f && layout.Site.Kind == SiteKind.System3 && !counts.Main))
                {
                    // The radius its turn was designed at, not its leads' gentle arcs.
                    if (strand.DesignRadius >= sweeping) counts.Sweeping++; else counts.Tight++;
                }
            }
            if (loopDirections.Count == 2) counts.OppositeLoops = math.dot(loopDirections[0], loopDirections[1]) < -0.5f;
            return counts;
        }

        /// <summary>
        /// A windmill's left turn: a blade that sweeps through its near quadrant across the target highway's arm before the
        /// crossing (either joining before the middle or running on beside its target road through the middle; a stack's or
        /// turbine's flyover never crosses its target carriageway before the middle).
        /// </summary>
        private static bool Windmill(Layout layout, Strand strand)
        {
            var end = layout.Nodes[strand.EndNode];
            if (layout.Site.Kind != SiteKind.System4 || end.Kind != NodeKind.Merge || end.Host < 0 || strand.Path.Turn <= 0f) return false;
            var host = layout.Strands[end.Host];
            float2 centre = layout.Site.Centre;
            int nearest = 0;
            for (int k = 1; k < host.Points.Length; k++)
                if (math.distancesq(host.Points[k], centre) < math.distancesq(host.Points[nearest], centre)) nearest = k;
            float middle = host.Stations[nearest];
            if (end.HostStation < middle) return true;
            return Grammar.Crossing(strand, host, out _, out float atHost) && atHost < middle - 20f;
        }

        public static string Name(Layout layout, Design design, int levels)
        {
            switch (layout.Site.Kind)
            {
                case SiteKind.Service4: return Service(layout, design);
                case SiteKind.System4: return FourLegs(Count(layout), levels);
                case SiteKind.Street3: case SiteKind.Street4: return Street(layout);
                default: return ThreeLegs(layout, Count(layout), levels);
            }
        }

        /// <summary>A plain description of the design's parts, for a Custom design (and the reason line).</summary>
        public static string Describe(Layout layout, int levels)
        {
            if (layout.Site.Kind == SiteKind.Street3 || layout.Site.Kind == SiteKind.Street4) return DescribeStreets(layout, levels);
            var counts = Count(layout);
            var parts = new List<string>();
            if (counts.Loops > 0) parts.Add(Number(counts.Loops, "loop"));
            if (counts.Tight > 0) parts.Add(Number(counts.Tight, "flyover") + " through the middle");
            if (counts.Sweeping > 0) parts.Add(Number(counts.Sweeping, "sweeping flyover"));
            if (counts.Windmills > 0) parts.Add(Number(counts.Windmills, "windmill ramp"));
            if (counts.Diagonals > 0) parts.Add(Number(counts.Diagonals, "diagonal ramp"));
            if (counts.Collectors > 0) parts.Add(Number(counts.Collectors, "collector road"));
            string list = parts.Count == 0 ? "direct ramps" : parts.Count == 1 ? parts[0] : string.Join(", ", parts.GetRange(0, parts.Count - 1)) + " and " + parts[parts.Count - 1];
            return string.Format(CultureInfo.InvariantCulture, "{0}, {1} levels", list, levels);
        }

        /// <summary>A street interchange by what was built: a roundabout over (or round) the street, or the street under or over the other.</summary>
        private static string Street(Layout layout)
        {
            bool ring = false, mainDips = false;
            foreach (var strand in layout.Strands)
            {
                ring |= strand.Role == Role.Ring;
                mainDips |= strand.Dips && strand.Corridor == 0;
            }
            return ring ? StreetDesigns.RoundaboutName : mainDips ? StreetDesigns.UnderpassName : StreetDesigns.FlyoverName;
        }

        /// <summary>A street interchange in words: which street goes over or under, and the slip roads and junctions.</summary>
        private static string DescribeStreets(Layout layout, int levels)
        {
            int slips = 0;
            bool ring = false, mainDips = false, crossDips = false;
            foreach (var strand in layout.Strands)
            {
                if (strand.Role == Role.Diagonal) slips++;
                ring |= strand.Role == Role.Ring;
                mainDips |= strand.Dips && strand.Corridor == 0;
                crossDips |= strand.Dips && strand.Corridor != 0;
            }
            string how = ring ? (mainDips ? "the street passes under a roundabout in a cutting" : "the street passes under a raised roundabout")
                : mainDips ? "the street passes under the other in a cutting"
                : crossDips ? "the street bridges over the other, which dips into a cutting"
                : "the street bridges over the other";
            string where = ring ? "the roundabout" : layout.Site.Kind == SiteKind.Street3 ? "junctions on the other street and a frontage road" : "two junctions on the other street";
            return string.Format(CultureInfo.InvariantCulture, "{0}; {1} meet {2}, {3} levels", how, Number(slips, "slip road"), where, levels);
        }

        private static string Number(int count, string thing)
        {
            string[] words = { "no", "one", "two", "three", "four", "five", "six", "seven", "eight" };
            return (count < words.Length ? words[count] : count.ToString(CultureInfo.InvariantCulture)) + " " + thing + (count == 1 ? "" : "s");
        }

        private static string ThreeLegs(Layout layout, Counts counts, int levels)
        {
            string service = layout.Site.Kind == SiteKind.Service3 ? " (road)" : "";
            if (!counts.Main) return "Directional Y";
            if (counts.Loops == 1) return (counts.EntryLoops == 1 ? "Trumpet A" : "Trumpet B") + service;
            if (counts.Loops >= 2) return "Half cloverleaf" + service;
            if (counts.Sweeping >= 2) return "Turbine T" + service;
            if (counts.Sweeping == 1) return "Semi-directional T" + service;
            return (levels >= 3 ? "Directional T" : "Semi-directional trumpet") + service;
        }

        private static string FourLegs(Counts counts, int levels)
        {
            string collectors = counts.Collectors > 0 ? " with collector roads" : "";
            int flyovers = counts.Tight + counts.Sweeping;
            // Carriageways that swap sides and spread wide round a hollow central square form a diverging windmill.
            if (counts.Swaps > 0)
                return flyovers == 0 && counts.Loops == 0 && counts.Windmills == 0 && counts.CrossSpread >= 80f ? "Diverging windmill" : Custom;
            // Windmill left turns, with opposite loops only: the windmill and the clovermill (DE WP Kleeblatt-Windmühle).
            if (counts.Windmills > 0 && flyovers == 0)
            {
                if (counts.Loops == 0 && counts.Windmills == 4) return "Windmill";
                if (counts.Loops == 2 && counts.Windmills == 2 && counts.OppositeLoops) return "Clovermill" + collectors;
                return Custom;
            }
            if (counts.Windmills > 0) return Custom;
            switch (counts.Loops)
            {
                case 4: return "Cloverleaf" + collectors;
                case 3: return "Cloverleaf with one flyover" + collectors;
                case 2:
                    if (counts.Tight == 2) return "Cloverstack" + collectors;
                    // Half cloverleaf, half turbine (DE WP "Brezel").
                    if (counts.Sweeping == 2) return "Pretzel" + collectors;
                    return Custom;
                case 1:
                    // A quarter cloverleaf with three quarters of a turbine (Knooppunt Amstel type).
                    return counts.Sweeping == 3 ? "Quarter-clover turbine" : Custom;
                case 0:
                    if (counts.Tight == 4) return levels >= 4 ? "Four-level stack" : "Stack";
                    if (counts.Sweeping == 4) return "Turbine";
                    if (flyovers == 4) return "Turbine-stack hybrid";
                    return Custom;
                default:
                    return Custom;
            }
        }

        private static string Service(Layout layout, Design design)
        {
            if (ServiceRings.Name(layout) is string roundabout) return roundabout;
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
                    int d = mains.IndexOf(ServiceCollectors.Highway(layout, start.Host));
                    if (d >= 0) { if (loop) offLoop[d] = true; else offDiagonal[d] = true; }
                }
                if (end.Kind == NodeKind.Merge)
                {
                    int d = mains.IndexOf(ServiceCollectors.Highway(layout, end.Host));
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
            if (first != second) return Custom;
            bool collectors = false;
            foreach (var strand in layout.Strands) collectors |= strand.Role == Role.Collector;
            if (collectors) return first == "cloverleaf" ? "Cloverleaf (service) with collector roads" : first == "AB2" ? "Parclo AB2 with collector roads" : Custom;
            if (first == "diamond") return design.Spread ? "Diamond (spread)" : "Diamond (tight)";
            if (first == "cloverleaf") return "Cloverleaf (service)";
            if (first == "AB") return Custom;
            return "Parclo " + first;
        }
    }
}
