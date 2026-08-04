using System;
using UnityEngine;

namespace NSWorld.Core
{
    /// <summary>
    /// Owns simulated time and drives the <see cref="TickScheduler"/>.
    ///
    /// Real time and simulation time are decoupled deliberately: the whole world reads
    /// <see cref="Now"/>, never <c>UnityEngine.Time</c>, so pausing, fast-forwarding to 100x for
    /// training runs, or stepping deterministically in headless mode are all the same mechanism.
    /// </summary>
    [DefaultExecutionOrder(-900)]
    [AddComponentMenu("NS World/Core/Simulation Clock")]
    public sealed class SimulationClock : MonoBehaviour
    {
        [Header("Start")]
        [Tooltip("Hour of day the simulation begins at.")]
        [Range(0f, 24f)] [SerializeField] float startHour = 7f;
        [SerializeField] int startDay;

        [Header("Rate")]
        [Tooltip("Simulated minutes that pass per real second. 1 = a 24h day takes 24 real minutes.")]
        [SerializeField] float minutesPerRealSecond = 1f;
        [SerializeField] bool paused;

        [Header("Determinism")]
        [Tooltip("Fixed step in real seconds, used instead of frame delta. For headless/ML runs.")]
        [SerializeField] bool useFixedStep;
        [SerializeField] float fixedStepSeconds = 1f / 60f;

        public SimulationTime Now { get; private set; }

        public TickScheduler Ticks { get; } = new TickScheduler();

        /// <summary>Simulated seconds elapsing per real second. Zero while paused.</summary>
        public float TimeScale => paused ? 0f : minutesPerRealSecond * 60f;

        public float MinutesPerRealSecond
        {
            get => minutesPerRealSecond;
            set => minutesPerRealSecond = Mathf.Clamp(value, 0f, 3600f);
        }

        public bool Paused
        {
            get => paused;
            set
            {
                if (paused == value) return;
                paused = value;
                PauseStateChanged?.Invoke(paused);
            }
        }

        public event Action<SimulationTime> Ticked;
        public event Action<SimulationTime> HourChanged;
        public event Action<int> DayChanged;
        public event Action<bool> PauseStateChanged;

        bool _initialized;

        void Awake() => EnsureInitialized();

        /// <summary>
        /// Idempotent start-of-run setup. The bootstrap calls this before building the context so
        /// systems never observe a clock sitting at 00:00 during their first Initialize().
        /// </summary>
        public void EnsureInitialized()
        {
            if (_initialized) return;
            _initialized = true;
            Now = SimulationTime.FromDayAndHour(startDay, startHour);
        }

        void Update()
        {
            float realDelta = useFixedStep ? fixedStepSeconds : Time.deltaTime;
            Advance(realDelta);
        }

        /// <summary>
        /// Advances the world by one real-time step. Public so headless drivers and tests can pump
        /// the simulation without a Unity update loop.
        /// </summary>
        public void Advance(float realDeltaSeconds)
        {
            SimulationTime previous = Now;

            double simDelta = realDeltaSeconds * TimeScale;
            if (simDelta > 0.0) Now = Now.Plus(simDelta);

            Ticks.Tick(Now, realDeltaSeconds);
            Ticked?.Invoke(Now);

            if (simDelta <= 0.0) return;
            if (Now.Hour != previous.Hour) HourChanged?.Invoke(Now);
            if (Now.Day != previous.Day) DayChanged?.Invoke(Now.Day);
        }

        /// <summary>Jumps time forward without simulating the interval. Used by debug tooling.</summary>
        public void SkipToHour(float hour)
        {
            double delta = Now.SecondsUntilHour(hour);
            SimulationTime previous = Now;
            Now = Now.Plus(delta);
            if (Now.Hour != previous.Hour) HourChanged?.Invoke(Now);
            if (Now.Day != previous.Day) DayChanged?.Invoke(Now.Day);
        }

        void OnDestroy() => Ticks.Clear();
    }
}
