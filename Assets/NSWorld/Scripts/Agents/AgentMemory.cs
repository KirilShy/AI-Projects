using System.Collections.Generic;
using NSWorld.Core;
using UnityEngine;
// Newer Unity 6 releases also define UnityEngine.EntityId; ours is the simulation identity.
using EntityId = NSWorld.Core.EntityId;

namespace NSWorld.Agents
{
    /// <summary>A remembered fact about the world, with a confidence that fades.</summary>
    public struct MemoryFact
    {
        public string Key;
        public EntityId Subject;
        public Vector3 Position;
        public float Confidence;
        public SimulationTime RecordedAt;
    }

    /// <summary>
    /// Short-term spatial memory. An agent acts on what it *believes*, not on a global query of what
    /// is true — which is what makes behaviour explainable, and what makes an agent that was told
    /// wrong information behave wrongly instead of magically correctly.
    ///
    /// Confidence decays with simulated time, so a shop noticed an hour ago is a weaker basis for a
    /// decision than one in view right now.
    /// </summary>
    public sealed class AgentMemory
    {
        readonly Dictionary<string, MemoryFact> _facts = new Dictionary<string, MemoryFact>();
        readonly List<string> _keys = new List<string>();

        public int Capacity { get; set; } = 48;
        public float ConfidenceDecayPerHour { get; set; } = 0.25f;
        public float ForgetBelowConfidence { get; set; } = 0.08f;

        public IReadOnlyDictionary<string, MemoryFact> Facts => _facts;

        public void Remember(string key, EntityId subject, Vector3 position, SimulationTime now,
            float confidence = 1f)
        {
            if (string.IsNullOrEmpty(key)) return;

            if (_facts.Count >= Capacity && !_facts.ContainsKey(key)) ForgetWeakest();

            _facts[key] = new MemoryFact
            {
                Key = key,
                Subject = subject,
                Position = position,
                Confidence = Mathf.Clamp01(confidence),
                RecordedAt = now
            };
        }

        public bool TryRecall(string key, out MemoryFact fact) => _facts.TryGetValue(key, out fact);

        public void Forget(string key) => _facts.Remove(key);

        public void Decay(float hours)
        {
            if (hours <= 0f || _facts.Count == 0) return;

            float loss = ConfidenceDecayPerHour * hours;

            // MemoryFact is a struct, so the decayed copy must be written back — and Unity's Mono
            // runtime throws if a dictionary is written to mid-enumeration, even for an existing key.
            _keys.Clear();
            _keys.AddRange(_facts.Keys);

            for (int i = 0; i < _keys.Count; i++)
            {
                string key = _keys[i];
                MemoryFact fact = _facts[key];
                fact.Confidence -= loss;
                if (fact.Confidence <= ForgetBelowConfidence) _facts.Remove(key);
                else _facts[key] = fact;
            }
        }

        void ForgetWeakest()
        {
            string weakestKey = null;
            float weakest = float.MaxValue;
            foreach (KeyValuePair<string, MemoryFact> pair in _facts)
            {
                if (pair.Value.Confidence >= weakest) continue;
                weakest = pair.Value.Confidence;
                weakestKey = pair.Key;
            }
            if (weakestKey != null) _facts.Remove(weakestKey);
        }

        public void Clear() => _facts.Clear();
    }
}
