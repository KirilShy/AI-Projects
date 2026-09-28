namespace NSWorld.Agents
{
    public enum ActionStatus
    {
        NotStarted = 0,
        Running = 1,
        Success = 2,
        Failure = 3
    }

    /// <summary>
    /// One step of a plan. Actions are the only place that touches the body — everything above them
    /// deals in intent.
    ///
    /// The contract is deliberately small: begin, tick until it reports success or failure, then
    /// end. <see cref="OnEnd"/> always runs, including on interruption, which is what guarantees
    /// reservations (an occupied shop, a claimed task) are released rather than leaked.
    /// </summary>
    public abstract class AgentAction
    {
        public ActionStatus Status { get; private set; } = ActionStatus.NotStarted;
        public virtual string Name => GetType().Name;

        protected AgentContext Context { get; private set; }

        /// <summary>Simulated seconds this action has been running.</summary>
        protected float ElapsedSeconds { get; private set; }

        /// <summary>Abandon the action if it exceeds this many simulated seconds. 0 disables.</summary>
        protected virtual float TimeoutSeconds => 0f;

        public void Begin(AgentContext context)
        {
            Context = context;
            ElapsedSeconds = 0f;
            Status = ActionStatus.Running;
            OnBegin();
        }

        public ActionStatus Tick(float deltaSeconds)
        {
            if (Status != ActionStatus.Running) return Status;

            ElapsedSeconds += deltaSeconds;
            if (TimeoutSeconds > 0f && ElapsedSeconds > TimeoutSeconds)
            {
                Status = ActionStatus.Failure;
                return Status;
            }

            Status = OnTick(deltaSeconds);
            return Status;
        }

        /// <summary>Called exactly once per Begin, on completion, failure or interruption.</summary>
        public void End(bool interrupted)
        {
            if (Status == ActionStatus.NotStarted) return;
            OnEnd(interrupted);
            if (interrupted && Status == ActionStatus.Running) Status = ActionStatus.Failure;
            Context = null;
        }

        protected virtual void OnBegin() { }
        protected abstract ActionStatus OnTick(float deltaSeconds);
        protected virtual void OnEnd(bool interrupted) { }
    }
}
