using System.Collections.Generic;
using NSWorld.Core;
using NSWorld.Navigation;
using NSWorld.World;
using UnityEngine;

namespace NSWorld.Agents.Citizens
{
    /// <summary>
    /// Populates the district.
    ///
    /// Citizens start at their homes with a workplace assigned, so from the first tick the
    /// population has a reason to be where it is. Spawning is seeded, which means a given seed
    /// always produces the same people in the same places — the precondition for comparing two AI
    /// policies on the same city rather than on two different ones.
    /// </summary>
    [AddComponentMenu("NS World/Agents/Citizen Spawner")]
    public sealed class CitizenSpawner : MonoBehaviour, ISimulationSystem
    {
        [SerializeField] AgentDefinition citizenDefinition;
        [SerializeField] DailySchedule defaultSchedule;
        [Tooltip("Overrides SimulationSettings.citizenCount when set above zero.")]
        [SerializeField] int overrideCount;

        readonly List<Agent> _spawned = new List<Agent>();

        SimulationContext _context;
        CitizenFactory _factory;
        Transform _root;

        // After the district (0) and its NavMesh bake, so agents land on navigable ground.
        public int InitializationOrder => 100;

        public IReadOnlyList<Agent> Spawned => _spawned;

        public void Initialize(SimulationContext context)
        {
            _context = context;
            context.RegisterService(this);

            if (citizenDefinition == null)
            {
                Debug.LogError("[NSWorld] CitizenSpawner has no AgentDefinition assigned.");
                return;
            }

            _factory = new CitizenFactory();
            _root = new GameObject("Citizens").transform;
            _root.SetParent(transform, false);

            SimulationSettings settings = context.GetService<SimulationSettings>();
            int count = overrideCount > 0 ? overrideCount : settings != null ? settings.citizenCount : 8;
            int seed = settings != null ? settings.seed : 0;

            Spawn(count, seed);
        }

        public void Shutdown()
        {
            _spawned.Clear();
            _context = null;
        }

        public void Spawn(int count, int seed)
        {
            var random = new System.Random(seed ^ 0x5F3A);
            var registry = _context.GetService<PoiRegistry>();
            _context.TryGetService(out INavigationService navigation);

            List<PointOfInterest> homes = registry != null
                ? registry.FindAll(PoiType.Residence)
                : new List<PointOfInterest>();
            List<PointOfInterest> workplaces = registry != null
                ? registry.FindAll(PoiType.Workplace)
                : new List<PointOfInterest>();

            if (homes.Count == 0)
            {
                Debug.LogWarning("[NSWorld] No residences in the district — citizens will start at " +
                                 "the district centre and wander.");
            }

            for (int i = 0; i < count; i++)
            {
                PointOfInterest home = homes.Count > 0 ? homes[random.Next(homes.Count)] : null;
                Vector3 position = home != null
                    ? home.EntrancePosition
                    : _context.World.DistrictBounds.center;

                if (navigation != null &&
                    navigation.TryGetNavigablePoint(position, 8f, out Vector3 snapped))
                    position = snapped;
                else if (navigation is { IsReady: true })
                    Debug.LogWarning($"[NSWorld] Citizen {i} spawn point is off the NavMesh.");

                Agent agent = _factory.Create(citizenDefinition, defaultSchedule, position, _root,
                    $"Citizen_{i:00}", i);

                agent.Initialize(_context, citizenDefinition);
                if (agent.Context != null)
                {
                    agent.Context.Home = home;
                    agent.Context.Workplace = workplaces.Count > 0
                        ? workplaces[random.Next(workplaces.Count)]
                        : null;
                }

                _spawned.Add(agent);
            }

            Debug.Log($"[NSWorld] Spawned {_spawned.Count} citizens " +
                      $"({homes.Count} homes, {workplaces.Count} workplaces available).");
        }
    }
}
