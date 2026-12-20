// The planet's land and water (port of planet_water.py), on a cube-map grid of about WRES-unit cells.
//
// Land: tectonic plates drift; where they push together mountain ranges rise along the boundary (ridged, with
// peaks and passes), where they pull apart rift valleys open; plates sit at different heights, with rolling hills
// on top; a big volcanic caldera with a resurgent dome: the great lake and its island.
// Water: the land is filled the way water would fill it (priority flood); flow accumulates downstream; where enough
// has gathered a river runs; lakes are the bigger filled basins.
// Life of the water (one step per epoch): rivers meander across flat lowland (cutting off oxbows), lakes rise and
// fall on their own cycles, dams form on rivers and flood back up the valley.
using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace EvolutionReplay.Sim
{
    public sealed class PlanetWater : IDisposable
    {
        public const double WRES = 2.0;
        public static readonly int NW = (int)Math.Round(SimPlanet.R * Math.PI / 2 / WRES);   // cells along a face edge (248)
        const double DS = 1.5, MEANDER_MAX = 0.25, CUT_GAP = 20.0;
        public const int K = 1, S = 2 * K + 1, TW = S * S;   // every use is the 8 cells round (the table is walked out to 3: see NeighbourTable)
        static readonly int[] NB8 = BuildNb8();
        static int[] BuildNb8()
        {
            var l = new List<int>();
            for (int ox = -1; ox <= 1; ox++) for (int oy = -1; oy <= 1; oy++) if (ox != 0 || oy != 0) l.Add((ox + K) * S + (oy + K));
            return l.ToArray();
        }

        public sealed class Lake { public int[] cells; public double spill, bottom; public double[] centre; public int area; }
        public sealed class River { public double[] pts; public double phase; public bool toSea; public double cAmp, cPeriod, cPhase; public int Count => pts.Length / 3;
            /// <summary>Water gathered on top of the land's own (acc), growing to this at the mouth: a river the player made
            /// (SimRun.AddRiver) carries it, so it isn't a trickle where the land itself gathers little. 0 for the land's own rivers.</summary>
            public double flow; }
        sealed class Oxbow { public double[] pts, w, lev; public double dry; }
        sealed class Dam { public int river; public double[] p; public double baseH, H, reach, fill; public int age, life; }

        public int nc;
        public double[] C;                   // cell centres, 3 per cell
        public int[] T;                      // neighbour table, TW per cell
        NativeArray<double> nC; NativeArray<int> nT;
        NativeArray<int> nRevStart, nRev;    // who reads each cell: the cells with it among their 8 neighbours (RelaxJob)
        public double[] E;                   // ground elevation per cell
        public double[] G;                   // uphill gradient, 3 per cell
        // the volcanoes built into the land (SimRun.ShapeVolcanoes, once a planet): their vents, crater floors and rims
        public int[] volcanoVents; public int[][] volcanoCrater, volcanoRim;
        /// <summary>The gradient again, after E has been reshaped.</summary>
        public void Regrade() => G = Gradient(E);

        /// <summary>The gradient again at these cells only (and nothing else), after the player reshaped the land there
        /// (SimRun.Terra): pass the reshaped cells and their neighbours.</summary>
        public void RegradeCells(List<int> cells)
        {
            foreach (int i in cells)
            {
                double gx = 0, gy = 0, gz = 0; int m = 0;
                for (int ox = -1; ox <= 1; ox++)
                    for (int oy = -1; oy <= 1; oy++)
                    {
                        int j = T[i * TW + (ox + K) * S + (oy + K)];
                        if (j < 0 || j == i) continue;
                        double dx = C[j * 3] - C[i * 3], dy = C[j * 3 + 1] - C[i * 3 + 1], dz = C[j * 3 + 2] - C[i * 3 + 2];
                        double w = (E[j] - E[i]) / (dx * dx + dy * dy + dz * dz);
                        gx += w * dx; gy += w * dy; gz += w * dz; m++;
                    }
                G[i * 3] = m > 0 ? gx * 2 / m : 0; G[i * 3 + 1] = m > 0 ? gy * 2 / m : 0; G[i * 3 + 2] = m > 0 ? gz * 2 / m : 0;
            }
        }

        /// <summary>The sea after the land at these cells was reshaped: sea floor raised above the water becomes land, and
        /// land dug below sea level next to the sea floods (on through any low ground it opens up to).</summary>
        public void ReflowSea(List<int> cells)
        {
            var q = new List<int>();
            foreach (int c in cells)
            {
                if (ocean[c] && E[c] > 0.05) ocean[c] = false;
                else if (!ocean[c] && E[c] < 0.0)
                    for (int n = 0; n < TW; n++) { int j = T[c * TW + n]; if (j >= 0 && ocean[j]) { ocean[c] = true; q.Add(c); break; } }
            }
            for (int h = 0; h < q.Count && q.Count < nc; h++)
            {
                int c = q[h];
                for (int n = 0; n < TW; n++)
                {
                    int j = T[c * TW + n];
                    if (j < 0 || ocean[j] || E[j] >= 0.0 || island[j]) continue;
                    ocean[j] = true; q.Add(j);
                }
            }
        }

        /// <summary>A river the player laid (SimRun.AddRiver): its line from spring to mouth (sim space, 3 per point; resampled
        /// and put on the sphere here), carrying flow on top of what the land gathers. It meanders, dries and floods from
        /// now on like the land's own.</summary>
        public River AddRiver(double[] pts, double flow, uint seed)
        {
            var P = Resample(pts);
            var r = new SimRng(seed);
            var s = new River { pts = P, phase = r.Uniform(0, 6.28), toSea = ocean[CellOfPt(P, P.Length / 3 - 1)],
                                cAmp = r.Uniform(0.2, 0.45), cPeriod = r.Uniform(60, 140), cPhase = r.Uniform(0, 6.28), flow = flow };
            rivers.Add(s);
            return s;
        }
        public double[] acc; public int[] down;
        public bool[] ocean, island;
        public readonly List<Lake> lakes = new List<Lake>();
        public readonly List<River> rivers = new List<River>();
        readonly List<Oxbow> oxbows = new List<Oxbow>();
        readonly List<Dam> dams = new List<Dam>();
        public readonly List<List<double[]>> damLog = new List<List<double[]>> { new List<double[]>() };
        double[][] lakeCycle; double[] levels;
        public int epoch, cutoffs, damsMade;
        public double[] calderaCentre; public double calderaR;
        int[] mark; int markGen;   // visited stamps for flood fills

        // ---------------------------------------------------------------- small vector helpers
        static double Dot(double[] a, int ia, double[] b, int ib) => a[ia] * b[ib] + a[ia + 1] * b[ib + 1] + a[ia + 2] * b[ib + 2];
        double Dist(int c, double x, double y, double z) { double a = C[c * 3] - x, b = C[c * 3 + 1] - y, d = C[c * 3 + 2] - z; return Math.Sqrt(a * a + b * b + d * d); }
        static void Frame(double[] c, out double[] n, out double[] e, out double[] g)
        {
            double l = Math.Sqrt(c[0] * c[0] + c[1] * c[1] + c[2] * c[2]);
            n = new[] { c[0] / l, c[1] / l, c[2] / l };
            e = new[] { -n[1], n[0], 0.0 };                         // cross((0,0,1), n)
            double el = Math.Sqrt(e[0] * e[0] + e[1] * e[1]);
            if (el < 1e-6) { e = new[] { 1.0, 0, 0 }; el = 1; }
            e[0] /= el; e[1] /= el; e[2] /= el;
            g = new[] { n[1] * e[2] - n[2] * e[1], n[2] * e[0] - n[0] * e[2], n[0] * e[1] - n[1] * e[0] };
        }
        static double[] RandomPoint(SimRng rng)
        {
            double x = rng.Normal(), y = rng.Normal(), z = rng.Normal(), l = Math.Sqrt(x * x + y * y + z * z);
            return new[] { x / l, y / l, z / l };
        }
        static void Onto(double[] P)
        {
            for (int i = 0; i < P.Length; i += 3)
            {
                double l = Math.Sqrt(P[i] * P[i] + P[i + 1] * P[i + 1] + P[i + 2] * P[i + 2]);
                double k = SimPlanet.R / l; P[i] *= k; P[i + 1] *= k; P[i + 2] *= k;
            }
        }
        static double[] Resample(double[] P, double ds = DS)
        {
            int n = P.Length / 3;
            var s = new double[n];
            for (int i = 1; i < n; i++)
            {
                double a = P[i * 3] - P[i * 3 - 3], b = P[i * 3 + 1] - P[i * 3 - 2], c = P[i * 3 + 2] - P[i * 3 - 1];
                s[i] = s[i - 1] + Math.Sqrt(a * a + b * b + c * c);
            }
            int m = Math.Max(2, (int)(s[n - 1] / ds) + 1);
            var Q = new double[m * 3];
            int j = 0;
            for (int q = 0; q < m; q++)
            {
                double t = m == 1 ? 0 : s[n - 1] * q / (m - 1);
                while (j < n - 2 && s[j + 1] < t) j++;
                double span = s[Math.Min(j + 1, n - 1)] - s[j];
                double f = span > 0 ? Math.Min(1, Math.Max(0, (t - s[j]) / span)) : 0;
                int a = j * 3, b = Math.Min(j + 1, n - 1) * 3;
                for (int k = 0; k < 3; k++) Q[q * 3 + k] = P[a + k] + (P[b + k] - P[a + k]) * f;
            }
            Onto(Q);
            return Q;
        }
        int CellOfPt(double[] P, int i) => SimPlanet.CellOf(P[i * 3], P[i * 3 + 1], P[i * 3 + 2], NW);

        // ---------------------------------------------------------------- noise
        static double Hash(double x, double y, double z) { double h = Math.Sin(x * 127.1 + y * 311.7 + z * 74.7) * 43758.5453; return h - Math.Floor(h); }
        static double VNoise(double x, double y, double z)
        {
            double ix = Math.Floor(x), iy = Math.Floor(y), iz = Math.Floor(z);
            double fx = x - ix, fy = y - iy, fz = z - iz;
            double ux = fx * fx * (3 - 2 * fx), uy = fy * fy * (3 - 2 * fy), uz = fz * fz * (3 - 2 * fz);
            double v = 0;
            for (int a = 0; a < 2; a++) for (int b = 0; b < 2; b++) for (int c = 0; c < 2; c++)
                    v += (a == 1 ? ux : 1 - ux) * (b == 1 ? uy : 1 - uy) * (c == 1 ? uz : 1 - uz) * Hash(ix + a, iy + b, iz + c);
            return v;
        }
        double[] Fbm(double scale, int octaves, double seed)
        {
            var o = new double[nc];
            System.Threading.Tasks.Parallel.For(0, nc, i =>
            {
                double x = C[i * 3] / scale + seed, y = C[i * 3 + 1] / scale - seed, z = C[i * 3 + 2] / scale + 0.5 * seed;
                double v = 0, a = 1, tot = 0;
                for (int k = 0; k < octaves; k++) { v += a * VNoise(x, y, z); tot += a; x *= 2.03; y *= 2.03; z *= 2.03; a *= 0.5; }
                o[i] = v / tot;
            });
            return o;
        }
        double[] Ridged(double scale, int octaves, double seed)
        {
            var o = new double[nc];
            System.Threading.Tasks.Parallel.For(0, nc, i =>
            {
                double x = C[i * 3] / scale + seed, y = C[i * 3 + 1] / scale + 2 * seed, z = C[i * 3 + 2] / scale - seed;
                double v = 0, a = 1, tot = 0;
                for (int k = 0; k < octaves; k++) { double r = 1 - Math.Abs(VNoise(x, y, z) * 2 - 1); v += a * r * r; tot += a; x *= 2.1; y *= 2.1; z *= 2.1; a *= 0.5; }
                o[i] = v / tot;
            });
            return o;
        }

        // ---------------------------------------------------------------- graph kernels (Burst)
        /// <summary>Graph relaxation: forward and backward sweeps until a whole pass changes nothing. Only cells with a
        /// neighbour that changed since they were last looked at are looked at again (a cell whose neighbours are as they
        /// were can't change), in the same sweep order, so the result is exactly that of sweeping every cell every time
        /// (which took ~1.6 s a field on the planet; most passes only move a thin front).</summary>
        [BurstCompile]
        struct RelaxJob : IJob
        {
            [ReadOnly] public NativeArray<bool> src; [ReadOnly] public NativeArray<double> C; [ReadOnly] public NativeArray<int> T;
            [ReadOnly] public NativeArray<int> revStart, rev;
            public NativeArray<int> near; public NativeArray<double> d;
            public void Execute()
            {
                int n = src.Length;
                var dirty = new NativeArray<bool>(n, Allocator.Temp);
                for (int i = 0; i < n; i++) { near[i] = src[i] ? i : -1; d[i] = src[i] ? 0.0 : 1e9; dirty[i] = true; }
                bool changed = true;
                while (changed)
                {
                    changed = false;
                    for (int sweep = 0; sweep < 2; sweep++)
                        for (int a = 0; a < n; a++)
                        {
                            int i = sweep == 0 ? a : n - 1 - a;
                            if (!dirty[i]) continue;
                            dirty[i] = false;
                            bool mine = false;
                            for (int ox = -1; ox <= 1; ox++)
                                for (int oy = -1; oy <= 1; oy++)
                                {
                                    int j = T[i * TW + (ox + K) * S + (oy + K)];
                                    if (j < 0 || near[j] < 0) continue;
                                    int s = near[j];
                                    double x = C[i * 3] - C[s * 3], y = C[i * 3 + 1] - C[s * 3 + 1], z = C[i * 3 + 2] - C[s * 3 + 2];
                                    double dd = math.sqrt(x * x + y * y + z * z);
                                    if (dd < d[i] - 1e-6) { d[i] = dd; near[i] = s; mine = true; }
                                }
                            if (!mine) continue;
                            changed = true;
                            for (int r = revStart[i]; r < revStart[i + 1]; r++) if (rev[r] != i) dirty[rev[r]] = true;
                        }
                }
                dirty.Dispose();
            }
        }

        /// <summary>Set while a viewer builds the planet on a worker thread (EvoReplayDirector's loader): runs a piece of
        /// work on the main thread and waits for it. Only the Burst jobs and their native memory need the main thread; the
        /// rest of the build is plain C# and runs where it's called.</summary>
        public static Action<Action> OnMain;
        /// <summary>Likewise for a job: start schedules it (main thread), finish copies its results out and frees its
        /// memory (main thread, once it's done). The main thread keeps drawing while it runs on the job workers.</summary>
        public static Action<Func<JobHandle>, Action> OnMainJob;
        /// <summary>This planet's own hook (SimRun's water epoch, worked out on a worker thread ahead of time); before OnMainJob.</summary>
        public Action<Func<JobHandle>, Action> jobHook;
        static void Main(Action a) { var m = OnMain; if (m != null) m(a); else a(); }
        static void RunJob(Func<JobHandle> start, Action finish)
        {
            var m = OnMainJob;
            if (m != null) m(start, finish);
            else { start().Complete(); finish(); }
        }

        /// <summary>Nearest source cell for every cell (graph relaxation over the 8 neighbours), and the distance.</summary>
        public void Relax(bool[] src, out int[] near, out double[] d)
        {
            var r = RelaxAll(src);
            near = r[0].near; d = r[0].d;
        }

        /// <summary>Relax for several source sets at once: their jobs run side by side on the job workers.</summary>
        (int[] near, double[] d)[] RelaxAll(params bool[][] srcs)
        {
            int m = srcs.Length;
            var res = new (int[] near, double[] d)[m];
            var nsrc = new NativeArray<bool>[m]; var nn = new NativeArray<int>[m]; var nd = new NativeArray<double>[m];
            var hook = jobHook;
            (hook ?? RunJob)(() =>
            {
                var hs = new NativeArray<JobHandle>(m, Allocator.Temp);
                for (int q = 0; q < m; q++)
                {
                    nsrc[q] = new NativeArray<bool>(srcs[q], Allocator.Persistent);
                    nn[q] = new NativeArray<int>(nc, Allocator.Persistent); nd[q] = new NativeArray<double>(nc, Allocator.Persistent);
                    hs[q] = new RelaxJob { src = nsrc[q], C = nC, T = nT, revStart = nRevStart, rev = nRev, near = nn[q], d = nd[q] }.Schedule();
                }
                var all = JobHandle.CombineDependencies(hs);
                hs.Dispose();
                return all;
            }, () =>
            {
                for (int q = 0; q < m; q++)
                {
                    res[q] = (nn[q].ToArray(), nd[q].ToArray());
                    nsrc[q].Dispose(); nn[q].Dispose(); nd[q].Dispose();
                }
            });
            return res;
        }

        [BurstCompile]
        struct SmoothJob : IJob
        {
            public NativeArray<double> E, F; [ReadOnly] public NativeArray<int> T; public int iters; public double amount;
            public void Execute()
            {
                int n = E.Length;
                for (int it = 0; it < iters; it++)
                {
                    F.CopyFrom(E);
                    for (int i = 0; i < n; i++)
                    {
                        double s = 0; int m = 0;
                        for (int ox = -1; ox <= 1; ox++)
                            for (int oy = -1; oy <= 1; oy++)
                            {
                                int j = T[i * TW + (ox + K) * S + (oy + K)];
                                if (j >= 0 && j != i) { s += F[j]; m++; }
                            }
                        if (m > 0) E[i] = F[i] + (s / m - F[i]) * amount;
                    }
                }
            }
        }

        void Smooth(double[] E_, int iters, double amount)
        {
            NativeArray<double> e = default, f = default;
            RunJob(() =>
            {
                e = new NativeArray<double>(E_, Allocator.Persistent); f = new NativeArray<double>(nc, Allocator.Persistent);
                return new SmoothJob { E = e, F = f, T = nT, iters = iters, amount = amount }.Schedule();
            }, () => { e.CopyTo(E_); e.Dispose(); f.Dispose(); });
        }

        // min-heap of (key, cell), ties broken by cell (as Python's heapq on tuples)
        sealed class Heap
        {
            double[] k = new double[1024]; int[] v = new int[1024]; int n;
            public int Count => n;
            static bool Less(double ka, int va, double kb, int vb) => ka < kb || (ka == kb && va < vb);
            public void Push(double key, int val)
            {
                if (n == k.Length) { Array.Resize(ref k, n * 2); Array.Resize(ref v, n * 2); }
                int i = n++;
                while (i > 0) { int p = (i - 1) >> 1; if (!Less(key, val, k[p], v[p])) break; k[i] = k[p]; v[i] = v[p]; i = p; }
                k[i] = key; v[i] = val;
            }
            public int Pop()
            {
                int top = v[0]; n--;
                double key = k[n]; int val = v[n]; int i = 0;
                while (true)
                {
                    int c = 2 * i + 1; if (c >= n) break;
                    if (c + 1 < n && Less(k[c + 1], v[c + 1], k[c], v[c])) c++;
                    if (!Less(k[c], v[c], key, val)) break;
                    k[i] = k[c]; v[i] = v[c]; i = c;
                }
                if (n > 0) { k[i] = key; v[i] = val; }
                return top;
            }
        }

        /// <summary>Fill every basin to its spill point, everything draining to the sea (the seed cells, at sea level).</summary>
        double[] PriorityFloodMulti(double[] E_, bool[] seed)
        {
            var F = (double[])E_.Clone();
            var closed = new bool[nc];
            var h = new Heap();
            for (int i = 0; i < nc; i++) if (seed[i]) { closed[i] = true; F[i] = 0.0; h.Push(0.0, i); }
            while (h.Count > 0)
            {
                int c = h.Pop();
                for (int ox = -1; ox <= 1; ox++)
                    for (int oy = -1; oy <= 1; oy++)
                    {
                        int j = T[c * TW + (ox + K) * S + (oy + K)];
                        if (j < 0 || closed[j]) continue;
                        closed[j] = true;
                        F[j] = Math.Max(E_[j], F[c] + 1e-4);
                        h.Push(F[j], j);
                    }
            }
            return F;
        }

        int[] Steepest(double[] E_)
        {
            var d = new int[nc];
            for (int i = 0; i < nc; i++)
            {
                int best = i; double be = E_[i];
                for (int ox = -1; ox <= 1; ox++)
                    for (int oy = -1; oy <= 1; oy++)
                    {
                        int j = T[i * TW + (ox + K) * S + (oy + K)];
                        if (j >= 0 && E_[j] < be) { be = E_[j]; best = j; }
                    }
                d[i] = best;
            }
            return d;
        }

        double[] Gradient(double[] E_)
        {
            var g = new double[nc * 3];
            for (int i = 0; i < nc; i++)
            {
                double gx = 0, gy = 0, gz = 0; int m = 0;
                for (int ox = -1; ox <= 1; ox++)
                    for (int oy = -1; oy <= 1; oy++)
                    {
                        int j = T[i * TW + (ox + K) * S + (oy + K)];
                        if (j < 0 || j == i) continue;
                        double dx = C[j * 3] - C[i * 3], dy = C[j * 3 + 1] - C[i * 3 + 1], dz = C[j * 3 + 2] - C[i * 3 + 2];
                        double w = (E_[j] - E_[i]) / (dx * dx + dy * dy + dz * dz);
                        gx += w * dx; gy += w * dy; gz += w * dz; m++;
                    }
                if (m > 0) { g[i * 3] = gx * 2 / m; g[i * 3 + 1] = gy * 2 / m; g[i * 3 + 2] = gz * 2 / m; }
            }
            return g;
        }

        /// <summary>Connected groups of true cells (8-neighbours), in cell order.</summary>
        List<int[]> Components(bool[] mask)
        {
            var label = new int[nc]; for (int i = 0; i < nc; i++) label[i] = -1;
            var groups = new List<int[]>();
            var stack = new Stack<int>();
            for (int c = 0; c < nc; c++)
            {
                if (!mask[c] || label[c] >= 0) continue;
                var g = new List<int> { c }; label[c] = groups.Count; stack.Push(c);
                while (stack.Count > 0)
                {
                    int x = stack.Pop();
                    foreach (int k in NB8)
                    {
                        int j = T[x * TW + k];
                        if (j >= 0 && mask[j] && label[j] < 0) { label[j] = groups.Count; stack.Push(j); g.Add(j); }
                    }
                }
                groups.Add(g.ToArray());
            }
            return groups;
        }

        static double Percentile(List<double> v, double q)
        {
            v.Sort();
            double r = q / 100.0 * (v.Count - 1); int lo = (int)Math.Floor(r), hi = Math.Min(v.Count - 1, lo + 1);
            return v[lo] + (v[hi] - v[lo]) * (r - lo);
        }

        // ---------------------------------------------------------------- build
        public PlanetWater(SimRng rng, int nPlates = 16, double oceanShare = 0.38)
        {
            foreach (var _ in Build(rng, nPlates, oceanShare)) { }
        }

        PlanetWater() { }

        /// <summary>A planet to build step by step (Build), so a viewer can draw between the steps.</summary>
        public static PlanetWater Unbuilt() => new PlanetWater();

        /// <summary>What a viewer can show of the planet while it's being built (the loader's EvoProtoplanet). Build
        /// publishes a fresh one at each stage (sketch); none is changed once published, so the main thread can read
        /// one while the worker carries on. Copies only: no randomness is drawn, the planet is the same with or without.</summary>
        public sealed class Sketch
        {
            public const int Plates = 1, Relief = 2, Seas = 3, Done = 4;
            public int stage;
            public int nw, nPlates;
            public float[] warp;          // per cell, 3: the noise that bends the plate borders (Build's owner)
            public float[] centres, vel;  // per plate, 3: centre (unit sphere) and drift
            public bool[] oceanic;
            public float[] pair;          // nPlates x nPlates: > 0 the two push together, < 0 pull apart (about -1..1)
            public float[] height;        // per cell, from Relief on
            public bool[] sea;            // per cell, from Seas on
            public float[][] riverPts;    // Done: per river, its line from spring to mouth (unit sphere, 3 per point)
            public float[][] riverWidth;  // Done: per river, its width at each point (world units)
            public float[] lakeLevel;     // Done: per cell, the water level of the lake it's in (NaN: none)

            /// <summary>The plate a point is on, with the plates' centres pulled back along their drift by `back`
            /// (0 = where they end up, Build's own owner); margin: how far it is from the nearest border (0 = on it).</summary>
            public int Owner(float px, float py, float pz, int cell, float back, out int second, out float margin)
            {
                float wx = px + 0.55f * (warp[cell * 3] - 0.5f), wy = py + 0.55f * (warp[cell * 3 + 1] - 0.5f), wz = pz + 0.55f * (warp[cell * 3 + 2] - 0.5f);
                int best = 0; second = 0; float bv = float.MinValue, sv = float.MinValue;
                for (int k = 0; k < nPlates; k++)
                {
                    float cx = centres[k * 3] - back * vel[k * 3], cy = centres[k * 3 + 1] - back * vel[k * 3 + 1], cz = centres[k * 3 + 2] - back * vel[k * 3 + 2];
                    float l = (float)Math.Sqrt(cx * cx + cy * cy + cz * cz);
                    float v = (wx * cx + wy * cy + wz * cz) / l;
                    if (v > bv) { sv = bv; second = best; bv = v; best = k; }
                    else if (v > sv) { sv = v; second = k; }
                }
                margin = bv - sv;
                return best;
            }

            internal Sketch With(int st, double[] h = null, bool[] s = null)
            {
                var o = (Sketch)MemberwiseClone();
                o.stage = st;
                if (h != null) { o.height = new float[h.Length]; for (int i = 0; i < h.Length; i++) o.height[i] = (float)h[i]; }
                if (s != null) o.sea = (bool[])s.Clone();
                return o;
            }
        }
        /// <summary>The latest stage of the build a viewer can show (null before the plates are decided).</summary>
        public volatile Sketch sketch;

        /// <summary>Build the planet, yielding the name of each step before it runs (the same planet as the constructor).</summary>
        public IEnumerable<string> Build(SimRng rng, int nPlates = 16, double oceanShare = 0.38)
        {
            yield return "Laying out the globe";
            double R = SimPlanet.R;
            C = SimPlanet.CellCentres(NW); nc = C.Length / 3;
            T = SimPlanet.NeighbourTable(NW, 3, K);
            Main(() => { nC = new NativeArray<double>(C, Allocator.Persistent); nT = new NativeArray<int>(T, Allocator.Persistent); BuildReaders(); });
            mark = new int[nc];
            var Cn = new double[nc * 3]; for (int i = 0; i < Cn.Length; i++) Cn[i] = C[i] / R;

            // ---- tectonic plates: oceanic and continental
            yield return "Drifting tectonic plates";
            var centres = new double[nPlates][];
            for (int k = 0; k < nPlates; k++) centres[k] = RandomPoint(rng);
            var warp = new double[3][]; for (int a = 0; a < 3; a++) warp[a] = Fbm(90.0, 3, rng.Uniform(0, 50));
            var owner = new int[nc];
            for (int i = 0; i < nc; i++)
            {
                double px = Cn[i * 3] + 0.55 * (warp[0][i] - 0.5), py = Cn[i * 3 + 1] + 0.55 * (warp[1][i] - 0.5), pz = Cn[i * 3 + 2] + 0.55 * (warp[2][i] - 0.5);
                int best = 0; double bv = double.MinValue;
                for (int k = 0; k < nPlates; k++) { double v = px * centres[k][0] + py * centres[k][1] + pz * centres[k][2]; if (v > bv) { bv = v; best = k; } }
                owner[i] = best;
            }
            var vel = new double[nPlates][];
            for (int k = 0; k < nPlates; k++)
            {
                Frame(centres[k], out _, out var e, out var g);
                double a = rng.Uniform(0, 2 * Math.PI), sp = rng.Uniform(0.4, 1.0);
                vel[k] = new[] { (e[0] * Math.Cos(a) + g[0] * Math.Sin(a)) * sp, (e[1] * Math.Cos(a) + g[1] * Math.Sin(a)) * sp, (e[2] * Math.Cos(a) + g[2] * Math.Sin(a)) * sp };
            }
            var sizes = new int[nPlates]; foreach (int o in owner) sizes[o]++;
            var oceanic = new bool[nPlates]; long covered = 0;
            foreach (int k in rng.Permutation(nPlates))
                if (covered + sizes[k] <= oceanShare * nc * 1.15) { oceanic[k] = true; covered += sizes[k]; }
            var baseH = new double[nPlates];
            double[] hs = { 1.0, 2.0, 3.5 }, hp = { 0.5, 0.3, 0.2 };
            for (int k = 0; k < nPlates; k++) { int ch = rng.Choice(hp); baseH[k] = oceanic[k] ? -11.0 : hs[ch]; }
            var pair = new double[nPlates, nPlates]; var nz = new List<double>();
            for (int a = 0; a < nPlates; a++)
                for (int b = 0; b < nPlates; b++)
                {
                    if (a == b) continue;
                    double tx = centres[b][0] - centres[a][0], ty = centres[b][1] - centres[a][1], tz = centres[b][2] - centres[a][2];
                    double tl = Math.Sqrt(tx * tx + ty * ty + tz * tz); tx /= tl; ty /= tl; tz /= tl;
                    pair[a, b] = (vel[a][0] - vel[b][0]) * tx + (vel[a][1] - vel[b][1]) * ty + (vel[a][2] - vel[b][2]) * tz;
                    if (pair[a, b] != 0) nz.Add(Math.Abs(pair[a, b]));
                }
            double pnorm = Math.Max(1e-6, Percentile(nz, 85));
            for (int a = 0; a < nPlates; a++) for (int b = 0; b < nPlates; b++) pair[a, b] /= pnorm;
            {
                var sk = new Sketch { stage = Sketch.Plates, nw = NW, nPlates = nPlates, warp = new float[nc * 3], centres = new float[nPlates * 3],
                                      vel = new float[nPlates * 3], oceanic = (bool[])oceanic.Clone(), pair = new float[nPlates * nPlates] };
                for (int i = 0; i < nc; i++) for (int a = 0; a < 3; a++) sk.warp[i * 3 + a] = (float)warp[a][i];
                for (int k = 0; k < nPlates; k++) for (int a = 0; a < 3; a++) { sk.centres[k * 3 + a] = (float)centres[k][a]; sk.vel[k * 3 + a] = (float)vel[k][a]; }
                for (int a = 0; a < nPlates; a++) for (int b = 0; b < nPlates; b++) sk.pair[a * nPlates + b] = (float)pair[a, b];
                sketch = sk;
            }
            var boundary = new bool[nc]; var conv = new double[nc]; var other = new int[nc];
            foreach (int k in NB8)
                for (int i = 0; i < nc; i++)
                {
                    if (boundary[i]) continue;
                    int j = T[i * TW + k];
                    if (j >= 0 && owner[j] != owner[i]) { conv[i] = pair[owner[i], owner[j]]; other[i] = owner[j]; boundary[i] = true; }
                }
            Relax(boundary, out var nearB, out var dB);
            yield return "Raising mountains, trenches and island arcs";
            var E_ = new double[nc];
            for (int i = 0; i < nc; i++) E_[i] = baseH[owner[i]];
            Smooth(E_, 40, 0.5);                                               // continental shelves and slopes
            var ridge = Ridged(40.0, 4, rng.Uniform(0, 50));
            var widthN = Fbm(70.0, 2, rng.Uniform(0, 50));
            var arc = Ridged(14.0, 3, rng.Uniform(0, 50));
            var hills = Fbm(60.0, 4, rng.Uniform(0, 50));
            var bumps = Fbm(18.0, 3, rng.Uniform(0, 50));
            for (int i = 0; i < nc; i++)
            {
                int nb = Math.Max(nearB[i], 0);
                double cb = Math.Min(1.2, Math.Max(-1.2, conv[nb]));
                bool ocMe = oceanic[owner[i]], ocYou = oceanic[other[nb]];
                double d = dB[i], width = 22.0 + 16.0 * widthN[i];
                double prof = Math.Exp(-(d / width) * (d / width)), foot = Math.Exp(-(d / (width * 2.2)) * (d / (width * 2.2)));
                double push = Math.Max(cb, 0), pull = Math.Max(-cb, 0);
                if (!ocMe && !ocYou) E_[i] += push * (26.0 * prof * (0.3 + 0.9 * ridge[i]) + 4.0 * foot);     // great ranges
                if (!ocMe && ocYou) E_[i] += push * (17.0 * prof * (0.35 + 0.8 * ridge[i]) + 3.0 * foot);     // coastal range
                if (ocMe && !ocYou) E_[i] -= push * 7.0 * Math.Exp(-(d / 9.0) * (d / 9.0));                   // trench
                if (ocMe && ocYou) E_[i] += push * 16.0 * Math.Exp(-(d / 12.0) * (d / 12.0)) * Math.Max(arc[i] - 0.35, 0) * 1.8;  // island arcs
                if (!ocMe) E_[i] -= pull * 5.0 * Math.Exp(-(d / 7.0) * (d / 7.0));                              // rift valleys
                if (ocMe && ocYou) E_[i] += pull * 4.0 * Math.Exp(-(d / 10.0) * (d / 10.0));                    // mid-ocean ridge
                E_[i] += (hills[i] - 0.5) * 6.0 + (bumps[i] - 0.5) * 1.6;
            }
            sketch = sketch.With(Sketch.Relief, E_);

            // ---- the great caldera and its island (on land)
            yield return "Opening the great caldera";
            double Rc = 0.13 * 560 * Math.Sqrt(2);
            double[] cc = null; int ci = 0;
            double cosReach = Math.Cos(1.7 * Rc / R);
            for (int tries = 0; tries < 4000; tries++)
            {
                cc = RandomPoint(rng);
                ci = SimPlanet.CellOf(cc[0], cc[1], cc[2], NW);
                if (Math.Abs(cc[2]) < 0.45 && 1.5 < E_[ci] && E_[ci] < 9.0)
                {
                    double mn = double.MaxValue;
                    for (int i = 0; i < nc; i++) if (Dot(Cn, i * 3, cc, 0) > cosReach && E_[i] < mn) mn = E_[i];
                    if (mn > 0.5) break;                                          // well inland: no sea inside its reach
                }
            }
            Frame(cc, out _, out var e_, out var g_);
            double w1 = rng.Uniform(0, 6), w2 = rng.Uniform(0, 6);
            double floorH = E_[ci] - 7.0;
            var r = new double[nc];
            for (int i = 0; i < nc; i++)
            {
                double dot = Math.Min(1, Math.Max(-1, Dot(Cn, i * 3, cc, 0)));
                double arcD = Math.Acos(dot) * R;
                double phi = Math.Atan2(Dot(Cn, i * 3, g_, 0), Dot(Cn, i * 3, e_, 0));
                double wob = 1 + 0.12 * Math.Sin(3 * phi + w1) + 0.08 * Math.Sin(5 * phi + w2);
                double ri = r[i] = arcD / (Rc * wob);
                if (ri < 1.15) E_[i] = Math.Min(E_[i], floorH + 7.0 * Math.Pow(Math.Min(Math.Max(ri, 0), 1.15), 4) + (ri > 1 ? (ri - 1) * 30 : 0));
                E_[i] += 3.0 * Math.Exp(-((ri - 1.05) / 0.08) * ((ri - 1.05) / 0.08));
                if (ri > 0.98 && ri < 1.12) E_[i] = Math.Max(E_[i], floorH + 9.5 + 1.5 * Math.Exp(-((ri - 1.05) / 0.05) * ((ri - 1.05) / 0.05)));   // a continuous rim
                if (ri < 0.4) E_[i] = Math.Max(E_[i], floorH + 16.0 * Math.Max(1 - (ri / 0.4) * (ri / 0.4), 0));                                     // the dome
            }
            Smooth(E_, 2, 0.35);
            calderaCentre = new[] { cc[0] * R, cc[1] * R, cc[2] * R }; calderaR = Rc;

            // ---- the sea
            yield return "Filling the seas";
            ocean = new bool[nc];
            var lowMask = new bool[nc]; for (int i = 0; i < nc; i++) lowMask[i] = E_[i] < 0;
            foreach (var g in Components(lowMask)) if (g.Length > 0.01 * nc) foreach (int c in g) ocean[c] = true;
            sketch = sketch.With(Sketch.Seas, E_, ocean);              // (with the caldera opened)

            // ---- hydrology: fill basins draining to the sea; small hollows filled in, big inland basins hold lakes
            yield return "Draining basins into lakes";
            var F = PriorityFloodMulti(E_, ocean);
            var fill = new double[nc]; var fmask = new bool[nc];
            for (int i = 0; i < nc; i++) { fill[i] = ocean[i] ? 0 : F[i] - E_[i]; fmask[i] = fill[i] > 0.5; }
            var basins = new List<int[]>();
            foreach (var g in Components(fmask))
            {
                if (g.Length < 60) continue;
                double mx = 0; foreach (int c in g) mx = Math.Max(mx, fill[c]);
                if (mx >= 1.5) basins.Add(g);
            }
            var big = new bool[nc]; foreach (var g in basins) foreach (int c in g) big[c] = true;
            for (int i = 0; i < nc; i++) if (fill[i] > 0 && !big[i] && !ocean[i]) E_[i] = F[i];
            int cap = (int)(0.012 * nc);
            foreach (var g in basins)
            {
                var eg = new double[g.Length]; for (int q = 0; q < g.Length; q++) eg[q] = E_[g[q]];
                Array.Sort(eg);
                int k_ = Math.Min(g.Length, cap);
                double top; if (g.Length > cap) top = eg[k_ - 1]; else { top = double.MinValue; foreach (int c in g) top = Math.Max(top, F[c]); }
                double bottom = eg[0];
                if (top - bottom < 1.0) continue;
                var cells = new List<int>(); int lowest = g[0];
                foreach (int c in g) { if (E_[c] <= top) cells.Add(c); if (E_[c] < E_[lowest]) lowest = c; }
                lakes.Add(new Lake { cells = cells.ToArray(), spill = top, bottom = bottom, centre = new[] { C[lowest * 3], C[lowest * 3 + 1], C[lowest * 3 + 2] }, area = cells.Count });
            }
            lakes.Sort((a, b) => b.area.CompareTo(a.area));
            var lakeCell = new bool[nc]; foreach (var l in lakes) foreach (int c in l.cells) lakeCell[c] = true;
            var sink = new bool[nc]; for (int i = 0; i < nc; i++) sink[i] = lakeCell[i] || ocean[i];
            down = Steepest(E_);
            {
                var order = new int[nc]; var keys = (double[])E_.Clone();
                for (int i = 0; i < nc; i++) order[i] = i;
                Array.Sort(keys, order);
                acc = new double[nc]; for (int i = 0; i < nc; i++) acc[i] = 1.0 + 0.08 * Math.Max(E_[i], 0);
                for (int k = nc - 1; k >= 0; k--) { int c = order[k], d = down[c]; if (d >= 0 && d != c) acc[d] += acc[c]; }
            }

            // ---- rivers
            yield return "Carving river valleys";
            const double A = 420.0;
            var rc = new List<int>(); for (int i = 0; i < nc; i++) if (acc[i] > A && !sink[i]) rc.Add(i);
            rc.Sort((a, b) => E_[b].CompareTo(E_[a]));
            var used = new bool[nc];
            var paths = new List<int[]>();
            foreach (int c0 in rc)
            {
                if (used[c0]) continue;
                var path = new List<int> { c0 }; int c = c0;
                for (int it = 0; it < 20000; it++)
                {
                    int d = down[c];
                    if (d < 0 || d == c) break;
                    path.Add(d);
                    if (sink[d] || used[d]) break;
                    c = d;
                }
                if (path.Count > 1) for (int q = 0; q < path.Count - 1; q++) used[path[q]] = true;
                if (path.Count >= 6) paths.Add(path.ToArray());
            }
            // carve each river's valley into the land (V-shaped, gentler in soft lowland)
            var rlev = new double[nc]; for (int i = 0; i < nc; i++) rlev[i] = 1e9;
            foreach (var pth in paths)
            {
                double run = double.MaxValue, seaMin = ocean[pth[pth.Length - 1]] ? 0.02 : -1e9;
                foreach (int c in pth) { run = Math.Min(run, E_[c] - 0.3); rlev[c] = Math.Min(rlev[c], Math.Max(run, seaMin)); }
            }
            var rmask = new bool[nc]; for (int i = 0; i < nc; i++) rmask[i] = rlev[i] < 1e8;
            Relax(rmask, out var nearR, out var dR);
            for (int i = 0; i < nc; i++)
                if (dR[i] < 16 && !ocean[i] && !lakeCell[i] && nearR[i] >= 0)
                    E_[i] = Math.Min(E_[i], rlev[nearR[i]] + 0.35 + 0.32 * dR[i]);
            E = E_;
            G = Gradient(E);
            island = new bool[nc];
            foreach (var l in lakes)
            {
                double dx = l.centre[0] - calderaCentre[0], dy = l.centre[1] - calderaCentre[1], dz = l.centre[2] - calderaCentre[2];
                if (Math.Sqrt(dx * dx + dy * dy + dz * dz) < Rc)
                    for (int i = 0; i < nc; i++) if (r[i] < 0.45 && E[i] > l.spill) island[i] = true;
            }
            foreach (var pth in paths)
            {
                var pts = new double[pth.Length * 3];
                for (int q = 0; q < pth.Length; q++) for (int k = 0; k < 3; k++) pts[q * 3 + k] = C[pth[q] * 3 + k];
                double len = 0;
                for (int q = 1; q < pth.Length; q++) { double a = pts[q * 3] - pts[q * 3 - 3], b = pts[q * 3 + 1] - pts[q * 3 - 2], d = pts[q * 3 + 2] - pts[q * 3 - 1]; len += Math.Sqrt(a * a + b * b + d * d); }
                if (len < 30) continue;
                for (int it = 0; it < 3; it++)
                {
                    var old = (double[])pts.Clone();
                    for (int q = 1; q < pth.Length - 1; q++) for (int k = 0; k < 3; k++) pts[q * 3 + k] = 0.5 * old[q * 3 + k] + 0.25 * (old[q * 3 - 3 + k] + old[q * 3 + 3 + k]);
                }
                Onto(pts);
                rivers.Add(new River { pts = Resample(pts), phase = rng.Uniform(0, 6.28), toSea = ocean[pth[pth.Length - 1]],
                                       cAmp = rng.Uniform(0.2, 0.45), cPeriod = rng.Uniform(60, 140), cPhase = rng.Uniform(0, 6.28) });
            }
            lakeCycle = new double[lakes.Count][];
            for (int k = 0; k < lakes.Count; k++)
                lakeCycle[k] = k == 0 ? new[] { 0.05, rng.Uniform(80, 140), rng.Uniform(0, 2 * Math.PI), 0.97 }
                                      : new[] { rng.Uniform(0.25, 0.55), rng.Uniform(50, 130), rng.Uniform(0.15, 0.85) * Math.PI, rng.Uniform(0.7, 0.9) };
            {   // the finished planet for the viewer: the valleys carved, the rivers and lakes
                var sk = sketch.With(Sketch.Done, E);
                sk.riverPts = new float[rivers.Count][]; sk.riverWidth = new float[rivers.Count][];
                for (int q = 0; q < rivers.Count; q++)
                {
                    var P = rivers[q].pts; int m = P.Length / 3;
                    var u = new float[m * 3]; var w = new float[m];
                    for (int i = 0; i < m; i++)
                    {
                        double l = Math.Sqrt(P[i * 3] * P[i * 3] + P[i * 3 + 1] * P[i * 3 + 1] + P[i * 3 + 2] * P[i * 3 + 2]);
                        for (int a = 0; a < 3; a++) u[i * 3 + a] = (float)(P[i * 3 + a] / l);
                        w[i] = (float)(0.7 + 0.55 * Math.Log(1 + acc[CellOfPt(P, i)] / 140.0));   // as RiverProfile
                    }
                    sk.riverPts[q] = u; sk.riverWidth[q] = w;
                }
                sk.lakeLevel = new float[nc];
                for (int i = 0; i < nc; i++) sk.lakeLevel[i] = float.NaN;
                foreach (var l in lakes) foreach (int c in l.cells) sk.lakeLevel[c] = (float)l.spill;
                sketch = sk;
            }
            levels = new double[lakes.Count];
            for (int k = 0; k < lakes.Count; k++) levels[k] = Level(k, 0);
        }

        public void Dispose()
        {
            if (nC.IsCreated) nC.Dispose(); if (nT.IsCreated) nT.Dispose();
            if (nRevStart.IsCreated) nRevStart.Dispose(); if (nRev.IsCreated) nRev.Dispose();
        }

        /// <summary>For RelaxJob: for each cell, the cells that have it among their 8 neighbours (the table needn't be
        /// symmetric across the cube's seams), as one flat list with a start per cell.</summary>
        void BuildReaders()
        {
            var count = new int[nc + 1];
            for (int i = 0; i < nc; i++)
                for (int ox = -1; ox <= 1; ox++)
                    for (int oy = -1; oy <= 1; oy++) { int j = T[i * TW + (ox + K) * S + (oy + K)]; if (j >= 0) count[j + 1]++; }
            for (int i = 0; i < nc; i++) count[i + 1] += count[i];
            var list = new int[count[nc]]; var at = (int[])count.Clone();
            for (int i = 0; i < nc; i++)
                for (int ox = -1; ox <= 1; ox++)
                    for (int oy = -1; oy <= 1; oy++) { int j = T[i * TW + (ox + K) * S + (oy + K)]; if (j >= 0) list[at[j]++] = i; }
            nRevStart = new NativeArray<int>(count, Allocator.Persistent); nRev = new NativeArray<int>(list, Allocator.Persistent);
        }

        // ---------------------------------------------------------------- state
        double Level(int k, int ep)
        {
            var c = lakeCycle[k];
            return Math.Min(1.0, Math.Max(0.0, c[3] + c[0] * Math.Sin(2 * Math.PI * ep / c[1] + c[2])));
        }
        double Flow(River s) => Math.Min(1.0, Math.Max(0.1, 0.75 + s.cAmp * Math.Sin(2 * Math.PI * epoch / s.cPeriod + s.cPhase)));

        /// <summary>Width (grows with the water gathered) and water level (just below the valley floor) along a river.</summary>
        void RiverProfile(double[] P, double phase, bool toSea, out double[] width, out double[] level, out int[] cells, double flow = 0.0)
        {
            int m = P.Length / 3;
            width = new double[m]; level = new double[m]; cells = new int[m];
            double run = double.MaxValue;
            for (int i = 0; i < m; i++)
            {
                int c = cells[i] = CellOfPt(P, i);
                double a = flow > 0.0 ? acc[c] + flow * (0.35 + 0.65 * i / Math.Max(1.0, m - 1.0)) : acc[c];
                width[i] = (0.7 + 0.55 * Math.Log(1 + a / 140.0)) * (1 + 0.15 * Math.Sin(P[i * 3] * 0.07 + P[i * 3 + 2] * 0.05 + phase));
                run = Math.Min(run, E[c] - 0.3);
                level[i] = toSea ? Math.Max(run, 0.02) : run;
            }
        }

        int Disc(int start, double px, double py, double pz, double r, int[] outBuf)
        {
            markGen++;
            mark[start] = markGen; outBuf[0] = start; int n = 1, head = 0;
            while (head < n)
            {
                int c = outBuf[head++];
                for (int ox = -1; ox <= 1; ox++)
                    for (int oy = -1; oy <= 1; oy++)
                    {
                        int j = T[c * TW + (ox + K) * S + (oy + K)];
                        if (j < 0 || mark[j] == markGen) continue;
                        mark[j] = markGen;
                        if (Dist(j, px, py, pz) <= r + 1.5 * WRES && n < outBuf.Length) outBuf[n++] = j;
                    }
            }
            return n;
        }

        void Stamp(bool[] wet, double[] surf, double[] pts, double[] widths, double[] lev, bool[] keep)
        {
            var buf = new int[512];
            int m = pts.Length / 3;
            for (int p = 0; p < m; p++)
            {
                if (keep != null && !keep[p]) continue;
                double x = pts[p * 3], y = pts[p * 3 + 1], z = pts[p * 3 + 2], w = widths[p] + 0.5;
                int c0 = SimPlanet.CellOf(x, y, z, NW);
                int n = Disc(c0, x, y, z, w, buf);
                for (int q = 0; q < n; q++)
                {
                    int c = buf[q];
                    if ((c == c0 || Dist(c, x, y, z) <= w) && !island[c])
                    {
                        if (!wet[c] || lev[p] < surf[c]) surf[c] = lev[p];
                        wet[c] = true;
                    }
                }
            }
        }

        void Pond(bool[] wet, double[] surf, int start, double level, double rmax)
        {
            markGen++;
            var q = new List<int> { start }; mark[start] = markGen;
            double sx = C[start * 3], sy = C[start * 3 + 1], sz = C[start * 3 + 2];
            for (int h = 0; h < q.Count; h++)
            {
                int c = q[h];
                if (E[c] < level) { wet[c] = true; surf[c] = surf[c] > -1e8 ? Math.Min(surf[c], level) : level; }
                else continue;
                for (int ox = -1; ox <= 1; ox++)
                    for (int oy = -1; oy <= 1; oy++)
                    {
                        int j = T[c * TW + (ox + K) * S + (oy + K)];
                        if (j < 0 || mark[j] == markGen) continue;
                        mark[j] = markGen;
                        if (Dist(j, sx, sy, sz) < rmax) q.Add(j);
                    }
            }
        }

        int Nearest(double[] P, double[] p)
        {
            int best = 0; double bd = double.MaxValue;
            for (int i = 0; i < P.Length / 3; i++)
            {
                double a = P[i * 3] - p[0], b = P[i * 3 + 1] - p[1], c = P[i * 3 + 2] - p[2], d = a * a + b * b + c * c;
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        /// <summary>One river as stamped this epoch: radius and surface level per point, and which points still run
        /// (below a full dam the channel is dry).</summary>
        void RiverNow(int si, out double[] w, out double[] level, out bool[] keep)
        {
            var s = rivers[si]; int m = s.Count;
            RiverProfile(s.pts, s.phase, s.toSea, out var width, out level, out _, s.flow);
            double fl = Flow(s);
            keep = new bool[m]; for (int i = 0; i < m; i++) keep[i] = true;
            foreach (var d in dams)
                if (d.river == si)
                {
                    int k = Nearest(s.pts, d.p);
                    for (int i = k + 1; i < m; i++) keep[i] &= d.fill < 0.5;
                }
            w = new double[m]; for (int i = 0; i < m; i++) w[i] = width[i] * (0.45 + 0.55 * fl);
        }

        /// <summary>The running water as lines for the viewer to draw (it can't be drawn from the 2-unit cells: a stream
        /// is only a cell or two wide). Flat floats: [strips, then per strip n and n x (x, y, z, radius, surface level)],
        /// sim space; radius as stamped (a cell is wet within it).</summary>
        // made ahead of time (Prime*), handed over once to whoever asks next (then worked out afresh, as before)
        float[] primedLines, primedStill;
        (float[] wsd, float[] near, float[] surf, float[] fresh, double share)? primedField;

        /// <summary>Work out the water field now (a step of SimRun.Create); the next Field call gets it.</summary>
        public void PrimeField() { Field(out var a, out var b, out var c, out var d, out var e); primedField = (a, b, c, d, e); }
        /// <summary>Work out the still-water map and the river lines now; the next calls get them.</summary>
        public void PrimeStill() => primedStill = StillSd();
        public void PrimeRivers() => primedLines = RiverLines();

        public float[] RiverLines()
        {
            if (primedLines != null) { var p = primedLines; primedLines = null; return p; }
            var o = new List<float> { 0 };
            int strips = 0;
            void Add(double[] P, double[] w, double[] lev, bool[] keep)
            {
                int m = P.Length / 3, i = 0;
                while (i < m)
                {
                    while (i < m && ((keep != null && !keep[i]) || w[i] < 0.05)) i++;
                    int s0 = i;
                    while (i < m && (keep == null || keep[i]) && w[i] >= 0.05) i++;
                    if (i - s0 < 2) continue;
                    o.Add(i - s0);
                    for (int p = s0; p < i; p++)
                    {
                        o.Add((float)P[p * 3]); o.Add((float)P[p * 3 + 1]); o.Add((float)P[p * 3 + 2]);
                        o.Add((float)(w[p] + 0.5)); o.Add((float)lev[p]);
                    }
                    strips++;
                }
            }
            for (int si = 0; si < rivers.Count; si++)
            {
                RiverNow(si, out var w, out var level, out var keep);
                Add(rivers[si].pts, w, level, keep);
            }
            foreach (var ob in oxbows)
            {
                var w = new double[ob.w.Length]; for (int i = 0; i < w.Length; i++) w[i] = ob.w[i] * ob.dry;
                Add(ob.pts, w, ob.lev, null);
            }
            o[0] = strips;
            return o.ToArray();
        }

        /// <summary>Signed distance to standing water only (sea, lakes, dam ponds; > 0 in it): the viewer covers these
        /// with its water surface and draws the rivers as their own ribbons.</summary>
        public float[] StillSd()
        {
            if (primedStill != null) { var p = primedStill; primedStill = null; return p; }
            Wet(out var wet, out _, false);
            var dry = new bool[nc];
            for (int i = 0; i < nc; i++) dry[i] = !wet[i];
            var r = RelaxAll(wet, dry);
            double[] dLand = r[0].d, dWater = r[1].d;
            var sd = new float[nc];
            for (int i = 0; i < nc; i++) sd[i] = (float)(wet[i] ? dWater[i] : -dLand[i]);
            return sd;
        }

        public void Wet(out bool[] wet, out double[] surf) => Wet(out wet, out surf, true);

        void Wet(out bool[] wet, out double[] surf, bool running)
        {
            wet = (bool[])ocean.Clone(); surf = new double[nc];
            for (int i = 0; i < nc; i++) surf[i] = ocean[i] ? 0.0 : -1e9;
            for (int k = 0; k < lakes.Count; k++)
            {
                double lev = levels[k];
                if (lev <= 0.03) continue;
                var l = lakes[k]; double level = l.bottom + lev * (l.spill - l.bottom);
                foreach (int c in l.cells) if (E[c] < level) { wet[c] = true; surf[c] = level; }
            }
            for (int i = 0; i < nc; i++) if (island[i]) wet[i] = false;
            for (int si = 0; si < rivers.Count && running; si++)
            {
                RiverNow(si, out var w, out var level, out var keep);
                Stamp(wet, surf, rivers[si].pts, w, level, keep);
            }
            if (running)
            foreach (var o in oxbows)
            {
                var w = new double[o.w.Length]; for (int i = 0; i < w.Length; i++) w[i] = o.w[i] * o.dry;
                Stamp(wet, surf, o.pts, w, o.lev, null);
            }
            foreach (var d in dams)
            {
                if (d.fill <= 0.05) continue;
                Pond(wet, surf, SimPlanet.CellOf(d.p[0], d.p[1], d.p[2], NW), d.baseH + d.H * d.fill, d.reach);
            }
        }

        /// <summary>wsd: signed distance to any water's shore (> 0 in water); nearFresh: nearest FRESH water point (the sea
        /// is salt); freshSd: signed distance to fresh water; surf: the surface level of the nearest water.</summary>
        public void Field(out float[] wsd, out float[] nearFresh, out float[] surfOut, out float[] freshSd, out double waterShare)
        {
            if (primedField.HasValue)
            {
                var f = primedField.Value; primedField = null;
                wsd = f.wsd; nearFresh = f.near; surfOut = f.surf; freshSd = f.fresh; waterShare = f.share;
                return;
            }
            Wet(out var wet, out var surf);
            var dry = new bool[nc]; var fresh = new bool[nc];
            for (int i = 0; i < nc; i++) { dry[i] = !wet[i]; fresh[i] = wet[i] && !ocean[i]; }
            var r = RelaxAll(wet, dry, fresh);
            int[] nearL = r[0].near, nearF = r[2].near; double[] dLand = r[0].d, dWater = r[1].d, dFland = r[2].d;
            wsd = new float[nc]; surfOut = new float[nc]; freshSd = new float[nc]; nearFresh = new float[nc * 3];
            int nw = 0;
            for (int i = 0; i < nc; i++)
            {
                wsd[i] = (float)(wet[i] ? dWater[i] : -dLand[i]);
                if (wsd[i] > 0) nw++;
                surfOut[i] = (float)(wet[i] ? surf[i] : surf[Math.Max(nearL[i], 0)]);
                freshSd[i] = (float)(fresh[i] ? 1.0 : -dFland[i]);
                int f = Math.Max(nearF[i], 0);
                nearFresh[i * 3] = (float)C[f * 3]; nearFresh[i * 3 + 1] = (float)C[f * 3 + 1]; nearFresh[i * 3 + 2] = (float)C[f * 3 + 2];
            }
            waterShare = nw / (double)nc;
        }

        public double OceanShare { get { int n = 0; foreach (bool b in ocean) if (b) n++; return n / (double)nc; } }
        public double ElevMin { get { double m = double.MaxValue; foreach (var e in E) m = Math.Min(m, e); return m; } }
        public double ElevMax { get { double m = double.MinValue; foreach (var e in E) m = Math.Max(m, e); return m; } }

        // ---------------------------------------------------------------- one epoch
        public void Evolve(SimRng rng)
        {
            epoch++;
            double R = SimPlanet.R;
            var ker = new double[41]; double ks_ = 0;
            for (int t = 0; t < 41; t++) { double u = (t - 20) / 8.0; ker[t] = Math.Exp(-0.5 * u * u); ks_ += ker[t]; }
            for (int t = 0; t < 41; t++) ker[t] /= ks_;
            foreach (var s in rivers)
            {
                var P = s.pts; int m = s.Count;
                if (m < 45) continue;
                var k = new double[m];
                for (int i = 1; i < m - 1; i++)
                {
                    double ax = P[i * 3] - P[i * 3 - 3], ay = P[i * 3 + 1] - P[i * 3 - 2], az = P[i * 3 + 2] - P[i * 3 - 1];
                    double bx = P[i * 3 + 3] - P[i * 3], by = P[i * 3 + 4] - P[i * 3 + 1], bz = P[i * 3 + 5] - P[i * 3 + 2];
                    double cx = ay * bz - az * by, cy = az * bx - ax * bz, cz = ax * by - ay * bx;
                    double nx = P[i * 3] / R, ny = P[i * 3 + 1] / R, nz = P[i * 3 + 2] / R;
                    k[i] = Math.Atan2(cx * nx + cy * ny + cz * nz, ax * bx + ay * by + az * bz) / DS;
                }
                var ks = new double[m];
                for (int i = 0; i < m; i++) { double v = 0; for (int t = 0; t < 41; t++) { int j = i + 20 - t; if (j >= 0 && j < m) v += ker[t] * k[j]; } ks[i] = v; }
                double a_ = Math.Exp(-DS / 12.0), accm = 0; var M = new double[m];
                for (int i = 0; i < m; i++) { accm = accm * a_ + ks[i] * (1 - a_); M[i] = 0.65 * ks[i] + 0.35 * accm; }
                var Nl = new double[m * 3];
                for (int i = 0; i < m; i++)
                {
                    int i0 = Math.Max(0, Math.Min(m - 3, i - 1)), i2 = i0 + 2;      // Tg[0] = Tg[1], Tg[-1] = Tg[-2]
                    double tx = P[i2 * 3] - P[i0 * 3], ty = P[i2 * 3 + 1] - P[i0 * 3 + 1], tz = P[i2 * 3 + 2] - P[i0 * 3 + 2];
                    double nx = P[i * 3] / R, ny = P[i * 3 + 1] / R, nz = P[i * 3 + 2] / R;
                    double dn = tx * nx + ty * ny + tz * nz; tx -= dn * nx; ty -= dn * ny; tz -= dn * nz;
                    double tl = Math.Max(1e-9, Math.Sqrt(tx * tx + ty * ty + tz * tz)); tx /= tl; ty /= tl; tz /= tl;
                    Nl[i * 3] = ny * tz - nz * ty; Nl[i * 3 + 1] = nz * tx - nx * tz; Nl[i * 3 + 2] = nx * ty - ny * tx;
                }
                const int h = 26;
                var Q = new double[m * 3]; var cells = new int[m]; var tl2 = new double[m];
                for (int i = 0; i < m; i++)
                {
                    double taper = Math.Min(1, Math.Max(0, Math.Min(i, m - 1 - i) / 10.0));
                    int c = cells[i] = CellOfPt(P, i);
                    double slope = Math.Sqrt(G[c * 3] * G[c * 3] + G[c * 3 + 1] * G[c * 3 + 1] + G[c * 3 + 2] * G[c * 3 + 2]);
                    double lowland = Math.Min(1, Math.Max(0, 1.0 - slope / 0.12));
                    double x = M[i] / 0.03;
                    int ia = Math.Max(0, i - h), ib = Math.Min(m - 1, i + h);
                    double chx = P[ib * 3] - P[ia * 3], chy = P[ib * 3 + 1] - P[ia * 3 + 1], chz = P[ib * 3 + 2] - P[ia * 3 + 2];
                    double sinu = (2 * h * DS) / Math.Max(Math.Sqrt(chx * chx + chy * chy + chz * chz), 1e-3);
                    double grow = Math.Min(1.0, Math.Max(-0.4, (1.9 - sinu) / 0.5));
                    double disp = -MEANDER_MAX * x * Math.Exp(0.5 * (1 - x * x)) * taper * grow * lowland;
                    tl2[i] = taper * lowland;
                    for (int q = 0; q < 3; q++) Q[i * 3 + q] = P[i * 3 + q] + Nl[i * 3 + q] * disp;
                }
                for (int i = 0; i < m; i++) for (int q = 0; q < 3; q++) Q[i * 3 + q] += rng.Normal(0, 0.02) * tl2[i];
                Onto(Q);
                for (int i = 0; i < m; i++)
                {
                    int qc = CellOfPt(Q, i);
                    if (island[qc] || E[qc] > E[cells[i]] + 0.8) for (int q = 0; q < 3; q++) Q[i * 3 + q] = P[i * 3 + q];   // banks can't climb
                }
                var Qo = (double[])Q.Clone();
                for (int i = 1; i < m - 1; i++) for (int q = 0; q < 3; q++) Q[i * 3 + q] += 0.12 * (Qo[i * 3 - 3 + q] + Qo[i * 3 + 3 + q] - 2 * Qo[i * 3 + q]);
                Onto(Q);
                Q = Resample(Q);
                int gap = (int)(CUT_GAP / DS);
                for (int it = 0; it < 12; it++)
                {
                    int mm = Q.Length / 3;
                    if (mm <= gap + 2) break;
                    RiverProfile(Q, s.phase, false, out var w, out _, out _, s.flow);
                    int ci = -1, cj = -1;
                    for (int i = 0; i < mm && ci < 0; i++)
                        for (int j = mm - 1; j > i + gap; j--)
                        {
                            double dx = Q[i * 3] - Q[j * 3], dy = Q[i * 3 + 1] - Q[j * 3 + 1], dz = Q[i * 3 + 2] - Q[j * 3 + 2];
                            if (Math.Sqrt(dx * dx + dy * dy + dz * dz) < (w[i] + w[j]) * 1.1 + 1.0) { ci = i; cj = j; break; }
                        }
                    if (ci < 0) break;
                    if (cj - 1 > ci + 3)
                    {
                        var op = new double[(cj - 1 - (ci + 2)) * 3];
                        Array.Copy(Q, (ci + 2) * 3, op, 0, op.Length);
                        RiverProfile(op, s.phase, false, out var ow, out var ol, out _, s.flow);
                        oxbows.Add(new Oxbow { pts = op, w = ow, lev = ol, dry = 1.0 });
                    }
                    var cut = new double[(ci + 1 + mm - cj) * 3];
                    Array.Copy(Q, 0, cut, 0, (ci + 1) * 3);
                    Array.Copy(Q, cj * 3, cut, (ci + 1) * 3, (mm - cj) * 3);
                    Q = Resample(cut);
                    cutoffs++;
                }
                s.pts = Q;
            }
            for (int k = 0; k < lakes.Count; k++) levels[k] = Level(k, epoch);
            foreach (var d in dams)
            {
                d.age++;
                d.fill = d.age <= d.life ? Math.Min(1.0, d.age / 3.0) : Math.Max(0.0, 1.0 - (d.age - d.life) / 3.0);
                var P = rivers[d.river].pts; int k = Nearest(P, d.p);
                d.p = new[] { P[k * 3], P[k * 3 + 1], P[k * 3 + 2] };
            }
            dams.RemoveAll(d => d.age > d.life && d.fill <= 0.0);
            if (dams.Count < 5 && rng.Random() < 0.2)
            {
                var cand = new List<int>();
                for (int i = 0; i < rivers.Count; i++) if (rivers[i].Count > 40 && !dams.Exists(d => d.river == i)) cand.Add(i);
                if (cand.Count > 0)
                {
                    int si = cand[rng.Integers(cand.Count)]; var P = rivers[si].pts;
                    int k = (int)(rng.Uniform(0.25, 0.75) * rivers[si].Count);
                    var p = new[] { P[k * 3], P[k * 3 + 1], P[k * 3 + 2] };
                    int c = SimPlanet.CellOf(p[0], p[1], p[2], NW);
                    dams.Add(new Dam { river = si, p = p, baseH = E[c], H = rng.Uniform(1.0, 2.2), reach = rng.Uniform(10, 20), age = 1, fill = 1 / 3.0, life = rng.Integers(10, 36) });
                    damsMade++;
                }
            }
            var log = new List<double[]>();
            foreach (var d in dams)
            {
                var P = rivers[d.river].pts; int n = P.Length / 3; int k = Nearest(P, d.p);
                int a = Math.Max(0, k - 1), b = Math.Min(n - 1, k + 1);
                double tx = P[b * 3] - P[a * 3], ty = P[b * 3 + 1] - P[a * 3 + 1], tz = P[b * 3 + 2] - P[a * 3 + 2];
                double tl = Math.Sqrt(tx * tx + ty * ty + tz * tz) + 1e-9;
                log.Add(new[] { Math.Round(d.p[0], 2), Math.Round(d.p[1], 2), Math.Round(d.p[2], 2),
                                Math.Round(tx / tl, 3), Math.Round(ty / tl, 3), Math.Round(tz / tl, 3), Math.Round(d.fill, 2) });
            }
            damLog.Add(log);
            foreach (var o in oxbows) o.dry *= 0.96;
            oxbows.RemoveAll(o =>
            {
                double mw = 0; foreach (var v in o.w) mw += v; mw /= Math.Max(1, o.w.Length);
                return !(o.dry * mw > 0.55 && o.pts.Length / 3 > 1);
            });
        }

        public static sbyte[] Quantize(float[] wsd)
        {
            var q = new sbyte[wsd.Length];
            for (int i = 0; i < q.Length; i++) q[i] = (sbyte)Math.Max(-127, Math.Min(127, Math.Round(wsd[i] * 4.0)));
            return q;
        }

        public static short[] QuantizeSurf(float[] surf)
        {
            var q = new short[surf.Length];
            for (int i = 0; i < q.Length; i++) q[i] = (short)Math.Max(-32767, Math.Min(32767, Math.Round(surf[i] * 20.0)));
            return q;
        }
    }
}
