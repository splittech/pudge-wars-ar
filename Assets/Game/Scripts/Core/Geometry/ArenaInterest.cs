using System;
using Unity.Mathematics;

namespace Game.Core.Geometry
{
    public enum ArenaInterestMode : byte
    {
        All,
        Distance,
        Grid
    }

    public static class ArenaInterest
    {
        public const float CellSize = 20;
        public const float ExitMargin = 2;

        public static int2 Cell(float2 position) => (int2)math.floor(position / CellSize);

        public static int2 StableCell(float2 position, int2 previous)
        {
            float2 minimum = (float2)previous * CellSize - ExitMargin;
            float2 maximum = (float2)(previous + 1) * CellSize + ExitMargin;
            if (math.all(position >= minimum) && math.all(position < maximum))
            {
                return previous;
            }

            return Cell(position);
        }

        public static bool Visible(float2 observer, float2 target, ArenaInterestMode mode, float radius, bool wasVisible)
        {
            if (!math.all(math.isfinite(observer)) || !math.all(math.isfinite(target))
                || !math.isfinite(radius) || radius <= 0)
            {
                return false;
            }

            if (mode == ArenaInterestMode.All)
            {
                return true;
            }

            float margin = wasVisible ? ExitMargin : 0;
            if (mode == ArenaInterestMode.Distance)
            {
                return math.distance(observer, target) <= radius + margin;
            }

            if (mode != ArenaInterestMode.Grid)
            {
                throw new ArgumentOutOfRangeException(nameof(mode));
            }

            return VisibleFromCell(Cell(observer), target, wasVisible);
        }

        public static bool VisibleFromCell(int2 cell, float2 target, bool wasVisible)
        {
            float margin = wasVisible ? ExitMargin : 0;
            float2 minimum = (float2)(cell - 1) * CellSize - margin;
            float2 maximum = (float2)(cell + 2) * CellSize + margin;
            return math.all(target >= minimum) && math.all(target < maximum);
        }
    }

    public static class LoadTrajectory
    {
        public static float2 Position(int index, int seed, double time)
        {
            uint hash = math.hash(new int2(index, seed));
            float x = (hash & 65535) / 65535f * 180 - 90;
            float y = (hash >> 16) / 65535f * 180 - 90;
            double phase = index * 0.61803398875;
            return new float2(x + (float)Math.Sin(time * 0.4 + phase) * 5,
                y + (float)Math.Cos(time * 0.4 + phase) * 5);
        }
    }
}
