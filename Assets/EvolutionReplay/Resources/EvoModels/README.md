# Authored parts

Made in Blender with object-gen (`D:\Programming\Python\object-gen`, scripts in `models\evo\`), coloured only
with the resurrect-64 palette. These replaced the earlier downloaded models, which are archived in
`D:\Unity Projects\Drones\EvoModels_Archive` (with their credits). These parts are original, so no credit is needed.

`EvoParts` loads every mesh here by name and turns it into a `Prim`. `EvoPlants` and `EvoGroundCover` then build
plants and ground cover from these parts according to genes and climate. Material names are `Role_NN`, where NN is
the palette index:
- **Tinted roles:** `Leaves`, `Grass`, `Bark` and `Fruit` take the gene or climate colour, and keep the palette
  ramp's light and shade.
- **Glow roles:** `Glow` glows at night; `Shine` and `Lichen` glow faintly.
- **All other roles** keep their palette colour.

Close-up (detailed) parts may also use a free colour, `Role_hRRGGBB` (object-gen `O.mat_hex`), for in-between shades that
read better up close. The base name is the detailed mesh and `_Far` the cheap one.

| File | Meshes | Tris near / far | Space |
|---|---|---|---|
| EvoTreeParts.glb | Crown_Round, Crown_Lobe, Crown_Flat, Crown_Conifer; Trunk_Broadleaf, Trunk_Conifer, Trunk_Parasol, Trunk_Bottle; each with `_Far` | crowns <= 600 / 250, trunks <= 400 / 80 | crowns: unit sphere; conifer tier: unit cone (base y = 0, tip y = 1); trunks: unit cylinder (y -1..1); bottle: unit sphere |
| EvoBushes.glb | Bush_A (dome), Bush_B (upright), Bush_C (spreading); each with `_Far` | <= 800 / 150 | ground at y = 0, ~2.4 m wide |
| EvoGroundPlants.glb | Grass_A/B/C, Reeds, Fronds, BladderPods, Flowers_A/B, Mushrooms_A/B | grass <= 120, flowers <= 150, others <= 200 | real size, ground at y = 0 |
| EvoGroundObjects.glb | Stone_Small/Medium/Large, Log_A/B, Twigs_A/B, Litter_A/B, Crystals_A/B, Coral_A/B | stones 150 / 280 / 400, logs 600, twigs 100, litter 150, crystal and coral 300 | real size, ground at y = 0 |
| EvoFruit.glb | Fruit, Nut, SeedPod; each with `_Far` | <= 480 / 60 (detailed within EvoPlants.FruitCloseDist, 18 m) | unit sphere, stem up |
| EvoGroundBiomes.glb | heights: Scree, AlpineCushion, Tussock; beaches: Shells, Driftwood, DuneGrass; snow: SnowRock, IceShards, FrostTuft | <= 120 (grass) to 300 | real size, ground at y = 0 |
| EvoNests.glb | Nest_Den, Nest_Mound, Nest_Spawn, Nest_Cup; Egg, Spawn_Eggs (Fruit role: tinted with the parent's colour); each with `_Far` | nests <= 2800 / 500, egg 1200 / 130, spawn 800 / 160 (detailed within EvoNests.closeDist, 30 m) | real size, ground at y = 0; Egg 1 m tall (scaled in game) |
| EvoHome.glb | Home_Bed (trampled bedding patch, ~2.4 m), Home_Stone (ring stone, ~0.45 m), Home_Standing (standing stone, ~1.1 m), Home_Cairn (stacked stones, ~0.9 m); each with `_Far` | bed 2600 / 400, stone 420 / 90, standing 800 / 160, cairn 2200 / 400 | real size, ground at y = 0; EvoNests.DrawSite lays them out by the home's or colony's stage |
| EvoPlantMods.glb | Thorn, SeedPuff, BroadLeaf, Vine, StiltRoot, Runner (gene mods); Cactus (+ `_Far`), PricklyPad (succulent bodies) | <= 100 (Cactus 400 / 120) | origin where it attaches; leaves, roots and runners reach along the ground (the loader finds which way) |

To regenerate a file (from the object-gen folder), then copy it here:
```
py run.py models/evo/tree_parts.py --out out/evo/glb/EvoTreeParts.glb      # nests: models/evo/nests.py -> EvoNests.glb; home: models/evo/home.py -> EvoHome.glb
py run.py models/evo/tree_parts.py --params '{"preview": true}' --render out/evo/trees.png --views iso,front --engine eevee
```
The second command renders trees assembled the way the game builds them, for checking.
