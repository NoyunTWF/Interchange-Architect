// Interchange Architect. Original work by TevBenji, 2026-11 (from Stepped Streets). GPL-3.0.
using System;
using System.Collections.Generic;
using Game.Net;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;

namespace InterchangeArchitect.Build
{
    /// <summary>
    /// The game's road prefabs, highways included. Road Builder's roads are ordinary prefabs once it has made them, so they are
    /// listed too, under the names their players gave them; read the list again whenever it matters, as Road Builder adds and
    /// renames roads while the game runs.
    /// </summary>
    internal static class RoadCatalog
    {
        internal sealed class Road
        {
            public string Name;
            public string Label;
            public Entity Prefab;
            public float HalfWidth;
            public bool Highway;
        }

        public static List<Road> List(EntityManager entities, PrefabSystem prefabs, Func<string, string> localise)
        {
            var roads = new List<Road>();
            using (var query = entities.CreateEntityQuery(ComponentType.ReadOnly<RoadData>(), ComponentType.ReadOnly<NetGeometryData>(),
                ComponentType.ReadOnly<PrefabData>()))
            using (var list = query.ToEntityArray(Allocator.Temp))
                foreach (var entity in list)
                {
                    var geometry = entities.GetComponentData<NetGeometryData>(entity);
                    if (!(geometry.m_DefaultWidth > 0f)) continue;
                    if (!prefabs.TryGetPrefab<PrefabBase>(entities.GetComponentData<PrefabData>(entity), out var prefab) || prefab == null) continue;
                    string name = prefab.name;
                    if (string.IsNullOrEmpty(name)) continue;
                    roads.Add(new Road
                    {
                        Name = name,
                        Label = localise?.Invoke(name) ?? name,
                        Prefab = entity,
                        HalfWidth = geometry.m_DefaultWidth * 0.5f,
                        Highway = (entities.GetComponentData<RoadData>(entity).m_Flags & Game.Prefabs.RoadFlags.UseHighwayRules) != 0,
                    });
                }
            roads.Sort((first, second) => string.CompareOrdinal(first.Name, second.Name));
            return roads;
        }

        /// <summary>Any net prefab with exactly this name (a road, a track or a path), or Null.</summary>
        public static Entity FindNet(EntityManager entities, PrefabSystem prefabs, string name)
        {
            using (var query = entities.CreateEntityQuery(ComponentType.ReadOnly<NetGeometryData>(), ComponentType.ReadOnly<PrefabData>()))
            using (var list = query.ToEntityArray(Allocator.Temp))
                foreach (var entity in list)
                    if (prefabs.TryGetPrefab<PrefabBase>(entities.GetComponentData<PrefabData>(entity), out var prefab) && prefab != null
                        && string.Equals(prefab.name, name, StringComparison.OrdinalIgnoreCase)) return entity;
            return Entity.Null;
        }

        /// <summary>The road with exactly this name, or null: an interchange built from a stand-in road would be the wrong one.</summary>
        public static Road Find(EntityManager entities, PrefabSystem prefabs, string name)
        {
            foreach (var road in List(entities, prefabs, null))
                if (string.Equals(road.Name, name, StringComparison.OrdinalIgnoreCase)) return road;
            return null;
        }
    }
}
