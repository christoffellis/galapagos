using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace EvolutionReplay.Pond.Sim
{
    /// <summary>Species as reproductive isolation (the biological species concept): every so often, cut the living
    /// creatures in two along their main genetic axis and keep the cut when the halves could hardly have a fertile clutch
    /// together (mean PondGenome.Fertility across &lt; speciesCross), recursing into each half. Ids stay stable: a group
    /// keeps the id most of its members had; a group split off from it gets a new id with that one as its parent.</summary>
    public sealed class PondSpecies
    {
        public sealed class Info
        {
            public int id, parent = -1, count, peak;
            public long firstTick, lastTick = -1;
            public string name;
            public float hue, hue2, size, diet;
            public bool extinct;
        }

        readonly PondSim sim;
        public readonly Dictionary<int, Info> all = new Dictionary<int, Info>();
        public readonly List<Info> living = new List<Info>();
        int nextId = 1, seaId;
        public int splits;

        public PondSpecies(PondSim sim) { this.sim = sim; }

        public Info Get(int id) => all.TryGetValue(id, out var s) ? s : null;

        public void Analyse()
        {
            var cs = sim.game != null ? sim.creatures.FindAll(c => !c.player) : sim.creatures;   // the player is no species
            int n = cs.Count;
            // reproductive isolation: split the whole population in two along its main genetic axis, keep the cut if the
            // halves can hardly breed (mean fertility across < speciesCross), and recurse into each half. Robust to the few
            // in-between creatures that would chain two clusters into one under single linkage.
            var groups = new Dictionary<int, List<int>>();
            var order = new List<int>();
            if (n > 0)
            {
                var f = Features(cs);
                // sterile sea visitors are one species of their own, always the same id: never cut, never a "split"
                var all0 = new List<int>(n); var sea = new List<int>();
                for (int i = 0; i < n; i++) (cs[i].visitor ? sea : all0).Add(i);
                var stack = new Stack<List<int>>(); if (all0.Count > 0) stack.Push(all0);
                var done = new List<List<int>>();
                if (sea.Count > 0)
                {
                    if (seaId == 0) { seaId = nextId++; all[seaId] = new Info { id = seaId, firstTick = sim.tick, name = Name(seaId) }; }
                    foreach (int i in sea) cs[i].species = seaId;
                    done.Add(sea);
                }
                seen.Clear();
                while (stack.Count > 0)
                {
                    var g = stack.Pop();
                    if (Bisect(cs, f, g, out var ga, out var gb)) { stack.Push(gb); stack.Push(ga); }
                    else done.Add(g);
                }
                foreach (var g in done) { g.Sort(); groups[g[0]] = g; order.Add(g[0]); }
                var keys = new List<int>(pending.Keys);
                foreach (int k in keys) if (!seen.Contains(k)) pending.Remove(k);
                foreach (int k in seen) { pending.TryGetValue(k, out int v); pending[k] = v + 1; }
            }
            // biggest groups claim their majority's old id first
            order.Sort((x, y) => groups[y].Count != groups[x].Count ? groups[y].Count.CompareTo(groups[x].Count) : x.CompareTo(y));
            var taken = new HashSet<int>();
            living.Clear();
            foreach (int r in order)
            {
                var members = groups[r];
                var votes = new Dictionary<int, int>();
                int best = 0, bestN = 0;
                foreach (int i in members)
                {
                    int s = cs[i].species;
                    if (s <= 0) continue;
                    votes.TryGetValue(s, out int v); v++; votes[s] = v;
                    if (v > bestN || (v == bestN && s < best)) { best = s; bestN = v; }
                }
                Info info;
                if (best > 0 && !taken.Contains(best)) info = all[best];
                else
                {
                    info = new Info { id = nextId++, parent = best > 0 ? best : -1, firstTick = sim.tick };
                    info.name = Name(info.id);
                    all[info.id] = info;
                    if (best > 0) splits++;
                }
                taken.Add(info.id);
                info.count = members.Count; info.peak = Math.Max(info.peak, info.count); info.lastTick = sim.tick; info.extinct = false;
                float hx = 0, hy = 0, h2 = 0, sz = 0, dt = 0;
                foreach (int i in members)
                {
                    var g = cs[i].gen;
                    cs[i].species = info.id;
                    float a = g[PondGenome.Hue] * MathF.PI * 2; hx += MathF.Cos(a); hy += MathF.Sin(a);
                    h2 += g[PondGenome.Hue2]; sz += g[PondGenome.Size]; dt += g[PondGenome.Diet];
                }
                float hh = MathF.Atan2(hy, hx) / (MathF.PI * 2); if (hh < 0) hh += 1;
                info.hue = hh; info.hue2 = h2 / members.Count; info.size = sz / members.Count; info.diet = dt / members.Count;
                living.Add(info);
            }
            foreach (var s in all.Values) if (!taken.Contains(s.id) && !s.extinct) { s.extinct = true; s.count = 0; }
        }

        const int NF = PondGenome.NG + 1 + PondGenome.NM;    // body genes (hue as a point on the wheel: 2) + markers

        /// <summary>Each creature as a point whose Euclidean distance tracks PondGenome.Distance (hue on a circle of
        /// circumference 1, so small hue steps match the wrapped difference).</summary>
        static float[][] Features(List<Creature> cs)
        {
            var f = new float[cs.Count][];
            for (int i = 0; i < cs.Count; i++)
            {
                var g = cs[i].gen; var v = new float[NF]; int k = 0;
                for (int q = 0; q < PondGenome.NG; q++)
                {
                    if (q == PondGenome.Hue)
                    {
                        float a = g.g[q] * MathF.PI * 2;
                        v[k++] = MathF.Cos(a) / (MathF.PI * 2); v[k++] = MathF.Sin(a) / (MathF.PI * 2);
                    }
                    else v[k++] = g.g[q];
                }
                for (int q = 0; q < PondGenome.NM; q++) v[k++] = g.m[q];
                f[i] = v;
            }
            return f;
        }

        /// <summary>Try to cut a group in two: main axis (power iteration), the best 1-D 2-means cut along it, then a few
        /// 2-means rounds in full gene space. True if both halves are big enough and reproductively isolated.</summary>
        bool Bisect(List<Creature> cs, float[][] f, List<int> g, out List<int> ga, out List<int> gb)
        {
            ga = gb = null;
            int min = Math.Max(2, sim.cfg.speciesMin), m = g.Count;
            if (m < 2 * min) return false;
            var mu = new float[NF];
            foreach (int i in g) for (int k = 0; k < NF; k++) mu[k] += f[i][k];
            for (int k = 0; k < NF; k++) mu[k] /= m;
            // main axis: power iteration on the covariance, started from the member farthest from the mean
            var ax = new float[NF]; float far = -1;
            foreach (int i in g) { float d = 0; for (int k = 0; k < NF; k++) { float e = f[i][k] - mu[k]; d += e * e; } if (d > far) { far = d; for (int k = 0; k < NF; k++) ax[k] = f[i][k] - mu[k]; } }
            if (far <= 1e-12f) return false;
            var nx = new float[NF];
            for (int it = 0; it < 24; it++)
            {
                Array.Clear(nx, 0, NF);
                foreach (int i in g)
                {
                    float p = 0; for (int k = 0; k < NF; k++) p += (f[i][k] - mu[k]) * ax[k];
                    for (int k = 0; k < NF; k++) nx[k] += p * (f[i][k] - mu[k]);
                }
                float len = 0; for (int k = 0; k < NF; k++) len += nx[k] * nx[k];
                len = MathF.Sqrt(len); if (len < 1e-12f) return false;
                for (int k = 0; k < NF; k++) ax[k] = nx[k] / len;
            }
            // the cut along the axis that minimises the within-halves spread (1-D 2-means, exact over sorted projections)
            var proj = new float[m];
            for (int t = 0; t < m; t++) { int i = g[t]; float p = 0; for (int k = 0; k < NF; k++) p += (f[i][k] - mu[k]) * ax[k]; proj[t] = p; }
            var idx = new int[m]; for (int t = 0; t < m; t++) idx[t] = t;
            Array.Sort((float[])proj.Clone(), idx);
            double tot = 0, tot2 = 0; foreach (float p in proj) { tot += p; tot2 += p * p; }
            double ls = 0, ls2 = 0, bestCost = double.MaxValue; int cut = -1;
            for (int t = 0; t < m - 1; t++)
            {
                float p = proj[idx[t]]; ls += p; ls2 += p * p;
                int nl = t + 1, nr = m - nl;
                double cost = (ls2 - ls * ls / nl) + ((tot2 - ls2) - (tot - ls) * (tot - ls) / nr);
                if (cost < bestCost) { bestCost = cost; cut = t; }
            }
            var lab = new bool[m];                         // true = side b
            for (int t = cut + 1; t < m; t++) lab[idx[t]] = true;
            // refine in full space
            var ca = new float[NF]; var cb = new float[NF];
            for (int it = 0; it < 8; it++)
            {
                Array.Clear(ca, 0, NF); Array.Clear(cb, 0, NF); int na = 0, nb = 0;
                for (int t = 0; t < m; t++) { var v = f[g[t]]; if (lab[t]) { nb++; for (int k = 0; k < NF; k++) cb[k] += v[k]; } else { na++; for (int k = 0; k < NF; k++) ca[k] += v[k]; } }
                if (na == 0 || nb == 0) return false;
                for (int k = 0; k < NF; k++) { ca[k] /= na; cb[k] /= nb; }
                bool moved = false;
                for (int t = 0; t < m; t++)
                {
                    var v = f[g[t]]; float da = 0, db = 0;
                    for (int k = 0; k < NF; k++) { float x = v[k] - ca[k], y = v[k] - cb[k]; da += x * x; db += y * y; }
                    bool b = db < da; if (b != lab[t]) { lab[t] = b; moved = true; }
                }
                if (!moved) break;
            }
            var left = new List<int>(); var right = new List<int>();
            for (int t = 0; t < m; t++) (lab[t] ? right : left).Add(g[t]);
            if (left.Count < min || right.Count < min) return false;
            // isolation: mean fertility across the cut, low in itself and against each half's own (a uniform cloud too
            // spread for most pairs to breed is not cut up: its halves are no more fertile within than across)
            float cap = sim.cfg.mateCap;
            float cross = MeanFertility(cs, left, right, cap);
            float within = MathF.Min(MeanFertility(cs, left, left, cap), MeanFertility(cs, right, right, cap));
            float limit = MathF.Min(sim.cfg.speciesCross, sim.cfg.speciesRatio * within);
            int sa = Majority(cs, left), sb = Majority(cs, right);
            if (sa > 0 && sb > 0 && sa != sb) limit *= sim.cfg.speciesKeep;    // hysteresis: an existing split stays split
            Trace?.Invoke(left.Count, right.Count, cross, within, cross < limit);
            if (cross >= limit) return false;
            if (!(sa > 0 && sb > 0 && sa != sb))
            {   // a new split: it must hold for speciesHold checks in a row before it counts (no flicker at the margin)
                int par = Majority(cs, g);
                if (par > 0)
                {
                    seen.Add(par);
                    pending.TryGetValue(par, out int k);
                    if (k + 1 < sim.cfg.speciesHold) return false;
                }
            }
            ga = left; gb = right;
            return true;
        }

        readonly Dictionary<int, int> pending = new Dictionary<int, int>();   // species id -> checks in a row a new cut of it passed
        readonly HashSet<int> seen = new HashSet<int>();

        /// <summary>Diagnostics hook: every cut tried (sizes, fertility across, the halves' own, kept).</summary>
        public static Action<int, int, float, float, bool> Trace;

        /// <summary>Mean fertility over (a strided sample of) the pairs of a x b (a == b: distinct pairs within a).</summary>
        static float MeanFertility(List<Creature> cs, List<int> a, List<int> b, float cap)
        {
            long pairs = (long)a.Count * b.Count; int stride = (int)Math.Max(1, pairs / 4000);
            stride |= 1;                                   // odd: the sample walks across rows instead of down one column
            double fs = 0; int np = 0;
            for (long q = 0; q < pairs; q += stride)
            {
                int i = a[(int)(q / b.Count)], j = b[(int)(q % b.Count)];
                if (i == j) continue;
                fs += PondGenome.Fertility(PondGenome.Distance(cs[i].gen, cs[j].gen), cap); np++;
            }
            return np > 0 ? (float)(fs / np) : 1f;
        }

        static int Majority(List<Creature> cs, List<int> g)
        {
            var votes = new Dictionary<int, int>(); int best = 0, bestN = 0;
            foreach (int i in g)
            {
                int s = cs[i].species; if (s <= 0) continue;
                votes.TryGetValue(s, out int v); v++; votes[s] = v;
                if (v > bestN || (v == bestN && s < best)) { best = s; bestN = v; }
            }
            return bestN * 2 > g.Count ? best : 0;
        }

        static readonly string[] A = { "Ka", "Lo", "Mi", "Zu", "Te", "Va", "Ri", "No", "Shi", "Pe", "Gu", "Ol", "Ae", "Bri", "Cy", "Du" };
        static readonly string[] B = { "ra", "lin", "dra", "mo", "phis", "nex", "ta", "vi", "lo", "su", "gor", "nia", "ce", "ptera", "don", "mys" };
        static readonly string[] C = { "", "x", "a", "on", "us", "is", "ella", "ops" };
        public static string Name(int id)
        {
            uint h = (uint)id * 2654435761u;
            return A[h % 16] + B[(h >> 4) % 16] + C[(h >> 8) % 8];
        }
    }

    public sealed partial class PondSim
    {
        public readonly PondSpecies species;
        public readonly StringBuilder census = new StringBuilder();
        /// <summary>Mean appeal of the adult males (colour contrast + finnage, PondGenome.Appeal): sexual selection's trace.</summary>
        float MaleAppeal()
        {
            float s = 0; int n = 0;
            foreach (var c in creatures) if (c.male && !c.player && !c.visitor && c.Mature(cfg)) { s += c.gen.Appeal; n++; }
            return n > 0 ? s / n : 0f;
        }
        public const string CensusHeader = "tick,pop,eggs,carcasses,plants,leaf_food,species,splits,size,diet,tail,fins,eyes,spikes,clutch,armor,grad,showy,"
                                         + "def_ret,def_ca,def_cr,births,matings,mate_fails,eggs_eaten,kills,d_starved,d_killed,d_old,meat_eaters,"
                                         + "toward_food,mean_speed,max_gen,d_stranded,water,plankton,sea,arrived,male_appeal,rejections";
        public string lastCensus = "";

        void Census()
        {
            if (census.Length == 0) census.AppendLine(CensusHeader);
            int n = creatures.Count, eggs = 0, carc = 0;
            int plank = 0, sea = 0;
            foreach (var m in meat) if (m.egg) eggs++; else if (m.plankton) plank++; else carc++;
            foreach (var c in creatures) if (FromSea(c)) sea++;
            float food = 0; foreach (var l in leaves) food += l.full * l.Energy(cfg);
            var mean = new float[PondGenome.NG];
            int dr = 0, dc = 0, dk = 0, meaters = 0, seeing = 0, toward = 0, maxGen = 0; float spd = 0;
            foreach (var c in creatures)
            {
                for (int i = 0; i < PondGenome.NG; i++) mean[i] += c.gen[i];
                if (c.RetFill(cfg) < cfg.deficient && c.gen[PondGenome.Eyes] > 0.05f) dr++;
                if (c.CaFill(cfg) < cfg.deficient && c.gen[PondGenome.Spikes] > 0.05f) dc++;
                if (c.CrFill(cfg) < cfg.deficient) dk++;
                if (c.gen[PondGenome.Diet] > 0.5f) meaters++;
                spd += c.speed; maxGen = Math.Max(maxGen, c.generation);
                // heading toward the food its diet seeks (a check that the instinct works)
                V3? target = c.gen[PondGenome.Diet] > 0.5f ? c.meatT?.pos : c.leafT?.pos;
                if (target.HasValue)
                {
                    seeing++;
                    if (V3.Dot((target.Value - c.pos).Norm, c.Forward) > 0.7f) toward++;
                }
            }
            float inv = n > 0 ? 1f / n : 0;
            var ci = CultureInfo.InvariantCulture;
            var row = new StringBuilder();
            row.Append(tick).Append(',').Append(n).Append(',').Append(eggs).Append(',').Append(carc).Append(',').Append(plants.Count).Append(',')
               .Append(food.ToString("0.0", ci)).Append(',').Append(species.living.Count).Append(',').Append(species.splits);
            for (int i = 0; i < PondGenome.NG; i++)
                if (i != PondGenome.Hue && i != PondGenome.Hue2) row.Append(',').Append((mean[i] * inv).ToString("0.000", ci));
            row.Append(',').Append((dr * inv).ToString("0.000", ci)).Append(',').Append((dc * inv).ToString("0.000", ci)).Append(',').Append((dk * inv).ToString("0.000", ci));
            row.Append(',').Append(births).Append(',').Append(matings).Append(',').Append(mateFails).Append(',').Append(eggsEaten).Append(',').Append(kills);
            row.Append(',').Append(deaths[1]).Append(',').Append(deaths[2]).Append(',').Append(deaths[3]).Append(',').Append(meaters);
            row.Append(',').Append((seeing > 0 ? (float)toward / seeing : 0).ToString("0.000", ci)).Append(',').Append((spd * inv).ToString("0.000", ci)).Append(',').Append(maxGen)
               .Append(',').Append(deaths[4]).Append(',').Append(world.water.ToString("0.000", ci))
               .Append(',').Append(plank).Append(',').Append(sea).Append(',').Append(arrived)
               .Append(',').Append(MaleAppeal().ToString("0.000", ci)).Append(',').Append(rejections);
            lastCensus = row.ToString();
            census.AppendLine(lastCensus);
            births = matings = mateFails = eggsEaten = kills = 0;
            Array.Clear(deaths, 0, deaths.Length);
        }
    }
}
