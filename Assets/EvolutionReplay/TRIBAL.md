# The tribal stage

Part of the [Evolution Replay docs](README.md). Sections: 1 transition · 2 neighbouring tribes (the evolved minds) · 3 orders · 4 knowledge · 5 lean season · 6 quests · 7 controls · 8 testing · 9 roadmap · 10 buildings · 11 village life · 12 crafting · files.

Change moves from genes to culture. In the creature stage your kind changes by breeding and selection. In the tribal
stage the body still evolves, but slowly. What changes fast is what your people know and do, and you lead them from
inside one body. The same rule holds as before: **nothing is designed**. Your neighbours' strategies evolve too, by
selection between tribes.

Status key: **built** (in the game now), **partial**, **planned**.

## 1. The transition (built)

Your kind becomes a tribe once you have all four of these:

- a home
- a hearth (fire known: hold a lit stick to a flame)
- a larder (carry food home first)
- `EvoTribes.TribePop` (8) of your kind living at home

There's no button. The game checks a few times a second (`EvoPossession.TribeStep`). When it happens:

- The title card "THE TRIBE" plays over a darkened screen (`EvoReplayDirector.TribeGUI`).
- The first neighbouring tribes settle (`EvoTribes.Begin`).
- The quest wave **THE TRIBE** opens.
- Hold **V** gives orders from then on.

You still play one animal. When it dies, an heir takes over as before. The tribe is your home-bound kind (`SimKernel.homeBound`).

The build menu (hold Q with a home: nest, hearth, larder) comes before this stage and leads into it
(`EvoPossession.Build.cs`).

## 2. Neighbouring tribes: evolved minds (built)

A neighbouring tribe is a group of another kind of animal (`EvoTribes.Tribe`). The sim moves its members
(`SimKernel.tribeOf`, `tribeMode`, `tribeHome`). A **Mind** decides what they do as a group; its people live as villagers (section 14).

### The mind

The mind is a small recurrent neural net (`EvoTribes.Mind`):

- `h = tanh(Wx·x + Wh·h_prev + b)`, `y = Wo·h + c`
- 13 inputs, 8 hidden units, 8 outputs: 232 weights
- The hidden state carries over between decisions, so a tribe can remember (for example, "we were raided").
- It decides every `MindEvery` (50) ticks, about 5 s of play.

| Inputs (0..1 unless noted) | Outputs |
|---|---|
| bias, people (/20), food in its stores (/40), how fed they are | 5 mode scores: **forage, store, guard, raid, migrate** |
| plant growth at home now, growth trend 1/8 year ahead (−1..1) | forage / migrate direction (x, y on the ground) |
| share of young | **split** urge (> 0: wants to split) |
| nearest rival: how close, its share of people, its stores | |
| strangers at home (meat eaters count 3x), share carrying food, raided lately | |

The mode with the highest score wins, with some stickiness: at least `MinModeTicks` (300) between changes, and a
margin of 0.1 over the current mode. Raid is only offered with a rival within `RivalR` (220 m). The rival can be you. Migrate isn't offered for
`MigrateRest` (3000) ticks after a tribe settles a new home.

### What each mode means for the village

| Mode | Foragers | Guards | Also |
|---|---|---|---|
| Forage | 60% | 12% | |
| Store | 70% | 6% | |
| Guard | 42% | 30% | |
| Raid | 50% | 12% | a war party goes (section 14) |
| Migrate | | | everyone walks to a dry spot 70 m away, where there's most to eat, the mind's direction counting for more. When half have arrived (or after `MigrateGiveUp` ticks) the home moves there |

Unattached kin within 15 m of home join a tribe that isn't hungry, up to `MaxPop` (40). Young are born into the village.

### Evolution: selection between tribes

The minds are never trained or designed. They change only by reproduction and death:

- **Split:** a tribe with `SplitPop` (16) or more people whose mind wants to split (always at `ForceSplitPop`, 30) splits,
  at most once every `SplitAge` (3000) ticks and not in its first 3000.
  The half nearest the new site leave and found a **daughter tribe**. It is 60 m away on dry land, with a mutated copy
  of the mind (`MutRate` 0.3 of weights, Gaussian noise `MutSigma` 0.15), generation + 1, and a name derived from its
  parent's.
- **Death:** a tribe with nobody left for 3 decisions is gone, and its mind with it (`EvoTribes.fallen`).
- **New founders:** while there are fewer than `SeedTribes` (3), every `FoundEvery` (4000) ticks the densest group of
  unattached kin is founded as a new tribe with a random mind. This keeps the world from emptying out.
- **Cap:** `MaxTribes` (10) at once. The sim has room for 16 (`SimKernel.NTRIBE`).

Minds that keep their people fed through the lean season grow, split and spread. Minds that don't die out.

### Seeing them

- Their camps are drawn like colonies of their size (`EvoNests.tribeSites`).
- A card over each home shows its name, generation, people and what it's doing. The card is red when it's raiding you.
- News notices: settled, split, moved, raiding you, took food, gone.

## 3. Leading your tribe: orders (built)

Hold **V** for the orders wheel. Point and let go of V, click, or press 1-5.

| Order | Your home-bound kind... (`SimKernel.homeOrder`) |
|---|---|
| Free | drift back within 12 m of home as before (the default) |
| Follow me | come with you, within 5 m, at speed |
| Gather here | gather within 4 m of where you stood when you gave it |
| Guard home | stay within 6 m of home |
| Raid | a war party goes to the camp you're looking at (or the nearest, within 450 m) for its food (section 14) |

The orders steer the group (section 14): Free is an ordinary day, Guard home puts 60% on guard, Follow me and Gather here take
everyone from their work. There's no unit micromanagement.

## 4. Knowledge lives in people (built: fire)

Fire is known by **individual animals** (`EvoTribes.fireKnowers`), not by the bloodline:

- You know it once you've held a lit stick. An heir knows it only if that animal itself learned it
  (`EvoPossession.TakeSlot`). **This changes pre-tribe play as well**: heirs used to keep fire.
- **Learning by watching:** one of your people who spends `LearnSecs` (12 s) within `LearnR` (6 m) of a tended
  flame learns fire. A tended flame is your lit stick, or your lit hearth with a knower beside it.
- **Losing it:** when no living animal knows fire, the hearth goes cold. Light a stick at a wild fire (or lava) to
  bring fire back.

This fits the existing rule that imitation is never inherited.

**Planned:** the same for the larder and future techniques (drying, weaving, digging tools), with tribe-specific
knowledge for the neighbours too. A neighbour tribe could learn fire from a wildfire near its home, and a raid could
steal a technique by watching.

## 5. The lean season (built)

The planet already has seasons (axial tilt, `SimPlanet.YEAR` = 12,000 ticks, about 20 min of play). `Season.Lean` finds the
lean season at a place:

- Plant growth (`SimPlanet.Growth` at typical rain and light) is sampled through the year.
- Lean means growth below `LeanBelow` (55%) of the year's best there.
- Places near the equator may have none.

The tribe bar at the top of the screen shows the season at home: "plenty · lean season in N days" or "LEAN SEASON ·
N days to go". Notices mark the start and the end. The tribe minds see the season too (growth now and ahead), so storing
before the lean season is something they can evolve.

The larder is how you survive it. Stores within 5 m of it spoil 4x slower (`SimKernel.LARDER_KEEP`).

## 6. Quests: THE TRIBE (built)

Wave 4 in `EvoQuests`:
1. A hearth.
2. A larder.
3. Become a tribe.
4. Teach fire (3 learn).
5. Lead them (an order).
6. Meet the neighbours (come within 30 m of a tribe's home).
7. Through the lean season (come out of one with 8 at home).

Rewards are design points as before.

## 7. Controls

| Key | |
|---|---|
| tap Q | rally call |
| hold Q | no home yet: make one. With a home: the build menu (nest / hearth / larder) |
| hold Q at the nest, Edit village | the village from above (section 13) |
| hold V | orders (once a tribe) |
| F9 (editor) | fire kit: home, fire known, a burning twig |
| F10 (editor) | tribe kit: home, hearth, larder, fire known, nearby kin bound home, tribe begun |

## 8. Testing

- **In the editor:** live play, take over an animal, press **F10**. Neighbours are founded at once (up to 3).
- **Headless (selection between minds):**
  ```
  Unity.exe -batchmode -nographics -projectPath <Drones> -executeMethod EvolutionReplay.Editor.TribeLab.Run
      -simSeed 5 -labSettle 6000 -simTicks 72000 -labEvery 3000 -quit
  ```
  `Editor/TribeLab.cs` runs a live-like world with no player and founds tribes after `-labSettle` ticks. Every
  `-labEvery` ticks it logs each tribe, and it ends with how often each mode was chosen and how long tribes lasted by
  generation. Grep the log for `[TribeLab]`.
- **No change to headless evolution runs:** with no tribes, `tribeOf` is all 0 and `homeOrder` is Free, which is the
  old code path.

## 9. Roadmap (planned)

Roughly in order:

1. **Tune the minds from TribeLab runs.** Check that splitting and dying out actually select for storing before the
   lean season and for raiding only when stronger. Tune `SplitPop`, `MutSigma` and the leashes.
2. **Fights between tribes (built, section 14).** Your own raids too (hold V, Raid). Still open: neighbours that make peace.
3. **More knowledge.** Larder craft, drying racks, digging, and tools found at the craft table (section 12). Each is learned by watching and can be lost, for you and
   for the neighbours (a tribe-level knowledge set the mind can see as inputs).
4. **Neighbour camps that grow** with what they know: a hearth when they know fire, a larder when they store
   (object-gen models, see the buildings list below).
5. **Meeting other tribes.** Trade (leave food at their home, take back goodwill, open mating across tribes: gene
   flow), or take mates by force. A stance per tribe that the mind sees as an input.
6. **Domestication by selection.** Plants you keep near home seed there and are selected for fruit; tame the calmest
   animals. This is still Darwinian: you choose who breeds, never what mutates.
7. **Succession.** Who leads next matters: an heir's traits (age, grip, knowledge) shape what orders it can give.
8. **Migration as a story beat:** pack up the whole tribe to a new land (the Follow order plus a moving home).
9. **The 4th journal pillar: Culture** (what your people know, how many know it).
10. **Building models** (section 10).

## 10. Buildings (built)

The practical structures a tribe needs, each tied to a food way or a system. They are made in the game, for each people
from its own materials (see "How each people builds" below); part names and sizes are those of the older model files
(`EvoCamp.glb`, `EvoHome.glb`, `EvoHearth.glb`), which nothing draws any more.

### How each people builds (built)

- `EvoReplayDirector.Culture` reads the land round a home (45 m: trees and how many are cold-hardy, water, dryness, mean
  warmth, height) and its people (diet, size, colour) into a `CampPlace`. Yours is worked out when you make a home, again
  if it moves or your people's diet shifts by 0.3; each neighbour tribe and colony has its own.
- `CampCulture.Of` picks the roof, walls, frame, colours, paint motif and hut shape. The place decides most of it; the
  people's own seed tips close calls and sets the shape, so two peoples in the same country still differ.
- `HutShape` is a hut's sliders: size, square (round to squared floor), oval, wall, bulge, roofCurve (-1 swooping spire,
  0 cone, 1 dome), pitch, eave, lean, shag, porch, door, crown. `HutShape.Kin(seed, role)` makes each hut in a village its own, and
  gives it a role (`EvoNests.HutRoles`, 9 kinds): family hut, long house with a ridge and a smoke hole, small store, tall
  old hut (browned), one being roofed again (a side stripped to its ribs, spare roofing and a ladder by it), lean-to.
  `kind` and `frame` (doorway of bones or a bent pole, two posts and a beam, or piled stones and a slab) come with it.
- Turf roofs are separate sods of all widths, about half their joints grown over; in cold woods, one skin of moss in low
  swells. The turf browns with a hut's `age` and goes dark round a smoke hole.
- Beside each hut, where there's room (`YardClear`), what they're making: a basket, a pegged hide, flint, or food on mats.
- `CampHut` builds a hut, `CampGear` everything else, on `CampKit` (strips, poles, stones, bones, surfaces with real
  texture coordinates). Textures: `Resources/EvoCampTex` (straw, leaf, daub, pole, hide, stone, earth, wicker, turf), painted soft
  and low in contrast, like the rest of the world, by
  object-gen `models/evo/camp_textures.py`, sampled by EvoVertexLit surface kinds 20 + layer. Straw ends
  fray and heaped earth thins out at its rim in the shader.
- `EvoNests.Contact` sends each standing part's footprint to the ground shader (`EvoContactApply` in EvoTerritory.hlsl, 72 at
  most), which darkens the ground softly round its foot.
- Meshes are made when first drawn, at most `EvoNests.nearPerFrame` detailed ones a frame.

| Country and way of life | Roof / walls | After |
|---|---|---|
| treeless, cold, hunting | hides over bone or poles | mammoth-bone dwellings, Mezhyrich, ~18,000 years ago (the hides are inferred) |
| cold, some trees | turf over a stone foot | Sami goahti |
| cold-hardy forest | bark slabs on poles | Sami goahti (birch bark under turf) |
| warm forest | big leaves lapped over woven saplings | Baka mongulu |
| waterside | reed and grass on branches | Ohalo II brush huts, ~23,000 years ago |
| hot and dry | grass or reed over thick rounded mud walls, a vent at the top | Musgum mud houses |
| open grassland | grass thatch, daub or wattle walls | general wattle and daub |

The nest is sticks bent round a hollow (ape nests) lined with grass and leaves (Sibudu bedding, ~77,000 years ago), with a
hide in it for hunters. What hangs, burns and lies about follows diet: fruit and husks, meat and bones, fish and shells.

`EvoHutShots.Run -hutOnly cultures|sliders|gear` renders them without a planet; `EvoCampShots.Run -evoReview 1` the camp
in its place, with `-evoOnly peoples` as seven other peoples would build it.

Hold Q at home: never more than 5 discs (`EvoPossession.MenuMax`), with no labels: only the one pointed at shows its name
and a line. First the groups: Home (nest, hearth, windbreak), Stores (larder, rack, granary), Food (grove, pen, weir),
Tribe (workshop, marker), and Locked. A group shows only if it has something you can build. Click a group, press its key
(1-5) or point at it for 0.45 s to open it. Inside a group you see its known buildings plus Back (Backspace or a right
click also go back). Locked holds what isn't unlocked yet, at most 4 at a time, each a "?" with a hint on how to get it
(`menuNeed`). Where a known building can't go shows greyed with the reason (`menuLock`).
One of each building; building one again moves it. A building left out of reach when the home moves is abandoned
(`CampFollowsHome`). The sim side is `SimKernel` `CAMP_*` / `campMask` / `campAt` (live play only: headless runs never
set it). Numbers are the constants next to them.

| Building | Parts | What it does in the sim | Needs | Where (m from home) |
|---|---|---|---|---|
| Windbreak | `Windbreak` | within `WIND_R` 8 the cold costs `WIND_KEEP` 0.4 of normal (not the heat) | a home | 2.5-8 |
| Larder | `Larder_Pit`, `Larder_Lid`, `Larder_Heap` | your kind's loads go here; stores keep 4x (`LARDER_KEEP`); the heap grows with the fill | carrying food home | 6.5-10 |
| Drying rack | `Rack_Frame`, `Rack_Strips` | carcasses within `RACK_R` 6 dry (`RACK_DRY` a tick) into a **meat store**; strips show as it fills | fire | 4-12 |
| Grove | `Grove_Bed`, `Grove_Sapling`, `Digging_Stick` | fruit plants within `GROVE_R` 9 grow fruit `GROVE_GROW` 2x as fast (`Tended`, out of line) | carrying food home | 6-25 |
| Pen | `Fence_Post`, `Fence_Rails`, `Fence_Gate` | plant eaters (not your tribe's or a neighbour's, not flying) that come within `PEN_R` 4 are turned back in at the fence | hands + a tribe | 8-30 |
| Fish weir | `Weir_Arm`, `Weir_Trap` | while in water, its trap fills (`WEIR_RATE` a tick, up to `WEIR_MAX` 30): a meat store | hands + a tribe, stand in water | 0-45 |
| Workshop | `Work_Anvil`, `Work_HideFrame` | stone tools: your bites and your tribe's hit `TOOL_HIT` 1.25x as hard | hands | 4-12 |
| Marker | `Marker` | a tribe whose home is within `MarkerSeen` 90 of it counts you `MarkerWorth` 6 stronger in its rival input (`EvoTribes.Decide`); whether that stops raids is up to its evolved mind | a tribe | 12-45 |
| Granary | `Granary` | stores within `LARDER_R` of it keep `GRANARY_KEEP` 10x | a larder + a grove | 4-12 |
| Torch (Home group, up to `NTORCH` 12) | `Torch` | at night (daylight under `TORCH_DARK` 0.35), hunters (diet over 0.5, not your tribe's or a neighbour's) turn away within `TORCH_R` 7; each extends your land (territory) 7 m; its flame is `EvoFire.Torch` at `TorchTip` 1.62 m | fire | 2.5-35 |
| Midden | `Midden` | not built: shows ~9 m from home once your tribe has eaten from its stores, growing with what it eats (`EvoReplayDirector.Camp`) | - | - |

**Meat stores** (`storeMeat` = 1, made by `CampStore` in the player's kind colour): meat eaters (diet 0.3 and up) eat
them, plant eaters don't, and loads of fruit never go into them. They keep like the larder's.

**Ground**: each building gets a levelled pad and cleared ground cover, and the sim clears plants under its footprint
(`CampClearings` into `SimRun.SetClearings`). The grove clears only its bed, because the plants round it are the ones it
tends. The weir clears nothing.

**Walls** (pen and windbreak; `EvoPossession.Walls`). Picking either from the Q menu opens the village editor (section 13)
with that tool up. Each click sets a post, and the wall is drawn exactly as it will stand.
- Posts must be within 30 m of home for the pen (12 m for the windbreak), 1-10 m apart, with 80 m (20 m) of wall in all,
  32 posts at most, not in water and not on the nest.
- A pen closes when you click its first post again. Its last stretch is the gate.
- Sim: the pen's posts go to `SimKernel.wallAt`/`wallN`/`wallGate1`. `PenWalls` turns wild plant eaters back within
  `WALL_R` 1.1 of any stretch, and the gate lets them in but not out. With no posts (the F10 kit), the old `PEN_R`
  circle applies.
- The windbreak still shelters round its middle (`campAt` = the posts' centroid).
- Drawing (`EvoNests.DrawWall`): pen posts every ~2.1 m with rails between and the gate mid-way along the last stretch;
  windbreak panels end to end, their wind side away from home.
- Walls clear ground cover and plants only along their line, get paths to the gate (or the nearest point), and are
  lost when the home moves out of reach.

**At the nest** (within `NestAt` 3 m of home's middle). A small card shows what you're eating and how big your tribe is.
Holding Q there opens the radial menu on the nest's page (`EvoPossession.NestPage`):
1. **Edit village**: section 13.
2. **Crafting** (needs the tribe to have fire): section 12.
3. **Build**: the usual groups. Back from the groups returns to the nest's page.

**Outposts** (Tribe group, needs a tribe; `EvoPossession.Outposts`): a second nest 25-90 m from home.
- Limits: one per 8 tribe members, 3 at most; not within 25 m of another outpost; not within 50 m of a neighbouring
  tribe's home (or its land + 15 m); not in water.
- Sim: the tribe spreads over its nests. Each member belongs to one by id (`SimKernel.HomeOf`), drifts back to it and
  lays there.
- Capacity: your tribe holds `BaseCap` 22 + `OutpostCap` 6 per outpost, so 40 at most, the same as a neighbour
  (`EvoTribes.MaxPop`). At capacity (`homeFull`), young are born free and a rally binds no one new.
- Drawing and ground: a nest ring, a clearing of 0.8 x `HOME_CLEAR`, a path from home, and 14 m of your land.

**Fish weir reach**: within `WeirReach` 60 m of any of your nests (home or an outpost), no longer within 45 m of home.
It faces upstream: its trap's mouth and V arms open against the water (`EvoReplayDirector.Camp.Downstream`). The
direction comes from the nearest river within 12 m (its points run source to mouth), or else down the land's slope.

While you stand in the nest you eat from your kind's stores within `NEST_EAT_R` 16 m (larder, granary, rack) until
`NEST_EAT_FULL` 95% of your most energy (`SimKernel.Stores`; elsewhere it's 60% and an arm's reach).

**Grove leaves**: `Grove_Sapling` and `Grove_Bed` are rebuilt at load (`EvoNests.Leafy`) with the trees' painterly leaf
cards (`MeshBuilder.AddLeafCards`): one crown over the sapling's green verts above 0.7 m, and a tuft on each seedling (green verts
grouped in 0.12 m cells).

**Territory** (`Shaders/EvoTerritory.hlsl`, in EvoVertexLit's `_EVO_GROUND` block; uploaded by
`EvoReplayDirector.Camp.Territory` each frame while you play): your land is a smooth union of circles. The home gives
16 + 3 x stage, the hearth 8, the larder and each building its size + 6, the marker 24 and each torch 7. It shows as a
soft line in your kind's colour just inside the edge; the ground inside is untouched. Each neighbour's land is one circle round its home
(12 + 0.6 x pop, cap 28). It shows as a very faint drifting "smell" of its colour (12% at most). Its border (a thinner line) shows only once
you are within `TerrSeeBorder` 25 m of its edge, so a nearby tribe isn't given away from afar.
`_EvoTerrN` is 0 when you aren't playing.

**Walkways** (`EvoReplayDirector.Camp.CampPaths`; `EvoGroundMemory.paths`/`clearings` for the ground cover,
`EvoGrass.hlsl` `EvoPathK` for the ground and grass shaders): worn the day each thing goes up.
- Each path meanders: a broad bow plus a smaller S-wiggle, both fading to nothing at the ends, in 3-8 segments.
- A path starts at the wider of its own width and the stop it leaves from, then narrows to its own.
- Half widths by use: hearth 0.9 m; larder and granary 0.8; rack and workshop 0.7; grove and pen 0.65; windbreak 0.55;
  weir 0.5; marker 0.45; torch 0.32.
- Paths to the pen, grove, weir and windbreak stop at their edge instead of running through.
- Open clearings: a yard round the nest (2.6 + 0.4 x stage); hearth 2.5; workshop 2.1; larder 1.8; rack and granary
  1.7; marker 1.3; each torch 0.75.
- Anything more than 12 m out branches off the nearest stop closer to home.
- The shader melts paths and clearings together (a smooth union) with a wandering, frayed edge.
- Limits: 96 segments and 24 clearings, skipped outside a bounding sphere round the home.

**Neighbours' camps** (`EvoNests.TribeCamp`, `TribeCampOf`): drawn round their ring by how long they've been settled. A
larder from the start, then a windbreak (1000 ticks), a rack (4000), a marker (6000, or any split-off tribe), a
workshop (9000) and a granary (12000 at 16 or more people). A midden grows from 2000 ticks. These are visual only.

**Testing**: F10 in play (the tribe kit) also lays out a camp (everything but the weir, plus four torches). F10 and F9 (the
fire kit) both unlock
every building in the Q menu (`unlockAll`: needs are ignored, placement rules still apply; cleared when you let go). Batch stills and a sim check:
`EvoCampShots.Run` in a graphics harness. It logs the rack's meat store, the weir's trap, how many are in the pen, and
the fruit in the grove's reach.

**Not done yet**:
- Fruit carried home isn't planted in the grove: it only tends what grows there.
- Hunters don't carry meat home: the rack dries what dies near it, and the pen keeps prey close.
- Neighbours' buildings have no sim effect.
- The weir doesn't care which way the water flows.
- Neighbours' smell isn't in `EvoCampShots` (the tribe cards come only from the live view); check it in play.
- Torches never burn out and need no fuel.
- Torch colours: the torch view has a row of swatches (fire, gold, crimson, violet, blue, green). New torches burn with the
  colour picked, and a click on a torch (without dragging it) gives it that colour. It's only for looks: the colour tints the
  flame (EvoFlame `_Tint`) and its light, and the sim is unchanged.
- Pen torches: the pen view has the same swatch row, with "none" first. It sets one colour for all of the pen's small
  torches (`EvoPossession.penTorch`, kept on Complete). They stand at 0.72 scale just outside each laid corner post and
  both gate posts (on the ring pen: every third post and the gate's), with a smaller flame (EvoFire `torchSizes`). They're
  only for looks: they don't count as torches in the sim, so they don't keep hunters off at night.
- Pen rails follow the ground: each rail or gate runs from its post's fork to the next post's, pitched to the height
  difference between them (`EvoNests.RailPart`), not level.

## 11. Village life

The camp had buildings but no life: nobody did anything you could see in it, and there was one place to sleep. These nine
ideas are meant to make it feel lived in. 1 to 4 are built; 5 to 9 are planned.

1. **Family huts (built).** Huts go up by themselves round the home as your tribe's families form
   (`EvoPossession.Village`). A family is everyone who sleeps in one hut: a young one sleeps in its mother's, a grown one in
   its own (`SimKernel.VillageKey`); several families can share a hut. There's one hut for every two families, up to
   `HutMax` 8 (the sim holds `NHUT` 10). They start at the tribal stage (or with F9/F10), once three are bound home, one
   every 3 s. Each takes the first free spot on rings 7.5 to 15 m from home, clear of buildings, other huts, outposts and
   water. Its door faces home, with a path to it and a small yard in front. Building anything else near a hut is refused
   ("a hut"). Huts left far behind when the home moves are dropped, and new ones go up round the new home. The model is
   `Hut` in EvoCamp.glb (camp.py `family_hut`): the home's beehive hut in small, 2.7 m across.
   Two roofs, alternating hut by hut:
   - **Straw** (`Hut`): the surface kind `Thatch` (9) in EvoVertexLit draws short pieces of straw, each ~25 cm, gathered
     in bundles. Each piece is dark where it's tucked under and pale at its tip.
   - **Leaves** (`Hut_Leaf`): big "laid" leaf cards (`MeshBuilder.AddLaidLeaf`), spread evenly over the roof. Each card
     carries a flag (its random + 2), so EvoVertexLit (`EvoCardOffsetN`) lays it along the roof instead of facing the
     camera. It points down the slope with its tip lifted, so the leaves stack like shingles, and draws three big leaves.
     They take the colour of the woods round the hut (`EvoCanopy.LocalLeaf`, the strongest tree within 30 m). Under them
     are leaf shingles (`Leafthatch`, kind 10). `EvoNests.LeafHut` builds one mesh per colour.
   - **Walls:** the surface kind `Daub` (8) draws dried patches, damp patches, round lumps and pits. The top of the wall
     is darker, in the eave's shadow, and the doorway has a daubed jamb.
   - camp.py's `make()` keeps the huts' Mud, Thatch, Leafthatch and Earth shades. Elsewhere, cg_soft collapses each role
     to one colour, so painted bands on any other part would be lost the same way.
2. **A day you can watch (built).** Once you're a tribe, section 14 replaces this. Before that, free home-bound animals of the main home (no order given; outposts keep their own) follow
   the local clock (`SimKernel.LocalHour`, from the sun's angle; a day is 600 ticks):
   - **17:30 to 22:00 and 05:30 to 07:00:** they sit round the hearth (within 3.2 m, never inside 1.6 m) at 15% pace,
     so the idle rest poses show.
   - **22:00 to 05:30:** they sleep in their family's hut at 5% pace, out of the cold (`HUT_KEEP` 0.3 of the cold's cost).
     With no huts, they sleep at the hearth.
   - **08:30 to 16:00:** one in six stays by a work place (larder, workshop, rack, granary, grove) at 35% pace.

   On the way they turn harder and walk at least 60% of their top pace. The hungry (under 35% energy) go and eat instead,
   so in a lean world fewer come in. The sim's checks are in `VillageGoal` and `InHut`, both NoInlining (fast-math).
3. **Carrying (built).** An animal carrying food home (`SimKernel.carry`) shows it in its jaws: a haunch for meat eaters, a
   leaf bundle of fruit for the rest (`Carry_Meat`, `Carry_Fruit`; `EvoCreatures.carrying`, drawn through
   `EvoNests.DrawCarry`). Felled trees are stacked in a woodpile beside the hearth, on its first dry side. It grows with
   every tree you fell, and a second stack starts past six (`Woodpile`).
4. **Smoke and sound (built).** A lit hearth sends up a wisp of smoke, visible from up to 260 m (`EvoFire.Wisp`, the
   volcano plume shader at its quietest). The camp has its own live sound (`Audio/CampAmbience`, part of `EvoSoundscape`),
   placed left or right by where it is in the view. Each part fades with the camera's distance:
   - the hearth: a low roar, a hiss, crackles and pops that flare and settle;
   - stone knapping by day at the workshop: bouts of sharp strikes;
   - the tribe's murmur, by how many are near the hearth or home: voiced grunts in phrases.
5. **Lived-in clutter (planned).** Clutter that builds up where life happens: bones and shells by the larder, a worn ring
   round the hearth, skins and fish drying on the rack, tools by the workshop. Spawn it where the ground memory's
   traffic is high.
6. **Young at play (built, section 14).**
7. **Tribe identity (planned).** Your tribe's colour (or its torch colour) on the marker, the hut doors and painted
   stones, so your camp reads differently from a neighbour's at a glance.
8. **A centre (planned).** A ring of logs or stones round the hearth, or a totem the marker grows into.
9. **Gardens (planned).** Small fenced plots near home where the grove's plants grow in rows: the land worked, not only
   foraged.

**Testing**: EvoCampShots binds 14 kin round the home and logs families, huts, the census at noon, evening, night and early
morning (who is at the hearth or in a hut, distances and energy), and who is carrying. Stills: `village`, `b_hut`,
`b_woodpile`, `village_dawn`.

## 12. Crafting (partial: the table, its materials and the first tools built)

From the design note of 2026-12-23 and the decisions after it. Tools should feel discovered by a young species playing
with what it finds: no recipe menu, nothing cartoony. **Crafting is discovery only**: nobody makes tools in amounts.
Once the table turns something up, the tribe has it, and its people collect the tools at the workstations.

### Decisions (2026-12-24)

- **The tribe owns its knowledge** (`EvoPossession.craft`, an `EvoCraft`), unlike fire, which lives in animals (section
  4). It isn't lost when an animal dies.
- **Discover at the nest, collect at the workstations.** Neighbours get tools by **watching** (raids, meetings) and by a
  **slow chance** of finding them themselves (planned).
- **Wet and dry are for twigs**: a wet twig is bendy (the fishing rod and the bow, later), a dry one stiff (hammer and
  axe handles, later). Other uses come later.
- **A made material joins the rim only if a later recipe uses it**; otherwise it's a discovery only (the hollow log,
  until boats).
- **Materials must be thrown in first**: thrown *over* the nest, since throwing is hard to aim (`NestCatchR` 4.5 m).
- **A failure costs only time.**

### The table (built)

- **Getting in:** hold Q in the nest, then **Crafting** (the nest page's 2nd disc; it needs the tribe to have fire:
  `TribeFire`, anyone living who knows it). The camera closes in over the nest (0.7 s), then cuts to the table
  (`EvoReplayDirector.Craft`). Esc or the Leave button cuts back. Your animal stands still; the world runs on.
- **The scene** (`EvoCraftTable`): a round hut (radius 2 m) seen from over its middle, where you sit. The pen is the half
  of the floor in front of you, a half disc (`PenR` 2, front edge `PenFront` -0.85, corners rounded by `PenC` 0.34;
  craft.py `HUT_R`, `HUT_CY`, `PEN_C`). The camera stands over the room's middle, tipped down as far as it takes to fit
  the half disc to the screen (`Aim` searches the pitch). The floor is dark trodden earth, so the pieces stand out on it.
  Nothing marks the pen's front edge: the earth, the litter and the straw along the wall go on round under you, and
  the overlay sinks the bottom fifth of the screen into shadow, so it feels like a full round room seen half. The earth lies in worn and scuffed
  patches, ash by the torch, straw pressed into the foot of the wall; inside the pen only litter that lies flush
  (straw ends, chips, charcoal, grit), so nothing pokes up through a piece, and pebbles, a bone and twigs only in the
  strip along the wall. The hut's round wall (`Craft_Wall`, 1.75 m) goes all the way round: clay daub blackened by
  smoke toward the top, bare patches where the weave shows, posts and a wall plate, herbs, a gourd, a hide and a coil
  of cord hung on pegs. The doorway is behind you. The camera leaves a margin round the pen so the wall shows. A dim
  pool of daylight from the smoke hole (a spot, kept low: a brighter one washed the earth out); the torch is the
  main light, with a warm pool round it. Built 6 km above the world on layer 30 with its own camera and its own light
  (the world's sun, ambient, curve, burn and fog are swapped in only while that camera renders; the bounce is a neutral
  grey there, not the sky's teal, which gave stones a cyan rim). Models: `EvoCraft.glb` (object-gen
  `models/evo/craft.py`): the high-detail versions of the world's stones, logs and twigs; the world's models are their
  LOD and stay as they are (they're shared with the sim).
- **Feedback** (`EvoCraftFx`, camera-facing quads in one mesh, `Evolution/CraftFx` in Resources): each stroke throws
  bits by material (sparks and dark chips off stone, bark or wood chips, fibres, green chips and a splash off a wet
  twig) from where the two pieces meet, with dust; dust when things land, are binned or fitted; a poof when a piece
  appears; steam puffs off both ends of a twig in the flame, smoke when it dries, splashes and drips at the bowl;
  embers off the torch and motes in the daylight. A discovery throws amber motes and a glow over the tool, and a gold
  light flashes on the floor under it.
- **The rim:** each known material on its own point, a mat of broad leaves, spaced evenly round the arc of the pen
  (the front corners stay clear for the torch and the bowl). New finds join it at once. The middle is empty, for working.
- **Cords drag:** twine and rope are chains of points (verlet, links that don't stretch, a little stiffness, heavy
  floor friction): the held point follows the pointer, the rest trails behind it and is lifted near your hand. Taken
  from its mat, a cord comes up by one end.
- **Momentum:** a solid piece is held at the point you took it by. Held off its middle, it swings round that point
  to trail behind as it's dragged, as a cord does (a log turns slowly). Let go while moving, and it slides on with
  the speed and turn it had, slowing on the earth (a log hardly slides) and knocking back off the pen's edge
  (`Grab`, `DragTo`, `LetGo`, `Slide`).
- **Torch and water bowl** at the front left and right. Hold a twig in the bowl 0.8 s to wet it (it bows, darker), in
  the flame 1.2 s to dry it (paler, stiff). The flame is the game's own volume flame (`Evolution/Flame`) with a warm
  flickering light that flares while something dries in it. The water is `Evolution/CraftWater` (in Resources, so builds
  carry it), in the creature stage's water look (`EvoWaterStyle.hlsl`) and colours: the bowl's wood seen through the
  shallow edge, tinted turquoise and crossed by caustics, fading into lit deep teal in the middle; noise ripples
  drifting two ways that move the sun's and the torch's glints; a crisp wobbling foam rim against the wood; and rings
  that spread from anything dipped or dragged through it.
- **Its own post** (a Volume on layer 30): the world's bloom and grade without its depth of field.
- **Gestures:** drag from a point to take a piece (no amounts); **drag a piece across another to work it**; scroll
  turns the piece you hold; right click, or dropping a piece back on the rim or off the floor, puts it away. **Drop a
  part on another to fit it** (nothing marks where things go: finding that out is part of it; `ShowSnaps` turns a ring
  back on). A cord fits anywhere along a handle (binding a loose head, else tying on as a line or string), and a
  pebble anywhere on a rope. **Space or a double click tries** a put-together thing.
- **Overlay:** no title or lists, only a round exit button (a door and an arrow) in the corner, named on hover, the
  hint line, tooltips and what just happened.
- **The bin** (`Craft_Bin`, a low woven basket at the front between the torch and the bowl): drop anything in it to put
  it away (it swells while you hold something over it). A right click does the same.
- **Ties and bending:** a cord stays a loose chain when it's tied. Drop an end you're holding on a twig or plank, and it's
  knotted there, anywhere along it. Either end can be tied, the other one too, and picking up a knotted end unties it.
  Pull a cord tied by both ends past its slack and the handle bends toward the pull, along a circle's arc
  (`StepTies`, `BendLocal`), as far as the wood allows (`KMax`):
  - a soaked twig: a long way (it lies straight until pulled);
  - a plank: some;
  - a twig as found: hardly ("it creaks");
  - a dried one: not at all.

  Past that, the cord drags the whole thing along. A cord tied by one end just drags it. Let go, and it springs back
  with a twang. Rope tied by both ends at a wet twig's (or a plank's) two ends is a string: tried, it's drawn, and
  it's a bow. Twine tied by one end at a wet twig's tip is a fishing line. Twine as a string snaps. Rope tied by one
  end trails off with nothing to draw against. (`Craft_TwigBent` is no longer used.)
- **Standalone** (`EvoCraftGame`, scene `EvoCraftTable.unity`; Tools > Evolution > Craft Table Game): the table as its own
  game, with nothing of the creature sim in the scene. It loads only `EvoCraft.glb` (`EvoParts.Load("EvoCraft")`) and
  makes its own light when it isn't given the world's sun. Stone, pebbles, twig and log are always on the rim. What's
  found is kept between sessions (PlayerPrefs `EvoCraftGame.found`). Esc quits, and F5 forgets everything found. The
  batch check `EvoCraftGameSetup.Verify` opens the scene alone, boots it, and renders a still.
- **Throwing in** (`EvoPossession.CatchInNest`): a stick, pebble, stone or log thrown that comes to rest within 4.5 m of
  home's middle is taken in, and its material joins the table. Without fire it just lands, with a hint.

### What can be made (dependency graph)

Raw materials (thrown over the nest, or always on the rim standalone) on the left; tools on the right. Edges say what's
done: a stone or flake dragged across (`EvoCraft.Work`), the bowl or torch, or parts tied and fitted on a handle (`Try`).

```mermaid
graph LR
  classDef raw fill:#6b5843,stroke:#3d342e,color:#f3e9d2
  classDef made fill:#8a6f52,stroke:#3d342e,color:#f3e9d2
  classDef tool fill:#c9a24a,stroke:#5e4234,color:#2a1d12

  Stone[Stone]:::raw
  Pebble[Pebbles]:::raw
  Twig[Twig]:::raw
  Log[Log]:::raw

  Flake[Sharp flake]:::made
  Bark[Bark]:::made
  BareLog[Stripped log]:::made
  Plank[Plank]:::made
  FlatLog[Log, plank split off]:::made
  Dugout[Hollow log]:::made
  Twine[Twine]:::made
  WetTwig[Wet twig - bendy]:::made
  DryTwig[Dry twig - stiff]:::made
  Rope[Rope]:::made

  Stone -->|stone across stone| Flake
  Log -->|stone or flake across, 2| Bark
  Log -->|"(bark off)"| BareLog
  BareLog -->|flake across, 2| Plank
  BareLog -->|"(plank off)"| FlatLog
  FlatLog -->|flake across, 3| Dugout
  Bark -->|stone across, 2| Twine
  Twig -->|held in the bowl| WetTwig
  Twig -->|held in the flame| DryTwig
  WetTwig -->|stone across, 3| Rope

  Spear((Spear)):::tool
  Axe((Axe)):::tool
  Hammer((Hammer)):::tool
  Rod((Fishing rod)):::tool
  Bow((Bow)):::tool
  Sling((Sling)):::tool
  Boat[[boats - later]]

  DryTwig -->|handle| Spear
  Flake -->|at the tip| Spear
  Twine -.->|binds| Spear
  Rope -.->|binds| Spear

  DryTwig -->|handle| Axe
  Flake -->|at the side| Axe
  Twine -.->|binds| Axe
  Rope -.->|binds| Axe

  DryTwig -->|handle| Hammer
  Stone -->|at an end| Hammer
  Rope -.->|binds - twine snaps| Hammer

  WetTwig -->|handle| Rod
  Twine -->|one end tied at the tip| Rod

  WetTwig -->|stave| Bow
  Plank -->|stave| Bow
  Rope -->|both ends tied at the ends| Bow

  Rope -->|the loop| Sling
  Pebble -->|in the loop| Sling

  Dugout -.-> Boat
```

### Working (built: `EvoCraft.Work`)

A stone or a flake is the tool; the piece it's dragged across is worked. A pass counts once the tool has gone over the
piece and out again (or far enough along it). Each change takes a few passes; a wrong pairing shakes the piece and says
why, and isn't counted.

| Tool across | Passes | Result |
|---|---|---|
| stone across stone | 1 | a **sharp flake** splits off (the first discovery) |
| stone or flake across a log | 2 | the **bark** peels off (bark joins the rim); the log is bare |
| flake across a bare log | 2 | a **plank** splits off; the log has a flat face (a stone only bruises it) |
| flake across that log | 3 | it's hollowed: a **hollow log** (discovery only, for boats) |
| stone across bark | 2 | **twine** |
| stone across a wet twig | 3 | **rope** |
| stone across a plain or dry twig | 1 | it snaps (gone) |
| stone across a flake | 1 | it shatters (gone) |

Duds: a flake on a stone skids, nothing comes off a pebble, a pebble is too small to strike with, a flake shreds bark
and only shaves a twig.

### Snapping and trying (built: `EvoCraft.CanSnap`, `EvoCraft.Try`)

Parts snap at fixed points on a handle: a twig's **tip**, its **side** near the tip and its **butt**; a plank's ends; a
rope's loop. Twine or rope dropped on a loose head **binds** it; dropped on a bare twig's end it's a **line** (twine) or a
**string** (rope, end to end). Snapping alone holds nothing: whether it works only shows when it's **tried**. A put-
together thing is lifted, drawn back and thrust; it works (the tribe has the tool) or it fails with a reason, and its
pieces drop to the floor (a loose head flies off). The cord comes back as a piece. Nothing is lost but time.

| Tool | Put together | Sim hook (planned) |
|---|---|---|
| Spear | **dry** twig, flake at the tip, bound (twine or rope) | bite reach/strength; defenders |
| Axe | **dry** twig, flake at the side, bound | faster felling, woodpile |
| Hammer | **dry** twig, stone at an end, bound with **rope** | nuts, building speed |
| Fishing rod | **wet** twig, twine at an end (a line) | fish food near water |
| Bow | **wet** twig with a rope string, or a plank with a rope string | ranged kills |
| Sling | rope, a pebble in its loop | ranged defence |
| Torch | twig + fire | already in the game |

Failures, each with its cause: a loose head flies off ("nothing holds it on"); twine on a hammer snaps under the stone;
a green (wet) handle bends and the head twists off; an untreated (plain) handle splits at the binding ("it needed drying
hard first"); a dry or plain twig snaps as a bow or a rod; a twine bowstring snaps. Second-tier things and culture items
(instruments) come later. Once found, a tool is the tribe's; its people will take it from the workstation.

### Next

1. Each tool's sim hook, and the workstation it's collected from.
2. Neighbours: a tribe tool set (a mind input), learned by watching or by slow chance.
3. Your tribe's people throwing materials into the nest on their own.

**Testing**: `EvoCraftShots` (batch, with graphics; harness 4: copy `Runtime/Tribal`, `Runtime/Audio` and the glb by
hand) opens the table on the tribe kit, shoots it empty, works every rule above as drags would, logs what each step
said and shoots the result (`craft_start`, `craft_worked`); then puts every tool together and tries it
(`craft_rigs`, `craft_tools`), tries each failure (`craft_failed`), and shoots the fire and the water close
(`craft_fire`, `craft_water`, with test ripples). F9 and F10 give every material (the whole rim); the tools are still left to find.

## 13. Editing the village (built)

One view from above for everything about the layout (`EvoPossession.Town` does the edits, `EvoReplayDirector.Town` is the
camera, pointer, marks and panel). Open it from the nest's **Edit village**, or by picking the pen or windbreak to build.
The sim keeps running. Your land stays in colour and the world outside it turns to toned-down paper (`EvoPaper.land`,
`TownPaperAmount`), spreading out from the home. Daylight is on whatever the hour; the sun button or L shows the real hour.

| Tool | |
|---|---|
| 1 Move | drag anything to move it; click it, then drag its handle (or R / Shift+R, or the panel's buttons) to turn it |
| 2 Paths | click points, then Finish path; laid paths' points can be dragged too |
| 3 Torches | click to stand one in the picked colour, drag to move, right-click to take away |
| 4 Pen, 5 Windbreak | click to set posts, drag them, right-click to take one out; one built in one piece becomes posts |
| 6 Trees | click to pick, then Fell. Only trees on your own land; picks are kept when you change tool, and Done drops them |

- **What moves**: hearth, larder, every camp building, huts, midden, woodpile, torches, outposts. The nest only turns; torches only move.
- **Facing**: what you haven't turned keeps facing home as it moves. What you have keeps its heading. "Face home"
  undoes that ("Reset" for the midden and woodpile, which also go back to their spot).
- **Where it can go** (`TownWhyNot`): within its reach of home, not in water (the weir must be in it), not touching
  anything else. The mark turns red and says why; letting go there puts it back. A path can't be laid through a building.
- **Style** (`CampStyle`, `CampCulture.Styled`): with nothing picked the panel sets the whole village's: Native (what the
  land and its people give, section 10), or Grass, Reed, Leaf, Hide, Bark, Stone, Mud. A picked building can be given its
  own, and keeps it when the village's changes ("Same as village" gives it up). The panel has one Style row; it opens
  the choice in a popup beside the panel (`TownStylePop`). Looks only: nothing in the sim.
- **Colour** (`tribeColour`): the territory border and the paint on the buildings, and a dyed band round every hut's roof. The first is your kind's own. The
  animals keep their own colour, which is a gene and how kin know each other.
- **Undo / redo**: every edit, 60 steps, for as long as the view is open (`TownState` snapshots). Felling can't be undone.
- **Sim**: written when the thing is put down. Food in the larder, rack, weir or granary moves with it.
- The hearth's reach went from 10 m to 14 m (`HearthRange`), so there's room to move it.
- Check and stills: `EvoCampShots.Run -evoReview 1 -evoOnly town` (`Editor/EvoTownShots.cs`), "[TW]" lines in the log.

## 14. Villagers (built)

People in a village don't run their brains. Each has a job and a day, for your village and the neighbours' alike. An animal
outside a village, and everything before the tribal stage, is untouched: `PhaseA` and `PhaseB` hand villagers to
`VillagerA` / `VillagerB` on their first line (`SimKernel.Village.cs`), and `VillageOf` is -1 for everyone else.

**What is simplified, and what stays real.** Hunger, feeding, nesting, thirst, cold and poison are not simulated for a
villager. Plants, seasons, stores, wounds, old age and inherited bodies are: pace, bite and armour are the body's own.

- **Jobs** (`JobOf`): by a villager's own die against the village's shares: forager, guard, crafter, and the rest keep house. Under
  `CHILD` (700 ticks) it's a child and plays. The less food in store, the more forage; with over 1.5 days in hand, more
  stay in town.
- **The day** (`VillagerPick`): dawn and evening at the fire, night in the huts (half the guards stay out), work by day. A
  villager picks a place, walks there, does its thing for a while, and picks the next.
- **Foraging:** to one of up to 8 real plants 9 to 42 m out (`Patches`, chosen again every 300 ticks), 22 ticks of picking, then
  home with up to 6 food, less in the lean season and where little is left. Meat eaters hunt on open ground (no prey is
  killed). `V_YIELD` is what a trip brings.
- **The pantry** (`EvoTribes.Live`): every 10 ticks the village eats from the stores by its larder, 3 a day each, a child half. How
  well it eats moves `V_FED` (0..1) over 1.5 days. That sets everyone's strength and how fast wounds heal.
- **Births:** up to 7e-4 a tick for each grown villager, less when hungry (none under `V_FED` 0.4) or short of room. Two real parents,
  never close family, so bodies still evolve.
- **Hunger:** at `V_FED` 0 someone leaves for the wild every 300 ticks. Nobody starves.
- **Danger** (`Danger`): raiders, or a hunter after one of them, within 24 m of home. Guards go for it. Children within 18 m
  of it run to the huts; the rest carry on, unless raiders come within 8 m or a hunter within 3.5 m.
- **Wild animals:** a wild hunter's bite does `WILD_BITE` 0.35 of its harm to a villager, `WILD_HOME` 0.1 within 20 m of home or in a war
  party (packs used to wipe villages out). Outsiders can't eat from a village's larder (`VillageStore`); raiders and players can.
- **War:** a raid is up to 9 of the grown and fit (`V_PARTY`). They gather at the fire for 250 ticks, march to the rival's
  larder, take a load each and carry it home. The guards go for them; everyone else fights what's within 2.5 m, or 4 m once bitten, and
  sleepers only wake for a bite (so a night raid meets fewer). Raiders push past to the food (1.2 m) unless they're bitten. One beaten down to a quarter of its
  strength is nearly always let go (`WAR_SPARED`, `WAR_FINISH`), and always once it stops fighting. A raid ends with enough loot, too many lost, or time; then
  5000 ticks of rest. The urge to raid grows with each year of peace (`TensionYear`).
- **What you see** (`EvoCreatures.JobIdle`): `jobs` gives the pose for the work: at the bench (`IdWork`), play bows and bouncing (`IdPlay`),
  watching, resting, nose down at the larder. Neighbours' camps have a fire of their own (`EvoTribes.CampFire`).

A neighbour's places come from the same functions that draw its camp (`CampRing`, `CampSpot`, `CampMask`), so its people stand
where its things are. All village state is in `tribeHome` after the homes (`VT_AT` per village, `VA_AT` per animal), because
the kernel is close to the size Mono can pass by value.

- **Your raids** (`EvoTribes.Raid`): the same war, from your side. Up to 9 gather at your fire for 250 ticks, or until you set off, then
  march. Walk with them (within 35 m, more than 20 m from home) and they keep with you up to 14 m from the larder; else they go by themselves.
  It ends on enough loot, too many lost (old age doesn't count), time (900 ticks after the first food taken), or another order. At least 3 must be fit.
- **What it costs:** the raided tribe holds a grudge for a year (`grudgeAt`, `Grudge`): you count as its rival within `GrudgeR` 450 m, it
  wants to raid more, and rests a third as long first. Raiding you settles it. Biting one of its people, raid or not, sets
  its guards on you for `V_ANGER` 600 ticks. Once you're beaten (a quarter of your strength) they let you go unless you keep biting.

**Testing:** `EvoVillageShots -evoOnly raid` for your raids, `stay` for 20 days left alone, `pantry` for who eats from the larder; `TribeLab` (section 8) for whether tribes last; `EvoVillageShots` for a day in your village, a raid on it, and stills.

## 15. Shaping a hut (built)

A family hut can be put together from basic shapes, in whatever style it's built in. In the village editor pick a hut and
press Shape: the camera goes down to it. Looks only: a shaped hut houses its family as any other.

- **Shapes** (`HutDesign`): box, cylinder, posts (flat: they can carry others); dome, cone, pyramid, gable, vault, slope
  (roofs). Each has width, length, height, turn, and what applies of taper, curve, corners, eaves; a door and its side, up to
  4 windows, wall or roof covering.
- **Two levels at most** (`HutDesign.Levels`; a roof isn't a level), 4.4 m tall, 12 shapes, inside a 2.05 m circle so huts
  keep their spacing. `Fix()` holds every number to these, for edits, saves and what comes over the network alike.
- **Adding is done on the building.** A shape pressed in the panel is in hand: it stands in the world under the pointer, on
  a flat top or the ground, until it's clicked (or let go) in place. Or a + on the building opens a ring of the shapes that
  fit there. Handles on the picked shape pull its width, length, height, turn and door; the sliders do the same.
- **Bases**: empty, the tribe's own huts as shapes (`HutDesign.Like`, `Base`), a few of two levels, and those you've saved
  (`HutDesignStore`, buildings.json; kept between games).
- **Details of its own** (`CampHut.Life`), worked out from how the shapes stand to each other, with every change and while one
  is dragged: a rail round a flat top a door opens onto; a line of skins and colours between two that stand near; creepers
  up tall blank walls; pots where two make a corner; struts under what hangs out; stepping stones from door to door. Each has
  its own seed, so moving one shape doesn't stir the rest. Nothing to switch on: move a shape and they follow.
- **Style** is the village's or the hut's own (section 13): `CampHut.Build(HutDesign, ...)` covers every face as that people
  would. The detailed mesh is made on another thread (`CampHut.Making`); the plain one stands in till then and while dragging.
- **On the ground**: the pad under a shaped hut is level as far out as the hut reaches (`HutPad`); the checks measure every
  building's and tree trunk's foot against the ground under it (`Footings`, log lines `[FT]`).
- Undo here goes back to where the shaping began; the whole of it is in the village's undo too. Reset gives the hut back to
  its people. In a shared game designs go with the huts' layout (`EvoNet.Protocol` 3).
- A design in use is never changed, only replaced by a changed copy: undo and the meshes go by reference.
- Check and stills: section 13's, or the shaping alone with `-townOnly shape`; the shapes in every style:
  `EvoHutShots -hutOnly blocks` (what they gather alone: `-hutOnly life`).

## 16. What a village grows of itself (built)

`EvoNests.Links`, from where things stand and where the paths run. Looks only: the sim knows none of it (a gate a path opens
is not a way through for animals; the pen's own gate is as before).

- **Between huts:** a line from hut to hut (up to 6 m, two a hut, none across a doorway or through a building) hung with
  strips, skins or lit gourds; a log seat and pots between two doors that are near each other.
- **Along paths:** steps where one climbs (stones, or poles, by what the walls are), a bridge from bank to bank (up to 14 m).
- **Where your own path meets a wall:** a gate in the pen's fence, an open arch in the windbreak (`CampGear.Gate`: tall posts and
  a beam, or crossed tusks for a people that builds with bone). The village's own paths never open one.
- **Paths:** one of yours that ends within 3.5 m of a door goes on to it and takes the place of the way there. Yours are laid
  first; the rest share what's left of the 96 pieces, in longer pieces when it's tight.
- Two meshes (huts', paths'), made again only when something they came from has moved; the paths' waits till it's put down.
- Check: `-townOnly links` (`EvoTownShots.Links`), gates of each people: `-hutOnly gates`.

## 17. Out on the water (stages 1 to 3 built: placement, looks, people living there, fishing)

`EvoNests.Water` draws it; to the sim it's water still, but for the ways its people walk (below).

- **Huts** may be set down in water, up to 26 m from the nest (17.5 on land). Each gets a deck: stilts, or where all of it is over
  1.5 m deep (`raftFrom`) a log raft. The deck's height follows the water's (in 5 cm steps). No ground is levelled under one
  (`Afloat`, settled before the pads: a pad would fill the water in).
- **Paths** run over water as walkways; to a hut out there from the nearest hut that's nearer home; down to the bank where a deck
  reaches over it. One of your own that ends in the water is a jetty with a boat. Bank to bank stays a bridge (section 16).
- **Torches** stand on a pile in up to 1.4 m, or on a deck. The nest, hearth, stores, pen and the rest stay on land.
- **Animals** on a deck stand on it (`OnDecks`); one gets on from land or another deck, never up through the boards.
- **Boards** (`Plank`): split timber, flat on top, no two alike, worn pale where they walk; cut wider at the outer end round a bend.
- **People** sleep in huts out there and walk to and fro on the boards. `EvoNests.Ways` makes a tree of points from the decks and
  walkways as drawn (inside a hut, its door, round its wall, along the boards, to the bank; the shortest way home, wading counted
  x8). `EvoTribes.WaysToSim` puts it at the end of `tribeHome`, and `SimKernel.WayAim` takes a villager along it. Not in a fight: then
  it's straight at them. No ways, no change: a world without huts on water is byte for byte as before. Only your own village.
- Your own animal stands on the boards but moves at its swimming pace there.
- **Fishing** (`SimKernel.Fish`, `EvoTribes.Fish`, `EvoNests.Fish`): some foragers fish instead, so it's never extra hands. Each has
  a place of its own: off a deck (not behind its net, drying line or canoe), two off a jetty's end, one to a canoe (up to 16 places).
  A canoe's line out is a branch of the ways, over open water at least 0.25 m deep; the canoe is drawn under whoever is on it.
  - A catch: 7 off the boards in 50 ticks, 11 from a canoe in 80, x `pays` = min(1, 1.25 x stock) x (0.75 to 1 by season). Kept as meat.
  - The stock: 0.16 food per m2 of water within 26 m of the places; comes back 0.6 a day x stock x (1 - stock). So at best about
    25 food a day from a 1000 m2 lake: 8 grown people's.
  - Who: 45% of the foragers, more as fishing pays better than foraging and fewer as it pays worse (15 to 75%), fewer again as the
    stock falls below 0.7, none from 0.25 until it's back at 0.45 ("fish scarce" on the tribe bar).
  - Measured over a year (20 days, one planet, two starts; a village at its cap of 22 plus elders). Good land: about the same with
    or without (fed 1.00 and 0.98 on average with, 0.91 and 0.98 without; as many people). Lean land (a forager's trip held at
    0.22): 28 and 22 people at the end with fishing, 0 and 3 without; still hungry (fed 0.66 and 0.56). A day's work: 15 to 18 food
    foraging good land, about 12 fishing, about 5 foraging lean land.
  - `-townOnly fish` runs that year (`-fishOff 1` without fishing, `-fishLean 1` on lean land, `-fishShift 700` another start).
- Next: 4 other tribes.
- Check: `-townOnly water` (`EvoTownShots.Water`).

## Files

| File | What |
|---|---|
| `Runtime/Tribal/EvoTribes.cs` | tribes, the Mind, census, decisions, splits, deaths, founding; your tribe's orders and knowledge; `Season` |
| `Runtime/EvoPossession.Tribe.cs` | the trigger, hold-V orders, knowledge/meet/lean-season steps, F10 tribe kit |
| `Runtime/EvoPossession.Build.cs` | hold-Q build menu: nest, hearth, larder and the camp (unlocks, placement, `BuildCamp`) |
| `Runtime/EvoPossession.Town.cs`, `Runtime/EvoReplayDirector.Town.cs` | editing the village: the edits and undo; the view, marks and panel (section 13) |
| `Runtime/EvoNests.Ways.cs`, `Runtime/Sim/SimKernel.Ways.cs` | the ways over the water, and villagers walking them (section 17) |
| `Runtime/EvoNests.Water.cs` | decks, rafts, walkways and jetties, who stands on them (section 17) |
| `Runtime/EvoNests.Links.cs` | what a village grows between its buildings and along its paths (section 16) |
| `Runtime/HutDesign.cs`, `CampHut.Blocks.cs`, `CampHut.Life.cs`, `EvoNests.Built.cs` | huts of basic shapes: the design and its limits, the mesh, the details it gathers, drawing them (section 15) |
| `Runtime/EvoPossession.Design.cs`, `Runtime/EvoReplayDirector.Design.cs` | shaping one: the edits and undo; the view, handles, ring and panel (section 15) |
| `Editor/EvoTownShots.cs` | drives the village editor as a player would: checks and stills |
| `Runtime/EvoNests.Camp.cs` | drawing the camp: your buildings, the larder, the midden, neighbours' camps and huts |
| `Runtime/EvoReplayDirector.Culture.cs` | what each people builds with, read from where it lives and what it eats |
| `Runtime/CampCulture.cs`, `CampHut.cs`, `CampGear*.cs`, `CampKit.cs`, `EvoCampTex.cs` | the building rules and hut sliders, the hut and gear generators, their mesh kit, their textures (section 10) |
| `Editor/EvoHutShots.cs` | stills of the generated huts and gear, and each slider swept |
| `Runtime/EvoReplayDirector.Camp.cs` | camp state to EvoNests, rack/weir fill, midden growth, pads, cover, sim clearings |
| `Editor/EvoCampShots.cs` | batch stills of the camp plus the sim-side check |
| `Runtime/EvoReplayDirector.Tribe.cs` | title moment, tribe + season bar, neighbour cards, camps |
| `Runtime/EvoGameHud.cs` | `Radial` (shared by the build menu and the orders wheel) |
| `Runtime/Sim/SimKernel.cs` | `tribeOf / tribeMode / tribeHome / tribeStolen`, `homeOrder`, larder; who is at war with whom |
| `Runtime/Sim/SimKernel.Village.cs` | villagers: jobs, the day, walking, carrying, births, blows (section 14) |
| `Runtime/Tribal/EvoTribes.Village.cs` | villages: places, pantry, births, hunger, job shares, patches, danger, orders (section 14) |
| `Runtime/Tribal/EvoTribes.Raid.cs` | your own raids: party, leading, how they end |
| `Editor/EvoVillageShots.cs` | a day in the village, a raid on it: checks and stills |
| `Editor/TribeLab.cs` | the headless check |
| `Runtime/EvoPossession.Village.cs` | family huts (placement, families), the hearth and huts to the sim (section 11) |
| `Runtime/Tribal/EvoCraft.cs` | the tribe's craft knowledge, the materials, the rim rule and the working rules (section 12) |
| `Runtime/EvoCraftTable.cs` | the craft table: its scene, camera, light and post, the rim, dragging, working, wet and dry, snapping, trying |
| `Resources/EvoCraftWater.shader` | the bowl's water (Evolution/CraftWater) |
| `Runtime/EvoCraftFx.cs`, `Resources/EvoCraftFx.shader` | the table's effects: dust, chips, sparks, steam, smoke, splashes, embers, discovery motes (Evolution/CraftFx) |
| `Runtime/EvoPossession.Craft.cs` | entering the table, the tribe's fire, things thrown over the nest |
| `Runtime/EvoReplayDirector.Craft.cs` | the zoom into the nest, the cut to the table and back, its overlay |
| `Editor/EvoCraftShots.cs` | batch stills of the table and a check of every working rule |
| `Runtime/EvoCraftGame.cs`, `EvoCraftTable.unity` | the craft table as a standalone game (no sim), progress saved |
| `Editor/EvoCraftGameSetup.cs` | makes the standalone scene; `Verify`, the batch check that it runs alone |
| `Runtime/Audio/CampAmbience.cs` | the camp's live sound: hearth, knapping, murmur |
| `StreamingAssets/EvolutionReplay/Icons/build_*.svg, order_*.svg` | menu icons (one colour on a white disc, like the HUD's) |
