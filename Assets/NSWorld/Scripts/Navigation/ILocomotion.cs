using UnityEngine;

namespace NSWorld.Navigation
{
    /// <summary>
    /// How a body moves. Actions express intent ("go here"); the implementation decides whether
    /// that means a NavMeshAgent, a wheeled vehicle following a lane, or a tracked robot chassis.
    /// This is the seam that keeps Phase 3 vehicles and Phase 4 robots from forking the agent code.
    /// </summary>
    public interface ILocomotion
    {
        bool HasDestination { get; }
        Vector3 Destination { get; }
        Vector3 Position { get; }
        Vector3 Velocity { get; }

        /// <summary>Metres remaining along the current path, or 0 when there is no path.</summary>
        float RemainingDistance { get; }

        bool IsAtDestination { get; }

        /// <summary>True while the path is being computed or the target proved unreachable.</summary>
        bool IsPathPending { get; }
        bool IsPathInvalid { get; }

        float MaxSpeed { get; set; }

        /// <summary>Returns false when the destination could not be resolved onto navigable ground.</summary>
        bool SetDestination(Vector3 worldPosition);
        void Stop();
        void Warp(Vector3 worldPosition);
    }

    /// <summary>
    /// Optional visual layer over locomotion. In Phase 1 a placeholder drives a procedural bob;
    /// in Phase 2 the same call drives an Animator blend tree, with no locomotion changes.
    /// </summary>
    public interface ILocomotionAnimator
    {
        void OnLocomotionUpdate(Vector3 velocity, float normalizedSpeed, float deltaTime);
    }
}
