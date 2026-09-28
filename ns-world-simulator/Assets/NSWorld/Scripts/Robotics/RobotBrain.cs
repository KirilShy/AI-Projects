using System.Collections.Generic;
using NSWorld.Agents;
using NSWorld.Core;
using NSWorld.World;
using UnityEngine;

namespace NSWorld.Robotics
{
    /// <summary>
    /// A robot's goal provider: its job (bid on tasks of its role), its upkeep (recharge), and what it
    /// does with spare time (patrol). The same composition as a citizen's brain — a CleanerBot is an
    /// <see cref="Agent"/> with different goals, not a different kind of object.
    /// </summary>
    [AddComponentMenu("NS World/Robotics/Robot Brain")]
    public sealed class RobotBrain : MonoBehaviour, IGoalProvider
    {
        [SerializeField] RobotRole role;

        readonly List<IGoal> _goals = new List<IGoal>(3);
        AgentContext _context;

        public RobotRole Role => role;
        public TaskBoard Board { get; private set; }
        public RobotBody Body { get; private set; }
        public PointOfInterest HomeDock { get; set; }
        public float Speed { get; private set; } = 1.4f;

        /// <summary>A job handed down by the dispatcher; outranks the robot's own bids until taken.</summary>
        public SimulationTask AssignedTask { get; private set; }

        public void Configure(RobotRole robotRole, float speed)
        {
            role = robotRole;
            Speed = speed;
        }

        public void CollectGoals(AgentContext context, List<IGoal> goals)
        {
            if (_goals.Count == 0) Build(context);
            goals.AddRange(_goals);
        }

        void Build(AgentContext context)
        {
            _context = context;
            Board = context.Simulation.GetService<TaskBoard>();
            Body = GetComponentInChildren<RobotBody>();

            _goals.Add(new ServiceTaskGoal(this));
            _goals.Add(new RechargeGoal(this));
            _goals.Add(new PatrolGoal(this));
        }

        /// <summary>
        /// Accepts a dispatcher assignment if this robot can actually do it and afford it, and makes
        /// the robot reconsider at once. The dispatcher's word is advice that passes the same checks
        /// as the robot's own bids — never an override of safety.
        /// </summary>
        public bool Assign(SimulationTask task, string reason)
        {
            if (_context == null || task == null || task.State != TaskState.Open || !CanDo(task.Kind)) return false;
            // Picked up a job of its own while the dispatcher was thinking: the assignment is stale.
            if (_context.Agent.Actions?.Current is ServiceTaskAction) return false;

            Vector3 from = _context.Position;
            from.y = task.Location.y;
            float distance = Vector3.Distance(from, task.Location);
            if (task.Kind == TaskKind.Deliver) distance += Vector3.Distance(task.Location, task.Destination);
            if (!CanAfford(_context.Needs.Get(NeedType.Battery), distance, task.WorkSeconds)) return false;

            AssignedTask = task;
            _context.Set(LlmDispatcher.ReasonKey, reason);
            GetComponent<Agent>().Reconsider();
            return true;
        }

        public void ClearAssignment() => AssignedTask = null;

        public bool CanDo(TaskKind kind) => role switch
        {
            RobotRole.Cleaner => kind == TaskKind.CleanLitter || kind == TaskKind.EmptyBin,
            RobotRole.Delivery => kind == TaskKind.Deliver,
            _ => kind == TaskKind.RepairStreetLight
        };

        /// <summary>
        /// Enough charge to travel <paramref name="distance"/>, work, and still reach a dock with a
        /// reserve — the check that stops robots dying mid-street.
        /// </summary>
        public bool CanAfford(float battery, float distance, float workSeconds)
        {
            const float reserve = 0.12f;
            const float dockAllowanceMetres = 150f;
            float workHours = workSeconds / 3600f * (role == RobotRole.Delivery ? 2f : 1f);
            float cost = (distance + dockAllowanceMetres) * RobotPower.DrainPerMetre +
                         workHours * RobotPower.WorkDrainPerHour;
            return battery - cost > reserve;
        }

        /// <summary>The closest charging dock with a free pad (or the closest at all, if none are free).</summary>
        public PointOfInterest FindDock(Vector3 from)
        {
            var places = _context?.Places;
            if (places == null) return HomeDock;
            PointOfInterest free = places.FindNearest(PoiType.ChargingDock, from, dock => dock.HasSpace);
            return free != null ? free : places.FindNearest(PoiType.ChargingDock, from);
        }
    }
}
