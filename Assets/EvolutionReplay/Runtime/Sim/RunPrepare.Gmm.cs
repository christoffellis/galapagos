// Species from genome clusters (runs with the mating signal): every GmmEvery ticks ("every few generations") each
// species' living members are clustered (SpeciesGmm: normalised genomes -> top principal components -> Gaussian
// mixtures of 1, 2 and 3 clusters, the best by BIC). A species splits in two only when
//   - more than one cluster has won GmmPersist checks in a row (the same two clusters: their centres match up),
//   - both halves are big enough (GmmMinFrac of the species and GmmMinSize animals), and
//   - the two rarely mate: under GmmMaxCross of the matings among its members since the last check cross between them.
// The smaller half becomes a new species (its earliest-born member stands as its founder); everyone born afterwards
// takes its parent's species. The starting animals form one root species per founding kind (their signal hue and diet).
// A plant eater turned hunter (SimRun.Revive, converts.bin) founds a new species at once, branching from its old one;
// its young from then on are of it (those born before stay in the old species).
//
// Live play re-runs the analysis every couple of thousand ticks; the labelling is kept per run (gmmCache) and only
// carried on from where it stopped, so the cost stays flat however long the run (~1,500 animals: a few ms a check).
using System;
using System.Collections.Generic;
using System.IO;
using static EvolutionReplay.Sim.SimTables;

namespace EvolutionReplay.Sim
{
    public static partial class RunPrepare
    {
        public const int GmmEvery = 2000, GmmPersist = 3, GmmMinSize = 40, GmmDims = 10, GmmMaxPoints = 2000, GmmMinMatings = 20;
        public const double GmmMinFrac = 0.15, GmmMaxCross = 0.10, RootHue = 0.1;

        internal sealed class Cand { public double[] a, b; public int streak; }

        internal sealed class GmmState
        {
            public int nextCheck = GmmEvery, nextId = int.MinValue, matPtr, convPtr;
            public readonly Dictionary<int, int> convTick = new Dictionary<int, int>(), convOld = new Dictionary<int, int>();   // converts: when, and their old species
            public readonly Dictionary<int, int> labelOf = new Dictionary<int, int>();
            public readonly List<int> founderId = new List<int>(), parentLabel = new List<int>(), roots = new List<int>();
            // per label: how many animals it has ever had, and its founder's birth and genome (live play keeps no lineage)
            public readonly List<int> members = new List<int>(), founderBorn = new List<int>();
            public readonly List<float[]> founderGenes = new List<float[]>();
            public readonly List<double> rootHue = new List<double>(); public readonly List<int> rootDiet = new List<int>();
            public readonly HashSet<int> alive = new HashSet<int>();
            public readonly Dictionary<int, Cand> cand = new Dictionary<int, Cand>();
            public readonly List<string> log = new List<string>();
        }

        static readonly Dictionary<string, GmmState> gmmCache = new Dictionary<string, GmmState>();
        static int[] usable;

        /// <summary>A run with the mating signal and a matings record is labelled by clusters (else the founder tree).</summary>
        static bool UseGmm(string run, int ngr) => run != null && ngr >= NG && File.Exists(Path.Combine(run, "matings.bin"));

        /// <summary>What the clustering logged (splits) for a run, latest last.</summary>
        public static List<string> GmmLog(string run) { lock (gmmCache) return gmmCache.TryGetValue(run, out var s) ? new List<string>(s.log) : new List<string>(); }

        static int[] ReadMatings(string run)
        {
            var b = ReadShared(Path.Combine(run, "matings.bin"), -1, 12);
            var m = new int[b.Length / 4];
            Buffer.BlockCopy(b, 0, m, 0, m.Length * 4);
            return m;
        }

        static void SpeciateGmm(Lineage L, string run, out int[] species, out List<int> founder, out List<int> spParent)
        {
            GmmState st;
            lock (gmmCache)
            {
                // a new run in the same folder starts over
                if (!gmmCache.TryGetValue(run, out st) || (L.n > 0 && st.nextId != int.MinValue && L.ids[L.n - 1] < st.nextId - 1))
                    gmmCache[run] = st = new GmmState();
            }
            var mat = ReadMatings(run);
            var conv = ReadConverts(run);
            lock (st)
            {
                Label(st, L, mat, conv);
                species = new int[L.n];
                for (int r = 0; r < L.n; r++) species[r] = st.labelOf.TryGetValue(L.ids[r], out int l) ? l : 0;
                founder = new List<int>(); spParent = new List<int>(st.parentLabel);
                foreach (int fid in st.founderId) { int fr = L.Row(fid); founder.Add(fr >= 0 ? fr : 0); }
            }
        }

        /// <summary>Forget a run's labelling (live play keeps its own, in LiveAnalysis).</summary>
        public static void Forget(string run) { lock (gmmCache) gmmCache.Remove(run); }

        static void InitUsable()
        {
            if (usable != null) return;
            var u = new List<int>();
            for (int q = 0; q < NG; q++) if (IS_MIRROR[q] == 0 && HI[q] > LO[q]) u.Add(q);
            usable = u.ToArray();
        }

        /// <summary>Label the animals of L not labelled yet (ids from st.nextId on), running the checks due up to L.end.
        /// mat: matings (tick, a, b) from st.matPtr on; conv: converts (tick, id) from st.convPtr on. A parent is found by
        /// its label (st.labelOf), so it need not be in L.</summary>
        static void Label(GmmState st, Lineage L, int[] mat, int[] conv)
        {
            InitUsable();
            // new converts: one already labelled founds its species now, and takes its young born since (they were
            // labelled before the record was read); one not labelled yet does when its row comes up below
            for (; st.convPtr * 2 + 1 < conv.Length; st.convPtr++)
            {
                int ct = conv[st.convPtr * 2], cid = conv[st.convPtr * 2 + 1];
                if (st.convTick.ContainsKey(cid)) continue;
                st.convTick[cid] = ct;
                if (!st.labelOf.TryGetValue(cid, out int oldLab)) continue;
                int r0 = L.Row(cid);
                int nl = TurnedHunter(st, cid, oldLab, L, r0);
                st.members[oldLab]--; st.members[nl]++;
                if (r0 < 0) continue;
                for (int r = r0 + 1; r < L.n && L.ids[r] < st.nextId; r++)
                {
                    int pid = L.pid[r];
                    if (pid < 0 || !st.labelOf.TryGetValue(pid, out int pl) || pl != nl) continue;
                    if (pid == cid && L.born[r] <= ct) continue;
                    if (st.labelOf.TryGetValue(L.ids[r], out int was)) st.members[was]--;
                    st.labelOf[L.ids[r]] = nl; st.members[nl]++;
                }
            }
            for (int r = 0; r < L.n; r++)
            {
                int id = L.ids[r];
                if (id < st.nextId) continue;
                while (st.nextCheck <= L.born[r]) { Check(st, L, mat, st.nextCheck); st.nextCheck += GmmEvery; }
                int pid = L.pid[r], lab;
                if (pid < 0 || !st.labelOf.TryGetValue(pid, out lab)) lab = RootFor(st, L, r);
                else if (st.convOld.TryGetValue(pid, out int was) && L.born[r] <= st.convTick[pid]) lab = was;   // born before its parent turned (or that tick)
                if (st.convTick.ContainsKey(id) && !st.convOld.ContainsKey(id)) lab = TurnedHunter(st, id, lab, L, r);
                st.labelOf[id] = lab; st.alive.Add(id); st.members[lab]++;
                st.nextId = id + 1;
            }
            while (st.nextCheck <= L.end) { Check(st, L, mat, st.nextCheck); st.nextCheck += GmmEvery; }
        }

        /// <summary>A new label: its founder (and the founder's birth and genome, from its row in L if there).</summary>
        static int NewLabel(GmmState st, int founderId, int parentLabel, Lineage L, int row)
        {
            int lab = st.founderId.Count;
            st.founderId.Add(founderId); st.parentLabel.Add(parentLabel); st.members.Add(0);
            st.founderBorn.Add(row >= 0 ? L.born[row] : 0);
            float[] g = null;
            if (row >= 0) { g = new float[NG]; Array.Copy(L.genes, row * NG, g, 0, NG); }
            st.founderGenes.Add(g);
            return lab;
        }

        static int[] ReadConverts(string run)
        {
            var b = ReadShared(Path.Combine(run, "converts.bin"), -1, 8);
            var c = new int[b.Length / 4];
            Buffer.BlockCopy(b, 0, c, 0, c.Length * 4);
            return c;
        }

        /// <summary>A convert (SimRun.Revive) founds a new species, a branch of its old one (oldLab). Returns the new label.</summary>
        static int TurnedHunter(GmmState st, int id, int oldLab, Lineage L, int row)
        {
            int nl = NewLabel(st, id, oldLab, L, row);
            st.convOld[id] = oldLab; st.labelOf[id] = nl;
            st.cand.Remove(oldLab);
            st.log.Add($"t={st.convTick[id]}: #{id} of species {oldLab} turned hunter: species {nl}");
            return nl;
        }

        static int DietClass(double d) => d < 0.35 ? 0 : d > 0.65 ? 2 : 1;

        static int RootFor(GmmState st, Lineage L, int r)
        {
            double hue = L.genes[r * NG + G_SIG_HUE]; int diet = DietClass(L.genes[r * NG + 7]);
            for (int q = 0; q < st.roots.Count; q++)
            {
                double d = Math.Abs(hue - st.rootHue[q]) % 1.0; d = Math.Min(d, 1.0 - d);
                if (d < RootHue && diet == st.rootDiet[q]) return st.roots[q];
            }
            int lab = NewLabel(st, L.ids[r], -1, L, r);
            st.roots.Add(lab); st.rootHue.Add(hue); st.rootDiet.Add(diet);
            return lab;
        }

        static double[] Vec(Lineage L, int r)
        {
            var v = new double[usable.Length];
            for (int j = 0; j < usable.Length; j++) { int q = usable[j]; v[j] = (L.genes[r * NG + q] - LO[q]) / (HI[q] - LO[q]); }
            return v;
        }

        static double Dist(double[] a, double[] b) { double s = 0; for (int j = 0; j < a.Length; j++) { double e = a[j] - b[j]; s += e * e; } return Math.Sqrt(s); }

        static void Check(GmmState st, Lineage L, int[] mat, int T)
        {
            // who is alive at T, by species
            var gone = new List<int>();
            var by = new Dictionary<int, List<int>>();
            foreach (int id in st.alive)
            {
                int r = L.Row(id);
                if (r < 0 || (!L.alive[r] && L.died[r] <= T)) { gone.Add(id); continue; }
                if (L.born[r] > T) continue;

                int lab = st.labelOf[id];
                if (!by.TryGetValue(lab, out var list)) by[lab] = list = new List<int>();
                list.Add(id);
            }
            foreach (int id in gone) st.alive.Remove(id);
            // the matings since the last check
            int m0 = st.matPtr, m1 = m0;
            while (m1 * 3 + 2 < mat.Length && mat[m1 * 3] <= T) m1++;
            st.matPtr = m1;
            foreach (var kv in by)
            {
                int lab = kv.Key; var ids = kv.Value;
                if (ids.Count < 2 * GmmMinSize) { st.cand.Remove(lab); continue; }
                ids.Sort();
                var rng = new Random(T * 31 + lab * 7919);
                var pts = ids;
                if (ids.Count > GmmMaxPoints)
                {
                    pts = new List<int>(GmmMaxPoints);
                    for (int i = 0; i < GmmMaxPoints; i++) pts.Add(ids[(int)((long)i * ids.Count / GmmMaxPoints)]);
                }
                var X = new double[pts.Count][];
                for (int i = 0; i < pts.Count; i++) X[i] = Vec(L, L.Row(pts[i]));
                var Z = SpeciesGmm.Pca(X, GmmDims, rng);
                var best = SpeciesGmm.Best(Z, 3, rng, out var all);
                if (best.k == 1) { st.cand.Remove(lab); continue; }
                // the two-cluster fit is the candidate split: its halves' centres in genome space
                var two = all[1];
                int D = usable.Length;
                var A = new double[D]; var B = new double[D]; int na = 0, nb = 0;
                for (int i = 0; i < pts.Count; i++)
                {
                    var t = two.label[i] == 0 ? A : B;
                    for (int j = 0; j < D; j++) t[j] += X[i][j];
                    if (two.label[i] == 0) na++; else nb++;
                }
                if (na == 0 || nb == 0) { st.cand.Remove(lab); continue; }
                for (int j = 0; j < D; j++) { A[j] /= na; B[j] /= nb; }
                // the same two clusters as last time? (match centres, either way round)
                double sep = Dist(A, B);
                if (st.cand.TryGetValue(lab, out var c))
                {
                    double same = Dist(A, c.a) + Dist(B, c.b), swap = Dist(A, c.b) + Dist(B, c.a);
                    if (swap < same) { var tmp = A; A = B; B = tmp; same = swap; }
                    c.streak = same < sep ? c.streak + 1 : 1;
                    c.a = A; c.b = B;
                }
                else st.cand[lab] = c = new Cand { a = A, b = B, streak = 1 };
                // every member to the nearer centre; sizes and cross-matings
                var side = new Dictionary<int, int>(ids.Count);
                int nA = 0, nB = 0;
                foreach (int id in ids)
                {
                    var v = Vec(L, L.Row(id));
                    int s = Dist(v, A) <= Dist(v, B) ? 0 : 1;
                    side[id] = s; if (s == 0) nA++; else nB++;
                }
                int tot = 0, cross = 0;
                for (int m = m0; m < m1; m++)
                    if (side.TryGetValue(mat[m * 3 + 1], out int sa) && side.TryGetValue(mat[m * 3 + 2], out int sb)) { tot++; if (sa != sb) cross++; }
                int small = Math.Min(nA, nB);
                bool big = small >= GmmMinSize && small >= GmmMinFrac * ids.Count;
                bool apart = tot >= GmmMinMatings && cross < GmmMaxCross * tot;
                if (c.streak < GmmPersist || !big || !apart) continue;
                // split: the smaller half is a new species
                int newSide = nA <= nB ? 0 : 1, first = int.MaxValue;
                foreach (var kv2 in side) if (kv2.Value == newSide) first = Math.Min(first, kv2.Key);
                int newLab = NewLabel(st, first, lab, L, L.Row(first));
                foreach (var kv2 in side) if (kv2.Value == newSide) { st.labelOf[kv2.Key] = newLab; st.members[lab]--; st.members[newLab]++; }
                st.cand.Remove(lab);
                st.log.Add($"t={T}: species {lab} split ({ids.Count} alive: {small} became species {newLab}; k={best.k} by BIC, {GmmPersist}+ checks, {cross}/{tot} matings across)");
            }
        }
    }
}
