using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace EvolutionReplay.Trees
{
    /// <summary>L-system trees living on the planet sim (SimRun). Pure C#: the sim calls it, the replay regrows the same
    /// trees from tree_genomes.bin.
    /// <para>Scale: a tree grows in metres; on the planet it stands at <see cref="Scale"/> units per metre. The animals
    /// stand about half a unit tall, so they are about a metre tall, and a 20 m tree is 10 units. Animals feed at the
    /// height its fruit hangs (<see cref="Grown.FruitReach"/>), or on windfall (SimKernel.FoodEff).</para></summary>
    public static class TreeForest
    {
        public const double Scale = 0.5;
        /// <summary>How often (ticks) trees whose crowns overlap share light on the planet.</summary>
        public const int LightEvery = 500;

        /// <summary>The model planet trees grow under: the physical one.</summary>
        public static TreeModel Model() => TreeModel.Physical();

        /// <summary>Founders: the population of a stand evolution (TreeEvolution, physical model) after
        /// <paramref name="gens"/> generations, best first. Cached in <paramref name="cacheDir"/> (it takes ~0.3 s a generation).</summary>
        public static List<TreeGenome> FounderPool(int seed, int gens, string cacheDir, Action<string> log)
        {
            string file = cacheDir != null ? Path.Combine(cacheDir, $"tree_founders_seed{seed}_gens{gens}_v1.bin") : null;
            if (file != null && File.Exists(file))
            {
                try
                {
                    using var r = new BinaryReader(File.OpenRead(file));
                    int n = r.ReadInt32();
                    var pool = new List<TreeGenome>(n);
                    for (int i = 0; i < n; i++) pool.Add(TreeGenome.Read(r));
                    log?.Invoke($"tree founders: {n} genomes from {file}");
                    return pool;
                }
                catch (Exception e) { log?.Invoke($"tree founders: cache unreadable ({e.Message}); evolving again"); }
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var evo = new TreeEvolution(new TreeEvoConfig { seed = seed, model = Model() });
            TreeGenStats st = default;
            for (int g = 0; g < gens; g++)
            {
                st = evo.Step();
                if (g % 10 == 0) log?.Invoke($"tree founders: generation {g}/{gens}, mean height {st.meanHeight:0.0} m");
            }
            var best = evo.evaluated.Select(p => p.genome.Quantized()).ToList();
            log?.Invoke($"tree founders: evolved {gens} generations in {sw.Elapsed.TotalSeconds:0} s, mean height {st.meanHeight:0.0} m");
            if (file != null)
            {
                try
                {
                    Directory.CreateDirectory(cacheDir);
                    using var w = new BinaryWriter(File.Create(file));
                    w.Write(best.Count);
                    foreach (var g in best) g.Write(w);
                }
                catch (Exception e) { log?.Invoke($"tree founders: couldn't cache ({e.Message})"); }
            }
            return best;
        }

        /// <summary>A grown planet tree: its stats, leaves and crown, plus what it means for the sim. The body itself is
        /// not kept (a planet holds thousands of trees; the viewer regrows the ones it draws).</summary>
        public sealed class Grown
        {
            public TreeGenome genome;
            public TreeStats stats;
            /// <summary>Leaf cell end points (metres, the tree's own frame) for the planet's light grid.</summary>
            public float[] leaf;
            /// <summary>Crown radius in metres (furthest point from the trunk axis).</summary>
            public double crown;
            /// <summary>Light × water over upkeep from the last light update (1: just pays its way). Starts from its light
            /// standing alone.</summary>
            public double balance = 1;
            /// <summary>Where its fruit hangs: the lower quartile of the fruit cells' heights (metres). What an animal
            /// reaching up has to reach (SimKernel.FoodEff), rather than the top of the crown.</summary>
            public double fruitHeight;
            /// <summary>Where its leaves hang: the lower quartile of the leaf cells' heights (metres), what a browser reaches
            /// for (SimKernel.bleaf, BrowseEff).</summary>
            public double leafHeight;

            [ThreadStatic] static TreeBody scratch;     // the body is only read here, so each thread grows into one of its own

            public Grown(TreeGenome g, TreeModel m)
            {
                genome = g;
                var body = scratch = TreeGrowth.Grow(g, m, scratch);
                stats = TreeEval.Evaluate(g, body, m);
                int n = 0;
                for (int i = 0; i < body.count; i++) if (body.type[i] == Cell.L) n++;
                leaf = new float[n * 3];
                n = 0;
                for (int i = 0; i < body.count; i++)
                {
                    var e = body.end[i];
                    crown = Math.Max(crown, Math.Sqrt(e.x * e.x + e.z * e.z));
                    if (body.type[i] != Cell.L) continue;
                    leaf[n++] = (float)e.x; leaf[n++] = (float)e.y; leaf[n++] = (float)e.z;
                }
                var fy = new List<double>();
                for (int i = 0; i < body.count; i++) if (body.type[i] == Cell.F) fy.Add(body.end[i].y);
                fy.Sort();
                fruitHeight = fy.Count > 0 ? fy[fy.Count / 4] : stats.height;
                fy.Clear();
                for (int i = 1; i < leaf.Length; i += 3) fy.Add(leaf[i]);
                fy.Sort();
                leafHeight = fy.Count > 0 ? fy[fy.Count / 4] : 0.5 * stats.height;
                balance = stats.viable ? stats.soloLight * stats.waterFactor / Math.Max(stats.cost, 1e-6) : 0;
            }

            /// <summary>Planet height gene (units): the grown height.</summary>
            public double Height => Math.Max(0.3, stats.height * Scale);
            /// <summary>Planet units: how high an animal must reach for most of its fruit (see fruitHeight).</summary>
            public double FruitReach => Math.Max(0.05, fruitHeight * Scale);
            /// <summary>Planet units: how high a browser must reach for most of its leaves (see leafHeight).</summary>
            public double LeafReach => Math.Max(0.05, leafHeight * Scale);
            /// <summary>Planet thorns gene: the wood's spikiness (it already pays for the thorns).</summary>
            public double Thorns => Math.Min(1, (genome.traits[0].spikiness + genome.traits[1].spikiness) / 2);
            /// <summary>How hard the fruit is to open (0..1): its woodiness past 0.3, full at 0.8 (a bush's soft berries ~0, a
            /// small tree's ~0.15, a jungle tree's nuts ~0.85). What it takes to crack: SimKernel.FoodEff (niches).</summary>
            public double FruitHard => Math.Min(1, Math.Max(0, (genome.traits[3].woodiness - 0.3) / 0.5));
            /// <summary>Planet wind gene: the fruit's fluff.</summary>
            public double Wind => Math.Min(1, 0.05 + 0.9 * genome.traits[3].spikiness);
            /// <summary>Fruit production relative to a starting tree: fruit cells, and how well the tree pays its way.</summary>
            public double FruitFactor => Math.Min(1.5, Math.Max(0.3, stats.fruit / 30.0))
                                         * Math.Min(1.6, Math.Max(0.3, 0.5 + 0.5 * balance));
        }

        /// <summary>Light among planet trees. Trees whose crowns overlap (in metres, on the sphere of radius R) share
        /// one light grid; columns are bins on the cube map's faces, LeafCell metres wide at the surface. Sets each tree's
        /// <see cref="Grown.balance"/>. pos: planet positions (units).</summary>
        public static void Light(IReadOnlyList<Grown> trees, IReadOnlyList<(double x, double y, double z)> pos, double R)
        {
            int n = trees.Count;
            // neighbours by a spatial hash (cells of 4 units = 40 m: wider than any two crowns together)
            const double Cell = 4.0;
            var hash = new Dictionary<(int, int, int), List<int>>();
            for (int i = 0; i < n; i++)
            {
                var k = ((int)Math.Floor(pos[i].x / Cell), (int)Math.Floor(pos[i].y / Cell), (int)Math.Floor(pos[i].z / Cell));
                if (!hash.TryGetValue(k, out var l)) hash[k] = l = new List<int>();
                l.Add(i);
            }
            var parent = Enumerable.Range(0, n).ToArray();
            int Find(int a) { while (parent[a] != a) a = parent[a] = parent[parent[a]]; return a; }
            for (int i = 0; i < n; i++)
            {
                var (x, y, z) = pos[i];
                int cx = (int)Math.Floor(x / Cell), cy = (int)Math.Floor(y / Cell), cz = (int)Math.Floor(z / Cell);
                for (int a = -1; a <= 1; a++)
                    for (int b = -1; b <= 1; b++)
                        for (int c = -1; c <= 1; c++)
                        {
                            if (!hash.TryGetValue((cx + a, cy + b, cz + c), out var l)) continue;
                            foreach (int j in l)
                            {
                                if (j <= i) continue;
                                double dx = pos[j].x - x, dy = pos[j].y - y, dz = pos[j].z - z;
                                double reach = (trees[i].crown + trees[j].crown) * Scale;
                                if (dx * dx + dy * dy + dz * dz < reach * reach) parent[Find(i)] = Find(j);
                            }
                        }
            }
            var groups = new Dictionary<int, List<int>>();
            for (int i = 0; i < n; i++)
            {
                int r = Find(i);
                if (!groups.TryGetValue(r, out var l)) groups[r] = l = new List<int>();
                l.Add(i);
            }
            var light = new double[n];
            // groups share no trees, so they light up side by side (each writes only its own trees' light)
            var gl = new List<List<int>>(groups.Values);
            System.Threading.Tasks.Parallel.For(0, gl.Count, q =>
            {
                var g = gl[q];
                if (g.Count == 1) light[g[0]] = trees[g[0]].stats.soloLight;
                else SharedLight(g, trees, pos, R, light);
            });
            for (int i = 0; i < n; i++)
            {
                var s = trees[i].stats;
                trees[i].balance = s.viable ? light[i] * s.waterFactor / Math.Max(s.cost, 1e-6) : 0;
            }
        }

        [ThreadStatic] static Dictionary<long, int> colOfKey;
        static readonly Comparer<(double h, int t)> HighFirst = Comparer<(double h, int t)>.Create((a, b) => b.h.CompareTo(a.h));

        /// <summary>Light in one group of overlapping crowns: every leaf drops into a column (a bin on the cube face); in
        /// each column the leaves are taken from the top down, each catching what the ones above let through. Columns
        /// are kept as slices of one array, in the order they were first met (as a dictionary of lists would hold them),
        /// so each tree's light adds up in the same order.</summary>
        static void SharedLight(List<int> group, IReadOnlyList<Grown> trees, IReadOnlyList<(double x, double y, double z)> pos, double R, double[] light)
        {
            double bin = TreeEval.LeafCell * Scale / R;     // column width on a unit cube face
            int ng = group.Count;
            var start = new int[ng + 1];
            for (int q = 0; q < ng; q++) start[q + 1] = start[q] + trees[group[q]].leaf.Length / 3;
            int total = start[ng];
            var keys = new long[total]; var hs = new double[total];
            // each leaf's column and height (trees apart: a big group's trees side by side)
            void Fill(int q)
            {
                int t = group[q];
                var (px, py, pz) = pos[t];
                double pl = Math.Sqrt(px * px + py * py + pz * pz);
                double ux = px / pl, uy = py / pl, uz = pz / pl;
                // east = z × up (x when up is along z), north = up × east
                double ex = -uy, ey = ux, ez = 0, el = Math.Sqrt(ex * ex + ey * ey);
                if (el < 1e-6) { ex = 1; ey = 0; el = 1; }
                ex /= el; ey /= el;
                double nx = uy * ez - uz * ey, ny = uz * ex - ux * ez, nz = ux * ey - uy * ex;
                var lf = trees[t].leaf;
                for (int i = 0, e = start[q]; i < lf.Length; i += 3, e++)
                {
                    double lx = lf[i] * Scale, ly = lf[i + 1] * Scale, lz = lf[i + 2] * Scale;
                    double wx = px + ex * lx + ux * ly + nx * lz, wy = py + ey * lx + uy * ly + ny * lz, wz = pz + ez * lx + uz * ly + nz * lz;
                    hs[e] = Math.Sqrt(wx * wx + wy * wy + wz * wz);
                    // cube-face bin of the leaf's direction
                    double ax = Math.Abs(wx), ay = Math.Abs(wy), az = Math.Abs(wz), u, v; int face;
                    if (ax >= ay && ax >= az) { face = wx > 0 ? 0 : 1; u = wy / ax; v = wz / ax; }
                    else if (ay >= az) { face = wy > 0 ? 2 : 3; u = wx / ay; v = wz / ay; }
                    else { face = wz > 0 ? 4 : 5; u = wx / az; v = wy / az; }
                    long iu = (long)Math.Round(u / bin), iv = (long)Math.Round(v / bin);
                    keys[e] = ((long)face << 56) ^ ((iu & 0xFFFFFFF) << 28) ^ (iv & 0xFFFFFFF);
                }
            }
            if (total > 20000) System.Threading.Tasks.Parallel.For(0, ng, Fill);
            else for (int q = 0; q < ng; q++) Fill(q);
            // columns numbered in the order first met; then each column's leaves together, in the order met
            var colOf = colOfKey ??= new Dictionary<long, int>();
            colOf.Clear();
            var col = new int[total]; var cs = new int[total + 1]; int ncol = 0;
            for (int e = 0; e < total; e++)
            {
                if (!colOf.TryGetValue(keys[e], out int c)) { c = ncol++; colOf[keys[e]] = c; }
                col[e] = c; cs[c + 1]++;
            }
            for (int c = 0; c < ncol; c++) cs[c + 1] += cs[c];
            var at = new int[ncol]; Array.Copy(cs, at, ncol);
            var leaves = new (double h, int t)[total];
            for (int q = 0; q < ng; q++)
                for (int e = start[q]; e < start[q + 1]; e++) leaves[at[col[e]]++] = (hs[e], q);       // (the group slot: only h is compared)
            var area = new double[ng]; var pass = new double[ng];
            for (int q = 0; q < ng; q++) { area[q] = TreeEval.LeafCellArea(trees[group[q]].genome); pass[q] = TreeEval.PassDown(trees[group[q]].genome); }
            for (int c = 0; c < ncol; c++)
            {
                int a = cs[c], n = cs[c + 1] - a;
                if (n > 1) Array.Sort(leaves, a, n, HighFirst);
                double through = 1;
                for (int e = a; e < a + n; e++) { int q = leaves[e].t; light[group[q]] += area[q] * through; through *= pass[q]; }
            }
        }
    }
}
