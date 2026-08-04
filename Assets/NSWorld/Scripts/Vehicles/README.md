# Vehicles — Phase 3

Reserved. Vehicles are `Agent`s like everything else; what differs is how they move and how they
navigate.

Planned contents:

| File | Role |
|---|---|
| `LaneGraph.cs` | Directed lane segments with speed limits, connections and signal bindings, built from `DistrictLayout.Roads` (already emitted by the generator) |
| `LaneFollowLocomotion.cs` | `ILocomotion` implementation that follows lanes rather than a NavMesh |
| `VehicleGoals.cs` | `DriveToGoal`, `ParkGoal`, `YieldGoal` |
| `CarFollowingModel.cs` | IDM-style longitudinal control: gap, desired speed, comfortable deceleration |
| `LaneChangeController.cs` | Gap acceptance and merging |
| `VehicleFactory.cs` | Runtime assembly, mirroring `CitizenFactory` |

Everything above the `ILocomotion` boundary — sensors, goals, decisions, actions, the Python
bridge — is reused unchanged. That is the payoff for putting the interface in Phase 1 rather than
discovering the need for it here.
