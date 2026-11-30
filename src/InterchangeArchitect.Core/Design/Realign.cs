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

        /// <summary>Approaches swing a leg by at most this much onto the frame.</summary>
        private const float MostSwingDegrees = 40f;

        /// <summary>Neighbouring legs closer than this at the crossing squeeze the ramp between them (a sharp turn in a narrow wedge).</summary>
        private const float GoodWedgeDegrees = 65f;

        /// <summary>The frame's own straight from each leg's approach to the crossing, at least.</summary>
        private const float MinimumReach = 40f;

        /// <summary>Tests' window into the frame chosen.</summary>
        internal static System.Action<string> Note;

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
            public float2 Core;
            public Path Path;
        }

        /// <summary>
        /// A swung leg first runs straight on its own line for the piece the game merges into the city's road, so the merged
        /// edge stays one straight road (no sideways jog where the rebuilt road meets the interchange's); none when planning rough.
        /// </summary>
        private float CityLead => Request.Rough || Request.BentStart || !global::InterchangeArchitect.Core.Design.Smooth.On("lead") ? 0f : global::InterchangeArchitect.Core.Design.Smooth.CityPiece;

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

            float design = Standards.MainlineRadius, least = Standards.MinimumRadius(Role.Mainline) * 0.5f;
            // Room a leg needs before the crossing for a ramp off and a ramp on (a guess from the compact cloverleaf's leads
            // and loops); short of it, every metre counts far more than how the approaches bend.
            float need = math.lerp(200f, 420f, Standards.Size);
            var angles = new List<float>();
            float swingStep = free.Count > 1 ? 10f : 6f;
            for (float swing = -30f; swing <= 30.01f; swing += swingStep) angles.Add(math.radians(swing));
            int count = Legs.Count;
            var outward = new float2[count];
            var fits = new Fit[count];
            var bestOutward = new float2[count];
            var bestFits = new Fit[count];
            float bestScore = float.MinValue;
            float2 bestCentre = Centre;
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
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestCentre = centre;
                            System.Array.Copy(fits, bestFits, count);
                            System.Array.Copy(outward, bestOutward, count);
                        }
                    }
                }
            if (bestScore == float.MinValue) { Note?.Invoke("frame: none fits"); return; }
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
                fit.Room = along;
                return fit;
            }
            // The corner where the leg's line meets the frame's: mouth + heading t = centre + outward s.
            float denominator = Plan.Cross(heading, outward);
            float t = Plan.Cross(centre - mouth, outward) / denominator, s = Plan.Cross(centre - mouth, heading) / denominator;
            if (t <= 0f || s <= 0f) return Reverse(fit, mouth, heading, centre, outward, design, least);
            float tangent = math.tan(math.abs(turn) * 0.5f);
            // The arc as wide as the road's own radius, as the corner's room allows, never tighter than a main line may be; after
            // the city piece, which runs straight on the road's own line (the game merges it into the road, Smooth.CityPiece).
            float radius = math.min(design, math.min(t - CityLead, s * 0.6f) / tangent);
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
            fit.Room = fit.Line + radius * math.abs(turn) + reachArc;
            return fit;
        }

        /// <summary>A reverse curve onto the frame line, at half the road's radius (as a two-way road's split), as far out as it fits.</summary>
        private Fit Reverse(Fit fit, float2 mouth, float2 heading, float2 centre, float2 outward, float design, float least)
        {
            float radius = math.max(least, design * 0.5f);
            // After the city piece, straight on the road's own line (Smooth.CityPiece).
            mouth += heading * CityLead;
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
                    fit.Room = length + reach + CityLead;
                    return fit;
                }
            }
            return fit;
        }

        /// <summary>The chosen fit's middle line, from the leg's open end onto the frame.</summary>
        private static Path Build(Leg leg, Fit fit, float2 heading, float lead)
        {
            float start = Plan.Angle(leg.Heading);
            switch (fit.Kind)
            {
                case FitKind.Arc: return Path.From(leg.Mouth, start).Line(fit.Line).Arc(math.sign(fit.Turn) / fit.Radius, fit.Radius * math.abs(fit.Turn));
                case FitKind.Reverse:
                    return Path.From(leg.Mouth, start).Line(lead).Then(Path.Csc(leg.Mouth + leg.Heading * lead, start, fit.Core, Plan.Angle(heading), fit.First * fit.Radius, fit.Second * fit.Radius));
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
        private static float FrameScore(Fit[] fits, float2[] outward, float design, float need)
        {
            float room = float.MaxValue, bends = 0f, tight = 0f, shortfall = 0f;
            foreach (var fit in fits)
            {
                room = math.min(room, fit.Room);
                shortfall += math.max(0f, need - fit.Room);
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
            fit.Path = Build(leg, fit, heading, CityLead);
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
                {
                    float2 along = Plan.Direction(Plan.Angle(leg.OpenHeading));
                    var curve = Smooth(carriage.Node + along * CityLead, Plan.Angle(leg.OpenHeading), fit.Core + coreRight * wanted, Plan.Angle(heading), fit.Radius == float.PositiveInfinity ? Standards.MainlineRadius : fit.Radius, Standards.MinimumRadius(Role.Mainline) * 0.5f);
                    if (curve != null) inbound = Path.From(carriage.Node, Plan.Angle(leg.OpenHeading)).Line(CityLead).Then(curve);
                }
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
