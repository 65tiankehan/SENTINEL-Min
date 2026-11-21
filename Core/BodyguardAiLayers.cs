using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Comfort.Common;
using DrakiaXYZ.BigBrain.Brains;
using EFT;
using EFT.Interactive;
using UnityEngine;
using UnityEngine.AI;

namespace SentinelMin.Core
{
    /// <summary>单层 Brain 的执行体分组：跟、走位、站桩打、进掩体打、医疗。</summary>
    internal enum BodyguardSubBrain
    {
        Maneuver = 0,
        Move = 1,
        Fight = 2,
        CoverStance = 3,

        /// <summary>站定包扎/打针：交给原生 HealNode / StimulatorsNode。</summary>
        Meds = 4
    }

    /// <summary>
    /// 单层 Brain：把原来的 follow(71) / combat(72) 两层合并成一层，
    /// 由端到端模型决定「现在该跟、该走位、该打还是该躲」，这一层只负责
    /// 把模型 Intent 换成一个执行体（原生 logic 壳或内部走位逻辑）。
    /// 以前两层互斥激活，敌人一进敌人表战斗层就常驻、跟随层饿死，
    /// 是「修一个冒一个」的结构性来源。
    /// </summary>
    internal sealed class BodyguardBrainLayer
        : CustomLayer
    {
        private const float GoalRefreshInterval = 0.2f;
        private const float IntentRefreshInterval = 0.1f;

        private float _nextGoalTime;
        private float _nextIntentTime;
        private BodyguardIntent _intent = BodyguardIntent.Hold;
        private BodyguardDecisionTrace _trace;
        private BodyguardSubBrain _sub = BodyguardSubBrain.Maneuver;

        public BodyguardBrainLayer(
            BotOwner botOwner,
            int priority)
            : base(botOwner, priority)
        {
        }

        public override string GetName()
        {
            return "SkyShield.BodyguardBrain";
        }

        public override bool IsActive()
        {
            bool registered =
                BodyguardAiRegistry.TryGet(
                    BotOwner,
                    out BodyguardAiRegistration registration);
            bool botActive =
                BotOwner != null &&
                BotOwner.BotState == EBotState.Active;
            bool botAlive =
                BotOwner?.GetPlayer?
                    .HealthController?
                    .IsAlive == true;
            bool leaderAlive =
                registration?.Leader?
                    .HealthController?
                    .IsAlive == true;

            // 不再要求「有敌人才激活」：没敌人时要跟，有敌人时要打，都是这一层的事。
            return BodyguardAiRules.CanActivate(
                registered,
                botActive,
                botAlive,
                leaderAlive);
        }

        public override Action GetNextAction()
        {
            RefreshGoal();
            RefreshIntent();

            _sub = SubOf(_trace);

            if (_sub == BodyguardSubBrain.Meds)
            {
                // 医疗动作没有自己的探针，日志里只能看到 intent，看不到「到底有没有进原生节点」。
                // 这里补一条：进了就说明 Brain 把动作交出去了。
                if (BodyguardAiRegistry.TryGet(
                        BotOwner,
                        out BodyguardAiRegistration medRegistration))
                {
                    var medSelf = BodyguardShadow.SampleSelf(BotOwner, 0f);
                    medRegistration.LogState(
                        BotOwner,
                        "meds",
                        $"action={_trace.Action} hp={medSelf.HealthRatio:F2} ams={medSelf.AmmoRatio:F2} enemy={_trace.EnemyId}",
                        Time.time);
                }

                return _trace.Action == BodyguardAction.UseStim
                    ? new Action(typeof(BodyguardStimulatorsLogic), "SkyShield:useStim", null)
                    : new Action(typeof(BodyguardHealNodeLogic), "SkyShield:heal", null);
            }

            switch (_sub)
            {
                case BodyguardSubBrain.Fight:
                    return new Action(
                        typeof(BodyguardStandAndShootLogic),
                        "SkyShield:standAndShoot",
                        null);

                case BodyguardSubBrain.CoverStance:
                    return new Action(
                        typeof(BodyguardShootFromCoverLogic),
                        "SkyShield:shootFromCover",
                        null);

                case BodyguardSubBrain.Move:
                    return new Action(
                        typeof(BodyguardFollowLogic),
                        "SkyShield:follow",
                        null);

                default:
                    return new Action(
                        typeof(BodyguardCombatLogic),
                        "SkyShield:protect",
                        null);
            }
        }

        public override bool IsCurrentActionEnding()
        {
            if (!IsActive())
            {
                return true;
            }

            RefreshIntent();

            return SubOf(_trace) != _sub;
        }

        public override void Start()
        {
            base.Start();
            _nextGoalTime = 0f;
            _nextIntentTime = 0f;

            if (BodyguardAiRegistry.TryGet(
                    BotOwner,
                    out BodyguardAiRegistration registration))
            {
                registration.LogState(
                    BotOwner,
                    "brain-layer",
                    "active=true layers=1",
                    Time.time);
            }
        }

        /// <summary>
        /// 0.2 秒一拍：算目标、清「把主人当敌人」、让主人的眼睛替保镖看、
        /// 再记一条影子日志。以前这段在跟随层里，战斗层常驻时整段停摆。
        /// </summary>
        private void RefreshGoal()
        {
            float now = Time.time;

            if (now < _nextGoalTime)
            {
                return;
            }

            _nextGoalTime = now + GoalRefreshInterval;

            try
            {
                BotOwner.CalcGoal();

                BodyguardAiRegistry.TryGet(
                    BotOwner,
                    out BodyguardAiRegistration registration);

                var goal = BotOwner.Memory.GoalEnemy;
                if (goal?.Person != null &&
                    registration != null &&
                    BodyguardAiRuntime.IsSamePerson(
                        goal.Person,
                        registration.Leader))
                {
                    BotOwner.Memory.GoalEnemy = null;
                }

                BodyguardSightBridge.TryInject(
                    BotOwner,
                    registration,
                    out string sight);

                EnemyInfo manual;
                string source;
                int infoCount;
                int groupCount;
                string rejects;
                bool found = BodyguardAiRuntime.TryResolveEnemy(
                    BotOwner,
                    out manual,
                    out source,
                    out infoCount,
                    out groupCount,
                    out rejects);

                if (registration != null)
                {
                    registration.LogState(
                        BotOwner,
                        "enemy-probe",
                        $"found={found} source={source} " +
                        $"infos={infoCount} group={groupCount} " +
                        $"dist={(found ? manual.Distance : -1f):F1} " +
                        $"visible={(found && manual.IsVisible ? "True" : "False")} " +
                        $"{(string.IsNullOrEmpty(rejects) ? "why=ok" : rejects)} " +
                        sight,
                        now);
                }

                BodyguardShadow.Tick(BotOwner, registration);
            }
            catch (System.Exception exception)
            {
                BodyguardDiag.Report(
                    BotOwner,
                    null,
                    "brain-probe",
                    exception);
            }
        }

        /// <summary>0.1 秒一拍问模型一次：现在该干什么。</summary>
        private void RefreshIntent()
        {
            float now = Time.time;

            if (now < _nextIntentTime)
            {
                return;
            }

            _nextIntentTime = now + IntentRefreshInterval;

            if (!BodyguardAiRegistry.TryGet(
                    BotOwner,
                    out BodyguardAiRegistration registration))
            {
                return;
            }

            _intent = BodyguardAiRuntime.DecideIntent(
                BotOwner,
                registration,
                0f,
                out _trace,
                out _);

            // 执行体（BodyguardCombatLogic）也读这一份，不再自己调模型：
            // 两次独立决策会给出两份不同的快照，执行体在 StandAndShoot 与
            // CombatLogic 之间来回切，standshoot 一条都写不出来（上一局实测）。
            registration.PublishTrace(_trace);
        }

        /// <summary>
        /// 模型动作 → 执行体。L2 起这里只认 <see cref="BodyguardAction"/>：
        /// 决策端出的是「站桩射击 / 侧移找角度 / 走位 / 守位」，执行端照单执行，
        /// 不再各自维护一份 Intent 解释表。
        /// </summary>
        private static BodyguardSubBrain SubOf(
            BodyguardDecisionTrace trace)
        {
            switch (trace.Action)
            {
                case BodyguardAction.StandAndShoot:
                case BodyguardAction.SuppressFire:
                    return BodyguardSubBrain.Fight;

                case BodyguardAction.FollowMove:
                case BodyguardAction.SprintFollow:
                case BodyguardAction.RegroupMove:
                    return BodyguardSubBrain.Move;

                case BodyguardAction.HealFirstAid:
                case BodyguardAction.Surgery:
                case BodyguardAction.UseStim:
                    return BodyguardSubBrain.Meds;

                case BodyguardAction.CoverSearch:
                case BodyguardAction.Flee:
                case BodyguardAction.Approach:
                case BodyguardAction.AdvanceFire:
                case BodyguardAction.HoldPosition:
                case BodyguardAction.Reload:
                case BodyguardAction.Unstick:
                default:
                    // 掩体侧移、脱离、压上、守位、换弹、脱困都由 BodyguardCombatLogic 执行。
                    return BodyguardSubBrain.Maneuver;
            }
        }
    }

    internal sealed class BodyguardFollowLogic
        : CustomLogic
    {
        private const float PathRefreshInterval = 0.75f;
        private const float ProgressCheckInterval = 1f;
        private const float MinimumProgressDistance = 0.4f;

        /// <summary>玩家位移超过这个距离才重算队形点。</summary>
        private const float FormationRecomputeMove = 2.5f;

        /// <summary>玩家转向超过这个角度才重算队形点。</summary>
        private const float FormationRecomputeTurnDegrees = 35f;

        /// <summary>离队长超过这个距离就开始召回倒计时（米）。</summary>
        private const float RecallDistance = 80f;

        /// <summary>连续超距这么久才传送，避免擦身而过就瞬移。</summary>
        private const float RecallGraceSeconds = 4f;

        private float _recallSince = -1f;

        private float _nextPathRefreshTime;
        private float _nextProgressCheckTime;
        private float _stalledSince = -1f;
        private float _lastRecoveryTime =
            float.NegativeInfinity;
        private Vector3 _lastProgressPosition;
        private Vector3 _lastDestination;
        private bool _pathBlocked;

        private Vector3 _formationTarget;
        private Vector3 _formationLeaderPosition;
        private Vector3 _formationLeaderForward;
        private bool _hasFormationTarget;
        private float _nextCalcGoalTime;
        private BodyguardIntent _followIntent = BodyguardIntent.Follow;
        private BodyguardDecisionTrace _followTrace;

        public BodyguardFollowLogic(
            BotOwner botOwner)
            : base(botOwner)
        {
        }

        public override void Start()
        {
            base.Start();
            _nextPathRefreshTime = 0f;
            _nextProgressCheckTime = 0f;
            _stalledSince = -1f;
            _lastRecoveryTime =
                float.NegativeInfinity;
            _lastProgressPosition =
                BotOwner.Position;
            _lastDestination =
                BotOwner.Position;
            _pathBlocked = false;
            _formationTarget = Vector3.zero;
            _formationLeaderPosition = Vector3.zero;
            _formationLeaderForward = Vector3.zero;
            _hasFormationTarget = false;
        }

        public override void Update(
            CustomLayer.ActionData data)
        {
            // 自定义层不会自动算目标：跟随层常驻，所以由这里驱动 CalcGoal，
            // 战斗层的 IsActive(: Memory.GoalEnemy 非空) 才可能成立。
            float goalNow = Time.time;
            if (goalNow >= _nextCalcGoalTime)
            {
                _nextCalcGoalTime = goalNow + 0.2f;
                try
                {
                    BotOwner.CalcGoal();

                    BodyguardAiRegistry.TryGet(
                        BotOwner,
                        out BodyguardAiRegistration selfGuard);

                    var goal = BotOwner.Memory.GoalEnemy;
                    if (goal?.Person != null &&
                        selfGuard != null &&
                        BodyguardAiRuntime.IsSamePerson(goal.Person, selfGuard.Leader))
                    {
                        BotOwner.Memory.GoalEnemy = null;
                    }

                    // 先让主人的眼睛替他看：跟随层里保镖自己的视觉节点不跑，
                    // 等原生 CalcGoal 是等不到的（上一局 1400 次探针 1393 次空）。
                    string sight;
                    BodyguardSightBridge.TryInject(
                        BotOwner,
                        selfGuard,
                        out sight);

                    EnemyInfo manual;
                    string source;
                    int infoCount;
                    int groupCount;
                    string rejects;
                    bool found = BodyguardAiRuntime.TryResolveEnemy(
                        BotOwner,
                        out manual,
                        out source,
                        out infoCount,
                        out groupCount,
                        out rejects);

                    if (selfGuard != null)
                    {
                        selfGuard.LogState(
                            BotOwner,
                            "enemy-probe",
                            $"found={found} source={source} " +
                            $"infos={infoCount} group={groupCount} " +
                            $"dist={(found ? manual.Distance : -1f):F1} " +
                            $"visible={(found && manual.IsVisible ? "True" : "False")} " +
                            $"{(string.IsNullOrEmpty(rejects) ? "why=ok" : rejects)} " +
                            sight,
                            Time.time);
                    }

                    // 端到端模型的影子日志：战斗层没接管时也每秒记一条。
                    BodyguardShadow.Tick(BotOwner, selfGuard);

                    // 跟随决策也交给模型：以前这里走 BodyguardAiRules.SelectFollowDecision
                    // （纯距离阈值），模型接管后同一套 Decide 既管打也管跟。
                    if (selfGuard != null)
                    {
                        BodyguardDecisionTrace trace;
                        EnemyInfo decided;
                        _followIntent = BodyguardAiRuntime.DecideIntent(
                            BotOwner,
                            selfGuard,
                            0f,
                            out trace,
                            out decided);
                        _followTrace = trace;
                    }
                }
                catch (System.Exception ex)
                {
                    // 以前这里是空 catch：上一局 `float[]` + GetOrCreateValue 抛的
                    // MissingMethodException 被吞掉，整局注敌与影子日志全灭还没人知道。
                    BodyguardDiag.Report(BotOwner, null, "follow-probe", ex);
                }
            }
            if (!BodyguardAiRegistry.TryGet(
                    BotOwner,
                    out BodyguardAiRegistration registration) ||
                !BodyguardAiRuntime.IsMovementIntent(
                    _followIntent))
            {
                // 单层合并后这里不再自己判断「有没有敌人」：模型说该打该绕，
                // 层就会换执行体，跟随逻辑只负责 Move 那一段。
                StopMovement();
                return;
            }

            Vector3 destination =
                ResolveFormationTarget(registration);

            // 先查「跟丢」：比队形点更靠前的兜底，不然 500 m 外的保镖会一直 sprint-follow。
            if (TryRecallIfLeftBehind(
                    registration,
                    registration.Leader.Transform.position))
            {
                _hasFormationTarget = false;
                return;
            }

            if (!BodyguardAiRuntime.TrySampleDestination(
                    destination,
                    registration.Leader.Transform.position,
                    out destination))
            {
                // 采样失败不再原地发呆：先朝玩家身后两米靠，同时继续寻路。
                destination =
                    registration.Leader.Transform.position -
                    registration.Leader.Transform.forward * 2f;
                registration.LogState(
                    BotOwner,
                    "follow-fallback",
                    "sample=false",
                    Time.time);
            }

            float distance =
                Vector3.Distance(
                    BotOwner.Position,
                    destination);
            float stalledDuration =
                UpdateProgress(distance);
            bool recoveryReady =
                BodyguardAiRules.ShouldRecoverPath(
                    Time.time,
                    _lastRecoveryTime,
                    stalledDuration);
            BodyguardFollowDecision decision =
                ResolveFollowDecision(
                    distance,
                    recoveryReady);
            float speed =
                BodyguardAiRules.GetFollowSpeed(
                    distance);

            switch (decision)
            {
                case BodyguardFollowDecision.Hold:
                    StopMovement();
                    registration.LogState(
                        BotOwner,
                        "hold",
                        $"intent={_followIntent} distance={distance:F1}",
                        Time.time);
                    break;

                case BodyguardFollowDecision.RecoverPath:
                    RecoverPath(
                        registration,
                        destination,
                        distance);
                    break;

                case BodyguardFollowDecision.Regroup:
                    MoveTo(
                        registration.Leader.Transform.position,
                        true,
                        BodyguardAiRules.SprintSpeed);
                    registration.LogState(
                        BotOwner,
                        "regroup",
                        $"intent={_followIntent} distance={distance:F1}",
                        Time.time);
                    break;

                case BodyguardFollowDecision.SprintFollow:
                    MoveTo(
                        destination,
                        true,
                        speed);
                    registration.LogState(
                        BotOwner,
                        "sprint-follow",
                        $"intent={_followIntent} distance={distance:F1}",
                        Time.time);
                    break;

                default:
                    MoveTo(
                        destination,
                        false,
                        speed);
                    registration.LogState(
                        BotOwner,
                        "follow",
                        $"intent={_followIntent} distance={distance:F1}",
                        Time.time);
                    break;
            }
        }

        /// <summary>
        /// 跟随动作由模型 intent 决定，距离阈值只用来决定「走到什么程度算到位」：
        /// Regroup / SprintFollow 都当冲刺跟，Follow 按距离给速度，够近就站住。
        /// </summary>
        private BodyguardFollowDecision ResolveFollowDecision(
            float distance,
            bool recoveryReady)
        {
            if (_pathBlocked && recoveryReady)
            {
                return BodyguardFollowDecision.RecoverPath;
            }

            if (_followIntent == BodyguardIntent.Regroup ||
                _followIntent == BodyguardIntent.SprintFollow)
            {
                return BodyguardFollowDecision.SprintFollow;
            }

            return distance > BodyguardAiRules.HoldDistance
                ? BodyguardFollowDecision.Follow
                : BodyguardFollowDecision.Hold;
        }

        /// <summary>
        /// 跟丢兜底：离队长超过 <see cref="RecallDistance"/> 且连续
        /// <see cref="RecallGraceSeconds"/> 秒没拉近，就把保镖挪到队长身边。
        /// 实测有一局保镖被甩在 ~500 m 外：队形点采样必失败（回退到玩家身后 2 m），
        /// 寻路不可达 → 一直 sprint-follow，卡住检测按「距离有没有变化」判不出来，
        /// 于是 9,818 拍 sprint-follow、8,640 拍 follow-fallback，人始终没回来。
        /// </summary>
        private bool TryRecallIfLeftBehind(
            BodyguardAiRegistration registration,
            Vector3 leaderPosition)
        {
            float leaderDistance =
                Vector3.Distance(
                    BotOwner.Position,
                    leaderPosition);
            if (leaderDistance <= RecallDistance)
            {
                _recallSince = -1f;
                return false;
            }

            if (_recallSince < 0f)
            {
                _recallSince = Time.time;
                return false;
            }

            if (Time.time - _recallSince <
                RecallGraceSeconds)
            {
                return false;
            }

            Vector3 target =
                leaderPosition -
                registration.Leader.Transform.forward * 2f;
            if (NavMesh.SamplePosition(
                    target,
                    out NavMeshHit hit,
                    6f,
                    -1))
            {
                target = hit.position;
            }

            try
            {
                if (BotOwner.Mover == null)
                {
                    _recallSince = -1f;
                    return false;
                }

                BotOwner.Mover.AllowTeleport();
                BotOwner.Mover.Teleport(target);
            }
            catch (System.Exception ex)
            {
                BodyguardDiag.Report(
                    BotOwner,
                    null,
                    "recall",
                    ex);
                _recallSince = -1f;
                return false;
            }

            _recallSince = -1f;
            _pathBlocked = false;
            _hasFormationTarget = false;
            _lastProgressPosition = target;
            _stalledSince = -1f;
            registration.LogState(
                BotOwner,
                "recall",
                $"from={leaderDistance:F1} " +
                $"to={target.x:F1},{target.z:F1}",
                Time.time);
            return true;
        }

        /// <summary>
        /// 队形点带迟滞：玩家小范围移动/小幅转头时沿用旧目标点，
        /// 否则每 0.75 秒重算一次会让 AI 反复改道，看起来像原地发呆。
        /// </summary>
        private Vector3 ResolveFormationTarget(
            BodyguardAiRegistration registration)
        {
            var leader =
                registration.Leader.Transform;
            Vector3 leaderPosition =
                leader.position;
            Vector3 leaderForward =
                leader.forward;
            leaderForward.y = 0f;
            if (leaderForward.sqrMagnitude >
                0.0001f)
            {
                leaderForward.Normalize();
            }

            bool rebuild = !_hasFormationTarget;
            if (!rebuild)
            {
                float moved =
                    (leaderPosition -
                     _formationLeaderPosition)
                        .sqrMagnitude;
                float turned =
                    Vector3.Angle(
                        leaderForward,
                        _formationLeaderForward);
                rebuild =
                    moved >=
                        FormationRecomputeMove *
                        FormationRecomputeMove ||
                    turned >=
                        FormationRecomputeTurnDegrees;
            }

            if (rebuild)
            {
                _formationTarget =
                    BodyguardAiRuntime
                        .GetFormationPosition(
                            registration);
                _formationLeaderPosition =
                    leaderPosition;
                _formationLeaderForward =
                    leaderForward;
                _hasFormationTarget = true;
            }

            return _formationTarget;
        }

        public override void Stop()
        {
            SetSprint(false);
            base.Stop();
        }

        private float UpdateProgress(
            float distance)
        {
            if (Time.time <
                _nextProgressCheckTime)
            {
                return _stalledSince < 0f
                    ? 0f
                    : Time.time - _stalledSince;
            }

            _nextProgressCheckTime =
                Time.time +
                ProgressCheckInterval;
            float progress =
                Vector3.Distance(
                    BotOwner.Position,
                    _lastProgressPosition);
            _lastProgressPosition =
                BotOwner.Position;
            if (distance <=
                    BodyguardAiRules.HoldDistance ||
                progress >=
                    MinimumProgressDistance)
            {
                _stalledSince = -1f;
                return 0f;
            }

            if (_stalledSince < 0f)
                _stalledSince = Time.time;
            return Time.time - _stalledSince;
        }

        private void MoveTo(
            Vector3 destination,
            bool sprint,
            float speed = 1f)
        {
            BodyguardShadow.NoteMoveTarget(BotOwner, destination);

            bool destinationMoved =
                (destination -
                 _lastDestination)
                    .sqrMagnitude >=
                1f;
            if (Time.time >=
                    _nextPathRefreshTime ||
                destinationMoved ||
                _pathBlocked)
            {
                _lastDestination =
                    destination;
                _nextPathRefreshTime =
                    Time.time +
                    PathRefreshInterval;
                NavMeshPathStatus pathStatus =
                    BotOwner.GoToPoint(
                        destination,
                        true,
                        -1f,
                        false,
                        false);
                _pathBlocked =
                    pathStatus !=
                    NavMeshPathStatus.PathComplete;
            }

            BotOwner.Mover.Pause = false;
            BotOwner.SetTargetMoveSpeed(speed);
            SetSprint(sprint && !_pathBlocked);
            if (!_pathBlocked)
            {
                BotOwner.Steering
                    .LookToMovingDirection();
            }
        }

        private void RecoverPath(
            BodyguardAiRegistration registration,
            Vector3 destination,
            float distance)
        {
            _lastRecoveryTime = Time.time;
            _stalledSince = -1f;
            _pathBlocked = false;
            BotOwner.StopMove();
            CustomNavigationPoint recoveryPoint =
                BotOwner.Covers?
                    .GetFreeClosePoint(
                        destination,
                        3f,
                        false);
            Vector3 recoveryDestination =
                recoveryPoint?.Position ??
                destination;
            NavMeshPathStatus status =
                BotOwner.GoToPoint(
                    recoveryDestination,
                    true,
                    -1f,
                    false,
                    false);
            _pathBlocked =
                status !=
                NavMeshPathStatus.PathComplete;
            BotOwner.Brain?
                .BaseBrain?
                .CalcActionNextFrame();
            registration.LogState(
                BotOwner,
                "stuck-recovery",
                $"distance={distance:F1} " +
                $"status={status}",
                Time.time);
        }

        private void StopMovement()
        {
            SetSprint(false);
            BotOwner.StopMove();
        }

        private void SetSprint(
            bool sprint)
        {
            if (BotOwner?.Mover == null)
            {
                return;
            }

            // 没体力就别喊跑：上一局保镖一直挂着冲刺意图，体力回不上来，
            // 人就站着不动、HUD 上体力条一直空的。
            bool want =
                sprint &&
                BodyguardAiRuntime.HasStamina(BotOwner, BodyguardTuning.StaminaSprintRatio);

            if (BotOwner.Mover.Sprinting == want)
            {
                return;
            }

            BotOwner.Mover.Sprint(
                want,
                false);
        }
    }

    internal sealed class BodyguardCombatLogic
        : CustomLogic
    {
        private const float EnemyLeashDistance = 25f;
        private const float MoveRefreshInterval = 0.5f;
        private const float CoverSearchInterval = 3f;
        private const float FireCorridorRadius = 1.1f;

        /// <summary>同一扇门绕这么久还没过，就放弃绕门、恢复正常压上。</summary>
        private const float DoorGiveUpSeconds = 2.5f;

        private float _nextMoveRefreshTime;
        private float _nextCoverSearchTime;
        private Vector3 _lastDestination;
        private float _nextFireProbe;
        private Vector3 _lastStallPosition;
        private float _lastStallCheck;
        private float _stuckSince;
        private float _moveIssuedAt;
        private string _doorId;
        private float _doorSince;

        // ---- 端到端模型接管后的三组状态 ----
        // 模型每 0.15s 算一次（采样要遍历敌人表、做 Linecast，逐帧算太贵）。
        private const float KindRefreshInterval = 0.15f;

        // 绕角度的环形采样：16 个方向 × 三级半径（9/6/3 米），要求从落点能直接打到目标。
        // 上一局只给 12 方向 × 2 级（6/3m），9 次 CoverSearch 只换来 1 次真侧移——
        // 6 米内常常根本没有能看见目标的点，环绕半径得给到 9 米。
        private const int FlankSamples = BodyguardTuning.FlankSamples;
        private const float FlankSampleTolerance = BodyguardTuning.FlankSampleTolerance;
        private const float FlankRefreshInterval = BodyguardTuning.FlankRefreshSeconds;
        private const float FleeRefreshInterval = BodyguardTuning.FleeRefreshSeconds;

        private static readonly float[] FlankRanges =
        {
            BodyguardTuning.FlankRadiusFar,
            BodyguardTuning.FlankRadiusMid,
            BodyguardTuning.FlankRadiusNear,
        };

        private BodyguardActionKind _kind;
        private float _nextKindTime;
        private BodyguardDecisionTrace _trace;
        private Vector3 _flankPoint;
        private int _flankEnemyId = -1;
        private float _nextFlankRefresh;
        private float _nextFleeMove;

        /// <summary>
        /// 连续绕不出去几次、以及「站定想一想」的截止时间。
        /// 以前绕不出去立刻回落 <c>approach</c>，贴着掩体硬挤，上一局 12 次 unstick 里
        /// 大半是这么来的。现在连续两次失败先站定 1 秒，换个角度比硬蹭墙划算。
        /// </summary>
        private int _flankFails;
        private float _flankHoldUntil;

        /// <summary>
        /// 「边走边打」两条路径各自打出去多少发：`advance-fire`（回防/压上路上扣扳机）
        /// 与 `cover-search`（绕角路上扣扳机）。以前开火只走 `StandAndShoot` 的探针，
        /// 这两条路径上线后大半扳机改从这里扣，`standshoot ... shooting=True` 的比例
        /// 于是虚降——不是哑火，是数不到。
        /// 所以这里单独计数，并且**不走 LogState**（同 state 十秒只放一条），
        /// 自己按 <see cref="ShotLogInterval"/> 打 `shots` 行，发射数与瞬时状态才对得上。
        /// </summary>
        private int _advanceShots;
        private int _flankShots;
        private float _nextShotLog;
        private BodyguardActionKind _lastKind;
        private const float ShotLogInterval = 0.5f;

        public BodyguardCombatLogic(
            BotOwner botOwner)
            : base(botOwner)
        {
        }

        public override void Start()
        {
            base.Start();
            _nextMoveRefreshTime = 0f;
            _nextCoverSearchTime = 0f;
            _lastDestination =
                BotOwner.Position;
            _lastStallPosition =
                BotOwner.Position;
            _lastStallCheck = 0f;
            _stuckSince = 0f;
        }

        /// <summary>
        /// 「跑到地方卡了」的守门员：0.5s 采样一次位移，连续 1.5s 挪不到 0.35m
        /// 就把这个靶子拉黑 6 秒、清 GoalEnemy、退回编队点。
        /// 上一局保镖顶着围栏站在那儿不动，就是因为在死磕一个走不到的敌人位置：
        /// <c>GoToPoint</c> 返回 PathPartial 后没人处理，每 0.5s 重试同一条死路。
        /// </summary>
        private bool CheckStuck(
            EnemyInfo enemy,
            BodyguardAiRegistration registration)
        {
            float now = Time.time;

            if (now - _moveIssuedAt > 1f)
            {
                // 最近一秒没要求过移动（站桩射击、守位、换弹）→ 站着不动是正常的。
                _stuckSince = 0f;
                _lastStallPosition = BotOwner.Position;
                _lastStallCheck = now;
                return false;
            }

            if (now < _lastStallCheck + 0.5f)
            {
                return false;
            }

            _lastStallCheck = now;

            float moved =
                (BotOwner.Position -
                 _lastStallPosition).magnitude;

            _lastStallPosition = BotOwner.Position;

            if (moved > 0.35f)
            {
                _stuckSince = 0f;
                return false;
            }

            if (_stuckSince <= 0f)
            {
                _stuckSince = now;
                return false;
            }

            if (now - _stuckSince < BodyguardTuning.UnstickAfterSeconds)
            {
                return false;
            }

            _stuckSince = 0f;
            int enemyId = enemy?.Person?.Id ?? -1;

            if (enemyId >= 0)
            {
                BodyguardSightBridge.Block(
                    BotOwner,
                    enemyId,
                    BodyguardTuning.BlacklistSeconds);
            }

            BotOwner.Memory.GoalEnemy = null;

            registration.LogState(
                BotOwner,
                "unstick",
                $"target={enemyId} block=6s " +
                $"leaderDistance=" +
                $"{Vector3.Distance(BotOwner.Position, registration.Leader.Transform.position):F1}",
                now);

            MoveTo(
                BodyguardAiRuntime
                    .GetFormationPosition(registration),
                true,
                SpeedOr(BodyguardAiRules.SprintSpeed));

            return true;
        }

        public override void Update(
            CustomLayer.ActionData data)
        {
            if (!BodyguardAiRegistry.TryGet(
                    BotOwner,
                    out BodyguardAiRegistration registration) ||
                !BodyguardAiRuntime.TryGetLiveEnemy(
                    BotOwner,
                    out EnemyInfo enemy))
            {
                SetSprint(false);
                return;
            }

            // 每帧先松扳机，只有 Fire 分支会重新扣上，避免状态切换后残留自动射击。
            ReleaseTrigger();

            // 被自己拉黑的目标（走不到 / 打不到）直接放弃，避免死磕围栏。
            if (enemy.Person != null &&
                BodyguardSightBridge.IsBlocked(
                    BotOwner,
                    enemy.Person.Id))
            {
                BotOwner.Memory.GoalEnemy = null;
                MoveTo(
                    BodyguardAiRuntime
                        .GetFormationPosition(registration),
                    true,
                    SpeedOr(BodyguardAiRules.SprintSpeed));
                return;
            }

            if (CheckStuck(enemy, registration))
            {
                return;
            }

            Vector3 leaderPosition =
                registration.Leader
                    .Transform
                    .position;
            Vector3 enemyPosition =
                enemy.CurrPosition;
            float distanceToLeader =
                Vector3.Distance(
                    BotOwner.Position,
                    leaderPosition);
            bool enemyWithinLeash =
                (enemyPosition -
                 leaderPosition)
                    .sqrMagnitude <=
                EnemyLeashDistance *
                EnemyLeashDistance;
            bool friendlyFireBlocked =
                BodyguardAiRuntime
                    .IsFriendlyFireBlocked(
                        BotOwner,
                        registration,
                        enemyPosition,
                        FireCorridorRadius);

            // EnemyInfo.IsVisible 每帧被原生 CheckLookEnemy 重算覆盖（我们的 SetVisible 活不过一帧），
            // 所以这里补一条自己的枪线判定：枪线通 = 可以打。否则 54m 外明明一枪能撂倒的靶子，
            // 会因为 visible=False 被判成「看不见」→ regroup（上一局 636 行就是这么来的）。
            bool enemyVisible =
                enemy.IsVisible ||
                BodyguardAiRuntime.HasLaneToTarget(
                    BotOwner,
                    enemy);

            float distanceToEnemy =
                Vector3.Distance(
                    BotOwner.Position,
                    enemyPosition);

            // 端到端模型接管：Intent 由 BodyguardDecisionModel.Decide 统一算出，
            // 这里只负责「把 Intent 落到动作上」，不再有第二套否决逻辑。
            // 采样要遍历敌人表 + 每条做 Linecast，所以 0.15s 一次，不逐帧算。
            float now = Time.time;

            if (now >= _nextKindTime)
            {
                _nextKindTime = now + KindRefreshInterval;

                BodyguardDecisionTrace trace;

                // 优先吃层刚发布的那一份（0.1s 一拍）。两次独立采样会得到两个
                // 不同的靶子/不同的可见性，执行体和层的判断就会打架。
                if (registration != null &&
                    now - registration.TraceTime <= 0.5f)
                {
                    trace = registration.Trace;
                    _kind = BodyguardAiRuntime.MapAction(trace.Action);
                    _trace = trace;

                    EnemyInfo focused = trace.EnemyId > 0
                        ? BodyguardAiRuntime.FindEnemyInfo(BotOwner, trace.EnemyId)
                        : null;

                    if (focused != null)
                    {
                        enemy = focused;
                        enemyPosition = BodyguardAiRuntime.EnemyPosition(focused);
                        enemyVisible = focused.IsVisible ||
                                       BodyguardAiRuntime.HasLaneToTarget(BotOwner, focused);
                        distanceToEnemy = Vector3.Distance(BotOwner.Position, enemyPosition);
                    }

                    distanceToLeader = registration.Leader != null
                        ? Vector3.Distance(BotOwner.Position, registration.Leader.Transform.position)
                        : distanceToLeader;
                }
                else
                {
                    // 层的 Trace 超过 0.5 秒没刷新（层被临时停用、或刚重生）：
                    // 这一拍不自己再算一遍，直接站住。旧的两套决策就是在这里分叉的。
                    _kind = BodyguardActionKind.Hold;
                    _trace = default(BodyguardDecisionTrace);
                }
            }

            // L2.5：换弹时机也归模型。ReloadUrgency=1 立刻换（空枪/正在换），
            // 0.6 表示弹匣见底、趁有掩体或没在开枪的间隙换。以前只有
            // 「一枪打不出来」和 Hold 分支顺手换，实际上永远是空枪了才换。
            if (_trace.ReloadUrgency >= BodyguardTuning.ReloadUrgencyCritical ||
                (_trace.ReloadUrgency >= BodyguardTuning.ReloadUrgencyNormal &&
                 _kind != BodyguardActionKind.Fire))
            {
                BotOwner.WeaponManager?.Reload?.TryReload();
            }

            // 探针的「进入即打」：这两条路径平均只活零点几秒就被对手动作抢走，
            // 0.5 秒周期限流几乎永远采不到——上一局三局加起来只采到 4 条。
            if (_kind != _lastKind)
            {
                _lastKind = _kind;

                if (_kind == BodyguardActionKind.AdvanceFire ||
                    _kind == BodyguardActionKind.CoverSearch)
                {
                    _nextShotLog = 0f;
                }
            }

            switch (_kind)
            {
                case BodyguardActionKind.Fire:
                    Fire(data, enemy, registration);
                    break;

                case BodyguardActionKind.CoverSearch:
                    CoverSearch(enemy, registration);
                    break;

                case BodyguardActionKind.Flee:
                    Flee(enemy, registration);
                    break;

                case BodyguardActionKind.Cover:
                    Reposition(
                        registration,
                        enemyPosition);
                    break;

                case BodyguardActionKind.Regroup:
                    MoveTo(
                        BodyguardAiRuntime
                            .GetFormationPosition(
                                registration),
                        true,
                        SpeedOr(BodyguardAiRules.SprintSpeed));
                    break;

                case BodyguardActionKind.Approach:
                    Approach(
                        registration,
                        enemy);
                    break;

                case BodyguardActionKind.AdvanceFire:
                    AdvanceFire(enemy, registration);
                    break;

                default:
                    // Hold：站住。没弹就顺手换弹（模型给的 Reload 也走这条）。
                    if (BotOwner.WeaponManager != null &&
                        !BotOwner.WeaponManager.HaveBullets)
                    {
                        BotOwner.WeaponManager.Reload?.TryReload();
                    }

                    BotOwner.StopMove();
                    break;
            }

            // 模型的 Follow/SprintFollow 会折叠成 Regroup 这个动作（都是回编队点），
            // 但日志里叫什么就很重要：上一局 251 条 state=regroup 里有 70 条其实是
            // intent=Follow，看日志的人会以为保镖在往回跑。
            string actionName = _kind == BodyguardActionKind.None
                ? "post-combat-return"
                : _kind == BodyguardActionKind.Regroup &&
                  (_trace.Intent == BodyguardIntent.Follow ||
                   _trace.Intent == BodyguardIntent.SprintFollow)
                    ? "follow-move"
                    : _kind.ToString().ToLowerInvariant();

            registration.LogState(
                BotOwner,
                actionName,
                $"intent={_trace.Intent} " +
                $"urgency={_trace.Urgency:F2} " +
                $"reason={_trace.Reason} " +
                $"leaderDistance=" +
                $"{distanceToLeader:F1} " +
                $"enemyDistance=" +
                $"{distanceToEnemy:F1} " +
                $"visible={enemyVisible} " +
                $"canShoot={enemy.CanShoot} " +
                $"leash={enemyWithinLeash} " +
                $"pace={_trace.Pace} " +
                $"aim={_trace.AimPart} " +
                $"reloadUrg={_trace.ReloadUrgency:F2} " +
                $"friendlyBlocked=" +
                $"{friendlyFireBlocked}",
                now);
        }

        public override void Stop()
        {
            SetSprint(false);
            ReleaseTrigger();
            base.Stop();
        }

        /// <summary>
        /// 目标已知但枪线被挡（掩体后、门框里、蹲在箱子后）→ 环形采样找一个
        /// 「从那儿能直接打到目标」的落脚点，走过去，下一拍枪线通了就转 Fire。
        /// 以前这种局只会 Hold / Regroup：十一局日志里 <c>line=1 / blk=1</c> 那一批就是站着等。
        /// </summary>
        /// <summary>
        /// 边跑边打：先扣扳机，再走位。以前 Regroup / Follow 只映射到 <c>MoveTo</c>，
        /// 回防路上一枪不放 —— 日志里「有敌人却回防」占了近一半决策，就是这里缺一条腿。
        /// </summary>
        private void AdvanceFire(
            EnemyInfo enemy,
            BodyguardAiRegistration registration)
        {
            float now = Time.time;
            bool fired = false;

            if (enemy?.Person != null)
            {
                fired = BodyguardFireControl.AimAndShoot(
                    BotOwner,
                    enemy,
                    false,
                    _trace.AimPart);

                if (fired)
                {
                    _advanceShots++;
                }
            }

            Vector3 target = _trace.MoveTarget;

            if (target.sqrMagnitude < 1f)
            {
                target = BodyguardAiRuntime.GetFormationPosition(registration);
            }

            // 走位点 0.5 秒刷一次就够；每帧重下 GoToPoint 会把寻路抖成筛子。
            if (now >= _nextMoveRefreshTime ||
                Vector3.Distance(_lastDestination, target) > 2f)
            {
                _nextMoveRefreshTime = now + MoveRefreshInterval;

                MoveTo(target, false, SpeedOr(BodyguardAiRules.RunSpeed));
            }

            registration.LogState(
                BotOwner,
                "advance-fire",
                $"target=({target.x:F1},{target.z:F1}) " +
                $"pace={_trace.Pace} aim={_trace.AimPart}",
                now);

            LogShotSample("advance", fired, enemy, registration, now);
        }

        /// <summary>
        /// 「边走边打」的发射采样：不走 <c>LogState</c>（同 state 十秒只放一条），
        /// 自己按 <see cref="ShotLogInterval"/> 限流，两条路径合并成同一个 <c>shots</c> 流。
        /// </summary>
        private void LogShotSample(
            string mode,
            bool fired,
            EnemyInfo enemy,
            BodyguardAiRegistration registration,
            float now)
        {
            if (registration == null || now < _nextShotLog)
            {
                return;
            }

            _nextShotLog = now + ShotLogInterval;

            var shoot = BotOwner.ShootData;
            float distance = enemy?.Person != null
                ? Vector3.Distance(
                    BotOwner.Position,
                    BodyguardAiRuntime.EnemyPosition(enemy))
                : -1f;

            registration.Log?.Invoke(
                "[BodyguardAI] advance-shots index=" +
                registration.FollowerIndex +
                " mode=" + mode +
                " shots=" + (_advanceShots + _flankShots) +
                " advanceShots=" + _advanceShots +
                " flankShots=" + _flankShots +
                " fired=" + (fired ? 1 : 0) +
                " fires=" + BodyguardFireControl.Fires(BotOwner) +
                " shooting=" + (shoot != null && shoot.Shooting ? 1 : 0) +
                " cbs=" + (shoot != null && shoot.CanShootByState ? 1 : 0) +
                " canShoot=" + (enemy?.CanShoot == true ? 1 : 0) +
                " vis=" + (enemy?.IsVisible == true ? 1 : 0) +
                " d=" + distance.ToString("F1"));
        }

        private void CoverSearch(
            EnemyInfo enemy,
            BodyguardAiRegistration registration)
        {
            float now = Time.time;
            Vector3 enemyPosition = BodyguardAiRuntime.EnemyPosition(enemy);
            Vector3 aimPoint = enemyPosition + Vector3.up * 1.2f;
            int enemyId = enemy?.Person?.Id ?? -1;

            // 绕角路上也扣扳机：这三局 flank 命中 80.8%，但两次找点之间的空窗一枪不放，
            // 敌人只要探出半个身子就能白打我们。枪口先对着目标，枪线一通就先打，
            // 走位照旧；主人正压在枪线上时只走不打（上一局 friendly-fire 涨到 32 条）。
            bool laneBlocked =
                BodyguardAiRuntime.IsFriendlyFireBlocked(
                    BotOwner,
                    registration,
                    aimPoint,
                    FireCorridorRadius);

            bool firedWhileMoving = false;

            if (!laneBlocked && enemy?.Person != null)
            {
                firedWhileMoving = BodyguardFireControl.AimAndShoot(
                    BotOwner,
                    enemy,
                    false,
                    _trace.AimPart);

                if (firedWhileMoving)
                {
                    _flankShots++;
                }
            }

            LogShotSample("flank", firedWhileMoving, enemy, registration, now);

            if (now < _nextFlankRefresh &&
                enemyId == _flankEnemyId)
            {
                return; // 已经在下达的侧移点上，别每帧重算把人抖成筛子
            }

            _nextFlankRefresh = now + FlankRefreshInterval;
            _flankEnemyId = enemyId;

            float distanceToEnemy =
                Vector3.Distance(BotOwner.Position, enemyPosition);
            float leaderDistance = Vector3.Distance(
                BotOwner.Position,
                registration.Leader.Transform.position);

            if (TryFindFlankPoint(aimPoint, out Vector3 point))
            {
                float step = Vector3.Distance(BotOwner.Position, point);

                if (step > 1.5f)
                {
                    _flankFails = 0;
                    _flankPoint = point;
                    MoveTo(point, true, SpeedOr(BodyguardAiRules.SprintSpeed));

                    registration.LogState(
                        BotOwner,
                        "flank",
                        $"point=({point.x:F1},{point.z:F1}) step={step:F1} " +
                        $"enemyDistance={distanceToEnemy:F1} " +
                        $"leaderDistance={leaderDistance:F1}",
                        now);

                    return;
                }
            }

            // 绕不出去：先站定一拍再换角度（两次都不成才回落），近就压上去，
            // 远就回防，别站在空地上互相对眼、也别贴着掩体硬挤。
            if (now < _flankHoldUntil)
            {
                return;
            }

            _flankFails++;

            if (_flankFails >= 2)
            {
                _flankFails = 0;
                _flankHoldUntil = now + 1f;

                BotOwner.StopMove();

                registration.LogState(
                    BotOwner,
                    "flank-hold",
                    $"enemyDistance={distanceToEnemy:F1} " +
                    $"leaderDistance={leaderDistance:F1}",
                    now);

                return;
            }

            if (distanceToEnemy > BodyguardTuning.ApproachDistance ||
                leaderDistance > BodyguardAiRules.MaxChaseFromLeader + 6f)
            {
                MoveTo(
                    BodyguardAiRuntime.GetFormationPosition(registration),
                    true,
                    SpeedOr(BodyguardAiRules.SprintSpeed));

                registration.LogState(
                    BotOwner,
                    "flank-none",
                    $"fallback=regroup enemyDistance={distanceToEnemy:F1} " +
                    $"leaderDistance={leaderDistance:F1}",
                    now);

                return;
            }

            Approach(registration, enemy);

            registration.LogState(
                BotOwner,
                "flank-none",
                $"fallback=approach enemyDistance={distanceToEnemy:F1}",
                now);
        }

        /// <summary>环形采样：12 方向 × 两级半径，落点必须在 NavMesh 上、且从它抬眼能直视目标。</summary>
        private bool TryFindFlankPoint(
            Vector3 aimPoint,
            out Vector3 result)
        {
            result = BotOwner.Position;

            Vector3 origin = BotOwner.Position;

            if (!BodyguardAiRegistry.TryGet(BotOwner, out BodyguardAiRegistration registration) ||
                registration?.Leader == null)
            {
                return false;
            }

            Vector3 leaderPosition = registration.Leader.Transform.position;

            float bestSqr = float.MaxValue;

            for (int i = 0; i < FlankSamples; i++)
            {
                float angle = 360f / FlankSamples * i;
                Vector3 direction =
                    Quaternion.Euler(0f, angle, 0f) * Vector3.forward;

                for (int level = 0; level < FlankRanges.Length; level++)
                {
                    float radius = FlankRanges[level];
                    Vector3 candidate = origin + direction * radius;

                    if (!NavMesh.SamplePosition(
                            candidate,
                            out NavMeshHit hit,
                            FlankSampleTolerance,
                            -1))
                    {
                        continue;
                    }

                    Vector3 feet = hit.position;
                    float sqr = (feet - origin).sqrMagnitude;

                    if (sqr <= 1f || sqr >= bestSqr)
                    {
                        continue;
                    }

                    // 别为了找角度跑到主人看不见的地方。
                    if ((feet - leaderPosition).sqrMagnitude > 30f * 30f)
                    {
                        continue;
                    }

                    // 新落点不能把自己人的枪线挡住（否则走过去了 CheckFriendlyFire 照样不给扳机）。
                    if (BodyguardAiRules.IsFriendlyFireBlocked(
                            feet.x,
                            feet.z,
                            aimPoint.x,
                            aimPoint.z,
                            leaderPosition.x,
                            leaderPosition.z,
                            FireCorridorRadius))
                    {
                        continue;
                    }

                    Vector3 eye = feet + Vector3.up * 1.5f;

                    if (Physics.Linecast(
                            eye,
                            aimPoint,
                            out _,
                            LayersMaskController.HighPolyWithTerrainMask))
                    {
                        continue;
                    }

                    bestSqr = sqr;
                    result = feet;
                }
            }

            return bestSqr < float.MaxValue;
        }

        /// <summary>血少还挨打：往敌人反方向撤 8m（NavMesh 上就近取点）。</summary>
        private void Flee(
            EnemyInfo enemy,
            BodyguardAiRegistration registration)
        {
            float now = Time.time;

            if (now < _nextFleeMove)
            {
                return;
            }

            _nextFleeMove = now + FleeRefreshInterval;

            Vector3 enemyPosition = BodyguardAiRuntime.EnemyPosition(enemy);
            Vector3 origin = BotOwner.Position;
            Vector3 away = origin - enemyPosition;
            away.y = 0f;

            if (away.sqrMagnitude < 0.01f)
            {
                away = Vector3.back;
            }

            away.Normalize();

            Vector3 wanted = origin + away * 8f;
            Vector3 destination = NavMesh.SamplePosition(
                wanted,
                out NavMeshHit hit,
                6f,
                -1)
                ? hit.position
                : BodyguardAiRuntime.GetFormationPosition(registration);

            MoveTo(destination, true, SpeedOr(BodyguardAiRules.SprintSpeed));

            registration.LogState(
                BotOwner,
                "flee",
                $"enemyDistance={Vector3.Distance(origin, enemyPosition):F1} " +
                $"goto=({destination.x:F1},{destination.z:F1})",
                now);
        }

        private void Fire(
            CustomLayer.ActionData data,
            EnemyInfo enemy,
            BodyguardAiRegistration registration)
        {
            SetSprint(false);

            var weaponManager = BotOwner.WeaponManager;
            if (weaponManager == null)
            {
                ProbeFire(registration, "skip=no-weapon-manager");
                return;
            }

            if (!weaponManager.HaveBullets)
            {
                weaponManager.Reload?.TryReload();
                ProbeFireReload(registration, weaponManager);
                return;
            }

            BotOwner.StopMove();

            // 原生开火链路（照 MiyakoCarryService 的 AimAndShootAtPoint 复刻）：
            // Steering 转向 → AimingManager 设靶并 NodeUpdate 抬枪 → IsReady 才扣扳机
            // → 友伤检查 → ShootData.Shoot()。只写 ShootData.Shooting = true 不会开火。
            var targetPos = enemy.CurrPosition + Vector3.up * 1.2f;
            BotOwner.Steering.LookToPoint(targetPos);

            var aimingManager = BotOwner.AimingManager;
            var aiming = aimingManager != null
                ? aimingManager.CurrentAiming
                : null;
            if (aiming == null)
            {
                ProbeFire(registration, "skip=aiming-null");
                return;
            }

            aiming.SetTarget(targetPos);
            aimingManager.NodeUpdate();
            if (!aiming.IsReady)
            {
                ProbeFire(
                    registration,
                    $"skip=not-ready dist={enemy.Distance:F1} " +
                    $"bullets={weaponManager.Reload?.BulletCount ?? -1}");
                return;
            }

            var player = BotOwner.GetPlayer;
            if (player?.PlayerBones?.WeaponRoot == null)
            {
                ProbeFire(registration, "skip=no-weapon-root");
                return;
            }

            var weaponRoot = player.PlayerBones.WeaponRoot.position;
            if (BotOwner.ShootData.CheckFriendlyFire(
                    weaponRoot,
                    aiming.RealTargetPoint))
            {
                BotOwner.ShootData.EndShoot();
                ProbeFire(
                    registration,
                    $"skip=friendly-fire dist={enemy.Distance:F1}");
                return;
            }

            var shootData = BotOwner.ShootData;
            ProbeFire(
                registration,
                $"gate ready={weaponManager.IsWeaponReady} " +
                $"reloading={weaponManager.Reload != null && weaponManager.Reload.Reloading} " +
                $"canShootByState={shootData.CanShootByState} " +
                $"controller={shootData.ShootController != null} " +
                $"shooting={shootData.Shooting} " +
                $"dist={enemy.Distance:F1}");

            bool fired = shootData.Shoot();
            ProbeFire(
                registration,
                $"shoot={fired} " +
                $"shooting={BotOwner.ShootData.Shooting} " +
                $"dist={enemy.Distance:F1} " +
                $"bullets={weaponManager.Reload?.BulletCount ?? -1}" +
                $"/{weaponManager.Reload?.MaxBulletCount ?? -1}");
        }

        private void ProbeFireReload(
            BodyguardAiRegistration registration,
            BotWeaponManager weaponManager)
        {
            var reload = weaponManager.Reload;
            ProbeFire(
                registration,
                $"skip=no-ammo melee={weaponManager.IsMelee} " +
                $"reloading={reload != null && reload.Reloading} " +
                $"noAmmoForReload={reload != null && reload.NoAmmoForReloadCached} " +
                $"bullets={reload?.BulletCount ?? -1}");
        }

        private void ProbeFire(
            BodyguardAiRegistration registration,
            string detail)
        {
            float now = Time.time;
            if (now < _nextFireProbe)
            {
                return;
            }

            _nextFireProbe = now + 0.4f;
            registration?.Log?.Invoke(
                "[BodyguardAI] fireprobe " + detail);
        }
        /// <summary>
        /// 每帧开头调用：只做「收枪」这一件事。
        /// <para>
        /// 这里以前会把 <c>ShootData.CanShootByState</c> 强写成 true，那个「修法」是错的：
        /// 它是原生射击状态机的输出（换弹/举枪/瞄准未完成时由原生置 false），
        /// 外部硬写 true 等于骗状态机「可以打」，原生节点随后会因为内部状态不自洽而
        /// 拒绝真正出膛。Miyako 全 mod 从不碰这个字段，扣扳机一律走
        /// <c>ShootData.Shoot()</c>，成不成由 <c>EnemyInfo.CanShoot</c>/<c>IsVisible</c> 说话。
        /// 所以这里只负责把上一帧的连发掐断，剩下交给原生。
        /// </para>
        /// </summary>
        private void ReleaseTrigger()
        {
            try
            {
                var shootData = BotOwner?.ShootData;
                if (shootData == null)
                {
                    return;
                }

                if (shootData.Shooting)
                {
                    shootData.EndShoot();
                }
            }
            catch
            {
            }
        }
        private void Approach(
            BodyguardAiRegistration registration,
            EnemyInfo enemy)
        {
            float enemyDistance =
                (enemy.CurrPosition - BotOwner.Position).magnitude;
            if (enemyDistance < 10f)
            {
                // 已经够近：停住抬枪，下一拍模型会切到 Engage，
                // 不再贴着敌人脸站着（之前就是这样「冲到脸上」）。
                BotOwner.StopMove();
                BotOwner.Steering.LookToPoint(enemy.CurrPosition);
                return;
            }

            float leaderDistance =
                Vector3.Distance(
                    BotOwner.Position,
                    registration.Leader.Transform.position);

            // 追敌要有刹车：离玩家太远就先回防，别一路打出去。
            if (leaderDistance >
                BodyguardAiRules.MaxChaseFromLeader)
            {
                MoveTo(
                    BodyguardAiRuntime
                        .GetFormationPosition(registration),
                    true,
                    SpeedOr(BodyguardAiRules.SprintSpeed));
                BotOwner.Steering
                    .LookToPoint(
                        enemy.CurrPosition);
                return;
            }

            if (BotOwner.Memory.IsUnderFire &&
                TryMoveToCover())
            {
                return;
            }

            Vector3 destination =
                enemy.EnemyLastPosition;
            if (destination ==
                Vector3.zero)
            {
                destination =
                    enemy.CurrPosition;
            }

            // 敌人最后位置常常落在围栏/箱子/墙里，NavMesh 上根本没点。
            // 直接拿它当目标 → GoToPoint 一直 PathPartial，人就顶着栏杆站住不动
            // （上一局截图里两个保镖对着铁栏杆举枪就是这么卡的）。
            if (!BodyguardAiRuntime.TrySampleDestination(
                    destination,
                    BotOwner.Position,
                    out Vector3 walkable))
            {
                BotOwner.StopMove();
                BotOwner.Steering.LookToPoint(enemy.CurrPosition);
                return;
            }

            destination = walkable;

            // 门在人和目标之间时，先走到门框侧边的过渡点，而不是顶着门洞正中
            // 硬挤过去（「致命漏斗」）；过了门下一拍自然继续压。
            if (BodyguardDoors.TryFindBlocking(
                    BotOwner.Position,
                    destination,
                    out WorldInteractiveObject door,
                    out Vector3 doorWaypoint) &&
                BodyguardAiRuntime.TrySampleDestination(
                    doorWaypoint,
                    BotOwner.Position,
                    out Vector3 doorWalkable))
            {
                // 同一扇门绕不过去就别原地磨：2.5 秒还没过，说明门是关的或过渡点
                // 走不到，这时放弃绕门、回到正常压上（原生 BotDoorOpener 会去开门）。
                if (_doorId == door.Id &&
                    Time.time - _doorSince > DoorGiveUpSeconds)
                {
                    registration.LogState(
                        BotOwner,
                        "door-skip",
                        $"door={door.Id} " +
                        $"state={door.DoorState} " +
                        $"elapsed={Time.time - _doorSince:F1}s",
                        Time.time);

                    _doorId = null;
                }
                else
                {
                    if (_doorId != door.Id)
                    {
                        _doorId = door.Id;
                        _doorSince = Time.time;
                    }

                    MoveTo(doorWalkable, false, BodyguardAiRules.RunSpeed);
                    BotOwner.Steering.LookToPoint(door.transform.position);

                    registration.LogState(
                        BotOwner,
                        "door-approach",
                        $"door={door.Id} " +
                        $"state={door.DoorState} " +
                        $"enemyDistance={enemyDistance:F1} " +
                        $"leaderDistance={leaderDistance:F1}",
                        Time.time);

                    return;
                }
            }
            else
            {
                _doorId = null;
            }

            MoveTo(
                destination,
                enemy.Distance >
                BodyguardAiRules
                    .SprintDistance,
                BodyguardAiRules.GetFollowSpeed(
                    enemy.Distance));
            BotOwner.Steering
                .LookToPoint(
                    enemy.CurrPosition);
        }

        private void Reposition(
            BodyguardAiRegistration registration,
            Vector3 enemyPosition)
        {
            Vector3 awayFromEnemy =
                BotOwner.Position -
                enemyPosition;
            awayFromEnemy.y = 0f;
            if (awayFromEnemy.sqrMagnitude <
                0.01f)
            {
                awayFromEnemy =
                    registration.Leader
                        .Transform
                        .right;
            }
            awayFromEnemy.Normalize();

            Vector3 lateral =
                Vector3.Cross(
                    Vector3.up,
                    awayFromEnemy);
            if (registration.FollowerIndex %
                    2 !=
                0)
            {
                lateral = -lateral;
            }

            Vector3 candidate =
                BotOwner.Position +
                lateral * 4f +
                awayFromEnemy * 2f;
            if (NavMesh.SamplePosition(
                    candidate,
                    out NavMeshHit hit,
                    4f,
                    -1))
            {
                MoveTo(
                    hit.position,
                    false);
            }
            else
            {
                BotOwner.StopMove();
            }
        }

        private bool TryMoveToCover()
        {
            if (Time.time <
                _nextCoverSearchTime)
            {
                return false;
            }

            _nextCoverSearchTime =
                Time.time +
                CoverSearchInterval;
            CustomNavigationPoint cover =
                BotOwner.Covers?
                    .GetFreeClosePoint(
                        BotOwner.Position,
                        15f,
                        false);
            if (cover == null)
                return false;

            MoveTo(
                cover.Position,
                true);
            return true;
        }

        /// <summary>
        /// 移动速度：模型直接给了动作速度（L2 起 <c>BodyguardDecisionModel.SpeedOf</c>），
        /// 就照它走；没给（站桩类动作速度为 0）才回退到本地的档位表。
        /// </summary>
        private float SpeedOr(float fallback)
        {
            return _trace.MoveSpeed > 0f ? _trace.MoveSpeed : fallback;
        }

        private void MoveTo(
            Vector3 destination,
            bool sprint,
            float speed = 1f)
        {
            // 只有「明确要求过移动」的时间窗里，站桩才算卡死。
            // 否则站桩射击/守位会把「没动」误判成卡住（上一局 shadow intent=Unstick 192 次）。
            _moveIssuedAt = Time.time;
            BodyguardShadow.NoteMoveTarget(BotOwner, destination);

            bool destinationMoved =
                (destination -
                 _lastDestination)
                    .sqrMagnitude >=
                1f;
            if (Time.time >=
                    _nextMoveRefreshTime ||
                destinationMoved)
            {
                _nextMoveRefreshTime =
                    Time.time +
                    MoveRefreshInterval;
                _lastDestination =
                    destination;
                NavMeshPathStatus status =
                    BotOwner.GoToPoint(
                        destination,
                        true,
                        -1f,
                        false,
                        false);
                if (status !=
                    NavMeshPathStatus.PathComplete)
                {
                    BotOwner.Brain?
                        .BaseBrain?
                        .CalcActionNextFrame();
                }
            }

            BotOwner.Mover.Pause = false;
            BotOwner.SetTargetMoveSpeed(speed);
            SetSprint(sprint);
        }

        private void SetSprint(
            bool sprint)
        {
            if (BotOwner?.Mover == null)
            {
                return;
            }

            // 没体力就别喊跑：上一局保镖一直挂着冲刺意图，体力回不上来，
            // 人就站着不动、HUD 上体力条一直空的。
            bool want =
                sprint &&
                BodyguardAiRuntime.HasStamina(BotOwner, BodyguardTuning.StaminaSprintRatio);

            if (BotOwner.Mover.Sprinting == want)
            {
                return;
            }

            BotOwner.Mover.Sprint(
                want,
                false);
        }
    }

    /// <summary>
    /// 诊断出口：把被 catch 吞掉的异常写成 <c>state=error</c>（同一错误 5 秒内只报一次）。
    ///
    /// 上一整局注敌、影子日志、目标解析全灭，日志里一个字都没有 —— 根因就是
    /// `catch {}` 吞掉了 <c>ConditionalWeakTable.GetOrCreateValue&lt;float[]&gt;</c> 抛的
    /// MissingMethodException。以后凡是这种「静默路径」，都从这里留痕。
    /// </summary>
    internal static class BodyguardDiag
    {
        private sealed class Stamp
        {
            public float Next;
            public string Last;
        }

        private static readonly ConditionalWeakTable<BotOwner, Stamp> Stamps =
            new ConditionalWeakTable<BotOwner, Stamp>();

        public static void Report(
            BotOwner botOwner,
            BodyguardAiRegistration registration,
            string where,
            System.Exception exception)
        {
            try
            {
                if (botOwner == null ||
                    exception == null)
                {
                    return;
                }

                Stamp stamp = Stamps.GetValue(botOwner, _ => new Stamp());
                string message =
                    exception.GetType().Name + ": " + exception.Message;
                float now = Time.time;

                if (string.Equals(
                        stamp.Last,
                        message,
                        System.StringComparison.Ordinal) &&
                    now < stamp.Next)
                {
                    return;
                }

                stamp.Last = message;
                stamp.Next = now + 5f;

                string line =
                    "[BodyguardAI] state=error " +
                    $"profile={botOwner.ProfileId} " +
                    $"where={where} " +
                    message;

                if (registration?.Log != null)
                {
                    registration.Log(line);
                }
                else
                {
                    UnityEngine.Debug.LogWarning(line);
                }
            }
            catch
            {
                // 诊断本身不许再抛。
            }
        }
    }

    /// <summary>
    /// 「主人看见谁、保镖就打谁」——照 Miyako 的 <c>McsAILeadPlayer.CalcGoalEnemy</c> 做。
    /// 保镖自己的视觉节点在跟随层里根本不跑，所以 <c>EnemyInfo.IsVisible</c> 永远是 false，
    /// 光等原生 <c>CalcGoal</c> 一个靶子都等不到（早先一局 enemy-probe found=False 1393/1400）。
    /// 这里把主人的眼睛当外部传感器：视野 ±80° / 150m / 有视线 → 强登记进 EnemyInfos 并写 GoalEnemy。
    /// 只做登记与去重，不碰扳机，也不改主人自己的敌我表。
    ///
    /// 锥角从 45° 放宽到 80° 的原因：45° 只覆盖「主人正前方」，侧后方来的敌人 scan 永远是 0
    /// （一局实测 `n=10 self=4 ally=0 side=0 far=0 ang=6`，6 个敌人在 45° 外全被扔）。
    /// 80° ≈ 主人水平视野的近似值，既覆盖侧面，又不会让保镖去追背后墙里的东西。
    /// </summary>
    internal static class BodyguardSightBridge
    {
        private const float SightAngleDegrees = BodyguardTuning.SightConeDegrees;
        private const float SightDistance = BodyguardTuning.SightDistance;

        private static readonly ConditionalWeakTable<BotOwner, HashSet<int>>
            Subscribed =
                new ConditionalWeakTable<BotOwner, HashSet<int>>();

        /// <summary>自己确认过视线的时刻，拿去顶掉原生 CanShoot 的假 false。</summary>
        private static readonly ConditionalWeakTable<BotOwner, Dictionary<int, float>>
            Confirmed =
                new ConditionalWeakTable<BotOwner, Dictionary<int, float>>();

        /// <summary>「这个靶子打不到」的黑名单：卡住过一次就先放弃 N 秒。</summary>
        private static readonly ConditionalWeakTable<BotOwner, Dictionary<int, float>>
            Blocked =
                new ConditionalWeakTable<BotOwner, Dictionary<int, float>>();

        private const float ReinjectInterval = BodyguardTuning.ReinjectSeconds;

        /// <summary>
        /// 上次注敌的时刻。
        ///
        /// 这里必须用**有公共无参构造**的类：<c>ConditionalWeakTable.GetOrCreateValue</c>
        /// 是 `Activator.CreateInstance&lt;T&gt;()` 实现的，对 `float[]` 会抛
        /// MissingMethodException —— 上一局 `sight=` 0 行、`enemy-probe` 0 行、
        /// `combat-resolve` 0 行，就是因为这行把它吞了。
        /// </summary>
        internal sealed class InjectStamp
        {
            public InjectStamp()
            {
            }

            public float Last;
        }

        private static readonly ConditionalWeakTable<BotOwner, InjectStamp>
            LastInject =
                new ConditionalWeakTable<BotOwner, InjectStamp>();

        public static bool IsConfirmed(
            BotOwner botOwner,
            IPlayer person,
            float window)
        {
            if (botOwner == null || person == null)
            {
                return false;
            }

            if (!Confirmed.TryGetValue(botOwner, out var map))
            {
                return false;
            }

            lock (map)
            {
                return map.TryGetValue(person.Id, out float when) &&
                       Time.time - when <= window;
            }
        }

        public static bool IsBlocked(
            BotOwner botOwner,
            int personId)
        {
            if (botOwner == null)
            {
                return false;
            }

            if (!Blocked.TryGetValue(botOwner, out var map))
            {
                return false;
            }

            lock (map)
            {
                return map.TryGetValue(personId, out float until) &&
                       Time.time < until;
            }
        }

        public static void Block(
            BotOwner botOwner,
            int personId,
            float seconds)
        {
            if (botOwner == null || personId < 0)
            {
                return;
            }

            var map = Blocked.GetOrCreateValue(botOwner);

            lock (map)
            {
                map[personId] = Time.time + seconds;
            }
        }

        private static void MarkConfirmed(
            BotOwner botOwner,
            int personId)
        {
            var map = Confirmed.GetOrCreateValue(botOwner);

            lock (map)
            {
                map[personId] = Time.time;
            }
        }

        public static bool TryInject(
            BotOwner botOwner,
            BodyguardAiRegistration registration,
            out string detail)
        {
            detail = "sight=none";

            Player leader = registration?.Leader;
            var group = botOwner?.BotsGroup;

            if (botOwner?.Memory == null ||
                group == null ||
                leader == null ||
                leader.HealthController?.IsAlive != true)
            {
                detail = "sight=no-leader";
                return false;
            }

            // 跟随层 0.2s 一次、战斗层 0.1s 一次，这里统一限到 0.2s。
            InjectStamp last = LastInject.GetOrCreateValue(botOwner);

            if (Time.time - last.Last < ReinjectInterval)
            {
                detail = "sight=skip";
                return false;
            }

            last.Last = Time.time;

            GameWorld world;

            try
            {
                world = Singleton<GameWorld>.Instance;
            }
            catch
            {
                world = null;
            }

            // 用 RegisteredPlayers 而不是 AllAlivePlayersList：上一局 3,532 次探针里
            // `n=4 self=4` 占 1,367 次 —— AllAlivePlayersList 只装了我们自己小队四人，
            // 敌人（EnemyInfos 里明明有 5~7 个）根本不在这个列表里，扫描自然全空。
            var players = world?.RegisteredPlayers;

            if (players == null)
            {
                detail = "sight=no-world";
                return false;
            }

            Vector3 look = leader.LookDirection;

            // 从**主人的眼睛**打线，而不是从保镖自己的眼睛：
            // 保镖站在主人侧后方，用它的眼睛会先撞上主人的身体/背包，
            // 上一局 4,022 行日志里 `sight=scan0` 全量如此（n=5~9、self=3~4），
            // 主人的视野指标形同虚设。起点再沿视线前推 0.5 m，避开主人自身碰撞体。
            Vector3 eye =
                leader.Position +
                (Vector3.up * 1.6f);

            Vector3 eyeForward = look.sqrMagnitude > 0.01f
                ? look.normalized
                : Vector3.zero;

            eye += eyeForward * 0.5f;

            float bestSqr = SightDistance * SightDistance;
            IPlayer bestPerson = null;
            BotGroupEnemyInfo bestGroupInfo = null;
            int scanned = 0;

            int total = 0;
            int skipSelf = 0;
            int skipDead = 0;
            int skipNonAi = 0;
            int skipAlly = 0;
            int skipSide = 0;
            int skipBlocked = 0;
            int skipFar = 0;
            int skipAngle = 0;
            int skipLine = 0;

            foreach (IPlayer candidate in players)
            {
                if (candidate == null)
                {
                    continue;
                }

                total++;

                if (ReferenceEquals(candidate, leader) ||
                    BodyguardAiRuntime.IsSamePerson(
                        candidate,
                        leader) ||
                    candidate.ProfileId == botOwner.ProfileId)
                {
                    skipSelf++;
                    continue;
                }

                if (candidate.HealthController?.IsAlive != true)
                {
                    skipDead++;
                    continue;
                }

                // IPlayer 没有 AIData，AI 判定与 BotOwner 都从 Player 上取。
                Player candidatePlayer = candidate as Player;

                if (candidatePlayer == null)
                {
                    skipNonAi++;
                    continue;
                }

                // 只认 AI，并且排除自己带的保镖（他们是同阵营，靠阵营筛不出来）。
                BotOwner candidateOwner =
                    candidatePlayer.AIData?.BotOwner;

                if (candidateOwner == null)
                {
                    skipNonAi++;
                    continue;
                }

                if (BodyguardAiRegistry.TryGet(
                        candidateOwner,
                        out _))
                {
                    skipSelf++;
                    continue;
                }

                // 敌意判定照 Miyako 的 PlayerDataMgr：组里登记过算敌，否则**按阵营**。
                // 注意顺序：先判敌、再判友。玩家的 BotsGroup 敌人表要挨打或主人被看到
                // 才登记，先判 IsAlly 会把真正的敌人一起挡掉。
                bool enemy =
                    group.IsEnemy(candidate) ||
                    candidate.Side != leader.Side;

                if (!enemy)
                {
                    if (group.IsAlly(candidate))
                    {
                        skipAlly++;
                    }
                    else
                    {
                        skipSide++;
                    }

                    continue;
                }

                // 上一秒刚判定「打不到/走不到」的靶子先晾着，别原地死盯。
                if (IsBlocked(botOwner, candidate.Id))
                {
                    skipBlocked++;
                    continue;
                }

                Vector3 offset =
                    candidate.Position -
                    leader.Position;

                offset.y = 0f;

                float sqr = offset.sqrMagnitude;

                if (sqr > SightDistance * SightDistance ||
                    sqr >= bestSqr)
                {
                    skipFar++;
                    continue;
                }

                if (look.sqrMagnitude > 0.01f &&
                    Vector3.Angle(look, offset) >
                    SightAngleDegrees)
                {
                    skipAngle++;
                    continue;
                }

                if (Physics.Linecast(
                        eye,
                        candidate.Position +
                        (Vector3.up * 1.2f),
                        out _,
                        LayersMaskController
                            .HighPolyWithTerrainMask))
                {
                    skipLine++;
                    continue;
                }

                BotGroupEnemyInfo groupInfo = null;

                if (group.Enemies != null)
                {
                    group.Enemies.TryGetValue(
                        candidate,
                        out groupInfo);
                }

                scanned++;
                bestSqr = sqr;
                bestPerson = candidate;
                bestGroupInfo = groupInfo;
            }

            if (bestPerson == null)
            {
                detail =
                    $"sight=scan{scanned} n={total} " +
                    $"self={skipSelf} dead={skipDead} nonai={skipNonAi} " +
                    $"ally={skipAlly} side={skipSide} " +
                    $"far={skipFar} ang={skipAngle} line={skipLine} " +
                    $"blk={skipBlocked}";
                return false;
            }

            EnemyInfo info = BodyguardAiRuntime.Adopt(
                botOwner,
                group,
                bestPerson,
                bestGroupInfo);

            if (info == null)
            {
                botOwner.EnemiesController
                    ?.EnemyInfos
                    ?.TryGetValue(
                        bestPerson,
                        out info);
            }

            if (info == null)
            {
                detail =
                    $"sight=scan{scanned} adopt-failed";
                return false;
            }

            // 光 SetVisible 不够：EnemyInfo.CheckLookEnemy 每帧会用原生视觉重算，
            // 而「本人见过」的时间戳一直是 0，GetRepeatedSeenK 就永远给最低权重，
            // 结果 IsVisible/CanShoot 被算回 false —— 上一局 standshoot 一直
            // visible=True canShoot=False 就是这么来的。这里补上「本人亲眼看见」的基线。
            float seen = Time.time;
            info.HaveSeenPersonal = true;
            info.PersonalSeenTime = seen;
            info.PersonalLastSeenTime = seen;
            info.PersonalLastPos = bestPerson.Position;
            info.SetVisible(true);
            info.SetCanShoot(true);
            MarkConfirmed(botOwner, bestPerson.Id);

            botOwner.Memory.GoalEnemy = info;
            botOwner.Memory.IsPeace = false;

            Watch(botOwner, bestPerson);

            detail =
                $"sight=scan{scanned} inject " +
                $"dist={Mathf.Sqrt(bestSqr):F1}";

            return true;
        }

        /// <summary>
        /// 挨打过的主人视野目标死亡后必须主动清账户，
        /// 否则 GoalEnemy 会指向尸体，战斗层一直「有敌」但打不出子弹。
        /// </summary>
        private static void Watch(
            BotOwner botOwner,
            IPlayer person)
        {
            if (botOwner == null ||
                person?.HealthController == null)
            {
                return;
            }

            HashSet<int> watched =
                Subscribed.GetOrCreateValue(botOwner);

            lock (watched)
            {
                if (!watched.Add(person.Id))
                {
                    return;
                }
            }

            try
            {
                person.HealthController.DiedEvent +=
                    _ => ClearOnDeath(botOwner, person);
            }
            catch
            {
                lock (watched)
                {
                    watched.Remove(person.Id);
                }
            }
        }

        private static void ClearOnDeath(
            BotOwner botOwner,
            IPlayer person)
        {
            try
            {
                var memory = botOwner?.Memory;
                var controller = botOwner?.EnemiesController;

                if (memory?.GoalEnemy?.Person != null &&
                    IsWatched(memory.GoalEnemy.Person, person))
                {
                    memory.GoalEnemy = null;
                }

                if (controller?.EnemyInfos != null &&
                    controller.EnemyInfos.ContainsKey(person))
                {
                    controller.Remove(person);
                }
            }
            catch
            {
                // 死亡回调里出错不能连累游戏线程。
            }
        }

        private static bool IsWatched(
            IPlayer a,
            IPlayer b)
        {
            return BodyguardAiRuntime.IsSamePerson(a, b);
        }
    }

    internal enum BodyguardActionKind
    {
        None = 0,
        Hold = 1,
        Fire = 2,
        Cover = 3,
        Approach = 4,
        Regroup = 5,

        /// <summary>目标已知但枪线被挡：环形采样找一个能打到它的点，走过去再打。</summary>
        CoverSearch = 6,

        /// <summary>血太少还挨打：脱离交战，往敌人反方向撤。</summary>
        Flee = 7,

        /// <summary>站定打急救包（原生 HealNode）。</summary>
        Heal = 8,
        /// <summary>站定上手术包（复用 HealNode，它自己会挑 FirstAid/SurgicalKit）。</summary>
        Surgery = 9,

        /// <summary>站定打针（原生 StimulatorsNode）。</summary>
        Stim = 10,

        /// <summary>
        /// 边跑边打：位置在挪（回防/跟随/压上），枪口不闲着。
        /// 由 <c>BodyguardCombatLogic</c> 执行 —— 它手里既有 <c>MoveTo</c> 也有扳机。
        /// </summary>
        AdvanceFire = 11
    }
    internal static class BodyguardAiRuntime
    {

        /// <summary>按 Person.Id 在敌人表里找回模型选中的那一条（表里没有就返回 null）。</summary>
        internal static EnemyInfo FindEnemyInfo(
            BotOwner botOwner,
            int personId)
        {
            var infos = botOwner?.EnemiesController?.EnemyInfos;

            if (infos == null)
            {
                return null;
            }

            foreach (var pair in infos)
            {
                if (pair.Key != null &&
                    pair.Key.Id == personId &&
                    pair.Value?.Person != null)
                {
                    return pair.Value;
                }
            }

            return null;
        }

        /// <summary>
        /// 模型动作 → BigBrain 原生节点类别（纯映射，不做第二遍判断）。
        /// <summary>面板「自主开火」开关：关掉时模型仍会算 Engage，但执行层只走位不扣扳机。</summary>
        public static bool FireEnabled = true;

        /// <summary>面板「自我治疗」开关：关掉时 Heal / Surgery / Stim 一律降级为跟随。</summary>
        public static bool SelfHealEnabled = true;

        private static bool IsFiringAction(BodyguardAction action)
        {
            return action == BodyguardAction.StandAndShoot
                || action == BodyguardAction.SuppressFire
                || action == BodyguardAction.CoverSearch
                || action == BodyguardAction.AdvanceFire;
        }

        private static bool IsMedsAction(BodyguardAction action)
        {
            return action == BodyguardAction.HealFirstAid
                || action == BodyguardAction.Surgery
                || action == BodyguardAction.UseStim;
        }

        /// <summary>按面板开关裁剪动作，再交回纯映射。</summary>
        public static BodyguardActionKind MapAction(
            BodyguardAction action)
        {
            if (!FireEnabled && IsFiringAction(action))
            {
                action = BodyguardAction.Approach;
            }
            if (!SelfHealEnabled && IsMedsAction(action))
            {
                action = BodyguardAction.FollowMove;
            }

            return MapActionCore(action);
        }

        /// <summary>执行端只认 Action。</summary>
        private static BodyguardActionKind MapActionCore(
            BodyguardAction action)
        {
            switch (action)
            {
                case BodyguardAction.StandAndShoot:
                case BodyguardAction.SuppressFire:
                    return BodyguardActionKind.Fire;

                case BodyguardAction.CoverSearch:
                    return BodyguardActionKind.CoverSearch;

                case BodyguardAction.Flee:
                    return BodyguardActionKind.Flee;

                case BodyguardAction.HealFirstAid:
                    return BodyguardActionKind.Heal;

                case BodyguardAction.Surgery:
                    return BodyguardActionKind.Surgery;

                case BodyguardAction.UseStim:
                    return BodyguardActionKind.Stim;

                case BodyguardAction.Approach:
                    return BodyguardActionKind.Approach;

                // 边跑边打走 CombatLogic（Maneuver），不进 FollowMove 那一支。
                case BodyguardAction.AdvanceFire:
                    return BodyguardActionKind.AdvanceFire;

                case BodyguardAction.FollowMove:
                case BodyguardAction.SprintFollow:
                case BodyguardAction.RegroupMove:
                case BodyguardAction.Unstick:
                    return BodyguardActionKind.Regroup;

                default:
                    return BodyguardActionKind.Hold;
            }
        }

        /// <summary>采样 → 模型 → trace。影子日志与实盘决策共用这一条，保证两边吃的是同一份快照。</summary>
        public static BodyguardIntent DecideIntent(
            BotOwner botOwner,
            BodyguardAiRegistration registration,
            float stuckSeconds,
            out BodyguardDecisionTrace trace,
            out EnemyInfo enemy)
        {
            trace = default(BodyguardDecisionTrace);
            trace.Reason = "model:idle";
            enemy = null;

            if (botOwner == null ||
                registration?.Leader == null)
            {
                return BodyguardIntent.Idle;
            }

            try
            {
                BodyguardSelfView self =
                    BodyguardShadow.SampleSelf(botOwner, stuckSeconds);
                BodyguardLeaderView leader =
                    BodyguardShadow.SampleLeader(botOwner, registration);
                BodyguardEnemyView[] enemies =
                    BodyguardShadow.SampleEnemies(
                        botOwner,
                        registration,
                        self,
                        ref leader);

                trace = BodyguardDecisionModel.Decide(
                    self,
                    leader,
                    enemies,
                    false,
                    leader.Position,
                    GetFormationPosition(registration));

                TryGetLiveEnemy(botOwner, out enemy);

                return trace.Intent;
            }
            catch (System.Exception exception)
            {
                BodyguardDiag.Report(
                    botOwner,
                    registration,
                    "model",
                    exception);

                return BodyguardIntent.Hold;
            }
        }

        /// <summary>
        /// 模型里「靠移动解决」的那几档：单层 Brain 据此换执行体（跟进 / 走位）。
        /// </summary>
        public static bool IsMovementIntent(
            BodyguardIntent intent)
        {
            return intent == BodyguardIntent.Follow ||
                   intent == BodyguardIntent.SprintFollow ||
                   intent == BodyguardIntent.Regroup;
        }

        /// <summary>EnemyInfo.CurrPosition 在尚未初始化时会返回零向量，这里统一兜底。</summary>
        public static Vector3 EnemyPosition(
            EnemyInfo enemy)
        {
            if (enemy == null)
            {
                return Vector3.zero;
            }

            Vector3 position = enemy.CurrPosition;

            if (position.sqrMagnitude < 1f)
            {
                position = enemy.Person?.Position ?? Vector3.zero;
            }

            return position;
        }

        private const float EnemyLeashDistance = 25f;

        /// <summary>看不见敌人时允许主动压上去的距离上限。</summary>
        private const float ApproachDistance = 45f;

        public static bool TryGetLiveEnemy(
            BotOwner botOwner,
            out EnemyInfo enemy)
        {
            enemy =
                botOwner?.Memory?
                    .GoalEnemy;
            return enemy?.Person?
                       .HealthController?
                       .IsAlive ==
                   true;
        }

        /// <summary>表里出现过的敌人，距自己这么远以内都还值得写回 GoalEnemy。</summary>
        private const float ManualEnemySearchDistance = 120f;

        /// <summary>
        /// 自己的敌人表最多登记多少个就收手。<c>SortedInfos</c> 是定长 100 的数组，
        /// 填满后任何一次 <c>SetInfo</c> 都会抛 IndexOutOfRange，而那条调用链
        /// （<c>BotsGroup.AddEnemy</c> → <c>BotMemory.AddEnemy</c> → <c>SetInfo</c>）
        /// 正是 <c>BotSpawner</c> 刷 NPC 时走的，一炸就是「NPC 没模型、动不了」。
        /// 留 10 格余量给原生 AI 自己登记。
        /// </summary>
        private const int EnemyInfoSafeCount = 90;

        /// <summary>看不见的敌人只要进了这个圈子就仍然算「有敌情」，否则交还跟随层。</summary>
        private const float EngageDistance = 60f;

        /// <summary>
        /// 自己这条枪线上到底有没有遮挡。原生 <c>EnemyInfo.CanShoot</c> 还混了
        /// 部位可见度、瞄准收敛等一堆条件，常年 false；真正决定子弹能不能打过去
        /// 的只有这一条 <c>Physics.Linecast</c>（Miyako 的 <c>CannotSeeEnemy</c> 同款）。
        /// </summary>
        public static bool HasClearShot(
            BotOwner botOwner,
            EnemyInfo enemy)
        {
            try
            {
                var root = botOwner?.PlayerBones?.WeaponRoot;

                if (root == null || enemy?.Person == null)
                {
                    return false;
                }

                Vector3 target = enemy.GetPartToShoot();

                if (target == Vector3.zero)
                {
                    target = enemy.CurrPosition + (Vector3.up * 1.2f);
                }

                return !Physics.Linecast(
                    root.position,
                    target,
                    out _,
                    LayersMaskController.HighPolyWithTerrainMask);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 枪线是否通。和 <see cref="HasClearShot"/> 的区别：从枪口沿枪线外推 0.6m 起算，
        /// 否则贴着枪口起算先命中自己身上的碰撞体，敌人贴着也判「挡」。
        /// </summary>
        public static bool HasLaneToTarget(
            BotOwner botOwner,
            EnemyInfo enemy)
        {
            try
            {
                var root = botOwner?.PlayerBones?.WeaponRoot;

                if (root == null || enemy?.Person == null)
                {
                    return false;
                }

                Vector3 target = enemy.GetPartToShoot();

                if (target == Vector3.zero)
                {
                    target = enemy.CurrPosition + (Vector3.up * 1.2f);
                }

                Vector3 start = root.position;
                Vector3 toTarget = target - start;

                if (toTarget.sqrMagnitude < 4f)
                {
                    return true;
                }

                start += toTarget.normalized * 0.6f;

                return !Physics.Linecast(
                    start,
                    target,
                    out _,
                    LayersMaskController.HighPolyWithTerrainMask);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 体力余量够不够再跑一段。保镖的挪动全部走 <c>Mover.Sprint</c>，
        /// 一旦冲刺意图常年挂着，<c>Physical.Stamina.Current</c> 会一直趴在
        /// <c>EXHAUSTED_THRESHOLD = 15f</c> 以下不再回升，人就站住不动了。
        /// </summary>
        public static bool HasStamina(
            BotOwner botOwner,
            float ratio)
        {
            try
            {
                var stamina =
                    botOwner?.GetPlayer?.Physical?.Stamina;

                if (stamina == null)
                {
                    return true;
                }

                return !stamina.Exhausted &&
                       stamina.NormalValue > ratio;
            }
            catch
            {
                return true;
            }
        }

        /// <summary>
        /// GoalEnemy 为空时自己找：保镖组的敌人表（EnemiesController.EnemyInfos 与
        /// BotsGroup.Enemies）通常由看见敌人的单位写入，但跟随 AI 不跑战斗节点就没人算。
        /// 这里取最近的活敌写回 GoalEnemy，原生 ShootFromPlace 节点才有靶子。
        /// rejects 把逐候选的拒绝原因带出来，下一局日志能直接定位卡在哪一关。
        /// </summary>
        public static bool TryResolveEnemy(
            BotOwner botOwner,
            out EnemyInfo enemy,
            out string source,
            out int infoCount,
            out int groupCount,
            out string rejects)
        {
            enemy = null;
            source = "none";
            infoCount = 0;
            groupCount = 0;
            rejects = string.Empty;

            if (botOwner == null || botOwner.Memory == null)
            {
                return false;
            }

            BodyguardAiRegistry.TryGet(
                botOwner,
                out BodyguardAiRegistration registration);
            Player leader = registration?.Leader;

            if (TryGetLiveEnemy(botOwner, out enemy) &&
                !IsSamePerson(enemy.Person, leader))
            {
                source = "goal";
                ApplyVisibility(botOwner, enemy);
                return true;
            }

            BotsGroup group = botOwner.BotsGroup;
            float bestSqr = float.MaxValue;
            EnemyInfo best = null;
            string reasons = string.Empty;
            int rejected = 0;

            var infos = botOwner.EnemiesController?.EnemyInfos;
            if (infos != null)
            {
                infoCount = infos.Count;
                foreach (var pair in infos)
                {
                    if (Consider(
                            botOwner,
                            leader,
                            group,
                            pair.Key,
                            pair.Value,
                            ref bestSqr,
                            ref reasons))
                    {
                        best = pair.Value;
                        source = "infos";
                    }
                    else
                    {
                        rejected++;
                    }
                }
            }

            var groupEnemies = group?.Enemies;
            if (groupEnemies != null)
            {
                groupCount = groupEnemies.Count;

                // EnemyInfos 里没有、但组表里有（别人看见了、没人算进自己的表）：
                // 自己补一条登记。AddNew 只造对象，必须 SetInfo 才真正进 EnemyInfos。
                if (best == null)
                {
                    foreach (var pair in groupEnemies)
                    {
                        if (pair.Key == null ||
                            IsSamePerson(pair.Key, leader) ||
                            (group != null && group.IsAlly(pair.Key)))
                        {
                            continue;
                        }

                        EnemyInfo adopted = Adopt(
                            botOwner,
                            group,
                            pair.Key,
                            pair.Value);
                        if (adopted == null)
                        {
                            continue;
                        }

                        if (Consider(
                                botOwner,
                                leader,
                                group,
                                pair.Key,
                                adopted,
                                ref bestSqr,
                                ref reasons))
                        {
                            best = adopted;
                            source = "group";
                        }
                        else
                        {
                            rejected++;
                        }
                    }
                }
            }

            if (best == null)
            {
                rejects = rejected > 0
                    ? $"rejected={rejected} why={reasons}"
                    : string.Empty;
                return false;
            }

            ApplyVisibility(botOwner, best);
            botOwner.Memory.GoalEnemy = best;
            botOwner.Memory.IsPeace = false;
            enemy = best;
            return true;
        }

        /// <summary>
        /// 单候选筛选。这里不再 `person as Player`：4.x 里同类实体可能是
        /// ObservedPlayerView，强转会把它整票否掉（上一局 infos=1~3 却 found=False）。
        /// </summary>
        private static bool Consider(
            BotOwner botOwner,
            Player leader,
            BotsGroup group,
            IPlayer person,
            EnemyInfo info,
            ref float bestSqr,
            ref string reasons)
        {
            if (info == null || person == null || leader == null)
            {
                AddReason(ref reasons, "null");
                return false;
            }

            if (IsSamePerson(person, leader))
            {
                AddReason(ref reasons, "leader");
                return false;
            }

            if (group != null && group.IsAlly(person))
            {
                AddReason(ref reasons, "ally");
                return false;
            }

            if (person.HealthController?.IsAlive != true)
            {
                AddReason(ref reasons, "dead");
                return false;
            }

            Vector3 position = info.CurrPosition;
            if (position.sqrMagnitude < 1f)
            {
                position = person.Position;
            }

            float sqr = (position - botOwner.Position).sqrMagnitude;

            // 位置明显无效（还在原点）就别拿距离当理由否掉目标：
            // 宁可挑一个位置不准的活敌，也好过一个靶子都没有。
            if (position.sqrMagnitude > 1f &&
                sqr > ManualEnemySearchDistance * ManualEnemySearchDistance)
            {
                AddReason(ref reasons, "far");
                return false;
            }

            if (sqr >= bestSqr)
            {
                return false;
            }

            bestSqr = sqr;
            return true;
        }

        internal static bool IsSamePerson(
            IPlayer candidate,
            IPlayer other)
        {
            if (candidate == null || other == null)
            {
                return false;
            }

            if (ReferenceEquals(candidate, other))
            {
                return true;
            }

            return candidate.Id == other.Id &&
                   candidate.ProfileId == other.ProfileId;
        }

        internal static EnemyInfo Adopt(            BotOwner botOwner,
            BotsGroup group,
            IPlayer person,
            BotGroupEnemyInfo groupInfo)
        {
            var controller = botOwner.EnemiesController;
            if (controller == null)
            {
                return null;
            }

            try
            {
                // 已经在表里的敌人直接复用 —— 这条判断是硬要求：
                // <c>BotEnemiesController.SetInfo</c> 会往固定长度 100 的
                // <c>SortedInfos</c> 里 append（<c>SortedInfos[_countEnemies++]</c>），
                // 每拍重复 SetInfo 一次就多占一格，几十秒后越界抛
                // IndexOutOfRangeException。而它是从 <c>BotsGroup.AddEnemy</c> →
                // <c>BotMemory.AddEnemy</c> 里抛的，正好炸在 <c>BotSpawner</c> 的
                // 刷怪链路上，结果是「NPC 半成品：没有模型、动不了」。
                if (controller.EnemyInfos != null &&
                    controller.EnemyInfos.TryGetValue(person, out EnemyInfo existing) &&
                    existing != null)
                {
                    return existing;
                }

                // 兜底：表快满时不再新增，宁可这一拍没有目标，也不能把别人的刷怪链路挤爆。
                if (controller.EnemyInfos != null &&
                    controller.EnemyInfos.Count >= EnemyInfoSafeCount)
                {
                    return null;
                }

                BotGroupEnemyInfo settings = groupInfo;
                if (settings == null)
                {
                    // BotGroupEnemyInfo.AddNew 的构造只吃 Player：
                    // 拿不到 Player 实体就不硬造，交给组表原有条目。
                    if (group == null || !(person is Player player))
                    {
                        return null;
                    }

                    settings = new BotGroupEnemyInfo(
                        player,
                        group,
                        EBotEnemyCause.callForHelp2);
                }

                EnemyInfo info = controller.AddNew(
                    group ?? botOwner.BotsGroup,
                    person,
                    settings);
                if (info == null)
                {
                    return null;
                }

                controller.SetInfo(person, info);
                return info;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 自己算一次可见性：跟随层不跑视觉节点，EnemyInfo.IsVisible 会一直是 false，
        /// 原生 ShootFromPlace 节点就不会扣扳机（上一局几乎每帧 visible=False）。
        /// </summary>
        private static void ApplyVisibility(
            BotOwner botOwner,
            EnemyInfo info)
        {
            if (botOwner == null || info?.Person == null)
            {
                return;
            }

            try
            {
                Vector3 from = botOwner.Position + Vector3.up * 1.6f;
                Vector3 to = info.Person.Position + Vector3.up * 1.2f;
                bool blocked = Physics.Linecast(
                    from,
                    to,
                    out _,
                    LayersMaskController.HighPolyWithTerrainMask);
                info.SetVisible(!blocked);
            }
            catch
            {
                info.SetVisible(true);
            }
        }

        private static void AddReason(
            ref string reasons,
            string reason)
        {
            if (reasons.Length > 120 ||
                reasons.Contains(reason))
            {
                return;
            }

            reasons = reasons.Length == 0
                ? reason
                : reasons + "," + reason;
        }
        public static Vector3 GetFormationPosition(
            BodyguardAiRegistration registration)
        {
            BodyguardFormationSlot slot =
                BodyguardAiRules.GetFormationSlot(
                    registration.FollowerIndex);
            var leaderTransform =
                registration.Leader.Transform;
            return leaderTransform.position +
                   leaderTransform.right *
                   slot.RightOffset -
                   leaderTransform.forward *
                   slot.BackOffset;
        }

        public static bool TrySampleDestination(
            Vector3 requested,
            Vector3 leaderPosition,
            out Vector3 sampled)
        {
            if (NavMesh.SamplePosition(
                    requested,
                    out NavMeshHit hit,
                    4f,
                    -1))
            {
                sampled = hit.position;
                return true;
            }

            if (NavMesh.SamplePosition(
                    leaderPosition,
                    out hit,
                    6f,
                    -1))
            {
                sampled = hit.position;
                return true;
            }

            sampled = Vector3.zero;
            return false;
        }

        public static bool IsFriendlyFireBlocked(
            BotOwner shooter,
            BodyguardAiRegistration registration,
            Vector3 target,
            float corridorRadius)
        {
            if (shooter == null ||
                registration == null)
            {
                return false;
            }

            Vector3 shooterPosition =
                shooter.Position;
            if (IsBlocking(
                    shooterPosition,
                    target,
                    registration.Leader
                        .Transform
                        .position,
                    corridorRadius))
            {
                return true;
            }

            BotsGroup group =
                shooter.BotsGroup;
            if (group == null)
                return false;

            for (int i = 0;
                 i < group.MembersCount;
                 i++)
            {
                BotOwner member =
                    group.Member(i);
                if (member == null ||
                    ReferenceEquals(
                        member,
                        shooter) ||
                    member.IsDead)
                {
                    continue;
                }

                if (IsBlocking(
                        shooterPosition,
                        target,
                        member.Position,
                        corridorRadius))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsBlocking(
            Vector3 shooter,
            Vector3 target,
            Vector3 ally,
            float corridorRadius)
        {
            return BodyguardAiRules
                .IsFriendlyFireBlocked(
                    shooter.x,
                    shooter.z,
                    target.x,
                    target.z,
                    ally.x,
                    ally.z,
                    corridorRadius);
        }
    }

    /// <summary>
    /// 端到端决策模型的**影子模式**：照旧执行旧逻辑，只是每秒把
    /// <see cref="BodyguardDecisionModel.Decide"/> 的结论打进日志，
    /// 用来对比「模型想干什么」和「现网在干什么」的差异。
    ///
    /// 采样层在这里（要碰 BotOwner/EnemyInfo），决策在
    /// <c>Core\BodyguardDecisionModel.cs</c>（纯函数），两边都不是旧决策点。
    /// 这一版**不接管任何行为**，所以对战中不会改变手感。
    /// </summary>
    internal static class BodyguardShadow
    {
        private const float LogInterval = 1f;
        private const float StallSampleSeconds = BodyguardTuning.StuckSampleSeconds;
        private const float StallMoveEpsilon = BodyguardTuning.StuckMoveEpsilon;
        private const int MaxEnemiesPerSample = 8;

        private static readonly ConditionalWeakTable<BotOwner, ShadowState> States =
            new ConditionalWeakTable<BotOwner, ShadowState>();

        private sealed class ShadowState
        {
            public float NextLog;
            public float LastSample;
            public float StallSeconds;
            public Vector3 LastPosition;
            public bool Primed;
            public bool Moving;
            public Vector3 MoveTarget;
            public bool HasMoveTarget;
        }

        /// <summary>
        /// 记下这一拍真正下发的移动目标。没有它时，「站着不动」分不清
        /// 「被地形卡住」和「已经到点了」——上一局有保镖站在主人 4 m 内被判卡死
        /// 40 多秒，原因就是队形点算出来 3 m、`GoToPoint` 到不了，而他从头到尾
        /// 没被告知「我其实已经在目的地附近」。
        /// </summary>
        public static void NoteMoveTarget(
            BotOwner botOwner,
            Vector3 destination)
        {
            if (botOwner == null)
            {
                return;
            }

            ShadowState state = States.GetValue(botOwner, _ => new ShadowState());
            state.MoveTarget = destination;
            state.HasMoveTarget = true;
        }

        private static bool IsMovementIntent(BodyguardIntent intent)
        {
            return intent == BodyguardIntent.Follow ||
                   intent == BodyguardIntent.SprintFollow ||
                   intent == BodyguardIntent.Regroup ||
                   intent == BodyguardIntent.Approach;
        }

        public static void Tick(
            BotOwner botOwner,
            BodyguardAiRegistration registration)
        {
            try
            {
                if (botOwner?.Memory == null ||
                    registration?.Leader == null)
                {
                    return;
                }

                ShadowState state = States.GetValue(
                    botOwner,
                    _ => new ShadowState());

                float now = Time.time;

                if (!state.Primed)
                {
                    state.Primed = true;
                    state.LastPosition = botOwner.Position;
                    state.LastSample = now;
                }

                if (now - state.LastSample >= StallSampleSeconds)
                {
                    float moved = Vector3.Distance(
                        botOwner.Position,
                        state.LastPosition);

                    // 已经站在目标点附近（1.2 m 内）→ 不动是「到位」，不是「卡死」。
                    bool reached =
                        state.HasMoveTarget &&
                        Vector3.Distance(botOwner.Position, state.MoveTarget) <= 1.2f;

                    if (!state.Moving || reached)
                    {
                        // 上一拍模型也没要求移动（站桩/守位），或者已经到点 → 不动正常，
                        // 不能当成「卡住」，否则影子会一直给 Unstick。
                        state.StallSeconds = 0f;
                    }
                    else
                    {
                        state.StallSeconds = moved < StallMoveEpsilon
                            ? state.StallSeconds + (now - state.LastSample)
                            : 0f;
                    }

                    state.LastPosition = botOwner.Position;
                    state.LastSample = now;
                }

                if (now < state.NextLog)
                {
                    return;
                }

                state.NextLog = now + LogInterval;
                DecideAndLog(botOwner, registration, state, now);
            }
            catch (System.Exception ex)
            {
                // 影子日志绝不参与行为，但异常必须留痕（以前空 catch 吃掉了整局）。
                BodyguardDiag.Report(botOwner, registration, "shadow", ex);
            }
        }

        private static void DecideAndLog(
            BotOwner botOwner,
            BodyguardAiRegistration registration,
            ShadowState state,
            float now)
        {
            BodyguardSelfView self = SampleSelf(botOwner, state.StallSeconds);
            BodyguardLeaderView leader = SampleLeader(botOwner, registration);
            BodyguardEnemyView[] enemies = SampleEnemies(
                botOwner,
                registration,
                self,
                ref leader);

            Vector3 formation = BodyguardAiRuntime.GetFormationPosition(registration);
            BodyguardDecisionTrace trace = BodyguardDecisionModel.Decide(
                self,
                leader,
                enemies,
                false,
                leader.Position,
                formation);

            registration.Log?.Invoke(
                "[BodyguardAI] state=shadow " +
                $"profile={botOwner.ProfileId} " +
                $"index={registration.FollowerIndex} " +
                $"intent={trace.Intent} " +
                $"reason={trace.Reason} " +
                $"enemy={trace.EnemyId} " +
                $"urgency={trace.Urgency:F2} " +
                $"leader={leader.Distance:F1} " +
                $"enemies={enemies.Length} " +
                $"stuck={state.StallSeconds:F1} " +
                // 医疗判据的原始输入：下局直接看 hp 与三态，别再从 intent=Heal 反推。
                $"hp={self.HealthRatio:F2} " +
                $"ams={self.StaminaRatio:F2} " +
                $"aid={(self.NeedsFirstAid ? 1 : 0)} " +
                $"surg={(self.NeedsSurgery ? 1 : 0)} " +
                $"stim={(self.CanStim ? 1 : 0)} " +
                $"busy={(self.MedsBusy ? 1 : 0)} " +
                $"{(string.IsNullOrEmpty(trace.Rejects) ? "target=ok" : trace.Rejects)}");

            // 记录这一拍模型是否要求移动：下一拍采样卡滞时据此决定要不要累计。
            state.Moving = IsMovementIntent(trace.Intent);
        }

        internal static BodyguardSelfView SampleSelf(
            BotOwner botOwner,
            float stuckSeconds)
        {
            BodyguardSelfView self = new BodyguardSelfView
            {
                Position = botOwner.Position,
                UnderFire = botOwner.Memory.IsUnderFire,
                InCover = botOwner.Memory.IsInCover,
                StuckSeconds = stuckSeconds,
                HealthRatio = 1f,
                StaminaRatio = 1f,
                HaveBullets = true,
                AmmoRatio = 1f,
            };

            try
            {
                Player player = botOwner.GetPlayer;

                if (player?.HealthController != null)
                {
                    var health = player.HealthController.GetBodyPartHealth(
                        EBodyPart.Common,
                        false);

                    if (health.Maximum > 0f)
                    {
                        self.HealthRatio = Mathf.Clamp01(
                            health.Current / health.Maximum);
                    }
                }

                var stamina = player?.Physical?.Stamina;

                if (stamina != null)
                {
                    self.Exhausted = stamina.Exhausted;
                    self.StaminaRatio = Mathf.Clamp01(stamina.NormalValue);
                }
            }
            catch
            {
                // 采样失败就按满状态算，宁可漏判也别抛。
            }

            try
            {
                var weaponManager = botOwner.WeaponManager;

                if (weaponManager != null)
                {
                    self.HaveBullets = weaponManager.HaveBullets;
                    var reload = weaponManager.Reload;

                    if (reload != null)
                    {
                        self.Reloading = reload.Reloading;
                        self.AmmoRatio = reload.MaxBulletCount > 0
                            ? Mathf.Clamp01(
                                reload.BulletCount / (float)reload.MaxBulletCount)
                            : 0f;
                    }
                }
            }
            catch
            {
                // 同上。
            }

            // 医疗三态：照搬 Miyako 的判据 —— FirstAid.Damaged && HaveSmth2Use、
            // SurgicalKit.Damaged && HaveSmth2Use、Stimulators.HaveSmt。
            try
            {
                var meds = botOwner.Medecine;

                if (meds != null)
                {
                    var firstAid = meds.FirstAid;

                    if (firstAid != null)
                    {
                        self.NeedsFirstAid = firstAid.Damaged && firstAid.HaveSmth2Use;
                    }

                    var surgicalKit = meds.SurgicalKit;

                    if (surgicalKit != null)
                    {
                        self.NeedsSurgery = surgicalKit.Damaged && surgicalKit.HaveSmth2Use;
                    }

                    var stimulators = meds.Stimulators;

                    if (stimulators != null)
                    {
                        self.CanStim = stimulators.HaveSmt &&
                                       Time.time - stimulators.LastUseTime > 5f;
                    }

                    // 只认「正在用」的强信号：BotAbstractMeds.Using 是真正的进行中标志
                    // （set 时还会回 _callback）。CurUsingMeds 只是「挑出来准备用」的那件药，
                    // 平时也非空 —— 用它判 busy 会让医疗三态永远不触发（506/506 拍 busy=1）。
                    self.MedsBusy =
                        (firstAid != null && firstAid.Using) ||
                        (surgicalKit != null && surgicalKit.Using) ||
                        (stimulators != null && stimulators.Using);
                }
            }
            catch
            {
                // 医疗采样失败当作「不需要治」，避免在没药时空转。
            }

            return self;
        }

        internal static BodyguardLeaderView SampleLeader(
            BotOwner botOwner,
            BodyguardAiRegistration registration)
        {
            Player leader = registration.Leader;

            BodyguardLeaderView view = new BodyguardLeaderView
            {
                Position = leader.Transform.position,
                Distance = Vector3.Distance(
                    botOwner.Position,
                    leader.Transform.position),
                HealthRatio = 1f,
            };

            try
            {
                if (leader.HealthController != null)
                {
                    var health = leader.HealthController.GetBodyPartHealth(
                        EBodyPart.Common,
                        false);

                    if (health.Maximum > 0f)
                    {
                        view.HealthRatio = Mathf.Clamp01(
                            health.Current / health.Maximum);
                    }
                }
            }
            catch
            {
                // 同上。
            }

            return view;
        }

        internal static BodyguardEnemyView[] SampleEnemies(
            BotOwner botOwner,
            BodyguardAiRegistration registration,
            BodyguardSelfView self,
            ref BodyguardLeaderView leader)
        {
            var infos = botOwner.EnemiesController?.EnemyInfos;

            if (infos == null)
            {
                return new BodyguardEnemyView[0];
            }

            var list = new List<BodyguardEnemyView>(
                infos.Count < MaxEnemiesPerSample
                    ? infos.Count
                    : MaxEnemiesPerSample);
            float now = Time.time;

            foreach (var pair in infos)
            {
                if (list.Count >= MaxEnemiesPerSample)
                {
                    break;
                }

                EnemyInfo info = pair.Value;

                if (info?.Person == null)
                {
                    continue;
                }

                Vector3 position = info.CurrPosition;

                if (position.sqrMagnitude < 1f)
                {
                    position = info.Person.Position;
                }

                float lastSeenAge = info.PersonalLastSeenTime > 0f
                    ? now - info.PersonalLastSeenTime
                    : float.MaxValue;

                list.Add(new BodyguardEnemyView
                {
                    Id = pair.Key.Id,
                    Position = position,
                    Distance = Vector3.Distance(self.Position, position),
                    DistanceToLeader = Vector3.Distance(leader.Position, position),
                    Visible = info.IsVisible,
                    ClearShot = BodyguardAiRuntime.HasLaneToTarget(botOwner, info),
                    LeaderConfirmed = BodyguardSightBridge.IsConfirmed(
                        botOwner,
                        pair.Key,
                        BodyguardTuning.ConfirmWindowSeconds),
                    CanShootNative = info.CanShoot,
                    LastSeenAge = lastSeenAge,
                    Alive = info.Person.HealthController?.IsAlive == true,
                    Blacklisted = BodyguardSightBridge.IsBlocked(
                        botOwner,
                        pair.Key.Id),
                });
            }

            // 队伍级情报：<c>BotsGroup.Enemies</c> 里有、但我们自己 <c>EnemyInfos</c> 里没有的，
            // 也要进模型视野 —— 队友叫出来的敌人也是敌人。Miyako 靠主人视野喂全队，
            // 我们至少先把「组里已经知道的」用上，别让保镖对共享情报装瞎。
            BotsGroup group = botOwner.BotsGroup;

            if (group?.Enemies != null)
            {
                foreach (var pair in group.Enemies)
                {
                    if (list.Count >= MaxEnemiesPerSample)
                    {
                        break;
                    }

                    IPlayer person = pair.Key;

                    if (person == null || infos.ContainsKey(person))
                    {
                        continue;
                    }

                    if (person.HealthController?.IsAlive != true)
                    {
                        continue;
                    }

                    Vector3 position = person.Position;

                    if (position.sqrMagnitude < 1f)
                    {
                        continue;
                    }

                    bool seen = false;

                    try
                    {
                        seen = !Physics.Linecast(
                            botOwner.Position + Vector3.up * 1.6f,
                            position + Vector3.up * 1.2f,
                            out _,
                            LayersMaskController.HighPolyWithTerrainMask);
                    }
                    catch
                    {
                        // 物理查询在场景切换时可能抛，忽略并当作看不见。
                    }

                    list.Add(new BodyguardEnemyView
                    {
                        Id = person.Id,
                        Position = position,
                        Distance = Vector3.Distance(self.Position, position),
                        DistanceToLeader = Vector3.Distance(leader.Position, position),
                        Visible = seen,
                        ClearShot = seen,
                        LeaderConfirmed = false,
                        CanShootNative = false,
                        LastSeenAge = seen ? 0f : float.MaxValue,
                        Alive = true,
                        Blacklisted = BodyguardSightBridge.IsBlocked(botOwner, person.Id),
                    });
                }
            }

            BodyguardEnemyView[] array = list.ToArray();

            if (array.Length > 0)
            {
                leader.HasEnemyNearby = array[0].DistanceToLeader <=
                                        BodyguardTuning.EnemyNearLeaderDistance;
                leader.InLineOfFire = BodyguardAiRuntime.IsFriendlyFireBlocked(
                    botOwner,
                    registration,
                    array[0].Position,
                    1.1f);
            }

            return array;
        }
    }
}



