using System.Collections.Generic;
using UnityEngine;

namespace NSWorld.Core
{
    /// <summary>
    /// Distributes agent thinking across frames.
    ///
    /// Every tickable belongs to a <see cref="TickGroup"/> with a target interval. Rather than
    /// ticking a whole group at once (which produces a periodic spike), each bucket ticks a rolling
    /// slice of its members every frame, sized so that all members are visited exactly once per
    /// interval. With 1,000 citizens at 250 ms and 60 fps, ~67 think per frame instead of 1,000
    /// every 15th frame.
    /// </summary>
    public sealed class TickScheduler
    {
        static readonly float[] GroupIntervals = { 0f, 0.1f, 0.25f, 1f };

        readonly TickBucket[] _buckets;

        public TickScheduler()
        {
            _buckets = new TickBucket[GroupIntervals.Length];
            for (int i = 0; i < GroupIntervals.Length; i++)
                _buckets[i] = new TickBucket(GroupIntervals[i]);
        }

        public int RegisteredCount
        {
            get
            {
                int total = 0;
                for (int i = 0; i < _buckets.Length; i++) total += _buckets[i].Count;
                return total;
            }
        }

        public void Register(ISimulationTickable tickable)
        {
            if (tickable == null) return;
            _buckets[(int)tickable.TickGroup].Add(tickable);
        }

        public void Unregister(ISimulationTickable tickable)
        {
            if (tickable == null) return;
            // Search all buckets: an agent may have changed its tick group since registering.
            for (int i = 0; i < _buckets.Length; i++) _buckets[i].Remove(tickable);
        }

        public void Tick(SimulationTime now, float realDeltaSeconds)
        {
            for (int i = 0; i < _buckets.Length; i++)
                _buckets[i].Tick(now, realDeltaSeconds);
        }

        public void Clear()
        {
            for (int i = 0; i < _buckets.Length; i++) _buckets[i].Clear();
        }

        sealed class TickBucket
        {
            struct Entry
            {
                public ISimulationTickable Tickable;
                public double LastTickSeconds;
            }

            readonly float _interval;
            readonly List<Entry> _entries = new List<Entry>();
            readonly Dictionary<ISimulationTickable, int> _index =
                new Dictionary<ISimulationTickable, int>();
            readonly List<ISimulationTickable> _pendingAdd = new List<ISimulationTickable>();
            readonly HashSet<ISimulationTickable> _pendingRemove = new HashSet<ISimulationTickable>();

            int _cursor;
            bool _ticking;
            bool _seeded;

            public TickBucket(float interval) => _interval = interval;

            public int Count => _entries.Count;

            public void Add(ISimulationTickable tickable)
            {
                if (_ticking) { _pendingAdd.Add(tickable); return; }
                if (_index.ContainsKey(tickable)) return;
                _index[tickable] = _entries.Count;
                _entries.Add(new Entry { Tickable = tickable, LastTickSeconds = double.NaN });
            }

            public void Remove(ISimulationTickable tickable)
            {
                if (_ticking) { _pendingRemove.Add(tickable); return; }
                if (!_index.TryGetValue(tickable, out int i)) return;

                int last = _entries.Count - 1;
                if (i != last)
                {
                    Entry moved = _entries[last];
                    _entries[i] = moved;
                    _index[moved.Tickable] = i;
                }
                _entries.RemoveAt(last);
                _index.Remove(tickable);
                if (_cursor > _entries.Count) _cursor = 0;
            }

            public void Clear()
            {
                _entries.Clear();
                _index.Clear();
                _pendingAdd.Clear();
                _pendingRemove.Clear();
                _cursor = 0;
            }

            public void Tick(SimulationTime now, float realDeltaSeconds)
            {
                int count = _entries.Count;
                if (count == 0) return;

                int toTick = _interval <= 0f
                    ? count
                    : Mathf.Clamp(Mathf.CeilToInt(count * (realDeltaSeconds / _interval)), 1, count);

                _ticking = true;
                for (int n = 0; n < toTick; n++)
                {
                    if (_entries.Count == 0) break;
                    if (_cursor >= _entries.Count) _cursor = 0;

                    Entry entry = _entries[_cursor];
                    int current = _cursor;
                    _cursor++;

                    if (_pendingRemove.Contains(entry.Tickable)) continue;

                    // First visit: no meaningful history, so charge it a nominal interval instead of
                    // the whole elapsed simulation, which would otherwise fire a huge delta.
                    float delta = double.IsNaN(entry.LastTickSeconds)
                        ? Mathf.Max(_interval, 0.0001f)
                        : (float)(now.TotalSeconds - entry.LastTickSeconds);

                    entry.LastTickSeconds = now.TotalSeconds;
                    _entries[current] = entry;

                    try
                    {
                        entry.Tickable.OnSimulationTick(
                            new SimulationTickContext(now, delta, realDeltaSeconds));
                    }
                    catch (System.Exception e)
                    {
                        // One misbehaving agent must not stop the world.
                        Debug.LogException(e);
                    }
                }
                _ticking = false;
                _seeded = true;

                FlushPending();
            }

            void FlushPending()
            {
                if (_pendingRemove.Count > 0)
                {
                    foreach (ISimulationTickable t in _pendingRemove) Remove(t);
                    _pendingRemove.Clear();
                }
                if (_pendingAdd.Count > 0)
                {
                    for (int i = 0; i < _pendingAdd.Count; i++) Add(_pendingAdd[i]);
                    _pendingAdd.Clear();
                }
                _ = _seeded;
            }
        }
    }
}
