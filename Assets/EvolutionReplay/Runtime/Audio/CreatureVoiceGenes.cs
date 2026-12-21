using System;

namespace EvolutionReplay
{
    /// <summary>What an animal is calling about.</summary>
    public enum CallKind
    {
        /// <summary>Idle: its song or contact call (birdsong, a howl, a honk, a croak, crickets).</summary>
        Song,
        /// <summary>Danger: the sim's alarm call (fleeing a stranger close by).</summary>
        Alarm,
        /// <summary>Idle: growling at a smaller stranger.</summary>
        Threat,
        /// <summary>Idle: lying down, a yawn after a stretch (a purr, a murmur, a coo).</summary>
        Rest,
        /// <summary>Idle: greeting a herd-mate, eyeing a newcomer (a chirrup, a chuff, a soft honk).</summary>
        Greet,
    }

    /// <summary>The kind of throat an animal has, read from its body plan.</summary>
    public enum VoiceKind { Bird, Insect, Frog, Swimmer, Beast, Reptile }

    /// <summary>The genes a voice is made from, all in the sim's own ranges (SimTables).</summary>
    public struct VoiceGenes
    {
        public float size, neck, depth, fat, mouth, diet, social, coat;
        public float wings, horns, frill, trunk, antennae, jump, gas, legs;
        public float shell, spikes, venom, poison, fins, tentacles, ears, carrion;
        public float sigHue, sigAmp;

        /// <summary>The sim's names for the genes a voice reads, in the order <see cref="FromValues"/> takes them.</summary>
        public static readonly string[] Names = {
            "size", "neck_len", "body_depth", "fat", "mouth", "diet", "social", "coat",
            "wings", "horns", "frill", "trunk", "antennae", "jump_legs", "gas_sac", "legs",
            "shell", "spikes", "venom", "poison_skin", "fins", "tentacles", "ears", "carrion", "sig_hue", "sig_amp" };

        /// <summary>From values in <see cref="Names"/> order (no allocation: for reading every frame).</summary>
        public static VoiceGenes FromValues(float[] v) => new VoiceGenes
        {
            size = v[0], neck = v[1], depth = v[2], fat = v[3], mouth = v[4], diet = v[5], social = v[6], coat = v[7],
            wings = v[8], horns = v[9], frill = v[10], trunk = v[11], antennae = v[12], jump = v[13], gas = v[14], legs = v[15],
            shell = v[16], spikes = v[17], venom = v[18], poison = (float)Sim.SimTables.SkinToxin(v[19]), fins = v[20], tentacles = v[21], ears = v[22],
            carrion = v[23], sigHue = v[24], sigAmp = v[25],
        };

        /// <summary>Reads the genes by name (missing genes read as 0; size as 1).</summary>
        public static VoiceGenes From(Func<string, float> g)
        {
            var v = new float[Names.Length];
            for (int i = 0; i < v.Length; i++) v[i] = g(Names[i]);
            return FromValues(v);
        }

        /// <summary>A key that only changes when the voice would audibly change, so a species' clips are re-made as
        /// it evolves but not every time its average genome twitches.</summary>
        public long Key(CallKind kind, int variant)
        {
            unchecked
            {
                long h = 1469598103934665603L;
                void Q(float x, float step) { h = (h ^ (long)Math.Round(x / step)) * 1099511628211L; }
                Q(size, 0.1f); Q(neck, 0.25f); Q(depth, 0.5f); Q(fat, 0.75f); Q(mouth, 0.3f); Q(diet, 0.2f);
                Q(social, 0.25f); Q(coat, 0.4f); Q(wings, 0.3f); Q(horns + frill, 0.4f); Q(trunk, 0.4f);
                Q(antennae, 0.4f); Q(jump, 0.4f); Q(gas, 0.4f); Q(legs, 2f); Q(shell + spikes, 0.6f);
                Q(venom + poison, 0.4f); Q(fins + tentacles, 0.5f); Q(ears, 0.5f); Q(carrion, 0.34f);
                Q(sigHue, 0.05f); Q(sigAmp, 0.2f);
                Q((int)kind, 1f); Q(variant, 1f);
                return h;
            }
        }
    }

    /// <summary>Turns an animal's genes into its calls. The body sets the instrument, the genes play it:
    /// <list type="bullet">
    /// <item><b>size</b> sets the pitch (bigger is lower) and the size of the throat (formants), and adds boom.</item>
    /// <item><b>neck_len</b> lengthens the throat (lower, hollower); a big long-necked animal sings a long low song.</item>
    /// <item><b>body_depth</b>, <b>fat</b> and <b>gas_sac</b> add chest boom and resonance.</item>
    /// <item><b>mouth</b> sets how open and bright the call is (a small mouth calls closed, a big mouth roars).</item>
    /// <item><b>horns</b>, <b>frill</b> (a crest) and <b>trunk</b> are resonating tubes: honks and trumpets.</item>
    /// <item><b>diet</b>: meat-eaters are rough, growly and driven; plant-eaters are tonal (honks, coos, bleats).</item>
    /// <item><b>social</b>: how often it calls and how chatty its contact calls are.</item>
    /// <item><b>coat</b>: a furry animal has a mammal voice (howls, barks, purrs); a bare one a dinosaur voice.</item>
    /// <item><b>wings</b>: a syrinx, so whistled birdsong. <b>antennae</b> on a small animal: stridulation (crickets).
    /// <b>jump_legs</b> or <b>gas_sac</b> on a small animal: a frog's croak. <b>fins</b> / <b>tentacles</b> without legs:
    /// a swimmer's moans, whistles and clicks.</item>
    /// <item><b>sig_hue</b> and <b>sig_amp</b>, the mating signal: the tune of its song and how long and showy it is, so
    /// look-alikes sing alike.</item>
    /// <item><b>venom</b> / <b>poison_skin</b> add a hiss to threats; <b>shell</b> / <b>spikes</b> a rattle;
    /// <b>carrion</b> a laughing whoop.</item>
    /// </list></summary>
    public static class CreatureVoiceGenes
    {
        delegate void Edit(ref VoiceParams v);

        static VoiceParams V(VoiceModel m, int seed, Edit e)
        {
            var v = VoiceParams.Default; v.model = m; v.seed = seed;
            if (m == VoiceModel.Chirp) { v.drive = 0f; v.roughness = 0f; v.breath = 0.05f; }
            e(ref v);
            if (take.on) Vary(ref v);
            return v;
        }

        /// <summary>How one take of a call differs from the species' plain version (take 0), the way one bird never
        /// sings its song quite the same twice: a little faster or slower, a touch higher or lower, a note more or less,
        /// the melody bending a bit differently. Tempo, pitch and length are shared by every layer of the call, so
        /// layered parts stay together; the melody shape varies per layer. Set for the duration of one
        /// <see cref="Build"/> (thread-static, so the worker threads and the Lab don't trip over each other).</summary>
        struct Take
        {
            public bool on, steady;
            public float pitch, tempo, length;
            public int calls, repeats;
            public uint rng;
            public float R() { rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5; return (rng >> 8) * (2f / 16777216f) - 1f; }
        }
        [ThreadStatic] static Take take;

        static void BeginTake(int variant, int kind, float hue, VoiceKind k)
        {
            take = default;
            if (variant <= 0) return;
            take.on = true;
            take.steady = k == VoiceKind.Insect;                // crickets keep their beat and pitch
            take.rng = (uint)(variant * 2654435761u ^ (uint)(kind * 40503) ^ (uint)(hue * 977f)) | 1u;
            for (int i = 0; i < 3; i++) take.R();
            take.pitch = 1f + (take.steady ? 0.025f : 0.07f) * take.R();
            take.tempo = 1f + (take.steady ? 0.08f : 0.2f) * take.R();
            take.length = 1f + 0.22f * take.R();
            float c = take.R();
            take.calls = c < -0.45f ? -1 : c > 0.45f ? 1 : 0;
            float r = take.R();
            take.repeats = r < -0.5f ? -1 : r > 0.5f ? 1 : 0;
        }

        static void Vary(ref VoiceParams v)
        {
            v.pitch *= take.pitch;
            v.duration *= take.length / take.tempo;
            v.gap *= (1f + 0.15f * take.R()) / take.tempo;
            v.repeatGap *= (1f + 0.15f * take.R()) / take.tempo;
            if (v.calls > 1) v.calls = Math.Max(1, v.calls + take.calls * (v.calls >= 5 ? 2 : 1));
            if (v.repeats > 1) v.repeats = Math.Max(1, v.repeats + take.repeats);
            if (!take.steady)
            {
                v.glideUp *= 1f + 0.35f * take.R();
                v.glideDown *= 1f + 0.35f * take.R();
                v.peakAt = Clamp(v.peakAt + 0.12f * take.R(), 0.05f, 0.95f);
                v.callDrift += 0.8f * take.R();
                v.vibratoRate *= 1f + 0.15f * take.R();
                v.vibratoDepth *= 1f + 0.25f * take.R();
                v.syllables *= 1f + 0.2f * take.R();
            }
            v.space = C01(v.space * (1f + 0.15f * take.R()));
        }

        static float Clamp(float x, float a, float b) => x < a ? a : x > b ? b : x;
        static float C01(float x) => Clamp(x, 0f, 1f);
        static float Lerp(float a, float b, float t) => a + (b - a) * C01(t);

        public static VoiceKind KindOf(in VoiceGenes g)
        {
            if (g.fins + g.tentacles > 0.8f && g.legs < 1f) return VoiceKind.Swimmer;
            if (g.wings >= 0.3f) return VoiceKind.Bird;
            if (g.antennae > 0.4f && (g.size < 1.1f || g.legs >= 6f)) return VoiceKind.Insect;
            if ((g.jump > 0.4f || g.gas > 0.5f) && g.size < 1.5f) return VoiceKind.Frog;
            if (g.coat > 0.6f) return VoiceKind.Beast;
            return VoiceKind.Reptile;
        }

        /// <summary>How much more (or less) this kind of animal sings at this daylight (0 night .. 1 noon): birds at
        /// dawn and dusk, insects and frogs at night, the rest by day.</summary>
        public static float SongTime(VoiceKind k, float light)
        {
            switch (k)
            {
                case VoiceKind.Bird: return 0.4f + 2.2f * (float)Math.Exp(-Math.Pow((light - 0.2f) / 0.15f, 2)) + 0.4f * light;
                case VoiceKind.Insect: case VoiceKind.Frog: return 0.25f + 2f * C01(1f - light * 2.5f);
                default: return 0.5f + 0.6f * light;
            }
        }

        /// <summary>The call, ready to render. <paramref name="variant"/> (0, 1, ...) gives takes that differ a little,
        /// so an animal doesn't say exactly the same thing every time.</summary>
        public static CreatureCall Build(in VoiceGenes gIn, CallKind kind, int variant)
        {
            var g = gIn;
            float sz = Clamp(g.size <= 0f ? 1f : g.size, 0.4f, 3.5f);
            float neck = Clamp(g.neck, -1f, 1f), meat = C01(g.diet), soc = C01(g.social);
            float tube = C01(0.22f * (g.horns + g.frill) + 0.4f * g.trunk);
            float trunky = g.trunk > 0.3f && g.trunk >= 0.5f * (g.horns + g.frill) ? 1f : 0f;
            float open = Clamp(0.2f + 0.4f * g.mouth, 0.1f, 0.95f);
            float boom = C01((sz - 1.3f) * 0.55f + 0.2f * Clamp(g.depth, 0f, 1f) + 0.1f * g.fat + 0.25f * g.gas);
            float pitch = 260f * (float)Math.Pow(sz, -1.6) * (1f + 0.15f * C01(g.ears));   // voiced calls
            float tract = 0.7f * (float)Math.Pow(sz, 1.3) * (1f + 0.35f * Clamp(neck, 0f, 1f));
            float hue = C01(g.sigHue), show = C01(g.sigAmp);
            int seed = 1 + (int)(hue * 20f) * 31 + variant * 7 + (int)kind * 1009;
            float var01 = (variant * 0.618034f) % 1f;                 // takes differ in small ways (and see Take)
            var k = KindOf(g);
            string name = $"{k} {kind}";
            BeginTake(variant, (int)kind, hue, k);
            try { return BuildCall(g, kind, k, name, sz, neck, meat, soc, tube, trunky, open, boom, pitch, tract, hue, show, seed, var01); }
            finally { take = default; }
        }

        static CreatureCall BuildCall(VoiceGenes g, CallKind kind, VoiceKind k, string name, float sz, float neck, float meat,
                                      float soc, float tube, float trunky, float open, float boom, float pitch, float tract,
                                      float hue, float show, int seed, float var01)
        {

            switch (k)
            {
                case VoiceKind.Bird: return Bird(name, kind, sz, meat, soc, hue, show, seed, var01);
                case VoiceKind.Insect: return Insect(name, kind, sz, hue, show, seed, var01);
                case VoiceKind.Frog: return Frog(name, kind, sz, g, hue, seed, var01);
                case VoiceKind.Swimmer: return Swimmer(name, kind, sz, meat, hue, seed, var01);
            }

            // ---- Beast (furry) and Reptile (bare): voiced calls through a throat
            bool beast = k == VoiceKind.Beast;
            var layers = new System.Collections.Generic.List<VoiceLayer>();
            switch (kind)
            {
                case CallKind.Song:
                    if (beast && trunky > 0f)                                          // trumpet
                        layers.Add(VoiceLayer.Of(V(VoiceModel.Voice, seed, (ref VoiceParams v) => {
                            v.pitch = pitch * 2.2f; v.glideUp = 4; v.glideDown = 3; v.peakAt = 0.25f; v.size = tract;
                            v.tube = 0.6f; v.tubeTune = 3f; v.roughness = 0.35f; v.breath = 0.3f; v.drive = 0.25f; v.mouth = 0.9f;
                            v.duration = 1.2f; v.space = 0.3f; })));
                    else if (!beast && tube > 0.25f)                                   // crested honk
                        layers.Add(VoiceLayer.Of(V(VoiceModel.Voice, seed, (ref VoiceParams v) => {
                            v.pitch = pitch * 1.3f; v.glideUp = 2; v.glideDown = 4; v.peakAt = 0.3f; v.size = tract; v.tube = Lerp(0.5f, 0.85f, tube);
                            v.mouth = open * 0.6f; v.vowel = 0.25f; v.pureness = 0.35f; v.vibratoRate = 4; v.vibratoDepth = 0.3f;
                            v.roughness = 0.1f; v.drive = 0f; v.duration = 1.1f + 0.3f * var01; v.calls = 1 + (int)(soc * 2.5f);
                            v.gap = 0.3f; v.callDrift = 1.5f; v.space = 0.35f; })));
                    else if (!beast && sz >= 1.7f && neck > 0.25f)                     // long-neck song
                        layers.Add(VoiceLayer.Of(V(VoiceModel.Chirp, seed, (ref VoiceParams v) => {
                            v.pitch = 330f / sz; v.glideUp = 5 + 4 * hue; v.glideDown = 4 + 2 * var01; v.peakAt = 0.45f;
                            v.pureness = 0.7f; v.jitter = 0.1f; v.vibratoRate = 3; v.vibratoDepth = 0.3f; v.duration = 2.2f;
                            v.attack = 0.3f; v.release = 0.4f; v.space = 0.85f; })));
                    else if (!beast && sz >= 1.4f)                                     // closed-mouth rumble
                        layers.Add(VoiceLayer.Of(V(VoiceModel.Voice, seed, (ref VoiceParams v) => {
                            v.pitch = pitch; v.glideUp = 2; v.glideDown = 4; v.size = tract; v.mouth = 0.12f; v.vowel = 0.15f;
                            v.boom = Math.Max(0.4f, boom); v.pureness = 0.35f; v.roughness = 0.15f + 0.3f * meat; v.breath = 0.15f;
                            v.drive = 0f; v.duration = 1.8f; v.attack = 0.2f; v.release = 0.45f; v.space = 0.4f; })));
                    else if (!beast && meat > 0.5f)                                    // small hunter: a harsh chatter
                    {
                        layers.Add(VoiceLayer.Of(V(VoiceModel.Chirp, seed, (ref VoiceParams v) => {
                            v.pitch = 900f / sz; v.glideUp = 2; v.glideDown = 5; v.peakAt = 0.3f; v.pureness = 0.3f;
                            v.roughness = 0.35f; v.jitter = 0.3f; v.breath = 0.2f; v.vibratoRate = 40; v.vibratoDepth = 1.5f;
                            v.duration = 0.12f; v.release = 0.4f; v.calls = 3 + (int)(soc * 3f); v.gap = 0.07f; v.space = 0.2f; })));
                        layers.Add(VoiceLayer.Of(V(VoiceModel.Click, seed + 3, (ref VoiceParams v) => {
                            v.pitch = 16f; v.glideUp = 0; v.glideDown = 0; v.size = Math.Max(0.5f, sz * 0.7f); v.mouth = 0.8f;
                            v.pureness = 0.3f; v.jitter = 0.5f; v.roughness = 0.4f; v.duration = 0.4f; v.attack = 0.02f; v.release = 0.2f; }),
                            0.4f, 0.1f));
                    }
                    else if (!beast)                                                   // small dinosaur: chirrup
                        layers.Add(VoiceLayer.Of(V(VoiceModel.Chirp, seed, (ref VoiceParams v) => {
                            v.pitch = 1400f / sz; v.glideUp = 3 + 3 * hue; v.glideDown = 2; v.peakAt = 0.4f; v.pureness = 0.6f;
                            v.jitter = 0.3f + 0.3f * show; v.vibratoRate = 30 + 30 * hue; v.vibratoDepth = 1.5f + show;
                            v.roughness = 0.15f; v.duration = 0.22f; v.release = 0.3f; v.calls = 2 + (int)(show * 3f) + (int)(soc * 2f);
                            v.gap = 0.1f; v.space = 0.25f; })));
                    else if (meat > 0.5f && soc > 0.3f)                                // howl
                        layers.Add(VoiceLayer.Of(V(VoiceModel.Voice, seed, (ref VoiceParams v) => {
                            v.pitch = pitch * 1.6f; v.glideUp = 5 + 3 * hue; v.glideDown = 4 + 2 * var01; v.peakAt = 0.25f;
                            v.pureness = 0.75f; v.size = tract; v.vowel = 0.2f; v.jaw = 0.6f; v.mouth = open; v.vibratoRate = 5;
                            v.vibratoDepth = 0.25f; v.breath = 0.1f; v.roughness = 0f; v.jitter = 0.15f; v.drive = 0f;
                            v.duration = 2.2f; v.attack = 0.15f; v.release = 0.25f; v.space = 0.55f; })));
                    else if (g.carrion > 0.5f)                                         // laughing whoop
                        layers.Add(VoiceLayer.Of(V(VoiceModel.Voice, seed, (ref VoiceParams v) => {
                            v.pitch = pitch * 2f; v.glideUp = 12; v.glideDown = 2; v.peakAt = 0.85f; v.pureness = 0.7f; v.size = tract;
                            v.vowel = 0.2f; v.jaw = 0.6f; v.breath = 0.15f; v.drive = 0f; v.duration = 0.9f; v.release = 0.15f;
                            v.calls = 2; v.gap = 0.5f; v.callDrift = 0.5f; v.space = 0.4f; })));
                    else                                                               // hoots / bleats
                        layers.Add(VoiceLayer.Of(V(VoiceModel.Voice, seed, (ref VoiceParams v) => {
                            v.pitch = pitch * 1.5f; v.glideUp = 3 + 3 * hue; v.glideDown = 2; v.peakAt = 0.55f;
                            v.pureness = Lerp(0.55f, 0.3f, meat); v.size = tract; v.vowel = 0.15f + 0.3f * hue; v.jaw = 0.6f;
                            v.breath = 0.3f; v.mouth = open; v.drive = 0f; v.vibratoRate = 7; v.vibratoDepth = 0.4f * (1f - meat);
                            v.duration = 0.3f; v.attack = 0.2f; v.release = 0.4f; v.calls = 2 + (int)(soc * 4f + show * 2f);
                            v.gap = 0.1f; v.callDrift = -0.8f; v.space = 0.35f; })));
                    break;

                case CallKind.Alarm:
                    if (sz < 1.2f)                                                     // a shriek or a sharp bark
                        layers.Add(VoiceLayer.Of(V(VoiceModel.Voice, seed, (ref VoiceParams v) => {
                            v.pitch = pitch * (beast ? 1.2f : 2.4f); v.glideUp = 4; v.glideDown = 8; v.peakAt = 0.25f; v.size = tract;
                            v.mouth = 0.9f; v.vowel = beast ? 0.5f : 0.8f; v.roughness = 0.3f + 0.3f * meat; v.breath = 0.4f;
                            v.jitter = 0.4f; v.drive = 0.35f; v.tube = tube * 0.6f; v.duration = beast ? 0.22f : 0.45f;
                            v.attack = 0.04f; v.release = 0.5f; v.calls = beast ? 3 : 2; v.gap = beast ? 0.35f : 0.15f; v.space = 0.2f; })));
                    else                                                               // a bellow
                        layers.Add(VoiceLayer.Of(V(VoiceModel.Voice, seed, (ref VoiceParams v) => {
                            v.pitch = pitch * 1.4f; v.glideUp = 3; v.glideDown = 6; v.peakAt = 0.25f; v.size = tract; v.mouth = 0.75f;
                            v.vowel = 0.4f; v.jaw = 0.6f; v.tube = tube; v.roughness = 0.35f + 0.3f * meat; v.breath = 0.3f;
                            v.boom = boom * 0.5f; v.drive = 0.35f; v.duration = 0.6f; v.attack = 0.05f; v.release = 0.45f;
                            v.calls = 2; v.gap = 0.2f; v.space = 0.3f; })));
                    break;

                case CallKind.Threat:
                    layers.Add(VoiceLayer.Of(V(VoiceModel.Voice, seed, (ref VoiceParams v) => {
                        v.pitch = pitch * (beast ? 0.9f : 0.8f); v.glideUp = 4; v.glideDown = 7; v.peakAt = 0.3f; v.size = tract;
                        v.vowel = 0.4f; v.jaw = 0.8f; v.mouth = beast ? Math.Max(0.5f, open) : open * 0.6f;
                        v.roughness = 0.4f + 0.4f * meat; v.growl = 0.2f + 0.3f * meat; v.breath = 0.3f; v.boom = beast ? 0f : boom;
                        v.drive = 0.2f + 0.3f * meat; v.duration = 1f + 0.4f * Math.Min(sz, 2f); v.attack = 0.1f; v.release = 0.45f; v.space = 0.2f; })));
                    layers.Add(VoiceLayer.Of(V(VoiceModel.Growl, seed + 1, (ref VoiceParams v) => {
                        v.pitch = Clamp(70f / sz, 18f, 70f); v.size = tract; v.mouth = open * 0.5f; v.breath = 0.45f; v.roughness = 0.6f;
                        v.jitter = 0.6f; v.pureness = 0.3f; v.glideUp = 0; v.glideDown = 3; v.duration = 1.3f; v.attack = 0.2f; v.release = 0.4f; }),
                        0.5f + 0.3f * meat, 0.1f));
                    break;

                case CallKind.Rest:
                    if (beast && g.coat > 1f && sz < 1.6f && soc < 0.5f)               // purr (solitary furry animals)
                        layers.Add(VoiceLayer.Of(V(VoiceModel.Growl, seed, (ref VoiceParams v) => {
                            v.pitch = 24f + 6f * var01; v.glideUp = 0; v.glideDown = 0; v.size = tract; v.pureness = 0.6f; v.jitter = 0.1f;
                            v.roughness = 0.1f; v.breath = 0.2f; v.mouth = 0f; v.vowel = 0.1f; v.syllables = 0.8f; v.duration = 2.5f;
                            v.attack = 0.15f; v.release = 0.15f; })));
                    else                                                               // murmur
                        layers.Add(VoiceLayer.Of(V(VoiceModel.Murmur, seed, (ref VoiceParams v) => {
                            v.pitch = pitch * 0.9f; v.glideUp = 1; v.glideDown = 2; v.size = tract; v.mouth = 0.3f; v.tube = tube * 0.5f;
                            v.pureness = 0.35f; v.breath = 0.3f; v.jitter = 0.5f; v.roughness = 0.05f; v.syllables = 3f + hue;
                            v.drive = 0f; v.duration = 1.8f; v.attack = 0.2f; v.release = 0.35f; v.space = 0.2f; })));
                    break;

                default: // Greet
                    layers.Add(VoiceLayer.Of(V(VoiceModel.Murmur, seed, (ref VoiceParams v) => {
                        v.pitch = pitch * 1.3f; v.glideUp = 3; v.glideDown = 1; v.peakAt = 0.6f; v.size = tract; v.mouth = 0.4f;
                        v.tube = tube * 0.6f; v.pureness = 0.45f; v.breath = 0.35f; v.jitter = 0.3f; v.roughness = 0f; v.syllables = 5f;
                        v.drive = 0f; v.duration = 0.45f; v.attack = 0.2f; v.release = 0.4f; v.calls = 2; v.gap = 0.08f; v.space = 0.2f; })));
                    break;
            }
            // armour rattles and venom hisses when it threatens or panics
            if (kind == CallKind.Threat || kind == CallKind.Alarm) AddDefences(layers, g, sz, tract, seed);
            return new CreatureCall(name, layers.ToArray());
        }

        static void AddDefences(System.Collections.Generic.List<VoiceLayer> layers, in VoiceGenes g, float sz, float tract, int seed)
        {
            if (g.venom + g.poison > 0.3f)
                layers.Add(VoiceLayer.Of(V(VoiceModel.Growl, seed + 5, (ref VoiceParams v) => {
                    v.pitch = 220; v.glideUp = 0; v.glideDown = 0; v.size = Math.Min(tract, 0.8f); v.mouth = 1f; v.vowel = 0.9f;
                    v.pureness = 0f; v.breath = 1f; v.roughness = 0f; v.jitter = 0.8f; v.duration = 1.1f; v.attack = 0.15f;
                    v.release = 0.4f; }), 0.55f));
            if (g.shell + g.spikes > 0.6f)
                layers.Add(VoiceLayer.Of(V(VoiceModel.Click, seed + 6, (ref VoiceParams v) => {
                    v.pitch = 22f; v.glideUp = -6; v.glideDown = 0; v.peakAt = 0.9f; v.size = Clamp(sz, 0.5f, 2.5f); v.mouth = 0.7f;
                    v.pureness = 0.5f; v.jitter = 0.4f; v.roughness = 0.3f; v.duration = 0.9f; v.attack = 0.02f; v.release = 0.2f; }), 0.45f, 0.2f));
        }

        static CreatureCall Bird(string name, CallKind kind, float sz, float meat, float soc, float hue, float show, int seed, float var01)
        {
            float p = Clamp(3000f / sz, 700f, 7000f);
            switch (kind)
            {
                case CallKind.Song:
                {
                    var song = V(VoiceModel.Chirp, seed, (ref VoiceParams v) => {
                        v.pitch = p; v.glideUp = 3 + 5 * hue; v.glideDown = 4 + 4 * (1 - hue); v.peakAt = 0.3f + 0.3f * hue;
                        v.pureness = 0.9f - 0.5f * meat; v.roughness = 0.25f * meat; v.jitter = 0.35f + 0.45f * show;
                        v.vibratoDepth = 0; v.duration = 0.05f + 0.05f * sz; v.attack = 0.15f; v.release = 0.3f;
                        v.calls = 3 + (int)(show * 8f); v.gap = 0.03f; v.repeats = 1 + (soc > 0.4f ? 1 : 0);
                        v.repeatGap = 1f; v.space = 0.35f; });
                    // showy, high-hued singers end on a trill
                    if (show > 0.45f && hue > 0.4f)
                        return new CreatureCall(name, VoiceLayer.Of(song), VoiceLayer.Of(V(VoiceModel.Chirp, seed + 2, (ref VoiceParams v) => {
                            v.pitch = p * 1.15f; v.glideUp = 0; v.glideDown = -3; v.peakAt = 0.1f; v.pureness = 0.85f;
                            v.vibratoRate = 30 + 20 * hue; v.vibratoDepth = 3f; v.duration = 0.6f + 0.4f * show; v.attack = 0.05f;
                            v.release = 0.15f; v.space = 0.35f; }), 0.8f,
                            (song.calls * (song.duration + song.gap))));
                    return new CreatureCall(name, VoiceLayer.Of(song));
                }
                case CallKind.Alarm:   // rapid, harsh chips
                    return new CreatureCall(name, VoiceLayer.Of(V(VoiceModel.Chirp, seed, (ref VoiceParams v) => {
                        v.pitch = p * 1.2f; v.glideUp = 1; v.glideDown = 7; v.peakAt = 0.2f; v.pureness = 0.5f; v.roughness = 0.3f;
                        v.jitter = 0.15f; v.duration = 0.035f; v.attack = 0.05f; v.release = 0.4f; v.calls = 6; v.gap = 0.05f;
                        v.repeats = 2; v.repeatGap = 0.25f; v.space = 0.2f; })));
                case CallKind.Threat:  // a screech
                    return new CreatureCall(name, VoiceLayer.Of(V(VoiceModel.Voice, seed, (ref VoiceParams v) => {
                        v.pitch = p * 0.45f; v.glideUp = 3; v.glideDown = 8; v.peakAt = 0.3f; v.size = 0.5f * sz; v.mouth = 0.9f;
                        v.vowel = 0.8f; v.roughness = 0.5f + 0.3f * meat; v.breath = 0.5f; v.jitter = 0.4f; v.drive = 0.3f;
                        v.duration = 0.6f; v.attack = 0.05f; v.release = 0.4f; v.space = 0.2f; })));
                case CallKind.Rest:    // a soft coo
                    return new CreatureCall(name, VoiceLayer.Of(V(VoiceModel.Chirp, seed, (ref VoiceParams v) => {
                        v.pitch = Clamp(p * 0.2f, 250f, 900f); v.glideUp = 2; v.glideDown = 3; v.peakAt = 0.35f; v.pureness = 0.85f;
                        v.jitter = 0.3f; v.breath = 0.08f; v.duration = 0.4f; v.attack = 0.3f; v.release = 0.45f; v.calls = 2 + (int)(var01 * 2f);
                        v.gap = 0.12f; v.space = 0.35f; })));
                default:               // two quick notes
                    return new CreatureCall(name, VoiceLayer.Of(V(VoiceModel.Chirp, seed, (ref VoiceParams v) => {
                        v.pitch = p * 0.9f; v.glideUp = 4; v.glideDown = 1; v.peakAt = 0.6f; v.pureness = 0.8f; v.jitter = 0.3f;
                        v.duration = 0.08f; v.attack = 0.15f; v.release = 0.3f; v.calls = 2; v.gap = 0.05f; v.callDrift = -2f; v.space = 0.2f; })));
            }
        }

        static CreatureCall Insect(string name, CallKind kind, float sz, float hue, float show, int seed, float var01)
        {
            float p = Clamp(3500f + 3000f * (1f - sz), 2500f, 7000f);
            switch (kind)
            {
                case CallKind.Song:
                case CallKind.Rest:
                {
                    bool rest = kind == CallKind.Rest;
                    return new CreatureCall(name, VoiceLayer.Of(V(VoiceModel.Chirp, seed, (ref VoiceParams v) => {
                        v.pitch = p; v.glideUp = 0; v.glideDown = 0.3f; v.pureness = 0.9f; v.jitter = 0f; v.breath = 0f;
                        v.duration = 0.015f + 0.015f * hue; v.attack = 0.2f; v.release = 0.3f; v.calls = 3 + (int)(show * 3f);
                        v.gap = 0.02f; v.repeats = rest ? 3 : 6; v.repeatGap = rest ? 1f : 0.35f + 0.3f * hue; v.space = 0.2f; })));
                }
                case CallKind.Alarm:   // a buzz
                    return new CreatureCall(name, VoiceLayer.Of(V(VoiceModel.Click, seed, (ref VoiceParams v) => {
                        v.pitch = 110f; v.glideUp = 0; v.glideDown = 0; v.size = 0.3f; v.mouth = 0.9f; v.pureness = 0.6f; v.jitter = 0.2f;
                        v.duration = 0.5f; v.attack = 0.05f; v.release = 0.2f; v.calls = 2; v.gap = 0.12f; })));
                case CallKind.Threat:  // a hiss
                    return new CreatureCall(name, VoiceLayer.Of(V(VoiceModel.Growl, seed, (ref VoiceParams v) => {
                        v.pitch = 200f; v.glideUp = 0; v.glideDown = 0; v.size = 0.35f; v.mouth = 1f; v.pureness = 0f; v.breath = 1f;
                        v.jitter = 0.8f; v.duration = 0.8f; v.attack = 0.1f; v.release = 0.3f; })));
                default:               // a couple of clicks
                    return new CreatureCall(name, VoiceLayer.Of(V(VoiceModel.Click, seed, (ref VoiceParams v) => {
                        v.pitch = 12f; v.glideUp = 0; v.glideDown = 0; v.size = 0.4f; v.mouth = 0.8f; v.pureness = 0.7f;
                        v.duration = 0.25f; v.attack = 0.02f; v.release = 0.2f; })));
            }
        }

        static CreatureCall Frog(string name, CallKind kind, float sz, in VoiceGenes g, float hue, int seed, float var01)
        {
            float gas = C01(g.gas);
            switch (kind)
            {
                case CallKind.Song:
                case CallKind.Rest:
                case CallKind.Greet:
                {
                    bool soft = kind != CallKind.Song;
                    return new CreatureCall(name, VoiceLayer.Of(V(VoiceModel.Growl, seed, (ref VoiceParams v) => {
                        v.pitch = Clamp(100f / sz - 30f * gas, 35f, 160f); v.glideUp = 2; v.glideDown = 1; v.size = 0.8f * sz;
                        v.mouth = 0.3f; v.vowel = 0.3f; v.pureness = 0.6f; v.breath = 0.1f; v.roughness = 0.2f; v.jitter = 0.2f;
                        v.boom = 0.5f * gas; v.duration = 0.1f + 0.06f * hue + 0.1f * gas; v.attack = 0.1f; v.release = 0.3f;
                        v.calls = soft ? 1 : 2; v.gap = 0.06f; v.repeats = soft ? 1 : 3 + (int)(hue * 2f); v.repeatGap = 0.6f;
                        v.space = 0.3f; })));
                }
                case CallKind.Alarm:   // an eek
                    return new CreatureCall(name, VoiceLayer.Of(V(VoiceModel.Chirp, seed, (ref VoiceParams v) => {
                        v.pitch = 1500f / sz; v.glideUp = 2; v.glideDown = 6; v.peakAt = 0.2f; v.pureness = 0.5f; v.roughness = 0.2f;
                        v.duration = 0.18f; v.attack = 0.05f; v.release = 0.4f; v.calls = 2; v.gap = 0.1f; })));
                default:               // a puffed-up deep croak
                    return new CreatureCall(name, VoiceLayer.Of(V(VoiceModel.Growl, seed, (ref VoiceParams v) => {
                        v.pitch = Clamp(55f / sz, 25f, 90f); v.glideUp = 0; v.glideDown = 2; v.size = sz; v.mouth = 0.2f;
                        v.pureness = 0.4f; v.roughness = 0.6f; v.breath = 0.3f; v.boom = 0.4f + 0.4f * gas; v.duration = 0.6f;
                        v.attack = 0.1f; v.release = 0.4f; })));
            }
        }

        static CreatureCall Swimmer(string name, CallKind kind, float sz, float meat, float hue, int seed, float var01)
        {
            switch (kind)
            {
                case CallKind.Song:    // a long low moan
                    return new CreatureCall(name, VoiceLayer.Of(V(VoiceModel.Chirp, seed, (ref VoiceParams v) => {
                        v.pitch = Clamp(260f / sz, 60f, 600f); v.glideUp = 5 + 5 * hue; v.glideDown = 4 + 3 * var01; v.peakAt = 0.5f;
                        v.pureness = 0.7f; v.vibratoRate = 3; v.vibratoDepth = 0.4f; v.duration = 2.2f; v.attack = 0.3f;
                        v.release = 0.4f; v.space = 0.9f; })));
                case CallKind.Alarm:   // a burst of clicks
                    return new CreatureCall(name, VoiceLayer.Of(V(VoiceModel.Click, seed, (ref VoiceParams v) => {
                        v.pitch = 45f; v.glideUp = -6; v.glideDown = 0; v.peakAt = 0.8f; v.size = 0.5f; v.mouth = 0.8f;
                        v.pureness = 0.7f; v.jitter = 0.2f; v.duration = 0.6f; v.attack = 0.02f; v.release = 0.2f; v.space = 0.4f; })));
                case CallKind.Threat:  // a groan
                    return new CreatureCall(name, VoiceLayer.Of(V(VoiceModel.Voice, seed, (ref VoiceParams v) => {
                        v.pitch = Clamp(120f / sz, 30f, 200f); v.glideUp = 2; v.glideDown = 5; v.size = 1.5f * sz; v.mouth = 0.3f;
                        v.roughness = 0.4f + 0.3f * meat; v.breath = 0.2f; v.duration = 1.2f; v.release = 0.4f; v.space = 0.6f; })));
                case CallKind.Rest:
                    return new CreatureCall(name, VoiceLayer.Of(V(VoiceModel.Murmur, seed, (ref VoiceParams v) => {
                        v.pitch = Clamp(140f / sz, 40f, 250f); v.size = 1.2f * sz; v.mouth = 0.2f; v.pureness = 0.5f;
                        v.syllables = 2.5f; v.duration = 2f; v.space = 0.6f; })));
                default:               // a rising whistle
                    return new CreatureCall(name, VoiceLayer.Of(V(VoiceModel.Chirp, seed, (ref VoiceParams v) => {
                        v.pitch = Clamp(2000f / sz, 600f, 5000f); v.glideUp = 7; v.glideDown = 2; v.peakAt = 0.7f; v.pureness = 0.95f;
                        v.duration = 0.35f; v.attack = 0.2f; v.release = 0.3f; v.space = 0.5f; })));
            }
        }
    }
}
