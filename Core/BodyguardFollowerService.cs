using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Comfort.Common;
using EFT;

namespace SentinelMin.Core
{
    internal static class BodyguardFollowerService
    {
        private static readonly ConditionalWeakTable<
            Player,
            SkyShieldAIBossPlayer> LeadAdapters =
            new ConditionalWeakTable<
                Player,
                SkyShieldAIBossPlayer>();
        private static readonly ConditionalWeakTable<
            BotsGroup,
            EnemySyncRegistration> EnemySyncRegistrations =
            new ConditionalWeakTable<
                BotsGroup,
                EnemySyncRegistration>();

        public static bool IsReadyForInitialization(
            object botOwnerObject,
            object localPlayerObject,
            out string reason)
        {
            var botOwner = botOwnerObject as BotOwner;
            var localPlayer = localPlayerObject as Player;
            if (botOwner == null || localPlayer == null)
            {
                reason = "typed_objects_missing";
                return false;
            }

            if (botOwner.IsDead)
            {
                reason = "bot_dead";
                return false;
            }

            if (botOwner.BotFollower == null)
            {
                reason = "bot_follower_missing";
                return false;
            }

            if (botOwner.BotFollower.PatrolDataFollower == null)
            {
                reason = "patrol_data_follower_missing";
                return false;
            }

            if (botOwner.PatrollingData == null)
            {
                reason = "patrolling_data_missing";
                return false;
            }

            if (botOwner.Tactic == null)
            {
                reason = "bot_tactic_missing";
                return false;
            }

            if (botOwner.Memory == null)
            {
                reason = "bot_memory_missing";
                return false;
            }

            if (botOwner.BotsGroup == null)
            {
                reason = "bodyguard_group_missing";
                return false;
            }

            if (botOwner.SpawnProfileData == null)
            {
                reason = "spawn_profile_data_missing";
                return false;
            }

            try
            {
                GameWorld gameWorld =
                    Singleton<GameWorld>.Instance;
                if (gameWorld == null)
                {
                    reason = "game_world_missing";
                    return false;
                }

                Player trackedPlayer =
                    gameWorld.GetAlivePlayerByProfileID(
                        localPlayer.ProfileId);
                if (trackedPlayer == null)
                {
                    reason = "leader_world_entry_missing";
                    return false;
                }
            }
            catch (Exception ex)
            {
                reason =
                    "leader_world_lookup_failed:" +
                    ex.GetType().Name;
                return false;
            }

            reason = "ready";
            return true;
        }

        /// <summary>
        /// BotFollower 当前绑定的 boss 是不是这个玩家。
        /// 只比 ProfileId：原生刷怪流程绑的是它自己的 player-boss 适配器，
        /// 和我们的 <c>SkyShieldAIBossPlayer</c> 不是同一个对象，但指向同一个玩家。
        /// </summary>
        private static bool IsBoundTo(
            BotOwner botOwner,
            Player localPlayer)
        {
            try
            {
                var boss = botOwner?.BotFollower?.BossToFollow;

                if (boss == null || localPlayer == null)
                {
                    return false;
                }

                var player = boss.Player();

                return player != null &&
                       player.ProfileId == localPlayer.ProfileId;
            }
            catch
            {
                return false;
            }
        }

        public static bool TryInitialize(
            object botOwnerObject,
            object localPlayerObject,
            Action<string> log)
        {
            var botOwner = botOwnerObject as BotOwner;
            var localPlayer = localPlayerObject as Player;
            if (botOwner == null || localPlayer == null)
            {
                log?.Invoke(
                    "[BotSpawn] follower=false reason=typed_objects_missing");
                return false;
            }

            SkyShieldAIBossPlayer leadAdapter = null;
            bool followerAdded = false;
            string stage = "lead_adapter";
            try
            {
                leadAdapter =
                    LeadAdapters.GetValue(
                        localPlayer,
                        player =>
                            new SkyShieldAIBossPlayer(player));

                stage = "clear_leader_enemy";
                botOwner.Memory?.DeleteInfoAboutEnemy(localPlayer);
                stage = "register_follower";
                int followerCountBefore =
                    leadAdapter.Followers.Count;
                int followerIndex =
                    BodyguardFollowerRules.RegisterFollower(
                        leadAdapter.Followers,
                        botOwner,
                        SameFollower);
                followerAdded =
                    leadAdapter.Followers.Count >
                    followerCountBefore;
                stage = "set_to_follow";
                botOwner.BotFollower.SetToFollow(
                    leadAdapter,
                    followerIndex,
                    false);

                // 4.1.6 的 SetToFollow 第一件事是
                //   Index = index; if (!(BossToFollow == null || changeLogicMode)) return;
                // —— 原生刷怪流程里 FindPlayerBoss() 已经绑过一个 boss，
                // 于是这次调用会「只改 Index 不改 Boss」，verify 里
                // ReferenceEquals(BossToFollow, leadAdapter) 必然为 false，
                // 整个生成直接抛 bodyguard_follower_initialization_failed，
                // 保镖留在原地不动、行为 AI 也没注册（上一局日志就是这样）。
                // 这里按客队身份比对：只要没绑到本地玩家就强制改绑一次。
                if (!IsBoundTo(botOwner, localPlayer))
                {
                    botOwner.BotFollower.SetToFollow(
                        leadAdapter,
                        followerIndex,
                        true);
                }

                stage = "init_player_patrol";
                botOwner.BotFollower.PatrolDataFollower.InitPlayer(
                    localPlayer);
                stage = "set_follower_patrol_mode";
                var pointChooser = PatrollingData.GetPointChooser(
                    botOwner,
                    PatrolMode.bossRoundProtectWithStay,
                    botOwner.SpawnProfileData);
                botOwner.PatrollingData.SetMode(
                    PatrolMode.follower,
                    pointChooser);
                stage = "set_non_peaceful";
                botOwner.Memory.IsPeace = false;

                stage = "synchronize_enemies";
                int synchronizedEnemies =
                    RegisterEnemySynchronization(
                        botOwner,
                        localPlayer,
                        log);
                stage = "verify_native_state";
                bool bossBound = IsBoundTo(botOwner, localPlayer);
                bool indexBound =
                    botOwner.BotFollower.Index ==
                    followerIndex;
                bool sideSynchronized =
                    botOwner.Side ==
                        localPlayer.Side &&
                    botOwner.BotsGroup != null &&
                    botOwner.BotsGroup.Side ==
                        localPlayer.Side;
                if (!bossBound ||
                    !indexBound ||
                    botOwner.Memory.IsPeace ||
                    !sideSynchronized)
                {
                    // 校验只做体检，不再中断生成：一旦 throw，保镖就留在世界里
                    // 没有行为 AI、不会跟随，看起来就是「站在原地一动不动」。
                    log?.Invoke(
                        "[BodyguardFollower] verify 警告 " +
                        $"bossBound={bossBound} " +
                        $"indexBound={indexBound} " +
                        $"index={botOwner.BotFollower.Index}/{followerIndex} " +
                        $"isPeace={botOwner.Memory.IsPeace} " +
                        $"sideSynchronized={sideSynchronized} " +
                        $"botSide={botOwner.Side} " +
                        $"leaderSide={localPlayer.Side} " +
                        $"groupSide={botOwner.BotsGroup?.Side} " +
                        $"bossToFollow={(botOwner.BotFollower.BossToFollow == null ? "null" : "set")} " +
                        "继续注册行为 AI");
                }

                stage = "register_behavior_ai";
                bool behaviorAiRegistered =
                    BodyguardAiBridge.TryRegister(
                        botOwner,
                        localPlayer,
                        followerIndex,
                        log);
                BodyguardProtectionMode protectionMode =
                    BodyguardProtectionRules.Resolve(
                        BodyguardAiBridge.BigBrainAvailable,
                        behaviorAiRegistered);
                log?.Invoke(
                    "[BotSpawn] follower=true " +
                    "registered=true " +
                    $"index={followerIndex} " +
                    $"followers={leadAdapter.Followers.Count} " +
                    $"bossBound={bossBound} " +
                    "patrolMode=follower " +
                    $"peace={botOwner.Memory.IsPeace} " +
                    $"side={botOwner.Side} " +
                    $"groupSide={botOwner.BotsGroup.Side} " +
                    $"enemySync={synchronizedEnemies} " +
                    "protection=" +
                    (protectionMode ==
                     BodyguardProtectionMode.BehaviorAi
                        ? "behavior_ai"
                        : "registration_only"));
                return true;
            }
            catch (Exception ex)
            {
                if (followerAdded &&
                    leadAdapter != null)
                {
                    leadAdapter.Followers.Remove(
                        botOwner);
                }
                log?.Invoke(
                    "[BotSpawn] follower=false " +
                    "registered=false " +
                    $"stage={stage} " +
                    $"reason={ex.GetType().Name}:" +
                    $"{ex.Message}");
                return false;
            }
        }

        private static bool SameFollower(
            BotOwner existing,
            BotOwner candidate)
        {
            if (ReferenceEquals(
                    existing,
                    candidate))
            {
                return true;
            }

            return existing != null &&
                   candidate != null &&
                   !string.IsNullOrEmpty(
                       existing.ProfileId) &&
                   string.Equals(
                       existing.ProfileId,
                       candidate.ProfileId,
                       StringComparison.Ordinal);
        }

        private static int RegisterEnemySynchronization(
            BotOwner botOwner,
            Player localPlayer,
            Action<string> log)
        {
            BotsGroup group =
                botOwner.BotsGroup ??
                throw new InvalidOperationException(
                    "bodyguard_group_missing");
            EnemySyncRegistration registration =
                EnemySyncRegistrations.GetValue(
                    group,
                    _ => new EnemySyncRegistration());
            lock (registration)
            {
                registration.Leader =
                    localPlayer;
                registration.Log =
                    log;
                if (!registration.EventHooked)
                {
                    group.OnEnemyAdd +=
                        (enemy, cause) =>
                            SynchronizeGroupEnemy(
                                group,
                                enemy,
                                cause);
                    registration.EventHooked =
                        true;
                }
            }

            int synchronized = 0;
            int added = 0;
            KeyValuePair<IPlayer, BotGroupEnemyInfo>[] enemies =
                group.Enemies.ToArray();
            foreach (KeyValuePair<IPlayer, BotGroupEnemyInfo> pair
                     in enemies)
            {
                if (TrySynchronizeEnemy(
                        botOwner,
                        group,
                        localPlayer,
                        pair.Key,
                        pair.Value,
                        out bool newlyAdded))
                {
                    synchronized++;
                    if (newlyAdded)
                        added++;
                }
            }

            log?.Invoke(
                "[BotSpawn] follower-enemy-sync " +
                $"source=initial profile={botOwner.ProfileId} " +
                $"groupEnemies={enemies.Length} " +
                $"synchronized={synchronized} " +
                $"added={added}");
            return synchronized;
        }

        private static void SynchronizeGroupEnemy(
            BotsGroup group,
            IPlayer enemy,
            EBotEnemyCause cause)
        {
            if (group == null ||
                enemy == null ||
                !EnemySyncRegistrations.TryGetValue(
                    group,
                    out EnemySyncRegistration registration))
            {
                return;
            }

            try
            {
                bool hasSettings =
                    group.Enemies.TryGetValue(
                        enemy,
                        out BotGroupEnemyInfo settings);
                int synchronized = 0;
                int added = 0;
                for (int i = 0;
                     i < group.MembersCount;
                     i++)
                {
                    BotOwner member =
                        group.Member(i);
                    if (!hasSettings)
                        continue;

                    if (TrySynchronizeEnemy(
                            member,
                            group,
                            registration.Leader,
                            enemy,
                            settings,
                            out bool newlyAdded))
                    {
                        synchronized++;
                        if (newlyAdded)
                            added++;
                    }
                }

                registration.Log?.Invoke(
                    "[BotSpawn] follower-enemy-sync " +
                    "source=OnEnemyAdd " +
                    $"enemy={enemy.ProfileId} " +
                    $"cause={cause} " +
                    $"settings={hasSettings} " +
                    $"synchronizedMembers={synchronized} " +
                    $"addedMembers={added}");
            }
            catch (Exception ex)
            {
                registration.Log?.Invoke(
                    "[BotSpawn] follower-enemy-sync " +
                    "source=OnEnemyAdd failed " +
                    $"enemy={enemy.ProfileId} " +
                    $"reason={ex.Message}");
            }
        }

        private static bool TrySynchronizeEnemy(
            BotOwner member,
            BotsGroup group,
            Player leader,
            IPlayer enemy,
            BotGroupEnemyInfo settings,
            out bool newlyAdded)
        {
            newlyAdded = false;
            if (member == null ||
                member.IsDead ||
                member.Memory == null ||
                enemy == null)
            {
                return false;
            }

            bool isLeader =
                leader != null &&
                string.Equals(
                    leader.ProfileId,
                    enemy.ProfileId,
                    StringComparison.Ordinal);
            bool isGroupMember =
                IsGroupMember(
                    group,
                    enemy);
            bool isAlly =
                group.IsAlly(enemy);
            if (!BodyguardFollowerRules.ShouldSynchronizeEnemy(
                    settings != null,
                    isLeader,
                    isGroupMember,
                    isAlly))
            {
                return false;
            }

            bool alreadyKnown =
                member.EnemiesController?
                    .EnemyInfos?
                    .ContainsKey(enemy) ==
                true;

            // 敌人表是定长数组（SortedInfos[100]），塞满后任何 SetInfo 都会越界，
            // 而那条链路正好穿过 BotsSpawner 刷 NPC 的调用栈 —— 一炸就是「NPC 没模型、动不了」。
            int knownCount =
                member.EnemiesController?.EnemyInfos?.Count ?? 0;

            if (!alreadyKnown && knownCount < 90)
            {
                member.Memory.AddEnemy(
                    enemy,
                    settings,
                    false);
                newlyAdded = true;
            }

            member.Memory.IsPeace = false;
            return true;
        }

        private static bool IsGroupMember(
            BotsGroup group,
            IPlayer candidate)
        {
            if (group == null ||
                candidate == null)
            {
                return false;
            }

            for (int i = 0;
                 i < group.MembersCount;
                 i++)
            {
                BotOwner member =
                    group.Member(i);
                if (member != null &&
                    string.Equals(
                        member.ProfileId,
                        candidate.ProfileId,
                        StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private sealed class SkyShieldAIBossPlayer
            : AIBossPlayer
        {
            public SkyShieldAIBossPlayer(
                Player player)
                : base(player)
            {
            }
        }

        private sealed class EnemySyncRegistration
        {
            public Player Leader { get; set; }
            public Action<string> Log { get; set; }
            public bool EventHooked { get; set; }
        }
    }
}

