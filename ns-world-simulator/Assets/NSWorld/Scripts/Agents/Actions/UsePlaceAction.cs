using NSWorld.Core;
using NSWorld.World;
using UnityEngine;

namespace NSWorld.Agents
{
    /// <summary>
    /// Occupies a point of interest for a while, absorbing whatever needs it restores.
    ///
    /// Two things matter here. Capacity is *reserved*, so a shop with room for twelve does not end
    /// up hosting forty — and the reservation is released in <see cref="OnEnd"/>, which runs even
    /// when the agent is interrupted mid-visit. And the agent's body is hidden while inside, which
    /// is both the cheap way to represent interiors and a natural hook for Phase 2's interior scenes.
    /// </summary>
    public sealed class UsePlaceAction : AgentAction
    {
        PointOfInterest _place;
        float _durationSeconds;
        bool _leaveWhenSatisfied;
        NeedType _primaryNeed;

        bool _occupied;
        bool _hidden;

        public override string Name => "UsePlace";
        protected override float TimeoutSeconds => _durationSeconds > 0f ? _durationSeconds * 1.5f : 0f;

        public UsePlaceAction Configure(PointOfInterest place, float durationSeconds,
            NeedType primaryNeed = NeedType.None, bool leaveWhenSatisfied = true)
        {
            _place = place;
            _durationSeconds = Mathf.Max(1f, durationSeconds);
            _primaryNeed = primaryNeed;
            _leaveWhenSatisfied = leaveWhenSatisfied;
            return this;
        }

        public PointOfInterest Place => _place;

        protected override void OnBegin()
        {
            if (_place == null) return;

            Context.Locomotion?.Stop();
            _occupied = _place.TryOccupy();
            SetBodyVisible(false);

            Context.Memory.Remember($"visited:{_place.Type}", _place.Id, _place.EntrancePosition,
                Context.Now);
        }

        protected override ActionStatus OnTick(float deltaSeconds)
        {
            if (_place == null) return ActionStatus.Failure;
            if (!_occupied) return ActionStatus.Failure; // somebody else took the last slot

            float hours = deltaSeconds / (float)SimulationTime.SecondsPerHour;
            NeedAffordance[] affordances = _place.Affordances;
            for (int i = 0; i < affordances.Length; i++)
            {
                NeedAffordance affordance = affordances[i];
                if (affordance.need == NeedType.None) continue;
                Context.Needs.Restore(affordance.need, affordance.restorePerHour * hours);
            }

            if (_leaveWhenSatisfied && _primaryNeed != NeedType.None &&
                Context.Needs.Get(_primaryNeed) >= 0.97f)
                return ActionStatus.Success;

            return ElapsedSeconds >= _durationSeconds ? ActionStatus.Success : ActionStatus.Running;
        }

        protected override void OnEnd(bool interrupted)
        {
            if (_occupied && _place != null) _place.Release();
            _occupied = false;
            SetBodyVisible(true);
        }

        void SetBodyVisible(bool visible)
        {
            if (Context?.Agent == null) return;
            if (visible == !_hidden) return;

            _hidden = !visible;
            Context.Agent.SetBodyVisible(visible);

            // Step outside the doorway again so the agent does not reappear inside a wall.
            if (visible && _place != null)
                Context.Locomotion?.Warp(_place.EntrancePosition);
        }
    }
}
