using UnityEngine;

namespace NSWorld.Core
{
    // Event payloads are structs: no allocation on publish, and no risk of a subscriber mutating
    // shared state through the payload. Every future subsystem (tasks, traffic, telemetry) adds its
    // events here rather than inventing a private notification mechanism.

    public readonly struct HourElapsedEvent : ISimulationEvent
    {
        public readonly SimulationTime Time;
        public HourElapsedEvent(SimulationTime time) => Time = time;
    }

    public readonly struct DayElapsedEvent : ISimulationEvent
    {
        public readonly int Day;
        public DayElapsedEvent(int day) => Day = day;
    }

    public readonly struct EntityRegisteredEvent : ISimulationEvent
    {
        public readonly EntityId Id;
        public readonly EntityKind Kind;
        public EntityRegisteredEvent(EntityId id, EntityKind kind) { Id = id; Kind = kind; }
    }

    public readonly struct EntityUnregisteredEvent : ISimulationEvent
    {
        public readonly EntityId Id;
        public readonly EntityKind Kind;
        public EntityUnregisteredEvent(EntityId id, EntityKind kind) { Id = id; Kind = kind; }
    }

    public readonly struct AgentGoalChangedEvent : ISimulationEvent
    {
        public readonly EntityId Agent;
        public readonly string PreviousGoalId;
        public readonly string GoalId;
        public readonly string Rationale;

        public AgentGoalChangedEvent(EntityId agent, string previousGoalId, string goalId, string rationale)
        {
            Agent = agent;
            PreviousGoalId = previousGoalId;
            GoalId = goalId;
            Rationale = rationale;
        }
    }

    public readonly struct AgentActionCompletedEvent : ISimulationEvent
    {
        public readonly EntityId Agent;
        public readonly string ActionName;
        public readonly bool Success;

        public AgentActionCompletedEvent(EntityId agent, string actionName, bool success)
        {
            Agent = agent;
            ActionName = actionName;
            Success = success;
        }
    }

    public readonly struct DistrictGeneratedEvent : ISimulationEvent
    {
        public readonly Bounds Bounds;
        public readonly int BuildingCount;
        public readonly int PointOfInterestCount;

        public DistrictGeneratedEvent(Bounds bounds, int buildingCount, int pointOfInterestCount)
        {
            Bounds = bounds;
            BuildingCount = buildingCount;
            PointOfInterestCount = pointOfInterestCount;
        }
    }

    public readonly struct NavigationReadyEvent : ISimulationEvent
    {
        public readonly bool Success;
        public NavigationReadyEvent(bool success) => Success = success;
    }
}
