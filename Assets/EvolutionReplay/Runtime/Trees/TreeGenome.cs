using System;
using System.Collections.Generic;
using System.Text;

namespace EvolutionReplay.Trees
{
    /// <summary>The four cell types. Trunk and branch have rewrite rules; leaf and fruit are terminal.</summary>
    public enum Cell : byte { T = 0, B = 1, L = 2, F = 3 }

    /// <summary>One trait block per cell type (Plant Genome Handoff, "Per-cell traits").</summary>
    public sealed class CellTraits
    {
        public double thickness, length, woodiness, spikiness, discolour, size;   // 0..1
        public double turn, tropism, twist;                                         // -1.2..1.2

        public CellTraits Clone() => (CellTraits)MemberwiseClone();
    }

    /// <summary>A plant's genome: a rulebook, per-cell traits, global shape, a leaf block and an aerial-root block.
    /// It grows deterministically into a tree (<see cref="TreeGrowth.Grow"/>); nothing about the shape is designed.
    /// Port of tree3d_v5.py.</summary>
    public sealed class TreeGenome
    {
        public const int MaxRule = 5;
        public const double TurnRange = 1.2;

        /// <summary>Rewrite rules for T and B (0 to 5 symbols each). L and F are terminal.</summary>
        public List<Cell> ruleT = new List<Cell>(), ruleB = new List<Cell>();
        /// <summary>Indexed by <see cref="Cell"/>.</summary>
        public CellTraits[] traits = { new CellTraits(), new CellTraits(), new CellTraits(), new CellTraits() };

        // global shape
        public double spread = 0.7;     // branching angle, 0.1..1.8 rad
        public double decay = 0.85;     // segment length multiplier per depth, 0.65..0.97
        public double azimuth = 1;      // 0 = siblings evenly round the axis, 1 = golden angle
        /// <summary>How many growth passes the plant grows for (its age at maturity). Fixed at 10 in the reference
        /// model; a gene in the physical one, so how long a tree grows (and so how tall it gets) is selected, not set.</summary>
        public int passes = 10;

        // leaf block
        public double leafLen = 0.4, leafAspect = 0.5, leafLobes = 0, leafPoint = 0, leafCluster = 0.5;
        // aerial-root block
        public double rootRate = 0.2, rootReach = 0.5, rootGrip = 0, rootThick = 0.3;

        public CellTraits this[Cell c] => traits[(int)c];
        public List<Cell> Rule(Cell c) => c == Cell.T ? ruleT : c == Cell.B ? ruleB : null;

        /// <summary>Leaves per leaf cell: 1 + round(4 × cluster) (round half to even, as Python's round).</summary>
        public int LeafK => 1 + (int)Math.Round(4 * leafCluster, MidpointRounding.ToEven);

        /// <summary>The starting genome: T&gt;[T,B,B,F], B&gt;[B,L]. Lengths and woodiness of L and F come from
        /// the reference export (specimens_v5.json), which the handoff doc leaves out.</summary>
        public static TreeGenome Starting()
        {
            var g = new TreeGenome();
            g.ruleT.AddRange(new[] { Cell.T, Cell.B, Cell.B, Cell.F });
            g.ruleB.AddRange(new[] { Cell.B, Cell.L });
            Set(g.traits[0], 0.5, 0.7, 0.9);
            Set(g.traits[1], 0.4, 0.6, 0.6);
            Set(g.traits[2], 0.5, 0.3, 0.0);
            Set(g.traits[3], 0.2, 0.2, 0.1);
            return g;

            static void Set(CellTraits t, double th, double len, double wood)
            {
                t.thickness = th; t.length = len; t.woodiness = wood; t.size = 0.4;
            }
        }

        /// <summary>A planet founder: a plain but sound tree, built by hand (no evolution). <see cref="Starting"/> breaks
        /// under its own weight in the physical model (stress over 1: not viable, so it starves and dies); this one has a
        /// thick woody trunk, longer segments that shorten slowly (decay 0.94) over 18 passes, and fruit on its branches
        /// as well as its trunk tips (B&gt;[B,F,L]). Grown: ~6 m, ~260 fruit cells, stress ~0.5; ~93% of its once-mutated
        /// copies are viable (treesim check5-7).</summary>
        public static TreeGenome Founder()
        {
            var g = Starting();
            g.ruleB.Clear(); g.ruleB.AddRange(new[] { Cell.B, Cell.F, Cell.L });
            g.traits[0].thickness = 0.9; g.traits[0].length = 1.0; g.traits[0].woodiness = 0.9;
            g.traits[1].thickness = 0.5; g.traits[1].woodiness = 0.9;
            g.decay = 0.94; g.passes = 18; g.spread = 0.7;
            return g;
        }

        // ---- the base plants: hand-tuned in the tree harness (treesim check8) toward each type's shape, no thorns and
        // little seed fluff, viable with headroom (stress < 0.65, light pays its upkeep 1.3x). Per-cell traits:
        // thickness, length, woodiness, spikiness, discolour, size, turn, tropism, twist.

        /// <summary>Bush: ~2.8 m, wider than tall (3.6 m), branching from the ground; ~64 fruit cells.</summary>
        public static TreeGenome Bush() => Make("BB", "BFLF", 1.429, 0.969, 0.919, 17,
            new[] { 0.560, 0.271, 0.020, 0.000, 0.704, 0.632, -0.717, -0.510, 0.299 },
            new[] { 0.557, 0.588, 0.119, 0.038, 1.000, 0.789, 0.494, 0.424, -0.374 },
            new[] { 0.880, 0.070, 0.009, 1.000, 0.486, 0.332, 0.589, 0.951, 0.214 },
            new[] { 0.894, 0.000, 0.116, 0.234, 0.797, 0.759, 0.876, -0.998, -0.994 },
            new[] { 0.437, 0.602, 1.000, -0.232, 1.000 }, new[] { 0.467, 0.216, 0.787, 0.488 });

        /// <summary>Small tree: ~8.3 m, a clear trunk under the lowest ~40%, crown ~4 m wide; ~108 fruit cells.</summary>
        public static TreeGenome SmallTree() => Make("TTBBF", "BFLL", 0.125, 0.994, 0.495, 9,
            new[] { 0.816, 0.562, 0.255, 0.000, 0.884, 0.204, 0.157, -0.121, -0.322 },
            new[] { 0.728, 0.677, 0.460, 0.000, 0.841, 0.089, -1.200, 0.562, -0.327 },
            new[] { 0.408, 0.759, 0.242, 0.178, 0.431, 0.443, 0.596, -0.015, 0.151 },
            new[] { 0.208, 0.701, 0.378, 0.000, 0.746, 0.724, 0.656, 0.182, -1.200 },
            new[] { 0.976, 0.839, 0.518, -0.582, 0.638 }, new[] { 0.700, 1.000, 0.707, 0.545 });

        /// <summary>Jungle tree: ~28 m (14 units; 32 passes, was 20 at ~18 m), a clear trunk under the lowest ~half, crown
        /// ~12 m wide. ~85% of its once-mutated copies are viable (pipeArea 1/3; nicheprobe cap). More passes grow the trunk
        /// on up; a bigger cell guard (TreeModel.maxCells) only widens the crown and costs viability.</summary>
        public static TreeGenome JungleTree() => Make("TTB", "FLLF", 0.100, 0.994, 0.447, 32,
            new[] { 0.687, 0.818, 0.418, 0.000, 0.777, 0.188, 0.679, 0.406, 0.226 },
            new[] { 0.335, 0.726, 0.507, 0.075, 0.982, 0.000, -0.366, 0.670, 0.199 },
            new[] { 0.120, 0.767, 0.903, 0.797, 0.977, 0.812, -0.034, 0.004, 0.601 },
            new[] { 0.093, 0.790, 0.725, 0.000, 0.643, 1.000, 0.422, -0.607, -1.200 },
            new[] { 1.000, 0.944, 0.540, -0.815, 0.563 }, new[] { 0.806, 0.989, 0.000, 0.410 });

        static TreeGenome Make(string ruleT, string ruleB, double spread, double decay, double azimuth, int passes,
                               double[] T, double[] B, double[] L, double[] F, double[] leaf, double[] roots)
        {
            var g = new TreeGenome { spread = spread, decay = decay, azimuth = azimuth, passes = passes };
            foreach (char c in ruleT) g.ruleT.Add(Sym(c));
            foreach (char c in ruleB) g.ruleB.Add(Sym(c));
            var tr = new[] { T, B, L, F };
            for (int i = 0; i < 4; i++)
            {
                var t = g.traits[i]; var x = tr[i];
                t.thickness = x[0]; t.length = x[1]; t.woodiness = x[2]; t.spikiness = x[3]; t.discolour = x[4];
                t.size = x[5]; t.turn = x[6]; t.tropism = x[7]; t.twist = x[8];
            }
            g.leafLen = leaf[0]; g.leafAspect = leaf[1]; g.leafLobes = leaf[2]; g.leafPoint = leaf[3]; g.leafCluster = leaf[4];
            g.rootRate = roots[0]; g.rootReach = roots[1]; g.rootGrip = roots[2]; g.rootThick = roots[3];
            return g.Quantized();
            static Cell Sym(char c) => c == 'T' ? Cell.T : c == 'B' ? Cell.B : c == 'L' ? Cell.L : Cell.F;
        }

        public TreeGenome Clone()
        {
            var g = (TreeGenome)MemberwiseClone();
            g.ruleT = new List<Cell>(ruleT);
            g.ruleB = new List<Cell>(ruleB);
            g.traits = new CellTraits[4];
            for (int i = 0; i < 4; i++) g.traits[i] = traits[i].Clone();
            return g;
        }

        /// <summary>Mutates in place. <paramref name="scale"/> multiplies every chance (the first population uses 1.5).
        /// <paramref name="decayMax"/> is the model's upper bound for decay (<see cref="TreeModel.decayMax"/>).</summary>
        public void Mutate(Random rng, double scale = 1, double decayMax = 0.97, int maxPasses = 0)
        {
            if (maxPasses > 0 && rng.NextDouble() < 0.10 * scale)
                passes = Math.Max(1, Math.Min(maxPasses, passes + (rng.Next(2) == 0 ? -1 : 1)));
            MutateRule(ruleT, rng, 0.08 * scale);
            MutateRule(ruleB, rng, 0.08 * scale);
            double pt = 0.10 * scale;
            foreach (var t in traits)
            {
                t.thickness = M01(t.thickness, pt, 0.1, rng);
                t.length = M01(t.length, pt, 0.1, rng);
                t.woodiness = M01(t.woodiness, pt, 0.1, rng);
                t.spikiness = M01(t.spikiness, pt, 0.1, rng);
                t.discolour = M01(t.discolour, pt, 0.1, rng);
                t.size = M01(t.size, pt, 0.1, rng);
                t.turn = M(t.turn, pt, 0.2, -TurnRange, TurnRange, rng);
                t.tropism = M(t.tropism, pt, 0.2, -TurnRange, TurnRange, rng);
                t.twist = M(t.twist, pt, 0.2, -TurnRange, TurnRange, rng);
            }
            spread = M(spread, pt, 0.12, 0.1, 1.8, rng);
            decay = M(decay, pt, 0.03, 0.65, decayMax, rng);
            azimuth = M01(azimuth, pt, 0.15, rng);
            double pl = 0.15 * scale;
            leafLen = M01(leafLen, pl, 0.12, rng);
            leafAspect = M01(leafAspect, pl, 0.12, rng);
            leafLobes = M01(leafLobes, pl, 0.12, rng);
            leafPoint = M(leafPoint, pl, 0.12, -1, 1, rng);
            leafCluster = M01(leafCluster, pl, 0.12, rng);
            rootRate = M01(rootRate, pl, 0.12, rng);
            rootReach = M01(rootReach, pl, 0.12, rng);
            rootGrip = M01(rootGrip, pl, 0.12, rng);
            rootThick = M01(rootThick, pl, 0.12, rng);
        }

        static void MutateRule(List<Cell> r, Random rng, double p)
        {
            if (rng.NextDouble() >= p) return;
            // substitute, insert or delete one symbol, among the ops the rule's length allows
            int op;
            if (r.Count == 0) op = 1;
            else if (r.Count >= MaxRule) op = rng.Next(2) == 0 ? 0 : 2;
            else op = rng.Next(3);
            var sym = (Cell)rng.Next(4);
            if (op == 0) r[rng.Next(r.Count)] = sym;
            else if (op == 1) r.Insert(rng.Next(r.Count + 1), sym);
            else r.RemoveAt(rng.Next(r.Count));
        }

        static double M01(double v, double p, double sigma, Random rng) => M(v, p, sigma, 0, 1, rng);

        static double M(double v, double p, double sigma, double lo, double hi, Random rng)
        {
            if (rng.NextDouble() >= p) return v;
            v += Gauss(rng) * sigma;
            return v < lo ? lo : v > hi ? hi : v;
        }

        public static double Gauss(Random rng)
        {
            double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
            return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
        }

        /// <summary>Compact binary form (the planet sim's tree_genomes.bin): rules as bytes, every gene as float32.</summary>
        public void Write(System.IO.BinaryWriter w)
        {
            w.Write((byte)ruleT.Count); foreach (var c in ruleT) w.Write((byte)c);
            w.Write((byte)ruleB.Count); foreach (var c in ruleB) w.Write((byte)c);
            foreach (var t in traits)
                foreach (double v in new[] { t.thickness, t.length, t.woodiness, t.spikiness, t.discolour, t.size, t.turn, t.tropism, t.twist })
                    w.Write((float)v);
            foreach (double v in new[] { spread, decay, azimuth, leafLen, leafAspect, leafLobes, leafPoint, leafCluster, rootRate, rootReach, rootGrip, rootThick })
                w.Write((float)v);
            w.Write((short)passes);
        }

        public static TreeGenome Read(System.IO.BinaryReader r)
        {
            var g = new TreeGenome();
            int n = r.ReadByte(); for (int i = 0; i < n; i++) g.ruleT.Add((Cell)r.ReadByte());
            n = r.ReadByte(); for (int i = 0; i < n; i++) g.ruleB.Add((Cell)r.ReadByte());
            foreach (var t in g.traits)
            {
                t.thickness = r.ReadSingle(); t.length = r.ReadSingle(); t.woodiness = r.ReadSingle(); t.spikiness = r.ReadSingle();
                t.discolour = r.ReadSingle(); t.size = r.ReadSingle(); t.turn = r.ReadSingle(); t.tropism = r.ReadSingle(); t.twist = r.ReadSingle();
            }
            g.spread = r.ReadSingle(); g.decay = r.ReadSingle(); g.azimuth = r.ReadSingle();
            g.leafLen = r.ReadSingle(); g.leafAspect = r.ReadSingle(); g.leafLobes = r.ReadSingle(); g.leafPoint = r.ReadSingle(); g.leafCluster = r.ReadSingle();
            g.rootRate = r.ReadSingle(); g.rootReach = r.ReadSingle(); g.rootGrip = r.ReadSingle(); g.rootThick = r.ReadSingle();
            g.passes = r.ReadInt16();
            return g;
        }

        /// <summary>The genome after a float32 round trip, so the sim grows exactly what the replay will regrow.</summary>
        public TreeGenome Quantized()
        {
            var ms = new System.IO.MemoryStream();
            using (var w = new System.IO.BinaryWriter(ms, System.Text.Encoding.UTF8, true)) Write(w);
            ms.Position = 0;
            using var r = new System.IO.BinaryReader(ms);
            return Read(r);
        }

        /// <summary>"T&gt;TBBF B&gt;BL L&gt;- F&gt;-", as the reference viewer prints it.</summary>
        public string RuleString()
        {
            var sb = new StringBuilder();
            sb.Append("T>"); Sym(ruleT); sb.Append(" B>"); Sym(ruleB); sb.Append(" L>- F>-");
            return sb.ToString();

            void Sym(List<Cell> r)
            {
                if (r.Count == 0) sb.Append('-');
                foreach (var c in r) sb.Append(c.ToString());
            }
        }
    }
}
