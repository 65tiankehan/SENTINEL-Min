using System;
using System.Reflection;
using EFT;
using UnityEngine;

namespace SentinelMin.Core
{
    /// <summary>
    /// MIN 版的生成入口：把面板上的「生成 3 名保镖」变成一次真正的 BotSpawnEngine 请求。
    /// 这里不做异步等待，也不做位置规划——那些都在 BotSpawnEngine 里。
    /// </summary>
    public static class BodyguardSpawnService
    {
        private const string DefaultRole = "pmcBEAR";
        private static Action<string> _log;

        public static void SetLogger(Action<string> log)
        {
            _log = log;
            BotSpawnEngine.SetLogger(log);
        }

        /// <summary>开局/进图时调一次，注册 BigBrain 层。</summary>
        public static bool Initialize(Action<string> log)
        {
            SetLogger(log);
            bool ok = BodyguardAiBridge.Initialize(log);
            Log($"[Min] bodyguard-ai={(ok ? "on" : "off")} bigBrain={(BodyguardAiBridge.BigBrainAvailable ? "1.5.0" : "missing")}");
            return ok;
        }

        public static bool Spawn(int count, out string message)
        {
            message = null;
            try
            {
                if (count < 1 || count > 3)
                {
                    message = "生成数量必须在 1 到 3 之间";
                    return false;
                }

                Player player = MinGameState.LocalPlayer;
                if (player == null)
                {
                    message = "还没进图";
                    return false;
                }

                if (!BotRoleCatalog.TryGet(DefaultRole, out BotRoleDefinition role))
                {
                    message = "角色目录里没有 " + DefaultRole;
                    return false;
                }

                object botsController = FindBotsController();
                object botSpawner = ResolveBotSpawner(botsController);
                if (botsController == null || botSpawner == null)
                {
                    message = "BotSpawner 未就绪";
                    return false;
                }

                WildSpawnType spawnType = ResolveWildSpawnType(role.Role);
                EPlayerSide side = ResolveSide(role.GenerationSide);

                bool started = BotSpawnEngine.SpawnNearPlayer(
                    botSpawner,
                    botsController,
                    player,
                    spawnType,
                    BotDifficulty.normal,
                    side,
                    true,
                    count,
                    out string error);

                if (!started)
                {
                    message = "请求被拒：" + error;
                    Log("[Min] spawn-rejected " + error);
                    return false;
                }

                message = "已受理，正在加载资源：" + role.Role + " ×" + count;
                Log($"[Min] spawn-request role={role.Role} side={role.GenerationSide} count={count}");
                return true;
            }
            catch (Exception ex)
            {
                message = "生成失败：" + ex.Message;
                Log("[Min] spawn-exception " + ex);
                return false;
            }
        }

        /// <summary>收结果（BotSpawnEngine 是异步串行的），面板每帧调一次。</summary>
        public static bool TryConsumeResult(out BotSpawnResult result)
        {
            return BotSpawnEngine.TryConsumeResult(out result);
        }

        private static object FindBotsController()
        {
            // 4.1.6 的 BotsController 不是 UnityEngine.Object 派生类型，只能按类型反射找场景实例。
            try
            {
                Type type = Type.GetType("EFT.BotsController, Assembly-CSharp");
                if (type == null)
                    return null;
                UnityEngine.Object[] found = UnityEngine.Object.FindObjectsOfType(type);
                return found != null && found.Length > 0 ? found[0] : null;
            }
            catch
            {
                return null;
            }
        }

        private static object ResolveBotSpawner(object botsController)
        {
            if (botsController == null)
                return null;

            try
            {
                Type type = botsController.GetType();
                const BindingFlags flags =
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

                PropertyInfo property = type.GetProperty("BotSpawner", flags);
                if (property != null)
                    return property.GetValue(botsController, null);

                FieldInfo field = type.GetField("BotSpawner", flags)
                    ?? type.GetField("_botSpawner", flags)
                    ?? type.GetField("botSpawner", flags);
                return field?.GetValue(botsController);
            }
            catch (Exception ex)
            {
                Log("[Min] botspawner-resolve-failed " + ex.Message);
                return null;
            }
        }

        private static WildSpawnType ResolveWildSpawnType(string role)
        {
            try
            {
                return (WildSpawnType)Enum.Parse(typeof(WildSpawnType), role, true);
            }
            catch
            {
                return WildSpawnType.pmcBEAR;
            }
        }

        private static EPlayerSide ResolveSide(string generationSide)
        {
            try
            {
                return (EPlayerSide)Enum.Parse(typeof(EPlayerSide), generationSide, true);
            }
            catch
            {
                return EPlayerSide.Bear;
            }
        }

        private static void Log(string message)
        {
            try { _log?.Invoke(message); } catch { }
        }
    }
}
