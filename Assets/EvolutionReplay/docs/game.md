# The game

Playing: controls, taking over an animal, the bloodline (breeding, heirs, homes, pillars), building, and the way into the tribal stage (`TRIBAL.md`).

Part of the [Evolution Replay docs](../README.md).

**Contents** (search for the label to jump to it):

- Controls
- Playing an animal
- Bloodline: the game

## Controls

| Input | Does |
|---|---|
| Space | Play / pause |
| `[` `]` | Slower / faster (5 to 4,000 ticks a second) |
| ← → | Jump a day back / forward |
| Drag (left or right) | Orbit |
| Wheel | Zoom |
| WASD / middle-drag | Pan |
| Q / E | Turn |
| Click an animal | Follow it (Esc to stop) |
| Enter (live) | Take over the followed animal (or the **Take over** button on its card). See [Playing an animal](#playing-an-animal) |
| C | Cinematic camera: picks busy animals, frames them low and close, slowly circles, cuts every 14 s |
| V | Story mode: jumps from one notable moment to the next (pack hunts, ambushes, ink escapes, herds confusing a hunter, alarm calls, litters, kills), follows the animal, slows down for the moment and captions it. Captions stay on with the UI hidden. |
| T | Tilt-shift on/off (miniature look; on by default) |
| G | Globe on/off: the world falls away toward the horizon like a small planet (radius: Globe Radius on the Evolution Replay object). Visual only; the map is still a flat wrapping square |
| L | Full sun on/off (planet runs, also the Sun toggle): lights wherever the camera looks as if the sun were high overhead, at any time of day |
| F | Depth of field on/off (turns tilt-shift off) |
| H | Hide the UI (for recording) |
| N | Live: no graphics on/off. Nothing is drawn and the sim runs as fast as it can (`noGraphicsBudgetMs` of sim per frame); a panel shows the tick, ticks per second, how many are alive, the species share now (a stacked bar and the top ten) and over the run. Switching back picks up the view at the newest tick. Also `No Graphics` on the Evolution Replay object, and a button on the HUD |
| Timeline (bottom) | Click or drag to jump; stripes are species populations, white marks are part unlocks (only on runs with an unlock schedule) |
| Species list (right) | Click to show only that species |

## Playing an animal

In live play you can take over any animal: click it to follow it, then press **Enter** or click **Take over** on its card. After that its brain is switched off and the keys give its five outputs instead (`SimKernel.ctrl*`, set by `Runtime/EvoPossession.cs`). Everything else still runs on the sim's rules: it has to find food and water, every step costs energy, it can be hunted, it breeds by itself once it can afford to, and it dies like any other animal.

| Key | Does |
|---|---|
| W / ↑ | Walk (hold Shift to run; jumping legs hop when running) |
| A / D, ← / → | Turn |
| Space | Bite the nearest animal it can sense (not kin; the card says whether it's in reach) |
| R | Fly / land (only bodies that can fly). In flight no key hovers, W cruises, Shift races |
| X | Alarm call |
| P | Pause |
| Enter / Esc | Let go (the camera keeps following; Esc again stops following) |

- **Eating and drinking:** walk up to fruit, a carcass or fresh water.
- **Game HUD:** while you are in control the panels and timeline give way to a game HUD (`Runtime/EvoGameHud.cs`). Two curved bars sit in the bottom-left corner on the left side of a circle (135° to 225°) and fill from the bottom up. Energy is the outer bar (its colour runs from green through gold to coral; the sim has no separate health, and an animal dies when its energy runs out) and water the inner one. They have no panel behind them, only a see-through track. The bars ease toward the real value. A sudden loss leaves a pale ghost that drains away slowly, and a bar below 22% pulses. The animal's name, its state and the nearest animal it could bite sit inside the curve. A slim strip at the top shows the day, the speed and the keys. Everything is read straight from the sim.
- **Camera:** it swings round behind the animal. Drag to look around; it swings back after a moment.
- **Drawn from the present:** while you are in control the world is drawn from the sim itself, not from the replay snapshots. The playhead becomes the sim's clock, the sim is stepped one tick past it, and every animal is drawn between its last two ticks (`EvoPossession.Sample`). So a key acts on the next tick, and everyone you see is where the sim has them when you bite. Turning and speed ease in over a fraction of a second. A ring marks the animal a bite would go for: coral and pulsing when it is in reach, green for kin (which can't be bitten). Control runs at game speeds (3 to 30 ticks/s; 10 by default, `Control Speed Index` on the Evolution Replay object; `[` `]` change it). When you let go, the sim runs ahead two snapshots and the replay carries on from there.
- **Letting go:** you let go on death (a banner says how you died), or when you turn on story mode, the cinematic camera or no graphics, follow another animal, or seek back into history. A recorded replay can't be steered.

## Bloodline: the game

When you take over an animal you start a **bloodline**. Bodies change only through the sim's own random mutation and the partners you breed with; you never design a body. That makes the change Darwinian, not designed like Spore's editor. The goal is a kind that could settle down and found a village (the village itself comes later). Code: `Runtime/EvoLineage.cs`, `Runtime/EvoJournal.cs`, `Runtime/EvoPossession.cs`, and the `ctrlBreed*`, `ctrlMate*`, `rally`, `homeBound` and `home*` parts of `SimKernel`.

| Key | Does |
|---|---|
| B | Well fed (the sim's breeding rule): breed now. Next to a partner that agrees, you mate with it (it can be another kind). Not fed enough: switch breeding between *on its own* and *by hand* |
| Q | Rally call: your look-alikes within earshot follow you for 300 ticks (costs energy, 200-tick cooldown). Hold it standing still to make a **home** there; with a home, holding it opens the build menu |
| Tab | Pick out the next of your line nearby (a ring and a card). That one is *backed*: it becomes your heir if you die near it. Hold Tab on a grown one (500 ticks or older) to become it; your old self lives on |
| J | The field journal (pauses the game) |

- **Death: you choose who carries the line on.** The game waits. You get up to three of the *freshest* of your line: the newest generation, widened back until there are a few to choose from. The healthiest comes first; each next one is the most unlike those already picked (the gene distance over every gene's range, weighted a little by health). So you are choosing between real variants the sim's random mutation made. Each card shows its generation, age, energy, distance, its biggest differences from you ("new horns · longer legs · a different colour"), and any bud or partner genes. A / D or 1-3 to look (the camera visits each one, drawn in its own body), Enter or a click to become it. With none of your line alive, you return as a healthy adult of your kind; with none of those, the game is over.
- **E: jump ahead.** The same choice at any time, among your *grown* line. You become the one you pick, and your old self lives on as an ordinary animal. Esc stays as you are.
- **Your own body.** Everyone else is drawn with their species' average body, which drifts and can change when the species analysis regroups animals. The animal you control (and the ones you're choosing between) is drawn from its own genes, in personal body slots after the species (`EvoCreatures.SetPersonal`, `EvoPossession.Bodies`), so its colour and parts stay its own. The species name on the HUD changes only once a regrouping has held for 4 s, and it's announced.
- **Mating:** a partner agrees if it is grown, over half fed, not already raising young, not close family, and close enough in body: mean gene difference under 0.25 of each gene's range, so near kinds mix but a fish and a bird can't. Each young gets each gene from one parent or the other at random (a clutch of eggs shares one crossed genome). This is how parts your kind never had can come in. The partner pays a tenth of a child's cost.
- **Your young:** pups born with a new part bud (random, the sim's own 1% sprout) or with genes from a partner of another kind are labelled over their heads.
- **Homes grow through nests.** Animals that answered a home call drift back to it, and their young inherit the pull. Egg-layers among them hold their eggs until they are back within 15 of home (`SimKernel`, `HOME_NEST`), so the clutches gather there. A brood is a clutch of your kind laid within 20 of home, or a live-born litter there. A home climbs four stages:
  - **camp:** just made;
  - **nesting ground:** 2 broods;
  - **colony:** 5 broods and 3 young born; this counts as settling its biome;
  - **settlement:** 10 broods, 8 born, and 6 of your kind living there.
  Each stage is announced and is a journal entry. The marker shows the stage and what the next one needs, and is pinned to the screen edge when your home is out of view.
- **The ground shows nesting.** `EvoGroundMemory.Nesting` keeps a fading tally (over most of a year) of where nests of any kind were laid, round each nest and a ring about it. Where it runs high, the ground cover turns into a nesting ground: thinner grass, trampled stubble, straw bedding with sticks, broken eggshell and pale down (`EvoGroundCover`). A colony you built is visible from a distance, and so are wild animals' nesting grounds.
- **Pillars** (they fill in any order, from journal entries):
  - **Social:** a young one grows up; 3, 6 or 10 of your kind around you; 3, 6 or 10 answer your call; your alarm warns 3 or more.
  - **Hands:** claws, trunk or tentacles in your living line reach 0.15, 0.3 and 0.5.
  - **Range:** walk a biome (small); settle it (big). The six biomes (polar snow, mountains, desert, jungle, shoreline, temperate land) are worked out from the temperature, rain, height and water where you stand (`EvoJournal.BiomeAt`; the thresholds can be tuned).
  - **Fourth:** still to come.
- **When all are full:** "your kind is ready to settle down", the hook for the village stage.
- **HUD:** a halo round the energy bar when you could breed, a breeding chip and the line count by the name, and four pillar rings by the top strip.
- **Building (hold Q with a home):** groups first (Home, Stores, Food, Tribe, Locked), never more than 5 discs at a time. Locked shows what isn't unlocked yet as "?" with a hint on how to get it. **Nest** moves the home. **Hearth** needs fire to be known. **Larder** needs food carried home; your kind's loads go there and keep 4x longer. The rest is the camp: windbreak, drying rack, grove, pen, fish weir, workshop, marker, granary. **Torches** (up to 12, need fire) keep hunters away at night. Your land shows on the ground as a line in your colour around the camp, its buildings and torches; neighbours' land is only a faint smell. Each has a real sim effect (see [TRIBAL.md](../TRIBAL.md) section 10). Options that can't go where you stand are greyed out with the reason.
- **The tribal stage:** with a home, a hearth, a larder and 8 living at home, your kind becomes a tribe: orders (hold V), fire known by individuals and lost with them, the lean season, and neighbouring tribes led by evolved neural minds. See [TRIBAL.md](../TRIBAL.md).
