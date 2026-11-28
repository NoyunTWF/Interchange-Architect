// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
// The ranges below were measured from OpenStreetMap data, © OpenStreetMap contributors, available under the Open Database
// Licence (https://www.openstreetmap.org/copyright).
using System.Collections.Generic;
using System.Globalization;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>
    /// What real interchanges measure, per family: the table the realism term scores against. The first numbers are from
    /// seven OpenStreetMap samples (reference/osm/samples, measured 27 November 2026); the tuning from a few hundred real
    /// interchanges (reference/osm/tuning/ranges.json, docs/OSM-TUNING.md) replaces them through <see cref="Parse"/>, family
    /// by family, keeping these for anything the file leaves out. Lengths are full size (Realistic); Compact shrinks them.
    /// </summary>
    internal sealed class RealRange
    {
        public float LoopMin = 42f, LoopMax = 76f;
        public float ConnectorMin = 53f, ConnectorMax = 320f;

        /// <summary>The straight part of a ramp (its leads aside), as a share of it.</summary>
        public float StraightMax = 0.66f;
        public float LevelsMin = 2f, LevelsMax = 4f;

        /// <summary>How far ramps reach from the junction's middle, in connector radii (compactness).</summary>
        public float ReachMax = 2.2f;
    }

    internal static class RealRanges
    {
        /// <summary>Per family (lower case, as in docs/OSM-TUNING.md); "default" for the rest.</summary>
        public static Dictionary<string, RealRange> Table = Defaults();

        private static Dictionary<string, RealRange> Defaults() => new Dictionary<string, RealRange>
        {
            ["default"] = new RealRange(),
            // Kamener Kreuz: loops 61–69 m, connectors 140–195 m, 2 levels; US 131/M-6: loops 73–76 m.
            ["cloverleaf"] = new RealRange { LoopMin = 49f, LoopMax = 76f, LevelsMin = 2f, LevelsMax = 2f },
            // Prins Clausplein: connectors 60–263 m, 4 levels, no loops.
            ["stack"] = new RealRange { ConnectorMin = 60f, ConnectorMax = 265f, LevelsMin = 3f, LevelsMax = 4f, ReachMax = 1.8f },
            // Lummen: connectors 121–141 m, sweeping, 2–3 levels, wide.
            ["turbine"] = new RealRange { ConnectorMin = 110f, ConnectorMax = 320f, LevelsMin = 2f, LevelsMax = 3f, ReachMax = 2.8f },
            // Ottawa: loop 50 m, connectors 26–124 m, 2 levels.
            ["trumpet"] = new RealRange { LoopMin = 42f, LoopMax = 76f, ConnectorMin = 45f, ConnectorMax = 260f, LevelsMin = 2f, LevelsMax = 2f },
            // Derry Road: loops 42–49 m.
            ["parclo"] = new RealRange { LoopMin = 38f, LoopMax = 76f, LevelsMin = 2f, LevelsMax = 2f },
            ["diamond"] = new RealRange { LevelsMin = 2f, LevelsMax = 2f },
            ["single-point"] = new RealRange { LevelsMin = 2f, LevelsMax = 2f },
        };

        /// <summary>The ranges for a label: its family's row, or the default.</summary>
        public static RealRange For(string label)
        {
            string name = (label ?? "").ToLowerInvariant();
            foreach (var key in new[] { "single-point", "cloverleaf", "clover", "stack", "turbine", "trumpet", "parclo", "diamond" })
                if (name.Contains(key) && Table.TryGetValue(key == "clover" ? "cloverleaf" : key, out var range)) return range;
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
                table[name] = range;
                position = bodyEnd + 1;
                // The families object ends where the next non-space character closes it.
                while (position < json.Length && (json[position] == ',' || char.IsWhiteSpace(json[position]))) position++;
                if (position >= json.Length || json[position] == '}') break;
                position--;
            }
            return table;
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
