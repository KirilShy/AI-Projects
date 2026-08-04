# Robotics — Phase 4 (the NS Robotics flagship)

Reserved. Robots are `Agent`s with a battery, a task goal provider, and their own actions.

Planned contents:

| File | Role |
|---|---|
| `TaskBoard.cs` | `ISimulationSystem`. Posted → claimed → in-progress → completed/failed/expired |
| `SimulationTask.cs` | Kind, location, priority, payload, claimant, deadline |
| `TaskGoalProvider.cs` | `IGoalProvider` that turns open tasks into scored goals (priority ÷ travel cost, gated on battery) |
| `RobotBattery.cs` | Charge model; drains with distance and work, restored at a `ChargingDock` POI |
| `CleanerBot.cs` | Zone patrol, litter detection, cleaning actions |
| `DeliveryBot.cs` | Multi-leg routing, pickup/handover, rerouting when blocked |
| `Actions/` | `ClaimTaskAction`, `PerformWorkAction`, `DockAndChargeAction`, `HandoverAction` |
| `FaultInjector.cs` | Stuck wheel, blocked path, battery failure — recovery behaviour that is never exercised is not implemented |

## Why the task board rather than assigning jobs directly

Robots **bid on work** instead of being handed a script. A waste bin fills and posts a task; a
delivery request posts a task; whichever robot's cost function wins claims it. That is how a real
fleet-management backend behaves, which means the Phase 5 Python service can replace the local
dispatcher wholesale without the robots noticing.

## Reused from Phase 1, unchanged

`Agent`, `AgentContext`, `NeedSet` (battery is a need), `AgentMemory`, `ActionRunner`,
`MoveToAction`, `UsePlaceAction`, `NavMeshLocomotion`, `UtilityDecisionProvider`,
`RemoteDecisionProvider`. A `CleanerBot` is a composition of existing parts plus its own goals —
if it needs a new base class, something in the architecture has gone wrong.
