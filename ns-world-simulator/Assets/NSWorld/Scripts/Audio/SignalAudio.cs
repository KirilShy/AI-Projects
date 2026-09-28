using NSWorld.World;
using UnityEngine;

namespace NSWorld.Audio
{
    /// <summary>
    /// The accessible-crossing "tock" at the two signal heads nearest a listener on the street: slow
    /// while traffic on that road has green, quick while it is held at red and pedestrians may cross.
    /// </summary>
    internal sealed class SignalAudio
    {
        const int Nearest = 2;
        const float Range = 26f;
        const float MaxListenerHeight = 20f;
        const float SelectSeconds = 0.5f;
        const float ScanRetrySeconds = 5f;

        readonly OneShotPool _pool;
        readonly AudioClip _tick;
        readonly NearestSet<TrafficSignal> _nearest = new NearestSet<TrafficSignal>(Nearest);
        readonly TrafficSignal[] _active = new TrafficSignal[Nearest];
        readonly float[] _timers = new float[Nearest];

        TrafficSignal[] _signals;
        float _scanTimer;
        float _selectTimer;

        public SignalAudio(Transform root, ClipLibrary clips)
        {
            _tick = clips.Get(ClipNames.SignalTick);
            _pool = new OneShotPool(root, "Crossing Tick", 3, true, 2f, Range, 200);
        }

        public void Bind()
        {
            _signals = null;
            _scanTimer = 0f;
            for (int i = 0; i < Nearest; i++) _active[i] = null;
        }

        public void Update(in AudioEnvironment env)
        {
            if (_tick == null || env.Height > MaxListenerHeight || env.Context == null) return;

            // The district builds its signals during start-up; look again until some exist.
            if (_signals == null || _signals.Length == 0)
            {
                _scanTimer -= env.DeltaTime;
                if (_scanTimer > 0f) return;
                _scanTimer = ScanRetrySeconds;
                _signals = Object.FindObjectsByType<TrafficSignal>();
                if (_signals.Length == 0) return;
            }

            _selectTimer -= env.DeltaTime;
            if (_selectTimer <= 0f)
            {
                _selectTimer = SelectSeconds;
                Select(env.ListenerPosition);
            }

            for (int i = 0; i < Nearest; i++)
            {
                TrafficSignal signal = _active[i];
                if (signal == null) continue;
                _timers[i] -= env.DeltaTime;
                if (_timers[i] > 0f) continue;

                bool crossing = signal.State == SignalState.Red;
                _timers[i] = crossing ? 0.3f : 1.15f;
                Vector3 p = signal.transform.position;
                _pool.Play(_tick, new Vector3(p.x, 1.1f, p.z), (crossing ? 0.1f : 0.07f) * env.WorldGain,
                    crossing ? 1.06f : 1f);
            }
        }

        void Select(Vector3 listener)
        {
            _nearest.Clear();
            float rangeSqr = Range * Range;
            int alive = 0;
            for (int i = 0; i < _signals.Length; i++)
            {
                TrafficSignal signal = _signals[i];
                if (signal == null) continue;
                alive++;
                if (!signal.isActiveAndEnabled) continue;
                float sqr = (signal.transform.position - listener).sqrMagnitude;
                if (sqr < rangeSqr) _nearest.Offer(signal, sqr);
            }
            if (alive == 0) _signals = null; // the district was rebuilt; rescan

            for (int i = 0; i < Nearest; i++)
            {
                TrafficSignal next = i < _nearest.Count ? _nearest.Items[i] : null;
                if (next != _active[i]) _timers[i] = AudioRandom.Range(0f, 0.6f); // offset so two heads never tick in unison
                _active[i] = next;
            }
        }
    }
}
