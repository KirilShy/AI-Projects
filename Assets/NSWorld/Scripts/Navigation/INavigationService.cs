using UnityEngine;

namespace NSWorld.Navigation
{
    /// <summary>
    /// Spatial queries about where agents can go. Agents ask questions ("can I reach this?",
    /// "what is the nearest walkable point?") rather than driving a specific navigation backend,
    /// so NavMesh can later be joined or replaced by a lane graph or a learned navigator without
    /// touching agent code.
    /// </summary>
    public interface INavigationService
    {
        bool IsReady { get; }

        /// <summary>Snaps an arbitrary world point onto navigable ground.</summary>
        bool TryGetNavigablePoint(Vector3 worldPosition, float maxDistance, out Vector3 result);

        /// <summary>A random navigable point within a radius — used for wandering and spawning.</summary>
        bool TryGetRandomPoint(Vector3 center, float radius, out Vector3 result);

        /// <summary>True when a complete path exists between the two points.</summary>
        bool IsReachable(Vector3 from, Vector3 to);

        /// <summary>Path length in metres, or -1 when unreachable. Used to cost goals and tasks.</summary>
        float EstimatePathLength(Vector3 from, Vector3 to);
    }
}
