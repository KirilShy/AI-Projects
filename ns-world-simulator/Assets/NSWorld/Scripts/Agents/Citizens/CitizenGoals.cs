using System.Collections.Generic;
using NSWorld.Core;
using NSWorld.World;
using UnityEngine;

namespace NSWorld.Agents.Citizens
{
    /// <summary>
    /// Base for goals that amount to "go somewhere and stay a while", which is nearly every goal a
    /// citizen has. Keeps its action instances and reuses them, so replanning — which happens
    /// constantly across a large population — allocates nothing.
    /// </summary>
    public abstract class TravelToPlaceGoal : IGoal
    {
        protected readonly MoveToAction Move = new MoveToAction();
        protected readonly UsePlaceAction Use = new UsePlaceAction();

        public abstract string Id { get; }
        public abstract string Describe(AgentContext context);
        public abstract float Evaluate(AgentContext context);

        protected abstract PointOfInterest ResolvePlace(AgentContext context);
        protected abstract float StaySeconds(AgentContext context);
        protected virtual NeedType PrimaryNeed => NeedType.None;
        protected virtual bool LeaveWhenSatisfied => true;

        public bool BuildPlan(AgentContext context, List<AgentAction> plan)
        {
            PointOfInterest place = ResolvePlace(context);
            if (place == null) return false;

            float speed = context.Definition != null ? context.Definition.walkSpeed : 1.4f;

            plan.Add(Move.Configure(place.EntrancePosition, speed));
            plan.Add(Use.Configure(place, StaySeconds(context), PrimaryNeed, LeaveWhenSatisfied));
            return true;
        }
    }

    /// <summary>
    /// "It is 09:00 and I am supposed to be at work." Scores from the schedule, and drops to zero
    /// outside the entry's window, so a citizen naturally leaves when the block ends.
    /// </summary>
    public sealed class ScheduledActivityGoal : TravelToPlaceGoal
    {
        readonly ScheduleEntry _entry;
        readonly float _offsetHours;
        readonly string _id;

        PointOfInterest _resolved;

        public ScheduledActivityGoal(ScheduleEntry entry, float offsetHours)
        {
            _entry = entry;
            _offsetHours = offsetHours;
            _id = $"schedule:{entry.activity}:{entry.startHour:0.#}";
        }

        public override string Id => _id;

        public override string Describe(AgentContext context) => _entry.activity switch
        {
            Activity.Sleep => "sleeping at home",
            Activity.Work => "working",
            Activity.Shop => "shopping",
            Activity.Leisure => "relaxing in the park",
            Activity.Socialise => "socialising",
            _ => "at home"
        };

        public override float Evaluate(AgentContext context)
        {
            float hour = context.Now.HourOfDay;
            float shifted = Mathf.Repeat(hour - _offsetHours, 24f);

            bool wraps = _entry.startHour > _entry.endHour;
            bool active = wraps
                ? shifted >= _entry.startHour || shifted < _entry.endHour
                : shifted >= _entry.startHour && shifted < _entry.endHour;

            if (!active) return 0f;

            // Slightly stronger when the need it serves is also low, so "work" and "I'm exhausted"
            // reinforce rather than fight each other.
            float needBoost = _entry.servesNeed != NeedType.None
                ? (1f - context.Needs.Get(_entry.servesNeed)) * 0.25f
                : 0f;

            return _entry.priority + needBoost;
        }

        protected override NeedType PrimaryNeed => _entry.servesNeed;
        protected override bool LeaveWhenSatisfied => _entry.activity != Activity.Work;

        protected override PointOfInterest ResolvePlace(AgentContext context)
        {
            _resolved = _entry.placeBinding switch
            {
                PlaceBinding.AssignedHome => context.Home,
                PlaceBinding.AssignedWorkplace => context.Workplace,
                _ => context.Places != null
                    ? context.Places.FindBest(_entry.placeType, context.Position, context.Now)
                    : null
            };

            // Falling back to home keeps a citizen coherent when their workplace closed or the
            // district has no POI of the requested type.
            if (_resolved == null && _entry.placeBinding != PlaceBinding.AssignedHome)
                _resolved = context.Home;

            return _resolved;
        }

        protected override float StaySeconds(AgentContext context)
        {
            double remaining = context.Now.SecondsUntilHour(
                Mathf.Repeat(_entry.endHour + _offsetHours, 24f));
            return Mathf.Clamp((float)remaining, 120f, 10f * (float)SimulationTime.SecondsPerHour);
        }
    }

    /// <summary>
    /// "I am hungry." Competes directly with the schedule through the same utility scale, which is
    /// what lets a citizen interrupt work for food when it matters enough.
    /// </summary>
    public sealed class SatisfyNeedGoal : TravelToPlaceGoal
    {
        readonly NeedType _need;
        readonly PoiType _placeType;
        readonly float _staySeconds;
        readonly string _id;

        public SatisfyNeedGoal(NeedType need, PoiType placeType, float staySeconds)
        {
            _need = need;
            _placeType = placeType;
            _staySeconds = staySeconds;
            _id = $"need:{need}";
        }

        public override string Id => _id;

        public override string Describe(AgentContext context) => _need switch
        {
            NeedType.Hunger => "looking for food",
            NeedType.Energy => "heading home to rest",
            NeedType.Social => "looking for company",
            NeedType.Recreation => "taking a break",
            _ => $"satisfying {_need}"
        };

        public override float Evaluate(AgentContext context) => context.Needs.Urgency(_need);

        protected override NeedType PrimaryNeed => _need;

        protected override PointOfInterest ResolvePlace(AgentContext context)
        {
            if (_need == NeedType.Energy && context.Home != null) return context.Home;
            return context.Places != null
                ? context.Places.FindBest(_placeType, context.Position, context.Now)
                : null;
        }

        protected override float StaySeconds(AgentContext context) => _staySeconds;
    }

    /// <summary>
    /// The floor: when nothing else applies, walk somewhere and look around. Without a goal that is
    /// always viable, an agent whose every option is blocked simply freezes — which reads as a bug
    /// even when the reasoning is correct.
    /// </summary>
    public sealed class WanderGoal : IGoal
    {
        readonly MoveToAction _move = new MoveToAction();
        readonly WaitAction _wait = new WaitAction();
        readonly float _radius;

        public WanderGoal(float radius = 45f) => _radius = radius;

        public string Id => "wander";
        public string Describe(AgentContext context) => "walking around the district";
        public float Evaluate(AgentContext context) => 0.12f;

        public bool BuildPlan(AgentContext context, List<AgentAction> plan)
        {
            if (context.Navigation == null) return false;

            Vector3 origin = context.Position;
            if (!context.Navigation.TryGetRandomPoint(origin, _radius, out Vector3 destination))
                return false;

            float speed = context.Definition != null ? context.Definition.walkSpeed : 1.4f;
            plan.Add(_move.Configure(destination, speed));
            plan.Add(_wait.Configure(20f + (float)context.Random.NextDouble() * 60f, true));
            return true;
        }
    }
}
