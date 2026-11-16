using UnityEngine;

namespace SentinelMin.UI
{
    /// <summary>
    /// MIN 面板（M0/M1 壳）：三个页签 · 保镖 / 玩家 / 维修。
    /// 视觉参照 `docs/design/panel-dark-board-v5.html`；此时只有控件与本地状态，尚未接功能。
    /// </summary>
    internal sealed class MinPanel
    {
        private const float PanelWidth = MinTheme.PanelWidth;

        private static readonly string[] Tabs = { "保镖", "玩家", "维修" };
        private static readonly string[] TeamLabels = { "3 人", "2 人", "1 人" };
        private static readonly string[] GradeLabels = { "普通", "精良", "极致" };
        private static readonly string[] CountLabels = { "×0", "×1", "×2", "×3" };

        public bool Visible;

        private readonly Core.MinSettings _settings;
        private string _lastSnapshot;
        private float _statusFlash;
        private string _statusText = string.Empty;
        private bool _statusBad;
        private float _scroll;
        private int _scrollTab = -1;

        public MinPanel(Core.MinSettings settings)
        {
            _settings = settings ?? new Core.MinSettings();
            _lastSnapshot = _settings.Snapshot();
        }

        public void Draw()
        {
            if (!Visible) return;

            // IMGUI 每帧至少两趟（Layout + Repaint）。这里全是立即模式的 GUI.* 调用，
            // 不依赖 GUILayout，所以只画 Repaint 那一趟就够，输入事件照样处理。
            if (Event.current != null &&
                Event.current.type != EventType.Repaint &&
                Event.current.type != EventType.MouseDown &&
                Event.current.type != EventType.MouseUp &&
                Event.current.type != EventType.ScrollWheel)
            {
                return;
            }

            MinDraw.Init();
            if (!MinDraw.Ready) return;
            MinAudio.Configure(_settings.Sound, 0.55f);

            bool clicking = Event.current != null && Event.current.type == EventType.MouseDown;
            if (clicking)
            {
                MinDraw.HitSomething = false;
                MinDraw.ViewOrigin = Vector2.zero;
                MinDraw.ViewScroll = Vector2.zero;
            }

            float scale = Mathf.Clamp(Screen.height / 1080f, 0.85f, 1.75f);
            Matrix4x4 previous = GUI.matrix;
            float previousScale = MinDraw.Scale;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            MinDraw.Scale = scale;

            Core.MinProfiler.BeginGui();
            try
            {
                float virtualW = Screen.width / scale;
                float virtualH = Screen.height / scale;

                // 内容超过屏幕时不再硬撑（会溢出到面板外），改成限高 + 内容区滚动。
                float desired = ContentHeight(_settings.Tab);
                float maxHeight = virtualH - MinTheme.PanelMargin * 2f;
                float height = Mathf.Min(desired, maxHeight);
                var rect = new Rect(
                    Mathf.Round(virtualW - PanelWidth - MinTheme.PanelMargin),
                    Mathf.Round(MinTheme.PanelMargin),
                    PanelWidth,
                    height);

                // 遮罩 + 投影：和完整版 F8 面板一致，先把世界压暗，再给面板铺三层渐隐阴影。
                // 面板改成右上角常驻后不再压暗整屏（要和免费版 F9 面板一个观感）：只留面板自己的投影。
                for (int layer = 3; layer >= 1; layer--)
                {
                    float grow = layer * 6f;
                    var shadow = new Rect(
                        rect.x - grow + 2f,
                        rect.y - grow * 0.4f + 12f,
                        rect.width + grow * 2f,
                        rect.height + grow * 1.4f);
                    MinDraw.Round(shadow, new Color(0f, 0f, 0f, 0.075f), MinTheme.PanelRadius + grow * 0.8f);
                }

                MinDraw.Round(new Rect(rect.x - 1f, rect.y - 1f, rect.width + 2f, rect.height + 2f),
                    MinTheme.PanelBorder, MinTheme.PanelRadius + 1f);
                MinDraw.Round(rect, MinTheme.PanelBg, MinTheme.PanelRadius);

                float y = rect.y;
                y = DrawHeader(rect, y);
                y = DrawTabs(rect, y);

                // ── 内容区：够高就原地画，不够高就变成无滚动条的滚动区 ──
                const float footerHeight = 34f;
                float bodyView = Mathf.Max(height - (y - rect.y) - footerHeight, 0f);
                float bodyContent = Mathf.Max(desired - (y - rect.y) - footerHeight, 0f);

                if (bodyContent > bodyView + 0.5f)
                {
                    if (_scrollTab != _settings.Tab)
                    {
                        _scrollTab = _settings.Tab;
                        _scroll = 0f;
                    }

                    var view = new Rect(rect.x, y, rect.width, bodyView);
                    var content = new Rect(0f, 0f, rect.width, bodyContent);

                    // 只关掉 ScrollView 自己的皮肤背景与滚动条，滚动条仍可滚但看不见。
                    GUIStyle savedScrollView = GUI.skin.scrollView;
                    GUI.skin.scrollView = GUIStyle.none;
                    var scrollPos = new Vector2(0f, Mathf.Clamp(_scroll, 0f, bodyContent - bodyView));
                    scrollPos = GUI.BeginScrollView(view, scrollPos, content, false, false);
                    _scroll = scrollPos.y;
                    MinDraw.ViewOrigin = new Vector2(view.x, view.y);
                    MinDraw.ViewScroll = scrollPos;
                    DrawBody(new Rect(0f, 0f, rect.width, bodyContent), 0f);
                    GUI.EndScrollView();
                    MinDraw.ViewOrigin = Vector2.zero;
                    MinDraw.ViewScroll = Vector2.zero;
                    GUI.skin.scrollView = savedScrollView;
                }
                else
                {
                    _scroll = 0f;
                    _scrollTab = _settings.Tab;
                    DrawBody(rect, y);
                }

                DrawFooter(rect, rect.y + height - footerHeight);

                if (clicking && !MinDraw.HitSomething)
                {
                    LogClickMiss(rect, scale);
                }
            }
            finally
            {
                GUI.matrix = previous;
                MinDraw.Scale = previousScale;
                PersistIfChanged();
                Core.MinProfiler.EndGui();
            }
        }

        /// <summary>
        /// 点了面板但没有任何控件命中时记一条（诊断「点不动」用）。每帧只可能触发一次，
        /// 且只有真正的 MouseDown 才会进来，量很小。
        /// </summary>
        private void LogClickMiss(Rect panel, float scale)
        {
            try
            {
                Vector2 raw = Event.current != null ? Event.current.mousePosition : Vector2.zero;
                Core.CompatLedger.Note(
                    "ui",
                    "click-miss raw=" + raw.x.ToString("0") + "," + raw.y.ToString("0") +
                    " scale=" + scale.ToString("0.00") +
                    " panel=" + panel.x.ToString("0") + "," + panel.y.ToString("0") +
                    " tab=" + _settings.Tab);
                SentinelMinPlugin.Log.LogWarning(
                    "[MIN] ui-click-miss raw=" + raw.x.ToString("0") + "," + raw.y.ToString("0") +
                    " scale=" + scale.ToString("0.00") +
                    " panel=" + panel.x.ToString("0") + "," + panel.y.ToString("0") +
                    "," + panel.width.ToString("0") + "x" + panel.height.ToString("0") +
                    " tab=" + _settings.Tab);
            }
            catch
            {
            }
        }

        /// <summary>状态有变化才写盘（面板关闭时已经画不到这里，所以关闭时单独再存一次）。</summary>
        private void PersistIfChanged()
        {
            string snapshot = _settings.Snapshot();
            if (snapshot == _lastSnapshot) return;
            _lastSnapshot = snapshot;
            _settings.Save();
        }

        /// <summary>面板被关掉时调用，保证最后一次改动已经落盘。</summary>
        public void Flush()
        {
            PersistIfChanged();
        }

        // ── 高度 ───────────────────────────────────────────────
        /// <summary>头部高度：DrawHeader 的返回增量，与 ContentHeight 共用，避免两处漂移。</summary>
        private const float HeaderHeight = 94f;

        private static float ContentHeight(int tab)
        {
            float header = HeaderHeight;
            float tabs = 50f;
            float actions = 68f;
            float groupTitle = 26f;
            float rows = RowCount(tab) * MinTheme.RowHeight + 18f; // +2 卡片描边、+16 卡片下方留白
            float footer = 34f;

            if (tab == 1)
            {
                // 玩家页有两组卡片：医疗 6 行 + 贵重 4 行，各带一个组标题
                groupTitle *= 2f;
                rows = 6f * MinTheme.RowHeight + 18f + 4f * MinTheme.RowHeight + 18f;
            }

            return header + tabs + actions + groupTitle + rows + footer;
        }

        private static int RowCount(int tab)
        {
            switch (tab)
            {
                case 0: return 5;
                case 1: return 6;
                default: return 8;
            }
        }

        // ── 头部 ───────────────────────────────────────────────
        private float DrawHeader(Rect panel, float y)
        {
            float cx = panel.x + panel.width * 0.5f;

            // 品牌行：徽标 + 名称，整组水平居中
            float nameW = MinDraw.Measure(Shared.BuildInfo.ProductName, 16, FontStyle.Bold).x;
            float brandW = 32f + 9f + nameW;
            float brandX = cx - brandW * 0.5f;
            var mark = new Rect(brandX, y + 18f, 32f, 32f);
            MinDraw.Round(mark, new Color32(243, 201, 119, 255), 10f);
            MinDraw.Text(mark, "S", 15, new Color32(59, 42, 5, 255), TextAnchor.MiddleCenter, FontStyle.Bold);
            MinDraw.Text(new Rect(brandX + 41f, y + 18f, nameW + 2f, 32f), Shared.BuildInfo.ProductName, 16,
                MinTheme.LabelPrimary, TextAnchor.MiddleLeft, FontStyle.Bold);

            // 信息行：副标题 · 版本号，整行水平居中（纯文本绘制：3px 圆点与 15px 胶囊走九宫格贴图会出细线）
            string ver = "v" + Shared.BuildInfo.Version;
            string sep = "·";
            float subW = MinDraw.Measure(Shared.BuildInfo.DisplayLine, 10).x;
            float sepW = MinDraw.Measure(sep, 10).x;
            float verW = MinDraw.Measure(ver, 10).x;
            const float metaGap = 7f;
            float metaW = subW + metaGap + sepW + metaGap + verW;
            float metaX = cx - metaW * 0.5f;
            float metaY = y + 56f;
            MinDraw.Text(new Rect(metaX, metaY, subW + 2f, 16f), Shared.BuildInfo.DisplayLine, 10,
                MinTheme.LabelTertiary, TextAnchor.MiddleLeft);
            MinDraw.Text(new Rect(metaX + subW + metaGap - 1f, metaY, sepW + 2f, 16f), sep, 10,
                MinTheme.LabelTertiary, TextAnchor.MiddleLeft);
            MinDraw.Text(new Rect(metaX + subW + metaGap + sepW + metaGap, metaY, verW + 2f, 16f), ver, 10,
                MinTheme.LabelSecondary, TextAnchor.MiddleLeft);

            // 发丝分割线：两端各留 20，和卡片内边距对齐
            MinDraw.Line(new Rect(panel.x + 20f, y + 82f, panel.width - 40f, 1f), MinTheme.Separator);

            return y + HeaderHeight;
        }

        // ── 页签 ───────────────────────────────────────────────
        private float DrawTabs(Rect panel, float y)
        {
            var rect = new Rect(panel.x + 16f, y, panel.width - 32f, MinTheme.SegHeight);
            int next = MinDraw.Segment(rect, Tabs, _settings.Tab);
            if (next != _settings.Tab)
            {
                _settings.Tab = next;
                _statusText = string.Empty;
                MinAudio.Play(MinSound.Tab);
            }
            return y + MinTheme.SegHeight + 16f;
        }

        // ── 主体 ───────────────────────────────────────────────
        private float DrawBody(Rect panel, float y)
        {
            switch (_settings.Tab)
            {
                case 0: return DrawBodyguard(panel, y);
                case 1: return DrawPlayer(panel, y);
                default: return DrawRepair(panel, y);
            }
        }

        private float DrawBodyguard(Rect panel, float y)
        {
            float width = panel.width - 32f;
            float x = panel.x + 16f;

            // 主按钮组：生成 / 集结 / 解散
            var primary = new Rect(x, y, width - 128f, MinTheme.ActionHeight);
            string spawnLabel = "生成 " + _settings.TeamSize + " 名保镖";
            if (MinDraw.Primary(primary, spawnLabel, "点击后在你身边空位落地"))
            {
                string message;
                bool ok = Core.BodyguardSpawnService.SpawnUpTo(_settings.TeamSize, out message);
                Flash(message, !ok);
                MinAudio.Play(ok ? MinSound.Primary : MinSound.Error);
            }
            if (MinDraw.Ghost(new Rect(x + width - 122f, y, 58f, MinTheme.ActionHeight), "集结"))
            {
                bool ok = Core.BodyguardSpawnService.Regroup(out string message);
                Flash(message, !ok);
                MinAudio.Play(MinSound.Tap);
            }
            if (MinDraw.Ghost(new Rect(x + width - 60f, y, 60f, MinTheme.ActionHeight), "解散"))
            {
                bool ok = Core.BodyguardSpawnService.Dismiss(out string message);
                Flash(message, !ok);
                MinAudio.Play(MinSound.Tap);
            }
            y += MinTheme.ActionHeight + 16f;

            // 队伍分组
            GroupTitle(panel, ref y, "队伍", StatusText());
            y = Card(panel, y, RowCount(0), (row, rowY) =>
            {
                switch (row)
                {
                    case 0:
                        Toggle(panel, rowY, MinTheme.Blue, "自", "随战局自动生成", "进图就不用管；手动生成按钮始终可用",
                            ref _settings.AutoSpawn);
                        break;
                    case 1:
                        Pill(panel, rowY, MinTheme.Green, "队", "跟随编队", "V 字三槽位，掉队自动补位",
                            TeamLabels, ref _settings.TeamSize, 1, true);
                        break;
                    case 2:
                        Toggle(panel, rowY, MinTheme.Orange, "火", "自主开火", "看见就打；枪线过你身上先侧移再打",
                            ref _settings.AutoFire);
                        break;
                    case 3:
                        Toggle(panel, rowY, MinTheme.Red, "疗", "自我治疗", "残血包扎、骨折手术、有药打针",
                            ref _settings.SelfHeal);
                        break;
                    default:
                        Toggle(panel, rowY, MinTheme.Cyan, "声", "面板音效", "iOS 26 口径的轻点击声，跟着面板一起关",
                            ref _settings.Sound);
                        break;
                }
            });

            return y;
        }

        private float DrawPlayer(Rect panel, float y)
        {
            float width = panel.width - 32f;
            float x = panel.x + 16f;

            var primary = new Rect(x, y, width - 74f, MinTheme.ActionHeight);
            if (MinDraw.Primary(primary, "发放到背包", "只放勾选的，不覆盖已有物品"))
            {
                var log = new System.Action<string>(m => SentinelMinPlugin.Log.LogInfo(m));

                bool medOk = Core.MedGrantService.Grant(_settings, log, out string medMessage);
                bool valOk = Core.ValuableGrantService.Grant(_settings, log, out string valMessage);

                int medCount = Core.MedGrantService.LastGranted;
                int valCount = Core.ValuableGrantService.LastGranted;
                bool ok = medOk || valOk;

                int selectedTotal = 0;
                for (int i = 0; i < _settings.MedCounts.Length; i++) selectedTotal += _settings.MedCounts[i];
                for (int i = 0; i < _settings.ValuableCounts.Length; i++) selectedTotal += _settings.ValuableCounts[i];

                string message = ok
                    ? "已发放 " + (medCount + valCount) + " 件（医疗 " + medCount + " · 贵重 " + valCount + "）"
                    : selectedTotal <= 0
                        ? "先在右边把数量选成 ×1 ~ ×3（现在全是 ×0）"
                        : (medMessage ?? valMessage ?? "没有可发放的物品，看日志 min.log");

                Flash(message, !ok);
                MinAudio.Play(ok ? MinSound.Primary : MinSound.Error);
            }
            if (MinDraw.Ghost(new Rect(x + width - 68f, y, 68f, MinTheme.ActionHeight), "全选"))
            {
                for (int i = 0; i < _settings.MedCounts.Length; i++) _settings.MedCounts[i] = 3;
                for (int i = 0; i < _settings.ValuableCounts.Length; i++) _settings.ValuableCounts[i] = 3;
                MinAudio.Play(MinSound.Tap);
            }
            y += MinTheme.ActionHeight + 16f;

            GroupTitle(panel, ref y, "医疗物品", PageMeta("勾选数量后点上方「发放」"));

            y = Card(panel, y, RowCount(1), (row, rowY) =>
            {
                switch (row)
                {
                    case 0: Pill(panel, rowY, MinTheme.Orange, "急", "IFAK 急救包", "轻量回血，止血", CountLabels, ref _settings.MedCounts[0]); break;
                    case 1: Pill(panel, rowY, MinTheme.Indigo, "手", "Grizzly 手术包", "自己或队友手术，处理黑肢", CountLabels, ref _settings.MedCounts[1]); break;
                    case 2: Pill(panel, rowY, MinTheme.Green, "注", "Propital 注射器", "持续回血 + 抗掉血", CountLabels, ref _settings.MedCounts[2]); break;
                    case 3: Pill(panel, rowY, MinTheme.Cyan, "肾", "肾上腺素", "恢复体力、止痛、抗疲劳", CountLabels, ref _settings.MedCounts[3]); break;
                    case 4: Pill(panel, rowY, MinTheme.Red, "板", "夹板（骨折）", "治骨折，不用手术包", CountLabels, ref _settings.MedCounts[4]); break;
                    default: Pill(panel, rowY, MinTheme.Brown, "负", "MULE 注射器（负重）", "临时提升负重上限", CountLabels, ref _settings.MedCounts[5]); break;
                }
            });

            GroupTitle(panel, ref y, "贵重物品", PageMeta("硬通货，换钱 / 升级藏身处"));

            y = Card(panel, y, 4, (row, rowY) =>
            {
                switch (row)
                {
                    case 0: Pill(panel, rowY, MinTheme.Orange, "币", "实体比特币", "0.2BTC，跳蚤市场硬通货", CountLabels, ref _settings.ValuableCounts[0]); break;
                    case 1: Pill(panel, rowY, MinTheme.Indigo, "卡", "显卡", "藏身处矿机 / 高价卖出", CountLabels, ref _settings.ValuableCounts[1]); break;
                    case 2: Pill(panel, rowY, MinTheme.Brown, "表", "劳力士（金表）", "Roler Submariner，稳定高价", CountLabels, ref _settings.ValuableCounts[2]); break;
                    default: Pill(panel, rowY, MinTheme.Cyan, "仪", "LEDX 皮肤透照仪", "单格价值最高，换钱首选", CountLabels, ref _settings.ValuableCounts[3]); break;
                }
            });

            return y;
        }

        private float DrawRepair(Rect panel, float y)
        {
            float width = panel.width - 32f;
            float x = panel.x + 16f;

            var primary = new Rect(x, y, width - 90f, MinTheme.ActionHeight);
            if (MinDraw.Primary(primary, "立即应用", "对当前身上的装备生效"))
            {
                if (!Core.RepairEnhanceService.InRaidNow)
                {
                    // 进图头一两秒 world.MainPlayer 还没赋值，玩家其实已经在局里了，先强刷一次再判。
                    Core.MinGameState.RefreshLocalPlayer();
                }

                if (!Core.RepairEnhanceService.InRaidNow)
                {
                    // 服务只在战局内写，驻留状态（藏身处/仓库）一个字段都不碰。
                    Flash("需要进入战局后使用（仓库与藏身处不生效）", true);
                    MinAudio.Play(MinSound.Error);
                }
                else
                {
                    int written = Core.RepairEnhanceService.Apply(_settings);
                    int repaired = Core.RepairEnhanceService.Repaired;
                    var status = Core.RepairEnhanceService.LastStatus;

                    string hint;
                    bool bad = false;

                    if (written > 0 && repaired > 0) hint = "已强化 " + written + " 件 · 补满 " + repaired + " 件耐久";
                    else if (written > 0) hint = "已写入 " + written + " 件装备";
                    else if (repaired > 0) hint = "已补满 " + repaired + " 件装备耐久";
                    else if (status == Core.RepairEnhanceService.ApplyStatus.NoEquipment)
                    {
                        hint = "读不到装备栏（换图或重进战局后重试）";
                        bad = true;
                    }
                    else if (status == Core.RepairEnhanceService.ApplyStatus.NoPlayer || status == Core.RepairEnhanceService.ApplyStatus.NoWorld)
                    {
                        hint = "还没进战局，读不到本机玩家";
                        bad = true;
                    }
                    else
                    {
                        // 装备都在、已经满耐久也带着目标附魔：这不是错误。
                        hint = "已是最佳状态，没有需要补的件";
                    }

                    Flash(hint, bad);
                    MinAudio.Play(bad ? MinSound.Error : MinSound.Primary);
                }
            }
            if (MinDraw.Ghost(new Rect(x + width - 84f, y, 84f, MinTheme.ActionHeight), "清除强化"))
            {
                int cleared = Core.RepairEnhanceService.Clear();
                Flash(cleared > 0 ? "已清除 " + cleared + " 件强化" : "没有可清除的强化");
                MinAudio.Play(MinSound.Tap);
            }
            y += MinTheme.ActionHeight + 16f;

            GroupTitle(panel, ref y, "装备强化", PageMeta(_settings.Enhance ? "已应用 " + Core.RepairEnhanceService.Applied + " 件" : "已关闭"));

            y = Card(panel, y, RowCount(2), (row, rowY) =>
            {
                switch (row)
                {
                    case 0: Toggle(panel, rowY, MinTheme.Blue, "启", "启用", "给身上的武器与护甲写入原版维修附魔", ref _settings.Enhance); break;
                    case 1: Pill(panel, rowY, MinTheme.Indigo, "强", "强度", "普通 8% · 精良 12% · 极致 15%", GradeLabels, ref _settings.Grade); break;
                    case 2: Toggle(panel, rowY, MinTheme.Orange, "散", "武器 · 散布", "射击偏差缩小（与卡壳防护二选一）", ref _settings.Spread); break;
                    case 3: Toggle(panel, rowY, MinTheme.Orange, "卡", "武器 · 卡壳防护", "压低卡壳概率（与散布二选一）", ref _settings.Jam); break;
                    case 4: Toggle(panel, rowY, MinTheme.Green, "减", "护甲 · 减伤", "受击伤害减少（护甲与插板都吃）", ref _settings.Armor); break;
                    case 5: Toggle(panel, rowY, MinTheme.Red, "无", "永不失效", "关掉则耐久掉到阈值时强化消失", ref _settings.Forever); break;
                    case 6: Toggle(panel, rowY, MinTheme.Cyan, "修", "武器 · 补满耐久", "把手上的枪耐久直接补到 100%，不经修理算法", ref _settings.RepairWeapon); break;
                    default: Toggle(panel, rowY, MinTheme.Green, "甲", "护甲 · 补满耐久", "护甲与插板耐久补到最大", ref _settings.RepairArmor); break;
                }
            });

            return y;
        }

        // ── 组件 ───────────────────────────────────────────────
        private static void GroupTitle(Rect panel, ref float y, string title, string meta)
        {
            float x = panel.x + 22f;
            float width = panel.width - 44f;
            MinDraw.Text(new Rect(x, y, width - 120f, 20f), title, 12, MinTheme.LabelSecondary,
                TextAnchor.MiddleLeft, FontStyle.Bold);
            if (!string.IsNullOrEmpty(meta))
            {
                MinDraw.Text(new Rect(x + width - 240f, y, 240f, 20f), meta, 11, MinTheme.LabelTertiary,
                    TextAnchor.MiddleRight);
            }
            y += 20f + 6f;
        }

        /// <summary>画一张卡片并逐行回调（回调只负责行内容，卡片与分隔线由这里画）。</summary>
        private static float Card(Rect panel, float y, int rows, System.Action<int, float> drawRow)
        {
            float x = panel.x + 14f;
            float width = panel.width - 28f;
            float height = rows * MinTheme.RowHeight + 2f;
            var card = new Rect(x, y, width, height);

            MinDraw.Round(card, MinTheme.CardBg, MinTheme.CardRadius);

            for (int i = 0; i < rows; i++)
            {
                float rowY = y + 1f + i * MinTheme.RowHeight;
                if (i > 0)
                {
                    MinDraw.Line(new Rect(x + 14f, rowY, width - 28f, 1f), MinTheme.Separator);
                }
                drawRow(i, rowY);
            }

            return y + height + 16f;
        }

        private static void Toggle(Rect panel, float y, Color accent, string glyph,
            string title, string hint, ref bool value)
        {
            float x = panel.x + 14f;
            float width = panel.width - 28f;

            MinDraw.Chip(new Rect(x + 14f, y + 15f, 28f, 28f), accent, glyph);
            MinDraw.Text(new Rect(x + 54f, y + 11f, width - 130f, 18f), title, 13,
                MinTheme.LabelPrimary, TextAnchor.MiddleLeft, FontStyle.Bold);
            MinDraw.Text(new Rect(x + 54f, y + 30f, width - 130f, 14f), hint, 10,
                MinTheme.LabelSecondary);

            value = MinDraw.TapRow(new Rect(x, y, width, MinTheme.RowHeight), value);

            var swRect = new Rect(x + width - 60f, y + 15f, MinTheme.SwitchWidth, MinTheme.SwitchHeight);
            bool before = value;
            value = MinDraw.Switch(swRect, value);
            if (before != value) MinAudio.Play(MinSound.Toggle);
        }

        /// <summary>
        /// 分段选择行。labels 是“显示顺序”，selected 是“真实数值”：
        /// reversed=true 时 index 0 对应最大值（我们的 3/2/1 编队就是这种排法）。
        /// </summary>
        private static void Pill(Rect panel, float y, Color accent, string glyph,
            string title, string hint, string[] labels, ref int selected,
            int firstValue = 0, bool reversed = false)
        {
            float x = panel.x + 14f;
            float width = panel.width - 28f;

            float pillW = labels.Length > 3 ? 30f : 38f;
            float pillsW = labels.Length * pillW;

            MinDraw.Chip(new Rect(x + 14f, y + 15f, 28f, 28f), accent, glyph);
            float textW = width - pillsW - 90f;
            MinDraw.Text(new Rect(x + 54f, y + 11f, textW, 18f), title, 13, MinTheme.LabelPrimary,
                TextAnchor.MiddleLeft, FontStyle.Bold);
            MinDraw.Text(new Rect(x + 54f, y + 30f, textW, 14f), hint, 10, MinTheme.LabelSecondary);

            var rect = new Rect(x + width - pillsW - 12f, y + 16f, pillsW, 26f);

            int index = selected - firstValue;
            if (reversed) index = labels.Length - 1 - index;
            index = Mathf.Clamp(index, 0, labels.Length - 1);

            int picked = MinDraw.Pill(rect, labels, index);
            if (picked != index)
            {
                int value = reversed ? labels.Length - 1 - picked : picked;
                selected = firstValue + value;
                MinAudio.Play(MinSound.Tap);
            }
        }

        private void Flash(string text, bool bad = false)
        {
            if (bad && !string.IsNullOrEmpty(text)) text = "✗ " + text;
            _statusText = text;
            _statusBad = bad;
            _statusFlash = Time.realtimeSinceStartup;
        }

        /// <summary>
        /// 失败提示只在当时有意义：进图之后还挂着「还没进战局 / 读不到装备栏」会让人以为功能坏了。
        /// 所以一旦确认在局内，就把残留的失败提示清掉。
        /// </summary>
        private void ClearStaleFailure()
        {
            if (!_statusBad || string.IsNullOrEmpty(_statusText))
            {
                return;
            }

            if (!Core.RepairEnhanceService.InRaidNow)
            {
                return;
            }

            _statusBad = false;
            _statusText = string.Empty;
        }

        /// <summary>分组标题右侧文字：动作结果优先，过期回落静态说明（玩家页/维修页没有别的地方显示反馈）。</summary>
        private string PageMeta(string fallback)
        {
            ClearStaleFailure();

            if (!string.IsNullOrEmpty(_statusText) && Time.realtimeSinceStartup - _statusFlash < (_statusBad ? 8f : 3.5f))
            {
                return _statusText;
            }
            return fallback;
        }

        private string StatusText()
        {
            if (string.IsNullOrEmpty(_statusText)) return Core.BodyguardSpawnService.FollowerCount() + " / " + _settings.TeamSize + " 已就位";
            return Time.realtimeSinceStartup - _statusFlash < (_statusBad ? 8f : 3.5f) ? _statusText : Core.BodyguardSpawnService.FollowerCount() + " / " + _settings.TeamSize + " 已就位";
        }

        private static void DrawFooter(Rect panel, float y)
        {
            float x = panel.x + 20f;
            float width = panel.width - 40f;
            MinDraw.Text(new Rect(x, y, width * 0.5f, 16f), "SPT " + Shared.BuildInfo.SptVersion, 10,
                MinTheme.LabelTertiary);
            MinDraw.Text(new Rect(x + width * 0.5f, y, width * 0.5f, 16f), "F7 收起", 10,
                MinTheme.LabelTertiary, TextAnchor.MiddleRight);
        }
    }
}



















