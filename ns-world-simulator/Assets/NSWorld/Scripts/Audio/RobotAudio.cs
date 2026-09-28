using System.Collections.Generic;
using NSWorld.Core;
using NSWorld.Robotics;
using NSWorld.World;
using UnityEngine;

namespace NSWorld.Audio
{
    /// <summary>
    /// The robots: a soft drive whir that follows their speed, brushes while a cleaner sweeps,
    /// electrical crackle while a repair bot works a lamp, and a chime whenever any robot finishes a
    /// task — which is how the city tells you, without a word, that the fleet is getting things done.
    ///
    /// Only the nearest few robots have a voice, dealt the same way as vehicles.
    /// </summary>
    internal sealed class RobotAudio
    {
        const int VoiceCount = 5;
        const float Range = 40f;
        const float RescanSeconds = 0.25f;
        const float FadeSeconds = 0.4f;
        const float ClipSwapSeconds = 0.25f;

        sealed class Voice
        {
            public AudioSource Source;
            public Transform Target;
            public RobotBody Body;
            public RobotBrain Brain;
            public bool Releasing;
            public float Fade;
            public float ClipFade;
            public float Volume;
            public float Speed;
            public Vector3 LastPosition;
        }

        readonly Voice[] _voices = new Voice[VoiceCount];
        readonly NearestSet<Transform> _nearest = new NearestSet<Transform>(VoiceCount);
        readonly OneShotPool _events;
        readonly AudioClip _whir, _brush, _buzz, _chime;

        SimulationContext _context;
        float _rescanTimer;
        float _worldGain = 1f;

        public RobotAudio(Transform root, ClipLibrary clips, OneShotPool events)
        {
            _events = events;
            _whir = clips.Get(ClipNames.RobotWhir);
            _brush = clips.Get(ClipNames.RobotBrush);
            _buzz = clips.Get(ClipNames.RobotBuzz);
            _chime = clips.Get(ClipNames.Chime);

            AnimationCurve rolloff = AudioFactory.Rolloff(2f, Range);
            for (int i = 0; i < VoiceCount; i++)
            {
                _voices[i] = new Voice
                {
                    Source = AudioFactory.CreateSource(root, $"Robot Voice {i}", true, 2f, Range, rolloff, 120, true)
                };
            }
        }

        public void Bind(SimulationContext context)
        {
            if (_context != null) _context.Events.Unsubscribe<TaskCompletedEvent>(OnTaskCompleted);
            _context = context;
            if (_context != null) _context.Events.Subscribe<TaskCompletedEvent>(OnTaskCompleted);
            for (int i = 0; i < _voices.Length; i++) _voices[i].Releasing = true;
        }

        public void Update(in AudioEnvironment env)
        {
            _worldGain = env.WorldGain;

            _rescanTimer -= env.DeltaTime;
            if (_rescanTimer <= 0f)
            {
                _rescanTimer = RescanSeconds;
                Rescan(env);
            }

            for (int i = 0; i < _voices.Length; i++) UpdateVoice(_voices[i], env);
        }

        void Rescan(in AudioEnvironment env)
        {
            _nearest.Clear();
            EntityRegistry entities = env.Entities;
            if (entities != null)
            {
                IReadOnlyList<ISimulationEntity> all = entities.All(EntityKind.Robot);
                float rangeSqr = Range * Range;
                for (int i = 0; i < all.Count; i++)
                {
                    if (!(all[i] is Component component) || component == null || !all[i].IsActive) continue;
                    Transform t = component.transform;
                    float sqr = (t.position - env.ListenerPosition).sqrMagnitude;
                    if (sqr < rangeSqr) _nearest.Offer(t, sqr);
                }
            }

            for (int v = 0; v < _voices.Length; v++)
            {
                Voice voice = _voices[v];
                if (!ReferenceEquals(voice.Target, null))
                    voice.Releasing = voice.Target == null || !_nearest.Contains(voice.Target);
            }

            for (int n = 0; n < _nearest.Count; n++)
            {
                Transform target = _nearest.Items[n];
                if (HasVoice(target)) continue;
                Voice free = FreeVoice();
                if (free == null) break;
                Assign(free, target);
            }
        }

        bool HasVoice(Transform target)
        {
            for (int i = 0; i < _voices.Length; i++)
                if (ReferenceEquals(_voices[i].Target, target)) return true;
            return false;
        }

        Voice FreeVoice()
        {
            for (int i = 0; i < _voices.Length; i++)
                if (ReferenceEquals(_voices[i].Target, null)) return _voices[i];
            return null;
        }

        static void Assign(Voice voice, Transform target)
        {
            voice.Target = target;
            voice.Body = target.GetComponentInChildren<RobotBody>();
            voice.Brain = target.GetComponent<RobotBrain>();
            voice.Releasing = false;
            voice.Fade = 0f;
            voice.ClipFade = 0f;
            voice.Volume = 0f;
            voice.Speed = 0f;
            voice.LastPosition = target.position;
            voice.Source.volume = 0f;
            voice.Source.transform.position = target.position + Vector3.up * 0.4f;
        }

        void UpdateVoice(Voice voice, in AudioEnvironment env)
        {
            if (ReferenceEquals(voice.Target, null)) return;

            float dt = env.DeltaTime;
            bool alive = voice.Target != null;
            if (!alive) voice.Releasing = true;

            voice.Fade = Mathf.MoveTowards(voice.Fade, voice.Releasing ? 0f : 1f, dt / FadeSeconds);
            if (voice.Releasing && voice.Fade <= 0f)
            {
                voice.Source.Stop();
                voice.Target = null;
                voice.Body = null;
                voice.Brain = null;
                voice.Releasing = false;
                return;
            }

            if (alive)
            {
                Vector3 position = voice.Target.position;
                Vector3 delta = position - voice.LastPosition;
                delta.y = 0f;
                voice.LastPosition = position;
                float rawSpeed = dt > 0.0001f ? delta.magnitude / dt : 0f;
                if (rawSpeed > 20f) rawSpeed = 0f; // a teleport, not a sprint
                voice.Speed = AudioFactory.Smooth(voice.Speed, rawSpeed, 6f, dt);
                voice.Source.transform.position = position + Vector3.up * 0.4f;
            }

            RobotStatus status = voice.Body != null ? voice.Body.Status
                : voice.Speed > 0.2f ? RobotStatus.Moving : RobotStatus.Idle;
            RobotRole role = voice.Brain != null ? voice.Brain.Role : RobotRole.Delivery;

            AudioClip want;
            float volume;
            float pitch;
            if (status == RobotStatus.Working && role == RobotRole.Cleaner)
            {
                want = _brush;
                volume = 0.2f;
                pitch = 1f;
            }
            else if (status == RobotStatus.Working && role == RobotRole.Repair)
            {
                want = _buzz;
                volume = 0.09f;
                pitch = 1f;
            }
            else
            {
                want = _whir;
                float m = Mathf.Clamp01(voice.Speed / 1.3f);
                volume = status == RobotStatus.Charging ? 0.04f : 0.015f + 0.13f * m;
                pitch = status == RobotStatus.Charging ? 0.75f : 0.8f + 0.4f * m;
            }
            if (env.Paused) volume *= 0.4f;

            // Change clip only through silence, so work sounds never cut in or out with a click.
            if (voice.Source.clip != want || !voice.Source.isPlaying)
            {
                voice.ClipFade = Mathf.MoveTowards(voice.ClipFade, 0f, dt / ClipSwapSeconds);
                if (voice.ClipFade <= 0f) AudioFactory.PlayLooped(voice.Source, want);
            }
            else
            {
                voice.ClipFade = Mathf.MoveTowards(voice.ClipFade, 1f, dt / ClipSwapSeconds);
            }

            voice.Volume = AudioFactory.Smooth(voice.Volume, volume, 5f, dt);
            voice.Source.pitch = AudioFactory.Smooth(voice.Source.pitch, pitch, 4f, dt);
            voice.Source.volume = Mathf.Clamp01(voice.Volume * voice.Fade * voice.ClipFade * env.WorldGain);
        }

        void OnTaskCompleted(TaskCompletedEvent evt)
        {
            if (_context == null || _chime == null) return;
            if (!_context.World.Entities.TryGet(evt.By, out ISimulationEntity entity) || entity == null) return;

            float pitch = evt.Kind == TaskKind.Deliver ? 1f
                : evt.Kind == TaskKind.RepairStreetLight ? 0.89f
                : 1.12f;
            _events.Play(_chime, entity.Position + Vector3.up * 1.2f, 0.28f * _worldGain, pitch);
        }
    }
}
