// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>How a service interchange serves the two turns off (or onto) one highway direction.</summary>
    internal enum ServiceForm
    {
        /// <summary>One diagonal ramp to an at-grade terminal; both turns are made there.</summary>
        Diagonal,
        /// <summary>One loop ramp to a terminal; both turns are made there (parclo A for entries, B for exits).</summary>
        Loop,
        /// <summary>A diagonal for the right turn and a loop for the left turn, each its own ramp.</summary>
        Both,
    }

    /// <summary>A movement of a design: from one leg to another, its turn and the form that serves it.</summary>
    internal struct DesignMovement
    {
        public int From, To;
        public float Turn;
        public RampForm Form;
        public bool Through;

        /// <summary>From a one-way leg that brings no traffic in, or to one that takes none out: nothing to serve (Grammar.MarkMissing).</summary>
        public bool Skip;
    }

    /// <summary>
    /// One design: the choice of parts, before any geometry. The key names it the same way every time, so ties between
    /// designs break by key and the result is repeatable.
    /// </summary>
    internal sealed class Design
    {
        public SiteKind Kind;

        // 3 legs: the pair that carries straight on (−1 for an all-fork Y) and the forms of the turning movements.
        public int MainA = -1, MainB = -1, Stem = -1;
        public readonly List<DesignMovement> Movements = new List<DesignMovement>();

        // Service: per highway direction (0 from the first highway leg, 1 from the second), how traffic leaves and joins it.
        public ServiceForm[] Off = new ServiceForm[2], On = new ServiceForm[2];
        public bool Spread, SinglePoint;

        /// <summary>Service: how the ramps meet the crossroad (roundabout families, ServiceRings); Junctions for the grammar's own.</summary>
        public ServiceTerminal Terminal;

        /// <summary>4 legs: collector-distributor roads beside each main line that has a loop's entry and exit (Caltrans F-4).</summary>
        public bool Collectors;

        /// <summary>
        /// 4 legs: every left turn leaves its leg's right turn and joins the right turn into the road it is going to, so each
        /// main line has one exit and one entry (the compact stack: FHWA's four-level design, Los Angeles' and Houston's).
        /// </summary>
        public bool Shared;

        /// <summary>4 legs: each highway's carriageways swap sides on every arm round a hollow central square (Braids).</summary>
        public bool Braided;

        /// <summary>Streets only (StreetDesigns): how the streets are separated, and which legs make the street that carries on.</summary>
        public StreetForm Street;

        public string Key;

        public string MakeKey()
        {
            var text = new StringBuilder();
            if (Kind == SiteKind.Street3 || Kind == SiteKind.Street4)
            {
                text.Append(Kind).Append(' ').Append(Street).Append(Spread ? " spread" : " tight")
                    .Append(string.Format(CultureInfo.InvariantCulture, " main {0}-{1}", MainA, MainB));
                if (Stem >= 0) text.Append(string.Format(CultureInfo.InvariantCulture, " stem {0}", Stem));
            }
            else if (Kind == SiteKind.Service4)
            {
                text.Append("Service ").Append(SinglePoint ? "single-point" : Spread ? "spread" : "tight");
                if (Terminal != ServiceTerminal.Junctions) text.Append(' ').Append(Terminal);
                if (Collectors) text.Append(" collectors");
                for (int d = 0; d < 2; d++) text.Append(" | d").Append(d).Append(" off ").Append(Off[d]).Append(" on ").Append(On[d]);
            }
            else
            {
                text.Append(Kind == SiteKind.Service3 ? "Service3" : Kind == SiteKind.System4 ? "System4" : "System3");
                if (Collectors) text.Append(" collectors");
                if (Shared) text.Append(" shared");
                if (Braided) text.Append(" braided");
                text.Append(MainA < 0 ? " Y" : string.Format(CultureInfo.InvariantCulture, " main {0}-{1} stem {2}", MainA, MainB, Stem));
                foreach (var movement in Movements)
                    if (!movement.Through) text.Append(" | ").Append(movement.From).Append('>').Append(movement.To).Append(' ').Append(movement.Skip ? "none" : movement.Form.ToString());
            }
            return Key = text.ToString();
        }
    }

    /// <summary>
    /// The grammar: every design the site allows, as parts. A 3-leg site: which pair carries straight on (or none, the
    /// all-fork Y), and each left turn by loop or semi-direct flyover (right turns are direct). A service site: per highway
    /// direction, exits by diagonal, loop or both and entries the same, terminals tight or spread, or one single point.
    /// Topology rules prune here, before any geometry: exits and entries only on the slow side (built in: canonical
    /// right-hand traffic, every exit and entry is on the right), and loops only where a loop's turn is a sensible
    /// three-quarter circle (CD 122 and Caltrans use loops for left turns of about 90°).
    /// </summary>
    internal static class Grammar
    {
        /// <summary>Through roads may bend this much at most: more and the pair isn't a through route. Guess.</summary>
        private const float ThroughDegrees = 60f;

        /// <summary>A sweeping (turbine-style) flyover's radius against a tight (stack-style) one's: real turbines run 121–141 m
        /// where stacks' tightest connectors run 60 m and up (OSM samples, Lummen and Prins Clausplein).</summary>
        public const float SweepScale = 1.7f;

        /// <summary>An all-fork Y only where every pair of legs turns at least this much. Guess.</summary>
        private const float YStraightDegrees = 25f;

        /// <summary>A right turn sharper than this takes the tightest connector radius (see BuildThreeLegs).</summary>
        private const float SharpTurnDegrees = 100f;

        /// <summary>A left turn this sharp or gentler can't be a loop (a loop would turn 195°–315°).</summary>
        private const float LoopMinimumDegrees = 45f, LoopMaximumDegrees = 165f;

        public static float Turn(Leg from, Leg to) => math.degrees(Plan.Turn(from.In.Heading, to.Out.Heading));

        public static List<Design> Enumerate(Site site)
        {
            var designs = new List<Design>();
            switch (site.Kind)
            {
                case SiteKind.System3:
                case SiteKind.Service3:
                    ThreeLegs(site, designs);
                    break;
                case SiteKind.Service4:
                    Service(designs);
                    break;
                case SiteKind.System4:
                    FourLegs(site, designs);
                    break;
                case SiteKind.Street3:
                case SiteKind.Street4:
                    StreetDesigns.Enumerate(site, designs);
                    break;
            }
            MarkMissing(site, designs);
            foreach (var design in designs) design.MakeKey();
            return designs;
        }

        /// <summary>
        /// A one-way leg has no traffic out of it (or into it): the ways from (or to) its missing half are marked Skip, and designs
        /// that differ only in how they would have served those are one design.
        /// </summary>
        private static void MarkMissing(Site site, List<Design> designs)
        {
            if (!site.Legs.Exists(leg => leg.OneWay)) return;
            var keys = new HashSet<string>();
            designs.RemoveAll(design =>
            {
                // ponytail: braids swap a highway's carriageways round a square, which needs both; offer them for one-way legs once drawn.
                if (design.Braided) return true;
                for (int i = 0; i < design.Movements.Count; i++)
                {
                    var movement = design.Movements[i];
                    if (!site.Legs[movement.From].In.Missing && !site.Legs[movement.To].Out.Missing) continue;
                    movement.Skip = true;
                    // One form for all of them, so the loop and flyover counts that pick parts never see them.
                    if (!movement.Through) movement.Form = RampForm.Direct;
                    design.Movements[i] = movement;
                }
                return !keys.Add(design.MakeKey());
            });
        }

        private static void ThreeLegs(Site site, List<Design> designs)
        {
            var legs = site.Legs;
            for (int a = 0; a < 3; a++)
                for (int b = a + 1; b < 3; b++)
                {
                    int c = 3 - a - b;
                    // A service trumpet keeps the highways as the through road; the road is the stem.
                    if (site.Kind == SiteKind.Service3 && !(legs[a].Highway && legs[b].Highway)) continue;
                    if (math.abs(Turn(legs[a], legs[b])) > ThroughDegrees || math.abs(Turn(legs[b], legs[a])) > ThroughDegrees) continue;
                    var turning = new[] { (a, c), (b, c), (c, a), (c, b) };
                    var options = new List<RampForm[]>();
                    foreach (var (from, to) in turning)
                    {
                        float turn = Turn(legs[from], legs[to]);
                        if (turn <= 0f) options.Add(new[] { RampForm.Direct });
                        else if (turn >= LoopMinimumDegrees && turn <= LoopMaximumDegrees) options.Add(new[] { RampForm.Loop, RampForm.SemiDirect, RampForm.Sweep });
                        else options.Add(new[] { RampForm.SemiDirect, RampForm.Sweep });
                    }
                    // Every combination of the turning movements' forms.
                    int combinations = 1;
                    foreach (var option in options) combinations *= option.Length;
                    for (int combination = 0; combination < combinations; combination++)
                    {
                        var design = new Design { Kind = site.Kind, MainA = a, MainB = b, Stem = c };
                        design.Movements.Add(new DesignMovement { From = a, To = b, Turn = Turn(legs[a], legs[b]), Through = true });
                        design.Movements.Add(new DesignMovement { From = b, To = a, Turn = Turn(legs[b], legs[a]), Through = true });
                        int rest = combination;
                        for (int m = 0; m < turning.Length; m++)
                        {
                            var form = options[m][rest % options[m].Length];
                            rest /= options[m].Length;
                            design.Movements.Add(new DesignMovement { From = turning[m].Item1, To = turning[m].Item2, Turn = Turn(legs[turning[m].Item1], legs[turning[m].Item2]), Form = form });
                        }
                        designs.Add(design);
                    }
                }
            // The all-fork Y only where no pair of legs carries nearly straight on (a T's through road would fork for nothing).
            float straightest = 180f;
            for (int a = 0; a < 3; a++)
                for (int b = 0; b < 3; b++)
                    if (a != b) straightest = math.min(straightest, math.abs(Turn(legs[a], legs[b])));
            if (site.Kind == SiteKind.System3 && straightest >= YStraightDegrees)
            {
                // The all-fork Y: every leg's road splits in two and every leg's road is two merged; each turn is a direct connector.
                var y = new Design { Kind = site.Kind };
                for (int from = 0; from < 3; from++)
                    for (int to = 0; to < 3; to++)
                        if (from != to) y.Movements.Add(new DesignMovement { From = from, To = to, Turn = Turn(legs[from], legs[to]), Form = RampForm.Direct });
                designs.Add(y);
            }
        }

        private static void Service(List<Design> designs)
        {
            var forms = new[] { ServiceForm.Diagonal, ServiceForm.Loop, ServiceForm.Both };
            foreach (bool spread in new[] { false, true })
                for (int off0 = 0; off0 < 3; off0++)
                    for (int on0 = 0; on0 < 3; on0++)
                        for (int off1 = 0; off1 < 3; off1++)
                            for (int on1 = 0; on1 < 3; on1++)
                            {
                                var design = new Design { Kind = SiteKind.Service4, Spread = spread };
                                design.Off[0] = forms[off0]; design.On[0] = forms[on0];
                                design.Off[1] = forms[off1]; design.On[1] = forms[on1];
                                designs.Add(design);
                            }
            var single = new Design { Kind = SiteKind.Service4, SinglePoint = true };
            designs.Add(single);
            ServiceRings.Enumerate(designs);
            ServiceCollectors.Enumerate(designs);
        }

        // ── building a design's layout ──

        /// <summary>Builds the layout of a design, or returns it with <see cref="Layout.Failure"/> set.</summary>
        public static Layout Build(Site site, Design design)
        {
            if (design.Kind == SiteKind.Street3 || design.Kind == SiteKind.Street4)
            {
                var streets = new Layout(site);
                StreetDesigns.Build(streets, design);
                return streets;
            }
            Layout last = null;
            // A two-lane ramp whose main line can't keep its lane balance (an entry before an exit) is built again one lane wide.
            var narrow = new HashSet<int>();
            for (int round = 0; round < 4; round++)
            {
                Layout built = null;
                // The stems' trunks run a little further each try, until the ramps find room.
                for (int extension = 0; extension < 3 && built == null; extension++)
                {
                    var layout = new Layout(site) { Narrow = narrow };
                    bool done = design.Kind == SiteKind.Service4 ? BuildService(layout, design)
                        : design.Kind == SiteKind.System4 ? BuildFourLegs(layout, design, extension)
                        : design.MainA < 0 ? BuildY(layout, design, extension) : BuildThreeLegs(layout, design, extension);
                    if (done) done = DropMissingHalves(layout);
                    if (done) { BalanceLanes(layout); built = layout; }
                    else last = layout;
                    if (!done && (design.Kind == SiteKind.Service4 || layout.Failure == null || layout.Failure.StartsWith("main"))) break;
                }
                if (built == null) return last;
                int culprit = Lanes.Balance(built);
                if (culprit == -1) return built;
                last = built;
                if (culprit < 0 || !narrow.Add(culprit)) break;
            }
            last.Failure = last.Failure ?? "lane balance: a two-lane ramp has no lane to join";
            return last;
        }

        /// <summary>
        /// A one-way leg's missing half kept the design's shape while its ramps were placed; now its roads go. A main line from it
        /// starts where the first ramp joins it, carrying that ramp's lanes and gaining the rest towards its far end; one into it
        /// ends where the last ramp leaves it, narrowing to that ramp's lanes. False, with the layout's failure, when a ramp would
        /// still leave a road that has no traffic yet, or join one that has nowhere to go.
        /// </summary>
        private static bool DropMissingHalves(Layout layout)
        {
            if (!layout.Site.Legs.Exists(leg => leg.OneWay)) return true;
            var nodes = layout.Nodes;
            bool Missing(int node) => nodes[node].Kind == NodeKind.OpenEnd && nodes[node].End <= Carriageway.MissingEnd;
            var gone = new HashSet<int>();
            foreach (var node in nodes) if (Missing(node.Id)) gone.Add(node.Id);
            // A stem's fork or join that one ramp alone uses (the other way was to or from the missing half): the ramp and the trunk
            // are one road carrying on.
            foreach (var node in nodes)
            {
                if ((node.Kind != NodeKind.Fork && node.Kind != NodeKind.Join) || node.Host >= 0) continue;
                Strand arriving = null, leaving = null;
                int count = 0;
                foreach (var strand in layout.Strands)
                {
                    if (strand.EndNode == node.Id) { arriving = strand; count++; }
                    if (strand.StartNode == node.Id) { leaving = strand; count++; }
                }
                if (count != 2 || arriving == null || leaving == null) continue;
                node.Kind = NodeKind.Joint;
                arriving.LeadEnd = leaving.LeadStart = 0f;
            }
            if (gone.Count == 0) return true;
            // The road the city has at a real open end: its width as built (Carriageway.BuiltWidth).
            float WidthAt(int node, int lanes)
            {
                foreach (var leg in layout.Site.Legs)
                    foreach (var carriage in new[] { leg.In, leg.Out })
                        if (carriage.End >= 0 && carriage.End == nodes[node].End) return carriage.BuiltWidth;
                return Standards.OneWayWidth(lanes);
            }
            foreach (var strand in layout.Strands)
            {
                bool fromMissing = Missing(strand.StartNode), toMissing = Missing(strand.EndNode);
                if (!fromMissing && !toMissing) continue;
                var attachments = strand.Attachments;
                if (fromMissing && toMissing) { layout.Failure = "main line: a one-way road can't carry on into another"; return false; }
                if (fromMissing)
                {
                    int first = attachments.FindIndex(attachment => attachment.Kind == NodeKind.Merge);
                    if (first < 0) { layout.Failure = "main line: no ramp joins the one-way road out"; return false; }
                    for (int i = 0; i < first; i++)
                    {
                        if (attachments[i].Kind != NodeKind.LaneChange) { layout.Failure = "main line: a ramp would leave a one-way road before any traffic is on it"; return false; }
                        gone.Add(attachments[i].Node);
                    }
                    float cut = attachments[first].Station;
                    int start = attachments[first].Node;
                    int target = strand.PendingLanes >= 0 ? strand.PendingLanes : strand.LanesAt(strand.Path.Length);
                    var ramp = layout.Strands.Find(other => other.EndNode == start);
                    attachments.RemoveRange(0, first + 1);
                    Shift(layout, strand, cut);
                    strand.Path = strand.Path.Between(cut, strand.Path.Length);
                    strand.StartNode = start;
                    nodes[start].Kind = NodeKind.Joint;
                    nodes[start].Host = -1;
                    // Nothing runs beside the ramp's last stretch now: it carries straight on as the road.
                    if (ramp != null) ramp.LeadEnd = 0f;
                    strand.Lanes = math.max(1, ramp?.Lanes ?? 1);
                    strand.PendingLanes = strand.Lanes != target ? target : -1;
                    strand.Prefab = Layout.OneWayPrefab(strand.Lanes);
                    strand.Width = WidthAt(strand.EndNode, target);
                    strand.SplitStart = strand.LeadStart = 0f;
                }
                else
                {
                    int last = attachments.FindLastIndex(attachment => attachment.Kind == NodeKind.Diverge);
                    if (last < 0) { layout.Failure = "main line: no ramp leaves the one-way road in"; return false; }
                    for (int i = last + 1; i < attachments.Count; i++)
                    {
                        if (attachments[i].Kind != NodeKind.LaneChange) { layout.Failure = "main line: a ramp would join a one-way road after its last way out"; return false; }
                        gone.Add(attachments[i].Node);
                    }
                    float cut = attachments[last].Station;
                    int end = attachments[last].Node;
                    var ramp = layout.Strands.Find(other => other.StartNode == end);
                    attachments.RemoveRange(last, attachments.Count - last);
                    strand.LaneChanges.RemoveAll(change => change.Station >= cut);
                    strand.Path = strand.Path.Between(0f, cut);
                    strand.EndNode = end;
                    nodes[end].Kind = NodeKind.Joint;
                    nodes[end].Host = -1;
                    if (ramp != null) ramp.LeadStart = 0f;
                    int lanes = math.max(1, ramp?.Lanes ?? 1);
                    strand.PendingLanes = strand.LanesAt(cut) != lanes ? lanes : -1;
                    strand.EndPrefab = Layout.OneWayPrefab(lanes);
                    strand.SplitEnd = strand.LeadEnd = 0f;
                }
                strand.Points = strand.Path.Sample(Layout.Step, out strand.Stations);
            }
            layout.RemoveNodes(gone);
            return true;
        }

        /// <summary>A road whose first metres are taken off: everything along it moves back by so much.</summary>
        private static void Shift(Layout layout, Strand strand, float cut)
        {
            for (int i = 0; i < strand.Attachments.Count; i++)
                strand.Attachments[i] = (strand.Attachments[i].Station - cut, strand.Attachments[i].Node, strand.Attachments[i].Kind);
            foreach (var node in layout.Nodes)
                if (node.Host == strand.Id) node.HostStation -= cut;
            var changes = new List<(float Station, int Lanes)>();
            foreach (var change in strand.LaneChanges) if (change.Station > cut) changes.Add((change.Station - cut, change.Lanes));
            strand.LaneChanges.Clear();
            strand.LaneChanges.AddRange(changes);
        }

        private static Strand Mainline(Layout layout, Carriageway from, Carriageway to, int corridor)
        {
            var standards = layout.Standards;
            var path = layout.Through(from, to, Role.Mainline, standards.MainlineRadius, Standards.MinimumRadius(Role.Mainline) * 0.5f);
            return path == null ? null : MainlineAlong(layout, from, to, path, corridor, true);
        }

        /// <summary>
        /// A main line between two carriageways along a path already found (a network's highway link). With ramps to come
        /// (<paramref name="atRamps"/>), unequal ends change lanes at them once they are placed (<see cref="BalanceLanes"/>).
        /// </summary>
        internal static Strand MainlineAlong(Layout layout, Carriageway from, Carriageway to, Path path, int corridor, bool atRamps = false)
        {
            var standards = layout.Standards;
            // From a one-way road's missing half the line is the road it becomes (Grammar.DropMissingHalves): as wide as that, so
            // the spacing round the crossing isn't the other road's.
            var strand = layout.AddStrand(Role.Mainline, path, layout.EndNode(from), layout.EndNode(to), from.Lanes, OneWayWidth(from.Missing ? to : from), CarriagePrefab(from), corridor);
            strand.EndPrefab = CarriagePrefab(to);
            strand.SplitStart = from.SplitLength;
            strand.SplitEnd = to.SplitLength;
            if (atRamps && from.Lanes != to.Lanes) { strand.PendingLanes = to.Lanes; return strand; }
            // Unequal ends: lanes change one at a time before the far end.
            int lanes = from.Lanes, target = to.Lanes;
            while (lanes != target)
            {
                lanes += target > lanes ? 1 : -1;
                float station = path.Length - strand.SplitEnd - 20f - (math.abs(target - lanes) + 0.5f) * standards.LaneChangeSpacing;
                station = math.max(strand.SplitStart + 20f, station);
                strand.LaneChanges.Add((station, lanes));
                layout.AddNode(NodeKind.LaneChange, path.PointAt(station), strand.Id, station);
            }
            return strand;
        }

        /// <summary>
        /// Lane balance on a main line whose ends differ (AASHTO, WSDOT 1360.04): it drops a lane at each exit and gains one at
        /// each entry until it has its far end's lanes, so no lane ends in the middle of the road; whatever its ramps can't take
        /// changes one lane at a time where no ramp leaves or joins, nearest the far end.
        /// </summary>
        internal static void BalanceLanes(Layout layout)
        {
            var standards = layout.Standards;
            foreach (var strand in layout.Strands)
            {
                if (strand.PendingLanes < 0) continue;
                int lanes = strand.Lanes, target = strand.PendingLanes;
                strand.PendingLanes = -1;
                // In travel order: each exit drops a lane, each entry adds one, until the far end's count.
                var attachments = new List<(float Station, int Node, NodeKind Kind)>(strand.Attachments);
                attachments.Sort((a, b) => a.Station.CompareTo(b.Station));
                foreach (var (station, _, kind) in attachments)
                {
                    if (lanes > target && kind == NodeKind.Diverge) strand.LaneChanges.Add((station, --lanes));
                    else if (lanes < target && kind == NodeKind.Merge) strand.LaneChanges.Add((station, ++lanes));
                }
                // The rest at free stations as near the far end as they fit (found from there back), counted in travel order.
                float clear = math.max(standards.LaneChangeSpacing * 0.5f, Standards.MinimumPiece(strand.Width) + 10f);
                float low = strand.SplitStart + clear, high = strand.Path.Length - strand.SplitEnd - clear;
                var free = new List<float>();
                for (float station = high; free.Count < math.abs(target - lanes) && station >= low; station -= 4f)
                {
                    bool clearOfNodes = true;
                    foreach (var attachment in strand.Attachments) if (math.abs(attachment.Station - station) < clear) { clearOfNodes = false; break; }
                    // Each lane drops (or starts) on its own taper, not 4 m after the last.
                    foreach (float other in free) if (math.abs(other - station) < clear) clearOfNodes = false;
                    if (clearOfNodes) free.Add(station);
                }
                free.Sort();
                foreach (float station in free)
                {
                    lanes += target > lanes ? 1 : -1;
                    strand.LaneChanges.Add((station, lanes));
                    layout.AddNode(NodeKind.LaneChange, strand.Path.PointAt(station), strand.Id, station);
                }
                // ponytail: no free stretch left, so the rest changes at the far end's node (a lane ends there); a longer area is the fix.
                if (lanes != target) strand.LaneChanges.Add((strand.Path.Length - strand.SplitEnd - 1f, target));
                strand.LaneChanges.Sort((a, b) => a.Station.CompareTo(b.Station));
            }
        }

        private static float OneWayWidth(Carriageway carriage) => carriage.BuiltWidth;

        private static string CarriagePrefab(Carriageway carriage) => carriage.Split ? Layout.OneWayPrefab(carriage.Lanes) : carriage.Prefab;

        /// <summary>
        /// A stem's trunks: the inbound road runs on from the gap to its fork (its lanes changing one at a time to what its two
        /// branches take, Lanes.Stem, so the fork splits cleanly), and the outbound road starts at the merge of two ramps with
        /// what they bring and changes to the leg's lanes after it.
        /// </summary>
        private static bool Trunks(Layout layout, Leg leg, float toward, int corridor, int forkLanes, int joinLanes, out LayoutNode fork, out LayoutNode join, bool singleFork = false, bool singleJoin = false)
        {
            var standards = layout.Standards;
            fork = join = null;
            float spacing = standards.LaneChangeSpacing;
            float minimum = Standards.MinimumPiece(Standards.OneWayWidth(math.max(leg.In.Lanes, leg.Out.Lanes))) + 2f;
            // Inbound: none from a one-way road's missing half (nothing comes in there), and no outbound trunk into one.
            if (!leg.In.Missing)
            {
                // One branch alone (the other way went to a one-way road's missing half) carries the trunk on with its own lanes.
                int before = singleFork ? forkLanes : Lanes.Stem(leg.In.Lanes, forkLanes);
                int drops = math.abs(leg.In.Lanes - before), step = before < leg.In.Lanes ? -1 : 1;
                // Keep a full piece before the first change on a wide approach.
                float reach = math.max(math.max(minimum, drops > 0 ? drops * spacing + minimum + 2f : 20f), toward);
                var inPath = (leg.In.Approach != null ? Path.From(leg.In.Node, leg.In.Approach.StartAngle).Then(leg.In.Approach) : Path.From(leg.In.Point, leg.In.Angle)).Line(reach);
                fork = layout.AddNode(NodeKind.Fork, inPath.EndPoint);
                var trunkIn = layout.AddStrand(Role.Trunk, inPath, layout.EndNode(leg.In), fork.Id, leg.In.Lanes, OneWayWidth(leg.In), CarriagePrefab(leg.In), corridor);
                trunkIn.SplitStart = leg.In.SplitLength;
                for (int drop = 1; drop <= drops; drop++)
                {
                    float station = inPath.Length - (drops - drop + 1) * spacing;
                    if (station < trunkIn.SplitStart + minimum) { layout.Failure = "stem: no room for its lanes to narrow"; return false; }
                    trunkIn.LaneChanges.Add((station, leg.In.Lanes + step * drop));
                    layout.AddNode(NodeKind.LaneChange, inPath.PointAt(station), trunkIn.Id, station);
                }
            }
            if (leg.Out.Missing) return true;
            // Outbound.
            int after = singleJoin ? joinLanes : Lanes.Stem(leg.Out.Lanes, joinLanes);
            int adds = math.abs(leg.Out.Lanes - after);
            int addStep = after < leg.Out.Lanes ? 1 : -1;
            float outReach = math.max(math.max(minimum, adds > 0 ? adds * spacing + minimum + 2f : 20f), toward);
            float2 joinPoint = leg.Out.Point - Plan.Direction(leg.Out.Angle) * outReach;
            var outPath = Path.From(joinPoint, leg.Out.Angle).Line(outReach);
            if (leg.Out.Approach != null) outPath.Then(leg.Out.Approach);
            join = layout.AddNode(NodeKind.Join, joinPoint);
            var trunkOut = layout.AddStrand(Role.Trunk, outPath, join.Id, layout.EndNode(leg.Out), after, OneWayWidth(leg.Out), CarriagePrefab(leg.Out), corridor);
            trunkOut.SplitEnd = leg.Out.SplitLength;
            for (int add = 1; add <= adds; add++)
            {
                float station = add * spacing;
                trunkOut.LaneChanges.Add((station, after + addStep * add));
                layout.AddNode(NodeKind.LaneChange, outPath.PointAt(station), trunkOut.Id, station);
            }
            return true;
        }

        /// <summary>
        /// The lanes a design's ramp takes: the player's where they chose (no more than either road has), else the rule's
        /// (Lanes.Connector); one where a first build found no lane balance for two.
        /// </summary>
        private static int RampLanes(Layout layout, Design design, DesignMovement movement)
        {
            if (layout.Narrow != null && layout.Narrow.Contains(design.Movements.IndexOf(movement))) return 1;
            var legs = layout.Site.Legs;
            return Chosen(layout, legs[movement.From], legs[movement.To])
                ?? Lanes.Connector(legs[movement.From].In.Lanes, legs[movement.To].Out.Lanes, movement.Form, false);
        }

        /// <summary>
        /// A crossing's ramp lanes between the roads it leaves and joins: one where a first build found no lane balance for two,
        /// else the player's, else the rule's (a right turn crossing the other highway keeps one).
        /// </summary>
        internal static int CrossingLanes(Layout layout, Design design, DesignMovement movement, Strand from, Strand to, bool right) =>
            layout.Narrow != null && layout.Narrow.Contains(design.Movements.IndexOf(movement)) ? 1
            : Chosen(layout, layout.Site.Legs[movement.From], layout.Site.Legs[movement.To]) ?? Lanes.Connector(from.Lanes, to.Lanes, movement.Form, right);

        /// <summary>The player's lanes for the way from one leg to another, kept within both roads' lanes; null when they chose none.</summary>
        private static int? Chosen(Layout layout, Leg from, Leg to)
        {
            int chosen = layout.Site.Request.ChosenLanes(from.In.End, to.Out.End);
            return chosen > 0 ? math.clamp(chosen, 1, math.max(1, math.min(from.In.Lanes, to.Out.Lanes))) : (int?)null;
        }

        /// <summary>The lanes of the ramps leaving a leg's fork (or joining its merge).</summary>
        private static int BranchLanes(Layout layout, Design design, int leg, bool fork)
        {
            int lanes = 0;
            foreach (var movement in design.Movements)
                if (!movement.Through && !movement.Skip && (fork ? movement.From == leg : movement.To == leg)) lanes += RampLanes(layout, design, movement);
            return lanes;
        }

        /// <summary>How many ramps leave a leg's fork (or join its merge).</summary>
        private static int Branches(Design design, int leg, bool fork)
        {
            int count = 0;
            foreach (var movement in design.Movements)
                if (!movement.Through && !movement.Skip && (fork ? movement.From == leg : movement.To == leg)) count++;
            return count;
        }

        private static bool BuildThreeLegs(Layout layout, Design design, int extension)
        {
            var site = layout.Site;
            var standards = layout.Standards;
            Leg a = site.Legs[design.MainA], b = site.Legs[design.MainB], c = site.Legs[design.Stem];
            var ab = Mainline(layout, a.In, b.Out, 0);
            var ba = Mainline(layout, b.In, a.Out, 0);
            if (ab == null || ba == null) { layout.Failure = "main line: the two roads don't line up for a through road"; return false; }
            // The stem runs in towards the through road and forks a ramp's turn short of it (closer first, further on retries).
            float toMain = AlongTo(c, a.Mouth, b.Mouth) - Standards.CarriagewayGap(math.max(ab.Width, ba.Width)) * 0.5f - ab.Width * 0.5f;
            float offset = standards.ForkLead + standards.ConnectorRadius * (0.5f + 0.6f * extension);
            if (!Trunks(layout, c, toMain - offset, 1, BranchLanes(layout, design, c.Index, true), BranchLanes(layout, design, c.Index, false), out var fork, out var join,
                Branches(design, c.Index, true) == 1, Branches(design, c.Index, false) == 1)) return false;
            Strand Main(int from) => from == design.MainA ? ab : ba;
            Strand MainInto(int to) => to == design.MainB ? ab : ba;

            var specs = new List<RampSpec>();
            var forkSides = BranchSides(site, design, c.Index, true);
            var joinSides = BranchSides(site, design, c.Index, false);
            foreach (var movement in design.Movements)
            {
                if (movement.Through || movement.Skip) continue;
                var spec = new RampSpec { Form = movement.Form, Movement = design.Movements.IndexOf(movement), Name = Name(site, movement), Lanes = RampLanes(layout, design, movement) };
                spec.Role = movement.Form == RampForm.Loop ? Role.Loop : movement.Form == RampForm.SemiDirect || movement.Form == RampForm.Sweep ? Role.SemiDirect : Role.Direct;
                spec.Radius = standards.Radius(spec.Role) * (movement.Form == RampForm.Sweep ? SweepScale : 1f);
                // A right turn sharper than a right angle (a stem meeting the through road at a shallow angle turns nearly back on
                // itself) curves at the tightest connector radius, so it fits in the narrow wedge between the two roads.
                if (movement.Form == RampForm.Direct && math.abs(movement.Turn) > SharpTurnDegrees) spec.Radius = Standards.MinimumRadius(Role.Direct);
                // A flyover wraps round a loop rather than cutting through its throat on a bridge of its own (a trumpet's
                // flyover shares the loop's crossing and runs outside it): crossing another ramp is dear, so the longer way
                // round is looked at too. The main lines it must cross cost every candidate alike.
                spec.CrossingCost = 400f;
                spec.CentreCost = 4f;
                // A trumpet's flyover that cuts across its loop's climb stacks a third level at the stem (beauty review, 29
                // November 2026): the bell round the loop is far longer, so many more candidates are looked at for it.
                spec.RampCrossingCost = 800f;
                spec.Candidates = movement.Form == RampForm.SemiDirect || movement.Form == RampForm.Sweep ? 40 : 10;
                // Where even the longer way round doesn't fit (a sweep's wider radius), the design is left to the tighter flyover.
                spec.ClearOfLoops = true;
                if (movement.To == c.Index)
                {
                    var main = Main(movement.From);
                    spec.Start = Anchor.Exit(main.Id, 0f, main.Path.Length);
                    spec.End = Anchor.Branch(join.Id, c.Out.Angle, joinSides[movement.From] > 0);
                }
                else
                {
                    var main = MainInto(movement.To);
                    spec.Start = Anchor.Branch(fork.Id, c.In.Angle, forkSides[movement.To] > 0);
                    spec.End = Anchor.Entry(main.Id, 0f, main.Path.Length);
                }
                specs.Add(spec);
            }
            return PlaceAll(layout, specs);
        }

        /// <summary>How far along a leg's heading (from its carriageway starts) the line through two points lies.</summary>
        private static float AlongTo(Leg leg, float2 a, float2 b)
        {
            float2 direction = math.normalizesafe(b - a), normal = Plan.Left(direction);
            float denominator = math.dot(leg.Heading, normal);
            if (math.abs(denominator) < 0.2f) return 0f;
            float2 start = (leg.In.Point + leg.Out.Point) * 0.5f;
            return math.dot(a - start, normal) / denominator;
        }

        /// <summary>How far along a leg's heading (from its carriageway starts) a point lies.</summary>
        private static float AlongTo(Leg leg, float2 point) => math.dot(point - (leg.In.Point + leg.Out.Point) * 0.5f, leg.Heading);

        /// <summary>
        /// Which side each branch takes at a stem's fork (+1 left, by how far left it turns) or merge (+1 left, by which side
        /// its source leg lies on), so the two branches never cross where they split or join.
        /// </summary>
        private static Dictionary<int, int> BranchSides(Site site, Design design, int stem, bool fork)
        {
            var sides = new Dictionary<int, int>();
            var others = new List<(float Key, int Leg)>();
            var leg = site.Legs[stem];
            foreach (var movement in design.Movements)
            {
                if (movement.Skip) continue;
                if (fork && movement.From == stem) others.Add((movement.Turn, movement.To));
                if (!fork && movement.To == stem)
                {
                    float2 heading = leg.Out.Heading;
                    others.Add((Plan.Cross(heading, site.Legs[movement.From].Mouth - leg.Out.Point), movement.From));
                }
            }
            others.Sort((x, y) => x.Key != y.Key ? x.Key.CompareTo(y.Key) : x.Leg.CompareTo(y.Leg));
            for (int i = 0; i < others.Count; i++) sides[others[i].Leg] = i == others.Count - 1 ? 1 : -1;
            return sides;
        }

        private static bool BuildY(Layout layout, Design design, int extension)
        {
            var site = layout.Site;
            var standards = layout.Standards;
            var forks = new LayoutNode[3];
            var joins = new LayoutNode[3];
            float2 centre = site.Centre;
            for (int leg = 0; leg < 3; leg++)
                if (!Trunks(layout, site.Legs[leg], AlongTo(site.Legs[leg], centre) - (standards.ForkLead + standards.ConnectorRadius * (0.8f + 0.5f * extension)), 1 + leg,
                    BranchLanes(layout, design, leg, true), BranchLanes(layout, design, leg, false), out forks[leg], out joins[leg], Branches(design, leg, true) == 1, Branches(design, leg, false) == 1)) return false;
            var specs = new List<RampSpec>();
            for (int leg = 0; leg < 3; leg++)
            {
                var forkSides = BranchSides(site, design, leg, true);
                var joinSides = BranchSides(site, design, leg, false);
                foreach (var movement in design.Movements)
                {
                    if (movement.From == leg && !movement.Skip)
                    {
                        var spec = new RampSpec { Form = RampForm.Direct, Role = Role.Direct, Radius = standards.ConnectorRadius, Movement = design.Movements.IndexOf(movement), Name = Name(site, movement), Lanes = RampLanes(layout, design, movement) };
                        spec.Start = Anchor.Branch(forks[leg].Id, site.Legs[leg].In.Angle, forkSides[movement.To] > 0);
                        var target = site.Legs[movement.To];
                        var targetSides = BranchSides(site, design, movement.To, false);
                        spec.End = Anchor.Branch(joins[movement.To].Id, target.Out.Angle, targetSides[leg] > 0);
                        specs.Add(spec);
                    }
                }
            }
            return PlaceAll(layout, specs);
        }

        /// <summary>
        /// Places ramps right turns first, then loops, then flyovers: flyovers find their way round what is already there. With
        /// collector roads (<paramref name="fan"/>) the loops go first, then the flyovers, then the right turns, each in its place
        /// along the collector road's fan (<see cref="FanRank"/>).
        /// </summary>
        private static bool PlaceAll(Layout layout, List<RampSpec> specs, bool fan = false)
        {
            // A windmill's ramps sweep round the loops beside the middle and inside the right turns (the clovermills at Bonn/Siegburg):
            // with windmills the loops go first, then the blades, then the right turns round them.
            bool windmills = specs.Exists(spec => spec.Form == RampForm.Windmill);
            int Order(RampSpec spec) => spec.Form == RampForm.Collector ? (windmills ? -3 : -2) : spec.Form == RampForm.Windmill ? -1
                : windmills ? (spec.Form == RampForm.Loop ? -2 : 0)
                : fan ? (spec.Form == RampForm.Loop ? 0 : spec.Form == RampForm.Direct ? 2 : 1)
                : spec.Form == RampForm.Loop ? 1
                : spec.Form == RampForm.SemiDirect || spec.Form == RampForm.Sweep || (spec.Start.Kind == AnchorKind.Branch && spec.Start.Straight) ? 2 : 0;
            var ordered = new List<(int Order, int Index, RampSpec Spec)>();
            for (int i = 0; i < specs.Count; i++) ordered.Add((Order(specs[i]), i, specs[i]));
            ordered.Sort((x, y) => x.Order != y.Order ? x.Order.CompareTo(y.Order) : x.Index.CompareTo(y.Index));
            // Where each ramp end placed so far sits on its road.
            var placed = new Dictionary<Anchor, float>();
            foreach (var (_, _, spec) in ordered)
            {
                if (fan)
                {
                    FanWindow(layout, specs, placed, spec.Start, spec.Form);
                    FanWindow(layout, specs, placed, spec.End, spec.Form);
                }
                var strand = layout.Place(spec);
                if (strand != null)
                {
                    placed[spec.Start] = layout.Nodes[strand.StartNode].HostStation;
                    placed[spec.End] = layout.Nodes[strand.EndNode].HostStation;
                    continue;
                }
                // A turn whose ramp can't fit may be left out, when the search allows it (Site.MayLeaveOut): the rest still serves.
                if (spec.Movement < 0 || spec.Role == Role.Collector || layout.LeftOut.Count >= layout.Site.MayLeaveOut) return false;
                layout.LeftOut.Add((spec.Movement, layout.Failure));
                layout.Failure = null;
            }
            return true;
        }

        /// <summary>
        /// Where a ramp end sits in a collector road's fan, in the order traffic meets them on its side of the crossing: before
        /// it the right turn leaves first (0), then the flyover (1), then the loop joins (2); after it the loop leaves (0), the
        /// flyover joins (1), then the right turn (2). In that order nothing weaves and no ramp crosses another on its way off.
        /// </summary>
        private static int FanRank(bool exit, bool loop, bool right) => exit != loop ? (loop ? 2 : right ? 0 : 1) : loop ? 0 : right ? 2 : 1;

        /// <summary>
        /// Narrows a ramp end's stretch of a collector road to its place in the fan: a nose spacing after the ends before it and
        /// before the ends after it, where they were placed, or with room left for them and the collector road's own ends where
        /// they are still to come (a Realistic collector before the crossing has room for its three ramps only in fan order).
        /// </summary>
        private static void FanWindow(Layout layout, List<RampSpec> specs, Dictionary<Anchor, float> placed, Anchor anchor, RampForm form)
        {
            if ((anchor.Kind != AnchorKind.Exit && anchor.Kind != AnchorKind.Entry) || layout.Strands[anchor.Host].Role != Role.Collector) return;
            var standards = layout.Standards;
            var host = layout.Strands[anchor.Host];
            // An exit and the entry after it: their leads may not meet (Layout.Spacing), so the exit's lead and a piece between.
            float apart = math.max(standards.SpacingExitEntry, standards.ExitLead + Standards.MinimumPiece(host.Width));
            float Gap(bool firstExit, bool secondExit) => firstExit == secondExit ? standards.SpacingOnRamp : apart;
            // The ramp ends on this collector road on the same side of the crossing, in fan order.
            bool afterSide = (anchor.Kind == AnchorKind.Exit) == (form == RampForm.Loop);
            var members = new List<(int Rank, bool Exit, Anchor Anchor)>();
            foreach (var spec in specs)
                foreach (var end in new[] { spec.Start, spec.End })
                {
                    if (end.Host != anchor.Host || (end.Kind != AnchorKind.Exit && end.Kind != AnchorKind.Entry)) continue;
                    bool exit = end.Kind == AnchorKind.Exit, loop = spec.Form == RampForm.Loop;
                    if ((exit == loop) != afterSide) continue;
                    members.Add((FanRank(exit, loop, spec.Form == RampForm.Direct), exit, end));
                }
            members.Sort((a, b) => a.Rank.CompareTo(b.Rank));
            int self = members.FindIndex(member => member.Anchor == anchor);
            // Upstream: from the collector road's start (where it leaves the main line, an exit nose) before the crossing.
            float at = afterSide ? float.MinValue : 0f;
            bool atExit = true;
            for (int k = 0; k <= self; k++)
            {
                var (_, exit, end) = members[k];
                at = k < self && placed.TryGetValue(end, out float station) ? station : math.max(end.From, at + Gap(atExit, exit));
                atExit = exit;
            }
            anchor.From = math.max(anchor.From, at);
            // Downstream: to the collector road's end (where it joins the main line, an entry nose) after the crossing.
            at = afterSide ? host.Path.Length : float.MaxValue;
            atExit = false;
            for (int k = members.Count - 1; k >= self; k--)
            {
                var (_, exit, end) = members[k];
                at = k > self && placed.TryGetValue(end, out float station) ? station : math.min(end.To, at - Gap(exit, atExit));
                atExit = exit;
            }
            anchor.To = math.min(anchor.To, at);
        }

        private static string Name(Site site, DesignMovement movement) =>
            string.Format(CultureInfo.InvariantCulture, "the ramp from road {0} to road {1}", movement.From + 1, movement.To + 1);


        // ── four legs: two highways crossing ──

        /// <summary>
        /// Two highways crossing: each carries straight on; each right turn is a direct ramp; each left turn a loop (after the
        /// crossing, cloverleaf style), a tight flyover through the middle (stack) or a wide one round the outside (turbine).
        /// With two or more loops, collector roads may take the loops' weaving off the main lines (Caltrans F-4). 3^4 forms,
        /// plus the collector variants (114 designs: the cloverleaf, cloverstack, turbine and stack among them), plus the windmill
        /// left turns with loops (25 more: the windmill and the clovermill).
        /// </summary>
        private static void FourLegs(Site site, List<Design> designs)
        {
            var legs = site.Legs;
            var lefts = new List<(int From, int To, float Turn)>();
            var rights = new List<(int From, int To, float Turn)>();
            for (int from = 0; from < 4; from++)
                for (int to = 0; to < 4; to++)
                {
                    if (from == to || legs[from].Partner == legs[to]) continue;
                    float turn = Turn(legs[from], legs[to]);
                    if (turn > 0f) lefts.Add((from, to, turn)); else rights.Add((from, to, turn));
                }
            if (lefts.Count != 4 || rights.Count != 4) return;
            void Add(RampForm[] chosen)
            {
                int loops = 0;
                bool hasWindmill = false;
                foreach (var form in chosen)
                {
                    if (form == RampForm.Loop) loops++;
                    if (form == RampForm.Windmill) hasWindmill = true;
                }
                foreach (bool collectors in new[] { false, true })
                {
                    // Collector roads take a cloverleaf's weaving off its main lines; a hybrid of loops and flyovers (the
                    // cloverstack) gets them beside every carriageway, its flyovers fanning off them too. Windmill designs
                    // run blades beside the highways themselves and keep opposite loops off the same carriageway.
                    if (collectors && (loops < 1 || hasWindmill)) continue;
                    var design = new Design { Kind = SiteKind.System4, Collectors = collectors };
                    for (int from = 0; from < 4; from++)
                        for (int to = 0; to < 4; to++)
                            if (legs[from].Partner == legs[to])
                                design.Movements.Add(new DesignMovement { From = from, To = to, Turn = Turn(legs[from], legs[to]), Through = true });
                    foreach (var (from, to, turn) in rights) design.Movements.Add(new DesignMovement { From = from, To = to, Turn = turn, Form = RampForm.Direct });
                    for (int i = 0; i < 4; i++) design.Movements.Add(new DesignMovement { From = lefts[i].From, To = lefts[i].To, Turn = lefts[i].Turn, Form = chosen[i] });
                    designs.Add(design);
                }
            }
            var forms = new[] { RampForm.Loop, RampForm.SemiDirect, RampForm.Sweep };
            for (int combination = 0; combination < 81; combination++)
            {
                var chosen = new RampForm[4];
                int rest = combination;
                for (int i = 0; i < 4; i++) { chosen[i] = forms[rest % 3]; rest /= 3; }
                Add(chosen);
            }
            // Windmill left turns, with loops only, as the named designs have them: four windmill ramps (the windmill) or two
            // opposite loops (the clovermill); a windmill sweeps through the quadrant a flyover would cut across.
            // ponytail: other mixes (a cloverleaf with one windmill ramp, as at Neersen) came out unnamed and crowded on skewed
            // hills, winning over cleaner designs; offer them once one of them is a named family that draws well.
            foreach (int combination in new[] { 0, 0b0101, 0b1010 })
            {
                var chosen = new RampForm[4];
                for (int i = 0; i < 4; i++) chosen[i] = (combination & (1 << i)) != 0 ? RampForm.Loop : RampForm.Windmill;
                Add(chosen);
            }
            Braids.Enumerate(site, rights, lefts, designs);
            // The compact stack: left turns as flyovers off the right turns, tight or sweeping.
            foreach (var form in new[] { RampForm.SemiDirect, RampForm.Sweep })
            {
                Add(new[] { form, form, form, form });
                designs[designs.Count - 1].Shared = true;
            }
        }

        /// <summary>A windmill's sweeping turn: wider than a cloverleaf loop, tighter than a turbine's flyover (EN WP: "much sharper turns" than a turbine).</summary>
        internal static float WindmillRadius(Standards standards) => standards.LoopRadius * 1.9f;

        /// <summary>
        /// 4-leg designs share their parts: each right turn has two shapes (hugging its corner, or wrapped round the loop in its
        /// quadrant as a cloverleaf's outer connector) and each left turn three forms, so the right turns are placed once per
        /// shape (the two bases) and each left turn's form once on its base (a loop inside wrapped right turns, a flyover among
        /// hugging ones); a design takes its four right turns and four left turns. Ramps placed apart can clash: then that design
        /// is searched afresh, as designs with collector roads always are.
        /// </summary>
        internal static int FourLegFallbacks;

        internal sealed class FourLegParts
        {
            /// <summary>The main lines and right turns: [0] hugging their corners, [1] wrapped round the loops (cloverleaf style).</summary>
            public readonly Layout[] Bases = new Layout[2];
            public Layout Base => Bases[0];
            public int MainNodes;
            public readonly int[] BaseNodes = new int[2], BaseLog = new int[2];
            public readonly Dictionary<(int Movement, RampForm Form, bool Wide), Layout> Lefts = new Dictionary<(int, RampForm, bool), Layout>();
        }

        /// <summary>
        /// The design's right turns that wrap round a loop: those sharing a quadrant with one. A left turn's quadrant holds the
        /// right turn from the leg opposite the one it goes to, to the leg opposite the one it comes from (a loop leaves after the
        /// crossing and joins before it).
        /// </summary>
        private static HashSet<int> WideRights(Design design)
        {
            var wide = new HashSet<int>();
            // ponytail: a turbine's sweeping flyovers cross wrapped right turns out on the legs (decks over 80 m with nowhere
            // for a pillar): designs with sweeps keep hugging right turns. Windmill designs already sweep their right turns wide
            // round the blades and loops via CrossingCost + ClearOfLoops without chopping the blade's exit window.
            if (design.Movements.Exists(movement => movement.Form == RampForm.Sweep || movement.Form == RampForm.Windmill)) return wide;
            int Opposite(int leg)
            {
                foreach (var movement in design.Movements) if (movement.Through && movement.From == leg) return movement.To;
                return -1;
            }
            foreach (var left in design.Movements)
            {
                if (left.Form != RampForm.Loop) continue;
                int from = Opposite(left.To), to = Opposite(left.From);
                for (int index = 0; index < design.Movements.Count; index++)
                {
                    var right = design.Movements[index];
                    if (!right.Through && right.Form == RampForm.Direct && right.From == from && right.To == to) wide.Add(index);
                }
            }
            return wide;
        }

        public static FourLegParts PrepareFourLegs(Site site, Design sample, System.Threading.CancellationToken cancel)
        {
            var parts = new FourLegParts();
            for (int variant = 0; variant < 2; variant++)
            {
                var baseLayout = new Layout(site);
                parts.Bases[variant] = baseLayout;
                if (!FourLegMains(baseLayout, sample, 0, out var context)) return parts;
                parts.MainNodes = baseLayout.Nodes.Count;
                var rights = new List<RampSpec>();
                foreach (var movement in sample.Movements)
                    if (!movement.Through && !movement.Skip && movement.Form == RampForm.Direct) rights.Add(FourLegSpec(baseLayout, sample, movement, context, variant == 1));
                PlaceAll(baseLayout, rights);
                parts.BaseNodes[variant] = baseLayout.Nodes.Count;
                parts.BaseLog[variant] = baseLayout.Log.Count;
            }
            if (parts.Bases[0].Failure != null && parts.Bases[1].Failure != null) return parts;
            var keys = new List<(int, RampForm, bool)>();
            for (int index = 0; index < sample.Movements.Count; index++)
                if (!sample.Movements[index].Through && !sample.Movements[index].Skip && sample.Movements[index].Turn > 0f)
                    foreach (var form in new[] { RampForm.Loop, RampForm.SemiDirect, RampForm.Sweep })
                        foreach (bool wide in new[] { false, true })
                            // A loop sits inside the wrapped right turn of its quadrant (or a hugging one beside sweeps, WideRights);
                            // a flyover's quadrant keeps a hugging one.
                            if ((form == RampForm.Loop || !wide) && parts.Bases[wide ? 1 : 0].Failure == null) keys.Add((index, form, wide));
            var solved = new Layout[keys.Count];
            site.ForCandidates(keys.Count, cancel, i =>
            {
                var (index, form, wide) = keys[i];
                var layout = new Layout(site);
                FourLegMains(layout, sample, 0, out var own);
                layout.Replay(parts.Bases[wide ? 1 : 0], parts.MainNodes);
                var movement = sample.Movements[index];
                movement.Form = form;
                var spec = FourLegSpec(layout, sample, movement, own, wide);
                spec.Movement = index;
                if (layout.Place(spec) != null) layout.Log[layout.Log.Count - 1].Movement = index;
                solved[i] = layout;
            });
            for (int i = 0; i < keys.Count; i++) parts.Lefts[keys[i]] = solved[i];
            return parts;
        }

        private sealed class FourLegContext
        {
            public Strand[] MainIn = new Strand[4], MainOut = new Strand[4];
            public readonly Dictionary<int, float> Middle = new Dictionary<int, float>();
            public readonly Dictionary<int, Strand> Host = new Dictionary<int, Strand>();
            /// <summary>On a collector road, how much wider the crossing is each side for the other highway's collector roads.</summary>
            public readonly Dictionary<int, float> Band = new Dictionary<int, float>();
            public float Near, Width;
        }

        /// <summary>The two highways' carriageways, and where each crosses the other highway.</summary>
        private static bool FourLegMains(Layout layout, Design design, int extension, out FourLegContext context)
        {
            var legs = layout.Site.Legs;
            context = new FourLegContext();
            foreach (var movement in design.Movements)
            {
                if (!movement.Through || context.MainIn[movement.From] != null) continue;
                // Each highway's two carriageways cross the other highway's: corridors 0 and 2 decide which goes over.
                int corridor = math.min(movement.From, movement.To) == 0 || math.max(movement.From, movement.To) == 0 ? 0 : 2;
                var strand = Mainline(layout, legs[movement.From].In, legs[movement.To].Out, corridor);
                if (strand == null) { layout.Failure = "main line: the highways don't line up"; return false; }
                context.MainIn[movement.From] = strand;
                context.MainOut[movement.To] = strand;
            }
            for (int i = 0; i < 4; i++) if (context.MainIn[i] == null || context.MainOut[i] == null) { layout.Failure = "main line: the highways don't pair up"; return false; }
            foreach (var strand in context.MainIn) context.Width = math.max(context.Width, strand.Width);
            // Ramps keep 10 m off the other highway's edge, tight site or not: closer, they leave and join the main line on its
            // bridge ramp, which the game refused as InvalidShape (the 11-end and 8-end test sites, run 20261129-122826).
            context.Near = Standards.CarriagewayGap(context.Width) * 0.5f + context.Width * 0.5f + 10f + extension * 20f;
            // Where each carriageway crosses the other highway: before it, ramps leave for right turns and flyovers; after it,
            // for loops (and the mirror for entries).
            foreach (var strand in context.MainIn)
            {
                float best = float.NaN;
                foreach (var other in context.MainIn)
                    if (other.Corridor != strand.Corridor && Crossing(strand, other, out float at, out _) && (float.IsNaN(best) || at < best)) best = at;
                if (float.IsNaN(best)) { layout.Failure = "main line: the highways don't cross inside the area"; return false; }
                context.Middle[strand.Id] = best + Standards.CarriagewayGap(context.Width) * 0.5f;
                context.Host[strand.Id] = strand;
            }
            return true;
        }

        /// <summary>Room between a collector road and its main line beyond their edges: a pillar needs about 10 m to the
        /// centre of the road beside it either way (Rules), so 12 m keeps one standing between them.</summary>
        internal const float CollectorApart = 12f;

        /// <summary>
        /// How much further out a right turn leaves and joins to wrap round the loop in its quadrant: the loop's own reach along
        /// the main line (about two radii and its lead) and an exit-to-entry nose spacing.
        /// </summary>
        private static float WrapExtra(Standards standards) => 2.2f * standards.LoopRadius + 45f + standards.SpacingExitEntry;

        private static RampSpec FourLegSpec(Layout layout, Design design, DesignMovement movement, FourLegContext context, bool wide)
        {
            var standards = layout.Standards;
            var from = context.Host[context.MainIn[movement.From].Id];
            var to = context.Host[context.MainOut[movement.To].Id];
            float fromMiddle = context.Middle[from.Id], toMiddle = context.Middle[to.Id], near = context.Near;
            bool right = movement.Form == RampForm.Direct;
            var spec = new RampSpec
            {
                Form = movement.Form, Movement = design.Movements.IndexOf(movement), Name = Name(layout.Site, movement),
                Lanes = CrossingLanes(layout, design, movement, from, to, right),
            };
            // Wrapped round a loop, a right turn leaves and joins further out (cloverleaf outer connectors).
            if (right && wide) near += WrapExtra(standards);
            // On a collector road the crossing also spans the other highway's collector roads: ramp ends keep off those too.
            context.Band.TryGetValue(from.Id, out float bandFrom);
            context.Band.TryGetValue(to.Id, out float bandTo);
            float nearFrom = near + bandFrom, nearTo = near + bandTo;
            // A stack's flyovers cross the highways over the middle, stacked; a turbine's sweep round it by design.
            if (movement.Form == RampForm.SemiDirect) spec.CentreCost = 2f;
            // A flyover crossing the road it joins comes down to it before running beside it (Levels.Beside): room to drop a
            // level at its grade between the crossing and its lead (docs/PLANNER-REQUESTS 11).
            if (movement.Form == RampForm.SemiDirect || movement.Form == RampForm.Sweep)
                spec.Climb = (Standards.CrossingGap + 0.4f) / standards.Grade(Role.SemiDirect);
            // A windmill's blade is a tight, slow turn like a loop's, and weaves with the loop after it as two loops do.
            spec.Role = movement.Form == RampForm.Loop || movement.Form == RampForm.Windmill ? Role.Loop : movement.Form == RampForm.Direct ? Role.Direct : Role.SemiDirect;
            spec.Radius = movement.Form == RampForm.Windmill ? WindmillRadius(standards) : standards.Radius(spec.Role) * (movement.Form == RampForm.Sweep ? SweepScale : 1f);
            // Round a windmill's ramps the right turns sweep wide and cross nothing (the outer ring of the Clearview
            // windmill): a crossing costs far more than the longer curve.
            if (movement.Form == RampForm.Direct && design.Movements.Exists(other => other.Form == RampForm.Windmill))
            {
                bool hasLoops = design.Movements.Exists(other => other.Form == RampForm.Loop);
                spec.Radius *= hasLoops ? 0.85f : 1.4f;
                spec.CrossingCost = 1000f;
                spec.ClearOfLoops = true;
                spec.Candidates = 10;
            }
            // A hybrid's loops with collector roads grow towards real cloverstacks' at Realistic (81 m, RealRanges from
            // OpenStreetMap), in proportion to the long fans round them; a smaller size keeps the usual loop (no room for more).
            if (movement.Form == RampForm.Loop && design.Collectors && design.Movements.FindAll(other => other.Form == RampForm.Loop).Count < 4)
                spec.Radius *= math.lerp(1f, 1.6f, math.saturate(standards.Size * 2f - 1f));
            // Ramps that leave before the crossing (or join after it) have their leads towards it: they keep a lead's length
            // further off, so no lead runs into the bridge over the other highway.
            float leads = standards.ExitLead + Standards.MinimumPiece(layout.Site.Tight ? math.max(from.Width, to.Width) : context.Width);
            if (movement.Form == RampForm.Loop)
            {
                spec.Start = Anchor.Exit(from.Id, fromMiddle + nearFrom, from.Path.Length);
                spec.End = Anchor.Entry(to.Id, 0f, toMiddle - nearTo);
            }
            else
            {
                spec.Start = Anchor.Exit(from.Id, 0f, fromMiddle - nearFrom - leads);
                spec.End = Anchor.Entry(to.Id, toMiddle + nearTo + leads, to.Path.Length);
                // A windmill's blade leaves before the crossing, sweeps through its quadrant across the target highway's arm
                // (its one outer bridge), then runs straight beside the target highway through the central crossing at its
                // level and merges beyond it (DE WP: every left-turn ramp passes once through the main crossing; five bridges).
                if (movement.Form == RampForm.Windmill)
                {
                    // When a loop leaves the target highway right after the crossing (a clovermill), running a parallel blade
                    // through the centre would cut straight across that loop's exit: instead the blade sweeps round the opposite
                    // loop, crosses the opposing carriageway once, and merges before the crossing (pure 2 levels, zero loop
                    // crossings). In a 4-blade windmill there are no loops, so the blade runs straight beside its target highway
                    // through the middle and merges beyond the upper highway's bridge ramp (the Clearview windmill).
                    bool loopOnTo = design.Movements.Exists(other => other.Form == RampForm.Loop && other.From == movement.To);
                    spec.FirstRadius = standards.ConnectorRadius;
                    spec.Start = Anchor.Exit(from.Id, 0f, fromMiddle - nearFrom - leads);
                    spec.ExtraTurn = math.PI;
                    spec.Candidates = 10;
                    if (loopOnTo)
                    {
                        // Room to drop from its outer bridge over the opposing carriageway down to ground before its merge lead,
                        // turning parallel beside the target highway so the crossing stays square and well clear of the opposite loop.
                        spec.Climb = (Standards.CrossingGap + 0.4f) / standards.Grade(Role.Loop);
                        spec.FirstRadius = 0f;
                        spec.End = Anchor.Entry(to.Id, 0f, toMiddle - nearTo - 20f);
                        spec.End.Parallel = true;
                        spec.End.LeadLength = math.max(0f, spec.Climb - 15f);
                        spec.ClearOfLoops = true;
                        spec.CrossingCost = 200f;
                    }
                    else
                    {
                        float mainClimb = (Standards.CrossingGap + 0.4f) / standards.Grade(Role.Mainline);
                        float afterCentre = math.max(nearTo + leads + 15f, mainClimb + 8f);
                        float endFrom = toMiddle + afterCentre;
                        float endTo = math.min(to.Path.Length, endFrom + 28f);
                        spec.Corridor = to.Corridor;
                        spec.End = Anchor.Entry(to.Id, math.min(endFrom, endTo - 12f), endTo);
                        spec.End.Parallel = true;
                        spec.End.LeadLength = afterCentre + math.max(nearTo + 60f, mainClimb * 0.85f);
                    }
                }
            }
            return spec;
        }

        /// <summary>The lanes a main line leaves the interchange with: those of the leg it carries on as.</summary>
        private static int OutLanes(Layout layout, Strand[] mainOut, Strand strand)
        {
            for (int leg = 0; leg < mainOut.Length; leg++)
                if (mainOut[leg] == strand && layout.Site.Legs[leg].Out != null) return layout.Site.Legs[leg].Out.Lanes;
            return strand.Lanes;
        }

        private static bool BuildFourLegs(Layout layout, Design design, int extension)
        {
            if (design.Braided) return Braids.Build(layout, design, extension);
            var site = layout.Site;
            var parts = site.FourLegs;
            bool windmill = design.Movements.Exists(movement => movement.Form == RampForm.Windmill);
            var wideRights = WideRights(design);
            if (parts != null && !design.Collectors && !design.Shared && !windmill && site.MayLeaveOut == 0 && extension == 0 && (layout.Narrow == null || layout.Narrow.Count == 0)
                && parts.Bases[0] != null && parts.Bases[0].Failure == null && (wideRights.Count == 0 || (parts.Bases[1] != null && parts.Bases[1].Failure == null))
                && FourLegMains(layout, design, 0, out _))
            {
                // Take the shared parts; fall back to a fresh search if a part is missing or two placed apart clash.
                // Each ramp with the base it was placed on (0 hugging, 1 wrapped): ramps placed on the same base saw each other.
                var ramps = new List<(Strand Strand, int Variant, bool Right)>();
                bool whole = true;
                for (int index = 0; index < design.Movements.Count && whole; index++)
                {
                    var movement = design.Movements[index];
                    if (movement.Through || movement.Skip || movement.Turn > 0f) continue;
                    int variant = wideRights.Contains(index) ? 1 : 0;
                    int placement = parts.Bases[variant].Log.FindIndex(placed => placed.Movement == index);
                    if (placement < 0) { whole = false; break; }
                    int before = layout.Strands.Count;
                    layout.Replay(parts.Bases[variant], parts.MainNodes, placement, placement);
                    for (int s = before; s < layout.Strands.Count; s++) ramps.Add((layout.Strands[s], variant, true));
                }
                for (int index = 0; index < design.Movements.Count && whole; index++)
                {
                    var movement = design.Movements[index];
                    if (movement.Through || movement.Skip || movement.Turn <= 0f) continue;
                    bool wide = movement.Form == RampForm.Loop && wideRights.Count > 0;
                    int variant = wide ? 1 : 0;
                    if (!parts.Lefts.TryGetValue((index, movement.Form, wide), out var part) || part.Failure != null)
                    {
                        if (part != null) { layout.Failure = part.Failure; return false; }
                        whole = false;
                        break;
                    }
                    int before = layout.Strands.Count;
                    layout.Replay(part, parts.BaseNodes[variant], parts.BaseLog[variant]);
                    for (int s = before; s < layout.Strands.Count; s++) ramps.Add((layout.Strands[s], variant, false));
                }
                for (int a = 0; a < ramps.Count && whole; a++)
                    for (int b = a + 1; b < ramps.Count && whole; b++)
                    {
                        // Right turns never meet each other; a left turn saw every right turn of its own base.
                        if (ramps[a].Right && ramps[b].Right) continue;
                        if (ramps[a].Right != ramps[b].Right && ramps[a].Variant == ramps[b].Variant) continue;
                        if (layout.Clash(ramps[a].Strand, ramps[b].Strand)) whole = false;
                    }
                foreach (var (strand, _, _) in ramps) if (whole && !layout.Spaced(strand)) whole = false;
                if (whole) return true;
                System.Threading.Interlocked.Increment(ref FourLegFallbacks);
                // A fresh layout for the search.
                var fresh = new Layout(site);
                bool done = BuildFourLegsSearched(fresh, design, extension);
                layout.Adopt(fresh);
                return done;
            }
            return BuildFourLegsSearched(layout, design, extension);
        }

        private static bool BuildFourLegsSearched(Layout layout, Design design, int extension)
        {
            var standards = layout.Standards;
            if (!FourLegMains(layout, design, extension, out var context)) return false;
            var mainIn = context.MainIn;
            var mainOut = context.MainOut;
            float near = context.Near, width = context.Width;
            // Collector roads: beside a carriageway that a loop leaves after the crossing and another loop joins before it, or,
            // in a hybrid of loops and flyovers, beside every carriageway: each approach's ramps then leave its collector road
            // one after another, a fan, and the main line keeps one exit and one entry (the target look, docs/targets).
            int loopCount = design.Movements.FindAll(movement => movement.Form == RampForm.Loop).Count;
            bool everywhere = loopCount > 0 && loopCount < 4;
            if (design.Collectors)
            {
                foreach (var strand in mainIn)
                {
                    bool loopOff = false, loopOn = false;
                    foreach (var movement in design.Movements)
                    {
                        if (movement.Form != RampForm.Loop) continue;
                        if (mainIn[movement.From] == strand) loopOff = true;
                        if (mainOut[movement.To] == strand) loopOn = true;
                    }
                    if (!(loopOff && loopOn) && !everywhere) continue;
                    // Far enough out that the loops leave and join it a nose spacing from its own ends.
                    // The right turns leave and join it too, wrapped round the loops (WrapExtra) and a nose spacing from its ends.
                    float wrap = WrapExtra(standards) + Standards.MinimumPiece(width) + 30f;
                    float at = context.Middle[strand.Id], reach = near + math.max(2.5f * standards.LoopRadius, wrap) + standards.ExitLead + standards.SpacingSame;
                    // A hybrid's fan before the crossing holds three ramps (right turn, flyover, loop): half a nose spacing more
                    // where the area has room, so the flyover can leave early enough to climb over the loop. In a small area the
                    // collector road starts and ends as far out as it can, as before.
                    float extra = everywhere ? standards.SpacingOnRamp * 0.5f : 0f, edge = Standards.MinimumPiece(strand.Width) + 14f;
                    float leave = math.max(at - reach - extra, math.min(at - reach, strand.SplitStart + edge));
                    float join = math.min(at + reach + extra, math.max(at + reach, strand.Path.Length - strand.SplitEnd - edge));
                    var collector = new RampSpec
                    {
                        Name = "a collector road", Form = RampForm.Collector, Role = Role.Collector, Radius = standards.ConnectorRadius * 2f,
                        // A wide highway's collector road carries two lanes, the main line one fewer beside it (lane balance):
                        // only where the road is three lanes or more at both ends, since it may carry on narrower than it came.
                        Lanes = math.min(strand.Lanes, OutLanes(layout, mainOut, strand)) >= 3 ? 2 : 1,
                        Start = Anchor.Exit(strand.Id, 0f, leave), End = Anchor.Entry(strand.Id, join, strand.Path.Length),
                    };
                    // Once clear of the main line it turns back to run alongside it, as real collector roads do, with room
                    // between the two for a flyover's pillar.
                    collector.Start.Parallel = collector.End.Parallel = true;
                    collector.Start.Apart = collector.End.Apart = CollectorApart;
                    var placed = layout.Place(collector);
                    if (placed == null) return false;
                    placed.Corridor = strand.Corridor;
                    float crossing = float.NaN;
                    foreach (var other in mainIn)
                        if (other.Corridor != strand.Corridor && Crossing(placed, other, out float c, out _) && (float.IsNaN(crossing) || c < crossing)) crossing = c;
                    if (float.IsNaN(crossing)) continue;
                    context.Middle[placed.Id] = crossing + Standards.CarriagewayGap(width) * 0.5f;
                    context.Host[strand.Id] = placed;
                }
                foreach (var host in context.Host.Values)
                {
                    if (host.Role != Role.Collector) continue;
                    float first = float.MaxValue, last = float.MinValue, firstMain = float.MaxValue, lastMain = float.MinValue;
                    foreach (var other in layout.Strands)
                    {
                        if (other.Corridor == host.Corridor || (other.Role != Role.Mainline && other.Role != Role.Collector) || !Crossing(host, other, out float c, out _)) continue;
                        first = math.min(first, c);
                        last = math.max(last, c);
                        if (other.Role == Role.Mainline) { firstMain = math.min(firstMain, c); lastMain = math.max(lastMain, c); }
                    }
                    if (lastMain >= firstMain) context.Band[host.Id] = math.max(0f, (last - first) - (lastMain - firstMain)) * 0.5f;
                }
            }
            var specs = new List<RampSpec>();
            // A stack's flyovers climb beside the main line from where they leave its right turn: those leave early and join late.
            float climb = Standards.CrossingGap / (layout.Site.Tight ? standards.Grade(Role.SemiDirect) * 1.5f : standards.Grade(Role.SemiDirect));
            var wideRights = WideRights(design);
            for (int index = 0; index < design.Movements.Count; index++)
            {
                var movement = design.Movements[index];
                if (movement.Through || movement.Skip || (design.Shared && movement.Turn > 0f)) continue;
                var spec = FourLegSpec(layout, design, movement, context, wideRights.Contains(index));
                if (design.Shared) { spec.Start.To -= climb * 0.5f; spec.End.From += climb * 0.5f; }
                specs.Add(spec);
            }
            if (!PlaceAll(layout, specs, design.Collectors)) return false;
            if (!design.Shared) return true;
            // Each left turn leaves its leg's right turn on the left and joins the right turn into its road from the left.
            var lefts = new List<RampSpec>();
            foreach (var movement in design.Movements)
            {
                if (movement.Through || movement.Skip || movement.Turn <= 0f) continue;
                Strand off = null, onto = null;
                foreach (var strand in layout.Strands)
                {
                    if (strand.Movement < 0 || strand.Role != Role.Direct) continue;
                    var right = design.Movements[strand.Movement];
                    if (right.From == movement.From) off = strand;
                    if (right.To == movement.To) onto = strand;
                }
                // A one-way leg has no right turn on one side (its missing half's): there the left turn leaves or joins the main
                // line itself, as any flyover does.
                var own = (off == null || onto == null) && layout.Site.Legs.Exists(leg => leg.OneWay) ? FourLegSpec(layout, design, movement, context, false) : null;
                if (own != null)
                {
                    if (off != null) { own.Start = Anchor.Exit(off.Id, 0f, off.Path.Length); own.Start.Splits = true; own.Start.LeadSide = 1f; }
                    if (onto != null) { own.End = Anchor.Entry(onto.Id, 0f, onto.Path.Length); own.End.Splits = true; own.End.LeadSide = 1f; }
                    own.Climb = climb;
                    lefts.Add(own);
                    continue;
                }
                if (off == null || onto == null)
                {
                    layout.Failure = Name(layout.Site, movement) + ": no right turn to share";
                    if (layout.LeftOut.Count >= layout.Site.MayLeaveOut) return false;
                    layout.LeftOut.Add((design.Movements.IndexOf(movement), layout.Failure));
                    layout.Failure = null;
                    continue;
                }
                var spec = FourLegSpec(layout, design, movement, context, false);
                spec.Start = Anchor.Exit(off.Id, 0f, off.Path.Length);
                spec.Start.Splits = true;
                spec.Start.LeadSide = 1f;
                spec.End = Anchor.Entry(onto.Id, 0f, onto.Path.Length);
                spec.End.Splits = true;
                spec.End.LeadSide = 1f;
                // It leaves and joins beside the main lines it then crosses: room to climb over them first (a stack's upper levels).
                spec.Climb = climb;
                lefts.Add(spec);
            }
            return PlaceAll(layout, lefts);
        }

        // ── service ──

        /// <summary>
        /// Service designs share their parts: the two highway directions' ramps lie on opposite sides of the highway and never
        /// meet, so each direction's choice (exit form × entry form × terminal spacing, 18 per direction) is solved once and
        /// every design that uses it takes the result. The rule check at the end still sees the whole design.
        /// </summary>
        internal sealed class ServiceParts
        {
            public readonly Dictionary<(int Direction, ServiceForm Off, ServiceForm On, bool Spread), Layout> Solved =
                new Dictionary<(int, ServiceForm, ServiceForm, bool), Layout>();
            public int BaseNodes;
        }

        public static ServiceParts PrepareService(Site site, System.Threading.CancellationToken cancel)
        {
            var parts = new ServiceParts();
            var keys = new List<(int, ServiceForm, ServiceForm, bool)>();
            foreach (bool spread in new[] { false, true })
                for (int d = 0; d < 2; d++)
                    foreach (var off in new[] { ServiceForm.Diagonal, ServiceForm.Loop, ServiceForm.Both })
                        foreach (var on in new[] { ServiceForm.Diagonal, ServiceForm.Loop, ServiceForm.Both })
                            keys.Add((d, off, on, spread));
            var solved = new Layout[keys.Count];
            int baseNodes = 0;
            site.ForCandidates(keys.Count, cancel, index =>
            {
                var (d, off, on, spread) = keys[index];
                var design = new Design { Kind = SiteKind.Service4, Spread = spread };
                design.Off[d] = off;
                design.On[d] = on;
                var layout = new Layout(site);
                BuildService(layout, design, null, d);
                solved[index] = layout;
                if (index == 0) baseNodes = layout.BaseNodes;
            });
            for (int index = 0; index < keys.Count; index++) parts.Solved[keys[index]] = solved[index];
            parts.BaseNodes = baseNodes;
            return parts;
        }

        private static bool BuildService(Layout layout, Design design) =>
            design.Terminal != ServiceTerminal.Junctions ? ServiceRings.Build(layout, design) : BuildService(layout, design, layout.Site.Parts, -1);

        /// <summary>A stand-in carriageway on a one-way pair's middle line, heading as <paramref name="carriage"/> does.</summary>
        private static Carriageway Middle(Leg leg, Carriageway carriage)
        {
            float2 point = (leg.In.Point + leg.Out.Point) * 0.5f;
            return new Carriageway { Point = point, Node = point, Angle = carriage.Angle };
        }

        /// <summary>A service site's highway direction as a main line (the roundabout families share the grammar's).</summary>
        internal static Strand ServiceMainline(Layout layout, Carriageway from, Carriageway to) => Mainline(layout, from, to, 0);

        /// <summary>Builds a service design: from its solved parts when given, else searching (only <paramref name="only"/> direction when ≥ 0).</summary>
        private static bool BuildService(Layout layout, Design design, ServiceParts parts, int only)
        {
            var site = layout.Site;
            var standards = layout.Standards;
            Leg h0 = null, h1 = null, r0 = null, r1 = null;
            foreach (var leg in site.Legs)
            {
                if (leg.Highway) { if (h0 == null) h0 = leg; else h1 = leg; }
                else { if (r0 == null) r0 = leg; else r1 = leg; }
            }
            var directions = new[] { Mainline(layout, h0.In, h1.Out, 0), Mainline(layout, h1.In, h0.Out, 0) };
            if (directions[0] == null || directions[1] == null) { layout.Failure = "main line: the highways don't line up"; return false; }
            // A crossroad of one-way pairs (a highway read as a city road: Planner.OneAsStreet) runs two-way along their middle
            // past the junctions, then parts into its halves (as StreetDesigns' divided street); a two-way one runs end to end.
            bool divided = !r0.TwoWay;
            // A spread design's junctions sit past where a divided crossroad's halves part (SpreadExtra is more than TightTerminal
            // at every Size, and the parting is at most TightTerminal past a tight design's junctions).
            if (divided && design.Spread) { layout.Failure = "main line: no room for spread junctions before the divided crossroad parts"; return false; }
            var crossPath = divided ? layout.Through(Middle(r0, r0.In), Middle(r1, r1.Out), Role.Crossroad, standards.CrossroadRadius, Standards.MinimumRadius(Role.Crossroad))
                : layout.Through(r0.In, r1.Out, Role.Crossroad, standards.CrossroadRadius, Standards.MinimumRadius(Role.Crossroad));
            if (crossPath == null) { layout.Failure = "main line: the roads don't line up for a crossroad"; return false; }
            var end0 = site.Request.Ends[r0.In.End];
            float highwayWidth = math.max(directions[0].Width, directions[1].Width);
            float near = Standards.CarriagewayGap(highwayWidth) * 0.5f + highwayWidth * 0.5f + 12f;
            // How high the crossroad climbs over the highway. Split level on a divided one: the highway dips half way into a
            // cutting so the crossroad climbs half as high and is back down in half the distance, leaving its halves room to part.
            bool splitLevel = divided && site.Request.ShapeGround;
            float dipDepth = (Standards.CrossingGap + 0.4f) * 0.5f;
            float rise = splitLevel ? dipDepth + 0.4f : Standards.CrossingGap + 0.4f;
            int crossLanes = r0.In.Lanes + r0.Out.Lanes;
            float crossWidth = end0.Width > 0f ? end0.Width : 8f + 4f * (crossLanes - 2);
            string crossPrefab = r0.Prefab, crossEndPrefab = r1.Prefab;
            int crossStart = layout.EndNode(r0.In), crossEnd = layout.EndNode(r1.Out);
            float crossGrade = standards.Grade(Role.Crossroad);
            if (divided)
            {
                // The game's two-way highways of 2 and 4 lanes in all, 12 and 20 m wide (GAME-FACTS): one or two lanes each way.
                int each = math.max(math.max(r0.In.Lanes, r0.Out.Lanes), math.max(r1.In.Lanes, r1.Out.Lanes));
                if (each > 2) { layout.Failure = "main line: no two-way highway has the divided crossroad's lanes"; return false; }
                crossLanes = 2 * each;
                crossWidth = Standards.OneWayWidth(crossLanes);
                crossPrefab = crossEndPrefab = "Highway Twoway - " + crossLanes + " lanes";
                var probe = new Layout(site);
                var line = probe.AddStrand(Role.Crossroad, crossPath, 0, 0, 1, 8f, "", 0);
                if (!Crossing(line, directions[0], out float at0, out _) || !Crossing(line, directions[1], out float at1, out _))
                { layout.Failure = "main line: the crossroad doesn't cross the highway inside the area"; return false; }
                // The halves part a junction's room (Layout.StreetJunctionGap: the two nodes' cuts, 12 + 29 m on the game's
                // four-lane two-way highway) past the diagonals' junctions, nearer on a short leg so they keep room to curve out to
                // their ends, never within 35 m of an end (as StreetDesigns' divided street). Where that leaves them less than 75 m,
                // the crossroad climbs more steeply, up to the steepest allowed (as StreetDesigns' split level), and its junctions
                // come in closer.
                float centreAt = (at0 + at1) * 0.5f, shortest = math.min(centreAt, crossPath.Length - centreAt);
                float gap = Layout.StreetJunctionGap + 1f, first = near + rise / crossGrade;
                if (shortest - first - gap < 75f)
                {
                    first = math.max(near + rise / (Standards.SteepestGrade - 0.01f), shortest - gap - 75f);
                    crossGrade = rise / (first - near);
                }
                float least = first + gap, reach = first + standards.TightTerminal + Layout.StreetJunctionGap;
                float out0 = math.clamp(reach, least, math.max(least, centreAt - 75f));
                float out1 = math.clamp(reach, least, math.max(least, crossPath.Length - centreAt - 75f));
                if (out0 > centreAt - 35f || out1 > crossPath.Length - centreAt - 35f)
                { layout.Failure = "main line: no room past the junctions for the divided crossroad's halves to part"; return false; }
                crossPath = crossPath.Between(centreAt - out0, centreAt + out1);
                crossStart = layout.AddNode(NodeKind.Terminal, crossPath.StartPoint).Id;
                crossEnd = layout.AddNode(NodeKind.Terminal, crossPath.EndPoint).Id;
            }
            var crossroad = layout.AddStrand(Role.Crossroad, crossPath, crossStart, crossEnd, crossLanes, crossWidth, crossPrefab, 1);
            crossroad.EndPrefab = crossEndPrefab;
            crossroad.TwoWay = true;
            crossroad.Class = Modes.Of(end0);
            crossroad.Grade = crossGrade;
            if (divided)
            {
                foreach (int node in new[] { crossStart, crossEnd }) layout.Nodes[node].Host = crossroad.Id;
                layout.Nodes[crossEnd].HostStation = crossPath.Length;
                string why = StreetDesigns.Halves(layout, r0, crossStart, -Plan.Direction(crossPath.StartAngle), 0)
                    ?? StreetDesigns.Halves(layout, r1, crossEnd, Plan.Direction(crossPath.EndAngle), 0);
                if (why != null) { layout.Failure = why; return false; }
                if (splitLevel)
                    foreach (var main in directions) { main.Dips = true; main.DipDepth = dipDepth; }
            }

            // Where the crossroad crosses each carriageway.
            var crossAt = new float[2];
            var directionAt = new float[2];
            for (int d = 0; d < 2; d++)
                if (!Crossing(crossroad, directions[d], out crossAt[d], out directionAt[d])) { layout.Failure = "main line: the crossroad doesn't cross the highway inside the area"; return false; }
            float middle = (crossAt[0] + crossAt[1]) * 0.5f;
            float2 centre = crossPath.PointAt(middle);

            layout.BaseNodes = layout.Nodes.Count;
            if (parts != null && !design.SinglePoint && !design.Collectors)
            {
                for (int d = 0; d < 2; d++)
                {
                    var part = parts.Solved[(d, design.Off[d], design.On[d], design.Spread)];
                    if (part.Failure != null) { layout.Failure = part.Failure; return false; }
                    layout.Replay(part, parts.BaseNodes);
                }
                return true;
            }
            LayoutNode single = null;
            if (design.SinglePoint) single = layout.AddNode(NodeKind.Terminal, centre, crossroad.Id, middle);

            // The roads the ramps leave and join: each highway direction, or the collector road beside it (ServiceCollectors).
            var hosts = ServiceCollectors.Hosts(layout, design, directions, directionAt, near, only);
            if (hosts == null) return false;
            var specs = new List<RampSpec>();
            for (int d = 0; d < 2; d++)
            {
                if (only >= 0 && d != only) continue;
                var main = directions[d];
                var host = hosts[d];
                float station = directionAt[d];
                float At(float s) => host == main ? s : ServiceCollectors.Along(host, main.Path.PointAt(s));
                // On a collector road its own ends are noses too: ramps keep an exit's (or entry's) spacing from them.
                bool both = design.Off[d] == ServiceForm.Both || design.On[d] == ServiceForm.Both;
                bool collectorBoth = design.Collectors && design.Off[d] == ServiceForm.Both && design.On[d] == ServiceForm.Both;
                float collectorGap = collectorBoth ? standards.SpacingOnRamp + 10f : standards.SpacingSame + 10f;
                float low = host == main ? 0f : collectorGap, high = host == main ? host.Path.Length : host.Path.Length - collectorGap;
                float2 heading = Plan.Direction(main.Path.AngleAt(station));
                // The crossroad's stations on this direction's right, and the crossroad side facing upstream.
                int outward = Plan.Cross(heading, crossPath.PointAt(middle + 30f) - centre) < 0f ? 1 : -1;
                float2 crossHeading = Plan.Direction(crossPath.AngleAt(middle));
                int upstreamSide = Plan.Cross(crossHeading, -heading) > 0f ? 1 : -1;
                // Diagonals' terminals sit tight by the highway or spread out (the design's choice), but never on the bridge:
                // where the crossroad is back down from its deck (a terminal near the deck holds the deck up to it, a raised
                // stub); loops reach out as far as they need.
                float bridgeEnd = rise / math.max(0.02f, crossroad.Grade);
                float first = near + bridgeEnd + (design.Spread ? standards.SpreadExtra : 0f), last = first + standards.TightTerminal;
                // A loop's terminal too is off the bridge (a loop hooking onto the deck was every parclo's flaw in review).
                float loopNear = near + bridgeEnd;
                float loopLast = collectorBoth
                    ? math.max(loopNear + 2f * standards.LoopRadius, near + 2.4f * standards.LoopRadius)
                    : math.max(near + 4f * standards.LoopRadius, loopNear) + standards.TightTerminal;
                // A loop that slips onto or off the crossroad runs beside it for its taper: the diagonals' junction may sit out past it.
                if (both) last = math.max(last, loopLast);
                // With collector roads and a full cloverleaf, the diagonals meet the crossroad outside the loops' outer bulge so
                // both exits and entries sweep cleanly round the loops on the ground with zero ramp-over-ramp bridges.
                if (design.Collectors)
                {
                    if (collectorBoth) first = math.max(first, loopNear + 2.8f * standards.LoopRadius);
                    last = math.max(last, first) + (collectorBoth ? 3f : 2f) * standards.TightTerminal;
                }
                if (divided)
                {
                    // Every junction keeps a junction's room from where the crossroad's halves part.
                    float room = (outward > 0 ? crossPath.Length - middle : middle) - Layout.StreetJunctionGap;
                    last = math.min(last, room);
                    loopLast = math.min(loopLast, room);
                    if (first > last) { layout.Failure = "main line: no room for the junctions before the divided crossroad parts"; return false; }
                }
                float from = math.min(middle + outward * first, middle + outward * last), to = math.max(middle + outward * first, middle + outward * last);
                float loopFrom = math.min(middle + outward * loopNear, middle + outward * loopLast), loopTo = math.max(middle + outward * loopNear, middle + outward * loopLast);
                float before = station - near, after = station + near;
                // On a collector road carrying both a diagonal and a loop on each half, place the two loops symmetrically
                // half a loop-weave either side of the crossroad so neither loop bulges out into the outer diagonals' path.
                float halfWeave = standards.SpacingLoops(false) * 0.5f + 4f;
                float loopEntryLow = collectorBoth ? math.max(low, At(before) - 2.6f * standards.LoopRadius) : low;
                float loopEntryHigh = collectorBoth ? math.min(At(before), At(station) - halfWeave) : At(before);
                float loopExitLow = collectorBoth ? math.max(At(after), At(station) + halfWeave) : At(after);
                float loopExitHigh = collectorBoth ? math.min(high, At(after) + 2.6f * standards.LoopRadius) : high;
                if (design.SinglePoint)
                {
                    float2 inward = -outward * crossHeading;
                    // The ramps come in close beside the highway and sweep into the single point at a shallow angle, not
                    // square across it (a 45-degree spoke made every ramp bulge out and turn back: beauty review, 28 November 2026).
                    float spoke = math.radians(SinglePointDegrees);
                    var off = Spec(standards, "the exit", Role.Diagonal, RampForm.Diagonal);
                    off.Start = Anchor.Exit(main.Id, 0f, before);
                    off.End = Anchor.At(single.Id, Plan.Angle(heading * math.cos(spoke) + inward * math.sin(spoke)));
                    var on = Spec(standards, "the entry", Role.Diagonal, RampForm.Diagonal);
                    on.Start = Anchor.At(single.Id, Plan.Angle(heading * math.cos(spoke) - inward * math.sin(spoke)));
                    on.End = Anchor.Entry(main.Id, after, main.Path.Length);
                    specs.Add(off);
                    specs.Add(on);
                    continue;
                }
                int diagonalShare = d * 2, loopShare = d * 2 + 1;
                bool diagonalPair = design.Off[d] != ServiceForm.Loop && design.On[d] != ServiceForm.Loop;
                // Two loops share a terminal when both meet the crossroad skewed (parclo AB, and a collector-road cloverleaf
                // where sharing keeps the two loops symmetric and leaves room on the crossroad for the outer diagonals).
                bool loopPair = (design.Off[d] == ServiceForm.Loop && design.On[d] == ServiceForm.Loop) || collectorBoth;
                // Loops first: they sit in the corners next to the highway, the diagonals outside them.
                if (design.On[d] != ServiceForm.Diagonal)
                {
                    var loop = Spec(standards, "the loop onto the highway", Role.Loop, RampForm.Loop);
                    // A loop only one direction uses slips off the crossroad (parclo A4); one both directions use (or a paired
                    // collector cloverleaf loop) meets it skewed at 60° so it hugs the quadrant inside the outer diagonals.
                    float approach = design.On[d] == ServiceForm.Both && !collectorBoth ? SlipApproach : 60f;
                    loop.Start = Anchor.Terminal(crossroad.Id, loopFrom, loopTo, upstreamSide, loopPair ? loopShare : -1, outward, approach);
                    loop.End = collectorBoth ? Anchor.Entry(host.Id, math.min(loopEntryLow, loopEntryHigh - 12f), loopEntryHigh) : Anchor.Entry(host.Id, low, At(before));
                    specs.Add(loop);
                }
                if (design.Off[d] != ServiceForm.Diagonal)
                {
                    var loop = Spec(standards, "the loop off the highway", Role.Loop, RampForm.Loop);
                    loop.Start = collectorBoth ? Anchor.Exit(host.Id, loopExitLow, math.max(loopExitHigh, loopExitLow + 12f)) : Anchor.Exit(host.Id, At(after), high);
                    float approach = design.Off[d] == ServiceForm.Both && !collectorBoth ? SlipApproach : 60f;
                    loop.End = loopPair ? Shared(layout, crossroad, loopShare, -upstreamSide, false, loopFrom, loopTo, outward, approach)
                        : Anchor.Terminal(crossroad.Id, loopFrom, loopTo, -upstreamSide, -1, outward, approach);
                    specs.Add(loop);
                }
                if (design.Off[d] != ServiceForm.Loop)
                {
                    var off = Spec(standards, "the exit", Role.Diagonal, RampForm.Diagonal);
                    float offTo = collectorBoth ? math.max(low + 24f, At(before) - standards.SpacingExitEntry) : At(before);
                    off.Start = Anchor.Exit(host.Id, low, offTo);
                    off.End = Anchor.Terminal(crossroad.Id, from, to, upstreamSide, diagonalPair ? diagonalShare : -1, outward, DiagonalApproach);
                    if (collectorBoth)
                    {
                        off.Radius = math.min(off.Radius, math.max(Standards.MinimumRadius(Role.Diagonal) * 1.1f, standards.LoopRadius * 1.25f));
                        off.CrossingCost = 2000f;
                        off.ClearOfLoops = true;
                        off.Candidates = 12;
                        off.ExtraTurn = math.PI * 1.05f;
                    }
                    specs.Add(off);
                }
                if (design.On[d] != ServiceForm.Loop)
                {
                    var on = Spec(standards, "the entry", Role.Diagonal, RampForm.Diagonal);
                    float onFrom = collectorBoth ? math.min(high - 24f, At(after) + standards.SpacingExitEntry) : At(after);
                    on.Start = diagonalPair ? Shared(layout, crossroad, diagonalShare, -upstreamSide, true, from, to, outward, DiagonalApproach)
                        : Anchor.Terminal(crossroad.Id, from, to, -upstreamSide, -1, outward, DiagonalApproach);
                    on.End = Anchor.Entry(host.Id, onFrom, high);
                    if (collectorBoth)
                    {
                        on.Radius = math.min(on.Radius, math.max(Standards.MinimumRadius(Role.Diagonal) * 1.1f, standards.LoopRadius * 1.25f));
                        on.CrossingCost = 2000f;
                        on.ClearOfLoops = true;
                        on.Candidates = 12;
                        on.ExtraTurn = math.PI * 1.05f;
                    }
                    specs.Add(on);
                }
            }
            // Placed in the order written: each direction's loops, then its diagonals; shared terminals after their first ramp.
            foreach (var spec in specs)
            {
                Resolve(layout, crossroad, spec.Start, true);
                Resolve(layout, crossroad, spec.End, false);
                if (layout.Place(spec) == null) return false;
            }
            return true;
        }

        /// <summary>
        /// How a loop only one direction uses meets the crossroad: skewed like a slip, but at a junction angle the game can
        /// shape (GameShapes; a 5° slip off a street makes a node longer than any piece beside it).
        /// </summary>
        internal const float SlipApproach = 50f;

        /// <summary>How far off the highway's line a single point's ramps run into it, degrees.</summary>
        internal const float SinglePointDegrees = 32f;

        /// <summary>
        /// How a diagonal meets the crossroad: square on. (65° the other way, 115° here, took the S out of some diamond ramps
        /// but pinched each pair into a cusp at its junction and lost the shallow-angle sites: a beauty review and the sweep,
        /// 28 November 2026.) Past 90° a terminal's lean flips (Layout.Poses).
        /// </summary>
        internal const float DiagonalApproach = 90f;

        private static RampSpec Spec(Standards standards, string name, Role role, RampForm form) =>
            new RampSpec { Name = name, Role = role, Form = form, Radius = standards.Radius(role) };

        /// <summary>A terminal that a ramp on the other side of the crossroad already made, or a new one if it isn't there yet.</summary>
        private static Anchor Shared(Layout layout, Strand crossroad, int share, int side, bool leaving, float from, float to, int outward, float approach = 90f)
        {
            return Anchor.Terminal(crossroad.Id, from, to, side, share, outward, approach);
        }

        /// <summary>Turns a shared-terminal anchor into its node once the first ramp has placed it.</summary>
        internal static void Resolve(Layout layout, Strand crossroad, Anchor anchor, bool start)
        {
            if (anchor.Kind != AnchorKind.Terminal || anchor.Share < 0 || !layout.ShareNodes.TryGetValue(anchor.Share, out int node)) return;
            float2 road = Plan.Direction(crossroad.Path.AngleAt(layout.Nodes[node].HostStation));
            float2 outward = road * anchor.Outward, side = Plan.Left(road) * anchor.Side;
            float theta = math.radians(anchor.Approach);
            anchor.Kind = AnchorKind.Node;
            anchor.Node = node;
            anchor.Angle = Plan.Angle(start ? outward * math.cos(theta) + side * math.sin(theta) : -outward * math.cos(theta) - side * math.sin(theta));
        }

        /// <summary>Where one road's path crosses another's: stations on each.</summary>
        internal static bool Crossing(Strand a, Strand b, out float stationA, out float stationB)
        {
            stationA = stationB = 0f;
            for (int i = 0; i + 1 < a.Points.Length; i++)
                for (int j = 0; j + 1 < b.Points.Length; j++)
                    if (Plan.Intersect(a.Points[i], a.Points[i + 1], b.Points[j], b.Points[j + 1], out float alongA, out float alongB))
                    {
                        stationA = math.lerp(a.Stations[i], a.Stations[i + 1], alongA);
                        stationB = math.lerp(b.Stations[j], b.Stations[j + 1], alongB);
                        return true;
                    }
            return false;
        }
    }
}
