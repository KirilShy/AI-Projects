# Vehicles

Road traffic on a lane graph derived from `DistrictLayout` — the same source the visible roads are
built from.

| File | Role |
|---|---|
| `LaneGraph.cs` | Right-hand lanes both ways on every street, stop lines before the crossings, curved junction paths |
| `Vehicle.cs` | Intelligent Driver Model; a leader, a red light and a pedestrian are all obstacles to the same equation |
| `TrafficSystem.cs` | Spawns the fleet, routes (no U-turns), answers leader / pedestrian / room / oncoming queries |
| `VehicleFactory.cs` | Sedans, hatchbacks, SUVs, taxis, vans, buses and trucks with brake and head lights |

Vehicles move at real-world speed, not at the accelerated simulation clock, and signal controllers
run on the same real-time base so their phases match the traffic.
