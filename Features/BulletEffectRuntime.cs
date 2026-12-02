using System;
using System.Collections.Generic;
using EFT;
using EFT.Ballistics;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using UnityEngine;

namespace SentinelMin.Features
{
    /// <summary>
    /// 子弹模式的运行时状态机（简化自 SPT 免费版 SENTINEL 的 SpecialBulletRuntime，只留冲击/吸血）。
    ///
    /// 一次射击的生命周期：
    ///   1. BallisticsCalculator.CreateShot 的 Postfix → <see cref="TrackShot"/>：登记「这一发是什么档位」；
    ///   2. GameWorld.ShotDelegate(Shot) 的 Prefix → <see cref="PrepareImpact"/>：算出这一击打到了谁、关系如何；
    ///      若预判为「有效命中」，就把登记项取走（TryConsume），避免同一发在多段穿透里重复生效；
    ///   3. ShotDelegate 的 Postfix → <see cref="CompleteImpact"/>：真正施加范围伤害 / 回复生命。
    ///
    /// Shot 实例是**池化对象**，同一个对象会复用给下一发，所以登记表必须在 TrackShot 时先 Remove，
    /// 否则新弹会读到上一发的残留记录（免费版同一个坑，见 SpecialBulletRuntime.cs:131-175）。
    /// </summary>
    internal static class BulletEffectRuntime
    {
        /// <summary>每发有效命中最多回复多少生命（与免费版 VampiricHealCapPerHit 一致）。</summary>
        private const float VampiricHealCapPerHit = 18f;

        /// <summary>冲击波半径（米）。</summary>
        internal const float ShockwaveRadius = 7f;

        /// <summary>登记项最长存活时间：超过这个时间的记录直接丢掉，避免弹道消失后还留着。</summary>
        private const float ShotRecordMaxAge = 12f;

        private struct ShotRecord
        {
            public long ShotId;
            public BulletMode Mode;
            public float CreatedAt;
        }

        /// <summary>一次命中的预处理结果，Prefix 交给 Postfix。</summary>
        internal sealed class ImpactState
        {
            public BulletMode Mode;
            public long ShotId;
            public Vector3 Point;
            public Vector3 Normal;
            public Item Weapon;
            public string SourceProfileId;
            public Shot Source;                // 触发这次冲击的原弹；DamageInfo 只能由真实 Shot 构造
            public Player Target;
            public bool TargetWasAlive;
            public bool HasHealthSnapshot;
            public float HealthBefore;
        }

        internal enum TargetRelation
        {
            None,
            Self,
            Friendly,
            Enemy,
        }

        private static readonly Dictionary<Shot, ShotRecord> Shots = new Dictionary<Shot, ShotRecord>(128);
        private static readonly Dictionary<string, float> WarnedKeys = new Dictionary<string, float>(16);
        private static long _nextShotId;
        private static string _localProfileId = string.Empty;
        private static float _nextPrune;

        public static BulletMode Mode { get; private set; } = BulletMode.Normal;

        public static int TrackedShots => Shots.Count;

        // ── 计数（诊断用）─────────────────────────────────────
        // BepInEx 的磁盘日志可能只收 Warning 以上（本机就是 Fatal/Error/Warning），
        // 所以这套统计**故意走 Warning**：每 10 秒一行，能一眼看出卡在哪一步。
        private static float _nextStatsAt;
        private static int _nTrack, _nParent, _nNoLocal, _nProfileMiss, _nTrackOk;
        private static int _nPrep, _nPrepWorth, _nShock, _nVamp, _nVampSkip;
        private static int _nExcept;
        private static int _nShockHit;                            // 冲击波实际影响的敌人数
        private static int _nShockCol, _nShockPly, _nShockEne;    // 最近一次：碰撞体/玩家/敌人 三段
        private static string _sampleShotPid = "?", _sampleLocalPid = "?";

        private static string Short(string id)
        {
            if (string.IsNullOrEmpty(id)) return "''";
            return id.Length <= 8 ? id : id.Substring(0, 8);
        }

        /// <summary>每 10 秒一行统计（只在非普通档时打）。由 Plugin.Update 调用。</summary>
        internal static void LogStatsIfDue()
        {
            if (Mode == BulletMode.Normal) return;
            float now = Time.unscaledTime;
            if (now < _nextStatsAt) return;
            _nextStatsAt = now + 10f;

            string line = "[MIN][子弹] mode=" + Mode +
                          " track=" + _nTrack + "(parent " + _nParent + ", noLocal " + _nNoLocal +
                          ", pidMiss " + _nProfileMiss + ", ok " + _nTrackOk + ")" +
                          " prep=" + _nPrep + "(worth " + _nPrepWorth + ")" +
                          " shock=" + _nShock + "(hit " + _nShockHit + ", col " + _nShockCol + " ply " + _nShockPly + " ene " + _nShockEne + ", trunc " + ShockwaveService.LastTruncated + ")" + " vamp=" + _nVamp + "(skip " + _nVampSkip + ")" +
                          " ex=" + _nExcept +
                          " shotPid=" + _sampleShotPid + " localPid=" + _sampleLocalPid +
                          " tracked=" + Shots.Count;

            SentinelMinPlugin.Log?.LogWarning(line);

            _nTrack = _nParent = _nNoLocal = _nProfileMiss = _nTrackOk = 0;
            _nPrep = _nPrepWorth = _nShock = _nVamp = _nVampSkip = 0;
            _nShockHit = _nShockCol = _nShockPly = _nShockEne = 0;
            _nExcept = 0;
        }

        /// <summary>每帧同步设置里的档位（面板改了立刻生效，不需要重进图）。</summary>
        internal static void SyncFromSettings(int mode)
        {
            var next = (BulletMode)Mathf.Clamp(mode, 0, (int)BulletMode.Vampiric);
            if (next == Mode) return;
            Mode = next;
            if (next == BulletMode.Normal) Shots.Clear();
        }

        /// <summary>进图/退图/换局时清空（Shot 指针跨局无效）。</summary>
        internal static void ResetRaidState()
        {
            Shots.Clear();
            WarnedKeys.Clear();
            _nextShotId = 0;
            _localProfileId = string.Empty;
        }

        /// <summary>每帧调用：定期清理过期登记项。</summary>
        internal static void Tick()
        {
            if (Shots.Count == 0) return;
            float now = Time.unscaledTime;
            if (now < _nextPrune) return;
            _nextPrune = now + 2f;
            Prune(now);
        }

        private static void Prune(float now)
        {
            if (Shots.Count == 0) return;
            _expired.Clear();
            foreach (var pair in Shots)
            {
                if (now - pair.Value.CreatedAt > ShotRecordMaxAge) _expired.Add(pair.Key);
            }
            for (int i = 0; i < _expired.Count; i++) Shots.Remove(_expired[i]);
            _expired.Clear();
        }

        private static readonly List<Shot> _expired = new List<Shot>(16);

        // ── 第 1 步：登记 ────────────────────────────────────
        /// <summary>CreateShot 之后登记这一发。Parent != null 是破片，不是玩家扣的扳机，直接放过。</summary>
        internal static void TrackShot(Shot shot)
        {
            if (shot == null || Mode == BulletMode.Normal) return;
            _nTrack++;

            Shots.Remove(shot); // 池化复用：先清掉这一发对象上的旧记录
            if (shot.Parent != null) { _nParent++; return; }

            // 只登记「自己扣的扳机」：抢别人的子弹会让敌人的枪触发我们的冲击波 / 吸血。
            // 自己是谁要现取：TrackShot 可能早于 GetRelation 的第一次调用。
            string localId = _localProfileId;
            if (string.IsNullOrEmpty(localId))
            {
                Player local = Core.MinGameState.LocalPlayer;
                localId = local != null ? local.ProfileId : string.Empty;
                _localProfileId = localId ?? string.Empty;
            }
            if (_sampleLocalPid == "?") _sampleLocalPid = Short(localId);
            if (string.IsNullOrEmpty(localId)) { _nNoLocal++; return; }

            string profileId = shot.PlayerProfileID;
            if (_sampleShotPid == "?") _sampleShotPid = Short(profileId);
            if (string.IsNullOrEmpty(profileId) || profileId != localId) { _nProfileMiss++; return; }

            _nTrackOk++;
            _nextShotId++;
            Shots[shot] = new ShotRecord
            {
                ShotId = _nextShotId,
                Mode = Mode,
                CreatedAt = Time.unscaledTime,
            };
        }

        // ── 第 2 步：预处理 ──────────────────────────────────
        /// <summary>ShotDelegate 之前：判断这一击值不值得生效。只有「有效命中」才把登记项取走。</summary>
        internal static ImpactState PrepareImpact(Shot shot)
        {
            if (shot == null || Mode == BulletMode.Normal) return null;

            ShotRecord record;
            if (!Shots.TryGetValue(shot, out record)) return null;
            _nPrep++;

            bool hasPhysicalImpact = shot.HitCollider != null || shot.HittedBallisticCollider != null;
            bool isTerminal = shot.IsFlyingOutOfTime || shot.IsShotFinished ||
                              shot.BulletState == Shot.EBulletState.StopHit ||
                              shot.BulletState == Shot.EBulletState.FragmentationHit ||
                              shot.BulletState == Shot.EBulletState.DeviationHit;

            var bodyPart = ResolveDirectBodyPart(shot);
            Player target = bodyPart != null ? bodyPart.Player as Player : null;
            var relation = GetRelation(target);
            bool targetAlive = IsAlive(target);

            bool worthImpacting = record.Mode == BulletMode.Shockwave
                ? hasPhysicalImpact || isTerminal
                : target != null || isTerminal;
            if (!worthImpacting) return null;
            _nPrepWorth++;

            Shots.Remove(shot);

            float healthBefore;
            bool hasSnapshot = TryGetCommonHealth(target, out healthBefore);

            return new ImpactState
            {
                Mode = record.Mode,
                ShotId = record.ShotId,
                Point = shot.HitPoint,
                Normal = shot.HitNormal,
                Weapon = shot.Weapon,
                SourceProfileId = shot.PlayerProfileID,
            Source = shot,
                Target = relation == TargetRelation.Enemy ? target : null,
                TargetWasAlive = targetAlive,
                HasHealthSnapshot = hasSnapshot,
                HealthBefore = healthBefore,
            };
        }

        // ── 第 3 步：生效 ────────────────────────────────────
        /// <summary>ShotDelegate 之后：真正施加效果。任何异常都只记一次日志，绝不冒泡到游戏线程。</summary>
        internal static void CompleteImpact(ImpactState state)
        {
            if (state == null) return;
            try
            {
                switch (state.Mode)
                {
                    case BulletMode.Shockwave:
                        _nShock++;
                        {
                            int hit = ShockwaveService.Apply(state.Point, ShockwaveRadius, state.Weapon, state.SourceProfileId, state.Source);
                            _nShockHit += hit;
                            _nShockCol = ShockwaveService.LastColliders;
                            _nShockPly = ShockwaveService.LastPlayers;
                            _nShockEne = ShockwaveService.LastEnemies;
                        }
                        break;
                    case BulletMode.Vampiric:
                        _nVamp++;
                        ApplyVampiric(state);
                        break;
                }
            }
            catch (Exception ex)
            {
                _nExcept++;
                WarnOnce("impact:" + state.Mode, "[" + state.Mode + "] " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static void ApplyVampiric(ImpactState state)
        {
            if (state.Target == null || !state.TargetWasAlive) { _nVampSkip++; return; }

            float healthAfter;
            if (state.HasHealthSnapshot && TryGetCommonHealth(state.Target, out healthAfter) &&
                healthAfter >= state.HealthBefore - 0.01f)
            {
                _nVampSkip++;
                return; // 这一击没造成实际伤害（打在甲上被挡、或已死），不回血
            }

            Player local = Core.MinGameState.LocalPlayer;
            if (local == null) { _nVampSkip++; return; }

            VampiricHealService.Heal(local, VampiricHealCapPerHit);
        }

        // ── 判定辅助 ─────────────────────────────────────────
        private static BodyPartCollider ResolveDirectBodyPart(Shot shot)
        {
            if (shot == null) return null;
            var collider = shot.HittedBallisticCollider as BodyPartCollider;
            if (collider != null) return collider;
            if (shot.HitCollider == null) return null;
            return shot.HitCollider.GetComponentInParent<BodyPartCollider>();
        }

        private static bool IsAlive(Player player)
        {
            if (player == null) return false;
            var health = player.HealthController;
            return health != null && health.IsAlive;
        }

        internal static TargetRelation GetRelation(Player player)
        {
            if (player == null) return TargetRelation.None;

            Player local = Core.MinGameState.LocalPlayer;
            if (local == null) return TargetRelation.None;

            if (ReferenceEquals(player, local)) return TargetRelation.Self;

            string localId = EnsureLocalProfileId(local);
            if (!string.IsNullOrEmpty(localId) && player.ProfileId == localId) return TargetRelation.Self;

            // 保镖算自己人：它们是登记在案、听 Leader 指挥的 bot，被冲击弹推开或吸血判定成敌人都不对
            try
            {
                var botOwner = player.AIData != null ? player.AIData.BotOwner : null;
                if (botOwner != null)
                {
                    Core.BodyguardAiRegistration registration;
                    if (Core.BodyguardAiRegistry.TryGet(botOwner, out registration)) return TargetRelation.Friendly;
                }
            }
            catch
            {
                // 登记表还没初始化时按敌人处理即可，不要因为判定失败把伤害吞掉
            }

            return TargetRelation.Enemy;
        }

        private static string EnsureLocalProfileId(Player local)
        {
            if (!string.IsNullOrEmpty(_localProfileId)) return _localProfileId;
            try
            {
                _localProfileId = local.ProfileId ?? string.Empty;
            }
            catch
            {
                _localProfileId = string.Empty;
            }
            return _localProfileId;
        }

        internal static bool TryGetCommonHealth(Player player, out float current)
        {
            current = 0f;
            if (player == null) return false;
            var health = player.HealthController;
            if (health == null) return false;
            try
            {
                current = health.GetBodyPartHealth(EBodyPart.Common, false).Current;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>同一个 key 10 秒内只记一条，避免弹道异常时刷屏。</summary>
        internal static void WarnOnce(string key, string message)
        {
            float now = Time.unscaledTime;
            float last;
            if (WarnedKeys.TryGetValue(key, out last) && now - last < 10f) return;
            WarnedKeys[key] = now;
            SentinelMinPlugin.Log?.LogWarning("[MIN] " + message);
        }
    }
}