// Species from genome clusters (runs with the mating signal): every GmmEvery ticks ("every few generations") each
// species' living members are clustered (SpeciesGmm: normalised genomes -> top principal components -> Gaussian
// mixtures of 1, 2 and 3 clusters, the best by BIC). A species splits in two only when
//   - more than one cluster has won GmmPersist checks in a row (the same two clusters: their centres match up),
//   - both halves are big enough (GmmMinFrac of the species and GmmMinSize animals), and
//   - the two rarely mate: under GmmMaxCross of the matings among its members since the last check cross between them.
// The smaller half becomes a new species (its earliest-born member stands as its founder); everyone born afterwards
// takes its parent's species. The starting animals form one root species per founding kind (their signal hue and diet).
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

        sealed class Cand { public double[] a, b; public int streak; }

        sealed class GmmState
        {
            public int nextCheck = GmmEvery, nextId = int.MinValue, matPtr;
            public readonly Dictionary<int, int> labelOf = new Dictionary<int, int>();
            public readonly List<int> founderId = new List<int>(), parentLabel = new List<int>(), roots = new List<int>();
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
            if (usable == null)
            {
                var u = new List<int>();
                for (int q = 0; q < NG; q++) if (IS_MIRROR[q] == 0 && HI[q] > LO[q]) u.Add(q);
                usable = u.ToArray();
            }
            var mat = ReadMatings(run);
            int maxId = L.n > 0 ? L.ids[L.n - 1] : 0;
            var rowOf = new int[maxId + 1];
            for (int i = 0; i <= maxId; i++) rowOf[i] = -1;
            for (int r = 0; r < L.n; r++) rowOf[L.ids[r]] = r;
            lock (st)
            {
                for (int r = 0; r < L.n; r++)
                {
                    int id = L.ids[r];
                    if (id < st.nextId) continue;
                    while (st.nextCheck <= L.born[r]) { Check(st, L, rowOf, mat, st.nextCheck); st.nextCheck += GmmEvery; }
                    int p = L.prow[r], lab;
                    if (p < 0 || !st.labelOf.TryGetValue(L.ids[p], out lab)) lab = RootFor(st, L, r);
                    st.labelOf[id] = lab; st.alive.Add(id);
                    st.nextId = id + 1;
                }
                while (st.nextCheck <= L.end) { Check(st, L, rowOf, mat, st.nextCheck); st.nextCheck += GmmEvery; }
                species = new int[L.n];
                for (int r = 0; r < L.n; r++) species[r] = st.labelOf.TryGetValue(L.ids[r], out int l) ? l : 0;
                founder = new List<int>(); spParent = new List<int>(st.parentLabel);
                foreach (int fid in st.founderId) founder.Add(fid >= 0 && fid <= maxId && rowOf[fid] >= 0 ? rowOf[fid] : 0);
            }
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
            int lab = st.founderId.Count;
            st.founderId.Add(L.ids[r]); st.parentLabel.Add(-1);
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

        static void Check(GmmState st, Lineage L, int[] rowOf, int[] mat, int T)
        {
            // who is alive at T, by species
            var gone = new List<int>();
            var by = new Dictionary<int, List<int>>();
            foreach (int id in st.alive)
            {
                int r = id < rowOf.Length ? rowOf[id] : -1;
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
                for (int i = 0; i < pts.Count; i++) X[i] = Vec(L, rowOf[pts[i]]);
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
                    var v = Vec(L, rowOf[id]);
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
                int newSide = nA <= nB ? 0 : 1, newLab = st.founderId.Count, first = int.MaxValue;
                foreach (var kv2 in side) if (kv2.Value == newSide) { st.labelOf[kv2.Key] = newLab; first = Math.Min(first, kv2.Key); }
                st.founderId.Add(first); st.parentLabel.Add(lab);
                st.cand.Remove(lab);
                st.log.Add($"t={T}: species {lab} split ({ids.Count} alive: {small} became species {newLab}; k={best.k} by BIC, {GmmPersist}+ checks, {cross}/{tot} matings across)");
            }
        }
    }
}
