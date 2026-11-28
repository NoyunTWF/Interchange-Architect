// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Unity.Entities;

namespace InterchangeArchitect.Build
{
    /// <summary>
    /// What a road, track or path carries, read from the game the way the player sees it: the class the planner keeps apart
    /// (highways meet highways, tracks join their own kind, paths join paths). Names match the planner's LegClass.
    /// </summary>
    internal static class NetClasses
    {
        // A road this wide is a main road through town rather than a street: Small Road is 16 m, Medium 24, Large 32 (GAME-FACTS 1);
        // their speed limits read 80 and 100 km/h, too close to tell them apart by.
        private const float ArterialWidth = 22f;

        /// <summary>A net edge the tool reads ends of: a road, a track or a path.</summary>
        public static bool Readable(EntityManager entities, Entity edge, Entity prefab) =>
            entities.HasComponent<Road>(edge) || entities.HasComponent<TrainTrack>(edge) || entities.HasComponent<TramTrack>(edge)
            || entities.HasComponent<SubwayTrack>(edge) || entities.HasComponent<PathwayData>(prefab);

        public static string Of(EntityManager entities, Entity edge, Entity prefab)
        {
            if (entities.HasComponent<TrackData>(prefab))
            {
                var type = entities.GetComponentData<TrackData>(prefab).m_TrackType;
                return (type & TrackTypes.Subway) != 0 ? "Subway" : (type & TrackTypes.Tram) != 0 ? "Tram" : "Train";
            }
            if (entities.HasComponent<TrainTrack>(edge)) return "Train";
            if (entities.HasComponent<TramTrack>(edge)) return "Tram";
            if (entities.HasComponent<SubwayTrack>(edge)) return "Subway";
            bool bicycles = false, bus = false;
            if (entities.HasBuffer<Game.Net.SubLane>(edge))
                foreach (var subLane in entities.GetBuffer<Game.Net.SubLane>(edge, true))
                {
                    // Every road lets bicycles share its car lanes (Road and Bicycle on the same lane, the second build run, 27 November
                    // 2026): only a lane for bicycles alone makes a bike road or a bike path.
                    if ((subLane.m_PathMethods & PathMethod.Bicycle) != 0 && (subLane.m_PathMethods & PathMethod.Road) == 0) bicycles = true;
                    var lane = subLane.m_SubLane;
                    if (!entities.HasComponent<Game.Net.CarLane>(lane) || entities.HasComponent<MasterLane>(lane)) continue;
                    var flags = entities.GetComponentData<Game.Net.CarLane>(lane).m_Flags;
                    if ((flags & CarLaneFlags.PublicOnly) != 0) bus = true;
                }
            if (entities.HasComponent<PathwayData>(prefab)) return bicycles ? "BikePath" : "Path";
            if (!entities.HasComponent<RoadData>(prefab)) return "Unknown";
            var road = entities.GetComponentData<RoadData>(prefab);
            if ((road.m_Flags & Game.Prefabs.RoadFlags.UseHighwayRules) != 0) return "Highway";
            if (bus) return "BusRoad";
            if (bicycles) return "BikeRoad";
            float width = entities.HasComponent<NetGeometryData>(prefab) ? entities.GetComponentData<NetGeometryData>(prefab).m_DefaultWidth : 0f;
            return width >= ArterialWidth ? "Arterial" : "Local";
        }
    }
}
