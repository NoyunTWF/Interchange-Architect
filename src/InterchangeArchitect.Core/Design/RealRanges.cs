// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
// The ranges below were measured from OpenStreetMap data, © OpenStreetMap contributors, available under the Open Database
// Licence (https://www.openstreetmap.org/copyright).
using System.Collections.Generic;
using System.Globalization;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>
    /// What real interchanges measure, per family: the table the realism term scores against, from a few hundred real
    /// interchanges measured in OpenStreetMap (reference/osm/tuning/ranges.json, docs/OSM-TUNING.md). <see cref="Parse"/>
    /// reads a newer file over it family by family. Lengths are full size (Realistic); Compact shrinks them.
    /// </summary>
    internal sealed class RealRange
    {
        public float LoopMin = 42f, LoopMax = 76f;
        public float ConnectorMin = 53f, ConnectorMax = 320f;

        /// <summary>The straight part of a ramp (its leads aside), as a share of it.</summary>
        public float StraightMax = 0.66f;
        public float LevelsMin = 2f, LevelsMax = 4f;

        /// <summary>
        /// How far ramps reach from the junction's middle: (farthest ramp point − 60 m) over the median non-loop ramp's
        /// tightest radius, as docs/OSM-TUNING.md measures it. The median of real ones, not their tail: compact is the aim.
        /// </summary>
        public float ReachMax = 2.2f;

        /// <summary>Real interchanges the row was measured on; a thin row (fewer than <see cref="RealRanges.Thin"/>) gives way to its parent.</summary>
        public int Count;
    }

    internal static class RealRanges
    {
        /// <summary>Rows measured on fewer interchanges than this give way to their parent family (OSM-TUNING: thin rows).</summary>
        public const int Thin = 8;

        /// <summary>Per family (lower case, as in docs/OSM-TUNING.md); "default" for the rest.</summary>
        public static Dictionary<string, RealRange> Table = Defaults();

        /// <summary>
        /// reference/osm/tuning/ranges.json of 28 November 2026 (405 real interchanges in 10 countries): each family's p10 and
        /// p90, and the median reach. © OpenStreetMap contributors, ODbL 1.0. Families without loops keep the default loop row.
        /// </summary>
        private static Dictionary<string, RealRange> Defaults() => new Dictionary<string, RealRange>
        {
            ["default"] = new RealRange { Count = 405, LoopMin = 41f, LoopMax = 103f, ConnectorMin = 42f, ConnectorMax = 284f, StraightMax = 0.84f, LevelsMin = 2f, LevelsMax = 2f, ReachMax = 5.2f },
            ["cloverleaf"] = new RealRange { Count = 25, LoopMin = 52f, LoopMax = 115f, ConnectorMin = 53f, ConnectorMax = 254f, StraightMax = 0.82f, LevelsMin = 2f, LevelsMax = 2f, ReachMax = 6.6f },
            ["cloverleaf_cd"] = new RealRange { Count = 19, LoopMin = 53f, LoopMax = 104f, ConnectorMin = 57f, ConnectorMax = 266f, StraightMax = 0.81f, LevelsMin = 2f, LevelsMax = 2f, ReachMax = 7.1f },
            ["clovermill"] = new RealRange { Count = 22, LoopMin = 46f, LoopMax = 107f, ConnectorMin = 52f, ConnectorMax = 228f, StraightMax = 0.71f, LevelsMin = 2f, LevelsMax = 2f, ReachMax = 5.8f },
            ["cloverstack"] = new RealRange { Count = 4, LoopMin = 81f, LoopMax = 81f, ConnectorMin = 86f, ConnectorMax = 245f, StraightMax = 0.9f, LevelsMin = 3f, LevelsMax = 4f, ReachMax = 5.74f },
            ["diamond"] = new RealRange { Count = 59, ConnectorMin = 39f, ConnectorMax = 367f, StraightMax = 0.93f, LevelsMin = 1f, LevelsMax = 2f, ReachMax = 4.0f },
            ["directional_t"] = new RealRange { Count = 24, ConnectorMin = 89f, ConnectorMax = 380f, StraightMax = 0.73f, LevelsMin = 2f, LevelsMax = 3f, ReachMax = 4.4f },
            ["dumbbell"] = new RealRange { Count = 3, ConnectorMin = 47f, ConnectorMax = 78f, StraightMax = 0.53f, LevelsMin = 2f, LevelsMax = 2f, ReachMax = 7.8f },
            ["hybrid"] = new RealRange { Count = 38, LoopMin = 50f, LoopMax = 86f, ConnectorMin = 41f, ConnectorMax = 232f, StraightMax = 0.7f, LevelsMin = 2f, LevelsMax = 3f, ReachMax = 6.8f },
            ["parclo"] = new RealRange { Count = 59, LoopMin = 37f, LoopMax = 102f, ConnectorMin = 37f, ConnectorMax = 165f, StraightMax = 0.71f, LevelsMin = 2f, LevelsMax = 2f, ReachMax = 5.7f },
            ["parclo_a2"] = new RealRange { Count = 16, LoopMin = 38f, LoopMax = 94f, ConnectorMin = 38f, ConnectorMax = 166f, StraightMax = 0.78f, LevelsMin = 2f, LevelsMax = 2f, ReachMax = 5.4f },
            ["parclo_a4"] = new RealRange { Count = 8, LoopMin = 44f, LoopMax = 81f, ConnectorMin = 71f, ConnectorMax = 155f, StraightMax = 0.51f, LevelsMin = 2f, LevelsMax = 2f, ReachMax = 5.3f },
            ["parclo_ab2"] = new RealRange { Count = 19, LoopMin = 35f, LoopMax = 233f, ConnectorMin = 35f, ConnectorMax = 118f, StraightMax = 0.67f, LevelsMin = 2f, LevelsMax = 2f, ReachMax = 6.0f },
            ["parclo_ab4"] = new RealRange { Count = 6, LoopMin = 39f, LoopMax = 218f, ConnectorMin = 36f, ConnectorMax = 184f, StraightMax = 0.61f, LevelsMin = 2f, LevelsMax = 2f, ReachMax = 5.4f },
            ["parclo_b2"] = new RealRange { Count = 7, LoopMin = 40f, LoopMax = 80f, ConnectorMin = 36f, ConnectorMax = 204f, StraightMax = 0.65f, LevelsMin = 2f, LevelsMax = 2f, ReachMax = 3.6f },
            ["parclo_b4"] = new RealRange { Count = 3, LoopMin = 32f, LoopMax = 55f, ConnectorMin = 50f, ConnectorMax = 308f, StraightMax = 0.85f, LevelsMin = 2f, LevelsMax = 2f, ReachMax = 8.6f },
            ["roundabout"] = new RealRange { Count = 30, ConnectorMin = 40f, ConnectorMax = 286f, StraightMax = 0.93f, LevelsMin = 2f, LevelsMax = 2f, ReachMax = 3.7f },
            ["spui"] = new RealRange { Count = 7, ConnectorMin = 33f, ConnectorMax = 376f, StraightMax = 0.85f, LevelsMin = 2f, LevelsMax = 2f, ReachMax = 3.0f },
            ["stack"] = new RealRange { Count = 13, ConnectorMin = 73f, ConnectorMax = 220f, StraightMax = 0.76f, LevelsMin = 3f, LevelsMax = 4f, ReachMax = 9.4f },
            ["trumpet"] = new RealRange { Count = 25, LoopMin = 38f, LoopMax = 85f, ConnectorMin = 48f, ConnectorMax = 204f, StraightMax = 0.77f, LevelsMin = 2f, LevelsMax = 2f, ReachMax = 4.0f },
            ["turbine"] = new RealRange { Count = 22, ConnectorMin = 68f, ConnectorMax = 266f, StraightMax = 0.69f, LevelsMin = 2f, LevelsMax = 3f, ReachMax = 7.8f },
            ["windmill"] = new RealRange { Count = 2, ConnectorMin = 53f, ConnectorMax = 169f, StraightMax = 0.67f, LevelsMin = 2f, LevelsMax = 2f, ReachMax = 12.1f },
        };

        /// <summary>A label's families, its own first, then its parents (OSM-TUNING section 4's classifier names).</summary>
        public static string[] Families(string label)
        {
            string name = (label ?? "").ToLowerInvariant();
            bool Has(string part) => name.Contains(part);
            if (Has("cloverleaf with collector")) return new[] { "cloverleaf_cd", "cloverleaf" };
            if (Has("clovermill")) return new[] { "clovermill", "hybrid" };
            if (Has("cloverstack")) return new[] { "cloverstack", "hybrid" };
            if (Has("cloverleaf with one flyover") || Has("pretzel") || Has("quarter-clover") || Has("hybrid") || Has("half cloverleaf") || Has("butterfly"))
                return new[] { "hybrid" };
            if (Has("cloverleaf")) return new[] { "cloverleaf" };
            if (Has("stack")) return new[] { "stack" };
            if (Has("windmill")) return new[] { "windmill", "turbine" };
            if (Has("turbine t") || Has("directional") || Has("braided")) return new[] { "directional_t" };
            if (Has("turbine")) return new[] { "turbine" };
            if (Has("trumpet")) return new[] { "trumpet" };
            if (Has("parclo a2")) return new[] { "parclo_a2", "parclo" };
            if (Has("parclo b2")) return new[] { "parclo_b2", "parclo" };
            if (Has("parclo a4")) return new[] { "parclo_a4", "parclo" };
            if (Has("parclo b4")) return new[] { "parclo_b4", "parclo" };
            if (Has("parclo ab")) return new[] { "parclo_ab2", "parclo" };
            if (Has("parclo")) return new[] { "parclo" };
            if (Has("single-point")) return new[] { "spui", "diamond" };
            if (Has("dumbbell") || Has("dogbone")) return new[] { "dumbbell", "roundabout" };
            if (Has("roundabout")) return new[] { "roundabout" };
            if (Has("diamond") || Has("contraflow")) return new[] { "diamond" };
            return new string[0];
        }

        /// <summary>The ranges for a label: its family's row, its parent's where that row is thin, else the default.</summary>
        public static RealRange For(string label)
        {
            foreach (var key in Families(label))
                if (Table.TryGetValue(key, out var range) && range.Count >= Thin) return range;
            return Table["default"];
        }

        /// <summary>
        /// Reads the tuning file's families over the defaults. Expected shape (any key may be missing):
        /// <c>{ "families": { "trumpet": { "loopRadius": [42, 76], "connectorRadius": [45, 260], "straightShare": [0, 0.6],
        /// "levels": [2, 2], "reach": [0, 2.2] }, ... } }</c>. Anything it can't read keeps the default.
        /// </summary>
        public static Dictionary<string, RealRange> Parse(string json)
        {
            var table = Defaults();
            if (string.IsNullOrEmpty(json)) return table;
            int families = json.IndexOf("\"families\"", System.StringComparison.Ordinal);
            if (families < 0) return table;
            int position = json.IndexOf('{', families);
            while (position >= 0 && position < json.Length)
            {
                int nameStart = json.IndexOf('"', position + 1);
                if (nameStart < 0) break;
                int nameEnd = json.IndexOf('"', nameStart + 1);
                int bodyStart = json.IndexOf('{', nameEnd);
                int bodyEnd = json.IndexOf('}', bodyStart + 1);
                if (nameEnd < 0 || bodyStart < 0 || bodyEnd < 0) break;
                string name = json.Substring(nameStart + 1, nameEnd - nameStart - 1).ToLowerInvariant();
                string body = json.Substring(bodyStart, bodyEnd - bodyStart + 1);
                var range = table.TryGetValue(name, out var known) ? known : new RealRange();
                if (Pair(body, "loopRadius", out var loop)) { range.LoopMin = loop.x; range.LoopMax = loop.y; }
                if (Pair(body, "connectorRadius", out var connector)) { range.ConnectorMin = connector.x; range.ConnectorMax = connector.y; }
                if (Pair(body, "straightShare", out var straight)) range.StraightMax = straight.y;
                if (Pair(body, "levels", out var levels)) { range.LevelsMin = levels.x; range.LevelsMax = levels.y; }
                if (Pair(body, "reach", out var reach)) range.ReachMax = reach.y;
                if (Number(body, "count", out float count)) range.Count = (int)count;
                table[name] = range;
                position = bodyEnd + 1;
                // The families object ends where the next non-space character closes it.
                while (position < json.Length && (json[position] == ',' || char.IsWhiteSpace(json[position]))) position++;
                if (position >= json.Length || json[position] == '}') break;
                position--;
            }
            return table;
        }

        private static bool Number(string body, string key, out float value)
        {
            value = 0f;
            int at = body.IndexOf("\"" + key + "\"", System.StringComparison.Ordinal);
            if (at < 0) return false;
            int colon = body.IndexOf(':', at), stop = colon;
            while (stop + 1 < body.Length && (char.IsDigit(body[stop + 1]) || body[stop + 1] == '.' || body[stop + 1] == ' ' || body[stop + 1] == '-')) stop++;
            return colon >= 0 && float.TryParse(body.Substring(colon + 1, stop - colon).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static bool Pair(string body, string key, out float2 value)
        {
            value = default;
            int at = body.IndexOf("\"" + key + "\"", System.StringComparison.Ordinal);
            if (at < 0) return false;
            int open = body.IndexOf('[', at), close = body.IndexOf(']', open + 1);
            if (open < 0 || close < 0) return false;
            var parts = body.Substring(open + 1, close - open - 1).Split(',');
            if (parts.Length != 2 || !float.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float a)
                || !float.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float b)) return false;
            value = new float2(a, b);
            return true;
        }
    }
}
