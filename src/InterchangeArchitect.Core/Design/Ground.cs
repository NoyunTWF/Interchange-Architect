// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0. (The approach of Stepped Streets' GroundField.)
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>
    /// The graded ground (PRD FR-10, FR-21): every road near the ground gets a level corridor (its width plus shoulders) at
    /// its own height, and the ground round it eases back to the hill no steeper than the bank grade. Each held node casts an
    /// upper and a lower cone (its height ± bank grade × distance), and every other node keeps its own ground clamped between
    /// them, so the change fades out by itself. Bridges are not held: the ground under them stays the hill's (or a road's below).
    /// The cones grow by shortest paths on the 8-neighbour grid, which overstate distance by up to 8 %, so they use the grade
    /// ÷ 1.082 (as Stepped Streets does).
    /// </summary>
    internal sealed class Ground
    {
        private const int MaximumNodes = 400000;

        public readonly float2 Origin;
        public readonly float Cell;
        public readonly int Columns, Rows;
        public readonly float[] Original, Height;
        public float Cut, Fill;

        private Ground(float2 minimum, float2 maximum)
        {
            float cell = 4f;
            while ((math.ceil((maximum.x - minimum.x) / cell) + 1) * (math.ceil((maximum.y - minimum.y) / cell) + 1) > MaximumNodes) cell *= 1.2f;
            Cell = cell;
            Origin = minimum;
            Columns = (int)math.ceil((maximum.x - minimum.x) / cell) + 1;
            Rows = (int)math.ceil((maximum.y - minimum.y) / cell) + 1;
            Original = new float[Columns * Rows];
            Height = new float[Columns * Rows];
        }

        public float2 Position(int index) => Origin + new float2(index % Columns, index / Columns) * Cell;

        /// <summary>Planned ground at a point; NaN outside the grid.</summary>
        public float Sample(float2 point)
        {
            float2 coordinate = (point - Origin) / Cell;
            if (coordinate.x < 0f || coordinate.y < 0f || coordinate.x > Columns - 1 || coordinate.y > Rows - 1) return float.NaN;
            int column = math.min((int)coordinate.x, Columns - 2), row = math.min((int)coordinate.y, Rows - 2);
            float2 fraction = coordinate - new float2(column, row);
            int index = row * Columns + column;
            return math.lerp(math.lerp(Height[index], Height[index + 1], fraction.x), math.lerp(Height[index + Columns], Height[index + Columns + 1], fraction.x), fraction.y);
        }

        public static Ground Build(Layout layout)
        {
            float2 minimum = float.MaxValue, maximum = float.MinValue;
            foreach (var strand in layout.Strands)
                foreach (var point in strand.Points) { minimum = math.min(minimum, point); maximum = math.max(maximum, point); }
            float reach = 40f + Standards.FillLimit / Standards.BankGrade * 2f;
            var field = new Ground(minimum - reach, maximum + reach);
            int count = field.Original.Length;
            for (int index = 0; index < count; index++) field.Original[index] = layout.Site.Ground(field.Position(index));

            // Corridors: the nearest graded road sample holds each node within its corridor.
            var nearest = new float[count];
            var held = new float[count];
            for (int index = 0; index < count; index++) { nearest[index] = float.MaxValue; held[index] = float.NaN; }
            foreach (var strand in layout.Strands)
            {
                for (int k = 0; k + 1 < strand.Points.Length; k++)
                {
                    if (strand.Bridge[k] || strand.Bridge[k + 1]) continue;
                    float corridor = math.max(strand.WidthAt(strand.Stations[k]), strand.WidthAt(strand.Stations[k + 1])) * 0.5f + Standards.Shoulder;
                    float2 a = strand.Points[k], b = strand.Points[k + 1];
                    int x0 = (int)math.floor((math.min(a.x, b.x) - corridor - field.Origin.x) / field.Cell), x1 = (int)math.ceil((math.max(a.x, b.x) + corridor - field.Origin.x) / field.Cell);
                    int y0 = (int)math.floor((math.min(a.y, b.y) - corridor - field.Origin.y) / field.Cell), y1 = (int)math.ceil((math.max(a.y, b.y) + corridor - field.Origin.y) / field.Cell);
                    for (int y = math.max(0, y0); y <= math.min(field.Rows - 1, y1); y++)
                        for (int x = math.max(0, x0); x <= math.min(field.Columns - 1, x1); x++)
                        {
                            int index = y * field.Columns + x;
                            float distance = Plan.DistanceToSegment(field.Position(index), a, b, out float fraction);
                            if (distance > corridor || distance >= nearest[index]) continue;
                            nearest[index] = distance;
                            held[index] = math.lerp(strand.Heights[k], strand.Heights[k + 1], fraction);
                        }
                }
            }
            float grade = Standards.BankGrade / 1.082f;
            float straight = grade * field.Cell, diagonal = straight * 1.41421356f;
            var upper = new float[count];
            var lower = new float[count];
            for (int index = 0; index < count; index++)
            {
                bool isHeld = !float.IsNaN(held[index]);
                upper[index] = isHeld ? held[index] : float.MaxValue;
                lower[index] = isHeld ? held[index] : float.MinValue;
            }
            Spread(upper, field.Columns, field.Rows, straight, diagonal, true);
            Spread(lower, field.Columns, field.Rows, straight, diagonal, false);
            float area = field.Cell * field.Cell;
            for (int index = 0; index < count; index++)
            {
                float planned = !float.IsNaN(held[index]) ? held[index] : math.clamp(field.Original[index], lower[index], math.max(lower[index], upper[index]));
                field.Height[index] = planned;
                float change = planned - field.Original[index];
                if (change > 0f) field.Fill += change * area; else field.Cut -= change * area;
            }
            return field;
        }

        /// <summary>Chamfer passes forward and back (twice), growing the cones from every held node.</summary>
        private static void Spread(float[] values, int columns, int rows, float straight, float diagonal, bool upper)
        {
            float Pick(float current, float candidate) => upper ? math.min(current, candidate) : math.max(current, candidate);
            float Step(float value, float step) => upper ? (value == float.MaxValue ? value : value + step) : (value == float.MinValue ? value : value - step);
            for (int round = 0; round < 2; round++)
            {
                for (int row = 0; row < rows; row++)
                    for (int column = 0; column < columns; column++)
                    {
                        int index = row * columns + column;
                        float best = values[index];
                        if (column > 0) best = Pick(best, Step(values[index - 1], straight));
                        if (row > 0)
                        {
                            best = Pick(best, Step(values[index - columns], straight));
                            if (column > 0) best = Pick(best, Step(values[index - columns - 1], diagonal));
                            if (column < columns - 1) best = Pick(best, Step(values[index - columns + 1], diagonal));
                        }
                        values[index] = best;
                    }
                for (int row = rows - 1; row >= 0; row--)
                    for (int column = columns - 1; column >= 0; column--)
                    {
                        int index = row * columns + column;
                        float best = values[index];
                        if (column < columns - 1) best = Pick(best, Step(values[index + 1], straight));
                        if (row < rows - 1)
                        {
                            best = Pick(best, Step(values[index + columns], straight));
                            if (column < columns - 1) best = Pick(best, Step(values[index + columns + 1], diagonal));
                            if (column > 0) best = Pick(best, Step(values[index + columns - 1], diagonal));
                        }
                        values[index] = best;
                    }
            }
        }

        /// <summary>The build's raster in world coordinates: the planned height where the ground changes, NaN elsewhere.</summary>
        public GroundRaster ToRaster(Site site)
        {
            var raster = new GroundRaster { Cell = Cell, Columns = Columns, Rows = Rows, Target = new float[Columns * Rows] };
            // A mirrored site's grid runs the other way across x.
            raster.Origin = site.Mirrored ? new float2(-(Origin.x + (Columns - 1) * Cell), Origin.y) : Origin;
            for (int row = 0; row < Rows; row++)
                for (int column = 0; column < Columns; column++)
                {
                    int from = row * Columns + column;
                    int to = row * Columns + (site.Mirrored ? Columns - 1 - column : column);
                    raster.Target[to] = math.abs(Height[from] - Original[from]) >= 0.02f ? Height[from] : float.NaN;
                }
            return raster;
        }
    }
}
