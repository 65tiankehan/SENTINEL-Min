namespace SentinelMin.UI
{
    /// <summary>
    /// 面板文案的唯一出口：每个字符串都在调用点同时给四种语言，语言只在这里分叉。
    ///
    /// 不做 key → 查表，是因为这个面板总共就几十条文案：打包成表要维护一份 key 清单，
    /// 改文案时得来回跳文件，反而更容易漏改；而 `T(中, EN, 日, RU)` 的形式让四种语言
    /// 挨在一起，哪条漏翻一眼就能看出来，也没有「key 拼错就静默显示空串」这种坑。
    /// 日/俄可以留 <c>null</c>，缺省回落到英文，保证半成品不会出现空标签。
    ///
    /// 语言取值：0 = 简体中文，1 = English，2 = 日本語，3 = Русский
    /// （存进 `SENTINEL-Min.json` 的 <c>Lang</c>，跟随面板一起切换，重进游戏保持）。
    /// </summary>
    internal static class MinText
    {
        /// <summary>与 <c>Core.MinSettings.Lang</c> 同步，每帧由面板写入。</summary>
        public static int Lang;

        /// <summary>语言总数（设置页的语言行按这个数铺分段）。</summary>
        public const int LanguageCount = 4;

        /// <summary>语言自身的名字：任何界面语言下都显示各自母语，方便看不懂当前语言的人找回来。</summary>
        public static readonly string[] LanguageNames = { "中文", "English", "日本語", "Русский" };

        /// <summary>选一条文案；日/俄缺省时回落英文。</summary>
        public static string T(string zh, string en, string ja = null, string ru = null)
        {
            switch (Lang)
            {
                case 1: return en;
                case 2: return ja ?? en;
                case 3: return ru ?? en;
                default: return zh;
            }
        }

        /// <summary>副标题（`SPT 4.1.6 · 本地 PvE` / `· Local PvE` / `· ローカル PvE` / `· Локальный PvE`）。</summary>
        public static string Meta()
        {
            return "SPT " + Shared.BuildInfo.SptVersion +
                   T(" · 本地 PvE", " · Local PvE", " · ローカル PvE", " · Локальный PvE");
        }

        /// <summary>页签标题，顺序与 <c>MinPanel</c> 的 tab 下标一致。</summary>
        public static string[] Tabs()
        {
            switch (Lang)
            {
                case 1: return new[] { "Bodyguard", "Items", "Repair", "Settings" };
                case 2: return new[] { "ボディガード", "アイテム", "修理", "設定" };
                case 3: return new[] { "Отряд", "Предметы", "Ремонт", "Настройки" };
                default: return new[] { "保镖", "玩家", "维修", "设置" };
            }
        }

        /// <summary>「N / M 已就位」这类计数行。</summary>
        public static string Ready(int have, int want)
        {
            switch (Lang)
            {
                case 1: return have + " / " + want + " in position";
                case 2: return have + " / " + want + " 配置完了";
                case 3: return have + " / " + want + " на месте";
                default: return have + " / " + want + " 已就位";
            }
        }
    }
}
