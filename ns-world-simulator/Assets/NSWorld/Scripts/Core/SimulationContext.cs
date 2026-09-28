using System;
using System.Collections.Generic;
using UnityEngine;

namespace NSWorld.Core
{
    /// <summary>
    /// A system with a managed lifecycle. Implemented by MonoBehaviours placed under the bootstrap
    /// object; the bootstrap initialises them in <see cref="InitializationOrder"/> and tears them
    /// down in reverse.
    /// </summary>
    public interface ISimulationSystem
    {
        /// <summary>Lower runs first. Navigation and registries below 0, gameplay systems above.</summary>
        int InitializationOrder { get; }
        void Initialize(SimulationContext context);
        void Shutdown();
    }

    /// <summary>
    /// The composition root. Holds the clock, tick scheduler, event bus and world state, plus a
    /// service registry for everything else.
    ///
    /// <see cref="Current"/> exists so that MonoBehaviours dropped into a scene by hand can find
    /// their dependencies, but every system also accepts the context by injection — that is the
    /// path tests and headless drivers use.
    /// </summary>
    public sealed class SimulationContext
    {
        public static SimulationContext Current { get; internal set; }

        readonly Dictionary<Type, object> _services = new Dictionary<Type, object>();

        public SimulationClock Clock { get; }
        public TickScheduler Ticks { get; }
        public EventBus Events { get; }
        public WorldState World { get; }

        public SimulationContext(SimulationClock clock, EventBus events, WorldState world)
        {
            Clock = clock != null ? clock : throw new ArgumentNullException(nameof(clock));
            Ticks = clock.Ticks;
            Events = events ?? new EventBus();
            World = world ?? new WorldState();
        }

        public SimulationTime Now => Clock.Now;

        public void RegisterService<T>(T service) where T : class
        {
            if (service == null) return;
            _services[typeof(T)] = service;
        }

        public bool TryGetService<T>(out T service) where T : class
        {
            if (_services.TryGetValue(typeof(T), out object raw) && raw is T typed)
            {
                service = typed;
                return true;
            }
            service = null;
            return false;
        }

        /// <summary>Returns the service or null, logging once — a missing service is a wiring bug.</summary>
        public T GetService<T>() where T : class
        {
            if (TryGetService(out T service)) return service;
            Debug.LogError($"[NSWorld] Service '{typeof(T).Name}' is not registered.");
            return null;
        }

        public void UnregisterService<T>() where T : class => _services.Remove(typeof(T));

        public void RegisterTickable(ISimulationTickable tickable) => Ticks.Register(tickable);
        public void UnregisterTickable(ISimulationTickable tickable) => Ticks.Unregister(tickable);
    }
}
