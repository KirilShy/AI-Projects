using System;
using System.Collections.Generic;

namespace NSWorld.Agents
{
    /// <summary>
    /// Executes a plan: an ordered list of actions, one at a time, stopping on the first failure.
    ///
    /// Failure is a first-class outcome. When an action fails the plan is abandoned and the agent is
    /// asked to think again — which is exactly what you want when a shop closed, a route became
    /// blocked, or a robot's battery died halfway through a delivery.
    /// </summary>
    public sealed class ActionRunner
    {
        readonly List<AgentAction> _plan = new List<AgentAction>();
        readonly AgentContext _context;

        int _index = -1;

        public ActionRunner(AgentContext context) => _context = context;

        public AgentAction Current => _index >= 0 && _index < _plan.Count ? _plan[_index] : null;
        public bool IsIdle => Current == null;
        public int Remaining => _plan.Count - Math.Max(_index, 0);
        public ActionStatus LastStatus { get; private set; } = ActionStatus.NotStarted;

        /// <summary>Fired when an action finishes, successfully or not.</summary>
        public event Action<AgentAction, ActionStatus> ActionFinished;

        /// <summary>Replaces the current plan, interrupting whatever was running.</summary>
        public void SetPlan(List<AgentAction> actions)
        {
            Abort();

            _plan.Clear();
            if (actions != null) _plan.AddRange(actions);

            _index = _plan.Count > 0 ? 0 : -1;
            if (_index >= 0) _plan[_index].Begin(_context);
        }

        public void Abort()
        {
            AgentAction current = Current;
            current?.End(interrupted: true);
            _plan.Clear();
            _index = -1;
        }

        public void Tick(float deltaSeconds)
        {
            AgentAction current = Current;
            if (current == null) return;

            ActionStatus status = current.Tick(deltaSeconds);
            if (status == ActionStatus.Running) return;

            current.End(interrupted: false);
            LastStatus = status;
            ActionFinished?.Invoke(current, status);

            if (status == ActionStatus.Failure)
            {
                _plan.Clear();
                _index = -1;
                return;
            }

            _index++;
            if (_index < _plan.Count) _plan[_index].Begin(_context);
            else { _plan.Clear(); _index = -1; }
        }
    }
}
