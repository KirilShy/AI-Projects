using System.Collections.Generic;
using NSWorld.Agents;
using NSWorld.Core;
using NSWorld.World;
using UnityEngine;

namespace NSWorld.Presentation
{
    /// <summary>
    /// Operator overlay: clock, population, and — the part that matters — click an agent to see what
    /// it currently wants, why, what it is doing about it, and how its drives are trending.
    ///
    /// Being able to interrogate an individual agent is the difference between a simulation you can
    /// debug and one you can only watch. IMGUI is used deliberately: zero assets, zero prefabs, and
    /// it will be replaced wholesale by a UI Toolkit panel in Phase 4 when the fleet view arrives.
    /// </summary>
    [AddComponentMenu("NS World/Presentation/Simulation HUD")]
    public sealed class SimulationHud : MonoBehaviour, ISimulationSystem
    {
        [SerializeField] bool visible = true;
        [SerializeField] float selectionRayDistance = 400f;

        readonly Dictionary<string, int> _goalCounts = new Dictionary<string, int>();

        SimulationContext _context;
        SimulationCameraRig _rig;
        Agent _selected;
        GUIStyle _panel;
        GUIStyle _header;
        GUIStyle _label;
        float _fpsSmoothed;

        public int InitializationOrder => 210;

        public void Initialize(SimulationContext context)
        {
            _context = context;
            context.TryGetService(out _rig);

            SimulationSettings settings = context.GetService<SimulationSettings>();
            if (settings != null) visible = settings.showHud;
        }

        public void Shutdown() => _context = null;

        void Update()
        {
            if (_context == null) return;

            _fpsSmoothed = Mathf.Lerp(_fpsSmoothed, 1f / Mathf.Max(Time.unscaledDeltaTime, 0.0001f), 0.06f);

            CameraInputState input = CameraInput.Read();
            if (input.Select) TrySelectAgent(input.PointerPosition);
            if (input.Focus && _selected != null) _rig?.Follow(_selected);
        }

        void TrySelectAgent(Vector2 pointer)
        {
            Camera cam = _rig != null ? _rig.Camera : Camera.main;
            if (cam == null) return;

            Ray ray = cam.ScreenPointToRay(pointer);
            if (!Physics.Raycast(ray, out RaycastHit hit, selectionRayDistance)) return;

            Agent agent = hit.collider.GetComponentInParent<Agent>();
            if (agent != null) _selected = agent;
        }

        void OnGUI()
        {
            if (!visible || _context == null) return;
            EnsureStyles();

            DrawWorldPanel();
            if (_selected != null) DrawAgentPanel();
            DrawHelp();
        }

        void EnsureStyles()
        {
            if (_panel != null) return;

            var background = new Texture2D(1, 1);
            background.SetPixel(0, 0, new Color(0.04f, 0.05f, 0.07f, 0.86f));
            background.Apply();

            _panel = new GUIStyle(GUI.skin.box)
            {
                normal = { background = background, textColor = Color.white },
                padding = new RectOffset(12, 12, 10, 10),
                alignment = TextAnchor.UpperLeft
            };
            _header = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.55f, 0.85f, 1f) }
            };
            _label = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                normal = { textColor = new Color(0.88f, 0.9f, 0.93f) },
                wordWrap = true
            };
        }

        void DrawWorldPanel()
        {
            SimulationTime now = _context.Clock.Now;
            EntityRegistry entities = _context.World.Entities;

            GUILayout.BeginArea(new Rect(12f, 12f, 310f, 232f), _panel);
            GUILayout.Label("NS WORLD SIMULATOR", _header);
            GUILayout.Label($"Day {now.Day}   {now.ToClockString()}   {now.Phase}", _label);
            GUILayout.Label(
                $"Time scale  {_context.Clock.MinutesPerRealSecond:0.##} sim-min / s" +
                (_context.Clock.Paused ? "   [PAUSED]" : ""), _label);
            GUILayout.Label($"Ambient light  {_context.World.AmbientLightLevel:0.00}", _label);
            GUILayout.Space(4f);
            GUILayout.Label(
                $"Citizens {entities.CountOf(EntityKind.Citizen)}   " +
                $"Robots {entities.CountOf(EntityKind.Robot)}   " +
                $"Vehicles {entities.CountOf(EntityKind.Vehicle)}", _label);
            GUILayout.Label($"Places {entities.CountOf(EntityKind.PointOfInterest)}   " +
                            $"Ticked {_context.Ticks.RegisteredCount}", _label);
            GUILayout.Label($"NavMesh {(_context.World.NavigationReady ? "ready" : "NOT BAKED")}   " +
                            $"{_fpsSmoothed:0} fps", _label);

            GUILayout.Space(4f);
            GUILayout.Label(SummariseActivity(), _label);
            GUILayout.EndArea();
        }

        /// <summary>A one-line census of what the population is currently doing.</summary>
        string SummariseActivity()
        {
            _goalCounts.Clear();
            IReadOnlyList<ISimulationEntity> citizens =
                _context.World.Entities.All(EntityKind.Citizen);

            for (int i = 0; i < citizens.Count; i++)
            {
                if (citizens[i] is not Agent agent || agent.CurrentGoal == null) continue;
                string id = agent.CurrentGoal.Id;
                _goalCounts[id] = _goalCounts.TryGetValue(id, out int count) ? count + 1 : 1;
            }

            if (_goalCounts.Count == 0) return "Population: settling in…";

            var builder = new System.Text.StringBuilder("Doing: ");
            foreach (KeyValuePair<string, int> pair in _goalCounts)
                builder.Append(pair.Key).Append(' ').Append(pair.Value).Append("   ");
            return builder.ToString();
        }

        void DrawAgentPanel()
        {
            AgentContext context = _selected.Context;
            GUILayout.BeginArea(new Rect(12f, 254f, 310f, 268f), _panel);
            GUILayout.Label(_selected.DisplayName, _header);

            if (context == null)
            {
                GUILayout.Label("initialising…", _label);
                GUILayout.EndArea();
                return;
            }

            GUILayout.Label($"Goal:  {_selected.CurrentGoal?.Describe(context) ?? "idle"}", _label);
            GUILayout.Label($"Why:   {_selected.CurrentRationale}", _label);
            GUILayout.Label($"Action:{_selected.Actions?.Current?.Name ?? "—"}", _label);
            GUILayout.Label($"Home:  {(context.Home != null ? context.Home.DisplayName : "none")}", _label);
            GUILayout.Label($"Work:  {(context.Workplace != null ? context.Workplace.DisplayName : "none")}",
                _label);

            GUILayout.Space(6f);
            IReadOnlyList<NeedType> needs = context.Needs.Tracked;
            for (int i = 0; i < needs.Count; i++)
            {
                float value = context.Needs.Get(needs[i]);
                Rect row = GUILayoutUtility.GetRect(280f, 16f);
                GUI.Label(new Rect(row.x, row.y, 90f, row.height), needs[i].ToString(), _label);

                var barRect = new Rect(row.x + 92f, row.y + 3f, 180f, 9f);
                GUI.Box(barRect, GUIContent.none);
                Color previous = GUI.color;
                GUI.color = value < 0.3f ? new Color(1f, 0.35f, 0.3f)
                    : value < 0.6f ? new Color(1f, 0.78f, 0.28f)
                    : new Color(0.35f, 0.9f, 0.5f);
                GUI.DrawTexture(new Rect(barRect.x, barRect.y, barRect.width * value, barRect.height),
                    Texture2D.whiteTexture);
                GUI.color = previous;
            }

            GUILayout.Space(4f);
            GUILayout.Label("F to follow · click another agent to inspect", _label);
            GUILayout.EndArea();
        }

        void DrawHelp()
        {
            bool walking = _rig != null && _rig.Mode == CameraMode.Walk;
            var rect = new Rect(12f, Screen.height - 46f, 860f, 34f);

            if (!walking)
            {
                GUI.Label(rect,
                    "WASD move · RMB look · MMB pan · wheel zoom · Tab camera mode · F follow · " +
                    "V walk · Space pause · [ ] time scale", _label);
                return;
            }

            GUI.Label(rect,
                "WASD walk · Shift run · mouse look · click a person to inspect · Esc free cursor · " +
                "V stop walking · Space pause · [ ] time scale", _label);

            if (Cursor.lockState == CursorLockMode.Locked) DrawCrosshair();
            else
                GUI.Label(new Rect(Screen.width * 0.5f - 90f, Screen.height * 0.5f - 10f, 180f, 20f),
                    "Click to look around", _label);
        }

        static void DrawCrosshair()
        {
            const float size = 6f;
            float cx = Screen.width * 0.5f;
            float cy = Screen.height * 0.5f;
            Color previous = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, 0.8f);
            GUI.DrawTexture(new Rect(cx - size, cy - 1f, size * 2f, 2f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(cx - 1f, cy - size, 2f, size * 2f), Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
