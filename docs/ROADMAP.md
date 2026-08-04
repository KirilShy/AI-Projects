# NS World Simulator — Development Roadmap

Each phase ends in something runnable and demonstrable. No phase depends on a future phase's code
existing, but every phase's interfaces are designed with the next two in mind.

---

## ✅ Phase 1 — Foundation & first life *(delivered in v0.1)*

**Goal:** a believable city block with one walking citizen, on top of the *real* architecture.

- [x] Unity 6 + URP project layout, assembly definitions, package manifest
- [x] `SimulationClock`, `SimulationTime`, `TickScheduler` (LOD ticking), `EventBus`, `WorldState`
- [x] `SimulationBootstrap` composition root + `ISimulationSystem` lifecycle
- [x] Procedural district generator: roads, sidewalks, crosswalks, futuristic buildings, park,
      plaza, street lights, traffic signal posts — **no external art required**
- [x] Runtime NavMesh bake; roads non-walkable, crosswalks carved
- [x] `INavigationService` / `ILocomotion` abstractions over NavMesh
- [x] Agent framework: context, memory, needs, sensors, goals, decision provider, action runner
- [x] Citizen archetype with daily schedule (sleep → work → shop → leisure → home)
- [x] Day/night cycle driving sun, ambient, fog; street lights auto-toggle at dusk
- [x] Camera rig: orbit / free-fly / follow-agent, plus click-to-inspect HUD
- [x] Python bridge DTOs + FastAPI reference service (disabled by default)

**Demo:** press Play → district generates → citizens walk to work at 08:00, shop at lunch, go home at
dusk as the street lights come on.

---

## Phase 2 — Visual credibility & animated humans *(~1–2 weeks)*

**Goal:** stop looking like primitives.

- Blender → Unity asset pipeline in anger: modular building kit (facade, corner, roof, ground floor),
  props (bollards, benches, planters, kiosks, drone pads), LOD0–2 per asset
- Rigged humanoid + locomotion blend tree (idle / walk / run / turn), root-motion-free so NavMesh stays
  authoritative; `ILocomotionAnimator` already exists as the hook
- Lighting pass: Adaptive Probe Volumes baked, SSAO, SSR, volumetric fog, bloom, physical camera
  exposure, ACES-ish tonemapping; light cookies on street lights, emissive facades at night
- Material system: triplanar wet-asphalt, puddle mask, emissive window grid with per-window random state
- Crowd variation: material property blocks for clothing/skin tint (no per-agent material instances)
- **Exit criteria:** a night screenshot that a stranger cannot tell is a "Unity demo"

---

## Phase 3 — Traffic & vehicles *(~2 weeks)*

- `LaneGraph`: directed lanes with width, speed limit, connections, signal binding — authored by the
  district generator, editable via a spline tool
- `VehicleAgent` on the shared agent architecture; `LaneFollowLocomotion` implementing `ILocomotion`
- Intersection controller: real signal phases (green/amber/red + all-red clearance), pedestrian phases
  wired to the crosswalks from Phase 1
- Longitudinal control: IDM-style car-following (gap, desired speed, comfortable deceleration)
- Lateral: lane changes with gap acceptance; yield-on-merge
- Pedestrian↔vehicle interaction: cars yield at crossings, citizens wait for the walk signal
- Sensor stubs for future autonomy: `RaycastPerceptionSensor` producing an occupancy list
- **Exit criteria:** 60 cars circulate for an hour of sim time without deadlock or collision

---

## Phase 4 — NS Robotics: autonomous robots *(~2–3 weeks)* ⭐ flagship

- `TaskBoard` + `SimulationTask` lifecycle (posted → claimed → in-progress → completed/failed/expired)
- **CleanerBot** — patrols an assigned zone, `WasteBin`/litter entities accumulate and post `Clean`
  tasks, bot claims by cost function, docks to recharge when battery is low
- **DeliveryBot** — accepts delivery requests (shop → residence), plans a multi-leg route, handles
  pickup/handover, reroutes when blocked
- Shared robot layer: battery model, charging docks, fault injection (stuck wheel, blocked path,
  low battery mid-task) so recovery behaviour is actually exercised
- Fleet view in the HUD: every robot, its task, battery, ETA
- **Exit criteria:** a 24-hour sim run where litter is kept below threshold and >95% of deliveries
  complete, with zero manual intervention

---

## Phase 5 — Python AI integration *(~2 weeks)*

- FastAPI service promoted from reference stub to real dependency; WebSocket transport for
  low-latency streaming alongside HTTP
- `RemoteDecisionProvider` enabled per-archetype (e.g. robots remote, citizens local)
- LLM-backed decisions for a small subset of "hero" citizens — natural-language reasoning surfaced in
  the HUD, which is a genuinely strong demo
- Telemetry sink: every event streamed to Python, persisted to Parquet for analysis
- Scenario API: Python can spawn agents, post tasks, set time of day, trigger incidents
- **Exit criteria:** kill the Python service mid-run → simulation continues on local fallback,
  restart it → agents resume remote decisions

---

## Phase 6 — Learning environment *(~3 weeks)*

- Headless batchmode build with deterministic seeding and fixed-step mode (no wall-clock coupling)
- Gymnasium-compatible wrapper: `reset()`, `step(action)`, observation/action spaces derived from the
  existing DTOs
- Time-scaling for training (100× real time), parallel instances
- Reward shaping utilities + episode recording/replay
- Baseline: train a DeliveryBot routing policy and beat the hand-written heuristic
- **Exit criteria:** `pip install -e python/ && python train.py` produces a learning curve

---

## Phase 7 — Digital-twin scale-up *(ongoing)*

- Multi-district streaming (additive scenes, agent hibernation off-screen — the `Slow` tick group and
  registry design already anticipate this)
- Real map ingest (OSM → district definition) so a *real* city block can be twinned
- Weather + seasons affecting agent behaviour and sensor noise
- Sensor simulation for perception R&D: camera, depth, LiDAR point clouds published to ROS 2
- Scenario editor, KPI dashboard, deterministic replay from event log
- Validation: compare simulated flows against real observed data

---

## Sequencing advice

The temptation will be to jump to Phase 4 (robots) because it is the NS Robotics headline. Resist it
for exactly one phase: **do Phase 2 first**. Robots demoed on grey primitives read as a prototype;
the same robots in a lit, populated street read as a product — and the robot work itself does not get
easier by being done earlier.

Phase 3 and Phase 4 can be parallelised if there is more than one developer, since they touch
different locomotion implementations behind the same interfaces.
