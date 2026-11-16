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
        private static int _failed;
        private static string _lastError;

        public static int Applied => _applied;

        /// <summary>上一拍补满耐久的件数。</summary>
        public static int Repaired => _repaired;

        /// <summary>上一拍写入失败的件数（无可修复组件 / 写入抛异常）。</summary>
        public static int LastFailed => _failed;

        /// <summary>首条失败原因，写进日志方便定位是哪件装备。</summary>
        public static string LastError => _lastError;

        /// <summary>
        /// 上一次 Apply 为什么没写成。0.16 里退出战局后 Singleton&lt;GameWorld&gt; 还会残留一会儿，
        /// 所以「世界非空」不等于「在局内」——必须看 MainPlayer 在不在，否则面板会把
        /// 「还没进图」误报成「身上没有可强化的装备」。
        /// </summary>
        public enum ApplyStatus
        {
            Ok = 0,
            NoSettings = 1,
            NoWorld = 2,
            NoPlayer = 3,
            NoEquipment = 4,
        }

        public static ApplyStatus LastStatus { get; private set; }

        private static ApplyStatus _loggedStatus = ApplyStatus.Ok;
        private static int _pressCount;

        /// <summary>记录状态并只在变化时落一行日志——下次「点不动」直接看日志就够了。</summary>
        private static void SetStatus(ApplyStatus status, string detail)
        {
            LastStatus = status;

            try
            {
                if (status == ApplyStatus.Ok)
                {
                    MinEventLog.Info("enhance", "ok " + detail);
                }
                else
                {
                    MinEventLog.Warn("enhance", "skip " + status + " " + detail);
                }
            }
            catch
            {
            }

            if (status == _loggedStatus)
            {
                return;
            }

            _loggedStatus = status;

            try
            {
                if (status == ApplyStatus.Ok)
                {
                    SentinelMinPlugin.Log?.LogInfo("[Min] enhance-ok " + detail);
                }
                else
                {
                    SentinelMinPlugin.Log?.LogWarning("[Min] enhance-skip reason=" + status + " " + detail);
                }
            }
            catch
            {
            }
        }

        /// <summary>现在在不在战局里（有本机玩家才算）。不在局内时服务一行都不写。</summary>
        public static bool InRaidNow => MinGameState.LocalPlayer != null;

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

            ApplyInternal(settings, false);
        }

        /// <summary>把当前设置写到玩家身上所有武器、护甲、插板。</summary>
        public static int Apply(MinSettings settings)
        {
            return ApplyInternal(settings, true);
        }

        private static int ApplyInternal(MinSettings settings, bool manual)
        {
            int applied = 0;
            int repaired = 0;
            int failed = 0;
            string firstError = null;

            try
            {
                // 只有真按下才计数：Tick 每 2 秒也会进来一次，之前把它也算成「第 N 次按下」，
                // 玩家日志里 994 次「按下」其实全是自动 tick，误导过排查。
                if (manual)
                {
                    _pressCount++;
                    MinEventLog.Info("press", "第 " + _pressCount + " 次按下立即应用 · inRaid=" + InRaidNow);
                }

                if (settings == null)
                {
                    SetStatus(ApplyStatus.NoSettings, "settings=null");
                    _applied = 0;
                    return 0;
                }

                // 范围硬约束：只碰本机玩家自己的装备。
                // - GameWorld 为空（不在局内）直接不写，避免把驻留状态写到藏身处/仓库里
                // - IsAI / AIData 非空一律拒绝：保镖、Scav、PMC AI 的武器护甲永远不碰
                if (MinGameState.GameWorld == null)
                {
                    SetStatus(ApplyStatus.NoWorld, "GameWorld=null");
                    _applied = 0;
                    return 0;
                }

                Player player = MinGameState.LocalPlayer;
                if (player == null)
                {
                    SetStatus(ApplyStatus.NoPlayer, "player=null");
                    _applied = 0;
                    return 0;
                }

                // 只碰本机玩家：MainPlayer 或 IsYourPlayer 任一成立即可。
                // 注意：0.16 里本机玩家的 AIData 也可能非空，不能用 AIData 判「这是 AI」——
                // 之前就是这么写的，结果每一次点击都被判成 NoPlayer（min.log 里 player=AIData 刷了几十行）。
                bool ownPlayer = player.IsYourPlayer || MinGameState.GameWorld.MainPlayer == player;
                if (!ownPlayer)
                {
                    SetStatus(ApplyStatus.NoPlayer, "player=not-yours type=" + player.GetType().Name
                        + " ai=" + player.IsAI + " aidata=" + (player.AIData != null));
                    _applied = 0;
                    return 0;
                }

                var equipment = player.InventoryController?.Inventory?.Equipment;
                if (equipment == null)
                {
                    SetStatus(ApplyStatus.NoEquipment, "profile=" + player.ProfileId + " inventory=" +
                        (player.InventoryController == null ? "null" : (player.InventoryController.Inventory == null ? "ctrl.NoInventory" : "ok")));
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

                    // 每件单独兜住：BuffComponent.UpdateModifiers 内部直接读
                    // RepairableComponent.Durability（反编译里没有判空），插板这种没有可修复
                    // 组件的物品一写就抛空引用。以前这个异常冒到外层被静默吞掉、计数已经加过，
                    // 于是面板显示「已写入 N 件」而后半截根本没写进去。
                    try
                    {

                    // ① 耐久补满：直接写 RepairableComponent 的两个公开字段，
                    //    不经过原版修理算法，所以没有退化、不需要修理工具。
                    //
                    //    注意「上限也会被磨低」：每次修理都会把 MaxDurability 往下压
                    //    （Kora-Kulon 显示 103/121 就是这么来的），只写 Durability = MaxDurability
                    //    只能补到那个被压低的 121，永远到不了模板的 100%。所以先按
                    //    TemplateDurability 把上限拉回，再补满。
                    if ((isWeapon && settings.RepairWeapon) || (isArmor && settings.RepairArmor))
                    {
                        RepairableComponent repairable = item.GetItemComponent<RepairableComponent>();
                        if (repairable != null && repairable.MaxDurability > 0f)
                        {
                            bool changed = false;
                            float template = repairable.TemplateDurability;

                            if (template > 0f && repairable.MaxDurability < template - 0.01f)
                            {
                                repairable.MaxDurability = template;
                                changed = true;
                            }

                            if (repairable.Durability < repairable.MaxDurability - 0.01f)
                            {
                                repairable.Durability = repairable.MaxDurability;
                                changed = true;
                            }

                            if (changed) repaired++;
                        }
                    }

                    // ② 维修附魔
                    if (!settings.Enhance)
                    {
                        continue;
                    }

                    BuffComponent buff = item.GetItemComponent<BuffComponent>();

                    if (buff == null)
                    {
                        continue;
                    }

                    // 三态：null = 本件不参与本次计数（对应开关关着）。
                    // 否则「关掉某个附魔」会被误算成写入失败，面板凭空冒出「失败 N 件」。
                    bool? wrote;

                    if (isWeapon)
                    {
                        if (settings.Spread)
                        {
                            wrote = WriteBuff(item, buff, ERepairBuffType.WeaponSpread, rarity, value, settings.Forever);
                        }
                        else if (settings.Jam)
                        {
                            wrote = WriteBuff(item, buff, ERepairBuffType.MalfunctionProtections, rarity, value, settings.Forever);
                        }
                        else
                        {
                            wrote = null;
                        }
                    }
                    else
                    {
                        wrote = settings.Armor
                            ? WriteBuff(item, buff, ERepairBuffType.DamageReduction, rarity, value, settings.Forever)
                            : (bool?)null;
                    }

                    if (wrote == null)
                    {
                        continue;
                    }

                    if (wrote.Value)
                    {
                        applied++;
                    }
                    else
                    {
                        failed++;
                        firstError = firstError ?? (DescribeItem(item) + " 无可修复组件，已跳过");
                    }
                    }
                    catch (System.Exception ex)
                    {
                        failed++;
                        firstError = firstError ?? (DescribeItem(item) + ": " + ex.GetType().Name + " " + ex.Message);
                    }
                }
            }
            catch (System.Exception ex)
            {
                // 换枪、开箱时偶发空引用，下一拍重试即可。
                firstError = firstError ?? ("equipment: " + ex.GetType().Name + " " + ex.Message);
            }

            if (applied != _applied || failed != _failed || !string.Equals(firstError, _lastError))
            {
                _lastError = firstError;
                LogApplied(applied, failed, repaired, firstError, settings);
            }

            _applied = applied;
            _failed = failed;
            _repaired = repaired;

            SetStatus(ApplyStatus.Ok, "written=" + applied + " repaired=" + repaired + " failed=" + failed +
                " enhance=" + settings.Enhance + " repairWeapon=" + settings.RepairWeapon +
                " repairArmor=" + settings.RepairArmor);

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

        private static string DescribeItem(Item item)
        {
            try
            {
                return item == null ? "item=null" : (item.GetType().Name + "#" + item.Id);
            }
            catch
            {
                return "item=?";
            }
        }

        private static void LogApplied(int applied, int failed, int repaired, string error, MinSettings settings)
        {
            try
            {
                string grade = GradeLabels[Mathf.Clamp(settings == null ? 1 : settings.Grade, 0, GradeLabels.Length - 1)];

                if (failed > 0)
                {
                    SentinelMinPlugin.Log?.LogWarning("[Min] 维修强化 写入 " + applied + " 件，失败 " + failed +
                        " 件，补满 " + repaired + " 件 · 首条原因：" + error + " · 档位 " + grade);
                }
                else
                {
                    SentinelMinPlugin.Log?.LogInfo("[Min] 维修强化 写入 " + applied + " 件，补满 " + repaired +
                        " 件 · 档位 " + grade);
                }
            }
            catch
            {
            }
        }

        private static bool WriteBuff(
            Item item,
            BuffComponent buff,
            ERepairBuffType type,
            EBuffRarity rarity,
            float value,
            bool neverExpire)
        {
            float threshold = 0f;
            RepairableComponent repairable = item.GetItemComponent<RepairableComponent>();

            // 必须判空：BuffType 的 setter 会进 BuffComponent.UpdateModifiers，
            // 那里 GetItemComponent<RepairableComponent>() 之后直接 .Durability（反编译无判空）。
            // 0.16 的外层护甲（Armor）模板耐久/护甲等级都是 0，压根没有 RepairableComponent，
            // 一写就抛空引用，被外层 catch 吞掉后仍然显示「已写入 N 件」。
            if (repairable == null) return false;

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
                return true;
            }

            // 顺序要紧：先数值，最后写 BuffType —— 它的 setter 会调 UpdateModifiers 重建展示属性。
            buff.Value = value;
            buff.ThresholdDurability = threshold;
            buff.Rarity = rarity;
            buff.BuffType = type;
            return true;
        }
    }
}

