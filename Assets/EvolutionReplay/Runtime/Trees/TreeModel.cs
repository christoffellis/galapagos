using System;

namespace EvolutionReplay.Trees
{
    /// <summary>The physical model a tree grows under.
    /// <para><see cref="Reference"/> is tree3d_v5.py: 10 passes, 360 cells, decay at most 0.97, gravity only, radii from
    /// the pipe model alone. Those limits, not physics, stop trees at about 11 m.</para>
    /// <para><see cref="Physical"/> (the default): wood thickens where it's loaded. Each segment carries the bending moment
    /// of everything above it (the weight's lever arm plus wind drag on leaves and wood, with wind rising with height), and
    /// is at least as thick as that needs. So height costs wood faster than linearly, and trees stop where more light
    /// no longer pays for the trunk. Passes and cells are only compute guards set well beyond what trees reach.</para></summary>
    [Serializable]
    public sealed class TreeModel
    {
        /// <summary>Growth passes (tree3d: GROW_STEPS). A compute guard in the physical model.</summary>
        public int steps = 10;
        /// <summary>Cell cap (tree3d: MAX_NODES). A compute guard in the physical model.</summary>
        public int maxCells = 360;
        /// <summary>Upper bound of the decay gene. Below 1 it caps height at (length + 0.2) / (1 − decay) whatever
        /// the passes, so the physical model lets it reach 1.</summary>
        public double decayMax = 0.97;

        /// <summary>Each plant grows for its own <see cref="TreeGenome.passes"/> (up to <see cref="steps"/>), not a fixed number.</summary>
        public bool evolvePasses;
        /// <summary>Self-pruning: after each pass, a branch that is at least <see cref="pruneAge"/> passes old and whose
        /// leaves catch less light (in its own crown's shade) than its leaves, cells and wood cost to keep is shed, and stops
        /// growing. Real crowns do this, which is why a forest tree is bare below its canopy.</summary>
        public bool selfPrune;
        public int pruneAge = 2;
        /// <summary>Self-thinning: in a stand, a tree whose light can't pay its upkeep dies (worst first, then light is
        /// worked out again for the rest), so a crowded stand thins until every survivor pays its way. Without it a
        /// fixed stand lets height escalate until even the tallest tree runs at a loss.</summary>
        public bool shadeDeath;
        /// <summary>Side of the square plot a stand grows on, in metres, wrapping round at its edges like a tile of
        /// continuous forest: light columns and root reach wrap, so a crown can only spread into a neighbour's light.
        /// 0 = the reference: trees planted in a disc of standRadius with open, unshaded ground all round (crowns at
        /// the edge spread into free light, so a bigger crown always pays and cell count only stops at the cap).</summary>
        public double plot;
        /// <summary>Thicken wood to carry its load (the "constant stress" rule real trees follow).</summary>
        public bool loadBearingWood;
        /// <summary>Bending strength of wood: a segment of radius r carries a moment of woodStrength × r³.</summary>
        public double woodStrength = 600;
        /// <summary>Wind drag: moment = wind × Σ (frontal area × pressure(height) × lever arm).</summary>
        public double wind;
        /// <summary>Wind pressure at height y is (y / 10 m)^windExp (power-law wind profile, speed ∝ y^0.15).</summary>
        public double windExp = 0.3;
        /// <summary>Frontal area of a leaf cell relative to its light-catching area (leaves fold and stream in wind).</summary>
        public double leafDrag = 0.3;
        /// <summary>Pipe model: how much of its children's summed cross-section a branch carries (1 = da Vinci's rule, every
        /// twig's wood running down to the root). Below 1 the trunk is that share of the sum, but never thinner than its
        /// thickest child, so tips keep their size and big crowns stop forcing huge bases; where the thinner wood can't
        /// carry its load, loadBearingWood thickens it, so bending, not the cell count, sets what height costs.</summary>
        public double pipeArea = 1.0;

        public static TreeModel Reference() => new TreeModel();

        public static TreeModel Physical() => new TreeModel
        {
            steps = 60, maxCells = 4000, decayMax = 1.0, evolvePasses = true, selfPrune = true, shadeDeath = true, plot = 8,
            loadBearingWood = true, woodStrength = 1500, wind = 0.03,
            pipeArea = 1.0 / 3.0,       // (was 1: tall, many-celled trees grew very thick bases and paid for all that wood)
        };

        /// <summary>Wind pressure at height y.</summary>
        public int Passes(TreeGenome g) => evolvePasses ? Math.Min(g.passes, steps) : steps;

        public double Pressure(double y) => Math.Pow(Math.Max(y, 1.0) / 10.0, windExp);

        /// <summary>Light columns across the plot (0: no wrap).</summary>
        public int PlotColumns => plot > 0 ? Math.Max(1, (int)Math.Round(plot / TreeEval.LeafCell)) : 0;

        public TreeModel Clone() => (TreeModel)MemberwiseClone();
    }
}
