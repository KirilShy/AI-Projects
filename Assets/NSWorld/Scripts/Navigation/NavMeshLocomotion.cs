using UnityEngine;
using UnityEngine.AI;

namespace NSWorld.Navigation
{
    /// <summary>
    /// <see cref="ILocomotion"/> over Unity's NavMeshAgent, used by citizens and by robots that
    /// walk or roll on pavement.
    ///
    /// Adds the two things a raw NavMeshAgent lacks for simulation use: a robust arrival test
    /// (Unity's <c>remainingDistance</c> is unreliable while a path is pending) and an animation
    /// hook that does not require the caller to know about Animators.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    [AddComponentMenu("NS World/Navigation/NavMesh Locomotion")]
    public sealed class NavMeshLocomotion : MonoBehaviour, ILocomotion
    {
        [SerializeField] float arrivalTolerance = 0.45f;
        [Tooltip("Snap radius when a requested destination is off the NavMesh.")]
        [SerializeField] float destinationSnapDistance = 4f;

        NavMeshAgent _agent;
        ILocomotionAnimator _animator;
        bool _destinationSet;
        Vector3 _requested;

        public NavMeshAgent Agent => _agent;

        void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _animator = GetComponentInChildren<ILocomotionAnimator>();
            _agent.autoBraking = true;
            _agent.stoppingDistance = arrivalTolerance * 0.5f;
        }

        void Update()
        {
            if (_animator == null) return;
            float normalized = _agent.speed > 0.01f
                ? Mathf.Clamp01(_agent.velocity.magnitude / _agent.speed)
                : 0f;
            _animator.OnLocomotionUpdate(_agent.velocity, normalized, Time.deltaTime);
        }

        public bool HasDestination => _destinationSet && (_agent.hasPath || _agent.pathPending);
        public Vector3 Destination => _destinationSet ? _agent.destination : transform.position;
        public Vector3 Position => transform.position;
        public Vector3 Velocity => _agent.velocity;
        public bool IsPathPending => _agent.pathPending;
        public bool IsPathInvalid => _agent.pathStatus == NavMeshPathStatus.PathInvalid;

        public float RemainingDistance
        {
            get
            {
                if (!_destinationSet || _agent.pathPending) return float.PositiveInfinity;
                return _agent.remainingDistance;
            }
        }

        public bool IsAtDestination
        {
            get
            {
                if (!_destinationSet) return true;
                if (_agent.pathPending) return false;
                // A partial path ends at the edge of the reachable NavMesh, not at the destination:
                // reaching its end is not arriving.
                if (_agent.pathStatus == NavMeshPathStatus.PathPartial &&
                    Vector3.ProjectOnPlane(transform.position - _requested, Vector3.up).magnitude > arrivalTolerance * 2f)
                    return false;
                if (_agent.remainingDistance > arrivalTolerance) return false;
                // remainingDistance can read 0 for a frame before the path exists; require either
                // no path left, or a genuinely stopped agent.
                return !_agent.hasPath || _agent.velocity.sqrMagnitude < 0.02f;
            }
        }

        public float MaxSpeed
        {
            get => _agent.speed;
            set => _agent.speed = Mathf.Max(0.1f, value);
        }

        public bool SetDestination(Vector3 worldPosition)
        {
            if (!_agent.isOnNavMesh) return false;

            Vector3 target = worldPosition;
            if (!NavMesh.SamplePosition(worldPosition, out NavMeshHit hit, destinationSnapDistance,
                    NavMesh.AllAreas))
                return false;

            target = hit.position;
            _requested = target;
            _agent.isStopped = false;
            _destinationSet = _agent.SetDestination(target);
            return _destinationSet;
        }

        public void Stop()
        {
            if (!_agent.isOnNavMesh) return;
            _agent.isStopped = true;
            _agent.ResetPath();
            _destinationSet = false;
        }

        public void Warp(Vector3 worldPosition)
        {
            if (NavMesh.SamplePosition(worldPosition, out NavMeshHit hit, destinationSnapDistance,
                    NavMesh.AllAreas))
                worldPosition = hit.position;

            _agent.Warp(worldPosition);
            _destinationSet = false;
        }
    }
}
