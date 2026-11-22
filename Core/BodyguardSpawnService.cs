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

        /// <summary>已编入的保镖数量（面板显示 3/3 已就位）。</summary>
        /// <summary>补到目标人数：已经够数就不再生，避免重复点按钮堆出一倍的人。</summary>
        public static bool SpawnUpTo(int target, out string message)
        {
            int current = FollowerCount();
            int need = target - current;
            if (need <= 0)
            {
                message = "已经有 " + current + " 名保镖";
                return true;
            }

            if (!Spawn(need, out message))
            {
                return false;
            }

            message = "补 " + need + " 名（原有 " + current + " 名）";
            return true;
        }

        public static int FollowerCount()
        {
            try { return BodyguardAiRegistry.Snapshot().Count; }
            catch { return 0; }
        }

        /// <summary>集结：清掉它们的交战目标、在原地停下，下一拍模型会把它们重新带回编队。</summary>
        public static bool Regroup(out string message)
        {
            message = null;
            try
            {
                Player player = MinGameState.LocalPlayer;
                if (player == null)
                {
                    message = "还没进图";
                    return false;
                }

                var owners = BodyguardAiRegistry.Snapshot();
                if (owners.Count == 0)
                {
                    message = "场上还没有编入的保镖";
                    return false;
                }

                int moved = 0;
                foreach (BotOwner owner in owners)
                {
                    try
                    {
                        if (BodyguardAiRegistry.TryGet(owner, out BodyguardAiRegistration registration))
                        {
                            registration.Leader = player;
                        }

                        BodyguardShadow.NoteMoveTarget(owner, owner.Position);
                        owner.Memory.GoalEnemy = null;
                        owner.StopMove();
                        moved++;
                    }
                    catch (Exception inner)
                    {
                        Log("[Min] regroup-skip " + inner.Message);
                    }
                }

                message = "已集结 " + moved + " 名保镖";
                Log("[Min] regroup count=" + moved);
                return moved > 0;
            }
            catch (Exception ex)
            {
                message = "集结失败：" + ex.Message;
                Log("[Min] regroup-exception " + ex);
                return false;
            }
        }

        /// <summary>解散：解除编入（保镖留在场上，交回原生 AI），不进图也能用。</summary>
        public static bool Dismiss(out string message)
        {
            message = null;
            try
            {
                var owners = BodyguardAiRegistry.Snapshot();
                if (owners.Count == 0)
                {
                    message = "场上还没有编入的保镖";
                    return false;
                }

                int released = 0;
                foreach (BotOwner owner in owners)
                {
                    try
                    {
                        if (BodyguardAiRegistry.Release(owner)) released++;
                    }
                    catch (Exception inner)
                    {
                        Log("[Min] dismiss-skip " + inner.Message);
                    }
                }

                message = "已解散 " + released + " 名保镖";
                Log("[Min] dismiss count=" + released);
                return released > 0;
            }
            catch (Exception ex)
            {
                message = "解散失败：" + ex.Message;
                Log("[Min] dismiss-exception " + ex);
                return false;
            }
        }

        /// <summary>
        /// 找 <c>EFT.BotsController</c>。它不是 UnityEngine.Object，FindObjectsOfType 拿不到，
        /// 所以按「BotOwner → 接口映射 → GameWorld 字段」三级兜底（完整版 F8 验证过的顺序）。
        /// </summary>
        private static object FindBotsController()
        {
            Type controllerType = Type.GetType("EFT.BotsController, Assembly-CSharp");

            // 策略 1：万一它真是 Unity 对象
            if (controllerType != null && typeof(UnityEngine.Object).IsAssignableFrom(controllerType))
            {
                try
                {
                    UnityEngine.Object[] found = UnityEngine.Object.FindObjectsOfType(controllerType);
                    if (found != null && found.Length > 0)
                        return found[0];
                }
                catch { }
            }

            // 策略 2：任意一个 BotOwner 身上的 BotsController 属性
            try
            {
                BotOwner[] owners = Resources.FindObjectsOfTypeAll<BotOwner>();
                for (int i = 0; i < owners.Length; i++)
                {
                    BotOwner owner = owners[i];
                    if (owner == null) continue;
                    PropertyInfo property = typeof(BotOwner).GetProperty(
                        "BotsController",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (property == null) continue;
                    object value = property.GetValue(owner, null);
                    if (value != null)
                    {
                        Log("[Min] botscontroller-resolve via=botowner");
                        return value;
                    }
                }
            }
            catch (Exception ex)
            {
                Log("[Min] botscontroller-botowner-failed " + ex.Message);
            }

            // 策略 2b：任何实现了 IBotGame 的对象（4.1.6 里是 EFT.LocalGame）。GameWorld 并不实现
            // 这个接口，所以下面策略 3 在 4.1.6 上必然落空；这里按接口映射取 BotsController，
            // 开局还没有任何 BotOwner 时也能拿到（玩家日志里 botscontroller-resolve failed 就是这条）。
            try
            {
                Type botGameType = ResolveBotGameType();
                if (botGameType != null && controllerType != null)
                {
                    UnityEngine.Object[] everything =
                        Resources.FindObjectsOfTypeAll(typeof(UnityEngine.Object));
                    for (int i = 0; i < everything.Length; i++)
                    {
                        UnityEngine.Object candidate = everything[i];
                        if (candidate == null) continue;
                        Type candidateType = candidate.GetType();
                        if (!botGameType.IsAssignableFrom(candidateType)) continue;

                        InterfaceMapping map = candidateType.GetInterfaceMap(botGameType);
                        for (int j = 0; j < map.InterfaceMethods.Length; j++)
                        {
                            if (map.InterfaceMethods[j].ReturnType != controllerType) continue;
                            object value = map.TargetMethods[j].Invoke(candidate, null);
                            if (value != null)
                            {
                                Log("[Min] botscontroller-resolve via=ibotgame " + candidateType.Name);
                                return value;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log("[Min] botscontroller-ibotgame-failed " + ex.Message);
            }

            // 策略 3：GameWorld 实现了 IBotGame，显式接口实现要经 interface map 取
            try
            {
                GameWorld world = MinGameState.GameWorld;
                if (world != null)
                {
                    Type botGame = ResolveBotGameType();
                    if (botGame != null && botGame.IsAssignableFrom(world.GetType()))
                    {
                        InterfaceMapping map = world.GetType().GetInterfaceMap(botGame);
                        for (int i = 0; i < map.InterfaceMethods.Length; i++)
                        {
                            MethodInfo method = map.InterfaceMethods[i];
                            if (method.ReturnType != controllerType) continue;
                            object value = map.TargetMethods[i].Invoke(world, null);
                            if (value != null)
                            {
                                Log("[Min] botscontroller-resolve via=ibotgame method=" + method.Name);
                                return value;
                            }
                        }
                    }

                    // 策略 4：GameWorld 的属性 / 字段里按类型名找
                    const BindingFlags flags =
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                    foreach (PropertyInfo p in world.GetType().GetProperties(flags))
                    {
                        if (p.GetIndexParameters().Length > 0) continue;
                        if (p.PropertyType != controllerType) continue;
                        object value = p.GetValue(world, null);
                        if (value != null)
                        {
                            Log("[Min] botscontroller-resolve via=gameworld-prop " + p.Name);
                            return value;
                        }
                    }
                    foreach (FieldInfo f in world.GetType().GetFields(flags))
                    {
                        if (f.FieldType != controllerType) continue;
                        object value = f.GetValue(world);
                        if (value != null)
                        {
                            Log("[Min] botscontroller-resolve via=gameworld-field " + f.Name);
                            return value;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log("[Min] botscontroller-gameworld-failed " + ex.Message);
            }

            Log("[Min] botscontroller-resolve failed");
            return null;
        }

        /// <summary>
        /// 解析 <c>IBotGame</c> 接口类型。
        ///
        /// 这里踩过一个坑：4.1.6 的 <c>IBotGame</c> **没有命名空间**（全名就是 <c>IBotGame</c>），
        /// 而旧代码写的是 <c>Type.GetType("EFT.IBotGame, Assembly-CSharp")</c> ——
        /// 全名字符串对不上就返回 null，于是「策略 2b / 策略 3」整段被跳过，
        /// 只剩「场上已有 BotOwner」那条路能走，进图早期点生成必然失败。
        ///
        /// 现在按「接口简单名」在 Assembly-CSharp 里找，命名空间以后再挪也不受影响。
        /// </summary>
        private static Type ResolveBotGameType()
        {
            if (_botGameTypeResolved) return _botGameType;

            _botGameTypeResolved = true;

            // 1) 正确全名（4.1.6 实测能命中）
            _botGameType = Type.GetType("IBotGame, Assembly-CSharp") ??
                           Type.GetType("EFT.IBotGame, Assembly-CSharp");

            if (_botGameType != null) return _botGameType;

            // 2) 兜底：在 Assembly-CSharp 里按简单名扫接口
            _botGameType = FindInterfaceByName(typeof(GameWorld).Assembly, "IBotGame");
            if (_botGameType != null)
            {
                Log("[Min] ibotgame-resolve via=scan " + _botGameType.FullName);
                return _botGameType;
            }

            // 3) 再兜底：全 AppDomain（极少数打包方式会把 EFT 类型挪到别的程序集）
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                _botGameType = FindInterfaceByName(assembly, "IBotGame");
                if (_botGameType == null) continue;
                Log("[Min] ibotgame-resolve via=appdomain " + assembly.GetName().Name);
                return _botGameType;
            }

            Log("[Min] ibotgame-resolve failed");
            return null;
        }

        private static Type _botGameType;
        private static bool _botGameTypeResolved;

        private static Type FindInterfaceByName(Assembly assembly, string name)
        {
            if (assembly == null) return null;

            try
            {
                Type[] types = assembly.GetTypes();
                for (int i = 0; i < types.Length; i++)
                {
                    Type candidate = types[i];
                    if (!candidate.IsInterface) continue;
                    if (!string.Equals(candidate.Name, name, StringComparison.Ordinal)) continue;
                    return candidate;
                }
            }
            catch
            {
                // 个别程序集 GetTypes 会抛 ReflectionTypeLoadException，忽略即可
            }

            return null;
        }

        private static object ResolveBotSpawner(object botsController)
        {
            Type spawnerType = Type.GetType("EFT.BotSpawner, Assembly-CSharp");
            const BindingFlags flags =
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            if (botsController != null)
            {
                try
                {
                    Type type = botsController.GetType();

                    PropertyInfo property = type.GetProperty("BotSpawner", flags);
                    if (property != null)
                    {
                        object value = property.GetValue(botsController, null);
                        if (value != null)
                        {
                            Log("[Min] botspawner-resolve via=property");
                            return value;
                        }
                    }

                    MethodInfo getSpawner = type.GetMethod("GetSpawner", flags);
                    if (getSpawner != null && getSpawner.GetParameters().Length == 0)
                    {
                        object value = getSpawner.Invoke(botsController, null);
                        if (value != null)
                        {
                            Log("[Min] botspawner-resolve via=getspawner");
                            return value;
                        }
                    }

                    foreach (FieldInfo field in type.GetFields(flags))
                    {
                        if (spawnerType != null && field.FieldType != spawnerType) continue;
                        object value = field.GetValue(botsController);
                        if (value != null)
                        {
                            Log("[Min] botspawner-resolve via=field " + field.Name);
                            return value;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log("[Min] botspawner-resolve-failed " + ex.Message);
                }
            }

            // 兜底：GameWorld 上直接挂着的 BotSpawner
            try
            {
                GameWorld world = MinGameState.GameWorld;
                if (world != null && spawnerType != null)
                {
                    foreach (PropertyInfo p in world.GetType().GetProperties(flags))
                    {
                        if (p.GetIndexParameters().Length > 0 || p.PropertyType != spawnerType) continue;
                        object value = p.GetValue(world, null);
                        if (value != null)
                        {
                            Log("[Min] botspawner-resolve via=gameworld-prop " + p.Name);
                            return value;
                        }
                    }
                    foreach (FieldInfo f in world.GetType().GetFields(flags))
                    {
                        if (f.FieldType != spawnerType) continue;
                        object value = f.GetValue(world);
                        if (value != null)
                        {
                            Log("[Min] botspawner-resolve via=gameworld-field " + f.Name);
                            return value;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log("[Min] botspawner-gameworld-failed " + ex.Message);
            }

            return null;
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

