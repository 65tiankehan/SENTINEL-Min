using UnityEngine;

namespace SentinelMin.UI
{
    /// <summary>
    /// MIN 面板：四个页签 · 保镖 / 玩家 / 维修 / 设置。
    /// 视觉参照 `docs/design/panel-dark-board-v7.html`（四页签 + 中 / 英 / 日 / 俄切换）；
    /// 文案全部走 <see cref="MinText"/>，语言存在 `SENTINEL-Min.json` 的 <c>Lang</c>。
    ///
    /// 字号与行宽是硬约束，写文案前先量一遍：
    ///   · 开关行副标题可用宽度 = 卡片内宽 336 - 130 = 206px，10px 字号 ≈ 40 个西文字符 / 20 个汉字；
    ///   · 分段行（Pill）副标题 = 336 - 段宽 - 90，三/四段时只剩 126 ~ 132px ≈ 25 西文 / 12 汉字；
    ///   · 主按钮副标题 = 按钮宽 - 20，最窄的保镖页主按钮 ≈ 188px ≈ 37 西文字符。
    /// 超了不会自动换行（单行裁剪），所以四语文案都按上面这三条上限压过一遍。
    /// </summary>
    internal sealed class MinPanel
    {
        private const float PanelWidth = MinTheme.PanelWidth;

        /// <summary>官方 KOOK 频道。安装器与面板共用同一地址（统一源头）。</summary>
        private const string CommunityUrl = "https://kook.vip/nvTaEr";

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
            MinText.Lang = _settings.Lang;
        }

        /// <summary>四语取词简写：顺序固定为 中 / EN / 日 / RU。</summary>
        private static string L(string zh, string en, string ja, string ru)
        {
            return MinText.T(zh, en, ja, ru);
        }

        public void Draw()
        {
            if (!Visible) return;

            // 语言在别的途径被改（改 json / 将来别的入口）也要跟上，所以每帧同步一次。
            MinText.Lang = _settings.Lang;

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
            float desired = ContentHeight(_settings.Tab, _settings.ItemTab);
                float maxHeight = virtualH - MinTheme.PanelMargin * 2f;
                float height = Mathf.Min(desired, maxHeight);
                var rect = new Rect(
                    Mathf.Round(virtualW - PanelWidth - MinTheme.PanelMargin),
                    Mathf.Round(MinTheme.PanelMargin),
                    PanelWidth,
                    height);

                // 投影：面板右上角常驻，不压暗世界，只留面板自己三层渐隐阴影。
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

                // 非 1 倍缩放下第一次点击时打一条自检：同时报「原值」与「除以 scale 后」哪个落在面板内，
                // 用来证明 Unity 到底把 mousePosition 放在哪个坐标系里（这一条能直接判定命中换算对不对）。
                if (clicking && !_uiSpaceChecked && Mathf.Abs(scale - 1f) > 0.01f)
                {
                    _uiSpaceChecked = true;
                    LogUiSpaceCheck(rect, scale);
                }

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
        /// 且只有真正的 MouseDown 才会进来，量很小 —— 但默认仍然关着，只有设置页里的
        /// 「诊断日志」打开才写，免得给普通玩家的日志加噪。
        /// </summary>
        private bool _uiSpaceChecked;

        /// <summary>坐标系自检（每局一次）：非 1 倍缩放下，原值与除以 scale 后哪个落在面板内。</summary>
        private void LogUiSpaceCheck(Rect panel, float scale)
        {
            try
            {
                Vector2 raw = Event.current != null ? Event.current.mousePosition : Vector2.zero;
                Vector2 divided = scale > 0.001f ? raw / scale : raw;
                bool rawIn = panel.Contains(raw);
                bool divIn = panel.Contains(divided);
                string text = "[MIN] ui-space-check scale=" + scale.ToString("0.00") +
                    " screen=" + Screen.width + "x" + Screen.height +
                    " raw=" + raw.x.ToString("0") + "," + raw.y.ToString("0") + " inPanel=" + (rawIn ? "yes" : "no") +
                    " raw/scale=" + divided.x.ToString("0") + "," + divided.y.ToString("0") + " inPanel=" + (divIn ? "yes" : "no") +
                    " panel=" + panel.x.ToString("0") + "," + panel.y.ToString("0") +
                    " " + panel.width.ToString("0") + "x" + panel.height.ToString("0");
                SentinelMinPlugin.Log.LogInfo(text);
                Core.CompatLedger.Note("ui", "space-check raw-in=" + (rawIn ? "yes" : "no") + " div-in=" + (divIn ? "yes" : "no"));
            }
            catch
            {
            }
        }

        private void LogClickMiss(Rect panel, float scale)
        {
            if (!_settings.Diagnostics) return;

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
        /// <summary>头部高度：与 ContentHeight 共用，避免两处漂移。</summary>
        private const float HeaderHeight = 94f;

        private static float ContentHeight(int tab, int itemTab)
        {
            float header = HeaderHeight;
            float tabs = 50f;
            float actions = MinTheme.ActionHeight + 16f;
            float groupTitle = 26f;
            float rows = RowCount(tab) * MinTheme.RowHeight + 18f; // +2 卡片描边、+16 卡片下方留白
            float footer = 34f;

            if (tab == 1)
            {
                // 玩家页：一排子页签 + 一张卡片（医疗 6 行、其余 4 行），一次只显示一个子页签
                tabs += SubTabHeight + 14f;
                rows = RowCount(1, itemTab) * MinTheme.RowHeight + 18f;
                if (itemTab == 2) rows += BulletCardBlock; // 弹药子页签多一张「子弹模式」卡
            }

            // 设置页的语言行是「标题 + 四段」，比普通行高 14px；社区卡片也要算进去
            if (tab == 3)
            {
                rows += LanguageRowExtra;
                groupTitle += 26f;
                rows += MinTheme.RowHeight + 18f;
            }

            return header + tabs + actions + groupTitle + rows + footer;
        }

        private static int RowCount(int tab)
        {
            switch (tab)
            {
                case 0: return 4;
                case 1: return 6;
                case 3: return 3;
                default: return 8;
            }
        }

        /// <summary>玩家页每个子页签的行数：只有医疗 6 行，其余四个各 4 行。</summary>
        private static int RowCount(int tab, int itemTab)
        {
            if (tab != 1) return RowCount(tab);
            return itemTab == 0 ? 6 : 4;
        }

        /// <summary>设置页语言行额外占用的高度（标题 + 四段分段放不进 58px）。</summary>
        private const float LanguageRowExtra = 18f;

        // ── 头部 ───────────────────────────────────────────────
        private float DrawHeader(Rect panel, float y)
        {
            float cx = panel.x + panel.width * 0.5f;

            // 品牌行：徽标 + 名称，整组水平居中
            float nameW = MinDraw.Measure(Shared.BuildInfo.ProductName, 16, FontStyle.Bold).x;
            float brandW = 32f + 9f + nameW;
            float brandX = cx - brandW * 0.5f;
            var mark = new Rect(brandX, y + 18f, 32f, 32f);
            MinDraw.Round(mark, new Color32(255, 154, 10, 255), 10f);
            MinDraw.Text(mark, "M", 16, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            MinDraw.Text(new Rect(brandX + 41f, y + 18f, nameW + 2f, 32f), Shared.BuildInfo.ProductName, 16,
                MinTheme.LabelPrimary, TextAnchor.MiddleLeft, FontStyle.Bold);

            // 信息行：副标题 · 版本号，整行水平居中（纯文本绘制：3px 圆点与 15px 胶囊走九宫格贴图会出细线）
            string ver = "v" + Shared.BuildInfo.Version;
            string sub = MinText.Meta();
            string sep = "·";
            float subW = MinDraw.Measure(sub, 10).x;
            float sepW = MinDraw.Measure(sep, 10).x;
            float verW = MinDraw.Measure(ver, 10).x;
            const float metaGap = 7f;
            float metaW = subW + metaGap + sepW + metaGap + verW;
            float metaX = cx - metaW * 0.5f;
            float metaY = y + 56f;
            MinDraw.Text(new Rect(metaX, metaY, subW + 2f, 16f), sub, 10,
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
            // 中文 12px 最舒服；其余语言普遍更长，统一降到 11px（俄语「Настройки」也不会挤）。
            int fontSize = MinText.Lang == 0 ? 12 : 11;
            int next = MinDraw.Segment(rect, MinText.Tabs(), _settings.Tab, fontSize);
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
                case 2: return DrawRepair(panel, y);
                default: return DrawSettings(panel, y);
            }
        }

        private float DrawBodyguard(Rect panel, float y)
        {
            float width = panel.width - 32f;
            float x = panel.x + 16f;

            // 主按钮组：生成 / 集结 / 解散
            var primary = new Rect(x, y, width - 128f, MinTheme.ActionHeight);
            string spawnLabel;
            switch (MinText.Lang)
            {
                case 1:
                    spawnLabel = "Deploy " + _settings.TeamSize + (_settings.TeamSize == 1 ? " bodyguard" : " bodyguards");
                    break;
                case 2:
                    spawnLabel = "ボディガードを" + _settings.TeamSize + "名生成";
                    break;
                case 3:
                    // 俄语「Вызвать 3 телохранителей」在 208px 宽的主按钮里会折行，标题只留动词 + 数字
                    spawnLabel = "Вызвать " + _settings.TeamSize;
                    break;
                default:
                    spawnLabel = "生成 " + _settings.TeamSize + " 名保镖";
                    break;
            }

            if (MinDraw.Primary(primary, spawnLabel,
                    L("点击后在你身边空位落地", "Spawns into free slots beside you",
                        "自分の隣の空き枠に出現", "Появятся в свободных слотах рядом")))
            {
                string message;
                bool ok = Core.BodyguardSpawnService.SpawnUpTo(_settings.TeamSize, out message);
                Flash(ok
                    ? MinText.Lang == 0
                        ? message
                        : L("", "Deployed — squad " + Core.BodyguardSpawnService.FollowerCount(),
                            "生成しました — 現在 " + Core.BodyguardSpawnService.FollowerCount() + " 名",
                            "Вызваны — отряд " + Core.BodyguardSpawnService.FollowerCount())
                    : L(message, "Deploy failed — see min.log",
                        "生成に失敗しました（min.log 参照）", "Вызов не удался — см. min.log"), !ok);
                MinAudio.Play(ok ? MinSound.Primary : MinSound.Error);
            }
            if (MinDraw.Ghost(new Rect(x + width - 122f, y, 58f, MinTheme.ActionHeight),
                    L("集结", "Regroup", "集合", "Сбор")))
            {
                bool ok = Core.BodyguardSpawnService.Regroup(out string message);
                Flash(ok
                        ? L(message, "Squad regrouped", "集合しました", "Отряд собран")
                        : L(message, "Regroup failed — see min.log",
                            "集合に失敗しました（min.log 参照）", "Сбор не удался — см. min.log"), !ok);
                MinAudio.Play(MinSound.Tap);
            }
            if (MinDraw.Ghost(new Rect(x + width - 60f, y, 60f, MinTheme.ActionHeight),
                    L("解散", "Dismiss", "解散", "Отпустить")))
            {
                bool ok = Core.BodyguardSpawnService.Dismiss(out string message);
                Flash(ok
                        ? L(message, "Squad dismissed", "解散しました", "Отряд распущен")
                        : L(message, "Dismiss failed — see min.log",
                            "解散に失敗しました（min.log 参照）", "Не удалось распустить — см. min.log"), !ok);
                MinAudio.Play(MinSound.Tap);
            }
            y += MinTheme.ActionHeight + 16f;

            GroupTitle(panel, ref y, L("队伍", "Squad", "小隊", "Отряд"), StatusText());
            y = Card(panel, y, RowCount(0), (row, rowY) =>
            {
                switch (row)
                {
                    case 0:
                        Toggle(panel, rowY, MinTheme.Blue, L("自", "A", "自", "А"),
                            L("随战局自动生成", "Auto-deploy on raid start",
                                "レイド開始時に自動生成", "Авто-вызов при старте рейда"),
                            L("进图就不用管；手动生成按钮始终可用",
                                "Auto at raid start; button too",
                                "開始時は自動、手動も可",
                                "Авто на старте; кнопка тоже"),
                            ref _settings.AutoSpawn);
                        break;
                    case 1:
                        Pill(panel, rowY, MinTheme.Green, L("队", "F", "隊", "С"),
                            L("跟随编队", "Follow formation", "隊列に追従", "Строй и следование"),
                            L("V 字三槽位，掉队自动补位",
                                "V slots, auto re-slot",
                                "V字3枠、遅れは自動で戻す",
                                "V-слоты, авто-возврат"),
                            TeamLabels(), ref _settings.TeamSize, 1, true);
                        break;
                    case 2:
                        Toggle(panel, rowY, MinTheme.Orange, L("火", "G", "射", "О"),
                            L("自主开火", "Auto-fire", "自動射撃", "Авто-огонь"),
                            L("看见就打；枪线过你身上先侧移再打",
                                "Fires on sight, clears your line",
                                "見たら撃つ。射線は先に横移動",
                                "Стреляют, сходят с линии"),
                            ref _settings.AutoFire);
                        break;
                    default:
                        Toggle(panel, rowY, MinTheme.Red, L("疗", "H", "治", "Л"),
                            L("自我治疗", "Self-heal", "自己治療", "Само-лечение"),
                            L("残血包扎、骨折手术、有药打针",
                                "Bandage, surgery, stims when hurt",
                                "包帯・手術・注射を自分で",
                                "Бинты, операция, уколы"),
                            ref _settings.SelfHeal);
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
            if (MinDraw.Primary(primary,
                    L("发放到背包", "Grant to inventory", "インベントリに支給", "Выдать в инвентарь"),
                    L("只放勾选的，不覆盖已有物品",
                        "Only checked; never overwrites",
                        "選択分のみ、上書きしない",
                        "Только отмеченное, без перезаписи")))
            {
                var log = new System.Action<string>(m => SentinelMinPlugin.Log.LogInfo(m));

                // 五个子页签各发各的：谁被勾了就发谁，互不影响。
                bool medOk = Core.MedGrantService.Grant(_settings, log, out string medMessage);
                bool foodOk = Core.FoodGrantService.Grant(_settings, log, out string foodMessage);
                bool ammoOk = Core.AmmoGrantService.Grant(_settings, log, out string ammoMessage);
                bool nadeOk = Core.GrenadeGrantService.Grant(_settings, log, out string nadeMessage);
                bool valOk = Core.ValuableGrantService.Grant(_settings, log, out string valMessage);

                int medCount = Core.MedGrantService.LastGranted;
                int foodCount = Core.FoodGrantService.LastGranted;
                int ammoCount = Core.AmmoGrantService.LastGranted;
                int nadeCount = Core.GrenadeGrantService.LastGranted;
                int valCount = Core.ValuableGrantService.LastGranted;

                bool ok = medOk || foodOk || ammoOk || nadeOk || valOk;
                int total = medCount + foodCount + ammoCount + nadeCount + valCount;

                int selectedTotal = 0;
                for (int i = 0; i < _settings.MedCounts.Length; i++) selectedTotal += _settings.MedCounts[i];
                for (int i = 0; i < _settings.FoodCounts.Length; i++) selectedTotal += _settings.FoodCounts[i];
                for (int i = 0; i < _settings.AmmoCounts.Length; i++) selectedTotal += _settings.AmmoCounts[i];
                for (int i = 0; i < _settings.GrenadeCounts.Length; i++) selectedTotal += _settings.GrenadeCounts[i];
                for (int i = 0; i < _settings.ValuableCounts.Length; i++) selectedTotal += _settings.ValuableCounts[i];

                string detail = DetailLine(medCount, foodCount, ammoCount, nadeCount, valCount);
                string message = ok
                    ? L("已发放 " + total + " 件（" + detail + "）",
                        "Granted " + total + " items (" + detail + ")",
                        total + " 個支給（" + detail + "）",
                        "Выдано " + total + " шт. (" + detail + ")")
                    : selectedTotal <= 0
                        ? L("先在右边把数量选成 ×1 ~ ×3（现在全是 ×0）",
                            "Pick ×1–×3 on the right first (all are ×0)",
                            "右の数量を ×1〜×3 にしてください（今はすべて ×0）",
                            "Сначала выберите ×1–×3 справа (сейчас всё ×0)")
                        : L(medMessage ?? foodMessage ?? ammoMessage ?? nadeMessage ?? valMessage
                                ?? "没有可发放的物品，看日志 min.log",
                            "Nothing was granted — see min.log",
                            "支給できる物がありません（min.log 参照）",
                            "Ничего не выдано — см. min.log");

                Flash(message, !ok);
                MinAudio.Play(ok ? MinSound.Primary : MinSound.Error);
            }
            if (MinDraw.Ghost(new Rect(x + width - 68f, y, 68f, MinTheme.ActionHeight),
                    L("全选", "All", "全選択", "Все")))
            {
                // 只勾当前子页签：看不见的清单被一起勾上，玩家会以为漏发或者发多了。
                int[] current = CurrentCounts();
                for (int i = 0; i < current.Length; i++) current[i] = 3;
                MinAudio.Play(MinSound.Tap);
            }
            y += MinTheme.ActionHeight + 16f;

            // 子页签：五格均分铺满（右侧不留空），比顶部主页签矮 10px、字号小 1px，层级分得开
            int picked = MinDraw.Segment(new Rect(x, y, width, SubTabHeight), ItemTabs(), _settings.ItemTab, 11);
            if (picked != _settings.ItemTab)
            {
                _settings.ItemTab = picked;
                _statusText = string.Empty;
                MinAudio.Play(MinSound.Tab);
            }
            y += SubTabHeight + 14f;

            string[] counts = CountLabels();

            switch (_settings.ItemTab)
            {
                case 0:
                    GroupTitle(panel, ref y, L("医疗物品", "Medical", "医療品", "Медикаменты"), PageMeta(GrantHint()));
                    y = Card(panel, y, 6, (row, rowY) =>
                    {
                        switch (row)
                        {
                            case 0: Pill(panel, rowY, MinTheme.Orange, L("急", "I", "急", "И"),
                                L("IFAK 急救包", "IFAK first-aid kit", "IFAK 救急キット", "IFAK аптечка"),
                                L("轻量回血，止血", "Light heal, stops bleeding", "軽い回復と止血", "Лечение и стоп-кровь"),
                                counts, ref _settings.MedCounts[0]); break;
                            case 1: Pill(panel, rowY, MinTheme.Indigo, L("手", "S", "手", "Х"),
                                L("Grizzly 手术包", "Grizzly surgery kit", "Grizzly 手術キット", "Grizzly хирург. набор"),
                                L("自己或队友手术，处理黑肢", "Surgery, blacked limbs",
                                    "手術・黒くなった部位", "Операция, чёрные части"),
                                counts, ref _settings.MedCounts[1]); break;
                            case 2: Pill(panel, rowY, MinTheme.Green, L("注", "P", "注", "П"),
                                L("Propital 注射器", "Propital stim", "プロピタル注射器", "Пропитал (стимулятор)"),
                                L("持续回血 + 抗掉血", "Heal over time, anti-bleed",
                                    "継続回復と出血抑制", "HoT-лечение, стоп-кровь"),
                                counts, ref _settings.MedCounts[2]); break;
                            case 3: Pill(panel, rowY, MinTheme.Cyan, L("肾", "Ad", "ア", "Ад"),
                                L("肾上腺素", "Adrenaline", "アドレナリン", "Адреналин"),
                                L("恢复体力、止痛、抗疲劳", "Stamina + anti-fatigue",
                                    "体力・鎮痛・疲労耐性", "Выносливость, обезбол"),
                                counts, ref _settings.MedCounts[3]); break;
                            case 4: Pill(panel, rowY, MinTheme.Red, L("板", "Sp", "副", "Ш"),
                                L("夹板（骨折）", "Splint (fracture)", "添え木（骨折）", "Шина (перелом)"),
                                L("治骨折，不用手术包", "Fix fractures, no kit",
                                    "手術なしで骨折を治す", "Перелом без набора"),
                                counts, ref _settings.MedCounts[4]); break;
                            default: Pill(panel, rowY, MinTheme.Brown, L("负", "M", "重", "М"),
                                L("MULE 注射器（负重）", "MULE stim (weight)", "MULE 注射器（重量）", "MULE (вес)"),
                                L("临时提升负重上限", "Temporary weight boost",
                                    "重量上限を一時的に", "Временно + к весу"),
                                counts, ref _settings.MedCounts[5]); break;
                        }
                    });
                    break;

                case 1:
                    GroupTitle(panel, ref y, L("食品与饮水", "Food & water", "食料と水", "Еда и вода"),
                        PageMeta(GrantHint()));
                    y = Card(panel, y, 4, (row, rowY) =>
                    {
                        switch (row)
                        {
                            case 0: Pill(panel, rowY, MinTheme.Indigo, L("水", "W", "水", "В"),
                                L("瓶装水（0.6L）", "Bottled water (0.6L)", "ボトルウォーター（0.6L）", "Бутылка воды (0,6 л)"),
                                L("补水 100，最便宜的续命水", "Hydration 100, cheapest lifeline",
                                    "水分 100・一番安い命綱", "Гидратация 100, дешевле некуда"),
                                counts, ref _settings.FoodCounts[0]); break;
                            case 1: Pill(panel, rowY, MinTheme.Cyan, L("净", "A", "浄", "О"),
                                L("Aquamari 净水瓶", "Aquamari bottle", "Aquamari 浄水ボトル", "Aquamari (фляга)"),
                                L("补水 100，可重复灌装", "Hydration 100, refillable",
                                    "水分 100・詰め替え可", "Гидратация 100, многоразовая"),
                                counts, ref _settings.FoodCounts[1]); break;
                            case 2: Pill(panel, rowY, MinTheme.Orange, L("粮", "R", "糧", "П"),
                                L("军用干粮", "Army ration", "軍用レーション", "Армейский паёк"),
                                L("能量 100，耐久高、好携带", "Energy 100, light and durable",
                                    "エネルギー 100・軽くて丈夫", "Энергия 100, лёгкий и прочный"),
                                counts, ref _settings.FoodCounts[2]); break;
                            default: Pill(panel, rowY, MinTheme.Brown, L("罐", "T", "缶", "Т"),
                                L("炖牛肉罐头", "Beef stew can", "ビーフシチュー缶", "Тушёнка"),
                                L("能量 100，占格大但量大", "Energy 100, bulky but filling",
                                    "エネルギー 100・場所は取る", "Энергия 100, место ест"),
                                counts, ref _settings.FoodCounts[3]); break;
                        }
                    });
                    break;

                case 2:
                    DrawBulletMode(panel, ref y);
                    GroupTitle(panel, ref y, L("常用弹药", "Common ammo", "常用弾薬", "Ходовые патроны"),
                        PageMeta(L("1 组 = 120 发", "1 pack = 120 rounds", "1 組 = 120 発", "1 пачка = 120 патр.")));
                    y = Card(panel, y, 4, (row, rowY) =>
                    {
                        switch (row)
                        {
                            case 0: Pill(panel, rowY, MinTheme.Orange, L("545", "545", "545", "545"),
                                L("5.45×39 BS", "5.45x39 BS", "5.45×39 BS", "5.45×39 БС"),
                                L("穿透 51，AK 系万金油", "Pen 51, the AK all-rounder",
                                    "貫通 51・AK の万能弾", "Пробитие 51, универсал для АК"),
                                counts, ref _settings.AmmoCounts[0]); break;
                            case 1: Pill(panel, rowY, MinTheme.Indigo, L("556", "556", "556", "556"),
                                L("5.56×45 M855A1", "5.56x45 M855A1", "5.56×45 M855A1", "5.56×45 M855A1"),
                                L("穿透 47，M4 系首选", "Pen 47, go-to for M4",
                                    "貫通 47・M4 系の定番", "Пробитие 47, выбор для M4"),
                                counts, ref _settings.AmmoCounts[1]); break;
                            case 2: Pill(panel, rowY, MinTheme.Green, L("762", "762", "762", "762"),
                                L("7.62×39 BP", "7.62x39 BP", "7.62×39 BP", "7.62×39 БП"),
                                L("穿透 47，AKM 性价比之王", "Pen 47, best value on AKM",
                                    "貫通 47・AKM で一番安い", "Пробитие 47, лучший выбор для АКМ"),
                                counts, ref _settings.AmmoCounts[2]); break;
                            default: Pill(panel, rowY, MinTheme.Cyan, L("919", "919", "919", "919"),
                                L("9×19 AP 6.3", "9x19 AP 6.3", "9×19 AP 6.3", "9×19 AP 6.3"),
                                L("穿透 30，手枪也能打硬甲", "Pen 30, pistols punch armor",
                                    "貫通 30・拳銃でも硬い鎧に", "Пробитие 30, пистолет против брони"),
                                counts, ref _settings.AmmoCounts[3]); break;
                        }
                    });
                    break;

                case 3:
                    GroupTitle(panel, ref y, L("投掷物", "Throwables", "投擲物", "Гранаты"), PageMeta(GrantHint()));
                    y = Card(panel, y, 4, (row, rowY) =>
                    {
                        switch (row)
                        {
                            case 0: Pill(panel, rowY, MinTheme.Red, L("F1", "F1", "F1", "Ф1"),
                                L("F-1 手雷", "F-1 grenade", "F-1 手榴弾", "Граната Ф-1"),
                                L("破片多，杀伤半径大", "Lots of frag, wide radius",
                                    "破片多め・範囲広い", "Много осколков, большой радиус"),
                                counts, ref _settings.GrenadeCounts[0]); break;
                            case 1: Pill(panel, rowY, MinTheme.Orange, L("M67", "M67", "M67", "M67"),
                                L("M67 手雷", "M67 grenade", "M67 手榴弾", "Граната M67"),
                                L("引信短，室内更好用", "Short fuse, good indoors",
                                    "短い信管・室内向き", "Короткий запал, хорош в помещениях"),
                                counts, ref _settings.GrenadeCounts[1]); break;
                            case 2: Pill(panel, rowY, MinTheme.Brown, L("VOG", "VOG", "VOG", "ВОГ"),
                                L("VOG-25", "VOG-25", "VOG-25", "ВОГ-25"),
                                L("下挂榴弹，40mm 系", "Underbarrel 40mm round",
                                    "グレネードランチャー用", "Выстрел 40 мм"),
                                counts, ref _settings.GrenadeCounts[2]); break;
                            default: Pill(panel, rowY, MinTheme.Cyan, L("烟", "Sm", "煙", "Дым"),
                                L("RDG-2B 烟雾弹", "RDG-2B smoke", "RDG-2B 発煙手榴弾", "Дымовая RDG-2B"),
                                L("遮蔽视野，撤离时救命", "Blocks line of sight",
                                    "視界を遮る・離脱用", "Закрывает обзор при отходе"),
                                counts, ref _settings.GrenadeCounts[3]); break;
                        }
                    });
                    break;

                default:
                    GroupTitle(panel, ref y, L("贵重物品", "Valuables", "貴重品", "Ценности"),
                        PageMeta(L("硬通货，换钱 / 升级藏身处", "Hard currency / hideout",
                            "換金・ハイドアウト強化", "Валюта и улучшения убежища")));
                    y = Card(panel, y, 4, (row, rowY) =>
                    {
                        switch (row)
                        {
                            case 0: Pill(panel, rowY, MinTheme.Orange, L("币", "B", "枚", "Б"),
                                L("实体比特币", "Physical bitcoin", "物理ビットコイン", "Физический биткоин"),
                                L("0.2BTC，跳蚤硬通货", "0.2 BTC, flea staple",
                                    "0.2BTC、フリマ定番", "0,2 BTC, ходовая валюта"),
                                counts, ref _settings.ValuableCounts[0]); break;
                            case 1: Pill(panel, rowY, MinTheme.Indigo, L("卡", "G", "画", "В"),
                                L("显卡", "Graphics card", "グラフィックカード", "Видеокарта"),
                                L("藏身处矿机 / 高价卖出", "Hideout miner / resale",
                                    "採掘・高値売却", "Майнинг / высокая цена"),
                                counts, ref _settings.ValuableCounts[1]); break;
                            case 2: Pill(panel, rowY, MinTheme.Brown, L("表", "R", "時", "Ч"),
                                L("劳力士（金表）", "Roler (gold watch)", "ロレックス（金時計）", "Roler (золотые часы)"),
                                L("Roler，稳定高价", "Roler, steady price",
                                    "Roler、安定した高値", "Roler, стабильно дорого"),
                                counts, ref _settings.ValuableCounts[2]); break;
                            default: Pill(panel, rowY, MinTheme.Cyan, L("仪", "L", "透", "Л"),
                                L("LEDX 皮肤透照仪", "LEDX skin transilluminator", "LEDX 皮膚透過光照射器", "LEDX просвечиватель кожи"),
                                L("单格最高价值，换钱首选", "Best value per slot",
                                    "1マス最高値・換金向け", "Лучшая цена за слот"),
                                counts, ref _settings.ValuableCounts[3]); break;
                        }
                    });
                    break;
            }

            return y;
        }

        /// <summary>子页签高度：比主页签（MinTheme.SegHeight）矮 10px。</summary>
        private const float SubTabHeight = 30f;

        private static string[] ItemTabs()
        {
            return new[]
            {
                L("医疗", "Medical", "医療品", "Медикаменты"),
                L("食品", "Food", "食品", "Еда"),
                L("弹药", "Ammo", "弾薬", "Патроны"),
                L("手雷", "Grenades", "手榴弾", "Гранаты"),
                L("贵重", "Valuables", "貴重品", "Ценности"),
            };
        }

        private static string GrantHint()
        {
            return L("勾选数量后点上方「发放」", "Pick amounts, then Grant",
                "数量を選んで「支給」", "Выберите кол-во, затем «Выдать»");
        }

        /// <summary>当前子页签对应的计数组（数组是引用，改它就是改设置）。</summary>
        private int[] CurrentCounts()
        {
            switch (_settings.ItemTab)
            {
                case 1: return _settings.FoodCounts;
                case 2: return _settings.AmmoCounts;
                case 3: return _settings.GrenadeCounts;
                case 4: return _settings.ValuableCounts;
                default: return _settings.MedCounts;
            }
        }

        /// <summary>发放结果里只列非零类别，避免提示行太长。</summary>
        private static string DetailLine(int med, int food, int ammo, int nade, int val)
        {
            var parts = new System.Collections.Generic.List<string>(5);
            if (med > 0) parts.Add(L("医疗 " + med, "med " + med, "医療 " + med, "мед. " + med));
            if (food > 0) parts.Add(L("食品 " + food, "food " + food, "食品 " + food, "еда " + food));
            if (ammo > 0) parts.Add(L("弹药 " + ammo + " 叠", "ammo " + ammo + " stacks",
                "弾薬 " + ammo + " 束", "патр. " + ammo + " ст."));
            if (nade > 0) parts.Add(L("手雷 " + nade, "nades " + nade, "手榴弾 " + nade, "гран. " + nade));
            if (val > 0) parts.Add(L("贵重 " + val, "valuables " + val, "貴重品 " + val, "цен. " + val));
            return parts.Count == 0 ? L("无", "none", "なし", "нет") : string.Join(" · ", parts.ToArray());
        }
        private float DrawRepair(Rect panel, float y)
        {
            float width = panel.width - 32f;
            float x = panel.x + 16f;

            var primary = new Rect(x, y, width - 90f, MinTheme.ActionHeight);
            if (MinDraw.Primary(primary,
                    L("立即应用", "Apply now", "今すぐ適用", "Применить"),
                    L("对当前身上的装备生效", "Takes effect on worn gear",
                        "装備中の物に効果", "Действует на надетое снаряжение")))
            {
                if (!Core.RepairEnhanceService.InRaidNow)
                {
                    // 进图头一两秒 world.MainPlayer 还没赋值，玩家其实已经在局里了，先强刷一次再判。
                    Core.MinGameState.RefreshLocalPlayer();
                }

                if (!Core.RepairEnhanceService.InRaidNow)
                {
                    // 服务只在战局内写，驻留状态（藏身处/仓库）一个字段都不碰。
                    Flash(L("需要进入战局后使用（仓库与藏身处不生效）",
                        "Use this inside a raid (stash/hideout do nothing)",
                        "レイド内で使用（倉庫・ハイドアウト無効）",
                        "Используйте в рейде (убежище и склад не работают)"), true);
                    MinAudio.Play(MinSound.Error);
                }
                else
                {
                    int written = Core.RepairEnhanceService.Apply(_settings);
                    int repaired = Core.RepairEnhanceService.Repaired;
                    var status = Core.RepairEnhanceService.LastStatus;

                    string hint;
                    bool bad = false;

                    if (written > 0 && repaired > 0)
                    {
                        hint = L("已强化 " + written + " 件 · 补满 " + repaired + " 件耐久",
                            "Enhanced " + written + " · refilled " + repaired + " durability",
                            written + " 件を強化・" + repaired + " 件を耐久回復",
                            "Усилено " + written + " · восстановлено " + repaired);
                    }
                    else if (written > 0)
                    {
                        hint = L("已写入 " + written + " 件装备", "Wrote buffs to " + written + " items",
                            written + " 件に効果を書き込み", "Записано на " + written + " предметов");
                    }
                    else if (repaired > 0)
                    {
                        hint = L("已补满 " + repaired + " 件装备耐久", "Refilled " + repaired + " items",
                            repaired + " 件の耐久を回復", "Восстановлена прочность " + repaired + " предметов");
                    }
                    else if (status == Core.RepairEnhanceService.ApplyStatus.NoEquipment)
                    {
                        hint = L("读不到装备栏（换图或重进战局后重试）",
                            "Gear slots unreadable (retry after reload)",
                            "装備スロットを読めません（再入場で再試行）",
                            "Слоты недоступны (повторите после перезахода)");
                        bad = true;
                    }
                    else if (status == Core.RepairEnhanceService.ApplyStatus.NoPlayer || status == Core.RepairEnhanceService.ApplyStatus.NoWorld)
                    {
                        hint = L("还没进战局，读不到本机玩家", "Not in a raid — local player not found",
                            "レイド外のためプレイヤーを取得できません", "Не в рейде — игрок не найден");
                        bad = true;
                    }
                    else
                    {
                        // 装备都在、已经满耐久也带着目标附魔：这不是错误。
                        hint = L("已是最佳状态，没有需要补的件", "Already at best state, nothing to do",
                            "すでに最適な状態です", "Уже всё в лучшем виде");
                    }

                    Flash(hint, bad);
                    MinAudio.Play(bad ? MinSound.Error : MinSound.Primary);
                }
            }
            if (MinDraw.Ghost(new Rect(x + width - 84f, y, 84f, MinTheme.ActionHeight),
                    L("清除强化", "Clear", "強化解除", "Очистить")))
            {
                int cleared = Core.RepairEnhanceService.Clear();
                Flash(cleared > 0
                    ? L("已清除 " + cleared + " 件强化", "Cleared buffs on " + cleared + " items",
                        cleared + " 件の強化を解除", "Снято с " + cleared + " предметов")
                    : L("没有可清除的强化", "Nothing to clear", "解除する強化はありません", "Нечего снимать"));
                MinAudio.Play(MinSound.Tap);
            }
            y += MinTheme.ActionHeight + 16f;

            GroupTitle(panel, ref y, L("装备强化", "Gear enhancement", "装備強化", "Усиление снаряжения"),
                PageMeta(_settings.Enhance
                    ? L("已应用 " + Core.RepairEnhanceService.Applied + " 件",
                        "Applied on " + Core.RepairEnhanceService.Applied + " items",
                        Core.RepairEnhanceService.Applied + " 件に適用中",
                        "Применено к " + Core.RepairEnhanceService.Applied)
                    : L("已关闭", "Off", "オフ", "Выкл")));

            y = Card(panel, y, RowCount(2), (row, rowY) =>
            {
                switch (row)
                {
                    case 0: Toggle(panel, rowY, MinTheme.Blue, L("启", "On", "有", "Вк"),
                        L("启用", "Enable", "有効", "Включить"),
                        L("给身上的武器与护甲写入原版维修附魔",
                            "Native repair buffs on gear",
                            "武器と防具に本来の効果を書く",
                            "Штатные баффы ремонта"),
                        ref _settings.Enhance); break;
                    case 1: Pill(panel, rowY, MinTheme.Indigo, L("强", "Lv", "強", "Ур"),
                        L("强度", "Strength", "強度", "Уровень"),
                        L("8% · 12% · 15%", "8% · 12% · 15%", "8%・12%・15%", "8% · 12% · 15%"),
                        GradeLabels(), ref _settings.Grade); break;
                    case 2: Toggle(panel, rowY, MinTheme.Orange, L("散", "Sp", "散", "Рз"),
                        L("武器 · 散布", "Weapon · spread", "武器・弾丸散布", "Оружие · разброс"),
                        L("射击偏差缩小（与卡壳防护二选一）",
                            "Tighter spread (or jam guard)",
                            "ばらつき低減（ジャムと排他）",
                            "Разброс меньше (или клин)"),
                        ref _settings.Spread); break;
                    case 3: Toggle(panel, rowY, MinTheme.Orange, L("卡", "Jm", "詰", "Кл"),
                        L("武器 · 卡壳防护", "Weapon · jam guard", "武器・ジャム防止", "Оружие · защита от клина"),
                        L("压低卡壳概率（与散布二选一）", "Lower jam chance (or spread)",
                            "ジャム率低減（散布と排他）", "Меньше клин (или разброс)"),
                        ref _settings.Jam); break;
                    case 4: Toggle(panel, rowY, MinTheme.Green, L("减", "Ar", "減", "Бр"),
                        L("护甲 · 减伤", "Armor · damage reduction", "防具・ダメージ軽減", "Броня · снижение урона"),
                        L("受击伤害减少（护甲与插板都吃）", "Less incoming damage (plates too)",
                            "被ダメージ軽減（プレート含む）", "Меньше урона (и плиты)"),
                        ref _settings.Armor); break;
                    case 5: Toggle(panel, rowY, MinTheme.Red, L("无", "∞", "無", "∞"),
                        L("永不失效", "Never expires", "無期限", "Не истекает"),
                        L("关掉则耐久掉到阈值时强化消失", "Off = fades at low durability",
                            "オフだと耐久低下で消える", "Выкл — спадёт при износе"),
                        ref _settings.Forever); break;
                    case 6: Toggle(panel, rowY, MinTheme.Cyan, L("修", "Wp", "耐", "Пр"),
                        L("武器 · 补满耐久", "Weapon · refill durability", "武器・耐久を全回復", "Оружие · прочность"),
                        L("把手上的枪耐久直接补到 100%，不经修理算法",
                            "Gun durability to 100% directly",
                            "銃の耐久を100%に直接設定",
                            "Прочность оружия сразу 100%"),
                        ref _settings.RepairWeapon); break;
                    default: Toggle(panel, rowY, MinTheme.Green, L("甲", "Pt", "甲", "Бр"),
                        L("护甲 · 补满耐久", "Armor · refill durability", "防具・耐久を全回復", "Броня · прочность"),
                        L("护甲与插板耐久补到最大", "Armor and plate durability to max",
                            "防具とプレートの耐久を最大に", "Прочность брони и плит на макс"),
                        ref _settings.RepairArmor); break;
                }
            });

            return y;
        }

        /// <summary>设置页：语言 / 音效 / 诊断，加上「恢复默认」与「关闭」。</summary>
        private float DrawSettings(Rect panel, float y)
        {
            float width = panel.width - 32f;
            float x = panel.x + 16f;

            var primary = new Rect(x, y, width - 74f, MinTheme.ActionHeight);
            if (MinDraw.Primary(primary,
                    L("恢复默认", "Reset defaults", "初期設定に戻す", "Сбросить настройки"),
                    L("只重置功能选项，保留语言与页签",
                        "Options only; keeps language and tab",
                        "機能のみ初期化。言語とタブは保持",
                        "Только параметры; язык и вкладка сохраняются")))
            {
                ResetDefaults();
                Flash(L("已恢复默认设置", "Defaults restored", "初期設定に戻しました", "Настройки сброшены"));
                MinAudio.Play(MinSound.Primary);
            }
            if (MinDraw.Ghost(new Rect(x + width - 68f, y, 68f, MinTheme.ActionHeight),
                    L("关闭", "Close", "閉じる", "Закрыть")))
            {
                Visible = false;
                Flush();
                MinAudio.Play(MinSound.Close);
                return y;
            }
            y += MinTheme.ActionHeight + 16f;

            GroupTitle(panel, ref y, L("界面", "Interface", "表示", "Интерфейс"),
                PageMeta(L("v" + Shared.BuildInfo.Version + " · 立即生效",
                    "v" + Shared.BuildInfo.Version + " · applies instantly",
                    "v" + Shared.BuildInfo.Version + "・即時反映",
                    "v" + Shared.BuildInfo.Version + " · сразу")));

            y = Card(panel, y, RowCount(3), (row, rowY) =>
            {
                switch (row)
                {
                    case 0:
                        LanguageRow(panel, rowY);
                        break;
                    case 1:
                        Toggle(panel, rowY, MinTheme.Cyan, L("声", "Snd", "音", "Зв"),
                            L("面板音效", "Panel sound", "パネル効果音", "Звуки панели"),
                            L("iOS 26 口径的轻点击声，跟着面板一起关",
                                "Light iOS-style click, with panel",
                                "iOS風の軽いクリック音、パネル連動",
                                "Лёгкий клик в стиле iOS 26"),
                            ref _settings.Sound);
                        break;
                    default:
                        Toggle(panel, rowY, MinTheme.Orange, L("诊", "Log", "診", "Лог"),
                            L("诊断日志", "Diagnostic log", "診断ログ", "Диагностический лог"),
                            L("点了没命中时写 min.log，排查用",
                                "Writes UI misses to min.log for triage",
                                "クリック外れを min.log へ",
                                "Промахи кликов → min.log"),
                            ref _settings.Diagnostics);
                        break;
                }
            });

            GroupTitle(panel, ref y, L("社区", "Community", "コミュニティ", "Сообщество"), string.Empty);
            y = Card(panel, y, 1, (row, rowY) => LinkRow(panel, rowY));
            // 语言行多出来的 14px 在这里吃掉，卡片高度按 RowCount 算的那部分不受影响
            return y + 0f;
        }

        /// <summary>
        /// 语言行：标题在上、四段铺在下（四语塞进行尾的时候标题只剩 20px，会挤成一条细缝）。
        /// </summary>
        private void LanguageRow(Rect panel, float y)
        {
            float x = panel.x + 14f;
            float width = panel.width - 28f;

            MinDraw.Chip(new Rect(x + 14f, y + 15f, 28f, 28f), MinTheme.Blue, L("语", "Aa", "言", "Яз"));
            MinDraw.Text(new Rect(x + 54f, y + 9f, width - 68f, 18f),
                L("语言", "Language", "言語", "Язык"), 13, MinTheme.LabelPrimary,
                TextAnchor.MiddleLeft, FontStyle.Bold);

            var rect = new Rect(x + 54f, y + 31f, width - 68f, 28f);
            int picked = MinDraw.Segment(rect, MinText.LanguageNames,
                Mathf.Clamp(_settings.Lang, 0, MinText.LanguageCount - 1), 11);
            if (picked != _settings.Lang)
            {
                _settings.Lang = picked;
                MinText.Lang = picked;
                _statusText = string.Empty;
                MinAudio.Play(MinSound.Tab);
            }
        }

        /// <summary>恢复默认：功能项回到出厂值，语言与当前页签保留（否则手一抖就得重新找回来）。</summary>
        private void ResetDefaults()
        {
            _settings.AutoSpawn = true;
            _settings.AutoFire = true;
            _settings.SelfHeal = true;
            _settings.Sound = true;
            _settings.Diagnostics = false;
            _settings.TeamSize = 3;
            _settings.MedCounts = new[] { 2, 1, 2, 1, 2, 1 };
            _settings.ValuableCounts = new[] { 1, 1, 1, 1 };
            _settings.Enhance = true;
            _settings.Spread = true;
            _settings.Jam = false;
            _settings.Armor = true;
            _settings.Forever = true;
            _settings.Grade = 1;
            _settings.RepairWeapon = true;
            _settings.RepairArmor = true;
        }

        // ── 语言相关的行内选项 ────────────────────────────────
        private static string[] TeamLabels()
        {
            // 顺序固定为「3 / 2 / 1」，与 Pill 的 reversed 对应。
            return MinText.Lang == 0 ? new[] { "3 人", "2 人", "1 人" } : new[] { "3", "2", "1" };
        }

        private static string[] GradeLabels()
        {
            switch (MinText.Lang)
            {
                case 1: return new[] { "Common", "Fine", "Max" };
                case 2: return new[] { "通常", "上質", "極致" };
                case 3: return new[] { "Обыч.", "Хор.", "Макс." };
                default: return new[] { "普通", "精良", "极致" };
            }
        }

        private static string[] CountLabels()
        {
            return new[] { "×0", "×1", "×2", "×3" };
        }

        // ── 组件 ───────────────────────────────────────────────
        /// <summary>子弹模式卡片高度：标题行 + 三档分段 + 说明行 + 内边距。</summary>
        private const float BulletCardHeight = 92f;

        /// <summary>子弹模式整块占用的竖向空间（卡片 + 下方留白），ContentHeight 要算上。</summary>
        internal const float BulletCardBlock = BulletCardHeight + 16f;

        /// <summary>三档标签，顺序必须与 <see cref="Features.BulletMode"/> 的取值一致。</summary>
        private static string[] BulletModeLabels()
        {
            return new[]
            {
                L("普通", "Normal", "通常", "Обычные"),
                L("冲击", "Shockwave", "衝撃", "Ударные"),
                L("吸血", "Lifesteal", "吸血", "Вампир"),
            };
        }

        /// <summary>当前档位的说明：选中哪档就告诉玩家这档到底做什么，不然等于让玩家猜。</summary>
        private static string BulletModeHint(int mode)
        {
            switch (mode)
            {
                case 1:
                    return L("命中点 7 米内敌人受 18–70 钝击并被推开，不伤自己与队友。",
                        "Blunt 18-70 within 7 m plus knockback; never hits you or your squad.",
                        "着弾点 7m 以内の敵に 18–70 の打撃＋ノックバック。味方には無害。",
                        "18–70 урона в радиусе 7 м и отбрасывание; своих не задевает.");
                case 2:
                    return L("每发有效命中回复生命，上限 18/发；满血或未造成伤害不触发。",
                        "Heals up to 18 HP per real hit; no heal at full HP or on blocked shots.",
                        "有効命中ごとに最大 18 HP 回復。満タンや無効命中では発動しない。",
                        "До 18 HP за попадание; не срабатывает при полном HP или без урона.");
                default:
                    return L("原版弹道与伤害，不附加任何效果。",
                        "Vanilla ballistics and damage, no extra effect.",
                        "バニラの弾道とダメージ。追加効果なし。",
                        "Стандартная баллистика и урон, без эффектов.");
            }
        }

        private static string BulletModeLabel(int mode)
        {
            var labels = BulletModeLabels();
            int index = mode < 0 ? 0 : (mode > 2 ? 2 : mode);
            return labels[index];
        }

        private static Color BulletModeColor(int mode)
        {
            switch (mode)
            {
                case 1: return MinTheme.Orange;
                case 2: return MinTheme.Red;
                default: return MinTheme.LabelSecondary;
            }
        }

        /// <summary>每档一个音色：普通轻点、冲击低频「咚」、吸血上滑「吸」。</summary>
        private static MinSound BulletModeSound(int mode)
        {
            switch (mode)
            {
                case 1: return MinSound.Shock;
                case 2: return MinSound.Drain;
                default: return MinSound.Toggle;
            }
        }

        /// <summary>
        /// 子弹模式卡（只在「玩家 → 弹药」子页签出现）。
        /// 位置放在弹药列表上方：这一档只影响打出去的子弹，和弹药同屏最省一次跳转。
        /// </summary>
        private void DrawBulletMode(Rect panel, ref float y)
        {
            float x = panel.x + 14f;
            float width = panel.width - 28f;
            var card = new Rect(x, y, width, BulletCardHeight);
            MinDraw.Round(card, MinTheme.CardBg, MinTheme.CardRadius);

            MinDraw.Text(new Rect(x + 14f, y + 9f, width - 120f, 18f),
                L("子弹模式", "Bullet mode", "弾丸モード", "Режим пуль"),
                12, MinTheme.LabelPrimary, TextAnchor.MiddleLeft, FontStyle.Bold);

            MinDraw.Text(new Rect(x + width - 120f, y + 9f, 106f, 18f),
                BulletModeLabel(_settings.BulletMode), 12, BulletModeColor(_settings.BulletMode),
                TextAnchor.MiddleRight, FontStyle.Bold);

            int picked = MinDraw.Segment(new Rect(x + 12f, y + 33f, width - 24f, 26f),
                BulletModeLabels(), _settings.BulletMode, 11);
            if (picked != _settings.BulletMode)
            {
                _settings.BulletMode = picked;
                Features.BulletEffectRuntime.SyncFromSettings(picked); // 立刻生效，不用等下一帧
                MinAudio.Play(BulletModeSound(picked));                // 每档一个音色，听声就知道切到哪
            }

            MinDraw.Text(new Rect(x + 14f, y + 63f, width - 28f, 18f),
                BulletModeHint(_settings.BulletMode), 10, MinTheme.LabelTertiary);

            y += BulletCardBlock;
        }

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
            float height = rows * MinTheme.RowHeight + 2f + ExtraRowsHeight(rows);
            var card = new Rect(x, y, width, height);

            MinDraw.Round(card, MinTheme.CardBg, MinTheme.CardRadius);

            float rowY = y + 1f;
            for (int i = 0; i < rows; i++)
            {
                float rowH = RowHeight(i, rows);
                if (i > 0)
                {
                    MinDraw.Line(new Rect(x + 14f, rowY, width - 28f, 1f), MinTheme.Separator);
                }
                drawRow(i, rowY);
                rowY += rowH;
            }

            return y + height + 16f;
        }

        /// <summary>设置页第 0 行是语言行，比常规行高 <see cref="LanguageRowExtra"/>。</summary>
        private static float RowHeight(int row, int rows)
        {
            return MinTheme.RowHeight + (rows == 3 && row == 0 ? LanguageRowExtra : 0f);
        }

        private static float ExtraRowsHeight(int rows)
        {
            return rows == 3 ? LanguageRowExtra : 0f;
        }

        /// <summary>
        /// 单行外链（KOOK 频道）：整行可点，右侧另给一个明确按钮 ——
        /// 只留整行热区时用户会当成纯文字，点了没反应就以为坏了。
        /// </summary>
        private void LinkRow(Rect panel, float y)
        {
            float x = panel.x + 14f;
            float width = panel.width - 28f;

            MinDraw.Chip(new Rect(x + 14f, y + 15f, 28f, 28f), MinTheme.Cyan, "K");
            MinDraw.Text(new Rect(x + 54f, y + 11f, width - 150f, 18f),
                L("加入 KOOK 频道", "Join the KOOK channel", "KOOK に参加", "Вступить в KOOK"),
                13, MinTheme.LabelPrimary, TextAnchor.MiddleLeft, FontStyle.Bold);
            MinDraw.Text(new Rect(x + 54f, y + 30f, width - 150f, 14f), "kook.vip/nvTaEr", 10,
                MinTheme.LabelSecondary);

            bool open = MinDraw.Ghost(new Rect(x + width - 86f, y + 12f, 74f, 30f),
                L("打开", "Open", "開く", "Открыть"));
            if (!open)
            {
                open = MinDraw.TapRow(new Rect(x, y + 11f, width - 100f, MinTheme.RowHeight - 22f), false);
            }

            if (!open) return;

            OpenCommunity();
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
            string ready = MinText.Ready(Core.BodyguardSpawnService.FollowerCount(), _settings.TeamSize);
            if (string.IsNullOrEmpty(_statusText)) return ready;
            return Time.realtimeSinceStartup - _statusFlash < (_statusBad ? 8f : 3.5f) ? _statusText : ready;
        }

        /// <summary>
        /// 页脚：SPT 版本 / 社区入口 / 关闭提示。
        /// 社区放页脚是因为它跟当前页签无关 —— 四个页签都能看到，且不占设置页的行。
        /// </summary>
        private void DrawFooter(Rect panel, float y)
        {
            float x = panel.x + 20f;
            float width = panel.width - 40f;
            float third = width / 3f;

            MinDraw.Text(new Rect(x, y, third, 16f), "SPT " + Shared.BuildInfo.SptVersion, 10,
                MinTheme.LabelTertiary);

            var link = new Rect(x + third, y, third, 16f);
            MinDraw.Text(link, L("社区 KOOK", "KOOK", "KOOK", "KOOK"), 10,
                MinTheme.LabelSecondary, TextAnchor.MiddleCenter);
            if (MinDraw.TapRow(link, false))
            {
                OpenCommunity();
            }

            MinDraw.Text(new Rect(x + third * 2f, y, third, 16f),
                L("F7 收起", "F7 to hide", "F7 で閉じる", "F7 — скрыть"), 10,
                MinTheme.LabelTertiary, TextAnchor.MiddleRight);
        }

        /// <summary>打开官方频道：安装器与面板共用一个地址，别处不再散落联系方式。</summary>
        private void OpenCommunity()
        {
            try { Application.OpenURL(CommunityUrl); } catch { }
            Flash(L("已在浏览器打开频道", "Opened the channel in your browser",
                "ブラウザでチャンネルを開きました", "Канал открыт в браузере"));
            MinAudio.Play(MinSound.Tap);
        }
    }
}
