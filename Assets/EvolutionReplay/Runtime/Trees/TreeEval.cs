using System;
using System.Collections.Generic;

namespace EvolutionReplay.Trees
{
    /// <summary>Per-plant numbers from evaluate(): computed once per genome, cached with the body.</summary>
    public sealed class TreeStats
    {
        public int cells, trunks, branches, leaves, fruit, leafK;
        public double leafCellArea, passDown;
        public double soloLight;            // light this tree catches standing alone
        public double woodVolume, rootVolume, waterFactor;
        public int groundRoots;
        public double seeds;
        public double cost;
        public double mass, comOffset;
        /// <summary>Load on the root plate: foot-of-trunk moment (weight + wind) over what the trunk and roots anchor.
        /// 1 or more topples.</summary>
        public double stress;
        public double windShare;            // share of the foot moment that is wind
        public double height, width, canopySpread;
        public bool viable;                 // a leaf, a fruit and stress below 1
    }

    /// <summary>evaluate() and the shared light grid (Plant Genome Handoff, "Derived numbers").</summary>
    public static class TreeEval
    {
        public const double LeafCell = 0.45;       // LEAF_CELL, shading grid size
        public const double NodeCost = 0.05, WoodCost = 20, LeafUpkeep = 0.12, StabK = 300;
        public const double RootCost = 20, RootEach = 0.05;

        /// <summary>Area of one leaf cell (a cluster of k leaves).</summary>
        public static double LeafCellArea(TreeGenome g)
        {
            double L = 0.15 + 0.4 * g.leafLen, W = L * (0.25 + 0.75 * g.leafAspect);
            return Math.Max(0.3, 0.785 * L * W * (1 - 0.4 * g.leafLobes) * 32) * g.LeafK;
        }

        /// <summary>Share of light a leaf cell lets through to the leaves below it.</summary>
        public static double PassDown(TreeGenome g)
        {
            double t = Math.Min(0.9, 0.55 + 0.25 * g.leafLobes + 0.15 * (1 - g.leafAspect));
            return Math.Pow(t, 0.5 + 0.5 * g.LeafK);
        }

        public static TreeStats Evaluate(TreeGenome g, TreeBody b, TreeModel model)
        {
            var s = new TreeStats { cells = b.count, leafK = g.LeafK, leafCellArea = LeafCellArea(g), passDown = PassDown(g) };
            double area = s.leafCellArea;
            double fSize = g.traits[3].size, fluff = g.traits[3].spikiness;
            double seedSum = 0, mass = 0, mx = 0, mz = 0;
            double leafY = 0, leafY2 = 0;
            for (int i = 0; i < b.count; i++)
            {
                V3 e = b.end[i];
                s.height = Math.Max(s.height, e.y);
                s.width = Math.Max(s.width, Math.Sqrt(e.x * e.x + e.z * e.z));
                switch (b.type[i])
                {
                    case Cell.T:
                    case Cell.B:
                        if (b.type[i] == Cell.T) s.trunks++; else s.branches++;
                        double v = Math.PI * b.radius[i] * b.radius[i] * b.segLength[i];
                        s.woodVolume += v;
                        V3 mid = (b.start[i] + e) * 0.5;
                        mass += v * 6; mx += v * 6 * mid.x; mz += v * 6 * mid.z;
                        break;
                    case Cell.L:
                        s.leaves++;
                        mass += 0.02 * area; mx += 0.02 * area * e.x; mz += 0.02 * area * e.z;
                        leafY += e.y; leafY2 += e.y * e.y;
                        break;
                    case Cell.F:
                        s.fruit++;
                        mass += 0.03; mx += 0.03 * e.x; mz += 0.03 * e.z;
                        double hs = Math.Max(0.05, Math.Min(1.5, e.y / 6));
                        double range = hs * (0.5 + 1.5 * fluff) * (1.3 - fSize);
                        seedSum += (0.3 + fSize) * (0.2 + range);
                        break;
                }
            }
            if (s.leaves > 0)
            {
                double m = leafY / s.leaves;
                s.canopySpread = Math.Sqrt(Math.Max(0, leafY2 / s.leaves - m * m));
            }
            foreach (var r in b.roots)
            {
                double v = Math.PI * r.radius * r.radius * r.length;
                s.rootVolume += v;
                if (r.ground) s.groundRoots++;
                // a root hangs straight down from its branch: its mass sits under the branch end
                mass += v * 6; mx += v * 6 * r.start.x; mz += v * 6 * r.start.z;
            }
            s.waterFactor = 0.7 + 0.3 * Math.Min(1.0, s.groundRoots / 8.0);
            s.seeds = Math.Log(1 + seedSum);

            double meanSpike = (g.traits[0].spikiness + g.traits[1].spikiness) / 2;
            s.cost = NodeCost * b.count
                   + WoodCost * s.woodVolume
                   + s.fruit * (0.25 + 0.5 * fSize + 0.3 * fluff)
                   + 2 * meanSpike * (s.trunks + s.branches) * 0.3
                   + LeafUpkeep * Math.Pow(area, 1.3) * s.leaves / Math.Pow(s.leafK, 0.3)
                   + RootCost * s.rootVolume + RootEach * b.roots.Count;

            s.mass = mass;
            if (mass > 0) { mx /= mass; mz /= mass; }
            s.comOffset = Math.Sqrt(mx * mx + mz * mz);
            double rb = b.PlateRadius;          // the root plate anchors it (at pipeArea 1: the trunk's base)
            // with no wind and no load-bearing wood this is the reference's mass x offset / (300 r^3) / anchorage
            double moment = b.baseGravityMoment + b.baseWindMoment;
            s.windShare = moment > 0 ? b.baseWindMoment / moment : 0;
            s.stress = moment / (StabK * rb * rb * rb) / (1 + 0.12 * s.groundRoots * (0.5 + g.rootThick));
            s.viable = s.leaves > 0 && s.fruit > 0 && s.stress < 1;

            var one = new[] { b };
            var lit = new double[1];
            Light(one, new[] { g }, null, null, null, lit);
            s.soloLight = lit[0];
            return s;
        }

        /// <summary>The light column a point falls in (round half to even, as the reference bins).</summary>
        public static long ColumnKey(double x, double z, int wrap = 0)
        {
            long ix = (long)Math.Round(x / LeafCell, MidpointRounding.ToEven);
            long iz = (long)Math.Round(z / LeafCell, MidpointRounding.ToEven);
            if (wrap > 0) { ix = ((ix % wrap) + wrap) % wrap; iz = ((iz % wrap) + wrap) % wrap; }
            return (ix << 32) ^ (iz & 0xFFFFFFFFL);
        }

        struct LeafPt { public double y; public int tree; }

        [ThreadStatic] static Dictionary<long, List<LeafPt>> columns;
        [ThreadStatic] static List<List<LeafPt>> spare;

        /// <summary>The light grid. With <paramref name="wrap"/> &gt; 0 the columns wrap round a square of that many
        /// columns (a stand on a tile of continuous forest). Leaf end points (plus each tree's planting offset) go into
        /// <see cref="LeafCell"/> columns of (x, z); in each column, top first, a leaf gets its tree's leaf-cell area times
        /// the product of the pass-down of every leaf above it, whoever's it is. Trees with skip[i] set have no leaves.</summary>
        public static void Light(IReadOnlyList<TreeBody> bodies, IReadOnlyList<TreeGenome> genomes,
            double[] offX, double[] offZ, bool[] skip, double[] light, int wrap = 0)
        {
            columns ??= new Dictionary<long, List<LeafPt>>();
            spare ??= new List<List<LeafPt>>();
            foreach (var c in columns.Values) { c.Clear(); spare.Add(c); }
            columns.Clear();
            int n = bodies.Count;
            var area = new double[n];
            var pass = new double[n];
            for (int t = 0; t < n; t++)
            {
                light[t] = 0;
                if (skip != null && skip[t]) continue;
                area[t] = LeafCellArea(genomes[t]);
                pass[t] = PassDown(genomes[t]);
                var b = bodies[t];
                double ox = offX?[t] ?? 0, oz = offZ?[t] ?? 0;
                for (int i = 0; i < b.count; i++)
                {
                    if (b.type[i] != Cell.L) continue;
                    // round half to even, as the reference (numpy) bins: matches its starting-tree light exactly
                    long key = ColumnKey(b.end[i].x + ox, b.end[i].z + oz, wrap);
                    if (!columns.TryGetValue(key, out var col))
                    {
                        if (spare.Count > 0) { col = spare[spare.Count - 1]; spare.RemoveAt(spare.Count - 1); }
                        else col = new List<LeafPt>();
                        columns[key] = col;
                    }
                    col.Add(new LeafPt { y = b.end[i].y, tree = t });
                }
            }
            foreach (var col in columns.Values)
            {
                if (col.Count > 1) col.Sort((a, c) => c.y.CompareTo(a.y));
                double through = 1;
                foreach (var lp in col)
                {
                    light[lp.tree] += area[lp.tree] * through;
                    through *= pass[lp.tree];
                }
            }
        }
    }
}
