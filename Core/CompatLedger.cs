using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HarmonyLib;

namespace SentinelMin.Core
{
    /// <summary>
    /// 第三方插件兼容台账。
    ///
    /// 只做三件事，都不改别人的行为：
    /// 1) 开机扫一遍装了哪些插件（GUID / 名字 / 版本），落进报告；
    /// 2) 扫一遍我们依赖的热点方法上还有谁的 Harmony 补丁（外部补丁 = 冲突风险最高的那一类）；
    /// 3) 运行期把「别人家抛的异常 / 我们的前提被破坏」按 (tag, detail) 去重记成事件，
    ///    任意一条落地就顺手写一份 compat-latest.txt，让玩家直接回传这一个文件。
    ///
    /// 为什么值得做：玩家现场我们只能看到「我们的日志」，看不到「别人的插件和补丁」，
    /// 而 0.1.13 之前两起生成失败都源于别人在我们的链路上抛异常。
    /// </summary>
    internal static class CompatLedger
    {
        public const string ReportFileName = "compat-latest.txt";

        private const int MaxEvents = 200;
        private const string OurOwnerHint = "sentinel";

        private static readonly List<string> Plugins = new List<string>();
        private static readonly List<string> PatchLines = new List<string>();
        private static readonly List<string> Events = new List<string>();
        private static readonly HashSet<string> Seen = new HashSet<string>(StringComparer.Ordinal);
        private static readonly object Gate = new object();

        private static readonly string[] HotMethodNames =
        {
            "ActivateBotCallback",
            "UpdateManual",
            "PreActivate",
            "OnActivate",
            "Start",
            "OnGameStarted"
        };

        private static string _dir;
        private static bool _reportOnFirstEventDone;

        public static int PluginCount
        {
            get { return Plugins.Count; }
        }

        public static int ConflictCount { get; private set; }

        public static int EventCount
        {
            get { lock (Gate) { return Events.Count; } }
        }

        public static string LastReportPath { get; private set; }

        // ---------------------------------------------------------------- 初始化

        public static void Initialize(string pluginFolder)
        {
            try
            {
                _dir = ResolveDirectory();
            }
            catch
            {
                _dir = null;
            }

            ScanPlugins();
            ScanHotPatches();

            MinEventLog.Info(
                "compat",
                "plugins=" + PluginCount +
                " hotPatches=" + PatchLines.Count +
                " conflicts=" + ConflictCount +
                (string.IsNullOrEmpty(pluginFolder) ? string.Empty : " dir=" + pluginFolder));
        }

        private static void ScanPlugins()
        {
            try
            {
                var infos = BepInEx.Bootstrap.Chainloader.PluginInfos;
                if (infos == null)
                {
                    return;
                }

                foreach (var pair in infos)
                {
                    try
                    {
                        var info = pair.Value;
                        if (info == null || info.Metadata == null)
                        {
                            continue;
                        }

                        string guid = info.Metadata.GUID ?? "?";
                        if (guid.IndexOf("sentinel", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            continue;
                        }

                        Plugins.Add(guid + "  " + info.Metadata.Name + " " + info.Metadata.Version);
                    }
                    catch
                    {
                        // 单个插件的元数据坏了不该影响整份报告
                    }
                }

                Plugins.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                MinEventLog.Warn("compat", "scan-plugins-failed " + ex.GetType().Name + " " + ex.Message);
            }
        }

        /// <summary>
        /// 找「我们依赖的方法上，除我们之外还有谁打了 Harmony 补丁」。
        /// 这是判断冲突最有效的信号：同一个方法上有两家前缀/后缀，行为就不再是任何一方设想的那个。
        /// </summary>
        private static void ScanHotPatches()
        {
            try
            {
                Type[] hotTypes = ResolveHotTypes();
                for (int t = 0; t < hotTypes.Length; t++)
                {
                    Type type = hotTypes[t];
                    if (type == null)
                    {
                        continue;
                    }

                    System.Reflection.MethodInfo[] methods;
                    try
                    {
                        methods = type.GetMethods(
                            System.Reflection.BindingFlags.Instance |
                            System.Reflection.BindingFlags.Static |
                            System.Reflection.BindingFlags.Public |
                            System.Reflection.BindingFlags.NonPublic);
                    }
                    catch
                    {
                        continue;
                    }

                    for (int m = 0; m < methods.Length; m++)
                    {
                        System.Reflection.MethodInfo method = methods[m];
                        if (Array.IndexOf(HotMethodNames, method.Name) < 0)
                        {
                            continue;
                        }

                        InspectPatch(method);
                    }
                }
            }
            catch (Exception ex)
            {
                MinEventLog.Warn("compat", "scan-patches-failed " + ex.GetType().Name + " " + ex.Message);
            }
        }

        private static Type[] ResolveHotTypes()
        {
            string[] names =
            {
                "EFT.BotSpawner",
                "EFT.BotOwner",
                "EFT.BotWeaponManager",
                "EFT.BotsController",
                "EFT.GameWorld",
                "EFT.BotCreator"
            };

            var list = new List<Type>(names.Length);
            for (int i = 0; i < names.Length; i++)
            {
                Type type = null;
                try
                {
                    type = Type.GetType(names[i] + ", Assembly-CSharp", false);
                }
                catch
                {
                    type = null;
                }

                if (type != null)
                {
                    list.Add(type);
                }
            }

            return list.ToArray();
        }


        private static void CollectOwners(
            System.Collections.Generic.IEnumerable<Patch> source,
            System.Collections.Generic.List<string> owners)
        {
            if (source == null)
            {
                return;
            }

            foreach (Patch patch in source)
            {
                string owner = patch.owner;
                if (string.IsNullOrEmpty(owner))
                {
                    continue;
                }

                if (!owners.Contains(owner))
                {
                    owners.Add(owner);
                }
            }
        }
        private static void InspectPatch(System.Reflection.MethodInfo method)
        {
            Patches patches;
            try
            {
                patches = Harmony.GetPatchInfo(method);
            }
            catch
            {
                return;
            }

            if (patches == null)
            {
                return;
            }

            // 这个 Harmony 版本的 Patches 不暴露 owners，归属人从每个 Patch 的 owner 字段并集取。
            var owners = new System.Collections.Generic.List<string>();
            CollectOwners(patches.Prefixes, owners);
            CollectOwners(patches.Postfixes, owners);
            CollectOwners(patches.Transpilers, owners);
            CollectOwners(patches.Finalizers, owners);

            if (owners.Count == 0)
            {
                return;
            }

            bool foreign = false;
            for (int i = 0; i < owners.Count; i++)
            {
                if (owners[i].IndexOf(OurOwnerHint, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    foreign = true;
                    break;
                }
            }

            if (!foreign)
            {
                return;
            }

            ConflictCount++;
            string label = method.DeclaringType == null
                ? method.Name
                : method.DeclaringType.Name + "." + method.Name;
            PatchLines.Add(
                label +
                ": owners=" + string.Join(", ", owners.ToArray()) +
                " (prefix=" + patches.Prefixes.Count +
                " postfix=" + patches.Postfixes.Count +
                " transpiler=" + patches.Transpilers.Count + ")   <== 外部补丁");
        }

        // ---------------------------------------------------------------- 运行期记账

        /// <summary>
        /// 记一条「第三方干扰 / 前提被破坏」。同样的 (tag, detail) 只记一次，避免刷爆日志。
        /// </summary>
        public static void Note(string tag, string detail)
        {
            try
            {
                if (string.IsNullOrEmpty(tag))
                {
                    tag = "misc";
                }

                if (detail == null)
                {
                    detail = string.Empty;
                }

                bool first;
                lock (Gate)
                {
                    first = Seen.Add(tag + "|" + detail);
                    if (first && Events.Count < MaxEvents)
                    {
                        Events.Add(DateTime.Now.ToString("HH:mm:ss") + " [" + tag + "] " + detail);
                    }
                }

                if (!first)
                {
                    return;
                }

                MinEventLog.Warn("compat", tag + " \u00b7 " + detail);

                if (!_reportOnFirstEventDone)
                {
                    _reportOnFirstEventDone = true;
                    WriteReport("first-interference");
                }
            }
            catch
            {
                // 记账本身永远不该影响功能
            }
        }

        // ---------------------------------------------------------------- 报告

        public static string WriteReport(string reason)
        {
            try
            {
                if (_dir == null)
                {
                    _dir = ResolveDirectory();
                }

                if (_dir == null)
                {
                    return null;
                }

                Directory.CreateDirectory(_dir);
                string path = Path.Combine(_dir, ReportFileName);

                var sb = new StringBuilder(4096);
                sb.AppendLine("==== SENTINEL MIN \u517c\u5bb9\u8bca\u65ad\u62a5\u544a ====");
                sb.AppendLine("\u65f6\u95f4: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("\u89e6\u53d1: " + (reason ?? "manual"));
                sb.AppendLine("\u7248\u672c: " + Shared.BuildInfo.Describe());
                sb.AppendLine("\u5f15\u64ce: Unity " + UnityEngine.Application.unityVersion +
                              " / BepInEx " + typeof(BepInEx.BaseUnityPlugin).Assembly.GetName().Version);
                sb.AppendLine();

                sb.AppendLine("--- \u5176\u5b83\u63d2\u4ef6 (" + Plugins.Count + ") ---");
                if (Plugins.Count == 0)
                {
                    sb.AppendLine("(\u65e0)");
                }
                else
                {
                    for (int i = 0; i < Plugins.Count; i++)
                    {
                        sb.AppendLine("[" + (i + 1).ToString("00") + "] " + Plugins[i]);
                    }
                }

                sb.AppendLine();
                sb.AppendLine("--- \u70ed\u70b9\u65b9\u6cd5\u4e0a\u7684 Harmony \u8865\u4e01 (" + PatchLines.Count +
                              "\uff0c\u5176\u4e2d\u5916\u90e8 " + ConflictCount + ") ---");
                if (PatchLines.Count == 0)
                {
                    sb.AppendLine("(\u6211\u4eec\u4f9d\u8d56\u7684\u65b9\u6cd5\u4e0a\u6ca1\u6709\u5916\u90e8\u8865\u4e01)");
                }
                else
                {
                    for (int i = 0; i < PatchLines.Count; i++)
                    {
                        sb.AppendLine(PatchLines[i]);
                    }
                }

                sb.AppendLine();
                List<string> snapshot;
                lock (Gate)
                {
                    snapshot = new List<string>(Events);
                }

                sb.AppendLine("--- \u5e72\u6270\u4e8b\u4ef6 (" + snapshot.Count + ") ---");
                if (snapshot.Count == 0)
                {
                    sb.AppendLine("(\u672c\u6b21\u4f1a\u8bdd\u672a\u8bb0\u5f55\u5230\u5f02\u5e38)");
                }
                else
                {
                    for (int i = 0; i < snapshot.Count; i++)
                    {
                        sb.AppendLine(snapshot[i]);
                    }
                }

                sb.AppendLine();
                sb.AppendLine("--- \u600e\u4e48\u770b\u8fd9\u4efd\u6587\u4ef6 ---");
                sb.AppendLine("1. \u300c\u5916\u90e8\u8865\u4e01\u300d\u884c: \u8be5\u65b9\u6cd5\u4e0a\u9664\u6211\u4eec\u4e4b\u5916\u8fd8\u6709\u522b\u7684\u63d2\u4ef6\u6253\u4e86 Harmony \u8865\u4e01\uff0c\u51b2\u7a81\u98ce\u9669\u6700\u9ad8\u3002");
                sb.AppendLine("2. \u300c\u5e72\u6270\u4e8b\u4ef6\u300d\u91cc\u7684 threw \u7c7b\u6761\u76ee\uff0c\u8bf4\u660e\u522b\u4eba\u5728\u6211\u4eec\u8c03\u7528\u7684\u94fe\u8def\u4e0a\u629b\u4e86\u5f02\u5e38\uff08\u6211\u4eec\u5df2\u5ffd\u7565\u5e76\u7ee7\u7eed\uff09\u3002");
                sb.AppendLine("3. click-miss \u8bf4\u660e\u9f20\u6807\u4e8b\u4ef6\u5230\u4e86 IMGUI \u4f46\u6ca1\u547d\u4e2d\u4efb\u4f55\u63a7\u4ef6\uff0c\u591a\u534a\u662f\u5750\u6807\u6216\u8f93\u5165\u88ab\u62e6\u3002");
                sb.AppendLine("4. \u53cd\u9988\u65f6\u8bf7\u628a\u672c\u6587\u4ef6 + min.log \u4e00\u8d77\u53d1\u6765\u3002");

                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
                LastReportPath = path;

                MinEventLog.Info(
                    "compat",
                    "report " + reason + " -> " + path +
                    " plugins=" + PluginCount +
                    " conflicts=" + ConflictCount +
                    " events=" + EventCount);

                return path;
            }
            catch (Exception ex)
            {
                MinEventLog.Warn("compat", "report-failed " + ex.GetType().Name + " " + ex.Message);
                return null;
            }
        }

        private static string ResolveDirectory()
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(root))
            {
                return null;
            }

            return Path.Combine(Path.Combine(root, "SkyShieldTrainer"), "logs");
        }
    }
}
