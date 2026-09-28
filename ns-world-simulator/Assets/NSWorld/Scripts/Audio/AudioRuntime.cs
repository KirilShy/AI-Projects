using System.Collections.Generic;
using NSWorld.Core;
using UnityEngine;

namespace NSWorld.Audio
{
    /// <summary>
    /// Audio's own random numbers. The bootstrap seeds UnityEngine.Random for a reproducible
    /// simulation; if sound drew from that stream, whether a bird sang would change what the citizens
    /// did. Main thread only.
    /// </summary>
    internal static class AudioRandom
    {
        static readonly System.Random Rng = new System.Random(System.Environment.TickCount);

        public static float Value => (float)Rng.NextDouble();

        public static float Range(float min, float max) => min + (max - min) * (float)Rng.NextDouble();

        /// <summary>Integer in [min, maxExclusive).</summary>
        public static int Range(int min, int maxExclusive) => maxExclusive <= min ? min : Rng.Next(min, maxExclusive);

        /// <summary>A random horizontal direction.</summary>
        public static Vector2 OnCircle()
        {
            float angle = Value * Mathf.PI * 2f;
            return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        }
    }

    /// <summary>The synthesised clips as AudioClips, created once on the main thread and owned here.</summary>
    internal sealed class ClipLibrary
    {
        readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>();

        public long SampleCount { get; private set; }

        public ClipLibrary(List<ClipData> data)
        {
            for (int i = 0; i < data.Count; i++)
            {
                ClipData d = data[i];
                if (d == null || d.Samples == null || d.Frames <= 0) continue;
                AudioClip clip = AudioClip.Create(d.Name, d.Frames, d.Channels, d.SampleRate, false);
                clip.SetData(d.Samples, 0);
                clip.hideFlags = HideFlags.DontSave;
                _clips[d.Name] = clip;
                SampleCount += d.Samples.Length;
            }
        }

        public AudioClip Get(string name) => _clips.TryGetValue(name, out AudioClip clip) ? clip : null;

        public AudioClip[] Variants(string prefix, int count)
        {
            var list = new List<AudioClip>(count);
            for (int i = 0; i < count; i++)
            {
                AudioClip clip = Get(prefix + i);
                if (clip != null) list.Add(clip);
            }
            return list.ToArray();
        }

        public void Destroy()
        {
            foreach (AudioClip clip in _clips.Values)
                if (clip != null) Object.Destroy(clip);
            _clips.Clear();
        }
    }

    /// <summary>Everything a player needs to know about the moment, computed once per frame.</summary>
    internal struct AudioEnvironment
    {
        public SimulationContext Context;
        public Vector3 ListenerPosition;
        /// <summary>Listener height above street level, metres.</summary>
        public float Height;
        /// <summary>0 at street level, 1 high above the rooftops.</summary>
        public float Altitude01;
        public float HourOfDay;
        /// <summary>0 = night, 1 = full daylight, as published by the day/night cycle.</summary>
        public float Light;
        public bool Paused;
        /// <summary>World/ambience volume × menu ducking × start-up fade-in.</summary>
        public float WorldGain;
        public float DeltaTime;
        public float Time;

        public EntityRegistry Entities => Context?.World?.Entities;
    }

    internal static class AudioFactory
    {
        public static AudioSource CreateSource(Transform parent, string name, bool spatial, float minDistance,
            float maxDistance, AnimationCurve rolloff, int priority, bool loop)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            AudioSource source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = loop;
            source.priority = priority;
            source.volume = 0f;
            // Doppler is off everywhere: pooled voices jump between vehicles, and a fast-flying camera
            // would warble every engine. Vehicles apply their own, relative to the vehicle only.
            source.dopplerLevel = 0f;
            source.spatialBlend = spatial ? 1f : 0f;
            if (spatial)
            {
                source.rolloffMode = AudioRolloffMode.Custom;
                source.minDistance = minDistance;
                source.maxDistance = maxDistance;
                if (rolloff != null) source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, rolloff);
                source.spread = 0f;
            }
            return source;
        }

        /// <summary>
        /// Inverse-distance attenuation that reaches true silence at <paramref name="maxDistance"/>
        /// (Unity's logarithmic mode never does, which leaves far pooled voices faintly audible).
        /// Custom-rolloff curves are in distance / maxDistance.
        /// </summary>
        public static AnimationCurve Rolloff(float minDistance, float maxDistance)
        {
            var times = new List<float> { 0f };
            var values = new List<float> { 1f };
            float d = minDistance;
            while (d < maxDistance * 0.98f)
            {
                float x = d / maxDistance;
                times.Add(x);
                values.Add(minDistance / d * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.55f, 1f, x))));
                d *= 1.5f;
            }
            times.Add(1f);
            values.Add(0f);

            var keys = new Keyframe[times.Count];
            for (int i = 0; i < keys.Length; i++)
            {
                int a = Mathf.Max(0, i - 1);
                int b = Mathf.Min(keys.Length - 1, i + 1);
                float slope = (values[b] - values[a]) / Mathf.Max(0.0001f, times[b] - times[a]);
                if (i == 0) slope = 0f;
                keys[i] = new Keyframe(times[i], values[i], slope, slope);
            }
            return new AnimationCurve(keys);
        }

        public static void PlayLooped(AudioSource source, AudioClip clip)
        {
            if (source == null || clip == null) return;
            source.clip = clip;
            source.Play();
            // A random start point, so two voices on the same clip never phase against each other.
            source.timeSamples = AudioRandom.Range(0, Mathf.Max(1, clip.samples - 1));
        }

        /// <summary>Frame-rate independent approach towards <paramref name="target"/>.</summary>
        public static float Smooth(float current, float target, float rate, float deltaTime) =>
            current + (target - current) * (1f - Mathf.Exp(-rate * deltaTime));
    }

    /// <summary>A small round-robin pool of sources for one-shots, preferring idle ones.</summary>
    internal sealed class OneShotPool
    {
        readonly AudioSource[] _sources;
        int _next;

        public OneShotPool(Transform parent, string name, int count, bool spatial, float minDistance, float maxDistance,
            int priority, bool bypassListenerEffects = false)
        {
            AnimationCurve rolloff = spatial ? AudioFactory.Rolloff(minDistance, maxDistance) : null;
            _sources = new AudioSource[Mathf.Max(1, count)];
            for (int i = 0; i < _sources.Length; i++)
            {
                AudioSource source = AudioFactory.CreateSource(parent, $"{name} {i}", spatial, minDistance, maxDistance,
                    rolloff, priority, false);
                source.bypassListenerEffects = bypassListenerEffects;
                source.bypassReverbZones = bypassListenerEffects;
                _sources[i] = source;
            }
        }

        public AudioSource Play(AudioClip clip, Vector3 position, float volume, float pitch, float pan = 0f)
        {
            if (clip == null || volume <= 0.0005f) return null;

            AudioSource chosen = null;
            for (int k = 0; k < _sources.Length; k++)
            {
                int index = (_next + k) % _sources.Length;
                if (_sources[index] != null && !_sources[index].isPlaying)
                {
                    chosen = _sources[index];
                    _next = (index + 1) % _sources.Length;
                    break;
                }
            }
            if (chosen == null)
            {
                chosen = _sources[_next];
                _next = (_next + 1) % _sources.Length;
            }
            if (chosen == null) return null;

            chosen.transform.position = position;
            chosen.clip = clip;
            chosen.volume = Mathf.Clamp01(volume);
            chosen.pitch = pitch;
            chosen.panStereo = pan;
            chosen.Play();
            return chosen;
        }

        public void StopAll()
        {
            for (int i = 0; i < _sources.Length; i++)
                if (_sources[i] != null) _sources[i].Stop();
        }
    }

    /// <summary>Keeps the <c>Capacity</c> nearest candidates, sorted, without allocating.</summary>
    internal sealed class NearestSet<T> where T : class
    {
        public readonly T[] Items;
        public readonly float[] Distances;
        public int Count;

        public NearestSet(int capacity)
        {
            Items = new T[capacity];
            Distances = new float[capacity];
        }

        public void Clear()
        {
            for (int i = 0; i < Count; i++) Items[i] = null;
            Count = 0;
        }

        public void Offer(T item, float sqrDistance)
        {
            int capacity = Items.Length;
            if (Count == capacity && sqrDistance >= Distances[capacity - 1]) return;

            int i = Count < capacity ? Count++ : capacity - 1;
            while (i > 0 && Distances[i - 1] > sqrDistance)
            {
                Items[i] = Items[i - 1];
                Distances[i] = Distances[i - 1];
                i--;
            }
            Items[i] = item;
            Distances[i] = sqrDistance;
        }

        public bool Contains(T item)
        {
            for (int i = 0; i < Count; i++)
                if (ReferenceEquals(Items[i], item)) return true;
            return false;
        }
    }
}
