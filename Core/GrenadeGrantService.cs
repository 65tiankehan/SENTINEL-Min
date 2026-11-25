using System;

namespace SentinelMin.Core
{
    /// <summary>
    /// 玩家页「手雷」：F-1 / M67 / VOG-25 / RDG-2B，各 0~3 颗。
    ///
    /// 手雷是不可堆叠物（StackMaxSize = 1），所以 `×3` 会得到三个独立物品，
    /// 引擎的 `BuildBatch` 不受影响。四个 tpl 均核对过 items.json 的 `_name`。
    /// </summary>
    public static class GrenadeGrantService
    {
        /// <summary>面板上的四种，顺序与 <c>MinSettings.GrenadeCounts</c> 一一对应。</summary>
        public static readonly string[] Labels =
        {
            "F-1 手雷",
            "M67 手雷",
            "VOG-25",
            "RDG-2B 烟雾弹",
        };

        private static readonly string[][] AliasKeys =
        {
            new[] { "f-1 hand grenade", "f-1 grenade" },
            new[] { "m67 hand grenade", "m67 grenade" },
            new[] { "vog-25", "vog 25" },
            new[] { "rdg-2b" },
        };

        private static readonly string[] FallbackTpl =
        {
            "5710c24ad2720bc3458b45a3", // weapon_grenade_f1
            "58d3db5386f77426186285a0", // weapon_grenade_m67
            "5e340dcdcb6d5863cc5e5efb", // weapon_grenade_chattabka_vog25
            "5a2a57cfc4a2826c6e06d44a", // weapon_grenade_rdg2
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
                    UnitsPerStep = 1,
                };
            }

            return _rows;
        }

        /// <summary>把数量 &gt;0 的手雷各发一次。返回是否至少发了一颗。</summary>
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
            bool ok = ItemGrantEngine.Grant("nade", Rows(), settings.GrenadeCounts, log, out message, out granted);

            LastGranted = granted;
            if (ok) LastMessage = message;
            return ok;
        }
    }
}
