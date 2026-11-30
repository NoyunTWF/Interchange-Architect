// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>
    /// The diverging windmill: each highway's two carriageways swap sides on every arm and spread wide to open a hollow
    /// central square, so inside the junction traffic keeps left and every left turn leaves and joins on the outside like a
    /// right turn. All eight turns are plain direct ramps: each left turn hugs its outer corner of the square inside the swaps,
    /// each right turn sweeps round beyond them. Two levels: four arm swap bridges and four corner bridges.
    /// </summary>
    internal static class Braids
    {
        /// <summary>How sharply a carriageway swings across the other to open the hollow central square (crosses at twice this).</summary>
        private const float DivergingSwingDegrees = 28f;

        /// <summary>The diverging windmill: every turn a direct ramp.</summary>
        public static void Enumerate(Site site, List<(int From, int To, float Turn)> rights, List<(int From, int To, float Turn)> lefts, List<Design> designs)
        {
            var legs = site.Legs;
            var design = new Design { Kind = SiteKind.System4, Braided = true };
            for (int from = 0; from < 4; from++)
                for (int to = 0; to < 4; to++)
                    if (legs[from].Partner == legs[to])
                        design.Movements.Add(new DesignMovement { From = from, To = to, Turn = Grammar.Turn(legs[from], legs[to]), Through = true });
            foreach (var (from, to, turn) in rights) design.Movements.Add(new DesignMovement { From = from, To = to, Turn = turn, Form = RampForm.Direct });
            foreach (var (from, to, turn) in lefts) design.Movements.Add(new DesignMovement { From = from, To = to, Turn = turn, Form = RampForm.Direct });
            designs.Add(design);
        }

        /// <summary>Where along a braided main line its swaps and cross-highway crossings lie.</summary>
        private sealed class Swaps
        {
            public float InStart, InEnd, OutStart, OutEnd, FirstCross, LastCross;
        }

        public static bool Build(Layout layout, Design design, int extension)
        {
            var site = layout.Site;
            var standards = layout.Standards;
            var legs = site.Legs;
            var mainIn = new Strand[4];
            var mainOut = new Strand[4];
            var swaps = new Dictionary<int, Swaps>();
            float width = 0f;
            foreach (var leg in legs) width = math.max(width, Standards.OneWayWidth(math.max(leg.In.Lanes, leg.Out.Lanes)));
            // Each carriageway crosses the two spread-apart carriageways of the other highway one at a time, so each corner
            // needs only a single carriageway's clearance.
            float near = width * 0.5f + 12f;
            // Half-width of the hollow central square; tightens slightly on skewed crosses so arm swaps leave room for outer right-turn leads.
            float spread = math.lerp(42f, 64f, standards.Size);
            float skewRatio = 0f;
            float2 h0 = legs[0].Heading;
            for (int i = 1; i < legs.Count; i++)
            {
                float dot = math.abs(math.dot(h0, legs[i].Heading));
                if (dot < 0.8f) skewRatio = math.max(skewRatio, dot / math.max(0.5f, math.sqrt(math.max(0f, 1f - dot * dot))));
            }
            if (skewRatio > 0.05f) spread = math.max(38f, spread - skewRatio * 35f);
            float skewExtra = spread * skewRatio;
            float leftRadius = math.max(standards.ConnectorRadius * 0.52f, Standards.MinimumRadius(Role.Direct) / 0.999f);
            float inner = spread + skewExtra + near + standards.ExitLead + leftRadius * (0.85f + 0.25f * extension) + Standards.MinimumPiece(width);
            foreach (var movement in design.Movements)
            {
                if (!movement.Through || mainIn[movement.From] != null) continue;
                var a = legs[movement.From];
                var b = legs[movement.To];
                int corridor = math.min(movement.From, movement.To) == 0 || math.max(movement.From, movement.To) == 0 ? 0 : 2;
                var path = Braided(layout, a, b, inner, spread, out var at);
                if (path == null) { layout.Failure = "main line: no room for its carriageways to swap sides"; return false; }
                var strand = Grammar.MainlineAlong(layout, a.In, b.Out, path, corridor);
                mainIn[movement.From] = strand;
                mainOut[movement.To] = strand;
                swaps[strand.Id] = at;
            }
            for (int i = 0; i < 4; i++) if (mainIn[i] == null || mainOut[i] == null) { layout.Failure = "main line: the highways don't pair up"; return false; }
            foreach (var strand in mainIn)
            {
                float first = float.NaN, last = float.NaN;
                foreach (var other in mainIn)
                    if (other.Corridor != strand.Corridor && Grammar.Crossing(strand, other, out float at, out _))
                    {
                        if (float.IsNaN(first) || at < first) first = at;
                        if (float.IsNaN(last) || at > last) last = at;
                    }
                if (float.IsNaN(first)) { layout.Failure = "main line: the highways don't cross inside the area"; return false; }
                swaps[strand.Id].FirstCross = first;
                swaps[strand.Id].LastCross = last;
            }

            // Left turns inside the swaps, on the outside of the swapped carriageways; then right turns round the outside.
            float clear = standards.ExitLead + Standards.MinimumPiece(width);
            float outerClear = standards.ExitLead * 0.6f + Standards.MinimumPiece(width);
            var lefts = new List<RampSpec>();
            var rights = new List<RampSpec>();
            foreach (var movement in design.Movements)
            {
                if (movement.Through) continue;
                var from = mainIn[movement.From];
                var to = mainOut[movement.To];
                var f = swaps[from.Id];
                var t = swaps[to.Id];
                var spec = new RampSpec
                {
                    Form = RampForm.Direct, Role = Role.Direct, Radius = standards.ConnectorRadius, Movement = design.Movements.IndexOf(movement),
                    Name = "the ramp from road " + (movement.From + 1) + " to road " + (movement.To + 1),
                    Lanes = Grammar.CrossingLanes(layout, design, movement, from, to, movement.Turn < 0f),
                };
                if (movement.Turn > 0f)
                {
                    spec.Radius = leftRadius;
                    spec.Start = Anchor.Exit(from.Id, f.InEnd + Standards.MinimumPiece(width), f.FirstCross - near - clear);
                    spec.End = Anchor.Entry(to.Id, t.LastCross + near + clear, t.OutStart - Standards.MinimumPiece(width));
                    spec.Start.LeadSide = spec.End.LeadSide = 1f;
                    lefts.Add(spec);
                }
                else
                {
                    spec.Radius *= 2f;
                    spec.Start = Anchor.Exit(from.Id, 0f, f.InStart - outerClear);
                    spec.End = Anchor.Entry(to.Id, t.OutEnd + outerClear, to.Path.Length);
                    rights.Add(spec);
                }
            }
            foreach (var spec in lefts) if (layout.Place(spec) == null) return false;
            foreach (var spec in rights) if (layout.Place(spec) == null) return false;
            return true;
        }

        /// <summary>
        /// A carriageway from one leg to the opposite one that swaps across the other carriageway on each arm and shifts wide
        /// to <paramref name="spread"/> metres left of the leg centreline to open a hollow central square.
        /// </summary>
        private static Path Braided(Layout layout, Leg a, Leg b, float inner, float spread, out Swaps at)
        {
            at = new Swaps();
            var standards = layout.Standards;
            var site = layout.Site;
            float radius = math.min(standards.MainlineRadius, math.lerp(165f, 220f, standards.Size));
            var inCarriage = a.In;
            var outCarriage = b.Out;
            float Shift(Leg leg)
            {
                float between = math.abs(Plan.Cross(leg.In.Heading, leg.Out.Point - leg.In.Point));
                return between * 0.5f + spread;
            }
            Path S(float2 point, float angle, float shift, float side, out float along)
            {
                float swing = math.radians(DivergingSwingDegrees);
                float bend = 2f * radius * (1f - math.cos(swing));
                if (bend > shift) { swing = math.acos(1f - shift / (2f * radius)); bend = shift; }
                float straight = (shift - bend) / math.sin(swing);
                along = 2f * radius * math.sin(swing) + straight * math.cos(swing);
                return Path.From(point, angle).Arc(side / radius, radius * swing).Line(straight).Arc(-side / radius, radius * swing);
            }
            float2 inHeading = inCarriage.Heading;
            float toMiddle = math.dot(site.Centre - inCarriage.Point, inHeading);
            S(float2.zero, 0f, Shift(a), 1f, out float swapIn);
            float runIn = toMiddle - inner - swapIn;
            if (runIn < standards.ExitLead + 40f) return null;
            var path = inCarriage.Approach != null ? Path.From(inCarriage.Node, inCarriage.Approach.StartAngle).Then(inCarriage.Approach) : Path.From(inCarriage.Point, inCarriage.Angle);
            path.Line(runIn);
            at.InStart = path.Length;
            path.Then(S(path.EndPoint, path.EndAngle, Shift(a), 1f, out _));
            at.InEnd = path.Length;
            float2 outHeading = outCarriage.Heading;
            float fromMiddle = math.dot(outCarriage.Point - site.Centre, outHeading);
            S(float2.zero, 0f, Shift(b), 1f, out float swapOut);
            float runOut = fromMiddle - inner - swapOut;
            if (runOut < standards.ExitLead + 40f) return null;
            float2 backStart = outCarriage.Point - outHeading * (runOut + swapOut) + Plan.Left(outHeading) * Shift(b);
            var back = S(backStart, outCarriage.Angle, Shift(b), -1f, out _);
            Path middle = null;
            foreach (var (s0, s1) in Layout.AllKinds)
            {
                var csc = Path.Csc(path.EndPoint, path.EndAngle, backStart, outCarriage.Angle, s0 * radius, s1 * radius);
                if (csc == null || math.abs(csc.Turn - Plan.Wrap(outCarriage.Angle - path.EndAngle)) > 0.05f) continue;
                if (middle == null || csc.Length < middle.Length) middle = csc;
            }
            if (middle == null) return null;
            path.Then(middle);
            at.OutStart = path.Length;
            path.Then(back);
            at.OutEnd = path.Length;
            path.Line(runOut);
            if (outCarriage.Approach != null) path.Then(outCarriage.Approach);
            return path;
        }
    }
}
