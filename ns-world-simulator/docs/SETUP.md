# Setup — NS World Simulator v0.1

## 1. Create the Unity project

1. Unity Hub → **New project** → Unity **6000.x (Unity 6 LTS)** → template **Universal 3D**.
2. Name it `NSWorldSimulator`, and point it at this folder (or create it elsewhere and copy
   `Assets/`, `Packages/`, `docs/`, `python/`, `.gitignore` in).

> If Unity created its own `Packages/manifest.json`, **merge** rather than overwrite — take the
> dependency lines from the manifest in this repo. Versions are indicative; let Unity resolve them.

## 2. Required packages

Package Manager → install if missing:

| Package | Why |
|---|---|
| `com.unity.render-pipelines.universal` | URP (already in the Universal 3D template) |
| `com.unity.ai.navigation` | `NavMeshSurface`, runtime baking, `NavMeshModifier` |
| `com.unity.inputsystem` | camera input (legacy input is supported as a fallback) |
| `com.unity.test-framework` | play-mode tests |

**Input System:** when prompted to enable the new input backend, choose **Both**. The camera code
compiles against either backend via `#if ENABLE_INPUT_SYSTEM` / `#if ENABLE_LEGACY_INPUT_MANAGER`,
so neither choice will break the build.

## 3. Build the scene

Unity menu → **NS World ▸ Create Bootstrap Scene**

This generates and saves `Assets/NSWorld/Scenes/District_01.unity`, fully wired:
sun, bootstrap + all systems, district generator, citizen spawner, camera rig, HUD.

Then press **Play**. On start the district generates procedurally, the NavMesh bakes at runtime, and
citizens spawn and begin their daily schedule.

> The generator is deterministic — the same `seed` always produces the same district.

## 4. Controls

| Input | Action |
|---|---|
| `W A S D` | move camera (free-fly and orbit pan) |
| `Q` / `E` | descend / ascend |
| Right mouse drag | look / orbit |
| Middle mouse drag | pan |
| Mouse wheel | zoom / change fly speed |
| `Shift` | boost |
| `Tab` | cycle camera mode (Orbit → FreeFly → Follow) |
| `F` | focus/follow the selected agent |
| Left click | select an agent (inspect its goal, action and needs in the HUD) |
| `Space` | pause / resume simulation |
| `[` / `]` | slow down / speed up time |

## 5. Tuning

Everything worth tuning is a ScriptableObject under `Assets/NSWorld/Settings/`, created for you on
first scene build:

- `CityDistrictDefinition` — seed, block count, road/sidewalk widths, building heights, materials
- `AgentDefinition` — move speed, tick group, sensor radius, need decay rates
- `DailySchedule` — the citizen's day, hour by hour
- `SimulationSettings` — start hour, time scale, citizen count

## 6. Python bridge (optional, off by default)

```bash
cd python
python -m venv .venv && .venv\Scripts\activate     # PowerShell: .venv\Scripts\Activate.ps1
pip install -r requirements.txt
uvicorn ns_world_bridge.server:app --reload --port 8080
```

Then in the scene, on the `AI Bridge` object: tick **Enabled** on `RemoteDecisionService`.
Agents whose `AgentDefinition.useRemoteDecisions` is on will start consulting Python, falling back
to local utility AI whenever the service is unreachable.

## 7. Troubleshooting

| Symptom | Cause / fix |
|---|---|
| Citizens spawn but never move | NavMesh did not bake — check the Console for the district generator's bake log, and that the AI Navigation package is installed |
| `NavMeshSurface` type not found | AI Navigation package missing; also check `NSWorld.World.asmdef` references `Unity.AI.Navigation` |
| Everything is magenta | URP not active — Project Settings ▸ Graphics ▸ assign the URP asset from `Assets/Settings/` |
| Camera does not respond | Input backend mismatch — set Project Settings ▸ Player ▸ Active Input Handling to **Both** |
| Agents jitter between goals | Lower `reconsiderIntervalSeconds` hysteresis or raise `goalStickiness` on the decision provider |
