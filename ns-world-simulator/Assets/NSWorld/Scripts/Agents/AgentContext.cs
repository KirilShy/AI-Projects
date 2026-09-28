using System.Collections.Generic;
using NSWorld.Core;
using NSWorld.Navigation;
using NSWorld.World;
using UnityEngine;

namespace NSWorld.Agents
{
    /// <summary>
    /// Everything an agent's parts share: its identity, its body, its drives, its beliefs, and the
    /// services it can reach.
    ///
    /// Sensors, goals, actions and decision providers all receive this rather than a reference to
    /// the agent MonoBehaviour, which keeps them testable in isolation and stops them reaching for
    /// arbitrary Unity components.
    /// </summary>
    public sealed class AgentContext
    {
        readonly Dictionary<string, object> _blackboard = new Dictionary<string, object>();

        public AgentContext(Agent agent, SimulationContext simulation, AgentDefinition definition,
            ILocomotion locomotion)
        {
            Agent = agent;
            Simulation = simulation;
            Definition = definition;
            Locomotion = locomotion;

            Needs = new NeedSet();
            Needs.Configure(definition != null ? definition.needs : null);

            Memory = new AgentMemory { Capacity = definition != null ? definition.memoryCapacity : 48 };

            simulation.TryGetService(out INavigationService navigation);
            Navigation = navigation;
            simulation.TryGetService(out PoiRegistry poiRegistry);
            Places = poiRegistry;

            Random = new System.Random(agent != null ? agent.GetInstanceID() : 0);
        }

        public Agent Agent { get; }
        public SimulationContext Simulation { get; }
        public AgentDefinition Definition { get; }
        public ILocomotion Locomotion { get; }
        public INavigationService Navigation { get; }
        public PoiRegistry Places { get; }
        public NeedSet Needs { get; }
        public AgentMemory Memory { get; }

        /// <summary>Per-agent RNG so variation is reproducible for a given seed.</summary>
        public System.Random Random { get; }

        public SimulationTime Now => Simulation.Clock.Now;
        public Vector3 Position => Agent != null ? Agent.Position : Vector3.zero;

        // --- long-lived assignments, written once at spawn -------------------------------------
        public PointOfInterest Home { get; set; }
        public PointOfInterest Workplace { get; set; }

        // --- free-form blackboard ---------------------------------------------------------------
        public void Set<T>(string key, T value) => _blackboard[key] = value;

        public bool TryGet<T>(string key, out T value)
        {
            if (_blackboard.TryGetValue(key, out object raw) && raw is T typed)
            {
                value = typed;
                return true;
            }
            value = default;
            return false;
        }

        public T Get<T>(string key, T fallback = default) => TryGet(key, out T value) ? value : fallback;
        public void Clear(string key) => _blackboard.Remove(key);
    }
}
