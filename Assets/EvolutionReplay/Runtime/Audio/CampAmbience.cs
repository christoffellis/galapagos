using System;

namespace EvolutionReplay
{
    /// <summary>The sound of your camp (TRIBAL.md section 11), made live on the audio thread like the insects: the hearth
    /// (a low roar, a soft hiss, crackles and now and then a pop, flaring and settling), stone being knapped at the work
    /// places by day (bouts of sharp strikes), and the tribe murmuring (a few low voiced grunts, in phrases, now here, now
    /// there). Each has its own level and place left to right, set from the main thread (they glide); at 0 a part does no
    /// work. No Unity calls.</summary>
    public sealed class CampAmbience : IAudioSynth
    {
        /// <summary>Levels 0..1 and pans (0 left .. 1 right) of the fire, the knapping and the murmur.</summary>
        public float fire, tools, murmur, firePan = 0.5f, toolPan = 0.5f, murmurPan = 0.5f;

        readonly int sr;
        readonly StereoSpace space;
        uint rng;
        float gF, gT, gM, pF = 0.5f, pT = 0.5f, pM = 0.5f;

        // fire
        readonly AmbientBeds.Lpf roarLp, roarLp2;
        readonly AmbientBeds.Bpf hissBp;
        float flare = 1f, flareTo = 1f; int flareLeft;
        readonly Burst[] crackles = new Burst[6];
        readonly AmbientBeds.Bpf[] crackBank = new AmbientBeds.Bpf[12], popBank = new AmbientBeds.Bpf[3];   // (made once: no allocation on the audio thread)
        readonly AmbientBeds.Bpf[] fm1Bank = new AmbientBeds.Bpf[8], fm2Bank = new AmbientBeds.Bpf[8];
        sealed class Burst { public AmbientBeds.Bpf bp; public float amp, decay; public int left; }

        // knapping
        int boutRest, strikesLeft, strikeGap;
        readonly Strike[] strikes = new Strike[3];
        sealed class Strike { public double p1, p2, f1, f2; public float amp, d1, d2, click; public int t, len; }

        // murmur
        readonly Voice[] voices = new Voice[3];
        sealed class Voice
        {
            public double ph; public float f0, amp, pan, env;
            public AmbientBeds.Bpf fm1, fm2;
            public int sylLeft, sylLen, gapLeft, phraseLeft;
        }

        public CampAmbience(int sampleRate, int seed = 7)
        {
            sr = sampleRate; rng = (uint)(seed * 2654435761u) | 1u;
            space = new StereoSpace(sr, 0.78f, 0.45f);
            roarLp = new AmbientBeds.Lpf(160f, sr); roarLp2 = new AmbientBeds.Lpf(260f, sr);
            hissBp = new AmbientBeds.Bpf(5200f, 0.8f, sr);
            for (int i = 0; i < crackBank.Length; i++) crackBank[i] = new AmbientBeds.Bpf(1800f + 3600f * i / (crackBank.Length - 1f), 2.5f, sr);
            for (int i = 0; i < popBank.Length; i++) popBank[i] = new AmbientBeds.Bpf(700f + 300f * i, 1.6f, sr);
            for (int i = 0; i < fm1Bank.Length; i++)
            {   // throats of every size: bigger ones lower
                float size = 0.8f + 0.5f * i / (fm1Bank.Length - 1f);
                fm1Bank[i] = new AmbientBeds.Bpf((380f + 300f * Rnd()) / size, 3f, sr);
                fm2Bank[i] = new AmbientBeds.Bpf((1000f + 700f * Rnd()) / size, 4f, sr);
            }
            for (int i = 0; i < crackles.Length; i++) crackles[i] = new Burst();
            for (int i = 0; i < strikes.Length; i++) strikes[i] = new Strike();
            for (int i = 0; i < voices.Length; i++) { voices[i] = new Voice(); NewVoice(voices[i]); voices[i].gapLeft = (int)(Rnd() * 3f * sr); }
            boutRest = (int)(sr * (1f + 4f * Rnd()));
        }

        float Rnd() { rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5; return (rng >> 8) * (1f / 16777216f); }
        float Noise() => Rnd() * 2f - 1f;

        void NewVoice(Voice v)
        {
            v.f0 = 95f + 150f * Rnd();
            v.amp = 0.45f + 0.55f * Rnd();
            v.pan = 0.2f + 0.6f * Rnd();
            int t = (int)(Rnd() * fm1Bank.Length) % fm1Bank.Length;
            v.fm1 = fm1Bank[t]; v.fm2 = fm2Bank[t];
            v.phraseLeft = 2 + (int)(Rnd() * 5f);
        }

        static float Glide(float g, float to, float k) => g + (to - g) * k;
        static float Clamp01(float x) => x < 0f ? 0f : x > 1f ? 1f : x;

        public void Fill(float[] data, int channels)
        {
            int ch = Math.Max(1, channels), frames = data.Length / ch;
            float tF = Clamp01(fire), tT = Clamp01(tools), tM = Clamp01(murmur);
            if (tF + tT + tM < 1e-4f && gF + gT + gM < 1e-4f) { Array.Clear(data, 0, data.Length); gF = gT = gM = 0f; return; }
            float k = 1f - (float)Math.Exp(-1.0 / (sr * 0.25));
            for (int n = 0; n < frames; n++)
            {
                gF = Glide(gF, tF, k); gT = Glide(gT, tT, k); gM = Glide(gM, tM, k);
                pF = Glide(pF, Clamp01(firePan), k); pT = Glide(pT, Clamp01(toolPan), k); pM = Glide(pM, Clamp01(murmurPan), k);
                float l = 0f, r = 0f, send = 0f;
                if (gF > 1e-4f) { float s = Fire() * gF; Pan(s, pF, ref l, ref r); send += s * 0.25f; }
                if (gT > 1e-4f) { float s = Knap() * gT; Pan(s, pT, ref l, ref r); send += s * 0.6f; }
                if (gM > 1e-4f) { float s = Murmur() * gM; Pan(s, pM, ref l, ref r); send += s * 0.5f; }
                space.Tick(send, out float rl, out float rr);
                l += rl; r += rr;
                l = l / (1f + Math.Abs(l)); r = r / (1f + Math.Abs(r));   // (soft: never clips)
                int o = n * ch;
                data[o] = l;
                if (ch > 1) data[o + 1] = r;
                for (int c = 2; c < ch; c++) data[o + c] = c % 2 == 0 ? l : r;
            }
        }

        static void Pan(float s, float pan, ref float l, ref float r)
        {
            float a = pan * 1.5707964f;
            l += s * (float)Math.Cos(a); r += s * (float)Math.Sin(a);
        }

        float Fire()
        {
            if (--flareLeft <= 0) { flareTo = 0.6f + 0.7f * Rnd(); flareLeft = (int)(sr * (0.6f + 2.5f * Rnd())); }
            flare += (flareTo - flare) * 0.00005f;
            float roar = roarLp2.Tick(roarLp.Tick(Noise())) * 2.6f * flare;
            float hiss = hissBp.Tick(Noise()) * 0.035f * flare;
            float crack = 0f;
            float rate = 9f * flare / sr;                      // crackles a second, more as it flares
            if (Rnd() < rate)
                foreach (var b in crackles)
                    if (b.left <= 0)
                    {
                        bool pop = Rnd() < 0.06f;
                        float u = Rnd();
                        b.amp = pop ? 0.7f + 0.3f * Rnd() : 0.08f + 0.5f * u * u * u;   // many small, a few loud
                        b.bp = pop ? popBank[(int)(Rnd() * popBank.Length) % popBank.Length] : crackBank[(int)(Rnd() * crackBank.Length) % crackBank.Length];
                        b.left = (int)(sr * (pop ? 0.03f : 0.004f + 0.008f * Rnd()));
                        b.decay = (float)Math.Exp(-1.0 / (sr * (pop ? 0.012f : 0.0025f)));
                        break;
                    }
            foreach (var b in crackles)
            {
                if (b.left <= 0) continue;
                b.left--;
                crack += b.bp.Tick(Noise()) * b.amp * 2.2f;
                b.amp *= b.decay;
            }
            return 0.55f * (roar + hiss + crack);
        }

        float Knap()
        {
            if (strikesLeft <= 0)
            {
                if (--boutRest <= 0) { strikesLeft = 3 + (int)(Rnd() * 6f); strikeGap = 0; boutRest = (int)(sr * (4f + 11f * Rnd())); }
            }
            else if (--strikeGap <= 0)
            {
                strikesLeft--;
                strikeGap = (int)(sr * (0.32f + 0.4f * Rnd()));
                foreach (var s in strikes)
                    if (s.t >= s.len)
                    {
                        s.f1 = 1700f + 1500f * Rnd(); s.f2 = s.f1 * (2.3f + 0.6f * Rnd());
                        s.p1 = s.p2 = 0.0;
                        s.amp = 0.5f + 0.5f * Rnd();
                        s.d1 = (float)Math.Exp(-1.0 / (sr * (0.02f + 0.02f * Rnd())));
                        s.d2 = (float)Math.Exp(-1.0 / (sr * 0.008f));
                        s.click = 1f;
                        s.t = 0; s.len = (int)(sr * 0.15f);
                        break;
                    }
            }
            float o = 0f;
            foreach (var s in strikes)
            {
                if (s.t >= s.len) continue;
                s.t++;
                s.p1 += s.f1 / sr; s.p2 += s.f2 / sr;
                float e1 = (float)Math.Pow(s.d1, s.t), e2 = (float)Math.Pow(s.d2, s.t);
                o += s.amp * (0.5f * e1 * (float)Math.Sin(s.p1 * 6.2831853) + 0.25f * e2 * (float)Math.Sin(s.p2 * 6.2831853) + s.click * Noise() * 0.6f);
                s.click *= 0.97f;
            }
            return 0.4f * o;
        }

        float Murmur()
        {
            float o = 0f;
            foreach (var v in voices)
            {
                if (v.sylLeft > 0)
                {
                    v.sylLeft--;
                    float t = 1f - v.sylLeft / (float)v.sylLen;
                    v.env = (float)Math.Sin(Math.PI * t);         // swells and falls
                    float f = v.f0 * (1f + 0.12f * (float)Math.Sin(Math.PI * t) - 0.08f * t);   // a little rise and fall
                    v.ph += f / sr;
                    if (v.ph >= 1.0) v.ph -= 1.0;
                    float buzz = (float)(v.ph * 2.0 - 1.0) + Noise() * 0.25f;   // a breathy saw: a throat
                    o += (v.fm1.Tick(buzz) + 0.6f * v.fm2.Tick(buzz)) * v.env * v.amp;
                }
                else if (--v.gapLeft <= 0)
                {
                    if (v.phraseLeft-- <= 0) { NewVoice(v); v.gapLeft = (int)(sr * (1.5f + 5f * Rnd())); continue; }
                    v.sylLen = v.sylLeft = (int)(sr * (0.09f + 0.16f * Rnd()));
                    v.gapLeft = (int)(sr * (0.05f + 0.25f * Rnd()));
                }
            }
            return 0.5f * o;
        }
    }
}
