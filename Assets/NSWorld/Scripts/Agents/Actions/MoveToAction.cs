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
        /// <summary>Simulated seconds of near-zero progress before the move is abandoned.</summary>
        const float StuckTimeoutSeconds = 25f;

        Vector3 _destination;
        float _speed;
        float _arrivalTolerance;
        float _timeout;

        float _stuckTimer;
        Vector3 _lastPosition;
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

        protected override void OnBegin()
        {
            _stuckTimer = 0f;
            _dispatched = false;
            _lastPosition = Context.Position;

            if (Context.Locomotion == null) return;
            Context.Locomotion.MaxSpeed = _speed;
            _dispatched = Context.Locomotion.SetDestination(_destination);
        }

        protected override ActionStatus OnTick(float deltaSeconds)
        {
            var locomotion = Context.Locomotion;
            if (locomotion == null) return ActionStatus.Failure;

            if (!_dispatched)
            {
                // The destination may have been off-mesh at plan time; snap and retry once.
                if (Context.Navigation != null &&
                    Context.Navigation.TryGetNavigablePoint(_destination, 6f, out Vector3 snapped))
                {
                    _destination = snapped;
                    _dispatched = locomotion.SetDestination(_destination);
                }
                if (!_dispatched) return ActionStatus.Failure;
            }

            if (locomotion.IsPathInvalid) return ActionStatus.Failure;

            float planarDistance = Vector3.ProjectOnPlane(
                locomotion.Position - _destination, Vector3.up).magnitude;

            if (planarDistance <= _arrivalTolerance || locomotion.IsAtDestination)
                return ActionStatus.Success;

            // Stuck detection: making no headway for long enough is a failure, not a hang. Failing
            // fast lets the agent replan instead of standing against a wall for the rest of the day.
            if (!locomotion.IsPathPending && deltaSeconds > 0f)
            {
                float observedSpeed = Vector3.Distance(locomotion.Position, _lastPosition) / deltaSeconds;
                _stuckTimer = observedSpeed < 0.15f ? _stuckTimer + deltaSeconds : 0f;
                _lastPosition = locomotion.Position;
                if (_stuckTimer > StuckTimeoutSeconds) return ActionStatus.Failure;
            }

            return ActionStatus.Running;
        }

        protected override void OnEnd(bool interrupted)
        {
            if (interrupted) Context?.Locomotion?.Stop();
        }
    }
}
