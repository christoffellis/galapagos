using System;
using System.Collections.Generic;

namespace EvolutionReplay.Trees
{
    /// <summary>Double-precision vector for the tree sim (keeps the core free of UnityEngine so it runs headless).</summary>
    public struct V3
    {
        public double x, y, z;
        public V3(double x, double y, double z) { this.x = x; this.y = y; this.z = z; }
        public static V3 operator +(V3 a, V3 b) => new V3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static V3 operator -(V3 a, V3 b) => new V3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static V3 operator *(V3 a, double k) => new V3(a.x * k, a.y * k, a.z * k);
        public static double Dot(V3 a, V3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static V3 Cross(V3 a, V3 b) => new V3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        public double Length => Math.Sqrt(x * x + y * y + z * z);
        public V3 Normalized { get { double l = Length; return l > 1e-12 ? this * (1 / l) : new V3(0, 1, 0); } }
        public override string ToString() => $"({x:0.###}, {y:0.###}, {z:0.###})";
    }

    /// <summary>An aerial root hanging from the end of a branch cell. Not a cell.</summary>
    public struct TreeRoot
    {
        public int cell;          // the branch cell it hangs from
        public V3 start;          // the branch cell's end point
        public double length, radius;
        /// <summary>Long enough to reach the ground from where it starts (props the tree, feeds water).</summary>
        public bool ground;
    }

    /// <summary>A grown tree: cells in breadth-first order (a parent always comes before its children),
    /// positions, pipe-model radii and aerial roots. Built once per genome and cached.</summary>
    public sealed class TreeBody
    {
        public int count;
        public Cell[] type;
        public int[] parent, depth, childCount;
        public V3[] start, end, dir;
        public double[] azimuth, segLength, radius;
        public readonly List<TreeRoot> roots = new List<TreeRoot>();

        internal TreeBody(int cap)
        {
            type = new Cell[cap]; parent = new int[cap]; depth = new int[cap]; childCount = new int[cap];
            start = new V3[cap]; end = new V3[cap]; dir = new V3[cap];
            azimuth = new double[cap]; segLength = new double[cap]; radius = new double[cap];
        }

        /// <summary>Radius of the trunk's base cell.</summary>
        public double BaseRadius => radius[0];
        /// <summary>The root plate's radius (what anchors the tree): the full pipe sum at the foot (TreeModel.pipeArea),
        /// or the trunk if the load made that thicker. At pipeArea 1 it is the trunk's base radius.</summary>
        public double PlateRadius => Math.Max(radius[0], plateRadius);
        internal double plateRadius;
        /// <summary>Pipe-model radius before any thickening for load (× the trunk's safety factor).</summary>
        public double[] pipeRadius;
        /// <summary>Bending moment at the foot of the trunk: weight (lever arm of the centre of mass) and wind.</summary>
        public double baseGravityMoment, baseWindMoment;
        /// <summary>Growth stopped at the cell cap / was still adding cells in the last pass (a compute guard bound it).</summary>
        public bool hitCellCap, hitPassCap;
        /// <summary>Cells shed by self-pruning while it grew.</summary>
        public int shed;
        internal bool[] gone; internal int[] born;      // self-pruning's scratch, kept for the body's next growth
        // scratch for Prune, Compact and Mechanics (they used to allocate it every pass)
        internal double[] sBal, sR2, sM, sMx, sMz, sA, sAy, sPmax, sPfull; internal int[] sMap;
        internal Dictionary<long, List<int>> sCols; internal List<List<int>> sSpare;

        /// <summary>A scratch array of at least n (as long as the body's capacity), its first n cleared.</summary>
        internal T[] Scratch<T>(ref T[] a, int n)
        {
            if (a == null || a.Length < n) a = new T[Math.Max(n, type.Length)];
            else Array.Clear(a, 0, n);
            return a;
        }

        /// <summary>Empty again, for TreeGrowth.Grow to grow another tree into (the arrays are kept).</summary>
        internal TreeBody Clear()
        {
            count = 0; roots.Clear();
            Array.Clear(childCount, 0, childCount.Length); Array.Clear(radius, 0, radius.Length);
            if (gone != null) Array.Clear(gone, 0, gone.Length);
            if (born != null) Array.Clear(born, 0, born.Length);
            pipeRadius = null; plateRadius = 0; baseGravityMoment = baseWindMoment = 0; hitCellCap = hitPassCap = false; shed = 0;
            return this;
        }
    }

    /// <summary>grow(): applies the rules for up to <see cref="TreeModel.steps"/> passes, capped at
    /// <see cref="TreeModel.maxCells"/> cells. Radii come from the pipe model and, under a physical model, are thickened
    /// wherever the load needs it. Deterministic, so a plant grows once and caches the result.
    /// Checked against the reference export: under <see cref="TreeModel.Reference"/> the starting genome gives the same
    /// 221 cells, positions and radii.</summary>
    public static class TreeGrowth
    {
        public const double TipR = 0.016;      // TIP_R
        public const int MaxRoots = 40;
        public const double WoodDensity = 6;   // mass per unit wood volume (as the reference's stability check)
        const double Golden = 2.39996;

        public static TreeBody Grow(TreeGenome g, TreeModel m) => Grow(g, m, null);

        /// <summary>As Grow, but into reuse (a body from an earlier growth, emptied first) when it fits: for callers that
        /// only read the body and let it go (TreeForest.Grown), so a planet's thousands of trees don't each leave
        /// half a megabyte of garbage. The tree is the same.</summary>
        public static TreeBody Grow(TreeGenome g, TreeModel m, TreeBody reuse)
        {
            int steps = m.Passes(g), maxCells = m.maxCells;
            var b = reuse != null && reuse.type.Length == maxCells ? reuse.Clear() : new TreeBody(maxCells);
            // 1. one trunk cell at the origin pointing up
            Add(b, g, Cell.T, -1, 0, new V3(0, 0, 0), new V3(0, 1, 0), 0);

            // 2. breadth-first passes: every cell added in the previous pass applies its rule
            int from = 0, to = 1;
            bool[] gone = m.selfPrune ? (b.gone ??= new bool[maxCells]) : null;
            int[] born = m.selfPrune ? (b.born ??= new int[maxCells]) : null;
            for (int pass = 0; pass < steps && b.count < maxCells; pass++)
            {
                for (int p = from; p < to && b.count < maxCells; p++)
                {
                    if (gone != null && gone[p]) continue;
                    var rule = g.Rule(b.type[p]);
                    if (rule == null || rule.Count == 0) continue;
                    int n = rule.Count, d = b.depth[p] + 1;
                    V3 pd = b.dir[p];
                    // zero-azimuth perpendicular: dir x X, or dir x Z when dir.x > 0.9 (signed, as the reference does)
                    V3 p0 = V3.Cross(pd, pd.x > 0.9 ? new V3(0, 0, 1) : new V3(1, 0, 0)).Normalized;
                    V3 q0 = V3.Cross(pd, p0);
                    double pitch = g.spread * (n > 1 ? 1.0 : 0.5) + g[b.type[p]].turn * 0.4;
                    pitch = Math.Max(0.02, Math.Min(2.6, pitch));
                    double cp = Math.Cos(pitch), sp = Math.Sin(pitch);
                    for (int k = 0; k < n && b.count < maxCells; k++)
                    {
                        // 3. azimuth
                        double az = b.azimuth[p] + g.azimuth * Golden * (k + d) + (1 - g.azimuth) * 2 * Math.PI * k / n;
                        V3 perp = p0 * Math.Cos(az) + q0 * Math.Sin(az);
                        // 4. pitch
                        V3 nd = pd * cp + perp * sp;
                        if (born != null) born[b.count] = pass + 1;
                        Add(b, g, rule[k], p, d, b.end[p], nd, az);
                        b.childCount[p]++;
                    }
                }
                from = to; to = b.count;
                if (gone != null && pass + 1 >= m.pruneAge && Prune(b, g, m, gone, born, pass + 1))
                {
                    // shed cells free their slots; this pass's cells are the tail of breadth-first order
                    Compact(b, gone, born);
                    Array.Clear(gone, 0, gone.Length);
                    to = b.count;
                    for (from = to; from > 0 && born[from - 1] == pass + 1; from--) { }
                }
                if (pass == steps - 1 && steps >= m.steps && to > from) b.hitPassCap = HasGrowingCell(b, g, from, to);
                if (b.count >= maxCells) b.hitCellCap = true;
            }

            // 8 (before the radii: roots weigh on their branches). aerial roots from branch cells at depth 2 or more
            double rootLen = 0.6 + 9 * g.rootReach, rootR = 0.008 + 0.03 * g.rootThick;
            for (int i = 0; i < b.count && b.roots.Count < MaxRoots; i++)
            {
                if (b.type[i] != Cell.B || b.depth[i] < 2) continue;
                double u = (double)(((ulong)i * 2654435761UL) & 0xFFFFFFFFUL) / 4294967296.0;
                if (u >= 0.7 * g.rootRate) continue;
                V3 s = b.end[i];
                b.roots.Add(new TreeRoot { cell = i, start = s, length = rootLen, radius = rootR, ground = rootLen >= s.y });
            }

            // 7. pipe model, bottom-up (children always have higher indices): pipeArea of the children's summed cross-section,
            // never thinner than the thickest child (TreeModel.pipeArea; at 1 the plain sum)
            // The full sum is kept too (full): the root plate, which anchors the tree (TreeEval stress), spreads with the whole
            // crown it feeds even when the trunk above it is slimmer (at pipeArea 1 they are the same)
            var pmax = b.Scratch(ref b.sPmax, b.count); var full = b.Scratch(ref b.sPfull, b.count);
            for (int i = b.count - 1; i >= 0; i--)
            {
                if (b.childCount[i] == 0) { b.radius[i] = TipR * (0.7 + 0.8 * g[b.type[i]].woodiness); full[i] = b.radius[i] * b.radius[i]; }
                else
                {
                    full[i] += 0.3 * TipR * TipR;
                    b.radius[i] = Math.Sqrt(Math.Max(pmax[i], m.pipeArea * (b.radius[i] + 0.3 * TipR * TipR)));   // radius[i] holds the sum of child r^2 so far
                }
                int p = b.parent[i];
                if (p >= 0) { double a = b.radius[i] * b.radius[i]; b.radius[p] += a; if (a > pmax[p]) pmax[p] = a; full[p] += full[i]; }
            }
            double safety = 0.8 + 1.8 * g.traits[0].thickness;
            for (int i = 0; i < b.count; i++) b.radius[i] *= safety;
            b.plateRadius = b.count > 0 ? Math.Sqrt(full[0]) * safety : 0;
            b.pipeRadius = new double[b.count];
            Array.Copy(b.radius, b.pipeRadius, b.count);

            Mechanics(b, g, m);
            return b;
        }

        /// <summary>Sheds every branch whose subtree costs more than its leaves earn in the crown's own shade.
        /// Each branch is judged on its whole subtree, so a bare limb carrying a sunny tip is kept.</summary>
        static bool Prune(TreeBody b, TreeGenome g, TreeModel m, bool[] gone, int[] born, int pass)
        {
            int shedBefore = b.shed;
            int n = b.count;
            double area = TreeEval.LeafCellArea(g), through = TreeEval.PassDown(g);
            double leafKeep = TreeEval.LeafUpkeep * Math.Pow(area, 1.3) / Math.Pow(g.LeafK, 0.3);
            var bal = b.Scratch(ref b.sBal, n);
            // light on each leaf cell in its own crown (the same columns as the stand's light grid)
            var cols = b.sCols ??= new Dictionary<long, List<int>>();
            var spare = b.sSpare ??= new List<List<int>>();
            foreach (var l in cols.Values) { l.Clear(); spare.Add(l); }
            cols.Clear();
            for (int i = 0; i < n; i++)
            {
                if (gone[i] || b.type[i] != Cell.L) continue;
                long key = TreeEval.ColumnKey(b.end[i].x, b.end[i].z);
                if (!cols.TryGetValue(key, out var c))
                {
                    if (spare.Count > 0) { c = spare[spare.Count - 1]; spare.RemoveAt(spare.Count - 1); } else c = new List<int>();
                    cols[key] = c;
                }
                c.Add(i);
            }
            foreach (var c in cols.Values)
            {
                if (c.Count > 1) c.Sort((x, y) => b.end[y].y.CompareTo(b.end[x].y));
                double t = 1;
                foreach (int i in c) { bal[i] += area * t; t *= through; }
            }
            // pipe radii of what's left, for the wood's upkeep
            var r2 = b.Scratch(ref b.sR2, n); var r2max = b.Scratch(ref b.sPmax, n);
            double safety = 0.8 + 1.8 * g.traits[0].thickness;
            for (int i = n - 1; i >= 0; i--)
            {
                if (gone[i]) continue;
                double r = r2[i] == 0 ? TipR * (0.7 + 0.8 * g[b.type[i]].woodiness) : Math.Sqrt(Math.Max(r2max[i], m.pipeArea * (r2[i] + 0.3 * TipR * TipR)));
                int p = b.parent[i];
                if (p >= 0) { r2[p] += r * r; if (r * r > r2max[p]) r2max[p] = r * r; }
                r *= safety;
                bal[i] -= TreeEval.NodeCost;
                if (b.type[i] == Cell.L) bal[i] -= leafKeep;
                else if (b.type[i] != Cell.F) bal[i] -= TreeEval.WoodCost * Math.PI * r * r * b.segLength[i];
                if (b.parent[i] >= 0) bal[b.parent[i]] += bal[i];
            }
            // shed from the base up: a cut takes its whole subtree (children come after parents)
            for (int i = 1; i < n; i++)
            {
                if (gone[i]) continue;
                if (gone[b.parent[i]]) { gone[i] = true; b.shed++; continue; }
                if ((b.type[i] == Cell.B || b.type[i] == Cell.T) && pass - born[i] >= m.pruneAge && bal[i] < 0)
                { gone[i] = true; b.shed++; }
            }
            return b.shed > shedBefore;
        }

        /// <summary>Drops shed cells, keeping breadth-first order (parents before children).</summary>
        static void Compact(TreeBody b, bool[] gone, int[] born)
        {
            int n = b.count, k = 0;
            var map = b.Scratch(ref b.sMap, n);
            for (int i = 0; i < n; i++)
            {
                if (gone[i]) { map[i] = -1; continue; }
                map[i] = k;
                b.type[k] = b.type[i]; b.parent[k] = b.parent[i] < 0 ? -1 : map[b.parent[i]]; b.depth[k] = b.depth[i];
                b.start[k] = b.start[i]; b.end[k] = b.end[i]; b.dir[k] = b.dir[i];
                b.azimuth[k] = b.azimuth[i]; b.segLength[k] = b.segLength[i]; born[k] = born[i];
                k++;
            }
            b.count = k;
            Array.Clear(b.childCount, 0, b.childCount.Length);
            for (int i = 1; i < k; i++) b.childCount[b.parent[i]]++;
            Array.Clear(b.radius, 0, b.radius.Length);
        }

        static bool HasGrowingCell(TreeBody b, TreeGenome g, int from, int to)
        {
            for (int i = from; i < to; i++) { var r = g.Rule(b.type[i]); if (r != null && r.Count > 0) return true; }
            return false;
        }

        /// <summary>Loads, bottom-up. For each cell: the weight and wind area of its whole subtree (itself included),
        /// and the bending moment those put on the segment's foot. Under <see cref="TreeModel.loadBearingWood"/> a segment
        /// thickens until woodStrength x r^3 carries that moment (its own extra wood included, by fixed point).
        /// Fills the trunk-foot moments that evaluate() turns into the toppling check.</summary>
        static void Mechanics(TreeBody b, TreeGenome g, TreeModel m)
        {
            int n = b.count;
            var M = b.Scratch(ref b.sM, n); var Mx = b.Scratch(ref b.sMx, n); var Mz = b.Scratch(ref b.sMz, n);    // subtree mass and its first moments
            var A = b.Scratch(ref b.sA, n); var Ay = b.Scratch(ref b.sAy, n);                                   // subtree wind area (x pressure), and x height
            double leafArea = TreeEval.LeafCellArea(g), leafMass = 0.02 * leafArea, leafWind = leafArea * m.leafDrag;
            foreach (var rt in b.roots)
            {
                double rm = Math.PI * rt.radius * rt.radius * rt.length * WoodDensity;
                M[rt.cell] += rm; Mx[rt.cell] += rm * rt.start.x; Mz[rt.cell] += rm * rt.start.z;
            }
            for (int i = n - 1; i >= 0; i--)
            {
                V3 s = b.start[i], e = b.end[i];
                switch (b.type[i])
                {
                    case Cell.L:
                        Point(i, leafMass, e); Wind(i, leafWind, e.y);
                        break;
                    case Cell.F:
                        Point(i, 0.03, e);
                        break;
                    default:
                        V3 mid = (s + e) * 0.5;
                        double L = b.segLength[i], r = b.radius[i];
                        if (m.loadBearingWood)
                        {
                            // r = cbrt(moment(r) / strength), where the segment's own wood adds to the moment
                            double need = r;
                            for (int it = 0; it < 6; it++)
                            {
                                double wm = Math.PI * need * need * L * WoodDensity, wa = 2 * need * L * m.Pressure(mid.y);
                                double gx = Mx[i] + wm * mid.x - (M[i] + wm) * s.x, gz = Mz[i] + wm * mid.z - (M[i] + wm) * s.z;
                                double mom = Math.Sqrt(gx * gx + gz * gz) + m.wind * (Ay[i] + wa * mid.y - (A[i] + wa) * s.y);
                                need = Math.Max(b.pipeRadius[i], Math.Cbrt(Math.Max(0, mom) / m.woodStrength));
                            }
                            r = b.radius[i] = need;
                        }
                        Point(i, Math.PI * r * r * L * WoodDensity, mid);
                        Wind(i, 2 * r * L, mid.y);
                        break;
                }
                int p = b.parent[i];
                if (p >= 0) { M[p] += M[i]; Mx[p] += Mx[i]; Mz[p] += Mz[i]; A[p] += A[i]; Ay[p] += Ay[i]; }
            }
            // the trunk foot is the origin
            b.baseGravityMoment = Math.Sqrt(Mx[0] * Mx[0] + Mz[0] * Mz[0]);
            b.baseWindMoment = m.wind * Ay[0];

            void Point(int i, double mass, V3 at) { M[i] += mass; Mx[i] += mass * at.x; Mz[i] += mass * at.z; }
            // parts below ground level (drooping crowns) catch no wind and give no lever arm at the trunk foot
            void Wind(int i, double area, double y) { y = Math.Max(0, y); double a = area * m.Pressure(y); A[i] += a; Ay[i] += a * y; }
        }

        static void Add(TreeBody b, TreeGenome g, Cell t, int parent, int depth, V3 start, V3 dir, double az)
        {
            int i = b.count++;
            var tr = g[t];
            // 5. tropism bends the cell's own direction; twist rotates the azimuth passed down
            dir.y += tr.tropism * 0.6;
            dir = dir.Normalized;
            // 6. segment length
            double len = (tr.length + 0.2) * Math.Pow(g.decay, depth);
            b.type[i] = t; b.parent[i] = parent; b.depth[i] = depth;
            b.start[i] = start; b.dir[i] = dir; b.end[i] = start + dir * len;
            b.segLength[i] = len; b.azimuth[i] = az + tr.twist * 1.2;
        }
    }
}
