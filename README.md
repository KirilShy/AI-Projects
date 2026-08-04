# NS World Simulator

A 3D futuristic-city digital twin and AI simulation platform for **NS Robotics**.

Citizens, vehicles and autonomous robots share one agent architecture, live on one simulation clock,
and can be driven either by built-in utility AI or by external Python / ML / LLM services.

**Current version: v0.1 (Phase 1 — Foundation)**

| Document | Contents |
|---|---|
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | System design, layering, agent model, AI integration |
| [docs/ROADMAP.md](docs/ROADMAP.md) | Phases 1–7 with exit criteria |
| [docs/SETUP.md](docs/SETUP.md) | How to open, build the scene, and run it |
| [docs/PROTOCOL.md](docs/PROTOCOL.md) | Unity ↔ Python observation/decision contract |
| [python/README.md](python/README.md) | Reference AI service |

## Stack

- Unity 6 (6000.x LTS), C#
- **URP** with the Deferred+ path — chosen over HDRP for agent scale, headless RL runs and platform
  reach ([rationale](docs/ARCHITECTURE.md#2-rendering-pipeline-why-urp-not-hdrp))
- Unity AI Navigation (NavMesh) for pedestrians and robots; lane graph for vehicles (Phase 3)
- Blender-authored modular assets ([workflow](Assets/NSWorld/Art/README.md))
- Python 3.11 + FastAPI for the AI services

## What v0.1 does

Press Play and a city district builds itself — roads, sidewalks, crosswalks, futuristic towers, a
park, a plaza, street lights and signal posts — the NavMesh bakes at runtime, and citizens spawn and
live a daily schedule: sleep, commute, work, shop, relax, go home. The sun tracks the simulated time
of day and the street lights come on at dusk.

No external art assets are required to run it.

## Layout

```
Assets/NSWorld/Scripts/
  Core/         clock, tick scheduler, event bus, world state, bootstrap
  Navigation/   navigation service, locomotion abstractions
  World/        district generation, POIs, day/night, traffic signals
  Agents/       agent framework, sensors, goals, actions, citizens
  Vehicles/     Phase 3
  Robotics/     Phase 4
  Presentation/ camera rig, HUD
  Bridge/       Python/AI integration
  Editor/       scene + asset generation tooling
```

## Licence

Proprietary — NS Robotics.
