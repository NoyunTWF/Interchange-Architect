// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using Unity.Mathematics;

namespace InterchangeArchitect.Core
{
    /// <summary>One way through the interchange: traffic arriving at one open end and leaving by another.</summary>
    public readonly struct Movement
    {
        public readonly int From;
        public readonly int To;

        /// <summary>How far traffic turns on the way through, in degrees: 0 straight on, positive to the left, up to 180.</summary>
        public readonly float TurnDegrees;

        public Movement(int from, int to, float turnDegrees)
        {
            From = from;
            To = to;
            TurnDegrees = turnDegrees;
        }
    }

    public static class Movements
    {
        /// <summary>
        /// Every movement the ends ask for: from each end traffic arrives at, to every other end traffic can leave by. U-turns
        /// back onto the other half of the same divided road are kept; whether to serve them is the planner's call.
        /// </summary>
        public static List<Movement> Between(IReadOnlyList<OpenEnd> ends)
        {
            var movements = new List<Movement>();
            for (int from = 0; from < ends.Count; from++)
            {
                if (ends[from].LanesIn == 0) continue;
                for (int to = 0; to < ends.Count; to++)
                    if (to != from && ends[to].LanesOut > 0)
                        movements.Add(new Movement(from, to, Turn(ends[from].Direction, -ends[to].Direction)));
            }
            return movements;
        }

        /// <summary>
        /// The signed turn from one heading to another, seen from above, in degrees. Positive is a left turn: in the game's
        /// world x runs east and z north, so turning from +x towards +z is anticlockwise.
        /// </summary>
        public static float Turn(float3 arriving, float3 leaving)
        {
            float2 from = math.normalizesafe(arriving.xz), to = math.normalizesafe(leaving.xz);
            return math.degrees(math.atan2(from.x * to.y - from.y * to.x, math.dot(from, to)));
        }
    }
}
