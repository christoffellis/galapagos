# What's in here

A table of the main runtime, shader and editor files and what each does.

Part of the [Evolution Replay docs](../README.md).

**Contents** (search for the label to jump to it):

- What's in here

## What's in here

| File | Job |
|---|---|
| `Runtime/ReplayData.cs` | Reads `replay/` (snapshots every N ticks, species, meshes, bushes, events) and interpolates positions |
| `Runtime/CreatureBuilder.cs` | Genes -> blended primitives in animation groups (port of creature3d.py) |
| `Runtime/CreatureMesher.cs` | Burst jobs: distance field, surface nets, smoothing, snapping, baked colours (port of mesh.py) |
| `Runtime/CreatureForge.cs` | Runs builds in the background and hands back finished meshes |
| `Runtime/EvoCreatures.cs` | Builds each species' meshes (detailed up close, a light version beyond `lodDistance`, 45 m); draws every animal with GPU instancing; walk cycle by distance walked, wing flaps, swimming bob. Animals face where they walk and hold still when standing |
| `Runtime/EvoWorld.cs` | Low-poly world: flat-shaded faceted terrain (lake basin, shore, hills, island; looks only, the sim is flat), bushes, fruit trees and pines, rocks, kelp, grass. Animals stand exactly on the drawn facets |
| `Runtime/EvoNests.cs` + `ReplayData.Nests.cs` | Nests and eggs: loads `nests.bin` (live: from the sim's feed) and draws dens, mounds, spawning beds and tree nests (in the drawn crown) with eggs in the parent's colour |
| `Runtime/EvoFire.cs` + `ReplayData.Fire.cs` + `Shaders/EvoBurn.hlsl` | Fire: loads `fire.bin` (live: `SimRun.FireCells`), keeps the burn map the shaders set alight and char with, and draws smoke and volcano craters near the camera |
| `Runtime/EvoPlants.cs` | The food plants, instanced: fruit, withering, dying back, sprouting, moving; assembled from authored parts |
| `Runtime/EvoParts.cs` | Loads the authored parts (Resources/EvoModels) as primitives with palette colours, tint and glow |
| `Runtime/EvoPalette.cs` | The world palette (resurrect-64), named roles, palette snapping |
| `Runtime/EvoTiltShift.cs` + `Shaders/EvoTiltShift.shader` | Tilt-shift pass injected into URP (no renderer asset changes) |
| `Runtime/EvoLighting.cs` | Sun/moon following the sim's 600-tick day, soft shadows, sky and ground ambient, fog, procedural sky, post-processing (soft wide bloom, ACES, grade, vignette, depth of field) |
| `Runtime/EvoUI.cs` | The on-screen look: frosted white cards with round corners and soft shadows, flat pill buttons, chips that fill with ink when on, thin meters, a dark toast for events, the Fredoka font (`Resources/Fonts`); palette colours only |
| `Runtime/EvoCameraRig.cs` | Orbit/follow/cinematic camera (and the chase camera when you take an animal over) |
| `Runtime/EvoPossession.cs` | Live play: taking over an animal (keys to brain outputs, the world drawn from the sim) |
| `Runtime/EvoLineage.cs` | The player's bloodline: who's in it, heirs, what young were born with |
| `Runtime/EvoJournal.cs` | The field journal: biomes, homes and settlements, entries, the four pillars |
| `Runtime/EvoGameHud.cs` | The game HUD while controlling an animal: curved energy and water bars |
| `Runtime/EvoReplayDirector.cs` | Time, keys and the on-screen UI |
| `Shaders/EvoVertexLit.shader` | Soft clay-like lit shader using vertex colours (creatures, terrain, plants); works with SSAO and soft shadows |
| `Shaders/EvoWater.shader` | Faceted low-poly waves, fresnel, sun glint |
| `Runtime/EvoWorld.Rivers.cs` + `Shaders/EvoRiver.shader` | Planet rivers: ribbon meshes along the sim's river lines, channel carving, flowing water, white water and waterfalls |
| `Editor/EvoReplaySetup.cs` | The menu item, plus `RenderPreview` for rendering stills from the command line |
| `Editor/RiverShots.cs` | Batch-mode stills of a planet run's rivers: where they reach a lake or the sea, where they join, and where they rise from springs. Each gets a low shot, a high shot and a debug shot. In the debug shot red marks a spring head, green a mouth, blue a junction. `-executeMethod EvolutionReplay.Editor.RiverShots.Run -evoRun <run> -evoOut <dir> [-evoTick 2000] [-evoEach 3]`. It needs graphics, so don't pass `-nographics`. |

SSAO comes from the project's `PC_Renderer` (already enabled). Soft shadows need the active URP asset's soft shadows on (on in `PC_RPAsset`).
