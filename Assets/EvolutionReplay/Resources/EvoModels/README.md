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
| EvoGroundPlants.glb | Grass_A/B/C, Reeds, Fronds, BladderPods, Flowers_A/B, Mushrooms_A/B, MossMound, Shrublet, Puffballs, Nubs, LichenPlates, Sprout | grass <= 120, flowers, puffballs, nubs, pods <= 600, reeds, fronds <= 800, lichen 500, moss 360, shrublet 420, sprout 300, mushrooms <= 200 | real size, ground at y = 0 |
| EvoGroundObjects.glb | Stone_Small/Medium/Large, Log_A/B, Twigs_A/B, Litter_A/B, Crystals_A/B, Coral_A/B, Bones, BurrowMound, Bedding, Eggshell, Down | stones 300 / 400 / 600, logs 800, twigs 220, litter 600, crystal and coral 300, bones 900, mound and bedding 700, eggshell 450, down 320 | real size, ground at y = 0 |
| EvoFruit.glb | Fruit, Nut, SeedPod, Blossom (plants in flower, facing up; petals take the flower colour); each with `_Far` | <= 480 / 60 (Blossom 480 / 120) (detailed within EvoPlants.FruitCloseDist, 18 m) | unit sphere, stem up |
| EvoGroundBiomes.glb | heights: Scree, AlpineCushion, Tussock; beaches: Shells, Driftwood, DuneGrass; snow: SnowRock, IceShards, FrostTuft | <= 120 (grass) to 420; AlpineCushion 720 | real size, ground at y = 0 |
| EvoFire.glb | Fire_Smoke, Fire_Ember in use (flames, lava and char are drawn by the shaders, EvoBurn.hlsl; volcanoes are shaped into the ground; Fire_Flame, Fire_Lava, Fire_Ash, Fire_Crust, Volcano_Crater are spares); each with `_Far` | flame 484 / 96, smoke 310 / 80, ember 80 / 20, lava 386 / 146, ash 442 / 90, crust 404 / 112, crater 2012 / 284 (detailed within EvoFire.closeDist, 45 m) | real size, ground at y = 0; flame ~1 m, pools ~2.4 m, crater ~6 m (x3 in game) |
| EvoNests.glb | Nest_Den, Nest_Mound, Nest_Spawn, Nest_Cup; Egg, Spawn_Eggs (Fruit role: tinted with the parent's colour); each with `_Far` | nests <= 2800 / 500, egg 1200 / 130, spawn 800 / 160 (detailed within EvoNests.closeDist, 30 m) | real size, ground at y = 0; Egg 1 m tall (scaled in game) |
| EvoHome.glb | (no longer drawn: Runtime/CampGear.cs and CampHut.cs build these per people, same names) Home_Bed (trampled bedding patch, ~2.4 m), Home_Stone (ring stone, ~0.45 m), Home_Standing (standing stone, ~1.1 m), Home_Cairn (stacked stones, ~0.9 m); each with `_Far` | bed 2600 / 400, stone 420 / 90, standing 800 / 160, cairn 2200 / 400 | real size, ground at y = 0; EvoNests.DrawSite lays them out by the home's or colony's stage |
| EvoHearth.glb | (no longer drawn: Runtime/CampGear.cs and CampHut.cs build these per people, same names) Hearth_Ash, Teepee, Kindling (stage 0); Ring, Star, Woodpile (stage 1); Wall, Spit, Seat (stage 2); by diet: Quern, Slab (plant eaters), Bones, Roast, Smoker (hunters), Shells, Oven (scavengers); each with `_Far` | see BUDGET in models/evo/hearth.py | real size, ground at y = 0, fire at the origin; the hut side is -X (Blender), turned toward the home in game; EvoNests.HearthLayout ports hearth.py layout() |
| EvoCamp.glb | (no longer drawn: Runtime/CampGear.cs and CampHut.cs build these per people, same names) the tribal camp's buildings: Windbreak; Larder_Pit, Larder_Lid, Larder_Heap; Rack_Frame, Rack_Strips; Grove_Bed, Grove_Sapling (Leaves/Fruit roles: plant colour), Digging_Stick; Fence_Post, Fence_Rails, Fence_Gate; Weir_Arm, Weir_Trap; Midden; Work_Anvil, Work_HideFrame; Marker; Granary; Torch (flame tip at 1.62 m, TORCH_TIP); Hut (a family's beehive hut, door +X), Woodpile, Carry_Meat, Carry_Fruit (carried in the jaws, origin at the middle); each with `_Far` | small <= 600 / 120, medium <= 1200 / 220, large (Windbreak, Larder_Pit, Grove_Bed, Midden, Granary, Hut) <= 2400 / 400; Carry_* <= 300 / 80; see BUDGET in models/evo/camp.py | real size, ground at y = 0, origin at the structure's centre; Fence_Rails, Fence_Gate, Weir_Arm, Weir_Trap start at the origin and run along +X (Blender); Larder_Lid and Larder_Heap share the pit's space; Rack_Strips the frame's; Weir_Arm's ground is the stream bed (water ~0.4 m); Windbreak's wind side is +X (its convex side), its stakes and withy bands on the lee (-X) face; Weir_Trap's open mouth faces -X; Marker's skull and Work_HideFrame's flesh side face -Y |
| (EvoCampTex) | not a model: the painted surface sheets of the generated camp (straw, leaf, daub, pole, hide, stone, earth, wicker, turf), made by object-gen models/evo/camp_textures.py, read by Runtime/EvoCampTex.cs. | - | See TRIBAL.md section 10 |
| EvoCraft.glb | the craft table (TRIBAL.md section 12): Craft_Floor (the round hut's floor from inside, radius 2 m: the half in front of its middle is the pen, a half disc with corners r 0.34; dark littered earth, only flush litter inside the pen; craft.py HUT_R/HUT_CY/PEN_C = EvoCraftTable PenR/-PenFront/PenC), Craft_Wall (the round hut's wall all round, 1.75 m: daub, posts, things hung up; the doorway behind the view), Craft_Slot (a rim point: a mat of broad leaves), Craft_Stone, Craft_Pebble, Craft_Twig, Craft_TwigBent (wet), Craft_Trunk, Craft_TrunkBare, Craft_TrunkFlat, Craft_Dugout, Craft_Flake, Craft_Bark, Craft_Twine, Craft_Plank, Craft_Rope, Craft_Bowl (water: Shine), Craft_Torch (flame tip 0.62 m), Craft_Bin (a woven basket ~0.3 m: the table's bin); no `_Far` (close-up only: these are the high-detail versions of the world's stones, logs and twigs, whose models are their LOD and are never edited for the table) | see BUDGET in models/evo/craft.py (floor 90000, pieces 300-6000) | real size, ground at y = 0, origin at the piece's centre; long pieces lie along +X; twigs and the trunk's bark use the Bark role (the game tints wet / dry) |
| EvoPlantMods.glb | Thorn, SeedPuff, BroadLeaf, Vine, StiltRoot, Runner (gene mods); Cactus (+ `_Far`), PricklyPad (succulent bodies) | <= 100 (Cactus 400 / 120) | origin where it attaches; leaves, roots and runners reach along the ground (the loader finds which way) |

**The soft-CG ground cover (since 2026-12-08, Inspo/STYLE.md):** stones, logs, twigs, litter, flowers, moss and
shrublets, scree, snow rocks and the alpine cushion come from object-gen's `models\evo\ground_cg.py`. They are smooth
and rounded, in one or two flat colours each (moss and snow are layers draped over the rock). The gradient is painted in
game: `EvoGroundCover` builds them with `MeshBuilder.contact`/`topLift`, dark where they meet the ground and lighter
toward the top, so there are no stepped colour bands. The older faceted builders stay in those scripts for reference.
In game, tussock, stubble, dune grass and frost tufts are drawn as `EvoGrassMesh` clumps instead of these grass parts.

To regenerate a file (from the object-gen folder), then copy it here:
```
py run.py models/evo/tree_parts.py --out out/evo/glb/EvoTreeParts.glb      # nests: models/evo/nests.py -> EvoNests.glb; home: models/evo/home.py -> EvoHome.glb; hearth: models/evo/hearth.py -> EvoHearth.glb; camp: models/evo/camp.py -> EvoCamp.glb; craft: models/evo/craft.py -> EvoCraft.glb; fire: models/evo/fire.py -> EvoFire.glb
py run.py models/evo/tree_parts.py --params '{"preview": true}' --render out/evo/trees.png --views iso,front --engine eevee
```
The second command renders trees assembled the way the game builds them, for checking.
