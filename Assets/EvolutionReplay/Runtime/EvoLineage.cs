using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>The player's bloodline. It starts from the first animal you take over; everyone born to a member joins
    /// it one generation down. It picks your heir when you die and notes what your young were born with: a new part bud
    /// (random, from the sim's own mutation) or genes from a partner of another kind. Nothing here changes a gene: it
    /// only watches the sim.</summary>
    public sealed class EvoLineage
    {
        public const int Grown = 500;               // SimKernel.YOUNG: grown up, can breed well, can be swapped into
        const double HeirRange = 40.0, SwapRange = 60.0;

        readonly Dictionary<int, int> gen = new Dictionary<int, int>();     // id -> generation (0 = the first you played)
        public int alive, deepest, peak, born, branches;
        public int hostId = -1;
        long lastScan = -1;

        /// <summary>What a young one of yours was born with (shown over it, and on the swap card).</summary>
        public sealed class Note { public string text; public bool hybrid; public bool bud; }
        public readonly Dictionary<int, Note> notes = new Dictionary<int, Note>();
        public readonly List<string> news = new List<string>();             // banners for the director (then cleared)
        public readonly List<int> newKin = new List<int>();                 // slots of your kind born since the last scan (EvoJournal)

        // the last partner you mated with: its genes and name, to tell which of a hybrid's genes came from it
        double[] mateGenes; string mateName; long mateUntil;

        public bool InLine(int id) => gen.ContainsKey(id);
        public int GenOf(int id) => gen.TryGetValue(id, out int g) ? g : -1;

        /// <summary>Begin (or carry on) the line with this animal. A new branch if it isn't one of yours.</summary>
        public void Adopt(int id)
        {
            if (!gen.ContainsKey(id)) { gen[id] = 0; branches++; }
            hostId = id;
        }

        /// <summary>The den studio remade you (SimRun.Remake): the new body carries on your place in the line, same
        /// generation, not counted as a birth.</summary>
        public void Remade(int oldId, int newId)
        {
            gen[newId] = gen.TryGetValue(oldId, out int g) ? g : 0;
            if (notes.TryGetValue(oldId, out var n)) notes[newId] = n;
            hostId = newId;
        }

        public void Mated(SimRun run, int mateSlot, string name)
        {
            ref var k = ref run.k;
            mateGenes ??= new double[SimKernel.NG];
            for (int q = 0; q < SimKernel.NG; q++) mateGenes[q] = k.genes[mateSlot * SimKernel.NG + q];
            mateName = name;
            mateUntil = run.tick + 1200;            // gestation or incubation, with room to spare
        }

        /// <summary>After the sim stepped: who joined the line, and what were your young born with.</summary>
        public void Scan(SimRun run, int hostSlot, int hostSpecies, ReplayData data)
        {
            ref var k = ref run.k;
            long dtick = lastScan < 0 ? 1 : run.tick - lastScan;
            lastScan = run.tick;
            newKin.Clear();
            int n = 0;
            for (int i = 0; i < SimKernel.MAXN; i++)
            {
                if (!k.alive[i]) continue;
                int id = (int)k.ids[i];
                bool fresh = k.age[i] <= dtick;
                if (!gen.TryGetValue(id, out _))
                {
                    if (gen.TryGetValue((int)k.parent[i], out int pg))
                    {
                        gen[id] = pg + 1; born++;
                        deepest = Mathf.Max(deepest, pg + 1);
                        if (k.parent[i] == hostId && hostSlot >= 0) NoteYoung(run, i, hostSlot);
                    }
                }
                if (fresh && (gen.ContainsKey(id) || data.SpeciesOf(id) == hostSpecies)) newKin.Add(i);
                if (gen.ContainsKey(id)) n++;
            }
            alive = n; peak = Mathf.Max(peak, n);
        }

        /// <summary>A young one of yours was just born: did it bud a new part, or take genes from its other parent?</summary>
        void NoteYoung(SimRun run, int slot, int hostSlot)
        {
            ref var k = ref run.k;
            int gc = slot * SimKernel.NG, gp = hostSlot * SimKernel.NG;
            var buds = new List<string>(); var got = new List<string>();
            bool mated = mateGenes != null && run.tick <= mateUntil;
            for (int q = 0; q < SimKernel.NG; q++)
            {
                if (k.isPart[q] != 1) continue;
                double c = k.genes[gc + q], p = k.genes[gp + q];
                if (mated && c > 0.1 && p <= 0.0 && mateGenes[q] > 0.0) got.Add(Nice(SimTables.GENES[q]));
                else if (c > 0.0 && p <= 0.0) buds.Add(Nice(SimTables.GENES[q]) + " bud");
            }
            int id = (int)k.ids[slot];
            if (buds.Count == 0 && got.Count == 0) return;
            string t = "";
            if (got.Count > 0) t = string.Join(", ", got) + " from its other parent";
            if (buds.Count > 0) t += (t.Length > 0 ? " · " : "") + string.Join(", ", buds);
            notes[id] = new Note { text = t, hybrid = got.Count > 0, bud = buds.Count > 0 };
            news.Add(got.Count > 0 ? $"Your pup has {string.Join(", ", got)} from the {mateName}" : $"Your pup was born with a {string.Join(", ", buds)}");
        }

        // REVISIT (2026-11-19): the heir is picked automatically by the score below (energy x growth, +1 if grown, +0.8 if
        // it is the pup you backed with Tab, minus a little for distance). The player's only say is backing a pup first.
        // Idea to come back to: "litter cards". At death (and at each litter) show the candidates side by side with what
        // each was born with (part buds, genes from its other parent, size, legs), and let the player choose. That is
        // artificial selection: the variants stay random, the player only picks among them, so it keeps the Darwinian
        // rule. It pairs with a "dream sheet" (the creature editor as a breeding goal, each pup showing % match to it).
        /// <summary>Who you become when you die: a grown one of yours nearby (the pup you backed first), else a young one
        /// nearby, else (no one of yours near) a healthy adult of your kind anywhere, nearest first. -1: your kind is gone.</summary>
        public int PickHeir(SimRun run, double x, double y, double z, int hostSpecies, int backedId, ReplayData data, out bool ofLine)
        {
            ref var k = ref run.k;
            int best = -1; double bs = double.MinValue; ofLine = true;
            for (int i = 0; i < SimKernel.MAXN; i++)
            {
                if (!k.alive[i]) continue;
                int id = (int)k.ids[i];
                if (!gen.ContainsKey(id)) continue;
                double d = SimPlanet.Dist3(k.pos[i * 3], k.pos[i * 3 + 1], k.pos[i * 3 + 2], x, y, z);
                if (d > HeirRange) continue;
                double e = k.energy[i] / k.stats[i * SimKernel.NS + 3];
                double grown = Mathf.Clamp01(k.age[i] / (float)Grown);
                double s = e * (0.25 + 0.75 * grown) + (grown >= 1 ? 1.0 : 0.0) + (id == backedId ? 0.8 : 0.0) - d * 0.002;
                if (s > bs) { bs = s; best = i; }
            }
            if (best >= 0) return best;
            ofLine = false;
            double bd = double.MaxValue;
            for (int i = 0; i < SimKernel.MAXN; i++)
            {
                if (!k.alive[i] || data.SpeciesOf((int)k.ids[i]) != hostSpecies) continue;
                if (k.age[i] < Grown || k.preg[i] > 0 || k.energy[i] < 0.6 * k.stats[i * SimKernel.NS + 3]) continue;
                double d = SimPlanet.Dist3(k.pos[i * 3], k.pos[i * 3 + 1], k.pos[i * 3 + 2], x, y, z);
                if (d < bd) { bd = d; best = i; }
            }
            if (best >= 0) return best;
            // nobody healthy: anyone of your kind still alive
            for (int i = 0; i < SimKernel.MAXN; i++)
                if (k.alive[i] && data.SpeciesOf((int)k.ids[i]) == hostSpecies) return i;
            return -1;
        }

        /// <summary>Your line near the host, nearest first (Tab cycles them).</summary>
        public void Nearby(SimRun run, int hostSlot, List<int> slots)
        {
            slots.Clear();
            ref var k = ref run.k;
            var ds = new List<double>();
            for (int i = 0; i < SimKernel.MAXN; i++)
            {
                if (i == hostSlot || !k.alive[i] || !gen.ContainsKey((int)k.ids[i])) continue;
                double d = SimPlanet.Dist3(k.pos[i * 3], k.pos[i * 3 + 1], k.pos[i * 3 + 2], k.pos[hostSlot * 3], k.pos[hostSlot * 3 + 1], k.pos[hostSlot * 3 + 2]);
                if (d > SwapRange) continue;
                int at = 0; while (at < ds.Count && ds[at] < d) at++;
                ds.Insert(at, d); slots.Insert(at, i);
            }
        }

        public static string Nice(string gene)
        {
            switch (gene)
            {
                case "gas_sac": return "gas sac";
                case "dig_claws": return "digging claws";
                case "eye_stalks": return "eye stalks";
                case "heat_pits": return "heat pits";
                case "jump_legs": return "jumping legs";
                case "filter": return "filter mouth";
                case "poison_skin": return "poison skin";
                case "ink": return "ink sac";
                case "brood": return "brood pouch";
                case "roots": return "root tendrils";
                case "leaf": return "leaves";
                case "carrion": return "carrion gut";
                case "hoard": return "hoarding";
                default: return gene;
            }
        }
    }
}
