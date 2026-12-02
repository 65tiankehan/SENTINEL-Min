using UnityEngine;

namespace SentinelMin.UI
{
    /// <summary>
    /// IMGUI 绘制原语：圆角矩形（九宫格）、文本、开关、分段控件、按钮。
    /// 全部直接画，不依赖 EFT 的 uGUI / TMP，保证在任意界面状态下都能显示。
    /// </summary>
    internal static class MinDraw
    {
        private const int TexSize = 64;
        private const int TexRadius = 22;
        private const float CornerFraction = (float)TexRadius / TexSize;

        private static Texture2D _round;
        private static GUIStyle _style;

        public static bool Ready { get; private set; }

        /// <summary>
        /// 当前 GUI.matrix 的缩放系数 —— 只用于画，**不参与命中换算**。
        /// 事实：Unity 处理事件时已用 GUI.matrix 的逆矩阵把 Event.current.mousePosition 变换过一遍，
        /// 它本身就在「虚拟坐标」里。0.1.18 及以前这里又除了一次 Scale，等于换算了两次：
        /// 2560×1440（scale=1.33）下点面板 x≈2186 → 事件报 1640（=2186/1.33，正落在面板 1504..1908 内），
        /// 再除一次变 1233 → 跑到面板左侧，点击全部落空；1080p 下 scale=1 恰好掩盖了这个 bug。
        /// 保留字段是给诊断日志和「非 1 倍缩放」自检用，命中路径不许再读它。
        /// </summary>
        public static float Scale = 1f;

        /// <summary>
        /// 当前滚动视图左上角的虚拟坐标。内容在 ScrollView 里是按「内容坐标」画的，
        /// 而 Event.current.mousePosition 是虚拟坐标，必须减视图原点、加滚动量才对得上。
        /// 不在滚动区时为 (0,0)。
        /// </summary>
        public static Vector2 ViewOrigin;

        /// <summary>当前滚动视图的滚动量（像素，虚拟坐标）。</summary>
        public static Vector2 ViewScroll;

        /// <summary>本帧的 MouseDown 是否被某个控件吃掉了（用于诊断「点了没反应」）。</summary>
        public static bool HitSomething;

        private static Vector2 Mouse
        {
            get
            {
                // 不要再除 Scale：事件坐标来自 Unity 已按 GUI.matrix 反算过的虚拟坐标系。
                Vector2 p = Event.current != null ? Event.current.mousePosition : Vector2.zero;
                return p - ViewOrigin + ViewScroll;
            }
        }

        public static void Init()
        {
            if (Ready) return;
            _round = BuildRounded(TexSize, TexRadius);

            Font font = null;
            try { font = Font.CreateDynamicFontFromOSFont(MinTheme.FontCandidates, 14); }
            catch { font = null; }
            if (font == null) font = GUI.skin != null ? GUI.skin.font : null;

            _style = new GUIStyle(GUI.skin != null ? GUI.skin.label : new GUIStyle())
            {
                font = font,
                richText = false,
                wordWrap = false,
                clipping = TextClipping.Clip,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
                border = new RectOffset(0, 0, 0, 0)
            };
            Ready = true;
        }

        // ── 圆角九宫格 ─────────────────────────────────────────
        private static Texture2D BuildRounded(int size, int radius)
        {
            var tex = new Texture2D(size, size, TextureFormat.ARGB32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            var pixels = new Color32[size * size];
            float half = size * 0.5f;
            float inner = half - radius;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float px = Mathf.Abs(x + 0.5f - half) - inner;
                    float py = Mathf.Abs(y + 0.5f - half) - inner;
                    float qx = Mathf.Max(px, 0f);
                    float qy = Mathf.Max(py, 0f);
                    float dist = Mathf.Sqrt(qx * qx + qy * qy) + Mathf.Min(Mathf.Max(px, py), 0f) - radius;
                    float coverage = Mathf.Clamp01(0.5f - dist);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(coverage * 255f));
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        public static void Rect(Rect rect, Color color)
        {
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }

        public static void Round(Rect rect, Color color, float radius)
        {
            if (rect.width <= 0f || rect.height <= 0f) return;
            if (radius <= 0.5f || _round == null)
            {
                Rect(rect, color);
                return;
            }

            float corner = Mathf.Min(radius, Mathf.Min(rect.width, rect.height) * 0.5f);
            float x0 = rect.x, x1 = rect.x + corner, x2 = rect.x + rect.width - corner;
            float y0 = rect.y, y1 = rect.y + corner, y2 = rect.y + rect.height - corner;
            float midW = rect.width - corner * 2f, midH = rect.height - corner * 2f;
            float f = CornerFraction;

            Color previous = GUI.color;
            GUI.color = color;

            Piece(new Rect(x0, y0, corner, corner), 0f, 1f - f, f, f);                       // TL
            Piece(new Rect(x1, y0, midW, corner), f, 1f - f, 1f - f * 2f, f);                 // T
            Piece(new Rect(x2, y0, corner, corner), 1f - f, 1f - f, f, f);                    // TR
            Piece(new Rect(x0, y1, corner, midH), 0f, f, f, 1f - f * 2f);                     // L
            Piece(new Rect(x1, y1, midW, midH), f, f, 1f - f * 2f, 1f - f * 2f);              // C
            Piece(new Rect(x2, y1, corner, midH), 1f - f, f, f, 1f - f * 2f);                 // R
            Piece(new Rect(x0, y2, corner, corner), 0f, 0f, f, f);                            // BL
            Piece(new Rect(x1, y2, midW, corner), f, 0f, 1f - f * 2f, f);                     // B
            Piece(new Rect(x2, y2, corner, corner), 1f - f, 0f, f, f);                        // BR

            GUI.color = previous;
        }

        private static void Piece(Rect dst, float u0, float v0, float uSpan, float vSpan)
        {
            if (dst.width <= 0.01f || dst.height <= 0.01f) return;
            GUI.DrawTextureWithTexCoords(dst, _round, new Rect(u0, v0, uSpan, vSpan));
        }

        /// <summary>圆角描边：先画一圈稍大的，再用背景色盖住中间。</summary>
        public static void Outlined(Rect rect, Color fill, Color border, float radius)
        {
            Round(new Rect(rect.x - 1f, rect.y - 1f, rect.width + 2f, rect.height + 2f), border, radius + 1f);
            Round(rect, fill, radius);
        }

        public static void Line(Rect rect, Color color)
        {
            Rect(new Rect(rect.x, Mathf.Round(rect.y), rect.width, 1f), color);
        }

        // ── 文本 ───────────────────────────────────────────────
        public static void Text(Rect rect, string text, int size, Color color,
            TextAnchor anchor = TextAnchor.MiddleLeft, FontStyle style = FontStyle.Normal)
        {
            if (string.IsNullOrEmpty(text)) return;
            _style.fontSize = size;
            _style.normal.textColor = color;
            _style.alignment = anchor;
            _style.fontStyle = style;
            GUI.Label(rect, text, _style);
        }

        /// <summary>测量文本尺寸（居中排版用，不绘制）。</summary>
        public static Vector2 Measure(string text, int size, FontStyle style = FontStyle.Normal)
        {
            if (string.IsNullOrEmpty(text)) return Vector2.zero;
            _style.fontSize = size;
            _style.fontStyle = style;
            _style.alignment = TextAnchor.MiddleLeft;
            return _style.CalcSize(new GUIContent(text));
        }

        // ── 控件 ───────────────────────────────────────────────
        public static bool Switch(Rect rect, bool value)
        {
            Round(rect, value ? MinTheme.Green : MinTheme.FillSecondary, rect.height * 0.5f);
            float knob = rect.height - 4f;
            float knobX = value ? rect.x + rect.width - knob - 2f : rect.x + 2f;
            Round(new Rect(knobX, rect.y + 2f, knob, knob), Color.white, knob * 0.5f);
            if (Event.current.type == EventType.MouseDown && rect.Contains(Mouse))
            {
                Event.current.Use();
                HitSomething = true;
                return !value;
            }
            return value;
        }

        /// <summary>
        /// 整行点击：开关类行（图标 + 标题 + 副标题）点哪都算，
        /// 避免小尺寸开关在非 1080p / 高 DPI 下点不中。返回新值。
        /// </summary>
        public static bool TapRow(Rect row, bool value)
        {
            if (Event.current.type == EventType.MouseDown && row.Contains(Mouse))
            {
                Event.current.Use();
                HitSomething = true;
                return !value;
            }
            return value;
        }

        /// <summary>分段控件（页签 / 三档）。返回新选中下标。</summary>
        public static int Segment(Rect rect, string[] labels, int selected, int fontSize = 12)
        {
            Round(rect, MinTheme.FillTertiary, 11f);
            int count = labels.Length;
            if (count == 0) return selected;
            float itemW = rect.width / count;

            for (int i = 0; i < count; i++)
            {
                // 选中块与单元格**同宽同高、不留缝**：之前留 2px 内缩，
                // 轨道色从缝里透出来，看着就像选中的方块右边多了一条竖线。
                var cell = new Rect(rect.x + itemW * i, rect.y + 2f, itemW, rect.height - 4f);
                var labelRect = new Rect(cell.x + 3f, cell.y, cell.width - 6f, cell.height);
                bool on = i == selected;

                if (Event.current.type == EventType.MouseDown && cell.Contains(Mouse))
                {
                    Event.current.Use();
                    HitSomething = true;
                    selected = i;
                }

                if (on) FillCell(cell, i, count, 9f);

                Text(labelRect, labels[i], fontSize,
                    on ? MinTheme.LabelPrimary : MinTheme.LabelSecondary, TextAnchor.MiddleCenter,
                    on ? FontStyle.Bold : FontStyle.Normal);
            }
            return selected;
        }

        /// <summary>
        /// 画分段控件的「选中块」。
        ///
        /// 为什么中间格不用 Round()：Round 是 9 宫格切片绘制，在非整数宽度下相邻切片之间
        /// 会漏 1px 底下的轨道色 —— 看着就是选中块左右各镶了一道竖线（用户两次反馈的就是它）。
        /// 中间格本来就不需要圆角，用一次实心 Rect 最干净。
        /// 首尾格需要外侧圆角：先 Round 成形，再用实心矩形盖住内侧，把切片缝压掉。
        /// </summary>
        private static void FillCell(Rect cell, int index, int count, float radius)
        {
            bool first = index == 0;
            bool last = index == count - 1;

            if (!first && !last)
            {
                Rect(Snap(cell), MinTheme.FillSelected);
                return;
            }

            Round(cell, MinTheme.FillSelected, radius);
            if (first && last) return;

            Rect inner = first
                ? new Rect(cell.x + radius - 1f, cell.y, cell.width - radius + 1f, cell.height)
                : new Rect(cell.x, cell.y, cell.width - radius + 1f, cell.height);
            Rect(Snap(inner), MinTheme.FillSelected);
        }

        /// <summary>向外取整到像素，避免非整数坐标在相邻格之间漏 1px。</summary>
        private static Rect Snap(Rect rect)
        {
            float x0 = Mathf.Floor(rect.x);
            float y0 = Mathf.Floor(rect.y);
            float x1 = Mathf.Ceil(rect.x + rect.width);
            float y1 = Mathf.Ceil(rect.y + rect.height);
            return new Rect(x0, y0, x1 - x0, y1 - y0);
        }

        /// <summary>小号分段（贴在行尾，例如队伍人数 / 强化档位）。返回新选中下标。</summary>
        public static int Pill(Rect rect, string[] labels, int selected)
        {
            Round(rect, MinTheme.FillTertiary, 9f);
            int count = labels.Length;
            if (count == 0) return selected;
            float x = rect.x;
            for (int i = 0; i < count; i++)
            {
                float w = rect.width / count;
                var cell = new Rect(x, rect.y + 2f, w, rect.height - 4f);
                bool on = i == selected;
                if (Event.current.type == EventType.MouseDown && cell.Contains(Mouse))
                {
                    Event.current.Use();
                    HitSomething = true;
                    selected = i;
                }
                if (on) FillCell(cell, i, count, 7f);
                Text(new Rect(cell.x + 2f, cell.y, cell.width - 4f, cell.height), labels[i], 11,
                    on ? MinTheme.LabelPrimary : MinTheme.LabelSecondary, TextAnchor.MiddleCenter);
                x += w;
            }
            return selected;
        }

        /// <summary>主按钮（蓝色）。文字分主副两行。</summary>
        public static bool Primary(Rect rect, string title, string hint)
        {
            Round(rect, MinTheme.Blue, 14f);
            Round(new Rect(rect.x, rect.y, rect.width, rect.height * 0.55f), MinTheme.Alpha(MinTheme.BlueTop, 0.55f), 14f);

            if (string.IsNullOrEmpty(hint))
            {
                Text(rect, title, 14, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            }
            else
            {
                Text(new Rect(rect.x, rect.y + 8f, rect.width, 20f), title, 14, Color.white,
                    TextAnchor.MiddleCenter, FontStyle.Bold);
                Text(new Rect(rect.x, rect.y + 32f, rect.width, 14f), hint, 10,
                    MinTheme.Alpha(Color.white, 0.72f), TextAnchor.MiddleCenter);
            }

            return Clicked(rect);
        }

        /// <summary>次按钮（灰底）。</summary>
        public static bool Ghost(Rect rect, string title)
        {
            Round(rect, MinTheme.FillTertiary, 14f);
            Text(rect, title, 12, MinTheme.LabelPrimary, TextAnchor.MiddleCenter, FontStyle.Normal);
            return Clicked(rect);
        }

        private static bool Clicked(Rect rect)
        {
            if (Event.current.type == EventType.MouseDown && rect.Contains(Mouse))
            {
                Event.current.Use();
                HitSomething = true;
                return true;
            }
            return false;
        }

        /// <summary>行首图标块：磨砂方片 + 单个汉字/符号。</summary>
        public static void Chip(Rect rect, Color accent, string glyph)
        {
            Round(rect, MinTheme.Chip(accent), 8f);
            Text(rect, glyph, 13, accent, TextAnchor.MiddleCenter, FontStyle.Bold);
        }
    }
}

