using System;
using System.Runtime.CompilerServices;
using EFT;

namespace SentinelMin.Core
{
    internal static class BodyguardAllianceRegistry
    {
        private static readonly ConditionalWeakTable<
            BotsGroup,
            Registration> Registrations =
            new ConditionalWeakTable<
                BotsGroup,
                Registration>();

        public static void Register(
            BotsGroup group,
            Player leader,
            Action<string> log)
        {
            if (group == null)
                throw new ArgumentNullException(nameof(group));
            if (leader == null)
                throw new ArgumentNullException(nameof(leader));

            Registration registration =
                Registrations.GetValue(
                    group,
                    _ => new Registration());
            lock (registration)
            {
                registration.Leader = leader;
                registration.Log = log;
                if (registration.EventHooked)
                    return;

                group.OnEnemyAdd +=
                    (person, cause) =>
                        RestoreLeader(
                            group,
                            person,
                            cause);
                registration.EventHooked = true;
                log?.Invoke(
                    "[BotSpawn] 保镖组领队保护已注册 " +
                    $"profile={leader.ProfileId}");
            }
        }

        public static bool ShouldRejectEnemy(
            BotsGroup group,
            IPlayer candidate)
        {
            Registration registration = null;
            bool registered =
                group != null &&
                Registrations.TryGetValue(
                    group,
                    out registration);
            return BodyguardAllianceRules.ShouldRejectEnemy(
                registered,
                registration?.Leader?.ProfileId,
                candidate?.ProfileId);
        }

        public static void LogRejectedEnemy(
            BotsGroup group,
            IPlayer candidate,
            string source)
        {
            if (group == null ||
                !Registrations.TryGetValue(
                    group,
                    out Registration registration))
            {
                return;
            }

            registration.Log?.Invoke(
                "[BotSpawn] 已阻止保镖组重新敌对玩家 " +
                $"profile={candidate?.ProfileId ?? "null"} " +
                $"source={source}");
        }

        private static void RestoreLeader(
            BotsGroup group,
            IPlayer candidate,
            EBotEnemyCause cause)
        {
            if (!ShouldRejectEnemy(
                    group,
                    candidate) ||
                !Registrations.TryGetValue(
                    group,
                    out Registration registration))
            {
                return;
            }

            group.RemoveEnemy(
                registration.Leader,
                cause);
            group.AddAlly(
                registration.Leader);
            LogRejectedEnemy(
                group,
                candidate,
                "OnEnemyAdd");
        }

        private sealed class Registration
        {
            public Player Leader { get; set; }
            public Action<string> Log { get; set; }
            public bool EventHooked { get; set; }
        }
    }
}

