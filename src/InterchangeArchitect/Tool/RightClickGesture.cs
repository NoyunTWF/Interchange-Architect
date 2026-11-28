// Interchange Architect. Original work by TevBenji, 2026-11 (from Stepped Streets). GPL-3.0.
using Unity.Mathematics;

namespace InterchangeArchitect.Tool
{
    /// <summary>
    /// A right-click that removes a corner. The game turns the camera while the right button is held, so only a short press
    /// that barely moved, released over the world, counts.
    /// </summary>
    internal sealed class RightClickGesture
    {
        private bool down;
        private float downAt, moved;

        internal void Reset() => down = false;

        internal bool Update(bool pressed, bool held, float2 movement, bool overWorld, float now)
        {
            if (pressed)
            {
                down = held;
                downAt = now;
                moved = math.length(movement);
                return !held && overWorld;
            }
            if (!down) return false;
            moved += math.length(movement);
            if (held) return false;
            down = false;
            return overWorld && moved < 8f && now - downAt < 0.5f;
        }
    }
}
