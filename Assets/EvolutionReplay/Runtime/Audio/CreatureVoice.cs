using System;

namespace EvolutionReplay
{
    /// <summary>What makes the sound. All models go through the same throat and mouth filter (size, vowel, mouth,
    /// tube), so a layer of clicks from a big animal sounds big too.</summary>
    public enum VoiceModel
    {
        /// <summary>Vocal folds: a tonal call (a roar, howl, honk, bellow, squeal).</summary>
        Voice,
        /// <summary>A rattle of irregular noisy pulses at <c>pitch</c> per second (a growl, snarl, purr, croak).</summary>
        Growl,
        /// <summary>Separate clicks at <c>pitch</c> per second (teeth, beak clacks, tongue clicks, chatter, a
        /// rattle). <c>pureness</c> makes each click ring like a knock, <c>roughness</c> doubles clicks.</summary>
        Click,
        /// <summary>A soft, low, mumbling voice whose vowel wanders and whose loudness comes in syllables
        /// (contact calls, a herd murmuring, a mother to her young).</summary>
        Murmur,
        /// <summary>A bird's syrinx: near-pure whistled notes that skip the mammal throat, sweep fast and trill.
        /// <c>calls</c> are notes, <c>jitter</c> turns repeated notes into a melody, <c>vibrato</c> up to 150 Hz
        /// makes a trill, <c>pureness</c> 0 adds harmonics (a harsher chip), <c>roughness</c> adds the syrinx's
        /// second voice.</summary>
        Chirp,
    }

    /// <summary>Knobs for one creature call. A source-filter voice: the <b>source</b> (vocal folds / syrinx) makes a
    /// pulse train at <see cref="pitch"/>, the <b>filter</b> (throat and mouth, sized by <see cref="size"/>) shapes it
    /// with formants, and the body adds a closed-mouth boom and an optional resonating tube (a crest or trunk).
    /// Everything is 0..1 unless it says otherwise, so creature genes can map straight onto it.</summary>
    [Serializable]
    public struct VoiceParams
    {
        public VoiceModel model;

        // ---- source: the vocal folds ----
        /// <summary>Fundamental in Hz at the call's peak (15..2000). Big animals low, small animals high.</summary>
        public float pitch;
        /// <summary>Semitones the pitch climbs from the start up to the peak.</summary>
        public float glideUp;
        /// <summary>Semitones the pitch falls from the peak to the end.</summary>
        public float glideDown;
        /// <summary>Where the pitch and loudness peak in the call, 0..1.</summary>
        public float peakAt;
        /// <summary>Vibrato rate in Hz and depth in semitones.</summary>
        public float vibratoRate, vibratoDepth;
        /// <summary>Random wander in the pitch: an unsteady, wavering voice.</summary>
        public float jitter;
        /// <summary>Period doubling and cycle-to-cycle chaos: the harsh subharmonic rasp in a roar.</summary>
        public float roughness;
        /// <summary>Fast flutter in loudness (about 15 to 45 Hz): a growl or a purr.</summary>
        public float growl;
        /// <summary>0 is a buzzy pulse rich in harmonics; 1 is a pure whistle or howl.</summary>
        public float pureness;
        /// <summary>Breath noise: hiss, a snort, a breathy voice.</summary>
        public float breath;
        /// <summary>Syllables a second: chops the loudness into irregular pulses (0 is off; Murmur defaults to 4).</summary>
        public float syllables;

        // ---- filter: throat, mouth, body ----
        /// <summary>Vocal tract scale: 1 is human sized, 4 is a large dinosaur (formants go down as 1/size).</summary>
        public float size;
        /// <summary>The vowel the mouth holds: 0 is "oo", 0.5 is "ah", 1 is "ee".</summary>
        public float vowel;
        /// <summary>How far the jaw swings open at the peak (the vowel moves toward "ah": "wa-oo").</summary>
        public float jaw;
        /// <summary>0 is a closed-mouth call (muffled, low, like a crocodile or ostrich); 1 is wide open and bright.</summary>
        public float mouth;
        /// <summary>Strength of the resonating tube (a crest, a trunk, a long nose): a honk or a trumpet.</summary>
        public float tube;
        /// <summary>Pitch of the tube, as a multiple of its default (which follows size).</summary>
        public float tubeTune;
        /// <summary>A deep sine thump from the chest at the fundamental (or an octave below), felt more than heard.</summary>
        public float boom;
        /// <summary>Saturation: makes loud calls hard-edged.</summary>
        public float drive;

        // ---- time ----
        /// <summary>Seconds per call.</summary>
        public float duration;
        /// <summary>Fade in and fade out, each as a fraction of the call.</summary>
        public float attack, release;
        /// <summary>How many times the call repeats (1..16), the silence between, and how many semitones each
        /// repeat drops (negative means it rises).</summary>
        public int calls;
        public float gap, callDrift;
        /// <summary>How many times the whole phrase (all its calls) repeats, and the pause between phrases. A Chirp
        /// melody is kept the same each time, like a bird repeating its song.</summary>
        public int repeats;
        public float repeatGap;
        /// <summary>Reverb: 0 is dry and close; 1 is a far-off call in a forest or canyon.</summary>
        public float space;
        /// <summary>Seed for the random parts, so one creature always sounds the same.</summary>
        public int seed;

        public static VoiceParams Default => new VoiceParams
        {
            model = VoiceModel.Voice, pitch = 220f, glideUp = 2f, glideDown = 4f, peakAt = 0.35f, vibratoRate = 5f, vibratoDepth = 0f,
            jitter = 0.2f, roughness = 0.1f, growl = 0f, pureness = 0.1f, breath = 0.15f, syllables = 0f,
            size = 1f, vowel = 0.5f, jaw = 0.3f, mouth = 0.7f, tube = 0f, tubeTune = 1f, boom = 0f, drive = 0.1f,
            duration = 1f, attack = 0.1f, release = 0.3f, calls = 1, gap = 0.3f, callDrift = 0f,
            repeats = 1, repeatGap = 0.5f, space = 0f, seed = 1,
        };

        public VoiceParams Clamped()
        {
            var v = this;
            v.pitch = Clamp(v.pitch, 15f, 9000f);
            v.glideUp = Clamp(v.glideUp, -24f, 24f); v.glideDown = Clamp(v.glideDown, -24f, 24f);
            v.peakAt = Clamp(v.peakAt, 0.02f, 0.98f);
            v.vibratoRate = Clamp(v.vibratoRate, 0f, 150f); v.vibratoDepth = Clamp(v.vibratoDepth, 0f, 6f);
            v.jitter = Clamp01(v.jitter); v.roughness = Clamp01(v.roughness); v.growl = Clamp01(v.growl);
            v.pureness = Clamp01(v.pureness); v.breath = Clamp01(v.breath);
            v.syllables = Clamp(v.syllables, 0f, 20f);
            if (v.model == VoiceModel.Murmur && v.syllables <= 0f) v.syllables = 4f;
            v.size = Clamp(v.size, 0.15f, 10f); v.vowel = Clamp01(v.vowel); v.jaw = Clamp01(v.jaw);
            v.mouth = Clamp01(v.mouth); v.tube = Clamp01(v.tube); v.boom = Clamp01(v.boom); v.drive = Clamp01(v.drive);
            v.tubeTune = Clamp(v.tubeTune <= 0f ? 1f : v.tubeTune, 0.25f, 4f);
            v.duration = Clamp(v.duration, 0.04f, 10f);
            v.attack = Clamp(v.attack, 0.005f, 0.9f); v.release = Clamp(v.release, 0.005f, 0.9f);
            v.calls = Math.Max(1, Math.Min(16, v.calls)); v.gap = Clamp(v.gap, 0f, 5f);
            v.callDrift = Clamp(v.callDrift, -12f, 12f);
            v.repeats = Math.Max(1, Math.Min(64, v.repeats)); v.repeatGap = Clamp(v.repeatGap, 0f, 10f);
            v.space = Clamp01(v.space);
            return v;
        }

        static float Clamp(float x, float a, float b) => x < a ? a : x > b ? b : x;
        static float Clamp01(float x) => Clamp(x, 0f, 1f);
    }

    /// <summary>Renders a <see cref="VoiceParams"/> to mono samples. No Unity calls, so it runs on any thread and in
    /// tests outside the editor. It renders at twice the output rate and filters down, which keeps high squeals free
    /// of aliasing. A call costs a few milliseconds of CPU per second of sound: render once and cache the clip.</summary>
    public static class CreatureVoice
    {
        const int OS = 2;           // oversampling
        const float TailSeconds = 0.35f;


        /// <summary>Mono samples in -0.9..0.9 at <paramref name="sampleRate"/>.</summary>
        public static float[] Render(VoiceParams p, int sampleRate = 44100)
        {
            var v = p.Clamped();
            int fs = sampleRate * OS;
            int gapLen = (int)(v.gap * fs), repGap = (int)(v.repeatGap * fs);
            bool chirp = v.model == VoiceModel.Chirp;

            // the phrase: per-call length, pitch shift and glide scale. Chirps get a seeded melody, the same on
            // every repeat (with a little life in it)
            var mel = new Rng((uint)(v.seed * 104729 + 3));
            var len = new int[v.calls]; var shift = new float[v.calls]; var gscale = new float[v.calls];
            for (int c = 0; c < v.calls; c++)
            {
                float lenVar = chirp ? 1f + (mel.Next() - 0.5f) * v.jitter * 0.8f : 1f;
                len[c] = Math.Max(8, (int)(v.duration * lenVar * fs));
                shift[c] = chirp ? (mel.Next() - 0.5f) * 2f * v.jitter * 7f : 0f;
                gscale[c] = chirp ? 1f + (mel.Next() - 0.5f) * 2f * v.jitter : 1f;
            }
            int phraseLen = (v.calls - 1) * gapLen; foreach (int l in len) phraseLen += l;
            int tail = (int)((TailSeconds + v.space * 2.2f) * fs);
            int total = v.repeats * phraseLen + (v.repeats - 1) * repGap + tail;
            var src = new float[total];   // glottal source + breath, before the tract
            var boom = new float[total];  // chest thump, bypasses the mouth
            var vow = new float[total];   // effective vowel position per sample
            var open = new float[total];  // jaw opening per sample (raises F1)
            bool voiced = v.model == VoiceModel.Voice || v.model == VoiceModel.Murmur;
            var hf = voiced ? new float[total] : null;   // voiced: the fundamental per sample (0 = silent)
            var ha = voiced ? new float[total] : null;   // voiced: the harmonics' loudness per sample

            var rng = new Rng((uint)(v.seed * 7919 + 17));
            int pos = 0;
            for (int r = 0; r < v.repeats; r++)
            {
                if (r > 0) pos += repGap - gapLen;
                for (int c = 0; c < v.calls; c++)
                {
                    float life = r > 0 ? (rng.Next() - 0.5f) * 0.5f : 0f;
                    SourceCall(v, c, rng, fs, src, boom, vow, open, hf, ha, pos, len[c], shift[c] + life, gscale[c]);
                    pos += len[c] + gapLen;
                }
            }
            // hold the last vowel through gaps and the tail so the filter doesn't jump
            for (int i = 1; i < total; i++)
                if (src[i] == 0f && boom[i] == 0f && vow[i] == 0f) { vow[i] = vow[i - 1]; open[i] = open[i - 1]; }

            // a syrinx has no mammal throat: the beak tracks the note, so the whistle passes through unfiltered
            float[] wet;
            if (chirp) wet = src;
            else if (voiced)
            {
                // voiced calls: harmonics drawn directly (no pulse train, so no buzz), plus breath shaped by the throat
                var harm = Tract(v, fs, Harmonics(v, fs, hf, ha, vow, open, rng), vow, open, false);
                var air = Tract(v, fs, src, vow, open, true);
                double rh = 0, rn = 0;
                for (int i = 0; i < total; i++) { rh += harm[i] * harm[i]; rn += air[i] * air[i]; }
                // breath against tone: pure calls (a howl, a hoot) are clean; breathy, rough and murmured ones aren't
                float nf = (0.1f + 0.8f * v.breath + 0.25f * v.roughness + (v.model == VoiceModel.Murmur ? 0.3f : 0f))
                           * (1f - 0.6f * v.pureness);
                nf = Math.Max(0.05f, Math.Min(1.2f, nf));
                float kh = rh > 1e-12 ? 1f / (float)Math.Sqrt(rh / total) : 0f;
                float kn = rn > 1e-12 ? nf / (float)Math.Sqrt(rn / total) : 0f;
                wet = new float[total];
                for (int i = 0; i < total; i++) wet[i] = harm[i] * kh + air[i] * kn;
            }
            else wet = Tract(v, fs, src, vow, open, true);
            if (!chirp) MixBoom(v, wet, boom);
            var outp = Downsample(wet, OS, sampleRate);
            Finish(outp, v.drive, v.space, sampleRate);
            return outp;
        }

        // ------------------------------------------------------------------ source

        static void SourceCall(in VoiceParams v, int call, Rng rng, int fs, float[] src, float[] boom, float[] vow,
                               float[] open, float[] hf, float[] ha, int pos, int len, float noteShift, float glideScale)
        {
            float drift = call * v.callDrift + (call > 0 ? (rng.Next() - 0.5f) * 0.6f : 0f) - noteShift;
            float oq = 0.5f + 0.3f * v.breath;                  // breathy voices stay open longer
            float tp = oq * 0.7f, tn = oq * 0.3f;
            float subRatio = v.pitch * 0.5f >= 25f ? 0.5f : 1f;   // boom an octave down unless that is infrasound
            float growlRate = Math.Max(14f, Math.Min(45f, v.pitch * 0.3f));
            var wander = new ValueNoise(rng, 7f, fs);
            var growlWander = new ValueNoise(rng, 3f, fs);
            var shimmerWander = new ValueNoise(rng, 20f, fs);

            var vowelWander = new ValueNoise(rng, 4.5f, fs);
            var vibRate = new ValueNoise(rng, 3f, fs);
            var vibDepth = new ValueNoise(rng, 6f, fs);
            var syllWander = new ValueNoise(rng, Math.Max(0.5f, v.syllables), fs);
            bool murmur = v.model == VoiceModel.Murmur, growlModel = v.model == VoiceModel.Growl;
            bool click = v.model == VoiceModel.Click, chirp = v.model == VoiceModel.Chirp;
            float wanderAmt = murmur ? 2.2f : chirp ? 0.25f : 1.2f;   // a chirp's jitter goes into its melody
            float gUp = v.glideUp * glideScale, gDown = v.glideDown * glideScale;
            double phase2 = rng.Next();
            float chirpLo = 0f, chirpBand = 0f, dLp = 0f, dLp2 = 0f, eD = 0f, eS = 0f;

            double phase = 0, subPhase = 0, growlPhase = rng.Next(), vibPhase = rng.Next();
            float gPrev = 0f, cycleAmp = 1f, cycleMul = 1f;
            int cycle = 0;
            float syllNow = 0.5f;
            // growl bursts and clicks: age in samples since the event started
            float burstAmp = 0f, burstDecay = 1f; int burstAge = 1 << 28;
            float clickAmp = 0f; int clickAge = 1 << 28, click2At = -1;
            float ringF = Math.Min(fs * 0.2f, 2600f / v.size), ringDecay = fs * 0.0015f * (1f + 10f * v.pureness);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)(len - 1);
                float semis;
                if (t < v.peakAt) semis = -gUp * (1f - Smooth(t / v.peakAt));
                else semis = -gDown * Smooth((t - v.peakAt) / (1f - v.peakAt));
                // vibrato and trills: never perfectly regular (a steady sine wobble sounds like a phone ringing)
                vibPhase += v.vibratoRate * (1f + 0.18f * vibRate.Next()) / fs;
                semis += v.vibratoDepth * (1f + 0.3f * vibDepth.Next()) * (float)Math.Sin(2 * Math.PI * vibPhase) * Math.Min(1f, t / 0.25f);
                if (!click) semis += ((chirp && v.jitter <= 0f ? 0f : 0.12f) + v.jitter * wanderAmt) * wander.Next();
                if (murmur && v.syllables > 0f) semis += 2.5f * (syllNow - 0.5f);   // louder syllables go up
                semis -= drift;
                float f = v.pitch * (float)Math.Pow(2.0, semis / 12.0) * cycleMul;
                if (f > fs * 0.21f) f = fs * 0.21f;

                bool wrapped = false;
                phase += f / fs;
                if (phase >= 1.0)
                {
                    phase -= 1.0; cycle++; wrapped = true;
                    bool odd = (cycle & 1) == 1;
                    float r = v.roughness;
                    if (chirp) { cycleAmp = 1f; cycleMul = 1f; }
                    else if (click)
                        cycleMul = 1f + (rng.Next() - 0.5f) * v.jitter * 1.2f;   // uneven click timing
                    else
                    {
                        // period doubling: odd cycles quieter and a little longer, so a subharmonic at f/2 appears
                        cycleAmp = 1f - (odd ? r * 0.75f * (0.7f + 0.3f * rng.Next()) : 0f) - r * 0.35f * rng.Next();
                        // every real voice wavers a little from one cycle to the next (jitter and shimmer); a murmur a lot
                        cycleAmp *= 1f - (murmur ? 0.25f : 0.09f) * rng.Next();
                        float jit = growlModel ? 0.25f + v.jitter * 0.4f : (murmur ? 0.1f : 0.014f) + v.jitter * 0.06f;
                        cycleMul = 1f + (odd ? r * 0.08f : -r * 0.08f) + (rng.Next() - 0.5f) * jit;
                    }
                }
                float ph = (float)phase;
                float g = Rosenberg(ph, tp, tn);
                float d = (g - gPrev) / Math.Max(1e-6f, f / fs) / 10f;  // flow derivative, about -1..1
                gPrev = g;
                float noiseW = rng.Next() * 2f - 1f;
                float s;
                if (growlModel)
                {
                    // each cycle is a short noisy rattle burst; pureness blends back in a voiced pulse
                    if (wrapped)
                    {
                        burstAmp = (0.45f + 0.55f * rng.Next()) * cycleAmp; burstAge = 0;
                        burstDecay = fs / f * (0.12f + 0.25f * rng.Next());
                    }
                    float burst = burstAmp * (float)Math.Exp(-burstAge / burstDecay) *
                                  (noiseW * 0.8f + (burstAge < 3 ? 1.2f : 0f));
                    burstAge++;
                    s = Lerp(burst, cycleAmp * d, v.pureness * 0.8f);
                }
                else if (click)
                {
                    if (wrapped)
                    {
                        clickAmp = 0.55f + 0.45f * rng.Next(); clickAge = 0;
                        click2At = rng.Next() < v.roughness ? (int)(fs * (0.003f + 0.006f * rng.Next())) : -1;
                    }
                    if (clickAge == click2At) { clickAge = 0; clickAmp *= 0.7f; click2At = -1; }
                    float age = clickAge++;
                    float imp = age < 1 ? 1f : age < 2 ? -0.6f : 0f;
                    float snap = noiseW * (float)Math.Exp(-age / (fs * 0.0008f));
                    float ring = (float)(Math.Sin(2 * Math.PI * ringF * age / fs) * Math.Exp(-age / ringDecay));
                    s = clickAmp * (imp * 2f + snap * (1f - v.pureness) + ring * (0.3f + 1.2f * v.pureness));
                }
                else if (chirp)
                {
                    // whistle plus a few harmonics (pureness 0 makes a harsher chip); roughness brings in the
                    // syrinx's second side, a few semitones off, which beats against the first
                    double w = 2 * Math.PI * phase;
                    float h = 1f - v.pureness;
                    s = (float)(Math.Sin(w) + h * 0.45 * Math.Sin(2 * w) + h * 0.2 * Math.Sin(3 * w)) * 0.6f;
                    if (v.roughness > 0f)
                    {
                        phase2 += f * 1.26 / fs; if (phase2 >= 1.0) phase2 -= 1.0;
                        s += v.roughness * 0.45f * (float)Math.Sin(2 * Math.PI * phase2);
                    }
                }
                else
                {
                    // a soft call has a rounded pulse (fewer high harmonics, less buzz); a rough or driven one keeps
                    // the sharp edge
                    // pureness rounds the pulse off (a howl keeps a few soft harmonics and all of the voice's
                    // wavering) instead of swapping in a perfect sine over a buzz
                    float pu = v.pureness;
                    float cut = f * (1.3f + 7f * (1f - pu) * (1f - pu)) + 500f * (1f - pu);
                    float a1 = 1f - (float)Math.Exp(-2 * Math.PI * Math.Min(cut, fs * 0.2f) / fs);
                    dLp += a1 * (d - dLp); dLp2 += a1 * (dLp - dLp2);
                    float soft = pu > 0.5f ? dLp2 : dLp;
                    // keep the rounded pulse as loud as the sharp one (slow level followers)
                    eD += 0.002f * (d * d - eD); eS += 0.002f * (soft * soft - eS);
                    soft *= (float)Math.Sqrt((eD + 1e-9f) / (eS + 1e-9f));
                    float edge = Math.Min(1f, ((murmur ? 0.1f : 0.3f) + 0.6f * v.roughness + 0.5f * v.drive) * (1f - pu));
                    s = cycleAmp * Lerp(soft, d, edge);
                }
                float breath = v.breath + (click ? 0f : murmur ? 0.3f : 0.06f);
                if (!click && !chirp) breath += 0.35f * (1f - Smooth(t / 0.12f)) + 0.25f * (1f - Smooth((1f - t) / 0.15f));
                float noise = noiseW * breath * (click || chirp ? 0.3f : 0.35f + 0.65f * g) * 0.7f;
                if (chirp)
                {
                    // a bird's breath is a band of air round the note, not a hiss up to 10 kHz
                    float cf = 2f * (float)Math.Sin(Math.PI * Math.Min(f, fs / 7f) / fs);
                    float hp = noise * 4f - chirpLo - 0.45f * chirpBand;
                    chirpBand += cf * hp; chirpLo += cf * chirpBand;
                    noise = chirpBand;
                }

                growlPhase += growlRate * (1f + 0.3f * growlWander.Next()) / fs;
                float gm = 1f - v.growl * 0.7f * (0.5f + 0.5f * (float)Math.Sin(2 * Math.PI * growlPhase));
                if (!click) gm *= 1f + ((chirp && v.jitter <= 0f ? 0f : 0.07f) + v.roughness * 0.15f) * shimmerWander.Next();
                if (v.syllables > 0f)
                {
                    float sy = syllNow = 0.5f + 0.5f * syllWander.Next();
                    float floor = murmur ? 0.3f : 0.05f;      // a murmur never fully stops between syllables
                    gm *= floor + (1f - floor) * Smooth(sy * 1.6f - 0.3f);
                }

                float bump = (float)Math.Exp(-Sq((t - v.peakAt) / 0.35f));
                float env = Smooth(t / v.attack) * Smooth((1f - t) / v.release) * (0.55f + 0.45f * bump);

                if (hf != null)
                {
                    // voiced: the harmonic pass draws the tone from these; src keeps only the breath
                    hf[pos + i] = f; ha[pos + i] = cycleAmp * gm * env;
                    s = 0f;
                }
                src[pos + i] = (s + noise) * gm * env;
                float vw = Lerp(v.vowel, 0.5f, v.jaw * bump);
                if (murmur) vw = Math.Max(0f, Math.Min(1f, vw + 0.12f * vowelWander.Next()));
                vow[pos + i] = vw;
                open[pos + i] = v.jaw * bump;

                subPhase += (click ? 0f : f * subRatio) / fs;
                boom[pos + i] = env * ((float)Math.Sin(2 * Math.PI * subPhase) + 0.25f * (float)Math.Sin(2 * Math.PI * phase));
            }
        }

        // ------------------------------------------------------------------ voiced: harmonics

        const int MaxK = 120, Blk = 64, SinN = 4096;
        static readonly float[] SinT = MakeSin();
        static float[] MakeSin() { var t = new float[SinN + 1]; for (int i = 0; i <= SinN; i++) t[i] = (float)Math.Sin(2 * Math.PI * i / SinN); return t; }
        static float Sin01(double ph) { double x = ph * SinN; int i = (int)x; float fr = (float)(x - i); return SinT[i] + (SinT[i + 1] - SinT[i]) * fr; }

        /// <summary>The tone of a voiced call, drawn harmonic by harmonic: each one's loudness follows the body's
        /// spectral envelope (broad throat resonances, the mouth, a source slope that is steep for soft or pure calls
        /// and shallow for rough or driven ones), each wavers on its own a little, and each drifts a hair out of
        /// lock with the others, as in a real throat. Roughness adds subharmonics half-way between them. Pitch and
        /// loudness come from <paramref name="hf"/> and <paramref name="ha"/>.</summary>
        static float[] Harmonics(in VoiceParams v, int fs, float[] hf, float[] ha, float[] vow, float[] open, Rng rng)
        {
            int n = hf.Length;
            var y = new float[n];
            bool murmur = v.model == VoiceModel.Murmur;
            float mouth = murmur ? Math.Min(v.mouth, 0.45f) : v.mouth;
            float bwMul = 1.6f * (1f + (1f - mouth) * 1.2f) / (float)Math.Sqrt(v.size);
            float soft = Math.Max(0f, 1f - 0.7f * v.roughness - 0.6f * v.drive);
            float slope = Math.Min(2.4f, 0.8f + 0.8f * soft + 1.1f * v.pureness);   // harmonic k falls as k^-slope
            float sub = v.roughness > 0.02f ? v.roughness * 0.7f : 0f;
            float capHz = Math.Min(fs * 0.2f, 9000f);
            int m = sub > 0f ? 2 * MaxK : MaxK;                               // [0, MaxK): harmonics; [MaxK, 2MaxK): subharmonics
            var ph = new double[m]; var a0 = new float[m]; var a1 = new float[m];
            var flA = new float[m]; var flB = new float[m]; var flT = new float[m]; var flR = new float[m];
            var drA = new float[m]; var drB = new float[m];
            for (int j = 0; j < m; j++)
            {
                ph[j] = rng.Next(); flA[j] = rng.Next(); flB[j] = rng.Next(); flT[j] = rng.Next();
                flR[j] = (5f + 12f * rng.Next()) * Blk / fs;                  // each harmonic wavers at its own rate
                drA[j] = rng.Next() * 2f - 1f; drB[j] = rng.Next() * 2f - 1f;
            }
            var fr = new float[4]; var bw = new float[4];
            bool wasSilent = true;
            for (int i0 = 0; i0 < n; i0 += Blk)
            {
                int i1 = Math.Min(n, i0 + Blk);
                float f0 = hf[i0];
                if (f0 <= 0f) { Array.Clear(a0, 0, m); wasSilent = true; continue; }
                if (wasSilent) for (int j = 0; j < m; j++) ph[j] = rng.Next();  // each call starts with fresh phases
                wasSilent = false;
                Formants(vow[i0], fr);
                fr[0] *= 1f + 0.25f * open[i0];
                for (int q = 0; q < 4; q++) { fr[q] /= v.size; bw[q] = Math.Max(30f, (90f + 0.1f * fr[q] * v.size) * bwMul); }
                float cut = fr[0] * (1.5f + 40f * mouth * mouth);
                int K = Math.Max(1, Math.Min(MaxK, (int)(capHz / Math.Max(15f, f0))));
                for (int j = 0; j < m; j++)
                {
                    bool isSub = j >= MaxK;
                    float h = isSub ? (j - MaxK) + 0.5f : j + 1;                // harmonic number
                    if ((isSub ? j - MaxK : j) >= K) { a1[j] = 0f; continue; }
                    float freq = h * f0;
                    float e = 1f;
                    for (int q = 0; q < 4; q++)
                    {
                        float F2 = fr[q] * fr[q], d = F2 - freq * freq;
                        e *= F2 / (float)Math.Sqrt(d * d + bw[q] * bw[q] * freq * freq);
                    }
                    float r = freq / cut; e /= (float)Math.Sqrt(1f + r * r * r * r);
                    e *= (float)Math.Pow(h, -slope);
                    if ((flT[j] += flR[j]) >= 1f) { flT[j] -= 1f; flA[j] = flB[j]; flB[j] = rng.Next(); }
                    float u = flT[j] * flT[j] * (3f - 2f * flT[j]);
                    float fl = flA[j] + (flB[j] - flA[j]) * u;                    // 0..1
                    e *= 0.65f + 0.7f * fl;
                    a1[j] = isSub ? e * sub : e;
                }
                for (int i = i0; i < i1; i++)
                {
                    float f = hf[i], amp = ha[i], u = (i - i0) / (float)Blk, sum = 0f;
                    if (f <= 0f) continue;
                    double inc = f / fs;
                    for (int j = 0; j < m; j++)
                    {
                        float aa = a0[j] + (a1[j] - a0[j]) * u;
                        if (aa <= 1e-7f) continue;
                        bool isSub = j >= MaxK;
                        float h = isSub ? (j - MaxK) + 0.5f : j + 1;
                        // out of lock: higher harmonics drift a little further (a few cents at most)
                        double p = ph[j] + inc * h * (1.0 + 0.0012 * Math.Sqrt(h) * drA[j]);
                        p -= Math.Floor(p); ph[j] = p;
                        sum += aa * Sin01(p);
                    }
                    y[i] = sum * amp;
                }
                Array.Copy(a1, a0, m);
                // the drift directions wander slowly too
                if ((i0 / Blk & 63) == 0) for (int j = 0; j < m; j++) { drA[j] = drB[j]; drB[j] = rng.Next() * 2f - 1f; }
            }
            return y;
        }

        /// <summary>Rosenberg glottal flow: rises over tp of the cycle, closes over tn, then stays shut.</summary>
        static float Rosenberg(float p, float tp, float tn)
        {
            if (p < tp) return 0.5f * (1f - (float)Math.Cos(Math.PI * p / tp));
            if (p < tp + tn) return (float)Math.Cos(0.5 * Math.PI * (p - tp) / tn);
            return 0f;
        }

        // ------------------------------------------------------------------ filter

        static float[] Tract(in VoiceParams v, int fs, float[] src, float[] vow, float[] open, bool shape)
        {
            int n = src.Length;
            var y = new float[n];
            var res = new Resonator[4];
            float mouth = v.model == VoiceModel.Murmur ? Math.Min(v.mouth, 0.45f) : v.mouth;
            float bwMul = 1.6f * (1f + (1f - mouth) * 1.2f) / (float)Math.Sqrt(v.size);
            float tubeF = 260f / v.size * v.tubeTune;
            int maxDelay = (int)(fs / (2f * Math.Max(20f, tubeF))) + 4;
            var tubeBuf = new float[maxDelay + 2];
            int tubeW = 0;
            float tubeLp = 0f, lp1 = 0f, lp2 = 0f, dcX = 0f, dcY = 0f;
            float lpA = 0f;
            float hpA = 1f / (1f + 2f * (float)Math.PI * Math.Max(15f, Math.Min(900f, 90f / v.size)) / fs);
            float hp1 = 0f, hp2 = 0f, hx1 = 0f, hx2 = 0f;
            var fr = new float[4];

            for (int i = 0; i < n; i++)
            {
                if ((i & 31) == 0)
                {
                    Formants(vow[i], fr);
                    fr[0] *= 1f + 0.25f * open[i];
                    for (int k = 0; k < 4; k++)
                    {
                        float f = fr[k] / v.size;
                        float bw = Math.Max(30f, (90f + 0.1f * fr[k]) * bwMul);
                        res[k].Set(Math.Min(f, fs * 0.45f), bw, fs);
                    }
                    // closed mouth: muffled low-pass a little above F1; open mouth: almost no low-pass
                    float cut = fr[0] / v.size * (1.5f + 40f * mouth * mouth);
                    cut = Math.Min(cut, fs * 0.45f);
                    lpA = 1f - (float)Math.Exp(-2 * Math.PI * cut / fs);
                }
                float x = src[i];
                // parallel-ish mix of a cascade: the cascade gives realistic tilt; adding a share of the raw input
                // keeps very small animals (formants near Nyquist) from going silent
                float s = x;
                if (shape)
                {
                    float c = x;
                    for (int k = 0; k < 4; k++) c = res[k].Tick(c);
                    s = c + x * 0.02f;
                    lp1 += lpA * (s - lp1); lp2 += lpA * (lp1 - lp2);
                    s = lp2;
                }

                if (v.tube > 0f)
                {
                    // closed-open tube: y = x - g*y[n-D] resonates at odd multiples of tubeF
                    float D = fs / (2f * tubeF);
                    float rp = tubeW - D; while (rp < 0) rp += tubeBuf.Length;
                    int r0 = (int)rp; float fr0 = rp - r0;
                    float delayed = tubeBuf[r0 % tubeBuf.Length] * (1f - fr0) + tubeBuf[(r0 + 1) % tubeBuf.Length] * fr0;
                    tubeLp += 0.35f * (delayed - tubeLp);           // walls soak up the highs
                    float tOut = s - 0.93f * v.tube * tubeLp;
                    tubeBuf[tubeW] = tOut; tubeW = (tubeW + 1) % tubeBuf.Length;
                    s = Lerp(s, tOut * (1f - 0.8f * v.tube), v.tube);
                }
                // DC block (about 7 Hz)
                float o = s - dcX + 0.9995f * dcY; dcX = s; dcY = o;
                // radiation: a small body barely moves the air at low pitches, so its lows fall away (12 dB/oct
                // below about 90 Hz / size). This is what keeps small animals from carrying a low buzz.
                hp1 = hpA * (hp1 + o - hx1); hx1 = o;
                hp2 = hpA * (hp2 + hp1 - hx2); hx2 = hp1;
                y[i] = hp2;
            }
            return y;
        }

        /// <summary>An animal's throat is closer to a plain tube than to a human mouth shaping vowels: resonances
        /// evenly spaced at odd multiples of the first (500 Hz for a human-sized tract, scaled by size in the caller).
        /// The vowel only nudges them, half as far as a human vowel would, so calls don't sound like a speech
        /// synthesiser.</summary>
        static void Formants(float vowel, float[] f)
        {
            float a1, a2;     // F1 and F2 as multiples of the plain tube's
            if (vowel < 0.5f) { float u = vowel * 2f; a1 = Lerp(0.8f, 1.25f, u); a2 = Lerp(0.75f, 0.85f, u); }
            else { float u = (vowel - 0.5f) * 2f; a1 = Lerp(1.25f, 0.7f, u); a2 = Lerp(0.85f, 1.35f, u); }
            a1 = Lerp(1f, a1, 0.5f); a2 = Lerp(1f, a2, 0.5f);
            f[0] = 500f * a1; f[1] = 1500f * a2; f[2] = 2500f; f[3] = 3500f;
        }

        static void MixBoom(in VoiceParams v, float[] wet, float[] boom)
        {
            if (v.boom <= 0f) return;
            double rw = 0, rb = 0;
            for (int i = 0; i < wet.Length; i++) { rw += wet[i] * wet[i]; rb += boom[i] * boom[i]; }
            if (rb <= 1e-12) return;
            float k = v.boom * 1.6f * (float)Math.Sqrt(rw / rb);
            if (rw <= 1e-12) k = v.boom;
            for (int i = 0; i < wet.Length; i++) wet[i] += boom[i] * k;
        }

        // ------------------------------------------------------------------ output

        static float[] Downsample(float[] x, int factor, int sr)
        {
            // two RBJ low-pass biquads (4th-order Butterworth) at 0.45 of the output rate, then decimate
            var a = Biquad.LowPass(sr * 0.45f, sr * factor, 0.5412f);
            var b = Biquad.LowPass(sr * 0.45f, sr * factor, 1.3066f);
            var y = new float[x.Length / factor];
            for (int i = 0, j = 0; i < x.Length; i++)
            {
                float s = b.Tick(a.Tick(x[i]));
                if (i % factor == 0 && j < y.Length) y[j++] = s;
            }
            return y;
        }

        static void Finish(float[] y, float drive, float space, int sr)
        {
            Normalise(y, 1f);
            if (drive > 0f)
            {
                float g = 1f + drive * 8f, inv = 1f / (float)Math.Tanh(g);
                for (int i = 0; i < y.Length; i++) y[i] = (float)Math.Tanh(g * y[i]) * inv;
            }
            if (space > 0f) Reverb(y, space, sr);
            Normalise(y, 0.9f);
            int fade = Math.Min(y.Length, sr / 200);
            for (int i = 0; i < fade; i++) y[y.Length - 1 - i] *= i / (float)fade;
        }

        /// <summary>Outdoor-ish reverb (Freeverb layout: eight damped combs into four all-passes). More space: longer
        /// and wetter, and the dry call drops back as if it were further away. Eight combs at moderate feedback with
        /// strong damping give a soft, dense tail; the old four-comb version at up to 0.94 feedback rang metallically
        /// on every call.</summary>
        static void Reverb(float[] y, float space, int sr)
        {
            float k = sr / 44100f;
            int[] cdBase = { 1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617 };
            int[] adBase = { 556, 441, 341, 225 };
            int nc = cdBase.Length, na = adBase.Length;
            var cb = new float[nc][]; var ci = new int[nc]; var cl = new float[nc]; var cd = new int[nc];
            for (int j = 0; j < nc; j++) { cd[j] = Math.Max(1, (int)(cdBase[j] * k)); cb[j] = new float[cd[j]]; }
            var ab = new float[na][]; var ai = new int[na]; var ad = new int[na];
            for (int j = 0; j < na; j++) { ad[j] = Math.Max(1, (int)(adBase[j] * k)); ab[j] = new float[ad[j]]; }
            float fb = 0.70f + 0.16f * space, damp = 0.45f + 0.15f * space;   // longer tails get duller, as in air
            float wet = 0.5f * space, dry = 1f - 0.4f * space;
            int pre = (int)(0.015f * sr); var pb = new float[pre + 1]; int pi = 0;
            float inG = 0.12f;
            for (int i = 0; i < y.Length; i++)
            {
                float x = pb[pi] * inG; pb[pi] = y[i]; pi = (pi + 1) % pb.Length;
                float acc = 0f;
                for (int j = 0; j < nc; j++)
                {
                    float o = cb[j][ci[j]];
                    cl[j] = o * (1f - damp) + cl[j] * damp;
                    cb[j][ci[j]] = x + cl[j] * fb;
                    if (++ci[j] >= cd[j]) ci[j] = 0;
                    acc += o;
                }
                for (int j = 0; j < na; j++)
                {
                    float bo = ab[j][ai[j]];
                    float o = -acc + bo;
                    ab[j][ai[j]] = acc + bo * 0.5f;
                    if (++ai[j] >= ad[j]) ai[j] = 0;
                    acc = o;
                }
                y[i] = y[i] * dry + acc * wet;
            }
        }

        static void Normalise(float[] y, float peak)
        {
            float m = 0f;
            for (int i = 0; i < y.Length; i++) m = Math.Max(m, Math.Abs(y[i]));
            if (m < 1e-9f) return;
            float k = peak / m;
            for (int i = 0; i < y.Length; i++) y[i] *= k;
        }

        /// <summary>16-bit PCM WAV bytes, for saving a call to disk.</summary>
        public static byte[] ToWav(float[] samples, int sampleRate)
        {
            int n = samples.Length;
            var b = new byte[44 + n * 2];
            void S(int o, string s) { for (int i = 0; i < 4; i++) b[o + i] = (byte)s[i]; }
            void I(int o, int x) { b[o] = (byte)x; b[o + 1] = (byte)(x >> 8); b[o + 2] = (byte)(x >> 16); b[o + 3] = (byte)(x >> 24); }
            void H(int o, int x) { b[o] = (byte)x; b[o + 1] = (byte)(x >> 8); }
            S(0, "RIFF"); I(4, 36 + n * 2); S(8, "WAVE"); S(12, "fmt "); I(16, 16); H(20, 1); H(22, 1);
            I(24, sampleRate); I(28, sampleRate * 2); H(32, 2); H(34, 16); S(36, "data"); I(40, n * 2);
            for (int i = 0; i < n; i++)
            {
                int s = (int)Math.Round(Math.Max(-1f, Math.Min(1f, samples[i])) * 32767f);
                H(44 + i * 2, s);
            }
            return b;
        }

        // ------------------------------------------------------------------ helpers

        static float Lerp(float a, float b, float t) => a + (b - a) * t;
        static float Sq(float x) => x * x;
        static float Smooth(float x) { x = x < 0f ? 0f : x > 1f ? 1f : x; return x * x * (3f - 2f * x); }

        /// <summary>Klatt resonator: unity gain at DC, peak at f with bandwidth bw.</summary>
        struct Resonator
        {
            float a, b, c, y1, y2;
            public void Set(float f, float bw, float fs)
            {
                double r = Math.Exp(-Math.PI * bw / fs);
                c = (float)(-r * r);
                b = (float)(2 * r * Math.Cos(2 * Math.PI * f / fs));
                a = 1f - b - c;
            }
            public float Tick(float x) { float y = a * x + b * y1 + c * y2; y2 = y1; y1 = y; return y; }
        }

        sealed class Biquad
        {
            float b0, b1, b2, a1, a2, x1, x2, y1, y2;
            public static Biquad LowPass(float f, float fs, float q)
            {
                double w = 2 * Math.PI * f / fs, cs = Math.Cos(w), al = Math.Sin(w) / (2 * q), a0 = 1 + al;
                return new Biquad
                {
                    b0 = (float)((1 - cs) / 2 / a0), b1 = (float)((1 - cs) / a0), b2 = (float)((1 - cs) / 2 / a0),
                    a1 = (float)(-2 * cs / a0), a2 = (float)((1 - al) / a0),
                };
            }
            public float Tick(float x)
            {
                float y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                x2 = x1; x1 = x; y2 = y1; y1 = y; return y;
            }
        }

        /// <summary>xorshift32: Next() is uniform in 0..1.</summary>
        sealed class Rng
        {
            uint s;
            public Rng(uint seed) { s = seed == 0 ? 0x9E3779B9u : seed; for (int i = 0; i < 4; i++) Next(); }
            public float Next() { s ^= s << 13; s ^= s >> 17; s ^= s << 5; return (s >> 8) * (1f / 16777216f); }
        }

        /// <summary>Smooth random wander in -1..1 that picks a new target <c>rate</c> times a second.</summary>
        struct ValueNoise
        {
            readonly Rng rng; readonly int step; int i; float a, b;
            public ValueNoise(Rng rng, float rate, int fs)
            {
                this.rng = rng; step = Math.Max(1, (int)(fs / rate)); i = 0;
                a = rng.Next() * 2f - 1f; b = rng.Next() * 2f - 1f;
            }
            public float Next()
            {
                if (++i >= step) { i = 0; a = b; b = rng.Next() * 2f - 1f; }
                float u = i / (float)step; u = u * u * (3f - 2f * u);
                return a + (b - a) * u;
            }
        }
    }
}
