# NS World Simulator

A 3D futuristic-city digital twin and AI simulation platform for **NS Robotics**.

Citizens, vehicles and autonomous robots share one city and one simulation clock. Robots are
driven by built-in utility AI, bidding for work on a shared task board, and can later be driven by
external Python / ML / LLM services through the bridge.

**Current version: v0.5 — menus, sound, people and a city to the horizon**

| Document | Contents |
|---|---|
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | System design, layering, agent model, AI integration |
| [docs/ROADMAP.md](docs/ROADMAP.md) | Phases 1–7 with exit criteria |
| [docs/SETUP.md](docs/SETUP.md) | How to open, build the scene, and run it |
| [docs/PROTOCOL.md](docs/PROTOCOL.md) | Unity ↔ Python observation/decision contract |
| [python/README.md](python/README.md) | Reference AI service |

## What it does

Press Play and a 5×5-block district builds itself, the pedestrian NavMesh bakes, and the city
comes to life:

- **City** — glass office towers, apartment blocks with balconies, shops with lit signs and
  awnings, parks, plazas with fountains and kiosks, street trees, bus shelters, 300 street lights.
  Windows light up through dusk; a procedural sky follows the sun and the moon.
- **Surroundings** — the district sits inside a wider city: high-rise and mid-rise rings, suburbs,
  farmland with a river, and a ring of hills on the horizon.
- **Sound** — all synthesised in code: traffic, engines, footsteps, robots, birds by day, crickets at
  night, menu sounds. Volume sliders in Settings.
- **People** — 120 citizens with jointed bodies and a natural walk cycle, following daily schedules (sleep, commute, work, shop, relax) who walk the
  pavements and cross at zebras.
- **Traffic** — 80 cars, taxis, vans, buses and trucks on a right-hand lane graph, driven by the
  Intelligent Driver Model: they follow at a safe gap, stop at red, give way to pedestrians and
  robots on crossings, wait to turn left, and never block a junction. One signal per approach,
  phased as a green wave.
- **Robots** — 16 cleaner, 10 delivery and 5 repair robots. The city generates work (litter where
  people walk, bins that fill, lamps that fail, shop-to-home deliveries); robots bid for it on the
  task board by priority, distance and battery, drive to it along the pavements, do it, and recharge
  at docks. The HUD's fleet panel shows the job board, response times and street condition.

No external art assets are required: everything is generated.

## Local AI dispatcher (optional, free)

With [Ollama](https://ollama.com) running and `ollama pull qwen2.5:7b` done, a local language model
dispatches the fleet: every 10 s it assigns free robots to fresh jobs with a one-line reason, shown on
the inspected robot ("AI: Dark street at night, nearest repair robot (120 m)") and summarised in the
fleet panel. It runs on the local GPU (~1–3 s per round, no API costs, no internet). The game
validates every assignment, and if Ollama is not running the robots simply bid for work themselves.
Endpoint and model are fields on the **AI Dispatcher** object in the scene.

## Running it

**In the Editor** — open the project in Unity 6000.4, open `Assets/NSWorld/Scenes/District_01`, press
Play and click the Game view. To regenerate the scene after changing settings: **NS World ▸ Create
Bootstrap Scene**.

**Standalone** — `Builds/Windows/NSWorldSimulator.exe` (built from the Editor; not committed).

| Input | Action |
|---|---|
| `W A S D`, `Q`/`E`, mouse | move / down-up / look (right-drag), pan (middle-drag), zoom (wheel) |
| `Tab` | camera mode: orbit → free-fly → follow |
| Left click | inspect a person, robot or vehicle |
| `F` | follow / ride along with the selection |
| `V` | walk the streets in first person (WASD, Shift to run) |
| `Esc` | pause menu (resume, settings, controls, main menu, quit) |
| `F11` | toggle fullscreen |
| `Space` | pause |
| `[` / `]` | slower / faster time |

## Stack

- Unity 6 (6000.4), C#, **URP** (Forward+, SSAO, soft shadows, bloom/ACES post-processing)
- Unity AI Navigation (runtime NavMesh) for pedestrians and robots; a lane graph for vehicles
- Python 3.11 + FastAPI for the AI services (optional)
- Driven from the command line with the [Unity CLI](https://unity.com/blog/meet-the-unity-cli) and
  the `com.unity.pipeline` package (run C#, enter Play mode, capture screenshots on a live Editor)

## Layout

```
Assets/NSWorld/Scripts/
  Core/         clock, tick scheduler, event bus, world state, bootstrap
  Navigation/   navigation service, locomotion abstractions
  World/        district generation, facades, day/night, signals, task board, city services
  Agents/       agent framework, sensors, goals, actions, citizens
  Vehicles/     lane graph, IDM driving, traffic system, vehicle models
  Robotics/     robot brain, goals, actions, fleet, robot models
  Presentation/ camera rig (orbit, fly, follow, walk), HUD with fleet panel
  Bridge/       Python/AI integration
  Editor/       scene builder, render pipeline setup
```

## Credits

- Vehicles: [Kenney Car Kit](https://kenney.nl/assets/car-kit) (CC0)
- People and robot models: [Quaternius](https://quaternius.com) (CC0)
- Everything else (city, sky, sound, UI) is generated in code.

## Licence

[MIT](LICENSE) © 2026 Kiril Shynkarenko. The third-party models above are CC0 (public domain).
