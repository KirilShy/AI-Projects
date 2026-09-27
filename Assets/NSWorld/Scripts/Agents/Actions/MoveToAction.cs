using UnityEngine;

namespace NSWorld.Agents
{
    /// <summary>
    /// Walks to a world position. Handles the awkward realities of NavMesh movement: paths that are
    /// still being computed, destinations that turn out to be unreachable, and agents that get
    /// wedged against geometry.
    ///
    /// Every navigating behaviour in the project routes through this one action, so a fix here
    /// (crowd avoidance, stuck recovery, kerb handling) benefits citizens, robots and vehicles at
    /// once rather than being reimplemented per agent type.
    /// </summary>
    public sealed class MoveToAction : AgentAction
    {
        /// <summary>
        /// Real seconds of near-zero progress before the move is abandoned. Real, not simulated:
        /// bodies move at real-world speed while the clock runs far faster, so measured per simulated
        /// second every walker looks stationary and was declared stuck within half a second.
        /// </summary>
        const float StuckTimeoutRealSeconds = 6f;
        const float StuckSampleRealSeconds = 0.5f;

        Vector3 _destination;
        float _speed;
        float _arrivalTolerance;
        float _timeout;

        float _stuckTimer;
        Vector3 _lastPosition;
        float _lastSampleTime;
        bool _dispatched;

        public override string Name => "MoveTo";
        protected override float TimeoutSeconds => _timeout;

        /// <summary>Reconfigures and reuses the instance — plans are rebuilt often, so avoid garbage.</summary>
        public MoveToAction Configure(Vector3 destination, float speed, float arrivalTolerance = 1.2f,
            float timeoutSeconds = 900f)
        {
            _destination = destination;
            _speed = speed;
            _arrivalTolerance = arrivalTolerance;
            _timeout = timeoutSeconds;
            return this;
        }

        public Vector3 Destination => _destination;
        public float Elapsed => ElapsedSeconds;
        /// <summary>Why the last run failed — for logs and the HUD.</summary>
        public string FailureReason { get; private set; }

        protected override void OnBegin()
        {
            _stuckTimer = 0f;
            _lastSampleTime = Time.time;
            _dispatched = false;
            _lastPosition = Context.Position;

            if (Context.Locomotion == null) return;
            Context.Locomotion.MaxSpeed = _speed;
            _dispatched = Context.Locomotion.SetDestination(_destination);
        }

        protected override ActionStatus OnTick(float deltaSeconds)
        {
            var locomotion = Context.Locomotion;
            if (locomotion == null) return Fail("no locomotion");

            if (!_dispatched)
            {
                // The destination may have been off-mesh at plan time; snap and retry once.
                if (Context.Navigation != null &&
                    Context.Navigation.TryGetNavigablePoint(_destination, 6f, out Vector3 snapped))
                {
                    _destination = snapped;
                    _dispatched = locomotion.SetDestination(_destination);
                }
                if (!_dispatched) return Fail("destination not on NavMesh");
            }

            if (locomotion.IsPathInvalid) return Fail("no path");

            float planarDistance = Vector3.ProjectOnPlane(
                locomotion.Position - _destination, Vector3.up).magnitude;

            if (planarDistance <= _arrivalTolerance || locomotion.IsAtDestination)
                return ActionStatus.Success;

            // Stuck detection: making no headway for long enough is a failure, not a hang. Failing
            // fast lets the agent replan instead of standing against a wall for the rest of the day.
            if (deltaSeconds <= 0f || locomotion.IsPathPending)
            {
                // Paused or still pathing: do not count this time against progress.
                _lastSampleTime = Time.time;
                _lastPosition = locomotion.Position;
            }
            else if (Time.time - _lastSampleTime >= StuckSampleRealSeconds)
            {
                float realElapsed = Time.time - _lastSampleTime;
                float observedSpeed = Vector3.Distance(locomotion.Position, _lastPosition) / realElapsed;
                _stuckTimer = observedSpeed < 0.15f ? _stuckTimer + realElapsed : 0f;
                _lastPosition = locomotion.Position;
                _lastSampleTime = Time.time;
                if (_stuckTimer > StuckTimeoutRealSeconds) return Fail("stuck");
            }

            return ActionStatus.Running;
        }

        protected override void OnEnd(bool interrupted)
        {
            if (interrupted) Context?.Locomotion?.Stop();
        }

        ActionStatus Fail(string reason)
        {
            FailureReason = reason;
            return ActionStatus.Failure;
        }
    }
}
