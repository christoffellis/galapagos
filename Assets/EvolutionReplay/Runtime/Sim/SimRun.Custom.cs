// Player-chosen animals in the world (live play, the online creature library):
//   - the main menu's starting species (SimConfig.custom): it takes the place of one founding pocket, the first of its
//     kind (a grazer, a hunter, a scavenger; swimmers, which start loose in warm water, the first POCKET_MAX of them).
//     If the world founds none of its kind, it takes the first grazer pocket.
//   - Spawn: a pocket of them dropped into a running world, on the land (or water, for a swimmer) nearest a point.
// Each one is the saved genome (colour, mating hue and form genes jittered a little, as the founding species are) and
// the saved inherited brain (brain and gbrain); a save whose brain this build can't use keeps the wiring Found gives its
// kind. The ids founded go to customIds, so the director can put the player in one and give them their custom shape.
using System;
using System.Collections.Generic;
using static EvolutionReplay.Sim.SimTables;

namespace EvolutionReplay.Sim
{
    /// <summary>An animal to found: its genome (SimTables order), its inherited brain (SimKernel.NW weights, or null to keep
    /// the kind's founder wiring) and what it lives as (0 grazer, 1 hunter, 2 scavenger, 3 swimmer).</summary>
    public sealed class CustomFounder
    {
        public double[] genes;
        public float[] brain;
        public int kind;
        public bool wireFire;                     // add the founders' inborn flinch from fire (a brain evolved before fire was)
    }

    public sealed partial class SimRun
    {
        /// <summary>Every animal founded from SimConfig.custom (at the start), in order.</summary>
        public readonly List<long> customIds = new List<long>();

        // the founding loop's state for the custom pocket
        int cfKind = -1, cfLeft;
        bool cfUsed, cfPocket;

        /// <summary>Before founding: which kind the custom species replaces (its own, if the world founds any of it).</summary>
        void CustomPlan(int nGraze, int nPred, int nScav, int nSwim)
        {
            cfKind = -1; cfLeft = 0; cfUsed = cfPocket = false;
            var f = cfg.custom;
            if (f == null || f.genes == null || f.genes.Length != NG) return;
            int[] counts = { nGraze, nPred, nScav, nSwim };
            cfKind = f.kind >= 0 && f.kind < 4 && counts[f.kind] > 0 ? f.kind : 0;
        }

        /// <summary>In the founding loop: is this founder (of this kind, maybe starting a new pocket) one of the custom species?</summary>
        bool CustomTurn(int kind, bool newPocket, bool pocketMode)
        {
            if (cfKind < 0 || kind != cfKind) return false;
            if (pocketMode)
            {
                if (newPocket) { cfPocket = !cfUsed; cfUsed = true; }
                return cfPocket;
            }
            if (!cfUsed) { cfUsed = true; cfLeft = POCKET_MAX; }
            if (cfLeft <= 0) return false;
            cfLeft--;
            return true;
        }

        /// <summary>Make the founder in slot i (already placed and given ids by Found) one of f.</summary>
        void ApplyCustom(int i, CustomFounder f)
        {
            int gi = i * NG, o = i * NWB;
            for (int g = 0; g < NG; g++) k.genes[gi + g] = Math.Min(HI[g], Math.Max(LO[g], f.genes[g]));
            for (int g = 12; g < 15; g++) k.genes[gi + g] = Math.Min(1, Math.Max(0, f.genes[g] + rng.Normal(0, 0.03)));   // colour
            double sh = (f.genes[G_SIG_HUE] + rng.Normal(0, 0.004) + 1.0) % 1.0;
            k.genes[gi + G_SIG_HUE] = sh; k.genes[gi + G_PREF_HUE] = sh;
            if (f.brain != null && f.brain.Length == NWB)
            {
                for (int q = 0; q < NWB; q++) { k.brain[o + q] = f.brain[q]; k.gbrain[o + q] = f.brain[q]; }
                if (f.wireFire && cfg.fire) FireInstinct(o);
            }
            FormJitter(i);
            DerivedManaged(i);
        }

        /// <summary>Live play: drop up to count animals of f into the world, a pocket round the land (water, for a swimmer)
        /// nearest the point near (sim coordinates). Grown young adults, fed, each a founder of its own line. Returns the ids
        /// founded (fewer than asked if the world is full).</summary>
        public List<long> Spawn(CustomFounder f, double[] near, int count)
        {
            Settle();
            var ids = new List<long>();
            if (f?.genes == null || f.genes.Length != NG || count <= 0) return ids;
            bool swim = f.kind == 3;
            var cells = swim ? (warmWater != null && warmWater.Length > 0 ? warmWater : lakeCells) : landCells;
            var centre = NearestCell(cells, near);
            if (centre == null) return ids;
            for (int i = 0; i < MAXN && ids.Count < count; i++)
            {
                if (k.alive[i]) continue;
                var at = swim ? WaterMember(centre) : PocketMember(centre);
                Found(i, true, f.kind == 1, f.kind, at);
                for (int q = 0; q < SimKernel.DR; q++) k.drain[i * SimKernel.DR + q] = 0;
                k.hyd[i] = 1.0; k.gut[i * 3] = -1; k.kills[i] = 0; k.poison[i] = 0; k.toxTaken[i] = 0;
                k.hop[i] = 0; k.jump_cd[i] = 0; k.ink_cd[i] = 0; k.blind[i] = 0; k.ink_flash[i] = 0; k.act[i] = 0; k.still[i] = 0; k.burrowed[i] = false;
                for (int q = 0; q < NSOC; q++) k.soc[i * NSOC + q] = 0;
                k.soc[i * NSOC + SOC_PSLOT] = -1; k.soc[i * NSOC + SOC_UNBUR] = 100000;
                ApplyCustom(i, f);
                k.age[i] = YOUNG;                                          // a young adult: grown, a whole life ahead
                k.energy[i] = 0.7 * k.stats[i * NS + 3];
                kidsArr[i] = 0; bornAtArr[i] = tick - YOUNG; SyncBorn(i);
                if (cfg.live) feed.births.Add(((int)k.ids[i], -1, (int)(tick - YOUNG)));   // drawn full grown, no newborn pop
                ids.Add(k.ids[i]);
            }
            if (ids.Count > 0) Event($"SPAWNED {ids.Count} ({(f.kind == 1 ? "hunters" : f.kind == 2 ? "scavengers" : f.kind == 3 ? "swimmers" : "grazers")}) by the player");
            return ids;
        }

        /// <summary>The centre of the cell nearest p (a fresh point), or null if there are none.</summary>
        double[] NearestCell(int[] cells, double[] p)
        {
            if (cells == null || cells.Length == 0) return null;
            if (p == null) return CellPoint(cells);
            int best = -1; double bd = double.MaxValue;
            foreach (int c in cells)
            {
                double d = SimPlanet.Dist3(water.C[c * 3], water.C[c * 3 + 1], water.C[c * 3 + 2], p[0], p[1], p[2]);
                if (d < bd) { bd = d; best = c; }
            }
            return new[] { water.C[best * 3], water.C[best * 3 + 1], water.C[best * 3 + 2] };
        }

        /// <summary>A swimmer's spot near c, in the water (else c itself).</summary>
        double[] WaterMember(double[] c)
        {
            for (int t = 0; t < 10; t++)
            {
                SimPlanet.OffsetPoint(c[0], c[1], c[2], rng.Normal(0, POCKET_R), rng.Normal(0, POCKET_R), out double x, out double y, out double z);
                var p = new[] { x, y, z };
                if (wsd[WCell(p)] > 1.0) return p;
            }
            return new[] { c[0], c[1], c[2] };
        }
    }
}
