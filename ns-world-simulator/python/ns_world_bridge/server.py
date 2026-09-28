"""FastAPI service that decides what NS World agents should do.

Run it:

    uvicorn ns_world_bridge.server:app --reload --port 8080

Then enable ``RemoteDecisionService`` on the ``AI Bridge`` object in the Unity scene, and turn on
``useRemoteDecisions`` in whichever ``AgentDefinition`` should defer to it.

Design note: this service is **stateless per request and non-authoritative**. Unity owns the world;
this only expresses preferences about it. That is what allows it to be restarted, redeployed or
killed outright mid-run without the simulation noticing anything worse than a dip in decision
quality.
"""

from __future__ import annotations

import logging
import time

from fastapi import FastAPI

from .policies import HeuristicPolicy, Policy
from .schemas import (
    SCHEMA_VERSION,
    DecisionRequestBatch,
    DecisionResponseBatch,
)

logger = logging.getLogger("ns_world_bridge")

app = FastAPI(
    title="NS World Simulator — AI Bridge",
    version="0.1.0",
    summary="Goal selection for simulated citizens, robots and vehicles.",
)

# Swap this for RandomPolicy, an RL policy, or an LLM policy — nothing else changes.
active_policy: Policy = HeuristicPolicy()

_stats = {"batches": 0, "observations": 0, "decisions": 0, "declined": 0}


@app.get("/v1/health")
def health() -> dict:
    return {
        "status": "ok",
        "schemaVersion": SCHEMA_VERSION,
        "policy": active_policy.name,
        "stats": dict(_stats),
    }


@app.post("/v1/decide", response_model=DecisionResponseBatch)
def decide(batch: DecisionRequestBatch) -> DecisionResponseBatch:
    started = time.perf_counter()

    if batch.schemaVersion != SCHEMA_VERSION:
        # Declining is the safe answer: Unity falls back to local AI rather than acting on a
        # contract neither side agrees about.
        logger.warning(
            "Rejecting batch with schema version %s (expected %s)",
            batch.schemaVersion,
            SCHEMA_VERSION,
        )
        return DecisionResponseBatch(decisions=[])

    decisions = []
    for observation in batch.observations:
        try:
            decision = active_policy.decide(observation)
        except Exception:  # a broken policy must not take the whole batch down
            logger.exception("Policy failed for agent %s", observation.agentId)
            decision = None

        if decision is None:
            _stats["declined"] += 1
            continue

        if decision.goalId not in observation.availableGoalIds:
            logger.warning(
                "Policy %s chose unavailable goal %r for agent %s; dropping",
                active_policy.name,
                decision.goalId,
                observation.agentId,
            )
            _stats["declined"] += 1
            continue

        decisions.append(decision)

    _stats["batches"] += 1
    _stats["observations"] += len(batch.observations)
    _stats["decisions"] += len(decisions)

    elapsed_ms = (time.perf_counter() - started) * 1000.0
    logger.debug(
        "Decided %d/%d in %.2f ms", len(decisions), len(batch.observations), elapsed_ms
    )

    return DecisionResponseBatch(decisions=decisions)


@app.post("/v1/policy/{name}")
def set_policy(name: str) -> dict:
    """Hot-swap the policy without restarting — useful while iterating during a long run."""
    global active_policy

    from .policies import RandomPolicy

    registry = {"heuristic-v1": HeuristicPolicy, "random-v1": RandomPolicy}
    factory = registry.get(name)
    if factory is None:
        return {"status": "unknown policy", "available": sorted(registry)}

    active_policy = factory()
    return {"status": "ok", "policy": active_policy.name}
