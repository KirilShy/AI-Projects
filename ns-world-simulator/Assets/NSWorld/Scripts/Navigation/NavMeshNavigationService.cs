using System.Collections.Generic;
using NSWorld.Core;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;

namespace NSWorld.Navigation
{
    /// <summary>
    /// NavMesh-backed implementation of <see cref="INavigationService"/>, and owner of runtime
    /// NavMesh baking. Because the district is generated procedurally at start-up there is no
    /// authored NavMesh to load — the surface is built once the geometry exists.
    /// </summary>
    [AddComponentMenu("NS World/Navigation/NavMesh Navigation Service")]
    public sealed class NavMeshNavigationService : MonoBehaviour, INavigationService, ISimulationSystem
    {
        [Tooltip("Surfaces to bake at runtime. Left empty, every NavMeshSurface in the scene is used.")]
        [SerializeField] List<NavMeshSurface> surfaces = new List<NavMeshSurface>();
        [SerializeField] float defaultSnapDistance = 4f;
        [SerializeField] int randomPointAttempts = 12;

        SimulationContext _context;
        NavMeshPath _scratchPath;

        // Navigation must exist before anything that spawns agents or queries reachability.
        public int InitializationOrder => -100;

        public bool IsReady { get; private set; }

        public void Initialize(SimulationContext context)
        {
            _context = context;
            _scratchPath = new NavMeshPath();
            context.RegisterService<INavigationService>(this);
            context.RegisterService(this);
        }

        public void Shutdown()
        {
            IsReady = false;
            _context = null;
        }

        public void RegisterSurface(NavMeshSurface surface)
        {
            if (surface != null && !surfaces.Contains(surface)) surfaces.Add(surface);
        }

        /// <summary>
        /// Bakes every registered surface. Called by the district generator once geometry is in
        /// place; safe to call again after the world changes (new buildings, closed roads).
        /// </summary>
        public bool Rebuild()
        {
            if (surfaces.Count == 0)
                surfaces.AddRange(FindObjectsByType<NavMeshSurface>(FindObjectsSortMode.None));

            if (surfaces.Count == 0)
            {
                Debug.LogError("[NSWorld] No NavMeshSurface found — agents will not be able to move.");
                Publish(false);
                return false;
            }

            for (int i = 0; i < surfaces.Count; i++)
            {
                if (surfaces[i] == null) continue;
                surfaces[i].BuildNavMesh();
            }

            IsReady = HasAnyNavMesh();
            if (!IsReady)
                Debug.LogError("[NSWorld] NavMesh bake produced no navigable area. " +
                               "Check that walkable geometry exists and is not marked Not Walkable.");
            else
                Debug.Log($"[NSWorld] NavMesh baked across {surfaces.Count} surface(s).");

            Publish(IsReady);
            return IsReady;
        }

        void Publish(bool success)
        {
            if (_context == null) return;
            _context.World.NavigationReady = success;
            _context.Events.Publish(new NavigationReadyEvent(success));
        }

        static bool HasAnyNavMesh()
        {
            NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
            return tri.vertices != null && tri.vertices.Length > 0;
        }

        public bool TryGetNavigablePoint(Vector3 worldPosition, float maxDistance, out Vector3 result)
        {
            if (maxDistance <= 0f) maxDistance = defaultSnapDistance;
            if (NavMesh.SamplePosition(worldPosition, out NavMeshHit hit, maxDistance, NavMesh.AllAreas))
            {
                result = hit.position;
                return true;
            }
            result = worldPosition;
            return false;
        }

        public bool TryGetRandomPoint(Vector3 center, float radius, out Vector3 result)
        {
            for (int i = 0; i < randomPointAttempts; i++)
            {
                Vector2 offset = Random.insideUnitCircle * radius;
                Vector3 candidate = center + new Vector3(offset.x, 0f, offset.y);
                if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, radius * 0.5f + defaultSnapDistance,
                        NavMesh.AllAreas))
                {
                    result = hit.position;
                    return true;
                }
            }
            result = center;
            return false;
        }

        public bool IsReachable(Vector3 from, Vector3 to)
        {
            if (!TryGetNavigablePoint(from, defaultSnapDistance, out Vector3 a)) return false;
            if (!TryGetNavigablePoint(to, defaultSnapDistance, out Vector3 b)) return false;
            return NavMesh.CalculatePath(a, b, NavMesh.AllAreas, _scratchPath) &&
                   _scratchPath.status == NavMeshPathStatus.PathComplete;
        }

        public float EstimatePathLength(Vector3 from, Vector3 to)
        {
            if (!TryGetNavigablePoint(from, defaultSnapDistance, out Vector3 a)) return -1f;
            if (!TryGetNavigablePoint(to, defaultSnapDistance, out Vector3 b)) return -1f;
            if (!NavMesh.CalculatePath(a, b, NavMesh.AllAreas, _scratchPath)) return -1f;
            if (_scratchPath.status != NavMeshPathStatus.PathComplete) return -1f;

            Vector3[] corners = _scratchPath.corners;
            float length = 0f;
            for (int i = 1; i < corners.Length; i++) length += Vector3.Distance(corners[i - 1], corners[i]);
            return length;
        }
    }
}
