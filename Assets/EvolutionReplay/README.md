# Evolution Replay

The evolution sim and its 3D viewer, all in Unity. Evolved creatures walk, swim and fly over a small planet. Watch it
**live** as it evolves, **replay** a recorded run, or **take an animal over** and play its bloodline up to a tribe.
The sim lives in `Runtime/Sim/` (it was ported from the Python `D:\Programming\Python\animal-sim`).

This page is an index. Read only the doc for the area you're working on.

## Where to look

| Working on... | Read | Start in code |
|---|---|---|
| Sim rules: genes, diets, predation, brains, learning, toxins, young and nests, species | [docs/sim.md](docs/sim.md) | `Runtime/Sim/SimKernel.cs` (one tick), `SimRun.cs` (driver), `SimTables.cs` (genes) |
| Creature bodies: building from genes, parts, posture, layout, skin, gait, leg IK | [docs/bodies.md](docs/bodies.md) | `CreatureBuilder.cs`, `CreatureMesher.cs`, `CreaturePose.cs`, `EvoCreatures*.cs` |
| The planet and world: climate, oceans, rivers, plants, fire, volcanoes | [docs/world.md](docs/world.md) | `Sim/SimPlanet.cs`, `Sim/PlanetWater*.cs`, `Sim/SimRun.Fire.cs`, `EvoWorld*.cs`, `EvoPlants.cs` |
| Evolved L-system trees | [docs/trees.md](docs/trees.md) | `Runtime/Trees/`, `Sim/SimRun.Trees.cs` |
| Palette, authored models, colours | [docs/art.md](docs/art.md), then [Inspo/STYLE.md](Inspo/STYLE.md) (the look) and [Resources/EvoModels/README.md](Resources/EvoModels/README.md) (the object-gen models) | `EvoPalette.cs`, `EvoParts.cs`, `EvoMaterials.cs` |
| Playing: controls, possession, bloodline, homes, pillars, quests, build menu | [docs/game.md](docs/game.md) | `EvoPossession*.cs`, `EvoLineage.cs`, `EvoJournal.cs`, `EvoQuests.cs`, `EvoGameHud.cs` |
| The tribal stage: tribes with evolved minds, orders, knowledge, lean season | [TRIBAL.md](TRIBAL.md) | `Runtime/Tribal/EvoTribes.cs`, `EvoPossession.Tribe.cs`, `Editor/TribeLab.cs` |
| The tribal language system (design, not yet built) | [LANGUAGE.md](LANGUAGE.md) | |
| Playing together: host/join, the network, the mirrored sim | [Runtime/Net/README.md](Runtime/Net/README.md) | `Runtime/Net/EvoNet.cs`, `EvoReplayDirector.Net.cs`, `Sim/SimRun.Mirror.cs` |
| Saved worlds: the file, what's in it and what isn't | the top of `Sim/SaveCodec.cs` and `Sim/SimRun.Save.cs` | `Sim/SimRun.Save.cs`, `ReplayData.Save.cs`, `EvoPossession.Save.cs`, `EvoReplayDirector.Save.cs`, `Editor/SaveCheck.cs` |
| The tide pool (water first step) | [Pond/README.md](Pond/README.md) | `Pond/Runtime/` |
| CI builds, releases, itch.io, shader stripping | [docs/builds.md](docs/builds.md) | `.github/workflows/build.yml`, `Editor/EvoShaderStripping.cs` |
| "Which file does X?" | [docs/files.md](docs/files.md) | |
| UI, HUD, camera, the scene's director | [docs/files.md](docs/files.md) | `EvoReplayDirector*.cs` (split by topic: `.Menu`, `.Terra`, `.Tribe`, `.Intro`...), `EvoUI.cs`, `EvoCameraRig.cs` |

Each doc opens with a contents list of its section and paragraph labels. Search the doc for a label to jump to it.

## Doing common jobs

- **Check that C# compiles:** use the `unity-batch` skill (fast `dotnet build` of the Runtime assembly; batch Unity for
  Editor scripts). Temp files and logs go on D: (C: is full).
- **Test whether a sim change works** (A/B across seeds, determinism, profiling): use the `evo-experiment` skill.
- **Any new 3D object:** make it with object-gen (Blender), not by hand. See [Resources/EvoModels/README.md](Resources/EvoModels/README.md).
- **Headless runs and screenshots:** `Editor/SimMenu.cs` (`RunBatch`, `ProfileLive`) and the `*Shots.cs` editor scripts.
  Anything that renders needs graphics (no `-nographics`).
- **Headless runs must stay bit-identical** unless the change means to alter the sim. Live-play-only features (the
  player's home, larder, tribes) are off by default, so headless results don't change.

- **Adding state that a saved world must keep:** managed fields are saved on their own, by name (name one in
  `SaveRules.Skip` if it's scratch or timed by the real clock). A new array in `SimKernel` must be named in
  `SimRun.Save.cs`: `Kernel` to save it, `KernelDerived` if it's worked out again. Then run `SaveCheck.Sim` and
  `SaveCheck.World` (batch). A change to how planets are generated makes older saves unopenable (they say so).

## Setup

1. In Unity: **Tools → Evolution Replay → Create Replay Scene**.
2. Select **Evolution Replay** in the scene, then either:
   - **Live:** tick **Live** (pick a seed) and press **Play**. A new planet is built and the sim runs as you watch.
     - Live runs are **not saved for replay**. The sim works in `EvoRuns/live_seed<N>_<time>/` (next to `Assets`).
       When play stops, everything there is deleted except `census.csv`, `events.log`, `summary.json` and `run_info.json`.
     - History is kept in memory, but only a window of it, so memory stays flat however long the run goes: the last
       ~10,000 ticks of animals (`ReplayData.LiveKeepChunks`) and the last 4 water epochs. The timeline greys out
       anything older and won't seek there. The species share over the whole run is still drawn, because it comes from
       the species analysis, not the snapshots.
     - Headless runs (step 3) are still saved and can be replayed.
   - **Replay:** set **Run Folder** to a recorded run (e.g. `D:\Programming\Python\animal-sim\runs\p2_seed2`) and press **Play**.
3. To record a long run without watching: **Tools → Evolution Replay → Run Sim (headless)...**, or in batch mode:
   ```
   Unity.exe -batchmode -projectPath <Drones> -executeMethod EvolutionReplay.Editor.SimMenu.RunBatch -simSeed 1 -simTicks 500000 -quit
   ```
   That runs about 270 ticks/s, so a 500k-tick run takes about half an hour. The run is prepared for the replay at the end.

## Other projects in this repo

- `Assets/PlanetForge/` ([README](../PlanetForge/README.md)): formula planets built from GPU particle physics.
