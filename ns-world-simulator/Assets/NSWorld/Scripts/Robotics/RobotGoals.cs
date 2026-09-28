using System.Collections.Generic;
using NSWorld.Agents;
using NSWorld.Core;
using NSWorld.World;
using UnityEngine;

namespace NSWorld.Robotics
{
    /// <summary>
    /// "Do the best job on the board that I can do and can afford." This is the robot's bid: every
    /// reconsider, it scores the open tasks of its role by priority, travel distance and how long the
    /// task has waited, rejecting any it could not finish and still reach a dock on its battery.
    /// </summary>
    public sealed class ServiceTaskGoal : IGoal
    {
        readonly RobotBrain _brain;
        readonly ServiceTaskAction _action = new ServiceTaskAction();
        SimulationTask _best;
        float _bestScore;

        public ServiceTaskGoal(RobotBrain brain) => _brain = brain;

        public string Id => "robot:service";

        public static string FailedKey(SimulationTask task) => $"failed-task:{task.Id}";

        public string Describe(AgentContext context)
        {
            if (context.Agent.Actions?.Current is ServiceTaskAction running && running.Task != null)
            {
                SimulationTask task = running.Task;
                return task.Kind == TaskKind.Deliver
                    ? $"#{task.Id} {task.LocationName} → {task.DestinationName}"
                    : $"#{task.Id} {task.Description}";
            }
            return "looking for work";
        }

        public float Evaluate(AgentContext context)
        {
            _best = null;
            _bestScore = 0f;
            TaskBoard board = _brain.Board;
            if (board == null) return 0f;

            // Finish what you started. A job in progress is claimed, so it is not among the open jobs
            // scored below; without this the goal would score zero whenever nothing else was open and
            // the robot would drop its job for patrol. Only an urgent recharge (1.6) outranks it.
            if (context.Agent.Actions?.Current is ServiceTaskAction running && running.Task != null &&
                running.Task.State == TaskState.Claimed && running.Task.Claimant == context.Agent.Id)
                return 1.2f;

            SimulationTask assigned = _brain.AssignedTask;
            if (assigned != null)
            {
                if (assigned.State == TaskState.Open)
                {
                    _best = assigned;
                    _bestScore = 1.3f; // above any bid, below an urgent recharge (1.6)
                    return _bestScore;
                }
                _brain.ClearAssignment();
            }

            float battery = context.Needs.Get(NeedType.Battery);
            IReadOnlyList<SimulationTask> open = board.Open;
            for (int i = 0; i < open.Count; i++)
            {
                SimulationTask task = open[i];
                if (task.State != TaskState.Open || !_brain.CanDo(task.Kind)) continue;
                if (context.Memory.TryRecall(FailedKey(task), out _)) continue;
                // Fresh jobs belong to the dispatcher while it is online; bid only on what it leaves.
                if (Time.realtimeSinceStartup - task.PostedRealTime < LlmDispatcher.FirstPickSeconds) continue;

                float distance = Planar(context.Position, task.Location);
                if (task.Kind == TaskKind.Deliver) distance += Planar(task.Location, task.Destination);
                if (!_brain.CanAfford(battery, distance, task.WorkSeconds)) continue;

                float age = Mathf.Min(0.25f, (float)task.AgeHours(context.Now) * 0.12f);
                // Proximity matters as much as priority: a fleet that crosses the city for routine work
                // leaves the litter next door waiting.
                float score = 0.35f + 0.35f * task.Priority + 0.5f * (1f - Mathf.Clamp01(distance / 200f)) + age;
                if (score <= _bestScore) continue;
                _bestScore = score;
                _best = task;
            }
            return _bestScore;
        }

        public bool BuildPlan(AgentContext context, List<AgentAction> plan)
        {
            if (_best == null || _best.State != TaskState.Open) return false;
            plan.Add(_action.Configure(_best, _brain.Board, _brain.Body, _brain.Speed));

            // Keep the dispatcher's reason only while doing the job it assigned.
            if (_best == _brain.AssignedTask) _brain.ClearAssignment();
            else context.Clear(LlmDispatcher.ReasonKey);
            return true;
        }

        static float Planar(Vector3 a, Vector3 b)
        {
            a.y = 0f;
            b.y = 0f;
            return Vector3.Distance(a, b);
        }
    }

    /// <summary>Recharge: urgent when low, opportunistic when idle.</summary>
    public sealed class RechargeGoal : IGoal
    {
        readonly RobotBrain _brain;
        readonly ChargeAction _action = new ChargeAction();
        PointOfInterest _dock;

        public RechargeGoal(RobotBrain brain) => _brain = brain;

        public string Id => "robot:recharge";

        public string Describe(AgentContext context) =>
            _dock != null ? $"recharging at {_dock.DisplayName}" : "recharging";

        public float Evaluate(AgentContext context)
        {
            float battery = context.Needs.Get(NeedType.Battery);
            if (battery < 0.22f) return 1.6f;   // beats any job: a stranded robot helps nobody
            if (battery < 0.4f) return 0.75f;
            if (battery < 0.7f) return 0.2f;   // top up between jobs
            return 0f;
        }

        public bool BuildPlan(AgentContext context, List<AgentAction> plan)
        {
            _dock = _brain.FindDock(context.Position);
            if (_dock == null) return false;
            plan.Add(_action.Configure(_dock, _brain.Body, _brain.Speed));
            return true;
        }
    }

    /// <summary>Nothing on the board: roll around near home and stand by.</summary>
    public sealed class PatrolGoal : IGoal
    {
        readonly RobotBrain _brain;
        readonly PatrolAction _action = new PatrolAction();

        public PatrolGoal(RobotBrain brain) => _brain = brain;

        public string Id => "robot:patrol";
        public string Describe(AgentContext context) => "on standby near " +
                                                       (_brain.HomeDock != null ? _brain.HomeDock.DisplayName : "base");

        public float Evaluate(AgentContext context) => 0.1f;

        public bool BuildPlan(AgentContext context, List<AgentAction> plan)
        {
            Vector3 anchor = _brain.HomeDock != null ? _brain.HomeDock.EntrancePosition : context.Position;
            var offset = new Vector3((float)context.Random.NextDouble() * 2f - 1f, 0f,
                (float)context.Random.NextDouble() * 2f - 1f) * 22f;

            Vector3 target = anchor + offset;
            if (context.Navigation != null &&
                !context.Navigation.TryGetNavigablePoint(target, 6f, out target)) return false;

            float pause = 120f + (float)context.Random.NextDouble() * 240f;
            plan.Add(_action.Configure(target, _brain.Body, _brain.Speed * 0.7f, pause));
            return true;
        }
    }
}
