using System;
using System.Collections.Generic;
using NSWorld.World;
using UnityEngine;

namespace NSWorld.Agents
{
    [Serializable]
    public struct NeedConfig
    {
        public NeedType need;
        [Range(0f, 1f)] public float startValue;
        [Tooltip("How much of the need is consumed per simulated hour.")]
        [Range(0f, 1f)] public float decayPerHour;
        [Tooltip("Below this the need becomes pressing.")]
        [Range(0f, 1f)] public float urgentBelow;
        [Tooltip("Relative importance when scoring goals.")]
        [Range(0f, 4f)] public float weight;
    }

    /// <summary>
    /// An agent's drives. Values run 1 (fully satisfied) → 0 (critical) and decay with simulated
    /// time, so an agent's motivations are a continuous function of how its day has actually gone
    /// rather than a script.
    ///
    /// Robots use the same structure: <see cref="NeedType.Battery"/> decaying and being restored at
    /// a charging dock is the same mechanism as a citizen getting hungry and visiting a shop, which
    /// is why one decision-making implementation serves both.
    /// </summary>
    public sealed class NeedSet
    {
        struct NeedState
        {
            public float Value;
            public float DecayPerHour;
            public float UrgentBelow;
            public float Weight;
        }

        readonly Dictionary<NeedType, NeedState> _needs = new Dictionary<NeedType, NeedState>();
        readonly List<NeedType> _order = new List<NeedType>();

        public IReadOnlyList<NeedType> Tracked => _order;

        public void Configure(IEnumerable<NeedConfig> configs)
        {
            _needs.Clear();
            _order.Clear();
            if (configs == null) return;

            foreach (NeedConfig config in configs)
            {
                if (config.need == NeedType.None || _needs.ContainsKey(config.need)) continue;
                _needs[config.need] = new NeedState
                {
                    Value = Mathf.Clamp01(config.startValue),
                    DecayPerHour = Mathf.Max(0f, config.decayPerHour),
                    UrgentBelow = Mathf.Clamp01(config.urgentBelow),
                    Weight = Mathf.Max(0f, config.weight)
                };
                _order.Add(config.need);
            }
        }

        public bool Has(NeedType need) => _needs.ContainsKey(need);

        public float Get(NeedType need) =>
            _needs.TryGetValue(need, out NeedState state) ? state.Value : 1f;

        public float GetWeight(NeedType need) =>
            _needs.TryGetValue(need, out NeedState state) ? state.Weight : 0f;

        public bool IsUrgent(NeedType need) =>
            _needs.TryGetValue(need, out NeedState state) && state.Value <= state.UrgentBelow;

        public void Set(NeedType need, float value)
        {
            if (!_needs.TryGetValue(need, out NeedState state)) return;
            state.Value = Mathf.Clamp01(value);
            _needs[need] = state;
        }

        public void Restore(NeedType need, float amount) => Set(need, Get(need) + amount);

        /// <summary>Applies natural decay for a span of simulated hours.</summary>
        public void Advance(float hours)
        {
            if (hours <= 0f) return;
            for (int i = 0; i < _order.Count; i++)
            {
                NeedType need = _order[i];
                NeedState state = _needs[need];
                state.Value = Mathf.Clamp01(state.Value - state.DecayPerHour * hours);
                _needs[need] = state;
            }
        }

        /// <summary>
        /// 0 when satisfied, rising toward the need's weight as it empties. Squared so agents mostly
        /// ignore a need until it genuinely matters, instead of drifting constantly toward whichever
        /// need happens to be marginally lowest.
        /// </summary>
        public float Urgency(NeedType need)
        {
            if (!_needs.TryGetValue(need, out NeedState state)) return 0f;
            float deficit = 1f - state.Value;
            return deficit * deficit * state.Weight;
        }

        public NeedType MostUrgent()
        {
            NeedType worst = NeedType.None;
            float highest = 0f;
            for (int i = 0; i < _order.Count; i++)
            {
                float urgency = Urgency(_order[i]);
                if (urgency <= highest) continue;
                highest = urgency;
                worst = _order[i];
            }
            return worst;
        }
    }
}
