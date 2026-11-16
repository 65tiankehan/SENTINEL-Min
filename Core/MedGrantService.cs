using System;

namespace SentinelMin.Core
{
    /// <summary>
    /// 玩家页「发放到背包」的医疗那组：六样固定医疗，各 0~3 件。
    ///
    /// 造物品 / 落格 / 预载这套链路在 <see cref="ItemGrantEngine"/> 里，
    /// 这里只负责「发哪六样」与对外状态。
    /// </summary>
    public static class MedGrantService
    {
        /// <summary>面板上的六样，顺序与 <c>MinSettings.MedCounts</c> 一一对应。</summary>
        public static readonly string[] Labels =
        {
            "IFAK 急救包",
            "Grizzly 手术包",
            "Propital 注射器",
            "肾上腺素",
            "夹板（骨折）",
            "MULE 注射器（负重）",
        };

        /// <summary>
        /// 每样医疗的候选关键字（按顺序试）。MULE 的展示名是「M.U.L.E.」，搜 mule 搜不到，
        /// 所以补了内部名 3-(b-tg)。
        /// </summary>
        private static readonly string[][] AliasKeys =
        {
            new[] { "ifak" },
            new[] { "grizzly" },
            new[] { "propital" },
            new[] { "adrenaline" },
            new[] { "splint" },
            new[] { "m.u.l.e", "mule", "b-tg" },
        };

        /// <summary>名字搜不到时的兜底 tpl（取自 SPT_Data/database/templates/items.json 的 _id）。</summary>
        private static readonly string[] FallbackTpl =
        {
            "590c678286f77426c9660122", // item_meds_medkit_ifak
            "590c657e86f77412b013051d", // AMK_Grizzly
            "5c0e530286f7747fa1419862", // Propital
            "5c10c8fd86f7743d7d706df3", // Adrenaline
            "5af0454c86f7746bf20992e8", // item_meds_alusplint
            "5ed515c8d380ab312177c0fa", // 3-(b-TG) = MULE
        };

        private static GrantRow[] _rows;

        public static string LastMessage { get; private set; } = "";
        public static int LastGranted { get; private set; }

        public static void ResetRaidState()
        {
            LastMessage = "";
            LastGranted = 0;
        }

        private static GrantRow[] Rows()
        {
            if (_rows != null) return _rows;

            _rows = new GrantRow[Labels.Length];
            for (int i = 0; i < Labels.Length; i++)
            {
                _rows[i] = new GrantRow
                {
                    Label = Labels[i],
                    Aliases = AliasKeys[i],
                    FallbackTpl = FallbackTpl[i],
                };
            }

            return _rows;
        }

        /// <summary>把六样里数量 &gt;0 的全部发一次。返回受理结果文字。</summary>
        public static bool Grant(MinSettings settings, Action<string> log, out string message)
        {
            message = null;
            LastGranted = 0;

            if (settings == null)
            {
                message = "设置未加载";
                return false;
            }

            int granted;
            bool ok = ItemGrantEngine.Grant("med", Rows(), settings.MedCounts, log, out message, out granted);

            LastGranted = granted;
            if (ok) LastMessage = message;
            return ok;
        }
    }
}
