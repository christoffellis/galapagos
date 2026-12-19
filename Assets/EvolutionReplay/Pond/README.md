# Tide pool (Pond)

The water first step of the creature sim. Small creatures swim in a shallow 3D tide pool, eat leaves off
L-system plants or eat meat, fight, and pay nutrient upkeep for their body parts. They breed sexually, and a
genetic distance cap lets species split. It is meant to feel like Spore's cell stage, made more realistic, and
it draws in the land sim's style (same mesher, same CG skin, same lighting, same water).

## Run it
- **Scene:** Tools > Evolution Replay > **Create Pond Scene** writes `Pond/Pond.unity`. Press Play.
- **Founder screen:**
  - pool size (the counts scale with area);
  - plants and the mix of the 4 kinds;
  - chalk seeps;
  - founders and their diet slider (0 plants .. 1 meat), plus a hunter share;
  - starting size, tail, fins, eyes and spikes;
  - seed.
- **Controls:**

  | Action | Input |
  |---|---|
  | Orbit | right-drag, or Alt + left-drag |
  | Pan | middle-drag or WASD |
  | Turn | Q / E |
  | Zoom | wheel |
  | Pause | Space |
  | Speed (1–16x) | + / − |
  | Follow and inspect a creature | click it |
  | Follow a random creature | F |
  | Stop following | Esc |
- **Inspector:**
  - genes;
  - energy, health and the 3 nutrient stores;
  - how well each part still works;
  - the brain live (inputs → 12 hidden → outputs; teal positive, coral negative).
- **Batch stills:** `-executeMethod EvolutionReplay.Pond.Editor.PondSetup.Shots -pondOut <dir> [-pondAfter 6000]`
  writes day, crowd, close, plant and night shots. Run it with graphics (no `-nographics`). Use a harness copy
  while the editor is open.
- **Config:** every `PondConfig` field can be overridden with `-pond<Field> <value>`, here and in the harness.

## Survival game
"Play: escape the pool" on the start screen, or `-pondPlay`. You are a tadpole in the real sim: the same body,
metabolism, nutrients and bites as every creature, but your input replaces its brain (`PondGame`).

- **The pool:** `PondConfig.Survival()` (or `-pondSurvival 1` in the harness and stills):
  - 4×4 m with a bowl floor;
  - a 3-minute tide (`tidePeriod`, `tideLow`) that shrinks the pool into sub-pools at low water;
  - a sand bank on the +x side (`bankWidth`, `bankCrest`) up to the sea;
  - no resident hunters.

  Plants grow to high water and fold over under the surface as the tide drops (`PondLSystems.Tide`); leaves left
  above the water wilt. A creature the tide leaves on the sand flops downhill and dries out
  after `strandTicks` (death cause Stranded).
- **Controls:**

  | Action | Input |
  |---|---|
  | Aim | mouse (the chase camera rides behind you) |
  | Swim / stop | W / S |
  | Up / down | Space / Ctrl |
  | Bite | hold the left button |
  | Burst (needs fins) | Shift |
  | Body studio (spend DNA) | K |
  | Camera zoom | wheel |
  | Your body's numbers | Tab |
  | Pause | Esc |

- **DNA:** earned by eating, from the energy actually taken in (`dnaLeaf`, `dnaMeat`, `dnaEgg`), plus a kill bonus by
  the prey's mass.
- **Shaping (K, free):** in the studio you work on the body itself (`PondDirector.StudioHands`), the land den's
  way. Hollow bones mark the spine (7 nodes, snout to tail tip) and rings mark the parts. Drag shapes, for free: a
  vertebra bends the spine (neighbours follow), eyes and fins slide, the spike row slides along the back. The wheel
  sets how much, for DNA: on a part its level, on the tail-tip vertebra the tail, on the body between the bones its
  size, and on other vertebrae the girth there (free). Ctrl+Z undoes. The design is `PondShape` (`PondGame.shape`,
  looks only, kept across deaths); `PondBody.Build` warps the body along it and reports the handles (`Anchor`).
- **Upgrades (K):** the pool pauses and turns to paper (`EvoPaper`) round you; the card buys levels of
  `PondGame.Traits` (tail, fins, eyes, spikes, armor, size: levels 0-5, prices 15/30/50/80/120; jaw: a paid slider
  from grazer to hunter). Selling gives back half, or all of what you bought in the same visit. Every level keeps its
  real upkeep in `PondSim.Live`. Closed while you're being bitten or stranded.
- **Armor and the burst** are for everyone: `Armor` is gene 9 (damage taken x (1 - `armorBlock` x armor), calcium
  upkeep, slower), and every finned creature bursts away when bitten (`startle`; the player bursts with Shift).
- **Death:** you hatch again as a fresh tadpole in the deepest water. You keep your banked DNA and lose your upgrades. You never die of old
  age, and you are no species (the species analysis leaves you out; your body is drawn on its own).
- **Harness:** `sh run.sh play <ticks> -pondSurvival 1` runs a scripted player (it steers at the nearest food,
  bursts when bitten and buys upgrades in a fixed order).
- **Stills:**
  - `PondSetup.Shots -pondSet play -pondDayTicks 100000 -pondAfter 0` shoots the chase view;
  - `-pondSet tide -pondSurvival 1` shoots high and low water;
  - `-pondSet studio` shoots the K studio as levels are bought (the card itself is OnGUI: not in stills).
  - `-pondSet escape -pondSurvival 1 -pondDayTicks 100000` shoots high water (plankton, visitors), the studio with the
    escape traits, and the walk up the bank to the sea.
- **High water** (`PondSim.Tide.cs`):
  - **Plankton** blooms near the bank above 75% of high water (`plankton`, `planktonMax`, `planktonLife`). Any gut
    can eat it (the better of plant and meat gain), and it carries a little retinol and calcium. It drifts and dries
    to nothing if stranded. It's drawn as twinkling green specks.
  - **Sea visitors** come in over the bank just before each high water: `immigrants` + tide/2 big, armoured hunters,
    up to `immigrantsMax`, getting tougher by `immigrantRamp` each tide, with their own marker lineage
    (`SeaMarker`, `FromSea`). They are `Creature.visitor`: they never breed in the pool (`Ready`), and they all go
    back out on the ebb (5/12 into the cycle, no carcass).
  - Why they're sterile: when they could breed, even one a tide settled, boomed and ate the pool out in every seed
    (pop 3–11 by 36k ticks). As visitors, the pool holds 470–660 with a dangerous half-tide window.
- **The escape** (player only: `PondGame` traits Legs, Thick skin and Lungs):
  - They're locked until 2, 3 and 3 tides survived; prices are 25/40/65/100/140.
  - Out of the water, the player walks (`PondSim.Walk`, `landFlop` + `landLegs` x legs, slower uphill; without legs
    it hops, almost nowhere).
  - **Breath** lasts `airTime` x (1 + `lungTime` x lungs) seconds.
  - **Moisture** drains with the sun, at half rate on wet sand (`wetSand`, `wetTicks`), and thick skin multiplies
    its time by (1 + `skinTime`).
  - When either meter is empty, health drains fast (`exposeHurt`). Both meters refill in water.
  - The player can now swim up onto any shore; it's no longer bumped off it like the AI.
  - Reaching x = width (the crest; the open sea is drawn past it) wins.
- **The HUD:**
  - the breath and moisture bars;
  - tides survived and sea creatures in the tide card;
  - an "unlocked" toast;
  - a sea marker with the distance, once the escape matters;
  - the win screen (time, tides, DNA, kills, deaths, with "Play again" and "Watch the pool").
- **Tuning** (harness bot, ESC = the sum of escape levels before it tries, crossing near high water; MID=1 crosses at
  mid tide instead):

  | Escape levels | Result |
  |---|---|
  | none | never wins |
  | 5 of 15 | a coin flip that ends on empty meters |
  | 10 | crosses with 30–45% breath left |
  | 15 at high water | about 55–68% left |
  | 15 at mid tide | about 50% left |

  - The bot wins in 12–18 min when it doesn't die; deaths reset upgrades, and some seeds it never maxes.

## Sexes, colour and display
- **Sexes:** every creature is born male or female (`Creature.male`), and a pair is one of each.
- **Gradient gene** (`PondGenome.Grad`): the tail's hue is the head's turned by (grad − 0.5), so 0 or 1 means the
  head and tail are complementary.
- **Showy gene** (`PondGenome.Showy`): betta-like veil fins, meaning a deep tail fold, a long trailing lobe, a sail on
  the back and an anal veil, all in the tail colour.
- **Dimorphism:** males show both genes in full. Females wear a quarter of the gradient and plain fins.
  `PondCreatures` builds one body per species and sex.
- **Female choice** (`PondGenome.Appeal` = half colour contrast, half showiness):
  - a female steers to the most striking signalling male, preferring appeal over distance;
  - in reach, she picks the best male and accepts him with 1 − `mateChoice` × (1 − appeal);
  - a turned-down pair waits a little before courting again.
- **Costs:**
  - veil fins drag, so a male's top speed is divided by (1 + `showDrag` × showy);
  - a bright gradient gets seen, so hunters spot a male from (1 + `showSight` × contrast) times as far.
- **Census:** `grad`, `showy`, `male_appeal` and `rejections` columns.
- **Harness, 80k ticks:** appeal rose from 0.15 to 0.24–0.34 in 3 of 4 runs and fell back in 1. Pool sizes were
  about the same as before sexes.
- **Stills:** `-pondSet showy -pondSurvival 1` shows the player's body at four display levels.

## Layout
- **`Runtime/Sim/`:** the sim, pure C# with no UnityEngine. It is deterministic per seed (Sense+Forward runs in
  parallel and matches the serial run byte for byte). It builds outside Unity in the dotnet harness
  `_claude_scratch/pondsim` (`build.sh`, `run.sh <ticks> <out.csv> [-pondX v]`, `summ.sh`).
  - `PondConfig`: every tunable.
  - `PondGenome`: 9 genes, 8 neutral markers, and the brain (27 → 12 → 5, preseeded instincts).
  - `PondWorld`: floor (sand plus rock domes, baked into a height grid), rocks (a boulder rim along the walls,
    interior boulders and stones), chalk seeps, sediment, light by depth and day. A creature that swims into a
    rock top is turned back; plants don't root on rock tops.
  - `PondPlants`: the 4 L-system kinds. Every branch end gets a leaf; the leaves are the food. Each F step turns
    a little at random (`Kind.wander`) and flattens out under the surface, so stems curve; each `[` starts a new
    stem chain.
  - `PondEntities`: creatures, and meat (carcasses and eggs).
  - `PondSim`: the step.
  - `PondSpecies`: species by recursive bisection, plus the census. Each group is cut in two along its main genetic
    axis (1-D 2-means, then 2-means in gene space). The cut is kept when both halves have at least `speciesMin` (6)
    members and their mean `PondGenome.Fertility` across the cut is below both `speciesCross` (0.1) and
    `speciesRatio` (0.25)× the halves' own mean fertility. The second test means a spread-out cloud is not sliced up.
    A new split must pass `speciesHold` (3) checks in a row before it counts. The limit is `speciesKeep` (2)× looser
    when the halves already carry different species ids, so an existing split doesn't flicker. Sterile sea visitors
    are always one fixed species of their own, never cut and never counted as a split.
    This replaced single-linkage groups of the can-mate graph: there, a few in-between creatures chained clearly
    separate clusters into one species. Hunters and grazers were counted as one even when every pair across them was
    infertile.
- **`Runtime/` (view):**
  - `PondBody`: genome → `CreatureShape`, an alien tadpole. It has:
    - a round head-body;
    - a slim tail inside a clear fin fold that ends in a paddle;
    - stalked eyes, plus a third eye when eyes are high;
    - feelers;
    - glowing flank spots;
    - a grazing disc or a toothed jaw;
    - spikes;
    - two frilled side fins (group "pfin").
    It feeds `CreatureForge.RequestShape`, so it gets the same SDF mesher and the same CG skin as the land animals.
  - `PondCreatures`: one body per species (near and far detail), instanced per creature, each with its own recolour.
    Dead creatures lie belly up. The motion is in `Shaders/EvoFlex.hlsl`, mirrored in C# by `WaveAt`:
    - **Mode 3, the swim wave:** a travelling sine down the body, growing toward the tail, plus a turn bend. Its
      speed and amplitude rise with the stroke (speed / length).
    - **Mode 4, the fin ripple:** waves run out across each side fin while the fin rows. The fin rides the body
      wave at its shoulder.
  - `PondScenery`: the floor, the water, the stems, the instanced leaves, the boulders, the seep crusts and the
    eggs.
    - **Floor:** sand, a rock shore past the walls, and low rock domes kept under the boulders.
    - **Stems:** one smooth Catmull-Rom tube per branch. Every tip ends in a small bud. A branch flares out of its
      parent at the parent's drawn radius and curves out of the parent's direction. A stem tapers to its tip only
      where it ends in a leaf. Thick stems get more sides (5-8). Roots run down into the drawn floor. The surface is
      smooth, with no bark.
    - **Leaves:** near ones are finely divided blades (`Leaf_X`); past `leafNearDist` the coarse ones (`Leaf_X_Far`)
      are drawn. Plants out of view are culled whole, and leaf colours are cached and refreshed an eighth a frame.
    - **Depth of field:** far-only Gaussian. Bokeh smeared near stems into glassy panels.
    - **Boulders:** object-gen models, with near and far detail.
    - **Sway:** set by the `_EvoPondSway` / `_EvoPondCurrent` globals in EvoVertexLit. The leaves mirror it in C#
      (`PondScenery.Sway`).
  - `PondCamera`, `PondDirector`, and `PondUI` (IMGUI in the EvoUI style).
- **Models:** object-gen `models/evo/pond.py` → `Resources/EvoModels/EvoPond.glb`.
  - leaf blades: kelp, fern, lettuce, whorl;
  - seep crusts (near and far);
  - `Pool_Boulder_A/B/C` (+ `_Far`): chiselled hulls painted wet slate → grey with a coralline foot, plus barnacles
    and limpets.

## Nutrients
| Nutrient | Pays for | Found in | When short |
|---|---|---|---|
| Retinol | eyes (sight range) | carotene in sunlit leaves (orange tint), egg yolk | night blindness: eye range falls |
| Calcium | spikes (damage, thorns) | leaves rooted near chalk seeps (pink tint), seep plumes (taken up through the gills), carcass spikes | brittle spikes |
| Creatine | tail and fins (speed, turning) | meat. Plant eaters make it slowly and at a high energy cost | muscle wasting |

A death drops a carcass: meat, plus every nutrient the body stored. It rots into the sediment under it, which
feeds the plants there, so the cycle closes.

## Underwater look

All of these are view-only, and the sim never sees them.

- **Fog.** When the camera is under the surface, the fog is exponential squared, with density `1.6 / underwaterClarity` (85 render units). Near water is clear and the far haze fades out smoothly; the old linear fog ended in a hard wall. Shadows are softer under the water (shadowStrength 0.72), and the tilt-shift blur is halved there.
- **Light shafts.** `PondRays` + `Shaders/EvoPondRays.shader` draw one box round the water while the camera is in it and it is day. Each pixel marches its view ray over 10 steps, up to the scene depth.
  - At each step it looks up where that light entered through the surface (along the refracted sun), using a tiling 128² texture of Voronoi seams made at start: two layers drifting against each other, which gives the shimmer.
  - It also samples the main light's shadow map, so rocks and plants cut the shafts.
  - The expected mean of the pattern (`_MeanF`) is subtracted, so only the shafts show and the even haze does not. Strength is `PondRays.strength`.
- **Caustics.** The global `_EvoPondCaus` (x strength, y surface, z clock) is set by `PondScenery.caustics`, default 0.9. With it, EvoVertexLit adds rippling light threads to everything under the surface: sand, rocks, plants and creatures. It is 0 off the pond, and `Dispose` clears it.
- **Corals.** `PondCorals` is built once from the pool's seed. It holds anemones (the tentacles sway, and their tips glow faintly), finger corals, brain corals, tube sponges and sea fans.
  - They grow on the boulders' upward faces (on the rock meshes' own vertices) and in patches on the sand, below the water at all but the lowest tides.
  - The count is capped at about 150.
  - They are baked into one static mesh per 4 m cell, drawn with the stem material and culled past `coralDist`.
  - Soft corals sway through uv0, as the stems do.
- **Sway.** `PondLSystems.Sway`, EvoVertexLit's `EvoPondSway` and `PondSim.SwayLeaves` all add a surge, where the whole garden rocks together (`SurgeW/A`), and a tip flutter (`FlutterW/A`). Keep the three in step.
- **Rocks.** `PondScenery.SoftenRock` turns the object-gen coralline band (it read as maroon shards) into a dappled rose crust. It also puts algae on the tops and averages colours across faces.
- **Checking.**
  - Stills: `PondSetup.Shots -pondSet look`, plus `-pondRays <k>` to set the shafts. The critic-round script is `_claude_scratch/pondshots/aaa/round.sh N`.
  - Perf: `PondPerf -pondLookOff 1` turns off the shafts, caustics and corals for an A/B. Always A/B on the same code, because sway changes alter the sim.

## Diagram view (M)

M switches between the 3D pool and a flat, top-down explainer view, in both the sandbox and the game. It is built for showing what the sim does, for example on video. The sim and the player's steering keep running underneath. The code is in `Runtime/PondDiagram.cs` and `Runtime/PondDirector.Diagram.cs`, and the shader is `Shaders/EvoPondDiagram.shader`. Each frame takes three draws (the depth map, shapes and text), with no lighting, fog or post-processing.

- **Map.** The water is drawn as depth bands, one band and contour per 10 cm. A dark shoreline moves with the tide. Dry rock is grey and the sand bank is beige, leading out to the open sea.
- **Rocks.** Boulders are drawn as faceted stones. Each stone's polygon is display-only: the sim's domes, which are also the hit shapes, are not changed. The map also draws the domes with a finite slope (`1 - q^4`), so waterlines don't zigzag.
- **Creatures.** Creatures are pointed eggs drawn 2.5× life size. Body colour shows diet (lime for plants, amber for both, red for meat). The head dot shows species, using a categorical set that avoids green and red. The player has a gold ring and sea visitors have a red ring.
- **Other items.** Each leaf is a muted dot (a hollow ring once eaten). Eggs, carcasses, plankton (in water only) and chalk seeps are also shown.
- **Overlays (keys 1–4).**
  - Senses (the default): the spotlit creature's sight and touch rings and its main target, with the others dimmed to 70%, plus a round close-up inset with a leader line.
  - Current: an arrow grid and the current's speed.
  - Calcium: a magenta heat map of the sediment, scaled to its own range and clipped to water.
  - Trails: the spotlit creature plus the 12 farthest travellers, with a dot where each started.
- **Close-up and graph.** Key 5 toggles the close-up inset. Key 6 toggles the population graph: a card in the bottom-left corner of the map with one line per species (in its head-dot colour) and the total, drawn from the director's `history`.
- **Time.** The legend has a Time row (pause, ½×, 1×–32×; `PondDirector.Speeds` is a float table with `OneX` = index 2). Space and +/− also work. In survival the game runs at 1× outside the diagram; inside it, time can be paused and sped up (`playSpeed`).
- **Hiding features.** Click a row under "On the map" to hide leaves, eggs, carcasses, plankton, sea visitors or seeps, or to flatten the depth bands (shader `_Flat`). Click a species row to hide that species. In survival the cursor is locked, so press Esc to free it first.
- **Diet thresholds.** Ticks on the diet bar mark where the sim's gut gates fall, converted from meat gain to the diet gene through `PondGenome.GutCurve`: bites (`attackMinMeat`), carcasses (`carrionMinMeat`), full jaw (`jawFull`) and no plants (plant gain ≤ 0.02). Body colour is the diet gene, so a creature's colour lines up with the ticks. Each tick has a handle you can drag to change that rule live (`PondDiagram.DragTick` writes the run's `PondConfig`). The no-plants cutoff is now `PondConfig.plantMinGain`, default 0.02, so results are unchanged.
- **Picking.** Clicking a creature spotlights it. Clicking empty water goes back to the player, or else the busiest hunter.
- **Sizes.** Sizes are in points of a 720-line screen, so the view reads the same at any resolution.
- **Shots.** Use `-pondSet diagram` (sandbox) or `-pondSet diagramplay` (game). The critic-round script is `_claude_scratch/pondshots/diagram/round.sh`.
- **Gotcha.** Every `Frame()` queues its `RenderMesh` calls for the next render. In batch shots, call Frame once per Save, and step with `Advance` plus `Diagram.SampleTrails()`. Otherwise the translucent layers stack up.

## Gotchas
- **EvoVertexLit reads vertex-colour alpha as glow.** Generated meshes must write alpha 0. (The pool floor once lit
  itself white at night through this.)
- **Under the surface the director takes over the lighting** (`PondDirector.Underwater`): teal linear fog, no sky,
  sun ×0.45 and tinted teal. Above the surface it uses the land sim's far fog.
- **Predation balance** (tested with `run.sh hunt <ticks>` in `_claude_scratch/pondsim`, which prints hunter
  counts, kills, births, readiness and where hunter energy comes from). What keeps hunters alive:
  - `meatPerMass` 12: flesh is rich enough that a kill pays toward a clutch;
  - `touchRange` 0.14: the lateral line, which is how hunters find prey in dim water (sight alone is 3–15 cm);
  - `carrionMinMeat` 0.1: grazers can't eat or home in on carcasses (eggs stay open to all);
  - `eggKin`: no creature eats eggs that look like its own kind, nor its own clutch;
  - mating readiness and clutch investment use the base tank (`Creature.baseE`), so a gorger's surplus is spare;
  - the "meat near" brain input is scaled by sight range, as leaves are. Scaled by smell range it stopped hunters
    short of carcasses;
  - hunters latch onto prey (`preyLatch`);
  - a kill is the hunter's: it swallows `killGulp` (half) of the body at once. Kills (torn flesh, the gulp, eating
    its own kill) now give about 70% of hunter energy; scavenging gives the rest;
  - carcasses rot faster (`decay` 0.0015), so a body is poor food by the time a scavenger finds it;
  - no built-in night rest. The founder brain's old "dark → rest" unit was also its daytime cruise, which now lives
    in the thrust bias (+0.8). Removing the unit without moving the cruise froze everything and the pool died.

  With these, over 80k ticks in seeds 1–3, hunters (86–470) and grazers cycle against each other. The total peaks
  at 1300–1900 and never reaches the 2500 cap. (The old values hit the cap by 40k with hunters extinct.) `mateReach` (spawning distance) exists, but raising it helps grazers more than hunters.
- **Population:** an 8×8 m pool reaches ~1k creatures by 40k ticks and is still rising. Above ~3k, Sense wants
  Burst.
- **Flex modes 3 and 4 share EvoFlex with the land animals' modes 1 and 2.** Mode 2 is guarded to
  1.5 < B.w < 2.5, and B.z must stay 0 (the studio highlight uses it).
- **Stills:** `PondSetup.Shots` in EvoHarness4 (`-pondOut dir -pondAfter ticks`). Sync `Pond/` and the two shaders
  first. The camera checks for a clear line of sight against the floor and the rocks, and skips any shot it can't
  frame. The swim shots look down on the creature, because the wave is sideways.
- **Performance check:** `sh _claude_scratch/pondperf.sh <label> [baseline-label]` runs `Editor/PondPerf` in
  EvoHarness4. It syncs Pond/, the shaders and EvoPond.glb first. It reports:
  - the sim's ms per tick, by section;
  - per view (pool, crowd, plant): view CPU, URP submit and GPU wait, as medians, plus the GC allocated;
  - triangles and draw calls by layer (`PondStats`);
  - the stem meshes' size and rebuild time.
  Against a baseline it flags anything WORSE. Results are in `_claude_scratch/pondperf/`. `base` is the state before
  the plant pass; `final` is after it.
- **Plant close-ups:** `PondSetup.Shots -pondSet plants` shoots, for each kind, the whole plant, a junction and a
  leaf, plus creatures that are grazing.
  - Debug flags: `-pondOnly <name part>`, `-pondHide leaves,stems,...` (PondStats.Layer), `-pondNoTilt 1`, and
    `-pondDirtyGlobals 1` (sets the land's fire and planet globals first, to test the reset).
- **Leaves are eaten where they are drawn.** The sim sways each blade's middle (`Leaf.at`, `PondLSystems.Sway`, in
  sim time), and the view and shader use the same function. A bite needs the mouth within half the blade plus
  `leafReachLen`·length + `leafReachLip`, then the creature latches its mouth onto the blade.
- **Anything that bends the stems must do it in every pass.** EvoVertexLit's ShadowCaster, DepthOnly and DepthNormals
  passes apply the pond sway too. Otherwise depth, AO and shadows lag the stems, which showed as ghost panels.
- **Land shader globals outlive their scene in the editor.** That covers fire and lava, vents, the planet curve,
  canopy, shore, grass and the glow lights. `PondDirector.ClearLandGlobals` switches them off every frame; without it
  the pool rendered as lava after a land session.
- **Batch shots compile shaders synchronously** (`ShaderUtil.allowAsyncCompilation = false`). Otherwise a just-edited
  shader draws its placeholder colour in the first stills.
