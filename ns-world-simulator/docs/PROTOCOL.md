# Unity ↔ Python Protocol (schema v1)

Transport: HTTP POST, JSON, batched. `POST /v1/decide` · `GET /v1/health`.
WebSocket streaming arrives in Phase 5 using the same payloads.

## Request

```json
{
  "schemaVersion": 1,
  "realTimestamp": 42.5,
  "observations": [
    {
      "schemaVersion": 1,
      "agentId": "17",
      "agentName": "Citizen_04",
      "archetype": "Citizen",
      "kind": "Citizen",
      "positionX": -12.4, "positionY": 0.18, "positionZ": 38.9,
      "day": 0, "hourOfDay": 12.75, "dayPhase": "Afternoon", "ambientLight": 0.94,
      "currentGoalId": "schedule:Work:13.5",
      "currentActionName": "UsePlace",
      "needs": [
        { "need": "Energy",  "value": 0.61, "urgency": 0.21 },
        { "need": "Hunger",  "value": 0.28, "urgency": 0.62 }
      ],
      "nearbyPlaces": [],
      "availableGoalIds": [
        "schedule:Sleep:22.5", "schedule:Work:8.5", "schedule:Shop:12.5",
        "need:Hunger", "need:Energy", "wander"
      ],
      "nearbyAgentCount": 3
    }
  ]
}
```

## Response

```json
{
  "schemaVersion": 1,
  "decisions": [
    {
      "schemaVersion": 1,
      "agentId": "17",
      "goalId": "need:Hunger",
      "confidence": 0.88,
      "rationale": "hunger is pressing (urgency 0.62) and a shop is open nearby",
      "reconsiderInSeconds": 0
    }
  ]
}
```

## Rules

| Rule | Why |
|---|---|
| `goalId` **must** appear in that agent's `availableGoalIds` | Unity will not invent a plan for an unknown goal. Off-menu answers are logged and discarded. |
| Omitting an agent from `decisions` is valid | "No opinion" hands the decision to the local utility AI — the right answer when unsure. |
| `confidence < minimumConfidence` (default 0.2) is ignored | Prevents a low-quality model from dragging behaviour below the local baseline. |
| Responses are applied on arrival, never awaited | Unity's frame is never blocked on the network. |
| Answers that arrive more than `decisionLifetimeSeconds` (sim time) after the observation are dropped | The situation they describe has already moved on. |
| Schema mismatch → decline the whole batch | Silent misinterpretation is worse than no decision. |

## Failure behaviour

Unity's `RemoteDecisionService` trips a circuit breaker after N consecutive failures and stops
sending for a cooldown, then retries. During that window every agent runs on local utility AI.
Killing the Python process mid-run is a supported operation, not an outage.

## Goal id vocabulary (v0.1)

| Id | Meaning |
|---|---|
| `schedule:<Activity>:<startHour>` | Follow this entry of the citizen's daily schedule |
| `need:<NeedType>` | Go satisfy this need |
| `wander` | Walk somewhere in the district |
| `task:<TaskKind>:<taskId>` | *(Phase 4)* Claim and perform a task from the board |
| `robot:recharge` | *(Phase 4)* Return to a charging dock |

Ids are stable and are the contract. Renaming one is a breaking change to this protocol.

## Extending

Add fields to the DTOs in `Assets/NSWorld/Scripts/Bridge/BridgeContracts.cs` and to
`python/ns_world_bridge/schemas.py` together, and bump `SCHEMA_VERSION` in both when the change is
not backwards compatible. Additive optional fields do not require a bump — an older peer ignores
what it does not know.
