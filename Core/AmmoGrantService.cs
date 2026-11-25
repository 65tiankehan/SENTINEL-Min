using System;

namespace SentinelMin.Core
{
    /// <summary>
    /// 玩家页「弹药」：四种常用弹，`×1` = **120 发**（一「组」）。
    ///
    /// 一组的实际入包由引擎按 `StackMaxSize` 拆叠：堆叠上限 60 时 120 发会变成两叠，
    /// 这不是 bug，是游戏本身的规矩。四个 tpl 都核对过 items.json 的 `_name`。
    /// </summary>
    public static class AmmoGrantService
    {
        /// <summary>面板上一个「×1」代表的发数。</summary>
        public const int RoundsPerStep = 120;

        /// <summary>面板上的四种，顺序与 <c>MinSettings.AmmoCounts</c> 一一对应。</summary>
        public static readonly string[] Labels =
        {
            "5.45×39 BS",
            "5.56×45 M855A1",
            "7.62×39 BP",
            "9×19 AP 6.3",
        };

        private static readonly string[][] AliasKeys =
        {
            new[] { "5.45x39mm bs" },
            new[] { "5.56x45mm m855a1" },
            new[] { "7.62x39mm bp" },
            new[] { "9x19mm ap 6.3" },
        };

        private static readonly string[] FallbackTpl =
        {
            "56dff026d2720bb8668b4567", // patron_545x39_BS
            "54527ac44bdc2d36668b4567", // patron_556x45_M855A1
            "59e0d99486f7744a32234762", // patron_762x39_BP
            "5c925fa22e221601da359b7b", // patron_9x19_ap_63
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
                    UnitsPerStep = RoundsPerStep,
                };
            }

            return _rows;
        }

        /// <summary>按「组」发放弹药。返回是否至少放进了一叠。</summary>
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
            bool ok = ItemGrantEngine.Grant("ammo", Rows(), settings.AmmoCounts, log, out message, out granted);

            LastGranted = granted;
            if (ok) LastMessage = message;
            return ok;
        }
    }
}
