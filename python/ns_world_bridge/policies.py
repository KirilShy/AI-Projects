"""Decision policies.

A policy answers one question: given what an agent can see and the goals available to it, which
goal should it pursue? Everything here — heuristics today, a trained network or an LLM later —
implements the same :class:`Policy` protocol, which is why swapping one for another never touches
the transport layer or Unity.

Two rules the simulation relies on, and which any policy you add must honour:

* **Only ever return a goal id from** ``observation.availableGoalIds``. Unity discards anything
  else and falls back to its local AI, so an off-menu answer is a silently wasted round trip.
* **Returning ``None`` is legitimate.** "No opinion" hands the decision back to the local utility
  AI, which is the correct answer whenever the policy is unsure — far better than a confident
  guess.
"""

from __future__ import annotations

import random
from typing import Optional, Protocol

from .schemas import AgentDecision, AgentObservation


class Policy(Protocol):
    name: str

    def decide(self, observation: AgentObservation) -> Optional[AgentDecision]:
        ...


def _pick(observation: AgentObservation, *preferred_prefixes: str) -> Optional[str]:
    """First available goal whose id starts with one of the given prefixes."""
    for prefix in preferred_prefixes:
        for goal_id in observation.availableGoalIds:
            if goal_id.startswith(prefix):
                return goal_id
    return None


class HeuristicPolicy:
    """A deliberately simple reference policy.

    It exists to prove the loop end to end and to give a baseline that a learned policy has to
    beat. The logic is intentionally not clever: needs above a threshold win, otherwise follow the
    schedule, otherwise wander.
    """

    name = "heuristic-v1"

    URGENCY_THRESHOLD = 0.35

    def decide(self, observation: AgentObservation) -> Optional[AgentDecision]:
        if not observation.availableGoalIds:
            return None

        # 1. A pressing need outranks everything.
        worst_need, worst_urgency = None, 0.0
        for entry in observation.needs:
            if entry.urgency > worst_urgency:
                worst_need, worst_urgency = entry.need, entry.urgency

        if worst_need and worst_urgency >= self.URGENCY_THRESHOLD:
            goal_id = _pick(observation, f"need:{worst_need}")
            if goal_id:
                return AgentDecision(
                    agentId=observation.agentId,
                    goalId=goal_id,
                    confidence=min(1.0, 0.55 + worst_urgency),
                    rationale=f"{worst_need.lower()} is pressing (urgency {worst_urgency:.2f})",
                )

        # 2. Otherwise honour the schedule.
        goal_id = _pick(observation, "schedule:")
        if goal_id:
            return AgentDecision(
                agentId=observation.agentId,
                goalId=goal_id,
                confidence=0.7,
                rationale=f"scheduled activity at {observation.hourOfDay:.1f}h",
            )

        # 3. Otherwise keep moving.
        goal_id = _pick(observation, "wander")
        if goal_id:
            return AgentDecision(
                agentId=observation.agentId,
                goalId=goal_id,
                confidence=0.3,
                rationale="nothing pressing; exploring the district",
            )

        return None


class RandomPolicy:
    """Control condition. Any policy worth deploying must beat this on your chosen metric."""

    name = "random-v1"

    def __init__(self, seed: int = 0) -> None:
        self._random = random.Random(seed)

    def decide(self, observation: AgentObservation) -> Optional[AgentDecision]:
        if not observation.availableGoalIds:
            return None
        return AgentDecision(
            agentId=observation.agentId,
            goalId=self._random.choice(observation.availableGoalIds),
            confidence=0.25,
            rationale="random baseline",
        )


# Phase 5 lands here: an LLMPolicy that renders the observation into a prompt, constrains the
# response to availableGoalIds, and returns the model's own reasoning as the rationale — which
# then shows up in the Unity HUD when you click that agent.
