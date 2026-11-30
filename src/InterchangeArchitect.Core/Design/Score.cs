// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>The measured terms of PRD FR-12. Lower is better for every one.</summary>
    internal enum Term
    {
        BridgeArea, Bridges, Earthwork, Land, Levels, Height, Travel, RampSpeed, Weaving, LaneChanges, Safety, Noise, Looks, Room, Fit, Conflicts,
        /// <summary>The game's own build price plus ten times its upkeep (GAME-FACTS 1; how much upkeep counts is a guess).</summary>
        Cost,
        /// <summary>How far the design is from real interchanges: radii, straights, curvature jumps, compactness, levels.</summary>
        Realism,
    }

    /// <summary>A weight per term, from the player's Priority.</summary>
    internal sealed class Weights
    {
        private readonly float[] values;

        private Weights(float[] values) { this.values = values; }

        public float this[Term term] => values[(int)term];

        // Columns in Term order:  deck  bridges earth land levels height travel speed weave lanes safety noise looks room  fit  conflicts cost real
        private static readonly float[][] Table =
        {
            /* Balanced    */ new[] { 1.0f, 1.0f, 1.0f, 1.0f, 0.6f, 0.6f, 1.0f, 1.0f, 1.0f, 0.5f, 1.0f, 0.3f, 0.8f, 0.3f, 0.6f, 0.8f, 1.0f, 2.0f },
            /* TrafficFlow */ new[] { 0.3f, 0.3f, 0.3f, 0.2f, 0.2f, 0.2f, 2.5f, 4.0f, 4.0f, 2.0f, 1.5f, 0.1f, 0.3f, 0.3f, 0.2f, 3.0f, 0.2f, 1.0f },
            /* Looks       */ new[] { 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.8f, 0.5f, 0.5f, 0.5f, 0.1f, 4.0f, 0.3f, 0.5f, 0.3f, 0.3f, 5.0f },
            /* Compact     */ new[] { 0.5f, 0.3f, 0.3f, 5.0f, 0.3f, 0.3f, 0.3f, 0.3f, 0.5f, 0.3f, 0.5f, 0.1f, 0.3f, 0.0f, 0.3f, 0.3f, 0.3f, 1.5f },
            /* Cheapest    */ new[] { 1.0f, 1.0f, 2.0f, 1.0f, 0.5f, 0.5f, 0.2f, 0.2f, 0.3f, 0.3f, 0.3f, 0.1f, 0.2f, 0.0f, 0.3f, 0.2f, 5.0f, 1.0f },
            /* LowProfile  */ new[] { 1.5f, 1.0f, 0.5f, 0.3f, 4.0f, 4.0f, 0.3f, 0.3f, 0.3f, 0.3f, 0.5f, 0.3f, 0.3f, 0.0f, 0.5f, 0.3f, 0.5f, 1.0f },
            /* Quiet       */ new[] { 1.0f, 0.5f, 0.5f, 0.3f, 1.0f, 2.0f, 0.3f, 0.3f, 0.3f, 0.3f, 0.5f, 4.0f, 0.3f, 0.0f, 0.5f, 0.3f, 0.3f, 1.0f },
            /* FitsTheLand */ new[] { 0.5f, 0.5f, 3.0f, 1.0f, 0.5f, 0.5f, 0.3f, 0.3f, 0.3f, 0.3f, 0.5f, 0.5f, 0.5f, 0.0f, 4.0f, 0.3f, 0.3f, 1.0f },
            /* RoomToGrow  */ new[] { 0.5f, 0.5f, 0.5f, 0.2f, 0.5f, 0.5f, 0.5f, 0.8f, 1.0f, 0.5f, 0.5f, 0.1f, 0.5f, 4.0f, 0.3f, 0.5f, 0.3f, 1.0f },
            /* Safety      */ new[] { 0.3f, 0.3f, 0.3f, 0.3f, 0.3f, 0.3f, 0.5f, 2.0f, 3.0f, 1.0f, 4.0f, 0.1f, 0.3f, 0.3f, 0.2f, 2.0f, 0.2f, 1.0f },
        };

        public static Weights For(Priority priority) => new Weights(Table[(int)priority]);
    }

    /// <summary>
    /// Measures a solved design. The weights are this planner's own choice (no manual gives numbers, catalogue 2.6); each
    /// term is divided by a typical value so a weight of 1 means about the same for every term.
    /// </summary>
    internal static class Score
    {
        public static float Scale(Term term)
        {
            switch (term)
            {
                case Term.BridgeArea: return 2000f;
                case Term.Bridges: return 2f;
                case Term.Earthwork: return 40000f;
                case Term.Land: return 60000f;
                case Term.Levels: return 1f;
                case Term.Height: return 10f;
                case Term.Travel: return 0.3f;
                case Term.Noise: return 2f;
                case Term.Fit: return 2f;
                case Term.Cost: return 20000f;
                case Term.Realism: return 1f;
                default: return 1f;
            }
        }

        public static float[] Measure(Layout layout, List<Crossing> crossings, Design design, List<Leg> approaches = null)
        {
            var site = layout.Site;
            var standards = layout.Standards;
            var metrics = new float[18];
            bool system = site.Kind == SiteKind.System3;
            var hull = new List<float2>();
            float deviation = 0f, samples = 0f;
            foreach (var strand in layout.Strands)
            {
                bool inRun = false;
                float run = 0f;
                for (int k = 0; k < strand.Points.Length; k++)
                {
                    float rise = strand.Heights[k] - strand.Original[k];
                    metrics[(int)Term.Height] = math.max(metrics[(int)Term.Height], rise);
                    deviation += math.abs(rise);
                    samples++;
                    // The land an interchange takes is what its ramps enclose; the through roads would be there anyway, and so
                    // would a collector road's strip alongside them (it runs beside its main line, Grammar.CollectorApart).
                    bool ramp = strand.Role != Role.Mainline && strand.Role != Role.Trunk && strand.Role != Role.Crossroad && strand.Role != Role.Split && strand.Role != Role.Collector;
                    if (ramp && k % 3 == 0) hull.Add(strand.Points[k]);
                    if (k == 0) continue;
                    float step = strand.Stations[k] - strand.Stations[k - 1];
                    // The game's price: bridges by their height, ground by lanes; upkeep counted ten times (guess).
                    int lanes = strand.LanesAt(strand.Stations[k]);
                    float width = strand.WidthFollowsLanes ? Standards.OneWayWidth(lanes) : strand.Width;
                    // A street interchange's own streets go over and under each other, so they are priced as built.
                    float price = strand.Role == Role.Crossroad && strand.Tier == 0 ? 8f * strand.Lanes
                        : Standards.PricePer8(lanes, strand.Bridge[k], rise) + 10f * Standards.UpkeepPer8(lanes, strand.Bridge[k]);
                    metrics[(int)Term.Cost] += price * step / 8f;
                    // A tunnel is deck too, about twice a bridge's (GAME-FACTS 1: tunnel and elevated prices).
                    if (strand.Tunnel != null && strand.Tunnel[k]) metrics[(int)Term.BridgeArea] += 2f * step * strand.Width;
                    else if (strand.Bridge[k])
                    {
                        metrics[(int)Term.BridgeArea] += step * width;
                        run += step;
                        if (!inRun) inRun = true;
                    }
                    else
                    {
                        if (inRun && run >= 10f) metrics[(int)Term.Bridges]++;
                        inRun = false;
                        run = 0f;
                        metrics[(int)Term.Earthwork] += math.abs(rise) * (width + 2f * Standards.Shoulder + math.abs(rise) / Standards.BankGrade) * step;
                    }
                    // Homes within 100 m hear the road, more so when it is up in the air (roads make noise in CS2).
                    foreach (var obstacle in site.Obstacles)
                    {
                        if (!obstacle.Homes || k % 4 != 0) continue;
                        float nearest = float.MaxValue;
                        for (int p = 0; p < obstacle.Points.Length; p++) nearest = math.min(nearest, math.distance(obstacle.Points[p], strand.Points[k]));
                        if (nearest < 100f) metrics[(int)Term.Noise] += (100f - nearest) / 100f * (1f + math.max(0f, rise) / 10f) * step * 4f / 100f;
                    }
                }
                if (inRun && run >= 10f) metrics[(int)Term.Bridges]++;
                // A two-lane ramp's exit-only lane and added lane are its own, not a lane drop of the road's.
                metrics[(int)Term.LaneChanges] += strand.LaneChanges.Count - strand.RampLaneChanges;
            }
            var outline = Plan.Hull(hull);
            metrics[(int)Term.Land] = outline.Count >= 3 ? Plan.PolygonArea(outline) : 0f;
            metrics[(int)Term.Levels] = Levels.LevelCount(layout, crossings);
            metrics[(int)Term.Fit] = (samples > 0f ? deviation / samples : 0f) + (site.BoundaryArea > 0f ? metrics[(int)Term.Land] / site.BoundaryArea : 0f);

            // Travel: how much longer than the straight line between the ends each movement drives.
            float detour = 0f;
            int movements = 0;
            var ends = approaches ?? site.Legs;
            foreach (var source in ends)
                foreach (var destination in ends)
            {
                // A one-way leg's missing half has no road (Grammar.DropMissingHalves): nobody drives from or to it.
                if (source == destination || source.In.Missing || destination.Out.Missing) continue;
                int from = layout.EndNode(source.In), to = layout.EndNode(destination.Out);
                float straight = math.distance(layout.Nodes[from].Position, layout.Nodes[to].Position);
                float travel = layout.Travel(from, to);
                if (float.IsInfinity(travel) || straight < 1f) continue;
                detour += travel / straight - 1f;
                movements++;
            }
            metrics[(int)Term.Travel] = movements > 0 ? detour / movements : 0f;

            // Ramp speed against what the movement deserves (Caltrans: connectors 50 mph; WSDOT lower range 25 mph), safety and conflicts.
            float target = system ? 80f : 50f;
            int terminalRamps = 0;
            foreach (var strand in layout.Strands)
            {
                if (strand.Role != Role.Direct && strand.Role != Role.SemiDirect && strand.Role != Role.Loop && strand.Role != Role.Diagonal) continue;
                float speed = Standards.SpeedKph(strand.Designed.MinimumRadius);
                metrics[(int)Term.RampSpeed] += math.max(0f, 1f - speed / target);
                if (strand.Role == Role.Loop) metrics[(int)Term.Safety] += system ? 1f : 0.4f;
                // A windmill's blade crosses its highway on its tight turn: steep and hard to see ahead (RAA, catalogue 1a:
                // "steep grades, sight problems"; windmills are rarely built now).
                if (design != null && strand.Movement >= 0 && strand.Movement < design.Movements.Count && design.Movements[strand.Movement].Form == RampForm.Windmill)
                    metrics[(int)Term.Safety] += 1.5f;
                if (strand.Designed.MinimumRadius < 45f) metrics[(int)Term.Safety] += 0.5f;
                bool startsAtTerminal = layout.Nodes[strand.StartNode].Kind == NodeKind.Terminal, endsAtTerminal = layout.Nodes[strand.EndNode].Kind == NodeKind.Terminal;
                if (startsAtTerminal || endsAtTerminal) terminalRamps++;
                // Room to grow: a ramp hard against the area's edge has nowhere to widen.
                float edge = EdgeDistance(site, strand);
                metrics[(int)Term.Room] += math.max(0f, (30f - edge) / 30f);
            }
            // A braided design's inner turns leave and join from the fast lane, on the outside of their swapped carriageways:
            // drivers look for exits on the slow side (Caltrans, CD 122), so each such exit and entry costs as a tight curve does.
            if (design != null && design.Braided)
                foreach (var movement in design.Movements)
                    if (!movement.Through && movement.Turn > 0f) metrics[(int)Term.Safety] += 2f * 0.5f;
            if (site.Kind == SiteKind.Service4)
            {
                // A terminal ramp that serves both turns makes one of them turn left across the crossroad's traffic.
                metrics[(int)Term.Conflicts] = design.Terminal != ServiceTerminal.Junctions ? ServiceRings.Conflicts(design) : design.SinglePoint ? 2f : 0f;
                if (!design.SinglePoint && design.Terminal == ServiceTerminal.Junctions)
                    for (int d = 0; d < 2; d++)
                    {
                        if (design.Off[d] != ServiceForm.Both) metrics[(int)Term.Conflicts] += 1f;
                        if (design.On[d] != ServiceForm.Both) metrics[(int)Term.Conflicts] += 1f;
                    }
            }

            if (site.Kind == SiteKind.Street3 || site.Kind == SiteKind.Street4)
            {
                // Every junction on a two-way street has turns across its traffic; a roundabout's junctions only yield and weave.
                foreach (var node in layout.Nodes)
                    if ((node.Kind == NodeKind.Terminal || node.Kind == NodeKind.Junction) && node.Host >= 0 && layout.Strands[node.Host].Role == Role.Crossroad)
                        metrics[(int)Term.Conflicts] += 1f;
                foreach (var strand in layout.Strands) if (strand.Role == Role.Ring) metrics[(int)Term.Conflicts] += 1f;
            }

            // At Realistic size a two-highway design is judged as a real one: weaving on the main lanes, at highway speed, counts
            // double (taking it onto slower collector roads is what those are for), and every ramp nose on the main lanes beyond one
            // exit and one entry per carriageway costs a Looks point (the target look: ramps leave and join collector roads).
            float real = site.Kind == SiteKind.System4 ? math.saturate(standards.Size * 2f - 1f) : 0f;
            // Weaving: an entry followed by an exit on the same road, the shorter the worse (WSDOT Exh. 1360-3).
            float weave = new Standards(1f).SpacingWeave(system);
            foreach (var strand in layout.Strands)
            {
                var attachments = strand.Attachments;
                for (int i = 0; i < attachments.Count; i++)
                {
                    if (attachments[i].Kind != NodeKind.Merge) continue;
                    for (int j = i + 1; j < attachments.Count; j++)
                        if (attachments[j].Kind == NodeKind.Diverge)
                        {
                            float gap = attachments[j].Station - attachments[i].Station;
                            float main = strand.Role == Role.Mainline ? 1f + real : 1f;
                            if (gap < weave) { metrics[(int)Term.Weaving] += main * (1f + (1f - gap / weave)); metrics[(int)Term.Safety] += main * 0.5f * (1f - gap / weave); }
                            break;
                        }
                }
            }
            // Lopsided counts more at Realistic too: a real-scale crossing shows its balance (or lack of it) from far off.
            metrics[(int)Term.Looks] = Looks(layout, site) + Lopsided(site, design) * (1f + 1.5f * real);
            if (real > 0f)
                foreach (var strand in layout.Strands)
                {
                    if (strand.Role != Role.Mainline) continue;
                    int noses = 0;
                    foreach (var attachment in strand.Attachments) if (attachment.Kind == NodeKind.Diverge || attachment.Kind == NodeKind.Merge) noses++;
                    metrics[(int)Term.Looks] += real * math.max(0, noses - 2);
                }
            metrics[(int)Term.Realism] = Realism(layout, site, design, metrics[(int)Term.Levels]);
            return metrics;
        }

        private static float EdgeDistance(Site site, Strand strand)
        {
            if (site.Boundary.Length < 3) return 1000f;
            float nearest = float.MaxValue;
            for (int k = 0; k < strand.Points.Length; k += 3)
            {
                float halfWidth = strand.WidthAt(strand.Stations[k]) * 0.5f;
                for (int i = 0, previous = site.Boundary.Length - 1; i < site.Boundary.Length; previous = i++)
                    nearest = math.min(nearest, Plan.DistanceToSegment(strand.Points[k], site.Boundary[previous], site.Boundary[i], out _) - halfWidth);
            }
            return nearest;
        }

        /// <summary>
        /// How engineered it looks: ramps that do the same job are the same size (symmetry), curves sit at the design radius
        /// rather than squeezed below it, and nothing turns sharply after a long straight.
        /// </summary>
        /// <summary>
        /// Two straight highways crossing look the same turned half round: a design that does too keeps opposite left turns
        /// alike (loops in opposite quadrants, flyovers in the other two: the cloverstack of the target look, docs/targets).
        /// One point for each opposite pair whose left turns differ, on such a site.
        /// </summary>
        internal static float Lopsided(Site site, Design design)
        {
            if (site.Kind != SiteKind.System4 || site.Legs.Count != 4) return 0f;
            for (int i = 0; i < 4; i++)
            {
                var leg = site.Legs[i];
                var opposite = site.Legs[(i + 2) % 4];
                if (leg.Partner != opposite || leg.In == null || opposite.In == null || leg.In.Lanes != opposite.In.Lanes) return 0f;
            }
            var forms = new RampForm[4];
            foreach (var movement in design.Movements)
                if (!movement.Through && movement.Turn > 0f && movement.From >= 0 && movement.From < 4) forms[movement.From] = movement.Form;
            return (forms[0] != forms[2] ? 1f : 0f) + (forms[1] != forms[3] ? 1f : 0f);
        }

        private static float Looks(Layout layout, Site site)
        {
            float penalty = 0f;
            var byRole = new Dictionary<Role, List<float>>();
            foreach (var strand in layout.Strands)
            {
                if (strand.Movement < 0 && strand.Role != Role.Diagonal && strand.Role != Role.Loop) continue;
                if (!byRole.TryGetValue(strand.Role, out var lengths)) byRole[strand.Role] = lengths = new List<float>();
                lengths.Add(strand.Path.Length);
                // Judged on the line as laid: the smooth pass changes how a curve is drawn, not the design (its radius, its straights).
                float radius = strand.Designed.MinimumRadius, design = layout.Standards.Radius(strand.Role);
                if (radius < design * 0.95f) penalty += (design - radius) / design;
                var segments = strand.Designed.Segments;
                for (int i = 1; i < segments.Count; i++)
                    if (segments[i - 1].Curvature == 0f && segments[i - 1].Length > 150f && math.abs(segments[i].Curvature) > 1f / 80f) penalty += 0.5f;
            }
            foreach (var lengths in byRole.Values)
            {
                if (lengths.Count < 2) continue;
                float least = float.MaxValue, most = 0f;
                foreach (float length in lengths) { least = math.min(least, length); most = math.max(most, length); }
                penalty += (most - least) / (most + least);
            }
            return penalty;
        }

        /// <summary>
        /// How unlike a real interchange the design is (0 is as real ones are; every point is one clear flaw), against its
        /// family's row of <see cref="RealRanges"/> (measured from OpenStreetMap, © OpenStreetMap contributors, ODbL): loop and
        /// connector radii, the straight share of a ramp, levels, and how far ramps reach from the junction's middle. Real ramps
        /// also change curvature gently.
        /// </summary>
        private static float Realism(Layout layout, Site site, Design design, float levels)
        {
            var standards = layout.Standards;
            var real = RealRanges.For(Label.Name(layout, design, (int)levels));
            // Real radii, scaled to the Size: a Compact design is a real one shrunk, so its ranges shrink with it.
            float shrink = standards.LoopRadius / new Standards(1f).LoopRadius;
            float penalty = 0f;
            float2 centre = site.Centre;
            // Reach as OpenStreetMap measures it (docs/OSM-TUNING.md): in the median non-loop ramp's tightest radius, plus 60 m.
            var radii = new List<float>();
            foreach (var strand in layout.Strands)
                if ((strand.Role == Role.Direct || strand.Role == Role.SemiDirect || strand.Role == Role.Diagonal) && !float.IsInfinity(strand.Designed.MinimumRadius))
                    radii.Add(strand.Designed.MinimumRadius);
            radii.Sort();
            float median = radii.Count > 0 ? radii[radii.Count / 2] : standards.ConnectorRadius;
            float reach = real.ReachMax * median + 60f;
            foreach (var strand in layout.Strands)
            {
                bool ramp = strand.Role == Role.Direct || strand.Role == Role.SemiDirect || strand.Role == Role.Loop || strand.Role == Role.Diagonal;
                if (!ramp) continue;
                float radius = strand.Designed.MinimumRadius;
                if (strand.Role == Role.Loop)
                {
                    if (radius < real.LoopMin * shrink * 0.85f) penalty += (real.LoopMin * shrink * 0.85f - radius) / 10f;
                    if (radius > real.LoopMax * shrink * 1.3f) penalty += (radius - real.LoopMax * shrink * 1.3f) / 20f;
                }
                else if (strand.Role != Role.Diagonal)
                {
                    if (radius < real.ConnectorMin * shrink * 0.85f) penalty += (real.ConnectorMin * shrink * 0.85f - radius) / 20f;
                    if (radius > real.ConnectorMax * shrink * 1.3f && !float.IsInfinity(radius)) penalty += (radius - real.ConnectorMax * shrink * 1.3f) / 100f;
                }
                // Straights inside the ramp (its leads aside): real ramps are mostly curve.
                float straight = 0f, longest = 0f, jumps = 0f, travelled = 0f, curved = 0f;
                var segments = strand.Designed.Segments;
                float laid = strand.Designed.Length;
                for (int i = 0; i < segments.Count; i++)
                {
                    var segment = segments[i];
                    bool lead = travelled < strand.LeadStart - 1f || travelled + segment.Length > laid - strand.LeadEnd + 1f;
                    if (segment.Curvature == 0f && !lead) { straight += segment.Length; longest = math.max(longest, segment.Length); }
                    if (segment.Curvature != 0f) curved += segment.Length;
                    if (i > 0) jumps += math.abs(segment.Curvature - segments[i - 1].Curvature) * standards.ConnectorRadius;
                    travelled += segment.Length;
                }
                float share = straight / math.max(1f, laid);
                if (share > real.StraightMax) penalty += (share - real.StraightMax) * 3f;
                if (longest > 1.6f * standards.ConnectorRadius) penalty += (longest - 1.6f * standards.ConnectorRadius) / standards.ConnectorRadius;
                // Sudden changes of curvature (a road goes from straight into a tight arc where real ones ease in on a spiral).
                penalty += math.max(0f, jumps - 3f) * 0.15f;
                // Compactness: the ramp's far side from the junction's centre, against what its turn needs.
                float far = 0f;
                for (int k = 0; k < strand.Points.Length; k += 4) far = math.max(far, math.distance(strand.Points[k], centre));
                if (far > reach) penalty += (far - reach) / reach * 2f;
            }
            if (levels > real.LevelsMax) penalty += (levels - real.LevelsMax) * 2f;
            if (levels < real.LevelsMin) penalty += (real.LevelsMin - levels) * 1f;
            return penalty;
        }

        public static float Total(float[] metrics, Weights weights)
        {
            float total = 0f;
            for (int term = 0; term < metrics.Length; term++) total += weights[(Term)term] * metrics[term] / Scale((Term)term);
            return total;
        }

        public static readonly string[] Names =
        {
            "bridge deck m2", "bridges", "earthwork m3", "land m2", "levels", "height m", "detour", "slow ramps", "weaving",
            "lane changes", "safety", "noise", "looks", "room", "fit", "at-grade conflicts", "cost", "realism",
        };
    }
}
