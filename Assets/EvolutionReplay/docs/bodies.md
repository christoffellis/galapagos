# Creature bodies

How bodies are built from genes and animated: the builder and mesher, part designs, eyes, heads, posture, layout genes, skin, gait and leg IK, births and deaths.

Part of the [Evolution Replay docs](../README.md).

**Contents** (search for the label to jump to it):

- Bodies that evolve while you watch
  - Eyes
  - Part designs
  - Heads that reach
  - Posture
  - Body layout
  - Births and deaths
  - Water
- Skin, light and motion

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

## Skin, light and motion

- **Skin texture (shader).** Each body gets a mix of four skins from its genes, drawn per pixel in the creature's own space, with real bumps and shading but no extra triangles. Built for water (fins, filter mouth, legless) gives fish scales; wings give feathers; upright, well-padded or big-eared bodies get fur; sprawling, spiky, armoured or poisonous ones get lizard scales. Only skin gets it, not eyes, horns or shells. Detail fades with distance so it never shimmers (`Shaders/EvoSkin.hlsl`).
- **Glow lights.** Glowing animals near the camera light the ground, plants, water and their neighbours, strongly at night. Alarm calls throw a quick warm flash (`Shaders/EvoGlowLights.hlsl`, up to 64 lights).
- **Gait.** Legs cycle with the ground actually covered: one stride is about 4 × leg × sin(swing), so feet plant instead of skating. Tail, claws and body bob follow the stride, wings beat faster in fast flight, and fins and tails stroke faster when swimming fast.
- **Legs up close (IK).** Every leg design is split at the knee into a thigh and a shin (`CreatureParts.Shin`). Within `lodDistance` each foot follows its own stride: planted while the body passes over it, then a lifted arc forward, set down on the terrain under it (so feet step up and down slopes), with two-bone IK turning hip and knee to reach it. Four legs walk in lateral sequence and shift into a trot as they speed up; six or more walk in alternating tripods with a ripple running back; turning on the spot steps too. Each foot is planted in world space, so it stays put while the body turns over it, and a foot twisted out of place by a turn steps back under the body. At fast playback the stride lengthens (up to what the legs can reach) so feet keep planting. Bodies lean with the slope and sway over the stance leg, and animals standing still shift their weight now and then. Further out, the light bodies swing their legs with a simple knee bend, and past `legHideDistance` (70) the legs fold away and the body settles onto the ground (`EvoCreatures.LegIK` / `LegFK`, `legIK` to turn it off).
