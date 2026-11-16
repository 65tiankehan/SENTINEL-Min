using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace SentinelMin.Core
{
    /// <summary>
    /// MIN 的专用事件日志（「无头日志」）：不依赖面板、不依赖窗口，插件加载即开始写。
    /// 只记 MIN 自己的事（启动、授权、维修强化每次的结果与原因），出问题发这一个文件即可。
    ///
    /// 位置：%LOCALAPPDATA%\SkyShieldTrainer\logs\min.log（与免费版 sentinel.log 同目录）
    /// 滚动：超过 1 MB 改名 min.1.log，只留一份旧的。
    /// 失败：绝不抛异常影响战斗，只在第一次失败时往 BepInEx 日志警告一句。
    /// </summary>
    public static class MinEventLog
    {
        public const string FileName = "min.log";

        private const long MaxBytes = 1024L * 1024;
        private static readonly List<string> Pending = new List<string>(64);
        private static readonly object Gate = new object();

        private static string _dir;
        private static bool _writeErrorReported;
        private static int _written;
        private static string _lastLine;

        public static string CurrentPath
        {
            get
            {
                string dir = _dir;
                return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, FileName);
            }
        }

        public static int Written
        {
            get { return _written; }
        }

        public static void Initialize(string pluginFolder)
        {
            lock (Gate)
            {
                if (_dir != null)
                {
                    return;
                }

                _dir = ResolveDirectory();
                if (_dir == null)
                {
                    return;
                }

                Append("===== 会话开始 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " =====");
                Append("版本 " + Shared.BuildInfo.Version + " · Unity " + Application.unityVersion
                       + " · 插件目录 " + (string.IsNullOrEmpty(pluginFolder) ? "?" : pluginFolder));
            }

            Flush();
        }

        public static void Info(string tag, string message)
        {
            Write("INFO", tag, message);
        }

        public static void Warn(string tag, string message)
        {
            Write("WARN", tag, message);
        }

        public static void Error(string tag, string message)
        {
            Write("FAIL", tag, message);
        }

        /// <summary>同样的内容连续出现只记一次，避免每帧刷同一句。</summary>
        public static void Once(string level, string tag, string message)
        {
            string key = level + "|" + tag + "|" + message;
            lock (Gate)
            {
                if (key == _lastLine)
                {
                    return;
                }

                _lastLine = key;
            }

            Write(level, tag, message);
        }

        public static void Write(string level, string tag, string message)
        {
            lock (Gate)
            {
                Append(DateTime.Now.ToString("HH:mm:ss.fff") + " " + level + " [" + (tag ?? "-") + "] " + (message ?? string.Empty));
            }

            Flush();
        }

        public static void Flush()
        {
            lock (Gate)
            {
                if (_dir == null || Pending.Count == 0)
                {
                    return;
                }

                string text = string.Join("\n", Pending.ToArray()) + "\n";
                Pending.Clear();

                try
                {
                    Directory.CreateDirectory(_dir);
                    string path = Path.Combine(_dir, FileName);
                    RotateIfNeeded(path);
                    using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                    using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                    {
                        writer.Write(text);
                    }

                    _written++;
                }
                catch (Exception ex)
                {
                    if (!_writeErrorReported)
                    {
                        _writeErrorReported = true;
                        try
                        {
                            UnityEngine.Debug.LogWarning("[SENTINEL MIN] 事件日志写入失败（本次会话只报一次）：" + ex.GetType().Name + ": " + ex.Message);
                        }
                        catch
                        {
                        }
                    }
                }
            }
        }

        public static void Shutdown()
        {
            lock (Gate)
            {
                Append("===== 会话结束 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " =====");
            }

            Flush();
        }

        private static void Append(string line)
        {
            Pending.Add(line);
        }

        private static void RotateIfNeeded(string path)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length <= MaxBytes)
                {
                    return;
                }

                string backup = path + ".1";
                if (File.Exists(backup))
                {
                    File.Delete(backup);
                }

                File.Move(path, backup);
            }
            catch
            {
            }
        }

        private static string ResolveDirectory()
        {
            try
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(root))
                {
                    return null;
                }

                return Path.Combine(Path.Combine(root, "SkyShieldTrainer"), "logs");
            }
            catch
            {
                return null;
            }
        }
    }
}
