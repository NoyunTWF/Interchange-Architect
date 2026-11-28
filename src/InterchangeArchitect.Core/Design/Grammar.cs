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

        public string Key;

        public string MakeKey()
        {
            var text = new StringBuilder();
            if (Kind == SiteKind.Service4)
            {
                text.Append("Service ").Append(SinglePoint ? "single-point" : Spread ? "spread" : "tight");
                for (int d = 0; d < 2; d++) text.Append(" | d").Append(d).Append(" off ").Append(Off[d]).Append(" on ").Append(On[d]);
            }
            else
            {
                text.Append(Kind == SiteKind.Service3 ? "Service3" : "System3");
                text.Append(MainA < 0 ? " Y" : string.Format(CultureInfo.InvariantCulture, " main {0}-{1} stem {2}", MainA, MainB, Stem));
                foreach (var movement in Movements)
                    if (!movement.Through) text.Append(" | ").Append(movement.From).Append('>').Append(movement.To).Append(' ').Append(movement.Form);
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
            }
            foreach (var design in designs) design.MakeKey();
            return designs;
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
                        else if (turn >= LoopMinimumDegrees && turn <= LoopMaximumDegrees) options.Add(new[] { RampForm.Loop, RampForm.SemiDirect });
                        else options.Add(new[] { RampForm.SemiDirect });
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
            if (site.Kind == SiteKind.System3)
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
        }

        // ── building a design's layout ──

        /// <summary>Builds the layout of a design, or returns it with <see cref="Layout.Failure"/> set.</summary>
        public static Layout Build(Site site, Design design)
        {
            Layout last = null;
            // The stems' trunks run a little further each try, until the ramps find room.
            for (int extension = 0; extension < 3; extension++)
            {
                var layout = new Layout(site);
                bool done = design.Kind == SiteKind.Service4 ? BuildService(layout, design) : design.MainA < 0 ? BuildY(layout, design, extension) : BuildThreeLegs(layout, design, extension);
                if (done) return layout;
                last = layout;
                if (design.Kind == SiteKind.Service4 || layout.Failure == null || layout.Failure.StartsWith("main")) break;
            }
            return last;
        }

        private static Strand Mainline(Layout layout, Carriageway from, Carriageway to, int corridor)
        {
            var standards = layout.Standards;
            var path = layout.Through(from, to, Role.Mainline, standards.MainlineRadius, Standards.MinimumRadius(Role.Mainline) * 0.5f);
            if (path == null) return null;
            var strand = layout.AddStrand(Role.Mainline, path, layout.EndNode(from), layout.EndNode(to), from.Lanes, OneWayWidth(from), CarriagePrefab(from), corridor);
            strand.EndPrefab = CarriagePrefab(to);
            strand.SplitStart = from.Approach?.Length ?? 0f;
            strand.SplitEnd = to.Approach?.Length ?? 0f;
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

        private static float OneWayWidth(Carriageway carriage) => Standards.OneWayWidth(carriage.Lanes);

        private static string CarriagePrefab(Carriageway carriage) => carriage.Approach != null ? Layout.OneWayPrefab(carriage.Lanes) : carriage.Prefab;

        /// <summary>
        /// A stem's trunks: the inbound road runs on from the gap to its fork (narrowing to two lanes, one lane at a time, so
        /// the fork splits cleanly into two one-lane ramps), and the outbound road starts at the merge of two ramps.
        /// </summary>
        private static bool Trunks(Layout layout, Leg leg, int extension, int corridor, out LayoutNode fork, out LayoutNode join)
        {
            var standards = layout.Standards;
            fork = join = null;
            float spacing = standards.LaneChangeSpacing, step = math.lerp(40f, 100f, standards.Size);
            float minimum = Standards.MinimumPiece(Standards.OneWayWidth(math.max(leg.In.Lanes, leg.Out.Lanes))) + 2f;
            // Inbound.
            // ponytail: every ramp is one lane, so a wide stem drops lanes before its fork (scored as lane changes); multi-lane
            // connectors with auxiliary lanes are the upgrade when wide highways need the capacity.
            int drops = math.max(0, leg.In.Lanes - 2);
            float reach = math.max(minimum, drops * spacing + 20f) + extension * step;
            var inPath = (leg.In.Approach != null ? Path.From(leg.In.Node, leg.In.Approach.StartAngle).Then(leg.In.Approach) : Path.From(leg.In.Point, leg.In.Angle)).Line(reach);
            fork = layout.AddNode(NodeKind.Fork, inPath.EndPoint);
            var trunkIn = layout.AddStrand(Role.Trunk, inPath, layout.EndNode(leg.In), fork.Id, leg.In.Lanes, OneWayWidth(leg.In), CarriagePrefab(leg.In), corridor);
            trunkIn.SplitStart = leg.In.Approach?.Length ?? 0f;
            for (int drop = 1; drop <= drops; drop++)
            {
                float station = inPath.Length - (drops - drop + 1) * spacing;
                if (station < trunkIn.SplitStart + minimum) { layout.Failure = "stem: no room for its lanes to narrow"; return false; }
                trunkIn.LaneChanges.Add((station, leg.In.Lanes - drop));
                layout.AddNode(NodeKind.LaneChange, inPath.PointAt(station), trunkIn.Id, station);
            }
            // Outbound.
            int adds = math.max(0, leg.Out.Lanes - 2);
            reach = math.max(minimum, adds * spacing + 20f) + extension * step;
            float2 joinPoint = leg.Out.Point - Plan.Direction(leg.Out.Angle) * reach;
            var outPath = Path.From(joinPoint, leg.Out.Angle).Line(reach);
            if (leg.Out.Approach != null) outPath.Then(leg.Out.Approach);
            join = layout.AddNode(NodeKind.Join, joinPoint);
            var trunkOut = layout.AddStrand(Role.Trunk, outPath, join.Id, layout.EndNode(leg.Out), math.min(2, leg.Out.Lanes), OneWayWidth(leg.Out), CarriagePrefab(leg.Out), corridor);
            trunkOut.SplitEnd = leg.Out.Approach?.Length ?? 0f;
            for (int add = 1; add <= adds; add++)
            {
                float station = add * spacing;
                trunkOut.LaneChanges.Add((station, 2 + add));
                layout.AddNode(NodeKind.LaneChange, outPath.PointAt(station), trunkOut.Id, station);
            }
            return true;
        }

        private static bool BuildThreeLegs(Layout layout, Design design, int extension)
        {
            var site = layout.Site;
            var standards = layout.Standards;
            Leg a = site.Legs[design.MainA], b = site.Legs[design.MainB], c = site.Legs[design.Stem];
            var ab = Mainline(layout, a.In, b.Out, 0);
            var ba = Mainline(layout, b.In, a.Out, 0);
            if (ab == null || ba == null) { layout.Failure = "main line: the two roads don't line up for a through road"; return false; }
            if (!Trunks(layout, c, extension, 1, out var fork, out var join)) return false;
            Strand Main(int from) => from == design.MainA ? ab : ba;
            Strand MainInto(int to) => to == design.MainB ? ab : ba;

            var specs = new List<RampSpec>();
            var forkSides = BranchSides(site, design, c.Index, true);
            var joinSides = BranchSides(site, design, c.Index, false);
            foreach (var movement in design.Movements)
            {
                if (movement.Through) continue;
                var spec = new RampSpec { Form = movement.Form, Movement = design.Movements.IndexOf(movement), Name = Name(site, movement) };
                spec.Role = movement.Form == RampForm.Loop ? Role.Loop : movement.Form == RampForm.SemiDirect ? Role.SemiDirect : Role.Direct;
                spec.Radius = standards.Radius(spec.Role);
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
            for (int leg = 0; leg < 3; leg++)
                if (!Trunks(layout, site.Legs[leg], extension, 1 + leg, out forks[leg], out joins[leg])) return false;
            var specs = new List<RampSpec>();
            for (int leg = 0; leg < 3; leg++)
            {
                var forkSides = BranchSides(site, design, leg, true);
                var joinSides = BranchSides(site, design, leg, false);
                foreach (var movement in design.Movements)
                {
                    if (movement.From == leg)
                    {
                        var spec = new RampSpec { Form = RampForm.Direct, Role = Role.Direct, Radius = standards.ConnectorRadius, Movement = design.Movements.IndexOf(movement), Name = Name(site, movement) };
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

        /// <summary>Places ramps right turns first, then loops, then flyovers: flyovers find their way round what is already there.</summary>
        private static bool PlaceAll(Layout layout, List<RampSpec> specs)
        {
            int Order(RampSpec spec) => spec.Form == RampForm.Loop ? 1 : spec.Form == RampForm.SemiDirect || (spec.Start.Kind == AnchorKind.Branch && spec.Start.Straight) ? 2 : 0;
            var ordered = new List<(int Order, int Index, RampSpec Spec)>();
            for (int i = 0; i < specs.Count; i++) ordered.Add((Order(specs[i]), i, specs[i]));
            ordered.Sort((x, y) => x.Order != y.Order ? x.Order.CompareTo(y.Order) : x.Index.CompareTo(y.Index));
            foreach (var (_, _, spec) in ordered)
                if (layout.Place(spec) == null) return false;
            return true;
        }

        private static string Name(Site site, DesignMovement movement) =>
            string.Format(CultureInfo.InvariantCulture, "the ramp from road {0} to road {1}", movement.From + 1, movement.To + 1);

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
            System.Threading.Tasks.Parallel.For(0, keys.Count, new System.Threading.Tasks.ParallelOptions { CancellationToken = cancel }, index =>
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

        private static bool BuildService(Layout layout, Design design) => BuildService(layout, design, layout.Site.Parts, -1);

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
            var crossPath = layout.Through(r0.In, r1.Out, Role.Crossroad, standards.CrossroadRadius, Standards.MinimumRadius(Role.Crossroad));
            if (crossPath == null) { layout.Failure = "main line: the roads don't line up for a crossroad"; return false; }
            var end0 = site.Request.Ends[r0.In.End];
            var crossroad = layout.AddStrand(Role.Crossroad, crossPath, layout.EndNode(r0.In), layout.EndNode(r1.Out),
                r0.In.Lanes + r0.Out.Lanes, end0.Width > 0f ? end0.Width : 8f + 4f * (r0.In.Lanes + r0.Out.Lanes - 2), r0.Prefab, 1);
            crossroad.EndPrefab = r1.Prefab;
            crossroad.TwoWay = true;
            crossroad.Grade = standards.Grade(Role.Crossroad);

            // Where the crossroad crosses each carriageway.
            var crossAt = new float[2];
            var directionAt = new float[2];
            for (int d = 0; d < 2; d++)
                if (!Crossing(crossroad, directions[d], out crossAt[d], out directionAt[d])) { layout.Failure = "main line: the crossroad doesn't cross the highway inside the area"; return false; }
            float middle = (crossAt[0] + crossAt[1]) * 0.5f;
            float2 centre = crossPath.PointAt(middle);
            float highwayWidth = math.max(directions[0].Width, directions[1].Width);
            float near = Standards.CarriagewayGap(highwayWidth) * 0.5f + highwayWidth * 0.5f + 12f;

            layout.BaseNodes = layout.Nodes.Count;
            if (parts != null && !design.SinglePoint)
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

            var specs = new List<RampSpec>();
            for (int d = 0; d < 2; d++)
            {
                if (only >= 0 && d != only) continue;
                var main = directions[d];
                float station = directionAt[d];
                float2 heading = Plan.Direction(main.Path.AngleAt(station));
                // The crossroad's stations on this direction's right, and the crossroad side facing upstream.
                int outward = Plan.Cross(heading, crossPath.PointAt(middle + 30f) - centre) < 0f ? 1 : -1;
                float2 crossHeading = Plan.Direction(crossPath.AngleAt(middle));
                int upstreamSide = Plan.Cross(crossHeading, -heading) > 0f ? 1 : -1;
                // Diagonals' terminals sit tight by the highway or spread out (the design's choice); loops reach out as far as they need.
                float first = near + (design.Spread ? standards.SpreadExtra : 0f), last = first + standards.TightTerminal;
                float from = math.min(middle + outward * first, middle + outward * last), to = math.max(middle + outward * first, middle + outward * last);
                float loopLast = near + 4f * standards.LoopRadius + standards.TightTerminal;
                float loopFrom = math.min(middle + outward * near, middle + outward * loopLast), loopTo = math.max(middle + outward * near, middle + outward * loopLast);
                float before = station - near, after = station + near;
                if (design.SinglePoint)
                {
                    float2 inward = -outward * crossHeading;
                    var off = Spec(standards, "the exit", Role.Diagonal, RampForm.Diagonal);
                    off.Start = Anchor.Exit(main.Id, 0f, before);
                    off.End = Anchor.At(single.Id, Plan.Angle(math.normalize(heading + inward)));
                    var on = Spec(standards, "the entry", Role.Diagonal, RampForm.Diagonal);
                    on.Start = Anchor.At(single.Id, Plan.Angle(math.normalize(heading - inward)));
                    on.End = Anchor.Entry(main.Id, after, main.Path.Length);
                    specs.Add(off);
                    specs.Add(on);
                    continue;
                }
                int diagonalShare = d * 2, loopShare = d * 2 + 1;
                bool diagonalPair = design.Off[d] != ServiceForm.Loop && design.On[d] != ServiceForm.Loop;
                bool loopPair = design.Off[d] != ServiceForm.Diagonal && design.On[d] != ServiceForm.Diagonal;
                // Loops first: they sit in the corners next to the highway, the diagonals outside them.
                if (design.On[d] != ServiceForm.Diagonal)
                {
                    var loop = Spec(standards, "the loop onto the highway", Role.Loop, RampForm.Loop);
                    loop.Start = Anchor.Terminal(crossroad.Id, loopFrom, loopTo, upstreamSide, loopPair ? loopShare : -1);
                    loop.End = Anchor.Entry(main.Id, 0f, before);
                    specs.Add(loop);
                }
                if (design.Off[d] != ServiceForm.Diagonal)
                {
                    var loop = Spec(standards, "the loop off the highway", Role.Loop, RampForm.Loop);
                    loop.Start = Anchor.Exit(main.Id, after, main.Path.Length);
                    loop.End = loopPair ? Shared(layout, crossroad, loopShare, -upstreamSide, false, loopFrom, loopTo) : Anchor.Terminal(crossroad.Id, loopFrom, loopTo, -upstreamSide);
                    specs.Add(loop);
                }
                if (design.Off[d] != ServiceForm.Loop)
                {
                    var off = Spec(standards, "the exit", Role.Diagonal, RampForm.Diagonal);
                    off.Start = Anchor.Exit(main.Id, 0f, before);
                    off.End = Anchor.Terminal(crossroad.Id, from, to, upstreamSide, diagonalPair ? diagonalShare : -1);
                    specs.Add(off);
                }
                if (design.On[d] != ServiceForm.Loop)
                {
                    var on = Spec(standards, "the entry", Role.Diagonal, RampForm.Diagonal);
                    on.Start = diagonalPair ? Shared(layout, crossroad, diagonalShare, -upstreamSide, true, from, to) : Anchor.Terminal(crossroad.Id, from, to, -upstreamSide);
                    on.End = Anchor.Entry(main.Id, after, main.Path.Length);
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

        private static RampSpec Spec(Standards standards, string name, Role role, RampForm form) =>
            new RampSpec { Name = name, Role = role, Form = form, Radius = standards.Radius(role) };

        /// <summary>A terminal that a ramp on the other side of the crossroad already made, or a new one if it isn't there yet.</summary>
        private static Anchor Shared(Layout layout, Strand crossroad, int share, int side, bool leaving, float from, float to)
        {
            return Anchor.Terminal(crossroad.Id, from, to, side, share);
        }

        /// <summary>Turns a shared-terminal anchor into its node once the first ramp has placed it.</summary>
        private static void Resolve(Layout layout, Strand crossroad, Anchor anchor, bool start)
        {
            if (anchor.Kind != AnchorKind.Terminal || anchor.Share < 0 || !layout.ShareNodes.TryGetValue(anchor.Share, out int node)) return;
            float heading = crossroad.Path.AngleAt(layout.Nodes[node].HostStation);
            anchor.Kind = AnchorKind.Node;
            anchor.Node = node;
            anchor.Angle = start ? heading + anchor.Side * math.PI * 0.5f : heading - anchor.Side * math.PI * 0.5f;
        }

        /// <summary>Where one road's path crosses another's: stations on each.</summary>
        private static bool Crossing(Strand a, Strand b, out float stationA, out float stationB)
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
