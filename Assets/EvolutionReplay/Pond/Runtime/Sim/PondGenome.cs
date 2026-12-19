using System;
using EvolutionReplay.Sim;

namespace EvolutionReplay.Pond.Sim
{
    /// <summary>A pond creature's inheritance: 10 body genes (0..1), 8 neutral marker loci (no effect; they drift like a
    /// molecular clock, so lineages that stop interbreeding drift apart even where selection is the same) and the
    /// brain's weights. Genetic distance (mating compatibility, species) uses body genes + markers, never the brain.</summary>
    public sealed class PondGenome
    {
        public const int Size = 0, Diet = 1, Tail = 2, Fins = 3, Eyes = 4, Spikes = 5, Hue = 6, Hue2 = 7, Clutch = 8, Armor = 9, Grad = 10, Showy = 11;
        public const int NG = 12, NM = 8;
        public static readonly string[] Names = { "size", "diet", "tail", "fins", "eyes", "spikes", "hue", "hue2", "clutch", "armor", "grad", "showy" };

        public readonly float[] g = new float[NG];
        public readonly float[] m = new float[NM];
        public readonly float[] w = new float[PondBrain.NW];

        public float this[int i] { get => g[i]; set => g[i] = value; }

        public PondGenome Clone()
        {
            var c = new PondGenome();
            Array.Copy(g, c.g, NG); Array.Copy(m, c.m, NM); Array.Copy(w, c.w, w.Length);
            return c;
        }

        static float Clamp01(float v) => v < 0 ? 0 : v > 1 ? 1 : v;
        static float Wrap01(float v) => v - MathF.Floor(v);

        /// <summary>Plant and meat digestion from the diet slider: specialists do best, generalists pay (each side ^1.5).</summary>
        /// <summary>The gut trade-off's curve (PondConfig.gutCurve, set by PondSim): 1 = even (a generalist gets the sum
        /// of both = 1), above 1 = generalists lose (each first step off a specialist diet costs more than it gives).</summary>
        public static float GutCurve = 1f;
        /// <summary>How complementary the colour gradient is: the head's hue to the tail's (hue + grad - 0.5 turns);
        /// 1 = opposite sides of the wheel. Shown in full by males (PondBody draws females at a quarter).</summary>
        public float ColourShow => MathF.Abs(g[Grad] - 0.5f) * 2f;
        /// <summary>A male's appeal to a female (0..1): his colour gradient's contrast and his long, flowing finnage.</summary>
        public float Appeal => 0.5f * ColourShow + 0.5f * g[Showy];
        public float PlantGain => MathF.Pow(1f - g[Diet], GutCurve);
        public float MeatGain => MathF.Pow(g[Diet], GutCurve);

        /// <summary>Genetic distance: RMS over body genes (hue wraps) and neutral markers.</summary>
        public static float Distance(PondGenome a, PondGenome b)
        {
            float s = 0;
            for (int i = 0; i < NG; i++)
            {
                float d = MathF.Abs(a.g[i] - b.g[i]);
                if (i == Hue) d = MathF.Min(d, 1 - d);
                s += d * d;
            }
            for (int i = 0; i < NM; i++) { float d = a.m[i] - b.m[i]; s += d * d; }
            return MathF.Sqrt(s / (NG + NM));
        }

        /// <summary>A pair's chance of a viable clutch from their genetic distance: full up to 70% of the cap, fading to 0 at it.</summary>
        public static float Fertility(float dist, float cap) => dist < 0.7f * cap ? 1f : MathF.Max(0, (cap - dist) / (0.3f * cap));

        /// <summary>How alike two creatures look (0..1) from their colours only: what one creature can see of another.</summary>
        public static float LookAlike(PondGenome a, PondGenome b)
        {
            float dh = MathF.Abs(a.g[Hue] - b.g[Hue]); dh = MathF.Min(dh, 1 - dh);
            float d2 = MathF.Abs(a.g[Hue2] - b.g[Hue2]);
            return Clamp01(1f - 3.5f * dh - 1.2f * d2);
        }

        /// <summary>A child from two parents: body genes and markers uniformly per locus, the brain per hidden neuron
        /// (each neuron keeps its whole wiring from one parent), then mutation.</summary>
        public static PondGenome Cross(PondGenome a, PondGenome b, SimRng rng, PondConfig cfg)
        {
            var c = new PondGenome();
            for (int i = 0; i < NG; i++) c.g[i] = rng.Random() < 0.5 ? a.g[i] : b.g[i];
            for (int i = 0; i < NM; i++) c.m[i] = rng.Random() < 0.5 ? a.m[i] : b.m[i];
            for (int h = 0; h < PondBrain.NH; h++)
            {
                var src = rng.Random() < 0.5 ? a : b;
                for (int q = 0; q < PondBrain.NI; q++) c.w[PondBrain.WIn(q, h)] = src.w[PondBrain.WIn(q, h)];
                for (int o = 0; o < PondBrain.NO; o++) c.w[PondBrain.WOut(h, o)] = src.w[PondBrain.WOut(h, o)];
            }
            var bb = rng.Random() < 0.5 ? a : b;           // output biases travel together
            for (int o = 0; o < PondBrain.NO; o++) c.w[PondBrain.WOut(PondBrain.NH, o)] = bb.w[PondBrain.WOut(PondBrain.NH, o)];
            c.Mutate(rng, cfg);
            return c;
        }

        /// <summary>The fixed part genes that PondConfig.presetParts switches off.</summary>
        public static bool IsPart(int i) => i == Tail || i == Fins || i == Eyes || i == Spikes || i == Armor;

        /// <summary>With PondConfig.presetParts off, zeroes the fixed part genes (a bare body).</summary>
        public void StripParts(PondConfig cfg)
        {
            if (cfg.presetParts != 0) return;
            g[Tail] = g[Fins] = g[Eyes] = g[Spikes] = g[Armor] = 0f;
        }

        public void Mutate(SimRng rng, PondConfig cfg)
        {
            for (int i = 0; i < NG; i++)
            {
                if (cfg.presetParts == 0 && IsPart(i)) { g[i] = 0f; continue; }
                float v = g[i] + (float)rng.Normal(0, cfg.geneSigma);
                if (cfg.geneJump > 0f && rng.Random() < cfg.geneJump) v += (float)rng.Normal(0, cfg.geneJumpSigma);
                g[i] = i == Hue ? Wrap01(v) : Clamp01(v);
            }
            for (int i = 0; i < NM; i++) m[i] += (float)rng.Normal(0, cfg.markerSigma);
            for (int i = 0; i < w.Length; i++)
                if (rng.Random() < cfg.brainRate) w[i] = Math.Clamp(w[i] + (float)rng.Normal(0, cfg.brainSigma), -4f, 4f);
        }

        /// <summary>A founder: the given body, markers near zero, and the preseeded "go to food" brain.</summary>
        public static PondGenome Founder(SimRng rng, float size, float diet, float tail, float fins, float eyes, float spikes,
                                         float hue, float hue2, float clutch, float jitter = 0.03f, float armor = 0f)
        {
            var c = new PondGenome();
            float J(float v) => Clamp01(v + (float)rng.Normal(0, jitter));
            c.g[Size] = J(size); c.g[Diet] = Clamp01(diet); c.g[Tail] = J(tail); c.g[Fins] = J(fins); c.g[Eyes] = J(eyes);
            c.g[Spikes] = J(spikes); c.g[Hue] = Wrap01(hue + (float)rng.Normal(0, 0.01)); c.g[Hue2] = J(hue2); c.g[Clutch] = J(clutch); c.g[Armor] = J(armor);
            c.g[Grad] = Clamp01(0.5f + (float)rng.Normal(0, 0.12)); c.g[Showy] = Clamp01(0.1f + (float)rng.Normal(0, 0.05));
            for (int i = 0; i < NM; i++) c.m[i] = (float)rng.Normal(0, 0.01);
            PondBrain.Preseed(c.w, c.g[Diet], rng);
            return c;
        }
    }

    /// <summary>The creature's brain: NI inputs -> NH tanh -> NO tanh, run on inherited weights only (no learning in
    /// this stage). Input 0 is a constant 1 (the hidden biases); the outputs have their own biases (row NH).</summary>
    public static class PondBrain
    {
        public const int NI = 27, NH = 12, NO = 5;
        public const int NW = NI * NH + (NH + 1) * NO;

        // inputs
        public const int IBias = 0, ILeafX = 1, ILeafY = 2, ILeafZ = 3, ILeafNear = 4, ILeafRet = 5, ILeafCa = 6,
                         IMeatX = 7, IMeatY = 8, IMeatZ = 9, IMeatNear = 10,
                         IOtherX = 11, IOtherY = 12, IOtherZ = 13, IOtherSize = 14, IOtherLook = 15,
                         IMateX = 16, IMateY = 17, IMateZ = 18,
                         IEnergy = 19, IRet = 20, ICa = 21, ICr = 22, IDepth = 23, ILight = 24, INoise = 25, IHurt = 26;
        // outputs
        public const int OYaw = 0, OPitch = 1, OThrust = 2, OBite = 3, OMate = 4;

        public static readonly string[] InputNames = {
            "bias", "leaf x", "leaf y", "leaf z", "leaf near", "leaf carotene", "leaf chalk",
            "meat x", "meat y", "meat z", "meat near",
            "other x", "other y", "other z", "other size", "other alike",
            "mate x", "mate y", "mate z",
            "energy", "retinol", "calcium", "creatine", "depth", "light", "noise", "hurt" };
        public static readonly string[] OutputNames = { "yaw", "pitch", "thrust", "bite", "mate" };

        public static int WIn(int input, int hidden) => input * NH + hidden;
        public static int WOut(int hidden, int output) => NI * NH + hidden * NO + output;   // hidden NH = output bias

        public static void Forward(float[] w, float[] inp, float[] hid, float[] outv)
        {
            for (int h = 0; h < NH; h++)
            {
                float s = 0;
                for (int q = 0; q < NI; q++) s += w[q * NH + h] * inp[q];
                hid[h] = MathF.Tanh(s);
            }
            int ob = NI * NH;
            for (int o = 0; o < NO; o++)
            {
                float s = w[ob + NH * NO + o];
                for (int h = 0; h < NH; h++) s += w[ob + h * NO + o] * hid[h];
                outv[o] = MathF.Tanh(s);
            }
        }

        /// <summary>The founders' starting brain: basic instincts, everything else small noise for evolution to use.
        /// The diet slider sets how strongly food cues steer: plants by (1 - diet), meat (carcasses, eggs, smaller
        /// strangers) by diet. Hidden units:
        /// 0 food left/right -> yaw, 1 food up/down -> pitch, 2 food behind -> turn round, 3 food near -> slow + bite,
        /// 4 noise -> wander, 5/6 mate left-right / up-down -> steer, 7 well fed -> mate, 8 prey left/right (hunters),
        /// 9 prey up/down, 10 prey close in front -> bite (hunters), 11 free.</summary>
        public static void Preseed(float[] w, float diet, SimRng rng)
        {
            for (int i = 0; i < w.Length; i++) w[i] = (float)rng.Uniform(-0.05, 0.05);
            float pw = Math.Clamp(1.6f * (1 - diet), 0, 1), mw = Math.Clamp(1.6f * diet, 0, 1);
            float hw = Math.Clamp(diet, 0, 1);                                // the urge to chase others: as much as the gut can use them
            void In(int q, int h, float v) => w[WIn(q, h)] = v;
            void Out(int h, int o, float v) => w[WOut(h, o)] = v;
            // 0: steer left/right to food
            In(ILeafX, 0, 2.5f * pw); In(IMeatX, 0, 2.5f * mw); Out(0, OYaw, 2.2f);
            // 1: steer up/down to food
            In(ILeafY, 1, 2.5f * pw); In(IMeatY, 1, 2.5f * mw); Out(1, OPitch, 2.2f);
            // 2: food behind: turn round (z < 0 is behind)
            In(ILeafZ, 2, -3f * pw); In(IMeatZ, 2, -3f * mw); Out(2, OYaw, 1.6f);
            // 3: food close: ease off and bite
            In(ILeafNear, 3, 2.5f * pw); In(IMeatNear, 3, 2.5f * mw); In(IBias, 3, -0.5f); Out(3, OThrust, -0.7f); Out(3, OBite, 2.4f);
            // 4: wander
            In(INoise, 4, 1.5f); Out(4, OYaw, 0.9f); Out(4, OPitch, 0.35f);
            // 5, 6: steer to a ready look-alike
            In(IMateX, 5, 2.5f); Out(5, OYaw, 1.6f);
            In(IMateY, 6, 2.5f); Out(6, OPitch, 1.6f);
            // 7: well fed: want to mate
            In(IEnergy, 7, 3f); In(IBias, 7, -1.5f); Out(7, OMate, 2.2f);
            // 8: hunters steer at other creatures (the bite rule decides whether it can be eaten)
            In(IOtherX, 8, 2.5f * hw); Out(8, OYaw, 1.8f * hw);
            In(IOtherY, 9, 2.5f * hw); Out(9, OPitch, 1.8f * hw);
            // 10: hunters bite what's close in front
            In(IOtherZ, 10, 3f * hw); In(IBias, 10, -0.6f * hw); Out(10, OBite, 2.2f * hw);
            // 11: free (no built-in night rest: a day rhythm is left for evolution to find, if it pays)
            // output biases: cruise forward, day and night; don't bite or mate by default
            Out(NH, OThrust, 0.8f); Out(NH, OBite, -0.4f); Out(NH, OMate, -0.6f);
        }
    }
}
