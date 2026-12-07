// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>How a street interchange separates its streets (StreetDesigns).</summary>
    internal enum StreetForm
    {
        /// <summary>The street that carries on bridges over the other; its slip roads meet the other at junctions (an urban diamond).</summary>
        Flyover,
        /// <summary>The street that carries on bridges half way over the other while the other dips half way into a cutting, halving both climbs.</summary>
        SplitLevel,
        /// <summary>The street that carries on drops under the other in a cutting, with the same slip roads.</summary>
        Underpass,
        /// <summary>The street that carries on passes under a roundabout that the other street and every slip road meet.</summary>
        Roundabout,
        /// <summary>The same roundabout on the ground, the street that carries on passing under it in a cutting.</summary>
        SunkRoundabout,
    }

    /// <summary>
    /// Interchanges where only streets meet: two streets crossing, or three meeting as a T or a Y. Every street keeps its own
    /// prefab and stays two-way right through (its bus and bike lanes and pavements carry on), and every turn is made on
    /// one-way street slip roads that meet the streets at plain junctions; nothing is a highway ramp, and nothing is a grid of T
    /// junctions. The street that carries on (the busier of two crossing; the two that line up at a T or Y) is grade-separated
    /// from the rest:
    /// - Flyover: it bridges over the other street (or the stem's line, carried on under it to a frontage road on the far side)
    ///   and comes back down before its slip roads, which run down to two junctions on the other street (an urban diamond).
    /// - Underpass: the same slip roads, the street dropping under the other in a cutting instead (where bridging costs more
    ///   than digging, or the ground suits it).
    /// - Two-level roundabout: it passes under a roundabout (raised on its own deck, or on the ground with the street in a
    ///   cutting) that the other street and every slip road meet. A real roundabout, sized so every junction on it has room.
    /// Each is the grammar's parts, placed by the same search as every other design (anchors, connectors, levels, ground,
    /// pieces, rules); none is a template.
    /// </summary>
    internal static class StreetDesigns
    {
        /// <summary>Two of three streets carry on as one when they bend this much at most (a Y's arms included).</summary>
        public const float ThroughDegrees = 60f;

        public const string FlyoverName = "Street flyover", UnderpassName = "Street underpass", RoundaboutName = "Two-level roundabout";

        /// <summary>A slip road leaves or joins the street that carries on at a junction this far off its line, leaning with the traffic.</summary>
        private const float SlipDegrees = 45f;

        /// <summary>How far off square a slip road may meet the other street at a skewed diamond's junction, degrees.</summary>
        private const float MostSkew = 40f;

        /// <summary>How a slip road meets a roundabout: nearly radial, a little with the traffic going round (as ServiceRings).</summary>
        private const float RingApproach = 70f;

        /// <summary>The tightest a slip road may curve: the street's least radius (Modes.LeastRadius) with a little to spare over the rule's 34 m.</summary>
        private const float LeastSlipRadius = 36f;

        /// <summary>Junction to junction round a roundabout (Layout.RingGap) with a little to spare, so the search can place them all.</summary>
        private const float RingSpacing = Layout.RingGap + 2f;

        public static void Enumerate(Site site, List<Design> designs)
        {
            var forms = new[] { StreetForm.Flyover, StreetForm.Underpass, StreetForm.Roundabout, StreetForm.SunkRoundabout };
            foreach (var (a, b, stem) in MainPairs(site))
            {
                foreach (var form in forms)
                    foreach (bool spread in new[] { false, true })
                        designs.Add(new Design { Kind = site.Kind, Street = form, MainA = a, MainB = b, Stem = stem, Spread = spread });
                // On a tight spot with ground shaping on, split the grade separation between a low bridge and a shallow cutting so
                // both climbs are half as long and the slip-road junctions stay on flat ground.
                if (site.Tight && site.Request.ShapeGround)
                    designs.Add(new Design { Kind = site.Kind, Street = StreetForm.SplitLevel, MainA = a, MainB = b, Stem = stem });
            }
        }

        /// <summary>
        /// The streets that carry on. Two crossing: the busier (more lanes, then wider); two alike may go either way, and the
        /// search chooses. On a tight spot either undivided street is tried so a shorter busy leg doesn't block a crossing that fits.
        /// Three meeting: every pair that lines up within <see cref="ThroughDegrees"/> (a T has one, a Y up to three).
        /// </summary>
        private static IEnumerable<(int A, int B, int Stem)> MainPairs(Site site)
        {
            var legs = site.Legs;
            if (site.Kind == SiteKind.Street4)
            {
                float first = Busy(site, legs[0]) + Busy(site, legs[2]), second = Busy(site, legs[1]) + Busy(site, legs[3]);
                // A divided street is never the one that carries on: it meets the other street at a junction as its halves.
                bool firstDivided = !legs[0].TwoWay || !legs[2].TwoWay, secondDivided = !legs[1].TwoWay || !legs[3].TwoWay;
                if (!firstDivided && (first >= second || secondDivided || site.Tight)) yield return (0, 2, -1);
                if (!secondDivided && (second >= first || firstDivided || site.Tight)) yield return (1, 3, -1);
                yield break;
            }
            for (int a = 0; a < 3; a++)
                for (int b = a + 1; b < 3; b++)
                    if (math.abs(Grammar.Turn(legs[a], legs[b])) <= ThroughDegrees + 0.5f && math.abs(Grammar.Turn(legs[b], legs[a])) <= ThroughDegrees + 0.5f)
                        yield return (a, b, 3 - a - b);
        }

        /// <summary>
        /// How much more room each short leg needs for a grade-separated city-road flyover on this street site (as drawn or
        /// rebuilt), e.g. "20 m more to the east, 10 m south"; null when no leg is short for one.
        /// </summary>
        internal static string Short(PlanRequest request)
        {
            var site = new Site((request.Back() ?? request).At(0f, true), considerArterials: true);
            site.ReadLegs();
            if (site.Kind != SiteKind.Street3 && site.Kind != SiteKind.Street4) return null;
            // Tight room per leg: ~155 m along the overpassing street with a split-level cutting (~190 m without ground shaping),
            // ~90 m on a two-way cross leg (junction + end piece) and ~120 m on a divided one (junction + parting + halves).
            float mainNeed = request.ShapeGround ? 155f : 190f;
            const float crossNeed = 90f, dividedNeed = 120f;
            List<(float More, string Side)> best = null;
            float bestMax = float.MaxValue;
            foreach (var (a, b, _) in MainPairs(site))
            {
                var shorts = new List<(float More, string Side)>();
                float worst = 0f;
                foreach (var leg in site.Legs)
                {
                    float need = leg.Index == a || leg.Index == b ? mainNeed : !leg.TwoWay ? dividedNeed : crossNeed;
                    float room = math.distance(leg.Realigned ? leg.OpenMouth : leg.Mouth, site.Centre);
                    if (room >= need) continue;
                    float more = math.ceil((need - room) / 10f) * 10f;
                    shorts.Add((more, Network.Compass(site, leg)));
                    worst = math.max(worst, more);
                }
                if (shorts.Count == 0) return null;
                if (worst < bestMax) { bestMax = worst; best = shorts; }
            }
            if (best == null) return null;
            best.Sort((x, y) => y.More.CompareTo(x.More));
            var parts = best.ConvertAll(x => string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0} m", x.More));
            for (int i = 0; i < parts.Count; i++) parts[i] += (i == 0 ? " more to the " : " ") + best[i].Side;
            return string.Join(", ", parts);
        }

        private static float Busy(Site site, Leg leg) => 100f * (leg.In.Lanes + leg.Out.Lanes) + WidthOf(site, leg);

        private static float WidthOf(Site site, Leg leg)
        {
            var end = site.Request.Ends[leg.In.End];
            return end.Width > 0f ? end.Width : Modes.DefaultWidth(leg.Class, end.LanesIn + end.LanesOut);
        }

        /// <summary>
        /// The one-way street a slip road is built of: the game's one-lane one-way street (16 m with its pavements, GAME-FACTS 10),
        /// or its three-lane one, as wide, where the street that carries on has three lanes or more each way, so its turning
        /// traffic isn't squeezed into fewer lanes (the game names 'Small Road Oneway' a two-lane road, '- 3 lanes' a three-lane one).
        /// </summary>
        private static (string Prefab, int Lanes, float Width) SlipKind(Leg a, Leg b) =>
            math.max(math.max(a.In.Lanes, a.Out.Lanes), math.max(b.In.Lanes, b.Out.Lanes)) >= 3 ? ("Small Road Oneway - 3 lanes", 3, SlipWidth) : ("Small Road Oneway - 1 lane", 1, SlipWidth);

        /// <summary>Both one-way streets a slip road is built of are 16 m kerb to kerb (GAME-FACTS 10).</summary>
        private const float SlipWidth = 16f;

        /// <summary>A slip road's design radius: a city street's 30-50 km/h turn at Compact, an urban arterial's at Realistic.</summary>
        private static float SlipRadius(Standards standards) => math.lerp(40f, 90f, standards.Size);

        private static bool Fail(Layout layout, string why)
        {
            layout.Failure = why;
            return false;
        }

        /// <summary>Builds a street design; false (with the layout's failure set) when it doesn't fit.</summary>
        public static bool Build(Layout layout, Design design)
        {
            var site = layout.Site;
            var standards = layout.Standards;
            var legs = site.Legs;
            bool four = site.Kind == SiteKind.Street4;
            Leg a = legs[design.MainA], b = legs[design.MainB];
            Leg c = four ? legs[(design.MainA + 1) % 4] : legs[design.Stem];
            Leg d = four ? legs[(design.MainA + 3) % 4] : null;
            // A divided other street is always the far one (d): its halves part where the near one's junctions end.
            if (four && !c.TwoWay) (c, d) = (d, c);
            bool divided = four && !d.TwoWay;
            float least = Standards.MinimumRadius(Role.Crossroad);
            // A street that bends through the interchange does so in one long, gentle curve where it can (the largest radius that
            // fits between its ends), not in two tight bends at its ends with a straight between.
            var mainPath = layout.Through(a.In, b.Out, Role.Crossroad, GentlestRadius, least);
            if (mainPath == null) return Fail(layout, "main line: the streets don't line up");
            // The other street right across, or the stem's own line on over (or under) the street it meets.
            var crossPath = four ? layout.Through(c.In, d.Out, Role.Crossroad, GentlestRadius, least) : Path.From(c.In.Point, c.In.Angle).Line(3000f);
            if (crossPath == null) return Fail(layout, "main line: the streets don't line up for a crossing");
            if (!Crossing(mainPath, crossPath, out float mainAt, out float crossAt, out float sine))
                return Fail(layout, "main line: the streets don't cross inside the area");
            if (sine < math.sin(math.radians(30f))) return Fail(layout, "main line: the streets cross too shallowly for a bridge between them");

            var slip = SlipKind(a, b);
            float mainHalf = math.max(WidthOf(site, a), WidthOf(site, b)) * 0.5f, slipHalf = slip.Width * 0.5f;
            float crossHalf = math.max(WidthOf(site, c), four ? WidthOf(site, d) : 0f) * 0.5f;
            float cosine = math.sqrt(math.max(0f, 1f - sine * sine));
            float grade = standards.Grade(Role.Crossroad);
            // Up (or down) a crossing's gap and margins at the street's grade.
            float climb = (Standards.CrossingGap + 1.2f) / grade;
            // A spread design keeps its junctions on the other street further out (or its roundabout bigger).
            float extra = design.Spread ? math.lerp(25f, 60f, standards.Size) : 0f;
            bool ring = design.Street == StreetForm.Roundabout || design.Street == StreetForm.SunkRoundabout;
            bool splitLevel = design.Street == StreetForm.SplitLevel;
            bool dips = design.Street == StreetForm.Underpass || design.Street == StreetForm.SunkRoundabout;
            bool mainOver = design.Street == StreetForm.Flyover || splitLevel;
            var main = Street(layout, mainPath, layout.EndNode(a.In), layout.EndNode(b.Out), a, b, 0);
            main.Tier = mainOver ? 2 : 1;
            main.Dips = dips;
            var junctions = JunctionRoom(main);
            float2 centre = mainPath.PointAt(mainAt);
            var specs = new List<RampSpec>();
            Strand cross = null;
            LayoutNode frontage = null;
            if (!ring)
            {
                // The other street's junctions: past the bridge's pillars and banks, or past the cutting's rim and the other street's
                // own bridge over it (Levels.CuttingHalfSpan), so a junction stands on solid ground.
                float rim = mainHalf + Standards.Shoulder + (Standards.CrossingGap + 1.2f) / Standards.BankGrade + crossHalf + Standards.Shoulder + 2f;
                float first = (dips ? rim + slipHalf + 4f : mainHalf + slipHalf + 14f) / sine + extra;
                float last = first + 30f;
                float maxCrossOut = last;
                if (four && divided)
                {
                    // The divided street's halves part at a node past the far side's junction (the slip roads meet the two-way
                    // street before it, as on any diamond), each half leaving either side of the street's line. On a short leg,
                    // bring the parting node closer to the junction so the two halves keep room to curve out to their ends.
                    float minSplit = crossAt + first + 26f;
                    float split = math.clamp(crossAt + last + 25f, minSplit, math.max(minSplit, crossPath.Length - 75f));
                    if (split > crossPath.Length - 35f) return Fail(layout, "main line: no room past the junctions for the divided street's halves to part");
                    maxCrossOut = math.min(last, split - crossAt - 25f);
                    var nearPath = crossPath.Between(0f, split);
                    var parting = layout.AddNode(NodeKind.Terminal, nearPath.EndPoint);
                    cross = Street(layout, nearPath, layout.EndNode(c.In), parting.Id, c, c, 1);
                    parting.Host = cross.Id;
                    parting.HostStation = nearPath.Length;
                    string why = Halves(layout, d, parting.Id, Plan.Direction(nearPath.EndAngle), mainOver ? 1 : 2);
                    if (why != null) return Fail(layout, why);
                }
                else if (four)
                {
                    cross = Street(layout, crossPath, layout.EndNode(c.In), layout.EndNode(d.Out), c, d, 1);
                }
                else
                {
                    // The stem carries on under (or over) the street to a frontage road on the far side, which takes that
                    // direction's slip roads past it: the far side's turns meet the stem there.
                    float length = crossAt + first + 10f;
                    var stemPath = Path.From(c.In.Point, c.In.Angle).Line(length);
                    if (!site.Inside(stemPath.EndPoint)) return Fail(layout, "main line: no room past the street for the stem's frontage road");
                    frontage = layout.AddNode(NodeKind.Terminal, stemPath.EndPoint);
                    cross = Street(layout, stemPath, layout.EndNode(c.In), frontage.Id, c, c, 1);
                    frontage.Host = cross.Id;
                    frontage.HostStation = stemPath.Length;
                }
                cross.Tier = mainOver ? 1 : 2;
                if (splitLevel)
                {
                    cross.Dips = true;
                    cross.DipDepth = (Standards.CrossingGap + 0.4f) * 0.5f;
                }
                // Along the street that carries on, its slip roads meet it where it is back on its own ground: past its deck over
                // the other street (or its cutting under it), the climb, and its vertical curve.
                float span = (crossHalf + 0.5f) / sine + mainHalf * cosine / sine + 8f;
                float near;
                if (splitLevel)
                {
                    // Only half the height to climb, so the bridge reaches ground in half the distance; pull closer up to the
                    // steepest allowed grade only when a leg is shorter than the gentle 10 % climb needs, raising main.Grade to match.
                    float halfRise = cross.DipDepth + 0.4f;
                    float steepestGrade = Standards.SteepestGrade - 0.01f;
                    float gentle = span + halfRise / grade + 8f;
                    float steepest = span + halfRise / steepestGrade + 6f;
                    float minRoom = junctions.End + junctions.Gap + OffChoice;
                    float avail = math.min(mainAt, mainPath.Length - mainAt) - minRoom;
                    if (avail < gentle)
                    {
                        near = math.max(steepest, avail);
                        main.Grade = math.min(steepestGrade, math.max(grade, halfRise / math.max(1f, near - span - 6f)));
                    }
                    else near = gentle;
                }
                else
                {
                    // On a tight site (the planner's last try) they may meet it while it is still on the lower part of its climb, the
                    // slip roads starting down from there on the same fill or bank.
                    near = span + climb * (site.Tight ? TightClimb : 1f) + 15f;
                }
                float2 crossHeading = Plan.Direction(crossPath.AngleAt(crossAt));
                for (int t = 1; t >= -1; t -= 2)
                {
                    float2 heading = Plan.Direction(mainPath.AngleAt(mainAt)) * t;
                    // Which way along the other street leads to this direction's right, and which side of it the traffic comes from.
                    int outward = Plan.Cross(heading, cross.Path.PointAt(math.min(cross.Path.Length, crossAt + 30f)) - centre) < 0f ? 1 : -1;
                    int upstreamSide = Plan.Cross(crossHeading, -heading) > 0f ? 1 : -1;
                    var off = Slip(layout, slip, "the slip road off the street from the " + Network.Compass(site, t > 0 ? a : b));
                    var on = Slip(layout, slip, "the slip road onto the street to the " + Network.Compass(site, t > 0 ? b : a));
                    off.Start = OnMain(layout, main, mainAt, near, t, true);
                    on.End = OnMain(layout, main, mainAt, near, t, false);
                    if (frontage != null && outward > 0)
                    {
                        // The frontage road: square across the stem's end, running on the way this direction's traffic goes.
                        float2 along = Plan.Left(Plan.Direction(cross.Path.EndAngle));
                        if (math.dot(along, heading) < 0f) along = -along;
                        off.End = Anchor.At(frontage.Id, Plan.Angle(along));
                        on.Start = Anchor.At(frontage.Id, Plan.Angle(along));
                    }
                    else
                    {
                        // A diamond's junction: the slip road off arrives from upstream, the one on leaves downstream, one crossroads.
                        // Both run along the street that carries on as they meet the other (square on where the streets cross
                        // square), so on a skewed crossing a slip road in the narrow corner needn't swing out and back in an S.
                        float farOut = outward > 0 && four && divided ? maxCrossOut : last;
                        float from = crossAt + outward * first, to = crossAt + outward * farOut;
                        int share = t > 0 ? 0 : 1;
                        float along = math.dot(heading, crossHeading * outward);
                        float offApproach = math.clamp(math.degrees(math.acos(math.clamp(-along, -1f, 1f))), 90f - MostSkew, 90f + MostSkew);
                        float onApproach = math.clamp(math.degrees(math.acos(math.clamp(along, -1f, 1f))), 90f - MostSkew, 90f + MostSkew);
                        off.End = Anchor.Terminal(cross.Id, math.min(from, to), math.max(from, to), upstreamSide, share, outward, offApproach);
                        on.Start = Anchor.Terminal(cross.Id, math.min(from, to), math.max(from, to), -upstreamSide, share, outward, onApproach);
                        // Its straight off the other street runs until the slip road is clear of that street beside it (a 36 m
                        // street needs 27 m, more than a junction's usual lead).
                        off.End.Lead = (crossHalf + slipHalf + 3f) / math.sin(math.radians(offApproach));
                        on.Start.Lead = (crossHalf + slipHalf + 3f) / math.sin(math.radians(onApproach));
                    }
                    specs.Add(off);
                    specs.Add(on);
                }
            }
            else
            {
                // The roundabout: centred on the crossing, big enough that the junctions in the narrowest corner keep their room.
                // Each street's arms as the roundabout meets them (a bending street's arms aren't its line at the middle), sized
                // round the narrowest corner: from the street's bridge to a slip road's junction the deck over the street, its
                // pillar room and a piece's room (Pieces); from that junction to the other street's, a junction's room.
                float clearOfMain = mainHalf + 35f;
                float radius = math.lerp(42f, 60f, standards.Size) + (design.Spread ? 15f : 0f);
                float2 towardsC = default, towardsD = default, armA = default, armB = default;
                for (int round = 0; round < 3; round++)
                {
                    towardsC = math.normalizesafe(crossPath.PointAt(math.max(0f, crossAt - radius)) - centre);
                    towardsD = four ? math.normalizesafe(crossPath.PointAt(math.min(crossPath.Length, crossAt + radius)) - centre) : float2.zero;
                    armA = math.normalizesafe(mainPath.PointAt(math.max(0f, mainAt - radius)) - centre);
                    armB = math.normalizesafe(mainPath.PointAt(math.min(mainPath.Length, mainAt + radius)) - centre);
                    float narrowest = math.PI;
                    foreach (var arm in four ? new[] { towardsC, towardsD } : new[] { towardsC })
                        foreach (var mainArm in new[] { armA, armB })
                            narrowest = math.min(narrowest, math.acos(math.clamp(math.dot(arm, mainArm), -1f, 1f)));
                    radius = math.max(radius, (clearOfMain + RingSpacing + 12f) / math.max(0.2f, narrowest));
                }
                if (math.distance(a.In.Point, centre) < radius + 60f || math.distance(b.Out.Point, centre) < radius + 60f || math.distance(c.In.Point, centre) < radius + 60f)
                    return Fail(layout, "roundabout: no room for it between the streets' ends");
                var dress = new Strand { Prefab = c.Prefab, Class = c.Class };
                var roundabout = ServiceRings.Ring(layout, centre, radius, Plan.Angle(towardsC), dress, out var closure);
                roundabout.Tier = 2;
                float ringStart = Plan.Angle(towardsC);
                var toRing = ServiceRings.Link(c.In.Point, c.In.Angle, closure.Position, Plan.Angle(-towardsC), standards.CrossroadRadius, least);
                if (toRing == null) return Fail(layout, "roundabout: the other street can't reach it");
                Street(layout, toRing, layout.EndNode(c.In), closure.Id, c, c, 1);
                if (four)
                {
                    float station = ServiceRings.Station(Plan.Angle(towardsD), ringStart, radius);
                    var farJunction = layout.AddNode(NodeKind.Junction, roundabout.Path.PointAt(station), roundabout.Id, station);
                    if (divided)
                    {
                        string why = Halves(layout, d, farJunction.Id, towardsD, 1);
                        if (why != null) return Fail(layout, why);
                    }
                    else
                    {
                        var fromRing = ServiceRings.Link(farJunction.Position, Plan.Angle(towardsD), d.Out.Point, d.Out.Angle, standards.CrossroadRadius, least);
                        if (fromRing == null) return Fail(layout, "roundabout: the other street can't leave it");
                        Street(layout, fromRing, farJunction.Id, layout.EndNode(d.Out), d, d, 1);
                    }
                }
                // A slip road climbs from the street to the raised roundabout over its own length (its far end sits some way round
                // the roundabout), or climbs out of the street's cutting to the roundabout on the ground once the street is half
                // way up: it meets the street that far out.
                float near = dips ? radius + mainHalf + 8f + climb * 0.5f + 15f : radius * 0.6f + climb;
                for (int t = 1; t >= -1; t -= 2)
                {
                    // This direction's traffic arrives along one arm and leaves along the other.
                    float2 upArm = t > 0 ? armA : armB, downArm = t > 0 ? armB : armA;
                    float2 heading = math.normalizesafe(downArm - upArm);
                    float2 right = -Plan.Left(heading);
                    // The corners on this direction's right, upstream and downstream: between the street's arm and the other street's
                    // (or, with no other street on that side, the two corners' shared middle).
                    float2 rightArm = right;
                    bool leg = true;
                    if (Plan.Cross(heading, towardsC) < 0f) rightArm = towardsC;
                    else if (four && Plan.Cross(heading, towardsD) < 0f) rightArm = towardsD;
                    else leg = false;
                    (float, float) Corner(float2 mainArm)
                    {
                        float from = Plan.Angle(mainArm), turn = Plan.Wrap(Plan.Angle(rightArm) - from), sign = math.sign(turn);
                        float near = from + sign * clearOfMain / radius, far = from + turn - sign * (leg ? RingSpacing : RingSpacing * 0.5f) / radius;
                        return Range(ServiceRings.Station(near, ringStart, radius), ServiceRings.Station(far, ringStart, radius));
                    }
                    var off = Slip(layout, slip, "the slip road off the street from the " + Network.Compass(site, t > 0 ? a : b));
                    var on = Slip(layout, slip, "the slip road onto the street to the " + Network.Compass(site, t > 0 ? b : a));
                    off.Start = OnMain(layout, main, mainAt, near, t, true);
                    var (lo, hi) = Corner(upArm);
                    off.End = Anchor.Terminal(roundabout.Id, lo, hi, -1, -1, -1, RingApproach);
                    (lo, hi) = Corner(downArm);
                    on.Start = Anchor.Terminal(roundabout.Id, lo, hi, -1, -1, 1, RingApproach);
                    on.End = OnMain(layout, main, mainAt, near, t, false);
                    specs.Add(off);
                    specs.Add(on);
                }
            }
            layout.BaseNodes = layout.Nodes.Count;
            // The slip roads on first, each nearest the crossing; then each slip road off, a junction's room further out from the
            // one on beside it on the same side of the crossing (on the street's other side, so the two are never one crossroads
            // that slip road traffic could drive straight across).
            float gap = junctions.Gap;
            var onAt = new Dictionary<bool, float>();
            foreach (bool onFirst in new[] { true, false })
                foreach (var spec in specs)
                {
                    bool isOn = spec.End.Kind == AnchorKind.Terminal && spec.End.Host == main.Id;
                    if (isOn != onFirst) continue;
                    if (!isOn && spec.Start.Kind == AnchorKind.Terminal && spec.Start.Host == main.Id)
                    {
                        bool after = spec.Start.From > mainAt;
                        if (onAt.TryGetValue(after, out float placed))
                        {
                            if (after) { spec.Start.From = math.max(spec.Start.From, placed + gap); spec.Start.To = spec.Start.From + Window; }
                            else { spec.Start.To = math.min(spec.Start.To, placed - gap); spec.Start.From = spec.Start.To - Window; }
                            spec.Start.From = math.max(0f, spec.Start.From);
                            spec.Start.To = math.min(main.Path.Length, spec.Start.To);
                        }
                    }
                    if (cross != null)
                    {
                        Grammar.Resolve(layout, cross, spec.Start, true);
                        Grammar.Resolve(layout, cross, spec.End, false);
                    }
                    var strand = layout.Place(spec);
                    if (strand == null) return false;
                    if (isOn)
                    {
                        float station = layout.Nodes[strand.EndNode].HostStation;
                        onAt[station > mainAt] = station;
                    }
                }
            return true;
        }

        private static (float, float) Range(float a, float b) => a <= b ? (a, b) : (b, a);

        /// <summary>How much of its climb the street has made where a tight site's slip roads meet it (the rest is on their own fill).</summary>
        private const float TightClimb = 0.6f;

        /// <summary>The radius a street bending through the interchange is first tried at (Layout.Through narrows it until it fits).</summary>
        private const float GentlestRadius = 800f;

        /// <summary>How far along the street a slip road's junction may be placed, metres.</summary>
        private const float Window = 45f;

        /// <summary>The stretch of street the one on always leaves for the one off beyond it, metres.</summary>
        private const float OffChoice = 6f;

        /// <summary>
        /// A slip road's junction on the street that carries on, for traffic along it (<paramref name="travel"/> +1 the way its
        /// line runs, −1 against): the slip road off leaves before the crossing, the one on joins after it, both on the right and
        /// leaning with the traffic.
        /// </summary>
        private static Anchor OnMain(Layout layout, Strand main, float at, float near, int travel, bool off)
        {
            // Each side of the crossing has one direction's slip road off and the other's on, on opposite sides of the street.
            // The one on sits nearer the crossing; the one off leaves the approaching traffic further out (Build narrows it to a
            // junction's room past the one on, once that is placed).
            var junctions = JunctionRoom(main);
            if (off) near += junctions.Gap;
            float far = near + Window;
            bool before = off == (travel > 0);
            float from = before ? at - far : at + near, to = before ? at - near : at + far;
            // The one on leaves the one off its junction's room further out, a few places to choose from, and its room from the
            // street's end (Layout.TerminalSpacing), or the one off finds no place on a short street.
            float room = off ? junctions.End : junctions.End + junctions.Gap + OffChoice;
            var anchor = Anchor.Terminal(main.Id, math.max(room, from), math.min(main.Path.Length - room, to), -travel, -1, off ? travel : -travel, SlipDegrees);
            // Its straight off the street runs until the slip road is clear of the street beside it.
            anchor.Lead = (main.HalfWidth + SlipWidth * 0.5f + 3f) / math.sin(math.radians(SlipDegrees));
            return anchor;
        }

        /// <summary>
        /// The street a slip road meets: how far apart the slip road off and the one on beside it need their junctions, and how
        /// far one sits from an open end. A city road keeps the fixed gaps. A street that keeps a highway's prefab at either end
        /// (highways read as city roads, Planner.AsStreets) is cut back at a junction by the highway's node offset and the corner
        /// (GameShapes): on a 4-lane two-way highway 51 m on a slip road's sharp side (its 45° to the street) and 30 m on its wide
        /// side. On either side of the crossing the one off faces the one on with its sharp side, and the one on faces back with
        /// its wide side, so the two need about 81 m between them, not 47; an open end faces a junction's wide side.
        /// Layout.HighwayStreetRoom checks each junction exactly.
        /// </summary>
        private static (float Gap, float End) JunctionRoom(Strand main)
        {
            float offset = math.max(GameShapes.NodeOffset(main.Role, main.Class, main.Width, main.Prefab), GameShapes.NodeOffset(main.Role, main.Class, main.Width, main.EndPrefab));
            if (offset <= 0f) return (Layout.StreetJunctionGap + 2f, Layout.TerminalEndGap);
            float slant = math.radians(SlipDegrees);
            // As GameShapes.CutOf reads a junction: the street through it both ways, and the slip road at its angle.
            var roads = new List<(float2, float, float, int)>
            {
                (new float2(1f, 0f), main.HalfWidth + 0.5f, offset, main.Id), (new float2(-1f, 0f), main.HalfWidth + 0.5f, offset, main.Id),
                (new float2(math.cos(slant), math.sin(slant)), SlipWidth * 0.5f + 0.5f, 0f, -1),
            };
            float sharp = GameShapes.Cut(0, roads, true, out _), wide = GameShapes.Cut(1, roads, true, out _);
            return (sharp + wide + 2f, math.max(Layout.TerminalEndGap, offset + wide + 2f));
        }

        private static RampSpec Slip(Layout layout, (string Prefab, int Lanes, float Width) kind, string name)
        {
            var standards = layout.Standards;
            return new RampSpec
            {
                Name = name, Role = Role.Diagonal, Form = RampForm.Diagonal, Radius = SlipRadius(standards), LeastRadius = LeastSlipRadius,
                Prefab = kind.Prefab, Lanes = kind.Lanes, Width = kind.Width, Class = LegClass.Local, Grade = standards.Grade(Role.Crossroad),
            };
        }

        /// <summary>
        /// A divided street's two halves leave their node this many degrees off the street's line (twice this between them; a
        /// street parting into two one-way roads needs 18°, GAME-FACTS 21), tried in order: 25° first when the leg is long,
        /// up to 29° (keeping over 150° to the trunk behind it so the trunk takes no corner cut) when short, then narrower ones.
        /// </summary>
        private static readonly (float Splay, float Lead)[] HalfShapes = { (25f, 15f), (29f, 10f), (25f, 10f), (18f, 15f), (18f, 10f), (12f, 10f) };

        /// <summary>
        /// A divided street's two one-way halves from one node out to their own ends, each leaving on its own side of the other
        /// (<paramref name="ahead"/> is the street's line, pointing away from the node); null when they fit, else why not.
        /// </summary>
        internal static string Halves(Layout layout, Leg leg, int node, float2 ahead, int tier)
        {
            var site = layout.Site;
            float2 point = layout.Nodes[node].Position, left = Plan.Left(ahead);
            float radius = Modes.DesignRadius(leg.Class, site.Standards);
            float offsetIn = GameShapes.NodeOffset(Role.Crossroad, leg.Class, leg.In.Width, leg.In.Prefab);
            float offsetOut = GameShapes.NodeOffset(Role.Crossroad, leg.Class, leg.Out.Width, leg.Out.Prefab);
            var host = layout.Nodes[node].Host >= 0 ? layout.Strands[layout.Nodes[node].Host] : null;
            float offsetHost = host != null ? GameShapes.NodeOffset(host.Role, host.Class, host.Width, host.Prefab) : 0f;
            float jointOffset = math.max(offsetHost, math.max(offsetIn, offsetOut));
            string why = null;
            foreach (var (splayDegrees, lead) in HalfShapes)
            {
                float splay = math.radians(splayDegrees);
                var paths = new Path[2];
                why = null;
                for (int index = 0; index < 2 && why == null; index++)
                {
                    bool inbound = index == 0;
                    var carriage = inbound ? leg.In : leg.Out;
                    var other = inbound ? leg.Out : leg.In;
                    float side = Plan.Cross(ahead, carriage.Point - other.Point) > 0f ? 1f : -1f;
                    float2 away = ahead * math.cos(splay) + left * side * math.sin(splay);
                    float least = math.max(Standards.MinimumRadius(Role.Crossroad), carriage.Width + 6f);
                    var curve = inbound
                        ? Connect(carriage.Point, carriage.Angle, point + away * lead, Plan.Angle(-away), radius, least)
                        : Connect(point + away * lead, Plan.Angle(away), carriage.Point, carriage.Angle, radius, least);
                    if (curve == null) { why = "main line: the divided street's halves can't part between the junction and their ends"; break; }
                    paths[index] = inbound ? Path.From(carriage.Point, carriage.Angle).Then(curve).Line(lead) : Path.From(point, Plan.Angle(away)).Line(lead).Then(curve);
                    // Make sure the half is long enough for its parting-node corner cut and its far open-end offset (GameShapes.Cut).
                    float between = 2f * splay;
                    float cut = jointOffset + (other.Width * 0.5f + 0.5f + jointOffset + (carriage.Width * 0.5f + 0.5f) * math.cos(between)) / math.max(math.sin(math.radians(15f)), math.sin(between));
                    float farOffset = inbound ? offsetIn : offsetOut;
                    if (paths[index].Length < cut + farOffset + 1f) { why = "main line: the divided street's halves are too short for their split node"; break; }
                    if (layout.Outside(paths[index].Sample(Layout.Step, out _)) is string outside) why = "main line: the divided street's half: " + outside;
                }
                if (why != null) continue;
                for (int index = 0; index < 2; index++)
                {
                    bool inbound = index == 0;
                    var carriage = inbound ? leg.In : leg.Out;
                    var strand = layout.AddStrand(Role.Crossroad, paths[index], inbound ? layout.EndNode(carriage) : node, inbound ? node : layout.EndNode(carriage),
                        carriage.Lanes, carriage.Width, carriage.Prefab, 1);
                    strand.EndPrefab = carriage.Prefab;
                    strand.TwoWay = false;
                    strand.Class = leg.Class;
                    strand.Grade = layout.Standards.Grade(Role.Crossroad);
                    strand.Tier = tier;
                }
                return null;
            }
            return why;
        }

        /// <summary>The best curve from one pose to another: circle, straight, circle at the largest radius that reaches, no loops.</summary>
        private static Path Connect(float2 from, float fromAngle, float2 to, float toAngle, float radius, float least)
        {
            float expected = Plan.Wrap(toAngle - fromAngle);
            for (float scale = 1f; ; scale *= 0.8f)
            {
                float r = math.max(least, radius * scale);
                Path best = null;
                foreach (var (s0, s1) in Layout.AllKinds)
                {
                    var csc = Path.Csc(from, fromAngle, to, toAngle, s0 * r, s1 * r);
                    if (csc == null || math.distance(csc.EndPoint, to) > 0.5f || math.abs(csc.Turn - expected) > 0.05f) continue;
                    float turning = 0f;
                    foreach (var segment in csc.Segments) turning += math.abs(segment.Curvature) * segment.Length;
                    if (turning > math.abs(expected) + math.PI * 0.5f) continue;
                    if (best == null || csc.Length < best.Length) best = csc;
                }
                if (best != null) return best;
                if (r <= least) return null;
            }
        }

        /// <summary>A two-way street through the interchange with its own prefab (its far half the far end's), lanes and class.</summary>
        private static Strand Street(Layout layout, Path path, int from, int to, Leg start, Leg end, int corridor)
        {
            var site = layout.Site;
            // A street whose two ends differ (a small road carrying on as a wider one) is planned at the wider end's lanes and
            // width, so every clearance, corridor and pillar check holds for the prefab the game builds on either half.
            int lanes = math.max(start.In.Lanes + start.Out.Lanes, end.In.Lanes + end.Out.Lanes);
            var strand = layout.AddStrand(Role.Crossroad, path, from, to, lanes, math.max(WidthOf(site, start), WidthOf(site, end)), start.Prefab, corridor);
            strand.EndPrefab = end.Prefab;
            strand.TwoWay = true;
            strand.Class = start.Class;
            strand.Grade = layout.Standards.Grade(Role.Crossroad);
            return strand;
        }

        /// <summary>Where two lines cross first: stations on each and the sine of the angle between them.</summary>
        private static bool Crossing(Path a, Path b, out float atA, out float atB, out float sine)
        {
            atA = atB = sine = 0f;
            var pointsA = a.Sample(Layout.Step, out var stationsA);
            var pointsB = b.Sample(Layout.Step, out var stationsB);
            for (int i = 0; i + 1 < pointsA.Length; i++)
                for (int j = 0; j + 1 < pointsB.Length; j++)
                    if (Plan.Intersect(pointsA[i], pointsA[i + 1], pointsB[j], pointsB[j + 1], out float alongA, out float alongB))
                    {
                        atA = math.lerp(stationsA[i], stationsA[i + 1], alongA);
                        atB = math.lerp(stationsB[j], stationsB[j + 1], alongB);
                        sine = math.abs(Plan.Cross(math.normalizesafe(pointsA[i + 1] - pointsA[i]), math.normalizesafe(pointsB[j + 1] - pointsB[j])));
                        return true;
                    }
            return false;
        }
    }
}
