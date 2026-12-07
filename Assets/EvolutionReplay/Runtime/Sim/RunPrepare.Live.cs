// Live play's species analysis. Live play is always in the moment, so it keeps no lineage: each refresh reads only
// the lineage records written since the last one (animals that died since) plus the living animals, carries the
// clustering on from where it stopped (RunPrepare.Gmm), and folds what it needs into running totals: each species'
// size ever (for which are shown), its founder, and its living count at every refresh (the population curves). Dead
// animals are dropped once their young are labelled, so memory and time per refresh stay flat however long the run.
using System;
using System.Collections.Generic;
using System.IO;
using static EvolutionReplay.Sim.SimTables;

namespace EvolutionReplay.Sim
{
    public static partial class RunPrepare
    {
        /// <summary>What live play carries from one species refresh to the next.</summary>
        public sealed class LiveAnalysis
        {
            public readonly LiveSlots slots;
            public LiveAnalysis(LiveSlots slots) { this.slots = slots; }
            internal readonly GmmState st = new GmmState();
            internal long linOff, matOff;
            internal int[] matPend = new int[0];                   // matings read but not yet used by a check (tick, a, b)
            internal List<int> deadPrev = new List<int>();          // died in the last batch: kept labelled one more refresh
            internal readonly List<int> sampleTick = new List<int>();
            internal readonly List<List<int>> popOf = new List<List<int>>();   // per label: living members at each sample
        }

        const int LivePopSamples = 400;                            // past this the samples are thinned to every other one

        /// <summary>Live species refresh (thread-safe; one at a time per LiveAnalysis). lineageBytes / aliveRecords: the
        /// consistent cut from SimRun.Flush.</summary>
        public static Result AnalyseLive(string run, LiveAnalysis la, int maxSpecies, long lineageBytes, byte[] aliveRecords)
        {
            lock (la)
            {
                int rec = RecordSize(NG);
                var dead = ReadShared(Path.Combine(run, "lineage.bin"), lineageBytes, rec, la.linOff);
                la.linOff += dead.Length;
                var L = Load(dead, aliveRecords ?? new byte[0], NG);
                var st = la.st;
                // matings: the ones not used yet, then the new ones
                var nm = ReadShared(Path.Combine(run, "matings.bin"), -1, 12, la.matOff);
                la.matOff += nm.Length;
                var mat = new int[la.matPend.Length + nm.Length / 4];
                Array.Copy(la.matPend, mat, la.matPend.Length);
                Buffer.BlockCopy(nm, 0, mat, la.matPend.Length * 4, nm.Length);
                st.matPtr = 0;
                Label(st, L, mat, ReadConverts(run));
                la.matPend = new int[mat.Length - st.matPtr * 3];
                Array.Copy(mat, st.matPtr * 3, la.matPend, 0, la.matPend.Length);
                st.matPtr = 0;

                // living members per label, and this refresh's population sample
                int ns = st.founderId.Count;
                var labelOfRow = new int[L.n]; var aliveCount = new int[ns];
                for (int r = 0; r < L.n; r++)
                {
                    labelOfRow[r] = st.labelOf.TryGetValue(L.ids[r], out int l) ? l : 0;
                    if (L.alive[r]) aliveCount[labelOfRow[r]]++;
                }
                la.sampleTick.Add(L.end);
                for (int s = 0; s < ns; s++)
                {
                    if (s == la.popOf.Count) { var nl = new List<int>(la.sampleTick.Count); for (int k = 1; k < la.sampleTick.Count; k++) nl.Add(0); la.popOf.Add(nl); }
                    la.popOf[s].Add(aliveCount[s]);
                }
                if (la.sampleTick.Count > LivePopSamples) Thin(la);

                // which species are shown, where
                if (la.slots != null) la.slots.capacity = Math.Max(la.slots.capacity, maxSpecies + 1);
                var founderIds = st.founderId.ToArray();
                var idx = AssignNodes(st.members.ToArray(), aliveCount, st.parentLabel, founderIds, 50, maxSpecies, la.slots, out var final, out int nodeCount);
                var nodeOfLabel = new int[ns]; for (int s = 0; s < ns; s++) nodeOfLabel[s] = idx[final[s]];
                var living = new List<int>[nodeCount]; for (int q = 0; q < nodeCount; q++) living[q] = new List<int>();
                for (int r = 0; r < L.n; r++) if (L.alive[r]) living[nodeOfLabel[labelOfRow[r]]].Add(r);
                var hasLabel = new bool[nodeCount]; foreach (int q in nodeOfLabel) hasLabel[q] = true;
                var rawOfNode = new int[nodeCount]; for (int q = 0; q < nodeCount; q++) rawOfNode[q] = int.MinValue;
                foreach (var kv in idx) rawOfNode[kv.Value] = kv.Key;

                const int bins = 100;
                // population over the run: each label's samples on the replay's 101 bins, summed into the node it is shown as
                // (labels that have died out and never mattered are skipped)
                var popOfNode = new float[nodeCount, bins + 1];
                for (int k = 0; k < ns; k++)
                {
                    var pk = la.popOf[k]; bool any = false;
                    foreach (int c in pk) if (c > 0) { any = true; break; }
                    if (!any) continue;
                    int q = nodeOfLabel[k];
                    for (int b = 0; b <= bins; b++) popOfNode[q, b] += PopAt(la, k, L.end * b / (float)bins);
                }
                var outL = new List<Sp>();
                double[] ancestorGenes = null;
                for (int q = 0; q < nodeCount; q++)
                {
                    if (!hasLabel[q])
                    {
                        if (la.slots != null) outL.Add(new Sp { node = q, placeholder = true, pop = new float[bins + 1] });
                        continue;
                    }
                    int s = rawOfNode[q], fl = s >= 0 ? s : 0;           // the ancestor stands for the first starting animal
                    int? par = null;
                    if (s >= 0)
                    {
                        int p = st.parentLabel[s], fp = p >= 0 ? final[p] : -1;
                        par = idx.TryGetValue(fp, out int pv) ? pv : 0;
                    }
                    var fg = ToDouble(fl < ns ? st.founderGenes[fl] : null);
                    // what it looks like now (its living members); gone: as its founder was
                    var med = living[q].Count > 0 ? Median(L, living[q]) : fg ?? (double[])START.Clone();
                    fg ??= med;
                    var pop = new float[bins + 1]; int peak = 0;
                    for (int b = 0; b <= bins; b++) { pop[b] = popOfNode[q, b]; peak = Math.Max(peak, (int)pop[b]); }
                    if (s < 0) ancestorGenes = med;
                    outL.Add(new Sp { node = q, parentNode = par, founderId = fl < ns ? st.founderId[fl] : 0, founded = s >= 0 ? st.founderBorn[s] : 0,
                                      peak = peak, pop = pop, genes = med, founderGenes = fg });
                }
                Describe(outL, ancestorGenes);
                var res = new Result { species = Infos(outL), end = L.end, animals = L.n, genomeSamples = 1, genomeEvery = GenomeEvery };
                // each species' genome now (one sample: live play shows only the present)
                res.genomes = new float[outL.Count * NG];
                for (int q = 0; q < outL.Count; q++) for (int g = 0; g < NG; g++) res.genomes[q * NG + g] = (float)outL[q].genes[g];
                // the species of the animals looked at this time (the living and the newly dead)
                res.speciesBase = L.idBase;
                res.speciesOf = new byte[L.rowOf.Length];
                for (int i = 0; i < res.speciesOf.Length; i++) res.speciesOf[i] = 255;
                for (int r = 0; r < L.n; r++) res.speciesOf[L.ids[r] - L.idBase] = (byte)Math.Min(nodeOfLabel[labelOfRow[r]], 254);

                // forget the dead of the batch before (their young, even late ones, are labelled by now)
                foreach (int id in la.deadPrev) st.labelOf.Remove(id);
                la.deadPrev.Clear();
                for (int r = 0; r < L.n; r++) if (!L.alive[r]) la.deadPrev.Add(L.ids[r]);
                return res;
            }
        }

        static double[] ToDouble(float[] g)
        {
            if (g == null) return null;
            var d = new double[g.Length]; for (int i = 0; i < g.Length; i++) d[i] = g[i];
            return d;
        }

        /// <summary>Label k's living count at tick t, between the samples (0 before its first).</summary>
        static float PopAt(LiveAnalysis la, int k, float t)
        {
            var ts = la.sampleTick; var p = la.popOf[k]; int n = ts.Count;
            if (n == 0 || t <= ts[0]) return n > 0 && t >= ts[0] ? p[0] : 0f;
            if (t >= ts[n - 1]) return p[n - 1];
            int lo = 0, hi = n - 1;
            while (hi - lo > 1) { int m = (lo + hi) >> 1; if (ts[m] <= t) lo = m; else hi = m; }
            float f = (t - ts[lo]) / Math.Max(1f, ts[hi] - ts[lo]);
            return p[lo] + (p[hi] - p[lo]) * f;
        }

        /// <summary>Keep every other population sample (and always the latest).</summary>
        static void Thin(LiveAnalysis la)
        {
            List<int> Half(List<int> l) { var o = new List<int>(l.Count / 2 + 1); for (int i = 0; i < l.Count; i += 2) o.Add(l[i]); if ((l.Count - 1) % 2 != 0) o.Add(l[l.Count - 1]); return o; }
            var ts = Half(la.sampleTick); la.sampleTick.Clear(); la.sampleTick.AddRange(ts);
            for (int k = 0; k < la.popOf.Count; k++) la.popOf[k] = Half(la.popOf[k]);
        }
    }
}
