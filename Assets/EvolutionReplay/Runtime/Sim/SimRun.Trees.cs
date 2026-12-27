// L-system trees on the planet (SimConfig.lTrees, -simLTrees). Every plant of the tree kind carries a TreeGenome
// (Runtime/Trees): a rulebook and traits that grow, under the physical model, into a real tree. The grown tree is the
// plant: its height sets the sim's height gene (what animals can reach, how far its wind seeds fly, how long it lives),
// its thorns and fruit fluff set the thorns and wind genes, and its fruit and energy set how much fruit it bears.
// Trees whose crowns overlap share light (TreeForest.Light, every TreeForest.LightEvery ticks); a tree whose light no
// longer pays its upkeep loses vigour and dies, and its slot fills again.
// Seeds inherit the parent's genome with mutation (TreeGenome.Mutate), so tree shape evolves on the planet.
// Founders are seeded like the animals: their kind's hand-built base genome (TreeGenome.Bush, SmallTree, JungleTree), each
// mutated once; no pre-evolution,
// all tree evolution happens during the run.
// tree_genomes.bin: per tree, int32 tick (-1 founder), int16 slot, then the genome (TreeGenome.Write); the replay
// regrows each tree from it.
using System;
using System.Collections.Generic;
using System.IO;
using EvolutionReplay.Trees;
using static EvolutionReplay.Sim.SimTables;

namespace EvolutionReplay.Sim
{
    public sealed partial class SimRun
    {
        TreeForest.Grown[] trees;          // per plant slot, tree kind only (null when lTrees is off)
        double[] treeBaseMul;              // fruit production from the sim genes the tree doesn't set
        System.Random trng;                // the trees' own dice (the animals' and other plants' stay as they were)
        TreeModel tmodel;
        BinaryWriter treeF;
        long treeShadeDeaths, treeBirths;
        const double THORN_SCRUB = 0.6;            // niches: the share of founding bushes on dry ground that start thorny
        const double TREE_SHADE_DRAIN = 0.45;      // vigour lost per light update by a tree whose light covers none of its upkeep
        // founders (onlyTrees): the share scattered anywhere on habitable land (the rest in groves), how many groves, and
        // the crown radius each base type keeps clear (units; bush, small tree, jungle tree)
        const double FOUNDER_SCATTER = 0.5;
        const int FOUNDER_GROVES = 120;
        static readonly double[] FOUNDER_CROWN = { 0.8, 1.1, 3.0 };
        const double WILLOW_WATER = -12.0; // a small-tree founder this near fresh water (the fresh field) is a willow
        int[] founderType;                 // per founder slot: 0 bush, 1 small tree, 2 jungle tree, 3 willow, 4 fern, 5 monstera
        /// <summary>How grown each plant is (0..1): sprouts start at SPROUT and grow over GrowTicks; a sapling under the
        /// crown of a taller grown tree is suppressed (doesn't grow) until that tree dies. Saplings bear little, don't
        /// seed, hold their fruit low and stay out of the light competition. Null without lTrees.</summary>
        double[] bsize;
        const double SPROUT = 0.15;
        long suppressedNow;

        /// <summary>Does a plant of this kind grow from an L-system genome? Trees do; bushes too when only the L-system
        /// plants are on (SimConfig.onlyTrees: in the old mix the bushes stay as they were).</summary>
        bool HasGenome(long kind) => kind == K_TREE || (kind == K_BUSH && cfg.onlyTrees);

        /// <summary>The base genome a founder of this kind starts from: bushes TreeGenome.Bush; trees a jungle tree
        /// (more often where it's warm) or a small tree.</summary>
        TreeGenome BaseGenome(int b)
        {
            if (k.bkind[b] == K_BUSH)
            {
                if (founderType != null && founderType[b] >= 4) return founderType[b] == 5 ? TreeGenome.Monstera() : TreeGenome.Fern();
                var bush = TreeGenome.Bush();
                // food niches: thorn scrub on dry ground, as the old thorn plants grew (its thorns evolve from there)
                if (cfg.niches && fresh[WCell(b)] < -32.0 && trng.NextDouble() < THORN_SCRUB)
                    bush.traits[0].spikiness = bush.traits[1].spikiness = 0.7;
                return bush;
            }
            if (founderType != null) return founderType[b] == 2 ? TreeGenome.JungleTree() : founderType[b] == 3 ? TreeGenome.Willow() : TreeGenome.SmallTree();
            double warm = cellTemp[WCell(b)];
            return trng.NextDouble() < (warm > 0.6 ? 0.5 : 0.15) ? TreeGenome.JungleTree() : TreeGenome.SmallTree();
        }

        /// <summary>Founders: every bush and tree slot gets its kind's base genome (BaseGenome), mutated once.</summary>
        void TreesFound()
        {
            if (!cfg.lTrees) return;
            tmodel = TreeForest.Model();
            if (cfg.pipeArea >= 0) tmodel.pipeArea = cfg.pipeArea;      // tests only: the viewer regrows trees with the default model
            trng = new System.Random(cfg.seed * 7919 + 17 + cfg.lifeSeed * 104729);
            trees = new TreeForest.Grown[NB];
            treeBaseMul = new double[NB];
            bsize = new double[NB];
            for (int b = 0; b < NB; b++) bsize[b] = 1.0;                      // founders stand grown
            treeF = new BinaryWriter(Out(Path.Combine(cfg.outDir, "tree_genomes.bin")));
            // the genomes in slot order (the trees' dice as before), then grown side by side (each tree on its own; the
            // growing keeps its scratch per thread), then the rest in slot order again: the same founders, ~8x sooner
            var gs = new TreeGenome[NB];
            for (int b = 0; b < NB; b++)
            {
                if (!HasGenome(k.bkind[b])) continue;
                var g = BaseGenome(b);
                g.Mutate(trng, 1, tmodel.decayMax, tmodel.steps);
                gs[b] = g.Quantized();
            }
            System.Threading.Tasks.Parallel.For(0, NB, b => { if (gs[b] != null) trees[b] = new TreeForest.Grown(gs[b], tmodel); });
            for (int b = 0; b < NB; b++)
            {
                var g = gs[b];
                if (g == null) continue;
                var g12 = new double[NPG];
                ApplyTree(b, g12);
                k.bpg[b * NPG + PG_H] = g12[PG_H]; k.bpg[b * NPG + PG_TH] = g12[PG_TH]; k.bpg[b * NPG + PG_WI] = g12[PG_WI];
                WriteTree(-1, b, g);
            }
            treeF.Flush();      // a live viewer reads the founders as soon as it starts
        }

        /// <summary>A seed of a tree takes root in slot b: the parent's genome, mutated (the trees' dice, in seed order).
        /// The tree grows later (SimRun.FinishSprouts); until then the slot has no tree. Null for plants without a genome.</summary>
        TreeGenome TreeSeed(int b, int par)
        {
            if (trees == null) return null;
            trees[b] = null;
            if (!HasGenome(k.bkind[par])) return null;
            var parent = trees[par]?.genome ?? (k.bkind[par] == K_BUSH ? TreeGenome.Bush() : TreeGenome.SmallTree());
            var child = parent.Clone();
            child.Mutate(trng, 1, tmodel.decayMax, tmodel.steps);
            return child.Quantized();
        }

        void ApplyTree(int b, double[] g)
        {
            var t = trees[b];
            g[PG_H] = t.Height;
            g[PG_TH] = t.Thorns;
            g[PG_WI] = t.Wind;
        }

        /// <summary>Fruit production: the sim genes' share (with height, thorns and wind at the tree kind's start values:
        /// the tree already paid for those) times what the grown tree bears.</summary>
        void TreeMul(int b)
        {
            if (trees?[b] == null) return;
            var g = new double[NPG];
            for (int i = 0; i < NPG; i++) g[i] = k.bpg[b * NPG + i];
            int kind = (int)k.bkind[b];
            g[PG_H] = PG_DEF[kind, PG_H]; g[PG_TH] = PG_DEF[kind, PG_TH]; g[PG_WI] = PG_DEF[kind, PG_WI];
            PlantCosts(g, 0, kind, out double mul, out _);
            treeBaseMul[b] = mul;
            k.bmul[b] = mul * trees[b].FruitFactor * SizeFruit(b);
        }

        /// <summary>Fruit by size: a sapling bears nothing until a third grown, then more as it grows.</summary>
        double SizeFruit(int b) => bsize == null ? 1.0 : Math.Min(1.0, Math.Max(0.0, (bsize[b] - 0.3) / 0.7));

        /// <summary>Ticks a plant takes to grow from a sprout: longer the taller its genome grows it (a bush ~900, a
        /// small tree ~1,650, a jungle giant ~2,800); plants without a genome as the viewer always grew them (765).</summary>
        double GrowTicks(int b) => trees?[b] != null ? 600 + 250 * trees[b].Height : 765;

        /// <summary>Every PLANT_EVERY ticks: saplings grow unless a taller grown tree's crown is over them.</summary>
        void GrowSaplings()
        {
            if (bsize == null) return;
            suppressedNow = 0;
            for (int b = 0; b < NB; b++)
            {
                if (k.bfallow[b] != 0) continue;
                if (bsize[b] >= 1.0) continue;
                if (trees[b] != null && Suppressed(b)) { suppressedNow++; continue; }
                bsize[b] = Math.Min(1.0, bsize[b] + PLANT_EVERY / GrowTicks(b));
                if (trees[b] != null)
                {
                    k.bmul[b] = treeBaseMul[b] * trees[b].FruitFactor * SizeFruit(b);
                    k.bfh[b] = trees[b].FruitReach * bsize[b];               // its fruit hangs as low as it is small
                    LeafGrow(b);
                }
            }
        }

        /// <summary>Is sapling b inside the crown of a taller, grown tree?</summary>
        bool Suppressed(int b)
        {
            double px = k.bpos[b * 3], py = k.bpos[b * 3 + 1], pz = k.bpos[b * 3 + 2];
            double hNow = trees[b].Height * bsize[b];
            int cn = SimPlanet.CellOf(px, py, pz, NFC);
            for (int ox = -1; ox < 2; ox++)
                for (int oy = -1; oy < 2; oy++)
                {
                    int c = k.nbr[cn * SimKernel.NBR_W + (ox + KMAX) * SimKernel.KS + oy + KMAX];
                    for (long j = c >= 0 ? k.bgrid_head[c] : -1; j >= 0; j = k.bgrid_next[(int)j])
                    {
                        int bj = (int)j;
                        if (bj == b || k.bfallow[bj] != 0 || trees[bj] == null || bsize[bj] < 0.95) continue;
                        if (trees[bj].Height <= hNow) continue;
                        double reach = trees[bj].crown * TreeForest.Scale * 0.9;
                        if (SimPlanet.Dist3(k.bpos[bj * 3], k.bpos[bj * 3 + 1], k.bpos[bj * 3 + 2], px, py, pz) < reach) return true;
                    }
                }
            return false;
        }

        void WriteTree(long tick_, int b, TreeGenome g)
        {
            treeF.Write((int)tick_); treeF.Write((short)b);
            g.Write(treeF);
        }

        /// <summary>Light among the grown trees (seedlings under PLANT_MATURE don't shade or get shaded yet). A tree whose
        /// light no longer pays its upkeep loses vigour, in proportion to the shortfall; at none it dies.</summary>
        void ForestLight()
        {
            if (trees == null) return;
            var list = new List<TreeForest.Grown>(); var pos = new List<(double, double, double)>(); var slot = new List<int>();
            for (int b = 0; b < NB; b++)
            {
                if (trees[b] == null || k.bfallow[b] != 0 || bage[b] < PLANT_MATURE || bsize[b] < 0.95) continue;
                list.Add(trees[b]); pos.Add((k.bpos[b * 3], k.bpos[b * 3 + 1], k.bpos[b * 3 + 2])); slot.Add(b);
            }
            if (list.Count == 0) return;
            TreeForest.Light(list, pos, SimPlanet.R);
            double hSum = 0; int shaded = 0;
            for (int i = 0; i < list.Count; i++)
            {
                int b = slot[i]; var t = list[i];
                k.bmul[b] = treeBaseMul[b] * t.FruitFactor * SizeFruit(b);
                hSum += t.stats.height;
                if (t.balance >= 1) continue;
                shaded++;
                k.bvig[b] -= TREE_SHADE_DRAIN * (1 - Math.Max(0, t.balance));
                if (k.bvig[b] <= 0) { k.bvig[b] = 0; k.berries[b] = 0; k.bfallow[b] = 400; treeShadeDeaths++; }
            }
            if (tick % 5000 == 0)
                Event(FormattableString.Invariant(
                    $"TREES: {list.Count} grown, mean height {hSum / list.Count:0.0} m, {shaded} short of light, {treeShadeDeaths} died of shade, {treeBirths} sown so far, {suppressedNow} saplings held back under a canopy"));
        }
    }
}
