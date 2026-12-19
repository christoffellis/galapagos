// Species from genome clusters (runs with the mating signal): every GmmEvery ticks ("every few generations") each
// species' living members are clustered (SpeciesGmm: normalised genomes -> top principal components -> Gaussian
// mixtures of 1, 2 and 3 clusters, the best by BIC). When more than one cluster wins, each cluster of the 2- and
// 3-cluster fits against the rest is a possible split, and the one whose sides mate across least is the candidate
// (clusters often follow variation the species still mates across freely). A species splits in two only when
//   - the same candidate has stood GmmPersist checks in a row (its sides' centres match up),
//   - both sides are big enough (GmmMinFrac of the species and GmmMinSize animals), and
//   - the two rarely mate: the matings across since the last check are under GmmMaxCross of what random mating
//     would give (2pq of the matings among its members).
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
        // GmmMaxCross: the most matings across a split, as a share of what random mating would give; GmmMinExpect: the
        // fewest matings across that random mating would give for the split to be judged at all
        public const double GmmMinFrac = 0.15, GmmMaxCross = 0.30, GmmMinExpect = 8, RootHue = 0.1;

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

        /// <summary>Debugging: told each species check that got as far as a candidate split (null: off).</summary>
        public static Action<string> GmmTrace;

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
            // (not the form genes: neutral looks, they would only add drift noise to the split)
            for (int q = 0; q < NG; q++) if (IS_MIRROR[q] == 0 && IS_FORM[q] == 0 && HI[q] > LO[q]) u.Add(q);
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
                int n = ids.Count, D = usable.Length;
                var V = new double[n][];
                var at = new Dictionary<int, int>(n);
                for (int i = 0; i < n; i++) { V[i] = Vec(L, L.Row(ids[i])); at[ids[i]] = i; }
                // the matings since the last check between two members
                var pa = new List<int>(); var pb = new List<int>();
                for (int m = m0; m < m1; m++)
                    if (at.TryGetValue(mat[m * 3 + 1], out int ia) && at.TryGetValue(mat[m * 3 + 2], out int ib)) { pa.Add(ia); pb.Add(ib); }
                int tot = pa.Count;
                // the candidate splits: each cluster of the 2- and 3-cluster fits against the rest of the species (members
                // go to the nearest cluster centre in genome space). Clusters often follow some variation the species
                // still mates across freely, so the candidate is the one whose sides mate across least, measured
                // against random mating (which would give 2pq of the matings across). One that carries on last check's
                // candidate (its sides' centres match up, either way round) and is still apart comes first, so two
                // splits that are both real don't keep resetting each other's streak.
                st.cand.TryGetValue(lab, out var prev);
                int[] side = null; int nA = 0, nB = 0, cross = 0, fromK = 0; double ratio = double.MaxValue, sep = 0;
                double[] A = null, B = null; bool cont = false;
                for (int k = 2; k <= 3; k++)
                {
                    var f = all[k - 1];
                    var cen = new double[k][]; var cnt = new int[k];
                    for (int q = 0; q < k; q++) cen[q] = new double[D];
                    for (int i = 0; i < pts.Count; i++) { cnt[f.label[i]]++; for (int j = 0; j < D; j++) cen[f.label[i]][j] += X[i][j]; }
                    if (Array.IndexOf(cnt, 0) >= 0) continue;
                    for (int q = 0; q < k; q++) for (int j = 0; j < D; j++) cen[q][j] /= cnt[q];
                    var near = new int[n];
                    for (int i = 0; i < n; i++)
                    {
                        double bd = double.MaxValue;
                        for (int q = 0; q < k; q++) { double d = Dist(V[i], cen[q]); if (d < bd) { bd = d; near[i] = q; } }
                    }
                    for (int g = 0; g < (k == 2 ? 1 : k); g++)
                    {
                        int a = 0; foreach (int q in near) if (q == g) a++;
                        int sm = Math.Min(a, n - a);
                        if (sm < GmmMinSize || sm < GmmMinFrac * n) continue;
                        int x = 0; for (int m = 0; m < tot; m++) if ((near[pa[m]] == g) != (near[pb[m]] == g)) x++;
                        double p = a / (double)n, expect = 2 * p * (1 - p) * tot;
                        if (expect < GmmMinExpect) continue;                 // too few matings to tell
                        double r = x / expect;
                        // its sides' centres in genome space; does it carry on last check's candidate?
                        var ca = new double[D]; var cb = new double[D];
                        for (int i = 0; i < n; i++) { var t = near[i] == g ? ca : cb; for (int j = 0; j < D; j++) t[j] += V[i][j]; }
                        for (int j = 0; j < D; j++) { ca[j] /= a; cb[j] /= n - a; }
                        double s = Dist(ca, cb); bool cn = false;
                        if (prev != null)
                        {
                            double same = Dist(ca, prev.a) + Dist(cb, prev.b), swap = Dist(ca, prev.b) + Dist(cb, prev.a);
                            if (swap < same) { var tmp = ca; ca = cb; cb = tmp; same = swap; }
                            cn = same < s && r < GmmMaxCross;
                        }
                        if (side != null && (cont && !cn || cont == cn && r >= ratio)) continue;
                        ratio = r; cross = x; nA = a; nB = n - a; fromK = k; A = ca; B = cb; sep = s; cont = cn;
                        side = new int[n]; for (int i = 0; i < n; i++) side[i] = near[i] == g ? 0 : 1;
                    }
                }
                if (side == null) { st.cand.Remove(lab); continue; }
                // the same split as last time? (A and B are already matched to its sides)
                var c = prev;
                if (c != null)
                {
                    c.streak = Dist(A, c.a) + Dist(B, c.b) < sep ? c.streak + 1 : 1;
                    c.a = A; c.b = B;
                }
                else st.cand[lab] = c = new Cand { a = A, b = B, streak = 1 };
                int small = Math.Min(nA, nB);
                bool apart = ratio < GmmMaxCross;
                GmmTrace?.Invoke($"t={T} sp {lab}: n {n} k {best.k} (split from k={fromK}) streak {c.streak} sides {nA}/{nB} sep {sep:0.000} cross {cross}/{tot} = {ratio:0.00} of random");
                if (c.streak < GmmPersist || !apart) continue;
                // split: the smaller side is a new species
                int newSide = nA <= nB ? 0 : 1, first = int.MaxValue;
                for (int i = 0; i < n; i++) if (side[i] == newSide) first = Math.Min(first, ids[i]);
                int newLab = NewLabel(st, first, lab, L, L.Row(first));
                for (int i = 0; i < n; i++) if (side[i] == newSide) { st.labelOf[ids[i]] = newLab; st.members[lab]--; st.members[newLab]++; }
                st.cand.Remove(lab);
                st.log.Add($"t={T}: species {lab} split ({n} alive: {small} became species {newLab}; k={fromK} fit, {GmmPersist}+ checks, {cross}/{tot} matings across = {ratio:0.00} of random)");
            }
        }
    }
}
