using System;

namespace NSWorld.Audio
{
    // Signal-processing building blocks for the clip synthesiser. Everything in this file is plain
    // managed maths with no UnityEngine calls, because clips are synthesised on a worker thread.

    /// <summary>Raw samples for one clip, produced off the main thread and turned into an AudioClip on it.</summary>
    internal sealed class ClipData
    {
        public readonly string Name;
        public readonly int Channels;
        public readonly int SampleRate;
        public readonly float[] Samples; // interleaved

        public ClipData(string name, int channels, int sampleRate, float[] samples)
        {
            Name = name;
            Channels = channels;
            SampleRate = sampleRate;
            Samples = samples;
        }

        public int Frames => Samples.Length / Channels;
    }

    /// <summary>Xorshift32. Deterministic and thread-confined, unlike UnityEngine.Random.</summary>
    internal sealed class SynthRandom
    {
        uint _state;

        public SynthRandom(uint seed) => _state = seed == 0u ? 0x9E3779B9u : seed;

        public uint NextUInt()
        {
            uint x = _state;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _state = x;
            return x;
        }

        /// <summary>Uniform in [0, 1).</summary>
        public float Value() => (NextUInt() >> 8) * (1f / 16777216f);

        public float Range(float min, float max) => min + (max - min) * Value();

        /// <summary>Uniform in [-1, 1).</summary>
        public float Bipolar() => Value() * 2f - 1f;

        public int Next(int maxExclusive)
        {
            if (maxExclusive <= 1) return 0;
            int n = (int)(Value() * maxExclusive);
            return n >= maxExclusive ? maxExclusive - 1 : n;
        }
    }

    /// <summary>
    /// A slow random control curve: a handful of random points joined by cosine interpolation.
    /// Periodic over u = [0, 1), so it can modulate a loop without a seam.
    /// </summary>
    internal sealed class Wobble
    {
        readonly float[] _points;

        public Wobble(SynthRandom random, int points, float min, float max)
        {
            _points = new float[Math.Max(2, points)];
            for (int i = 0; i < _points.Length; i++) _points[i] = random.Range(min, max);
        }

        public float At(double u)
        {
            int n = _points.Length;
            double x = (u - Math.Floor(u)) * n;
            int i = (int)x;
            if (i >= n) i = n - 1;
            float f = (float)(x - i);
            float t = (1f - (float)Math.Cos(f * Math.PI)) * 0.5f;
            float a = _points[i];
            float b = _points[(i + 1) % n];
            return a + (b - a) * t;
        }
    }

    /// <summary>One-pole low-pass (and, by subtraction, high-pass) filter.</summary>
    internal sealed class OnePole
    {
        readonly float _sampleRate;
        float _a;
        float _y;

        public OnePole(float cutoffHz, float sampleRate)
        {
            _sampleRate = sampleRate;
            SetCutoff(cutoffHz);
        }

        public void SetCutoff(float cutoffHz)
        {
            float fc = Math.Max(1f, Math.Min(cutoffHz, _sampleRate * 0.45f));
            _a = 1f - (float)Math.Exp(-2.0 * Math.PI * fc / _sampleRate);
        }

        public float Low(float x)
        {
            _y += _a * (x - _y);
            return _y;
        }

        public float High(float x) => x - Low(x);
    }

    /// <summary>
    /// Topology-preserving state-variable filter (Zavalishin). Stable under per-sample cutoff
    /// modulation, which the wind and whoosh sweeps rely on. <see cref="Band"/> is normalised to unity
    /// gain at the centre frequency.
    /// </summary>
    internal sealed class Svf
    {
        readonly float _sampleRate;
        float _ic1, _ic2, _k, _a1, _a2, _a3;

        public float Low, Band, High;

        public Svf(float sampleRate, float cutoffHz, float q)
        {
            _sampleRate = sampleRate;
            Set(cutoffHz, q);
        }

        public void Set(float cutoffHz, float q)
        {
            float fc = Math.Max(10f, Math.Min(cutoffHz, _sampleRate * 0.45f));
            float g = (float)Math.Tan(Math.PI * fc / _sampleRate);
            _k = 1f / Math.Max(0.1f, q);
            _a1 = 1f / (1f + g * (g + _k));
            _a2 = g * _a1;
            _a3 = g * _a2;
        }

        public void Process(float x)
        {
            float v3 = x - _ic2;
            float v1 = _a1 * _ic1 + _a2 * v3;
            float v2 = _ic2 + _a2 * _ic1 + _a3 * v3;
            _ic1 = 2f * v1 - _ic1;
            _ic2 = 2f * v2 - _ic2;
            Low = v2;
            Band = v1 * _k;
            High = x - _k * v1 - v2;
        }
    }

    internal static class Dsp
    {
        public const double TwoPi = Math.PI * 2.0;

        public static float Clamp01(float x) => x < 0f ? 0f : x > 1f ? 1f : x;

        public static float SmoothStep(float edge0, float edge1, float x)
        {
            float t = Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        public static float Sin(double radians) => (float)Math.Sin(radians);

        /// <summary>Exponential decay with a short linear attack, so nothing starts with a click.</summary>
        public static float Hit(float t, float attack, float decay)
        {
            if (t < 0f) return 0f;
            if (t < attack) return t / attack;
            return (float)Math.Exp(-(t - attack) / decay);
        }

        /// <summary>Raised-sine window over [0, 1]: silent at both ends.</summary>
        public static float Window(float u, float power = 1f)
        {
            if (u <= 0f || u >= 1f) return 0f;
            float w = (float)Math.Sin(u * Math.PI);
            return power == 1f ? w : (float)Math.Pow(w, power);
        }

        /// <summary>
        /// Turns a buffer of <paramref name="loopFrames"/> + <paramref name="fadeFrames"/> frames into a
        /// seamless loop of <paramref name="loopFrames"/>: the overhang is cross-faded (equal power,
        /// which suits the uncorrelated noise it is used on) into the start, so the last frame flows
        /// straight into the first.
        /// </summary>
        public static float[] LoopCrossfade(float[] source, int channels, int loopFrames, int fadeFrames)
        {
            var result = new float[loopFrames * channels];
            Array.Copy(source, result, result.Length);
            for (int i = 0; i < fadeFrames; i++)
            {
                double theta = (i + 0.5) / fadeFrames * Math.PI * 0.5;
                float fadeIn = (float)Math.Sin(theta);
                float fadeOut = (float)Math.Cos(theta);
                for (int c = 0; c < channels; c++)
                {
                    int head = i * channels + c;
                    int tail = (loopFrames + i) * channels + c;
                    result[head] = source[head] * fadeIn + source[tail] * fadeOut;
                }
            }
            return result;
        }

        /// <summary>Scales the buffer so its largest sample is <paramref name="peak"/>.</summary>
        public static void Normalize(float[] data, float peak)
        {
            float max = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                float a = Math.Abs(data[i]);
                if (float.IsNaN(a) || float.IsInfinity(a))
                {
                    data[i] = 0f;
                    continue;
                }
                if (a > max) max = a;
            }
            if (max < 1e-9f) return;
            float scale = peak / max;
            for (int i = 0; i < data.Length; i++) data[i] *= scale;
        }

        /// <summary>Short linear fades at both ends of a one-shot, a guard against clicks.</summary>
        public static void FadeEdges(float[] data, int channels, int fadeFrames)
        {
            int frames = data.Length / channels;
            fadeFrames = Math.Min(fadeFrames, frames / 2);
            for (int i = 0; i < fadeFrames; i++)
            {
                float g = (float)i / fadeFrames;
                for (int c = 0; c < channels; c++)
                {
                    data[i * channels + c] *= g;
                    data[(frames - 1 - i) * channels + c] *= g;
                }
            }
        }

        public static void SoftClip(float[] data, float drive)
        {
            for (int i = 0; i < data.Length; i++) data[i] = (float)Math.Tanh(data[i] * drive);
        }

        /// <summary>Adds <paramref name="source"/> into <paramref name="target"/> at a frame offset, wrapping.</summary>
        public static void MixWrapped(float[] target, float[] source, int offset, float gain)
        {
            int n = target.Length;
            for (int i = 0; i < source.Length; i++)
            {
                int j = (offset + i) % n;
                if (j < 0) j += n;
                target[j] += source[i] * gain;
            }
        }

        /// <summary>Adds attenuated, progressively duller copies: a cheap impression of echoes off buildings.</summary>
        public static float[] AddEchoes(float[] dry, float sampleRate, float[] delays, float[] gains, float tailCutoff)
        {
            int extra = (int)(delays[delays.Length - 1] * sampleRate) + 1;
            var result = new float[dry.Length + extra];
            Array.Copy(dry, result, dry.Length);

            var wet = new float[dry.Length];
            var lp = new OnePole(tailCutoff, sampleRate);
            for (int i = 0; i < dry.Length; i++) wet[i] = lp.Low(dry[i]);

            for (int e = 0; e < delays.Length; e++)
            {
                int offset = (int)(delays[e] * sampleRate);
                var dull = new OnePole(tailCutoff * (1f - 0.12f * e), sampleRate);
                for (int i = 0; i < wet.Length; i++) result[offset + i] += dull.Low(wet[i]) * gains[e];
            }
            return result;
        }
    }
}
