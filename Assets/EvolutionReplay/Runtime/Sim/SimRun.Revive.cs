// Predator revival (SimConfig.revivePredators): when the last hunter dies, the best plant eater turns hunter.
//
// Every REVIVE_EVERY ticks the sim counts the hunters: meat eaters (diet above MEAT) that can't stomach rotten meat
// (poison_skin under ROT_TOL). The rot-tolerant meat eaters are scavengers (FoundScavenger), a niche of their own that
// doesn't hunt, so they don't count. Once there have been hunters (so a plants-only run stays one) and none are left,
// the most successful adult plant eater (diet below PLANT) becomes a hunter: the one with the most young this life, then
// the best forager (BrainSync's score: food per tick, smoothed). Only from the first half of life (age 100 to MAX_AGE,
// of the kernel's 4000): ranked on young alone it was always an old one, and in the first tests 21 of 22 converts died
// of old age, most within ~1000 ticks and without a single young as a hunter. It must not be
// pregnant or minding a clutch, so the young it already has on the way stay plant eaters (nor the player's animal).
// What changes:
//   - diet: swapped end for end (d -> 1 - d), so a 0.1 grazer becomes a 0.9 meat eater. Its young inherit it.
//   - its build: the last hunter's (HunterBody, kept while hunters lived): size, layout, parts, limb chains, colour and
//     how fussy it is about a mate's build. Only diet used to change, so after a few revivals the hunters were grazers
//     with a taste for meat, and the whole planet wore one body. What fits it to its place stays its own: fat, coat,
//     nesting, how it learns (and the brain, rewired below).
//   - its mating signal: the founding hunters' hue (or the far side of the wheel if its herd already glowed near that),
//     signal and preference both. It no longer courts its old herd (half its young would come back plant eaters), and
//     its old herd is no longer its kind (SimKernel.SameKind: hue and diet), so they are prey to it and its line.
//   - its brain (lived and inherited, brain and gbrain): the weights on "food ahead / food left-right" (inputs 2, 3) are
//     copied onto "nearest animal ahead / left-right" (5, 6), so whatever steered it at food now steers it at animals.
//     Its old animal weights go (mostly a flight reflex, wrong for a hunter). The food weights stay: for a meat eater the
//     food it sees is carcasses, worth steering at too (the founding hunters have both, FoundPredator). The hidden unit
//     doing least for turning and speed becomes a bite unit (as FoundPredator's hidden 2): its inputs damped, a bias that
//     keeps it on, and a strong line to the attack output (the other units' attack lines damped). It needs no "not kin"
//     input: the kernel already spares its own kind, and the nearest-animal inputs skip them (preyNonKin).
//   - energy: topped up to 70% of its store (a start while it learns to hunt, still hungry enough to bite: SATED).
// The record goes to converts.bin (int32 tick, int32 id): the species analysis (RunPrepare.Gmm) makes the convert the
// founder of a new species, branching from its old one.
using System;
using System.IO;
using static EvolutionReplay.Sim.SimTables;

namespace EvolutionReplay.Sim
{
    public sealed partial class SimRun
    {
        const int REVIVE_EVERY = 100;
        const long REVIVE_MAX_AGE = 2000;
        const double REVIVE_MEAT = 0.65, REVIVE_PLANT = 0.35, REVIVE_ROT_TOL = 0.3, HUNTER_HUE = 0.05;
        readonly int[] kidsArr = new int[MAXN];     // young born to each slot this life (live births and hatchlings)
        bool sawHunter;                              // there have been hunters this run
        int converts;
        // the build of a hunter seen lately (an adult, picked up at the count), passed to the next convert
        readonly double[] hunterBody = new double[NG];
        bool hasHunterBody;
        /// <summary>Genes a convert keeps of its own (what fits it to where it lives, and how it learns); every other gene
        /// but diet and the mating signal comes from the last hunter.</summary>
        static readonly int[] KeepOwn = { G["fat"], G["coat"], G["nest"], G["learn"], G["social"], G["window"], G["model"] };

        /// <summary>A birth: count it to its parent, and start the newborn's own count.</summary>
        void CountKid(int child)
        {
            kidsArr[child] = 0;
            int ps = (int)k.soc[child * NSOC + SOC_PSLOT];
            if (ps >= 0 && ps < MAXN && ps != child && k.alive[ps] && k.ids[ps] == k.parent[child]) kidsArr[ps]++;
        }

        void ReviveTick()
        {
            if (!cfg.revivePredators || tick % REVIVE_EVERY != 0) return;
            int best = -1, pskin = G["poison_skin"];
            for (int i = 0; i < MAXN; i++)
            {
                if (!k.alive[i]) continue;
                double diet = k.genes[i * NG + 7];
                if (diet > REVIVE_MEAT)
                {
                    if (k.genes[i * NG + pskin] < REVIVE_ROT_TOL && k.genes[i * NG + G_CARRION] < 0.5)   // carrion eaters are scavengers
                    {
                        sawHunter = true;
                        if (k.age[i] >= SimKernel.YOUNG)      // keep a grown hunter's build for a convert, should they die out
                        {
                            for (int q = 0; q < NG; q++) hunterBody[q] = k.genes[i * NG + q];
                            hasHunterBody = true;
                        }
                        return;
                    }
                    continue;
                }
                if (diet >= REVIVE_PLANT || k.age[i] < 100 || k.age[i] > REVIVE_MAX_AGE || k.preg[i] > 0 || k.nestOf[i] >= 0) continue;
                if (k.ctrlOn && i == k.ctrlSlot && k.ids[i] == k.ctrlId) continue;     // never the player's own animal
                if (best < 0 || kidsArr[i] > kidsArr[best] || (kidsArr[i] == kidsArr[best] && score[i] > score[best])) best = i;
            }
            if (!sawHunter || best < 0) return;
            TurnHunter(best);
        }

        void TurnHunter(int i)
        {
            int gi = i * NG;
            double was = k.genes[gi + 7];
            if (hasHunterBody && cfg.reviveBody)
            {
                for (int q = 0; q < NG; q++)
                {
                    if (q == 7 || q == G_SIG_HUE || q == G_SIG_AMP || q == G_PREF_HUE || q == G_PREF_W || Array.IndexOf(KeepOwn, q) >= 0) continue;
                    k.genes[gi + q] = hunterBody[q];
                }
            }
            k.genes[gi + 7] = 1.0 - was;
            double old = k.genes[gi + G_SIG_HUE];
            double gap = Math.Abs(old - HUNTER_HUE) % 1.0; gap = Math.Min(gap, 1.0 - gap);
            double hue = gap > 0.2 ? HUNTER_HUE : (old + 0.5) % 1.0;
            k.genes[gi + G_SIG_HUE] = hue; k.genes[gi + G_PREF_HUE] = hue;
            k.mateWait[i] = 0;
            int o = i * NWB;
            RewireHunter(k.brain, o);
            RewireHunter(k.gbrain, o);
            DerivedManaged(i);
            k.energy[i] = Math.Max(k.energy[i], 0.7 * k.stats[i * NS + 3]);
            convertsF.Write((int)tick); convertsF.Write((int)k.ids[i]);
            converts++;
            Event($"PREDATORS RETURN: the last hunter is gone; #{k.ids[i]} ({kidsArr[i]} young, diet {was:0.00}) turns hunter (diet {1.0 - was:0.00})"
                  + (hasHunterBody && cfg.reviveBody ? ", in the old hunters' build" : ""));
        }

        /// <summary>Point a plant eater's brain (weights at o) at animals: see the file header.</summary>
        static void RewireHunter(Unity.Collections.NativeArray<float> w, int o)
        {
            const int OUT = NI * NH;
            for (int h = 0; h < NH; h++)
            {
                w[o + 5 * NH + h] = w[o + 2 * NH + h];          // animal ahead/behind <- food ahead/behind
                w[o + 6 * NH + h] = w[o + 3 * NH + h];          // animal left/right   <- food left/right
            }
            // the bite unit: the hidden unit with the least say in turning (output 0) and speed (output 1)
            int hb = 0; double least = double.MaxValue;
            for (int h = 0; h < NH; h++)
            {
                double say = Math.Abs(w[o + OUT + h * NO + 0]) + Math.Abs(w[o + OUT + h * NO + 1]);
                if (say < least) { least = say; hb = h; }
            }
            for (int q = 0; q < NI; q++) w[o + q * NH + hb] *= 0.1f;
            w[o + 0 * NH + hb] += 2.0f;                           // bias -> bite unit: on
            for (int p = 0; p < NO; p++) w[o + OUT + hb * NO + p] *= 0.1f;   // always on now: keep it out of the other outputs
            for (int h = 0; h < NH; h++) w[o + OUT + h * NO + 2] *= 0.25f;
            w[o + OUT + hb * NO + 2] += 2.5f;                     // bite unit -> attack
        }
    }
}
