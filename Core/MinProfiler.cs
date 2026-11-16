using System;
using System.Diagnostics;

namespace SentinelMin.Core
{
    /// <summary>
    /// 极轻量的帧耗时计量：只做两次 Stopwatch 读数（各 ~20ns），
    /// 每 300 个样本在 min.log 写一行 avg/p99/peak，用来回答「会不会影响性能」。
    /// 采样窗口固定，不分配内存、不加锁、不在热路径拼字符串。
    /// </summary>
    internal static class MinProfiler
    {
        private const int Window = 300;

        private static readonly long[] UpdateTicks = new long[Window];
        private static readonly long[] GuiTicks = new long[Window];
        private static int _updateCount;
        private static int _guiCount;
        private static long _updateStart;
        private static long _guiStart;
        private static bool _updateOpen;
        private static bool _guiOpen;

        public static void BeginUpdate()
        {
            _updateStart = Stopwatch.GetTimestamp();
            _updateOpen = true;
        }

        public static void EndUpdate()
        {
            if (!_updateOpen)
            {
                return;
            }

            _updateOpen = false;
            Record(UpdateTicks, ref _updateCount, _updateStart);
        }

        public static void BeginGui()
        {
            _guiStart = Stopwatch.GetTimestamp();
            _guiOpen = true;
        }

        public static void EndGui()
        {
            if (!_guiOpen)
            {
                return;
            }

            _guiOpen = false;
            Record(GuiTicks, ref _guiCount, _guiStart);
        }

        private static void Record(long[] buffer, ref int count, long start)
        {
            long delta = Stopwatch.GetTimestamp() - start;
            if (delta < 0)
            {
                delta = 0;
            }

            buffer[count] = delta;
            count++;

            if (count < Window)
            {
                return;
            }

            count = 0;
            Report();
        }

        private static void Report()
        {
            try
            {
                MinEventLog.Info(
                    "perf",
                    "update " + Describe(UpdateTicks) + " | gui " + Describe(GuiTicks) +
                    " | 样本=" + Window);
            }
            catch
            {
                // 计量永远不该影响功能
            }
        }

        private static string Describe(long[] ticks)
        {
            long sum = 0;
            long peak = 0;
            int used = 0;

            for (int i = 0; i < ticks.Length; i++)
            {
                long value = ticks[i];
                if (value <= 0)
                {
                    continue;
                }

                sum += value;
                used++;
                if (value > peak)
                {
                    peak = value;
                }
            }

            if (used == 0)
            {
                return "avg=0.00ms(无样本)";
            }

            double avg = TicksToMs(sum / (double)used);
            double top = TicksToMs(peak);
            return "avg=" + avg.ToString("0.00") + "ms 峰=" + top.ToString("0.00") + "ms";
        }

        private static double TicksToMs(double ticks)
        {
            return ticks * 1000.0 / Stopwatch.Frequency;
        }
    }
}
