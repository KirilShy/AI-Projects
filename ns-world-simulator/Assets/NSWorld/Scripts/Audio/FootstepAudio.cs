using System;
using System.Collections.Generic;
using System.Reflection;
using NSWorld.Agents.Citizens;
using NSWorld.Core;
using UnityEngine;

namespace NSWorld.Audio
{
    /// <summary>
    /// Footsteps: soft 3D steps for the handful of walking citizens nearest the listener, landing on
    /// the frame each foot strikes in their walk cycle, and the player's own steps in walk mode.
    ///
    /// Only runs near street level — from above the rooftops nobody hears shoes.
    /// </summary>
    internal sealed class FootstepAudio
    {
        const int Tracked = 8;
        const float Range = 22f;
        const float MaxListenerHeight = 30f;
        const float RescanSeconds = 0.25f;
        const float FallbackStride = 1.35f; // metres per full cycle (two steps) when the gait phase is unavailable
        const float HalfPi = Mathf.PI * 0.5f;

        sealed class Walker
        {
            public Transform Target;
            public HumanGait Gait;
            public bool Primed;
            public int LastStep;
            public float DistancePhase;
            public Vector3 LastPosition;
            public float Speed;
            public bool Seen;
        }

        readonly List<Walker> _walkers = new List<Walker>(Tracked);
        readonly Stack<Walker> _spare = new Stack<Walker>(Tracked);
        readonly NearestSet<Transform> _nearest = new NearestSet<Transform>(Tracked);
        readonly Dictionary<Transform, HumanGait> _gaits = new Dictionary<Transform, HumanGait>();
        readonly OneShotPool _citizenPool;
        readonly OneShotPool _playerPool;
        readonly AudioClip[] _steps;
        readonly AudioClip[] _playerSteps;

        float _rescanTimer;
        int _lastClip = -1;
        int _lastPlayerClip = -1;

        bool _playerTracking;
        Vector3 _playerLast;
        float _playerSpeed;
        float _playerDistance;
        bool _playerLeft;

        public FootstepAudio(Transform root, ClipLibrary clips)
        {
            _steps = clips.Variants(ClipNames.StepPrefix, ClipNames.StepCount);
            _playerSteps = clips.Variants(ClipNames.PlayerStepPrefix, ClipNames.PlayerStepCount);
            _citizenPool = new OneShotPool(root, "Footstep", 6, true, 1.5f, Range, 180);
            _playerPool = new OneShotPool(root, "Player Footstep", 2, false, 1f, 1f, 60);
        }

        public void Bind()
        {
            for (int i = 0; i < _walkers.Count; i++) _spare.Push(_walkers[i]);
            _walkers.Clear();
            _gaits.Clear();
        }

        public void Update(in AudioEnvironment env, bool firstPerson)
        {
            UpdatePlayer(env, firstPerson);

            if (env.Height > MaxListenerHeight)
            {
                if (_walkers.Count > 0) Bind();
                return;
            }

            _rescanTimer -= env.DeltaTime;
            if (_rescanTimer <= 0f)
            {
                _rescanTimer = RescanSeconds;
                Rescan(env);
            }

            for (int i = 0; i < _walkers.Count; i++) UpdateWalker(_walkers[i], env);
        }

        // ----------------------------------------------------------------------------- citizens

        void Rescan(in AudioEnvironment env)
        {
            _nearest.Clear();
            EntityRegistry entities = env.Entities;
            if (entities != null)
            {
                IReadOnlyList<ISimulationEntity> all = entities.All(EntityKind.Citizen);
                float rangeSqr = Range * Range;
                for (int i = 0; i < all.Count; i++)
                {
                    if (!(all[i] is Component component) || component == null || !all[i].IsActive) continue;
                    Transform t = component.transform;
                    float sqr = (t.position - env.ListenerPosition).sqrMagnitude;
                    if (sqr < rangeSqr) _nearest.Offer(t, sqr);
                }
            }

            for (int i = 0; i < _walkers.Count; i++) _walkers[i].Seen = false;
            for (int n = 0; n < _nearest.Count; n++)
            {
                Transform target = _nearest.Items[n];
                Walker walker = Find(target);
                if (walker == null)
                {
                    walker = _spare.Count > 0 ? _spare.Pop() : new Walker();
                    walker.Target = target;
                    walker.Gait = GaitFor(target);
                    walker.Primed = false;
                    walker.DistancePhase = 0f;
                    walker.LastPosition = target.position;
                    walker.Speed = 0f;
                    _walkers.Add(walker);
                }
                walker.Seen = true;
            }

            for (int i = _walkers.Count - 1; i >= 0; i--)
            {
                if (_walkers[i].Seen) continue;
                _walkers[i].Target = null;
                _walkers[i].Gait = null;
                _spare.Push(_walkers[i]);
                _walkers.RemoveAt(i);
            }

            // Forget gaits of citizens that were destroyed, so the cache cannot grow without bound.
            if (_gaits.Count > 256) _gaits.Clear();
        }

        Walker Find(Transform target)
        {
            for (int i = 0; i < _walkers.Count; i++)
                if (ReferenceEquals(_walkers[i].Target, target)) return _walkers[i];
            return null;
        }

        HumanGait GaitFor(Transform target)
        {
            if (_gaits.TryGetValue(target, out HumanGait gait)) return gait;
            gait = target.GetComponentInChildren<HumanGait>();
            _gaits[target] = gait;
            return gait;
        }

        void UpdateWalker(Walker walker, in AudioEnvironment env)
        {
            if (walker.Target == null) return;
            float dt = env.DeltaTime;

            Vector3 position = walker.Target.position;
            Vector3 delta = position - walker.LastPosition;
            delta.y = 0f;
            walker.LastPosition = position;
            float moved = delta.magnitude;
            if (moved > 3f) moved = 0f; // teleported
            float rawSpeed = dt > 0.0001f ? moved / dt : 0f;
            walker.Speed = AudioFactory.Smooth(walker.Speed, rawSpeed, 8f, dt);

            // Heel strike is when a leg is furthest forward: phase π/2 (left) and 3π/2 (right).
            float phase;
            if (!GaitPhase.TryGet(walker.Gait, out phase))
            {
                walker.DistancePhase += moved / FallbackStride * Mathf.PI * 2f;
                phase = walker.DistancePhase;
            }
            int step = Mathf.FloorToInt((phase - HalfPi) / Mathf.PI);

            if (!walker.Primed)
            {
                walker.Primed = true;
                walker.LastStep = step;
                return;
            }
            if (step == walker.LastStep) return;
            walker.LastStep = step;

            if (walker.Speed < 0.35f || env.Paused || _steps.Length == 0) return;
            float volume = 0.16f * Mathf.Clamp(walker.Speed / 1.4f, 0.5f, 1.3f) * env.WorldGain;
            _citizenPool.Play(NextClip(_steps, ref _lastClip), position + Vector3.up * 0.05f, volume,
                AudioRandom.Range(0.9f, 1.1f));
        }

        // ------------------------------------------------------------------------------- player

        /// <summary>
        /// The player's steps, from how far the listener has moved in walk mode: a step every 0.78 m
        /// walking, 1.25 m running, which is where a 3.2 and a 7 m/s gait put the feet.
        /// </summary>
        void UpdatePlayer(in AudioEnvironment env, bool firstPerson)
        {
            if (!firstPerson)
            {
                _playerTracking = false;
                return;
            }

            Vector3 position = env.ListenerPosition;
            if (!_playerTracking)
            {
                _playerTracking = true;
                _playerLast = position;
                _playerSpeed = 0f;
                _playerDistance = 0.5f;
                return;
            }

            Vector3 delta = position - _playerLast;
            _playerLast = position;
            float vertical = Mathf.Abs(delta.y);
            delta.y = 0f;
            float moved = delta.magnitude;
            if (moved > 3f) return; // placed, not walked

            float dt = env.DeltaTime;
            float rawSpeed = dt > 0.0001f ? moved / dt : 0f;
            _playerSpeed = AudioFactory.Smooth(_playerSpeed, rawSpeed, 10f, dt);

            if (_playerSpeed < 0.6f)
            {
                // Standing: the first step after moving off lands promptly.
                _playerDistance = 0.55f;
                return;
            }
            if (dt > 0.0001f && vertical / dt > 4f) return; // falling or dropping off a kerb

            bool running = _playerSpeed > 5f;
            float stride = running ? 1.25f : 0.78f;
            _playerDistance += moved;
            if (_playerDistance < stride) return;
            _playerDistance -= stride;
            if (_playerDistance > stride) _playerDistance = 0f;

            if (_playerSteps.Length == 0) return;
            _playerLeft = !_playerLeft;
            float volume = (running ? 0.34f : 0.26f) * AudioRandom.Range(0.85f, 1f) * env.WorldGain;
            _playerPool.Play(NextClip(_playerSteps, ref _lastPlayerClip), position, volume,
                AudioRandom.Range(0.92f, 1.06f) * (running ? 1.04f : 1f), _playerLeft ? -0.08f : 0.08f);
        }

        /// <summary>A random variant, never the same one twice in a row.</summary>
        static AudioClip NextClip(AudioClip[] clips, ref int last)
        {
            int index = AudioRandom.Range(0, clips.Length);
            if (clips.Length > 1 && index == last) index = (index + 1) % clips.Length;
            last = index;
            return clips[index];
        }
    }

    /// <summary>
    /// Reads <c>HumanGait.WalkPhase</c> through a delegate bound once by reflection. Bound this way
    /// rather than called directly so the audio assembly compiles whatever version of the gait is in
    /// the project; without the property the footsteps fall back to distance-travelled cadence.
    /// </summary>
    internal static class GaitPhase
    {
        static Func<HumanGait, float> _getter;
        static bool _resolved;

        public static bool TryGet(HumanGait gait, out float phase)
        {
            if (!_resolved) Resolve();
            if (_getter == null || gait == null)
            {
                phase = 0f;
                return false;
            }
            phase = _getter(gait);
            return true;
        }

        static void Resolve()
        {
            _resolved = true;
            try
            {
                PropertyInfo property = typeof(HumanGait).GetProperty("WalkPhase", BindingFlags.Public | BindingFlags.Instance);
                MethodInfo getter = property != null && property.PropertyType == typeof(float) ? property.GetGetMethod() : null;
                if (getter != null)
                    _getter = (Func<HumanGait, float>)Delegate.CreateDelegate(typeof(Func<HumanGait, float>), getter);
            }
            catch (Exception)
            {
                _getter = null;
            }
        }
    }
}
