using System;
using System.Collections.Generic;
using NSWorld.Agents;
using NSWorld.World;
using UnityEngine;

namespace NSWorld.Bridge
{
    /// <summary>
    /// What an agent tells an external AI service about its situation.
    ///
    /// Flat and JSON-friendly on purpose: <c>JsonUtility</c> handles it without a serializer
    /// dependency, and the same shape is directly usable as an RL observation vector or as fields
    /// in an LLM prompt. Versioned, because this contract will outlive the current implementation
    /// on both sides of the wire.
    /// </summary>
    [Serializable]
    public sealed class AgentObservation
    {
        public int schemaVersion = 1;

        public string agentId;
        public string agentName;
        public string archetype;
        public string kind;

        public float positionX;
        public float positionY;
        public float positionZ;

        public int day;
        public float hourOfDay;
        public string dayPhase;
        public float ambientLight;

        public string currentGoalId;
        public string currentActionName;

        public NeedObservation[] needs = Array.Empty<NeedObservation>();
        public PlaceObservation[] nearbyPlaces = Array.Empty<PlaceObservation>();
        public string[] availableGoalIds = Array.Empty<string>();
        public int nearbyAgentCount;

        public static AgentObservation Build(AgentContext context, IReadOnlyList<IGoal> candidates)
        {
            Agent agent = context.Agent;
            var observation = new AgentObservation
            {
                agentId = agent.Id.Value.ToString(),
                agentName = agent.DisplayName,
                archetype = context.Definition != null ? context.Definition.archetypeName : "unknown",
                kind = agent.Kind.ToString(),
                positionX = agent.Position.x,
                positionY = agent.Position.y,
                positionZ = agent.Position.z,
                day = context.Now.Day,
                hourOfDay = context.Now.HourOfDay,
                dayPhase = context.Now.Phase.ToString(),
                ambientLight = context.Simulation.World.AmbientLightLevel,
                currentGoalId = agent.CurrentGoal?.Id ?? string.Empty,
                currentActionName = agent.Actions?.Current?.Name ?? string.Empty,
                nearbyAgentCount = context.Get(ProximitySensor.NearbyAgentCountKey, 0)
            };

            IReadOnlyList<NeedType> tracked = context.Needs.Tracked;
            observation.needs = new NeedObservation[tracked.Count];
            for (int i = 0; i < tracked.Count; i++)
                observation.needs[i] = new NeedObservation
                {
                    need = tracked[i].ToString(),
                    value = context.Needs.Get(tracked[i]),
                    urgency = context.Needs.Urgency(tracked[i])
                };

            if (candidates != null)
            {
                observation.availableGoalIds = new string[candidates.Count];
                for (int i = 0; i < candidates.Count; i++)
                    observation.availableGoalIds[i] = candidates[i].Id;
            }

            return observation;
        }
    }

    [Serializable]
    public struct NeedObservation
    {
        public string need;
        public float value;
        public float urgency;
    }

    [Serializable]
    public struct PlaceObservation
    {
        public string placeId;
        public string type;
        public float distance;
        public bool open;
    }

    /// <summary>
    /// What the service sends back. <see cref="rationale"/> is not decoration — with an LLM in the
    /// loop it is the only way to tell a good decision from a lucky one, and it is surfaced directly
    /// in the HUD.
    /// </summary>
    [Serializable]
    public sealed class AgentDecision
    {
        public int schemaVersion = 1;
        public string agentId;
        public string goalId;
        public float confidence = 1f;
        public string rationale = string.Empty;
        /// <summary>Optional service-suggested reconsider delay, in simulated seconds. 0 = default.</summary>
        public float reconsiderInSeconds;
    }

    /// <summary>Batched request/response envelopes — one round trip per group of agents.</summary>
    [Serializable]
    public sealed class DecisionRequestBatch
    {
        public int schemaVersion = 1;
        public float realTimestamp;
        public AgentObservation[] observations = Array.Empty<AgentObservation>();
    }

    [Serializable]
    public sealed class DecisionResponseBatch
    {
        public int schemaVersion = 1;
        public AgentDecision[] decisions = Array.Empty<AgentDecision>();
    }
}
