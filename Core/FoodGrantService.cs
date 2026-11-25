using System;

namespace SentinelMin.Core
{
    /// <summary>
    /// 玩家页「食品与饮水」：两瓶水 + 两样吃的，各 0~3 件。
    ///
    /// 与医疗/贵重共用 <see cref="ItemGrantEngine"/>。名字关键字只是加速，
    /// 真正的保证是兜底 tpl —— 四个 id 都在 `SPT_Data/database/templates/items.json`
    /// 里核对过（`_name` 见注释），模板缺失时引擎会记 `food-missing` 而不是崩。
    /// </summary>
    public static class FoodGrantService
    {
        /// <summary>面板上的四样，顺序与 <c>MinSettings.FoodCounts</c> 一一对应。</summary>
        public static readonly string[] Labels =
        {
            "瓶装水（0.6L）",
            "Aquamari 净水瓶",
            "军用干粮",
            "炖牛肉罐头",
        };

        /// <summary>名字关键字（小写，按顺序试）。</summary>
        private static readonly string[][] AliasKeys =
        {
            new[] { "bottled water" },
            new[] { "aquamari" },
            new[] { "army ration" },
            new[] { "beef stew" },
        };

        /// <summary>兜底 tpl（items.json 真实存在）。</summary>
        private static readonly string[] FallbackTpl =
        {
            "5448fee04bdc2dbc018b4567", // _name: Water bottle 0.6
            "5c0fa877d174af02a012e1cf", // _name: drink_aquamari
            "590c5d4b86f774784e1b9c45", // _name: item_food_ration
            "57347da92459774491567cf5", // _name: beefstew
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

        /// <summary>把数量 &gt;0 的食品各发一次。返回是否至少发了一件。</summary>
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
            bool ok = ItemGrantEngine.Grant("food", Rows(), settings.FoodCounts, log, out message, out granted);

            LastGranted = granted;
            if (ok) LastMessage = message;
            return ok;
        }
    }
}
