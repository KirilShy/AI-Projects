using System.Collections.Generic;

namespace NSWorld.Agents
{
    /// <summary>The outcome of a decision, including why — which matters as much as what.</summary>
    public readonly struct GoalDecision
    {
        public readonly IGoal Goal;
        public readonly float Score;
        public readonly string Rationale;
        public readonly string Source;

        public GoalDecision(IGoal goal, float score, string rationale, string source)
        {
            Goal = goal;
            Score = score;
            Rationale = rationale;
            Source = source;
        }

        public bool HasGoal => Goal != null;
        public static GoalDecision None => default;
    }

    /// <summary>
    /// Chooses what an agent should pursue next.
    ///
    /// This is *the* extension seam of the project. The built-in implementation is utility scoring;
    /// a Python service, a trained policy or an LLM implements the same single method. Because the
    /// candidate goals are supplied by the agent and the return value is one of them, a remote
    /// provider cannot make an agent do something it has no plan for — the AI chooses intent, the
    /// simulation stays in control of what is possible.
    /// </summary>
    public interface IDecisionProvider
    {
        string Name { get; }

        /// <summary>Higher wins when an agent has several providers. Remote providers sit above local.</summary>
        int Priority { get; }

        /// <summary>False means "no opinion right now" — the next provider down is consulted.</summary>
        bool TryDecide(AgentContext context, IReadOnlyList<IGoal> candidates, IGoal currentGoal,
            out GoalDecision decision);
    }
}
