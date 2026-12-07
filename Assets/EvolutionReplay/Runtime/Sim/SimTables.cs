// The sim's tables: genes, body parts, gene ranges, plant genomes, labels (from sim.py / planet.py).
using System;
using System.Collections.Generic;
using System.Linq;

namespace EvolutionReplay.Sim
{
    public static class SimTables
    {
        // New genes go on the end so the old indices (and colour at 12..14) stay put.
        public static readonly string[] GENES = new[] { "size", "legs", "leg_len", "eyes", "eye_size", "eye_side", "mouth", "diet",
            "leaf", "wings", "horns", "fat", "r", "g", "b",
            "shell", "spikes", "fins", "antennae", "trunk", "claws", "glow", "camo",
            "tail", "gas_sac", "dig_claws", "venom", "tentacles",
            "eye_stalks", "heat_pits", "ears", "jump_legs", "filter", "poison_skin", "ink", "frill", "brood", "roots",
            "coat",
            // body layout (-1..1, 0 = the old fixed layout): where the legs stand, neck and tail length, the back's
            // curve, how long and slim the body is, front- or hind-heavy. Only body_len matters to the sim (SimKernel);
            // the rest shape the body and, through the posture solve, how it stands (CreatureLayout).
            "leg_spread", "leg_bias", "neck_len", "tail_len", "back_arch", "body_len", "girth_bias",
            // how likely a breeding animal is to lay a clutch in a nest instead of bearing live young (SimKernel: nests)
            "nest",
            // body depth (-1..1): a broad, low, round trunk .. a slim, tall (deep-chested) one. Looks only (CreatureLayout)
            "body_depth",
            // learning within a life (SimKernel: learning; SimRun.Imitation), 0..1: how fast it learns from its own meals,
            // how much it copies adults, how long its youth of copying lasts, and whom it copies (0 its parent .. 1 the best
            // forager near it). Only the lived brain learns; none of it is inherited.
            "learn", "social", "window", "model" }.Concat(LimbChains.Names()).Concat(new[] {
            // the mating signal (SimKernel.FindMate): a glow of hue sig_hue at brightness sig_amp (costs upkeep, so only a
            // fit animal can afford to shine), and what its owner looks for in a mate: a hue (pref_hue) and how fussy it is
            // (pref_width: the mismatch at which a mate is ~60% as welcome; founders start picky, 0.1, so the founding kinds rarely cross). Mating chance falls off smoothly with mismatch.
            "sig_hue", "sig_amp", "pref_hue", "pref_width",
            // mate choice by body plan (SimKernel.ShapeMatch): like prefers like, and shape_width is how much unlikeness it
            // puts up with (the body-plan distance at which a mate is ~60% as welcome; wide = indifferent). Its own gene,
            // so selection sets it: where crosses between body plans do badly, the fussy leave more young and the plans
            // stop blending.
            "shape_width",
            // a carrion gut (0..1): more from a carcass (CARRION_GAIN) and rotten meat tolerated, but less from the bites of
            // live prey (CARRION_HUNT). The hunter / scavenger trade-off (SimKernel: eat, attack)
            "carrion",
            // hoarding (0..1): a fed animal eating fruit carries this share of what it takes home (its site: where it nests,
            // or its kind's home) and leaves it in a store there that its look-alikes eat from when hungry (SimKernel: stores)
            "hoard" }).ToArray();
        public static readonly Dictionary<string, int> G = Index(GENES);
        public const int NG = 185;
        public const int G_SIG_HUE = LimbChains.END, G_SIG_AMP = G_SIG_HUE + 1, G_PREF_HUE = G_SIG_HUE + 2, G_PREF_W = G_SIG_HUE + 3,
                         G_SHAPE_W = G_SIG_HUE + 4, G_CARRION = G_SIG_HUE + 5, G_HOARD = G_SIG_HUE + 6;
        // the genes the body plan is read from (SimKernel.ShapeMatch); fixed indices for Burst, checked below
        public const int G_SIZE = 0, G_LEGS = 1, G_LEG_LEN = 2, G_WINGS = 9, G_NECK_LEN = 41, G_BODY_DEPTH = 47;
        // Limb genes the chains replaced (LimbChains): no longer inherited or mutated. SimKernel.Derived writes into them
        // what the chains add up to in the old terms (leg count, leg length, "claws", "trunk"...), so names, labels and
        // the journal keep working. tail_len (layout) is one too.
        public static readonly string[] MIRRORS = { "legs", "leg_len", "horns", "antennae", "trunk", "claws", "tail", "dig_claws",
            "tentacles", "jump_legs", "tail_len" };
        public const int G_BODY_LEN = 44;
        static Dictionary<string, int> Index(string[] a) { var d = new Dictionary<string, int>(); for (int i = 0; i < a.Length; i++) d[a[i]] = i; return d; }

        // Appendage parts: the gene value is the part's size. upkeep per tick = upkeep_k * size^1.25, mass = mass_k * size
        public static readonly (string name, double mass, double upkeep)[] PARTS = {
            ("leaf", 0.30, 0.004), ("wings", 0.35, 0.007), ("horns", 0.40, 0.004), ("shell", 0.70, 0.003),
            ("spikes", 0.15, 0.004), ("fins", 0.20, 0.004), ("antennae", 0.05, 0.003), ("trunk", 0.10, 0.003),
            ("claws", 0.25, 0.004), ("glow", 0.02, 0.003), ("camo", 0.02, 0.003), ("tail", 0.15, 0.003),
            ("gas_sac", 0.05, 0.003), ("dig_claws", 0.20, 0.004), ("venom", 0.05, 0.004), ("tentacles", 0.20, 0.006),
            ("eye_stalks", 0.05, 0.003), ("heat_pits", 0.02, 0.003), ("ears", 0.05, 0.003), ("jump_legs", 0.25, 0.004),
            ("filter", 0.10, 0.003), ("poison_skin", 0.02, 0.004), ("ink", 0.05, 0.003), ("frill", 0.03, 0.001),
            ("brood", 0.15, 0.003), ("roots", 0.10, 0.003) };

        public static readonly double[] LO = new double[NG], HI = new double[NG], START = new double[NG];
        public static readonly long[] IS_PART = new long[NG], IS_COLOUR = new long[NG], IS_MIRROR = new long[NG], IS_CHAIN = new long[NG];

        static SimTables()
        {
            for (int i = 0; i < NG; i++) { LO[i] = 0; HI[i] = 3.0; START[i] = 0; }
            foreach (var (n, lo, hi, st) in new[] { ("size", 0.5, 3.0, 1.0), ("legs", 0.0, 8.0, 4.0), ("leg_len", 0.2, 2.0, 1.0),
                ("eyes", 0.0, 4.0, 2.0), ("eye_size", 0.2, 2.0, 1.0), ("eye_side", 0.0, 1.0, 0.5), ("mouth", 0.2, 2.0, 1.0),
                ("diet", 0.0, 1.0, 0.0), ("fat", 0.0, 3.0, 0.3), ("r", 0.0, 1.0, 0.6), ("g", 0.0, 1.0, 0.5), ("b", 0.0, 1.0, 0.3),
                ("coat", 0.0, 2.5, 0.3),
                ("leg_spread", -1.0, 1.0, 0.0), ("leg_bias", -1.0, 1.0, 0.0), ("neck_len", -1.0, 1.0, 0.0), ("tail_len", -1.0, 1.0, 0.0),
                ("back_arch", -1.0, 1.0, 0.0), ("body_len", -1.0, 1.0, 0.0), ("girth_bias", -1.0, 1.0, 0.0),
                ("nest", 0.0, 1.0, 0.15), ("body_depth", -1.0, 1.0, 0.0),
                ("learn", 0.0, 1.0, 0.2), ("social", 0.0, 1.0, 0.05), ("window", 0.0, 1.0, 0.3), ("model", 0.0, 1.0, 0.5) })
            { LO[G[n]] = lo; HI[G[n]] = hi; START[G[n]] = st; }
            if (G["body_len"] != G_BODY_LEN) throw new InvalidOperationException("SimTables: body_len index moved");
            if (GENES.Length != NG || G["c0_n"] != LimbChains.BASE || G["sig_hue"] != G_SIG_HUE || G["shape_width"] != G_SHAPE_W || G["carrion"] != G_CARRION || G["hoard"] != G_HOARD) throw new InvalidOperationException("SimTables: gene count or chain block moved");
            if (G["size"] != G_SIZE || G["legs"] != G_LEGS || G["leg_len"] != G_LEG_LEN || G["wings"] != G_WINGS || G["neck_len"] != G_NECK_LEN
                || G["body_depth"] != G_BODY_DEPTH) throw new InvalidOperationException("SimTables: body plan genes moved");
            for (int q = LimbChains.BASE; q < LimbChains.END; q++) { IS_CHAIN[q] = 1; LimbChains.Range(q - LimbChains.BASE, out LO[q], out HI[q]); }
            foreach (var (n, lo, hi, st) in new[] { ("sig_hue", 0.0, 1.0, 0.5), ("sig_amp", 0.0, 1.0, 0.3), ("pref_hue", 0.0, 1.0, 0.5), ("pref_width", 0.05, 0.5, 0.1),
                                                     ("shape_width", 0.4, 8.0, 2.0), ("carrion", 0.0, 1.0, 0.0), ("hoard", 0.0, 1.0, 0.05) })
            { LO[G[n]] = lo; HI[G[n]] = hi; START[G[n]] = st; }
            foreach (var n in MIRRORS) IS_MIRROR[G[n]] = 1;
            foreach (var p in PARTS) IS_PART[G[p.name]] = 1;
            IS_COLOUR[G["r"]] = 1; IS_COLOUR[G["g"]] = 1; IS_COLOUR[G["b"]] = 1;
        }

        // Every part can evolve from the start (there used to be a schedule releasing them one by one up to tick 21,000).
        // The mechanism stays: SimConfig.unlock = "name:tick,..." still locks parts until a tick.
        public const string DefaultUnlock = "";

        // ---------------------------------------------------------------- plants
        public static readonly string[] PLANT_KINDS = { "bush", "tree", "island", "kelp", "thorn", "nut" };
        public const int K_BUSH = 0, K_TREE = 1, K_ISLAND = 2, K_KELP = 3, K_THORN = 4, K_NUT = 5;
        public static readonly string[] PG_NAMES = { "height", "thorns", "sugar", "cold", "wind", "runners", "leaf_hue", "fruit_hue", "wetroot", "broadleaf", "succulent", "toxin" };
        public const int PG_H = 0, PG_TH = 1, PG_SU = 2, PG_CO = 3, PG_WI = 4, PG_RU = 5, PG_LH = 6, PG_FH = 7, PG_WR = 8, PG_BL = 9, PG_SC = 10, PG_TX = 11, NPG = 12;
        // toxin (SimKernel.toxOn): poisons whoever eats the fruit; costs the plant fruit (PlantCosts). Toxic founders wear
        // the warning hue TOX_HUE (violet: no plant starts near it); after that hue and toxin evolve apart.
        public const double TOX_HUE = 0.6;
        public static readonly double[] PG_LO = { 0.3, 0, 0.2, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        public static readonly double[] PG_HI = { 3.5, 1, 2.0, 1, 1, 1, 1, 1, 1, 1, 1, 1 };
        public static readonly double[] PG_SD = { 0.15, 0.07, 0.09, 0.07, 0.07, 0.07, 0.035, 0.035, 0.07, 0.07, 0.07, 0.07 };
        public const double PG_MUT = 0.35;
        // each kind's starting genes, [kind][gene]       bush  tree  island kelp  thorn nut
        public static readonly double[,] PG_DEF = Transpose(new double[,] {
            { 0.6, 2.0, 0.6, 0.6, 0.7, 1.0 },             // height
            { 0.05, 0.0, 0.0, 0.0, 1.0, 0.0 },            // thorns
            { 1.0, 1.0, 1.3, 0.8, 1.1, 0.8 },             // sugar
            { 0.15, 0.1, 0.0, 0.1, 0.0, 0.2 },            // cold
            { 0.3, 0.2, 0.2, 0.4, 0.3, 0.1 },             // wind
            { 0.3, 0.1, 0.4, 0.6, 0.3, 0.1 },             // runners
            { 0.31, 0.33, 0.30, 0.38, 0.24, 0.27 },       // leaf hue
            { 0.97, 0.08, 0.90, 0.15, 0.78, 0.07 },       // fruit hue
            { 0.1, 0.05, 0.2, 0.0, 0.0, 0.05 },           // wetroot
            { 0.15, 0.25, 0.3, 0.2, 0.0, 0.15 },          // broadleaf
            { 0.05, 0.0, 0.0, 0.0, 0.7, 0.05 },           // succulent
            { 0.0, 0.0, 0.0, 0.0, 0.0, 0.0 } });          // toxin (toxic founders: SimRun, SimConfig.toxinShare)
        public static readonly double[] KIND_FERT = { 1.0, 2.0, 2.0, 1.5, 1.3, 1.8 };
        public static readonly string[] MODE_NAMES = { "wind", "animal", "runner", "river", "start" };
        public const int M_WIND = 0, M_ANIMAL = 1, M_RUNNER = 2, M_RIVER = 3;

        static double[,] Transpose(double[,] a)
        {
            var t = new double[a.GetLength(1), a.GetLength(0)];
            for (int i = 0; i < a.GetLength(0); i++) for (int j = 0; j < a.GetLength(1); j++) t[j, i] = a[i, j];
            return t;
        }

        /// <summary>Fruit production (mul) and energy per bite (val), relative to the kind's starting genes.</summary>
        public static void PlantCosts(double[] g, int go, int kind, out double mul, out double val)
        {
            double D(int k) => PG_DEF[kind, k];
            double Gv(int k) => g[go + k];
            mul = (1 + 0.25 * D(PG_H)) / (1 + 0.25 * Gv(PG_H))
                  * (1 - 0.25 * Gv(PG_TH)) / (1 - 0.25 * D(PG_TH))
                  * (0.75 + 0.25 * D(PG_SU)) / (0.75 + 0.25 * Gv(PG_SU))
                  * (1 - 0.2 * Gv(PG_WI)) / (1 - 0.2 * D(PG_WI))
                  * (1 - 0.15 * Gv(PG_RU)) / (1 - 0.15 * D(PG_RU))
                  * (1 - 0.35 * Gv(PG_SC)) / (1 - 0.35 * D(PG_SC))
                  * (1 - 0.1 * Gv(PG_BL)) / (1 - 0.1 * D(PG_BL))
                  * (1 - 0.1 * Gv(PG_WR)) / (1 - 0.1 * D(PG_WR))
                  * (1 - 0.15 * Gv(PG_TX));                              // toxin is never in a kind's start genes
            val = (0.7 + 0.3 * Gv(PG_SU)) / (0.7 + 0.3 * D(PG_SU));
        }

        // ---------------------------------------------------------------- climate constants (planet.py)
        public static readonly double[] WEATHER_DIRS = NormRows(new[] { 0.62, 0.55, 0.56, -0.3, 0.9, 0.3, 0.85, -0.2, -0.48, -0.6, -0.5, 0.62, 0.2, -0.75, 0.63, 0.7, 0.68, -0.2 });
        public static readonly double[] WEATHER_FREQ = { 3.0, 4.5, 2.2, 3.4, 5.0, 2.7 };
        public static readonly double[] WEATHER_SPEED = Speeds();
        static double[] NormRows(double[] a)
        {
            for (int k = 0; k < a.Length; k += 3) { double l = Math.Sqrt(a[k] * a[k] + a[k + 1] * a[k + 1] + a[k + 2] * a[k + 2]); a[k] /= l; a[k + 1] /= l; a[k + 2] /= l; }
            return a;
        }
        static double[] Speeds()
        {
            double[] s = { 0.9, -0.7, 0.5, 0.8, -1.1, 0.6 };
            for (int k = 0; k < 6; k++) s[k] *= 2 * Math.PI / (SimPlanet.DAY * 4);
            return s;
        }

        // ---------------------------------------------------------------- labels
        public static readonly string[] KINDS = { "legless", "leafy", "flyer", "horned", "meat-eater", "blind",
            "shelled", "spiky", "finned", "antennaed", "giant", "trunked", "clawed", "glowing", "camouflaged",
            "tailed", "floater", "digger", "venomous", "tentacled",
            "stalk-eyed", "heat-sensing", "big-eared", "jumper", "filter-feeder", "poisonous", "inker", "frilled",
            "brooder", "rooted", "nester" };

        /// <summary>Human labels used for the census and events. g: genes array, o: offset of the animal's row.</summary>
        public static List<string> KindOf(Func<string, double> g)
        {
            var k = new List<string>();
            if (g("legs") < 0.5) k.Add("legless");
            if (g("leaf") > 0.7) k.Add("leafy");
            if (g("wings") > 0.7) k.Add("flyer");
            if (g("horns") > 0.7) k.Add("horned");
            if (g("diet") > 0.6) k.Add("meat-eater");
            if (g("eyes") < 0.5) k.Add("blind");
            foreach (var (gene, label) in new[] { ("shell", "shelled"), ("spikes", "spiky"), ("fins", "finned"), ("antennae", "antennaed") })
                if (g(gene) > 0.7) k.Add(label);
            if (g("size") > 1.6) k.Add("giant");
            foreach (var (gene, label) in new[] { ("trunk", "trunked"), ("claws", "clawed"), ("glow", "glowing"), ("camo", "camouflaged"),
                ("tail", "tailed"), ("gas_sac", "floater"), ("dig_claws", "digger"), ("venom", "venomous"), ("tentacles", "tentacled"),
                ("eye_stalks", "stalk-eyed"), ("heat_pits", "heat-sensing"), ("ears", "big-eared"), ("jump_legs", "jumper"),
                ("filter", "filter-feeder"), ("poison_skin", "poisonous"), ("ink", "inker"), ("frill", "frilled"),
                ("brood", "brooder"), ("roots", "rooted") })
                if (g(gene) > 0.7) k.Add(label);
            if (g("nest") > 0.5) k.Add("nester");
            return k;
        }
    }
}
