using System;

namespace SentinelMin.Core
{
    public readonly struct BotSpawnOffset
    {
        public BotSpawnOffset(float x, float z)
        {
            X = x;
            Z = z;
        }

        public float X { get; }
        public float Z { get; }
    }

    public static class BotSpawnFormation
    {
        public static BotSpawnOffset GetOffset(
            int index,
            int count,
            float radius)
        {
            if (count < 1)
                throw new ArgumentOutOfRangeException(nameof(count));
            if (index < 0 || index >= count)
                throw new ArgumentOutOfRangeException(nameof(index));
            if (radius <= 0f)
                throw new ArgumentOutOfRangeException(nameof(radius));

            float startDegrees = count == 1 ? 0f : -60f;
            float stepDegrees =
                count == 1 ? 0f : 120f / (count - 1);
            double radians =
                (startDegrees + stepDegrees * index) *
                Math.PI / 180d;

            return new BotSpawnOffset(
                (float)Math.Sin(radians) * radius,
                (float)Math.Cos(radians) * radius);
        }
    }
}

