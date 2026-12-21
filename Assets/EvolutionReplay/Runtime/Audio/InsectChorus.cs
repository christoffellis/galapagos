using System;

namespace EvolutionReplay
{
    /// <summary>Something that writes audio sample by sample on the audio thread (EvoWindFilter feeds it).</summary>
    public interface IAudioSynth
    {
        /// <summary>Fills an interleaved buffer (1 or 2 channels; more get copies of the first two).</summary>
        void Fill(float[] data, int channels);
    }

    /// <summary>A warm night's crickets, made live so the field never loops. Each cricket keeps a perfectly steady pitch
    /// and beat while it sings, as real ones do, but sings in bouts: it stops after a while and, after a rest, a
    /// different cricket somewhere else (new pitch, rhythm, place) starts up. Two sing close by, the rest a field away,
    /// spread left and right, the far ones quieter and softened by a shared reverb.
    /// Set <see cref="gain"/> from any thread; it glides. No Unity calls.</summary>
    public sealed class NightChorus : IAudioSynth
    {
        /// <summary>Overall level, 0..1 (glides; at 0 the synth does no work).</summary>
        public float gain;

        const float Level = 0.58f;        // RMS about 0.75x the old rendered loop at the same volume (that one was a bit loud)

        readonly int sr;
        readonly Cricket[] crickets;
        readonly StereoSpace space;
        uint rng;
        float g;

        sealed class Cricket
        {
            public bool near, singing;
            public float freq, panL, panR, amp, send;
            public int pulseLen, pulseStep, pulses, period;      // in samples
            public int t, boutLeft, restLeft;
            public double ph;
        }

        public NightChorus(int sampleRate, int seed = 1)
        {
            sr = sampleRate; rng = (uint)(seed * 2654435761u) | 1u;
            space = new StereoSpace(sr, 0.82f, 0.5f);
            crickets = new Cricket[9];
            for (int i = 0; i < crickets.Length; i++)
            {
                var c = crickets[i] = new Cricket { near = i < 2 };
                NewCricket(c);
                // start somewhere in its life: most already singing, some resting
                if (Rnd() < 0.8f) { c.singing = true; c.boutLeft = (int)(Rnd() * BoutLen(c)); c.t = (int)(Rnd() * c.period); }
                else c.restLeft = (int)(Rnd() * RestLen(c));
            }
        }

        float Rnd() { rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5; return (rng >> 8) * (1f / 16777216f); }

        int BoutLen(Cricket c) => (int)(sr * (c.near ? 40f + 80f * Rnd() : 15f + 45f * Rnd()));
        int RestLen(Cricket c) => (int)(sr * (c.near ? 3f + 12f * Rnd() : 4f + 25f * Rnd()));

        /// <summary>A cricket somewhere new: its own pitch, chirp and place.</summary>
        void NewCricket(Cricket c)
        {
            float dist = c.near ? 0f : 0.35f + 0.65f * Rnd();
            c.amp = c.near ? 0.8f + 0.2f * Rnd() : 0.5f - 0.35f * dist;
            c.send = c.near ? 0.2f : 0.35f + 0.5f * dist;
            float pan = c.near ? 0.25f + 0.5f * Rnd() : Rnd();
            c.panL = (float)Math.Cos(pan * Math.PI * 0.5); c.panR = (float)Math.Sin(pan * Math.PI * 0.5);
            c.freq = 3900f + 1600f * Rnd();
            c.pulseLen = (int)(sr * (0.014f + 0.012f * Rnd()));
            c.pulseStep = c.pulseLen + (int)(sr * (0.018f + 0.01f * Rnd()));
            c.pulses = 2 + (int)(Rnd() * 3f);
            c.period = c.pulses * c.pulseStep + (int)(sr * (0.3f + 0.5f * Rnd()));
            c.t = 0;
        }

        public void Fill(float[] data, int channels)
        {
            int ch = Math.Max(1, channels), frames = data.Length / ch;
            float tgt = gain < 0f ? 0f : gain > 1f ? 1f : gain;
            if (tgt < 1e-4f && g < 1e-4f) { Array.Clear(data, 0, data.Length); g = 0f; return; }
            double twoPiOverSr = 2.0 * Math.PI / sr;
            for (int n = 0; n < frames; n++)
            {
                g += (tgt - g) * 0.0002f;
                float L = 0f, R = 0f, send = 0f;
                for (int k = 0; k < crickets.Length; k++)
                {
                    var c = crickets[k];
                    if (!c.singing)
                    {
                        if (--c.restLeft <= 0) { NewCricket(c); c.singing = true; c.boutLeft = BoutLen(c); }
                        continue;
                    }
                    int t = c.t;
                    int pk = t / c.pulseStep, inP = t - pk * c.pulseStep;
                    if (pk < c.pulses && inP < c.pulseLen)
                    {
                        float u = inP / (float)c.pulseLen;
                        // a raised-cosine pulse (quick in, slower out) with the tiny downward sweep of a file and scraper
                        float env = u < 0.2f ? 0.5f - 0.5f * (float)Math.Cos(Math.PI * u / 0.2f)
                                  : u > 0.7f ? 0.5f + 0.5f * (float)Math.Cos(Math.PI * (u - 0.7f) / 0.3f) : 1f;
                        c.ph += c.freq * (1f - 0.012f * u) * twoPiOverSr;
                        float s = ((float)Math.Sin(c.ph) + 0.12f * (float)Math.Sin(2.0 * c.ph)) * env * c.amp;
                        L += s * c.panL; R += s * c.panR; send += s * c.send;
                    }
                    if (++c.t >= c.period)
                    {
                        c.t = 0; c.ph = 0;
                        if ((c.boutLeft -= c.period) <= 0) { c.singing = false; c.restLeft = RestLen(c); }   // stops between chirps
                    }
                }
                space.Tick(send, out float wl, out float wr);
                float l = (L + wl) * g * Level, r = (R + wr) * g * Level;
                int o = n * ch;
                data[o] = ch > 1 ? l : 0.5f * (l + r);
                if (ch > 1) data[o + 1] = r;
                for (int c = 2; c < ch; c++) data[o + c] = (c & 1) == 0 ? l : r;
            }
        }
    }

    /// <summary>A hot day's insects, made live so they never loop: cicadas buzzing in the trees, each swelling and
    /// fading and singing in bouts (when one stops, another starts up elsewhere), a steady far-off hum of many more
    /// spread wide across both ears, and grasshoppers ticking now and then. Noise-based, as the real thing is (see
    /// AmbientBeds.DayInsects for the sound design this follows). Set <see cref="gain"/> from any thread.</summary>
    public sealed class DayChorus : IAudioSynth
    {
        public float gain;

        const float Level = 4.7f;         // RMS about 0.75x the old rendered loop

        readonly int sr;
        readonly Cicada[] cicadas;
        readonly Cicada humL, humR;
        readonly Hopper[] hoppers;
        readonly StereoSpace space;
        uint rng;
        float g;

        public DayChorus(int sampleRate, int seed = 2)
        {
            sr = sampleRate; rng = (uint)(seed * 2654435761u) | 1u;
            space = new StereoSpace(sr, 0.78f, 0.55f);
            cicadas = new Cicada[4];
            for (int i = 0; i < cicadas.Length; i++)
            {
                var c = cicadas[i] = new Cicada(sr, Next(), i == 0);
                c.Reset(this);
                if (Rnd() < 0.85f) { c.singing = true; c.boutLeft = (int)(Rnd() * c.BoutLen(this)); }
                else c.restLeft = (int)(Rnd() * c.RestLen(this));
            }
            humL = new Cicada(sr, Next(), false); humL.Hum(this, 0.15f);
            humR = new Cicada(sr, Next(), false); humR.Hum(this, 0.85f);
            hoppers = new Hopper[3];
            for (int i = 0; i < hoppers.Length; i++) { hoppers[i] = new Hopper(Next()); hoppers[i].Reset(this, sr, true); }
        }

        internal float Rnd() { rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5; return (rng >> 8) * (1f / 16777216f); }
        uint Next() { Rnd(); return rng | 1u; }

        static float Noise(ref uint s) { s ^= s << 13; s ^= s >> 17; s ^= s << 5; return (s >> 8) * (2f / 16777216f) - 1f; }
        static float Smooth01(float x) { x = x < 0f ? 0f : x > 1f ? 1f : x; return x * x * (3f - 2f * x); }
        static void Pan(float pan, out float l, out float r) { l = (float)Math.Cos(pan * Math.PI * 0.5); r = (float)Math.Sin(pan * Math.PI * 0.5); }

        /// <summary>One cicada (or, as the hum, a far-off crowd): band-passed noise beaten into uneven tymbal pulses,
        /// grouped into syllables, swelling over seconds.</summary>
        sealed class Cicada
        {
            readonly int sr; readonly bool near;
            AmbientBeds.Bpf bp1, bp2; AmbientBeds.Lpf lp;
            public float gain, panL, panR, send, pulseRate, syllRate, pulseDepth;
            float pulse, nextPulse, amp = 1f, syl, swA, swB, swT, swStep, fade;
            public bool singing, steady;
            public int boutLeft, restLeft;
            uint s, r;

            public Cicada(int sr, uint seed, bool near) { this.sr = sr; this.near = near; s = seed; r = seed * 747796405u | 1u; }
            float R() { r ^= r << 13; r ^= r >> 17; r ^= r << 5; return (r >> 8) * (1f / 16777216f); }

            public int BoutLen(DayChorus d) => (int)(sr * (20f + 60f * d.Rnd()));
            public int RestLen(DayChorus d) => (int)(sr * (3f + 15f * d.Rnd()));

            void Tune(float centre)
            {
                bp1 = new AmbientBeds.Bpf(centre * 0.88f, 2.2f, sr); bp2 = new AmbientBeds.Bpf(centre * 1.12f, 2.2f, sr);
                lp = new AmbientBeds.Lpf(8500f, sr);
            }

            /// <summary>A cicada in a new tree.</summary>
            public void Reset(DayChorus d)
            {
                gain = near ? 1f : 0.35f + 0.3f * d.Rnd();
                Tune(3800f + 2400f * d.Rnd());
                pulseRate = 110f + 120f * d.Rnd(); syllRate = 4f + 4f * d.Rnd(); pulseDepth = 0.85f;
                Pan(near ? 0.3f + 0.4f * d.Rnd() : d.Rnd(), out panL, out panR);
                send = near ? 0.15f : 0.45f;
                swA = d.Rnd(); swB = d.Rnd(); swT = 0f; swStep = 1f / (sr * (3f + 4f * d.Rnd()));
                syl = d.Rnd(); fade = 0f;
            }

            public void Hum(DayChorus d, float pan)
            {
                steady = true; singing = true; gain = 0.32f;
                Tune(4600f + 800f * d.Rnd());
                pulseRate = 160f; syllRate = 0f; pulseDepth = 0.15f;
                Pan(pan, out panL, out panR); send = 0.5f;
                swA = d.Rnd(); swB = d.Rnd(); swStep = 1f / (sr * 6f); fade = 1f;
            }

            public float Tick()
            {
                float w = Noise(ref s);
                float band = lp.Tick(bp2.Tick(bp1.Tick(w)));
                if ((nextPulse -= 1f) <= 0f)
                {
                    nextPulse = sr / pulseRate * (0.8f + 0.4f * R());
                    amp = 0.6f + 0.4f * R(); pulse = 0f;
                }
                pulse += 1f;
                float pe = amp * (float)Math.Exp(-pulse / (sr / pulseRate * 0.35f));
                float p = 1f - pulseDepth + pulseDepth * pe;
                float sy = 1f;
                if (syllRate > 0f)
                {
                    syl += syllRate / sr; if (syl >= 1f) syl -= 1f;
                    sy = 0.08f + 0.92f * Smooth01(Math.Min(1f, (float)Math.Sin(Math.PI * syl) * 1.6f));
                }
                if ((swT += swStep) >= 1f) { swT -= 1f; swA = swB; swB = R(); }
                float sw = swA + (swB - swA) * Smooth01(swT);
                sw = 0.15f + 0.85f * sw * sw;
                return band * p * sy * sw * gain;
            }

            /// <summary>One sample, panned; handles its bouts (fading in and out over a second or two).</summary>
            public void Mix(DayChorus d, ref float L, ref float Rr, ref float send0)
            {
                if (!steady)
                {
                    if (singing)
                    {
                        fade = Math.Min(1f, fade + 1f / (sr * 1.5f));
                        if (--boutLeft <= 0) { singing = false; restLeft = RestLen(d); }
                    }
                    else if (fade > 0f) fade = Math.Max(0f, fade - 1f / (sr * 2f));
                    else if (--restLeft <= 0) { Reset(d); singing = true; boutLeft = BoutLen(d); }
                    else return;                                // resting: no work
                }
                float x = Tick() * fade;
                L += x * panL; Rr += x * panR; send0 += x * send;
            }
        }

        /// <summary>A grasshopper: bursts of dry ticks every few seconds.</summary>
        sealed class Hopper
        {
            AmbientBeds.Bpf bp;
            float gain, panL, panR, rate, tick, amp;
            int wait, burst, pos, next;
            uint s;

            public Hopper(uint seed) { s = seed; }

            public void Reset(DayChorus d, int sr, bool first)
            {
                bp = new AmbientBeds.Bpf(5500f + 2000f * d.Rnd(), 2f, sr);
                gain = 0.2f + 0.15f * d.Rnd();
                Pan(d.Rnd(), out panL, out panR);
                wait = (int)(sr * (first ? 0.5f + 4f * d.Rnd() : 2f + 4f * d.Rnd()));
                burst = (int)(sr * (0.4f + 0.8f * d.Rnd()));
                rate = 25f + 25f * d.Rnd();
                pos = 0; next = 0;
            }

            public void Mix(DayChorus d, int sr, ref float L, ref float R, ref float send)
            {
                if (wait > 0) { wait--; return; }
                if (--next <= 0) { next = (int)(sr / rate * (0.85f + 0.3f * d.Rnd())); tick = 0; amp = 0.5f + 0.5f * d.Rnd(); }
                tick += 1f;
                float x = bp.Tick(Noise(ref s)) * amp * (float)Math.Exp(-tick / (sr * 0.004f))
                          * (float)Math.Sin(Math.PI * pos / burst) * gain;
                L += x * panL; R += x * panR; send += x * 0.3f;
                if (++pos >= burst) Reset(d, sr, false);
            }
        }

        public void Fill(float[] data, int channels)
        {
            int ch = Math.Max(1, channels), frames = data.Length / ch;
            float tgt = gain < 0f ? 0f : gain > 1f ? 1f : gain;
            if (tgt < 1e-4f && g < 1e-4f) { Array.Clear(data, 0, data.Length); g = 0f; return; }
            for (int n = 0; n < frames; n++)
            {
                g += (tgt - g) * 0.0002f;
                float L = 0f, R = 0f, send = 0f;
                for (int k = 0; k < cicadas.Length; k++) cicadas[k].Mix(this, ref L, ref R, ref send);
                humL.Mix(this, ref L, ref R, ref send);
                humR.Mix(this, ref L, ref R, ref send);
                for (int k = 0; k < hoppers.Length; k++) hoppers[k].Mix(this, sr, ref L, ref R, ref send);
                space.Tick(send, out float wl, out float wr);
                float l = (L + wl) * g * Level, r = (R + wr) * g * Level;
                int o = n * ch;
                data[o] = ch > 1 ? l : 0.5f * (l + r);
                if (ch > 1) data[o + 1] = r;
                for (int c = 2; c < ch; c++) data[o + c] = (c & 1) == 0 ? l : r;
            }
        }
    }

    /// <summary>A small stereo reverb for the live beds: mono send in, a wide tail out (Freeverb layout, four damped
    /// combs and two all-passes per side, the right side's delays a little longer so the two ears differ).</summary>
    sealed class StereoSpace
    {
        readonly float[][] cb = new float[8][]; readonly int[] ci = new int[8]; readonly float[] cl = new float[8];
        readonly float[][] ab = new float[4][]; readonly int[] ai = new int[4];
        readonly float fb, damp;

        public StereoSpace(int sr, float feedback, float damping)
        {
            float k = sr / 44100f;
            int[] cd = { 1116, 1277, 1422, 1557 }, ad = { 556, 341 };
            for (int j = 0; j < 8; j++) cb[j] = new float[Math.Max(1, (int)((cd[j & 3] + (j >= 4 ? 23 : 0)) * k))];
            for (int j = 0; j < 4; j++) ab[j] = new float[Math.Max(1, (int)((ad[j & 1] + (j >= 2 ? 23 : 0)) * k))];
            fb = feedback; damp = damping;
        }

        public void Tick(float x, out float l, out float r)
        {
            x *= 0.1f;
            float accL = 0f, accR = 0f;
            for (int j = 0; j < 8; j++)
            {
                var b = cb[j]; int i = ci[j];
                float o = b[i];
                cl[j] = o * (1f - damp) + cl[j] * damp;
                b[i] = x + cl[j] * fb;
                if (++i >= b.Length) i = 0; ci[j] = i;
                if (j < 4) accL += o; else accR += o;
            }
            for (int j = 0; j < 4; j++)
            {
                var b = ab[j]; int i = ai[j];
                float bo = b[i];
                float acc = j < 2 ? accL : accR;
                float o = -acc + bo;
                b[i] = acc + bo * 0.5f;
                if (++i >= b.Length) i = 0; ai[j] = i;
                if (j < 2) accL = o; else accR = o;
            }
            l = accL; r = accR;
        }
    }
}
