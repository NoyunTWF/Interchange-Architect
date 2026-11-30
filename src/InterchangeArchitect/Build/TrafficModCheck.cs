// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Linq;
using InterchangeArchitect.Core;
using InterchangeArchitect.Tool;
using Unity.Entities;

namespace InterchangeArchitect.Build
{
    /// <summary>
    /// The Traffic mod (krzychu124) keeps a player's own lane connections and priorities as components of its own on the node,
    /// in the namespace Traffic.Components (ModifiedLaneConnections, ModifiedConnections, ...). A build that joins that node
    /// rebuilds its lanes, and with them goes the player's work, so the panel warns first (PRD FR-24). Found by type name in
    /// the loaded assemblies, never by referencing the mod.
    /// </summary>
    internal static class TrafficModCheck
    {
        private static List<ComponentType> s_types;

        /// <summary>The Traffic mod's node components, once; empty when the mod isn't loaded.</summary>
        private static List<ComponentType> Types()
        {
            if (s_types != null) return s_types;
            var types = new List<ComponentType>();
            try
            {
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (assembly.GetName().Name != "Traffic") continue;
                    foreach (string name in new[] { "Traffic.Components.LaneConnections.ModifiedLaneConnections", "Traffic.Components.ModifiedConnections",
                        "Traffic.Components.ModifiedIntersection", "Traffic.Components.ModifiedPriorities" })
                    {
                        var type = assembly.GetType(name, false);
                        if (type != null) types.Add(ComponentType.ReadOnly(TypeManager.GetTypeIndex(type)));
                    }
                }
            }
            catch (Exception exception) { Mod.Logger.Warn("Interchange Architect: looking for the Traffic mod failed: " + exception.Message); }
            s_types = types;
            return types;
        }

        /// <summary>How many of these open ends' nodes carry the Traffic mod's own settings.</summary>
        public static int CustomisedNodes(EntityManager entities, OpenEnd[] ends) =>
            CustomisedNodes(entities, ends.Select(end => SiteSnapshot.Unpack(end.Node)));

        /// <summary>How many of these nodes carry the Traffic mod's own settings.</summary>
        public static int CustomisedNodes(EntityManager entities, IEnumerable<Entity> nodes)
        {
            var types = Types();
            if (types.Count == 0) return 0;
            int count = 0;
            foreach (var node in nodes)
            {
                if (!entities.Exists(node)) continue;
                foreach (var type in types)
                    if (entities.HasComponent(node, type)) { count++; break; }
            }
            return count;
        }
    }
}
