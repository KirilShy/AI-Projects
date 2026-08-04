# NS World — Python AI Bridge

The external brain for NS World Simulator agents. Unity sends observations; this service replies
with goal choices.

## Run

```bash
python -m venv .venv
.venv\Scripts\Activate.ps1      # macOS/Linux: source .venv/bin/activate
pip install -r requirements.txt
uvicorn ns_world_bridge.server:app --reload --port 8080
```

Check it: <http://127.0.0.1:8080/v1/health> · docs at <http://127.0.0.1:8080/docs>

Then in Unity: tick **Enabled** on the `AI Bridge ▸ RemoteDecisionService`, and enable
`useRemoteDecisions` on the `AgentDefinition` you want driven remotely.

## How it plugs in

```
Unity agent ──observation──▶ /v1/decide ──▶ Policy.decide() ──▶ decision ──▶ Unity agent
     │                                                                            │
     └────────── local utility AI keeps running as the fallback ──────────────────┘
```

The fallback is not a safety net bolted on afterwards — it is the reason this design works. Unity
never waits for this service. Decisions are applied when they arrive, and if they never do, the
agent behaves sensibly anyway. You can kill this process mid-run and watch the simulation carry on.

## Writing a policy

Implement one method:

```python
class MyPolicy:
    name = "my-policy-v1"

    def decide(self, observation: AgentObservation) -> AgentDecision | None:
        if "need:Hunger" in observation.availableGoalIds and observation.need("Hunger") < 0.4:
            return AgentDecision(
                agentId=observation.agentId,
                goalId="need:Hunger",
                confidence=0.9,
                rationale="hungry, and a shop is open",
            )
        return None   # no opinion → Unity's local AI decides
```

Then point `active_policy` at it, or add it to the registry in `set_policy` and switch at runtime
with `POST /v1/policy/my-policy-v1`.

Two rules:

1. **Only return ids from `observation.availableGoalIds`.** Unity rejects anything else — it will
   not invent a plan to satisfy an off-menu answer.
2. **`None` is a valid answer.** Declining is better than guessing; the local AI is competent.

## Roadmap for this service

| Phase | Addition |
|---|---|
| 5 | WebSocket transport, LLM policy with reasoning surfaced in the Unity HUD, telemetry sink |
| 6 | Gymnasium wrapper, batched vectorised envs, training loop, replay recording |
| 7 | Fleet optimisation across robots, scenario injection API |
