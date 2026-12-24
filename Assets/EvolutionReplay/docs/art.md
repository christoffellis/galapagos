# Art

The one palette, authored parts (object-gen models), gene colours. For the look and style rules see `Inspo/STYLE.md`; for the models see `Resources/EvoModels/README.md`.

Part of the [Evolution Replay docs](../README.md).

**Contents** (search for the label to jump to it):

- Art: authored parts and one palette

## Art: authored parts and one palette

- **One palette.** Every colour in the world comes from resurrect-64 (`Runtime/EvoPalette.cs`). That covers ground,
  plants, ground cover, effects, UI, water, the ring and the sky hues. Light colours keep their brightness and take
  their hue from the palette (`EvoPalette.Light`).
- **Gene colours.** Leaf, fruit, flower and creature colours still come from genes, then snap to the nearest palette
  entry (OKLab distance). Leaves are matched by hue and stepped along the palette ramp, so dark foliage stays green.
- **Authored parts.** Plants and ground cover are built from parts made in Blender (`Resources/EvoModels`, see the
  README there). These are crowns, trunks, bush bodies, fruit, grass, reeds, fronds, pods, flowers, mushrooms, stones,
  logs, twigs, litter, crystals and coral. The gene-driven builders place them as they placed primitives before.
  Leaves, grass, bark and fruit take the plant's colour and keep their painted light and shade. Past `NearDist`,
  plants use the parts' `_Far` versions.
- **Plant forms and mods.** Each plant look is laid out once as a `Form`: the pieces it is drawn from and its canopy,
  stored as ellipsoids that can be queried for their outer surface. The gene mods all attach to that real canopy and
  trunk: thorns, seed puffs, jungle leaves and vines, mangrove stilt roots with reeds, and runners with plantlets.
  So do the fruit and flowers. Succulents grow a ribbed cactus or prickly-pear pads.
- **Biomes.** Ground cover adds scree, cushion moss and tussock on the heights, and shells, driftwood and dune grass on
  beaches. Snowfields get snow-capped rocks, ice shards and frozen straw.
