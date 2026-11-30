using System;
using System.Collections.Generic;
using System.Linq;

namespace EvolutionReplay.Trees
{
    [Serializable]
    public sealed class TreeEvoConfig
    {
        /// <summary>The physics trees grow under. <see cref="TreeModel.Reference"/> reproduces tree3d_v5.py.</summary>
        public TreeModel model = TreeModel.Physical();
        public int seed = 1;
        public int population = 120;
        public int stand = 10;              // STAND
        public double standRadius = 2.6;    // STAND_R
        public int rounds = 3;              // ROUNDS
        public int elites = 4;
        public int tournament = 3;
        public double firstMutation = 1.5;  // the first population is mutated at 1.5× the rates
        public int noveltyK = 5;            // K_NOV
        public double noveltyWeight = 1.0;  // W_NOVELTY (0: plain energy + seeds)
        public int archiveSize = 600;
        public int archivePerGen = 4;
        /// <summary>Energy a tree pays for each neighbour it strangles (split by its share of the pressure).
        /// 0 reproduces the reference sim, where strangling swings to winner-takes-all stands (up to 99% of trees
        /// strangled, whole populations dying). Reference model: 50-250 still collapsed on some seeds over 250
        /// generations; 400 held on all six (3-6% strangled on average). The physical model's trees earn more, so 400
        /// let 7-27% be strangled there; 1000 (the default) keeps it at 2-6% (4 seeds, 400 generations).</summary>
        public double killCost = 1000;
    }

    /// <summary>A plant in the population. Body and stats are grown once, when it is born, and cached.</summary>
    public sealed class TreePlant
    {
        public int id, born;
        public TreeGenome genome;
        public TreeBody body;
        public TreeStats stats;
        public double[] descriptor;
        // this generation
        public double energy, net, novelty, score;
        public int roundsStrangled, roundsShaded, kills;
        public bool alive;

        public TreePlant(TreeGenome g, int id, int born, TreeModel model)
        {
            genome = g; this.id = id; this.born = born;
            body = TreeGrowth.Grow(g, model);
            stats = TreeEval.Evaluate(g, body, model);
            descriptor = TreeEvolution.Describe(g, body, stats, model);
        }
    }

    public struct TreeGenStats
    {
        public int gen, alive, viable;
        public int cellCapped, passCapped;  // plants a compute guard stopped (should stay near 0 in the physical model)
        public double strangledShare;       // tree-rounds that ended strangled
        public double shadedShare;          // tree-rounds that ended shaded out (self-thinning)
        public double meanGrip, meanHeight, maxHeight, meanTrunkR, meanNet, bestNet, meanSeeds, meanCells, meanLeaves;
        public double meanWood, meanStress, meanWindShare, meanDecay, bestHeight, meanPasses;
        public string bestRules;

        public const string CsvHeader = "gen,alive,viable,strangled,shaded,grip,height,max_height,trunk_r,net,best_net,seeds,cells,leaves,wood,load,wind_share,decay,passes,best_height,cell_capped,pass_capped,best_rules";
        public string Csv() => FormattableString.Invariant(
            $"{gen},{alive},{viable},{strangledShare:0.000},{shadedShare:0.000},{meanGrip:0.000},{meanHeight:0.00},{maxHeight:0.00},{meanTrunkR:0.000},{meanNet:0.0},{bestNet:0.0},{meanSeeds:0.00},{meanCells:0},{meanLeaves:0},{meanWood:0.00},{meanStress:0.00},{meanWindShare:0.00},{meanDecay:0.000},{meanPasses:0.0},{bestHeight:0.00},{cellCapped},{passCapped},{bestRules}");
    }

    /// <summary>The selection loop: stands of ten compete for light and strangle each other, three reshuffles a
    /// generation; score = z(net energy) + z(seeds) + w × z(novelty); top 4 kept, the rest bred by tournament of 3
    /// with mutation (no crossover). Nothing rewards height, trunk thickness or shape directly.</summary>
    public sealed class TreeEvolution
    {
        public readonly TreeEvoConfig cfg;
        public readonly Random rng;
        public List<TreePlant> population = new List<TreePlant>();
        public int generation;
        public readonly List<TreeGenStats> history = new List<TreeGenStats>();
        /// <summary>The last round's stands of the last generation evaluated (for viewing).</summary>
        public readonly List<(TreePlant[] plants, StandResult result)> lastStands = new List<(TreePlant[], StandResult)>();
        readonly List<double[]> archive = new List<double[]>();
        int nextId;

        public TreeEvolution(TreeEvoConfig cfg)
        {
            this.cfg = cfg;
            rng = new Random(cfg.seed);
            var start = TreeGenome.Starting();
            for (int i = 0; i < cfg.population; i++)
            {
                var g = start.Clone();
                g.Mutate(rng, cfg.firstMutation, cfg.model.decayMax, cfg.model.evolvePasses ? cfg.model.steps : 0);
                population.Add(new TreePlant(g, nextId++, 0, cfg.model));
            }
        }

        /// <summary>Evaluates the current population, records its stats, then breeds the next one.</summary>
        public TreeGenStats Step()
        {
            var st = Evaluate();
            history.Add(st);
            Reproduce();
            generation++;
            return st;
        }

        /// <summary>Stands, light, strangling, novelty and score for the current population (no breeding).</summary>
        public TreeGenStats Evaluate()
        {
            int n = population.Count;
            foreach (var p in population) { p.energy = 0; p.roundsStrangled = 0; p.roundsShaded = 0; p.kills = 0; }
            int treeRounds = 0, strangled = 0, shaded = 0;
            var order = Enumerable.Range(0, n).ToArray();
            var gs = new List<TreeGenome>(); var bs = new List<TreeBody>(); var ss = new List<TreeStats>();
            for (int round = 0; round < cfg.rounds; round++)
            {
                bool last = round == cfg.rounds - 1;
                if (last) lastStands.Clear();
                Shuffle(order);
                for (int s0 = 0; s0 < n; s0 += cfg.stand)
                {
                    int m = Math.Min(cfg.stand, n - s0);
                    var members = new int[m];
                    gs.Clear(); bs.Clear(); ss.Clear();
                    for (int j = 0; j < m; j++)
                    {
                        var p = population[members[j] = order[s0 + j]];
                        gs.Add(p.genome); bs.Add(p.body); ss.Add(p.stats);
                    }
                    var r = new StandResult(m);
                    TreeStand.Plant(r, cfg.standRadius, rng, cfg.model.plot);
                    TreeStand.Compete(gs, bs, ss, r, cfg.killCost, cfg.model.shadeDeath, cfg.model.plot);
                    for (int j = 0; j < m; j++)
                    {
                        var p = population[members[j]];
                        p.energy += r.energy[j];
                        p.kills += r.kills[j];
                        if (r.shaded[j]) { p.roundsShaded++; shaded++; }
                        else if (r.dead[j]) { p.roundsStrangled++; strangled++; }
                        treeRounds++;
                    }
                    if (last) lastStands.Add((members.Select(i => population[i]).ToArray(), r));
                }
            }
            foreach (var p in population)
            {
                p.energy /= cfg.rounds;
                p.net = p.energy - p.stats.cost;
                p.alive = p.stats.viable && p.net > 0;
            }
            Novelty();
            Score();

            var st = new TreeGenStats
            {
                gen = generation,
                strangledShare = treeRounds > 0 ? (double)strangled / treeRounds : 0,
                shadedShare = treeRounds > 0 ? (double)shaded / treeRounds : 0,
            };
            TreePlant best = null;
            foreach (var p in population)
            {
                if (p.stats.viable) st.viable++;
                st.meanGrip += p.genome.rootGrip;
                st.meanHeight += p.stats.height;
                st.maxHeight = Math.Max(st.maxHeight, p.stats.height);
                st.meanTrunkR += p.body.BaseRadius;
                st.meanCells += p.stats.cells;
                st.meanLeaves += p.stats.leaves;
                st.meanWood += p.stats.woodVolume;
                st.meanStress += p.stats.stress;
                st.meanWindShare += p.stats.windShare;
                st.meanDecay += p.genome.decay;
                st.meanPasses += cfg.model.Passes(p.genome);
                if (p.body.hitCellCap) st.cellCapped++;
                if (p.body.hitPassCap) st.passCapped++;
                if (!p.alive) continue;
                st.alive++;
                st.meanNet += p.net;
                st.meanSeeds += p.stats.seeds;
                st.bestNet = Math.Max(st.bestNet, p.net);
                if (best == null || p.score > best.score) best = p;
            }
            st.meanGrip /= n; st.meanHeight /= n; st.meanTrunkR /= n; st.meanCells /= n; st.meanLeaves /= n;
            st.meanWood /= n; st.meanStress /= n; st.meanWindShare /= n; st.meanDecay /= n; st.meanPasses /= n;
            if (st.alive > 0) { st.meanNet /= st.alive; st.meanSeeds /= st.alive; }
            st.bestRules = best?.genome.RuleString() ?? "-";
            st.bestHeight = best?.stats.height ?? 0;
            evaluated = population.OrderByDescending(p => p.score).ToList();
            Best = evaluated[0];
            return st;
        }

        /// <summary>The best plant of the last evaluation (by score; living plants first). <see cref="Step"/> breeds
        /// right after evaluating, so this, <see cref="evaluated"/> and <see cref="lastStands"/> describe the generation
        /// just scored, not the new one in <see cref="population"/>.</summary>
        public TreePlant Best { get; private set; }
        /// <summary>The last population evaluated, best first.</summary>
        public List<TreePlant> evaluated = new List<TreePlant>();

        /// <summary>Living plants: z(net) + z(seeds) + w × z(novelty). Below every living plant come the viable but
        /// net-negative ones, then the non-viable, each band ranked by net energy. (The reference gave all of them one
        /// tied minimum. When fewer than 5 live, breeding draws from everyone, so with a tie selection stopped and the
        /// population drifted: a costly model could never climb back out.)</summary>
        void Score()
        {
            var live = population.Where(p => p.alive).ToList();
            double min = 0;
            if (live.Count > 0)
            {
                Z(live, p => p.net, out double mN, out double sN);
                Z(live, p => p.stats.seeds, out double mS, out double sS);
                Z(live, p => p.novelty, out double mV, out double sV);
                min = double.MaxValue;
                foreach (var p in live)
                {
                    p.score = (p.net - mN) / sN + (p.stats.seeds - mS) / sS + cfg.noveltyWeight * (p.novelty - mV) / sV;
                    min = Math.Min(min, p.score);
                }
            }
            Band(population.Where(p => !p.alive && p.stats.viable).ToList(), min - 2);
            Band(population.Where(p => !p.stats.viable).ToList(), min - 4);

            // net energy mapped into [top − 1, top]
            static void Band(List<TreePlant> ps, double top)
            {
                if (ps.Count == 0) return;
                double lo = ps.Min(p => p.net), hi = ps.Max(p => p.net), span = Math.Max(hi - lo, 1e-9);
                foreach (var p in ps) p.score = top - 1 + (p.net - lo) / span;
            }
        }

        static void Z(List<TreePlant> ps, Func<TreePlant, double> f, out double mean, out double sd)
        {
            mean = ps.Average(f);
            double m = mean, v = ps.Sum(p => (f(p) - m) * (f(p) - m)) / ps.Count;
            sd = v > 1e-12 ? Math.Sqrt(v) : 1;
        }

        void Novelty()
        {
            int n = population.Count, dims = population[0].descriptor.Length;
            var pool = new List<double[]>(n + archive.Count);
            foreach (var p in population) pool.Add(p.descriptor);
            pool.AddRange(archive);
            // standardise each dimension over population + archive
            var mean = new double[dims]; var inv = new double[dims];
            foreach (var d in pool) for (int i = 0; i < dims; i++) mean[i] += d[i];
            for (int i = 0; i < dims; i++) mean[i] /= pool.Count;
            foreach (var d in pool) for (int i = 0; i < dims; i++) inv[i] += (d[i] - mean[i]) * (d[i] - mean[i]);
            for (int i = 0; i < dims; i++) { double sd = Math.Sqrt(inv[i] / pool.Count); inv[i] = sd > 1e-9 ? 1 / sd : 0; }
            int k = Math.Min(cfg.noveltyK, pool.Count - 1);
            var near = new double[Math.Max(k, 1)];
            for (int a = 0; a < n; a++)
            {
                for (int j = 0; j < near.Length; j++) near[j] = double.MaxValue;
                var da = pool[a];
                for (int b = 0; b < pool.Count; b++)
                {
                    if (b == a) continue;
                    var db = pool[b];
                    double d2 = 0;
                    for (int i = 0; i < dims; i++) { double t = (da[i] - db[i]) * inv[i]; d2 += t * t; }
                    if (d2 >= near[near.Length - 1]) continue;
                    int j2 = near.Length - 1;
                    while (j2 > 0 && near[j2 - 1] > d2) { near[j2] = near[j2 - 1]; j2--; }
                    near[j2] = d2;
                }
                double sum = 0; int c = 0;
                for (int j = 0; j < k; j++) if (near[j] < double.MaxValue) { sum += Math.Sqrt(near[j]); c++; }
                population[a].novelty = c > 0 ? sum / c : 0;
            }
            for (int i = 0; i < cfg.archivePerGen; i++)
            {
                var d = population[rng.Next(n)].descriptor;
                if (archive.Count < cfg.archiveSize) archive.Add(d);
                else archive[rng.Next(archive.Count)] = d;
            }
        }

        void Reproduce()
        {
            var ranked = population.OrderByDescending(p => p.score).ToList();
            var next = new List<TreePlant>(population.Count);
            for (int i = 0; i < cfg.elites && i < ranked.Count; i++) next.Add(ranked[i]);
            var pool = population.Where(p => p.alive).ToList();
            if (pool.Count < 5) pool = population;
            while (next.Count < population.Count)
            {
                TreePlant win = null;
                for (int t = 0; t < cfg.tournament; t++)
                {
                    var c = pool[rng.Next(pool.Count)];
                    if (win == null || c.score > win.score) win = c;
                }
                var g = win.genome.Clone();
                g.Mutate(rng, 1, cfg.model.decayMax, cfg.model.evolvePasses ? cfg.model.steps : 0);
                next.Add(new TreePlant(g, nextId++, generation + 1, cfg.model));
            }
            population = next;
        }

        void Shuffle(int[] a)
        {
            for (int i = a.Length - 1; i > 0; i--) { int j = rng.Next(i + 1); (a[i], a[j]) = (a[j], a[i]); }
        }

        /// <summary>The 26-number shape descriptor novelty is measured in.</summary>
        public static double[] Describe(TreeGenome g, TreeBody b, TreeStats s, TreeModel model)
        {
            double n = Math.Max(1, s.cells);
            return new[]
            {
                s.trunks / n, s.branches / n, s.leaves / n, s.fruit / n,
                s.cells / (double)model.maxCells,
                s.height,
                s.height / (s.width + 0.1),
                b.BaseRadius,
                s.canopySpread,
                s.comOffset,
                (g.traits[0].spikiness + g.traits[1].spikiness) / 2,
                (g.traits[0].discolour + g.traits[1].discolour + g.traits[2].discolour + g.traits[3].discolour) / 4,
                g.spread,
                (g.traits[0].tropism + g.traits[1].tropism) / 2,
                (g.traits[0].turn + g.traits[1].turn) / 2,
                g.azimuth,
                g.leafLen, g.leafAspect, g.leafLobes, g.leafPoint, g.leafCluster,
                g.rootRate, g.rootReach, g.rootGrip, g.rootThick,
                s.groundRoots,
                model.Passes(g),
            };
        }
    }
}
