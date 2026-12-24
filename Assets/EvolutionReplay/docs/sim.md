# The sim

How the evolution sim works: founders, diets, predation, brains, learning, toxic plants, colour vision, young and nests, species detection, social behaviour. Code: `Runtime/Sim/`.

Part of the [Evolution Replay docs](../README.md).

**Contents** (search for the label to jump to it):

- The sim
  - Founders
  - Scavengers and water dwellers
  - Appetite follows diet
  - Hunters gorge, then fast
  - Your home, and smashing nests
  - Site fidelity and colonies
  - The brain: inherited and lived
  - Toxic plants
  - Colour vision
  - Learning within a life
  - Predation, Nov 2026
  - Ethogram
  - Young, pregnancy and nests
  - Every part can evolve from the start
  - How species are found
  - No free lunch from family
  - Nor from look-alikes, nor from the young
- Social life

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

## Social life

- **Kin and groups.** Animals recognise relatives by their looks and can sense where the nearest one is and which way their group is heading, so herds, flocks and packs can evolve. A crowd of relatives spoils attacks (safety in numbers), and an animal bitten by several hunters in the same moment is overwhelmed (packs hit harder).
- **Alarm calls.** A new brain output: a short, costly call that everyone nearby hears and can steer by. Shown as a pulsing ring of light (flag bit4).
- **Young.** For their first 500 ticks youngsters follow their parent and nurse from it. They are drawn small and grow up over that time.
- **Water that changes.** Lakes rise and fall on their own cycles, and small ones can dry up and fill again. Streams dwindle when their lakes run low. Dams (log piles) form on streams, flood a pond above and dry the channel below, then break.
