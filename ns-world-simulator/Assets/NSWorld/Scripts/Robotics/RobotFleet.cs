using System.Collections.Generic;
using NSWorld.Agents;
using NSWorld.Core;
using NSWorld.World;
using UnityEngine;

namespace NSWorld.Robotics
{
    /// <summary>
    /// Commissions the robot fleet: spawns each robot on a charging dock, assigns it that dock as home,
    /// and staggers starting charge so the fleet does not all head for a dock at the same moment.
    /// </summary>
    [AddComponentMenu("NS World/Robotics/Robot Fleet")]
    public sealed class RobotFleet : MonoBehaviour, ISimulationSystem
    {
        [Tooltip("Override SimulationSettings when set to zero or above; -1 uses the settings asset.")]
        [SerializeField] int cleanerOverride = -1;
        [SerializeField] int deliveryOverride = -1;
        [SerializeField] int repairOverride = -1;

        readonly List<Agent> _robots = new List<Agent>();
        SimulationContext _context;

        // After city services (60), which build the docks, and citizens (100).
        public int InitializationOrder => 120;

        public IReadOnlyList<Agent> Robots => _robots;

        public void Initialize(SimulationContext context)
        {
            _context = context;
            context.RegisterService(this);

            var services = context.GetService<CityServices>();
            if (services == null || services.Docks.Count == 0)
            {
                Debug.LogWarning("[NSWorld] RobotFleet found no charging docks — no robots commissioned.");
                return;
            }

            var settings = context.GetService<SimulationSettings>();
            int cleaners = cleanerOverride >= 0 ? cleanerOverride : settings != null ? settings.cleanerBotCount : 10;
            int couriers = deliveryOverride >= 0 ? deliveryOverride : settings != null ? settings.deliveryBotCount : 8;
            int repairers = repairOverride >= 0 ? repairOverride : settings != null ? settings.repairBotCount : 4;
            var random = new System.Random((settings != null ? settings.seed : 0) ^ 0x80B0);

            var factory = new RobotFactory();
            var root = new GameObject("Robots").transform;
            root.SetParent(transform, false);

            int index = 0;
            Spawn(RobotRole.Cleaner, cleaners, "CLN");
            Spawn(RobotRole.Delivery, couriers, "DLV");
            Spawn(RobotRole.Repair, repairers, "RPR");

            Debug.Log($"[NSWorld] Robot fleet: {cleaners} cleaners, {couriers} delivery, {repairers} repair " +
                      $"across {services.Docks.Count} docks.");

            void Spawn(RobotRole role, int count, string prefix)
            {
                AgentDefinition definition = RobotFactory.CreateDefinition(role);
                for (int i = 0; i < count; i++, index++)
                {
                    PointOfInterest dock = services.Docks[index % services.Docks.Count];
                    Vector3 position = dock.EntrancePosition +
                                       new Vector3((float)random.NextDouble() * 4f - 2f, 0f, (float)random.NextDouble() * 4f - 2f);
                    if (context.TryGetService(out Navigation.INavigationService navigation))
                        navigation.TryGetNavigablePoint(position, 4f, out position);

                    Agent robot = factory.Create(role, definition, position, root, $"{prefix}-{i + 1:00}", index);
                    robot.Initialize(context, definition);
                    if (robot.Context == null) continue;

                    robot.Context.Needs.Set(NeedType.Battery, 0.55f + (float)random.NextDouble() * 0.45f);
                    robot.GetComponent<RobotBrain>().HomeDock = dock;
                    _robots.Add(robot);
                }
            }
        }

        public void Shutdown()
        {
            _robots.Clear();
            _context = null;
        }
    }
}
