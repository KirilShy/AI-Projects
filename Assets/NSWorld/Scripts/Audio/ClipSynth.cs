using System;
using System.Collections.Generic;

namespace NSWorld.Audio
{
    /// <summary>Names of every synthesised clip, shared by the synthesiser and the players.</summary>
    internal static class ClipNames
    {
        public const string Rumble = "amb_rumble";
        public const string Wind = "amb_wind";
        public const string Crickets = "amb_crickets";
        public const string BirdPrefix = "amb_bird_";
        public const int BirdCount = 7;
        public const string FarHornPrefix = "amb_far_horn_";
        public const int FarHornCount = 2;
        public const string Siren = "amb_siren";
        public const string Plane = "amb_plane";

        public const string EnginePetrol = "veh_engine_petrol";
        public const string EngineDiesel = "veh_engine_diesel";
        public const string EngineElectric = "veh_engine_electric";
        public const string Tyres = "veh_tyres";
        public const string Horn = "veh_horn";
        public const string HornDouble = "veh_horn_double";
        public const string HornTruck = "veh_horn_truck";
        public const string AirBrake = "veh_air_brake";

        public const string RobotWhir = "bot_whir";
        public const string RobotBrush = "bot_brush";
        public const string RobotBuzz = "bot_buzz";
        public const string Chime = "bot_chime";

        public const string StepPrefix = "step_citizen_";
        public const int StepCount = 6;
        public const string PlayerStepPrefix = "step_player_";
        public const int PlayerStepCount = 5;
        public const string SignalTick = "signal_tick";

        public const string UiClick = "ui_click";
        public const string UiHover = "ui_hover";
        public const string UiOpen = "ui_open";
        public const string UiClose = "ui_close";
    }

    /// <summary>
    /// Synthesises every sound in the game from scratch — the project ships no audio assets. Runs on a
    /// worker thread at start-up (a few hundred milliseconds of maths); the main thread then turns the
    /// buffers into AudioClips.
    ///
    /// Loops are made seamless one of two ways: tonal material uses only frequencies with a whole
    /// number of cycles in the loop, so it is exactly periodic; noise is generated long and its overhang
    /// cross-faded into the start. 3D material is mono, the ambience beds are stereo.
    /// </summary>
    internal static class ClipSynth
    {
        public static List<ClipData> GenerateAll(int sampleRate, uint seed)
        {
            var master = new SynthRandom(seed);
            var clips = new List<ClipData>(48);
            int sr = sampleRate;

            clips.Add(Rumble(sr, new SynthRandom(master.NextUInt())));
            clips.Add(Wind(sr, new SynthRandom(master.NextUInt())));
            clips.Add(Crickets(sr, new SynthRandom(master.NextUInt())));
            for (int i = 0; i < ClipNames.BirdCount; i++)
                clips.Add(Bird(ClipNames.BirdPrefix + i, sr, new SynthRandom(master.NextUInt()), i));
            for (int i = 0; i < ClipNames.FarHornCount; i++)
                clips.Add(FarHorn(ClipNames.FarHornPrefix + i, sr, new SynthRandom(master.NextUInt()), i));
            clips.Add(Siren(sr));
            clips.Add(Plane(sr, new SynthRandom(master.NextUInt())));

            clips.Add(Engine(ClipNames.EnginePetrol, sr, new SynthRandom(master.NextUInt()), 30f, 26, 0.8f,
                110f, 320f, 0.35f, 700f, 2.4f, 4.0, 0f));
            clips.Add(Engine(ClipNames.EngineDiesel, sr, new SynthRandom(master.NextUInt()), 20f, 34, 0.7f,
                70f, 240f, 0.45f, 500f, 3.0f, 6.0, 0.35f));
            clips.Add(ElectricMotor(sr, new SynthRandom(master.NextUInt())));
            clips.Add(Tyres(sr, new SynthRandom(master.NextUInt())));
            clips.Add(Horn(ClipNames.Horn, sr, 410f, 515f, new[] { 0f }, 0.3f, 3200f, 0.75f));
            clips.Add(Horn(ClipNames.HornDouble, sr, 402f, 506f, new[] { 0f, 0.2f }, 0.12f, 3200f, 0.75f));
            clips.Add(Horn(ClipNames.HornTruck, sr, 185f, 233f, new[] { 0f }, 0.65f, 2400f, 0.8f));
            clips.Add(AirBrake(sr, new SynthRandom(master.NextUInt())));

            clips.Add(RobotWhir(sr, new SynthRandom(master.NextUInt())));
            clips.Add(RobotBrush(sr, new SynthRandom(master.NextUInt())));
            clips.Add(RobotBuzz(sr, new SynthRandom(master.NextUInt())));
            clips.Add(Chime(sr));

            for (int i = 0; i < ClipNames.StepCount; i++)
                clips.Add(Footstep(ClipNames.StepPrefix + i, sr, new SynthRandom(master.NextUInt()), false));
            for (int i = 0; i < ClipNames.PlayerStepCount; i++)
                clips.Add(Footstep(ClipNames.PlayerStepPrefix + i, sr, new SynthRandom(master.NextUInt()), true));
            clips.Add(SignalTick(sr, new SynthRandom(master.NextUInt())));

            clips.Add(UiClick(sr, new SynthRandom(master.NextUInt())));
            clips.Add(UiHover(sr));
            clips.Add(Whoosh(ClipNames.UiOpen, sr, new SynthRandom(master.NextUInt()), true));
            clips.Add(Whoosh(ClipNames.UiClose, sr, new SynthRandom(master.NextUInt()), false));

            return clips;
        }

        // ------------------------------------------------------------------------------ ambience

        /// <summary>
        /// The city's distant traffic: brown noise low-passed into a rumble with slow swells, plus
        /// mid-band "passes" — a far-off car going by on one side or the other.
        /// </summary>
        static ClipData Rumble(int sr, SynthRandom r)
        {
            int loop = sr * 12, fade = sr, total = loop + fade;
            var buffer = new float[total * 2];

            var swell = new Wobble(r, 30, 0.45f, 1f);
            var bandCentre = new Wobble(r, 20, 320f, 720f);

            var passL = new float[total];
            var passR = new float[total];
            for (int p = 0; p < 10; p++)
            {
                int centre = r.Next(total);
                int half = (int)(r.Range(1.5f, 3.2f) * sr);
                float amp = r.Range(0.3f, 1f);
                float pan = r.Bipolar();
                float gl = (float)Math.Cos((pan + 1f) * Math.PI * 0.25);
                float gr = (float)Math.Sin((pan + 1f) * Math.PI * 0.25);
                for (int i = -half; i < half; i++)
                {
                    int j = centre + i;
                    if (j < 0 || j >= total) continue;
                    float w = Dsp.Window((i + half) / (2f * half), 2f) * amp;
                    passL[j] += w * gl;
                    passR[j] += w * gr;
                }
            }

            var brown = new float[2];
            var lpA = new[] { new OnePole(260f, sr), new OnePole(260f, sr) };
            var lpB = new[] { new OnePole(160f, sr), new OnePole(160f, sr) };
            var hp = new[] { new OnePole(22f, sr), new OnePole(22f, sr) };
            var band = new[] { new Svf(sr, 480f, 0.8f), new Svf(sr, 520f, 0.8f) };

            for (int i = 0; i < total; i++)
            {
                float u = (float)i / total;
                float s = swell.At(u);
                if ((i & 63) == 0)
                {
                    float fc = bandCentre.At(u);
                    band[0].Set(fc, 0.8f);
                    band[1].Set(fc * 1.08f, 0.8f);
                }

                float shared = r.Bipolar();
                for (int c = 0; c < 2; c++)
                {
                    float white = shared * 0.55f + r.Bipolar() * 0.8f;
                    brown[c] = brown[c] * 0.997f + white * 0.06f;
                    float low = hp[c].High(lpB[c].Low(lpA[c].Low(brown[c])));
                    band[c].Process(white);
                    float pass = c == 0 ? passL[i] : passR[i];
                    buffer[i * 2 + c] = low * s + band[c].Band * (0.25f + 0.9f * pass) * (0.6f + 0.4f * s);
                }
            }

            float[] looped = Dsp.LoopCrossfade(buffer, 2, loop, fade);
            Dsp.Normalize(looped, 0.9f);
            return new ClipData(ClipNames.Rumble, 2, sr, looped);
        }

        /// <summary>Band-passed noise whose centre and resonance rise in the gusts, over a low body.</summary>
        static ClipData Wind(int sr, SynthRandom r)
        {
            int loop = sr * 14, fade = sr * 2, total = loop + fade;
            var buffer = new float[total * 2];

            var gust = new Wobble(r, 16, 0f, 1f);
            var flutter = new Wobble(r, 60, 0f, 1f);
            var band = new[] { new Svf(sr, 400f, 1f), new Svf(sr, 420f, 1f) };
            var body = new[] { new OnePole(140f, sr), new OnePole(140f, sr) };
            var gusts = new float[2];

            for (int i = 0; i < total; i++)
            {
                double u = (double)i / total;
                float shared = r.Bipolar();
                for (int c = 0; c < 2; c++)
                {
                    if ((i & 31) == 0)
                    {
                        float g = gust.At(u + c * 0.004) * 0.75f + flutter.At(u + c * 0.01) * 0.25f;
                        g = (float)Math.Pow(Dsp.Clamp01(g), 1.6);
                        gusts[c] = g;
                        band[c].Set(230f + 620f * g + c * 25f, 0.8f + 2.4f * g);
                    }

                    float gc = gusts[c];
                    float white = shared * 0.5f + r.Bipolar() * 0.85f;
                    band[c].Process(white);
                    buffer[i * 2 + c] = band[c].Band * (0.15f + 0.85f * gc) + body[c].Low(white) * (0.2f + 0.8f * gc) * 1.2f;
                }
            }

            float[] looped = Dsp.LoopCrossfade(buffer, 2, loop, fade);
            Dsp.Normalize(looped, 0.9f);
            return new ClipData(ClipNames.Wind, 2, sr, looped);
        }

        struct Cricket
        {
            public float Frequency, Period, Pan, Gain;
            public int Pulses;

            public Cricket(float frequency, float period, int pulses, float pan, float gain)
            {
                Frequency = frequency;
                Period = period;
                Pulses = pulses;
                Pan = pan;
                Gain = gain;
            }
        }

        /// <summary>
        /// A few crickets, each chirping a short train of sine pulses on its own period. Every period
        /// divides the loop length and events wrap around the end, so the loop is exactly periodic.
        /// </summary>
        static ClipData Crickets(int sr, SynthRandom r)
        {
            const float seconds = 8f;
            int frames = (int)(seconds * sr);
            var left = new float[frames];
            var right = new float[frames];

            Cricket[] crickets =
            {
                new Cricket(4350f, 0.5f, 3, -0.55f, 1f),
                new Cricket(4700f, 0.8f, 4, 0.6f, 0.75f),
                new Cricket(3950f, 1.0f, 3, 0.1f, 0.45f),
                new Cricket(5050f, 0.4f, 2, -0.2f, 0.3f)
            };

            int pulseLength = (int)(0.016f * sr);
            for (int k = 0; k < crickets.Length; k++)
            {
                Cricket cricket = crickets[k];
                int count = (int)Math.Round(seconds / cricket.Period);
                float offset = r.Range(0f, cricket.Period);
                float gl = (float)Math.Cos((cricket.Pan + 1f) * Math.PI * 0.25);
                float gr = (float)Math.Sin((cricket.Pan + 1f) * Math.PI * 0.25);

                for (int chirp = 0; chirp < count; chirp++)
                {
                    if (r.Value() < 0.12f) continue; // a missed chirp keeps the pattern from sounding mechanical
                    float amp = cricket.Gain * r.Range(0.7f, 1f);
                    double start = offset + chirp * cricket.Period + r.Range(-0.01f, 0.01f);
                    for (int p = 0; p < cricket.Pulses; p++)
                    {
                        int s0 = (int)((start + p * 0.031) * sr);
                        for (int n = 0; n < pulseLength; n++)
                        {
                            double t = n / (double)sr;
                            float env = Dsp.Window(n / (float)pulseLength, 2f);
                            float v = Dsp.Sin(Dsp.TwoPi * cricket.Frequency * t) * env * amp;
                            int idx = ((s0 + n) % frames + frames) % frames;
                            left[idx] += v * gl;
                            right[idx] += v * gr;
                        }
                    }
                }
            }

            var data = new float[frames * 2];
            for (int i = 0; i < frames; i++)
            {
                data[i * 2] = left[i];
                data[i * 2 + 1] = right[i];
            }
            Dsp.Normalize(data, 0.7f);
            return new ClipData(ClipNames.Crickets, 2, sr, data);
        }

        struct BirdNote
        {
            public float Start, Duration, From, To, VibratoRate, VibratoDepth, Amplitude;
        }

        /// <summary>Songbird calls from FM sweeps: falling chirps, a quick trill, or a rising whistle.</summary>
        static ClipData Bird(string name, int sr, SynthRandom r, int variant)
        {
            var notes = new List<BirdNote>(16);
            float t = 0.01f;
            switch (variant % 3)
            {
                case 0:
                {
                    int n = 2 + r.Next(3);
                    float baseFrequency = r.Range(2900f, 4200f);
                    for (int k = 0; k < n; k++)
                    {
                        float duration = r.Range(0.05f, 0.1f);
                        float from = baseFrequency * r.Range(0.95f, 1.08f);
                        notes.Add(new BirdNote
                        {
                            Start = t, Duration = duration, From = from, To = from * r.Range(0.62f, 0.85f),
                            Amplitude = r.Range(0.7f, 1f)
                        });
                        t += duration + r.Range(0.04f, 0.09f);
                    }
                    break;
                }
                case 1:
                {
                    int n = 7 + r.Next(6);
                    float top = r.Range(3600f, 4600f);
                    float step = r.Range(40f, 90f);
                    for (int k = 0; k < n; k++)
                    {
                        float from = top - k * step;
                        notes.Add(new BirdNote
                        {
                            Start = t, Duration = 0.024f, From = from, To = from * 1.18f,
                            Amplitude = 0.6f + 0.4f * k / n
                        });
                        t += 0.037f;
                    }
                    break;
                }
                default:
                {
                    int n = 1 + r.Next(2);
                    for (int k = 0; k < n; k++)
                    {
                        float duration = r.Range(0.16f, 0.28f);
                        float from = r.Range(2100f, 2900f);
                        notes.Add(new BirdNote
                        {
                            Start = t, Duration = duration, From = from, To = from * r.Range(1.15f, 1.35f),
                            VibratoRate = r.Range(18f, 32f), VibratoDepth = r.Range(40f, 90f), Amplitude = 1f
                        });
                        t += duration + r.Range(0.08f, 0.15f);
                    }
                    break;
                }
            }

            int frames = (int)((t + 0.05f) * sr);
            var data = new float[frames];
            for (int k = 0; k < notes.Count; k++)
            {
                BirdNote note = notes[k];
                int s0 = (int)(note.Start * sr);
                int length = (int)(note.Duration * sr);
                double phase = 0.0;
                for (int n = 0; n < length && s0 + n < frames; n++)
                {
                    float u = n / (float)length;
                    double time = n / (double)sr;
                    double f = note.From + (note.To - note.From) * u +
                               note.VibratoDepth * Math.Sin(Dsp.TwoPi * note.VibratoRate * time);
                    phase += Dsp.TwoPi * f / sr;
                    float env = Dsp.Window(u, 1.5f);
                    data[s0 + n] += note.Amplitude * env * (Dsp.Sin(phase) + 0.12f * Dsp.Sin(phase * 2.0));
                }
            }

            Dsp.Normalize(data, 0.6f);
            Dsp.FadeEdges(data, 1, sr / 500);
            return new ClipData(name, 1, sr, data);
        }

        /// <summary>A car horn somewhere down the street: muffled by distance, trailed by echoes.</summary>
        static ClipData FarHorn(string name, int sr, SynthRandom r, int variant)
        {
            float fa = r.Range(370f, 420f);
            float[] starts = variant == 0 ? new[] { 0f } : new[] { 0f, 0.26f };
            float duration = variant == 0 ? 0.55f : 0.17f;
            float[] dry = HornSamples(sr, fa, fa * 1.26f, starts, duration, 1100f);

            float[] wet = Dsp.AddEchoes(dry, sr,
                new[] { 0.12f, 0.25f, 0.43f, 0.68f, 0.97f },
                new[] { 0.5f, 0.36f, 0.25f, 0.15f, 0.08f }, 900f);
            Dsp.FadeEdges(wet, 1, sr / 100);
            Dsp.Normalize(wet, 0.7f);
            return new ClipData(name, 1, sr, wet);
        }

        /// <summary>An emergency siren wailing past a few streets away: approach, Doppler drop, fade.</summary>
        static ClipData Siren(int sr)
        {
            const float seconds = 11f;
            int frames = (int)(seconds * sr);
            var data = new float[frames];
            var lp1 = new OnePole(1500f, sr);
            var lp2 = new OnePole(1900f, sr);
            double phase = 0.0;

            for (int i = 0; i < frames; i++)
            {
                double t = i / (double)sr;
                double wail = 0.5 - 0.5 * Math.Cos(Dsp.TwoPi * t / 2.9);
                double doppler = 1.0 - 0.035 * Math.Tanh((t - 5.8) / 1.4);
                double f = (620.0 + 520.0 * wail) * doppler;
                phase += Dsp.TwoPi * f / sr;
                float s = Dsp.Sin(phase) + 0.28f * Dsp.Sin(phase * 3.0) + 0.12f * Dsp.Sin(phase * 2.0);
                float amp = Dsp.SmoothStep(0f, 5f, (float)t) * (1f - Dsp.SmoothStep(6.2f, seconds, (float)t));
                data[i] = lp2.Low(lp1.Low(s)) * amp;
            }

            float[] wet = Dsp.AddEchoes(data, sr, new[] { 0.16f, 0.37f }, new[] { 0.3f, 0.15f }, 1000f);
            Dsp.FadeEdges(wet, 1, sr / 20);
            Dsp.Normalize(wet, 0.7f);
            return new ClipData(ClipNames.Siren, 1, sr, wet);
        }

        /// <summary>A jet high overhead: a broad roar that brightens as it passes, with a faint turbine tone.</summary>
        static ClipData Plane(int sr, SynthRandom r)
        {
            const float seconds = 16f;
            int frames = (int)(seconds * sr);
            var data = new float[frames];
            var lp = new OnePole(200f, sr);
            var lp2 = new OnePole(600f, sr);
            var hp = new OnePole(25f, sr);
            float brown = 0f;
            double phase = 0.0;

            for (int i = 0; i < frames; i++)
            {
                float t = i / (float)sr;
                float closeness = (float)Math.Exp(-Math.Pow((t - 7f) / 3.2f, 2.0));
                if ((i & 63) == 0)
                {
                    lp.SetCutoff(180f + 700f * closeness);
                    lp2.SetCutoff(400f + 900f * closeness);
                }

                float white = r.Bipolar();
                brown = brown * 0.995f + white * 0.08f;
                float body = lp2.Low(lp.Low(hp.High(brown * 0.6f + white * 0.4f)));
                float env = closeness * 0.85f + 0.15f * Dsp.Window(t / seconds);

                double f = 480.0 * (1.0 - 0.04 * Math.Tanh((t - 7.0) / 2.0));
                phase += Dsp.TwoPi * f / sr;
                float tone = Dsp.Sin(phase) * 0.012f * closeness * closeness;

                data[i] = body * env + tone;
            }

            Dsp.FadeEdges(data, 1, sr / 2);
            Dsp.Normalize(data, 0.7f);
            return new ClipData(ClipNames.Plane, 1, sr, data);
        }

        // ------------------------------------------------------------------------------ vehicles

        /// <summary>
        /// A combustion engine at a fixed reference speed; the player pitches it with RPM. A stack of
        /// firing-frequency harmonics (half orders too, for the lumpy crank rhythm) shaped by two
        /// body resonances, per-cycle amplitude jitter so no two firings are identical, and exhaust
        /// noise pulsed at the firing rate. Diesel adds a clatter burst at each injection.
        /// </summary>
        static ClipData Engine(string name, int sr, SynthRandom r, float fundamental, int partials, float rolloff,
            float formantA, float formantB, float halfOrderGain, float noiseCutoff, float noiseGain,
            double pulseSharpness, float clatterGain)
        {
            const float seconds = 2f; // every partial is a multiple of 0.5 Hz, so the loop is exact
            int frames = (int)(seconds * sr);
            int fade = sr / 4;
            var data = new float[frames];

            var frequencies = new double[partials];
            var amplitudes = new float[partials];
            var phases = new double[partials];
            for (int p = 0; p < partials; p++)
            {
                double order = (p + 1) * 0.5;
                double f = fundamental * order;
                float a = ((p & 1) == 1 ? 1f : halfOrderGain) / (float)Math.Pow(order, rolloff);
                a *= 1f + 1.3f * (float)Math.Exp(-Math.Pow((f - formantA) / (formantA * 0.5), 2.0))
                        + 0.6f * (float)Math.Exp(-Math.Pow((f - formantB) / (formantB * 0.35), 2.0));
                frequencies[p] = f;
                amplitudes[p] = a;
                phases[p] = r.Value() * Dsp.TwoPi;
            }

            int cycles = (int)Math.Round(fundamental * seconds);
            var jitter = new float[cycles];
            for (int c = 0; c < cycles; c++) jitter[c] = r.Range(0.8f, 1f);

            // Exhaust noise, cross-faded so it loops; the pulse that shapes it is itself periodic.
            var noise = new float[frames + fade];
            var nlp1 = new OnePole(noiseCutoff, sr);
            var nlp2 = new OnePole(noiseCutoff * 1.6f, sr);
            for (int i = 0; i < noise.Length; i++) noise[i] = nlp2.Low(nlp1.Low(r.Bipolar()));
            noise = Dsp.LoopCrossfade(noise, 1, frames, fade);

            float[] clatter = null;
            if (clatterGain > 0f)
            {
                clatter = new float[frames];
                int burst = (int)(0.012f * sr);
                var burstBuffer = new float[burst];
                for (int c = 0; c < cycles; c++)
                {
                    var bp = new Svf(sr, r.Range(1900f, 2600f), 3f);
                    for (int n = 0; n < burst; n++)
                    {
                        bp.Process(r.Bipolar());
                        burstBuffer[n] = bp.Band * Dsp.Hit(n / (float)sr, 0.0005f, 0.0035f);
                    }
                    int at = (int)((c + 0.12) / fundamental * sr);
                    Dsp.MixWrapped(clatter, burstBuffer, at, jitter[c] * r.Range(0.6f, 1f));
                }
            }

            for (int i = 0; i < frames; i++)
            {
                double t = i / (double)sr;
                float tonal = 0f;
                for (int p = 0; p < partials; p++)
                    tonal += amplitudes[p] * (float)Math.Sin(Dsp.TwoPi * frequencies[p] * t + phases[p]);

                double cyclePosition = t * fundamental;
                int ci = (int)cyclePosition % cycles;
                float fr = (float)(cyclePosition - Math.Floor(cyclePosition));
                float smooth = fr * fr * (3f - 2f * fr);
                float j = jitter[ci] + (jitter[(ci + 1) % cycles] - jitter[ci]) * smooth;
                float pulse = (float)Math.Pow(0.5 + 0.5 * Math.Cos(Dsp.TwoPi * cyclePosition), pulseSharpness);

                float sample = tonal * j + noise[i] * (0.25f + 1.2f * pulse) * j * noiseGain;
                if (clatter != null) sample += clatter[i] * clatterGain * 6f;
                data[i] = sample;
            }

            Dsp.Normalize(data, 1f);
            Dsp.SoftClip(data, 1.3f);
            Dsp.Normalize(data, 0.8f);
            return new ClipData(name, 1, sr, data);
        }

        /// <summary>An electric drivetrain: a soft motor tone and a faint inverter whine, no firing pulses.</summary>
        static ClipData ElectricMotor(int sr, SynthRandom r)
        {
            const float seconds = 2f;
            int frames = (int)(seconds * sr);
            int fade = sr / 4;
            var data = new float[frames];

            double[] f = { 90.0, 180.0, 360.0, 540.0, 1260.0 };
            float[] a = { 0.25f, 1f, 0.35f, 0.12f, 0.045f };
            var phases = new double[f.Length];
            for (int k = 0; k < f.Length; k++) phases[k] = r.Value() * Dsp.TwoPi;

            var noise = new float[frames + fade];
            var lp = new OnePole(400f, sr);
            for (int i = 0; i < noise.Length; i++) noise[i] = lp.Low(r.Bipolar());
            noise = Dsp.LoopCrossfade(noise, 1, frames, fade);

            for (int i = 0; i < frames; i++)
            {
                double t = i / (double)sr;
                float s = 0f;
                for (int k = 0; k < f.Length; k++) s += a[k] * (float)Math.Sin(Dsp.TwoPi * f[k] * t + phases[k]);
                float am = 1f + 0.08f * Dsp.Sin(Dsp.TwoPi * 3.0 * t);
                data[i] = s * am * 0.5f + noise[i] * 1.2f;
            }

            Dsp.Normalize(data, 0.7f);
            return new ClipData(ClipNames.EngineElectric, 1, sr, data);
        }

        /// <summary>Tyres on asphalt: a broad mid-band roar over a low rumble, with road-texture variation.</summary>
        static ClipData Tyres(int sr, SynthRandom r)
        {
            int loop = sr * 3, fade = sr / 2, total = loop + fade;
            var buffer = new float[total];
            var band = new Svf(sr, 700f, 0.6f);
            var hiss = new Svf(sr, 2500f, 0.7f);
            var low = new OnePole(200f, sr);
            var texture = new Wobble(r, 60, 0.7f, 1f);

            for (int i = 0; i < total; i++)
            {
                float white = r.Bipolar();
                band.Process(white);
                hiss.Process(white);
                float tex = texture.At((double)i / total);
                buffer[i] = (band.Band + hiss.Band * 0.25f) * tex + low.Low(white) * 2.5f;
            }

            float[] looped = Dsp.LoopCrossfade(buffer, 1, loop, fade);
            Dsp.Normalize(looped, 0.8f);
            return new ClipData(ClipNames.Tyres, 1, sr, looped);
        }

        /// <summary>Two detuned odd-harmonic tones — the classic dual-note car horn.</summary>
        static float[] HornSamples(int sr, float fa, float fb, float[] starts, float duration, float cutoff)
        {
            float total = starts[starts.Length - 1] + duration + 0.08f;
            int frames = (int)(total * sr);
            var data = new float[frames];
            var lp1 = new OnePole(cutoff, sr);
            var lp2 = new OnePole(cutoff * 1.3f, sr);

            for (int i = 0; i < frames; i++)
            {
                float t = i / (float)sr;
                float env = 0f;
                for (int b = 0; b < starts.Length; b++)
                {
                    float local = t - starts[b];
                    if (local < 0f || local > duration + 0.1f) continue;
                    float attack = Dsp.Clamp01(local / 0.012f);
                    float release = local > duration ? (float)Math.Exp(-(local - duration) / 0.02f) : 1f;
                    env += attack * release;
                }

                float s = 0f;
                if (env > 0f)
                {
                    double time = t;
                    for (int k = 1; k <= 9; k += 2)
                        s += (Dsp.Sin(Dsp.TwoPi * k * fa * time) + 0.9f * Dsp.Sin(Dsp.TwoPi * k * fb * time + 0.7)) / k;
                }
                data[i] = lp2.Low(lp1.Low(s * env));
            }
            return data;
        }

        static ClipData Horn(string name, int sr, float fa, float fb, float[] starts, float duration, float cutoff,
            float peak)
        {
            float[] data = HornSamples(sr, fa, fb, starts, duration, cutoff);
            Dsp.FadeEdges(data, 1, sr / 400);
            Dsp.Normalize(data, peak);
            return new ClipData(name, 1, sr, data);
        }

        /// <summary>The "pssht" of a bus or lorry's air brakes as it comes to rest.</summary>
        static ClipData AirBrake(int sr, SynthRandom r)
        {
            int frames = (int)(0.9f * sr);
            var data = new float[frames];
            var hp = new OnePole(1400f, sr);
            var top = new OnePole(7000f, sr);
            var pop = new OnePole(300f, sr);

            for (int i = 0; i < frames; i++)
            {
                float t = i / (float)sr;
                float white = r.Bipolar();
                float hiss = top.Low(hp.High(white)) * Dsp.Hit(t, 0.004f, 0.22f);
                float thump = pop.Low(white) * Dsp.Hit(t, 0.002f, 0.03f) * 2f;
                data[i] = hiss + thump;
            }

            Dsp.FadeEdges(data, 1, sr / 200);
            Dsp.Normalize(data, 0.6f);
            return new ClipData(ClipNames.AirBrake, 1, sr, data);
        }

        // -------------------------------------------------------------------------------- robots

        /// <summary>A small drive motor and gearbox: a soft hum with a faint whine, gently beating.</summary>
        static ClipData RobotWhir(int sr, SynthRandom r)
        {
            const float seconds = 2f;
            int frames = (int)(seconds * sr);
            int fade = sr / 4;
            var data = new float[frames];

            double[] f = { 70.0, 140.0, 280.0, 420.0, 1120.0 };
            float[] a = { 0.2f, 1f, 0.45f, 0.18f, 0.035f };
            var phases = new double[f.Length];
            for (int k = 0; k < f.Length; k++) phases[k] = r.Value() * Dsp.TwoPi;

            var noise = new float[frames + fade];
            var lp = new OnePole(900f, sr);
            for (int i = 0; i < noise.Length; i++) noise[i] = lp.Low(r.Bipolar());
            noise = Dsp.LoopCrossfade(noise, 1, frames, fade);

            for (int i = 0; i < frames; i++)
            {
                double t = i / (double)sr;
                float s = 0f;
                for (int k = 0; k < f.Length; k++) s += a[k] * (float)Math.Sin(Dsp.TwoPi * f[k] * t + phases[k]);
                float am = 1f + 0.12f * Dsp.Sin(Dsp.TwoPi * 4.0 * t);
                data[i] = s * am * 0.5f + noise[i] * 0.6f;
            }

            Dsp.Normalize(data, 0.7f);
            return new ClipData(ClipNames.RobotWhir, 1, sr, data);
        }

        /// <summary>Rotating brushes on paving: bristle hiss swept at the brush rotation rate.</summary>
        static ClipData RobotBrush(int sr, SynthRandom r)
        {
            int loop = sr * 2, fade = (int)(sr * 0.3f), total = loop + fade;
            var buffer = new float[total];
            var high = new Svf(sr, 3000f, 0.7f);
            var mid = new Svf(sr, 750f, 0.9f);
            var texture = new Wobble(r, 80, 0.6f, 1f);

            for (int i = 0; i < total; i++)
            {
                double t = i / (double)sr;
                float white = r.Bipolar();
                high.Process(white);
                mid.Process(white);
                float sweep = 0.5f + 0.5f * Dsp.Sin(Dsp.TwoPi * 6.0 * t);
                float am = 0.6f + 0.4f * sweep * sweep;
                buffer[i] = (high.Band * 0.6f + mid.Band * 0.8f) * am * texture.At((double)i / total);
            }

            float[] looped = Dsp.LoopCrossfade(buffer, 1, loop, fade);
            Dsp.Normalize(looped, 0.75f);
            return new ClipData(ClipNames.RobotBrush, 1, sr, looped);
        }

        /// <summary>Repair work on a lamp: a low electrical hum with bursts of crackle.</summary>
        static ClipData RobotBuzz(int sr, SynthRandom r)
        {
            const float seconds = 2f;
            int frames = (int)(seconds * sr);
            var data = new float[frames];

            for (int i = 0; i < frames; i++)
            {
                double t = i / (double)sr;
                float s = 0f;
                for (int k = 1; k <= 14; k++) s += Dsp.Sin(Dsp.TwoPi * 100.0 * k * t) / k;
                data[i] = s * 0.12f;
            }

            for (int cluster = 0; cluster < 6; cluster++)
            {
                int centre = r.Next(frames);
                int bursts = 3 + r.Next(4);
                for (int b = 0; b < bursts; b++)
                {
                    int length = (int)(r.Range(0.002f, 0.012f) * sr);
                    var burst = new float[length];
                    var bp = new Svf(sr, r.Range(2800f, 4200f), 1f);
                    float decay = length / (float)sr / 3f;
                    for (int n = 0; n < length; n++)
                    {
                        bp.Process(r.Bipolar());
                        burst[n] = bp.Band * Dsp.Hit(n / (float)sr, 0.0003f, decay);
                    }
                    int at = centre + (int)(r.Range(0f, 0.06f) * sr);
                    Dsp.MixWrapped(data, burst, at, r.Range(0.4f, 1.2f));
                }
            }

            Dsp.Normalize(data, 0.6f);
            return new ClipData(ClipNames.RobotBuzz, 1, sr, data);
        }

        /// <summary>A gentle two-note "done" chime, a rising fifth.</summary>
        static ClipData Chime(int sr)
        {
            int frames = (int)(1.5f * sr);
            var data = new float[frames];
            float[] starts = { 0f, 0.13f };
            double[] notes = { 659.25, 987.77 };

            for (int i = 0; i < frames; i++)
            {
                float t = i / (float)sr;
                float s = 0f;
                for (int n = 0; n < notes.Length; n++)
                {
                    float local = t - starts[n];
                    if (local < 0f) continue;
                    float env = Dsp.Hit(local, 0.004f, 0.35f);
                    double f = notes[n];
                    s += env * (Dsp.Sin(Dsp.TwoPi * f * local) + 0.18f * Dsp.Sin(Dsp.TwoPi * f * 2.0 * local) +
                                0.06f * Dsp.Sin(Dsp.TwoPi * f * 3.0 * local));
                }
                data[i] = s;
            }

            Dsp.FadeEdges(data, 1, sr / 100);
            Dsp.Normalize(data, 0.6f);
            return new ClipData(ClipNames.Chime, 1, sr, data);
        }

        // ------------------------------------------------------------------------- people, city

        /// <summary>
        /// One footstep on paving: a dull heel strike (filtered noise and a low thump) and a lighter
        /// toe roll a few tens of milliseconds later. The player's steps are heavier, with a scuff.
        /// </summary>
        static ClipData Footstep(string name, int sr, SynthRandom r, bool player)
        {
            float length = player ? 0.2f : 0.14f;
            int frames = (int)(length * sr);
            var data = new float[frames];

            float heelCut = player ? r.Range(550f, 850f) : r.Range(750f, 1300f);
            float thumpFrequency = player ? r.Range(70f, 95f) : r.Range(90f, 125f);
            float toeDelay = player ? r.Range(0.035f, 0.055f) : r.Range(0.025f, 0.045f);
            float toeGain = r.Range(0.3f, 0.55f);
            var heel1 = new OnePole(heelCut, sr);
            var heel2 = new OnePole(heelCut * 1.5f, sr);
            var toe = new OnePole(heelCut * 2f, sr);
            var grit = new Svf(sr, 3200f, 0.8f);

            for (int i = 0; i < frames; i++)
            {
                float t = i / (float)sr;
                float white = r.Bipolar();
                float heel = heel2.Low(heel1.Low(white)) * Dsp.Hit(t, 0.0015f, player ? 0.016f : 0.012f) * 3f;
                float thump = Dsp.Sin(Dsp.TwoPi * thumpFrequency * t) * Dsp.Hit(t, 0.002f, 0.022f) * (player ? 0.8f : 0.5f);
                float roll = toe.Low(white) * Dsp.Hit(t - toeDelay, 0.001f, 0.009f) * toeGain * 2f;
                grit.Process(white);
                float scuff = player ? grit.Band * Dsp.Hit(t - 0.01f, 0.004f, 0.03f) * 0.15f : 0f;
                data[i] = heel + thump + roll + scuff;
            }

            Dsp.FadeEdges(data, 1, sr / 400);
            Dsp.Normalize(data, player ? 0.75f : 0.6f);
            return new ClipData(name, 1, sr, data);
        }

        /// <summary>The wooden "tock" of an accessible pedestrian signal.</summary>
        static ClipData SignalTick(int sr, SynthRandom r)
        {
            int frames = (int)(0.06f * sr);
            var data = new float[frames];
            var lp = new OnePole(3000f, sr);
            for (int i = 0; i < frames; i++)
            {
                float t = i / (float)sr;
                data[i] = Dsp.Sin(Dsp.TwoPi * 880.0 * t) * Dsp.Hit(t, 0.0005f, 0.012f)
                          + Dsp.Sin(Dsp.TwoPi * 880.0 * 2.4 * t) * 0.35f * Dsp.Hit(t, 0.0005f, 0.006f)
                          + lp.Low(r.Bipolar()) * 0.4f * Dsp.Hit(t, 0.0002f, 0.0015f);
            }
            Dsp.FadeEdges(data, 1, sr / 1000);
            Dsp.Normalize(data, 0.5f);
            return new ClipData(ClipNames.SignalTick, 1, sr, data);
        }

        // ------------------------------------------------------------------------------------ UI

        static ClipData UiClick(int sr, SynthRandom r)
        {
            int frames = (int)(0.08f * sr);
            var data = new float[frames];
            var lp = new OnePole(4000f, sr);
            double phase = 0.0;
            for (int i = 0; i < frames; i++)
            {
                float t = i / (float)sr;
                double f = 700.0 + 800.0 * Math.Exp(-t / 0.01);
                phase += Dsp.TwoPi * f / sr;
                data[i] = Dsp.Sin(phase) * Dsp.Hit(t, 0.001f, 0.016f)
                          + lp.Low(r.Bipolar()) * 0.15f * Dsp.Hit(t, 0.0003f, 0.002f);
            }
            Dsp.FadeEdges(data, 1, sr / 1000);
            Dsp.Normalize(data, 0.5f);
            return new ClipData(ClipNames.UiClick, 1, sr, data);
        }

        static ClipData UiHover(int sr)
        {
            int frames = (int)(0.06f * sr);
            var data = new float[frames];
            double phase = 0.0;
            for (int i = 0; i < frames; i++)
            {
                float t = i / (float)sr;
                double f = 1150.0 + 100.0 * (t / 0.06);
                phase += Dsp.TwoPi * f / sr;
                data[i] = Dsp.Sin(phase) * Dsp.Hit(t, 0.003f, 0.012f);
            }
            Dsp.FadeEdges(data, 1, sr / 1000);
            Dsp.Normalize(data, 0.35f);
            return new ClipData(ClipNames.UiHover, 1, sr, data);
        }

        /// <summary>A soft air whoosh: band-passed noise swept up then down (opening) or down (closing).</summary>
        static ClipData Whoosh(string name, int sr, SynthRandom r, bool opening)
        {
            float seconds = opening ? 0.75f : 0.5f;
            int frames = (int)(seconds * sr);
            var data = new float[frames];
            var band = new Svf(sr, 300f, 1.1f);

            for (int i = 0; i < frames; i++)
            {
                float u = i / (float)frames;
                if ((i & 15) == 0)
                {
                    float fc;
                    if (opening)
                    {
                        float shape = u < 0.6f ? u / 0.6f : 1f - (u - 0.6f) / 0.4f * 0.45f;
                        fc = 260f * (float)Math.Pow(1800f / 260f, shape);
                    }
                    else
                    {
                        fc = 1500f * (float)Math.Pow(280f / 1500f, u);
                    }
                    band.Set(fc, 1.1f);
                }
                band.Process(r.Bipolar());
                float env = opening ? Dsp.Window((float)Math.Pow(u, 0.85), 1.4f) : Dsp.Window((float)Math.Pow(u, 0.6), 1.6f);
                data[i] = band.Band * env;
            }

            Dsp.FadeEdges(data, 1, sr / 200);
            Dsp.Normalize(data, opening ? 0.55f : 0.45f);
            return new ClipData(name, 1, sr, data);
        }
    }
}
