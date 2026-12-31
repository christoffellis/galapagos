# Recreating language system evolutions in Galapagos

## Methodologies Considered

Communication is complex. There are multiple theories as to how language came to be, and it is likely that various combinations of the following methods led to early language adoption.

### Potential Early Language Theories

#### Non-verbal communication
In order to form a full picture of language creation, non verbal communication must be considered. It materializes in multiple ways, including 

- pointing, and gestures
- facial expressions
- body language
- alarm, distress and social calls
- variation of pitch in above calls

#### Onomatopoeia 

A simplistic way to communicate concepts a word does not exist for is to mimic the sound that it makes. In a primitive sense, the sound is already associated with the origin of the sound, and thus can be considered an easy path to communicating a single idea simplistically.

#### Sound association

In a case where a non audible item is to be described, sounds not currently associated with a concept can be used. This may start with a single individual using a specific sound to describe something, say a pot, to another member of it's species. The second member has a choice of accepting the newly associated sound for pot, or contest it, with a different sound. After some time, both members may agree on a singular sound to be associated, and thus mean the same thing in both members' frame of reference.

#### Emotional and Instinctive Vocalization

This is a natural carry over of an alarm call. Consider two scenarios.

##### Multiple Dangers

A member of a species finds themselves in an environment where multiple hunters may seek them at any stage. Should one of these hunters be seen, the member may vocalize a sound to alert others of his species that danger is nearby. The same animal may vocalize the same sound again for a different hunter species. In this case, the sound gives no information about what danger is present, and that can be understood to mean "danger" instead of a specific named animal, such as "lion".

### Applicable Theories for Galapogos

| *Theory* | *Overview* | *Planned Usage* | *Risk & Mitigation* |
| ------ | ----- | ------------- | --------- |
| *Non-verbal communication* | Current creatures have no communication skills, including gestures. Facial features aren't implemented, nor is body language. Only alarm calls are relevant here. | None | |
| *Onomatopoeia* | At time of this experiment, the sounds made by various creatures is rudimentary at best, and will thus not be used | None | |
| *Sound association* | This is the simplest, and will be strongly used. | Full | Limited sound vocabulary. How will sound be mimiced given that it's not present in the simulation |
| *Emotional and Instinctual Vocalization* | This falls into the same category as alarm calls and will not be used | None | |
| *Multiple Dangers* | This again is reliant on alarm calls and will not be used | None | |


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

| Rule | How it works | Value |
| --- | --- | --- |
| Speakers | Each keeps its own words and order habits | Amount of creatures per tribe |
| Tellings | Speaker and listener picked at random | 10n per night: 80 for 8 speakers |
| New word | Invented when the speaker has none | 2-5 syllables, unique |
| Agreement | A listener who doesn’t know the word is shown, and adopts it | every telling |
| Word order | Used order strengthens, others fade; strong ones are favoured | fade 0.97, weight cubed |
| Implied place | Left out when history makes it predictable | over 85%, after 20 sightings |
| Wear | A busy word may lose least vocal sound, if still unique | over 24 uses a night, 8% chance |

### Contact between tribes

Below is from a dry run before implementing in the Galapagos simulation. These values will not be scripted in the sim, and instead be at random when a tribe finds interaction appropriate.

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
2. Each digit is the half-built tally characte
