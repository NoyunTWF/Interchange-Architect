// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>
    /// How a track or path gets under a road: the road lifts over it (Lift); or it drops under the road (Tunnel): a path into an
    /// underpass deep enough to leave the road and its ground as they are (or a cutting where the ground is shaped), a track
    /// under a highway as deep as its grade allows, in a tunnel where it gets deep enough and elsewhere in a cutting the road
    /// bridges, lifting by what the cutting falls short of the clearance.
    /// </summary>
    internal enum UnderMode { Lift, Tunnel }

    /// <summary>Two roads crossing in plan: where along each, how squarely, and which goes over.</summary>
    internal sealed class Crossing
    {
        public int A, B;
        public float StationA, StationB;
        public float Sine;
        public int Decision = -1;
        /// <summary>The upper deck of an approach braid whose fork and merge are built at different heights.</summary>
        public bool? DesignedOrder;

        /// <summary>An existing road the plan may only pass over.</summary>
        public SiteObstacle Fixed;
        public float FixedHeight;

        public bool AOver;
        public int Over => AOver ? A : B;
        public int Under => AOver ? B : A;
        public float OverStation => AOver ? StationA : StationB;
        public float UnderStation => AOver ? StationB : StationA;

        /// <summary>Half the length along the upper road whose deck lies over the lower road's whole width (GAME-FACTS 2), plus 0.5 m.</summary>
        public float HalfSpan(Strand over, float underHalfWidth) =>
            (underHalfWidth + 0.5f) / Sine + (0.5f * over.WidthAt(over.Id == A ? StationA : StationB) + 0.5f) * math.sqrt(math.max(0f, 1f - Sine * Sine)) / Sine;

        /// <summary>Half the length along the upper road where no node may stand: its pillar would be on the road below (GAME-FACTS 5).</summary>
        public float PillarSpan(float underHalfWidth, float overWidth = 0f) =>
            // The lower deck as the rule sees it (half a metre wider when raised), so the two never disagree by a hair.
            (GameShapes.PillarNeed(underHalfWidth + 0.5f, overWidth + 1f, new float2(1f, 0f), new float2(math.sqrt(math.max(0f, 1f - Sine * Sine)), Sine)) + 1f) / Sine;

        /// <summary>
        /// Half the stretch held at the crossing's height: the deck over the road and the no-node zone round it. The piece over
        /// the crossing ends at its edges, both ends at full height, so the straight line the game draws between them clears
        /// the road too (GAME-FACTS 3).
        /// </summary>
        public float Span(Strand over, float underHalfWidth)
        {
            float span = math.max(HalfSpan(over, underHalfWidth), PillarSpan(underHalfWidth, over.WidthAt(OverStation)));
            // A street interchange's roundabout curves away from the street under it: by its span's edge the deck has turned, and
            // the cap of the pillar there reaches back towards the street (GameRules: a 16 m cap's corners over a road below).
            if (over.Role == Role.Ring && over.Tier > 0 && over.DesignRadius > 1f)
                span += (over.HalfWidth * math.sin(span / over.DesignRadius) + 1.5f) / Sine;
            return span;
        }

        /// <summary>
        /// The road below is a track or path that drops under the one above, which keeps its own height: a track under a highway
        /// road, a path under any road. A street or main road crossing a railway lifts over it or goes under its bridge, as a
        /// local road over a railway does.
        /// </summary>
        public bool Dips(Layout layout)
        {
            if (Fixed != null || layout.Under == UnderMode.Lift) return false;
            var under = layout.Strands[Under].Class;
            return Modes.FamilyOf(under) == Family.Walk || (Modes.FamilyOf(under) == Family.Rail && layout.Strands[Over].Class == LegClass.Highway);
        }

        /// <summary>
        /// A dip where a track doesn't reach a tunnel's depth: it lies in a cutting, and the road over it bridges it, lifting by what
        /// the cutting falls short of the clearance (as a line and a road share a crossing on a hillside).
        /// </summary>
        public bool Shares(Layout layout) => Dips(layout) && Modes.FamilyOf(layout.Strands[Under].Class) == Family.Rail && !Levels.InTunnel(layout, this);
    }

    /// <summary>
    /// The vertical design (PRD FR-9): find every crossing in plan, decide which road goes over (one decision per pair of
    /// corridors, tried exhaustively up to 2^8 as the lapsed patent CN103593491B does, greedily above), and solve every road's
    /// profile within its grade so each crossing has its clearance.
    ///
    /// A profile is the ground as nearly as the grade allows, lifted where a crossing needs it: each crossing's required
    /// height casts a cone falling away at the grade, each pinned end a cone either way, and the road keeps to the ground
    /// clamped between the highest lower cone and the lowest upper cone. If they cross, the road can't make it.
    /// </summary>
    internal static class Levels
    {
        private const int ExhaustiveDecisions = 8;

        /// <summary>The road whose profile last failed to fit on this thread (a network leaves out its link).</summary>
        [ThreadStatic] internal static int FailedStrand;

        /// <summary>Tests' window into profiles that didn't fit (filled only while <see cref="Layout.Diagnose"/> is on).</summary>
        internal static readonly List<string> Failures = new List<string>();

        public static List<Crossing> Find(Layout layout)
        {
            var crossings = new List<Crossing>();
            var strands = layout.Strands;
            var buckets = new SpatialBuckets<(int Strand, int Segment)>(32f);
            foreach (var strand in strands)
                for (int segment = 0; segment + 1 < strand.Points.Length; segment++)
                    buckets.Add(math.min(strand.Points[segment], strand.Points[segment + 1]), math.max(strand.Points[segment], strand.Points[segment + 1]), (strand.Id, segment));
            var near = new List<(int, int)>();
            var seen = new HashSet<long>();
            foreach (var a in strands)
                for (int i = 0; i + 1 < a.Points.Length; i++)
                {
                    near.Clear();
                    buckets.Within((a.Points[i] + a.Points[i + 1]) * 0.5f, Layout.Step, near);
                    foreach (var (other, j) in near)
                    {
                        if (other < a.Id || (other == a.Id && j <= i + 1)) continue;
                        if (!seen.Add(((long)a.Id << 48) ^ ((long)i << 32) ^ ((long)other << 16) ^ j)) continue;
                        var b = strands[other];
                        if (!Plan.Intersect(a.Points[i], a.Points[i + 1], b.Points[j], b.Points[j + 1], out float alongA, out float alongB)) continue;
                        float stationA = math.lerp(a.Stations[i], a.Stations[i + 1], alongA), stationB = math.lerp(b.Stations[j], b.Stations[j + 1], alongB);
                        if (AtSharedNode(layout, a, stationA, b, stationB)) continue;
                        float sine = math.abs(Plan.Cross(math.normalizesafe(a.Points[i + 1] - a.Points[i]), math.normalizesafe(b.Points[j + 1] - b.Points[j])));
                        // One crossing, however many sample segments it touches.
                        bool duplicate = false;
                        foreach (var existing in crossings)
                            if (existing.A == a.Id && existing.B == b.Id && math.abs(existing.StationA - stationA) < 8f && math.abs(existing.StationB - stationB) < 8f) { duplicate = true; break; }
                        if (duplicate) continue;
                        crossings.Add(new Crossing { A = a.Id, B = b.Id, StationA = stationA, StationB = stationB, Sine = math.max(0.05f, sine) });
                    }
                }
            // Existing roads nearby are always below.
            foreach (var road in layout.Site.Obstacles)
            {
                if (road.Kind != ObstacleKind.Road && road.Kind != ObstacleKind.Rail) continue;
                foreach (var a in strands)
                    for (int i = 0; i + 1 < a.Points.Length; i++)
                        for (int j = 0; j + 1 < road.Points.Length; j++)
                            if (Plan.Intersect(a.Points[i], a.Points[i + 1], road.Points[j], road.Points[j + 1], out float alongA, out float alongB))
                            {
                                float sine = math.abs(Plan.Cross(math.normalizesafe(a.Points[i + 1] - a.Points[i]), math.normalizesafe(road.Points[j + 1] - road.Points[j])));
                                crossings.Add(new Crossing
                                {
                                    A = a.Id, B = -1, StationA = math.lerp(a.Stations[i], a.Stations[i + 1], alongA), Sine = math.max(0.05f, sine),
                                    Fixed = road, FixedHeight = math.lerp(road.Heights[j], road.Heights[j + 1], alongB), AOver = true,
                                });
                            }
            }
            return crossings;
        }

        /// <summary>
        /// Roads sharing a node touch there by design; that one point is not a crossing. Anywhere else they cross, even close
        /// to the node (a ramp curling back over the road it left), they need the full gap.
        /// </summary>
        private static bool AtSharedNode(Layout layout, Strand a, float stationA, Strand b, float stationB)
        {
            // A closed road (a ring) meets itself where it closes: its two ends are one point, not a crossing.
            if (a.Id == b.Id)
            {
                float apart = math.abs(stationA - stationB);
                if (a.StartNode == a.EndNode) apart = math.min(apart, a.Path.Length - apart);
                return apart < 30f;
            }
            float2 point = a.Path.PointAt(stationA);
            foreach (var node in layout.Nodes)
                if (a.Touches(node.Id) && b.Touches(node.Id) && math.distance(node.Position, point) < 3f) return true;
            return false;
        }

        /// <summary>
        /// Chooses which road goes over at each crossing and solves the profiles; false when no choice lets every road keep
        /// its grade. Writes the heights into the strands.
        /// </summary>
        public static bool Solve(Layout layout, List<Crossing> crossings, Weights weights, out string failure)
        {
            failure = null;
            var strands = layout.Strands;
            foreach (var strand in strands)
            {
                strand.Original = new float[strand.Points.Length];
                for (int k = 0; k < strand.Points.Length; k++) strand.Original[k] = layout.Site.Ground(strand.Points[k]);
                strand.Heights = new float[strand.Points.Length];
            }
            // One decision per pair of corridors (or one corridor crossing itself).
            var decisions = new Dictionary<long, int>();
            foreach (var crossing in crossings)
            {
                // Afresh each time: what is settled depends on the under-crossing mode, which a network changes between solves.
                crossing.Decision = -1;
                if (crossing.Fixed != null || crossing.DesignedOrder.HasValue || Settled(strands[crossing.A], strands[crossing.B], layout.Under, out _)) continue;
                int p = strands[crossing.A].Corridor, q = strands[crossing.B].Corridor;
                long key = ((long)math.min(p, q) << 32) | (uint)math.max(p, q);
                if (!decisions.TryGetValue(key, out int decision)) decisions[key] = decision = decisions.Count;
                crossing.Decision = decision;
            }
            int count = decisions.Count;
            bool[] best = null;
            float bestCost = float.MaxValue;
            string lastFailure = "the ramps can't climb over each other within their grades";
            void Try(bool[] choice)
            {
                layout.Site.Request.LargeSearch?.Spend();
                Orient(layout, crossings, choice);
                if (!Profiles(layout, crossings, null, out string why)) { lastFailure = why ?? lastFailure; return; }
                float cost = VerticalCost(layout, crossings, weights);
                if (cost < bestCost - 1e-4f) { bestCost = cost; best = (bool[])choice.Clone(); }
            }
            if (count <= ExhaustiveDecisions)
            {
                for (int mask = 0; mask < (1 << count); mask++)
                {
                    var choice = new bool[count];
                    for (int bit = 0; bit < count; bit++) choice[bit] = (mask & (1 << bit)) != 0;
                    Try(choice);
                }
            }
            else
            {
                // ponytail: greedy flips above 2^8 (0.4's 4-leg stacks); a branch and bound if they leave good designs behind.
                var choice = new bool[count];
                Try(choice);
                // No start that fits: walk from it, each step flipping a decision of the road that failed (the one flipped
                // least so far, ties to the lowest), until the profiles fit (a min-conflicts repair; many-leg designs need it).
                if (best == null)
                {
                    var flips = new int[count];
                    for (int step = 0; step < 2 * count && best == null; step++)
                    {
                        int failed = FailedStrand, pick = -1;
                        foreach (var crossing in crossings)
                        {
                            int d = crossing.Decision;
                            if (d < 0 || (crossing.A != failed && crossing.B != failed)) continue;
                            if (pick < 0 || flips[d] < flips[pick] || (flips[d] == flips[pick] && d < pick)) pick = d;
                        }
                        if (pick < 0) break;
                        flips[pick]++;
                        choice[pick] = !choice[pick];
                        Try(choice);
                    }
                    if (best != null) choice = (bool[])best.Clone();
                }
                // ponytail: one pass of improving flips for many decisions (each flip solves every profile again).
                for (int pass = 0; pass < (count > 16 ? 1 : 2); pass++)
                    for (int bit = 0; bit < count; bit++)
                    {
                        choice[bit] = !choice[bit];
                        float before = bestCost;
                        Try(choice);
                        if (!(bestCost < before)) choice[bit] = !choice[bit];
                        else choice = (bool[])best.Clone();
                    }
            }
            if (best == null) { failure = lastFailure; return false; }
            Orient(layout, crossings, best);
            Profiles(layout, crossings, null, out _);
            return true;
        }

        /// <summary>
        /// Smoothed, the profiles of a chosen design are polished on the arrangement and grades its search settled (the search
        /// itself solves them as laid, so smoothing never changes which design wins or how steep it climbs): crests over the
        /// decks rounded, the city road's grade carried on from each open end, a fork's branches level along their taper. All
        /// at once where every road still fits, else road by road, each kept only where every road still fits: polishing one
        /// road can lift another over it, and a steeper grade is worse than a corner.
        /// </summary>
        /// <summary>The profiles back as the search solved them (a polish undone).</summary>
        public static void Unpolish(Layout layout, List<Crossing> crossings)
        {
            Profiles(layout, crossings, null, out _);
            MarkBridges(layout, crossings);
        }

        public static void Polish(Layout layout, List<Crossing> crossings)
        {
            if (layout.Site.Request.Rough) return;
            var candidates = new List<int>();
            foreach (var strand in layout.Strands)
            {
                var first = layout.Nodes[strand.StartNode];
                var last = layout.Nodes[strand.EndNode];
                bool over = crossings.Exists(crossing => crossing.Over == strand.Id);
                bool open = first.Kind == NodeKind.OpenEnd || last.Kind == NodeKind.OpenEnd;
                bool branch = first.Kind == NodeKind.Fork || last.Kind == NodeKind.Join;
                if (over || open || branch) candidates.Add(strand.Id);
            }
            if (candidates.Count == 0) return;
            var polished = new HashSet<int>(candidates);
            if (!Profiles(layout, crossings, polished, out _))
            {
                polished.Clear();
                foreach (int id in candidates)
                {
                    polished.Add(id);
                    if (!Profiles(layout, crossings, polished, out _)) polished.Remove(id);
                }
                Profiles(layout, crossings, polished, out _);
            }
            MarkBridges(layout, crossings);
        }

        /// <summary>Applies a choice: decision false puts the higher corridor id over (ramps over trunks over main lines).</summary>
        /// <summary>
        /// A through highway keeps its level (TevBenji, 27 November 2026: ramps fly over the main line, the main line doesn't lift
        /// onto bridges for them); only two through roads, or a highway and its crossroad, choose which goes over.
        /// </summary>
        private static bool Settled(Strand a, Strand b, UnderMode under, out bool aOver)
        {
            // A street interchange's design says which of its through roads and roundabout goes over (StreetDesigns); a slip
            // road crossing one of them goes over it, as a ramp over a main line.
            if (a.Tier != 0 || b.Tier != 0)
            {
                if (a.Tier != 0 && b.Tier != 0 && a.Tier != b.Tier) { aOver = a.Tier > b.Tier; return true; }
                if (a.Tier == 0 || b.Tier == 0) { aOver = a.Tier == 0; return true; }
            }
            // A main line keeps its level for a street or a path too: they go over it (a path over it is a footbridge).
            bool aMain = a.Role == Role.Mainline || a.Role == Role.Collector, bMain = b.Role == Role.Mainline || b.Role == Role.Collector;
            // And for a track: the track drops under it (a cutting or a tunnel); the main line doesn't lift onto a bridge for a
            // railway (the 28 November beauty review: the main road lifted to 16 m).
            // As a last resort (Lift) the cost decides, as for any other road: on land as steep as a railway's grade the main
            // line may have to bridge it.
            if (aMain && b.Role == Role.Track && under != UnderMode.Lift) { aOver = true; return true; }
            if (bMain && a.Role == Role.Track && under != UnderMode.Lift) { aOver = false; return true; }
            // In a tunnel it passes under every highway road, the ramps too: one deep line under the whole structure.
            if (under == UnderMode.Tunnel && b.Role == Role.Track && a.Class == LegClass.Highway) { aOver = true; return true; }
            if (under == UnderMode.Tunnel && a.Role == Role.Track && b.Class == LegClass.Highway) { aOver = false; return true; }
            // A path whose footbridge didn't fit over the highways drops under them in an underpass instead.
            if (under == UnderMode.Tunnel && b.Role == Role.Path && b.Underpass && a.Class == LegClass.Highway) { aOver = true; return true; }
            if (under == UnderMode.Tunnel && a.Role == Role.Path && a.Underpass && b.Class == LegClass.Highway) { aOver = false; return true; }
            // The crossroad goes over the highway too: the highway stays on the land, the crossroad bridges it (TevBenji's
            // feedback on a ten-end network, 28 November 2026: "the main road bridging straight over the middle").
            if (aMain && b.Role == Role.Crossroad) { aOver = false; return true; }
            if (bMain && a.Role == Role.Crossroad) { aOver = true; return true; }
            if (aMain && (b.Role == Role.Street || b.Role == Role.Path || b.Role == Role.Ring)) { aOver = false; return true; }
            if (bMain && (a.Role == Role.Street || a.Role == Role.Path || a.Role == Role.Ring)) { aOver = true; return true; }
            // Tracks, streets and paths anywhere else: whichever the cost prefers (a track climbs far at its grade, so it
            // mostly stays down).
            if (IsNetwork(a.Role) || IsNetwork(b.Role)) { aOver = false; return false; }
            // A collector road runs beside its main line, at its level.
            bool aThrough = a.Role == Role.Mainline || a.Role == Role.Crossroad || a.Role == Role.Collector;
            bool bThrough = b.Role == Role.Mainline || b.Role == Role.Crossroad || b.Role == Role.Collector;
            // A ramp running parallel beside its target highway through the central crossing shares that highway's corridor
            // (corridor < 100): against the other highway it takes the same over/under choice so both stay on two levels.
            if (aThrough != bThrough && a.Corridor != b.Corridor && a.Corridor < 100 && b.Corridor < 100
                && a.Role != Role.Trunk && b.Role != Role.Trunk)
            {
                aOver = false;
                return false;
            }
            aOver = !aThrough;
            return aThrough != bThrough && (a.Role == Role.Mainline || b.Role == Role.Mainline || a.Role == Role.Collector || b.Role == Role.Collector);
        }

        private static bool IsNetwork(Role role) => role == Role.Street || role == Role.Path || role == Role.Track || role == Role.Ring;

        private static void Orient(Layout layout, List<Crossing> crossings, bool[] choice)
        {
            foreach (var crossing in crossings)
            {
                if (crossing.Fixed != null) continue;
                if (crossing.DesignedOrder.HasValue) { crossing.AOver = crossing.DesignedOrder.Value; continue; }
                if (Settled(layout.Strands[crossing.A], layout.Strands[crossing.B], layout.Under, out bool aOver)) { crossing.AOver = aOver; continue; }
                int p = layout.Strands[crossing.A].Corridor, q = layout.Strands[crossing.B].Corridor;
                bool flip = choice[crossing.Decision];
                if (p == q) crossing.AOver = (crossing.StationA > crossing.StationB) != flip;
                else crossing.AOver = (p > q) != flip;
            }
        }

        public static float UnderHalfWidth(Layout layout, Crossing crossing) =>
            crossing.Fixed != null ? crossing.Fixed.HalfWidth : layout.Strands[crossing.Under].WidthAt(crossing.UnderStation) * 0.5f;

        /// <summary>Solves every profile, owners before the roads pinned to them, until nothing moves.</summary>
        private static bool Profiles(Layout layout, List<Crossing> crossings, HashSet<int> polished, out string failure)
        {
            failure = null;
            var strands = layout.Strands;
            foreach (var strand in strands) Array.Copy(strand.Original, strand.Heights, strand.Original.Length);
            for (int round = 0; round < 8; round++)
            {
                float moved = 0f;
                // Main lines, trunks and the crossroad own the nodes ramps hang off, so they go first. Dropping under them, the
                // tracks go before them, as deep as their grades allow, so a road over one lifts only by what its cutting falls
                // short (solved first, the road would lift over a line still on the ground, and the line stay there).
                for (int pass = 0; pass < 3; pass++)
                    foreach (var strand in strands)
                    {
                        // A collector road hangs off its main line and carries ramps itself: it is solved with the main lines (it was
                        // made after them, so after them in the list), before the ramps.
                        bool owner = strand.Role == Role.Mainline || strand.Role == Role.Trunk || strand.Role == Role.Crossroad || strand.Role == Role.Split || strand.Role == Role.Collector;
                        bool dips = strand.Dips || (layout.Under == UnderMode.Tunnel && Modes.FamilyOf(strand.Class) == Family.Rail);
                        if ((dips ? 0 : owner ? 1 : 2) != pass) continue;
                        if (!Profile(layout, strand, crossings, polished != null && polished.Contains(strand.Id), out float change)) { failure = "a road can't climb or drop to where it has to be within its grade"; return false; }
                        moved = math.max(moved, change);
                    }
                if (moved < 0.02f) break;
            }
            return true;
        }

        /// <summary>The height of a node: an open end's own, else the road it sits on.</summary>
        public static float NodeHeight(Layout layout, int node, int asking, out bool known)
        {
            var n = layout.Nodes[node];
            known = true;
            if (!float.IsNaN(n.FixedHeight)) return n.FixedHeight;
            if (n.Host >= 0 && n.Host != asking) return HeightAt(layout.Strands[n.Host], n.HostStation);
            // A fork or join belongs to the trunk that ends there; a joint where a ramp carries on as a one-way road's main line
            // (Grammar.DropMissingHalves) to that main line, so the ramp meets it at its height.
            foreach (var strand in layout.Strands)
                if ((strand.Role == Role.Trunk || (n.Kind == NodeKind.Joint && strand.Role == Role.Mainline)) && strand.Id != asking && (strand.StartNode == node || strand.EndNode == node))
                    return HeightAt(strand, strand.StartNode == node ? 0f : strand.Path.Length);
            known = false;
            return 0f;
        }

        public static float HeightAt(Strand strand, float station)
        {
            var stations = strand.Stations;
            if (station <= 0f) return strand.Heights[0];
            int last = stations.Length - 1;
            if (station >= stations[last]) return strand.Heights[last];
            float step = stations[last] / last;
            int index = math.min(last - 1, (int)(station / step));
            float fraction = (station - stations[index]) / math.max(1e-4f, stations[index + 1] - stations[index]);
            return math.lerp(strand.Heights[index], strand.Heights[index + 1], math.saturate(fraction));
        }

        public static float GroundAt(Strand strand, float station)
        {
            int last = strand.Stations.Length - 1;
            float step = strand.Stations[last] / last;
            int index = math.clamp((int)math.round(station / step), 0, last);
            return strand.Original[index];
        }

        /// <summary>
        /// Planned a little over the 8 m: both roads are built as straight lines between their piece ends, which can sit a few
        /// centimetres off the profile on either road.
        /// </summary>
        private const float PlanningMargin = 0.4f;

        /// <summary>How high a road must be over a crossing: 8 m deck to deck over the road below (GAME-FACTS 2).</summary>
        public static float Required(Layout layout, Crossing crossing)
        {
            // The road below drops instead (DipBound): this one keeps its height; over a track's cutting it lifts by as much as
            // the cutting falls short (the gap and the dip's margin over the track's highest point beneath).
            bool dips = crossing.Dips(layout);
            if (dips && !crossing.Shares(layout)) return float.MinValue;
            var over = layout.Strands[crossing.Over];
            if (crossing.Fixed != null)
                return crossing.FixedHeight + Modes.Gap(over.Class, crossing.Fixed.Kind == ObstacleKind.Rail ? LegClass.Train : LegClass.Local) + PlanningMargin + layout.ExtraDeckGap;
            // The lower road may climb under the deck: its highest point beneath it counts.
            var under = layout.Strands[crossing.Under];
            float reach = crossing.HalfSpan(under, over.WidthAt(crossing.OverStation) * 0.5f) + 1f;
            float highest = float.MinValue;
            for (float offset = -reach; offset <= reach; offset += 2f)
                highest = math.max(highest, HeightAt(under, crossing.UnderStation + offset));
            highest = math.max(highest, HeightAt(under, crossing.UnderStation + reach));
            if (dips)
            {
                // Over a track's cutting the road is a bridge, high enough over its own ground to be built as one (forced pieces
                // from 2 m up stand on pillars, GAME-FACTS 6), however deep the track is: the game lays a lower one on the ground.
                float overReach = crossing.HalfSpan(over, under.HalfWidth) + 1f, ground = float.MinValue;
                for (float offset = -overReach; offset <= overReach; offset += 2f) ground = math.max(ground, GroundAt(over, crossing.OverStation + offset));
                return math.max(highest + Modes.Gap(over.Class, under.Class) + DipMargin + layout.ExtraDeckGap, ground + BridgeFloor);
            }
            // A roundabout's deck curves and breaks at its junctions, often next to the span: twice the margin.
            float need = highest + Modes.Gap(over.Class, under.Class) + (over.Role == Role.Ring ? 2f : 1f) * PlanningMargin + layout.ExtraDeckGap;
            // On a split-level crossing the lower road dips only part way: keep the upper deck at least BridgeFloor over its own
            // ground even on a slope, so the game builds it as a forced bridge (GAME-FACTS 6) instead of draping it into the cut.
            if (under.Dips && under.DipDepth > 0f)
            {
                float overReach = crossing.HalfSpan(over, under.HalfWidth) + 1f, ground = float.MinValue;
                for (float offset = -overReach; offset <= overReach; offset += 2f) ground = math.max(ground, GroundAt(over, crossing.OverStation + offset));
                need = math.max(need, ground + BridgeFloor);
            }
            return need;
        }

        /// <summary>
        /// How high a track or path may be where it drops under a road (<see cref="Crossing.Dips"/>), and over which stretch of
        /// it: the gap under the road's lowest point over it, the road then on a bridge over a cutting (Cut); in Tunnel mode,
        /// where a track has to drop under a highway (or a path under any road) on the ground, deep enough under the ground for
        /// the game's tunnel (GAME-FACTS 10), held a little either side so the portals stand clear of the road.
        /// </summary>
        public static float DipBound(Layout layout, Crossing crossing, bool tunnels, out float from, out float to)
        {
            var over = layout.Strands[crossing.Over];
            var under = layout.Strands[crossing.Under];
            float reach = crossing.HalfSpan(under, over.HalfWidth) + 1f, overReach = crossing.HalfSpan(over, under.HalfWidth) + 1f;
            float lowest = HeightAt(over, crossing.OverStation + overReach);
            for (float offset = -overReach; offset < overReach; offset += 2f) lowest = math.min(lowest, HeightAt(over, crossing.OverStation + offset));
            float ceiling = lowest - Modes.Gap(over.Class, under.Class) - DipMargin - layout.ExtraDeckGap;
            from = crossing.UnderStation - reach;
            to = crossing.UnderStation + reach;
            bool tunnel = tunnels && layout.Under == UnderMode.Tunnel && Modes.Tunnels(under.Class)
                && (over.Class == LegClass.Highway || Modes.FamilyOf(under.Class) == Family.Walk || !layout.Site.Request.ShapeGround);
            // Only where it has to drop at all: under a flyover high above, the track or path stays on the ground.
            if (!tunnel || ceiling >= GroundAt(under, crossing.UnderStation) - 0.5f) return ceiling;
            float depth = Modes.TunnelDepth(under.Class), clear = Modes.PortalPiece(under.Class) + Layout.Step;
            from -= clear;
            to += clear;
            float ground = float.MaxValue;
            for (float station = math.max(0f, from); station <= math.min(under.Path.Length, to); station += Layout.Step) ground = math.min(ground, GroundAt(under, station));
            return math.min(ceiling, ground - depth - DipMargin);
        }

        /// <summary>The least height of a road bridging a track's cutting over its own ground (GAME-FACTS 6: forced pieces are bridges from 2 m).</summary>
        private const float BridgeFloor = 2f;

        /// <summary>How far apart two drops of a railway under roads may be for it to stay down between them.</summary>
        private const float LevelStretch = 300f;

        /// <summary>
        /// A dip's margin: the road below is built straight between piece ends that can't come closer than its two node offsets
        /// (20 m on a train track), so its corners round off further than a deck's do.
        /// </summary>
        private const float DipMargin = 1f;

        /// <summary>
        /// Smoothed, a ramp comes over a crossing's held stretch on a vertical curve this long either side (a crest from its
        /// grade down to level), not a corner: the game builds raised pieces as straight lines, so a corner shows as a sharp
        /// change of grade at one joint. Shorter where the long one doesn't fit, none where neither does.
        /// </summary>
        private static readonly float[] Shoulders = { 30f, 12f, 0f };

        /// <summary>
        /// The profile, smoothed where it fits (crest shoulders as long as fit, the city's grade carried on from each open end, a
        /// fork's branches level along their taper), else plain.
        /// </summary>
        private static bool Profile(Layout layout, Strand strand, List<Crossing> crossings, bool polished, out float change)
        {
            bool Try(bool tunnels, out float moved)
            {
                if (polished && !layout.Site.Request.Rough)
                    foreach (float shoulder in Shoulders)
                        if ((shoulder == 0f || Smooth.On("shoulders")) && Profile(layout, strand, crossings, true, shoulder, tunnels, out moved)) return true;
                return Profile(layout, strand, crossings, false, 0f, tunnels, out moved);
            }
            if (Try(true, out change)) return true;
            // A path whose underpass is too deep to reach within its grade drops into a cutting instead (only where the ground is
            // shaped: the game's own cutting under a road on the ground is refused). A track that can't reach a tunnel's depth
            // lies in a cutting the road bridges (Crossing.Shares).
            return layout.Under == UnderMode.Tunnel && Modes.FamilyOf(strand.Class) == Family.Walk && layout.Site.Request.ShapeGround
                && Try(false, out change);
        }

        private static bool Profile(Layout layout, Strand strand, List<Crossing> crossings, bool shaped, float shoulder, bool tunnels, out float change)
        {
            change = 0f;
            int count = strand.Points.Length;
            // Longer roads and denser crossing sets require more samples for each profile attempt.
            layout.Site.Request.LargeSearch?.Spend((1L + count / LargeSiteSearch.BlockSize) * (1L + crossings.Count / 16));
            var stations = strand.Stations;
            float grade = strand.Grade;
            var lower = new float[count];
            var upper = new float[count];
            for (int k = 0; k < count; k++) { lower[k] = float.MinValue; upper[k] = float.MaxValue; }
            var stretches = HeldStretches(layout, strand, crossings, true);
            foreach (var (from, to, required) in stretches)
                // One sample further each way, so the stretch's exact edges (between samples) are at full height too.
                for (int k = 0; k < count; k++)
                {
                    if (stations[k] >= from - Layout.Step && stations[k] <= to + Layout.Step) lower[k] = math.max(lower[k], required);
                    // A crest's shoulder: a parabola from level at the stretch to the road's grade a shoulder away, where the cone
                    // below carries on (so the road starts its climb that much sooner). Never along a ramp's own lead, which keeps
                    // level with the road beside it (Beside).
                    else if (shoulder > 0f && (strand.LeadStart <= 0f || stations[k] > Parted(strand, true)) && (strand.LeadEnd <= 0f || stations[k] < strand.Path.Length - Parted(strand, false)))
                    {
                        float outside = math.max(from - Layout.Step - stations[k], stations[k] - to - Layout.Step);
                        if (outside < 2f * shoulder) lower[k] = math.max(lower[k], required - grade / (4f * shoulder) * outside * outside);
                    }
                }
            // No sag on the way up to a crossing or down from it: between an end and its nearest crossing the road stays at
            // least as high as the lower of the two, over a dip in the hill (a ramp that dips after its diverge and climbs
            // again, a street that sags past its bridge and climbs the hill: beauty review, 29 November 2026).
            if (stretches.Count > 0 && strand.Role != Role.Ring)
            {
                float startHeight = NodeHeight(layout, strand.StartNode, strand.Id, out _), endHeight = NodeHeight(layout, strand.EndNode, strand.Id, out _);
                var (firstFrom, _, firstRequired) = stretches[0];
                var (_, lastTo, lastRequired) = stretches[stretches.Count - 1];
                bool upClear = !Passes(crossings, strand, 0f, firstFrom), downClear = !Passes(crossings, strand, lastTo, strand.Path.Length);
                for (int k = 0; k < count; k++)
                {
                    if (upClear && stations[k] < firstFrom) lower[k] = math.max(lower[k], math.min(startHeight, firstRequired));
                    if (downClear && stations[k] > lastTo) lower[k] = math.max(lower[k], math.min(endHeight, lastRequired));
                }
            }
            // A track or path passing under a road drops below it: a ceiling under the road, a cone up from it either way. A
            // track's ceiling gives way where the grade from its ends can't reach it: it goes as deep as it can and the road over
            // its cutting lifts the rest (Crossing.Shares), as a line and a road share a crossing on a hillside.
            float[] dip = null;
            if (layout.Under == UnderMode.Tunnel && Modes.FamilyOf(strand.Class) == Family.Rail)
            {
                dip = new float[count];
                for (int k = 0; k < count; k++) dip[k] = float.MaxValue;
            }
            foreach (var crossing in crossings)
            {
                if (crossing.Under != strand.Id || !crossing.Dips(layout)) continue;
                float ceiling = DipBound(layout, crossing, tunnels, out float from, out float to);
                for (int k = 0; k < count; k++)
                    if (stations[k] >= from - Layout.Step && stations[k] <= to + Layout.Step)
                    {
                        if (dip != null) dip[k] = math.min(dip[k], ceiling);
                        else upper[k] = math.min(upper[k], ceiling);
                    }
            }
            // Cones: no bound may need a climb steeper than the grade.
            for (int k = 1; k < count; k++)
            {
                lower[k] = math.max(lower[k], lower[k - 1] - grade * (stations[k] - stations[k - 1]));
                upper[k] = math.min(upper[k], upper[k - 1] + grade * (stations[k] - stations[k - 1]));
                if (dip != null) dip[k] = math.min(dip[k], dip[k - 1] + grade * (stations[k] - stations[k - 1]));
            }
            for (int k = count - 2; k >= 0; k--)
            {
                lower[k] = math.max(lower[k], lower[k + 1] - grade * (stations[k + 1] - stations[k]));
                upper[k] = math.min(upper[k], upper[k + 1] + grade * (stations[k + 1] - stations[k]));
                if (dip != null) dip[k] = math.min(dip[k], dip[k + 1] + grade * (stations[k + 1] - stations[k]));
            }
            // A road that dips (a street underpass) passes under each road over it in a cutting: a ceiling under that road's
            // deck, its ground less the crossing gap, rising away from it at the grade either way.
            if (strand.Dips)
            {
                var dips = new List<(float Station, float Half, float Ceiling)>();
                foreach (var crossing in crossings)
                {
                    if (crossing.Fixed != null || crossing.Under != strand.Id) continue;
                    float ceiling = DipCeiling(layout, crossing);
                    float half = crossing.HalfSpan(strand, layout.Strands[crossing.Over].HalfWidth) + Layout.Step;
                    dips.Add((crossing.UnderStation, half, ceiling));
                    for (int k = 0; k < count; k++)
                        upper[k] = math.min(upper[k], ceiling + grade * math.max(0f, math.abs(stations[k] - crossing.UnderStation) - half));
                }
                // Two cuttings close together are one: the road stays down between them instead of humping up (a sunk
                // roundabout's two bridges), at the higher of their ceilings.
                dips.Sort((x, y) => x.Station.CompareTo(y.Station));
                for (int i = 0; i + 1 < dips.Count; i++)
                {
                    float from = dips[i].Station + dips[i].Half, to = dips[i + 1].Station - dips[i + 1].Half;
                    if (to - from >= ThroughDip) continue;
                    float level = math.max(dips[i].Ceiling, dips[i + 1].Ceiling);
                    for (int k = 0; k < count; k++)
                        if (stations[k] > from && stations[k] < to) upper[k] = math.min(upper[k], level);
                }
            }
            float start = NodeHeight(layout, strand.StartNode, strand.Id, out bool pinnedStart);
            float end = NodeHeight(layout, strand.EndNode, strand.Id, out bool pinnedEnd);
            // A road whose crossing stretch reaches back to its node on this one holds that node up too (a single point's ramps
            // cross the highway right beside it).
            foreach (var attachment in strand.Attachments)
                foreach (var other in layout.Strands)
                {
                    if (other.Id == strand.Id) continue;
                    bool starts = other.StartNode == attachment.Node, ends = other.EndNode == attachment.Node;
                    if (!starts && !ends) continue;
                    foreach (var (from, to, required) in HeldStretches(layout, other, crossings, true))
                    {
                        float atNode = required;
                        if (!(starts && from <= 0.01f) && !(ends && to >= other.Path.Length - 0.01f))
                        {
                            // The collector can start climbing before the flyover leaves. Keep enough height at the nose
                            // for the crossing to fit at the ramp's grade after the two roads have parted.
                            if (!layout.GradeCollectorApproaches) continue;
                            float run = starts ? from - other.LeadStart : float.MaxValue;
                            if (ends) run = math.min(run, other.Path.Length - to - other.LeadEnd);
                            atNode -= other.Grade * math.max(0f, run - Layout.Step);
                        }
                        for (int k = 0; k < count; k++) lower[k] = math.max(lower[k], atNode - grade * math.abs(stations[k] - attachment.Station));
                    }
                }
            // A junction another road hosts holds this one at its height there, the grade either way.
            foreach (var attachment in strand.Attachments)
            {
                var node = layout.Nodes[attachment.Node];
                if (node.Host < 0 || node.Host == strand.Id) continue;
                float held = HeightAt(layout.Strands[node.Host], node.HostStation);
                for (int k = 0; k < count; k++)
                {
                    float away = math.abs(stations[k] - attachment.Station);
                    lower[k] = math.max(lower[k], held - grade * away);
                    upper[k] = math.min(upper[k], held + grade * away);
                }
            }
            if (!Beside(layout, strand, lower, upper, shaped) && shaped) return false;
            // Smoothed, a road from an open end carries on at the city road's own grade for its first piece (the game merges that
            // piece into the city's edge, and a change of grade inside a merged edge was refused, IA-shapes run 20261129-172355),
            // and its own grade limit counts from there.
            float length = stations[count - 1];
            float cityStart = 0f, cityEnd = 0f, startGrade = 0f, endGrade = 0f;
            if (shaped && Smooth.On("city") && length >= 3f * Smooth.CityPiece)
            {
                var first = layout.Nodes[strand.StartNode];
                var last = layout.Nodes[strand.EndNode];
                if (pinnedStart && first.Kind == NodeKind.OpenEnd) { cityStart = Smooth.CityPiece; startGrade = first.FixedGrade; }
                if (pinnedEnd && last.Kind == NodeKind.OpenEnd) { cityEnd = Smooth.CityPiece; endGrade = last.FixedGrade; }
            }
            for (int k = 0; k < count; k++)
            {
                float fromStart = stations[k], toEnd = length - stations[k];
                if (pinnedStart)
                {
                    float pin = start + startGrade * math.min(fromStart, cityStart), past = math.max(0f, fromStart - cityStart);
                    lower[k] = math.max(lower[k], pin - grade * past);
                    upper[k] = math.min(upper[k], pin + grade * past);
                }
                if (pinnedEnd)
                {
                    float pin = end + endGrade * math.min(toEnd, cityEnd), past = math.max(0f, toEnd - cityEnd);
                    lower[k] = math.max(lower[k], pin - grade * past);
                    upper[k] = math.min(upper[k], pin + grade * past);
                }
                if (dip != null) upper[k] = math.min(upper[k], math.max(dip[k], lower[k]));
                if (lower[k] > upper[k] + 0.05f)
                {
                    FailedStrand = strand.Id;
                    if (Layout.Diagnose) lock (Failures) Failures.Add($"{strand.Role} {strand.Id} at {stations[k]:0}/{stations[count - 1]:0}: lower {lower[k]:0.0} upper {upper[k]:0.0} start {start:0.0}{(pinnedStart ? "" : "?")} end {end:0.0}{(pinnedEnd ? "" : "?")} grade {grade:0.000}");
                    return false;
                }
            }
            var heights = strand.Heights;
            var previous = (float[])heights.Clone();
            // A railway or path between two drops under roads stays down rather than climbing back up in between (a hump in a
            // tunnel or a cutting reads as a roller coaster): it aims for the higher of the ceilings either side within a stretch.
            var target = strand.Original;
            if (Modes.Dips(strand.Class) && layout.Under != UnderMode.Lift)
            {
                float stretch = Modes.FamilyOf(strand.Class) == Family.Rail ? LevelStretch : 200f;
                target = (float[])strand.Original.Clone();
                var left = new float[count];
                var right = new float[count];
                for (int k = 0; k < count; k++)
                {
                    left[k] = upper[k];
                    for (int j = k - 1; j >= 0 && stations[k] - stations[j] <= stretch; j--) left[k] = math.min(left[k], upper[j]);
                    right[k] = upper[k];
                    for (int j = k + 1; j < count && stations[j] - stations[k] <= stretch; j++) right[k] = math.min(right[k], upper[j]);
                }
                for (int k = 0; k < count; k++) target[k] = math.min(target[k], math.max(left[k], right[k]));
            }
            for (int k = 0; k < count; k++) heights[k] = math.clamp(target[k], lower[k], math.max(lower[k], upper[k]));
            if (pinnedStart) heights[0] = start;
            if (pinnedEnd) heights[count - 1] = end;
            // A closed road (a ring) meets itself: both ends at the start's height.
            if (strand.StartNode == strand.EndNode) heights[count - 1] = heights[0];
            // Limit the grade between neighbours both ways; the bounds above are themselves within the grade, so this stays inside them.
            for (int pass = 0; pass < 6; pass++)
            {
                bool moved = false;
                for (int k = 1; k < count; k++)
                {
                    if (k == count - 1 && pinnedEnd) continue;
                    float most = grade * (stations[k] - stations[k - 1]);
                    float limited = math.clamp(heights[k], heights[k - 1] - most, heights[k - 1] + most);
                    if (limited != heights[k]) { heights[k] = limited; moved = true; }
                }
                for (int k = count - 2; k >= 0; k--)
                {
                    if (k == 0 && pinnedStart) continue;
                    float most = grade * (stations[k + 1] - stations[k]);
                    float limited = math.clamp(heights[k], heights[k + 1] - most, heights[k + 1] + most);
                    if (limited != heights[k]) { heights[k] = limited; moved = true; }
                }
                if (!moved) break;
            }
            // A road something passes over keeps its corners: a curve there is built as chords that can rise under the deck. (A
            // dipping road's ceiling is its own bound, so its sags are rounded inside it.)
            bool under = false;
            foreach (var crossing in crossings) under |= crossing.Fixed == null && crossing.Under == strand.Id && !strand.Dips;
            if (!under) Round(heights, lower, upper, pinnedStart, pinnedEnd);
            // Where the road can't break, the game builds one straight piece: plan it straight, so a road crossing over it is
            // set against the height it really has. Its ends stay where they were, inside every bound the grade allows.
            // Kept as it was where a straight line would break a bound (a zone running out of a held stretch).
            foreach (var (from, to) in NoCutZones(layout, strand, crossings))
            {
                float h0 = HeightAt(strand, from), h1 = HeightAt(strand, to);
                bool fits = true;
                for (int k = 0; k < count && fits; k++)
                    if (stations[k] > from && stations[k] < to)
                    {
                        float line = math.lerp(h0, h1, (stations[k] - from) / (to - from));
                        fits = line >= lower[k] - 0.01f && line <= upper[k] + 0.01f;
                    }
                if (!fits) continue;
                for (int k = 0; k < count; k++)
                    if (stations[k] > from && stations[k] < to) heights[k] = math.lerp(h0, h1, (stations[k] - from) / (to - from));
            }
            for (int k = 0; k < count; k++) change = math.max(change, math.abs(heights[k] - previous[k]));
            return true;
        }

        /// <summary>How far a ramp may be above or below the road beside it along its lead (under the game's 3.5 m join band).</summary>
        private const float BesideBand = 3f;

        /// <summary>
        /// How far a ramp may be above or below the main line along the taper where their decks overlap: a merge whose main line
        /// ran 9.1 m down to 1.8 m above the ramp beside it built as junk when forced (run 20261129-160727).
        /// </summary>
        private const float TaperBand = 1f;

        /// <summary>How far past a taper the main line beside it stays on fill, so it is down off any bridge before the taper.</summary>
        private const float TaperFillRun = 40f;

        /// <summary>
        /// Along its lead, a ramp stays within <see cref="BesideBand"/> of the road it leaves or joins
        /// beside it, or of the other branch at a fork or join (held at the node's height). The game splits a raised piece where
        /// it nears the ground, and the part no longer sharing the node is judged as crossing the road beside it: 4-9 m apart
        /// was refused NotEnoughClearance (docs/PLANNER-REQUESTS 11, t-compact-next; 12, loops leaving a raised main line).
        /// </summary>
        private static bool Beside(Layout layout, Strand strand, float[] lower, float[] upper, bool shaped)
        {
            bool within = true;
            var stations = strand.Stations;
            float length = strand.Path.Length;
            foreach (bool start in new[] { true, false })
            {
                var node = layout.Nodes[start ? strand.StartNode : strand.EndNode];
                bool split = start ? node.Kind == NodeKind.Diverge || node.Kind == NodeKind.Fork : node.Kind == NodeKind.Merge || node.Kind == NodeKind.Join;
                if (!split || node.Host == strand.Id) continue;
                // Its lead parts from the other road as it ends (it curves away until clear, Layout.ExitLead), and its first
                // piece ends a node offset past that at the earliest: the game builds that piece's height as a straight line.
                float reach = (start ? strand.LeadStart : strand.LeadEnd) + GameShapes.NodeOffset(strand.Role, strand.Class, strand.Width, strand.Prefab) + 2f;
                var host = node.Host >= 0 ? layout.Strands[node.Host] : null;
                float held = host == null ? NodeHeight(layout, node.Id, strand.Id, out _) : 0f;
                // Smoothed, a fork's or join's other branch counts like a host along their taper too: two ramps joining side by side
                // more than 1 m apart in height were judged crossing (GameRules' height gap at a merge).
                Strand branch = null;
                if (shaped && Smooth.On("joins") && host == null)
                    foreach (var other in layout.Strands)
                        if (other.Id != strand.Id && (start ? other.StartNode == node.Id : other.EndNode == node.Id)) { branch = other; break; }
                for (int k = 0; k < stations.Length; k++)
                {
                    float along = start ? stations[k] : length - stations[k];
                    // An exit runs on ahead beside its host, an entry came along beside it.
                    float hostStation = node.HostStation + (start ? along : -along);
                    float lateral = host != null ? math.distance(strand.Points[k], host.Path.PointAt(math.clamp(hostStation, 0f, host.Path.Length))) : float.MaxValue;
                    // A windmill blade runs parallel beside its target highway from the central crossing to its merge: keep it
                    // within BesideBand along that parallel run too so it glides down with the highway instead of forming a cliff.
                    bool parallelBlade = !start && strand.Role == Role.Loop && host != null && strand.Corridor == host.Corridor
                        && along <= 260f && lateral < host.HalfWidth + strand.HalfWidth + 6f;
                    if (along > reach && !parallelBlade) continue;
                    float beside = host != null ? HeightAt(host, hostStation) : held;
                    // Where the two decks still overlap (the taper) they are one road surface: level with each other.
                    bool taper = host != null && lateral < host.HalfWidth + strand.HalfWidth;
                    if (branch != null)
                    {
                        float branchStation = math.clamp(start ? along : branch.Path.Length - along, 0f, branch.Path.Length);
                        taper = math.distance(strand.Points[k], branch.Path.PointAt(branchStation)) < branch.HalfWidth + strand.HalfWidth;
                        if (taper) beside = HeightAt(branch, branchStation);
                    }
                    float band = taper ? TaperBand : BesideBand;
                    // Never against a crossing's own bound: there the rule check turns the design down instead (and a smoothed
                    // profile that pushed it out of its band gives way to the plain one).
                    if (lower[k] > beside + band + 0.01f || upper[k] < beside - band - 0.01f) within = false;
                    lower[k] = math.max(lower[k], math.min(beside - band, upper[k]));
                    upper[k] = math.min(upper[k], math.max(beside + band, lower[k]));
                }
            }
            return within;
        }

        /// <summary>
        /// The stretches of a highway built on fill however high (<see cref="MarkBridges"/>): from a diverge or merge until the
        /// ramp has parted from the main line, both its lead and the main line beside it. On a bridge the game cuts each piece
        /// where it nears the ground, and the raised part by the node, which no longer shares a node with the other road, can't
        /// part from it in time: the cloverleaf on a 10 % slope was refused at every such loop, 6.9-11.2 m up
        /// (docs/PLANNER-REQUESTS 12). On fill the game lays both on the ground.
        /// </summary>
        private static List<(float From, float To)> GroundedStretches(Layout layout, Strand strand)
        {
            var stretches = new List<(float From, float To)>();
            if (strand.Class != LegClass.Highway) return stretches;
            float length = strand.Path.Length;
            // As a ramp: along its own lead.
            foreach (bool start in new[] { true, false })
            {
                var node = layout.Nodes[start ? strand.StartNode : strand.EndNode];
                bool split = start ? node.Kind == NodeKind.Diverge : node.Kind == NodeKind.Merge;
                if (!split || node.Host < 0 || node.Host == strand.Id || layout.Strands[node.Host].Class != LegClass.Highway) continue;
                float reach = Parted(strand, start);
                stretches.Add(start ? (0f, reach) : (length - reach, length));
            }
            // As a main line: beside each ramp's lead, ahead of an exit and behind an entry, and a run further each way so it is
            // down off any bridge before the taper starts.
            foreach (var attachment in strand.Attachments)
            {
                if (attachment.Kind != NodeKind.Diverge && attachment.Kind != NodeKind.Merge) continue;
                var node = layout.Nodes[attachment.Node];
                if (node.Host != strand.Id) continue;
                bool exit = attachment.Kind == NodeKind.Diverge;
                foreach (var ramp in layout.Strands)
                {
                    if (ramp.Id == strand.Id || ramp.Class != LegClass.Highway || (exit ? ramp.StartNode : ramp.EndNode) != attachment.Node) continue;
                    float reach = Parted(ramp, exit);
                    stretches.Add(exit ? (attachment.Station - TaperFillRun, attachment.Station + reach + TaperFillRun)
                        : (attachment.Station - reach - TaperFillRun, attachment.Station + TaperFillRun));
                }
            }
            return stretches;
        }

        /// <summary>How far from its node a ramp runs beside the road it leaves or joins: its lead, and its first piece's node room.</summary>
        private static float Parted(Strand ramp, bool start) =>
            (start ? ramp.LeadStart : ramp.LeadEnd) + GameShapes.NodeOffset(ramp.Role, ramp.Class, ramp.Width, ramp.Prefab) + 2f;

        /// <summary>
        /// Vertical curves: the profile's corners (a ramp meeting the hill at full grade, a sag between two slopes) are rounded
        /// with a running mean about 40 m wide, three times over, inside the same bounds. A V where two grades meet reads as a
        /// kink (beauty review, 28 November 2026: "V-shaped profile dips"); real crests and sags are curves.
        /// </summary>
        private static void Round(float[] heights, float[] lower, float[] upper, bool pinnedStart, bool pinnedEnd)
        {
            int count = heights.Length;
            if (count < 5) return;
            const int half = 5;
            var sums = new float[count + 1];
            for (int pass = 0; pass < 3; pass++)
            {
                sums[0] = 0f;
                for (int k = 0; k < count; k++) sums[k + 1] = sums[k] + heights[k];
                for (int k = 0; k < count; k++)
                {
                    if ((k == 0 && pinnedStart) || (k == count - 1 && pinnedEnd)) continue;
                    // The window shrinks near the ends, so a pinned end stays where it is and its neighbours lean towards it.
                    int reach = math.min(half, math.min(k, count - 1 - k));
                    float mean = (sums[k + reach + 1] - sums[k - reach]) / (2 * reach + 1);
                    heights[k] = math.clamp(mean, lower[k], math.max(lower[k], upper[k]));
                }
            }
        }

        /// <summary>
        /// Where a road may not break, so the game draws one straight piece across: beside a ramp's lead (its own, or one
        /// leaving or joining it, slip roads included), over a two-way road's split, and over a road below (a node there would
        /// stand its pillar on it). Merged and in station order.
        /// </summary>
        public static List<(float From, float To)> NoCutZones(Layout layout, Strand strand, List<Crossing> crossings, bool pieces = false)
        {
            var zones = new List<(float From, float To)>();
            float length = strand.Path.Length;
            // Past a lead's end by the road's own node offset too: the node there takes that much road with it, and the two
            // roads must have parted before it (GameShapes).
            float offset = pieces || layout.GradeCollectorApproaches ? GameShapes.NodeOffset(strand.Role, strand.Class, strand.Width, strand.Prefab) + 1f : 0f;
            foreach (var other in layout.Strands)
            {
                var start = layout.Nodes[other.StartNode];
                var end = layout.Nodes[other.EndNode];
                if (start.Host == strand.Id && (start.Kind == NodeKind.Diverge || start.Kind == NodeKind.Fork)) zones.Add((start.HostStation, start.HostStation + other.LeadStart + offset));
                if (end.Host == strand.Id && (end.Kind == NodeKind.Merge || end.Kind == NodeKind.Join)) zones.Add((end.HostStation - other.LeadEnd - offset, end.HostStation));
            }
            foreach (var attachment in strand.Attachments)
                if (layout.SlipZone(attachment.Node, out float from, out float to)) zones.Add((from, to));
            if (strand.LeadStart > 0f) zones.Add((0f, strand.LeadStart + offset));
            if (strand.LeadEnd > 0f) zones.Add((length - strand.LeadEnd - offset, length));
            // A split's reverse curve breaks between its two bends when smoothed (one long cubic over both was refused,
            // service3-medium-flat), so it is two zones there.
            bool smooth = !layout.Site.Request.Rough;
            foreach (bool start in new[] { true, false })
            {
                float split = start ? strand.SplitStart : strand.SplitEnd;
                if (split <= 0f) continue;
                float from = start ? 0f : length - split, to = start ? split : length;
                float middle = smooth ? SplitBreak(layout, strand, start) : float.NaN;
                if (float.IsNaN(middle)) zones.Add((from, to));
                else { zones.Add((from, middle - 0.05f)); zones.Add((middle + 0.05f, to)); }
            }
            foreach (var crossing in crossings)
                // Over a tunnel a pillar stands on the ground above it: no zone.
                if (crossing.Over == strand.Id && !InTunnel(layout, crossing))
                {
                    float half = crossing.Span(strand, UnderHalfWidth(layout, crossing));
                    // A windmill blade crosses its target highway on a curve, where the deck stays over the lower road slightly longer.
                    if (strand.Corridor < 100 && strand.Role == Role.Loop) half += 2f;
                    zones.Add((crossing.OverStation - half, crossing.OverStation + half));
                }
            zones.Sort((x, y) => x.From.CompareTo(y.From));
            var merged = new List<(float From, float To)>();
            foreach (var (from, to) in zones)
            {
                float a = math.max(0f, from), b = math.min(length, to);
                if (b <= a) continue;
                if (merged.Count > 0 && a <= merged[merged.Count - 1].To) merged[merged.Count - 1] = (merged[merged.Count - 1].From, math.max(merged[merged.Count - 1].To, b));
                else merged.Add((a, b));
            }
            return merged;
        }

        /// <summary>
        /// Where a two-way road's split at its open end may break: the first place its deck has parted from the other half's (1 m
        /// clear), with a piece's room to spare either side; NaN when there is no such place.
        /// </summary>
        public static float SplitBreak(Layout layout, Strand strand, bool start)
        {
            float length = strand.Path.Length, split = start ? strand.SplitStart : strand.SplitEnd;
            if (split <= 0f) return float.NaN;
            int node = start ? strand.StartNode : strand.EndNode;
            // Only a city road's halves parting at its open end (a split up on a bridge, as a diverging diamond's crossroad, keeps
            // its one piece: cut, its first piece came down to the ground from the raised split, which the game refuses).
            if (layout.Nodes[node].Kind != NodeKind.OpenEnd) return float.NaN;
            // The other half splits at the same node, whichever way it runs (a two-way end's halves run opposite ways).
            Strand other = null;
            bool otherStarts = false;
            foreach (var candidate in layout.Strands)
            {
                if (candidate.Id == strand.Id) continue;
                if (candidate.SplitStart > 0f && candidate.StartNode == node) { other = candidate; otherStarts = true; }
                else if (candidate.SplitEnd > 0f && candidate.EndNode == node) { other = candidate; otherStarts = false; }
            }
            if (other == null) { Smooth.Note?.Invoke($"split {strand.Id}: no other half"); return float.NaN; }
            float room = Standards.MinimumPiece(strand.Width);
            for (float along = room; along < split - room; along += 1f)
            {
                float2 here = strand.Path.PointAt(start ? along : length - along);
                float2 there = other.Path.PointAt(otherStarts ? along : other.Path.Length - along);
                if (math.distance(here, there) >= strand.HalfWidth + other.HalfWidth + 1f) return start ? along : length - along;
            }
            Smooth.Note?.Invoke($"split {strand.Id}: never parted (split {split:0}, widths {strand.Width:0}/{other.Width:0})");
            return float.NaN;
        }

        /// <summary>Which samples are bridge: over a crossing's footprint, or too high over the ground for a fill.</summary>
        public static void MarkBridges(Layout layout, List<Crossing> crossings, bool openBanks = false)
        {
            foreach (var strand in layout.Strands)
            {
                strand.Bridge = new bool[strand.Points.Length];
                strand.Tunnel = new bool[strand.Points.Length];
                float depth = Modes.TunnelDepth(strand.Class);
                for (int k = 0; k < strand.Points.Length; k++)
                {
                    strand.Bridge[k] = strand.Heights[k] - strand.Original[k] > Standards.FillLimit;
                    strand.Tunnel[k] = depth > 0f && strand.Original[k] - strand.Heights[k] >= depth - 0.5f;
                }
                foreach (var (from, to) in GroundedStretches(layout, strand))
                    for (int k = 0; k < strand.Points.Length; k++)
                        if (strand.Stations[k] >= from && strand.Stations[k] <= to) strand.Bridge[k] = false;
            }
            foreach (var over in layout.Strands)
                foreach (var (from, to, _) in HeldStretches(layout, over, crossings, false))
                {
                    // A wide approach's bank must stop short of the bridge ends too. Grading right up to both nodes can
                    // put the whole crossing on the ground when the game lays the piece between them.
                    float setback = openBanks ? over.HalfWidth + Standards.Shoulder + Layout.Step : 0f;
                    for (int k = 0; k < over.Points.Length; k++)
                        if (over.Stations[k] >= from - setback && over.Stations[k] <= to + setback) over.Bridge[k] = true;
                }
            // A road over a track's or path's cutting bridges it from rim to rim: the ground under it is the cutting's and its banks'.
            foreach (var crossing in crossings)
            {
                if (!crossing.Dips(layout)) continue;
                Strand over = layout.Strands[crossing.Over], under = layout.Strands[crossing.Under];
                if (InTunnel(layout, crossing)) continue;
                float drop = HeightAt(over, crossing.OverStation) - HeightAt(under, crossing.UnderStation);
                if (drop <= Standards.JoinBand) continue;
                float half = crossing.HalfSpan(over, under.HalfWidth + Standards.Shoulder + drop / Standards.BankGrade);
                for (int k = 0; k < over.Points.Length; k++)
                    if (math.abs(over.Stations[k] - crossing.OverStation) <= half) over.Bridge[k] = true;
            }
            // A road over a cutting spans it rim to rim: the ground under it is the cutting's, not held up at the road's level
            // (the deck's ends then stand on the banks, as a bridge over a cutting does in game, GAME-FACTS 10).
            foreach (var crossing in crossings)
            {
                if (!Dip(layout, crossing)) continue;
                var over = layout.Strands[crossing.Over];
                float half = CuttingHalfSpan(layout, crossing);
                for (int k = 0; k < over.Points.Length; k++)
                    if (math.abs(over.Stations[k] - crossing.OverStation) <= half) over.Bridge[k] = true;
            }
            ClearOfRaisedJunctions(layout);
        }

        /// <summary>
        /// No road is laid on fill near a raised street junction (4 m and up, a bridge on one of its roads): the game cuts a piece
        /// coming down from it onto fill where the deck nears the ground, and folds that edge when it ends nearer the junction
        /// than half the street's width (GameRules.JunctionRoom; a raised roundabout and a diamond terminal were refused so, run
        /// 20261130-113408). Held back this far, the fill's own bank leaves the game's first edge 12 m or more.
        /// </summary>
        internal static void ClearOfRaisedJunctions(Layout layout)
        {
            const float clear = GameRules.JunctionRoom + 8f;
            foreach (var node in layout.Nodes)
            {
                // The roads at the node and where along each it is: their ends, and the roads it sits on part-way (the host, and the
                // second road through a crossing, which holds it only as an attachment: Layout.Junction).
                var at = new List<(Strand Strand, float Station)>();
                foreach (var strand in layout.Strands)
                {
                    if (strand.Bridge == null || strand.Stations == null || strand.Stations.Length == 0) continue;
                    float length = strand.Stations[strand.Stations.Length - 1];
                    if (strand.StartNode == node.Id) at.Add((strand, 0f));
                    if (strand.EndNode == node.Id) at.Add((strand, length));
                    if (node.Host == strand.Id) at.Add((strand, node.HostStation));
                    else
                        foreach (var attachment in strand.Attachments)
                            if (attachment.Node == node.Id) at.Add((strand, attachment.Station));
                }
                if (at.Count < 2 || (at.Count < 3 && node.Host < 0)) continue;
                bool street = false, raised = false;
                foreach (var (strand, station) in at)
                {
                    street |= Modes.IsStreet(strand.Class);
                    int k = Nearest(strand, station);
                    raised |= strand.Bridge[k] && strand.Heights[k] - strand.Original[k] >= GameRules.BridgeHeight;
                }
                if (!street || !raised) continue;
                foreach (var (strand, station) in at)
                    for (int k = 0; k < strand.Points.Length; k++)
                        if (math.abs(strand.Stations[k] - station) <= clear) strand.Bridge[k] = true;
            }
        }

        private static int Nearest(Strand strand, float station)
        {
            int best = 0;
            for (int k = 1; k < strand.Stations.Length; k++)
                if (math.abs(strand.Stations[k] - station) < math.abs(strand.Stations[best] - station)) best = k;
            return best;
        }

        /// <summary>The stretches of a road over a cutting below it (a dip that isn't a tunnel): its deck over the road below.</summary>
        public static List<(float From, float To)> CuttingSpans(Layout layout, Strand strand, List<Crossing> crossings)
        {
            var spans = new List<(float From, float To)>();
            foreach (var crossing in crossings)
            {
                if (crossing.Over != strand.Id || !crossing.Dips(layout) || InTunnel(layout, crossing)) continue;
                float half = crossing.Span(strand, UnderHalfWidth(layout, crossing));
                spans.Add((crossing.OverStation - half, crossing.OverStation + half));
            }
            return spans;
        }

        /// <summary>
        /// Whether the road below a crossing is in a tunnel there: deep enough under the ground for the game's all the way under
        /// the road above and a portal piece beyond it either way (that first piece is the game's own open cutting).
        /// </summary>
        public static bool InTunnel(Layout layout, Crossing crossing)
        {
            if (crossing.Fixed != null) return false;
            var under = layout.Strands[crossing.Under];
            float depth = Modes.TunnelDepth(under.Class);
            if (depth <= 0f || under.Heights == null) return false;
            float reach = crossing.HalfSpan(under, layout.Strands[crossing.Over].HalfWidth) + 1f + Modes.PortalPiece(under.Class);
            for (float offset = -reach; offset <= reach; offset += Layout.Step)
            {
                float station = math.clamp(crossing.UnderStation + offset, 0f, under.Path.Length);
                if (GroundAt(under, station) - HeightAt(under, station) < depth - 0.5f) return false;
            }
            return true;
        }

        /// <summary>A crossing where the lower road dips into a cutting under the upper one (a street underpass).</summary>
        public static bool Dip(Layout layout, Crossing crossing) => crossing.Fixed == null && layout.Strands[crossing.Under].Dips;

        /// <summary>
        /// The ceiling a dipping road keeps under a road over it: that road's lowest ground over the crossing, less the gap
        /// between them and twice the planning margin (both roads are built as straight lines between their piece ends), so the
        /// road above stays on its ground and needn't lift.
        /// </summary>
        public static float DipCeiling(Layout layout, Crossing crossing)
        {
            var over = layout.Strands[crossing.Over];
            var under = layout.Strands[crossing.Under];
            float reach = crossing.HalfSpan(over, under.HalfWidth) + 1f;
            float lowest = float.MaxValue;
            for (float offset = -reach; offset <= reach; offset += 2f) lowest = math.min(lowest, GroundAt(over, crossing.OverStation + offset));
            return lowest - (under.DipDepth > 0f ? under.DipDepth : Modes.Gap(over.Class, under.Class) + 2f * PlanningMargin);
        }

        /// <summary>
        /// Half the length along the road over a cutting from rim to rim: the cutting's floor (the dipping road and its shoulders)
        /// and its banks at the bank grade up to the road over it, across at the crossing's angle, and the road's own graded
        /// corridor beyond (Ground holds a corridor round each road sample's end too, which would fill the cutting's top).
        /// </summary>
        public static float CuttingHalfSpan(Layout layout, Crossing crossing)
        {
            var over = layout.Strands[crossing.Over];
            var under = layout.Strands[crossing.Under];
            float depth = math.max(0f, HeightAt(over, crossing.OverStation) - HeightAt(under, crossing.UnderStation));
            float top = under.HalfWidth + Standards.Shoulder + depth / Standards.BankGrade + over.HalfWidth + Standards.Shoulder + 2f;
            return (top + over.HalfWidth * math.sqrt(math.max(0f, 1f - crossing.Sine * crossing.Sine))) / crossing.Sine;
        }

        /// <summary>
        /// The stretches of a road held at crossing height, each ending where a piece can end: a crossing's span, spans closer
        /// than a piece merged into one, and a span ending just short of a node carried on to it (a piece can't end between
        /// them, and the straight deck from a lower node would dip over the road).
        /// </summary>
        public static List<(float From, float To, float Required)> HeldStretches(Layout layout, Strand strand, List<Crossing> crossings, bool heights)
        {
            var stretches = new List<(float From, float To, float Required)>();
            foreach (var crossing in crossings)
            {
                // A crossing whose road below drops into a tunnel under this one asks no height of it, so it neither lifts this road
                // nor carries another crossing's height along to its nodes, nor stretches its bridge's piece; its pillars are still
                // kept off the road below (NoCutZones). Over a cutting it asks for what the cutting falls short by, if anything.
                if (crossing.Over != strand.Id || (crossing.Dips(layout) && !crossing.Shares(layout))) continue;
                float half = crossing.Span(strand, UnderHalfWidth(layout, crossing));
                if (strand.Corridor < 100 && strand.Role == Role.Loop) half += 2f;
                stretches.Add((crossing.OverStation - half, crossing.OverStation + half, heights ? Required(layout, crossing) : 0f));
            }
            if (stretches.Count == 0) return stretches;
            float minimum = Standards.MinimumPiece(strand.Width) + Layout.Step;
            // At least a piece long, so a piece can end at both edges (a shorter one leaves the deck to slope off over the road).
            for (int i = 0; i < stretches.Count; i++)
            {
                var (from, to, required) = stretches[i];
                float grow = math.max(0f, minimum - (to - from)) * 0.5f;
                stretches[i] = (from - grow, to + grow, required);
            }
            stretches.Sort((x, y) => x.From.CompareTo(y.From));
            // A through road doesn't dip between bridges this close: its vertical curves need longer, and the dip reads as a
            // roller coaster.
            bool through = strand.Role == Role.Mainline || strand.Role == Role.Trunk || strand.Role == Role.Collector || strand.Role == Role.Ring;
            // Nor does a flyover (or a crossroad) between two of its crossings unless it can come all the way down and run on the
            // ground a while: a deck that dips and climbs again reads as two bridges with a sag (beauty review, 28 November 2026).
            bool ramp = strand.Role == Role.Direct || strand.Role == Role.SemiDirect || strand.Role == Role.Loop || strand.Role == Role.Crossroad;
            // ponytail: not where two highways cross: there a held deck runs over the main lines beside it long enough that no
            // pillar can stand under it (pieces over 80 m). Upgrade: hold the deck only where it is clear of the roads below.
            bool held = layout.Site.Kind != SiteKind.System4;
            float gap = through ? math.max(minimum, ThroughDip) : minimum;
            // A highway ring (a network's hub) lifted anywhere is lifted all round: one level, as a rotary's deck is, and so is a
            // two-level roundabout's raised over its street (one that sits on the ground over a cutting follows the land). A
            // service interchange's street roundabout follows the land between the roads it crosses, as any road does.
            bool deck = strand.Role == Role.Ring && strand.Tier > 0 && !crossings.Exists(crossing => crossing.Over == strand.Id && Dip(layout, crossing));
            if (strand.Role == Role.Ring && (strand.Class == LegClass.Highway || deck) && (heights || !deck))
            {
                float most = float.MinValue;
                foreach (var stretch in stretches) most = math.max(most, stretch.Required);
                return new List<(float From, float To, float Required)> { (0f, strand.Path.Length, most) };
            }
            // A road over cuttings stays on its ground between them, and a raised roundabout is held level all round anyway: each
            // of their stretches is the deck over one road, kept apart so its pieces end at its edges.
            bool separate = deck || crossings.Exists(crossing => crossing.Over == strand.Id && Dip(layout, crossing));
            if (separate) gap = 0f;
            var merged = new List<(float From, float To, float Required)> { stretches[0] };
            for (int i = 1; i < stretches.Count; i++)
            {
                var last = merged[merged.Count - 1];
                if (stretches[i].From - last.To < gap || stretches[i].From <= last.To) merged[merged.Count - 1] = (last.From, math.max(last.To, stretches[i].To), math.max(last.Required, stretches[i].Required));
                // A flyover too close to come down between two crossings stays up between them, its deck running straight from
                // one crossing's height to the other's (held in steps the grade smooths; each crossing keeps its own height, so
                // neither end is held higher than it was).
                else if (ramp && held && !separate && stretches[i].From - last.To < RampDip(strand) && !Passes(crossings, strand, last.To, stretches[i].From))
                {
                    const int steps = 4;
                    for (int k = 0; k < steps; k++)
                        merged.Add((math.lerp(last.To, stretches[i].From, k / (float)steps), math.lerp(last.To, stretches[i].From, (k + 1) / (float)steps),
                            math.lerp(last.Required, stretches[i].Required, k / (float)(steps - 1))));
                    merged.Add(stretches[i]);
                }
                else merged.Add(stretches[i]);
            }
            // Nodes and the leads beside them: a ramp's lead runs beside this road from its node, and no piece may end there, so
            // a stretch that reaches into a lead carries on to the lead's node.
            var nodes = new List<(float Station, float Before, float After, int Node)> { (0f, 0f, 0f, strand.StartNode), (strand.Path.Length, 0f, 0f, strand.EndNode) };
            foreach (var attachment in strand.Attachments)
            {
                float before = 0f, after = 0f;
                // On a street interchange an angled slip road's straight lead leaves across the street (not alongside it), so
                // use SlipZone instead of pulling the bridge deck flat out to the junction.
                if (strand.Tier > 0 && attachment.Kind == NodeKind.Terminal)
                {
                    if (layout.SlipZone(attachment.Node, out float slipFrom, out float slipTo))
                    {
                        before = math.max(0f, attachment.Station - slipFrom);
                        after = math.max(0f, slipTo - attachment.Station);
                    }
                }
                else
                {
                    foreach (var other in layout.Strands)
                    {
                        if (other.StartNode == attachment.Node && other.Id != strand.Id) after = math.max(after, other.LeadStart);
                        if (other.EndNode == attachment.Node && other.Id != strand.Id) before = math.max(before, other.LeadEnd);
                    }
                }
                nodes.Add((attachment.Station, before, after, attachment.Node));
            }
            // A lead's zone reaches past its end by the road's node offset (no piece end until the roads have parted, GameShapes).
            float offset = GameShapes.NodeOffset(strand.Role, strand.Class, strand.Width, strand.Prefab) + 1f;
            for (int i = 0; i < merged.Count; i++)
            {
                var (from, to, required) = merged[i];
                foreach (var (node, lead, trail, id) in nodes)
                {
                    float before = lead > 0f ? lead + offset : 0f, after = trail > 0f ? trail + offset : 0f;
                    // No piece can end within the node's room (its cut and this road's offset, GameShapes): carried on to it.
                    float room = math.max(minimum, GameShapes.Cut(layout, strand, id) + offset);
                    // Carried on to a node, the stretch also reaches a room's length back from it, so its other end can be a piece end.
                    bool junction = room > minimum + 0.01f;
                    if (node > to && node - before - to < room) { to = node; if (junction) from = math.min(from, node - room); }
                    if (node < from && from - (node + after) < room) { from = node; if (junction) to = math.max(to, node + room); }
                    // A stretch ending inside the zone after a node (or starting inside the one before it) carries on through it.
                    if (after > 0f && node <= to && to < node + after) to = node + after;
                    if (before > 0f && node >= from && from > node - before) from = node - before;
                }
                merged[i] = (math.max(0f, from), math.min(strand.Path.Length, to), required);
            }
            return merged;
        }

        private static float GroundNear(Strand strand, float2 point)
        {
            float nearest = float.MaxValue, ground = 0f;
            for (int k = 0; k < strand.Points.Length; k++)
            {
                float distance = math.distancesq(strand.Points[k], point);
                if (distance < nearest) { nearest = distance; ground = strand.Original[k]; }
            }
            return ground;
        }

        /// <summary>The least run of a through road between two of its bridges for it to come down in between.</summary>
        private const float ThroughDip = 150f;

        /// <summary>Whether a road passes under another between two of its stations (then it comes down between its bridges).</summary>
        private static bool Passes(List<Crossing> crossings, Strand strand, float from, float to)
        {
            foreach (var crossing in crossings)
                if (crossing.Under == strand.Id && crossing.Fixed == null && crossing.UnderStation > from && crossing.UnderStation < to) return true;
            return false;
        }

        /// <summary>The least run of a ramp between two of its bridges for it to come down in between: down and up at its grade, and 60 m on the ground.</summary>
        private static float RampDip(Strand strand) => 2f * (Standards.CrossingGap + PlanningMargin) / math.max(0.02f, strand.Grade) + 60f;

        /// <summary>The cost of a vertical choice: bridge deck, height, earth moved, levels, weighted by the Priority.</summary>
        private static float VerticalCost(Layout layout, List<Crossing> crossings, Weights weights)
        {
            MarkBridges(layout, crossings);
            float deck = 0f, earth = 0f, highest = 0f;
            foreach (var strand in layout.Strands)
                for (int k = 1; k < strand.Points.Length; k++)
                {
                    float run = strand.Stations[k] - strand.Stations[k - 1];
                    float rise = strand.Heights[k] - strand.Original[k];
                    highest = math.max(highest, rise);
                    // A tunnel costs about twice a bridge's deck to build and keep (GAME-FACTS 1: tunnel and elevated prices).
                    if (strand.Tunnel[k]) deck += 2f * run * strand.Width;
                    else if (strand.Bridge[k]) deck += run * strand.Width;
                    else earth += math.abs(rise) * (strand.Width + 2f * Standards.Shoulder + math.abs(rise) / Standards.BankGrade) * run;
                }
            return weights[Term.BridgeArea] * deck / Score.Scale(Term.BridgeArea) + weights[Term.Earthwork] * earth / Score.Scale(Term.Earthwork)
                + weights[Term.Height] * highest / Score.Scale(Term.Height) + weights[Term.Levels] * LevelCount(layout, crossings) / Score.Scale(Term.Levels);
        }

        /// <summary>
        /// Road levels at the busiest point (as the catalogue counts them): at each crossing, the distinct heights of every
        /// road passing within a few metres, a band of 5 m apart counting as a level.
        /// </summary>
        public static int LevelCount(Layout layout, List<Crossing> crossings)
        {
            int most = 1;
            var heights = new List<float>();
            foreach (var crossing in crossings)
            {
                if (crossing.Fixed != null) continue;
                float2 point = layout.Strands[crossing.Over].Path.PointAt(crossing.OverStation);
                heights.Clear();
                foreach (var strand in layout.Strands)
                {
                    float nearest = float.MaxValue, height = 0f;
                    for (int k = 0; k < strand.Points.Length; k++)
                    {
                        float distance = math.distancesq(strand.Points[k], point);
                        if (distance < nearest) { nearest = distance; height = strand.Heights[k]; }
                    }
                    // A track or path down in a cutting or tunnel is out of sight under the stack, not a level of it.
                    if (math.sqrt(nearest) <= strand.HalfWidth + 6f && !(Modes.Dips(strand.Class) && height < GroundNear(strand, point) - 2f)) heights.Add(height);
                }
                heights.Sort();
                int levels = heights.Count > 0 ? 1 : 0;
                for (int i = 1; i < heights.Count; i++) if (heights[i] - heights[i - 1] >= 5f) levels++;
                most = math.max(most, levels);
            }
            return most;
        }
    }
}
