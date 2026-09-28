using System.Collections.Generic;
using UnityEngine;

namespace NSWorld.Agents
{
    /// <summary>
    /// The built-in decision maker: score every candidate goal, take the best.
    ///
    /// The one non-obvious part is stickiness. Two goals with near-identical scores will otherwise
    /// swap every time the agent thinks, and the agent visibly dithers in the street. Adding a bonus
    /// to the goal already being pursued means a challenger has to be meaningfully better to win —
    /// the cheapest possible fix, and the reason the citizens read as purposeful rather than
    /// twitchy.
    ///
    /// This provider is always present, including on agents driven by Python: it is the fallback
    /// that keeps the simulation coherent when the remote service is slow, absent, or wrong.
    /// </summary>
    [AddComponentMenu("NS World/Agents/Utility Decision Provider")]
    public sealed class UtilityDecisionProvider : MonoBehaviour, IDecisionProvider
    {
        [Tooltip("Score below which a goal is not worth acting on at all.")]
        [SerializeField] float minimumScore = 0.01f;

        public string Name => "Utility";
        public int Priority => 0;

        public bool TryDecide(AgentContext context, IReadOnlyList<IGoal> candidates, IGoal currentGoal,
            out GoalDecision decision)
        {
            decision = GoalDecision.None;
            if (candidates == null || candidates.Count == 0) return false;

            float stickiness = context.Definition != null ? context.Definition.goalStickiness : 0.15f;

            IGoal best = null;
            float bestScore = minimumScore;
            float bestRawScore = 0f;

            for (int i = 0; i < candidates.Count; i++)
            {
                IGoal goal = candidates[i];
                if (goal == null) continue;

                float raw = goal.Evaluate(context);
                if (raw <= 0f) continue;

                float adjusted = currentGoal != null && goal.Id == currentGoal.Id
                    ? raw + stickiness
                    : raw;

                if (adjusted <= bestScore) continue;
                bestScore = adjusted;
                bestRawScore = raw;
                best = goal;
            }

            if (best == null) return false;

            decision = new GoalDecision(best, bestRawScore,
                $"utility {bestRawScore:0.00}", Name);
            return true;
        }
    }
}
