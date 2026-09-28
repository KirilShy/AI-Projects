# NS World Simulator — Architecture

> A 3D digital twin of a futuristic city district, built as an **AI-driven simulation platform**
> for NS Robotics — not as a game.

---

## 1. Guiding principles

| Principle | What it means in practice |
|---|---|
| **Simulation first, rendering second** | The simulation advances on its own clock and tick scheduler. Rendering is a *view* of world state. Nothing in the sim layer reads `Time.deltaTime` directly or depends on a camera existing. |
| **One agent architecture** | Citizens, vehicles and robots are all `Agent`s. They differ only in their sensors, goals, and actuators. A CleanerBot is not a special case — it is an agent with a different goal provider. |
| **Decision-making is a swappable strategy** | `IDecisionProvider` is the seam. The built-in provider is utility AI. A Python/LLM/RL provider implements the same interface. Swapping it must not require touching agents. |
| **Never block the frame** | Remote AI calls are asynchronous and non-authoritative: the agent always has a valid local fallback decision. A dead Python service degrades quality, never the framerate. |
| **Composition over inheritance** | An agent is a container of components (sensors, memory, needs, goals, actions). Deep class hierarchies are how simulation codebases die. |
| **Data-driven content** | Districts, schedules, agent archetypes and needs are ScriptableObjects, not code. |

---

## 2. Rendering pipeline: why URP, not HDRP

**Decision: URP (Unity 6, Deferred+ rendering path).**

| Factor | URP (Unity 6) | HDRP |
|---|---|---|
| Realistic lighting | Adaptive Probe Volumes, screen-space GI/shadows/reflections, physical camera, volumetric fog via custom pass | Better — true volumetrics, path tracing, area lights |
| Many dynamic lights (street lights) | Deferred+ / Forward+ handles hundreds | Handles them, at higher cost |
| **Thousands of agents** | GPU Resident Drawer + GPU occlusion culling; low CPU overhead | Heavier per-object cost |
| **Headless / batchmode for RL training** | Runs fine, cheap to strip | Painful and heavy |
| Build size + iteration time | Small, fast | Large, slow |
| Platform reach (future: web demo, edge devices, robot HMI) | Everything | Desktop/console only |

The deciding factor is **future purpose**. This project's endgame is running reinforcement-learning
rollouts and validating autonomy stacks — that means many instances, headless, fast. HDRP optimises for
a single beautiful frame; URP optimises for a lot of frames. With APV + SSAO + SSR + volumetric fog +
good post-processing, URP in Unity 6 renders a night city that reads as photoreal in motion.

*If NS Robotics later needs a cinematic marketing build, that is a separate render-target project
consuming the same simulation assemblies — which the assembly layout below already allows.*

---

## 3. System layers

```
┌─────────────────────────────────────────────────────────────────┐
│ NSWorld.Presentation   camera rig · HUD · selection · debug draw │
├─────────────────────────────────────────────────────────────────┤
│ NSWorld.Bridge         observation/decision DTOs · HTTP+WS client │
├──────────────┬──────────────┬───────────────┬───────────────────┤
│ NSWorld.     │ NSWorld.     │ NSWorld.      │  (Phase 3/4)      │
│ Agents       │ Vehicles     │ Robotics      │                   │
├──────────────┴──────────────┴───────────────┴───────────────────┤
│ NSWorld.World          district generation · POIs · day/night    │
│                        traffic signals · task board              │
├─────────────────────────────────────────────────────────────────┤
│ NSWorld.Navigation     nav service · locomotion · lane graph      │
├─────────────────────────────────────────────────────────────────┤
│ NSWorld.Core           clock · tick scheduler · event bus         │
│                        world state · entity registry · context    │
└─────────────────────────────────────────────────────────────────┘
```

Dependencies point **downward only**. `Core` knows nothing about agents, cities or rendering.
This is enforced by assembly definitions — a cyclic dependency is a compile error, not a code review comment.

---

## 4. Core runtime

### SimulationContext — the composition root
Created once by `SimulationBootstrap` (execution order −1000). Holds `Clock`, `Ticks`, `Events`,
`World`, plus a service registry. Everything else resolves through it. `SimulationContext.Current`
exists as a convenience for MonoBehaviours that were dropped into a scene by hand, but every system
also accepts injection — the static is a shortcut, not the architecture.

### SimulationClock
Owns in-simulation time as a `SimulationTime` value type (day / hour / minute / phase-of-day).
Real time and sim time are decoupled: `minutesPerRealSecond` controls the rate, and pausing sets the
scale to zero without any special-casing downstream. Systems that care about the calendar subscribe to
`HourChanged` / `DayChanged`.

### TickScheduler — LOD for thinking
Agents do **not** run `Update()`. They implement `ISimulationTickable` and declare a `TickGroup`:

| Group | Interval | Used by |
|---|---|---|
| `Realtime` | every frame | vehicle controllers, player-facing systems |
| `Fast` | 100 ms | robots executing precise tasks |
| `Normal` | 250 ms | citizens |
| `Slow` | 1 s | background/off-screen agents, ambient systems |

Each bucket **spreads its members across the interval** — with 1,000 citizens at 250 ms, roughly
1/15th of them think on any given frame instead of all at once. Each tickable receives the sim-seconds
elapsed *since its own last tick*, so behaviour is rate-independent. This is the single most important
performance decision in the whole project and it is cheaper to build now than to retrofit.

### EventBus
Typed publish/subscribe over `ISimulationEvent` structs. Decouples "a task was completed" from
everyone who cares (HUD, analytics, Python bridge, other agents). Handler exceptions are isolated so
one bad subscriber cannot stall the sim.

### WorldState + EntityRegistry
Single authoritative registry of every `ISimulationEntity` (citizen, vehicle, robot, POI,
infrastructure), bucketed by `EntityKind` with nearest/radius queries. v0.1 uses linear scans per
bucket; the interface is shaped so a uniform spatial hash slots in behind it without touching callers.

---

## 5. Agent architecture

```
Agent (ISimulationEntity, ISimulationTickable)
 ├── AgentContext ......... blackboard: needs, memory, locomotion, services, definition
 ├── Sensors (ISensor[]) .. perception → writes facts into memory
 ├── Goals (IGoalProvider) . candidate goals, each self-scoring
 ├── Decision (IDecisionProvider) . picks a goal — LOCAL utility AI or REMOTE Python
 ├── ActionRunner ......... executes the selected goal's plan
 └── Actuators (ILocomotion) . NavMesh today, wheeled/tracked controllers later
```

**The tick:**
1. Advance needs by elapsed sim time.
2. Run sensors → update `AgentMemory` (facts decay with confidence over time).
3. If the plan is finished/failed, or the reconsider timer elapsed → **collect goals → decide → build plan**.
4. Advance the current action.

**Why goals and not a behaviour tree?** Behaviour trees encode *how*; utility goals encode *what and
why*. An LLM or RL policy can meaningfully choose "GoToWork" over "SatisfyHunger"; it cannot
meaningfully choose a node in someone's tree. Each goal still builds a concrete action plan
internally — so you get BT-like determinism inside a goal, and swappable high-level intent above it.

**Hysteresis** is built into the utility provider (the active goal gets a score bonus) — without it
agents oscillate between two near-equal goals every tick and look broken.

---

## 6. Navigation

Two navigation domains, deliberately separate:

- **Pedestrian/robot** — Unity AI Navigation (`NavMeshSurface`). Sidewalks, plazas, parks and
  crosswalks are walkable; road surfaces are marked *Not Walkable* by a `NavMeshModifier`, with
  crosswalk strips laid on top to carve legal crossings. Agents therefore walk on pavement and cross
  at crossings **because of the geometry**, not because of hardcoded rules.
- **Vehicular** (Phase 3) — a `LaneGraph`: directed lane segments with speed limits, connections and
  signal references. Cars follow lanes, not a NavMesh. The district generator already emits the road
  centreline data this graph will consume.

Both sit behind `INavigationService` / `ILocomotion` so agents never talk to `NavMeshAgent` directly —
which is what makes swapping in a physics-based robot drivetrain later a local change.

---

## 7. Task system (Phase 4 backbone, interfaces defined now)

```
TaskBoard  ──posts──▶  SimulationTask { kind, location, priority, payload, state }
    ▲                        │
    │ claim / complete       ▼
CleanerBot / DeliveryBot ── TaskGoalProvider ── goals scored by (priority, distance, battery)
```

Robots do not receive orders from a scripted spawner: they *bid on work*. `WasteBin` fills over time
and posts a `Clean` task; a delivery request posts a `Deliver` task. This is the same pattern a real
fleet-management backend uses, so the Python service can later replace the local dispatcher wholesale.

---

## 8. AI-ready design (Python integration)

```
Unity Agent ──▶ AgentObservation (JSON) ──▶ ┌──────────────────┐
                                             │ Python service   │
                                             │ FastAPI          │
Unity Agent ◀── AgentDecision   (JSON) ◀──── │ heuristics/RL/LLM│
                                             └──────────────────┘
```

- `AgentObservation` — id, kind, position, time of day, needs, nearby POIs/agents, available goal ids,
  current goal. Plain serialisable DTOs, versioned.
- `AgentDecision` — chosen goal id, optional target, confidence, reasoning string (invaluable for
  LLM debugging and for the HUD).
- `RemoteDecisionProvider` — implements `IDecisionProvider`, sends observations at a throttled rate,
  applies whatever decision arrived **last frame**. If the service is slow, absent, or returns an
  unknown goal id, it silently falls back to the local utility provider. The simulation never stalls
  on the network.

That last property is what makes this usable for RL later: the same interface serves a synchronous
training loop (step-wait-step) and an asynchronous inference loop (fire-and-forget), because the
contract is "here is what I see / here is what I chose", not "block until you answer".

---

## 9. Extension points (already open)

| To add… | Implement… | Touching |
|---|---|---|
| A new robot type | `IGoalProvider` + actions | Nothing else |
| ML-driven citizens | `IDecisionProvider` | Nothing else |
| Wheeled vehicle physics | `ILocomotion` | Nothing else |
| Weather / seasons | `ISimulationSystem` + clock events | Nothing else |
| A new city district | `CityDistrictDefinition` asset | No code |
| Recording for training data | Subscribe to `EventBus` | Nothing else |
