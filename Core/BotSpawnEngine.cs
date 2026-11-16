using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using EFT;
using Comfort.Common;
using Diz.Jobs;

namespace SentinelMin.Core
{
    /// <summary>
    /// Bot 生成引擎：接收服务端生成并校验过的 Profile，预载完整资源后在玩家附近激活 Bot。
    ///
    /// 由于本项目引用的 Assembly-CSharp.dll 为“去混淆但未 publicize”版本，
    /// 游戏内部成员统一走 System.Reflection 反射调用。
    ///
    /// 0.16.9 关键真实类型/签名(来自 all_methods 反射日志)：
    ///   BotProfileDataClass..ctor(EPlayerSide, WildSpawnType, BotDifficulty, float spawnTime, BotSpawnParams, bool keepZoneOnSpawn) : IGetProfileData  (PitFireTeam 别名 IProfileData)
    ///   BotCreationDataClass.CreateWithoutProfile(IGetProfileData) : BotCreationDataClass  [static]
    ///   BotCreationDataClass.AddProfile(Profile) / AddPosition(Vector3, int) / GetPosition():GClass682 / Profiles:List&lt;Profile&gt; / SpawnParams
    ///   EFT.ObjectsFactory.LoadBundlesAndCreatePools(PoolsCategory, AssemblyType, ICollection&lt;ResourceKey&gt;, GDelegate62, IProgress, CancellationToken)
    ///   JobPriorityClass.Immediate(静态属性):GDelegate62 ; EFT.ObjectsFactory.DefaultCancellationToken(实例属性)
    ///   Profile.GetAllPrefabPaths(bool):IEnumerable&lt;ResourceKey&gt;
    ///   BotSpawner.method_11(BotOwner, BotCreationDataClass, Action&lt;BotOwner&gt;, bool, Stopwatch)  (日志 22559)
    ///   BotSpawner.GetClosestZone(Vector3, ref float):BotZone ; BotSpawner.GetGroupAndSetEnemies(BotOwner, BotZone):BotsGroup
    ///   BotCreatorClass.ActivateBot(Profile, GClass682 position, BotZone, bool shallBeGroup, Func&lt;BotOwner,BotZone,BotsGroup&gt;, Action&lt;BotOwner&gt;, CancellationToken):Task
    ///   BotsController.CoversData:AICoversData ; AICoversData.GetClosest(Vector3).CorePointInGame:AICorePoint ; AICorePoint.Id
    ///   位置结构 GClass682..ctor(Vector3 pos, int corePointId, bool isUsed)
    /// </summary>
    public static class BotSpawnEngine
    {
        private static Action<string> _log;

        public static void SetLogger(Action<string> log) => _log = log;

        // EFT 的 Bundle/激活 continuation 必须留在 Unity 主线程。门控只允许一个
        // 生成请求在途，避免请求跨越战局结束后继续访问已销毁的 Zone/CorePoint。
        private static Task _spawnChainTail = Task.CompletedTask;
        private static readonly object _spawnChainLock = new object();
        /// <summary>当前是否有生成请求在排队/加载中。</summary>
        public static bool IsBusy =>
            _spawnRequestGate.IsActive;

        /// <summary>资源加载进度 0~1；无加载时为 0。</summary>
        public static float LoadProgress { get; private set; }

        /// <summary>资源加载阶段名；无加载时为 null。</summary>
        public static string LoadStage { get; private set; }

        private static readonly BotSpawnRequestGate _spawnRequestGate =
            new BotSpawnRequestGate();
        private static readonly BotSpawnResultChannel _spawnResults =
            new BotSpawnResultChannel();
        // EFT.ObjectsFactory 是跨局单例，退局时 Raid 池里的 bundle 会被卸载，
        // 但这张表只记「加载过」的路径。若不清，第二局就会把这些必装资源全部
        // 当缓存命中跳过，接着 ActivateBot 报 `xxx.bundle is not loaded`
        // （日志 7428 usec_4_voice.bundle / 7790 usec_head_5.bundle）。
        private static ConditionalWeakTable<
            EFT.ObjectsFactory,
            BundleLoadCacheState> _bundleLoadCaches =
            new ConditionalWeakTable<
                EFT.ObjectsFactory,
                BundleLoadCacheState>();

        /// <summary>退局时清空 bundle 加载缓存（net48 的 ConditionalWeakTable 没有 Clear，直接换表）。</summary>
        public static void ResetBundleCache()
        {
            _bundleLoadCaches = new ConditionalWeakTable<
                EFT.ObjectsFactory,
                BundleLoadCacheState>();
        }

        private static readonly FieldInfo GameWorldObjectsFactoryField =
            typeof(GameWorld).GetField(
                "ObjectsFactory",
                BindingFlags.Instance |
                BindingFlags.NonPublic |
                BindingFlags.Public);

        // 4.1.6 中 GameWorld.ObjectsFactory 是 protected 字段，无公开访问器
        private static EFT.ObjectsFactory GetObjectsFactory()
        {
            GameWorld world =
                SentinelMin.Core.MinGameState.GameWorld;
            return world == null
                ? null
                : (EFT.ObjectsFactory)
                    GameWorldObjectsFactoryField?.GetValue(world);
        }

        private static void Log(string msg)
        {
            try { _log?.Invoke(msg); } catch { }
        }

        public static bool TryConsumeResult(
            out BotSpawnResult result)
        {
            return _spawnResults.TryConsume(out result);
        }

        /// <summary>
        /// 在玩家附近生成 Bot。签名保持与 HealthContext 调用处兼容。
        /// 返回值 true 仅表示已入队, 实际生成异步进行且串行排队(通过 Task 链)。
        /// </summary>
        public static bool SpawnNearPlayer(object botSpawner, object botsController, object localPlayer,
            object wildSpawnType, object botDifficulty, object side, bool asAlly, out string error)
        {
            return SpawnNearPlayer(
                botSpawner,
                botsController,
                localPlayer,
                wildSpawnType,
                botDifficulty,
                side,
                asAlly,
                1,
                out error);
        }

        public static bool SpawnNearPlayer(object botSpawner, object botsController, object localPlayer,
            object wildSpawnType, object botDifficulty, object side, bool asAlly, int count, out string error)
        {
            error = null;
            bool gateEntered = false;
            try
            {
                if (botSpawner == null) { error = "botSpawner 为空"; return false; }
                if (localPlayer == null) { error = "localPlayer 为空"; return false; }
                if (count < 1 || count > 3) { error = "生成数量必须在 1 到 3 之间"; return false; }

                if (!_spawnRequestGate.TryEnter())
                {
                    int percent = (int)(LoadProgress * 100f);
                    error = LoadStage == null
                        ? "上一次生成还在进行，请稍候"
                        : "正在加载装备资源 " + percent + "%，完成前请稍候";
                    Log(
                        "[BotSpawn] 请求被拒绝: " +
                        $"busy stage={LoadStage ?? "none"} " +
                        $"progress={LoadProgress:F3}");
                    return false;
                }
                gateEntered = true;

                var playerComp = localPlayer as Component;
                if (playerComp == null)
                {
                    error = "玩家组件无效";
                    return false;
                }

                Vector3 playerPos = playerComp.transform.position;
                var positionResolver =
                    new BotSpawnPositionResolver(Log);
                IReadOnlyList<Vector3> positions =
                    positionResolver.Resolve(
                        playerComp,
                        count);
                Log(
                    "[BotSpawn] positions prepared before queue " +
                    $"count={positions.Count} " +
                    $"thread={Thread.CurrentThread.ManagedThreadId}");

                // 把新 spawn 挂到链尾, 使用 Unwrap 让链引用 continuation Task 而不是包裹 Task<Task>
                lock (_spawnChainLock)
                {
                    _spawnChainTail = _spawnChainTail.ContinueWith(async _ =>
                    {
                        Log($"[BotSpawn] === 开始生成 side={side} type={wildSpawnType} diff={botDifficulty} asAlly={asAlly} count={count} pos={playerPos} ===");
                        try
                        {
                            await RunSpawnAsync(
                                botSpawner,
                                botsController,
                                localPlayer,
                                side,
                                wildSpawnType,
                                botDifficulty,
                                asAlly,
                                count,
                                positions);
                            _spawnResults.Publish(
                                new BotSpawnResult(
                                    wildSpawnType.ToString(),
                                    asAlly,
                                    count,
                                    true,
                                    "generation_complete"));
                        }
                        catch (Exception ex)
                        {
                            string failure =
                                ex.InnerException?.Message ??
                                ex.Message;
                            Log(
                                "[BotSpawn] RunSpawnAsync 异常: " +
                                ex);
                            _spawnResults.Publish(
                                new BotSpawnResult(
                                    wildSpawnType.ToString(),
                                    asAlly,
                                    count,
                                    false,
                                    failure));
                        }
                        finally
                        {
                            _spawnRequestGate.Exit();
                            LoadProgress = 0f;
                            LoadStage = null;
                            Log("[BotSpawn] 请求门控已释放");
                        }
                    }, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext()).Unwrap();
                }

                gateEntered = false;
                Log($"[BotSpawn] === 已入队 side={side} type={wildSpawnType} diff={botDifficulty} asAlly={asAlly} count={count} pos={playerPos} ===");
                return true;
            }
            catch (Exception ex)
            {
                error = $"SpawnNearPlayer 异常: {ex.Message}";
                Log($"[BotSpawn] SpawnNearPlayer 异常: {ex}");
                return false;
            }
            finally
            {
                if (gateEntered)
                    _spawnRequestGate.Exit();
            }
        }

        private static async Task RunSpawnAsync(
            object botSpawner,
            object botsController,
            object localPlayer,
            object side,
            object wildSpawnType,
            object botDifficulty,
            bool asAlly,
            int count,
            IReadOnlyList<Vector3> positions)
        {
            try
            {
                if (positions == null ||
                    positions.Count != count)
                {
                    throw new InvalidOperationException(
                        "spawn_positions_invalid");
                }

                var profileClient = new BotProfileClient(Log);
                BotProfileBatch batch = await profileClient.RequestAsync(
                    wildSpawnType.ToString(),
                    botDifficulty.ToString(),
                    count);
                await LoadProfileBundles(
                    batch.Profiles);

                for (int i = 0; i < count; i++)
                {
                    Log($"[BotSpawn] position valid index={i} pos={positions[i]}");
                    await ActivateSingleAsync(
                        botSpawner,
                        botsController,
                        localPlayer,
                        side,
                        wildSpawnType,
                        botDifficulty,
                        asAlly,
                        count,
                        batch.Profiles[i],
                        positions[i]);
                }

                Log($"[BotSpawn] === 生成流程完成 count={count} ===");
            }
            catch (Exception ex)
            {
                Log($"[BotSpawn] RunSpawnAsync 失败: {ex.InnerException?.Message ?? ex.Message}");
                throw;
            }
        }

        private static async Task ActivateSingleAsync(
            object botSpawner,
            object botsController,
            object localPlayer,
            object side,
            object wildSpawnType,
            object botDifficulty,
            bool asAlly,
            int groupCount,
            object profile,
            Vector3 spawnPos)
        {
            try
            {
                Profile typedProfile = BotSpawnStageGuard.Require(
                    profile as Profile,
                    "profile_missing");
                BotSpawner typedSpawner = BotSpawnStageGuard.Require(
                    botSpawner as BotSpawner,
                    "bot_spawner_type_mismatch");
                IBotCreator botCreator =
                    BotSpawnStageGuard.Require(
                        FindBotCreator(typedSpawner) as
                        IBotCreator,
                        "bot_creator_type_mismatch");
                Player typedLocalPlayer =
                    BotSpawnStageGuard.Require(
                        localPlayer as Player,
                        "local_player_type_mismatch");
                WildSpawnType profileRole =
                    typedProfile.Info.Settings.Role;
                bool roleIsBossOrFollower =
                    WildSpawnTypeExtension.IsBossOrFollower(
                        profileRole);
                bool roleIsPmc =
                    WildSpawnTypeExtension.IsPmcBot(
                        profileRole);
                bool shouldInitializeGroup =
                    BotSpawnStageGuard.ShouldInitializeSpawnGroup(
                        roleIsBossOrFollower,
                        roleIsPmc);
                Log(
                    $"[BotSpawn] 1) BotCreator = " +
                    $"{botCreator.GetType().Name}");
                Log(
                    $"[BotSpawn] 1-diag) role={profileRole} " +
                    $"ally={asAlly} " +
                    $"bossOrFollower={roleIsBossOrFollower} " +
                        $"pmc={roleIsPmc} " +
                    $"shallBeGroup={shouldInitializeGroup}");

                // 2. 取最近 BotZone
                BotZone zone = BotSpawnStageGuard.Require(
                    GetClosestZone(
                        typedSpawner,
                        spawnPos) as BotZone,
                    "spawn_zone_missing");
                Log($"[BotSpawn] 2) BotZone = {zone.GetType().Name}");

                // 3. BotSpawnParams + ShallBeGroup(true,false,count)
                object spawnParams = BotSpawnStageGuard.Require(
                    CreateBotSpawnParams(
                        asAlly ? groupCount : 1),
                    "spawn_params_creation_failed");
                Log("[BotSpawn] 3) BotSpawnParams 已构造");

                // 4. BotProfileDataClass(=IProfileData, IGetProfileData)
                object profileData = BotSpawnStageGuard.Require(
                    CreateProfileData(
                        side,
                        wildSpawnType,
                        botDifficulty,
                        spawnParams),
                    "profile_data_creation_failed");
                Log($"[BotSpawn] 4) BotProfileDataClass = {profileData.GetType().Name}");

                // 5. BotCreationDataClass.CreateWithoutProfile(profileData)
                BotCreationData botsData =
                    BotSpawnStageGuard.Require(
                        CreateWithoutProfile(profileData) as
                        BotCreationData,
                        "bot_creation_data_missing");
                Log("[BotSpawn] 5) BotCreationDataClass 已创建(无 Profile)");

                Log(
                    $"[BotSpawn] 6) 批次 Bundle 已预载: " +
                    $"{typedProfile.Nickname}");

                // 7. 设置 GroupId/TeamId(友军与玩家同组), 加入 botsData
                bool groupIdentitySynchronized = true;
                if (asAlly)
                {
                    groupIdentitySynchronized =
                        TrySetProfileGroup(
                        typedProfile,
                        typedLocalPlayer);
                }
                botsData.AddProfile(typedProfile);
                Log(
                    "[BotSpawn] 7) Profile 已加入 botsData " +
                    $"groupIdentitySynchronized=" +
                    $"{groupIdentitySynchronized}");

                // 8. AICorePoint + AddPosition
                object closestCorePoint = BotSpawnStageGuard.Require(
                    GetClosestCorePoint(
                        botsController,
                        spawnPos),
                    "ai_core_point_missing");
                int corePointId = Convert.ToInt32(GetMember(closestCorePoint, "Id") ?? 0);
                botsData.AddPosition(
                    spawnPos,
                    corePointId);
                Log($"[BotSpawn] 8) AICorePoint.Id={corePointId}, AddPosition 完成 pos={spawnPos}");

                var context = new SpawnActivationContext(
                    typedSpawner,
                    botsData,
                    typedLocalPlayer,
                    asAlly,
                    shouldInitializeGroup);

                Func<BotOwner, BotZone, BotsGroup> groupAction =
                    (owner, ownerZone) =>
                        GetSpawnGroup(
                            context,
                            owner,
                            ownerZone);
                Action<BotOwner> onActivate =
                    owner =>
                        OnActivate(
                            context,
                            owner);

                // BotCreationDataClass 重载会在 groupAction 前设置
                // owner.SpawnProfileData；Profile/GClass682 重载不会。
                typedSpawner._inSpawnProcess++;

                try
                {
                    Log(
                        "[BotSpawn] 11) 调用 ActivateBot " +
                        "payload=BotCreationDataClass ...");
                    await botCreator.ActivateBot(
                        botsData,
                        zone,
                        shouldInitializeGroup,
                        groupAction,
                        onActivate,
                        CancellationToken.None);
                }
                catch (Exception ex)
                {
                    Log($"[BotSpawn] ActivateBot 异常: {ex}");
                    if (!context.WorldEntryConfirmed)
                    {
                        typedSpawner._inSpawnProcess =
                            Math.Max(
                                0,
                                typedSpawner._inSpawnProcess -
                                1);
                    }
                    throw new InvalidOperationException(
                        "bot_activation_failed",
                        ex.InnerException ?? ex);
                }

                Log("[BotSpawn] ActivateBot Task 完成");
                if (!context.WorldEntryConfirmed)
                {
                    typedSpawner._inSpawnProcess =
                        Math.Max(
                            0,
                            typedSpawner._inSpawnProcess -
                            1);
                    throw new InvalidOperationException(
                        "bot_world_entry_not_confirmed");
                }

                if (!context.WorldRegistrationCompleted)
                {
                    throw new InvalidOperationException(
                        "bot_world_registration_not_completed");
                }

                BotOwner activatedOwner =
                    BotSpawnStageGuard.Require(
                        context.ActivatedOwner as BotOwner,
                        "activated_bot_owner_missing");
                if (asAlly)
                {
                    await WaitForFollowerInitializationWindowAsync(
                        context,
                        activatedOwner,
                        typedLocalPlayer);
                    if (!BodyguardFollowerService.TryInitialize(
                            activatedOwner,
                            typedLocalPlayer,
                            Log))
                    {
                        throw new InvalidOperationException(
                            "bodyguard_follower_initialization_failed");
                    }
                }

                LogBotAiState(
                    activatedOwner,
                    context);
                Log(
                    $"[BotSpawn] activated profile=" +
                    $"{typedProfile.ProfileId} ally={asAlly} " +
                    "worldEntryConfirmed=true");
            }
            catch (Exception ex)
            {
                Log($"[BotSpawn] ActivateSingleAsync 异常: {ex}");
                throw;
            }
        }

        // ============================================================
        // 各步骤实现(游戏内部成员统一走反射, 保证编译)
        // ============================================================

        // 1) BotSpawner.BotCreator (属性/字段, 类型实现 IBotCreator)
        private static object FindBotCreator(object botSpawner)
        {
            try
            {
                var prop = botSpawner.GetType().GetProperty("BotCreator",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (prop != null)
                {
                    var v = prop.GetValue(botSpawner);
                    if (v != null) return v;
                }
            }
            catch { }

            var ibotCreator = ResolveType("IBotCreator");
            foreach (var f in botSpawner.GetType().GetFields(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance))
            {
                try
                {
                    var val = f.GetValue(botSpawner);
                    if (val == null) continue;
                    if (ibotCreator != null && ibotCreator.IsInstanceOfType(val)) return val;
                    if (f.FieldType.Name.IndexOf("BotCreator", StringComparison.OrdinalIgnoreCase) >= 0) return val;
                }
                catch { }
            }
            return null;
        }

        // 2) BotSpawner.GetClosestZone(Vector3, ref float)
        private static object GetClosestZone(object botSpawner, Vector3 pos)
        {
            try
            {
                foreach (var m in botSpawner.GetType().GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                {
                    if (m.Name != "GetClosestZone") continue;
                    var ps = m.GetParameters();
                    if (ps.Length == 2 && ps[0].ParameterType == typeof(Vector3) && ps[1].ParameterType.IsByRef)
                    {
                        object[] args = { pos, 0f };
                        return m.Invoke(botSpawner, args);
                    }
                }
            }
            catch (Exception ex) { Log($"[BotSpawn] GetClosestZone: {ex.Message}"); }
            return null;
        }

        // 3) BotSpawnParams + ShallBeGroup(true,false,count)
        private static object CreateBotSpawnParams(int count)
        {
            try
            {
                var t = ResolveType("BotSpawnParams");
                if (t == null) return null;
                var sp = Activator.CreateInstance(t);

                var shallType = ResolveType("ShallBeGroupParams");
                if (shallType != null)
                {
                    var ctor = shallType.GetConstructor(new[] { typeof(bool), typeof(bool), typeof(int) });
                    if (ctor != null)
                    {
                        var shall = ctor.Invoke(new object[] { true, false, count });
                        var prop = t.GetProperty("ShallBeGroup");
                        prop?.SetValue(sp, shall);
                    }
                }
                return sp;
            }
            catch (Exception ex) { Log($"[BotSpawn] CreateBotSpawnParams: {ex.Message}"); return null; }
        }

        // 4) BotProfileDataClass(EPlayerSide, WildSpawnType, BotDifficulty, float, BotSpawnParams, bool)
        private static object CreateProfileData(object side, object wildSpawnType, object botDifficulty, object spawnParams)
        {
            try
            {
                var t = ResolveType("GetProfileDataParams");
                if (t == null) { Log("[BotSpawn] 找不到 GetProfileDataParams 类型"); return null; }

                foreach (var ctor in t.GetConstructors())
                {
                    var ps = ctor.GetParameters();
                    if (ps.Length == 6)
                        return ctor.Invoke(new object[] { side, wildSpawnType, botDifficulty, 0f, spawnParams, false });
                    if (ps.Length == 5)
                        return ctor.Invoke(new object[] { side, wildSpawnType, botDifficulty, 0f, spawnParams });
                }
            }
            catch (Exception ex) { Log($"[BotSpawn] CreateProfileData: {ex.InnerException?.Message ?? ex.Message}"); }
            return null;
        }

        // 5) BotCreationDataClass.CreateWithoutProfile(IGetProfileData) [static]
        private static object CreateWithoutProfile(object profileData)
        {
            try
            {
                var t = ResolveType("BotCreationData");
                if (t == null) { Log("[BotSpawn] 找不到 BotCreationDataClass 类型"); return null; }
                var m = t.GetMethod("CreateWithoutProfile", BindingFlags.Public | BindingFlags.Static);
                if (m == null) { Log("[BotSpawn] 找不到 CreateWithoutProfile 方法"); return null; }
                return m.Invoke(null, new[] { profileData });
            }
            catch (Exception ex) { Log($"[BotSpawn] CreateWithoutProfile: {ex.InnerException?.Message ?? ex.Message}"); return null; }
        }

        // AI uses its current Profile resources. Passing allCustomization=true
        // expands the load beyond the selected Bot appearance and can stall the
        // raid pool on resources that the spawned Bot does not need.
        private static async Task LoadProfileBundles(
            IReadOnlyList<Profile> profiles)
        {
            try
            {
                EFT.ObjectsFactory poolMgr =
                    BotSpawnStageGuard.Require(
                    GetObjectsFactory(),
                    "bundle_pool_manager_missing");
                if (profiles == null ||
                    profiles.Count == 0)
                {
                    throw new InvalidOperationException(
                        "bundle_profiles_missing");
                }

                var profileResources =
                    new ResourceKey[profiles.Count][];
                int rootsBeforeDeduplication = 0;
                for (int i = 0; i < profiles.Count; i++)
                {
                    Profile profile =
                        BotSpawnStageGuard.Require(
                            profiles[i],
                            "bundle_profile_missing");
                    ResourceKey[] selected =
                        BotBundleLoadPolicy
                            .SelectCurrentProfileResources(
                                profile.GetAllPrefabPaths);
                    if (selected.Length == 0)
                    {
                        throw new InvalidOperationException(
                            "bundle_resource_paths_missing");
                    }

                    profileResources[i] = selected;
                    rootsBeforeDeduplication +=
                        selected.Length;
                }

                ResourceKey[] uniqueResources =
                    BotBundleLoadPolicy.MergeUniqueResources(
                        profileResources,
                        resource => resource?.path);
                if (uniqueResources.Length == 0)
                {
                    throw new InvalidOperationException(
                        "bundle_resource_paths_missing");
                }

                BundleLoadCacheState bundleCache =
                    _bundleLoadCaches.GetValue(
                        poolMgr,
                        _ => new BundleLoadCacheState());
                string[] successfulPaths;
                lock (bundleCache.SyncRoot)
                {
                    successfulPaths =
                        bundleCache.SuccessfulPaths.ToArray();
                }
                ResourceKey[] resources =
                    BotBundleLoadPolicy
                        .FilterSuccessfullyLoadedResources(
                            uniqueResources,
                            successfulPaths,
                            resource => resource?.path);
                int cacheHits =
                    uniqueResources.Length -
                    resources.Length;
                Log(
                    "[BotSpawn] 6b-batch) " +
                    $"profiles={profiles.Count} " +
                    $"rootsBeforeDedup=" +
                    $"{rootsBeforeDeduplication} " +
                    $"rootsAfterDedup={uniqueResources.Length} " +
                    $"cacheHits={cacheHits} " +
                    $"rootsAfterCache={resources.Length}");
                if (resources.Length == 0)
                {
                    Log(
                        "[BotSpawn] 6b-cache) " +
                        "全部资源已由本插件在当前 PoolManager " +
                        $"生命周期成功加载，跳过原生请求 " +
                        $"resources={uniqueResources.Length}");
                    return;
                }

                try
                {
                    int bodyCount = 0;
                    for (int i = 0; i < resources.Length; i++)
                    {
                        ResourceKey rk = resources[i];
                        var pathVal = GetMember(rk, "Path") ?? GetMember(rk, "path");
                        string p = pathVal?.ToString() ?? "?";
                        if (p.IndexOf("character", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            p.IndexOf("customization", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            p.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            p.IndexOf("head", StringComparison.OrdinalIgnoreCase) >= 0)
                            bodyCount++;
                    }
                    Log(
                        "[BotSpawn] 6b-diag) 当前批次 Bot prefab " +
                        $"路径共 {resources.Length} 项, " +
                        $"疑似外观(身体/脸/头) {bodyCount} 项, " +
                        "allCustomization=false");
                }
                catch (Exception dex) { Log($"[BotSpawn] 6b-diag) 诊断枚举失败: {dex.Message}"); }

                // PoolManager owns shared jobs; only raid teardown may cancel
                // this request without leaving a partially retained job.
                CancellationToken loadToken =
                    BotBundleLoadPolicy.SelectRaidCancellationToken(
                        EFT.ObjectsFactory.DefaultCancellationToken);
                Stopwatch stopwatch =
                    Stopwatch.StartNew();
                string synchronizationContext =
                    SynchronizationContext.Current?
                        .GetType().FullName ??
                    "null";
                ResourceKey[][] loadPlan =
                    BotBundleLoadPolicy.CreateNativeLoadPlan(
                        resources);
                ResourceKey[] loadRequest =
                    loadPlan[0];
                long lastProgressTimestamp = 0;
                var progress =
                    new Progress<EFT.InitLevelProgress>(value =>
                    {
                        long now = Stopwatch.GetTimestamp();
                        long previous =
                            Interlocked.Read(
                                ref lastProgressTimestamp);
                        if (previous != 0 &&
                            now - previous <
                                Stopwatch.Frequency)
                        {
                            return;
                        }

                        Interlocked.Exchange(
                            ref lastProgressTimestamp,
                            now);
                        LoadProgress = value.Progress;
                        LoadStage = value.Stage.ToString();
                        Log(
                            "[BotSpawn] 6b-progress) " +
                            "strategy=batch_single_native_request " +
                            $"count={loadRequest.Length} " +
                            $"stage={value.Stage} " +
                            $"progress={value.Progress:F4} " +
                            $"elapsedMs={stopwatch.ElapsedMilliseconds}");
                    });
                Log(
                    "[BotSpawn] 6b-load) 原生单请求加载开始 " +
                    $"resources={loadRequest.Length} " +
                    "requests=1 priority=Immediate " +
                    "cancellation=raid_lifetime " +
                    $"thread={Thread.CurrentThread.ManagedThreadId} " +
                    $"syncContext={synchronizationContext} " +
                    $"taskScheduler={TaskScheduler.Current.GetType().FullName}");

                if (!PoolResourceLoadGate.TryEnter(
                        "bot_spawn",
                        out IDisposable loadLease))
                {
                    throw new InvalidOperationException(
                        "pool_resource_load_busy:" +
                        PoolResourceLoadGate.ActiveOwner);
                }

                try
                {
                    await JobScheduler.Yield();
                    await poolMgr.LoadBundlesAndCreatePools(
                        EFT.ObjectsFactory.PoolsCategory.Raid,
                        EFT.ObjectsFactory.AssemblyType.Local,
                        loadRequest,
                        Diz.Jobs.JobYieldPriority.Immediate,
                        progress,
                        loadToken);
                }
                finally
                {
                    loadLease.Dispose();
                }
                lock (bundleCache.SyncRoot)
                {
                    for (int i = 0;
                         i < loadRequest.Length;
                         i++)
                    {
                        string path =
                            loadRequest[i]?.path;
                        if (!string.IsNullOrEmpty(path))
                        {
                            bundleCache.SuccessfulPaths.Add(
                                path);
                        }
                    }
                }
                await JobScheduler.Yield();

                Log(
                    "[BotSpawn] 6b) 资源 Bundle 预加载完成 " +
                    $"(原生单请求, 批次精确资源, " +
                    $"Profile={profiles.Count}, " +
                    $"请求 {resources.Length} 项, " +
                    $"缓存命中 {cacheHits} 项, " +
                    $"elapsedMs={stopwatch.ElapsedMilliseconds})");
            }
            catch (InvalidOperationException ex)
            {
                Log($"[BotSpawn] 6b) 失败: {ex.Message}");
                throw;
            }
            catch (Exception ex)
            {
                Exception cause =
                    ex.InnerException ??
                    ex;
                Log($"[BotSpawn] 6b) 失败: 批次 Bundle 加载异常: {cause.Message}");
                throw new InvalidOperationException(
                    "bundle_load_failed",
                    cause);
            }
        }

        // Profile 标识只做辅助同步。真正的友军关系由玩家 BotsGroup 建立，
        // 因此字段或属性映射变化不能阻断 Bot 激活。
        private static bool TrySetProfileGroup(
            object profile,
            object localPlayer)
        {
            try
            {
                object info = GetMember(profile, "Info");
                if (info == null)
                {
                    Log(
                        "[BotSpawn] 7-diag) 跳过保镖分组标识同步: " +
                        "profile.Info 缺失");
                    return false;
                }

                var playerProfile = GetMember(localPlayer, "Profile");
                var playerInfo = GetMember(playerProfile, "Info");

                object groupId = playerInfo != null
                    ? GetMember(playerInfo, "GroupId")
                    : null;
                bool playerGroupSynchronized = true;
                if (groupId == null ||
                    string.IsNullOrEmpty(groupId.ToString()))
                {
                    groupId = "SkyShield";
                    if (playerInfo != null)
                    {
                        playerGroupSynchronized =
                            BotSpawnStageGuard.TrySetPublicMember(
                                playerInfo,
                                "GroupId",
                                groupId);
                    }
                }

                bool botGroupSynchronized =
                    BotSpawnStageGuard.TrySetPublicMember(
                        info,
                        "GroupId",
                        groupId);
                object teamId = playerInfo != null
                    ? GetMember(playerInfo, "TeamId")
                    : null;
                bool teamSynchronized = teamId == null ||
                    BotSpawnStageGuard.TrySetPublicMember(
                        info,
                        "TeamId",
                        teamId);
                bool synchronized =
                    playerGroupSynchronized &&
                    botGroupSynchronized &&
                    teamSynchronized;

                Log(
                    $"[BotSpawn] 7-diag) 保镖 GroupId='{groupId}' " +
                    $"player={playerGroupSynchronized} " +
                    $"bot={botGroupSynchronized} " +
                    $"team={teamSynchronized}");
                return synchronized;
            }
            catch (Exception ex)
            {
                Log(
                    "[BotSpawn] 7-diag) 保镖分组标识同步失败，" +
                    $"继续原生 BotsGroup: {ex.Message}");
                return false;
            }
        }

        // AddProfile(botsData, profile)
        private static void AddProfile(object botsData, object profile)
        {
            try
            {
                MethodInfo method = BotSpawnStageGuard.Require(
                    botsData.GetType().GetMethod(
                        "AddProfile",
                        BindingFlags.Public |
                        BindingFlags.Instance),
                    "bot_creation_add_profile_method_missing");
                method.Invoke(
                    botsData,
                    new[] { profile });
            }
            catch (InvalidOperationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "bot_creation_add_profile_failed",
                    ex.InnerException ?? ex);
            }
        }

        // 8) GetClosestCorePoint: 优先 AICorePointHolder.GetClosest(Vector3) 静态方法(反射日志确认返回 AICorePoint)
        //    回退 BotsController.CoversData.GetClosest(Vector3):GroupPoint -> .CorePointInGame
        //    注意: AICoversData 上 GetClosest 存在两个重载, 直接 GetMethod 会 AmbiguousMatch, 必须传参数签名
        private static object GetClosestCorePoint(object botsController, Vector3 pos)
        {
            try
            {
                // 首选: AICorePointHolder.GetClosest(Vector3) - 直接返回 AICorePoint
                var holderType = ResolveType("AICorePointHolder");
                if (holderType != null)
                {
                    var m = holderType.GetMethod("GetClosest", BindingFlags.Public | BindingFlags.Static,
                        null, new[] { typeof(Vector3) }, null);
                    if (m != null)
                    {
                        var cp = m.Invoke(null, new object[] { pos });
                        if (cp != null)
                        {
                            Log($"[BotSpawn] AICorePointHolder.GetClosest 返回 CorePoint={cp.GetType().Name}");
                            return cp;
                        }
                    }
                }

                // 回退: BotsController.CoversData.GetClosest(Vector3)
                if (botsController == null) return null;
                var covers = GetMember(botsController, "CoversData");
                if (covers == null) return null;
                var getClosest = covers.GetType().GetMethod("GetClosest", BindingFlags.Public | BindingFlags.Instance,
                    null, new[] { typeof(Vector3) }, null);
                if (getClosest == null) return null;
                var groupPoint = getClosest.Invoke(covers, new object[] { pos });
                if (groupPoint == null) return null;
                return GetMember(groupPoint, "CorePointInGame");
            }
            catch (Exception ex) { Log($"[BotSpawn] GetClosestCorePoint: {ex.InnerException?.Message ?? ex.Message}"); return null; }
        }

        // AddPosition(botsData, Vector3, int)
        private static void AddPosition(object botsData, Vector3 pos, int corePointId)
        {
            try
            {
                MethodInfo method = BotSpawnStageGuard.Require(
                    botsData.GetType().GetMethod(
                        "AddPosition",
                        BindingFlags.Public |
                        BindingFlags.Instance,
                        null,
                        new[] { typeof(Vector3), typeof(int) },
                        null),
                    "bot_creation_add_position_method_missing");
                method.Invoke(
                    botsData,
                    new object[] { pos, corePointId });
            }
            catch (InvalidOperationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "bot_creation_add_position_failed",
                    ex.InnerException ?? ex);
            }
        }

        // GetCorePointIdFromData: 取 botsData.GetPosition().CorePointId 或兜底
        private static int GetCorePointIdFromData(object botsData, int fallback)
        {
            try
            {
                var getPos = botsData.GetType().GetMethod("GetPosition", BindingFlags.Public | BindingFlags.Instance);
                if (getPos == null) return fallback;
                var pos = getPos.Invoke(botsData, null);
                if (pos == null) return fallback;
                var cpId = GetMember(pos, "CorePointId");
                if (cpId is int i) return i;
                var prop = pos.GetType().GetProperty("CorePointId");
                if (prop != null) return Convert.ToInt32(prop.GetValue(pos));
                return fallback;
            }
            catch { return fallback; }
        }

        private static BotsGroup GetSpawnGroup(
            SpawnActivationContext context,
            BotOwner owner,
            BotZone zone)
        {
            try
            {
                var botSpawner =
                    (BotSpawner)context.BotSpawner;
                BotsGroup group = context.AsAlly
                    ? GetOrCreateAllyGroup(
                        botSpawner,
                        (Player)context.LocalPlayer,
                        owner,
                        zone)
                    : botSpawner.GetGroupAndSetEnemies(
                        owner,
                        zone);

                if (group == null)
                {
                    throw new InvalidOperationException(
                        "spawn_group_missing");
                }

                Log(
                    $"[BotSpawn] groupAction 完成: " +
                    $"group={group.GetType().Name} " +
                    $"ally={context.AsAlly}");
                return group;
            }
            catch (Exception ex)
            {
                Log($"[BotSpawn] groupAction 异常: {ex}");
                throw;
            }
        }

        private static BotsGroup GetOrCreateAllyGroup(
            BotSpawner botSpawner,
            Player localPlayer,
            BotOwner owner,
            BotZone zone)
        {
            EPlayerSide originalSide =
                owner.Side;
            owner.Profile.Info.Side =
                localPlayer.Side;
            Log(
                "[BotSpawn] runtime-side " +
                $"profile={owner.ProfileId} " +
                $"before={originalSide} " +
                $"after={owner.Side} " +
                $"leader={localPlayer.Side}");

            BotsGroup group = localPlayer.BotsGroup;
            if (group == null)
            {
                group = new BotsGroup(
                    zone,
                    botSpawner.BotGame,
                    owner,
                    botSpawner.GetBotEnemiesList(owner).ToList(),
                    botSpawner._deadBodiesController,
                    botSpawner._allPlayers,
                    true);
                botSpawner.Groups.AddNoKey(
                    group,
                    zone);
                localPlayer.BotsGroup = group;
                group.Lock();
                Log("[BotSpawn] 已创建玩家友军 BotsGroup");
            }
            else
            {
                Log("[BotSpawn] 复用玩家现有 BotsGroup");
            }

            group.Side =
                localPlayer.Side;
            BodyguardAllianceRegistry.Register(
                group,
                localPlayer,
                Log);
            group.RemoveEnemy(
                localPlayer,
                EBotEnemyCause.initial);
            group.AddAlly(localPlayer);
            group.AddMember(
                owner,
                false);
            return group;
        }

        private static async Task
            WaitForFollowerInitializationWindowAsync(
                SpawnActivationContext context,
                BotOwner owner,
                Player localPlayer)
        {
            const int maxFrameWaits = 600;
            int registrationFrame =
                Time.frameCount;
            string reason =
                "post_registration_frame_pending";

            for (int attempt = 0;
                 attempt < maxFrameWaits;
                 attempt++)
            {
                bool frameAdvanced =
                    Time.frameCount >
                    registrationFrame;
                bool botActive =
                    owner != null &&
                    owner.BotState ==
                    EBotState.Active;
                bool componentsReady = false;

                if (!context.WorldRegistrationCompleted)
                {
                    reason =
                        "world_registration_not_completed";
                }
                else if (!frameAdvanced)
                {
                    reason =
                        "post_registration_frame_pending";
                }
                else if (!botActive)
                {
                    reason =
                        "bot_not_active";
                }
                else
                {
                    componentsReady =
                        BodyguardFollowerService
                            .IsReadyForInitialization(
                                owner,
                                localPlayer,
                                out reason);
                }

                if (BodyguardFollowerRules
                    .CanInitializeNativeFollower(
                        context.WorldRegistrationCompleted,
                        frameAdvanced,
                        botActive,
                        componentsReady))
                {
                    Log(
                        "[BotSpawn] follower-ready " +
                        $"profile={owner.ProfileId} " +
                        $"registrationFrame=" +
                        $"{registrationFrame} " +
                        $"currentFrame={Time.frameCount} " +
                        $"waitFrames=" +
                        $"{Time.frameCount - registrationFrame} " +
                        $"attempts={attempt + 1} " +
                        $"botState={owner.BotState}");
                    return;
                }

                if (attempt > 0 && attempt % 60 == 0)
                {
                    Log(
                        "[BotSpawn] follower-wait " +
                        $"attempt={attempt} " +
                        $"state={(owner == null ? "null" : owner.BotState.ToString())} " +
                        $"weaponReady={(owner != null && owner.WeaponManager != null && owner.WeaponManager.IsReady)} " +
                        $"reason={reason}");
                }
                await Task.Yield();
            }

            Log(
                "[BotSpawn] follower-ready=false " +
                $"profile={owner?.ProfileId ?? "missing"} " +
                $"registrationFrame={registrationFrame} " +
                $"currentFrame={Time.frameCount} " +
                $"reason={reason} " +
                $"botState={(owner == null ? "null" : owner.BotState.ToString())} " +
                $"weaponReady={(owner != null && owner.WeaponManager != null && owner.WeaponManager.IsReady)} " +
                $"group={(owner != null && owner.BotsGroup != null)} " +
                $"botGame={(owner != null && owner.BotsGroup != null && owner.BotsGroup.BotGame != null)} " +
                $"hands={(owner == null || owner.GetPlayer == null || owner.GetPlayer.HandsController == null ? "null" : owner.GetPlayer.HandsController.GetType().Name)}");
            CompatLedger.Note("spawn", "follower-not-ready " + reason);
            throw new InvalidOperationException(
                "bodyguard_follower_not_ready:" +
                reason);
        }

        private static void OnActivate(
            SpawnActivationContext context,
            BotOwner owner)
        {
            try
            {
                var botSpawner =
                    (BotSpawner)context.BotSpawner;
                var botsData =
                    (BotCreationData)context.BotsData;
                var localPlayer =
                    (Player)context.LocalPlayer;
                Stopwatch stopWatch =
                    Stopwatch.StartNew();

                Log(
                    $"[BotSpawn] onActivate 触发: " +
                    $"profile={owner.ProfileId}");
                bool activateThrew = false;
                try
                {
                    botSpawner.ActivateBotCallback(
                        owner,
                        botsData,
                        spawned =>
                        {
                            context.TryConfirmWorldEntry(
                                spawned);
                            Log(
                                "[BotSpawn] method_11 回调: " +
                                "bot 已放入世界 " +
                                $"profile={spawned.ProfileId}");

                            if (context.AsAlly)
                            {
                                MakeAlly(
                                    spawned,
                                    localPlayer);
                            }
                        },
                        context.ShouldInitializeGroup,
                        stopWatch);
                }
                catch (Exception ex)
                {
                    // 别的 mod 可能在 ActivateBotCallback 的链上抛（例如
                    // MoreBotsAPI 的 HuntManager.OnBotCreated 会 NRE）。
                    // 不能让它把我们的后续兜底一起带走：
                    // 记录后继续，由 EnsureWeaponPreActivated 自己把
                    // PreActive -> Active 那一步接上。
                    activateThrew = true;
                    Log(
                        "[BotSpawn] activate-callback-threw " +
                        $"profile={owner.ProfileId} " +
                        $"type={ex.GetType().Name} " +
                        $"msg={ex.Message}（已忽略，继续兜底）");
                    CompatLedger.Note("spawn", "activate-callback-threw " + ex.GetType().Name);
                }

                context.MarkWorldRegistrationComplete();
                Log(
                    "[BotSpawn] method_11 已完成 " +
                    $"profile={owner.ProfileId} " +
                    $"worldRegistrationCompleted=true " +
                    $"activateThrew={activateThrew}");
                EnsureWeaponPreActivated(owner);
            }
            catch (Exception ex)
            {
                Log($"[BotSpawn] onActivate 异常: {ex}");
                throw;
            }
        }

        private static void EnsureWeaponPreActivated(BotOwner owner)
        {
            try
            {
                if (owner == null)
                {
                    return;
                }
                if (owner.BotState == EBotState.PreActive &&
                    owner.WeaponManager != null &&
                    !owner.WeaponManager.IsReady)
                {
                    Log(
                        "[BotSpawn] preactivate-fallback " +
                        $"profile={owner.ProfileId} " +
                        $"state={owner.BotState}");
                    try
                    {
                        owner.WeaponManager.Selector.TakeMainWeapon();
                        Log(
                            "[BotSpawn] preactivate-takemain ok " +
                            $"profile={owner.ProfileId}");
                    }
                    catch (Exception takeEx)
                    {
                        CompatLedger.Note("spawn", "preactivate-takemain-threw " + takeEx.GetType().Name);
                        Log(
                            "[BotSpawn] preactivate-takemain 异常: " +
                            $"{takeEx.GetType().Name} " +
                            $"{takeEx.Message}");
                        try
                        {
                            owner.WeaponManager.PreActivate();
                            Log(
                                "[BotSpawn] preactivate-full ok " +
                                $"profile={owner.ProfileId}");
                        }
                        catch (Exception fullEx)
                        {
                            Log(
                                "[BotSpawn] preactivate-full 跳过: " +
                                $"{fullEx.GetType().Name} " +
                                $"{fullEx.Message}");
                        }
                    }
                }
                if (owner.BotState == EBotState.NonActive)
                {
                    Log(
                        "[BotSpawn] postactivate-fallback " +
                        $"profile={owner.ProfileId}");
                    owner.PostActivate();
                }
            }
            catch (Exception ex)
            {
                Log(
                    "[BotSpawn] preactivate-fallback 异常: " +
                    $"{ex.GetType().Name} {ex.Message}");
            }
        }

        private static void LogBotAiState(
            BotOwner owner,
            SpawnActivationContext context)
        {
            try
            {
                object profile = GetMember(owner, "Profile");
                object info = GetMember(profile, "Info");
                object settings = GetMember(info, "Settings");
                object role = GetMember(settings, "Role") ??
                    "unknown";
                object boss = GetMember(owner, "Boss");
                object brain = GetMember(owner, "Brain");
                object patrollingData =
                    GetMember(owner, "PatrollingData");

                Log(
                    "[BotSpawn] ai-state " +
                    $"role={role} " +
                    $"shallBeGroup=" +
                    $"{context.ShouldInitializeGroup} " +
                    $"IamBoss={DescribeMember(boss, "IamBoss")} " +
                    $"BossLogic={DescribeMember(boss, "BossLogic")} " +
                    $"BaseBrain={DescribeMember(brain, "BaseBrain")} " +
                    $"PatrolMode=" +
                    $"{DescribeRuntimeType(GetMember(patrollingData, "PatrolMove"))} " +
                    $"PointChooser=" +
                    $"{DescribeRuntimeType(GetMember(patrollingData, "PointChooser"))}");
            }
            catch (Exception ex)
            {
                Log(
                    "[BotSpawn] ai-state unavailable: " +
                    ex.Message);
            }
        }

        private static string DescribeMember(
            object target,
            params string[] memberNames)
        {
            if (target == null)
                return "null";

            foreach (string memberName in memberNames)
            {
                object value = GetMember(
                    target,
                    memberName);
                if (value != null)
                {
                    Type valueType = value.GetType();
                    return value is string ||
                        valueType.IsValueType ||
                        valueType.IsEnum
                            ? value.ToString()
                            : valueType.FullName ??
                                valueType.Name;
                }
            }

            return "unavailable";
        }

        private static string DescribeRuntimeType(
            object value)
        {
            if (value == null)
                return "null";

            Type type = value.GetType();
            return type.FullName ?? type.Name;
        }

        // ============================================================
        // 通用反射工具
        // ============================================================

        // ---- 友军结盟 ----
        private static void MakeAlly(object botOwner, object localPlayer)
        {
            try
            {
                object memory = BotSpawnStageGuard.Require(
                    GetMember(botOwner, "Memory"),
                    "ally_memory_missing");
                MethodInfo deleteEnemyMethod = null;
                foreach (MethodInfo method in memory.GetType().GetMethods(
                             BindingFlags.Public |
                             BindingFlags.Instance))
                {
                    if (method.Name != "DeleteInfoAboutEnemy")
                        continue;
                    ParameterInfo[] parameters =
                        method.GetParameters();
                    if (parameters.Length == 1 &&
                        parameters[0].ParameterType.IsInstanceOfType(
                            localPlayer))
                    {
                        deleteEnemyMethod = method;
                        break;
                    }
                }
                deleteEnemyMethod = BotSpawnStageGuard.Require(
                    deleteEnemyMethod,
                    "ally_memory_clear_method_missing");
                deleteEnemyMethod.Invoke(
                    memory,
                    new[] { localPlayer });
                Log("[BotSpawn] 已清除对玩家敌意记忆");

                object group = BotSpawnStageGuard.Require(
                    GetMember(botOwner, "BotsGroup"),
                    "ally_bot_group_missing");
                MethodInfo addAllyMethod = null;
                MethodInfo removeEnemyMethod = null;
                foreach (MethodInfo method in group.GetType().GetMethods(
                             BindingFlags.Public |
                             BindingFlags.Instance))
                {
                    ParameterInfo[] parameters =
                        method.GetParameters();
                    if (parameters.Length < 1 ||
                        !parameters[0].ParameterType.IsInstanceOfType(
                            localPlayer))
                    {
                        continue;
                    }

                    if (method.Name == "AddAlly" &&
                        parameters.Length == 1)
                    {
                        addAllyMethod = method;
                    }
                    else if (method.Name == "RemoveEnemy" &&
                             (parameters.Length == 1 ||
                              parameters.Length == 2))
                    {
                        if (removeEnemyMethod == null ||
                            parameters.Length <
                            removeEnemyMethod.GetParameters().Length)
                        {
                            removeEnemyMethod = method;
                        }
                    }
                }

                addAllyMethod = BotSpawnStageGuard.Require(
                    addAllyMethod,
                    "ally_add_method_missing");
                removeEnemyMethod = BotSpawnStageGuard.Require(
                    removeEnemyMethod,
                    "ally_remove_enemy_method_missing");
                ParameterInfo[] removeParameters =
                    removeEnemyMethod.GetParameters();
                var removeArguments =
                    new object[removeParameters.Length];
                removeArguments[0] = localPlayer;
                if (removeParameters.Length == 2 &&
                    removeParameters[1].ParameterType.IsEnum)
                {
                    Array values = Enum.GetValues(
                        removeParameters[1].ParameterType);
                    if (values.Length > 0)
                        removeArguments[1] =
                            values.GetValue(0);
                }
                removeEnemyMethod.Invoke(
                    group,
                    removeArguments);
                Log("[BotSpawn] 已从敌人列表移除玩家");

                addAllyMethod.Invoke(
                    group,
                    new[] { localPlayer });
                Log("[BotSpawn] 已将玩家加为盟友");
            }
            catch (InvalidOperationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "ally_relationship_setup_failed",
                    ex.InnerException ?? ex);
            }
        }

        // ---- 类型解析 ----
        private static readonly Dictionary<string, Type> _typeCache = new Dictionary<string, Type>();

        private static Type ResolveType(string simpleName)
        {
            if (_typeCache.TryGetValue(simpleName, out var cached)) return cached;

            Type found = null;
            string[] candidates = { simpleName, "EFT." + simpleName, "EFT.Game.Spawning." + simpleName };
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                foreach (var cand in candidates)
                {
                    try { found = asm.GetType(cand); } catch { }
                    if (found != null) break;
                }
                if (found != null) break;
            }
            if (found == null)
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type[] types;
                    try { types = asm.GetTypes(); } catch { continue; }
                    foreach (var t in types)
                    {
                        if (t.Name == simpleName) { found = t; break; }
                    }
                    if (found != null) break;
                }
            }
            _typeCache[simpleName] = found;
            return found;
        }

        private static object GetMember(object obj, string name)
        {
            if (obj == null) return null;
            try
            {
                var p = obj.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                if (p != null) return p.GetValue(obj);
                var f = obj.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance);
                if (f != null) return f.GetValue(obj);
            }
            catch { }
            return null;
        }

        private sealed class BundleLoadCacheState
        {
            public object SyncRoot { get; } =
                new object();
            public HashSet<string> SuccessfulPaths { get; } =
                new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase);
        }
    }
}

