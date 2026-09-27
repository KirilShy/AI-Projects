using UnityEngine;

namespace NSWorld.Audio
{
    /// <summary>
    /// The bed the whole city sits on: distant traffic rumble, wind, birds by day, crickets by night,
    /// and now and then something far away — a horn, a siren passing a few streets over, a plane.
    ///
    /// Everything here is 2D except the birds, which are placed around the listener so they come from
    /// somewhere. Levels follow the hour (traffic peaks at the rush hours) and the camera height (a
    /// high camera hears wind, a low one hears the street). Smoothing is in real time, so the mix
    /// never lurches when the clock runs at 60×.
    /// </summary>
    internal sealed class AmbienceAudio
    {
        const float RumbleLevel = 0.13f;
        const float WindLow = 0.01f;
        const float WindHigh = 0.05f;
        const float CricketLevel = 0.06f;

        readonly AudioSource _rumble;
        readonly AudioSource _wind;
        readonly AudioSource _crickets;
        readonly AudioSource _distant;
        readonly OneShotPool _birds;

        readonly AudioClip[] _birdClips;
        readonly AudioClip[] _farHorns;
        readonly AudioClip _siren;
        readonly AudioClip _plane;

        float _rumbleVolume, _windVolume, _cricketVolume;
        float _birdTimer = 4f;
        float _eventTimer;
        float _distantVolume;
        bool _distantSweep;
        float _panFrom, _panTo;

        public AmbienceAudio(Transform root, ClipLibrary clips)
        {
            _rumble = AudioFactory.CreateSource(root, "Ambience Rumble", false, 1f, 1f, null, 8, true);
            _wind = AudioFactory.CreateSource(root, "Ambience Wind", false, 1f, 1f, null, 8, true);
            _crickets = AudioFactory.CreateSource(root, "Ambience Crickets", false, 1f, 1f, null, 12, true);
            _distant = AudioFactory.CreateSource(root, "Ambience Distant", false, 1f, 1f, null, 20, false);
            _birds = new OneShotPool(root, "Ambience Bird", 3, true, 6f, 70f, 30);

            AudioFactory.PlayLooped(_rumble, clips.Get(ClipNames.Rumble));
            AudioFactory.PlayLooped(_wind, clips.Get(ClipNames.Wind));
            AudioFactory.PlayLooped(_crickets, clips.Get(ClipNames.Crickets));

            _birdClips = clips.Variants(ClipNames.BirdPrefix, ClipNames.BirdCount);
            _farHorns = clips.Variants(ClipNames.FarHornPrefix, ClipNames.FarHornCount);
            _siren = clips.Get(ClipNames.Siren);
            _plane = clips.Get(ClipNames.Plane);

            _eventTimer = AudioRandom.Range(40f, 100f);
        }

        public void Update(in AudioEnvironment env)
        {
            float dt = env.DeltaTime;
            float low = 1f - env.Altitude01;

            // Traffic rumble: quiet at night, peaking with the rush hours, fuller down in the street.
            float swell = 0.85f + 0.12f * Mathf.Sin(env.Time * (2f * Mathf.PI / 23f)) +
                          0.08f * Mathf.Sin(env.Time * (2f * Mathf.PI / 37f) + 1f);
            float rumbleTarget = RumbleLevel * TrafficDensity(env.HourOfDay) * Mathf.Lerp(0.55f, 1f, low) * swell;
            _rumbleVolume = AudioFactory.Smooth(_rumbleVolume, rumbleTarget, 0.8f, dt);
            _rumble.volume = _rumbleVolume * env.WorldGain;

            // Wind: always a breath of it, strong over the rooftops. A slow pitch drift moves the whistle.
            float gust = 0.75f + 0.25f * Mathf.Sin(env.Time * (2f * Mathf.PI / 29f));
            float windTarget = Mathf.Lerp(WindLow, WindHigh, Mathf.Pow(env.Altitude01, 0.8f)) * gust;
            _windVolume = AudioFactory.Smooth(_windVolume, windTarget, 0.8f, dt);
            _wind.volume = _windVolume * env.WorldGain;
            _wind.pitch = 1f + 0.04f * Mathf.Sin(env.Time * (2f * Mathf.PI / 41f));

            // Crickets only once it is properly dark.
            float night = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.15f, 0.35f, env.Light));
            float cricketTarget = CricketLevel * night * Mathf.Lerp(0.3f, 1f, low);
            _cricketVolume = AudioFactory.Smooth(_cricketVolume, cricketTarget, 0.5f, dt);
            _crickets.volume = _cricketVolume * env.WorldGain;

            UpdateBirds(env, low);
            UpdateDistant(env);
        }

        /// <summary>0–1 share of peak traffic by hour: a night floor, a daytime plateau, two rush peaks.</summary>
        static float TrafficDensity(float hour)
        {
            float day = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(5f, 8f, hour)) *
                        (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(20f, 23.5f, hour)));
            float morningRush = Mathf.Exp(-Mathf.Pow((hour - 8f) / 1.2f, 2f));
            float eveningRush = Mathf.Exp(-Mathf.Pow((hour - 17.5f) / 1.5f, 2f));
            return Mathf.Clamp01(0.25f + 0.45f * day + 0.3f * morningRush + 0.3f * eveningRush);
        }

        void UpdateBirds(in AudioEnvironment env, float low)
        {
            if (_birdClips.Length == 0) return;

            float hour = env.HourOfDay;
            float day = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.3f, 0.6f, env.Light));
            if (hour < 4.5f || hour > 21f) day = 0f;
            if (day < 0.05f) return;

            _birdTimer -= env.DeltaTime;
            if (_birdTimer > 0f) return;

            // The dawn chorus is busier; so is the street compared with the rooftops.
            bool dawn = hour >= 5f && hour < 8.5f;
            _birdTimer = AudioRandom.Range(1.2f, 6.5f) * (dawn ? 0.45f : 1f) / Mathf.Max(0.35f, day);
            if (AudioRandom.Value < 0.3f) _birdTimer = AudioRandom.Range(0.3f, 0.9f); // an answer from another bird

            Vector2 around = AudioRandom.OnCircle() * AudioRandom.Range(10f, 35f);
            Vector3 position = env.ListenerPosition + new Vector3(around.x, AudioRandom.Range(3f, 10f), around.y);
            float volume = AudioRandom.Range(0.06f, 0.14f) * day * Mathf.Lerp(0.2f, 1f, low) * env.WorldGain;
            _birds.Play(_birdClips[AudioRandom.Range(0, _birdClips.Length)], position, volume, AudioRandom.Range(0.9f, 1.12f));
        }

        void UpdateDistant(in AudioEnvironment env)
        {
            if (_distant.isPlaying)
            {
                if (_distantSweep && _distant.clip != null)
                {
                    float u = Mathf.Clamp01(_distant.time / Mathf.Max(0.01f, _distant.clip.length));
                    _distant.panStereo = Mathf.Lerp(_panFrom, _panTo, u);
                }
                _distant.volume = _distantVolume * env.WorldGain;
                return;
            }

            _eventTimer -= env.DeltaTime;
            if (_eventTimer > 0f) return;
            _eventTimer = AudioRandom.Range(75f, 210f);

            float roll = AudioRandom.Value;
            float daylight = Mathf.Clamp01(env.Light * 1.5f);
            AudioClip clip;
            if (roll < 0.55f && _farHorns.Length > 0)
            {
                clip = _farHorns[AudioRandom.Range(0, _farHorns.Length)];
                _distantVolume = AudioRandom.Range(0.1f, 0.17f) * Mathf.Lerp(0.5f, 1f, TrafficDensity(env.HourOfDay));
                _distantSweep = false;
                _distant.panStereo = AudioRandom.Range(-0.7f, 0.7f);
            }
            else if (roll < 0.8f || _plane == null)
            {
                clip = _siren;
                _distantVolume = AudioRandom.Range(0.09f, 0.14f);
                _distantSweep = true;
            }
            else
            {
                clip = _plane;
                _distantVolume = AudioRandom.Range(0.12f, 0.18f) * Mathf.Lerp(0.6f, 1f, daylight);
                _distantSweep = true;
            }
            if (clip == null) return;

            if (_distantSweep)
            {
                _panFrom = AudioRandom.Value < 0.5f ? -0.7f : 0.7f;
                _panTo = -_panFrom * AudioRandom.Range(0.4f, 1f);
                _distant.panStereo = _panFrom;
            }
            _distant.clip = clip;
            _distant.pitch = AudioRandom.Range(0.94f, 1.06f);
            _distant.volume = _distantVolume * env.WorldGain;
            _distant.Play();
        }
    }
}
