using System.Collections.Generic;
using EFT;
using EFT.HealthSystem;
using UnityEngine;

namespace SentinelMin.Features
{
    /// <summary>
    /// 吸血弹：每发有效命中按「缺得最多的部位先补」分配回复量，总量封顶。
    ///
    /// 语义照 SPT 免费版 SENTINEL（`VampiricHealRules.Allocate` + `VampiricHealService.Heal`）：
    ///   · 只补人体七个部位（不含 Common，Common 是聚合值，直接改会与部位不一致）；
    ///   · 优先补「缺失比例最大」的部位，平手时按固定顺序，避免总在补血最满的那个；
    ///   · 满血时返回 0，调用方据此判定「不触发」。
    /// </summary>
    internal static class VampiricHealService
    {
        /// <summary>固定顺序：躯干优先（活下来的概率最高），其次四肢。</summary>
        private static readonly EBodyPart[] Parts =
        {
            EBodyPart.Chest,
            EBodyPart.Head,
            EBodyPart.Stomach,
            EBodyPart.LeftArm,
            EBodyPart.RightArm,
            EBodyPart.LeftLeg,
            EBodyPart.RightLeg,
        };

        private struct Pool
        {
            public EBodyPart Part;
            public float Current;
            public float Maximum;
            public float Missing;
            public float MissingRatio;
        }

        private static readonly List<Pool> Pools = new List<Pool>(7);
        private static readonly List<Pool> Ordered = new List<Pool>(7);

        /// <summary>补血，返回**实际**补进去的总量（可能小于 cap，因为满血/部位已满）。</summary>
        internal static float Heal(Player local, float maximumTotal)
        {
            if (local == null || maximumTotal <= 0f) return 0f;

            var health = local.ActiveHealthController;
            if (health == null) return 0f;

            float commonBefore;
            if (!BulletEffectRuntime.TryGetCommonHealth(local, out commonBefore)) commonBefore = 0f;

            CollectPools(health);
            if (Ordered.Count == 0) return 0f;

            float remaining = maximumTotal;
            for (int i = 0; i < Ordered.Count && remaining > 0.01f; i++)
            {
                Pool pool = Ordered[i];
                if (pool.Missing <= 0.01f) continue;

                float amount = Mathf.Min(pool.Missing, remaining);
                try
                {
                    health.Heal(pool.Part, amount);
                    remaining -= amount;
                }
                catch
                {
                    // 单个部位失败（部位已移除 / 控制器状态异常）不影响其它部位
                }
            }

            float commonAfter;
            if (!BulletEffectRuntime.TryGetCommonHealth(local, out commonAfter)) return 0f;

            float healed = commonAfter - commonBefore;
            return healed > 0f ? healed : 0f;
        }

        private static void CollectPools(object controller)
        {
            Pools.Clear();
            Ordered.Clear();

            var health = controller as ActiveHealthController;
            if (health == null) return;

            for (int i = 0; i < Parts.Length; i++)
            {
                EBodyPart part = Parts[i];
                try
                {
                    var value = health.GetBodyPartHealth(part, false);
                    float current = value.Current;
                    float maximum = value.Maximum;
                    float missing = maximum - current;
                    if (missing <= 0.01f) continue;

                    Pools.Add(new Pool
                    {
                        Part = part,
                        Current = current,
                        Maximum = maximum,
                        Missing = missing,
                        MissingRatio = maximum > 0.01f ? missing / maximum : 0f,
                    });
                }
                catch
                {
                    // 部位不存在（某些 bot 缺部位）直接跳过
                }
            }

            // 缺失比例降序；平手时按 Parts 里的固定顺序（List.Sort 不稳定，用索引兜底）
            Ordered.AddRange(Pools);
            Ordered.Sort((a, b) =>
            {
                int byRatio = b.MissingRatio.CompareTo(a.MissingRatio);
                if (byRatio != 0) return byRatio;
                return IndexOf(a.Part).CompareTo(IndexOf(b.Part));
            });
        }

        private static int IndexOf(EBodyPart part)
        {
            for (int i = 0; i < Parts.Length; i++)
            {
                if (Parts[i] == part) return i;
            }
            return int.MaxValue;
        }
    }
}
