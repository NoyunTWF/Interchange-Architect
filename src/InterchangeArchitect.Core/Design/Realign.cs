// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>
    /// The interchange's own frame. Players' highways rarely end aimed at one point: they bend through the gap, arrive skewed,
    /// or sit off to one side. An engineer lays the interchange out on a clean frame (each highway straight through one
    /// crossing point, every leg aimed at it) and swings each real road onto its leg of the frame with an approach: a
    /// straight and one arc where the road's own line meets the frame's, or a reverse curve where it never does. The frame is
    /// searched: crossing points round the middle of the ends and each highway's direction round its own line, judged by the
    /// room every leg keeps before the crossing, the angles between neighbouring legs there, and how far and how tightly the
    /// approaches bend.
    /// </summary>
    internal sealed partial class Site
    {
        /// <summary>Legs whose lines pass within this of the junction's middle, and highways bending less than this, are already
        /// on a clean frame: they stay exactly as drawn.</summary>
        private const float CleanMetres = 2f, CleanDegrees = 2f;

        /// <summary>How many of the best-scoring frames the search keeps while it looks.</summary>
        private const int TopKept = 24;

        /// <summary>Approaches swing a leg by at most this much onto the frame.</summary>
        private const float MostSwingDegrees = 40f;

        /// <summary>Neighbouring legs closer than this at the crossing squeeze the ramp between them (a sharp turn in a narrow wedge).</summary>
        private const float GoodWedgeDegrees = 65f;

        /// <summary>The frame's own straight from each leg's approach to the crossing, at least.</summary>
        private const float MinimumReach = 40f;

        /// <summary>Tests' window into the frame chosen.</summary>
        internal static System.Action<string> Note;

        /// <summary>
        /// The frames the planner may try, best first: frames scoring alike are near ties, and which design fits can turn on them,
        /// so a site whose ends move by a few centimetres must not be planned on one frame only (06:24:36 planned a full cloverleaf
        /// or left two turns out on its rounded ends).
        /// </summary>
        internal const int MostFrames = 3;

        /// <summary>Every frame the planner may try: the best few, the one with most room after its approaches, the legs as drawn.</summary>
        internal const int MostTries = MostFrames + 2;

        /// <summary>Which of the best frames to lay out on (0: the best), and how many different ones the search found.</summary>
        public int FrameChoice, FrameCount = 1;

        private enum FitKind { None, Along, Arc, Reverse }

        /// <summary>How a leg's middle line reaches its frame line; the path itself is built only for the frame chosen.</summary>
        private struct Fit
        {
            public bool Ok;
            public FitKind Kind;

            /// <summary>Arc: the straight before the arc, the signed turn. Reverse: the circles' signs. Both: the radius.</summary>
            public float Line, Turn, Radius;
            public int First, Second;
            public float Bend, Room;

            /// <summary>The frame's own straight before the crossing, after the approach: where ramps can leave and join.</summary>
            public float Reach;
            public float2 Core;
            public Path Path;
        }

        /// <summary>Swings the highway legs onto the best frame, when they aren't on a clean one already.</summary>
        private void Realign()
        {
            if (Kind != SiteKind.System3 && Kind != SiteKind.System4) return;
            foreach (var leg in Legs) { leg.OpenMouth = leg.Mouth; leg.OpenHeading = leg.Heading; }
            if (Clean()) { Note?.Invoke("frame: clean"); return; }

            // The highways carried straight through: four legs pair across; three take their straightest pair, the third aims at
            // the crossing on its own (the all-fork Y has none).
            var routes = new List<(int A, int B)>();
            var free = new List<int>();
            if (Kind == SiteKind.System4) { routes.Add((0, 2)); routes.Add((1, 3)); }
            else
            {
                int bestA = -1, bestB = -1;
                float straightest = MostBend;
                for (int a = 0; a < 3; a++)
                    for (int b = a + 1; b < 3; b++)
                    {
                        float bend = math.abs(math.degrees(Plan.Turn(Legs[a].Heading, -Legs[b].Heading)));
                        if (bend < straightest) { straightest = bend; bestA = a; bestB = b; }
                    }
                if (bestA >= 0) routes.Add((bestA, bestB));
                for (int i = 0; i < 3; i++) if (i != bestA && i != bestB) free.Add(i);
            }

            float2 middle = float2.zero;
            foreach (var leg in Legs) middle += leg.Mouth;
            middle /= Legs.Count;
            float spread = 0f;
            foreach (var leg in Legs) spread += math.distance(leg.Mouth, middle);
            spread /= Legs.Count;
            // The search is centred where the highways carried through would cross drawn straight between their ends (or, with
            // one, beside the middle on its line).
            if (routes.Count == 2 && Plan.Intersect(Legs[routes[0].A].Mouth, Legs[routes[0].B].Mouth, Legs[routes[1].A].Mouth, Legs[routes[1].B].Mouth, out float along, out _))
                middle = math.lerp(Legs[routes[0].A].Mouth, Legs[routes[0].B].Mouth, along);
            else if (routes.Count == 1)
            {
                float2 a = Legs[routes[0].A].Mouth, b = Legs[routes[0].B].Mouth;
                middle = math.lerp(a, b, math.saturate(math.dot(middle - a, b - a) / math.max(1f, math.lengthsq(b - a))));
            }

            // The least keeps 20 m in hand: the rules measure the carriageways' cubic pieces, which found 131 m on a 150 m arc (his
            // 06:24:36 drawn at 50 ha), against the main line's least of 140 m.
            float design = Standards.MainlineRadius, least = Standards.MinimumRadius(Role.Mainline) * 0.5f + 20f;
            // Room a leg needs before the crossing for a ramp off and a ramp on (a guess from the compact cloverleaf's leads
            // and loops); short of it, every metre counts far more than how the approaches bend.
            float need = math.lerp(200f, 420f, Standards.Size);
            var angles = new List<float>();
            float swingStep = free.Count > 1 ? 10f : 6f;
            for (float swing = -30f; swing <= 30.01f; swing += swingStep) angles.Add(math.radians(swing));
            int count = Legs.Count;
            var outward = new float2[count];
            var fits = new Fit[count];
            // The best few frames, best first: copies only when one makes the list.
            var top = new List<(float Score, float2 Centre, Fit[] Fits, float2[] Outward)>();
            // And the best judged by the room after each approach alone: a frame that swings a highway far onto it counts that
            // swing as room above, and can leave the ramps none (his 30 November site: a 395 m swing left 134 m).
            (float Score, float2 Centre, Fit[] Fits, float2[] Outward) reaching = (float.MinValue, float2.zero, null, null);
            int combinations = 1;
            for (int i = 0; i < routes.Count + free.Count; i++) combinations *= angles.Count;

            for (int gx = -4; gx <= 4; gx++)
                for (int gy = -4; gy <= 4; gy++)
                {
                    float2 centre = middle + new float2(gx, gy) * spread * 0.06f;
                    for (int combination = 0; combination < combinations; combination++)
                    {
                        int rest = combination;
                        foreach (var (a, b) in routes)
                        {
                            float swing = angles[rest % angles.Count];
                            rest /= angles.Count;
                            float2 axis = Plan.Direction(Plan.Angle(Legs[a].Mouth - Legs[b].Mouth) + swing);
                            outward[a] = axis;
                            outward[b] = -axis;
                        }
                        foreach (int i in free)
                        {
                            float swing = angles[rest % angles.Count];
                            rest /= angles.Count;
                            outward[i] = Plan.Direction(Plan.Angle(Legs[i].Mouth - centre) + swing);
                        }
                        bool ok = true;
                        for (int i = 0; i < count && ok; i++)
                        {
                            fits[i] = FitLeg(Legs[i], centre, outward[i], design, least);
                            ok = fits[i].Ok;
                        }
                        if (!ok) continue;
                        float score = FrameScore(fits, outward, design, need);
                        float reachScore = FrameScore(fits, outward, design, need, true);
                        if (reachScore > reaching.Score) reaching = (reachScore, centre, (Fit[])fits.Clone(), (float2[])outward.Clone());
                        if (top.Count == TopKept && score <= top[TopKept - 1].Score) continue;
                        int at = 0;
                        while (at < top.Count && top[at].Score >= score) at++;
                        top.Insert(at, (score, centre, (Fit[])fits.Clone(), (float2[])outward.Clone()));
                        if (top.Count > TopKept) top.RemoveAt(TopKept);
                    }
                }
            if (top.Count == 0) { Note?.Invoke("frame: none fits"); return; }
            // Different frames, not neighbours of one: the crossing moved or a highway turned.
            var frames = new List<(float Score, float2 Centre, Fit[] Fits, float2[] Outward)>();
            foreach (var candidate in top)
            {
                if (!frames.Exists(frame => Same(frame.Centre, frame.Outward, candidate.Centre, candidate.Outward, spread))) frames.Add(candidate);
                if (frames.Count == MostFrames) break;
            }
            // Then the frame with the most room after its approaches, when it is another; last of all, the legs as the player drew
            // them: highways that don't line up (a city's offset junction) can leave the swung legs no room for their ramps where
            // each road kept on its own line has plenty (his 30 November site: a frame swung a highway 13° over 190 m).
            if (reaching.Fits != null && !frames.Exists(frame => Same(frame.Centre, frame.Outward, reaching.Centre, reaching.Outward, spread)))
                frames.Add(reaching);
            FrameCount = frames.Count + 1;
            if (FrameChoice >= frames.Count) { Note?.Invoke("frame: as drawn"); return; }
            var chosen = frames[FrameChoice];
            float bestScore = chosen.Score;
            float2 bestCentre = chosen.Centre;
            var bestFits = chosen.Fits;
            var bestOutward = chosen.Outward;
            Note?.Invoke($"frame centre {bestCentre} score {bestScore:0} rooms {string.Join(", ", System.Array.ConvertAll(bestFits, f => f.Room.ToString("0")))} bends {string.Join(", ", System.Array.ConvertAll(bestFits, f => f.Bend.ToString("0")))} radii {string.Join(", ", System.Array.ConvertAll(bestFits, f => f.Radius.ToString("0")))}");
            Centre = bestCentre;
            // Each direction of a highway runs on one line through the crossing: its two carriageways' offsets meet half way.
            var offsets = new Dictionary<Carriageway, float>();
            foreach (var leg in Legs)
                foreach (var carriage in new[] { leg.In, leg.Out }) offsets[carriage] = math.abs(math.dot(carriage.Node - leg.OpenMouth, -Plan.Left(leg.OpenHeading)));
            foreach (var (a, b) in routes)
                foreach (var (from, to) in new[] { (Legs[a].In, Legs[b].Out), (Legs[b].In, Legs[a].Out) })
                    offsets[from] = offsets[to] = (offsets[from] + offsets[to]) * 0.5f;
            for (int i = 0; i < count; i++) Swing(Legs[i], bestFits[i], -bestOutward[i], offsets);
        }

        /// <summary>Neighbours of one frame: the crossing within a tenth of the legs' spread and no highway turned 4° or more.</summary>
        private static bool Same(float2 centreA, float2[] outwardA, float2 centreB, float2[] outwardB, float spread)
        {
            float turned = 0f;
            for (int i = 0; i < outwardA.Length; i++) turned = math.max(turned, math.abs(Plan.Turn(outwardA[i], outwardB[i])));
            return math.distance(centreA, centreB) < spread * 0.1f && math.degrees(turned) < 4f;
        }

        /// <summary>Every highway leg already aims at the middle, and every pair across it runs straight on.</summary>
        private bool Clean()
        {
            // Lines that meet near one leg's end (a skewed leg aimed past the middle) leave that leg no room: not clean.
            float least = float.MaxValue, mean = 0f;
            foreach (var leg in Legs)
            {
                float reach = math.dot(Centre - leg.Mouth, leg.Heading);
                least = math.min(least, reach);
                mean += reach / Legs.Count;
                if (math.abs(Plan.Cross(leg.Heading, Centre - leg.Mouth)) > CleanMetres) return false;
            }
            if (least < 0.6f * mean) return false;
            if (Kind == SiteKind.System4)
                foreach (var leg in Legs)
                    if (math.abs(math.degrees(Plan.Turn(leg.Heading, -leg.Partner.Heading))) > CleanDegrees) return false;
            return true;
        }

        /// <summary>
        /// A leg onto its frame line (through the crossing, pointing out to the leg): one arc where its own line meets it, else a
        /// reverse curve as far out as it fits.
        /// </summary>
        private Fit FitLeg(Leg leg, float2 centre, float2 outward, float design, float least)
        {
            var fit = new Fit();
            // The carriageway inside the bend runs a tighter arc than the leg's middle: it keeps the main line's least radius.
            least += HalfSpread(leg);
            float2 mouth = leg.Mouth, heading = leg.Heading;
            float turn = Plan.Turn(heading, -outward);
            if (math.abs(turn) > math.radians(MostSwingDegrees)) return fit;
            float along = math.dot(mouth - centre, outward), off = Plan.Cross(outward, mouth - centre);
            if (along <= 0f) return fit;
            if (math.abs(turn) < math.radians(0.5f))
            {
                // Already along it: fine when it is on the line too.
                if (math.abs(off) > 1.5f) return Reverse(fit, mouth, heading, centre, outward, design, least);
                fit.Ok = true;
                fit.Kind = FitKind.Along;
                fit.Core = mouth;
                fit.Radius = float.PositiveInfinity;
                fit.Room = fit.Reach = along;
                return fit;
            }
            // The corner where the leg's line meets the frame's: mouth + heading t = centre + outward s.
            float denominator = Plan.Cross(heading, outward);
            float t = Plan.Cross(centre - mouth, outward) / denominator, s = Plan.Cross(centre - mouth, heading) / denominator;
            if (t <= 0f || s <= 0f) return Reverse(fit, mouth, heading, centre, outward, design, least);
            float tangent = math.tan(math.abs(turn) * 0.5f);
            // The arc as wide as the road's own radius, as the corner's room allows, never tighter than a main line may be.
            float radius = math.min(design, math.min(t, s * 0.6f) / tangent);
            if (radius < least || s - radius * tangent < MinimumReach) return Reverse(fit, mouth, heading, centre, outward, design, least);
            float reachArc = s - radius * tangent;
            fit.Core = centre + outward * reachArc;
            float2 corner = mouth + heading * t;
            if (!Inside(fit.Core) || !Inside(corner + (mouth - corner) * 0.25f)) return Reverse(fit, mouth, heading, centre, outward, design, least);
            fit.Ok = true;
            fit.Kind = FitKind.Arc;
            fit.Line = t - radius * tangent;
            fit.Turn = turn;
            fit.Radius = radius;
            fit.Bend = math.abs(turn);
            // The room is the frame's own straight: no ramp leaves or joins along the approach (his 30 November site: a frame
            // that swung a highway over 395 m scored that as room and left its ramps 134 m).
            fit.Room = fit.Line + radius * math.abs(turn) + reachArc;
            fit.Reach = reachArc;
            return fit;
        }

        /// <summary>A reverse curve onto the frame line, at half the road's radius (as a two-way road's split), as far out as it fits.</summary>
        private Fit Reverse(Fit fit, float2 mouth, float2 heading, float2 centre, float2 outward, float design, float least)
        {
            float radius = math.max(least, design * 0.5f);
            float most = math.dot(mouth - centre, outward), start = Plan.Angle(heading), end = Plan.Angle(-outward);
            float expected = Plan.Wrap(end - start);
            // A reverse curve of two arcs shifts sideways by s over sqrt(s (4R − s)) at least.
            float shift = math.min(math.abs(Plan.Cross(outward, mouth - centre)), 2f * radius);
            for (float reach = most - math.sqrt(shift * (4f * radius - shift)); reach >= MinimumReach; reach -= 10f)
            {
                float2 core = centre + outward * reach;
                if (!Inside(core) || !Inside((core + mouth) * 0.5f)) continue;
                foreach (var (s0, s1) in ReverseKinds)
                {
                    if (!Layout.CscLength(mouth, start, core, end, s0 * radius, s1 * radius, out float length, out float turn, out float first, out float second)) continue;
                    if (math.abs(turn - expected) > 0.05f) continue;
                    float turning = math.abs(first) + math.abs(second);
                    if (turning > math.abs(expected) + math.radians(2f * MostSwingDegrees)) continue;
                    fit.Ok = true;
                    fit.Kind = FitKind.Reverse;
                    fit.First = s0;
                    fit.Second = s1;
                    fit.Radius = radius;
                    fit.Core = core;
                    fit.Bend = turning;
                    fit.Room = length + reach;
                    fit.Reach = reach;
                    return fit;
                }
            }
            return fit;
        }

        /// <summary>The chosen fit's middle line, from the leg's open end onto the frame.</summary>
        private static Path Build(Leg leg, Fit fit, float2 heading)
        {
            float start = Plan.Angle(leg.Heading);
            switch (fit.Kind)
            {
                case FitKind.Arc: return Path.From(leg.Mouth, start).Line(fit.Line).Arc(math.sign(fit.Turn) / fit.Radius, fit.Radius * math.abs(fit.Turn));
                case FitKind.Reverse: return Path.Csc(leg.Mouth, start, fit.Core, Plan.Angle(heading), fit.First * fit.Radius, fit.Second * fit.Radius);
                default: return null;
            }
        }

        private static readonly (int, int)[] ReverseKinds = { (1, -1), (-1, 1) };

        /// <summary>How far the leg's carriageways sit from its middle line, the furthest of the two (a two-way road's halves part later).</summary>
        private static float HalfSpread(Leg leg)
        {
            if (leg.TwoWay) return 0f;
            float2 right = -Plan.Left(leg.OpenHeading);
            return math.max(math.abs(math.dot(leg.In.Node - leg.OpenMouth, right)), math.abs(math.dot(leg.Out.Node - leg.OpenMouth, right)));
        }

        /// <summary>Higher is better: room before the crossing on the tightest leg, open angles between legs, gentle approaches.</summary>
        private static float FrameScore(Fit[] fits, float2[] outward, float design, float need, bool afterApproach = false)
        {
            float room = float.MaxValue, bends = 0f, tight = 0f, shortfall = 0f;
            foreach (var fit in fits)
            {
                float own = afterApproach ? fit.Reach : fit.Room;
                room = math.min(room, own);
                shortfall += math.max(0f, need - own);
                bends += math.degrees(fit.Bend);
                if (fit.Kind == FitKind.Arc || fit.Kind == FitKind.Reverse) tight += design / fit.Radius - 1f;
            }
            var bearings = new List<float>();
            foreach (var direction in outward) bearings.Add(Plan.Angle(direction));
            bearings.Sort();
            float wedges = 0f;
            for (int i = 0; i < bearings.Count; i++)
            {
                float next = i + 1 < bearings.Count ? bearings[i + 1] : bearings[0] + 2f * math.PI;
                wedges += math.max(0f, GoodWedgeDegrees - math.degrees(next - bearings[i]));
            }
            return room - 3f * shortfall - 4f * wedges - 0.75f * bends - 10f * tight;
        }

        /// <summary>
        /// Puts a leg on its frame: each carriageway runs the leg's approach at its own offset (parallel curves), or where its
        /// highway's two ends sit differently apart, on a curve of its own to its direction's line through the crossing.
        /// </summary>
        private void Swing(Leg leg, Fit fit, float2 heading, Dictionary<Carriageway, float> offsets)
        {
            fit.Path = Build(leg, fit, heading);
            if (fit.Path == null && math.abs(offsets[leg.In] - offsets[leg.Out]) < 0.05f && OnLine(leg, offsets)) return;
            leg.Realigned = true;
            leg.Mouth = fit.Core;
            leg.Heading = heading;
            if (leg.TwoWay) return;
            float2 right = -Plan.Left(leg.OpenHeading), coreRight = -Plan.Left(heading);
            foreach (var carriage in new[] { leg.In, leg.Out })
            {
                float offset = math.dot(carriage.Node - leg.OpenMouth, right);
                float wanted = offsets[carriage] * math.sign(offset);
                Path inbound = null;
                if (math.abs(wanted - offset) > 0.05f)
                    inbound = Smooth(carriage.Node, Plan.Angle(leg.OpenHeading), fit.Core + coreRight * wanted, Plan.Angle(heading), fit.Radius == float.PositiveInfinity ? Standards.MainlineRadius : fit.Radius, Standards.MinimumRadius(Role.Mainline) * 0.5f);
                if (inbound == null)
                {
                    inbound = Path.From(carriage.Node, Plan.Angle(leg.OpenHeading));
                    if (fit.Path != null)
                        foreach (var segment in fit.Path.Segments)
                        {
                            if (math.abs(segment.Curvature) < 1e-7f) { inbound.Line(segment.Length); continue; }
                            // A carriageway on the outside of a bend runs the wider arc.
                            float radius = 1f / math.abs(segment.Curvature) + offset * math.sign(segment.Curvature);
                            inbound.Arc(math.sign(segment.Curvature) / radius, radius * math.abs(segment.Curvature) * segment.Length);
                        }
                }
                if (inbound.Segments.Count == 0) continue;
                carriage.Point = inbound.EndPoint;
                if (carriage.Inbound)
                {
                    carriage.Approach = inbound;
                    carriage.Angle = inbound.EndAngle;
                    continue;
                }
                carriage.Angle = inbound.EndAngle + math.PI;
                var outbound = Path.From(carriage.Point, carriage.Angle);
                for (int i = inbound.Segments.Count - 1; i >= 0; i--) outbound.Arc(-inbound.Segments[i].Curvature, inbound.Segments[i].Length);
                carriage.Approach = outbound;
            }
        }

        /// <summary>The leg's carriageways already sit at their direction's offsets.</summary>
        private static bool OnLine(Leg leg, Dictionary<Carriageway, float> offsets)
        {
            float2 right = -Plan.Left(leg.OpenHeading);
            foreach (var carriage in new[] { leg.In, leg.Out })
                if (math.abs(math.abs(math.dot(carriage.Node - leg.OpenMouth, right)) - offsets[carriage]) > 0.05f) return false;
            return true;
        }

        /// <summary>The shortest circle–straight–circle between two poses that turns no further than it must, at the largest radius that fits.</summary>
        private Path Smooth(float2 from, float fromAngle, float2 to, float toAngle, float radius, float floor = 100f)
        {
            float expected = Plan.Wrap(toAngle - fromAngle);
            for (float r = radius; r >= floor; r *= 0.8f)
            {
                Path best = null;
                foreach (var (s0, s1) in Layout.AllKinds)
                {
                    var csc = Path.Csc(from, fromAngle, to, toAngle, s0 * r, s1 * r);
                    if (csc == null || math.abs(csc.Turn - expected) > 0.05f) continue;
                    float turning = 0f;
                    foreach (var segment in csc.Segments) turning += math.abs(segment.Curvature) * segment.Length;
                    if (turning > math.abs(expected) + math.PI * 0.5f) continue;
                    if (best == null || csc.Length < best.Length) best = csc;
                }
                if (best != null) return best;
            }
            return null;
        }
    }
}
