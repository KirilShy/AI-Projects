using System.Collections.Generic;
using NSWorld.World;
using UnityEngine;

namespace NSWorld.Agents.Citizens
{
    /// <summary>
    /// Supplies a citizen's candidate goals: one per schedule entry, one per need it can act on,
    /// and a wander goal as the floor.
    ///
    /// This class contains no behaviour — no "if hungry then go to shop". It only says what this
    /// kind of agent could want; the decision provider picks, and the goal plans. That separation
    /// is what allows a Python policy to drive the same citizen without this file changing.
    /// </summary>
    [AddComponentMenu("NS World/Agents/Citizen Brain")]
    public sealed class CitizenBrain : MonoBehaviour, IGoalProvider
    {
        [SerializeField] DailySchedule schedule;
        [Tooltip("Radius the citizen is willing to wander when it has nothing better to do.")]
        [SerializeField] float wanderRadius = 55f;

        readonly List<IGoal> _goals = new List<IGoal>(10);

        bool _built;
        float _offsetHours;

        public DailySchedule Schedule
        {
            get => schedule;
            set { schedule = value; _built = false; }
        }

        /// <summary>Per-citizen shift so a district does not commute in perfect unison.</summary>
        public float OffsetHours => _offsetHours;

        public void CollectGoals(AgentContext context, List<IGoal> goals)
        {
            if (!_built) Build(context);
            goals.AddRange(_goals);
        }

        void Build(AgentContext context)
        {
            _built = true;
            _goals.Clear();

            EnsurePlacesAssigned(context);

            if (schedule != null)
            {
                _offsetHours = ((float)context.Random.NextDouble() * 2f - 1f) *
                               schedule.personalOffsetHours;

                for (int i = 0; i < schedule.entries.Length; i++)
                    _goals.Add(new ScheduledActivityGoal(schedule.entries[i], _offsetHours));
            }

            // Needs the citizen can actually do something about. Each one is only ever a candidate;
            // whether it wins depends on how urgent it has become relative to the schedule.
            if (context.Needs.Has(NeedType.Hunger))
                _goals.Add(new SatisfyNeedGoal(NeedType.Hunger, PoiType.Shop, 1800f));
            if (context.Needs.Has(NeedType.Energy))
                _goals.Add(new SatisfyNeedGoal(NeedType.Energy, PoiType.Residence, 7200f));
            if (context.Needs.Has(NeedType.Recreation))
                _goals.Add(new SatisfyNeedGoal(NeedType.Recreation, PoiType.Park, 2700f));
            if (context.Needs.Has(NeedType.Social))
                _goals.Add(new SatisfyNeedGoal(NeedType.Social, PoiType.Plaza, 2400f));

            _goals.Add(new WanderGoal(wanderRadius));
        }

        /// <summary>
        /// Spawners normally assign home and workplace. This covers citizens placed by hand in the
        /// editor, so a dragged-in agent still behaves rather than standing still forever.
        /// </summary>
        void EnsurePlacesAssigned(AgentContext context)
        {
            if (context.Places == null) return;

            context.Home ??= context.Places.FindNearest(PoiType.Residence, context.Position);
            context.Workplace ??= context.Places.PickRandom(PoiType.Workplace, context.Random);
        }
    }
}
