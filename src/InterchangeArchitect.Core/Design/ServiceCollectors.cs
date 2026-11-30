// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>
    /// Collector-distributor roads in service interchanges (Caltrans L-10: a full cloverleaf as a service interchange "use C-D";
    /// SD DOT: a cloverleaf weave over 1,000 veh/h moves to a C-D road). Where loops leave and join the same highway
    /// direction, a one-lane road beside it takes every ramp of that direction, so the weave between the loops happens off the
    /// highway. The highway keeps one exit and one entry per direction.
    /// </summary>
    internal static class ServiceCollectors
    {
        /// <summary>The designs with collector roads: the two-loop parclo and the service cloverleaf, tight or spread.</summary>
        public static void Enumerate(List<Design> designs)
        {
            foreach (bool spread in new[] { false, true })
                foreach (var form in new[] { ServiceForm.Loop, ServiceForm.Both })
                {
                    var design = new Design { Kind = SiteKind.Service4, Spread = spread, Collectors = true };
                    for (int d = 0; d < 2; d++) { design.Off[d] = form; design.On[d] = form; }
                    designs.Add(design);
                }
        }

        /// <summary>
        /// The road each direction's ramps leave and join: the highway itself, or (with collector roads) a collector road placed
        /// beside it, long enough for the ramps' noses to keep their spacing on it. Null when a collector road doesn't fit.
        /// </summary>
        public static Strand[] Hosts(Layout layout, Design design, Strand[] directions, float[] directionAt, float near, int only)
        {
            var hosts = (Strand[])directions.Clone();
            if (!design.Collectors) return hosts;
            var standards = layout.Standards;
            for (int d = 0; d < 2; d++)
            {
                if (only >= 0 && d != only) continue;
                var main = directions[d];
                float at = directionAt[d];
                bool both = design.Off[d] == ServiceForm.Both || design.On[d] == ServiceForm.Both;
                float reach = near + 2f * standards.LoopRadius + standards.SpacingSame + standards.ExitLead;
                // A service cloverleaf puts both a diagonal and a loop on each half of the collector road: it needs an extra
                // exit-then-entry spacing and a loop's room beyond the parclo's collector road.
                float fromMax = at - reach, toMin = at + reach;
                if (both)
                {
                    reach += standards.SpacingExitEntry + 1.5f * standards.LoopRadius;
                    // Its longer collector road may start and end nearer the area's edge than the reach (a piece's length off it).
                    float margin = Standards.MinimumPiece(main.Width) + 8f;
                    fromMax = math.max(margin, at - reach);
                    toMin = math.min(main.Path.Length - margin, at + reach);
                }
                var spec = new RampSpec
                {
                    Name = "a collector road", Form = RampForm.Collector, Role = Role.Collector, Radius = standards.ConnectorRadius * 2f,
                    Start = Anchor.Exit(main.Id, 0f, fromMax), End = Anchor.Entry(main.Id, toMin, main.Path.Length),
                };
                spec.Start.Parallel = spec.End.Parallel = true;
                var placed = layout.Place(spec);
                if (placed == null) return null;
                placed.Corridor = main.Corridor;
                hosts[d] = placed;
            }
            return hosts;
        }

        /// <summary>The station on a road nearest a point (a collector road runs beside its highway, so stations carry across).</summary>
        public static float Along(Strand strand, float2 point)
        {
            float best = float.MaxValue, station = 0f;
            for (int k = 0; k < strand.Points.Length; k++)
            {
                float distance = math.distancesq(strand.Points[k], point);
                if (distance < best) { best = distance; station = strand.Stations[k]; }
            }
            return station;
        }

        /// <summary>The highway a ramp's host belongs to: itself, or the highway a collector road leaves.</summary>
        public static int Highway(Layout layout, int host)
        {
            if (host < 0 || layout.Strands[host].Role != Role.Collector) return host;
            return layout.Nodes[layout.Strands[host].StartNode].Host;
        }
    }
}
