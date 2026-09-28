using System.Collections.Generic;
using NSWorld.Core;
using NSWorld.Vehicles;
using UnityEngine;

namespace NSWorld.Audio
{
    /// <summary>
    /// Engines, tyres, horns and air brakes for the traffic.
    ///
    /// A fixed pool of voices is handed to the vehicles nearest the listener and re-dealt a few times a
    /// second, so eighty cars cost ten sources. A voice leaving one car fades out before it can be
    /// given to another, which hides the hand-over. Engine pitch follows a simple gearbox model —
    /// revs climb through each gear and drop at the change — rather than tracking speed linearly,
    /// which is what makes traffic sound like traffic rather than a theremin.
    /// </summary>
    internal sealed class VehicleAudio
    {
        const int VoiceCount = 10;
        const float Range = 85f;
        const float MinDistance = 4f;
        const float RescanSeconds = 0.2f;
        const float FadeSeconds = 0.5f;
        const float SpeedOfSound = 343f;

        static readonly float[] CarGears = { 4.5f, 8.5f, 13f, 18f, 1000f };
        static readonly float[] HeavyGears = { 3.5f, 6.5f, 10f, 14f, 1000f };

        enum EngineKind { Petrol, Diesel, Electric }

        sealed class Voice
        {
            public Transform Root;
            public AudioSource Engine;
            public AudioSource Tyres;
            public Vehicle Vehicle;
            public bool Wanted;
            public bool Releasing;
            public float Fade;

            public EngineKind Kind;
            public bool Heavy;
            public float PitchScale;
            public float Loudness;
            public float TyreLoudness;
            public float Rpm;
            public float LastSpeed;
            public float Acceleration;
            public float Doppler = 1f;

            public float StoppedFor;
            public float Patience;
            public bool HornArmed;
            public bool WasMoving;
        }

        readonly Voice[] _voices = new Voice[VoiceCount];
        readonly NearestSet<Vehicle> _nearest = new NearestSet<Vehicle>(VoiceCount);
        readonly OneShotPool _events;
        readonly AudioClip _petrol, _diesel, _electric, _tyres, _horn, _hornDouble, _hornTruck, _airBrake;

        float _rescanTimer;
        float _nextHornTime;
        float _randomHornTimer;

        public VehicleAudio(Transform root, ClipLibrary clips, OneShotPool events)
        {
            _events = events;
            _petrol = clips.Get(ClipNames.EnginePetrol);
            _diesel = clips.Get(ClipNames.EngineDiesel);
            _electric = clips.Get(ClipNames.EngineElectric);
            _tyres = clips.Get(ClipNames.Tyres);
            _horn = clips.Get(ClipNames.Horn);
            _hornDouble = clips.Get(ClipNames.HornDouble);
            _hornTruck = clips.Get(ClipNames.HornTruck);
            _airBrake = clips.Get(ClipNames.AirBrake);

            AnimationCurve rolloff = AudioFactory.Rolloff(MinDistance, Range);
            for (int i = 0; i < VoiceCount; i++)
            {
                var go = new GameObject($"Vehicle Voice {i}");
                go.transform.SetParent(root, false);
                var voice = new Voice { Root = go.transform };
                voice.Engine = AudioFactory.CreateSource(go.transform, "Engine", true, MinDistance, Range, rolloff, 100, true);
                voice.Tyres = AudioFactory.CreateSource(go.transform, "Tyres", true, MinDistance, Range * 0.7f,
                    AudioFactory.Rolloff(MinDistance, Range * 0.7f), 140, true);
                _voices[i] = voice;
            }

            _randomHornTimer = AudioRandom.Range(120f, 300f);
        }

        public void Update(in AudioEnvironment env)
        {
            _rescanTimer -= env.DeltaTime;
            if (_rescanTimer <= 0f)
            {
                _rescanTimer = RescanSeconds;
                Rescan(env);
            }

            for (int i = 0; i < _voices.Length; i++) UpdateVoice(_voices[i], env);

            if (!env.Paused) UpdateRandomHorn(env);
        }

        public void ReleaseAll()
        {
            for (int i = 0; i < _voices.Length; i++) _voices[i].Releasing = true;
        }

        // ------------------------------------------------------------------------ voice dealing

        void Rescan(in AudioEnvironment env)
        {
            _nearest.Clear();
            EntityRegistry entities = env.Entities;
            if (entities != null)
            {
                IReadOnlyList<ISimulationEntity> all = entities.All(EntityKind.Vehicle);
                float rangeSqr = Range * Range;
                for (int i = 0; i < all.Count; i++)
                {
                    if (!(all[i] is Vehicle vehicle) || vehicle == null || !vehicle.isActiveAndEnabled) continue;
                    float sqr = (vehicle.transform.position - env.ListenerPosition).sqrMagnitude;
                    if (sqr < rangeSqr) _nearest.Offer(vehicle, sqr);
                }
            }

            for (int v = 0; v < _voices.Length; v++)
            {
                Voice voice = _voices[v];
                voice.Wanted = voice.Vehicle != null && _nearest.Contains(voice.Vehicle);
                if (voice.Vehicle != null) voice.Releasing = !voice.Wanted;
            }

            for (int n = 0; n < _nearest.Count; n++)
            {
                Vehicle vehicle = _nearest.Items[n];
                if (HasVoice(vehicle)) continue;
                Voice free = FreeVoice();
                if (free == null) break; // the rest wait for a voice to finish fading out
                Assign(free, vehicle);
            }
        }

        bool HasVoice(Vehicle vehicle)
        {
            for (int i = 0; i < _voices.Length; i++)
                if (ReferenceEquals(_voices[i].Vehicle, vehicle)) return true;
            return false;
        }

        Voice FreeVoice()
        {
            for (int i = 0; i < _voices.Length; i++)
                if (ReferenceEquals(_voices[i].Vehicle, null)) return _voices[i];
            return null;
        }

        void Assign(Voice voice, Vehicle vehicle)
        {
            voice.Vehicle = vehicle;
            voice.Wanted = true;
            voice.Releasing = false;
            voice.Fade = 0f;
            voice.StoppedFor = 0f;
            voice.Patience = AudioRandom.Range(9f, 25f);
            voice.HornArmed = false;
            voice.Acceleration = 0f;
            voice.Doppler = 1f;

            // Stable per vehicle, so a car keeps its voice character each time it is re-dealt.
            uint hash = (uint)(vehicle.Id.Value * 2654435761UL);
            float variation = 0.95f + (hash % 1000u) / 1000f * 0.1f;
            bool electricRoll = (hash >> 10) % 100u < 30u;

            switch (vehicle.Type)
            {
                case VehicleType.Bus:
                    Configure(voice, EngineKind.Diesel, true, 0.82f, 0.42f, 1.4f);
                    break;
                case VehicleType.Truck:
                    Configure(voice, EngineKind.Diesel, true, 0.76f, 0.45f, 1.5f);
                    break;
                case VehicleType.Van:
                    Configure(voice, EngineKind.Diesel, false, 1.12f, 0.32f, 1.1f);
                    break;
                case VehicleType.Taxi:
                    Configure(voice, (hash >> 10) % 100u < 45u ? EngineKind.Electric : EngineKind.Petrol, false, 1f, 0.3f, 1f);
                    break;
                case VehicleType.Suv:
                    Configure(voice, electricRoll ? EngineKind.Electric : EngineKind.Petrol, false, 0.92f, 0.32f, 1.1f);
                    break;
                case VehicleType.Hatchback:
                    Configure(voice, electricRoll ? EngineKind.Electric : EngineKind.Petrol, false, 1.1f, 0.27f, 0.9f);
                    break;
                default:
                    Configure(voice, electricRoll ? EngineKind.Electric : EngineKind.Petrol, false, 1f, 0.3f, 1f);
                    break;
            }
            voice.PitchScale *= variation;

            float speed = vehicle.Speed;
            voice.LastSpeed = speed;
            voice.Rpm = GearRpm(speed, voice.Heavy);
            voice.WasMoving = speed > 2.5f;

            AudioClip engine = voice.Kind == EngineKind.Diesel ? _diesel
                : voice.Kind == EngineKind.Electric ? _electric : _petrol;
            voice.Engine.volume = 0f;
            voice.Tyres.volume = 0f;
            AudioFactory.PlayLooped(voice.Engine, engine);
            AudioFactory.PlayLooped(voice.Tyres, _tyres);
            voice.Root.position = vehicle.transform.position + Vector3.up * 0.6f;
        }

        static void Configure(Voice voice, EngineKind kind, bool heavy, float pitch, float loudness, float tyres)
        {
            voice.Kind = kind;
            voice.Heavy = heavy;
            voice.PitchScale = pitch;
            voice.Loudness = loudness;
            voice.TyreLoudness = tyres;
        }

        static void Free(Voice voice)
        {
            voice.Engine.Stop();
            voice.Tyres.Stop();
            voice.Vehicle = null;
            voice.Wanted = false;
            voice.Releasing = false;
            voice.Fade = 0f;
        }

        // --------------------------------------------------------------------------- per frame

        void UpdateVoice(Voice voice, in AudioEnvironment env)
        {
            if (ReferenceEquals(voice.Vehicle, null)) return;

            float dt = env.DeltaTime;
            bool alive = voice.Vehicle != null; // Unity null: the vehicle was destroyed
            if (!alive) voice.Releasing = true;

            voice.Fade = Mathf.MoveTowards(voice.Fade, voice.Releasing ? 0f : 1f, dt / FadeSeconds);
            if (voice.Releasing && voice.Fade <= 0f)
            {
                Free(voice);
                return;
            }

            // Paused vehicles keep their last Speed; to the ear they are standing still.
            float speed = voice.LastSpeed;
            Vector3 position = voice.Root.position;
            if (alive)
            {
                speed = env.Paused ? 0f : voice.Vehicle.Speed;
                position = voice.Vehicle.transform.position + Vector3.up * 0.6f;
                voice.Root.position = position;
            }

            float rawAcceleration = dt > 0.0001f ? (speed - voice.LastSpeed) / dt : 0f;
            voice.LastSpeed = speed;
            voice.Acceleration = AudioFactory.Smooth(voice.Acceleration, Mathf.Clamp(rawAcceleration, -9f, 4f), 6f, dt);
            float throttle = Mathf.Clamp01(voice.Acceleration / 1.6f);
            float braking = Mathf.Clamp01(-voice.Acceleration / 3f);

            // Doppler from the vehicle's own motion only; the camera's is ignored on purpose.
            if (alive)
            {
                Vector3 toListener = env.ListenerPosition - position;
                float distance = toListener.magnitude;
                float radial = distance > 0.5f ? Vector3.Dot(voice.Vehicle.Forward * speed, toListener / distance) : 0f;
                float doppler = Mathf.Clamp(1f + radial / SpeedOfSound, 0.93f, 1.07f);
                voice.Doppler = AudioFactory.Smooth(voice.Doppler, doppler, 10f, dt);
            }

            float gain = voice.Fade * env.WorldGain * (env.Paused ? 0.75f : 1f);
            float pitch;
            float volume;
            if (voice.Kind == EngineKind.Electric)
            {
                float s = Mathf.Clamp01(speed / 14f);
                pitch = (0.55f + 0.95f * s + 0.05f * throttle) * voice.PitchScale;
                volume = voice.Loudness * (0.05f + 0.75f * Mathf.Clamp01(speed / 10f) + 0.15f * throttle);
            }
            else
            {
                float target = GearRpm(speed, voice.Heavy);
                target = Mathf.Min(1f, target + throttle * 0.12f * (1f - target));
                voice.Rpm = AudioFactory.Smooth(voice.Rpm, target, 7f, dt);
                float idle = voice.Kind == EngineKind.Diesel ? 0.85f : 0.9f;
                float span = voice.Kind == EngineKind.Diesel ? 0.85f : 1.05f;
                pitch = (idle + voice.Rpm * span) * voice.PitchScale;
                volume = voice.Loudness * (0.5f + 0.35f * voice.Rpm + 0.4f * throttle - 0.15f * braking);
            }

            voice.Engine.pitch = Mathf.Clamp(pitch * voice.Doppler, 0.3f, 3f);
            voice.Engine.volume = Mathf.Clamp01(volume * gain);

            float roll = Mathf.Clamp01(speed / 15f);
            voice.Tyres.pitch = (0.75f + 0.45f * roll) * voice.Doppler;
            voice.Tyres.volume = Mathf.Clamp01(0.12f * Mathf.Pow(roll, 1.4f) * voice.TyreLoudness * gain);

            if (alive && !env.Paused && !voice.Releasing) UpdateEvents(voice, speed, position, env);
        }

        /// <summary>
        /// Engine speed as 0–1 through a five-speed box: it climbs through each gear and drops back at
        /// every change. Heavy vehicles change earlier.
        /// </summary>
        static float GearRpm(float speed, bool heavy)
        {
            float[] gears = heavy ? HeavyGears : CarGears;
            if (speed < gears[0]) return Mathf.Clamp01(speed / gears[0]) * 0.85f;
            for (int g = 1; g < gears.Length; g++)
            {
                if (speed >= gears[g]) continue;
                float t = Mathf.InverseLerp(gears[g - 1], Mathf.Min(gears[g], gears[g - 1] + 10f), speed);
                return Mathf.Lerp(0.35f, 0.95f, t);
            }
            return 1f;
        }

        // ----------------------------------------------------------------- horns and air brakes

        void UpdateEvents(Voice voice, float speed, Vector3 position, in AudioEnvironment env)
        {
            Vehicle vehicle = voice.Vehicle;

            if (speed > 3f) voice.HornArmed = true;

            // Honk only after driving and then being stuck behind someone for a while — and rarely.
            string status = vehicle.Status;
            bool stuck = speed < 0.4f && (status == "queueing" || status == "junction blocked");
            voice.StoppedFor = stuck ? voice.StoppedFor + env.DeltaTime : 0f;
            if (stuck && voice.HornArmed && voice.StoppedFor > voice.Patience)
            {
                voice.HornArmed = false;
                voice.Patience = AudioRandom.Range(12f, 30f);
                if (env.Time >= _nextHornTime && AudioRandom.Value < 0.45f)
                {
                    PlayHorn(voice, position, env, AudioRandom.Value < 0.6f);
                    _nextHornTime = env.Time + AudioRandom.Range(18f, 45f);
                }
            }

            // Air brakes: buses and lorries sigh as they come to rest.
            if (speed > 2.5f) voice.WasMoving = true;
            if (voice.Heavy && voice.WasMoving && speed < 0.1f)
            {
                voice.WasMoving = false;
                _events.Play(_airBrake, position, 0.22f * voice.Fade * env.WorldGain, AudioRandom.Range(0.9f, 1.1f));
            }
            else if (!voice.Heavy && speed < 0.1f)
            {
                voice.WasMoving = false;
            }
        }

        void UpdateRandomHorn(in AudioEnvironment env)
        {
            _randomHornTimer -= env.DeltaTime;
            if (_randomHornTimer > 0f) return;
            _randomHornTimer = AudioRandom.Range(120f, 300f);
            if (env.Time < _nextHornTime) return;

            int start = AudioRandom.Range(0, _voices.Length);
            for (int k = 0; k < _voices.Length; k++)
            {
                Voice voice = _voices[(start + k) % _voices.Length];
                if (voice.Vehicle == null || voice.Releasing || voice.LastSpeed < 4f) continue;
                PlayHorn(voice, voice.Root.position, env, true);
                _nextHornTime = env.Time + AudioRandom.Range(18f, 45f);
                return;
            }
        }

        void PlayHorn(Voice voice, Vector3 position, in AudioEnvironment env, bool shortBeep)
        {
            AudioClip clip = voice.Heavy ? _hornTruck : shortBeep ? _horn : _hornDouble;
            _events.Play(clip, position, 0.4f * voice.Fade * env.WorldGain, AudioRandom.Range(0.96f, 1.04f));
        }
    }
}
