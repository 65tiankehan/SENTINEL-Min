using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace SentinelMin.Core
{
    /// <summary>
    /// 维修强化（原版 Repair Enhancement，玩家俗称「维修附魔」）。
    ///
    /// 原版是「修枪/修甲时有概率触发」，触发后给物品挂一个 <see cref="BuffComponent"/>，
    /// 真正生效的只有三项：WeaponSpread / MalfunctionProtections / DamageReduction。
    /// 另外三个枚举（WeaponDamage / ArmorEfficiency / DurabilityImprovement）在
    /// <c>BuffComponent.UpdateModifiers</c> 里没有分支，写了只显示不加成，所以不提供。
    ///
    /// MIN 跳过修理工具和概率，直接把 buff 写到身上已装备的武器与护甲，每 2 秒补写一次，
    /// 换枪换甲也能吃到。
    /// </summary>
    public static class RepairEnhanceService
    {
        /// <summary>档位：显示值 = (1 - Value) × 100%，与游戏内 tooltip 一致。</summary>
        public static readonly string[] GradeLabels = { "普通 8%", "精良 12%", "极致 15%" };

        private static readonly float[] GradeValues = { 0.92f, 0.88f, 0.85f };

        private static readonly EBuffRarity[] GradeRarity =
        {
            EBuffRarity.Common,
            EBuffRarity.Common,
            EBuffRarity.Rare,
        };

        private static float _nextApply;
        private static string _loggedScopeProfile;
        private static int _applied;
        private static int _repaired;

        public static int Applied => _applied;

        /// <summary>上一拍补满耐久的件数。</summary>
        public static int Repaired => _repaired;

        public static string SummaryText(bool enabled)
        {
            if (!enabled) return "已关闭";
            return "已强化 " + _applied + " 件 · " +
                   GradeLabels[Mathf.Clamp(MinSettings.Current?.Grade ?? 1, 0, GradeLabels.Length - 1)];
        }

        public static void ResetRaidState()
        {
            _nextApply = 0f;
            _applied = 0;
        }

        /// <summary>由插件每帧调用；自己按 2 秒节流。</summary>
        public static void Tick(MinSettings settings)
        {
            if (settings == null) return;
            if (!settings.Enhance && !settings.RepairWeapon && !settings.RepairArmor) return;

            float now = Time.time;
            if (now < _nextApply) return;
            _nextApply = now + 2f;

            Apply(settings);
        }

        /// <summary>把当前设置写到玩家身上所有武器、护甲、插板。</summary>
        public static int Apply(MinSettings settings)
        {
            int applied = 0;
            int repaired = 0;

            try
            {
                if (settings == null)
                {
                    _applied = 0;
                    return 0;
                }

                // 范围硬约束：只碰本机玩家自己的装备。
                // - GameWorld 为空（不在局内）直接不写，避免把驻留状态写到藏身处/仓库里
                // - IsAI / AIData 非空一律拒绝：保镖、Scav、PMC AI 的武器护甲永远不碰
                if (MinGameState.GameWorld == null)
                {
                    _applied = 0;
                    return 0;
                }

                Player player = MinGameState.LocalPlayer;
                if (player == null || player.IsAI || player.AIData != null)
                {
                    _applied = 0;
                    return 0;
                }

                var equipment = player.InventoryController?.Inventory?.Equipment;
                if (equipment == null)
                {
                    _applied = 0;
                    return 0;
                }

                if (_loggedScopeProfile != player.ProfileId)
                {
                    _loggedScopeProfile = player.ProfileId;
                    SentinelMinPlugin.Log?.LogInfo("[Min] enhance-scope profile=" + player.ProfileId +
                                " isAi=" + player.IsAI + " (只写本机玩家装备)");
                }

                int grade = Mathf.Clamp(settings.Grade, 0, GradeValues.Length - 1);
                float value = GradeValues[grade];
                EBuffRarity rarity = GradeRarity[grade];

                foreach (Item item in equipment.GetAllItems())
                {
                    bool isWeapon = item is Weapon;
                    bool isArmor = item is Armor || item is ArmorPlate;
                    if (!isWeapon && !isArmor) continue;

                    // ① 耐久补满：直接写 RepairableComponent 的两个公开字段，
                    //    不经过原版修理算法，所以没有退化、不需要修理工具。
                    if ((isWeapon && settings.RepairWeapon) || (isArmor && settings.RepairArmor))
                    {
                        RepairableComponent repairable = item.GetItemComponent<RepairableComponent>();
                        if (repairable != null &&
                            repairable.MaxDurability > 0f &&
                            repairable.Durability < repairable.MaxDurability - 0.01f)
                        {
                            repairable.Durability = repairable.MaxDurability;
                            repaired++;
                        }
                    }

                    // ② 维修附魔
                    if (!settings.Enhance) continue;

                    BuffComponent buff = item.GetItemComponent<BuffComponent>();
                    if (buff == null) continue;

                    if (isWeapon)
                    {
                        if (settings.Spread)
                        {
                            WriteBuff(item, buff, ERepairBuffType.WeaponSpread, rarity, value, settings.Forever);
                            applied++;
                        }
                        else if (settings.Jam)
                        {
                            WriteBuff(item, buff, ERepairBuffType.MalfunctionProtections, rarity, value, settings.Forever);
                            applied++;
                        }
                    }
                    else if (settings.Armor)
                    {
                        WriteBuff(item, buff, ERepairBuffType.DamageReduction, rarity, value, settings.Forever);
                        applied++;
                    }
                }
            }
            catch
            {
                // 换枪、开箱时偶发空引用，下一拍重试即可。
            }

            _applied = applied;
            _repaired = repaired;
            return applied;
        }

        /// <summary>清除身上所有维修强化（含原版修出来的）。</summary>
        public static int Clear()
        {
            int cleared = 0;

            try
            {
                if (MinGameState.GameWorld == null) return 0;

                Player player = MinGameState.LocalPlayer;
                if (player == null || player.IsAI || player.AIData != null) return 0;

                var equipment = player.InventoryController?.Inventory?.Equipment;
                if (equipment == null) return 0;

                foreach (Item item in equipment.GetAllItems())
                {
                    BuffComponent buff = item.GetItemComponent<BuffComponent>();
                    if (buff == null || !buff.IsActive) continue;

                    buff.DisableComponent();
                    cleared++;
                }
            }
            catch
            {
            }

            _applied = 0;
            return cleared;
        }

        private static void WriteBuff(
            Item item,
            BuffComponent buff,
            ERepairBuffType type,
            EBuffRarity rarity,
            float value,
            bool neverExpire)
        {
            float threshold = 0f;
            RepairableComponent repairable = item.GetItemComponent<RepairableComponent>();

            if (!neverExpire && repairable != null)
            {
                float template = repairable.TemplateDurability;
                if (template > 0f)
                {
                    threshold = Mathf.Max(repairable.Durability - template * 0.2f, 1f);
                }
            }

            // 值没变就别重写：每次赋值都会 ResetEnhancedAttribute + 重建 ItemAttribute。
            if (buff.IsActive &&
                buff.BuffType == type &&
                buff.Rarity == rarity &&
                Mathf.Abs((float)buff.Value - value) < 0.0001f &&
                Mathf.Abs((float)buff.ThresholdDurability - threshold) < 0.5f)
            {
                return;
            }

            // 顺序要紧：先数值，最后写 BuffType —— 它的 setter 会调 UpdateModifiers 重建展示属性。
            buff.Value = value;
            buff.ThresholdDurability = threshold;
            buff.Rarity = rarity;
            buff.BuffType = type;
        }
    }
}

