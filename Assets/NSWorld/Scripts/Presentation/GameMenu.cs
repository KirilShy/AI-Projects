using System;
using System.Collections.Generic;
using NSWorld.Audio;
using NSWorld.Core;
using NSWorld.Robotics;
using UnityEngine;

namespace NSWorld.Presentation
{
    /// <summary>
    /// The game shell around the simulation: a loading screen while the district is generated and its
    /// NavMesh baked, a title screen with the city slowly orbiting behind it, an Esc pause menu, and
    /// shared Settings and Controls panels.
    ///
    /// It installs itself after the scene loads rather than being placed by the scene builder, so the
    /// generated scene stays purely about the simulation and any scene with a bootstrap gets the shell.
    /// While any menu is open the clock is paused, camera input is ignored, the cursor is free and the
    /// HUD is hidden; closing restores whatever pause state the player had chosen with Space.
    /// IMGUI, like the HUD: everything is built from code, with no assets for the scene builder to wire.
    /// </summary>
    [AddComponentMenu("NS World/Presentation/Game Menu")]
    public sealed class GameMenu : MonoBehaviour
    {
        enum MenuState { None, Loading, MainMenu, PauseMenu }
        enum Panel { Buttons, Settings, Controls }

        const string Title = "NS WORLD SIMULATOR";
        const string Subtitle = "A living city run by robots";
        const float MinLoadingSeconds = 0.8f;   // long enough to read, so it never just flashes
        const float LoadingTimeoutSeconds = 30f;
        const float FadeSeconds = 0.6f;

        // Layout is authored for 1920×1080 and scaled; the width term keeps narrow windows usable.
        const float ReferenceHeight = 1080f;
        const float ReferenceWidth = 1280f;

        static readonly Color PanelColour = new Color(0.04f, 0.05f, 0.07f, 0.86f);
        static readonly Color LoadingColour = new Color(0.025f, 0.03f, 0.045f, 1f);
        static readonly Color Accent = new Color(0.55f, 0.85f, 1f);
        static readonly Color TextColour = new Color(0.88f, 0.9f, 0.93f);
        static readonly Color MutedText = new Color(0.58f, 0.63f, 0.7f);
        static readonly Color Divider = new Color(1f, 1f, 1f, 0.06f);

        // A null key is a section heading.
        static readonly (string Key, string Action)[] CameraControls =
        {
            (null, "Camera"),
            ("W A S D", "Move / pan the view"),
            ("Q / E", "Down / up (free-fly)"),
            ("Shift", "Move faster"),
            ("Right mouse drag", "Look around / orbit"),
            ("Middle mouse drag", "Pan"),
            ("Mouse wheel", "Zoom (fly speed in free-fly)"),
            ("Tab", "Camera mode: orbit · free-fly · follow"),
            (null, "Interaction"),
            ("Left click", "Inspect a person, robot, vehicle or place"),
            ("F", "Follow / ride along with the selection"),
            ("V", "Walk the streets in first person")
        };

        static readonly (string Key, string Action)[] OtherControls =
        {
            (null, "Walk mode"),
            ("W A S D", "Walk"),
            ("Shift", "Run"),
            ("Mouse", "Look around"),
            ("Left click", "Inspect whoever is under the crosshair"),
            (null, "Simulation"),
            ("Space", "Pause / resume time"),
            ("[   ]", "Slower / faster time"),
            ("Esc", "Menu"),
            ("F11", "Toggle fullscreen")
        };

        public static bool IsOpen { get; private set; }

        MenuState _state;
        Panel _panel;
        bool _skipMenus;
        float _loadingStarted;
        float _fadeStarted = float.NegativeInfinity;
        bool _pausedBeforeMenu;
        bool _pauseCaptured;

        SimulationContext _context;
        SimulationCameraRig _rig;
        SimulationHud _hud;
        LlmDispatcher _dispatcher;

        float _scale = 1f;
        float _styleScale = -1f;
        readonly List<Texture2D> _textures = new List<Texture2D>();
        readonly GUIContent _content = new GUIContent();
        GUIStyle _title, _pauseTitle, _subtitle, _heading, _section, _text, _value, _hint, _action;
        GUIStyle _button, _smallButton, _toggleOn, _keycap, _sliderTrack, _thumb;

        // Labels cached so an open menu does not format strings every frame.
        string _pauseSubtitle = "";
        string[] _qualityNames = Array.Empty<string>();
        string _resolutionLabel;
        Vector2Int _resolutionLabelSize;
        string _sensitivityLabel;
        float _sensitivityLabelValue = -1f;
        string _timeLabel;
        float _timeLabelValue = -1f;
        readonly string[] _volumeLabels = new string[3];
        readonly float[] _volumeLabelValues = { -1f, -1f, -1f };

        // Hover sounds: the control under the mouse on the last repaint and on this one, keyed by rect.
        int _hoverId;
        int _hoverCandidate;
        float _suppressHoverUntil;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            IsOpen = false;
            // Only scenes that run a simulation get the shell; test and tool scenes stay untouched.
            if (FindAnyObjectByType<SimulationBootstrap>() == null) return;
            if (FindAnyObjectByType<GameMenu>() != null) return;

            // The smoke test screenshots the running city, so it must never sit on a menu.
            bool smokeTest = Array.IndexOf(Environment.GetCommandLineArgs(), "-smoketest") >= 0;

            var go = new GameObject("Game Menu");
            DontDestroyOnLoad(go);
            go.AddComponent<GameMenu>().Configure(smokeTest);
        }

        void Configure(bool skipMenus)
        {
            _skipMenus = skipMenus;
            _state = skipMenus ? MenuState.None : MenuState.Loading;
            _panel = Panel.Buttons;
            _loadingStarted = Time.unscaledTime;
            IsOpen = _state != MenuState.None;
        }

        void OnDestroy()
        {
            IsOpen = false;
            for (int i = 0; i < _textures.Count; i++)
                if (_textures[i] != null) Destroy(_textures[i]);
            _textures.Clear();
        }

        void OnApplicationQuit() => GameSettings.Save();

        // ------------------------------------------------------------------------------- state

        void Update()
        {
            Bind();

            CityAudio.MenuOpen = IsOpen;
            CityAudio.FirstPersonWalk = _rig != null && _rig.Mode == CameraMode.Walk;

            CameraInputState input = CameraInput.Read();
            if (input.ToggleFullscreen) GameSettings.ToggleFullscreen();

            switch (_state)
            {
                case MenuState.Loading:
                    UpdateLoading();
                    break;
                case MenuState.None:
                    if (input.Menu) OpenMenu(MenuState.PauseMenu);
                    break;
                case MenuState.PauseMenu:
                    if (!input.Menu) break;
                    if (_panel != Panel.Buttons)
                    {
                        CityAudio.PlayUi(UiSound.Click);
                        ShowPanel(Panel.Buttons);
                    }
                    else Resume();
                    break;
                case MenuState.MainMenu:
                    if (input.Menu && _panel != Panel.Buttons)
                    {
                        CityAudio.PlayUi(UiSound.Click);
                        ShowPanel(Panel.Buttons);
                    }
                    break;
            }
        }

        /// <summary>
        /// Finds the systems the menu drives. Re-run whenever the context changes, so the shell
        /// survives a scene reload; settings are loaded on the first bind, once the HUD and dispatcher
        /// exist to supply their authored defaults.
        /// </summary>
        void Bind()
        {
            SimulationContext current = SimulationContext.Current;
            if (current == _context) return;

            _context = current;
            _rig = null;
            _hud = null;
            _dispatcher = null;
            if (current == null) return;

            if (!current.TryGetService(out _rig)) _rig = FindAnyObjectByType<SimulationCameraRig>();
            current.TryGetService(out _dispatcher);
            _hud = FindAnyObjectByType<SimulationHud>();

            if (!_skipMenus)
            {
                if (!GameSettings.IsLoaded)
                {
                    GameSettings.Load(_hud == null || _hud.Visible,
                        _dispatcher == null || _dispatcher.DispatcherEnabled);
                    GameSettings.ApplyStartup();
                }
                GameSettings.ApplyGameplay(_rig, _hud, _dispatcher);
                GameSettings.ApplyAudio();
            }

            if (IsOpen) ApplyMenuEffects();
        }

        void UpdateLoading()
        {
            float elapsed = Time.unscaledTime - _loadingStarted;
            if (elapsed < MinLoadingSeconds) return;

            bool ready = _context != null && _context.World.NavigationReady;
            if (!ready && elapsed < LoadingTimeoutSeconds) return;
            if (!ready)
                Debug.LogWarning("[NSWorld] The city did not report ready navigation in time; " +
                                 "showing the menu anyway.");

            _fadeStarted = Time.unscaledTime;
            OpenMenu(MenuState.MainMenu);
        }

        void OpenMenu(MenuState state)
        {
            bool wasOpen = _state != MenuState.None;
            _state = state;
            _panel = Panel.Buttons;
            IsOpen = true;
            _hoverId = 0;

            if (state == MenuState.PauseMenu && _context != null)
                _pauseSubtitle = $"Day {_context.Now.Day}   ·   {_context.Now.ToClockString()}";
            if (!wasOpen) CityAudio.PlayUi(UiSound.Open);

            ApplyMenuEffects();
        }

        /// <summary>
        /// Pause, free the cursor, stop camera input. The pause state from before the first menu is
        /// remembered, so Resume puts back a Space-pause instead of silently unpausing it.
        /// </summary>
        void ApplyMenuEffects()
        {
            if (_context != null)
            {
                if (!_pauseCaptured)
                {
                    _pausedBeforeMenu = _context.Clock.Paused;
                    _pauseCaptured = true;
                }
                _context.Clock.Paused = true;
            }

            if (_rig != null)
            {
                _rig.InputEnabled = false;
                _rig.AttractMode = _state == MenuState.MainMenu;
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        void CloseMenu(bool paused)
        {
            CityAudio.PlayUi(UiSound.Close);
            _state = MenuState.None;
            _panel = Panel.Buttons;
            IsOpen = false;
            _pauseCaptured = false;

            if (_rig != null)
            {
                _rig.AttractMode = false;
                _rig.InputEnabled = true; // re-captures the cursor in walk mode
            }
            if (_context != null) _context.Clock.Paused = paused;

            GameSettings.Save();
        }

        void StartGame() => CloseMenu(paused: false);

        void Resume() => CloseMenu(_pausedBeforeMenu);

        void ShowPanel(Panel panel)
        {
            if (panel == Panel.Settings)
            {
                GameSettings.RefreshResolutions();
                _qualityNames = QualitySettings.names;
            }
            else if (_panel == Panel.Settings)
            {
                GameSettings.Save();
            }
            _panel = panel;
        }

        static void Quit()
        {
            GameSettings.Save();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // --------------------------------------------------------------------------------- GUI

        void OnGUI()
        {
            if (_state == MenuState.None) return;

            _scale = Mathf.Max(0.5f, Mathf.Min(Screen.height / ReferenceHeight, Screen.width / ReferenceWidth));
            EnsureStyles();
            GUI.depth = -100;

            if (_state == MenuState.Loading)
            {
                DrawLoading();
                return;
            }

            if (Event.current.type == EventType.Repaint) _hoverCandidate = 0;

            Fill(new Rect(0f, 0f, Screen.width, Screen.height),
                new Color(0f, 0f, 0f, _state == MenuState.MainMenu ? 0.3f : 0.5f));

            switch (_panel)
            {
                case Panel.Buttons: DrawButtons(); break;
                case Panel.Settings: DrawSettings(); break;
                case Panel.Controls: DrawControls(); break;
            }

            // Fade in from the loading screen rather than cutting to it.
            float fade = (Time.unscaledTime - _fadeStarted) / FadeSeconds;
            if (fade < 1f)
            {
                Color colour = LoadingColour;
                colour.a = 1f - fade;
                Fill(new Rect(0f, 0f, Screen.width, Screen.height), colour);
            }

            FinishHover();
        }

        void DrawLoading()
        {
            Fill(new Rect(0f, 0f, Screen.width, Screen.height), LoadingColour);

            float cy = Screen.height * 0.5f;
            ShadowLabel(new Rect(0f, cy - U(150f), Screen.width, U(110f)), Title, _title);
            GUI.Label(new Rect(0f, cy - U(34f), Screen.width, U(44f)), "Building the city…", _subtitle);

            string status = _context == null ? "Starting the simulation"
                : !_context.World.NavigationReady ? "Generating the district and baking navigation"
                : "Ready";
            GUI.Label(new Rect(0f, cy + U(20f), Screen.width, U(30f)), status, _hint);

            // Indeterminate progress: generation reports no fraction, so the bar only shows liveness.
            float trackWidth = U(420f);
            var track = new Rect((Screen.width - trackWidth) * 0.5f, cy + U(76f), trackWidth, Mathf.Max(2f, U(4f)));
            Fill(track, new Color(1f, 1f, 1f, 0.08f));
            float segment = trackWidth * 0.28f;
            float offset = Mathf.PingPong(Time.unscaledTime * 0.7f, 1f) * (trackWidth - segment);
            Fill(new Rect(track.x + offset, track.y, segment, track.height), Accent);
        }

        void DrawButtons()
        {
            bool main = _state == MenuState.MainMenu;
            int count = main ? 4 : 5;

            float width = U(400f);
            float buttonHeight = U(58f);
            float gap = U(14f);
            float pad = U(26f);
            float titleHeight = U(main ? 110f : 84f);
            float subtitleHeight = U(44f);
            float panelHeight = count * buttonHeight + (count - 1) * gap + pad * 2f;
            float y = (Screen.height - (titleHeight + subtitleHeight + U(46f) + panelHeight)) * 0.5f;

            ShadowLabel(new Rect(0f, y, Screen.width, titleHeight), main ? Title : "PAUSED",
                main ? _title : _pauseTitle);
            y += titleHeight;
            GUI.Label(new Rect(0f, y, Screen.width, subtitleHeight), main ? Subtitle : _pauseSubtitle, _subtitle);
            y += subtitleHeight + U(46f);

            float x = (Screen.width - width) * 0.5f;
            DrawPanel(new Rect(x - pad, y, width + pad * 2f, panelHeight));
            y += pad;

            if (main)
            {
                if (MenuButton(x, ref y, width, buttonHeight, gap, "Start")) StartGame();
            }
            else
            {
                if (MenuButton(x, ref y, width, buttonHeight, gap, "Resume")) Resume();
            }
            if (MenuButton(x, ref y, width, buttonHeight, gap, "Settings")) ShowPanel(Panel.Settings);
            if (MenuButton(x, ref y, width, buttonHeight, gap, "Controls")) ShowPanel(Panel.Controls);
            if (!main && MenuButton(x, ref y, width, buttonHeight, gap, "Main menu")) OpenMenu(MenuState.MainMenu);
            if (MenuButton(x, ref y, width, buttonHeight, gap, "Quit")) Quit();

            DrawFooter(main ? "F11 fullscreen" : "Esc resume   ·   F11 fullscreen");
        }

        bool MenuButton(float x, ref float y, float width, float height, float gap, string label)
        {
            bool clicked = SoundButton(new Rect(x, y, width, height), label, _button);
            y += height + gap;
            return clicked;
        }

        void DrawSettings()
        {
            const int rows = 10;
            float width = U(780f);
            float rowHeight = U(56f);
            float pad = U(32f);
            float headingHeight = U(56f);
            float backHeight = U(54f);
            float height = pad + headingHeight + U(10f) + rows * rowHeight + U(26f) + backHeight + pad;
            var panel = new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);
            DrawPanel(panel);

            float x = panel.x + pad;
            float inner = panel.width - pad * 2f;
            float y = panel.y + pad;
            GUI.Label(new Rect(x, y, inner, headingHeight), "SETTINGS", _heading);
            y += headingHeight + U(10f);

            float labelWidth = inner * 0.4f;
            float cx = x + labelWidth;
            float cw = inner - labelWidth;

            // Fullscreen
            Row(x, y, inner, labelWidth, rowHeight, "Fullscreen");
            bool fullscreen = Toggle(ToggleRect(cx, y, rowHeight), GameSettings.Fullscreen);
            if (fullscreen != GameSettings.Fullscreen)
            {
                GameSettings.Fullscreen = fullscreen;
                GameSettings.ApplyDisplay();
                GameSettings.Save();
            }
            y += rowHeight;

            // Resolution
            Row(x, y, inner, labelWidth, rowHeight, "Resolution");
            int step = Cycler(ControlRect(cx, y, cw, rowHeight), ResolutionLabel());
            if (step != 0) GameSettings.StepResolution(step);
            y += rowHeight;

            // Graphics quality
            Row(x, y, inner, labelWidth, rowHeight, "Graphics quality");
            int level = GameSettings.QualityLevel;
            string quality = level >= 0 && level < _qualityNames.Length ? _qualityNames[level] : "Default";
            step = Cycler(ControlRect(cx, y, cw, rowHeight), quality);
            if (step != 0) GameSettings.StepQuality(step);
            y += rowHeight;

            // Mouse sensitivity
            Row(x, y, inner, labelWidth, rowHeight, "Mouse sensitivity");
            float sensitivity = Slider(ControlRect(cx, y, cw, rowHeight), GameSettings.MouseSensitivity,
                GameSettings.MinSensitivity, GameSettings.MaxSensitivity, SensitivityLabel());
            if (!Mathf.Approximately(sensitivity, GameSettings.MouseSensitivity))
            {
                GameSettings.MouseSensitivity = sensitivity;
                if (_rig != null) _rig.LookSensitivityScale = sensitivity;
            }
            y += rowHeight;

            // Sound: master, the city itself, and these menus.
            Row(x, y, inner, labelWidth, rowHeight, "Master volume");
            float master = Slider(ControlRect(cx, y, cw, rowHeight), GameSettings.MasterVolume, 0f, 1f,
                VolumeLabel(0, GameSettings.MasterVolume));
            if (!Mathf.Approximately(master, GameSettings.MasterVolume))
            {
                GameSettings.MasterVolume = master;
                GameSettings.ApplyAudio();
            }
            y += rowHeight;

            Row(x, y, inner, labelWidth, rowHeight, "City & ambience");
            float world = Slider(ControlRect(cx, y, cw, rowHeight), GameSettings.WorldVolume, 0f, 1f,
                VolumeLabel(1, GameSettings.WorldVolume));
            if (!Mathf.Approximately(world, GameSettings.WorldVolume))
            {
                GameSettings.WorldVolume = world;
                GameSettings.ApplyAudio();
            }
            y += rowHeight;

            Row(x, y, inner, labelWidth, rowHeight, "Menu sounds");
            float ui = Slider(ControlRect(cx, y, cw, rowHeight), GameSettings.UiVolume, 0f, 1f,
                VolumeLabel(2, GameSettings.UiVolume));
            if (!Mathf.Approximately(ui, GameSettings.UiVolume))
            {
                GameSettings.UiVolume = ui;
                GameSettings.ApplyAudio();
                CityAudio.PlayUi(UiSound.Click); // a preview of the new level
            }
            y += rowHeight;

            // Show HUD
            Row(x, y, inner, labelWidth, rowHeight, "Show HUD");
            bool showHud = Toggle(ToggleRect(cx, y, rowHeight), GameSettings.ShowHud);
            if (showHud != GameSettings.ShowHud)
            {
                GameSettings.ShowHud = showHud;
                if (_hud != null) _hud.Visible = showHud;
                GameSettings.Save();
            }
            y += rowHeight;

            // AI dispatcher
            Row(x, y, inner, labelWidth, rowHeight, "AI dispatcher (Ollama)");
            if (_dispatcher == null)
            {
                GUI.Label(ControlRect(cx, y, cw, rowHeight), "Not in this scene", _hint);
            }
            else
            {
                bool ai = Toggle(ToggleRect(cx, y, rowHeight), GameSettings.AiDispatcher);
                if (ai != GameSettings.AiDispatcher)
                {
                    GameSettings.AiDispatcher = ai;
                    _dispatcher.DispatcherEnabled = ai;
                    GameSettings.Save();
                }
            }
            y += rowHeight;

            // Time speed, read-only: it is a simulation control, changed in play with [ and ].
            Row(x, y, inner, labelWidth, rowHeight, "Time speed");
            GUI.Label(ControlRect(cx, y, cw, rowHeight), TimeLabel(), _action);
            y += rowHeight + U(26f);

            if (SoundButton(new Rect(panel.center.x - U(130f), y, U(260f), backHeight), "Back", _button))
                ShowPanel(Panel.Buttons);

            DrawFooter("Esc back");
        }

        void DrawControls()
        {
            float pad = U(32f);
            float width = Mathf.Min(U(1180f), Screen.width - U(24f));
            float rowHeight = U(38f);
            float headingHeight = U(56f);
            float backHeight = U(54f);
            int rows = Mathf.Max(CameraControls.Length, OtherControls.Length);
            float height = pad + headingHeight + U(10f) + rows * rowHeight + U(26f) + backHeight + pad;
            var panel = new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);
            DrawPanel(panel);

            float x = panel.x + pad;
            float inner = panel.width - pad * 2f;
            float y = panel.y + pad;
            GUI.Label(new Rect(x, y, inner, headingHeight), "CONTROLS", _heading);
            y += headingHeight + U(10f);

            float columnGap = U(48f);
            float columnWidth = (inner - columnGap) * 0.5f;
            DrawControlColumn(CameraControls, x, y, columnWidth, rowHeight);
            DrawControlColumn(OtherControls, x + columnWidth + columnGap, y, columnWidth, rowHeight);
            y += rows * rowHeight + U(26f);

            if (SoundButton(new Rect(panel.center.x - U(130f), y, U(260f), backHeight), "Back", _button))
                ShowPanel(Panel.Buttons);

            DrawFooter("Esc back");
        }

        void DrawControlColumn((string Key, string Action)[] rows, float x, float y, float width, float rowHeight)
        {
            float keyColumn = Mathf.Min(U(210f), width * 0.45f);
            for (int i = 0; i < rows.Length; i++)
            {
                (string key, string action) = rows[i];
                if (key == null)
                {
                    GUI.Label(new Rect(x, y + U(6f), width, rowHeight - U(6f)), action.ToUpperInvariant(), _section);
                    y += rowHeight;
                    continue;
                }

                _content.text = key;
                float keyWidth = Mathf.Min(_keycap.CalcSize(_content).x, keyColumn - U(8f));
                GUI.Label(new Rect(x, y + U(5f), keyWidth, rowHeight - U(10f)), _content, _keycap);
                GUI.Label(new Rect(x + keyColumn, y, width - keyColumn, rowHeight), action, _action);
                y += rowHeight;
            }
        }

        // ----------------------------------------------------------------------------- widgets

        void Row(float x, float y, float width, float labelWidth, float height, string label)
        {
            Fill(new Rect(x, y + height - 1f, width, 1f), Divider);
            GUI.Label(new Rect(x, y, labelWidth, height), label, _text);
        }

        Rect ControlRect(float x, float y, float width, float rowHeight) =>
            new Rect(x, y + U(8f), width, rowHeight - U(16f));

        Rect ToggleRect(float x, float y, float rowHeight) =>
            new Rect(x, y + U(8f), U(130f), rowHeight - U(16f));

        bool Toggle(Rect rect, bool value) =>
            SoundButton(rect, value ? "ON" : "OFF", value ? _toggleOn : _smallButton) ? !value : value;

        /// <summary>A ‹ value › selector. Returns -1, 0 or +1.</summary>
        int Cycler(Rect rect, string value)
        {
            float arrow = U(52f);
            int step = 0;
            if (SoundButton(new Rect(rect.x, rect.y, arrow, rect.height), "‹", _smallButton)) step = -1;
            var middle = new Rect(rect.x + arrow + U(4f), rect.y, rect.width - (arrow + U(4f)) * 2f, rect.height);
            Fill(middle, new Color(1f, 1f, 1f, 0.04f));
            GUI.Label(middle, value, _value);
            if (SoundButton(new Rect(rect.xMax - arrow, rect.y, arrow, rect.height), "›", _smallButton)) step = 1;
            return step;
        }

        float Slider(Rect rect, float value, float min, float max, string label)
        {
            float labelWidth = U(90f);
            var slider = new Rect(rect.x, rect.y + (rect.height - U(22f)) * 0.5f, rect.width - labelWidth - U(12f), U(22f));
            float barHeight = Mathf.Max(2f, U(4f));
            var bar = new Rect(slider.x, slider.center.y - barHeight * 0.5f, slider.width, barHeight);
            Fill(bar, new Color(1f, 1f, 1f, 0.12f));
            Fill(new Rect(bar.x, bar.y, bar.width * Mathf.InverseLerp(min, max, value), bar.height),
                new Color(Accent.r, Accent.g, Accent.b, 0.7f));

            float result = GUI.HorizontalSlider(slider, value, min, max, _sliderTrack, _thumb);
            result = Mathf.Clamp(Mathf.Round(result * 20f) / 20f, min, max);

            GUI.Label(new Rect(rect.xMax - labelWidth, rect.y, labelWidth, rect.height), label, _value);
            return result;
        }

        /// <summary>GUI.Button with a hover tick and a click sound.</summary>
        bool SoundButton(Rect rect, string label, GUIStyle style)
        {
            TrackHover(rect);
            if (!GUI.Button(rect, label, style)) return false;
            CityAudio.PlayUi(UiSound.Click);
            // The layout often changes under the pointer on a click; do not tick for that.
            _suppressHoverUntil = Time.unscaledTime + 0.25f;
            return true;
        }

        void TrackHover(Rect rect)
        {
            Event e = Event.current;
            if (e == null || e.type != EventType.Repaint || !rect.Contains(e.mousePosition)) return;
            _hoverCandidate = ((Mathf.RoundToInt(rect.x) * 73856093) ^ (Mathf.RoundToInt(rect.y) * 19349663)) | 1;
        }

        /// <summary>Ticks once when the pointer moves onto a different control. Called at the end of OnGUI.</summary>
        void FinishHover()
        {
            if (Event.current.type != EventType.Repaint) return;
            if (_hoverCandidate != 0 && _hoverCandidate != _hoverId && Time.unscaledTime >= _suppressHoverUntil)
                CityAudio.PlayUi(UiSound.Hover);
            _hoverId = _hoverCandidate;
        }

        string VolumeLabel(int slot, float value)
        {
            if (_volumeLabels[slot] == null || !Mathf.Approximately(value, _volumeLabelValues[slot]))
            {
                _volumeLabelValues[slot] = value;
                _volumeLabels[slot] = $"{Mathf.RoundToInt(value * 100f)}%";
            }
            return _volumeLabels[slot];
        }

        void DrawPanel(Rect rect)
        {
            Fill(rect, PanelColour);
            Fill(new Rect(rect.x, rect.y, rect.width, Mathf.Max(2f, U(3f))), new Color(Accent.r, Accent.g, Accent.b, 0.85f));
        }

        void DrawFooter(string hint) =>
            GUI.Label(new Rect(0f, Screen.height - U(56f), Screen.width, U(30f)), hint, _hint);

        static void ShadowLabel(Rect rect, string text, GUIStyle style)
        {
            Color previous = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.Label(new Rect(rect.x + 2f, rect.y + 3f, rect.width, rect.height), text, style);
            GUI.color = previous;
            GUI.Label(rect, text, style);
        }

        static void Fill(Rect rect, Color colour)
        {
            Color previous = GUI.color;
            GUI.color = colour;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }

        float U(float size) => size * _scale;

        string ResolutionLabel()
        {
            Vector2Int size = GameSettings.CurrentResolution;
            if (_resolutionLabel == null || size != _resolutionLabelSize)
            {
                _resolutionLabelSize = size;
                _resolutionLabel = $"{size.x} × {size.y}";
            }
            return _resolutionLabel;
        }

        string SensitivityLabel()
        {
            float value = GameSettings.MouseSensitivity;
            if (_sensitivityLabel == null || !Mathf.Approximately(value, _sensitivityLabelValue))
            {
                _sensitivityLabelValue = value;
                _sensitivityLabel = $"{value:0.00}×";
            }
            return _sensitivityLabel;
        }

        string TimeLabel()
        {
            if (_context == null) return "—";
            float value = _context.Clock.MinutesPerRealSecond;
            if (_timeLabel == null || !Mathf.Approximately(value, _timeLabelValue))
            {
                _timeLabelValue = value;
                _timeLabel = $"{value:0.###} sim-min / s   ·   [ ] in game";
            }
            return _timeLabel;
        }

        // ------------------------------------------------------------------------------ styles

        /// <summary>
        /// Styles are built once; only sizes change with resolution. Font sizes are scaled rather than
        /// the GUI matrix, so text is rasterised at its real size and stays crisp at 1440p and up.
        /// </summary>
        void EnsureStyles()
        {
            if (_button == null) CreateStyles();
            if (Mathf.Approximately(_styleScale, _scale)) return;
            _styleScale = _scale;

            _title.fontSize = Size(84f);
            _pauseTitle.fontSize = Size(64f);
            _subtitle.fontSize = Size(26f);
            _heading.fontSize = Size(30f);
            _section.fontSize = Size(16f);
            _text.fontSize = Size(21f);
            _value.fontSize = Size(20f);
            _hint.fontSize = Size(16f);
            _action.fontSize = Size(19f);
            _button.fontSize = Size(23f);
            _smallButton.fontSize = Size(20f);
            _toggleOn.fontSize = Size(20f);
            _keycap.fontSize = Size(17f);
            int keyPad = Size(11f);
            _keycap.padding = new RectOffset(keyPad, keyPad, 0, 0);
            _thumb.fixedWidth = Mathf.Max(8f, U(16f));
        }

        int Size(float size) => Mathf.Max(8, Mathf.RoundToInt(size * _scale));

        void CreateStyles()
        {
            GUIStyle Label(FontStyle fontStyle, TextAnchor alignment, Color colour) =>
                new GUIStyle(GUI.skin.label)
                {
                    fontStyle = fontStyle,
                    alignment = alignment,
                    wordWrap = false,
                    clipping = TextClipping.Clip,
                    padding = new RectOffset(0, 0, 0, 0),
                    margin = new RectOffset(0, 0, 0, 0),
                    normal = { textColor = colour }
                };

            _title = Label(FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            _pauseTitle = Label(FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            _subtitle = Label(FontStyle.Normal, TextAnchor.MiddleCenter, Accent);
            _heading = Label(FontStyle.Bold, TextAnchor.MiddleLeft, Accent);
            _section = Label(FontStyle.Bold, TextAnchor.MiddleLeft, Accent);
            _text = Label(FontStyle.Normal, TextAnchor.MiddleLeft, TextColour);
            _value = Label(FontStyle.Normal, TextAnchor.MiddleCenter, Color.white);
            _hint = Label(FontStyle.Normal, TextAnchor.MiddleCenter, MutedText);
            _action = Label(FontStyle.Normal, TextAnchor.MiddleLeft, TextColour);

            _button = ButtonStyle(new Color(0.1f, 0.13f, 0.18f, 0.95f), new Color(0.16f, 0.3f, 0.42f, 0.97f),
                new Color(0.22f, 0.45f, 0.62f, 1f), TextColour);
            _smallButton = ButtonStyle(new Color(0.12f, 0.15f, 0.2f, 0.95f), new Color(0.18f, 0.3f, 0.4f, 0.97f),
                new Color(0.22f, 0.45f, 0.62f, 1f), TextColour);
            _toggleOn = ButtonStyle(new Color(0.13f, 0.38f, 0.52f, 0.97f), new Color(0.18f, 0.47f, 0.63f, 1f),
                new Color(0.24f, 0.56f, 0.74f, 1f), Color.white);

            _keycap = new GUIStyle
            {
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold,
                clipping = TextClipping.Clip,
                normal = { background = MakeTexture(new Color(0.15f, 0.18f, 0.24f, 1f)), textColor = Color.white }
            };

            _sliderTrack = new GUIStyle();
            Texture2D thumb = MakeTexture(Accent);
            _thumb = new GUIStyle
            {
                normal = { background = thumb },
                hover = { background = MakeTexture(new Color(0.75f, 0.93f, 1f)) },
                active = { background = MakeTexture(Color.white) }
            };
        }

        GUIStyle ButtonStyle(Color normal, Color hover, Color active, Color text) =>
            new GUIStyle
            {
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold,
                clipping = TextClipping.Clip,
                normal = { background = MakeTexture(normal), textColor = text },
                hover = { background = MakeTexture(hover), textColor = Color.white },
                active = { background = MakeTexture(active), textColor = Color.white }
            };

        Texture2D MakeTexture(Color colour)
        {
            var texture = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            texture.SetPixel(0, 0, colour);
            texture.Apply();
            _textures.Add(texture);
            return texture;
        }
    }
}
