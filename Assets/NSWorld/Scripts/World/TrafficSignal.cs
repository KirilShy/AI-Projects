using System;
using System.Collections.Generic;
using NSWorld.Core;
using UnityEngine;

namespace NSWorld.World
{
    public enum SignalState
    {
        Red = 0,
        Amber = 1,
        Green = 2
    }

    /// <summary>Which approach a signal head governs. Phase 3 vehicles bind to these.</summary>
    public enum SignalApproach
    {
        NorthSouth = 0,
        EastWest = 1,
        Pedestrian = 2
    }

    /// <summary>
    /// One signal head. State is owned by its <see cref="TrafficSignalController"/> — heads never
    /// run their own timers, which is what keeps an intersection from ever showing two greens.
    /// </summary>
    [AddComponentMenu("NS World/World/Traffic Signal")]
    public sealed class TrafficSignal : MonoBehaviour
    {
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [SerializeField] SignalApproach approach = SignalApproach.NorthSouth;
        [SerializeField] Renderer redLamp;
        [SerializeField] Renderer amberLamp;
        [SerializeField] Renderer greenLamp;
        [SerializeField] float lampIntensity = 5f;

        MaterialPropertyBlock _block;

        public SignalApproach Approach => approach;
        public SignalState State { get; private set; } = SignalState.Red;

        /// <summary>Raised on every change — agents subscribe rather than polling each tick.</summary>
        public event Action<TrafficSignal, SignalState> StateChanged;

        void Awake() => _block = new MaterialPropertyBlock();

        public void Configure(SignalApproach signalApproach, Renderer red, Renderer amber, Renderer green)
        {
            approach = signalApproach;
            redLamp = red;
            amberLamp = amber;
            greenLamp = green;
            _block ??= new MaterialPropertyBlock();
            Refresh();
        }

        public void SetState(SignalState state)
        {
            if (State == state) return;
            State = state;
            Refresh();
            StateChanged?.Invoke(this, state);
        }

        void Refresh()
        {
            SetLamp(redLamp, State == SignalState.Red, new Color(1f, 0.16f, 0.16f));
            SetLamp(amberLamp, State == SignalState.Amber, new Color(1f, 0.68f, 0.12f));
            SetLamp(greenLamp, State == SignalState.Green, new Color(0.2f, 1f, 0.45f));
        }

        void SetLamp(Renderer lamp, bool lit, Color color)
        {
            if (lamp == null) return;
            lamp.GetPropertyBlock(_block);
            _block.SetColor(EmissionColorId, lit ? color * lampIntensity : color * 0.03f);
            lamp.SetPropertyBlock(_block);
        }
    }

    /// <summary>
    /// Intersection controller. Runs a fixed-phase cycle on simulated time — so it slows down and
    /// speeds up with the clock, and pauses when the simulation pauses.
    ///
    /// v0.1 is fixed-time. The <see cref="SetPhaseDurations"/> hook is where an adaptive or
    /// Python-controlled policy plugs in for Phase 3/5 without restructuring anything.
    /// </summary>
    [AddComponentMenu("NS World/World/Traffic Signal Controller")]
    public sealed class TrafficSignalController : MonoBehaviour
    {
        [SerializeField] List<TrafficSignal> signals = new List<TrafficSignal>();

        // Real seconds, not simulated: vehicles and pedestrians move at real-world speed while the
        // clock runs many times faster, so signals timed on the sim clock would strobe.
        [Header("Phase durations (real seconds)")]
        [SerializeField] float greenSeconds = 16f;
        [SerializeField] float amberSeconds = 3f;
        [SerializeField] float allRedSeconds = 2f;
        [Tooltip("Offset so neighbouring intersections do not switch in lockstep.")]
        [SerializeField] float phaseOffsetSeconds;

        enum Phase { NorthSouthGreen, NorthSouthAmber, ClearanceA, EastWestGreen, EastWestAmber, ClearanceB }

        SimulationContext _context;
        Phase _phase = Phase.NorthSouthGreen;
        float _phaseTimer;

        void Start()
        {
            _context = SimulationContext.Current;
            if (signals.Count == 0) signals.AddRange(GetComponentsInChildren<TrafficSignal>());
            _phaseTimer = -phaseOffsetSeconds;
            ApplyPhase();
        }

        void Update()
        {
            if (_context != null && _context.Clock.Paused) return;

            _phaseTimer += Time.deltaTime;
            if (_phaseTimer < CurrentPhaseDuration()) return;

            _phaseTimer = 0f;
            _phase = (Phase)(((int)_phase + 1) % 6);
            ApplyPhase();
        }

        /// <summary>The light currently shown to traffic arriving along <paramref name="approach"/>.</summary>
        public SignalState StateFor(SignalApproach approach) => approach switch
        {
            SignalApproach.NorthSouth => _phase switch
            {
                Phase.NorthSouthGreen => SignalState.Green,
                Phase.NorthSouthAmber => SignalState.Amber,
                _ => SignalState.Red
            },
            SignalApproach.EastWest => _phase switch
            {
                Phase.EastWestGreen => SignalState.Green,
                Phase.EastWestAmber => SignalState.Amber,
                _ => SignalState.Red
            },
            _ => _phase == Phase.EastWestGreen ? SignalState.Green : SignalState.Red
        };

        public void RegisterSignal(TrafficSignal signal)
        {
            if (signal != null && !signals.Contains(signal)) signals.Add(signal);
        }

        public void SetPhaseDurations(float green, float amber, float clearance)
        {
            greenSeconds = Mathf.Max(1f, green);
            amberSeconds = Mathf.Max(0.5f, amber);
            allRedSeconds = Mathf.Max(0f, clearance);
        }

        public void SetPhaseOffset(float seconds) => phaseOffsetSeconds = seconds;

        float CurrentPhaseDuration() => _phase switch
        {
            Phase.NorthSouthGreen => greenSeconds,
            Phase.EastWestGreen => greenSeconds,
            Phase.NorthSouthAmber => amberSeconds,
            Phase.EastWestAmber => amberSeconds,
            _ => allRedSeconds
        };

        void ApplyPhase()
        {
            SignalState northSouth = StateFor(SignalApproach.NorthSouth);
            SignalState eastWest = StateFor(SignalApproach.EastWest);
            // Pedestrians cross the road that is stopped: they walk during the *other* axis's green.
            SignalState pedestrian = StateFor(SignalApproach.Pedestrian);

            for (int i = 0; i < signals.Count; i++)
            {
                TrafficSignal signal = signals[i];
                if (signal == null) continue;
                signal.SetState(signal.Approach switch
                {
                    SignalApproach.NorthSouth => northSouth,
                    SignalApproach.EastWest => eastWest,
                    _ => pedestrian
                });
            }
        }
    }
}
