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
    /// 冲击弹：命中点 7 米内的敌人受钝击伤害并被推开。
    ///
    /// 照 SPT 免费版 SENTINEL 的 ShockwaveEffectService 移植（同参数、同衰减、同推离曲线），
    /// 只保留「伤害 + 推开 + 视线判定」，去掉了粒子脉冲（Min 不引入 ParticleSystem 依赖）。
    ///
    /// 铁律：只影响敌人。自己与保镖既不挨伤害也不被推（免费版 CanApplyRigidbodyForce 同一个意思）。
    /// </summary>
    internal static class ShockwaveService
    {
        /// <summary>命中点的最大伤害（距离 0）。</summary>
        private const float MaximumDamage = 70f;

        /// <summary>有效范围边缘的最小伤害。</summary>
        private const float MinimumDamage = 18f;

        /// <summary>刚体被推的冲量（免费版实测手感值）。</summary>
        private const float ExplosionForce = 450f;

        // 512 而不是 64：0.1.22 的日志里 col 恒为 64 = 数组被填满（OverlapSphere 结果被截断），
        // 敌人排在后面根本没被看到，所以 ply/ene/hit 全是 0。实测结果通常个位数，512 够用。
        private static readonly Collider[] Hits = new Collider[512];
        private static readonly HashSet<Player> Seen = new HashSet<Player>();
        private static readonly List<BodyPartCollider> Targets = new List<BodyPartCollider>(8);
        private static readonly List<float> TargetDistanceSqr = new List<float>(8);

        // ── 诊断（只为定位「为什么没效果」，不影响逻辑）──────────────
        internal static int LastColliders { get; private set; }
        internal static int LastPlayers { get; private set; }
        internal static int LastEnemies { get; private set; }
        internal static int LastTruncated { get; private set; }   // 累计：数组被填满、改走分配版查询的次数
        internal static int LastAffected { get; private set; }

        /// <summary>施加一次冲击波，返回被影响到的敌人数（日志/自检用）。</summary>
        internal static int Apply(Vector3 origin, float radius, Item weapon, string sourceId, Shot sourceShot)
        {
            if (radius <= 0.01f) return 0;

            ApplyRigidbodyForce(origin, radius);
            CollectEnemies(origin, radius);
            if (Targets.Count == 0) return 0;

            int affected = 0;
            int failed = 0;
            for (int i = 0; i < Targets.Count; i++)
            {
                if (TryApplyToTarget(Targets[i], origin, radius, weapon, sourceId, sourceShot)) affected++;
                else failed++;
            }

            if (failed > 0)
            {
                BulletEffectRuntime.WarnOnce("shockwave:partial",
                    "冲击弹部分目标失败 affected=" + affected + " failed=" + failed);
            }

            LastAffected = affected;
            return affected;
        }

        /// <summary>
        /// 走物理查询找「可能被波及的敌人」。
        /// 用 OverlapSphere 而不是全场景扫，是因为撞击点附近的对象本来就少，代价可忽略。
        /// </summary>
        private static void CollectEnemies(Vector3 origin, float radius)
        {
            Targets.Clear();
            TargetDistanceSqr.Clear();
            Seen.Clear();
            LastColliders = LastPlayers = LastEnemies = LastAffected = 0;

            int count = Physics.OverlapSphereNonAlloc(origin, radius, Hits, ~0, QueryTriggerInteraction.Ignore);
            Collider[] found = Hits;
            if (count >= Hits.Length)
            {
                // 非分配版把数组填满了 ⇒ 还有对象没被看见。宁可分配一次也要看全，
                // 否则就是 0.1.22 那个「shock 有、hit 恒 0」的假象。
                LastTruncated++;
                found = Physics.OverlapSphere(origin, radius, ~0, QueryTriggerInteraction.Ignore);
                count = found.Length;
            }
            LastColliders = count;
            LastPlayers = 0;
            LastEnemies = 0;
            for (int i = 0; i < count; i++)
            {
                var collider = found[i];
                if (collider == null) continue;

                var bodyPart = collider.GetComponentInParent<BodyPartCollider>();
                if (bodyPart == null || !(bodyPart.Player is Player player)) continue;
                if (!Seen.Add(player)) continue;
                LastPlayers++;

                if (BulletEffectRuntime.GetRelation(player) != BulletEffectRuntime.TargetRelation.Enemy) continue;
                if (!IsAlive(player)) continue;
                LastEnemies++;
                if (IsOccluded(origin, bodyPart.Center, player)) continue;

                Targets.Add(bodyPart);
                TargetDistanceSqr.Add((bodyPart.Center - origin).sqrMagnitude);
            }

            // 近的先处理：万一炸死一片，先死的是离得最近的，观感更对
            if (Targets.Count > 1) SortByDistance();
        }

        private static void SortByDistance()
        {
            for (int i = 1; i < Targets.Count; i++)
            {
                int j = i;
                while (j > 0 && TargetDistanceSqr[j - 1] > TargetDistanceSqr[j])
                {
                    Swap(j - 1, j);
                    j--;
                }
            }
        }

        private static void Swap(int a, int b)
        {
            var collider = Targets[a];
            Targets[a] = Targets[b];
            Targets[b] = collider;
            float distance = TargetDistanceSqr[a];
            TargetDistanceSqr[a] = TargetDistanceSqr[b];
            TargetDistanceSqr[b] = distance;
        }

        private static bool TryApplyToTarget(BodyPartCollider bodyPart, Vector3 origin, float radius, Item weapon, string sourceId, Shot sourceShot)
        {
            try
            {
                if (bodyPart == null) return false;
                Player target = bodyPart.Player as Player;
                if (target == null) return false;

                Vector3 point = bodyPart.Center;
                Vector3 direction = point - origin;
                if (direction.sqrMagnitude <= 0.0001f) direction = Vector3.up;
                direction.Normalize();

                float distance = Vector3.Distance(origin, point);
                float falloff = Mathf.Clamp01(1f - distance / radius);

                try
                {
                    target.MovementContext?.DirectApplyMotion(direction * Mathf.Lerp(1.5f, 5.5f, falloff), 0.25f);
                }
                catch
                {
                    // 移动组件在某些状态（翻越、落地）会拒绝，推不动不影响伤害
                }

                try
                {
                    target.AIData?.BotOwner?.MovementPause(Mathf.Lerp(0.2f, 0.6f, falloff));
                }
                catch
                {
                }

                float damage = CalculateQuadraticFalloff(MaximumDamage, MinimumDamage, distance, radius);

                // DamageInfo 只有一个构造器 DamageInfo(EDamageType, Shot)，内部直接解引用 shot（shot.Ammo.TemplateId 等）。
                // 传 null 会在构造器里抛 NRE —— 这正是 0.1.23 之前「推得动但打不掉血」的原因：
                // 推离在构造 DamageInfo 之前就执行了，所以表现成「有位移、hit 恒 0」。
                if (sourceShot == null)
                {
                    BulletEffectRuntime.WarnOnce("shockwave:noshot",
                        "冲击弹缺少原弹引用，跳过伤害（推离仍生效）");
                    return false;
                }

                var damageInfo = new DamageInfo(EDamageType.Blunt, sourceShot)
                {
                    Damage = damage,
                    ArmorDamage = damage * 0.4f,
                    PenetrationPower = 0f,
                    Direction = direction,
                    HitPoint = point,
                    MasterOrigin = origin,
                    HitNormal = -direction,
                    Weapon = weapon,
                    FireIndex = 0,
                    HeavyBleedingDelta = 0f,
                    LightBleedingDelta = 0f,
                    SourceId = sourceId,
                    IsForwardHit = true,     // ApplyHit 内部：playerBridge != null && IsForwardHit 才真正 ApplyShot
                };
                var result = bodyPart.ApplyHit(damageInfo, ShotId.EMPTY_SHOT_ID);
                if (result == null)
                {
                    BulletEffectRuntime.WarnOnce("shockwave:nullhit",
                        "冲击弹 ApplyHit 返回 null（playerBridge 为空或 IsForwardHit=false）");
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                BulletEffectRuntime.WarnOnce("shockwave:target",
                    "冲击弹目标失败 " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        /// <summary>距离衰减：t=distance/radius，伤害 = max - (max-min)·t²（免费版同一公式）。</summary>
        internal static float CalculateQuadraticFalloff(float max, float min, float distance, float radius)
        {
            if (radius <= 0.0001f) return max;
            float t = Mathf.Clamp01(distance / radius);
            return max - (max - min) * t * t;
        }

        /// <summary>推开场景里的松散刚体（箱子、桶），玩家尸体与装备不动。</summary>
        private static void ApplyRigidbodyForce(Vector3 origin, float radius)
        {
            int count = Physics.OverlapSphereNonAlloc(origin, radius, Hits, ~0, QueryTriggerInteraction.Ignore);
            var pushed = new HashSet<Rigidbody>();
            for (int i = 0; i < count; i++)
            {
                var collider = Hits[i];
                var body = collider != null ? collider.attachedRigidbody : null;
                if (body == null || body.isKinematic || !pushed.Add(body)) continue;
                if (!CanApplyRigidbodyForce(collider)) continue;

                try
                {
                    body.AddExplosionForce(ExplosionForce, origin, radius, 0.6f, ForceMode.Impulse);
                }
                catch
                {
                }
            }
        }

        private static bool CanApplyRigidbodyForce(Collider collider)
        {
            var bodyPart = collider.GetComponentInParent<BodyPartCollider>();
            if (bodyPart == null || !(bodyPart.Player is Player player)) return true;

            return BulletEffectRuntime.GetRelation(player) == BulletEffectRuntime.TargetRelation.Enemy && IsAlive(player);
        }

        private static bool IsAlive(Player player)
        {
            var health = player != null ? player.HealthController : null;
            return health != null && health.IsAlive;
        }

        /// <summary>中间挡了墙就不算命中（免费版 IsOccluded 的简化版）。</summary>
        private static bool IsOccluded(Vector3 origin, Vector3 point, Player target)
        {
            Vector3 direction = point - origin;
            float distance = direction.magnitude;
            if (distance <= 0.05f) return false;

            Vector3 unit = direction / distance;
            Vector3 start = origin + unit * 0.06f;   // 命中点就在墙面上：不挪开会立刻打回这面墙，整片目标都被判成「被挡」
            RaycastHit hit;
            if (!Physics.Raycast(start, unit, out hit, Mathf.Max(0.01f, distance - 0.06f), ~0, QueryTriggerInteraction.Ignore))
            {
                return false;
            }

            var hitBodyPart = hit.collider != null ? hit.collider.GetComponentInParent<BodyPartCollider>() : null;
            return hitBodyPart == null || !ReferenceEquals(hitBodyPart.Player, target);
        }
    }
}
