using System.Collections.Generic;
using NSWorld.Core;
using NSWorld.Navigation;
using UnityEngine;
// Newer Unity 6 releases also define UnityEngine.EntityId; ours is the simulation identity.
using EntityId = NSWorld.Core.EntityId;

namespace NSWorld.Agents
{
    /// <summary>
    /// The one agent type in the simulation. Citizens, delivery robots, cleaner bots and (from
    /// Phase 3) vehicles are all this class — they differ only in the components attached to them:
    /// which sensors they carry, which goal providers feed them, which decision provider chooses,
    /// and which locomotion moves them.
    ///
    /// The tick is deliberately short and always the same:
    ///   1. drives decay with elapsed simulated time
    ///   2. sensors update beliefs
    ///   3. if the plan ended, failed, or the reconsider timer elapsed → collect goals, decide, plan
    ///   4. advance the current action
    ///
    /// Note what is absent: any Update(). Agents are ticked by the <see cref="TickScheduler"/> at
    /// their declared rate, spread across frames, which is what makes the population scalable.
    /// </summary>
    [AddComponentMenu("NS World/Agents/Agent")]
    [DisallowMultipleComponent]
    public sealed class Agent : MonoBehaviour, ISimulationEntity, ISimulationTickable
    {
        [SerializeField] AgentDefinition definition;
        [SerializeField] string displayName;

        readonly List<IGoal> _goalBuffer = new List<IGoal>(8);
        readonly List<AgentAction> _planBuffer = new List<AgentAction>(4);
        readonly List<IDecisionProvider> _decisionProviders = new List<IDecisionProvider>(2);

        ISensor[] _sensors;
        IGoalProvider[] _goalProviders;
        Renderer[] _bodyRenderers;

        SimulationContext _simulation;
        float _nextDecisionIn;

        public EntityId Id { get; private set; }
        public EntityKind Kind => definition != null ? definition.kind : EntityKind.Citizen;
        public string DisplayName => string.IsNullOrEmpty(displayName) ? name : displayName;
        public Vector3 Position => transform.position;
        public bool IsActive => isActiveAndEnabled;

        public TickGroup TickGroup => definition != null ? definition.tickGroup : TickGroup.Normal;

        public AgentDefinition Definition => definition;
        public AgentContext Context { get; private set; }
        public ActionRunner Actions { get; private set; }
        public IGoal CurrentGoal { get; private set; }
        public string CurrentRationale { get; private set; } = "starting up";
        public bool IsInitialized { get; private set; }

        // ------------------------------------------------------------------------------ lifecycle

        void Start()
        {
            if (!IsInitialized) Initialize(SimulationContext.Current, definition);
        }

        /// <summary>
        /// Wires the agent up. Called by spawners immediately after construction so that a whole
        /// population can be created and start thinking within a single frame.
        /// </summary>
        public void Initialize(SimulationContext simulation, AgentDefinition agentDefinition = null)
        {
            if (IsInitialized) return;
            if (simulation == null)
            {
                Debug.LogError($"[NSWorld] Agent '{name}' has no simulation context — disabling.");
                enabled = false;
                return;
            }

            if (agentDefinition != null) definition = agentDefinition;
            if (definition == null)
            {
                Debug.LogError($"[NSWorld] Agent '{name}' has no AgentDefinition — disabling.");
                enabled = false;
                return;
            }

            _simulation = simulation;
            Id = EntityId.Next();

            var locomotion = GetComponentInChildren<ILocomotion>();
            Context = new AgentContext(this, simulation, definition, locomotion);
            if (locomotion != null) locomotion.MaxSpeed = definition.walkSpeed;

            Actions = new ActionRunner(Context);
            Actions.ActionFinished += OnActionFinished;

            _sensors = GetComponentsInChildren<ISensor>();
            _goalProviders = GetComponentsInChildren<IGoalProvider>();

            _decisionProviders.Clear();
            _decisionProviders.AddRange(GetComponentsInChildren<IDecisionProvider>());
            // Highest priority first: remote providers get first refusal, local utility is the floor.
            _decisionProviders.Sort((a, b) => b.Priority.CompareTo(a.Priority));

            _bodyRenderers = GetComponentsInChildren<Renderer>(true);

            simulation.World.Entities.Register(this);
            simulation.RegisterTickable(this);

            IsInitialized = true;
            _nextDecisionIn = 0f; // decide on the very first tick
        }

        void OnDestroy()
        {
            // A domain reload during play-mode exit clears non-serialized state before teardown.
            if (!IsInitialized || Actions == null || _simulation == null) return;
            Actions.ActionFinished -= OnActionFinished;
            Actions.Abort();
            _simulation.UnregisterTickable(this);
            _simulation.World.Entities.Unregister(this);
            IsInitialized = false;
        }

        // ----------------------------------------------------------------------------------- tick

        public void OnSimulationTick(SimulationTickContext tick)
        {
            if (!IsInitialized) return;

            Context.Needs.Advance(tick.DeltaHours);
            Context.Memory.Decay(tick.DeltaHours);

            for (int i = 0; i < _sensors.Length; i++) _sensors[i].Sense(Context, tick.DeltaSeconds);

            _nextDecisionIn -= tick.DeltaSeconds;
            if (Actions.IsIdle || _nextDecisionIn <= 0f) Reconsider();

            Actions.Tick(tick.DeltaSeconds);
        }

        /// <summary>Collect candidate goals, pick one, and plan it if it differs from the current goal.</summary>
        public void Reconsider()
        {
            _nextDecisionIn = definition.reconsiderIntervalSeconds;

            _goalBuffer.Clear();
            for (int i = 0; i < _goalProviders.Length; i++)
                _goalProviders[i].CollectGoals(Context, _goalBuffer);

            if (_goalBuffer.Count == 0) return;

            GoalDecision decision = GoalDecision.None;
            for (int i = 0; i < _decisionProviders.Count; i++)
            {
                if (_decisionProviders[i].TryDecide(Context, _goalBuffer, CurrentGoal, out decision))
                    break;
                decision = GoalDecision.None;
            }

            if (!decision.HasGoal) return;

            bool sameGoal = CurrentGoal != null && CurrentGoal.Id == decision.Goal.Id;
            if (sameGoal && !Actions.IsIdle) return; // already doing it — do not restart the plan

            AdoptGoal(decision);
        }

        void AdoptGoal(GoalDecision decision)
        {
            _planBuffer.Clear();
            if (!decision.Goal.BuildPlan(Context, _planBuffer) || _planBuffer.Count == 0)
            {
                // A goal that cannot currently be planned (no open shop, no reachable dock) is not an
                // error — try again on the next reconsider, and give the runner a moment of idle.
                _nextDecisionIn = Mathf.Min(_nextDecisionIn, 5f);
                return;
            }

            string previousId = CurrentGoal?.Id ?? "none";
            CurrentGoal = decision.Goal;
            CurrentRationale = decision.Rationale;

            Actions.SetPlan(_planBuffer);

            _simulation.Events.Publish(
                new AgentGoalChangedEvent(Id, previousId, CurrentGoal.Id, decision.Rationale));
        }

        void OnActionFinished(AgentAction action, ActionStatus status)
        {
            _simulation.Events.Publish(
                new AgentActionCompletedEvent(Id, action.Name, status == ActionStatus.Success));

            // A failed action invalidates the plan, so think again immediately rather than waiting
            // out the reconsider interval standing still.
            if (status == ActionStatus.Failure) _nextDecisionIn = 0f;
        }

        // --------------------------------------------------------------------------------- visuals

        /// <summary>Hides the body while the agent is "inside" a building. See UsePlaceAction.</summary>
        public void SetBodyVisible(bool visible)
        {
            if (_bodyRenderers == null) return;
            for (int i = 0; i < _bodyRenderers.Length; i++)
                if (_bodyRenderers[i] != null) _bodyRenderers[i].enabled = visible;
        }

        public string DescribeState()
        {
            string goal = CurrentGoal != null ? CurrentGoal.Describe(Context) : "idle";
            string action = Actions?.Current?.Name ?? "—";
            return $"{goal} ({action})";
        }

        void OnDrawGizmosSelected()
        {
            if (!IsInitialized) return;
            Gizmos.color = definition.debugColor;
            Gizmos.DrawWireSphere(transform.position, definition.perceptionRadius);

            if (Actions?.Current is MoveToAction move)
            {
                Gizmos.color = Color.yellow;
                Gizmos.DrawLine(transform.position + Vector3.up, move.Destination + Vector3.up);
                Gizmos.DrawWireCube(move.Destination + Vector3.up * 0.2f, Vector3.one * 0.5f);
            }
        }
    }
}
