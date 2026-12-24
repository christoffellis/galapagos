# The tribal stage

Part of the [Evolution Replay docs](README.md). Sections: 1 transition · 2 neighbouring tribes (the evolved minds) · 3 orders · 4 knowledge · 5 lean season · 6 quests · 7 controls · 8 testing · 9 roadmap · files.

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
(`SimKernel.tribeOf`, `tribeMode`, `tribeHome`, `tribeGoal`). A **Mind** decides what they do as a group.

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

### What the sim does with each mode (`SimKernel`)

| Mode | Members are pulled to | Leash | Also |
|---|---|---|---|
| Forage | home + 25 m in the mind's direction | 24 m | |
| Store | home | 16 m | fed members hoard at least 0.6 of each fruit bite (whatever their hoard gene says) |
| Guard | home | 9 m | |
| Raid | the rival's larder (or home) | 3 m | at the goal they take food from another kind's stores (`RAID_TAKE`) and carry it home; a half-full load turns them back |
| Migrate | a dry spot 70 m away, in the mind's direction | 4 m | when half have arrived (or after `MigrateGiveUp` ticks) the home moves there |

Always on for every mode:

- Loads go to the tribe's home.
- Members nest within 15 m of home.
- Young are born into their parent's tribe.
- Unattached kin within 15 m of home join, up to `MaxPop` (40).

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

Hold **V** for the orders wheel. Point and let go of V, click, or press 1-4.

| Order | Your home-bound kind... (`SimKernel.homeOrder`) |
|---|---|
| Free | drift back within 12 m of home as before (the default) |
| Follow me | come with you, within 5 m, at speed |
| Gather here | gather within 4 m of where you stood when you gave it |
| Guard home | stay within 6 m of home |

The orders steer the group. Individuals still eat, flee and breed through their own evolved brains, so there's no
unit micromanagement.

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
2. **Fights between tribes.** Raids take food, but defenders don't yet defend on purpose. Add an aggression switch
   (bite strangers near home while guarding) and losses on both sides.
3. **More knowledge.** Larder craft, drying racks, digging. Each is learned by watching and can be lost, for you and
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

The practical structures a tribe needs, each tied to a food way or a system. Models come from object-gen
(`models/evo/camp.py` -> `Resources/EvoModels/EvoCamp.glb`, 19 parts with `_Far` versions), made by a builder agent and
reviewed by a critic agent over 3 rounds (brief and reviews in `_claude_scratch/camp`). The hut is designed already
(`models/evo/hut.py`, not ported).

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

**Walls** (pen and windbreak; `EvoPossession.Walls`, `EvoReplayDirector.Walls`). Picking either from the Q menu opens
the wall view:
- The camera looks straight down over the home. WASD pans, the wheel zooms, Q / E turn it, and the animal stands still.
- A left click sets a post. A preview post and stretch follow the pointer, drawn exactly as they will stand.
- Undo: right click or Backspace. Cancel: Esc. Build: Enter, or the Undo / Cancel / Complete buttons at the bottom.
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

**Editing** (the plan view, any mode):
- Every point you set is a ring-shaped node: the draft's, and in the path view your laid paths' too.
- Drag a node to move it. If the new spot is out of reach or in water, it springs back.
- Right-click a node to remove it. A plain click on a pen's first post still closes the pen.
- Opening the view again loads what's built: the pen or windbreak from the Q menu, your torches from the nest's
  "Place torches". Complete puts it back as it now stands, and laid paths can be edited from "Lay paths".

**At the nest** (within `NestAt` 3 m of home's middle). A small card shows what you're eating and how big your tribe is.
Holding Q there opens the radial menu on the nest's page (`EvoPossession.NestPage`):
1. **Lay paths**: the plan view (as for walls). Click points; Complete wears a path through them, smoothed into a
   Catmull-Rom curve, half width 0.7 m (`customPaths`, drawn by `CampPaths`). Up to 40 m from home and 90 m long. The
   path shows on the ground as you lay it.
2. **Fell trees**: the plan view (`PlanTrees`). Click a tree or bush within 40 m of home to pick it. It's found on
   screen (`EvoReplayDirector.Walls.TreeUnder`): the plant whose foot-to-crown line is nearest the pointer, with trees
   preferred over the bushes around them; a coral ring marks
   it, and a second click lets it be. Complete fells the picked ones (their sim plant slots go fallow; `felled` stays a
   sim clearing, so nothing grows back) and clears logs, branches and twigs from the ground cover within
   16 + 3 x stage m of home.
3. **Place torches** (needs fire): the plan view. Each click places a torch, unlit until Complete. The torch rules apply
   (35 m, spacing, at most 12).
4. **Build**: the usual groups. Back from the groups returns to the nest's page.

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
2. **A day you can watch (built).** Free tribe members of the main home (no order given; outposts keep their own) follow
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
6. **Young at play (planned).** Juveniles chase each other in the yard and follow adults (an `EvoCreatures.Idle` behaviour).
7. **Tribe identity (planned).** Your tribe's colour (or its torch colour) on the marker, the hut doors and painted
   stones, so your camp reads differently from a neighbour's at a glance.
8. **A centre (planned).** A ring of logs or stones round the hearth, or a totem the marker grows into.
9. **Gardens (planned).** Small fenced plots near home where the grove's plants grow in rows: the land worked, not only
   foraged.

**Testing**: EvoCampShots binds 14 kin round the home and logs families, huts, the census at noon, evening, night and early
morning (who is at the hearth or in a hut, distances and energy), and who is carrying. Stills: `village`, `b_hut`,
`b_woodpile`, `village_dawn`.

## Files

| File | What |
|---|---|
| `Runtime/Tribal/EvoTribes.cs` | tribes, the Mind, census, decisions, splits, deaths, founding; your tribe's orders and knowledge; `Season` |
| `Runtime/EvoPossession.Tribe.cs` | the trigger, hold-V orders, knowledge/meet/lean-season steps, F10 tribe kit |
| `Runtime/EvoPossession.Build.cs` | hold-Q build menu: nest, hearth, larder and the camp (unlocks, placement, `BuildCamp`) |
| `Runtime/EvoNests.Camp.cs` | drawing the camp from `EvoCamp.glb`: your buildings, the larder, the midden, neighbours' camps |
| `Runtime/EvoReplayDirector.Camp.cs` | camp state to EvoNests, rack/weir fill, midden growth, pads, cover, sim clearings |
| `Editor/EvoCampShots.cs` | batch stills of the camp plus the sim-side check |
| `Runtime/EvoReplayDirector.Tribe.cs` | title moment, tribe + season bar, neighbour cards, camps |
| `Runtime/EvoGameHud.cs` | `Radial` (shared by the build menu and the orders wheel) |
| `Runtime/Sim/SimKernel.cs` | `tribeOf / tribeMode / tribeHome / tribeGoal / tribeStolen`, `homeOrder`, larder; steering, raids, hoarding, nesting |
| `Editor/TribeLab.cs` | the headless check |
| `Runtime/EvoPossession.Village.cs` | family huts (placement, families), the hearth and huts to the sim (section 11) |
| `Runtime/Audio/CampAmbience.cs` | the camp's live sound: hearth, knapping, murmur |
| `StreamingAssets/EvolutionReplay/Icons/build_*.svg, order_*.svg` | menu icons (one colour on a white disc, like the HUD's) |
