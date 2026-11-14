using System;

namespace SentinelMin.Core
{
    public enum BodyguardFollowDecision
    {
        Inactive,
        Hold,
        Follow,
        SprintFollow,
        RecoverPath,
        Regroup,
    }

    public readonly struct BodyguardFormationSlot
    {
        public BodyguardFormationSlot(
            float rightOffset,
            float backOffset)
        {
            RightOffset = rightOffset;
            BackOffset = backOffset;
        }

        public float RightOffset { get; }
        public float BackOffset { get; }
    }

    public static class BodyguardAiRules
    {
        public const float HoldDistance = 2.5f;
        public const float SprintDistance = 12f;

        /// <summary>小跑阈值：超过就 1.25 倍速。</summary>
        public const float RunDistance = 6f;

        /// <summary>玩家跑起来之后，保镖离队形点超过这个距离就当掉队处理（1.6 倍速）。</summary>
        public const float SprintSpeed = 1.6f;

        public const float RunSpeed = 1.25f;

        public const float WalkSpeed = 1f;

        /// <summary>
        /// 队形点被判定为“太远”的硬上限：超过它就不再按队形点跟随，
        /// 直接朝玩家本人靠拢（避免玩家跑动时保镖永远追着身后的空位）。
        /// </summary>
        public const float MaxFollowDistance = 20f;

        /// <summary>战斗中允许离开玩家的最大距离，超过就回防。</summary>
        public const float CombatLeashDistance = 18f;

        /// <summary>追敌时离玩家超过这个距离就不再追，改为回防。</summary>
        public const float MaxChaseFromLeader = 14f;

        public const float PathStalledSeconds = 3f;
        public const float PathRecoveryCooldown = 5f;

        private static readonly BodyguardFormationSlot[] FormationSlots =
        {
            new BodyguardFormationSlot(-3f, 3.5f),
            new BodyguardFormationSlot(3f, 3.5f),
            new BodyguardFormationSlot(0f, 6f),
        };

        public static bool CanActivate(
            bool registered,
            bool botActive,
            bool botAlive,
            bool leaderAlive)
        {
            return registered &&
                   botActive &&
                   botAlive &&
                   leaderAlive;
        }

        public static BodyguardFormationSlot GetFormationSlot(
            int followerIndex)
        {
            int normalizedIndex =
                followerIndex < 0
                    ? 0
                    : followerIndex %
                      FormationSlots.Length;
            return FormationSlots[normalizedIndex];
        }

        public static BodyguardFollowDecision SelectFollowDecision(
            bool hasEnemy,
            float distanceToSlot,
            bool pathBlocked,
            bool recoveryReady)
        {
            if (hasEnemy)
                return BodyguardFollowDecision.Inactive;

            // 掉队太远：先追人，不再绕队形点。
            if (distanceToSlot > MaxFollowDistance)
                return BodyguardFollowDecision.Regroup;

            if (pathBlocked && recoveryReady)
                return BodyguardFollowDecision.RecoverPath;

            if (distanceToSlot > SprintDistance)
                return BodyguardFollowDecision.SprintFollow;

            if (distanceToSlot > HoldDistance)
                return BodyguardFollowDecision.Follow;

            return BodyguardFollowDecision.Hold;
        }

        /// <summary>
        /// 跟随速度分档：贴身走、掉一点小跑、掉多了冲刺。
        /// 旧实现恒为 1 倍速，玩家一跑就再也追不上。
        /// </summary>
        public static float GetFollowSpeed(float distanceToSlot)
        {
            if (distanceToSlot >= SprintDistance)
                return SprintSpeed;
            if (distanceToSlot >= RunDistance)
                return RunSpeed;
            return WalkSpeed;
        }

        public static bool ShouldRecoverPath(
            float currentTime,
            float lastRecoveryTime,
            float stalledDuration)
        {
            return stalledDuration >= PathStalledSeconds &&
                   currentTime - lastRecoveryTime >=
                   PathRecoveryCooldown;
        }

        public static bool IsFriendlyFireBlocked(
            float shooterX,
            float shooterZ,
            float targetX,
            float targetZ,
            float allyX,
            float allyZ,
            float corridorRadius)
        {
            float segmentX = targetX - shooterX;
            float segmentZ = targetZ - shooterZ;
            float segmentLengthSquared =
                segmentX * segmentX +
                segmentZ * segmentZ;
            if (segmentLengthSquared <= 0.0001f)
                return false;

            float allyXFromShooter = allyX - shooterX;
            float allyZFromShooter = allyZ - shooterZ;
            float projection =
                (allyXFromShooter * segmentX +
                 allyZFromShooter * segmentZ) /
                segmentLengthSquared;
            if (projection <= 0f || projection >= 1f)
                return false;

            float closestX =
                shooterX + segmentX * projection;
            float closestZ =
                shooterZ + segmentZ * projection;
            float deltaX = allyX - closestX;
            float deltaZ = allyZ - closestZ;
            float radius = Math.Max(0f, corridorRadius);
            return deltaX * deltaX +
                   deltaZ * deltaZ <=
                   radius * radius;
        }
    }
}

