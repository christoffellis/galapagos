// Limbs as chains: a body carries up to MAXC limb chains, each a run of segments (no branching) ending in one tip.
// Chain k is a block of PER genes from BASE + k * PER:
//   n      segments, 0..MAXS (rounded; 0 = no chain)
//   u      where it sits along the spine: 0 rump .. 1 head
//   th     where it sits around the body: 0 belly .. 1 back
//   pair   above 0.5: a left/right pair, else one on the midline
//   len[s], rad[s]   each segment's length and radius (s < n; the rest are 0)
//   grip, pierce, blunt, sense, traction   the tip, 0..1 each
// Slots are homologous (slot k of one animal matches slot k of another: no reordering), so crossover takes whole
// chains, and species medians and the species clustering compare like with like.
//
// What a chain is for comes from its geometry, never from a label (Role): a short chain (about 2 segments) on the
// belly that reaches the ground is a leg, a long one (about 5) at the rump a tail, one at the head a horn, antenna or
// trunk, anything else an arm.
//
// Energy vs strength: volume (r^2 x length) is mass and upkeep, which pushes limbs thin. Strength goes with r^2 of the
// weakest segment and has to carry the load: legs must hold up the body (Support), so twigs can't be legs, and a
// weapon is only as good as the weaker of its tip and the limb holding it (Weapon).
using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;

namespace EvolutionReplay.Sim
{
    public static unsafe class LimbChains
    {
        public const int BASE = 52, MAXC = 6, MAXS = 6, PER = 21, END = BASE + MAXC * PER;
        public const int N = 0, U = 1, TH = 2, PAIR = 3, LEN = 4, RAD = 10, GRIP = 16, PIERCE = 17, BLUNT = 18, SENSE = 19, TRACT = 20;
        public static readonly string[] TIPS = { "grip", "pierce", "blunt", "sense", "traction" };
        public const double LEN_MAX = 1.5, RAD_MAX = 0.4, RAD_LOSE = 0.02;

        // mass and upkeep per unit of volume (r^2 x length, no pi); per unit of tip value (at the reference tip radius)
        public const double RHO = 6.0, K_UP = 0.2, TIP_MASS = 0.08, TIP_UP = 0.002, R_REF = 0.12;
        // legs: total leg strength (sum of each leg's weakest r^2) must be K_SUP x body mass to carry it
        public const double K_SUP = 0.025;
        // weapons: tip power per unit of (pierce + 0.8 blunt) x tip radius; limb power per unit of r^2 / length
        public const double C_TIP = 5.0, C_LIMB = 25.0;

        public static int Off(int k) => BASE + k * PER;

        public static IEnumerable<string> Names()
        {
            for (int k = 0; k < MAXC; k++)
            {
                yield return $"c{k}_n"; yield return $"c{k}_u"; yield return $"c{k}_th"; yield return $"c{k}_pair";
                for (int s = 0; s < MAXS; s++) yield return $"c{k}_len{s}";
                for (int s = 0; s < MAXS; s++) yield return $"c{k}_rad{s}";
                foreach (var t in TIPS) yield return $"c{k}_{t}";
            }
        }

        /// <summary>The range of the chain gene at offset q from BASE.</summary>
        public static void Range(int q, out double lo, out double hi)
        {
            int f = q % PER;
            lo = 0; hi = 1;
            if (f == N) hi = MAXS;
            else if (f >= LEN && f < RAD) hi = LEN_MAX;
            else if (f >= RAD && f < GRIP) hi = RAD_MAX;
        }

        public struct Geom
        {
            public int n; public double u, th, mult;
            public double L, V, S, r0, rt, taper;
            public double grip, pierce, blunt, sense, tract, tipSum, fork;
            public double legW, tailW, headW, armW;
            public bool Present => n > 0;
        }

        static double Sat(double x) => math.saturate(x);

        /// <summary>Chain at c (pointer to its block of PER genes) on a body of this size.</summary>
        public static Geom Measure(double* c, double size)
        {
            var g = new Geom();
            g.n = (int)math.clamp(math.floor(c[N] + 0.5), 0, MAXS);
            if (g.n == 0) return g;
            g.u = c[U]; g.th = c[TH]; g.mult = c[PAIR] > 0.5 ? 2.0 : 1.0;
            g.S = double.MaxValue;
            for (int s = 0; s < g.n; s++)
            {
                double l = math.max(0.0, c[LEN + s]), r = math.max(0.0, c[RAD + s]);
                g.L += l; g.V += r * r * l; g.S = math.min(g.S, r * r);
            }
            g.r0 = c[RAD]; g.rt = c[RAD + g.n - 1];
            g.taper = g.r0 > 1e-6 ? g.rt / g.r0 : 1.0;
            g.grip = c[GRIP]; g.pierce = c[PIERCE]; g.blunt = c[BLUNT]; g.sense = c[SENSE]; g.tract = c[TRACT];
            g.tipSum = g.grip + g.pierce + g.blunt + g.sense + g.tract;
            g.fork = Sat((g.grip - 0.2) / 0.4);                 // a gripping tip forks; thick and forked = a pincer
            // roles (weights, adding up to 1)
            g.legW = Sat((0.4 - g.th) / 0.2) * Sat(g.L / (0.35 * size)) * Sat((4.5 - g.n) / 1.5);
            g.tailW = (1.0 - g.legW) * Sat((g.n - 3.0) / 1.5) * Sat((0.3 - g.u) / 0.15);
            g.headW = (1.0 - g.legW) * (1.0 - g.tailW) * Sat((g.u - 0.8) / 0.1);
            g.armW = math.max(0.0, 1.0 - g.legW - g.tailW - g.headW);
            return g;
        }

        /// <summary>Managed: chain k of a genome given by gene name (the viewer's genomes are in a run's gene order).</summary>
        public static Geom Measure(Func<string, float> gene, int k, double size, double[] scratch)
        {
            for (int f = 0; f < PER; f++) scratch[f] = gene(NameOf(k, f));
            fixed (double* p = scratch) return Measure(p, size);
        }

        static string[] names;
        public static string NameOf(int k, int f)
        {
            if (names == null) { var l = new List<string>(Names()); names = l.ToArray(); }
            return names[k * PER + f];
        }

        /// <summary>The tip's size relative to the reference tip radius, squared (a bigger tip costs and weighs more).</summary>
        public static double TipScale(in Geom g) => (g.rt / R_REF) * (g.rt / R_REF);

        /// <summary>Mass of the chain (both sides of a pair).</summary>
        public static double Mass(in Geom g) => g.n == 0 ? 0 : g.mult * (RHO * g.V + TIP_MASS * (g.grip + g.pierce + g.blunt) * TipScale(g));
        /// <summary>Upkeep a tick (both sides): volume, plus every tip value, by tip size.</summary>
        public static double Upkeep(in Geom g) => g.n == 0 ? 0 : g.mult * (K_UP * g.V + TIP_UP * g.tipSum * TipScale(g));

        /// <summary>One limb's striking power: the weaker of what its tip can do and what the limb can carry (a long limb
        /// is a long lever: it needs more strength).</summary>
        public static double Weapon(in Geom g)
        {
            if (g.n == 0) return 0;
            double tip = (g.pierce + 0.8 * g.blunt) * g.rt * C_TIP;
            double limb = g.S * C_LIMB / math.max(0.5, g.L);
            return math.min(tip, limb);
        }

        /// <summary>How well a gripping limb holds (0.. ~1 per pincer): grip x the weaker of tip size and limb strength.</summary>
        public static double Grip(in Geom g)
        {
            if (g.n == 0) return 0;
            return g.grip * math.min(g.rt / R_REF, g.S / (R_REF * R_REF) / math.max(0.5, g.L));
        }

        /// <summary>All chains summed up in the old terms (SimKernel.Derived writes these into the mirror genes and stats).</summary>
        public struct Folded
        {
            public double cMass, cUp, feet, legL, legS, legT, atk, pierceW, bluntW;
            public double hornsE, clawsE, senseE, trunkE, tailE, tailL, tentE, digE, manip, hold, frontReach;
            public double legLen, tract, jumpE;
        }

        /// <summary>The chains of the genome at g (a whole row of NG genes) on a body of this size, summed up: the same maths as
        /// the top of SimKernel.Derived, for genomes edited outside the sim (the creator's preview). Derived keeps its own
        /// inline copy on purpose: the step jobs run in Burst's fast float mode, where calling this instead changes how the
        /// sums are compiled and runs stop being byte-identical. Change both together.</summary>
        public static Folded Fold(double* g, double size)
        {
            var f = new Folded();
            for (int k = 0; k < MAXC; k++)
            {
                var c = Measure(g + Off(k), size);
                if (!c.Present) continue;
                double m = c.mult;
                f.cMass += Mass(c); f.cUp += Upkeep(c);
                f.feet += c.legW * m; f.legL += c.legW * m * c.L; f.legS += c.legW * m * c.S; f.legT += c.legW * m * c.tract;
                double w = Weapon(c) * (1.0 - 0.7 * c.legW);       // legs kick, but weakly
                if (w > 0.0)
                {
                    double tp = c.pierce + 0.8 * c.blunt;
                    f.atk += m * w; f.pierceW += m * w * c.pierce / tp; f.bluntW += m * w * 0.8 * c.blunt / tp;
                }
                f.hornsE += c.headW * m * w / 0.6; f.clawsE += c.armW * m * w / 1.2;
                double gr = Grip(c) * (1.0 - c.legW) * (1.0 - c.tailW);
                f.manip += m * gr; f.hold += m * gr * c.fork;
                f.senseE += m * c.sense * c.L * (c.headW + 0.5 * c.armW) / 0.72;
                if (m < 1.5 && c.headW > 0.5) f.trunkE += c.headW * c.grip * c.L / 0.6;
                else f.tentE += (1.0 - c.legW) * (1.0 - c.tailW) * m * math.saturate((c.n - 2.0) / 2.0) * c.L * c.grip / 0.864;
                f.tailE += c.tailW * c.L / 1.1; f.tailL = math.max(f.tailL, c.tailW * c.L);
                f.digE += 1.333 * m * c.blunt * c.tract * (c.legW * math.saturate((c.u - 0.6) / 0.15) + c.armW);
                if (c.u > 0.6) f.frontReach = math.max(f.frontReach, c.L * (1.0 - c.legW));
            }
            f.legLen = f.feet > 0.0 ? f.legL / f.feet : 0.2; f.tract = f.feet > 0.0 ? f.legT / f.feet : 0.0;
            for (int k = 0; k < MAXC && f.feet > 0.0; k++)        // rear legs clearly longer than the rest: a jumper
            {
                var c = Measure(g + Off(k), size);
                if (c.Present && c.legW > 0.0)
                    f.jumpE += c.legW * c.mult * 0.5 * math.saturate((0.4 - c.u) / 0.2) * math.saturate((c.L / f.legLen - 1.0) / 0.2);
            }
            return f;
        }

        /// <summary>The mirror genes (gene index, value before clamping) a fold writes.</summary>
        public static void Mirrors(in Folded f, double* g, double* lo, double* hi)
        {
            Put(g, lo, hi, 1, f.feet); Put(g, lo, hi, 2, f.legLen); Put(g, lo, hi, 10, f.hornsE); Put(g, lo, hi, 18, f.senseE);
            Put(g, lo, hi, 19, f.trunkE); Put(g, lo, hi, 20, f.clawsE); Put(g, lo, hi, 23, f.tailE); Put(g, lo, hi, 25, f.digE);
            Put(g, lo, hi, 27, f.tentE); Put(g, lo, hi, 31, f.jumpE); Put(g, lo, hi, 42, (f.tailL - 1.1) / 0.6);
        }
        static void Put(double* g, double* lo, double* hi, int q, double v) => g[q] = math.clamp(v, lo[q], hi[q]);

        /// <summary>Managed: recompute the mirror genes of a whole genome row (SimTables order) from its chains, as the kernel
        /// would at birth. For genomes edited outside the sim (the creator's preview).</summary>
        public static void MirrorsManaged(double[] row)
        {
            fixed (double* g = row) fixed (double* lo = SimTables.LO) fixed (double* hi = SimTables.HI)
            {
                var f = Fold(g, row[0]);
                Mirrors(f, g, lo, hi);
            }
        }

        // ---------------------------------------------------------------- from the old limb genes
        /// <summary>Builds chains from the old limb genes (legs, leg_len, claws, horns, tail, antennae, trunk, tentacles,
        /// dig_claws, jump_legs) at row gi of g, for founders and for old runs. Slot order is fixed (legs first) so founders'
        /// chains line up. Leg radius is solved so the legs carry the body with a margin.</summary>
        public static void FromLegacy(double* g)
        {
            double size = g[0], legs = math.floor(g[1] + 0.5), legLen = g[2], horns = g[10], ant = g[18], trunk = g[19], claws = g[20];
            double tail = g[23], dig = g[25], tent = g[27], jump = g[31], fat = g[11], coat = g[38], tailLen = g[42];
            for (int q = BASE; q < END; q++) g[q] = 0;
            int k = 0;
            int pairs = (int)math.min(3, math.floor(legs / 2.0 + 0.01));
            bool odd = legs - 2 * pairs >= 0.5 && pairs < 3;
            if (pairs > 0 || odd)
            {
                // r so that sum of leg r^2 = margin x K_SUP x mass, with mass including the legs themselves
                double feet = pairs * 2 + (odd ? 1 : 0), m0 = size * size + 0.8 * fat + 0.1 * coat;
                double margin = 1.2, rr = 0.85 * 0.85;                // the shin is the thinner (weakest) segment
                double denom = math.max(0.2, 1.0 - margin * K_SUP * RHO * legLen * (1 + 1 / rr) * 0.5);
                double r2 = margin * K_SUP * m0 / (feet * denom);
                double rShin = math.sqrt(r2), rThigh = rShin / 0.85;
                for (int p = 0; p < pairs + (odd ? 1 : 0) && k < MAXC; p++, k++)
                {
                    double* c = g + Off(k);
                    int np = pairs + (odd ? 1 : 0);
                    c[N] = 2; c[U] = np == 1 ? 0.5 : math.lerp(0.22, 0.78, p / (double)(np - 1)); c[TH] = 0.12; c[PAIR] = p < pairs ? 1 : 0;
                    c[LEN] = 0.5 * legLen; c[LEN + 1] = 0.5 * legLen; c[RAD] = rThigh; c[RAD + 1] = rShin;
                    c[TRACT] = 0.5;
                    if (jump > 0.08 && p == 0) { c[LEN] *= 1.0 + 0.25 * jump; c[LEN + 1] *= 1.0 + 0.25 * jump; c[RAD] *= 1.15; c[RAD + 1] *= 1.15; }
                    if (dig > 0.08 && p == np - 1) { c[BLUNT] = math.min(1.0, 0.5 * dig); c[TRACT] = math.min(1.0, 0.5 + 0.25 * dig); }
                }
            }
            if (k < MAXC)                    // every body had a tail before the chains (even at tail 0: a thin one)
            {
                double* c = g + Off(k++);
                double seg = 0.22 * (1.0 + 0.5 * tailLen) * math.min(2.0, 0.6 + 0.4 * tail);
                c[N] = 5; c[U] = 0.0; c[TH] = 0.5; c[PAIR] = 0;
                for (int s = 0; s < 5; s++) { c[LEN + s] = seg; c[RAD + s] = 0.11 * size * math.pow(0.78, s) * math.min(1.5, 0.6 + 0.4 * tail); }
            }
            if (claws > 0.08 && k < MAXC)
            {
                double* c = g + Off(k++);
                c[N] = 2; c[U] = 0.82; c[TH] = 0.3; c[PAIR] = 1;
                c[LEN] = 0.3 * size; c[LEN + 1] = 0.25 * size; c[RAD] = 0.13 * math.sqrt(claws); c[RAD + 1] = 0.12 * math.sqrt(claws);
                c[PIERCE] = math.min(1.0, 0.7 * claws); c[GRIP] = math.min(1.0, 0.4 * claws);
            }
            if (horns > 0.08 && k < MAXC)
            {
                double* c = g + Off(k++);
                c[N] = 1; c[U] = 0.95; c[TH] = 0.85; c[PAIR] = 1;
                c[LEN] = 0.35 * horns; c[RAD] = 0.09 * math.sqrt(horns);
                c[PIERCE] = math.min(1.0, horns);
            }
            if (ant > 0.08 && k < MAXC)
            {
                double* c = g + Off(k++);
                c[N] = 3; c[U] = 0.97; c[TH] = 0.9; c[PAIR] = 1;
                for (int s = 0; s < 3; s++) { c[LEN + s] = 0.12 * ant; c[RAD + s] = 0.03; }
                c[SENSE] = math.min(1.0, ant);
            }
            if (trunk > 0.08 && k < MAXC)
            {
                double* c = g + Off(k++);
                c[N] = 4; c[U] = 1.0; c[TH] = 0.45; c[PAIR] = 0;
                for (int s = 0; s < 4; s++) { c[LEN + s] = 0.15 * trunk; c[RAD + s] = 0.09 * math.pow(0.85, s); }
                c[GRIP] = math.min(1.0, trunk);
            }
            if (tent > 0.08 && k < MAXC)
            {
                double* c = g + Off(k++);
                c[N] = 4; c[U] = 0.92; c[TH] = 0.3; c[PAIR] = 1;
                for (int s = 0; s < 4; s++) { c[LEN + s] = 0.18 * tent; c[RAD + s] = 0.06 * math.pow(0.8, s); }
                c[GRIP] = 0.6;
            }
        }

        public static void FromLegacy(NativeArray<double> genes, int gi)
        {
            var tmp = new double[SimTables.NG];
            for (int q = 0; q < SimTables.NG; q++) tmp[q] = genes[gi + q];
            fixed (double* p = tmp) FromLegacy(p);
            for (int q = BASE; q < END; q++) genes[gi + q] = tmp[q];
        }

        /// <summary>A genome row from an older run (fewer genes): widened to NG, genes it lacks at their start values.
        /// From before the chains: chains built from its old limb genes (a row that has them keeps its own).</summary>
        public static float[] Widen(float[] old, bool preChains = false)
        {
            var d = new double[SimTables.NG];
            for (int q = 0; q < SimTables.NG; q++) d[q] = q < old.Length ? old[q] : SimTables.START[q];
            if (preChains || old.Length < END) fixed (double* p = d) FromLegacy(p);
            var r = new float[SimTables.NG];
            for (int q = 0; q < SimTables.NG; q++) r[q] = (float)d[q];
            return r;
        }

        /// <summary>Has this genome (in gene-name order of a run) any chain genes? Old runs don't.</summary>
        public static bool HasChains(IList<string> geneNames) => geneNames.Count > BASE && geneNames[BASE] == "c0_n";
    }
}
