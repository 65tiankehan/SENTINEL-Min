using System;
using UnityEngine;

namespace SentinelMin.Core
{
    /// <summary>保镖这一帧要做什么。执行层只认这个枚举。</summary>
    public enum BodyguardIntent
    {
        Idle = 0,
        Hold,
        Follow,
        SprintFollow,
        Regroup,
        Approach,
        Engage,
        Suppress,
        CoverSearch,
        Reload,
        Unstick,
        Flee,

        /// <summary>打急救包（流血、轻伤）。</summary>
        Heal = 12,

        /// <summary>上手术包（部位归零/断肢）。</summary>
        Surgery = 13,

        /// <summary>打针（兴奋剂/止痛/回体力）。</summary>
        Stim = 14,
    }

    /// <summary>保镖自己这一帧的只读快照。</summary>
    public struct BodyguardSelfView
    {
        public Vector3 Position;
        public float StaminaRatio;
        public bool Exhausted;
        public bool UnderFire;
        public bool InCover;
        public bool Reloading;
        public bool HaveBullets;
        public float AmmoRatio;
        public float HealthRatio;
        public float StuckSeconds;

        /// <summary>有流血/需要急救包，且包里有东西可用。</summary>
        public bool NeedsFirstAid;

        /// <summary>有部位被打废，需要手术包，且包里有东西可用。</summary>
        public bool NeedsSurgery;

        /// <summary>身上有针，且冷却已过。</summary>
        public bool CanStim;

        /// <summary>正在包扎/打针/上手术（原生节点占用中），别打断。</summary>
        public bool MedsBusy;
    }

    /// <summary>主人（玩家）这一帧的只读快照。</summary>
    public struct BodyguardLeaderView
    {
        public Vector3 Position;
        public float Distance;
        public float HealthRatio;
        public bool UnderFire;
        public bool HasEnemyNearby;
        public bool InLineOfFire;
    }

    /// <summary>单个敌人的只读快照。Visible/CanShoot 每帧都会被原生重算，别跨帧缓存。</summary>
    public struct BodyguardEnemyView
    {
        public int Id;
        public Vector3 Position;
        public float Distance;
        public float DistanceToLeader;
        public bool Visible;
        public bool ClearShot;
        public bool LeaderConfirmed;
        public bool CanShootNative;
        public float LastSeenAge;
        public bool Alive;
        public bool Blacklisted;
    }

    /// <summary>
    /// 执行动作：L2 起由模型直接给，执行层不再自己 switch Intent → 动作。
    /// 名字对应「怎么执行」，Intent 对应「想干什么」，两者一一映射但分开表达，
    /// 这样同一个 Intent 将来换执行体（比如 Engage 改成掩体探头）不用改决策。
    /// </summary>
    public enum BodyguardAction
    {
        None = 0,
        StandAndShoot,
        SuppressFire,
        CoverSearch,
        Flee,
        Reload,
        Approach,
        FollowMove,
        SprintFollow,
        RegroupMove,
        Unstick,
        HoldPosition,

        /// <summary>急救包：站定包扎。</summary>
        HealFirstAid,

        /// <summary>手术包：站定接骨。</summary>
        Surgery,

        /// <summary>打针。</summary>
        UseStim,

        /// <summary>
        /// 边跑边打：位置还在挪（追主人 / 压上去），但枪口不闲着。
        /// 以前 Regroup / Follow 只映射到 MoveTo，回防期间一枪不放 ——
        /// 日志里 48.9% 的决策是「有敌人却回防」，就是这里缺了一条腿。
        /// </summary>
        AdvanceFire,
    }

    /// <summary>决策结果：Intent + 动作 + 目标 + 落点 + 速度 + 理由（理由原样进日志）。</summary>
    /// <summary>L2.5：打哪个部位。由模型给，执行层不再无条件调 <c>GetPartToShoot()</c>。</summary>
    public enum BodyguardAimPart
    {
        Chest = 0,

        /// <summary>40 m 内有枪线：瞄头。</summary>
        Head = 1,

        /// <summary>贴着掩体、没有枪线：打腿逼他停。</summary>
        Legs = 2,
    }

    /// <summary>L2.5：这一拍怎么站 —— 原地打、边打边挪、还是压上去。</summary>
    public enum BodyguardPace
    {
        Hold = 0,
        Strafe = 1,
        Advance = 2,
    }

    public struct BodyguardDecisionTrace
    {
        public BodyguardIntent Intent;
        public BodyguardAction Action;
        public int EnemyId;
        public Vector3 MoveTarget;
        public float MoveSpeed;
        public float Urgency;

        /// <summary>L2.5：瞄哪里。</summary>
        public BodyguardAimPart AimPart;

        /// <summary>L2.5：站桩时怎么站。</summary>
        public BodyguardPace Pace;

        /// <summary>L2.5：这一轮侧移持续多久（秒），0 表示用执行层默认值。</summary>
        public float StrafeSeconds;

        /// <summary>L2.5：换弹紧迫度，0 不换、0.6 有掩体就换、1 立刻换。</summary>
        public float ReloadUrgency;

        public string Reason;
        public string Rejects;
    }

    /// <summary>所有决策阈值/权重的唯一归属地，别处一律引用常量。</summary>
    public static class BodyguardTuning
    {
        public const float HoldDistance = 2.5f;

        /// <summary>跟随死区：2.5~3.4 m 之间算站定，避免差 30 厘米的来回微调。</summary>
        public const float FollowDeadBand = 0.9f;
        public const float SprintDistance = 12f;
        public const float MaxFollowDistance = 20f;
        public const float ApproachDistance = 45f;
        public const float EnemyNearLeaderDistance = 25f;
        public const float EngageDistance = 60f;

        public const float UnstickAfterSeconds = 1.5f;
        public const float FleeHealthRatio = 0.25f;
        public const float ReloadAmmoRatio = 0.10f;

        // L2.5：动作参数也归模型。AimPart / Pace / StrafeSeconds / ReloadUrgency 的取值边界。
        public const float AimHeadDistance = 40f;
        public const float AimLegsDistance = 12f;

        // 瞄准收敛窗口：近距 0.35 s 够用，远距（>30 m）需要更久，
        // 否则远距离每次都在窗口内放弃，日志里堆 aim-converging。
        public const float AimConvergeSeconds = 0.35f;
        public const float AimConvergeFarSeconds = 0.6f;
        public const float AimConvergeFarDistance = 30f;

        /// <summary>侧移时长区间：贴脸时短促（1.6 s），远距离可以挪久一点（3.0 s）。</summary>
        public const float StrafeMinSeconds = 1.6f;
        public const float StrafeMaxSeconds = 3.0f;

        /// <summary>弹匣低于这个比例 → 有掩体就换（0.6）。</summary>
        public const float ReloadLowAmmo = 0.35f;

        /// <summary>换弹紧迫度三档。</summary>
        public const float ReloadUrgencyNormal = 0.6f;
        public const float ReloadUrgencyCritical = 1f;

        public const float SuppressWindowSeconds = 3f;
        public const float SuppressDistance = 40f;

        public const float WeightEngage = 1.00f;
        public const float WeightEngageClear = 0.05f;
        public const float WeightEngageConfirmed = 0.03f;
        public const float EngageNoLineCap = 0.62f;
        public const float EngageLeaderBlockedScale = 0.40f;

        public const float WeightSuppress = 0.62f;
        public const float WeightSuppressNear = 0.05f;

        /// <summary>
        /// 刚消失在掩体后（1.5 s 内）而且离得近（25 m 内）：先用火力把他按在掩体后，
        /// 再绕角度 —— 这是室内最常用的一手「压制换位」，比直接冲出去换角度安全。
        /// 0.82 必须高过 WeightFlank(0.78)，否则永远先绕、不开枪。
        /// </summary>
        public const float WeightSuppressSurprise = 0.82f;
        public const float SuppressSurpriseSeconds = 1.5f;
        public const float SuppressSurpriseDistance = 25f;
        public const float WeightCover = 0.70f;
        public const float WeightCoverPoint = 0.10f;

        /// <summary>枪线被挡时「绕着找角度」的分数：必须高过 Engage 的 0.62 封顶与 Cover 的 0.80 上限。</summary>
        public const float WeightFlank = 0.78f;
        public const float WeightFlankUnderFire = 0.05f;

        /// <summary>贴脸（这么近）时不管多久没见过，都先绕角度：5 米内没有“太远”的借口。</summary>
        public const float FlankCloseDistance = 5f;
        public const float WeightApproach = 0.55f;
        public const float WeightApproachConfirmed = 0.10f;

        /// <summary>记忆追踪：分数压在回防(0.65)之下，跟着主人比追一个影子重要。</summary>
        public const float WeightSeek = 0.52f;
        public const float WeightRegroupFar = 0.65f;
        public const float WeightRegroupMid = 0.30f;
        public const float WeightSprintFollow = 0.50f;
        public const float WeightSprintFollowStamina = 0.10f;
        public const float WeightFollow = 0.40f;
        public const float WeightHold = 0.20f;

        // ── 感知与执行节奏：以前散落在 BodyguardSightBridge / CheckStuck / 侧移里，
        //    L2 起统一收进这张表，调行为只改这一个文件。
        public const float SightConeDegrees = 80f;
        public const float SightDistance = 150f;
        public const float ReinjectSeconds = 0.2f;
        public const float ConfirmWindowSeconds = 1.5f;
        public const float BlacklistSeconds = 6f;
        public const float StuckSampleSeconds = 0.5f;
        public const float StuckMoveEpsilon = 0.35f;
        public const float StaminaSprintRatio = 0.30f;
        public const int FlankSamples = 16;
        public const float FlankRadiusNear = 3f;
        public const float FlankRadiusMid = 6f;
        public const float FlankRadiusFar = 9f;
        public const float FlankSampleTolerance = 2.5f;
        public const float FlankRefreshSeconds = 0.8f;
        public const float FleeRefreshSeconds = 0.6f;

        // ── 医疗：Miyako 的判据是「FirstAid/SurgicalKit.Damaged && HaveSmth2Use」，
        //    并且只在「敌人位置已丢失」时才治；这里把「安全」量成距离。
        public const float HealSafeDistance = 30f;
        public const float SurgeryHealthRatio = 0.45f;
        public const float StimStaminaRatio = 0.25f;

        // ── 记忆：看不见但刚见过，就走去最后已知位置看一眼（Miyako 的
        //    GoToPointLogic("Mcs:Partoling") 同义）；太旧就当丢了，回家跟人。
        public const float SeekMemorySeconds = 10f;

        // ── 动作速度（m/s 相对倍率，喂给 MovementContext.SetTargetMoveSpeed）
        public const float SpeedWalk = 1.00f;
        public const float SpeedRun = 1.25f;
        public const float SpeedSprint = 1.60f;
    }

    /// <summary>
    /// 端到端决策：把「看见什么 → 打谁 → 打不打 → 怎么走」收成一条流水线。
    ///
    /// 设计要点（docs\保镖端到端决策模型设计.md）：
    /// 1. 本文件是**纯数据 + 纯函数**，只吃快照、不碰 BotOwner/EnemyInfo，
    ///    因此能在 Tests 里 0.3 秒跑完全部场景。
    /// 2. 采样在 BodyguardAI 程序集（BodyguardShadowSampler），
    ///    执行（Intent → 原生 logic）在 BodyguardActuator，各只有一处。
    /// 3. 调用方拿到 trace 后**不得再自行否决** —— 上一版五个决策点互相打架、
    ///    修一个冒一个，根因就在这里。
    /// </summary>
    public static class BodyguardDecisionModel
    {
        public static BodyguardDecisionTrace Decide(
            BodyguardSelfView self,
            BodyguardLeaderView leader,
            BodyguardEnemyView[] enemies,
            bool hasCoverPoint,
            Vector3 coverPoint,
            Vector3 formationPoint)
        {
            string rejects;
            int index = SelectTarget(enemies, out rejects);
            BodyguardEnemyView enemy = index >= 0 ? enemies[index] : default(BodyguardEnemyView);

            // 到「队形槽位」的距离：跟随、小跑、原地站住都按它判。
            float formationDistance = Vector3.Distance(self.Position, formationPoint);

            BodyguardDecisionTrace trace = new BodyguardDecisionTrace
            {
                Intent = BodyguardIntent.Hold,
                EnemyId = index >= 0 ? enemy.Id : 0,
                MoveTarget = self.Position,
                Urgency = BodyguardTuning.WeightHold,
                ReloadUrgency = ReloadUrgencyFor(self),
                Reason = "hold:standby",
                Rejects = rejects,
            };

            // G1 卡死优先于一切：先脱离地形，再想打谁。
            if (self.StuckSeconds > BodyguardTuning.UnstickAfterSeconds)
            {
                trace.Intent = BodyguardIntent.Unstick;
                trace.MoveTarget = formationPoint;
                trace.Urgency = 1f;
                trace.Reason = "unstick:stuck=" + F(self.StuckSeconds);
                return Finish(trace);
            }

            // G2 重伤又在挨打：先保命。
            if (self.HealthRatio < BodyguardTuning.FleeHealthRatio &&
                self.UnderFire)
            {
                trace.Intent = BodyguardIntent.Flee;
                trace.MoveTarget = hasCoverPoint ? coverPoint : leader.Position;
                trace.Urgency = 0.95f;
                trace.Reason = "flee:hp=" + F(self.HealthRatio);
                return Finish(trace);
            }

            // G3 换弹/打完：举着空枪装样子比不开枪更糟。
            if (self.Reloading ||
                (!self.HaveBullets &&
                 index >= 0 &&
                 (enemy.Visible || enemy.LeaderConfirmed)))
            {
                trace.Intent = BodyguardIntent.Reload;
                trace.MoveTarget = hasCoverPoint ? coverPoint : self.Position;
                trace.Urgency = 0.75f;
                trace.Reason = self.Reloading ? "reload:inprogress" : "reload:empty";
                return Finish(trace);
            }

            // M1 上手术包：部位已经废了，不接骨就会一路失能。只在敌人看不见/离得远时做。
            bool enemyThreatens = index >= 0 &&
                                  (enemy.Visible || (enemy.Alive && enemy.Distance <= BodyguardTuning.HealSafeDistance));
            if (self.NeedsSurgery && !self.MedsBusy && !enemyThreatens)
            {
                trace.Intent = BodyguardIntent.Surgery;
                trace.Urgency = 0.95f;
                trace.Reason = "surgery:hp=" + F(self.HealthRatio);
                return Finish(trace);
            }

            // M2 急救包：流血/轻伤，先止住再谈别的。
            if (self.NeedsFirstAid && !self.MedsBusy && !enemyThreatens)
            {
                trace.Intent = BodyguardIntent.Heal;
                trace.Urgency = 0.90f;
                trace.Reason = "heal:firstaid";
                return Finish(trace);
            }

            // M3 打针：有针且（在挨打中或体力见底），打针是站定动作，所以要求没被盯着。
            if (self.CanStim && !self.MedsBusy && !enemyThreatens &&
                (self.UnderFire || self.StaminaRatio < BodyguardTuning.StimStaminaRatio))
            {
                trace.Intent = BodyguardIntent.Stim;
                trace.Urgency = 0.66f;
                trace.Reason = self.UnderFire ? "stim:underfire" : "stim:stamina=" + F(self.StaminaRatio);
                return Finish(trace);
            }

            // 打分：取最高者，同分时保留先算到的（顺序即优先级）。
            float bestScore = BodyguardTuning.WeightHold;
            BodyguardIntent bestIntent = BodyguardIntent.Hold;
            Vector3 bestTarget = self.Position;
            string bestReason = "hold:standby";

            float engage = ScoreEngage(enemy, index >= 0, leader);

            if (engage > bestScore)
            {
                bestScore = engage;
                bestIntent = BodyguardIntent.Engage;
                bestTarget = self.Position;
                bestReason = "engage:" +
                             (enemy.Visible ? "visible" : "blind") +
                             (enemy.ClearShot ? "+line" : ":noline") +
                             (enemy.LeaderConfirmed ? "+confirmed" : string.Empty) +
                             (leader.InLineOfFire ? ":leaderblocked" : string.Empty);
            }

            float suppress = ScoreSuppress(enemy, index >= 0);

            if (suppress > bestScore)
            {
                bestScore = suppress;
                bestIntent = BodyguardIntent.Suppress;
                bestTarget = self.Position;
                bestReason = "suppress:age=" + F(enemy.LastSeenAge);
            }

            if (self.UnderFire)
            {
                float cover = BodyguardTuning.WeightCover +
                              (hasCoverPoint ? BodyguardTuning.WeightCoverPoint : 0f);

                if (cover > bestScore)
                {
                    bestScore = cover;
                    bestIntent = BodyguardIntent.CoverSearch;
                    bestTarget = hasCoverPoint ? coverPoint : leader.Position;
                    bestReason = "cover:underfire";
                }
            }

            // 目标已知（看得见，或 3 秒内还见过，或已经贴到 5 米内）但没有枪线：
            // 绕出去找角度，而不是站在空地上对着掩体开枪，也不是一路往回跑。
            if (index >= 0 &&
                !enemy.ClearShot &&
                (enemy.Visible ||
                 enemy.LastSeenAge <= BodyguardTuning.SuppressWindowSeconds ||
                 enemy.Distance <= BodyguardTuning.FlankCloseDistance))
            {
                float flank = BodyguardTuning.WeightFlank +
                              (self.UnderFire
                                  ? BodyguardTuning.WeightFlankUnderFire
                                  : 0f);

                if (flank > bestScore)
                {
                    bestScore = flank;
                    bestIntent = BodyguardIntent.CoverSearch;
                    bestTarget = enemy.Position;
                    bestReason = "flank:noline" +
                                 (enemy.Visible ? "+visible" : "+memory") +
                                 (enemy.Distance <= BodyguardTuning.FlankCloseDistance
                                     ? "+close"
                                     : string.Empty) +
                                 (self.UnderFire ? "+underfire" : string.Empty);
                }
            }

            float approach = ScoreApproach(enemy, index >= 0);

            if (approach > bestScore)
            {
                bestScore = approach;
                bestIntent = BodyguardIntent.Approach;
                bestTarget = enemy.Position;
                bestReason = "approach:dist=" + F(enemy.Distance);
            }

            // 记忆追踪：刚刚还见过（10 s 内）但此刻看不见，也不是「枪线被挡」那种
            // 有靶可绕的情形 —— 走去最后已知位置看一眼，而不是原地等或直接回家。
            if (index >= 0 &&
                !enemy.Visible &&
                enemy.LastSeenAge <= BodyguardTuning.SeekMemorySeconds &&
                !enemy.ClearShot &&
                enemy.Distance > BodyguardTuning.ApproachDistance)
            {
                if (BodyguardTuning.WeightSeek > bestScore)
                {
                    bestScore = BodyguardTuning.WeightSeek;
                    bestIntent = BodyguardIntent.Approach;
                    bestTarget = enemy.Position;
                    bestReason = "seek:age=" + F(enemy.LastSeenAge) +
                                 " dist=" + F(enemy.Distance);
                }
            }

            float regroup =
                (leader.Distance > BodyguardTuning.MaxFollowDistance
                    ? BodyguardTuning.WeightRegroupFar
                    : 0f) +
                (leader.Distance > BodyguardTuning.SprintDistance
                    ? BodyguardTuning.WeightRegroupMid
                    : 0f);

            if (regroup > bestScore)
            {
                bestScore = regroup;
                bestIntent = BodyguardIntent.Regroup;
                bestTarget = formationPoint;
                bestReason = "regroup:leader=" + F(leader.Distance);
            }

            float sprintFollow =
                (formationDistance > BodyguardTuning.SprintDistance
                    ? BodyguardTuning.WeightSprintFollow
                    : 0f) +
                (self.Exhausted
                    ? 0f
                    : BodyguardTuning.WeightSprintFollowStamina * Clamp01(self.StaminaRatio));

            if (sprintFollow > bestScore)
            {
                bestScore = sprintFollow;
                bestIntent = BodyguardIntent.SprintFollow;
                bestTarget = formationPoint;
                bestReason = "sprintfollow:slot=" + F(formationDistance) +
                             " leader=" + F(leader.Distance);
            }

            // 跟随看的是「到队形点」的距离，不是「到主人」的距离：
            // 主人侧后方 3.5 m 的槽位早就站住了，用主人距离会一直判 Follow，
            // 执行层却不动，影子再把这种「站着」记成 stuck（上一局 245 条 Unstick）。
            //
            // 再留一条死区（HoldDistance + FollowDeadBand）：上一局出现
            // `follow:slot=2.8` 这种「差 30 厘米」的微调，保镖原地挪半步、下一拍又变
            // Hold，来回抖。多 0.9 m 死区后，2.5~3.4 m 之间直接算站定。
            float follow =
                formationDistance > BodyguardTuning.HoldDistance +
                                    BodyguardTuning.FollowDeadBand
                    ? BodyguardTuning.WeightFollow
                    : 0f;

            if (follow > bestScore)
            {
                bestScore = follow;
                bestIntent = BodyguardIntent.Follow;
                bestTarget = formationPoint;
                bestReason = "follow:slot=" + F(formationDistance) +
                             " leader=" + F(leader.Distance);
            }

            // L2.5：动作参数。到这里「打谁」已经定了，接着由模型给出
            // 「瞄哪 / 怎么站 / 挪多久 / 换不换弹」，执行层只认这些字段。
            //
            // L2.6：边跑边打。要挪位置（回防 / 冲刺跟随 / 跟随 / 压上）且
            // 目标此刻看得见、枪线也通，就不必在「追」和「打」之间二选一：
            // 动作换成 AdvanceFire —— 走位交给模型给的 MoveTarget，扳机照扣。
            bool advanceFire =
                index >= 0 &&
                enemy.Visible &&
                enemy.ClearShot &&
                // 主人在枪线上时不许边跑边打：跑动中的枪口扫过主人比不开枪更糟。
                !leader.InLineOfFire &&
                (bestIntent == BodyguardIntent.Regroup ||
                 bestIntent == BodyguardIntent.SprintFollow ||
                 bestIntent == BodyguardIntent.Follow ||
                 bestIntent == BodyguardIntent.Approach ||
                 // 想开火、可主人已经跑远：那不是「站定打完再说」的场合，
                 // 而是「一边追一边打」—— 落点改成队形点，动作改成 AdvanceFire。
                 (bestIntent == BodyguardIntent.Engage &&
                  leader.Distance > BodyguardTuning.MaxFollowDistance));

            if (advanceFire && bestIntent == BodyguardIntent.Engage)
            {
                bestTarget = formationPoint;
            }

            if (index >= 0)
            {
                switch (bestIntent)
                {
                    case BodyguardIntent.Engage:
                        // 贴脸先打腿（打断冲刺/逼他停），20~40 m 瞄头，再远就胸口。
                        trace.AimPart =
                            enemy.Distance <= BodyguardTuning.AimLegsDistance
                                ? BodyguardAimPart.Legs
                                : (enemy.Distance <= BodyguardTuning.AimHeadDistance
                                    ? BodyguardAimPart.Head
                                    : BodyguardAimPart.Chest);
                        trace.Pace = BodyguardPace.Strafe;
                        trace.StrafeSeconds = StrafeSecondsFor(enemy.Distance);
                        break;

                    case BodyguardIntent.Suppress:
                        // 压制打的是区域，不稳瞄，胸口即可。
                        trace.AimPart = BodyguardAimPart.Chest;
                        trace.Pace = BodyguardPace.Hold;
                        break;

                    case BodyguardIntent.Approach:
                    case BodyguardIntent.CoverSearch:
                        trace.AimPart = BodyguardAimPart.Chest;
                        trace.Pace = BodyguardPace.Advance;
                        break;

                    default:
                        trace.AimPart = BodyguardAimPart.Chest;
                        trace.Pace = BodyguardPace.Hold;
                        break;
                }
            }

            trace.Intent = bestIntent;
            trace.MoveTarget = bestTarget;
            trace.Urgency = Clamp01(bestScore);
            trace.Reason = bestReason;
            trace = Finish(trace);

            if (advanceFire)
            {
                // 保留 Intent（日志里还是 regroup / sprintfollow，能看出"为什么在跑"），
                // 只把执行动作换成边跑边打，速度沿用原来那条走位动作的速度。
                trace.Action = BodyguardAction.AdvanceFire;
                trace.MoveSpeed = SpeedOf(ActionOf(bestIntent));
                trace.Pace = BodyguardPace.Advance;
                trace.AimPart =
                    enemy.Distance <= BodyguardTuning.AimLegsDistance
                        ? BodyguardAimPart.Legs
                        : (enemy.Distance <= BodyguardTuning.AimHeadDistance
                            ? BodyguardAimPart.Head
                            : BodyguardAimPart.Chest);
                trace.Reason = bestReason + "+advancefire";
            }

            return trace;
        }

        /// <summary>把 Intent 收尾成「可执行的动作 + 速度」，唯一的一处映射。</summary>
        private static BodyguardDecisionTrace Finish(
            BodyguardDecisionTrace trace)
        {
            trace.Action = ActionOf(trace.Intent);
            trace.MoveSpeed = SpeedOf(trace.Action);
            return trace;
        }

        /// <summary>
        /// 侧移时长：贴脸时短促（1.6 s），远距离敢挪久一点（3.0 s）。
        /// 之前这个值是执行层 <c>Random.Range(2.5f, 5f)</c> 摇出来的，L2.5 收进模型。
        /// </summary>
        private static float StrafeSecondsFor(float distanceToEnemy)
        {
            float t = Clamp01(distanceToEnemy / BodyguardTuning.AimHeadDistance);

            return BodyguardTuning.StrafeMaxSeconds -
                   ((BodyguardTuning.StrafeMaxSeconds - BodyguardTuning.StrafeMinSeconds) * t);
        }

        /// <summary>
        /// 换弹紧迫度：正在换/没弹 = 1（立刻换）；弹匣低于 35% = 0.6（有掩体就换）。
        /// 原来这套判断散在 <c>AimAndShoot</c> 里，现在由模型统一给。
        /// </summary>
        private static float ReloadUrgencyFor(BodyguardSelfView self)
        {
            if (self.Reloading || !self.HaveBullets)
            {
                return BodyguardTuning.ReloadUrgencyCritical;
            }

            return self.AmmoRatio <= BodyguardTuning.ReloadLowAmmo
                ? BodyguardTuning.ReloadUrgencyNormal
                : 0f;
        }

        /// <summary>
        /// Intent → Action。L2 之前这段在 BodyguardAI 里是两个 switch（MapIntent / SubOf），
        /// 决策、执行各写一份，改一边忘另一边就会出现「模型说打、执行却去跟」。
        /// </summary>
        public static BodyguardAction ActionOf(
            BodyguardIntent intent)
        {
            switch (intent)
            {
                case BodyguardIntent.Engage:
                    return BodyguardAction.StandAndShoot;

                case BodyguardIntent.Suppress:
                    return BodyguardAction.SuppressFire;

                case BodyguardIntent.CoverSearch:
                    return BodyguardAction.CoverSearch;

                case BodyguardIntent.Flee:
                    return BodyguardAction.Flee;

                case BodyguardIntent.Reload:
                    return BodyguardAction.Reload;

                case BodyguardIntent.Approach:
                    return BodyguardAction.Approach;

                case BodyguardIntent.Follow:
                    return BodyguardAction.FollowMove;

                case BodyguardIntent.SprintFollow:
                    return BodyguardAction.SprintFollow;

                case BodyguardIntent.Regroup:
                    return BodyguardAction.RegroupMove;

                case BodyguardIntent.Unstick:
                    return BodyguardAction.Unstick;

                case BodyguardIntent.Heal:
                    return BodyguardAction.HealFirstAid;

                case BodyguardIntent.Surgery:
                    return BodyguardAction.Surgery;

                case BodyguardIntent.Stim:
                    return BodyguardAction.UseStim;

                default:
                    return BodyguardAction.HoldPosition;
            }
        }

        /// <summary>动作速度：站桩类给 0，走位按距离分三档。</summary>
        public static float SpeedOf(
            BodyguardAction action)
        {
            switch (action)
            {
                case BodyguardAction.CoverSearch:
                case BodyguardAction.Flee:
                case BodyguardAction.SprintFollow:
                case BodyguardAction.RegroupMove:
                    return BodyguardTuning.SpeedSprint;

                case BodyguardAction.Approach:
                case BodyguardAction.Unstick:
                case BodyguardAction.AdvanceFire:
                    return BodyguardTuning.SpeedRun;

                case BodyguardAction.FollowMove:
                    return BodyguardTuning.SpeedWalk;

                default:
                    return 0f;
            }
        }

        private static float ScoreEngage(
            BodyguardEnemyView enemy,
            bool hasEnemy,
            BodyguardLeaderView leader)
        {
            if (!hasEnemy || !enemy.Visible)
            {
                return 0f;
            }

            float score = BodyguardTuning.WeightEngage;

            score = enemy.ClearShot
                ? score + BodyguardTuning.WeightEngageClear
                : Math.Min(score, BodyguardTuning.EngageNoLineCap);

            if (enemy.LeaderConfirmed)
            {
                score += BodyguardTuning.WeightEngageConfirmed;
            }

            if (leader.InLineOfFire)
            {
                score *= BodyguardTuning.EngageLeaderBlockedScale;
            }

            return score;
        }

        private static float ScoreSuppress(BodyguardEnemyView enemy, bool hasEnemy)
        {
            if (!hasEnemy ||
                enemy.Visible ||
                enemy.LastSeenAge > BodyguardTuning.SuppressWindowSeconds)
            {
                return 0f;
            }

            float score = BodyguardTuning.WeightSuppress +
                          (enemy.Distance <= BodyguardTuning.SuppressDistance
                              ? BodyguardTuning.WeightSuppressNear
                              : 0f);

            // 刚进掩体、又离得近：先压制住，再绕角度（室内最常用的一手）。
            if (enemy.LastSeenAge <= BodyguardTuning.SuppressSurpriseSeconds &&
                enemy.Distance <= BodyguardTuning.SuppressSurpriseDistance)
            {
                return BodyguardTuning.WeightSuppressSurprise;
            }

            return score;
        }

        private static float ScoreApproach(BodyguardEnemyView enemy, bool hasEnemy)
        {
            if (!hasEnemy)
            {
                return 0f;
            }

            bool closeEnough =
                enemy.Distance <= BodyguardTuning.ApproachDistance ||
                enemy.DistanceToLeader <= BodyguardTuning.EnemyNearLeaderDistance;

            if (!closeEnough)
            {
                return 0f;
            }

            return BodyguardTuning.WeightApproach +
                   (enemy.LeaderConfirmed
                       ? BodyguardTuning.WeightApproachConfirmed
                       : 0f);
        }

        /// <summary>
        /// 选靶：先排死人/拉黑，再按「有枪线 &gt; 看得见 &gt; 主人确认过 &gt; 近」排序。
        /// 排序规则属于决策本身，只能在这里，不许各层另写一套。
        /// </summary>
        private static int SelectTarget(
            BodyguardEnemyView[] enemies,
            out string rejects)
        {
            rejects = string.Empty;

            if (enemies == null || enemies.Length == 0)
            {
                rejects = "target:none";
                return -1;
            }

            int dead = 0;
            int blocked = 0;
            int best = -1;
            float bestScore = float.MinValue;

            for (int i = 0; i < enemies.Length; i++)
            {
                BodyguardEnemyView enemy = enemies[i];

                if (!enemy.Alive)
                {
                    dead++;
                    continue;
                }

                if (enemy.Blacklisted)
                {
                    blocked++;
                    continue;
                }

                float score =
                    (enemy.ClearShot ? 300f : 0f) +
                    (enemy.Visible ? 200f : 0f) +
                    (enemy.LeaderConfirmed ? 100f : 0f) -
                    Math.Min(enemy.Distance, 100f);

                if (score > bestScore)
                {
                    bestScore = score;
                    best = i;
                }
            }

            if (best < 0)
            {
                rejects = "target:dead" + dead + " blocked" + blocked;
            }

            return best;
        }

        private static float Clamp01(float value)
        {
            if (value < 0f)
            {
                return 0f;
            }

            return value > 1f ? 1f : value;
        }

        private static string F(float value)
        {
            return value.ToString("F1");
        }
    }
}

