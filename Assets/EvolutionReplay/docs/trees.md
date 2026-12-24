# Evolved trees (L-system genomes)

The L-system tree genome, growth, competition, the physical model, and trees on the planet. Code: `Runtime/Trees/`, `Sim/SimRun.Trees.cs`.

Part of the [Evolution Replay docs](../README.md).

**Contents** (search for the label to jump to it):

- Checked against the reference
- The physical model
- Kill cost
- Run it
- On the planet
- Still open

## Evolved trees (L-system genomes)

`Runtime/Trees/` is a separate plant system, not yet wired into the planet sim. It is a port of `tree3d_v5.py` (spec: the *Plant Genome Handoff* doc). Each plant is a small genome that grows into a 3D tree:

- **Genome:** a rulebook for trunk and branch cells (`T>TBBF B>BL`), a trait block per cell type, spread, decay and azimuth, leaf-shape genes and aerial-root genes.
- **Growth:** the rules run for 10 passes, capped at 360 cells. Radii come from the pipe model.
- **Competition:** the trees compete in stands of ten for one shared light grid, and gripping aerial roots strangle neighbours' trunks.
- **Selection:** z(net energy) + z(seeds) + z(novelty). Nothing rewards height or shape directly.

| File | What |
|---|---|
| `TreeGenome.cs` | Genes, the starting genome, mutation |
| `TreeGrowth.cs` | `Grow()`: cells, positions, pipe-model radii, aerial roots. Deterministic, so a plant grows once at birth and is cached |
| `TreeEval.cs` | `Evaluate()`: leaf area, light, costs, stability, seeds; the shared light grid |
| `TreeStand.cs` | `Compete()`: strangling, then light, in one stand |
| `TreeEvolution.cs` | The selection loop, novelty, per-generation stats |
| `TreeExport.cs`, `TreeRunFiles.cs` | `specimens.json` in the reference viewer's format (open it with `evolved_trees.html`), `gens.csv`, `run_info.json` |
| `View/TreeMesher.cs`, `View/EvolvedTreesView.cs` | The vertex-coloured mesh, and a viewer that evolves the trees while you watch |

The core has no UnityEngine dependency, so it also builds as a plain .NET 8 program.

**Checked against the reference.** The starting genome grows the same tree as the reference export:
- the same 221 cells at the same positions, 3.52 m tall;
- trunk radius 0.285 m, wood volume 1.04, seeds 1.26, load 0.95, 14 roots.

Light alone is 242 against the reference's 238.5. The reference turns branches near the +x axis slightly differently, a difference too small to recover from its 3-decimal export.

The doc leaves out three things; they were read off the export:
- the length and woodiness of L and F (0.3 / 0, 0.2 / 0.1);
- leaf columns are binned by round-half-even;
- the zero-azimuth perpendicular is dir × x, or dir × z when dir.x > 0.9.

Under `TreeModel.Reference()` (the Python's rules), evolution reproduces the reference's runs: heights stop at 10-11 m, and every tree sits at the 360-cell cap. That height comes from the caps, not from physics.

**The physical model** (`TreeModel.Physical()`, the default) removes the set limits. Height comes out of physics and competition:
- **Growth length is a gene.** `TreeGenome.passes` starts at 10 and mutates by ±1. Decay may reach 1.
- **Wood carries its load.** Each segment bears the bending moment of everything above it: the weight's lever arm, plus wind drag on leaves and wood. Wind pressure rises with height as (y / 10 m)^0.3. Each segment thickens until `woodStrength` × r³ carries that moment. So height costs wood faster than linearly.
- **Toppling** compares the foot-of-trunk moment, weight plus wind, against the root plate.
- **Self-pruning.** After each pass, a branch at least 2 passes old is shed if it costs more than its leaves earn in its own crown's shade. Crowns sit on bare trunks, as in a forest.
- **Self-thinning.** In a stand, the tree furthest in deficit dies of shade, and the rest share its light. This repeats until every survivor pays its way. Without it, height escalates until even the winner runs at a loss.
- **A wrapping plot.** The stand is a 10-tree tile of continuous forest, 8 m square. Light columns and root reach wrap at its edges, so a crown can only spread into a neighbour's light. With the reference's open disc, edge crowns spread into free light, and cell count filled whatever cap was set.

The 60-pass and 4,000-cell limits are only compute guards. Tested over 400 generations on 4 seeds at kill cost 1000:
- Mean height climbs to 15-25 m by generation 100-200, then stays flat. The tallest trees reach 38-54 m.
- Neither guard binds: the 60-pass guard never, the cell guard for about 0.1-0.3 of 120 plants. The pass gene keeps drifting up (30-42) without adding height, because the extra growth is pruned.
- Wind makes up about 60% of the trunk-foot load.

Without wind, nothing stops height: trees passed 50 m and reached the 60-pass guard. A 12 m plot grows taller trees (20-24 m) with bigger crowns, but runs about 4 times slower.

Costs of the physical model:
- Shade kills about 80% of tree-rounds, so only a few trees end with positive net energy (the spec's "alive").
- Selection therefore ranks the rest by net energy. The reference tied them all at the minimum, which stopped selection whenever fewer than 5 lived.
- The unmutated starting tree topples in the wind. Generation 0 has only about 6 viable plants, but 93 by generation 2.
- Trunks are fat (0.8-1.1 m for 20 m trees), because the pipe model sizes them for big crowns.
- One generation takes about 0.3-0.8 s.

**Kill cost** (`TreeEvoConfig.killCost`, `-treeKillCost`). Each tree pays energy for every neighbour it strangles, split by its share of the pressure. Without it (0, the reference), strangling swings to winner-takes-all.
- **Reference model**, 250 generations: at 0, 4 seeds reached 72-99% strangled at the peak, and whole populations died. Costs of 50-250 still collapsed on some seeds. 400 held on all 6 seeds tested: 3-6% strangled on average, at least 73 of 120 alive.
- **Physical model**: trees earn more, so 400 let 7-27% be strangled. The default, 1000, keeps it at 2-6% on average. Swings still happen: one seed reached 54% at generation 150.

**Run it:**
- **Tools → Evolution Replay → Evolved Trees Viewer** makes `EvolvedTrees.unity`. Press Play to watch the trees evolve, and switch between the best tree and a stand. Drag to orbit and scroll to zoom. **Export** writes the run to `EvoRuns/`. The model is in the component's `config.model`.
- **Evolve Trees (headless)** runs 250 generations to `EvoRuns/trees_seed<N>_<time>/`.
- In batch mode, add `-quit` to each of these:
  - `-executeMethod EvolutionReplay.Editor.TreeMenu.RunBatch [-treeSeed 1] [-treeGens 250] [-treeKillCost 1000] [-treeNovelty 1] [-treePop 120] [-treeOut dir] [-treeName name]`
  - `TreeMenu.Shots -treeShotOut dir` renders PNGs. It needs graphics, so don't pass `-nographics`.

**On the planet** (`Sim/SimRun.Trees.cs`, `Trees/TreeForest.cs`; on by default, `-simLTrees 0` turns it off). Every tree-kind plant carries a `TreeGenome`, and its grown tree is the plant:
- **What the tree sets.** Height sets the sim's height gene, at 0.1 units a metre: a 20 m tree is 2 units, like the old trees. That decides what animals can reach, how far wind seeds fly, and how long it lives. Wood spikiness sets thorns, and fruit fluff sets wind.
- **Fruit.** Fruit cells, and how well the tree pays its upkeep, scale its fruit production.
- **Light.** Every 500 ticks, trees whose crowns overlap share a light grid on the sphere. A tree whose light doesn't pay its upkeep loses vigour and dies. Seedlings under 1,500 ticks are left out.
- **Inheritance.** A seed takes the parent's genome with mutation, so tree shape evolves on the planet.
- **Founders** come from a stand evolution of 150 generations (`-simTreeGens`). It takes about 70 s per seed once, then loads from `EvoRuns/_cache`.
- **Files.** `tree_genomes.bin` stores each tree's birth tick, slot and genome. The replay regrows each tree from it, and `EvoPlants` draws it: main wood and leaf cards far away, full tubes and blades within 45 units, a few built per frame.
- **Not changed.** Other plant kinds, including nut trees, keep their gene-built models.

Seed 1, 20,000 ticks:
- 820-920 grown trees throughout; mean height rose from 12 m to 20 m.
- 474 died of shade, and 2,459 were sown.
- The run took 107 s (186 ticks/s), against 274 ticks/s with `-simLTrees 0`: the trees cost about a third of the speed.
- The trees change the ecology too: 1,037 animals at the end, against 652 with the old trees. That's one seed only, so it's not yet clear why.
- `TreeShots.Run -evoRun <run> -evoOut <dir> [-evoTick 20000]` renders the trees from a recorded run.

**Still open:**
- Colour (discolour) does nothing, so it drifts freely.
- Leaves are points in the shading grid.
- Planet trees stand at least 1.8 units (18 m) apart, so few crowns overlap and light competition there is weak.
- The sim's own height gene still drives the other plant kinds' lifespans and reach.
