using System;

namespace SentinelMin.Core
{
    public readonly struct BotSpawnSearchPoint
    {
        public BotSpawnSearchPoint(
            float x,
            float y,
            float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public float X { get; }
        public float Y { get; }
        public float Z { get; }
    }

    public delegate bool BotSpawnPointSampler(
        BotSpawnSearchPoint candidate,
        float sampleRadius,
        out BotSpawnSearchPoint sampled);

    public readonly struct BotSpawnAnchorSearchResult
    {
        public BotSpawnAnchorSearchResult(
            bool success,
            BotSpawnSearchPoint position,
            int attemptCount,
            int sampleHitCount,
            float distanceFromPlayer,
            bool usesNativeFallback = false)
        {
            Success = success;
            Position = position;
            AttemptCount = attemptCount;
            SampleHitCount = sampleHitCount;
            DistanceFromPlayer = distanceFromPlayer;
            UsesNativeFallback = usesNativeFallback;
        }

        public bool Success { get; }
        public BotSpawnSearchPoint Position { get; }
        public int AttemptCount { get; }
        public int SampleHitCount { get; }
        public float DistanceFromPlayer { get; }
        public bool UsesNativeFallback { get; }
    }

    public static class BotSpawnPositionSearch
    {
        private const float AnchorSampleRadius = 1.5f;
        private const int DirectionsPerRing = 8;

        private static readonly float[] AnchorRingRadii =
        {
            2f,
            4f,
            6f,
            8f,
        };

        private static readonly float[] SpawnRingRadii =
        {
            2.5f,
            4f,
            6f,
        };

        public static BotSpawnSearchPoint[] CreateAnchorCandidates(
            BotSpawnSearchPoint anchor,
            BotSpawnSearchPoint right,
            BotSpawnSearchPoint forward)
        {
            var candidates = new BotSpawnSearchPoint[
                1 + SpawnRingRadii.Length * DirectionsPerRing];
            candidates[0] = anchor;

            int index = 1;
            for (int ring = 0;
                 ring < SpawnRingRadii.Length;
                 ring++)
            {
                float radius = SpawnRingRadii[ring];
                for (int direction = 0;
                     direction < DirectionsPerRing;
                     direction++)
                {
                    double radians =
                        direction *
                        (Math.PI * 2d / DirectionsPerRing);
                    float rightScale =
                        (float)Math.Cos(radians) * radius;
                    float forwardScale =
                        (float)Math.Sin(radians) * radius;

                    candidates[index++] =
                        new BotSpawnSearchPoint(
                            anchor.X +
                            right.X * rightScale +
                            forward.X * forwardScale,
                            anchor.Y +
                            right.Y * rightScale +
                            forward.Y * forwardScale,
                            anchor.Z +
                            right.Z * rightScale +
                            forward.Z * forwardScale);
                }
            }

            return candidates;
        }

        public static BotSpawnAnchorSearchResult FindNearestAnchor(
            BotSpawnSearchPoint playerPosition,
            BotSpawnSearchPoint right,
            BotSpawnSearchPoint forward,
            BotSpawnPointSampler sampler)
        {
            if (sampler == null)
                throw new ArgumentNullException(nameof(sampler));

            int attemptCount = 0;
            int sampleHitCount = 0;
            bool found = false;
            BotSpawnSearchPoint nearest = default(BotSpawnSearchPoint);
            float nearestDistance = float.PositiveInfinity;

            SampleCandidate(
                playerPosition,
                playerPosition,
                sampler,
                ref attemptCount,
                ref sampleHitCount,
                ref found,
                ref nearest,
                ref nearestDistance);

            for (int ring = 0; ring < AnchorRingRadii.Length; ring++)
            {
                float radius = AnchorRingRadii[ring];
                for (int direction = 0;
                     direction < DirectionsPerRing;
                     direction++)
                {
                    double radians =
                        direction *
                        (Math.PI * 2d / DirectionsPerRing);
                    float rightScale =
                        (float)Math.Cos(radians) * radius;
                    float forwardScale =
                        (float)Math.Sin(radians) * radius;
                    var candidate = new BotSpawnSearchPoint(
                        playerPosition.X +
                        right.X * rightScale +
                        forward.X * forwardScale,
                        playerPosition.Y +
                        right.Y * rightScale +
                        forward.Y * forwardScale,
                        playerPosition.Z +
                        right.Z * rightScale +
                        forward.Z * forwardScale);

                    SampleCandidate(
                        playerPosition,
                        candidate,
                        sampler,
                        ref attemptCount,
                        ref sampleHitCount,
                        ref found,
                        ref nearest,
                        ref nearestDistance);
                }
            }

            return new BotSpawnAnchorSearchResult(
                found,
                nearest,
                attemptCount,
                sampleHitCount,
                nearestDistance);
        }

        public static BotSpawnAnchorSearchResult FindNearestAnchorOrPlayer(
            BotSpawnSearchPoint playerPosition,
            BotSpawnSearchPoint right,
            BotSpawnSearchPoint forward,
            BotSpawnPointSampler sampler)
        {
            BotSpawnAnchorSearchResult result =
                FindNearestAnchor(
                    playerPosition,
                    right,
                    forward,
                    sampler);
            if (result.Success)
                return result;

            return new BotSpawnAnchorSearchResult(
                true,
                playerPosition,
                result.AttemptCount,
                result.SampleHitCount,
                0f,
                true);
        }

        public static float Distance(
            BotSpawnSearchPoint first,
            BotSpawnSearchPoint second)
        {
            float x = first.X - second.X;
            float y = first.Y - second.Y;
            float z = first.Z - second.Z;
            return (float)Math.Sqrt(
                x * x +
                y * y +
                z * z);
        }

        private static void SampleCandidate(
            BotSpawnSearchPoint playerPosition,
            BotSpawnSearchPoint candidate,
            BotSpawnPointSampler sampler,
            ref int attemptCount,
            ref int sampleHitCount,
            ref bool found,
            ref BotSpawnSearchPoint nearest,
            ref float nearestDistance)
        {
            attemptCount++;
            if (!sampler(
                    candidate,
                    AnchorSampleRadius,
                    out BotSpawnSearchPoint sampled))
            {
                return;
            }

            sampleHitCount++;
            float distance = Distance(
                playerPosition,
                sampled);
            if (distance >= nearestDistance)
                return;

            found = true;
            nearest = sampled;
            nearestDistance = distance;
        }
    }
}

