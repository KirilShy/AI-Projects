# Robotics

Robots are `Agent`s: the same stack as citizens with a different goal provider.

| File | Role |
|---|---|
| `RobotBrain.cs` | Goal provider per role; battery affordability check; dock lookup |
| `RobotGoals.cs` | `ServiceTaskGoal` (bid on the best open task), `RechargeGoal`, `PatrolGoal` |
| `RobotActions.cs` | `ServiceTaskAction` (claim → travel → work → complete, with delivery pickup/drop-off), `ChargeAction`, `PatrolAction`, battery drain |
| `RobotFactory.cs` | Cleaner, delivery and repair models and their agent definitions |
| `RobotBody.cs` | Status light, brushes, beacon, lid and cargo, telescoping repair mast with sparks |
| `RobotFleet.cs` | Commissions the fleet at the charging docks |

Work comes from `World/Services`: `TaskBoard` (the job market) and `CityServices` (bins, litter,
lamp failures, deliveries, charging docks). Robots never receive orders; they bid. An external
dispatcher can replace the bidding without the robots noticing.

Battery drains per metre travelled (robots move at real speed while the clock runs faster) plus per
hour of on-site work, and recharges per simulated hour at a dock.
