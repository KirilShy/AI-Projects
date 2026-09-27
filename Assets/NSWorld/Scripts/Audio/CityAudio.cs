using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NSWorld.Core;
using UnityEngine;

namespace NSWorld.Audio
{
    /// <summary>Interface sounds the menus can ask for.</summary>
    public enum UiSound
    {
        Click = 0,
        Hover = 1,
        Open = 2,
        Close = 3
    }

    /// <summary>
    /// The city's sound. Installs itself after the scene loads in any scene with a simulation, like the
    /// game menu, so the generated scene needs no audio wiring and there are no audio assets at all:
    /// every clip is synthesised on a worker thread at start-up and the city fades in once it is ready.
    ///
    /// The mix is done in code — there is no AudioMixer asset. Master volume is the listener volume;
    /// the world/ambience and interface buses are multipliers applied by the players. While a menu is
    /// open the world is ducked in level and muffled by a low-pass on the listener, which the interface
    /// sources bypass.
    ///
    /// Audio runs in real time, never at the simulation clock's rate: a 60× clock must not make an
    /// engine sound like a chipmunk. Only the ambience's time-of-day balance follows the clock.
    /// </summary>
    [AddComponentMenu("NS World/Audio/City Audio")]
    [DisallowMultipleComponent]
    public sealed class CityAudio : MonoBehaviour
    {
        const float LowAltitude = 8f;
        const float HighAltitude = 120f;
        const float DuckGain = 0.45f;
        const float DuckCutoff = 1100f;
        const float OpenCutoff = 22000f;
        const float DuckSeconds = 0.35f;
        const float StartFadeSeconds = 3f;
        const float ListenerCheckSeconds = 1f;
        const float HoverRepeatSeconds = 0.05f;

        static float _master = 1f;
        static float _world = 1f;
        static float _ui = 1f;

        /// <summary>The running instance, or null outside a simulation scene.</summary>
        public static CityAudio Instance { get; private set; }

        /// <summary>Overall level, 0–1. Applied as <see cref="AudioListener.volume"/>.</summary>
        public static float MasterVolume
        {
            get => _master;
            set => _master = Mathf.Clamp01(value);
        }

        /// <summary>Level of everything in the world — ambience, traffic, robots, people — 0–1.</summary>
        public static float WorldVolume
        {
            get => _world;
            set => _world = Mathf.Clamp01(value);
        }

        /// <summary>Level of menu clicks and whooshes, 0–1.</summary>
        public static float UiVolume
        {
            get => _ui;
            set => _ui = Mathf.Clamp01(value);
        }

        /// <summary>Set by the menu shell: ducks and muffles the world while true.</summary>
        public static bool MenuOpen { get; set; }

        /// <summary>Set by the menu shell while the camera is walking the streets in first person.</summary>
        public static bool FirstPersonWalk { get; set; }

        /// <summary>True once the clips are synthesised and the city is audible.</summary>
        public static bool IsReady => Instance != null && Instance._clips != null;

        /// <summary>Plays an interface sound. Safe to call at any time; does nothing until ready.</summary>
        public static void PlayUi(UiSound sound)
        {
            if (Instance != null) Instance.PlayUiSound(sound);
        }

        Task<List<ClipData>> _generation;
        ClipLibrary _clips;
        bool _failed;
        bool _loggedUpdateError;

        OneShotPool _events;
        OneShotPool _uiPool;
        AmbienceAudio _ambience;
        VehicleAudio _vehicles;
        RobotAudio _robots;
        FootstepAudio _footsteps;
        SignalAudio _signals;
        AudioClip _uiClick, _uiHover, _uiOpen, _uiClose;
        float _lastHover = float.NegativeInfinity;

        SimulationContext _context;
        bool _contextBound;
        Camera _listenerCamera;
        AudioListener _listener;
        AudioLowPassFilter _duckFilter;
        float _listenerCheckTimer;

        float _duck;
        float _startFade;
        float _appliedMaster = -1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            MenuOpen = false;
            FirstPersonWalk = false;
            // Only scenes that run a simulation get sound; test and tool scenes stay silent.
            if (FindAnyObjectByType<SimulationBootstrap>() == null) return;
            if (Instance != null || FindAnyObjectByType<CityAudio>() != null) return;

            var go = new GameObject("City Audio");
            DontDestroyOnLoad(go);
            go.AddComponent<CityAudio>();
        }

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            int rate = AudioSettings.outputSampleRate;
            if (rate < 22050 || rate > 96000) rate = 48000;
            uint seed = (uint)Environment.TickCount | 1u;
            try
            {
                _generation = Task.Run(() => ClipSynth.GenerateAll(rate, seed));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[NSWorld] City audio could not start its synthesiser: {e.Message}");
                _failed = true;
            }
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            _robots?.Bind(null);
            if (_duckFilter != null) _duckFilter.enabled = false;
            _clips?.Destroy();
            _clips = null;
        }

        void LateUpdate()
        {
            if (_failed) return;
            if (_clips == null && !TryFinishGeneration()) return;

            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);

            EnsureListener(dt);
            BindContext();

            if (!Mathf.Approximately(_appliedMaster, _master))
            {
                AudioListener.volume = _master;
                _appliedMaster = _master;
            }

            _duck = Mathf.MoveTowards(_duck, MenuOpen ? 1f : 0f, dt / DuckSeconds);
            float duck = _duck * _duck * (3f - 2f * _duck);
            ApplyDuckFilter(duck);
            _startFade = Mathf.MoveTowards(_startFade, 1f, dt / StartFadeSeconds);

            AudioEnvironment env = BuildEnvironment(dt, Mathf.Lerp(1f, DuckGain, duck) * _world * _startFade);

            try
            {
                _ambience.Update(env);
                _vehicles.Update(env);
                _robots.Update(env);
                _footsteps.Update(env, FirstPersonWalk && !MenuOpen);
                _signals.Update(env);
            }
            catch (Exception e)
            {
                // Sound must never take the simulation down; report once and keep going.
                if (!_loggedUpdateError)
                {
                    _loggedUpdateError = true;
                    Debug.LogWarning($"[NSWorld] City audio update failed: {e}");
                }
            }
        }

        // ---------------------------------------------------------------------------- start-up

        bool TryFinishGeneration()
        {
            if (_generation == null || !_generation.IsCompleted) return false;

            if (_generation.IsFaulted || _generation.IsCanceled)
            {
                Exception error = _generation.Exception != null ? _generation.Exception.GetBaseException() : null;
                Debug.LogWarning($"[NSWorld] City audio synthesis failed; the city will be silent. {error?.Message}");
                _generation = null;
                _failed = true;
                return false;
            }

            try
            {
                _clips = new ClipLibrary(_generation.Result);
                _generation = null;
                CreatePlayers();
                Debug.Log($"[NSWorld] City audio ready: {_clips.SampleCount * 4L / (1024 * 1024)} MB of synthesised sound.");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[NSWorld] City audio could not start; the city will be silent. {e.Message}");
                _generation = null;
                _failed = true;
                return false;
            }
        }

        void CreatePlayers()
        {
            Transform root = transform;
            _events = new OneShotPool(root, "World Event", 5, true, 5f, 110f, 40);
            _uiPool = new OneShotPool(root, "Interface", 3, false, 1f, 1f, 0, bypassListenerEffects: true);

            _ambience = new AmbienceAudio(root, _clips);
            _vehicles = new VehicleAudio(root, _clips, _events);
            _robots = new RobotAudio(root, _clips, _events);
            _footsteps = new FootstepAudio(root, _clips);
            _signals = new SignalAudio(root, _clips);

            _uiClick = _clips.Get(ClipNames.UiClick);
            _uiHover = _clips.Get(ClipNames.UiHover);
            _uiOpen = _clips.Get(ClipNames.UiOpen);
            _uiClose = _clips.Get(ClipNames.UiClose);
        }

        /// <summary>Re-points the players at a new simulation, e.g. after a scene reload.</summary>
        void BindContext()
        {
            SimulationContext current = SimulationContext.Current;
            if (_contextBound && current == _context) return;

            _contextBound = true;
            _context = current;
            _robots.Bind(current);
            _footsteps.Bind();
            _signals.Bind();
            _vehicles.ReleaseAll();
        }

        // ---------------------------------------------------------------------------- listener

        /// <summary>
        /// Exactly one enabled listener, on the camera the player sees through. Checked cheaply every
        /// frame for a camera switch, and fully once a second for stray listeners.
        /// </summary>
        void EnsureListener(float dt)
        {
            _listenerCheckTimer -= dt;
            Camera main = Camera.main;
            bool switched = main != null && main != _listenerCamera;
            if (!switched && _listenerCheckTimer > 0f) return;
            _listenerCheckTimer = ListenerCheckSeconds;

            if (main == null) main = _listenerCamera != null ? _listenerCamera : FindAnyObjectByType<Camera>();
            if (main == null) return;

            if (main != _listenerCamera || _listener == null)
            {
                _listenerCamera = main;
                _listener = main.GetComponent<AudioListener>();
                if (_listener == null) _listener = main.gameObject.AddComponent<AudioListener>();

                _duckFilter = main.GetComponent<AudioLowPassFilter>();
                if (_duckFilter == null) _duckFilter = main.gameObject.AddComponent<AudioLowPassFilter>();
                _duckFilter.cutoffFrequency = OpenCutoff;
                _duckFilter.lowpassResonanceQ = 1f;
                _duckFilter.enabled = false;
            }
            if (!_listener.enabled) _listener.enabled = true;

            AudioListener[] listeners = FindObjectsByType<AudioListener>();
            for (int i = 0; i < listeners.Length; i++)
                if (listeners[i] != _listener && listeners[i].enabled) listeners[i].enabled = false;
        }

        void ApplyDuckFilter(float duck)
        {
            if (_duckFilter == null) return;
            bool on = duck > 0.001f;
            if (_duckFilter.enabled != on) _duckFilter.enabled = on;
            if (on) _duckFilter.cutoffFrequency = OpenCutoff * Mathf.Pow(DuckCutoff / OpenCutoff, duck);
        }

        AudioEnvironment BuildEnvironment(float dt, float worldGain)
        {
            var env = new AudioEnvironment
            {
                Context = _context,
                DeltaTime = dt,
                Time = Time.unscaledTime,
                WorldGain = worldGain,
                HourOfDay = 12f,
                Light = 1f
            };

            Transform listener = _listener != null ? _listener.transform : null;
            env.ListenerPosition = listener != null ? listener.position : Vector3.zero;

            if (_context != null)
            {
                env.HourOfDay = _context.Now.HourOfDay;
                env.Light = Mathf.Clamp01(_context.World.AmbientLightLevel);
                env.Paused = _context.Clock != null && _context.Clock.Paused;
            }

            // The district is generated at y = 0.
            env.Height = Mathf.Max(0f, env.ListenerPosition.y);
            env.Altitude01 = Mathf.InverseLerp(LowAltitude, HighAltitude, env.Height);
            return env;
        }

        // ---------------------------------------------------------------------------------- UI

        void PlayUiSound(UiSound sound)
        {
            if (_uiPool == null) return;

            AudioClip clip;
            float volume;
            switch (sound)
            {
                case UiSound.Hover:
                    if (Time.unscaledTime - _lastHover < HoverRepeatSeconds) return;
                    _lastHover = Time.unscaledTime;
                    clip = _uiHover;
                    volume = 0.1f;
                    break;
                case UiSound.Open:
                    clip = _uiOpen;
                    volume = 0.3f;
                    break;
                case UiSound.Close:
                    clip = _uiClose;
                    volume = 0.22f;
                    break;
                default:
                    clip = _uiClick;
                    volume = 0.32f;
                    break;
            }
            _uiPool.Play(clip, Vector3.zero, volume * _ui, AudioRandom.Range(0.97f, 1.03f));
        }
    }
}
