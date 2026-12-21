// What plant eaters eat besides fruit (SimKernel: the gut gene, GutEff): leaves on bushes and trees (SimKernel.bleaf),
// grass on the ground (SimKernel.grass). The kernel grows, crops and digests them; this sets them up: each plant's
// foliage (LeafOf, when it founds, sprouts and grows) and each ground cell's grass (GrassCaps, once, from the climate).
using System;
using Unity.Collections;
using static EvolutionReplay.Sim.SimTables;

namespace EvolutionReplay.Sim
{
    public sealed partial class SimRun
    {
        /// <summary>Leaf cells of a grown bush (TreeGenome.Bush): the plant that holds LEAF_MAX. Bigger crowns hold more, by
        /// the square root (most of a big crown is out of reach anyway), at most LEAF_MOST times as much.</summary>
        const double BUSH_LEAVES = 32, LEAF_MOST = 3.0;

        /// <summary>The leaf and grass stores (SimKernel.bleaf: per plant stock, most, height; SimKernel.grass: per water cell
        /// stock, tick last touched, most).</summary>
        void AllocBrowse(Allocator P)
        {
            k.bleaf = new NativeArray<double>(NB * 3, P);
            k.grass = new NativeArray<double>(nwc * 3, P);
            GrassCaps();
        }

        /// <summary>Plant b's foliage: how much it can hold (by its crown and how grown it is) and how high it hangs. full:
        /// stocked to the most (a founder); else a sprout, which grows its leaves in (SimKernel). Kelp has none.</summary>
        void LeafOf(int b, bool full)
        {
            int o = b * 3;
            double most, h;
            double size = bsize != null ? bsize[b] : 1.0;
            if (trees?[b] != null)
            {
                most = SimKernel.LEAF_MAX * Math.Min(LEAF_MOST, Math.Sqrt(trees[b].stats.leaves / BUSH_LEAVES)) * size;
                h = trees[b].LeafReach * size;
            }
            else if (k.bkind[b] == K_KELP) { most = 0.0; h = 0.0; }
            else { most = SimKernel.LEAF_MAX * size; h = 0.6 * k.bpg[b * NPG + PG_H]; }
            k.bleaf[o + 1] = most;
            k.bleaf[o + 2] = h;
            k.bleaf[o] = full ? most : Math.Min(k.bleaf[o], most);
        }

        /// <summary>Plant b grew (a sapling): its foliage's most and height follow its size; what it holds stays.</summary>
        void LeafGrow(int b) => LeafOf(b, false);

        /// <summary>Grass per water cell (SimKernel.grass): dry land only, as much as the climate allows: none where it's
        /// frozen, thinning in the cold and on dry ground (as the plants' dryness, Habitat). Starts full (tick -1).</summary>
        void GrassCaps()
        {
            for (int c = 0; c < nwc; c++)
            {
                double cap = 0.0;
                if (wsd[c] < -1.0)
                {
                    double warm = Math.Min(1.0, Math.Max(0.0, (cellTemp[c] - 0.2) / 0.3));
                    double dry = Dry(c);
                    cap = RainOn ? SimKernel.GRASS_FULL * warm * GrassWet(c) : SimKernel.GRASS_FULL * warm * (1.0 - 0.85 * dry);
                }
                k.grass[c * 3] = cap; k.grass[c * 3 + 1] = -1.0; k.grass[c * 3 + 2] = cap;
            }
        }
    }
}
