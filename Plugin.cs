using BepInEx;
using BepInEx.Logging;
using SentinelMin.UI;
using UnityEngine;

namespace SentinelMin
{
    /// <summary>
    /// SENTINEL MIN 客户端入口。
    ///
    /// 面板壳：F7 开/关，四个页签（保镖 / 玩家 / 维修 / 设置）。
    /// 功能接线按 `docs/MIN-功能范围.md` 的里程碑推进：
    ///   M2 = 保镖（决策模型 + 执行层 + 刷怪管线）
    ///   M3 = 玩家页（医疗发放）+ 维修页（原版维修附魔）
    /// </summary>
    [BepInPlugin(Shared.BuildInfo.PluginGuid, Shared.BuildInfo.ProductName, Shared.BuildInfo.Version)]
    [BepInProcess("EscapeFromTarkov.exe")]
    public sealed class SentinelMinPlugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log { get; private set; }
        internal static SentinelMinPlugin Instance { get; private set; }

        private MinPanel _panel;
        private BepInEx.Configuration.ConfigEntry<KeyCode> _toggleKey;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            // 默认 F7：完整版 SENTINEL 的菜单是 F8，两个一起装时不要抢同一个键。
            _toggleKey = Config.Bind("General", "ToggleKey", KeyCode.F7, "开关 MIN 面板的按键");

            try
            {
                Core.MinEventLog.Initialize(System.IO.Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location));
                Core.MinEventLog.Info("boot", Shared.BuildInfo.Describe() + " · 开关 " + _toggleKey.Value);
            Core.CompatLedger.Initialize(System.IO.Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location));
            }
            catch
            {
            }

            var settings = Core.MinSettings.Load();
            _panel = new MinPanel(settings);
            Core.BodyguardSpawnService.SetLogger(message => Logger.LogInfo(message));
            UI.MinAudio.Initialize(message => Logger.LogInfo(message));

            // 子弹模式：这是 Min 里第一处真正打 Harmony 补丁的地方（之前只有 CompatLedger 读别人的补丁）。
            // 装不上不影响面板与发放功能，只记一行日志。
            Features.BulletEffectRuntime.SyncFromSettings(settings.BulletMode);
            Features.BulletEffectPatches.Install();

            Log.LogInfo("[MIN] " + Shared.BuildInfo.Describe() + " 已加载；" + _toggleKey.Value + " 开关面板");
        }

        private bool _inRaid;
        private float _nextEventFlush;
        private float _autoSpawnAt;
        private int _autoSpawnTries;
        private bool _compatReported;

        private void Update()
        {
            Core.MinProfiler.BeginUpdate();
            TrackRaid();

            // 报告等插件全部加载完再写：Awake 阶段 Chainloader.PluginInfos 还可能不全。
            if (!_compatReported && Time.frameCount > 5)
            {
                _compatReported = true;
                Core.CompatLedger.WriteReport("session");
            }

            if (Time.realtimeSinceStartup >= _nextEventFlush)
            {
                _nextEventFlush = Time.realtimeSinceStartup + 5f;
                Core.MinEventLog.Flush();
            }
            Core.RepairEnhanceService.Tick(Core.MinSettings.Current);
            PushSettings();
            TickAutoSpawn();

            // 子弹模式：档位可能被面板或配置文件改过，每帧对齐一次（比较是整数，代价可忽略），
            // 顺便清掉过期的弹道登记项。
            Features.BulletEffectRuntime.SyncFromSettings(Core.MinSettings.Current.BulletMode);
            Features.BulletEffectRuntime.Tick();
            Features.BulletEffectRuntime.LogStatsIfDue(); // 诊断：每 10 秒一行 [MIN][子弹]

            if (Input.GetKeyDown(_toggleKey.Value))
            {
                SetPanelVisible(!_panel.Visible);
            }
            else if (_panel.Visible && Input.GetKeyDown(KeyCode.Escape))
            {
                SetPanelVisible(false);
            }

            // 局内 EFT 会把指针锁在屏幕中央（CursorSwitcher → CursorLockMode.Locked），
            // 纯 IMGUI 面板此时拿到的鼠标坐标永远停在屏幕中心，右侧面板的按钮根本点不到。
            // 面板可见期间每帧守护指针：看得见、不锁定；关闭时精确还原进图前的状态。
            ApplyCursor();

            Core.MinProfiler.EndUpdate();
        }

        private void SetPanelVisible(bool visible)
        {
            _panel.Visible = visible;
            UI.MinAudio.Play(visible ? UI.MinSound.Primary : UI.MinSound.Close);
            if (!visible) _panel.Flush();
            ApplyCursor();
            Log.LogInfo("[MIN] panel " + (visible ? "shown" : "hidden")
                        + " cursor=" + (visible ? "free" : "restored"));
        }

        private bool _cursorCaptured;
        private bool _savedCursorVisible;
        private CursorLockMode _savedCursorLockMode;

        /// <summary>
        /// 面板可见 → 接管鼠标（首次接管时记下原状态）；面板不可见 → 还原。
        /// 每帧都要调：EFT 的 CursorSwitcher 与别的 mod 都会重新锁指针，
        /// 只在打开的那一帧设一次会被立刻锁回去（免费版 MenuRenderer.KeepCursor 同理）。
        /// </summary>
        private void ApplyCursor()
        {
            if (_panel == null) return;

            if (_panel.Visible)
            {
                if (!_cursorCaptured)
                {
                    _savedCursorVisible = Cursor.visible;
                    _savedCursorLockMode = Cursor.lockState;
                    _cursorCaptured = true;
                }

                if (!Cursor.visible) Cursor.visible = true;
                if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
                return;
            }

            ReleaseCursor();
        }

        private void ReleaseCursor()
        {
            if (!_cursorCaptured) return;
            _cursorCaptured = false;
            Cursor.visible = _savedCursorVisible;
            Cursor.lockState = _savedCursorLockMode;
        }

        /// <summary>进图时初始化行为 AI，退图时清缓存；顺便把生成结果打到日志里。</summary>
        private void TrackRaid()
        {
            bool inRaid = Core.MinGameState.GameWorld != null;
            if (inRaid != _inRaid)
            {
                _inRaid = inRaid;
                if (inRaid)
                {
                    Core.CompatLedger.Note("raid", "enter " + Shared.BuildInfo.Version);
                    Core.BodyguardDoors.Reset();
                    Core.BotSpawnEngine.ResetBundleCache();
                    Core.BodyguardSpawnService.Initialize(message => Logger.LogInfo(message));
                    Features.BulletEffectRuntime.ResetRaidState(); // 上一局的 Shot 指针跨局无效
                    // 自动生成留 4 秒：等世界与 BotSpawner 就绪，避免开局那次必然失败。
                    _autoSpawnAt = Core.MinSettings.Current.AutoSpawn ? Time.time + 4f : 0f;
                    _autoSpawnTries = 0;
                }
                else
                {
                    _autoSpawnAt = 0f;
                    Core.BodyguardAiRegistry.Clear();
                    Features.BulletEffectRuntime.ResetRaidState();
                }
            }

            Core.BotSpawnResult result;
            while (Core.BodyguardSpawnService.TryConsumeResult(out result))
            {
                Logger.LogInfo($"[Min] spawn-result ok={result.Succeeded} role={result.Role} count={result.Count} msg={result.Message}");
            }
        }

        /// <summary>把面板开关同步进行为 AI：关掉「自主开火」就只走位，关掉「自我治疗」就不打药。</summary>
        private void PushSettings()
        {
            Core.MinSettings settings = Core.MinSettings.Current;
            if (settings == null) return;
            Core.BodyguardAiRuntime.FireEnabled = settings.AutoFire;
            Core.BodyguardAiRuntime.SelfHealEnabled = settings.SelfHeal;
        }

        private void TickAutoSpawn()
        {
            if (!_inRaid || _autoSpawnAt <= 0f || Time.time < _autoSpawnAt) return;
            _autoSpawnAt = 0f;
            string message;
            bool ok = Core.BodyguardSpawnService.SpawnUpTo(Core.MinSettings.Current.TeamSize, out message);
            Logger.LogInfo("[Min] auto-spawn ok=" + ok + " " + message);
            // BotSpawner 在世界完全起来之前解析不到（玩家日志 1205 行就是这种情况），
            // 失败后每 3 秒再试，最多 8 次（约 24 秒），不无限刷日志。
            if (!ok && _inRaid && _autoSpawnTries < 8)
            {
                _autoSpawnTries++;
                _autoSpawnAt = Time.time + 3f;
            }
        }

        private void OnGUI()
        {
            if (_panel == null || !_panel.Visible) return;
            try
            {
                _panel.Draw();
            }
            catch (System.Exception ex)
            {
                Log.LogWarning("[MIN] 面板绘制失败: " + ex);
                _panel.Visible = false;
                _panel.Flush();
            }
        }

        private void OnDestroy()
        {
            try
            {
                ReleaseCursor();
            }
            catch
            {
            }

            try
            {
                Core.CompatLedger.WriteReport("shutdown");
            }
            catch
            {
            }

            try
            {
                Core.MinEventLog.Flush();
                Core.MinEventLog.Shutdown();
            }
            catch
            {
            }
        }
    }
}










