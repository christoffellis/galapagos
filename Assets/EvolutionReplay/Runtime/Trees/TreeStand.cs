using System;
using System.Collections.Generic;

namespace EvolutionReplay.Trees
{
    /// <summary>A root that reached a neighbour's trunk and wraps it.</summary>
    public struct Grapple
    {
        public int from, root, to;      // stand slots and the root's index in its owner's body
        public double pressure;
    }

    /// <summary>One round of one stand: who was where, who got strangled, how much light each tree caught.</summary>
    public sealed class StandResult
    {
        public int size;
        public double[] x, z;           // planting spots
        public double[] pressure;       // strangling pressure on each trunk
        public bool[] dead;             // strangled or shaded out this round
        public bool[] shaded;           // of those, died of shade (couldn't pay its upkeep)
        public double[] light, energy;  // energy = light × water factor − kill cost; 0 when strangled
        public int[] kills;             // trees this one helped strangle
        public double[] killCost;
        public readonly List<Grapple> grapples = new List<Grapple>();

        public StandResult(int n)
        {
            size = n; x = new double[n]; z = new double[n]; pressure = new double[n]; dead = new bool[n]; shaded = new bool[n];
            light = new double[n]; energy = new double[n]; kills = new int[n]; killCost = new double[n];
        }
    }

    /// <summary>compete(): strangling, then light, inside one stand (Plant Genome Handoff, "Selection loop" 2-3).</summary>
    public static class TreeStand
    {
        public const double GripMin = 0.15;       // below this a root only hangs
        public const double GripHeight = 0.5;     // a strangling root must start at least this high
        public const double Press = 0.5;          // PRESS

        /// <summary>Trees are planted at (x[i], z[i]) of <paramref name="r"/>; fills the rest of it.
        /// <paramref name="killCost"/> is energy a tree pays per tree it strangles, split by its share of the
        /// victim's pressure (0 = the reference sim, which let strangling run to winner-takes-all stands).</summary>
        public static void Compete(IReadOnlyList<TreeGenome> g, IReadOnlyList<TreeBody> b, IReadOnlyList<TreeStats> s,
            StandResult r, double killCost, bool shadeDeath = false, double plot = 0)
        {
            int wrap = plot > 0 ? Math.Max(1, (int)Math.Round(plot / TreeEval.LeafCell)) : 0;
            int n = r.size;
            Array.Clear(r.pressure, 0, n);
            Array.Clear(r.kills, 0, n);
            Array.Clear(r.killCost, 0, n);
            r.grapples.Clear();

            // strangling: every gripping root wraps the nearest other trunk it can reach
            for (int a = 0; a < n; a++)
            {
                double grip = g[a].rootGrip;
                if (grip <= GripMin) continue;
                double push = (0.3 + g[a].rootThick) * grip * Press;
                var roots = b[a].roots;
                for (int k = 0; k < roots.Count; k++)
                {
                    var rt = roots[k];
                    if (rt.start.y < GripHeight) continue;
                    double reach = grip * 0.9 * rt.length + 0.1;
                    double rx = r.x[a] + rt.start.x, rz = r.z[a] + rt.start.z;
                    int best = -1;
                    double bestD = reach * reach;
                    for (int c = 0; c < n; c++)
                    {
                        if (c == a) continue;
                        double dx = r.x[c] - rx, dz = r.z[c] - rz;
                        if (plot > 0) { dx = Wrap(dx, plot); dz = Wrap(dz, plot); }
                        double d2 = dx * dx + dz * dz;
                        if (d2 < bestD) { bestD = d2; best = c; }
                    }
                    if (best < 0) continue;
                    r.pressure[best] += push;
                    r.grapples.Add(new Grapple { from = a, root = k, to = best, pressure = push });
                }
            }
            for (int c = 0; c < n; c++) { r.dead[c] = r.pressure[c] > 0.4 + 10 * b[c].PlateRadius; r.shaded[c] = false; }

            // who killed whom, and what it cost them
            foreach (var gr in r.grapples)
            {
                if (!r.dead[gr.to]) continue;
                double share = gr.pressure / r.pressure[gr.to];
                r.killCost[gr.from] += killCost * share;
            }
            if (r.grapples.Count > 0)
            {
                var seen = new HashSet<long>();
                foreach (var gr in r.grapples)
                    if (r.dead[gr.to] && seen.Add(((long)gr.from << 32) | (uint)gr.to)) r.kills[gr.from]++;
            }

            // light: one grid for the whole stand; dead trees have no leaves
            TreeEval.Light(b, g, r.x, r.z, r.dead, r.light, wrap);
            // self-thinning: the tree furthest in deficit dies, the rest share its light; until all survivors pay
            while (shadeDeath)
            {
                int worst = -1;
                double worstDef = 0;
                for (int c = 0; c < n; c++)
                {
                    if (r.dead[c]) continue;
                    double def = (r.light[c] * s[c].waterFactor - s[c].cost) / Math.Max(s[c].cost, 1e-9);
                    if (def < worstDef) { worstDef = def; worst = c; }
                }
                if (worst < 0) break;
                r.dead[worst] = r.shaded[worst] = true;
                TreeEval.Light(b, g, r.x, r.z, r.dead, r.light, wrap);
            }
            for (int c = 0; c < n; c++)
                r.energy[c] = (r.dead[c] ? 0 : r.light[c] * s[c].waterFactor) - r.killCost[c];
        }

        /// <summary>Shortest offset on a wrapping plot.</summary>
        public static double Wrap(double d, double plot) => d - plot * Math.Round(d / plot);

        /// <summary>Uniform random spots: in a square plot of side <paramref name="plot"/> if it's set, otherwise in a
        /// disc of radius <paramref name="radius"/>.</summary>
        public static void Plant(StandResult r, double radius, Random rng, double plot = 0)
        {
            if (plot > 0)
            {
                for (int i = 0; i < r.size; i++) { r.x[i] = (rng.NextDouble() - 0.5) * plot; r.z[i] = (rng.NextDouble() - 0.5) * plot; }
                return;
            }
            for (int i = 0; i < r.size; i++)
            {
                double rr = radius * Math.Sqrt(rng.NextDouble()), a = rng.NextDouble() * 2 * Math.PI;
                r.x[i] = rr * Math.Cos(a); r.z[i] = rr * Math.Sin(a);
            }
        }
    }
}
