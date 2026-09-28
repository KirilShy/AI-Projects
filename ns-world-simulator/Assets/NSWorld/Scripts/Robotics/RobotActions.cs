using NSWorld.Agents;
using NSWorld.Core;
using NSWorld.World;
using UnityEngine;

namespace NSWorld.Robotics
{
    /// <summary>
    /// Battery drain, on top of the idle drain in the need config.
    ///
    /// Driving costs charge per metre, not per hour: robots move at real-world speed while the clock
    /// runs many times faster, so a per-hour drain would make the same street cost 60× more battery
    /// at default speed — and more again whenever the operator fast-forwards.
    /// </summary>
    static class RobotPower
    {
        /// <summary>Roughly 1.6 km on a full charge — in line with real pavement delivery robots.</summary>
        public const float DrainPerMetre = 0.0006f;
        /// <summary>Per simulated hour of on-site work (brushes, mast, actuators).</summary>
        public const float WorkDrainPerHour = 0.3f;

        public static void DrainWork(AgentContext context, float deltaSeconds) =>
            context.Needs.Restore(NeedType.Battery,
                -WorkDrainPerHour * deltaSeconds / (float)SimulationTime.SecondsPerHour);

        public static void DrainTravel(AgentContext context, ref Vector3 last)
        {
            Vector3 position = context.Position;
            Vector3 step = position - last;
            step.y = 0f;
            last = position;
            // Ignore warps (arriving at a dock slot, stepping out of a doorway).
            if (step.sqrMagnitude > 25f) return;
            context.Needs.Restore(NeedType.Battery, -step.magnitude * DrainPerMetre);
        }
    }

    /// <summary>
    /// Claim a task, travel to it, do the work, complete it — and for deliveries, carry the parcel on
    /// to the drop-off first. One composite action rather than a plan of several, because the claim
    /// must be released if the robot is pulled away at any point (to recharge, say), and
    /// <see cref="AgentAction.End"/> is the one hook guaranteed to run on interruption.
    /// </summary>
    public sealed class ServiceTaskAction : AgentAction
    {
        enum Phase { ToSite, Working, ToDropoff, Unloading }

        readonly MoveToAction _move = new MoveToAction();

        SimulationTask _task;
        TaskBoard _board;
        RobotBody _body;
        float _speed;
        Phase _phase;
        float _phaseSeconds;
        bool _claimed;
        bool _completed;
        Vector3 _odometer;

        public SimulationTask Task => _task;
        public string FailureReason { get; private set; }
        public override string Name => _task == null ? "Service" : _phase switch
        {
            Phase.ToSite => _task.Kind == TaskKind.Deliver ? "driving to pickup" : "travelling to job",
            Phase.Working => _task.Kind switch
            {
                TaskKind.CleanLitter => "sweeping up litter",
                TaskKind.EmptyBin => "emptying bin",
                TaskKind.RepairStreetLight => "repairing lamp",
                _ => "loading parcel"
            },
            Phase.ToDropoff => "delivering parcel",
            _ => "handing over parcel"
        };

        public ServiceTaskAction Configure(SimulationTask task, TaskBoard board, RobotBody body, float speed)
        {
            _task = task;
            _board = board;
            _body = body;
            _speed = speed;
            return this;
        }

        protected override void OnBegin()
        {
            _completed = false;
            _odometer = Context.Position;
            _claimed = _board != null && _board.TryClaim(_task, Context.Agent.Id, Context.Agent.DisplayName);
            if (!_claimed) return;
            StartMove(_task.Location, Phase.ToSite);
        }

        void StartMove(Vector3 destination, Phase phase)
        {
            _phase = phase;
            _phaseSeconds = 0f;
            _move.Configure(destination, _speed, arrivalTolerance: 1.6f, timeoutSeconds: 4f * 3600f);
            _move.Begin(Context);
            _body?.SetStatus(RobotStatus.Moving);
        }

        protected override ActionStatus OnTick(float deltaSeconds)
        {
            if (!_claimed) return Fail("claim lost");
            if (_task.State == TaskState.Cancelled) return Fail("task cancelled");

            switch (_phase)
            {
                case Phase.ToSite:
                case Phase.ToDropoff:
                {
                    RobotPower.DrainTravel(Context, ref _odometer);
                    ActionStatus status = _move.Tick(deltaSeconds);
                    if (status == ActionStatus.Failure)
                        return Fail($"move failed ({_move.FailureReason}) after {_move.Elapsed:0}s");
                    if (status != ActionStatus.Success) return ActionStatus.Running;

                    _move.End(false);
                    FaceTowards(_phase == Phase.ToSite ? _task.Location : _task.Destination);
                    BeginWork(_phase == Phase.ToSite ? Phase.Working : Phase.Unloading);
                    return ActionStatus.Running;
                }

                case Phase.Working:
                    RobotPower.DrainWork(Context, deltaSeconds);
                    _phaseSeconds += deltaSeconds;
                    if (_phaseSeconds < _task.WorkSeconds) return ActionStatus.Running;

                    _body?.SetWorking(false);
                    if (_task.Kind == TaskKind.Deliver)
                    {
                        _body?.SetLidOpen(false);
                        _body?.SetCargo(true);
                        StartMove(_task.Destination, Phase.ToDropoff);
                        return ActionStatus.Running;
                    }
                    return Finish();

                default: // Unloading
                    _phaseSeconds += deltaSeconds;
                    if (_phaseSeconds < _task.WorkSeconds) return ActionStatus.Running;
                    _body?.SetCargo(false);
                    _body?.SetLidOpen(false);
                    return Finish();
            }
        }

        ActionStatus Fail(string reason)
        {
            FailureReason = reason;
            return ActionStatus.Failure;
        }

        void BeginWork(Phase phase)
        {
            _phase = phase;
            _phaseSeconds = 0f;
            _body?.SetStatus(RobotStatus.Working);
            if (_task.Kind == TaskKind.Deliver) _body?.SetLidOpen(true);
            else _body?.SetWorking(true, useMast: _task.Kind == TaskKind.RepairStreetLight);
        }

        ActionStatus Finish()
        {
            _completed = true;
            _board.Complete(_task, Context.Agent.Id);
            Context.Memory.Remember($"completed:{_task.Kind}", Context.Agent.Id, _task.Location, Context.Now);
            return ActionStatus.Success;
        }

        void FaceTowards(Vector3 point)
        {
            Vector3 direction = point - Context.Agent.transform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude > 0.01f)
                Context.Agent.transform.rotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
        }

        protected override void OnEnd(bool interrupted)
        {
            if (_move.Status == ActionStatus.Running) _move.End(interrupted);
            // The dispatcher's reason explains this job only; do not let it outlive it in the HUD.
            Context.Clear(LlmDispatcher.ReasonKey);
            _body?.SetWorking(false);
            _body?.SetLidOpen(false);
            if (!_completed)
            {
                _body?.SetCargo(false);
                if (_claimed) _board?.Release(_task, Context.Agent.Id);
                // Failed on its own (unreachable, blocked, stuck) rather than pre-empted: remember it,
                // so the next bid goes to a job this robot can actually do.
                if (!interrupted && _task != null)
                {
                    // Low confidence: memory decay forgets it after about an hour, then it may retry.
                    Context.Memory.Remember(ServiceTaskGoal.FailedKey(_task), Context.Agent.Id, _task.Location,
                        Context.Now, confidence: 0.3f);
                    Debug.Log($"[NSWorld] {Context.Agent.DisplayName} gave up task #{_task.Id}: {FailureReason}");
                }
            }
            _body?.SetStatus(RobotStatus.Idle);
        }
    }

    /// <summary>Go to a charging dock, take a pad, and charge until full.</summary>
    public sealed class ChargeAction : AgentAction
    {
        static readonly Vector3[] PadOffsets =
        {
            new Vector3(-0.95f, 0f, 0f), new Vector3(0.95f, 0f, 0f), new Vector3(0f, 0f, -0.95f)
        };

        readonly MoveToAction _move = new MoveToAction();

        PointOfInterest _dock;
        RobotBody _body;
        float _speed;
        bool _arrived;
        bool _occupied;
        Vector3 _odometer;

        public override string Name => _arrived ? "charging" : "heading to dock";
        protected override float TimeoutSeconds => 8f * 3600f;

        public ChargeAction Configure(PointOfInterest dock, RobotBody body, float speed)
        {
            _dock = dock;
            _body = body;
            _speed = speed;
            return this;
        }

        protected override void OnBegin()
        {
            _arrived = false;
            _occupied = false;
            _odometer = Context.Position;
            _move.Configure(_dock.EntrancePosition, _speed, arrivalTolerance: 1.4f, timeoutSeconds: 4f * 3600f);
            _move.Begin(Context);
            _body?.SetStatus(Context.Needs.IsUrgent(NeedType.Battery) ? RobotStatus.LowBattery : RobotStatus.Moving);
        }

        protected override ActionStatus OnTick(float deltaSeconds)
        {
            if (_dock == null) return ActionStatus.Failure;

            if (!_arrived)
            {
                RobotPower.DrainTravel(Context, ref _odometer);
                ActionStatus status = _move.Tick(deltaSeconds);
                if (status == ActionStatus.Failure) return ActionStatus.Failure;
                if (status != ActionStatus.Success) return ActionStatus.Running;

                _move.End(false);
                _arrived = true;
                _occupied = _dock.TryOccupy();
                if (!_occupied) return ActionStatus.Failure; // every pad taken — pick another dock

                // Each robot on a dock parks on its own pad position rather than inside another.
                Vector3 slot = _dock.EntrancePosition + PadOffsets[(_dock.Occupancy - 1) % PadOffsets.Length];
                Context.Locomotion?.Warp(slot);
                _body?.SetStatus(RobotStatus.Charging);
            }

            float rate = _dock.GetRestoreRate(NeedType.Battery);
            Context.Needs.Restore(NeedType.Battery, rate * deltaSeconds / (float)SimulationTime.SecondsPerHour);
            return Context.Needs.Get(NeedType.Battery) >= 0.98f ? ActionStatus.Success : ActionStatus.Running;
        }

        protected override void OnEnd(bool interrupted)
        {
            if (_move.Status == ActionStatus.Running) _move.End(interrupted);
            if (_occupied) _dock.Release();
            _occupied = false;
            _body?.SetStatus(RobotStatus.Idle);
        }
    }

    /// <summary>An idle loop: roll to a nearby point, pause, as a real fleet parks between jobs.</summary>
    public sealed class PatrolAction : AgentAction
    {
        readonly MoveToAction _move = new MoveToAction();
        Vector3 _destination;
        RobotBody _body;
        float _speed;
        float _pause;
        bool _arrived;
        Vector3 _odometer;

        public override string Name => _arrived ? "standing by" : "patrolling";

        public PatrolAction Configure(Vector3 destination, RobotBody body, float speed, float pauseSeconds)
        {
            _destination = destination;
            _body = body;
            _speed = speed;
            _pause = pauseSeconds;
            return this;
        }

        protected override void OnBegin()
        {
            _arrived = false;
            _odometer = Context.Position;
            _move.Configure(_destination, _speed, arrivalTolerance: 1.5f, timeoutSeconds: 2f * 3600f);
            _move.Begin(Context);
            _body?.SetStatus(RobotStatus.Moving);
        }

        protected override ActionStatus OnTick(float deltaSeconds)
        {
            if (!_arrived)
            {
                RobotPower.DrainTravel(Context, ref _odometer);
                ActionStatus status = _move.Tick(deltaSeconds);
                if (status == ActionStatus.Failure) return ActionStatus.Failure;
                if (status != ActionStatus.Success) return ActionStatus.Running;
                _move.End(false);
                _arrived = true;
                _body?.SetStatus(RobotStatus.Idle);
                _pause += ElapsedSeconds;
            }
            return ElapsedSeconds >= _pause ? ActionStatus.Success : ActionStatus.Running;
        }

        protected override void OnEnd(bool interrupted)
        {
            if (_move.Status == ActionStatus.Running) _move.End(interrupted);
            _body?.SetStatus(RobotStatus.Idle);
        }
    }
}
