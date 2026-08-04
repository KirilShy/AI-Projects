using System.Collections.Generic;

namespace NSWorld.Agents
{
    /// <summary>
    /// Something an agent might want, able to score itself against the current situation and to
    /// expand into a concrete plan.
    ///
    /// Goals are the vocabulary shared with external AI: an LLM or a policy network can meaningfully
    /// choose "GoToWork" over "SatisfyHunger", which it could not do for a node inside a behaviour
    /// tree. Determinism lives inside <see cref="BuildPlan"/>; intent lives above it.
    /// </summary>
    public interface IGoal
    {
        /// <summary>Stable identifier — this is what crosses the wire to Python. Keep it constant.</summary>
        string Id { get; }

        /// <summary>Human-readable description used by the HUD and by LLM prompts.</summary>
        string Describe(AgentContext context);

        /// <summary>
        /// Utility in [0, ∞); 0 means "not applicable right now". Comparable across goals of the
        /// same agent, so keep scores in roughly 0–1 with urgency allowed to push past it.
        /// </summary>
        float Evaluate(AgentContext context);

        /// <summary>Expands into ordered actions. Returns false when the goal cannot be planned now.</summary>
        bool BuildPlan(AgentContext context, List<AgentAction> plan);
    }

    /// <summary>
    /// Supplies the goals an agent should consider. A citizen's brain supplies schedule and need
    /// goals; a Phase 4 robot supplies task goals from the task board. Multiple providers can
    /// coexist on one agent, which is how a robot gets both "do my job" and "recharge" goals
    /// without either knowing about the other.
    /// </summary>
    public interface IGoalProvider
    {
        void CollectGoals(AgentContext context, List<IGoal> goals);
    }
}
