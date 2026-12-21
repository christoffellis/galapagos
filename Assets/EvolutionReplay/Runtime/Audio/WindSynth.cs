using System;

namespace EvolutionReplay
{
    /// <summary>Endless wind, made sample by sample: a whoosh (band-passed noise whose pitch rises with each gust), a
    /// low rumble, and, in a strong wind, a thin whistle. Stereo channels get their own noise so it surrounds you.
    /// Set <see cref="strength"/> and <see cref="whistle"/> from any thread; they glide, so changes never click.
    /// No Unity calls: EvoSoundscape runs it on the audio thread.</summary>
    public sealed class WindSynth : IAudioSynth
    {
        /// <summary>Overall level, 0..1 (glides).</summary>
        public float gain = 1f;
        /// <summary>0 still air .. 1 a gale.</summary>
        public float strength = 0.3f;
        /// <summary>0..1: how much the strong gusts whistle (high ground, open sea).</summary>
        public float whistle = 0f;

        readonly int sr;
        uint rng;
        float str, whi, gn = -1f;          // glided copies
        // gusts: slow swell and quicker flutter (value noise)
        float gA, gB, gT, gStep, fA, fB, fT, fStep;
        readonly Chan[] ch = new Chan[2];
        int tick;

        struct Chan { public float low, band, low2, band2, brown, rumble, f1, f2; }

        public WindSynth(int sampleRate, int seed = 7)
        {
            sr = sampleRate; rng = (uint)(seed * 2654435761u) | 1u;
            gA = Rnd(); gB = Rnd(); fA = Rnd(); fB = Rnd();
            gStep = 1f / (sr * 6f); fStep = 1f / (sr * 0.9f);
            str = strength; whi = whistle;
        }

        float Rnd() { rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5; return (rng >> 8) * (1f / 16777216f); }

        /// <summary>Fills an interleaved buffer (1 or 2 channels; more get copies of the first two).</summary>
        public void Fill(float[] data, int channels)
        {
            int frames = data.Length / Math.Max(1, channels);
            float tgtS = Clamp01(strength), tgtW = Clamp01(whistle), tgtG = Clamp01(gain);
            if (gn < 0f) gn = tgtG;
            for (int n = 0; n < frames; n++)
            {
                str += (tgtS - str) * 0.00005f;
                whi += (tgtW - whi) * 0.00005f;
                gn += (tgtG - gn) * 0.0002f;
                if ((gT += gStep) >= 1f) { gT -= 1f; gA = gB; gB = Rnd(); }
                if ((fT += fStep) >= 1f) { fT -= 1f; fA = fB; fB = Rnd(); }
                float slow = Lerp(gA, gB, S(gT)), fast = Lerp(fA, fB, S(fT));
                float g = Clamp01(0.15f + 0.75f * slow + 0.25f * (fast - 0.5f));
                float level = str * (0.2f + 0.8f * g * g);

                bool coef = (tick++ & 31) == 0;
                for (int c = 0; c < 2; c++)
                {
                    ref var k = ref ch[c];
                    if (coef)
                    {
                        float fc = 220f + 1000f * g * (0.45f + 0.55f * str) + (c == 0 ? -40f : 40f);
                        k.f1 = 2f * (float)Math.Sin(Math.PI * Math.Min(fc, sr / 7f) / sr);
                        float fw = 480f + 900f * g + (c == 0 ? 0f : 23f);
                        k.f2 = 2f * (float)Math.Sin(Math.PI * Math.Min(fw, sr / 7f) / sr);
                    }
                    float w = Rnd() * 2f - 1f;
                    // whoosh: state-variable band-pass, gentle
                    float high = w - k.low - 1.3f * k.band;
                    k.band += k.f1 * high; k.low += k.f1 * k.band;
                    // whistle: the same, very narrow
                    float high2 = w - k.low2 - 0.06f * k.band2;
                    k.band2 += k.f2 * high2; k.low2 += k.f2 * k.band2;
                    // rumble: brown noise, low-passed again
                    k.brown = k.brown * 0.997f + (Rnd() * 2f - 1f) * 0.03f;   // its own noise: no notch where it meets the whoosh
                    k.rumble += 0.02f * (k.brown - k.rumble);
                    float o = 0.6f * gn * level * (0.55f * k.band + 2.2f * k.rumble + whi * g * g * 0.1f * k.band2);
                    if (c < channels) data[n * channels + c] = o;
                }
                for (int c = 2; c < channels; c++) data[n * channels + c] = data[n * channels + (c & 1)];
            }
        }

        static float Clamp01(float x) => x < 0f ? 0f : x > 1f ? 1f : x;
        static float Lerp(float a, float b, float t) => a + (b - a) * t;
        static float S(float x) => x * x * (3f - 2f * x);
    }
}
