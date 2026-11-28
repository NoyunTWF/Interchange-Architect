// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
// Road Builder (JadHajjar, MIT) is never referenced: it is found by its assembly's name and asked, through its public methods
// by reflection, for a one-way road in a leg's own style. Its code showed how its roads are made (ROAD-BUILDER-NOTES 1-2);
// none of it is copied here.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Game.Prefabs;
using Unity.Entities;

namespace InterchangeArchitect.Build
{
    /// <summary>
    /// Ramps that match a Road Builder highway: the leg's own lanes, shoulders, speed and grade, one way, with as many lanes as
    /// the ramp needs, made as an ordinary Road Builder road (hidden from the toolbar) so Road Builder saves it with the city as
    /// it does the player's own. Any failure means the game's own one-way highway instead.
    /// </summary>
    internal static class RoadBuilderRamps
    {
        private const string Assembly = "RoadBuilder";
        private const string SystemType = "RoadBuilder.Systems.RoadBuilderSystem";
        private const string SaveUtility = "RoadBuilder.Utilities.LocalSaveUtil";
        private const string CarGroup = "RoadBuilder.LaneGroups.CarGroupPrefab";
        private const string MedianGroup = "RoadBuilder.LaneGroups.MedianGroupPrefab";

        private static System.Reflection.Assembly Loaded() =>
            AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly => assembly.GetName().Name == Assembly);

        /// <summary>A road Road Builder made: its prefab's type, or a base of it, comes from Road Builder (Bridge Builder's test).</summary>
        public static bool IsRoadBuilderRoad(PrefabBase prefab)
        {
            for (var type = prefab?.GetType(); type != null; type = type.BaseType)
                if (type.Assembly.GetName().Name == Assembly) return true;
            return false;
        }

        /// <summary>
        /// A one-way Road Builder road like <paramref name="leg"/> with <paramref name="lanes"/> lanes, made now if it doesn't
        /// exist yet; null with the reason when it can't be. A new one has no entity for a few frames (in the first build run,
        /// 27 November 2026, none straight after AddPrefab): the net builder waits for it before placing anything.
        /// </summary>
        public static PrefabBase Ramp(World world, PrefabBase leg, int lanes, out string why)
        {
            why = "";
            try
            {
                var assembly = Loaded();
                if (assembly == null) { why = "Road Builder isn't loaded"; return null; }
                var systemType = assembly.GetType(SystemType, false);
                var system = systemType == null ? null : world.GetExistingSystemManaged(systemType);
                if (system == null) { why = "Road Builder's road system isn't running"; return null; }
                var config = leg?.GetType().GetProperty("Config")?.GetValue(leg);
                if (config == null) { why = "the leg's Road Builder configuration couldn't be read"; return null; }

                string json = RampJson(config, lanes, out string id);
                if (json == null) { why = "the leg has no car lanes to copy"; return null; }
                var configurations = systemType.GetProperty("Configurations")?.GetValue(system) as IDictionary;
                object made = configurations != null && configurations.Contains(id) ? configurations[id] : null;
                if (made == null)
                {
                    var load = assembly.GetType(SaveUtility, false)?.GetMethod("LoadFromJson", BindingFlags.Public | BindingFlags.Static);
                    var fresh = load?.Invoke(null, new object[] { json });
                    if (fresh == null) { why = "Road Builder didn't read the ramp's configuration"; return null; }
                    var add = systemType.GetMethods(BindingFlags.Public | BindingFlags.Instance).FirstOrDefault(method => method.Name == "AddPrefab" && method.GetParameters().Length == 2);
                    made = add?.Invoke(system, new[] { fresh, (object)false });
                    if (made == null) { why = "Road Builder didn't make the ramp road"; return null; }
                    Mod.Logger.Info($"Interchange Architect: asked Road Builder for a {lanes}-lane ramp like '{leg.name}': {id}");
                }
                // Road Builder's road is its own prefab (its INetworkBuilderPrefab.Prefab is an explicit member returning itself, so
                // reflection by name finds nothing: the fifth build run, 27 November 2026).
                var prefab = made as PrefabBase ?? made.GetType().GetProperty("Prefab")?.GetValue(made) as PrefabBase;
                if (prefab == null) why = "Road Builder made no prefab for the ramp";
                return prefab;
            }
            catch (Exception exception)
            {
                why = "Road Builder failed: " + (exception.GetBaseException()?.Message ?? exception.Message);
                Mod.Logger.Warn("Interchange Architect: " + why);
                return null;
            }
        }

        /// <summary>
        /// The ramp's configuration in Road Builder's own file format (its tools/dev/roads samples): the leg's settings, its
        /// right-hand outer lane on both sides when that is a shoulder or sidewalk, and its first car lane repeated, all running
        /// one way. The id is a hash of all that, so the same ramp is made once and found again.
        /// </summary>
        private static string RampJson(object config, int lanes, out string id)
        {
            id = "";
            var laneList = ((Get(config, "Lanes") as IEnumerable) ?? new object[0]).Cast<object>().ToList();
            var car = laneList.FirstOrDefault(lane => Text(lane, "GroupPrefabName") == CarGroup || Text(lane, "SectionPrefabName").Contains("Drive"));
            if (car == null) return null;
            var outer = laneList.Count > 0 ? laneList[laneList.Count - 1] : null;
            bool side = outer != null && outer != car && Text(outer, "GroupPrefabName") != CarGroup && Text(outer, "GroupPrefabName") != MedianGroup
                && !Text(outer, "SectionPrefabName").Contains("Drive");
            var lanesJson = new List<string>();
            if (side) lanesJson.Add(Lane(outer));
            for (int index = 0; index < Math.Max(1, lanes); index++) lanesJson.Add(Lane(car));
            if (side) lanesJson.Add(Lane(outer));
            string name = Text(config, "Name");
            var body = new StringBuilder();
            body.Append("\"Name\":").Append(Quote((name.Length > 0 ? name : "Highway") + (lanes == 1 ? " ramp" : $" ramp {lanes} lanes")));
            body.Append(",\"PillarPrefabName\":").Append(Quote(Text(config, "PillarPrefabName")));
            body.Append(",\"SpeedLimit\":").Append(Number(Get(config, "SpeedLimit")));
            body.Append(",\"MaxSlopeSteepness\":").Append(Number(Get(config, "MaxSlopeSteepness")));
            body.Append(",\"Category\":").Append(Quote(Get(config, "Category")?.ToString() ?? "Highway"));
            body.Append(",\"Addons\":").Append(Quote(Get(config, "Addons")?.ToString() ?? ""));
            body.Append(",\"ToolbarState\":\"Hide\"");
            body.Append(",\"Lanes\":[").Append(string.Join(",", lanesJson)).Append(']');
            string suffix = Text(config, "ID");
            suffix = suffix.Contains("-") ? suffix.Substring(suffix.LastIndexOf('-') + 1) : "0";
            id = "r" + Hash(body.ToString()) + "-" + suffix;
            var version = Get(config, "Version");
            return "{\"Type\":\"RoadConfig\",\"Version\":" + Number(version ?? 5) + ",\"OriginalID\":" + Quote(id) + ",\"ID\":" + Quote(id) + "," + body + "}";
        }

        private static string Lane(object lane)
        {
            var options = new List<string>();
            if (Get(lane, "GroupOptions") is IDictionary dictionary)
                foreach (DictionaryEntry entry in dictionary)
                    options.Add(Quote(entry.Key?.ToString() ?? "") + ":" + (entry.Value == null ? "null" : Quote(entry.Value.ToString())));
            string section = Text(lane, "SectionPrefabName"), group = Text(lane, "GroupPrefabName");
            return "{\"Version\":" + Number(Get(lane, "Version") ?? 0) + ",\"SectionPrefabName\":" + (section.Length > 0 ? Quote(section) : "null")
                + ",\"GroupPrefabName\":" + (group.Length > 0 ? Quote(group) : "null") + ",\"GroupOptions\":{" + string.Join(",", options) + "},\"Invert\":false}";
        }

        private static object Get(object of, string property) => of?.GetType().GetProperty(property)?.GetValue(of);

        private static string Text(object of, string property) => Get(of, property) as string ?? "";

        private static string Number(object value) => Convert.ToDouble(value, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture);

        private static string Quote(string value)
        {
            var text = new StringBuilder("\"");
            foreach (char character in value ?? "")
            {
                if (character == '"' || character == '\\') text.Append('\\').Append(character);
                else if (character < 32) text.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                else text.Append(character);
            }
            return text.Append('"').ToString();
        }

        /// <summary>A stable GUID from the text: the same ramp gets the same id in every session.</summary>
        private static string Hash(string text)
        {
            using (var md5 = MD5.Create())
                return new Guid(md5.ComputeHash(Encoding.UTF8.GetBytes(text))).ToString("D");
        }
    }
}
