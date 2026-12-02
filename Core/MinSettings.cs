using System;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace SentinelMin.Core
{
    /// <summary>
    /// MIN 的设置持久化（`BepInEx\config\SENTINEL-Min.json`）。
    ///
    /// 只用 Newtonsoft（EFT 自带），不额外引入依赖；读写全程 try/catch，
    /// 配置损坏时回落到默认值并继续工作，绝不因为一个 JSON 让 mod 起不来。
    /// </summary>
    public sealed class MinSettings
    {
        // 保镖
        public bool AutoSpawn = true;
        public bool AutoFire = true;
        /// <summary>面板音效开关（iOS 26 口径的轻点击声）。</summary>
        public bool Sound = true;

        public bool SelfHeal = true;
        public int TeamSize = 3;            // 真实人数 1..3（面板左侧 3 人、中间 2 人、右侧 1 人）

        // 玩家：医疗六样，每样 1~3 个
        public int[] MedCounts = { 2, 1, 2, 1, 2, 1 };

        /// <summary>玩家页「贵重物品」四样：比特币 / 显卡 / 劳力士 / LEDX，各 0~3。</summary>
        public int[] ValuableCounts = { 1, 1, 1, 1 };

        /// <summary>玩家页「食品与饮水」四样：瓶装水 / Aquamari / 军用干粮 / 炖牛肉罐头。</summary>
        public int[] FoodCounts = { 1, 1, 1, 1 };

        /// <summary>玩家页「弹药」四样：5.45 BS / 5.56 M855A1 / 7.62 BP / 9x19 AP，一步 = 120 发。</summary>
        public int[] AmmoCounts = { 1, 1, 1, 1 };

        /// <summary>玩家页「手雷」四样：F-1 / M67 / VOG-25 / RDG-2B。</summary>
        public int[] GrenadeCounts = { 1, 1, 1, 1 };

        /// <summary>玩家页当前子页签：0 医疗，1 食品，2 弹药，3 手雷，4 贵重。</summary>
        public int ItemTab;

        /// <summary>
        /// 子弹模式：0 普通、1 冲击、2 吸血（见 <see cref="Features.BulletMode"/>）。
        /// 存 int 而不是枚举，是为了老配置文件缺字段时能安全落到 0。
        /// </summary>
        public int BulletMode;

        // 维修
        public bool Enhance = true;
        public bool Spread = true;
        public bool Jam;
        public bool Armor = true;
        public bool Forever = true;
        public int Grade = 1;

        /// <summary>维修：把身上武器的耐久直接补到满。</summary>
        public bool RepairWeapon = true;

        /// <summary>维修：把身上护甲/插板的耐久直接补到满。</summary>
        public bool RepairArmor = true;

        // 界面
        public int Tab;

        /// <summary>面板语言：0 = 简体中文，1 = English，2 = 日本語，3 = Русский。</summary>
        public int Lang;

        /// <summary>写 UI 诊断日志（点击未命中、页签切换等），排查「点不动」时才需要。</summary>
        public bool Diagnostics;

        /// <summary>当前这份设置（全局只有一份，服务类要读档位时用）。</summary>
        [JsonIgnore] public static MinSettings Current { get; private set; }

        [JsonIgnore] public string FilePath => ResolvePath();

        private static string ResolvePath()
        {
            try
            {
                return Path.Combine(Application.dataPath, "..", "BepInEx", "config", "SENTINEL-Min.json");
            }
            catch
            {
                return "SENTINEL-Min.json";
            }
        }

        public static MinSettings Load()
        {
            try
            {
                string path = ResolvePath();
                if (File.Exists(path))
                {
                    var loaded = JsonConvert.DeserializeObject<MinSettings>(File.ReadAllText(path));
                    if (loaded != null)
                    {
                        Current = loaded.Normalize();
                        return Current;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[MIN] 设置读取失败，用默认值: " + ex.Message);
            }
            Current = new MinSettings();
            return Current;
        }

        public void Save()
        {
            try
            {
                string path = ResolvePath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, JsonConvert.SerializeObject(this, Formatting.Indented));
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[MIN] 设置保存失败: " + ex.Message);
            }
        }

        private MinSettings Normalize()
        {
            if (MedCounts == null || MedCounts.Length != 6) MedCounts = new[] { 2, 1, 2, 1, 2, 1 };
            if (ValuableCounts == null || ValuableCounts.Length != 4) ValuableCounts = new[] { 1, 1, 1, 1 };
            if (FoodCounts == null || FoodCounts.Length != 4) FoodCounts = new[] { 1, 1, 1, 1 };
            if (AmmoCounts == null || AmmoCounts.Length != 4) AmmoCounts = new[] { 1, 1, 1, 1 };
            if (GrenadeCounts == null || GrenadeCounts.Length != 4) GrenadeCounts = new[] { 1, 1, 1, 1 };
            for (int i = 0; i < MedCounts.Length; i++) MedCounts[i] = Mathf.Clamp(MedCounts[i], 0, 3);
            for (int i = 0; i < ValuableCounts.Length; i++) ValuableCounts[i] = Mathf.Clamp(ValuableCounts[i], 0, 3);
            for (int i = 0; i < FoodCounts.Length; i++) FoodCounts[i] = Mathf.Clamp(FoodCounts[i], 0, 3);
            for (int i = 0; i < AmmoCounts.Length; i++) AmmoCounts[i] = Mathf.Clamp(AmmoCounts[i], 0, 3);
            for (int i = 0; i < GrenadeCounts.Length; i++) GrenadeCounts[i] = Mathf.Clamp(GrenadeCounts[i], 0, 3);
            ItemTab = Mathf.Clamp(ItemTab, 0, 4);
            BulletMode = Mathf.Clamp(BulletMode, 0, 2); // 0 普通 / 1 冲击 / 2 吸血
            if (TeamSize < 1 || TeamSize > 3) TeamSize = 3;
            Grade = Mathf.Clamp(Grade, 0, 2);
            Tab = Mathf.Clamp(Tab, 0, 3);
            // 0 中文 / 1 English / 2 日本語 / 3 Русский（Core 不反向依赖 UI，所以这里写字面量）
            Lang = Mathf.Clamp(Lang, 0, 3);
            return this;
        }

        /// <summary>把当前状态压成一行，用于判断"有没有变"（变了才落盘）。</summary>
        public string Snapshot()
        {
            return string.Concat(
                AutoSpawn ? "1" : "0", AutoFire ? "1" : "0", SelfHeal ? "1" : "0", Sound ? "1" : "0",
                "|", TeamSize, "|",
                MedCounts[0], MedCounts[1], MedCounts[2], MedCounts[3], MedCounts[4], MedCounts[5], "|",
                ValuableCounts[0], ValuableCounts[1], ValuableCounts[2], ValuableCounts[3], "|",
                FoodCounts[0], FoodCounts[1], FoodCounts[2], FoodCounts[3], "|",
                AmmoCounts[0], AmmoCounts[1], AmmoCounts[2], AmmoCounts[3], "|",
                GrenadeCounts[0], GrenadeCounts[1], GrenadeCounts[2], GrenadeCounts[3], "|", ItemTab, "|",
                BulletMode, "|",
                Enhance ? "1" : "0", Spread ? "1" : "0", Jam ? "1" : "0", Armor ? "1" : "0",
                Forever ? "1" : "0", RepairWeapon ? "1" : "0", RepairArmor ? "1" : "0", "|", Grade, "|", Tab,
                "|", Lang, Diagnostics ? "1" : "0");
        }
    }
}





