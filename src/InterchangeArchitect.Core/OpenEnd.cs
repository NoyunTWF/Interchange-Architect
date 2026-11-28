// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using Unity.Mathematics;

namespace InterchangeArchitect.Core
{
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
    }
}
