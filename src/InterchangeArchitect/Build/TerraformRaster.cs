// Placemaker — direct terraform/paint rasters (GPL-3.0).
//
// Playtest 4b: emitting hundreds of vanilla level-brush definitions per frame crawled (2 FPS, purple
// brush previews, "stuck at 18%"). The build now applies the terrain directly through
// TerrainSystem.ApplyBrush (Shift kernel) with ONE generated mask texture per tile. This file is the engine-free part:
//  * the per-texel height change for a pass (raise and lower masks + the brush strength),
//  * square tiling of a raster for the brush (the game maps one brush texture onto a square).
// Pure so it can be unit tested; the game layer only samples the terrain and uploads textures.
// Adapted from Placemaker (jackwrichards, GPL-3.0). Modified by TevBenji, 2026-11: by way of Stepped Streets; only the
// shift-pass parts (the planner's ground arrives as a finished target per texel), made from the planner's ground raster or
// from heights read back for an undo; the rollback strength from Stepped Streets' TerraformApplyMath.
// Game-free: compiled into the tests by link.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace InterchangeArchitect.Build
{
    public sealed class TerraformRaster
    {
        /// <summary>World xz of the lower-left corner of texel (0,0).</summary>
        public float2 Origin;
        public float Cell;
        public int Width, Height;
        /// <summary>Target height per texel; NaN where the ground stays.</summary>
        public float[] Target;

        public int Count => Width * Height;

        public float2 Center(int x, int y) => Origin + new float2((x + 0.5f) * Cell, (y + 0.5f) * Cell);

        /// <summary>
        /// The planner's ground: its heights are on grid nodes (node (0, 0) at its origin), which become texel centres here.
        /// Null when nothing changes.
        /// </summary>
        public static TerraformRaster FromNodes(float2 origin, float cell, int columns, int rows, float[] target)
        {
            if (target == null || columns < 1 || rows < 1 || target.Length < columns * rows || !(cell > 0.05f)) return null;
            bool any = false;
            foreach (float value in target) any |= math.isfinite(value);
            if (!any) return null;
            return new TerraformRaster { Origin = origin - cell * 0.5f, Cell = cell, Width = columns, Height = rows, Target = (float[])target.Clone() };
        }

        /// <summary>
        /// The texels a build touches: within <c>HalfWidth</c> of every stretch of road on or near the ground (a road flattens the
        /// ground under it, and that stayed after the road went: the sixth build run, 27 November 2026), and wherever
        /// <paramref name="also"/> says (the planned ground). Targets are 0; <see cref="Undo"/> fills in the ground as it is.
        /// </summary>
        public static TerraformRaster Footprint(IReadOnlyList<(float3[] Line, float[] Elevation, float HalfWidth)> roads, float cell, float2 low, float2 high, Func<float2, bool> also)
        {
            int width = math.max(1, (int)math.ceil((high.x - low.x) / cell)), height = math.max(1, (int)math.ceil((high.y - low.y) / cell));
            var raster = new TerraformRaster { Origin = low, Cell = cell, Width = width, Height = height, Target = new float[width * height] };
            for (int index = 0; index < raster.Target.Length; index++) raster.Target[index] = float.NaN;
            foreach (var (line, elevation, halfWidth) in roads)
                for (int k = 0; k + 1 < line.Length; k++)
                {
                    // Only where the road is on or near the ground: a bridge leaves the ground under it alone.
                    if (math.min(elevation[k], elevation[k + 1]) > 2f) continue;
                    float2 a = line[k].xz, b = line[k + 1].xz;
                    int x0 = math.max(0, (int)math.floor((math.min(a.x, b.x) - halfWidth - low.x) / cell)), x1 = math.min(width - 1, (int)math.ceil((math.max(a.x, b.x) + halfWidth - low.x) / cell));
                    int y0 = math.max(0, (int)math.floor((math.min(a.y, b.y) - halfWidth - low.y) / cell)), y1 = math.min(height - 1, (int)math.ceil((math.max(a.y, b.y) + halfWidth - low.y) / cell));
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            float2 p = raster.Center(x, y), ab = b - a;
                            float t = math.lengthsq(ab) > 1e-6f ? math.saturate(math.dot(p - a, ab) / math.lengthsq(ab)) : 0f;
                            if (math.distance(p, a + ab * t) <= halfWidth) raster.Target[y * width + x] = 0f;
                        }
                }
            if (also != null)
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                        if (also(raster.Center(x, y))) raster.Target[y * width + x] = 0f;
            return raster;
        }

        /// <summary>Whether this raster changes the ground at a point (its nearest texel has a target).</summary>
        public bool Changes(float2 point)
        {
            int x = (int)math.floor((point.x - Origin.x) / Cell), y = (int)math.floor((point.y - Origin.y) / Cell);
            return x >= 0 && y >= 0 && x < Width && y < Height && math.isfinite(Target[y * Width + x]);
        }

        /// <summary>The same texels, each aiming at the height the ground has now: what undoes this raster later.</summary>
        public TerraformRaster Undo(Func<float2, float> current)
        {
            var undo = new TerraformRaster { Origin = Origin, Cell = Cell, Width = Width, Height = Height, Target = new float[Count] };
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                {
                    int i = y * Width + x;
                    undo.Target[i] = math.isfinite(Target[i]) ? current(Center(x, y)) : float.NaN;
                }
            return undo;
        }

        /// <summary>Residual statistics of a pass.</summary>
        public struct Residual
        {
            public int Inside, InsideOff;
            public float MaxAbs, Rms;
            public float2 WorstAt;

            /// <summary>
            /// Every texel within tolerance, or only a small fraction of them off and none of them far off (Stepped Streets: a
            /// lot graded over a 3 m deep bowl once "reached its target" with 1 % of its texels far off).
            /// </summary>
            public bool Done(float tolerance, float allowedOffFraction) =>
                MaxAbs <= tolerance || (InsideOff <= allowedOffFraction * Inside && MaxAbs <= FarOff * tolerance);

            /// <summary>A texel this many tolerances off is never "close enough".</summary>
            public const float FarOff = 2.5f;
        }

        /// <summary>Height change per texel (target − current) for every touched texel (0 elsewhere), plus statistics.</summary>
        public float[] Deltas(Func<float2, float> current, float tolerance, out Residual stats)
        {
            stats = default;
            var deltas = new float[Count];
            double squares = 0;
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                {
                    int i = y * Width + x;
                    if (!math.isfinite(Target[i])) continue;
                    float ground = current(Center(x, y));
                    if (!math.isfinite(ground)) continue;
                    float change = Target[i] - ground;
                    deltas[i] = change;
                    squares += change * change;
                    stats.Inside++;
                    if (math.abs(change) > stats.MaxAbs) { stats.MaxAbs = math.abs(change); stats.WorstAt = Center(x, y); }
                    if (math.abs(change) > tolerance) stats.InsideOff++;
                }
            stats.Rms = stats.Inside == 0 ? 0f : (float)math.sqrt(squares / stats.Inside);
            return deltas;
        }

        /// <summary>A square brush tile: texel window [X, X+Size) × [Y, Y+Size) of the raster.</summary>
        public struct Tile { public int X, Y, Size; }

        /// <summary>Square tiles of at most <paramref name="maxTexels"/> per side covering the raster.</summary>
        public List<Tile> Tiles(int maxTexels)
        {
            maxTexels = math.max(8, maxTexels);
            int side = math.min(maxTexels, math.max(Width, Height));
            var list = new List<Tile>();
            for (int y = 0; y < Height; y += side)
                for (int x = 0; x < Width; x += side)
                    list.Add(new Tile { X = x, Y = y, Size = side });
            return list;
        }

        /// <summary>World centre and side length of a tile.</summary>
        public void TileWorld(Tile tile, out float2 center, out float size)
        {
            size = tile.Size * Cell;
            center = Origin + new float2(tile.X * Cell + size * 0.5f, tile.Y * Cell + size * 0.5f);
        }

        /// <summary>
        /// Raise and lower masks (0..1, row-major, row 0 = lowest z) of one tile, scaled by the larger of the two maxima.
        /// <paramref name="flipX"/>/<paramref name="flipY"/> mirror the texture for the brush orientation the game uses (found
        /// by calibration). Returns the scale (metres at mask 1); 0 when the tile needs no change above <paramref name="minChange"/>.
        /// </summary>
        public static float Masks(float[] deltas, int width, int height, Tile tile, bool flipX, bool flipY, float minChange,
            out float[] raise, out float[] lower, out bool anyRaise, out bool anyLower)
        {
            int n = tile.Size;
            raise = new float[n * n];
            lower = new float[n * n];
            anyRaise = anyLower = false;
            float max = 0;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int sx = tile.X + x, sy = tile.Y + y;
                    if (sx >= width || sy >= height) continue;
                    max = math.max(max, math.abs(deltas[sy * width + sx]));
                }
            if (max < minChange) return 0f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int sx = tile.X + x, sy = tile.Y + y;
                    if (sx >= width || sy >= height) continue;
                    float value = deltas[sy * width + sx] / max;
                    int tx = flipX ? n - 1 - x : x, ty = flipY ? n - 1 - y : y;
                    int k = ty * n + tx;
                    if (value > 0) { raise[k] = value; anyRaise = true; }
                    else if (value < 0) { lower[k] = -value; anyLower = true; }
                }
            return max;
        }

        /// <summary>
        /// Brush strength for TerrainSystem.ApplyBrush(Shift) so that mask 1 moves the ground by <paramref name="metres"/>:
        /// change = clamp(dt, 0.05, 1) · strength · toolStrength · mask (the game's ApplyToTerrain, height-normalised). Strengths
        /// below 0.002 are bent by the game (pow 0.055), so the strength is kept above and the mask is scaled down instead
        /// (<paramref name="maskScale"/> ≤ 1).
        /// </summary>
        public static float ShiftStrength(float metres, float deltaTime, float toolStrength, out float maskScale)
        {
            float clamped = math.clamp(deltaTime, 0.05f, 1f);
            float tool = toolStrength > 0 ? toolStrength : 2000f;
            float strength = metres / (clamped * tool);
            const float MinStrength = 0.0021f;
            maskScale = 1f;
            if (strength < MinStrength)
            {
                maskScale = metres / (MinStrength * clamped * tool);
                strength = MinStrength;
            }
            return strength;
        }

        /// <summary>Reverse a linear Shift strength produced by <see cref="ShiftStrength"/>, using the same mask.</summary>
        public static float ReverseStrength(float appliedStrength, float appliedDeltaTime, float currentDeltaTime)
        {
            float strength = -appliedStrength * math.clamp(appliedDeltaTime, 0.05f, 1f) / math.clamp(currentDeltaTime, 0.05f, 1f);
            const float Threshold = 0.002f;
            // A slower rollback frame can enter the game's nonlinear range; undo that curve before dispatch.
            return math.abs(strength) < Threshold
                ? math.sign(strength) * Threshold * math.pow(math.abs(strength) / Threshold, 1f / 0.055f)
                : strength;
        }
    }
}
