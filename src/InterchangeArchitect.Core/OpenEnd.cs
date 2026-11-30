// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using Unity.Mathematics;

namespace InterchangeArchitect.Core
{
    /// <summary>
    /// What an open end carries. Each class keeps its own rules: highways meet only highways (and roads at a service
    /// interchange), paths join paths, tracks join their own kind of track and are only ever crossed by anything else.
    /// </summary>
    public enum LegClass { Unknown, Highway, Arterial, Local, BusRoad, BikeRoad, Path, BikePath, Train, Tram, Subway }

    /// <summary>
    /// The end of a road with nothing joined to it: where an interchange can connect. Plain data, copied from the game on the
    /// main thread, so the planner can read it on any thread.
    /// </summary>
    public sealed class OpenEnd
    {
        /// <summary>The game's node at the end, packed (version, index), so a build can join it.</summary>
        public long Node;

        /// <summary>The road edge that ends here, packed the same way.</summary>
        public long Edge;

        /// <summary>
        /// That edge's length; 0 when unknown. A piece carrying the road straight on with its prefab merges with it into one edge
        /// unless the two together pass the game's longest edge (GameRules.SteepMerge).
        /// </summary>
        public float EdgeLength;

        public float3 Position;

        /// <summary>Unit vector out of the road into the gap: the way a car driving up to the end is heading.</summary>
        public float3 Direction;

        /// <summary>The end's height over the ground beneath it.</summary>
        public float HeightAboveGround;

        /// <summary>The game's own elevation of the node; 0 on the ground.</summary>
        public float Elevation;

        /// <summary>The road's prefab name, a Road Builder road's included.</summary>
        public string Prefab = "";

        /// <summary>The road's width, kerb to kerb, in metres.</summary>
        public float Width;

        /// <summary>The road follows the game's highway rules.</summary>
        public bool Highway;

        /// <summary>Lanes bringing traffic up to the end, into the interchange.</summary>
        public int LanesIn;

        /// <summary>Lanes taking traffic away from the end, out of the interchange.</summary>
        public int LanesOut;

        public bool OneWay => LanesIn == 0 || LanesOut == 0;

        /// <summary>
        /// What the end carries, as the game side reads it from the prefab (paths and tracks have no driving lanes, so their
        /// lane counts stay 0). Unknown lets the planner tell from <see cref="Highway"/>, the prefab's name, lanes and width.
        /// </summary>
        public LegClass Class;

        /// <summary>
        /// Where this road could start instead, further back along it inside the area, when the mod may take up its last stretch
        /// and rebuild it as part of the interchange; null when it can't. Planned with only when the ends as they are have no room.
        /// </summary>
        public OpenEnd Back;

        /// <summary>
        /// One road of an existing at-grade junction the interchange replaces: its end is the junction itself, so it is planned
        /// only from <see cref="Back"/>, its last stretch and the junction taken up.
        /// </summary>
        public bool AtJunction;

        internal OpenEnd Copy() => (OpenEnd)MemberwiseClone();
    }
}
