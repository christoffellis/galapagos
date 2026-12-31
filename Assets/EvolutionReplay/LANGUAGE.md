# Tribal language system

Part of the [Evolution Replay docs](README.md). Design handover, 29 Dec 2026, by Christo. Sits beside [the tribal stage](TRIBAL.md).

Status: **planned**. Prototyped in Python; not yet in the game.

Each tribe grows its own language from the things its creatures need to tell each other. The sim feeds the language, and for now the language never changes the sim.

This is a handover for building the system into the Unity sim. Build in this order: core language, word history, growth stages, mixed words, detail words, voices, the language screen, then writing (phases 2 to 4).

## Goal and rules

- Language lives at tribe level. The creature stage and its brains are untouched.
- Biology decides which sounds a tribe can make.
- A creature only speaks when the listener is missing information.
- Words, word order and omissions come from use, and wear with time.

## The loop

![Diagram: Events become language, and nothing flows back (language loop · 5 steps)](../../docs/images/language-loop.png)

Biology sets each tribe’s sounds once, then steps two to five repeat every in-game day.

## Sounds from biology

Body traits filter the sound pool, then each tribe picks its favourites from what is left.

| Setting | Value in the prototype |
| --- | --- |
| Consonant pool | p b m f w t d n s l r k g h |
| Need lips (removed for beaks) | p b m f w |
| Vowel pool | a e i o u |
| Per tribe | 6 consonants, 3 vowels |
| Optional ending | none, n, k or s (rarer than open syllables) |
| Favouring | random weight per sound |
| Borrowed words | unfamiliar syllables swapped for the tribe’s own |

## Language rules and numbers

These are starting values to tune, not tested optimums.

| Rule | How it works | Value |
| --- | --- | --- |
| Speakers | Each keeps its own words and order habits | 8 per tribe |
| Tellings | Speaker and listener picked at random | 2n(n−1) per night: 112 for 8 speakers |
| New word | Invented when the speaker has none | 3 syllables, unique |
| Agreement | A listener who doesn’t know the word is shown, and adopts it | every telling |
| Word order | Used order strengthens, others fade; strong ones are favoured | fade 0.97, weight cubed |
| Implied place | Left out when history makes it predictable | over 85%, after 20 sightings |
| Wear | A busy word may lose its last syllable, if still unique | over 24 uses a night, 8% chance |

### Contact between tribes

These come from the two-tribe prototype and are not yet in the orchestrator one.

| Setting | Value |
| --- | --- |
| Tribes meet | day 60 |
| Neighbour talk heard | 0.08 of own talk |
| Chance to borrow a word heard | 2% per day |
| Sound mutation | 0.3% per word per day |
| Odd word order in a sentence | 3% |

## One telling, step by step

1. Take a queued event: what, thing, place, plus any details.
2. Pick two different speakers at random: one talks, one listens.
3. The talker picks a word order, favouring ones with more weight (weight cubed).
4. Drop the place if it matches the usual place for that event over 85% of the time.
5. For each remaining concept, the talker uses its word, or invents a unique 3-syllable one.
6. The listener adopts that word. It counts as understood if the listener already had it, or a longer form of it.
7. Both speakers fade all order weights by 0.97, then add 1 to the order used.
8. Record the event’s place in the history, and count each word used.

At the end of the day, each concept used over 12 times has an 8% chance to wear. Pick one speaker’s word, cut its last syllable if the result is unused, and give it to everyone who had the old word.

### Word history

Store this at the moment it happens, because it can’t be reliably rebuilt later.

| Record | Fields | Used for |
| --- | --- | --- |
| Word born | concept, syllables, day, how it arose, parent word or words | etymology lines |
| Daily adoption | concept, day, each word’s share of speakers | rivalries |
| Implied | sentence, day it began, or cleared if it stops | unsaid markers |

## Detail words

Details are optional words, added only when they tell the listener something. All use the same lexicon and wear rules as core words.

| Group | Words | Added when | State |
| --- | --- | --- | --- |
| Family | mate, child, mom, dad, brother, sister | a relative of the talker is involved | prototyped |
| Colour | red, black, green, brown | the colour is unusual | prototyped |
| Number | one, few, many | count matters | words only |
| Size | big, small | size matters | words only |
| Time | before, now, soon | the event isn’t current | words only |
| Negation | no | something is missing | words only |
| Evidence | I saw, I heard | first-hand or passed on | words only |
| Pointing | here, there, far | by distance from the talker | words only |
| Urgency | quickly | threat or starvation | words only |
| Possession | my, their | ownership matters | words only |
| Questions | where, who | the listener lacks a detail | words only |
| Linking | because, then | two events connect | words only |
| Social | hello, thanks, elder | meetings, gifts, rank | words only |
| Hesitation | um | the leading word has under 75% of speakers | rule only |

*Words only* means their wear has been simulated, but no event triggers them yet.

- A colour is skipped when one colour makes up over 85% of sightings of that thing, after 10 sightings.
- Family and colour words sit before or after the word they describe. Each speaker learns which side.
- Placement for the other groups is still to be designed.
- Unlock groups as the tribe progresses, so the language visibly grows.

## Growth stages

A tribe shouldn’t start with full sentences or a name for everything. Once the core works, these rules replace its full three-part sentences and its 85% rule for dropping the place.

| Stage | Behaviour | Unlocks when | State |
| --- | --- | --- | --- |
| 1. Calls | an alarm call and a want call | from the start | prototyped |
| 2. Names | a thing gets its own word | the tribe has met it 8 times | prototyped |
| 3. Pairs | a second word is added | a listener guesses wrong | prototyped |
| 4. Order | pairs settle into a habit | pairs are used | prototyped |
| 5. Grammar | a busy word wears into a marker, such as “later” | heavy use | idea only |
| 6. Mixed words | new things are named from old words | something unnamed appears | prototyped separately |

- The listener guesses the most common event that fits the words heard.
- A speaker starts with one word per event, and adds another only after a wrong guess.
- Now and then (3% of successful tellings) a speaker tries leaving one out again.

## Mixed words

1. Give each new thing two or more links to old ones, ideally from what it is made of or where it is found.
2. A speaker without a name for it picks two of those words, in either order.
3. Listeners copy it. A commoner name can win over a speaker’s own.
4. A busy compound wears down syllable by syllable, never into another thing’s word.
5. A compound can later be part of a newer one.

| Day | Word | From |
| --- | --- | --- |
| 40 | loweso-likili | stone + wood = spear |
| 87 | lo-li | the same word, worn |
| 90 | loli-liko | spear + predator = hunt |
| 95 | loli-li | hunt, worn |

In the prototype the links are chosen by hand.

## Word lineage

Tapping any word opens its family tree, top to bottom, so it fits a phone screen: root words, each combination, then each worn form with its day. Words borrowed from another tribe join as a side branch.

Every new form needs one record: the word, its day, how it arose (coined, worn, mixed or borrowed) and its parent word or words.

## Porting to Unity

Port `sounds.py` and `orchestrator_sim.py` first, as plain C# classes with no MonoBehaviour. The only link to the game is a one-way event call.

```csharp
public enum Slot { What, Thing, Place }

public readonly struct WorldEvent {
    public readonly int What, Thing, Place; // concept ids
}

public class Speaker {
    public Dictionary<int, List<string>> Words;   // concept -> syllables
    public Dictionary<string, float> OrderWeights; // e.g. "WTP"
}

public class TribeLanguage {
    public Voice Voice;            // built from body traits
    public Speaker[] Speakers;     // 8 representatives, not every creature
    public void Report(WorldEvent e) { } // queue only, never writes to the sim
    public void EndOfDay() { }           // run tellings, then wear
}
```

- [ ] Port Voice and check that beaked tribes never produce lip sounds
- [ ] Port the tellings and wear, using a seeded System.Random
- [ ] Call Report from the orchestrator’s task and sighting events
- [ ] Show the sentences in a debug panel or speech bubbles
- [ ] On a tribe split, deep-copy every speaker into the new tribe
- [ ] Add contact and sound mutation

**Done when**

- The same seed gives the same language twice.
- Running it changes nothing in the sim.
- Common words end up shorter than rare ones.
- No two concepts in a tribe share a word.
- A usual place drops out of speech, and an unusual one is still said.

**Reference prototypes** (Python, from the design chat; hand them over with this doc)

| File | Covers |
| --- | --- |
| `sounds.py` | body-limited sound sets |
| `orchestrator_sim.py` | core tellings, implied words, wear |
| `detail_sim.py` | family and colour words |
| `extras_sim.py` | wear histories for the other detail words |
| `contact_sim.py` | two tribes, borrowing and mutation |
| `ui_etymology.py` | recording word ancestry (also see `stages_sim.py` for growth stages and `compound_sim.py` for mixed words) |

## Voices

Use one audio clip per syllable and stitch them at runtime, so no AI model ships with the game.

- The pool gives 70 open syllables, or 280 with the n, k and s endings.
- Record the clips, or generate them once with a small local voice model and check its licence.
- Trim silences and overlap neighbouring clips by about 20 ms.
- Give each tribe a pitch and speed, with slight variation per creature.
- Raise pitch at the end of questions, and clip warnings short.

## Language screen

A 16:9 screen, one tribe at a time. [Working mock](https://claude.ai/artifact/8piFABugy1q3KCNufnzri3) (core words only; detail words aren’t on it).

| Area | Shows | Interaction |
| --- | --- | --- |
| Left menu | top 5 sentences, share of talk, length-over-time bars | pick a sentence |
| Top | the sentence as said on the chosen day | follows the day |
| One row per word | a line per syllable, ending when it is lost | hover or drag to change day |
| Under each row | share of the tribe using that word family | follows the day |
| Right of each row | competing words and their shares | follows the day |
| Bottom | day slider, stretched for early days, and Play | scrub or animate |

## Phase 2: written signs

A sign starts as a picture of the thing, is limited by the writing tool, then gets easier to write with use. Every sign is a list of separate line and curve strokes.

### From 3D model to strokes

1. Render the model in flat black from the tribe’s usual viewpoint (side, above, three-quarter).
2. Trace the edges with `img2svg.py`. Strokes break at sharp corners or after a long bend, longest first. Raise `--detail` for simpler shapes.
3. Apply the tool’s limits and the tribe’s habits.

For creatures built from parts, one stroke per body part kept them easier to tell apart than pieces of outline.

| Difference between tribes | Effect |
| --- | --- |
| What they notice | which feature gets drawn: ears, teeth or tracks |
| Viewpoint | the shape that gets traced |
| Tool | stick on clay: straight lines, 4 strokes at first. Brush on hide: curves, 5 strokes |
| Body and habit | lean, direction, favourite strokes |

- A commonly shared stroke, such as a ground line, can go unwritten.
- New things can combine an existing sign with a small accent taken from another.
- Signs within a tribe must stay distinct. Signs from different tribes may overlap.

### Effort and drift

| Cost | How it is scored (300-pixel square) |
| --- | --- |
| Ink | total stroke length / 100 |
| Direction | strokes against right-and-down cost more, weighted by length / 60 |
| Pen lifts | 1 each time the pen goes down, plus travel distance / 150 |
| Parallel lines | 0.4 per pair within 12 degrees |

One sign at a time gets one small change: drop, reverse, reorder, join, merge or straighten a stroke. Keep it only if all three hold:

- effort falls
- the shape moves by no more than 9 (`STEP`)
- it does not get closer than 17 (`APART`) to another sign, or closer than it already is if under that

In the prototype, signs mostly settled after about 400 changes. Picking busy signs more often would leave rare ones more picture-like (not yet built).

### Surfaces and loops

The surface a tribe writes on decides whether its script turns angular or round (`circle_sim.py`).

| Surface | Allowed | Result in the prototype |
| --- | --- | --- |
| Stick on clay | straight lines only | angular signs |
| Brush on hide | lines, curves and loops | a mix of straight and curved strokes; a loop only on the tree, whose crown is round |

On hide, effort is scored differently from the table above:

- A line and a curve cost the same ink per length. A loop has no direction penalty.
- Each time the pen goes down costs 2.5. A joined change of stroke costs 1.2 on hide and 0.3 on clay.
- A curve may turn at most 110 degrees. Anything sharper stays a corner.
- A brush never flattens a bend that is already there.
- Direction is judged by each stroke’s start and end only.
- **A loop is only for something already round.** The strokes must cover 10 of 12 sectors around their centre, stay close to a true oval, and be at least half as narrow as they are long. One loop per sign.
- Look for round parts before the sign starts to drift, so they aren’t broken up first.
- `STEP` is 14 and `APART` is 20. Flecks shorter than 45 pixels are dropped.

**Telling loops apart:** two looped signs must differ in the number of loops or in which sides carry marks (above, below, left, right, inside). The rarer sign gains as few marks as will do it. The prototype applies this once, after drifting; in the sim, check after every change.

### Rebus

A word with no picture is written with pictures that sound like it. In the prototype, need (*hihi*) is written with the bird (*hihin*).

- If one picture’s word sounds almost the same as the whole target word, use it alone.
- Otherwise use one picture per syllable, standing for the first syllable of its word.
- Sounds made in the same part of the mouth count as near, such as *p* and *b*.
- If nothing is close enough, the word can’t be written yet.
- Still to solve: a reader can’t yet tell whether a bird means bird or need. A small marker sign would fix it.

### Numbers and tally notches

The base comes from the body: the number of fingers on a hand, taken from the creature.

| Stage | 7 fish (5 fingers) | What triggers it |
| --- | --- | --- |
| Draw each one | seven fish | start |
| One notch each | fish and 7 notches | enough strokes saved |
| Bundle a hand | fish, a crossed bundle, 2 notches | long rows get miscounted |
| Sign for a hand | fish, V, 2 notches | enough strokes saved |
| Sign for a hand of hands | a new sign for 25 | enough large counts |

**Built-character tallies.** Notches in a row are the Roman way. A tribe can instead build one character, a stroke per count, as China does with 正. This replaces the notch and bundle stages in the table.

- The character has one stroke per finger on a hand.
- Strokes alternate across and down, each touching what is already there, and fill a square.
- A count is the full characters, then the partly built one. With 5 fingers, 7 is one full character and the first two strokes.
- Each tribe invents its own. The prototype picks the best of 4,000 random tries for filling the square, mirroring and a firm base.

Prototype: `block_tally_sim.py`.

Counts in the prototype are random and grow over time. In the sim they should come from real stores, herds and kills. Prototype: `rebus_numbers_sim.py`.

**Joined numerals.** A later stage, like Chinese 二十 (two tens): a small count stacked on a bigger sign multiplies it, and signs side by side are added. With 5 fingers, 68 is (2 over the 25 sign) + (3 over the hand sign) + 3 notches.

A tribe should adopt it once repeated signs are common. It saves strokes from about three repeats; at two it breaks even or nearly so. Prototype: `joined_numbers_sim.py`.

**Fused numerals.** Very common counts become single symbols, as Chinese 廿 (20) did from two tens.

1. Cut the count’s notches straight through the bigger sign.
2. Let the fused sign drift towards less effort, like any letter.
3. Block any change that brings it too close to another numeral.

After enough wear a reader can no longer work the number out from its parts and has to learn it. In the sim, only fuse counts that are written often, so each tribe ends up with different ones. Prototype: `fused_numbers_sim.py`.

## Phase 3: letters for sounds

1. Give each consonant the sign of a thing whose word starts with it. Common things claim first.
2. A consonant with no such thing borrows the sign of one made in the same part of the mouth, plus a ring.
3. The bare sign uses the tribe’s commonest vowel. A dot above or a line below marks the other two.
4. A tick at the top right marks a syllable ending.
5. Spell each word one syllable at a time, and check that it reads back exactly.

Evolve only the signs chosen as letters, with `APART` at 26. The prototype used a freshly made set of words; in the sim, use the tribe’s own.

## Phase 4: compound characters

When wear makes two words sound the same, writing tells them apart the Chinese way: a meaning part on the left and a sound part on the right, sharing one square.

| Word | Sound | Meaning part |
| --- | --- | --- |
| deer | mu | animal |
| fire | mu | heat |
| bird | hi | animal |
| need | hi | action |

- Meaning parts are a small set of worn pictures, one per kind of thing.
- Add a meaning part only when two words would otherwise be written alike.
- In the prototype, words were cut to one syllable to force these clashes, and the action sign was drawn by hand.

### Joined signs: two pictures, one new idea

Parts are squeezed into one square block, and the result means something neither part did.

| Rule | Example |
| --- | --- |
| Repeat for many | two trees: thicket; three: forest |
| Position carries meaning | sun over hill: dawn |
| One inside another | fire under a roof: home |
| Two things make an action | fish beside fire: catch |
| A mark points at a part | line under a tree: root; over it: treetop |

In the sim, a pair becomes a candidate when two things are often told together and the idea has no sign yet. In the prototype (`joined_signs_sim.py`) the pairs are picked by hand, and each part is worn down on its own before joining.

## Final letters and digits: the writable rules

Use this section for the finished scripts. Where it differs from the letter, vowel-mark, borrowed-sound or number rules above, this one wins. Prototype: `real_script.py`.

Instead of wearing a picture down stroke by stroke, list every letter the tool can make, then pick a whole alphabet at once. Each pick balances likeness to its picture, effort, and distance from the other letters.

### Tools

| Tribe | Writes with | Strokes allowed | Why |
| --- | --- | --- | --- |
| River | brush on hide | lines and curves | a brush prefers to sweep |
| Hill | chisel on stone | straight lines, any angle | curves are slow to carve |
| Forest | knife on wood | upright and slanted only | flat cuts vanish into the grain |
| Marsh | reed on clay | upright and flat wedges | the reed is pressed, not dragged |
| Coast | needle on leaf | curves and rings only | straight scratches split the leaf |

### Letter rules

1. Every letter fills the same box, 2 wide by 3 high, on a 3 by 3 grid of points.
2. One to three strokes, all touching. No specks and no floating parts.
3. Common sounds get quick letters. Rare sounds get three strokes.
4. No bare slash as a letter. The single upright is kept for the number 1.
5. No letter may be another one turned round, mirrored, or only wider.
6. Corners must be clear: no joins under 30 degrees and no bends so slight they look straight.
7. Leave air between strokes that run side by side.
8. Reuse strokes the alphabet already has, so it looks like one family.
9. The commonest vowel is unmarked. The other two use one mark, always the same shape, above or below the letter.
10. A closing sound is a short stroke that drops below the line on the right.
11. A sound with no picture takes a similar sound’s letter and adds or changes a stroke. No rings.

### Digit rules

1. Count in one hand, or in both hands if a hand has fewer than five fingers.
2. Each digit is the half-built tally character written in one quick movement, so it is one sign and never a pile of strokes.
3. Position gives the size, biggest first. The vowel mark at mid-height holds an empty place.
4. No digit may look like a letter.

With five fingers, 68 is written 2, 3, 3 and takes 6 strokes instead of 68.

### Drift: letters and digits keep changing

The alphabet picked above is only the starting point. It must keep drifting for as long as the tribe writes. Prototype: `drift_sim.py`.

At each step, pick one letter or digit and try one small change:

1. Add, drop or swap a single stroke, using only strokes the tribe’s tool can make. The new shape must still resemble the old one.
2. Reject it if it breaks a letter or digit rule, or brings two signs too close together.
3. Reject it if another sign has ever had that shape. Otherwise old writing would be misread: in one test, Hill’s 3 took over the old shape of its 4.
4. If it is quicker to write, it catches on. If it is a little slower, it sometimes catches on anyway, as fashion.

What steers it:

- **Forgetting the picture.** At first a letter is held close to its picture. That pull fades (`FORGET`, 250 steps), so letters become abstract.
- **Use.** Effort counts more for common sounds, so their letters stay quick.
- **Fashion.** `LOOSE` (0.05) sets how often a change that isn’t an improvement catches on. At 0.12, River changed too fast and its letters got harder to write.

| Tribe | Signs still unchanged after 1,000 steps | Read correctly, start to end |
| --- | --- | --- |
| River | 1 of 9 | 94% to 93% |
| Hill | 3 of 12 | 94% to 95% |
| Forest | 4 of 10 | 93% to 92% |
| Marsh | 4 of 9 | 89% to 92% |
| Coast | 4 of 10 | 98% to 95% |

In the sim:

- Tie steps to how much a tribe writes, not to days. A tribe that rarely writes should drift slowly.
- Save each sign’s shapes with their dates. The language screen can then show a letter’s history the way it shows a word’s.
- Anything already carved keeps the shapes of its day, so old inscriptions look old.
- When a tribe splits, copy the alphabet and let each half drift alone.
- The numbers 1 and 0 don’t drift in the prototype, because they are too simple to change safely.

### The critic

A simulated reader sees 40 sloppy copies of every syllable, with no context, and names the closest one. The reader must not use the letter’s sideways position, or it will pass bare slashes that no person could tell apart.

| Pass | Read correctly | Effort per letter |
| --- | --- | --- |
| Worn pictures (before) | 82% | 1.27 |
| Same-size box | 58% | 1.91 |
| Reader rule added | 86% | 1.71 |
| Hurry rule added | 85% | 1.01 |
| Bigger, steadier marks | 94% | 1.33 |
| Rare letters get detail (final) | 93% | 1.35 |

The score alone is not enough. The hurry pass scored well while looking like a row of slashes, so look at the letters after every rule change.

## Births, deaths and word order that matters

This replaces the earlier rule where word order had no effect. Prototype: generations\_sim.py.

- One night has 2n(n−1) conversations, where n is the tribe size: 1,740 for 30 creatures.
- An event has a doer, a receiver and an action. When both sides could be the doer (“wolf chase child”), the listener has only the order to go on.
- The listener guesses from their own order habit, is then told what happened, and adjusts. Newborns adjust ten times faster than adults.
- Creatures live about 3.5 nights (2.5 to 4.5). A newborn only listens on its first night, then speaks as an adult. It starts with no words and no order.
- Every creature has a slight built-in leaning: doer first, and to a lesser degree action last. Set it to 1.0 to switch it off. It steers which order wins, so it is a design choice and not a discovery.

| 100 tribes, 100 nights | Settled on one order | Typical night |
| --- | --- | --- |
| Births and deaths | 100 of 100 | 4 |
| Plus the built-in leaning | 100 of 100 | 3 |

In this first births-and-deaths prototype words never changed. The next section adds the rules that change them.

Still missing: parents teaching their own young, reporting only what the listener does not know, a push towards doer, action, receiver when both sides are animate, and grammar words worn down from ordinary words.

## Trickle, sound change, a grammar word and forgetting

Prototype: language\_sim.py, built on generations\_sim.py. All numbers are starting settings to tune.

- Talk: conversations per night are a multiplier times 2n(n−1).
- Trickle: nothing is named until the tribe has met it 20 times. Then at most one new word a night, half the nights, coined by one adult. Stone appears from night 25 and fire from night 40.
- Unnamed things are left out of a sentence.
- Sound change: on 4% of nights a new habit starts, such as s said as h. Newborns after that apply it to every word they hear, including the grammar word.
- Grammar word: after being misunderstood, a speaker is more likely to add a short word marking the doer. Listeners who know it do not need word order. It starts as a pointing sound.
- Forgetting: each night without hearing a word weakens it (60% remains). A word nobody keeps is lost and can be coined again, differently.

| 20 tribes of 30, 100 nights | Words at night 100 (of 20) | Who did what understood | Order settled |
| --- | --- | --- | --- |
| Talk ×1 (1,740 a night) | 20 | 97% | 20 of 20 |
| Talk ×0.25 (435) | 18.6 | 87% | 0 of 20 |
| Talk ×0.05 (87) | 2.2 | 52% | 0 of 20 |

Settled means 90% of adults agree and 90% is understood, five nights running.

Tribe size (4 to 16 in the sim): set talk as 40 × n conversations a night, so each creature hears about 40. That is 160 for a tribe of 4 and 640 for 16. In tests of 30 tribes each, about 30 to 40 heard a night gave 95% or better understanding at every size. Plain 2n(n−1) gives 24 a night at size 4, where only 7 words survive and 55% is understood. A tribe of 4 can also have a night with no adults.

## Writing prototypes

| File | Covers |
| --- | --- |
| `img2svg.py` | black and white image to strokes |
| `glyph_sim.py` | tool limits, shared strokes, accents |
| `culture_sim.py` | tribes choosing different features |
| `outline_sim.py`, `salience_sim.py` | viewpoints and telling strokes |
| `critic_sim.py` | scoring for readability and uniqueness |
| `effort_sim.py` | effort score and drift |
| `script_sim.py` | sound letters and spelling |
| `blocks_sim.py` | compound characters |

The automatic readability score can be fooled by shape overlap, so have people check the signs.

## What the prototypes showed and open gaps

In the orchestrator run, understanding rose from 10% on day 1 to 100% by day 50.

| Event | Day 1 | Day 200 |
| --- | --- | --- |
| Need water at the river (usual) | niwiwi wuwisnu mikuli | nu mi |
| Need water in the hills (unusual) | niwiwi numismi mikuli | nu wiskiswu mi |

- The language stops changing after about day 50. Newcomers, mutation or contact should keep it moving.
- Each concept has its own word, so sentence structure is assumed rather than discovered.
- “Understood” only checks that the listener knows the same word; it doesn’t guess from context.
- Questions, warnings and stories exist only in the scripted mock (`conversation.py`).

The stage and mixed-word prototypes have their own gaps: the naming threshold and starting calls are fixed rules, and a few short words can end up sounding the same.
