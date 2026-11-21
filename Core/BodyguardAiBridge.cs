using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using EFT;

namespace SentinelMin.Core
{
    internal static class BodyguardAiBridge
    {
        private const string BigBrainAssemblyName =
            "DrakiaXYZ-BigBrain";

        private static int _initializationAttempted;
        private static int _behaviorAvailable;
        private static int _bigBrainAvailable;

        public static bool BigBrainAvailable =>
            Volatile.Read(ref _bigBrainAvailable) != 0;

        public static bool BehaviorAvailable =>
            Volatile.Read(ref _behaviorAvailable) != 0;

        public static bool Initialize(
            Action<string> log)
        {
            if (Interlocked.Exchange(
                    ref _initializationAttempted,
                    1) != 0)
            {
                return BehaviorAvailable;
            }

            Assembly bigBrainAssembly =
                AppDomain.CurrentDomain
                    .GetAssemblies()
                    .FirstOrDefault(
                        assembly =>
                            string.Equals(
                                assembly.GetName().Name,
                                BigBrainAssemblyName,
                                StringComparison.OrdinalIgnoreCase));
            if (bigBrainAssembly == null)
            {
                log?.Invoke(
                    "[BodyguardAI] behavior-ai=false " +
                    "reason=bigbrain_missing " +
                    "protection=registration_only");
                return false;
            }

            Volatile.Write(
                ref _bigBrainAvailable,
                1);
            try
            {
                // MIN 版把行为 AI 编进同一个程序集，走不到 adapter 那条反射路径。
                bool initialized =
                    BodyguardAiBootstrap.Initialize(log);
                Volatile.Write(
                    ref _behaviorAvailable,
                    initialized ? 1 : 0);
                return initialized;
            }
            catch (Exception ex)
            {
                Exception cause =
                    ex is TargetInvocationException &&
                    ex.InnerException != null
                        ? ex.InnerException
                        : ex;
                log?.Invoke(
                    "[BodyguardAI] behavior-ai=false " +
                    "reason=adapter_initialization_failed:" +
                    cause.GetType().Name +
                    ":" +
                    cause.Message +
                    " protection=registration_only");
                return false;
            }
        }

        public static bool TryRegister(
            BotOwner botOwner,
            Player leader,
            int followerIndex,
            Action<string> log)
        {
            if (!BehaviorAvailable ||
                botOwner == null ||
                leader == null)
            {
                return false;
            }

            BodyguardAiRegistry.Register(
                botOwner,
                leader,
                followerIndex,
                log);
            log?.Invoke(
                "[BodyguardAI] ai-layer-active " +
                $"profile={botOwner.ProfileId} " +
                $"index={followerIndex}");
            return true;
        }
    }

    public static class BodyguardAiRegistry
    {
        private static readonly ConditionalWeakTable<
            BotOwner,
            BodyguardAiRegistration> Registrations =
            new ConditionalWeakTable<
                BotOwner,
                BodyguardAiRegistration>();

        /// <summary>注册顺序表，供面板「集结 / 解散」遍历已编入的保镖。</summary>
        private static readonly List<BotOwner> Order =
            new List<BotOwner>();

        public static void Register(
            BotOwner botOwner,
            Player leader,
            int followerIndex,
            Action<string> log)
        {
            if (botOwner == null)
                throw new ArgumentNullException(nameof(botOwner));
            if (leader == null)
                throw new ArgumentNullException(nameof(leader));

            BodyguardAiRegistration registration =
                Registrations.GetValue(
                    botOwner,
                    _ => new BodyguardAiRegistration());
            lock (registration)
            {
                registration.Leader = leader;
                registration.FollowerIndex =
                    followerIndex;
                registration.Log = log;
            }

            lock (Order)
            {
                if (!Order.Contains(botOwner))
                {
                    Order.Add(botOwner);
                }
            }
        }

        /// <summary>退局时清空注册表：BotOwner 已经销毁，留着只会让读数停在上一局。</summary>
        public static void Clear()
        {
            lock (Order)
            {
                Order.Clear();
            }
        }

        public static bool TryGet(
            BotOwner botOwner,
            out BodyguardAiRegistration registration)
        {
            registration = null;
            return botOwner != null &&
                   Registrations.TryGetValue(
                       botOwner,
                       out registration) &&
                   registration.Leader != null;
        }

        /// <summary>按注册顺序拿到当前还活着的保镖（MIN 面板的集结/解散要用）。</summary>
        public static List<BotOwner> Snapshot()
        {
            var result = new List<BotOwner>();
            lock (Order)
            {
                for (int i = Order.Count - 1; i >= 0; i--)
                {
                    BotOwner owner = Order[i];
                    if (owner == null)
                    {
                        Order.RemoveAt(i);
                        continue;
                    }

                    if (TryGet(owner, out _))
                    {
                        result.Add(owner);
                    }
                    else
                    {
                        Order.RemoveAt(i);
                    }
                }
            }

            result.Reverse();
            return result;
        }

        /// <summary>解除编入：保镖留在场上，但不再由我们的行为层驱动。</summary>
        public static bool Release(BotOwner botOwner)
        {
            if (botOwner == null)
                return false;

            lock (Order)
            {
                Order.Remove(botOwner);
            }

            return Registrations.Remove(botOwner);
        }
    }

    public sealed class BodyguardAiRegistration
    {
        /// <summary>同一个 bot 的两次状态日志之间至少隔这么久（秒）。</summary>
        public const float MinimumLogInterval = 0.75f;

        private string _lastState;
        private float _lastLogTime =
            float.NegativeInfinity;

        public Player Leader { get; set; }
        public int FollowerIndex { get; set; }
        public Action<string> Log { get; set; }

        /// <summary>这一拍模型给出的完整决策，供执行体只读复用。</summary>
        public BodyguardDecisionTrace Trace { get; private set; }

        /// <summary>Trace 的发布时间（Time.time）。</summary>
        public float TraceTime { get; private set; }

        public void PublishTrace(BodyguardDecisionTrace trace)
        {
            Trace = trace;
            TraceTime = UnityEngine.Time.time;
        }

        public void LogState(
            BotOwner botOwner,
            string state,
            string details,
            float currentTime)
        {
            bool stateChanged =
                !string.Equals(
                    _lastState,
                    state,
                    StringComparison.Ordinal);

            // 状态在 follow-fallback / sprint-follow 之间来回跳时，
            // 只看「状态变了没有」会每拍都放行 —— 实测一局 9 分钟写 1.8 万行，
            // 日志 3.6 MB 里 94% 都是这两行。所以再加一道全局最小间隔。
            if (currentTime - _lastLogTime <
                MinimumLogInterval)
            {
                return;
            }

            if (!stateChanged &&
                currentTime - _lastLogTime < 10f)
            {
                return;
            }

            _lastState = state;
            _lastLogTime = currentTime;
            Log?.Invoke(
                "[BodyguardAI] " +
                $"state={state} " +
                $"profile={botOwner?.ProfileId ?? "missing"} " +
                $"index={FollowerIndex} " +
                details);
        }
    }
}




