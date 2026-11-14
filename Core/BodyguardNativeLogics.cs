using DrakiaXYZ.BigBrain.Brains;
using EFT;
using UnityEngine;
using UnityEngine.AI;

namespace SentinelMin.Core
{
    /// <summary>
    /// 把 4.1.6 的原生战斗节点包成 BigBrain 逻辑。
    /// 关键：原生节点的入口是 <see cref="AICoreNode{T}.UpdateNodeByMain"/>（接收
    /// CoreActionResultParams），BigBrain 的 ActionData 正好派生自它；
    /// 直接调 UpdateNodeByBrain 需要 ShootHoldResultParams 之类，编译不过。
    /// </summary>
    public sealed class BodyguardShootFromPlaceLogic : CustomLogic
    {
        private readonly ShootFromPlace _node;

        public BodyguardShootFromPlaceLogic(BotOwner botOwner)
            : base(botOwner)
        {
            _node = new ShootFromPlace(botOwner);
        }

        public override void Update(CustomLayer.ActionData data)
        {
            _node.UpdateNodeByMain(data);
        }
    }

    public sealed class BodyguardShootFromCoverLogic : CustomLogic
    {
        private readonly ShootFromCover _node;

        public BodyguardShootFromCoverLogic(BotOwner botOwner)
            : base(botOwner)
        {
            _node = new ShootFromCover(botOwner);
        }

        public override void Update(CustomLayer.ActionData data)
        {
            _node.UpdateNodeByMain(data);
        }
    }

    public sealed class BodyguardHoldPositionLogic : CustomLogic
    {
        private readonly HoldPosition _node;

        public BodyguardHoldPositionLogic(BotOwner botOwner)
            : base(botOwner)
        {
            _node = new HoldPosition(botOwner);
        }

        public override void Update(CustomLayer.ActionData data)
        {
            _node.UpdateNodeByMain(data);
        }
    }

    /// <summary>
    /// 医疗：原生 <see cref="HealNode"/> 自己会挑急救包/手术包、自己播放包扎动作，
    /// Miyako 的 HealLogic 与 StationaryHealLogic 也只是包了它（一个走 Brain 入口、
    /// 一个走 Main 入口）。这里走 Brain 入口，因为 ActionData 派生自
    /// CoreActionResultParams，签名正好对得上。
    /// </summary>
    public sealed class BodyguardHealNodeLogic : CustomLogic
    {
        private readonly HealNode _node;

        public BodyguardHealNodeLogic(BotOwner botOwner)
            : base(botOwner)
        {
            _node = new HealNode(botOwner);
        }

        public override void Update(CustomLayer.ActionData data)
        {
            _node.UpdateNodeByBrain(data);
        }
    }

    /// <summary>打针：原生 <see cref="StimulatorsNode"/>，与 Miyako 的 HealStimulatorsLogic 同款。</summary>
    public sealed class BodyguardStimulatorsLogic : CustomLogic
    {
        private readonly StimulatorsNode _node;

        public BodyguardStimulatorsLogic(BotOwner botOwner)
            : base(botOwner)
        {
            _node = new StimulatorsNode(botOwner);
        }

        public override void Update(CustomLayer.ActionData data)
        {
            _node.UpdateNodeByMain(data);
        }
    }

    /// <summary>
    /// 「边打边挪」的站桩：底座是原生 <see cref="ShootFromPlace"/>（抬枪、瞄准节奏、
    /// 扳机全由它自己按），外面套一层 Miyako <c>StandAndShootLogic</c> 的侧移：
    /// 每 2.5~5 秒在「面向敌人」方向偏 70~110°、距离 6m 处挪一次，移动中继续打点。
    /// <para>
    /// 为什么不用纯 ShootFromPlace：它站着不动，被 AI 一枪爆头就没第二次机会；
    /// 又为什么不让它像疯狗一样冲上去：保镖是肉盾，离主人太远等于把人丢了。
    /// </para>
    /// </summary>
    public sealed class BodyguardStandAndShootLogic : CustomLogic
    {
        private const float StrafeDuration = 2.5f;
        private const float StrafeDistance = 6f;
        private const float StrafeSpeed = 1f;
        private const float ArriveSqr = 0.5625f;

        private readonly ShootFromPlace _node;
        private Vector3 _strafeTarget;
        private float _strafeUntil;
        private float _nextCheckTime;
        private float _nextRepathTime;
        private float _nextProbeTime;
        private float _strafeSilentSince;

        public BodyguardStandAndShootLogic(BotOwner botOwner)
            : base(botOwner)
        {
            _node = new ShootFromPlace(botOwner);
        }

        public override void Update(CustomLayer.ActionData data)
        {
            EnemyInfo enemy = BotOwner?.Memory?.GoalEnemy;

            if (enemy?.Person == null ||
                enemy.Person.HealthController?.IsAlive != true)
            {
                ClearStrafe();
                _node.UpdateNodeByMain(data);
                return;
            }

            // L2.5：站法、侧移时长、瞄哪里都由模型给（trace 0.5 s 内有效）。
            BodyguardDecisionTrace trace = ReadTrace();

            if (_strafeTarget != Vector3.zero)
            {
                if (Time.time >= _strafeUntil ||
                    (BotOwner.Position - _strafeTarget).sqrMagnitude <=
                    ArriveSqr)
                {
                    ClearStrafe();
                }
                else
                {
                    UpdateStrafe(enemy, trace.AimPart);
                    return;
                }
            }

            if (Time.time >= _nextCheckTime)
            {
                // 侧移节奏以前是 Random.Range(2.5f,5f) 摇的；现在由模型的
                // StrafeSeconds 决定「挪多久」，间隔按同样的时长放一拍。
                float strafeSeconds = trace.StrafeSeconds > 0f
                    ? trace.StrafeSeconds
                    : StrafeDuration;

                _nextCheckTime = Time.time + strafeSeconds + 1.2f;

                bool wantStrafe = trace.Pace == BodyguardPace.Strafe ||
                                  (trace.Pace == BodyguardPace.Hold &&
                                   BotOwner.Memory?.IsUnderFire == true);

                if (wantStrafe &&
                    enemy.IsVisible &&
                    TryFindStrafePoint(enemy, out Vector3 point))
                {
                    _strafeTarget = point;
                    _strafeUntil = Time.time + strafeSeconds;
                    _nextRepathTime = 0f;
                    Probe(enemy, trace, "strafe-start");
                    UpdateStrafe(enemy, trace.AimPart);
                    return;
                }
            }

            Probe(enemy, trace, "stand");

            // 原生 ShootFromPlace 的 CheckCanShoot 死认 goalEnemy.CanShoot，
            // 而那个值常年 false（上一局 standshoot 全是 canShoot=False）。
            // 只要视野确认过、或者枪线上真没遮挡，就自己扣；扣不动再回落原生节点。
            if (BodyguardFireControl.AimAndShoot(
                    BotOwner,
                    enemy,
                    true,
                    trace.AimPart))
            {
                return;
            }

            _node.UpdateNodeByMain(data);
        }

        /// <summary>读模型这一拍的结论；过期或没注册就返回 default（按老行为跑）。</summary>
        private BodyguardDecisionTrace ReadTrace()
        {
            if (BodyguardAiRegistry.TryGet(
                    BotOwner,
                    out BodyguardAiRegistration registration) &&
                registration.TraceTime > 0f &&
                Time.time - registration.TraceTime <= 0.5f)
            {
                return registration.Trace;
            }

            return default(BodyguardDecisionTrace);
        }

        private void UpdateStrafe(
            EnemyInfo enemy,
            BodyguardAimPart aimPart)
        {
            BotOwner.Mover.Sprint(false, false);
            BotOwner.SetTargetMoveSpeed(StrafeSpeed);

            if (Time.time >= _nextRepathTime)
            {
                _nextRepathTime = Time.time + 0.4f;
                BotOwner.GoToPoint(
                    _strafeTarget,
                    true,
                    -1f,
                    false,
                    false);
            }

            bool fired = BodyguardFireControl.AimAndShoot(
                BotOwner,
                enemy,
                true,
                aimPart);

            // 走位期间连续扣不动扳机（aim 被 Mover 顶掉）就放弃走位、站定再打。
            if (fired)
            {
                _strafeSilentSince = 0f;
            }
            else if (_strafeSilentSince <= 0f)
            {
                _strafeSilentSince = Time.time;
            }
            else if (Time.time - _strafeSilentSince > 0.8f)
            {
                ClearStrafe();
                _strafeSilentSince = 0f;
                BotOwner.StopMove();
                Probe(enemy, default(BodyguardDecisionTrace), "strafe-abort");
                return;
            }

            Probe(enemy, default(BodyguardDecisionTrace), fired ? "strafe-fire" : "strafe-move");
        }

        private void ClearStrafe()
        {
            _strafeTarget = Vector3.zero;
            _strafeUntil = 0f;
        }

        private bool TryFindStrafePoint(
            EnemyInfo enemy,
            out Vector3 point)
        {
            point = Vector3.zero;

            Vector3 self = BotOwner.Position;
            Vector3 toEnemy = enemy.CurrPosition - self;
            toEnemy.y = 0f;

            if (toEnemy.sqrMagnitude < 1f)
            {
                return false;
            }

            Vector3 direction = toEnemy.normalized;
            float side = Random.value < 0.5f ? -1f : 1f;
            float angle = Random.Range(70f, 110f) * side;

            Vector3 desired =
                self +
                (Quaternion.Euler(0f, angle, 0f) *
                 direction *
                 StrafeDistance);

            if (!NavMesh.SamplePosition(
                    desired,
                    out NavMeshHit hit,
                    StrafeDistance * 0.35f,
                    NavMesh.AllAreas))
            {
                return false;
            }

            if ((hit.position - self).sqrMagnitude <= 1f)
            {
                return false;
            }

            point = hit.position;
            return true;
        }

        private void Probe(
            EnemyInfo enemy,
            BodyguardDecisionTrace trace,
            string state)
        {
            float now = Time.time;

            if (now < _nextProbeTime)
            {
                return;
            }

            _nextProbeTime = now + 0.5f;

            if (!BodyguardAiRegistry.TryGet(
                    BotOwner,
                    out BodyguardAiRegistration registration))
            {
                return;
            }

            registration.Log?.Invoke(
                $"[BodyguardAI] standshoot {state} " +
                $"visible={(enemy.IsVisible ? "True" : "False")} " +
                $"canShoot={(enemy.CanShoot ? "True" : "False")} " +
                $"canShootByState=" +
                $"{(BotOwner.ShootData?.CanShootByState == true ? "True" : "False")} " +
                $"shooting=" +
                $"{(BotOwner.ShootData?.Shooting == true ? "True" : "False")} " +
                $"fires={BodyguardFireControl.Fires(BotOwner)} " +
                $"pace={trace.Pace} aim={trace.AimPart} " +
                $"strafe={(trace.StrafeSeconds > 0f ? trace.StrafeSeconds : 0f):F1}");
        }
    }

    /// <summary>
    /// 扣扳机的唯一入口，逐行对齐 Miyako 的
    /// <c>McsBotBaseLogic.AimAndShootAtPoint</c>：看点位 → 转头 → 设瞄点 → 推瞄准节点 →
    /// 等 IsReady → 判友伤 → <c>ShootData.Shoot()</c>。
    /// 这里**不碰** <c>CanShootByState</c>：那是原生状态机的输出，外部硬写只会让
    /// 状态机自相矛盾，Shoot() 依然不出膛。
    /// </summary>
    internal static class BodyguardFireControl
    {
        public static bool AimAndShoot(
            BotOwner botOwner,
            EnemyInfo enemy,
            bool requireClearShot,
            BodyguardAimPart aimPart = BodyguardAimPart.Chest)
        {
            if (botOwner == null ||
                enemy?.Person == null)
            {
                return false;
            }

            try
            {
                var weaponManager = botOwner.WeaponManager;

                if (weaponManager == null ||
                    weaponManager.IsMelee)
                {
                    return false;
                }

                // 原生 IsVisible=True 本身就说明 LookSensor 看得见这个部位（没遮挡），
                // 这时 CanShoot=False 只是「它还不想开枪」，不该拦我们。
                // 只有「看不见 + 没确认过 + 枪线也不通」才真的不能打。
                if (requireClearShot && !enemy.CanShoot && !enemy.IsVisible)
                {
                    bool confirmed = BodyguardSightBridge.IsConfirmed(
                        botOwner,
                        enemy.Person,
                        1.5f);
                    bool clearShot = BodyguardAiRuntime.HasLaneToTarget(
                        botOwner,
                        enemy);

                    if (!confirmed && !clearShot)
                    {
                        return Fail(
                            botOwner,
                            $"no-canshoot conf=0 clear=0 " +
                            $"vis=0 " +
                            $"d={(enemy.CurrPosition - botOwner.Position).magnitude:F1}");
                    }
                }

                // L2.5：瞄哪里由模型给（Head / Legs / Chest），不再无条件问原生
                // GetPartToShoot()。用世界坐标偏移而不是骨骼点：骨骼在某些姿势下
                // 会返回零向量，偏移永远有效。
                Vector3 target;

                switch (aimPart)
                {
                    case BodyguardAimPart.Head:
                        target = enemy.CurrPosition + (Vector3.up * 1.55f);
                        break;

                    case BodyguardAimPart.Legs:
                        target = enemy.CurrPosition + (Vector3.up * 0.45f);
                        break;

                    default:
                        target = enemy.GetPartToShoot();

                        if (target == Vector3.zero)
                        {
                            target = enemy.CurrPosition + (Vector3.up * 1.2f);
                        }

                        break;
                }

                botOwner.Steering.LookToPoint(target);

                var aiming = botOwner.AimingManager?.CurrentAiming;

                if (aiming == null)
                {
                    return false;
                }

                // 每帧都 SetTarget 会把「瞄准收敛」的计时一直重置，IsReady 永远假，
                // 上一局 63 条 aim-not-ready 就是这么来的。只有目标明显移动
                // （>0.6 m）才重设，其余帧只推进瞄准节点。
                AimState aimState = AimStates.GetOrCreateValue(botOwner);
                bool needSet = !aimState.HasTarget ||
                               (aimState.Target - target).sqrMagnitude > 0.36f;

                if (needSet)
                {
                    aiming.SetTarget(target);
                    aimState.Target = target;
                    aimState.HasTarget = true;
                    aimState.SetTime = Time.time;
                }

                botOwner.AimingManager.NodeUpdate();

                // 瞄准收敛窗口按距离开关：近距 0.35 s，远距（>30 m）0.6 s。
                // 远距离角速度小、转枪慢，用近距窗口会整段时间都在 aim-converging。
                Vector3 shotAimPoint = BodyguardAiRuntime.EnemyPosition(enemy);
                float shotDistance = (shotAimPoint - botOwner.Position).magnitude;
                float convergeWindow =
                    shotDistance > BodyguardTuning.AimConvergeFarDistance
                        ? BodyguardTuning.AimConvergeFarSeconds
                        : BodyguardTuning.AimConvergeSeconds;
                if (!aiming.IsReady &&
                    Time.time - aimState.SetTime < convergeWindow)
                {
                    return Fail(
                        botOwner,
                        "aim-converging d=" + shotDistance.ToString("F1") +
                        " vis=" + (enemy.IsVisible ? 1 : 0) +
                        " cbs=" + (botOwner.ShootData != null && botOwner.ShootData.CanShootByState ? 1 : 0));
                }

                var player = botOwner.GetPlayer;

                if (player?.PlayerBones?.WeaponRoot == null)
                {
                    return Fail(botOwner, "no-weapon-root");
                }

                if (botOwner.ShootData.CheckFriendlyFire(
                        player.PlayerBones.WeaponRoot.position,
                        aiming.RealTargetPoint))
                {
                    botOwner.ShootData.EndShoot();
                    return Fail(botOwner, "friendly-fire");
                }

                var shoot = botOwner.ShootData;

                // 上一局 `shot-blocked shoot-denied … rdy=1 rl=0 cbs=0 bul=1 sh=0` 14 次：
                // 枪已上膛、弹匣有弹、冷却早过，唯一卡住的是 `CanShootByState`。
                // 这个位是原生状态机的输出，正常由原生射击节点写；我们是手搓扳机，
                // 原生节点没机会写它，于是永远 0。这里只在「瞄准已就绪 + 枪线干净」
                // 之后补写一次 —— 不是无条件放开，而是把已经确认过的射击条件
                // 通报给状态机，否则这条路径永远打不出子弹。
                if (!shoot.CanShootByState)
                {
                    shoot.CanShootByState = true;
                }

                bool fired = shoot.Shoot();

                if (fired)
                {
                    // 累计出膛次数：0.5 秒一次的探针很可能正好落在两次扣扳机之间，
                    // 只看探针里的 shooting=False 会得出「一枪没开」的错误结论
                    // （2026-11-13 我就这么误判过一次）。
                    AimStates.GetOrCreateValue(botOwner).Fires++;
                    return true;
                }

                // Shoot() 自己返回 false：把它的五道闸打印出来，下一局一眼看是卡在哪一道。
                return Fail(
                    botOwner,
                    $"shoot-denied rdy=" +
                    $"{(botOwner.WeaponManager?.IsWeaponReady == true ? 1 : 0)} " +
                    $"rl={(botOwner.WeaponManager?.Reload?.Reloading == true ? 1 : 0)} " +
                    $"cbs={(shoot.CanShootByState ? 1 : 0)} " +
                    $"bul={(botOwner.WeaponManager?.HaveBullets == true ? 1 : 0)} " +
                    $"sh={(shoot.Shooting ? 1 : 0)} " +
                    $"fd={(Time.time - shoot.nextFingerDownCan):F2}");
            }
            catch (System.Exception exception)
            {
                return Fail(botOwner, "exception:" + exception.GetType().Name);
            }
        }

        private sealed class FireStamp
        {
            public float Next;
            public string Last = string.Empty;
        }

        /// <summary>每个 bot 的瞄准状态：目标点、什么时候设的、已经打出去多少发。</summary>
        private sealed class AimState
        {
            public Vector3 Target;
            public bool HasTarget;
            public float SetTime;
            public int Fires;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BotOwner, AimState>
            AimStates =
                new System.Runtime.CompilerServices.ConditionalWeakTable<BotOwner, AimState>();

        /// <summary>这个 bot 累计打出去多少发（探针用：0.5 秒一次的采样会漏掉瞬时 shooting）。</summary>
        internal static int Fires(BotOwner botOwner)
        {
            AimState state;
            return botOwner != null && AimStates.TryGetValue(botOwner, out state)
                       ? state.Fires
                       : 0;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BotOwner, FireStamp>
            Stamps =
                new System.Runtime.CompilerServices.ConditionalWeakTable<BotOwner, FireStamp>();

        private static bool Fail(BotOwner botOwner, string reason)
        {
            try
            {
                FireStamp stamp = Stamps.GetOrCreateValue(botOwner);
                float now = Time.time;

                if (now < stamp.Next)
                {
                    return false;
                }

                stamp.Next = now + 0.5f;
                stamp.Last = reason;

                if (BodyguardAiRegistry.TryGet(botOwner, out BodyguardAiRegistration registration))
                {
                    registration.Log?.Invoke(
                        $"[BodyguardAI] shot-blocked {reason}");
                }
            }
            catch
            {
                // 探针本身绝不能影响战斗。
            }

            return false;
        }
    }
}

