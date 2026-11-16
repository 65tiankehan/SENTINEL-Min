using System;

namespace SentinelMin.Core
{
    /// <summary>
    /// 玩家页「贵重物品」：四样硬通货，各 0~3 件。
    ///
    /// 与医疗那组共用 <see cref="ItemGrantEngine"/>，链路完全一样，
    /// 只是模板来源不同：名字关键字优先，兜底 id 取自
    /// `SPT_Data/database/locales/global/en.json` 里对应的 "&lt;tpl&gt; Name"。
    /// </summary>
    public static class ValuableGrantService
    {
        /// <summary>面板上的四样，顺序与 <c>MinSettings.ValuableCounts</c> 一一对应。</summary>
        public static readonly string[] Labels =
        {
            "实体比特币",
            "显卡",
            "劳力士（金表）",
            "LEDX 皮肤透照仪",
        };

        /// <summary>名字关键字（按顺序试）。显卡要避开「Package of graphics cards」这种打包件，
        /// 靠「命中多个取名字最短」的规则选到单张卡；LEDX 同理避开 (US Version)。</summary>
        private static readonly string[][] AliasKeys =
        {
            new[] { "physical bitcoin", "0.2btc" },
            new[] { "graphics card" },
            new[] { "roler submariner", "roler" },
            new[] { "ledx skin" },
        };

        /// <summary>名字搜不到时的兜底 tpl（items.json 里真实存在，已逐个核对）。</summary>
        private static readonly string[] FallbackTpl =
        {
            "59faff1d86f7746c51718c9c", // Physical Bitcoin（0.2BTC）
            "57347ca924597744596b4e71", // Graphics card
            "59faf7ca86f7740dbe19f6c2", // Roler Submariner gold wrist watch
            "5c0530ee86f774697952d952", // LEDX Skin Transilluminator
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

        /// <summary>把数量 &gt;0 的贵重物品各发一次。返回是否至少发了一件。</summary>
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
            bool ok = ItemGrantEngine.Grant("val", Rows(), settings.ValuableCounts, log, out message, out granted);

            LastGranted = granted;
            if (ok) LastMessage = message;
            return ok;
        }
    }
}
