# The world

The planet and what lives on it: climate, oceans, land, rivers, surf, streams, plants that run out and evolve, wildfires and volcanoes.

Part of the [Evolution Replay docs](../README.md).

**Contents** (search for the label to jump to it):

- Living world
- Plants that evolve (planet runs)
- The planet

## Living world

- **Meandering streams.** The sim moves its streams every 5,000 ticks: bends grow outward and creep downstream. The replay rebuilds the banks and water on a worker thread whenever the epoch changes (`water_frames.bin`).
- **Plants that run out.** Animals feeding at a plant trample it. A plant with a herd camped on it withers (yellow-brown), then dies back to bare twigs. After a fallow spell it sprouts again, often somewhere new, and grows in. Fruit appears and disappears as it is eaten and regrows (`bush_track.bin`, `bush_moves`).
- **Six plant kinds, each suiting a different body:** berry bush (anyone, but tall animals stoop), tall fruit tree (needs reach or wings), island bush, kelp, thornbush (dry country far from water, juicy fruit, needs a shell or trunk), nut tree (hard shells, needs claws or horns).
- **Wildfires and volcanoes** (`SimRun.Fire.cs`, planet runs, on by default; `-simFire 0` turns it off; fire draws its own random numbers). Fire lives on the water grid (248 cells a face, ~2 m each) as one byte a cell: 1 grass, 2 wood (plants stand there), 3 lava.
  - **Wildfires:** lightning strikes a random patch of land about once every `fireEvery` (1,500) ticks. It only catches where there's enough to burn (warm, dry ground; plants add more) and it isn't raining, so about two strikes in five start a fire. Each step (every 3 ticks) a burning cell may set its 8 neighbours alight: more likely downwind (one planet-wide wind that turns slowly), uphill and in dry weather, and only where the fuel has grown back since the last fire (`FUEL_REGROW`, 2,500 ticks). Grass burns for 3 to 5 steps and woods for 6 to 9. Heavy rain puts it out three times faster. `FIRE_SPREAD` (0.1) sits just under the level where a fire would never stop, so most fires stay small and a few run to several hundred cells. Plants in a burning cell die and go fallow; nests in it are lost (dens survive grass fires).
  - **Volcanoes:** `volcanoes` (3) of the highest land peaks, at least 150 apart, built into the land before it is recorded (`ShapeVolcanoes`, so `elevation.bin`, the drawn ground and the sim all agree): a cone 55 m across the base and up to 12 m high on the peak, a crater bowl 20 m across and 5 m deep with a lip, and a notch cut in the rim. The crater floor holds lava for good. Every ~`eruptEvery` (9,000) ticks one erupts for 240 to 480 ticks: 2 to 4 lava fronts well over the rim at the notch and run downhill a cell a step, up to 70 cells, until they reach water or a hollow, sometimes widening and throwing burning bombs. Lava burns everything, sets the fuel round it alight and stays hot 50 to 80 steps; cooled crust stays bare 6,000 ticks. The shape is kept on the `PlanetWater`, so a world shared by several runs is shaped once; with fire off the land is as before.
  - **Animals:** two brain inputs (53 how much fire lies ahead, 54 left minus right; `SimKernel.FireSense`) sample three rings ahead out to 14, but only in coarse cells near a fire, so the rest of the world pays nothing. Founders start with a pull away from it (`FireInstinct`: the inputs are wired into the hidden unit that turns them most). Standing in fire costs a share of the energy store each tick (grass 5%, woods 9%, lava 40%; a third as much flying, a sixth in a den except from lava; nothing in water), and a death from it is cause 8, "fire" (`drain` slot 4, `EV_BURN`).
  - **Cost:** nothing burning, it's one die a tick. A burning world adds a sweep of the burning list every 3 ticks; in a 20k-tick profile the fire phase took 29 ms of 8.2 s (0.35%).
  - **Records:** `fire.bin` (header `FIRE` magic, version (2), NW, frame step, volcano vents, crater floor cells; then a frame every 10 ticks while anything burns: tick, erupting mask, count, cells as `cell << 2 | level`). `census.csv` adds fire_cells, fire_burnt, wildfires, eruptions, fire_deaths, plants_burnt, nests_burnt; `events.log` notes strikes, eruptions and fires of 25+ cells burning out. Story mode has two new moments: a wildfire taking hold and an eruption.
  - **Drawn** in the shaders (`Shaders/EvoBurn.hlsl`): `EvoFire` keeps a burn map, one texel per fire cell (the six cube faces 3 across, 2 down: flame, char, lava, cooled rock), and uploads it when the fire moves. The VertexLit shader (ground, plants, trees, stones; not animals, and not materials with `_NoBurn`) and the grass shader read it: whatever stands in a burning cell catches, tongues of flame running up it, then it is left charred, flecked with ash, and the char fades over `ashLife` (2,500 ticks) as the land grows back. Burnt grass is gone and grows back with it. Lava glows through the cracks between drifting crust plates and cools to grey rock (`crustLife`). On top, from Resources/EvoModels/EvoFire.glb: smoke over the fire, and over each volcano a wisp of smoke or, erupting, a tall plume and glowing bombs. Flames and lava light their surroundings at night (`EvoCreatures.AddGlow`). In live play a burning animal gets a warning.

## Plants that evolve (planet runs)

Every plant carries eleven genes: height, thorns, fruit sweetness, cold tolerance, wind seeds, runners, leaf colour, fruit colour, and three habitat traits:
- **Wet roots (water):** can stand in the shallows of rivers, lakes and the sea. Does better near water, worse far from it. Drawn as mangrove stilt roots ringed with reeds.
- **Broad leaves (jungle):** fast growth where it's warm and wet, and these plants pack closer together. Suffer where it's dry or cold. Drawn as huge spreading leaves; trees also trail vines.
- **Succulent (desert):** not held back far from rivers or in low rain, and its fruit quenches thirst, but it grows slowly everywhere. Drawn waxy blue-green: bushes become cactus columns, trees get bottle trunks, thornbushes become prickly-pear pads. It ages and dies. Its place is taken by a seed that inherits its parent's genes with small mutations.
- **How seeds travel:** blown on the wind (kelp drifts in the current); sent out on runners, which grows thickets; dropped near a river and floated downstream to wash up on a bank; or swallowed with the fruit and dropped wherever the eater has walked 350 to 900 ticks later (up to about a day and a half). Fliers carry tree seeds the farthest.
- **What selects them:**
  - Tall plants escape short grazers, so long necks and trunks pay off.
  - Thorns waste bites unless the eater has a shell or a trunk.
  - Sweet fruit is worth more and gets its seeds carried.
  - Cold-hardy plants creep toward the poles and up the mountains but do worse in the heat.
  - All of these cost fruit.
- **What you see:** each plant's genes set its look.
  - Height scales the plant.
  - Leaf colour drifts apart between lineages; the difference is exaggerated so it is easy to spot.
  - Hardy plants turn dark blue-green and needle-leaved (conifers, juniper-like huddles).
  - Thorny ones bristle.
  - Wind-seeded ones carry pale seed puffs.
  - Fruit colour and size follow sweetness, and plants flower before they fruit.
- **Data:** each new plant is a record of 20 bytes plus one byte per gene in `plant_births.bin` (where, which slot, how its seed got there, its genes). The starting genes are in `bushes.json` under `plant_genes`. Meshes are built for each look in use and cached.
- **Story camera:** it also cuts to plant moments: a new frontier toward the pole, a seed that floated far downriver, or one carried far by an animal.

## The planet

Runs from the current sim are on a small planet (`Runtime/Sim/SimPlanet.cs`): a sphere with the same surface area as the old map, indexed by a cube map.
- **Day and night:** the sun is a fixed light in space, so dawn sweeps round the globe. Nights are lit by a soft blue moonlight and night sky (`Night Brightness` on the Evolution Replay object), and a starfield turns with the sky; it shows at night and from space. Press L for full sun.
- **Climate:** cold poles, a warm belt that follows the sun's latitude through the year, and drifting weather fronts and rain bands. These show as snow (shader, follows season and weather), ice on cold water, a cloud layer matching the rain bands, and cloud shadows.
- **Oceans:** about 40% of the planet is sea: ocean plates, with trenches and coastal ranges where they meet continents and chains of volcanic islands where two meet. The sea is salt, so animals drink only from rivers and lakes.
- **Land:** the terrain is the sim's own elevation map. Mountain ranges stand along colliding tectonic plates (snow-capped where it's cold enough up high) and rift valleys where plates part. A caldera holds the great lake and its island.
- **Water:** rivers run down the valleys from the ranges into lakes, each lake and river at its own surface height. Lakes shrink to their deepest part when they dry; dams flood back up their valley.
- **Rivers as ribbons.** A stream is only a water cell or two wide, narrower than a terrain facet, so drawn from the cells it came out as a dotted line of puddles. Runs recorded since Nov 2026 also save each epoch's rivers as lines (`water_rivers.bin`) and the distance to standing water alone (`water_still.bin`). The replay then draws each river as its own ribbon (`EvoWorld.Rivers.cs`, `Shaders/EvoRiver.shader`): it flows downstream, faster on slopes, runs white down steep drops and waterfalls with a foamy pool below, and fades out softly over its shallows. The ground is carved into a smooth channel under it with banks that ease back into the land, and the lake / sea surface covers standing water only. The water surface's edge now takes the level of the water beside it, so a lake near a stream mouth no longer tilts up and spills over its bank. Older runs keep the old cell-drawn streams. Rivers have three kinds of water, each with its own speed: slow pools and runs, rapids with whitecaps, and falls pouring down in white threads (tunable on the river material).
- **Surf.** The sea and big lakes get foam lines rolling in to the beach and a waterline that washes up the sand and back. Here and there a stretch of coast glows teal at night where the waves break (bioluminescent plankton; `_Surf`, `_Plankton` on the water material).
- **Atmosphere:** the cloud deck sits 32 units up, and the highest peaks stand above it. The sky turns to space only well above that.
- **Fur vs scales:** animals have a coat gene that sets the temperatures they are comfortable in. The skin shader draws thick coats as fur (feathers on fliers) and thin ones as scales.
- **Camera:** it orbits relative to the local ground; zoom right out to see the whole globe. The HUD shows latitude, temperature, sky and day/night where the camera looks.
- **Old flat runs** still load (same code paths). The flat Unity version is also backed up as `EvolutionReplay_flat_backup.zip` beside the Assets folder.
