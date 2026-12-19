# Evolution Replay

The evolution sim and its 3D viewer, all in Unity: the evolved creatures walking, swimming and flying over the planet,
with soft lighting and a day/night cycle. Watch it **live** as it evolves, or record a run and **replay** it (for
filming the YouTube videos). The sim used to be Python (`D:\Programming\Python\animal-sim`); it now lives in
`Runtime/Sim/` (see [The sim](#the-sim) below).

## Setup

1. In Unity: **Tools → Evolution Replay → Create Replay Scene**.
2. Select **Evolution Replay** in the scene, then either:
   - **Live:** tick **Live** (pick a seed). Press **Play**: a new planet is built and the sim runs as you watch.
     Live runs are **not saved for replay**. The sim works in `EvoRuns/live_seed<N>_<time>/` (next to `Assets`); when play stops,
     everything there is deleted except `census.csv`, `events.log`, `summary.json` and `run_info.json`. History is kept in
     memory, but only a window of it, so memory stays flat however long it runs: the last ~10,000 ticks of animals
     (`ReplayData.LiveKeepChunks`) and the last 4 water epochs. The timeline greys out what's older and won't seek there; the
     species share over the whole run is still drawn (it comes from the species analysis, not the snapshots).
     Headless runs (below) are still saved and can be replayed.
   - **Replay:** set **Run Folder** to a recorded run (e.g. `D:\Programming\Python\animal-sim\runs\p2_seed2`) and press **Play**.
3. To record a long run without watching: **Tools → Evolution Replay → Run Sim (headless)...**, or in batch mode:
   ```
   Unity.exe -batchmode -projectPath <Drones> -executeMethod EvolutionReplay.Editor.SimMenu.RunBatch -simSeed 1 -simTicks 500000 -quit
   ```
   That runs about 270 ticks/s (a 500k-tick run takes about half an hour) and prepares the run for the replay at the end.

## The sim

`Runtime/Sim/` is the evolution sim (a port of the Python `sim.py`, `planet.py` and `planet_water.py`, with the
replay preparation from `replay.py` / `render.py`):

| File | What |
|---|---|
| `SimKernel.cs` | One tick of the animals and plants (Burst). Ported line for line from the Numba `step()`; the serial mode matched it to ~1e-15 |
| `SimJobs.cs` | The jobs. Parallel (default): look/think/move on all cores, the rest serial, about 4x faster, with fast float maths (deterministic per machine, but not bit-identical to runs made before Nov 2026). Serial: the exact original order, strict maths |
| `SimPlanet.cs` | The sphere, cube map, climate (sun, seasons, weather), and the MT19937 the animals' dice use |
| `PlanetWater.cs` | Tectonic land, caldera lake and island, priority-flood hydrology, rivers that meander and cut oxbows, lake cycles, dams |
| `SimRun.cs` | The driver: builds the world, plants and founders; plant life (aging, wind / runner / river / animal-borne seeds); water epochs; reseeding; events; writes the run files; feeds live play |
| `RunPrepare.cs` | Finds and names the species, genome curves, life records; writes `replay/meta.json`. Live play runs it on a worker thread every `liveRefreshTicks` |
| `SimTables.cs` | Genes, parts, gene ranges, plant genomes, labels |

**Founders.** 84% of the starting animals are the same plain 4-legged plant eater. 7% (`SimConfig.predators`,
`-simPredators`, `Live Predators` on the Evolution Replay object) are hunters: bigger, wide-mouthed, forward-eyed, long-legged,
meat-eating (diet 0.9) and all reddish. Their brains are wired to steer at carcasses they can see and at the nearest animal,
to bite anything not coloured like them, and to follow the smell of carcasses. They start with no parts, like the grazers.

**Scavengers and water dwellers** (`SimConfig.scavengers` 4%, `-simScavengers`; `SimConfig.swimmers` 5%, `-simSwimmers`).
- **Scavengers** (`SimRun.FoundScavenger`, dusky violet): small and light, a meat diet, antennae (they smell carcasses from far off when scavenging is on), a toxin-tolerant skin (they can eat rotten meat no one else can), and half fins (they wade after shoreline carcasses: without fins that cost about 0.05 a tick, more than their whole upkeep). They are live-bearers. They follow carcasses but never chase or bite.
- **Water dwellers** (`SimRun.FoundSwimmer`, teal-blue): start in warm open sea, not lakes, which shift with the water epochs. They are legless (they can't move on land), with full fins, a slim body, a big filter mouth and some fat for lean seasons. They spawn in the water.
- **Three rules came with them, and apply to everyone.**
  - A body built for water (fins or a filter mouth of 0.5 or more) in any water, sea included, no longer needs fresh water to drink.
  - Plankton is a resource that runs out (`SimKernel.PLANK_*`, `RAM_*`). Every water cell holds 2 energy of it. Filter feeders eat it down, and it grows back over about 3,000 ticks; below half full, a cell pays less.
  - A filter only sieves the water pushed through it: at rest it gets 20% of its rate, and the full rate at half its top swimming speed, which costs energy. A shoal that sits still starves itself out.
  - The sea as a whole makes only `PLANK_SUPPLY` (3 energy) of plankton a tick, shared by all filter feeders in proportion to how much each one sieves. When they want more, everyone gets a cut, so a bigger filter wins a bigger share but can't raise the total. This sets the ceiling: about 50-75 water dwellers. The local stock alone never settled: the sea is so big that a population ate its way through it in waves, between about 100 and 700, whatever the regrowth.
  - It used to be free: a flat income anywhere in the water, even at rest. One filter-feeding lineage filled the world, 14,000 animals by tick 8,000.
  - Also tried: rich coasts and a thin open sea. With no sense to find the coast, the founders drifted out to sea and died.
  - Filter feeding pays half as much again as before (0.03 x filter^0.8 a tick). At 0.02 a big filter barely paid its own upkeep.
- **Status** (20k ticks, seeds 2 and 3): water dwellers hold at 45-95, mostly 55-80, on both seeds. Hunters hold at 55-130. Scavengers die out on both seeds, by tick 18,000 on seed 2 and by 12,000 on seed 3. To change how many water dwellers the sea feeds, change `PLANK_SUPPLY`. Their number should scale roughly with it, though only 3.0 has been tested.

**Appetite follows diet.** How much an animal takes from a carcass scales with its diet (none at 0.05, full from 0.5), and from a plant the other way round (full up to 0.5, none at 0.95). The value per mouthful is unchanged. Before, a grazer with a trace of meat in its diet stripped a hunter's kill as fast as the hunter could eat it, for 5% of the value, and kills happen where grazers gather: hunters starved beside their own kills and died out by ~20,000 ticks. Founding hunters also have longer legs (1.5), about 20% faster than a grazer.

**Hunters gorge, then fast** (`SimConfig.meatStore` / `meatValue`, `-simMeatStore` / `-simMeatValue`, 0.25 each by default). A meat eater's energy store holds 25% more than its body would give it, and meat (carcasses and bites) gives it 25% more energy. Both scale in with diet, from none at 0.5 to full at 0.9. Breeding, laying and reabsorbing still go by the normal store, so the bigger tank doesn't delay breeding. Without these the founding hunters crashed to 10-45 by 10k ticks (they starve between kills) and died out on 3 of 5 seeds by 50k. With them they held on both seeds tested at 6-17% of the animals. At 0.5 each they overshot to over a third of the animals and were still rising. Lowering the breeding bar instead made things worse: 4 of 5 extinct. A carcass is now worth a little more than a child to a full meat eater, about 13.5 x mass against 12. The kin bite rule (below) is what keeps packs from farming their own young, and hunter-on-hunter kills stayed under 1%.

**Your home, and smashing nests** (live play). The home you make (hold Q) shows in the world, not just as a HUD marker: a bed of trampled bedding ringed by stones, and the ground round it reads as a nesting ground from the day it's made. It grows with its stage: a nesting ground widens the ring, a colony adds a cairn, a settlement adds standing stones and a bigger cairn (`EvoNests.DrawHome`, models from object-gen `models/evo/home.py`). It's visible from the free camera too. While you play, the clutches near you are marked: the nest, how many eggs, and whose (yours, your kind's, another kind's). Biting beside one that isn't yours breaks an egg every 4 ticks (`SimKernel.Smash`); a meat eater eats it, a plant eater only tramples it. The body still has to reach it: dens take digging claws, a trunk or tentacles, tree nests wings or a long reach, spawning beds being in the water. Look-alike adults guarding a nest drive you off.

**Site fidelity and colonies.** Every animal remembers its site: where it last nested, or where it was born if it never has. While it has no clutch, the two own-nest brain inputs (31, 32) point there at half strength (`SimConfig.siteFidelity`, `-simSite`, on by default). Nothing makes it go back. Whether it does depends on its brain's weights, so lineages that gain from returning (nests guarded together, a patch they know) evolve the pull, and others lose it. No inputs or genes were added. `EvoColonies` then finds where a kind keeps nesting in one place: nests of one species laid in the last 4,000 ticks, within 12 of each other. It draws them with the home's parts by size: camp from 8 nests, nesting ground 14, colony 22, settlement 35. Spawning beds are left out. In a 10k-tick test (seed 2) fidelity gave 45 camps against 27 without it, and 30% of recent nests were in a colony against 24%. The world browser's Colonies tab visits them, biggest first. Raiding one means smashing its nests. A colony is trampled ground: no plant grows within its stone ring plus a little (3.2 m at a camp, up to 5.3 m at a settlement; the home: 7 m). The viewer hides plants there and ground cover keeps only what lies on the ground, and in live play the sim kills plants there and no seed takes root (`SimRun.SetClearings`). Headless runs have no viewer, so their sim never clears a colony.

**The brain: inherited and lived** (`SimKernel.gbrain`, `brain`). Each animal has two copies of its 34→8→5 network. Young inherit `gbrain` (crossed with a mate's, then mutated), and at birth `brain` = `gbrain`. The network runs on `brain`, so anything that changes it during a life (BrainSync today, learning later) dies with the animal and is never inherited. Before Nov 2026 the child copied its parent's live brain, which made BrainSync Lamarckian. With nothing changing `brain`, runs are byte-identical to before the split (checked: census and lineage, serial, seed 2, 3k ticks).

**Toxic plants** (`SimConfig.toxins`, `-simToxin`, on by default; plant gene `toxin`, `SimTables.PG_TX`). 30% of the founding bushes and trees (`toxinShare`, `-simToxinShare`) get toxin 0.6-1 and violet fruit (`TOX_HUE` 0.6; no plant starts near it). Eating one costs the eater 2.5 x toxin x the energy it gave, at once (`SimKernel.TOX_PLANT`), less for the toxin tolerant (poison_skin). So a full-toxin plant costs about 1.5x what it gives. Toxin costs the plant up to 15% of its fruit. Animals eat every plant they reach, so the only way to avoid one is to steer clear. Animals see colour (below), so violet fruit is just a colour until the brain learns or evolves what it means. After founding, hue and toxin evolve independently: the cue starts honest, and harmless violet plants (mimics) or toxic plants of other colours can appear. `census.csv` adds `plant_toxin`, `tox_eaten` and `tox_poison` (per 200 ticks), `toxic_plants`, `warn_hue_plants` and `warn_hue_toxic`. Two settings exist for experiments: `-simToxinHarm 0` keeps the colours and cue but drops the poison (the control arm), and `-simToxinOff <tick>` makes toxins harmless mid-run, keeping the violet colour (an extinction test: genetic avoidance fades over generations, learned avoidance can be unlearned within a lifetime).

  - **The first version used the poison store, and that failed.** The store drains at most 0.06 a tick, so grazers carried a backlog of ~40 they never paid. One more toxic meal then cost nothing, and avoiding never paid. The cost is now immediate. With it, grazers fell to 330-565 (control ~900) and recovered by evolving **tolerance**: poison_skin rose 10x (0.025 → 0.25) on both seeds, and the share of food lost to poison fell from 44% to 25%. Avoiding by slowing still didn't pay: the most avoiding quarter left fewer young (1.5 vs 2.0), because slowing near violet costs more food than it saves.
  - **First test with the old poison store** (seeds 2 and 3, 30k ticks, against `-simToxinHarm 0`): toxins cost 5-15% of the animals. Toxic plants spread: 1,010-1,150 at the end against 920-990 in the control. Poison taken rose over the run, from ~8k to ~15-17k per 200 ticks. **No avoidance evolved.** Grazers slow near violet plants in both arms, so that slowing isn't caused by the poison. The likely reason: the cue says only whether the *current* target is violet, and avoiding means turning away from a direction, a cue × direction product that one hidden layer of 8 rarely finds. Next to try: give the warning plant's direction as its own inputs (like the hunter inputs), so avoiding is a simple weight.

**Colour vision** (inputs 33-37). Inputs 33-34: the hue of the plant an animal is heading for, round the colour wheel (cos, sin; 0, 0 when the target isn't a plant). Inputs 35-37: the r, g, b of the nearest animal it sees. No colour is special. Whether violet fruit is bad or a red stranger is a hunter has to be learned or evolved, and looking like something dangerous (mimicry) can pay. Input 8 (the nearest animal's diet gene, a shortcut real vision doesn't give) is off by default (`-simSeeDiet 1` restores it).

**Learning within a life** (`SimConfig.learning` and `imitation`, `-simLearn`, `-simImitate`, both on by default; genes `learn`, `social`, `window`, `model`, 48-51). Only the lived brain learns (see above), so none of it is inherited. **Learning plugs triggers into instincts; it never rewrites them**, as in animals (instinctive drift):
- Only the weights from the cue inputs (a call heard, 21-23; colours, 33-37) into the hidden units can change. The hidden units' wiring to the outputs (how to run, turn, call) stays as inherited (`SimKernel.Teach`, `IsCue`).
- Each hidden unit's learned part is capped (`LEARN_CAP` 1.5, the sum of |lived − inherited| over its cue weights).
- It fades back to instinct with a half-life of ~3,000 ticks unless experience or copying keeps it up (`SimRun.Forget`).
- So what can be learned and passed on is *what* sets off an inborn response (which fruit, which stranger), never the response itself. That also keeps learning from replacing instincts ("devolution").
- **From its own meals** (`SimKernel.Teach`): when an animal first targets a plant, it keeps what it sensed then. On its first bite of that plant it takes one gradient step on its lived brain, scaled by what the meal was worth (net energy / energy, -1..1). A good meal nudges it toward going faster and turning toward such targets; a toxic one toward slower and away. Rate `LEARN_LR` (0.5) x the learn gene (founders 0.2).
- **By copying adults** (`SimRun.Imitation.cs`): every 10 ticks, each young animal (younger than the window gene x 2,000 ticks; founders 0.3) picks a model among the adult look-alikes within 15. The model is the best forager there (BrainSync's food score) with the chance set by its model gene (0.5), otherwise its parent. The young animal takes one step toward what the model just did (turn, speed, call) in the model's situation. Rate 0.5 x the social gene (founders 0.05, kept low as planned). Imitation uses its own dice.
- **Toxic meals teach mainly through turning** (`LEARN_TURN` 1.0, against `LEARN_STEP` 0.5 for speed).
- **Baseline** (`-simLearnBase 1`, off by default): a meal is judged against the animal's own recent meals (`mealAvg`) instead of against nothing. Without it, every meal that isn't toxic counts +1, so learning keeps pushing "approach faster".
- **Pain** (`ColourLesson`): an animal that survives a bite learns the biter's colour, by how much it hurt (`PAIN_FULL` 3 energy = a full lesson): that colour then triggers more speed and a call.
- **Alarms**: on hearing a call, an animal learns the colour of the nearest stranger *the caller* could see when it called (gaze following), at `ALARM_W` (0.4) of a full lesson, once per call. A colour within `KIN_CD` of its own is never learned (too familiar to fear), so a listener looking at a groupmate doesn't learn to fear its own kind.
- **Prepared learning** (`SimKernel.CueOf`): each lesson reaches only the cues that fit it. Meals teach food colour (33-34). Pain and alarms teach the look of animals (35-37), and alarms also the call (21-23). Imitation can pass on any of them. Without this, meals also taught "slow for whatever animal is around".
- **Fear is learned in one go** (`FEAR_LR` 2.5 x the learn gene, 5x a meal's rate). The baseline (`-simLearnBase`) is now on by default.
- **Results** (30k ticks, seeds 2 and 3; `_claude_scratch/ethogram/instinct.py`):
  - Guarantees hold in every run: 0 learned weights inherited (millions checked), and 0 change to the instinct half of the brain.
  - Learned violet avoidance is toxin-specific: -0.03 to -0.07 with toxins, ~0 in the harmless control.
  - After toxins turn harmless it is unlearned within ~3,000 ticks, while inborn avoidance fades over ~12,000.
  - No devolution: instinct carries 70-90% of the avoidance. With learning, inborn avoidance grew past what evolution alone reached on one seed per batch (-0.15 to -0.24 against -0.06; Baldwin-like), and wandered on the other.
  - Stopping imitation changed little: the population doesn't lean on culture.
  - Learned fear of hunters stays ~0 even with one-trial lessons. Animals get ~1 pain lesson a lifetime, and predation is rare (5-23 kills per 200 ticks).
  - Hunters evolved away from the founders' red (to ~0.4-0.5, 0.3, 0.4).
  - Population with learning against evolution only: seed 2 x2.5-3.5, seed 3 -7% to -13%. The seeds disagree, so more seeds are needed before claiming a payoff.
- **Tests**: `-simImitateOff <tick>` stops imitation mid-run (the culture-crash test: how much did the population lean on copying?). `lamarck_check.json` also records the largest change learning made outside the cue weights, which must be 0.
- **Cost**: `LEARN_UPKEEP` (0.002) x (learn + social) a tick.
- **Checks** (`_claude_scratch/ethogram/learn.py`, smoke test 4k ticks): with learning off the lived brain equals the inherited one exactly. With it on, the learned slowing for violet grows with age (-0.016 under 50 ticks to -0.19 past 3,000), is larger in poisoned animals (-0.095 vs -0.054) and grows with the dose. `lamarck_check.json` (ethogram runs) counts, at each birth, the newborn's weights that equal its mother's inherited vs. her learned values. Learned must be 0.
- **First 30k-tick test** (seeds 2 and 3; arms: learning + imitation, learning only, evolution only, harmless control). All of these hold:
  - No learning leaks into genes: across ~27 million weights checked at birth, 0 came from what the mother learned.
  - It's specific: in the harmless control the learned effect is ~0 (-0.002 / +0.011), against -0.10 / -0.04 with real toxins.
  - Imitation passes it on: young that were never poisoned slow for violet by -0.049 with imitation against -0.003 without (seed 2).
  - **But it doesn't yet pay.** Population: seed 2 is +43% against evolution only, seed 3 is -42%. Violet targets don't become rarer, because slowing doesn't avoid a plant that is eaten as soon as it's in reach.
  - Genes drift to cancel what is learned (inborn response +0.15 against learned -0.10 on seed 2).
  - Tolerance (poison_skin) evolves anyway and decides most of the outcome.
  - **Without any toxins** (seeds 2 and 3), learning still shows, mostly through imitation:
    - Populations reach fast foraging early: speed toward food 0.67 by tick 5,000, which evolution alone needs ~25,000 ticks to reach.
    - Then the inherited speed stops being selected and drifts down (0.34 → 0.22), while the behaviour is kept by copying. **Culture replaces genes.**
    - Learning from one's own meals alone barely moves the brain (distance 0.014 vs 0.08 with imitation).
    - No preference between plant kinds held over 30k ticks.
    - No consistent gain in intake or population; the starvation share is lower in 3 of 4 learning runs.
  - (Fixed since:) The toxins-off test was flawed as first built: switching toxins off also hides the cue, so nothing can be unlearned. It should keep the colour and drop only the poison.

**Predation, Nov 2026** (`SimKernel.SameKind`, `satiation`; `SimConfig.meatValue`/`meatStore` 0.4).
- Hunters were few (~23) and often fell to single digits, and kills were 2-4% of deaths, for three reasons:
  - The hunting inputs mostly pointed at packmates (now `preyNonKin`, on: they skip the animal's own kind).
  - Any look-alike was unbiteable, so grazers drifting toward a hunter's colour were immune. Now only the same kind (looks *and* eats alike) is spared, and mimicry has to work through hunters avoiding the pattern.
  - Full hunters bit more than hungry ones (surplus killing). Now a sated animal (90% of its store) doesn't attack.
- With meat worth 0.4 (was 0.25), over 9 runs of 30k ticks with learning on, hunters never died out (lowest 15-48), and kills were 3.5-9.4% of deaths.
- Learning also learns from hunts: a bite that paid teaches the hunter the prey's colour (a search image).
- Fear learning is gated: only a fleeing caller with a stranger within 12 teaches, and harmless company wears fear down (habituation, half-life ~700 ticks).
- Fear of hunters is still only weakly learned (+0.01).

**Ethogram** (`SimConfig.ethogramEvery`, `-simEtho 50`; `SimRun.Ethogram.cs`). Every N ticks, each animal's 34 inputs, 5 outputs and a few extras go to `ethogram.bin`, with the layout in `ethogram.json`. It is read-only: runs are byte-identical with it on or off. A scratch analyser (`_claude_scratch/ethogram/ethogram.py`, `compare.py`) scores behaviours as "what animals do when X vs. not X" against shuffled-label nulls: steering to food and water, avoiding the warning cue, fleeing or bunching near hunters, alarm response, following parents, steering to site and nest, thermoregulation, seasonal latitude and regional policy differences.

**Young, pregnancy and nests** (`SimKernel`, the "young, gestation and nests" constants).
- **Young are weak.** Speed and bite grow with the young animal, from where it started (live young a quarter, most hatchlings less) to full by 500 ticks.
- **Live birth takes 120 ticks.** The cost is set aside when the pregnancy starts, so it never drains the mother. She slows a little near the end. If she falls below 10% energy she reabsorbs it and gets 70% back.
- **Live birth or eggs: every animal must choose** (`SimConfig.birthChoice`, the default; `-simBirth classic` restores the old rule). The `nest` gene (0..1) picks: below 0.4 always live birth, above 0.6 always eggs, blended between. An egg-layer with nowhere to nest waits and tries again; it never falls back to live birth. Founders start at random between 0.2 and 0.8, and live-born young start 35% grown, so a mother pays a slow pregnancy for strong young while a layer pays an exposed clutch for weak ones. Tested on seeds 3-5 over 40k ticks: both strategies persist on most seeds, and predators (which mostly lay eggs, since a pregnant hunter is slow) survive where eggs stay common, partly on raided clutches. In classic mode (the nest gene is only a chance to lay, starting at 0.15) predators died out on every seed.
- **Nests.** The body decides which nest it can build where it stands:

| Nest | Who | Clutch, cost per egg | Incubates | Hatches at | Raided by |
|---|---|---|---|---|---|
| Den | digging claws >= 0.2 (wins over a mound) | 2-3, 6 x mass (+2.5 to dig) | 250 ticks, twice as fast while the parent rests in it | 20% grown | only diggers, trunks, tentacles |
| Spawning bed | in the water: fins or filter mouth >= 0.2, or legless | 6-12, 2 x mass | 150 ticks; lost if the water leaves | 8% grown | anything in the water; filter feeders sieve it up |
| Mound | anyone on land beside a plant (bigger, fatter bodies prefer it) | 3-5, 4 x mass (+1) | 300 ticks by the warmth around it; stalls in the cold and fails after 800 cold ticks; herds trample it | 20% grown | any meat eater (the parent's camouflage hides it) |
| Tree nest | fliers, or a reach to a tall tree (height >= 1.6) | 1-2, 7 x mass (+1) | 200 ticks; lost if the tree dies | 30% grown | fliers and long reaches only |

  More rules for nests:
  - **Safety for the parent:** it never lays below 35% energy, and it pays for nest and eggs at once.
  - **Not on steep ground:** a mound needs a slope of 25° or less, and a den 40° or less (dug into a bank). Tree nests and spawning beds have no limit. Elsewhere the animal walks on and tries again. In a 10k-tick test this cut ground nests by 17% and gathered them on the flats. Drawn nests lie on the slope, and so do the home's parts and the cover that isn't a plant (stones, wood, litter, shells, crystals: `EvoWorld.Tilt`, at most 35°). Ground cover is cleared within 1.4 m of a mound, 1.6 m of a den, and under a home's or colony's bed.
  - **One clutch at a time:** while it has one, it doesn't breed again.
  - **Getting home:** two new brain inputs point to its nest, and founders start with a weak pull toward it.
  - **No profit from eggs:** an egg is worth at most half its cost to whoever eats it, and look-alikes can't eat each other's eggs (like the kin bite rule).
  - **Guarding:** a look-alike adult within 4 of the nest that isn't much smaller than the raider drives it off. That can be the parent or anyone in a colony.
- **Records:** every change to a nest is recorded in `nests.bin` (36-byte records, `NestRecord`). Story mode has two new moments: hatchings and nest raids. `census.csv` counts pregnancies, nests, eggs, hatchlings and the nests of each kind.

**Every part can evolve from the start** (there used to be a schedule releasing them one by one up to tick 21,000; `SimConfig.unlock` can still lock parts until a tick).

**How species are found** (`RunPrepare`): an animal belongs to its parent's species until it differs from that species' founder by a clear step: a part takes hold (past 0.3) or is lost, legs or eyes change, diet switches, size class changes. Starting animals are grouped by kind, so the founding hunters are a species of their own (they used to be folded into the starting grazer and drawn as grazers). A species is shown once it has had 50 members or has 8 alive. Live play recycles the legend slot of a species that has died out.

**No free lunch from family.** Nobody can bite their own parent, children or siblings, and a carcass holds 3 meat per unit
of body mass (sim.py had 5). Eaten, that is at most 12 x mass of energy, exactly what a child costs, so breeding young to eat
them never pays. With the old numbers it did: in the first predator runs about 45% of kills were within a family, and the
hunters evolved into legless, big-eyed sit-and-wait cannibals. At 2.5 the predators kept their legs but died out by ~70k
ticks. Both changes are in `SimKernel.PhaseB` / `CARCASS_MEAT`.

**Nor from look-alikes, nor from the young.** Even with family off limits, a pack of hunters could live on each other's young: cousins aren't family, a newborn carries its birth energy plus half its parent's surplus, and its carcass weighed as much as an adult's. Eating one returned about twice what it cost, so the pack sat in one spot breeding and eating ("burial grounds"). Now nothing can bite an animal that looks like kin (colour within `KIN_CD`, the likeness herds and packs go by), so hunters have to hunt other kinds and prey that comes to look like its hunters is spared. And the meat an animal leaves grows with it: a quarter of an adult's at birth, all of it by 500 ticks (`SimKernel.Grown`).

Live play: `EvoReplayDirector` ticks the sim within `liveBudgetMs` per frame, a little ahead of the playhead, and
`ReplayData.PullLive` merges the new snapshots, births, deaths, story, events, plants and water each frame
(`ReplayData.Live.cs`). Newborns take their parent's species until the next background species analysis.

## Bodies that evolve while you watch

Creature bodies are built **in Unity, from genes**, while the replay plays. The preparation writes each
species' average genome every 1,000 ticks (`replay/genomes.bin`); at any moment a species is drawn from its genome
blended between the two nearest samples. When any gene has moved more than `morphStep` (0.02) the body is rebuilt
in the background (Burst jobs: ~10-250 ms on worker threads, never stalling a frame), so horns grow, colours drift
and new parts bud in gradually instead of jumping from one species to the next.

- Distant animals use a light body (`loCells` 64); species near the camera also get a detailed one (`hiCells` 180).
- `CreatureBuilder.cs` was ported from `build_groups()` in the old Python `creature3d.py`, and `CreatureMesher.cs` from
  `mesh.py` (both Python files are retired; these are now the originals).
- Runs prepared before genome curves existed fall back to the founder's genome, and older ones to the prepared meshes.

**Eyes.** Set into the skull so only a dome shows, mostly iris (a sliver of warm white at the edges, a dark ring round the iris, faint fibres), in natural colours: amber or gold on hunters; brown, hazel or green otherwise. Hunters have slit pupils, side-eyed grazers bar pupils like a goat's, the rest round ones; the upper lid is hooded, lower on hunters. Eyes on stalks stay round on their stalks.

**Part designs.** Each part family comes in several designs, all made of the same blended primitives:

| Part | Designs |
|---|---|
| Legs | padded, webbed, hoof, talon, column, jointed |
| Horns | swept, ram, antler, nose, lyre |
| Antennae | bulb, plume, club, whip |
| Wings | membrane, feather, insect |
| Tail | taper, club, fluke, stinger, plume |
| Fins | sail, rayed, lobed |
| Trunk | hose, proboscis, snorkel |
| Claws | pincer, scythe, mallet |
| Spikes | cones, plates, quills, studs |
| Shell | dome, banded, spiral, plated |
| Ears | fan, long, round, tufted |
| Frill | petals, shield, ruff |
| Leaves | oval, frond, pad |
| Gas sac | balloon, cluster, bell |
| Glow | spots, stripes, lure |
| Tentacles | plain, suckered, fronded |
| Jumping legs | frog, cricket |
| Digging claws | rake, spade |

`CreatureDesigns.Choose` picks one design per part from the genes. Each design scores how well it suits the body
(diet, size, fat, leg length, coat, water, armour, venom), plus a small fixed bias per lineage from the founder seed.
So long-legged grazers grow hooves and antlers, hunters talons and scythes, venomous many-legged animals stingers,
furry fliers feathers, armoured animals club tails. As genes drift, a lineage can cross over to another design.
Every design keeps its part's animation group, so all the motions below still apply. The followed animal's panel
lists its designs. The shapes are in `Runtime/CreatureParts.cs` and the choice rules in `Runtime/CreatureDesigns.cs`.

Every part animates (`limbMotion` on the creatures scales the idle motion):

| Part | Motion |
|---|---|
| Legs | Near the camera: IK steps (feet plant, swing in arcs, follow the ground, knees bend); paddle when swimming; dangle under a gas sac; tuck in when burrowed; fold away in the distance |
| Wings | Flap in flight; small wings (below flight size, 0.7) half-open and flutter while it runs (gliding) |
| Tail, trunk, tentacles, antennae, claws, side fins | Sway, curl, writhe, twitch, rise with the step, fan / paddle |
| Fluke tail | Horizontal flukes beat up and down (the body rocks against each beat when swimming); other tails sway side to side |
| Eye stalks | Look around independently |
| Ear fans | Slow turning, with a quick flick now and then |
| Leaves | Spread open to the sun when it stands still in daylight, fold when it walks |
| Gas sac | Breathing pulse. From size 1 the animal floats: hovers above land and water, bobbing, legs dangling |
| Digging claws | Scrape when standing still; burrowed animals sink under a mound of earth |
| Jumping legs | A leap plays as a hop arc with the legs kicking out (the replay flags every leap) |
| Filter mouth | The baleen jaw opens and sieves in water |
| Frill | Folded at rest, flares as it runs (and when it squirts ink) |
| Eggs (brood) | Jiggle as it walks |
| Root tendrils | Reach down into the ground when standing still, pull up when walking |
| Ink sac | A dark cloud billows out whenever it squirts ink (flagged in the replay) |
| Glow, heat pits | Glowing parts pulse softly |

Replay flags per animal: bit0 flying, bit1 mid-leap, bit2 squirted ink, bit3 burrowed, bit4 alarm call, bits 5-7 what it is doing (runs since Nov 2026: 1 eating from a plant, 2 eating a carcass, 3 drinking, 4 biting; `SimKernel.Act`, written for the replay only).

**Heads that reach.** The head (neck, skull, snout, mouth, eyes, horns, fangs, heat pits) is its own group turning at the base of the neck (`CreatureBuilder.SplitHead`); antennae, eye stalks, ears, trunk, filter jaw, tentacles and frill ride on it. When the replay says an animal is eating, drinking or biting, the viewer finds what it is going for (the fruit on the nearest plant, the nearest carcass, the water's edge, the nearest animal), the animal turns to face it, and the mouth reaches for it: nibbling at fruit, tugging and shaking at a carcass, lapping at water, snapping with a lunge at prey. A target lower than the neck can bend to dips the front of the body (the planted front legs bend under it). Otherwise heads look about while standing and nod with the stride.

**Posture** (`Runtime/CreaturePose.cs`). The body is laid out level, then balanced: the centre of mass (from the volume of every primitive, legs at their hips) has to sit over the feet. If it is ahead of the front feet (legs far back, a heavy head, a single pair), the body rears up about the front feet, up to near upright. The neck bends back so the head stays level, and the back and tail curve against the pitch. If it is behind the rear feet, it leans forward a little (at most 25°); otherwise it sits back onto whatever touches the ground first: its tail like a kangaroo, or short hind legs, which then plant. It never turns further than the point where the body would touch the ground. Every primitive and pivot is carried onto the curved spine, and the legs are built last under the posed hips. Lowered hips crouch. Legs lifted off the ground hang and swing (`PartInfo.dangle`, `LegFK`) instead of stepping. Bodies whose weight is already over their feet (most four-leggers) are unchanged. `CreatureBuilder.PostureOn = false` turns it off for comparing.

**Body layout** (`Runtime/CreatureLayout.cs`). Seven layout genes, appended to the end of the genome. Each runs -1..1, and 0 is the old fixed layout. Runs recorded before them read 0.
- `leg_spread`, `leg_bias`: how far apart the leg pairs stand, and whether the set sits forward or back. Legs far back make the body rear up through the posture solve, and one pair far back makes a biped.
- `neck_len`: long necks reach forward and up.
- `tail_len`: the rump runs on into a longer or shorter tapering tail end of the spine.
- `back_arch`: an arched or sagging back between the outermost legs.
- `body_len`: a longer, slimmer trunk at the same volume, with more spine nodes.
- `girth_bias`: a deep chest or heavy hips, which moves the centre of mass and so the posture.

A few rules apply to all of them:
- **What the sim sees:** only `body_len` matters to the sim. A long slim body loses heat, so it prefers warmer climates; it swims up to 20% faster and turns up to 20% slower. A short round body is the reverse (`SimKernel`, `BLEN_*`). The other six only shape the body and its posture.
- **Lineage taste:** each lineage also has a small fixed taste, hashed from the founder seed like the part designs' taste. Unrelated species with the same genes still differ in leg placement, neck, tail, arch, girth, and where wings, claws, gas sac, eggs and ink sac sit.
- **Sockets:** those trunk parts sit at sockets (u along the trunk, θ around it). Their design code still builds them at their old spot, then they are moved there. Jumping legs and digging claws follow the legs.
- **Bending:** the trunk, head and tail bend with the spine. Limbs move rigidly with the spot they grow from.
- **Player creatures:** `CreatureBuilder.Build(gene, seed, layout)` takes a hand-made layout instead (for player creatures).

Runs recorded before these genes still replay, but their `lineage.bin` (39 genes) can't be prepared again with this sim.

**Births and deaths** (from `replay/life.bin`, written by `--prepare-only`): newborns pop up from nothing with a sparkle;
killed animals are knocked over in a burst of red and sink away; starved ones slump down in a puff of dust; old ones lie
down as pale wisps rise.

**Water**: runs with random lakes and streams ship a signed-distance water map (`water.bin`); the terrain carves lake
and stream beds from it and a faceted water surface covers them. Older ring-lake runs still work.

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

## Evolved trees (L-system genomes)

`Runtime/Trees/` is a separate plant system, not yet wired into the planet sim. It is a port of `tree3d_v5.py` (spec: the *Plant Genome Handoff* doc). Each plant is a small genome that grows into a 3D tree:

- **Genome:** a rulebook for trunk and branch cells (`T>TBBF B>BL`), a trait block per cell type, spread, decay and azimuth, leaf-shape genes and aerial-root genes.
- **Growth:** the rules run for 10 passes, capped at 360 cells. Radii come from the pipe model.
- **Competition:** the trees compete in stands of ten for one shared light grid, and gripping aerial roots strangle neighbours' trunks.
- **Selection:** z(net energy) + z(seeds) + z(novelty). Nothing rewards height or shape directly.

| File | What |
|---|---|
| `TreeGenome.cs` | Genes, the starting genome, mutation |
| `TreeGrowth.cs` | `Grow()`: cells, positions, pipe-model radii, aerial roots. Deterministic, so a plant grows once at birth and is cached |
| `TreeEval.cs` | `Evaluate()`: leaf area, light, costs, stability, seeds; the shared light grid |
| `TreeStand.cs` | `Compete()`: strangling, then light, in one stand |
| `TreeEvolution.cs` | The selection loop, novelty, per-generation stats |
| `TreeExport.cs`, `TreeRunFiles.cs` | `specimens.json` in the reference viewer's format (open it with `evolved_trees.html`), `gens.csv`, `run_info.json` |
| `View/TreeMesher.cs`, `View/EvolvedTreesView.cs` | The vertex-coloured mesh, and a viewer that evolves the trees while you watch |

The core has no UnityEngine dependency, so it also builds as a plain .NET 8 program.

**Checked against the reference.** The starting genome grows the same tree as the reference export:
- the same 221 cells at the same positions, 3.52 m tall;
- trunk radius 0.285 m, wood volume 1.04, seeds 1.26, load 0.95, 14 roots.

Light alone is 242 against the reference's 238.5. The reference turns branches near the +x axis slightly differently, a difference too small to recover from its 3-decimal export.

The doc leaves out three things; they were read off the export:
- the length and woodiness of L and F (0.3 / 0, 0.2 / 0.1);
- leaf columns are binned by round-half-even;
- the zero-azimuth perpendicular is dir × x, or dir × z when dir.x > 0.9.

Under `TreeModel.Reference()` (the Python's rules), evolution reproduces the reference's runs: heights stop at 10-11 m, and every tree sits at the 360-cell cap. That height comes from the caps, not from physics.

**The physical model** (`TreeModel.Physical()`, the default) removes the set limits. Height comes out of physics and competition:
- **Growth length is a gene.** `TreeGenome.passes` starts at 10 and mutates by ±1. Decay may reach 1.
- **Wood carries its load.** Each segment bears the bending moment of everything above it: the weight's lever arm, plus wind drag on leaves and wood. Wind pressure rises with height as (y / 10 m)^0.3. Each segment thickens until `woodStrength` × r³ carries that moment. So height costs wood faster than linearly.
- **Toppling** compares the foot-of-trunk moment, weight plus wind, against the root plate.
- **Self-pruning.** After each pass, a branch at least 2 passes old is shed if it costs more than its leaves earn in its own crown's shade. Crowns sit on bare trunks, as in a forest.
- **Self-thinning.** In a stand, the tree furthest in deficit dies of shade, and the rest share its light. This repeats until every survivor pays its way. Without it, height escalates until even the winner runs at a loss.
- **A wrapping plot.** The stand is a 10-tree tile of continuous forest, 8 m square. Light columns and root reach wrap at its edges, so a crown can only spread into a neighbour's light. With the reference's open disc, edge crowns spread into free light, and cell count filled whatever cap was set.

The 60-pass and 4,000-cell limits are only compute guards. Tested over 400 generations on 4 seeds at kill cost 1000:
- Mean height climbs to 15-25 m by generation 100-200, then stays flat. The tallest trees reach 38-54 m.
- Neither guard binds: the 60-pass guard never, the cell guard for about 0.1-0.3 of 120 plants. The pass gene keeps drifting up (30-42) without adding height, because the extra growth is pruned.
- Wind makes up about 60% of the trunk-foot load.

Without wind, nothing stops height: trees passed 50 m and reached the 60-pass guard. A 12 m plot grows taller trees (20-24 m) with bigger crowns, but runs about 4 times slower.

Costs of the physical model:
- Shade kills about 80% of tree-rounds, so only a few trees end with positive net energy (the spec's "alive").
- Selection therefore ranks the rest by net energy. The reference tied them all at the minimum, which stopped selection whenever fewer than 5 lived.
- The unmutated starting tree topples in the wind. Generation 0 has only about 6 viable plants, but 93 by generation 2.
- Trunks are fat (0.8-1.1 m for 20 m trees), because the pipe model sizes them for big crowns.
- One generation takes about 0.3-0.8 s.

**Kill cost** (`TreeEvoConfig.killCost`, `-treeKillCost`). Each tree pays energy for every neighbour it strangles, split by its share of the pressure. Without it (0, the reference), strangling swings to winner-takes-all.
- **Reference model**, 250 generations: at 0, 4 seeds reached 72-99% strangled at the peak, and whole populations died. Costs of 50-250 still collapsed on some seeds. 400 held on all 6 seeds tested: 3-6% strangled on average, at least 73 of 120 alive.
- **Physical model**: trees earn more, so 400 let 7-27% be strangled. The default, 1000, keeps it at 2-6% on average. Swings still happen: one seed reached 54% at generation 150.

**Run it:**
- **Tools → Evolution Replay → Evolved Trees Viewer** makes `EvolvedTrees.unity`. Press Play to watch the trees evolve, and switch between the best tree and a stand. Drag to orbit and scroll to zoom. **Export** writes the run to `EvoRuns/`. The model is in the component's `config.model`.
- **Evolve Trees (headless)** runs 250 generations to `EvoRuns/trees_seed<N>_<time>/`.
- In batch mode, add `-quit` to each of these:
  - `-executeMethod EvolutionReplay.Editor.TreeMenu.RunBatch [-treeSeed 1] [-treeGens 250] [-treeKillCost 1000] [-treeNovelty 1] [-treePop 120] [-treeOut dir] [-treeName name]`
  - `TreeMenu.Shots -treeShotOut dir` renders PNGs. It needs graphics, so don't pass `-nographics`.

**On the planet** (`Sim/SimRun.Trees.cs`, `Trees/TreeForest.cs`; on by default, `-simLTrees 0` turns it off). Every tree-kind plant carries a `TreeGenome`, and its grown tree is the plant:
- **What the tree sets.** Height sets the sim's height gene, at 0.1 units a metre: a 20 m tree is 2 units, like the old trees. That decides what animals can reach, how far wind seeds fly, and how long it lives. Wood spikiness sets thorns, and fruit fluff sets wind.
- **Fruit.** Fruit cells, and how well the tree pays its upkeep, scale its fruit production.
- **Light.** Every 500 ticks, trees whose crowns overlap share a light grid on the sphere. A tree whose light doesn't pay its upkeep loses vigour and dies. Seedlings under 1,500 ticks are left out.
- **Inheritance.** A seed takes the parent's genome with mutation, so tree shape evolves on the planet.
- **Founders** come from a stand evolution of 150 generations (`-simTreeGens`). It takes about 70 s per seed once, then loads from `EvoRuns/_cache`.
- **Files.** `tree_genomes.bin` stores each tree's birth tick, slot and genome. The replay regrows each tree from it, and `EvoPlants` draws it: main wood and leaf cards far away, full tubes and blades within 45 units, a few built per frame.
- **Not changed.** Other plant kinds, including nut trees, keep their gene-built models.

Seed 1, 20,000 ticks:
- 820-920 grown trees throughout; mean height rose from 12 m to 20 m.
- 474 died of shade, and 2,459 were sown.
- The run took 107 s (186 ticks/s), against 274 ticks/s with `-simLTrees 0`: the trees cost about a third of the speed.
- The trees change the ecology too: 1,037 animals at the end, against 652 with the old trees. That's one seed only, so it's not yet clear why.
- `TreeShots.Run -evoRun <run> -evoOut <dir> [-evoTick 20000]` renders the trees from a recorded run.

**Still open:**
- Colour (discolour) does nothing, so it drifts freely.
- Leaves are points in the shading grid.
- Planet trees stand at least 1.8 units (18 m) apart, so few crowns overlap and light competition there is weak.
- The sim's own height gene still drives the other plant kinds' lifespans and reach.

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

## Social life

- **Kin and groups.** Animals recognise relatives by their looks and can sense where the nearest one is and which way their group is heading, so herds, flocks and packs can evolve. A crowd of relatives spoils attacks (safety in numbers), and an animal bitten by several hunters in the same moment is overwhelmed (packs hit harder).
- **Alarm calls.** A new brain output: a short, costly call that everyone nearby hears and can steer by. Shown as a pulsing ring of light (flag bit4).
- **Young.** For their first 500 ticks youngsters follow their parent and nurse from it. They are drawn small and grow up over that time.
- **Water that changes.** Lakes rise and fall on their own cycles, and small ones can dry up and fill again. Streams dwindle when their lakes run low. Dams (log piles) form on streams, flood a pond above and dry the channel below, then break.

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

## Skin, light and motion

- **Skin texture (shader).** Each body gets a mix of four skins from its genes, drawn per pixel in the creature's own space, with real bumps and shading but no extra triangles. Built for water (fins, filter mouth, legless) gives fish scales; wings give feathers; upright, well-padded or big-eared bodies get fur; sprawling, spiky, armoured or poisonous ones get lizard scales. Only skin gets it, not eyes, horns or shells. Detail fades with distance so it never shimmers (`Shaders/EvoSkin.hlsl`).
- **Glow lights.** Glowing animals near the camera light the ground, plants, water and their neighbours, strongly at night. Alarm calls throw a quick warm flash (`Shaders/EvoGlowLights.hlsl`, up to 64 lights).
- **Gait.** Legs cycle with the ground actually covered: one stride is about 4 × leg × sin(swing), so feet plant instead of skating. Tail, claws and body bob follow the stride, wings beat faster in fast flight, and fins and tails stroke faster when swimming fast.
- **Legs up close (IK).** Every leg design is split at the knee into a thigh and a shin (`CreatureParts.Shin`). Within `lodDistance` each foot follows its own stride: planted while the body passes over it, then a lifted arc forward, set down on the terrain under it (so feet step up and down slopes), with two-bone IK turning hip and knee to reach it. Four legs walk in lateral sequence and shift into a trot as they speed up; six or more walk in alternating tripods with a ripple running back; turning on the spot steps too. Each foot is planted in world space, so it stays put while the body turns over it, and a foot twisted out of place by a turn steps back under the body. At fast playback the stride lengthens (up to what the legs can reach) so feet keep planting. Bodies lean with the slope and sway over the stance leg, and animals standing still shift their weight now and then. Further out, the light bodies swing their legs with a simple knee bend, and past `legHideDistance` (70) the legs fold away and the body settles onto the ground (`EvoCreatures.LegIK` / `LegFK`, `legIK` to turn it off).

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
| Q | Rally call: your look-alikes within earshot follow you for 300 ticks (costs energy, 200-tick cooldown). Hold it for 1 s standing still to make a **home** there |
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

## Builds

GitHub Actions builds the player (`.github/workflows/build.yml`, GameCI on Linux runners) for three platforms.

| Platform | Download | Status |
|---|---|---|
| Windows 64-bit | `Galapagos-Windows64-<version>` | **Supported**: the only build that is tested |
| Mac | `Galapagos-Mac-<version> - Untested` | **Unsupported**: exported automatically but never tested. Not signed: right-click the app and choose Open, or `xattr -cr Galapagos.app` |
| Linux 64-bit | `Galapagos-Linux64-<version> - Untested` | **Unsupported**: exported automatically but never tested. Run `./Galapagos` |

**Releases.** Every push to `main` (except Markdown-only ones) is a release. Its version comes from the commit
messages since the last `v*` tag, which follow [Conventional Commits](https://www.conventionalcommits.org):

| Commits since the last release include | Bump | Example |
|---|---|---|
| `feat!:` / `fix!:` (any type with `!`) or a `BREAKING CHANGE:` footer | major | 1.4.2 → 2.0.0 |
| `feat:` | minor | 1.4.2 → 1.5.0 |
| anything else (`fix:`, `chore:`, ...) | patch | 1.4.2 → 1.4.3 |

The first release is 1.0.0. When the builds pass, the commit is tagged `vX.Y.Z` and a GitHub Release is published
with the three files; the version is also the game's `Application.version`. Pushing a `v*` tag yourself builds that
exact version.

**itch.io.** Each release is uploaded to [itch.io](https://christoffellis.itch.io/galapagos) with butler, and
the page keeps the last three releases in a fixed order: the channel `windows` holds the latest build,
`windows-previous-1` the release before and `windows-previous-2` the one before that (the same for `mac-untested`
and `linux-untested`). butler can't move or delete builds, so each release re-pushes the older builds one slot down
from their GitHub Release files (only the differences are sent). Set the uploads' titles and order once on the
itch dashboard; they stay. The number of slots is `ITCH_SLOTS` in the workflow. Needs the `BUTLER_API_KEY` secret
and the `ITCH_GAME` repo variable (`christoffellis/galapagos`).

**By hand.** **Actions → Build → Run workflow** builds any branch as `<next version>-pre.<commit>`, with no tag
and no release; tick *Upload to itch.io* to upload it too (into the latest slot, until the next release replaces it). Builds need
the `UNITY_EMAIL` and `UNITY_PASSWORD` repo secrets (a free Personal seat). A platform's first build imports
everything (about 20 minutes); later ones reuse the cached `Library`.

**Shaders.** `Editor/EvoShaderStripping.cs` keeps only the keyword combinations of `Evolution/VertexLit` the game
uses (all 1024 would take hours to compile). When code switches on a new combination of `_EVO_*` keywords, add it
there, or that material draws with the nearest kept variant in builds.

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
