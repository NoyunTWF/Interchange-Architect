// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace InterchangeArchitect.Build
{
    /// <summary>
    /// What the game refuses among a build's temporaries, read before anything is applied. Only the game's own tools hold back
    /// Apply on an error; a mod's tool has to read them itself.
    /// </summary>
    internal static class TemporaryErrors
    {
        /// <summary>
        /// How many temporaries carry the game's Error mark, and the game's own reasons in plain words, one per warning icon:
        /// "SteepSlope at (120, -40) on a 'Highway Oneway - 1 lane' edge", with "hits a 'Small Road' edge" when it names what it meets.
        /// </summary>
        public static int Read(EntityManager entities, PrefabSystem prefabs, out string reasons)
        {
            int count;
            using (var marked = entities.CreateEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Error>()))
                count = marked.CalculateEntityCount();
            var lines = new SortedSet<string>(StringComparer.Ordinal);
            using (var query = entities.CreateEntityQuery(ComponentType.ReadOnly<Game.Notifications.Icon>(), ComponentType.ReadOnly<PrefabRef>()))
            using (var icons = query.ToEntityArray(Allocator.Temp))
                foreach (var icon in icons)
                {
                    var prefab = entities.GetComponentData<PrefabRef>(icon).m_Prefab;
                    if (!entities.HasComponent<ToolErrorData>(prefab)) continue;
                    var owner = entities.HasComponent<Owner>(icon) ? entities.GetComponentData<Owner>(icon).m_Owner : Entity.Null;
                    bool ownerLive = owner != Entity.Null && entities.Exists(owner);
                    if (!entities.HasComponent<Temp>(icon) && !(ownerLive && entities.HasComponent<Temp>(owner))) continue;
                    var at = entities.GetComponentData<Game.Notifications.Icon>(icon).m_Location;
                    string line = $"{entities.GetComponentData<ToolErrorData>(prefab).m_Error} at ({at.x:0}, {at.z:0})";
                    if (ownerLive) line += " on " + Describe(entities, prefabs, owner);
                    var target = entities.HasComponent<Target>(icon) ? entities.GetComponentData<Target>(icon).m_Target : Entity.Null;
                    if (target != Entity.Null && entities.Exists(target)) line += " hits " + Describe(entities, prefabs, target);
                    lines.Add(line);
                }
            reasons = string.Join(", ", lines);
            return count;
        }

        /// <summary>
        /// How many existing roads the game would delete or replace although the build doesn't join them, and where. It does that
        /// without any error when a piece meets a road at grade (it makes a junction, up to 3.5 m apart) or is laid along one (it
        /// rebuilds that stretch), as measured in the test city on 27 November 2026. `joined` holds what the build joins on purpose.
        /// </summary>
        public static int Unplanned(EntityManager entities, PrefabSystem prefabs, HashSet<Entity> joined, out string changes)
        {
            var lines = new SortedSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<Entity>();
            using (var query = entities.CreateEntityQuery(ComponentType.ReadOnly<Temp>()))
            using (var temps = query.ToEntityArray(Allocator.Temp))
                foreach (var entity in temps)
                {
                    var temp = entities.GetComponentData<Temp>(entity);
                    var original = temp.m_Original;
                    if ((temp.m_Flags & (TempFlags.Delete | TempFlags.Replace)) == 0 || original == Entity.Null || joined.Contains(original)) continue;
                    if (!entities.Exists(original) || entities.HasComponent<Temp>(original)) continue;
                    bool edge = entities.HasComponent<Edge>(original) && entities.HasComponent<Curve>(original);
                    if (!edge && !entities.HasComponent<Node>(original)) continue;
                    if (!seen.Add(original)) continue;
                    var at = edge ? MathUtils.Position(entities.GetComponentData<Curve>(original).m_Bezier, 0.5f) : entities.GetComponentData<Node>(original).m_Position;
                    lines.Add($"{Describe(entities, prefabs, original)} at ({at.x:0}, {at.z:0})");
                }
            changes = string.Join(", ", lines);
            return seen.Count;
        }

        private static string Describe(EntityManager entities, PrefabSystem prefabs, Entity entity)
        {
            string kind = entities.HasComponent<Edge>(entity) ? "edge" : entities.HasComponent<Node>(entity) ? "node" : "object";
            string name = entities.HasComponent<PrefabRef>(entity) && prefabs.TryGetPrefab<PrefabBase>(entities.GetComponentData<PrefabRef>(entity), out var found) && found != null
                ? found.name : "?";
            return $"a '{name}' {kind}";
        }
    }
}
