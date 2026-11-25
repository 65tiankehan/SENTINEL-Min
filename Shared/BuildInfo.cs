using System;

namespace SentinelMin.Shared
{
    /// <summary>
    /// MIN 版唯一版本真相源。任何面向用户 / 程序集元数据 / 安装器的版本号都从这里取，
    /// 其它文件不允许出现版本字面量（csproj 用正则读取 <see cref="Version"/>）。
    ///
    /// 本文件不引用 UnityEngine / BepInEx / EFT，便于服务端或工具复用。
    /// </summary>
    public static class BuildInfo
    {
        /// <summary>对外产品名（只用于玩家可见处：插件名、面板标题、安装器标题）。</summary>
        public const string ProductName = "SENTINEL MIN";

        /// <summary>产品版本。MIN 走独立 0.x 线，与完整版 3.x / Pro 1.x 互不相干。</summary>
        public const string Version = "0.1.18";

        /// <summary>BepInEx 插件 GUID（不随品牌改动）。</summary>
        public const string PluginGuid = "com.sentinel.min";

        /// <summary>当前适配的 SPT 服务端版本。</summary>
        public const string SptVersion = "4.1.6";

        /// <summary>面板副标题，例如 "SPT 4.1.6 · 本地 PvE"。</summary>
        public const string DisplayLine = "SPT " + SptVersion + " · 本地 PvE";

        /// <summary>一行式诊断描述。</summary>
        public static string Describe()
        {
            return ProductName + " " + Version + " / SPT " + SptVersion;
        }

        /// <summary>时间戳，失败返回空串（永不抛异常）。</summary>
        public static string Timestamp()
        {
            try { return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"); }
            catch { return string.Empty; }
        }
    }
}
