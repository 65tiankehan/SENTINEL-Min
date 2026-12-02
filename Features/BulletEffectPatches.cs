using System;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using EFT.Ballistics;
using HarmonyLib;

namespace SentinelMin.Features
{
    /// <summary>
    /// 子弹模式的三个 Harmony 挂点（Min 里第一个真正打补丁的地方，之前只有 CompatLedger 读别人补丁）。
    ///
    ///   1. BallisticsCalculator.CreateShot        Postfix → 登记这一发的档位
    ///   2. GameWorld.ShotDelegate(Shot)           Prefix/Postfix → 判定命中、施加效果
    ///   3. EFT.ClientGameWorld.ShotDelegate(Shot) 同上（局内实际走的是 ClientGameWorld 的实现）
    ///
    /// 三个挂点任一挂不上都不影响其它功能：装不上就记一行日志，面板照常能用，
    /// 只是选中档位后没效果——比抛异常把整局搞崩好。
    /// </summary>
    internal static class BulletEffectPatches
    {
        private const string HarmonyId = "sentinel.min.bulleteffect";

        private static Harmony _harmony;

        internal static bool Installed { get; private set; }

        /// <summary>挂上的入口数（自检日志用）。</summary>
        internal static int InstalledCount { get; private set; }

        /// <summary>幂等：重复调用只装一次。</summary>
        internal static void Install()
        {
            if (Installed) return;
            Installed = true;

            var harmony = new Harmony(HarmonyId);
            var report = new List<string>(4);
            int ok = 0;

            // ① 发射登记
            try
            {
                var createShot = AccessTools.Method(typeof(BallisticsCalculator), "CreateShot");
                if (createShot != null)
                {
                    harmony.Patch(createShot,
                        postfix: new HarmonyMethod(typeof(BulletEffectPatches), nameof(CreateShotPostfix)));
                    ok++;
                    report.Add("CreateShot");
                }
                else
                {
                    report.Add("CreateShot=missing");
                }
            }
            catch (Exception ex)
            {
                report.Add("CreateShot=" + ex.GetType().Name);
            }

            // ②③ 命中判定（两条实现都要挂：菜单里走 GameWorld，进图后走 ClientGameWorld）
            ok += PatchShotDelegate(harmony, typeof(GameWorld), report);
            Type clientGameWorld = AccessTools.TypeByName("EFT.ClientGameWorld");
            if (clientGameWorld != null) ok += PatchShotDelegate(harmony, clientGameWorld, report);
            else report.Add("ClientGameWorld=missing");

            _harmony = harmony;
            InstalledCount = ok;

            string message = "[MIN] bullet-effect patches=" + ok + " (" + string.Join(", ", report) + ")";
            if (ok == 0) SentinelMinPlugin.Log?.LogWarning(message);
            else SentinelMinPlugin.Log?.LogInfo(message);
        }

        private static int PatchShotDelegate(Harmony harmony, Type type, List<string> report)
        {
            string name = type.Name + ".ShotDelegate";
            try
            {
                var method = AccessTools.Method(type, "ShotDelegate", new[] { typeof(Shot) });
                if (method == null)
                {
                    report.Add(name + "=missing");
                    return 0;
                }

                harmony.Patch(method,
                    prefix: new HarmonyMethod(typeof(BulletEffectPatches), nameof(ShotPrefix)),
                    postfix: new HarmonyMethod(typeof(BulletEffectPatches), nameof(ShotPostfix)));
                report.Add(name);
                return 1;
            }
            catch (Exception ex)
            {
                report.Add(name + "=" + ex.GetType().Name);
                return 0;
            }
        }

        /// <summary>卸载（换局/退出时不必摘，但保留给调试）。</summary>
        internal static void Uninstall()
        {
            if (_harmony == null) return;
            try
            {
                _harmony.UnpatchSelf();
            }
            catch
            {
            }
            _harmony = null;
            Installed = false;
            InstalledCount = 0;
        }

        // ── 补丁体（名字必须与 Install 里 nameof 对上）───────────
        private static void CreateShotPostfix(Shot __result)
        {
            try
            {
                BulletEffectRuntime.TrackShot(__result);
            }
            catch (Exception ex)
            {
                BulletEffectRuntime.WarnOnce("patch:create", "CreateShot " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static void ShotPrefix(Shot __0, out BulletEffectRuntime.ImpactState __state)
        {
            __state = null;
            try
            {
                __state = BulletEffectRuntime.PrepareImpact(__0);
            }
            catch (Exception ex)
            {
                BulletEffectRuntime.WarnOnce("patch:prepare", "ShotDelegate(pre) " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static void ShotPostfix(BulletEffectRuntime.ImpactState __state)
        {
            try
            {
                BulletEffectRuntime.CompleteImpact(__state);
            }
            catch (Exception ex)
            {
                BulletEffectRuntime.WarnOnce("patch:complete", "ShotDelegate(post) " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }
}
