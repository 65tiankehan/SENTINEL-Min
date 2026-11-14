using BepInEx;
using BepInEx.Logging;
using SentinelMin.UI;
using UnityEngine;

namespace SentinelMin
{
    /// <summary>
    /// SENTINEL MIN 客户端入口。
    ///
    /// M0 只做面板壳：F8 开/关，三个页签（保镖 / 玩家 / 维修）。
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

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            _panel = new MinPanel();
            Log.LogInfo("[MIN] " + Shared.BuildInfo.Describe() + " 已加载；F8 开关面板");
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F8))
            {
                _panel.Visible = !_panel.Visible;
                Log.LogInfo("[MIN] panel " + (_panel.Visible ? "shown" : "hidden"));
                return;
            }

            if (_panel.Visible && Input.GetKeyDown(KeyCode.Escape))
            {
                _panel.Visible = false;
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
            }
        }
    }
}
