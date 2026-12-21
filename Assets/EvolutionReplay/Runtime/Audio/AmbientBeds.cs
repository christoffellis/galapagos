using System;
using System.Collections.Generic;

namespace EvolutionReplay
{
    /// <summary>Seamless background loops made with the creature synth: the insect choruses that play under the
    /// animals' own calls. No Unity calls, so they render on a worker thread.
    /// The game no longer plays these (a 12-14 s loop was easy to hear repeating): EvoSoundscape uses the live, stereo
    /// NightChorus / DayChorus (InsectChorus.cs), which follow the same sound design. Kept as the reference the voicelab
    /// harness compares levels against, and for the shared filters.</summary>
    public static class AmbientBeds
    {
        /// <summary>A warm night: a field of crickets at different pitches and rhythms, near and far.</summary>
        public static float[] NightCrickets(int sr = 44100, float seconds = 12f, int seed = 1)
        {
            var rng = new Random(seed);
            var layers = new List<VoiceLayer>();
            for (int i = 0; i < 9; i++)
            {
                float near = i < 2 ? 1f : 0.25f + 0.35f * (float)rng.NextDouble();      // two close, the rest a field away
                var v = VoiceParams.Default; v.model = VoiceModel.Chirp; v.seed = seed * 31 + i;
                v.pitch = 3900f + 1600f * (float)rng.NextDouble();
                v.glideUp = 0; v.glideDown = 0.2f; v.pureness = 0.88f; v.jitter = 0f; v.breath = 0f; v.drive = 0f; v.roughness = 0f;
                v.vibratoDepth = 0f;
                v.duration = 0.014f + 0.012f * (float)rng.NextDouble();
                v.attack = 0.2f; v.release = 0.3f;
                v.calls = 2 + rng.Next(3); v.gap = 0.018f + 0.01f * (float)rng.NextDouble();
                float period = 0.3f + 0.5f * (float)rng.NextDouble();
                v.repeatGap = period; v.repeats = (int)((seconds + Warm) / (period + v.calls * (v.duration + v.gap))) + 2;
                v.space = 0.25f + 0.4f * (1f - near);
                layers.Add(VoiceLayer.Of(v, near, (float)rng.NextDouble() * period));
            }
            return Loop(new CreatureCall("Night crickets", layers.ToArray()).Render(sr), sr, seconds, Warm);
        }

        /// <summary>A hot day: cicadas buzzing in the trees, swelling and fading, a far-off hum of more of them, and
        /// grasshoppers ticking. Made from noise, as the real thing is: a cicada's song is a broad hiss of sound
        /// between about 2.5 and 8 kHz, beaten into pulses by its tymbals, with no clean tone in it at all.</summary>
        public static float[] DayInsects(int sr = 44100, float seconds = 14f, int seed = 2)
        {
            var rng = new Random(seed);
            int n = (int)((seconds + Warm + 3f) * sr);
            var x = new float[n];
            for (int i = 0; i < 4; i++)                       // cicadas, one close and three further off
                Cicada(x, sr, rng, i == 0 ? 1f : 0.35f + 0.3f * (float)rng.NextDouble(),
                       3800f + 2400f * (float)rng.NextDouble(), 110f + 120f * (float)rng.NextDouble(),
                       4f + 4f * (float)rng.NextDouble(), 0.85f);
            Cicada(x, sr, rng, 0.45f, 5000f, 160f, 0f, 0.15f);   // the far-off hum: steady, soft, many of them
            for (int i = 0; i < 3; i++)                       // grasshoppers
                Grasshopper(x, sr, rng, 0.2f + 0.15f * (float)rng.NextDouble());
            return Loop(x, sr, seconds, Warm);
        }

        /// <summary>One cicada (or a far-off crowd of them when <paramref name="pulseDepth"/> is small): band-passed
        /// noise at <paramref name="centre"/>, pulsed <paramref name="pulseRate"/> times a second with uneven pulses,
        /// grouped into syllables <paramref name="syllRate"/> a second (0: none), swelling in and out over seconds.</summary>
        static void Cicada(float[] o, int sr, Random rng, float gain, float centre, float pulseRate, float syllRate, float pulseDepth)
        {
            var bp1 = new Bpf(centre * 0.88f, 2.2f, sr); var bp2 = new Bpf(centre * 1.12f, 2.2f, sr);
            var lp = new Lpf(8500f, sr);
            float pulse = 0f, nextPulse = 0f, amp = 1f;
            float syl = (float)rng.NextDouble(), swA = (float)rng.NextDouble(), swB = (float)rng.NextDouble(), swT = 0f;
            float swStep = 1f / (sr * (3f + 4f * (float)rng.NextDouble()));
            uint s = (uint)rng.Next(1, int.MaxValue);
            for (int i = 0; i < o.Length; i++)
            {
                s ^= s << 13; s ^= s >> 17; s ^= s << 5;
                float w = (s >> 8) * (2f / 16777216f) - 1f;
                // two gentle band-passes: a broad hump of hiss, no ringing tone
                float band = lp.Tick(bp2.Tick(bp1.Tick(w)));
                // tymbal pulses: each one a sharp rise and quick decay, unevenly spaced and sized
                if ((nextPulse -= 1f) <= 0f)
                {
                    nextPulse = sr / pulseRate * (0.8f + 0.4f * (float)rng.NextDouble());
                    amp = 0.6f + 0.4f * (float)rng.NextDouble(); pulse = 0f;
                }
                pulse += 1f;
                float pe = amp * (float)Math.Exp(-pulse / (sr / pulseRate * 0.35f));
                float p = 1f - pulseDepth + pulseDepth * pe;
                // syllables: the buzz comes in quick bursts
                float sy = 1f;
                if (syllRate > 0f)
                {
                    syl += syllRate / sr; if (syl >= 1f) syl -= 1f;
                    sy = 0.08f + 0.92f * Smooth01(Math.Min(1f, (float)Math.Sin(Math.PI * syl) * 1.6f));
                }
                // swells over seconds
                if ((swT += swStep) >= 1f) { swT -= 1f; swA = swB; swB = (float)rng.NextDouble(); }
                float sw = Lerp(swA, swB, Smooth01(swT));
                sw = 0.15f + 0.85f * sw * sw;
                o[i] += band * p * sy * sw * gain;
            }
        }

        /// <summary>A grasshopper: bursts of dry ticks (noise, high) every few seconds.</summary>
        static void Grasshopper(float[] o, int sr, Random rng, float gain)
        {
            var bp = new Bpf(5500f + 2000f * (float)rng.NextDouble(), 2f, sr);
            float tick = 0, amp = 0;
            int pos = (int)(sr * (0.5f + 2f * rng.NextDouble()));
            uint s = (uint)rng.Next(1, int.MaxValue);
            while (pos < o.Length)
            {
                int burst = (int)(sr * (0.4f + 0.8f * rng.NextDouble()));
                float rate = 25f + 25f * (float)rng.NextDouble();
                int next = 0;
                for (int i = 0; i < burst && pos + i < o.Length; i++)
                {
                    if (--next <= 0) { next = (int)(sr / rate * (0.85f + 0.3f * rng.NextDouble())); tick = 0; amp = 0.5f + 0.5f * (float)rng.NextDouble(); }
                    tick += 1f;
                    s ^= s << 13; s ^= s >> 17; s ^= s << 5;
                    float w = (s >> 8) * (2f / 16777216f) - 1f;
                    float band = bp.Tick(w);
                    float env = (float)Math.Sin(Math.PI * i / burst);
                    o[pos + i] += band * amp * (float)Math.Exp(-tick / (sr * 0.004f)) * env * gain;
                }
                pos += burst + (int)(sr * (2f + 3f * rng.NextDouble()));
            }
        }

        /// <summary>RBJ band-pass (0 dB at the peak): stable at any centre below Nyquist.</summary>
        internal sealed class Bpf
        {
            readonly float b0, b2, a1, a2; float x1, x2, y1, y2;
            public Bpf(float fc, float q, int sr)
            {
                fc = Math.Min(fc, sr * 0.45f);
                double w = 2 * Math.PI * fc / sr, al = Math.Sin(w) / (2 * q), a0 = 1 + al;
                b0 = (float)(al / a0); b2 = -b0; a1 = (float)(-2 * Math.Cos(w) / a0); a2 = (float)((1 - al) / a0);
            }
            public float Tick(float x)
            {
                float y = b0 * x + b2 * x2 - a1 * y1 - a2 * y2;
                x2 = x1; x1 = x; y2 = y1; y1 = y; return y;
            }
        }

        /// <summary>RBJ low-pass (Butterworth Q).</summary>
        internal sealed class Lpf
        {
            readonly float b0, b1, b2, a1, a2; float x1, x2, y1, y2;
            public Lpf(float fc, int sr)
            {
                fc = Math.Min(fc, sr * 0.45f);
                double w = 2 * Math.PI * fc / sr, cs = Math.Cos(w), al = Math.Sin(w) / (2 * 0.7071), a0 = 1 + al;
                b0 = (float)((1 - cs) / 2 / a0); b1 = (float)((1 - cs) / a0); b2 = b0;
                a1 = (float)(-2 * cs / a0); a2 = (float)((1 - al) / a0);
            }
            public float Tick(float x)
            {
                float y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                x2 = x1; x1 = x; y2 = y1; y1 = y; return y;
            }
        }

        static float Smooth01(float x) { x = x < 0f ? 0f : x > 1f ? 1f : x; return x * x * (3f - 2f * x); }
        static float Lerp(float a, float b, float t) => a + (b - a) * t;

        /// <summary>4th-order high-pass (two RBJ biquads, Butterworth), in place.</summary>
        public static void HighPass(float[] x, int sr, float fc)
        {
            foreach (float q in new[] { 0.5412f, 1.3066f })
            {
                double w = 2 * Math.PI * fc / sr, cs = Math.Cos(w), al = Math.Sin(w) / (2 * q), a0 = 1 + al;
                float b0 = (float)((1 + cs) / 2 / a0), b1 = (float)(-(1 + cs) / a0), b2 = b0;
                float a1 = (float)(-2 * cs / a0), a2 = (float)((1 - al) / a0);
                float x1 = 0, x2 = 0, y1 = 0, y2 = 0;
                for (int i = 0; i < x.Length; i++)
                {
                    float y = b0 * x[i] + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                    x2 = x1; x1 = x[i]; y2 = y1; y1 = y; x[i] = y;
                }
            }
        }

        /// <summary>Seconds rendered before the loop starts, so every layer is already going when it does.</summary>
        const float Warm = 4f;

        public static float[] Loop(float[] s, int sr, float seconds, float skip = 0f)
        {
            int k = Math.Min((int)(skip * sr), Math.Max(0, s.Length - 1));
            if (k > 0) { var t = new float[s.Length - k]; Array.Copy(s, k, t, 0, t.Length); s = t; }
            int L = (int)(seconds * sr), F = Math.Min(sr * 2, L / 3);
            var o = new float[L];
            for (int i = 0; i < L; i++) o[i] = i < s.Length ? s[i] : 0f;
            for (int i = 0; i < F; i++)
            {
                float t = i / (float)F;
                float tail = L + i < s.Length ? s[L + i] : 0f;
                o[i] = o[i] * (float)Math.Sqrt(t) + tail * (float)Math.Sqrt(1f - t);
            }
            // whatever runs on past L + F (long reverb tails) wraps round too, faded
            for (int i = L + F; i < s.Length && i - L < L; i++) o[i - L] += s[i] * 0.5f;
            float m = 0f; foreach (var x in o) m = Math.Max(m, Math.Abs(x));
            if (m > 1e-6f) for (int i = 0; i < L; i++) o[i] *= 0.9f / m;
            return o;
        }
    }
}
