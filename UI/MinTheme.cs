using UnityEngine;

namespace SentinelMin.UI
{
    /// <summary>
    /// iOS 26 暗色 token（取值与设计稿 `docs/design/panel-dark-board-v5.html` 一致）。
    /// 只放常量，不做逻辑。
    /// </summary>
    internal static class MinTheme
    {
        // ── 字体 ────────────────────────────────────────────────
        public static readonly string[] FontCandidates =
        {
            "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI", "PingFang SC", "Noto Sans CJK SC", "Arial"
        };

        // ── 尺寸 ────────────────────────────────────────────────
        public const float PanelWidth = 392f;
        public const float PanelMargin = 24f;
        public const float PanelRadius = 30f;
        public const float CardRadius = 22f;
        public const float RowRadius = 14f;
        public const float PadPanel = 14f;
        public const float PadRow = 14f;
        public const float RowHeight = 58f;
        public const float ActionHeight = 56f;
        public const float SegHeight = 34f;
        public const float SwitchWidth = 46f;
        public const float SwitchHeight = 28f;

        // ── 背景 / 文字 ─────────────────────────────────────────
        public static readonly Color PanelBg = new Color32(28, 28, 30, 249);
        public static readonly Color PanelBorder = new Color(1f, 1f, 1f, 0.10f);
        public static readonly Color CardBg = new Color32(44, 44, 46, 214);
        public static readonly Color CardBorder = new Color(1f, 1f, 1f, 0.06f);
        public static readonly Color Separator = new Color(84f / 255f, 84f / 255f, 88f / 255f, 0.65f);

        public static readonly Color LabelPrimary = Color.white;
        public static readonly Color LabelSecondary = new Color(235f / 255f, 235f / 255f, 245f / 255f, 0.60f);
        public static readonly Color LabelTertiary = new Color(235f / 255f, 235f / 255f, 245f / 255f, 0.30f);

        // ── 填充 ────────────────────────────────────────────────
        public static readonly Color FillPrimary = new Color(120f / 255f, 120f / 255f, 128f / 255f, 0.36f);
        public static readonly Color FillSecondary = new Color(120f / 255f, 120f / 255f, 128f / 255f, 0.32f);
        public static readonly Color FillTertiary = new Color(118f / 255f, 118f / 255f, 128f / 255f, 0.24f);

        /// <summary>
        /// 分段控件「选中」块。半透明 FillPrimary 叠在半透明轨道上，边缘会透出两层叠加的接缝，
        /// 看起来像「选中的方块带一圈竖线边框」——所以选中态用**不透明**色，且左右贴边不留缝。
        /// </summary>
        public static readonly Color FillSelected = new Color(74f / 255f, 74f / 255f, 78f / 255f, 1f);

        // ── 系统色（只用于状态）──────────────────────────────────
        public static readonly Color Green = new Color32(48, 209, 88, 255);
        public static readonly Color Blue = new Color32(10, 132, 255, 255);
        public static readonly Color BlueTop = new Color32(24, 145, 255, 255);
        public static readonly Color Red = new Color32(255, 69, 58, 255);
        public static readonly Color Orange = new Color32(255, 159, 10, 255);
        public static readonly Color Indigo = new Color32(94, 92, 230, 255);
        public static readonly Color Cyan = new Color32(100, 210, 255, 255);
        public static readonly Color Brown = new Color32(172, 142, 104, 255);

        public static Color Alpha(Color color, float alpha)
        {
            return new Color(color.r, color.g, color.b, color.a * alpha);
        }

        /// <summary>行图标底色：系统色 + 0.16 透明度。</summary>
        public static Color Chip(Color color)
        {
            return new Color(color.r, color.g, color.b, 0.16f);
        }
    }
}

