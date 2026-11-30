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

            public Grown(TreeGenome g, TreeModel m)
            {
                genome = g;
                var body = TreeGrowth.Grow(g, m);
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
                balance = stats.viable ? stats.soloLight * stats.waterFactor / Math.Max(stats.cost, 1e-6) : 0;
            }

            /// <summary>Planet height gene (units): the grown height.</summary>
            public double Height => Math.Max(0.3, stats.height * Scale);
            /// <summary>Planet units: how high an animal must reach for most of its fruit (see fruitHeight).</summary>
            public double FruitReach => Math.Max(0.05, fruitHeight * Scale);
            /// <summary>Planet thorns gene: the wood's spikiness (it already pays for the thorns).</summary>
            public double Thorns => Math.Min(1, (genome.traits[0].spikiness + genome.traits[1].spikiness) / 2);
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
            foreach (var g in groups.Values)
            {
                if (g.Count == 1) { light[g[0]] = trees[g[0]].stats.soloLight; continue; }
                SharedLight(g, trees, pos, R, light);
            }
            for (int i = 0; i < n; i++)
            {
                var s = trees[i].stats;
                trees[i].balance = s.viable ? light[i] * s.waterFactor / Math.Max(s.cost, 1e-6) : 0;
            }
        }

        static void SharedLight(List<int> group, IReadOnlyList<Grown> trees, IReadOnlyList<(double x, double y, double z)> pos, double R, double[] light)
        {
            double bin = TreeEval.LeafCell * Scale / R;     // column width on a unit cube face
            var cols = new Dictionary<long, List<(double h, int t)>>();
            foreach (int t in group)
            {
                var (px, py, pz) = pos[t];
                double pl = Math.Sqrt(px * px + py * py + pz * pz);
                double ux = px / pl, uy = py / pl, uz = pz / pl;
                // east = z × up (x when up is along z), north = up × east
                double ex = -uy, ey = ux, ez = 0, el = Math.Sqrt(ex * ex + ey * ey);
                if (el < 1e-6) { ex = 1; ey = 0; el = 1; }
                ex /= el; ey /= el;
                double nx = uy * ez - uz * ey, ny = uz * ex - ux * ez, nz = ux * ey - uy * ex;
                var lf = trees[t].leaf;
                for (int i = 0; i < lf.Length; i += 3)
                {
                    double lx = lf[i] * Scale, ly = lf[i + 1] * Scale, lz = lf[i + 2] * Scale;
                    double wx = px + ex * lx + ux * ly + nx * lz, wy = py + ey * lx + uy * ly + ny * lz, wz = pz + ez * lx + uz * ly + nz * lz;
                    double h = Math.Sqrt(wx * wx + wy * wy + wz * wz);
                    // cube-face bin of the leaf's direction
                    double ax = Math.Abs(wx), ay = Math.Abs(wy), az = Math.Abs(wz), u, v; int face;
                    if (ax >= ay && ax >= az) { face = wx > 0 ? 0 : 1; u = wy / ax; v = wz / ax; }
                    else if (ay >= az) { face = wy > 0 ? 2 : 3; u = wx / ay; v = wz / ay; }
                    else { face = wz > 0 ? 4 : 5; u = wx / az; v = wy / az; }
                    long iu = (long)Math.Round(u / bin), iv = (long)Math.Round(v / bin);
                    long key = ((long)face << 56) ^ ((iu & 0xFFFFFFF) << 28) ^ (iv & 0xFFFFFFF);
                    if (!cols.TryGetValue(key, out var c)) cols[key] = c = new List<(double, int)>();
                    c.Add((h, t));
                }
            }
            var area = new Dictionary<int, double>(); var pass = new Dictionary<int, double>();
            foreach (int t in group) { area[t] = TreeEval.LeafCellArea(trees[t].genome); pass[t] = TreeEval.PassDown(trees[t].genome); }
            foreach (var c in cols.Values)
            {
                if (c.Count > 1) c.Sort((a, b) => b.h.CompareTo(a.h));
                double through = 1;
                foreach (var (_, t) in c) { light[t] += area[t] * through; through *= pass[t]; }
            }
        }
    }
}
