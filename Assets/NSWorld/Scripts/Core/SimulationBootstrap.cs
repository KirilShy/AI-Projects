using System.Collections.Generic;
using UnityEngine;

namespace NSWorld.Core
{
    /// <summary>
    /// Scene entry point. Builds the <see cref="SimulationContext"/>, then initialises every
    /// <see cref="ISimulationSystem"/> beneath it in declared order and shuts them down in reverse.
    ///
    /// Runs at execution order -1000 so that any MonoBehaviour reaching for
    /// <see cref="SimulationContext.Current"/> in its own Start() finds a fully wired context.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    [AddComponentMenu("NS World/Core/Simulation Bootstrap")]
    [RequireComponent(typeof(SimulationClock))]
    public sealed class SimulationBootstrap : MonoBehaviour
    {
        [SerializeField] SimulationSettings settings;
        [Tooltip("Discover systems anywhere in the loaded scenes rather than only in this object's " +
                 "children. Required for systems that must live elsewhere, such as the camera rig.")]
        [SerializeField] bool discoverSceneWide = true;
        [Tooltip("When populated, only these are used and discovery is skipped.")]
        [SerializeField] List<MonoBehaviour> explicitSystems = new List<MonoBehaviour>();

        readonly List<ISimulationSystem> _systems = new List<ISimulationSystem>();

        public SimulationContext Context { get; private set; }
        public SimulationSettings Settings => settings;

        void Awake()
        {
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<SimulationSettings>();
                Debug.LogWarning("[NSWorld] No SimulationSettings assigned — using defaults.");
            }

            if (settings.deterministicEntityIds) EntityId.ResetSequence();
            Random.InitState(settings.seed);

            SimulationClock clock = GetComponent<SimulationClock>();
            clock.EnsureInitialized();
            Context = new SimulationContext(clock, new EventBus(), new WorldState());
            SimulationContext.Current = Context;
            Context.RegisterService(settings);

            CollectSystems();
            InitializeSystems();

            clock.HourChanged += OnHourChanged;
            clock.DayChanged += OnDayChanged;
            Context.World.Entities.EntityRegistered += OnEntityRegistered;
            Context.World.Entities.EntityUnregistered += OnEntityUnregistered;
        }

        void CollectSystems()
        {
            _systems.Clear();

            if (explicitSystems.Count > 0)
            {
                for (int i = 0; i < explicitSystems.Count; i++)
                    if (explicitSystems[i] is ISimulationSystem system) _systems.Add(system);
            }
            else
            {
                // Inactive objects are included so a system can ship disabled and be switched on by
                // a scenario. The scene-wide scan runs once, at start-up.
                MonoBehaviour[] candidates = discoverSceneWide
                    ? FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include,
                        FindObjectsSortMode.None)
                    : GetComponentsInChildren<MonoBehaviour>(true);

                for (int i = 0; i < candidates.Length; i++)
                    if (candidates[i] is ISimulationSystem system) _systems.Add(system);
            }

            _systems.Sort((a, b) => a.InitializationOrder.CompareTo(b.InitializationOrder));
        }

        void InitializeSystems()
        {
            for (int i = 0; i < _systems.Count; i++)
            {
                try
                {
                    _systems[i].Initialize(Context);
                    if (settings.logSystemStartup)
                        Debug.Log($"[NSWorld] Initialised {_systems[i].GetType().Name}");
                }
                catch (System.Exception e)
                {
                    Debug.LogError($"[NSWorld] {_systems[i].GetType().Name} failed to initialise.");
                    Debug.LogException(e);
                }
            }
        }

        void OnHourChanged(SimulationTime time) => Context.Events.Publish(new HourElapsedEvent(time));
        void OnDayChanged(int day) => Context.Events.Publish(new DayElapsedEvent(day));

        void OnEntityRegistered(ISimulationEntity e) =>
            Context.Events.Publish(new EntityRegisteredEvent(e.Id, e.Kind));

        void OnEntityUnregistered(ISimulationEntity e) =>
            Context.Events.Publish(new EntityUnregisteredEvent(e.Id, e.Kind));

        void OnDestroy()
        {
            for (int i = _systems.Count - 1; i >= 0; i--)
            {
                try { _systems[i].Shutdown(); }
                catch (System.Exception e) { Debug.LogException(e); }
            }
            _systems.Clear();

            if (Context != null)
            {
                Context.Clock.HourChanged -= OnHourChanged;
                Context.Clock.DayChanged -= OnDayChanged;
                Context.World.Entities.EntityRegistered -= OnEntityRegistered;
                Context.World.Entities.EntityUnregistered -= OnEntityUnregistered;
                Context.Events.Clear();
            }

            if (SimulationContext.Current == Context) SimulationContext.Current = null;
        }
    }
}
