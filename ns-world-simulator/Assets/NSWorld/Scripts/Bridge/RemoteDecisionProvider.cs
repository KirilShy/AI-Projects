using System.Collections.Generic;
using NSWorld.Agents;
using NSWorld.Core;
using UnityEngine;

namespace NSWorld.Bridge
{
    /// <summary>
    /// Lets an external AI service choose an agent's goal, through exactly the same
    /// <see cref="IDecisionProvider"/> interface the local utility AI implements.
    ///
    /// The design is fire-and-forget on purpose. The provider publishes an observation and answers
    /// with the decision that arrived *previously* — it never waits. A decision that names an
    /// unknown or currently unavailable goal is discarded rather than forced, so a confused model
    /// cannot put the simulation into an impossible state; it just loses that turn to the local
    /// fallback.
    ///
    /// Attach alongside <see cref="UtilityDecisionProvider"/>. Higher priority means this is asked
    /// first and the utility provider catches everything it declines.
    /// </summary>
    [AddComponentMenu("NS World/Bridge/Remote Decision Provider")]
    public sealed class RemoteDecisionProvider : MonoBehaviour, IDecisionProvider
    {
        [Tooltip("Simulated seconds a remote decision stays valid before it is treated as stale.")]
        [SerializeField] float decisionLifetimeSeconds = 120f;
        [Tooltip("Ignore decisions the service is not confident about.")]
        [Range(0f, 1f)] [SerializeField] float minimumConfidence = 0.2f;

        RemoteDecisionService _service;
        bool _resolved;
        double _nextSubmitTime = double.NegativeInfinity;
        double _lastSubmitTime = double.NegativeInfinity;

        public string Name => "Remote";
        public int Priority => 100;

        public bool TryDecide(AgentContext context, IReadOnlyList<IGoal> candidates, IGoal currentGoal,
            out GoalDecision decision)
        {
            decision = GoalDecision.None;

            if (!Resolve(context)) return false;
            if (context.Definition == null || !context.Definition.useRemoteDecisions) return false;
            if (!_service.IsAvailable) return false;

            SubmitIfDue(context, candidates);

            string agentId = context.Agent.Id.Value.ToString();
            if (!_service.TryConsumeDecision(agentId, out AgentDecision remote)) return false;
            if (remote.confidence < minimumConfidence) return false;

            SimulationTime now = context.Now;
            // The answer spent so long in flight that the situation it described has moved on.
            if (now.TotalSeconds - _lastSubmitTime > decisionLifetimeSeconds) return false;

            IGoal chosen = FindGoal(candidates, remote.goalId);
            if (chosen == null)
            {
                Debug.LogWarning($"[NSWorld] Remote AI chose unknown goal '{remote.goalId}' for " +
                                 $"{context.Agent.DisplayName}; using local decision instead.");
                return false;
            }

            decision = new GoalDecision(chosen, remote.confidence,
                string.IsNullOrEmpty(remote.rationale) ? "remote decision" : remote.rationale, Name);
            return true;
        }

        void SubmitIfDue(AgentContext context, IReadOnlyList<IGoal> candidates)
        {
            double now = context.Now.TotalSeconds;
            if (now < _nextSubmitTime) return;

            _lastSubmitTime = now;
            _nextSubmitTime = now + context.Definition.remoteObservationIntervalSeconds;
            _service.Submit(AgentObservation.Build(context, candidates));
        }

        static IGoal FindGoal(IReadOnlyList<IGoal> candidates, string goalId)
        {
            if (string.IsNullOrEmpty(goalId) || candidates == null) return null;
            for (int i = 0; i < candidates.Count; i++)
                if (candidates[i] != null && candidates[i].Id == goalId) return candidates[i];
            return null;
        }

        bool Resolve(AgentContext context)
        {
            if (_resolved) return _service != null;
            _resolved = true;
            context.Simulation.TryGetService(out _service);
            return _service != null;
        }
    }
}
