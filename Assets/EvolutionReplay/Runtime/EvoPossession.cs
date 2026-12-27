using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Live play: the player takes over one animal. Its five brain outputs (turn, speed, bite, fly, call) come
    /// from the keyboard instead of its network (SimKernel.ctrl*); everything else is the sim's: it still has to find food
    /// and water, pays for every step, can be hunted, and dies like anyone else.
    /// The game is a bloodline (EvoLineage): when you die you live on as one of your young nearby, or (none near) as
    /// another of your kind. Bodies change only by the sim's random mutation and by whom you breed with; the field
    /// journal (EvoJournal) keeps the road toward a kind that could settle.
    /// Keys: W walk (Shift: run) · A / D turn · click the ground: go there (Shift or double click: run) · F eat (from the plant in front, while it has fruit) · Space bite (beside a nest that isn't yours: smash an egg) · R fly / land · X alarm call · B breed (or, not fed enough,
    /// switch breeding between on its own and by hand; near a willing partner B mates with it) · Q rally call (hold, standing
    /// still: make a home here) · Tab back the next of your young nearby (hold: become it, once grown) · Enter or Esc let go.
    /// While it's taken over the world is drawn from the sim's present (Sample), not from replay snapshots, so the keys
    /// show on the very next tick.</summary>
    public sealed partial class EvoPossession
    {
        public int id = -1;
        int slot = -1;
        bool wantFly;
        public bool Active => id >= 0;
        /// <summary>The keys do nothing (the game's opening is playing).</summary>
        public bool frozen;
        public readonly List<string> notices = new List<string>();      // banners for the director (it drains them)
        public string notice { set { if (value != null) notices.Add(value); } }

        public readonly EvoLineage line = new EvoLineage();
        public readonly EvoJournal journal = new EvoJournal();
        public readonly EvoQuests quests = new EvoQuests();                 // the first steps, to the den and the creator
        public readonly EvoLimbLevels levels = new EvoLimbLevels();         // what use has taught each limb (the bloodline's)
        public readonly EvoCreatorDesign design = new EvoCreatorDesign();   // your design (the den creator): you are remade in it
        SimRun hooked;                                                       // the run whose births we watch
        // custom shapes (looks only, CreatureBlueprint) by animal id: the young you parent get yours exactly (your design's,
        // if one is waiting); any other young blends its parents' (your line weighing more) and drifts a little. Animals not
        // listed have none.
        public readonly Dictionary<long, CreatureBlueprint> shapes = new Dictionary<long, CreatureBlueprint>();
        // the young you parented (mother or father), by id -> your id then: they take after you exactly (your limb genes and
        // your shape, OnBirth) and are drawn in your body while you are that parent (Bodies)
        readonly Dictionary<long, int> myYoung = new Dictionary<long, int>();
        public CreatureBlueprint showShape;                                  // the den studio: draw you with this shape
        float shapesAt;
        readonly Dictionary<int, CreatureBlueprint> speciesShape = new Dictionary<int, CreatureBlueprint>();
        public CreatureBlueprint ShapeOf(long animalId) => shapes.TryGetValue(animalId, out var b) ? b : null;
        float levelsAt;
        public int species = -1;                  // the host's species (heirs are found among it)
        public string gameOver;                    // set when your kind is gone
        public int backedId = -1;                  // the young one you've picked out with Tab (favoured as heir)
        double lastX, lastY, lastZ;                // where the host was (for finding an heir after it dies)

        const double Walk = 0.6, Run = 1.0, Turn = 0.8;

        /// <summary>Find the animal in the sim (it has to be alive now, at the sim's newest tick) and take it over.</summary>
        public bool TakeOver(SimRun run, ReplayData data, int animalId)
        {
            ref var k = ref run.k;
            for (int i = 0; i < SimKernel.MAXN; i++)
            {
                if (!k.alive[i] || k.ids[i] != animalId) continue;
                Release(run);
                gameOver = null;
                TakeSlot(run, data, i);
                return true;
            }
            notice = $"#{animalId} isn't alive any more";
            return false;
        }

        /// <summary>Become the animal in this slot (an heir, a grown young one, or the first you take over).</summary>
        void TakeSlot(SimRun run, ReplayData data, int s)
        {
            DropHeld(run);                            // a new body: what the old one held falls where it was
            EndMove();
            ref var k = ref run.k;
            bool manual = k.ctrlBreedManual;          // the breeding mode carries over to the heir
            id = (int)k.ids[s]; slot = s; wantFly = k.flying[s];
            k.ctrlOn = true; k.ctrlSlot = s; k.ctrlId = id; k.ctrlBreedManual = manual;
            Neutral(ref k);
            curTurn = curSpeed = 0;
            species = data.SpeciesOf(id);
            line.Adopt(id);
            if (backedId == id) backedId = -1;
            prevPreg = k.preg[s] > 0; prevNest = k.nestOf[s] >= 0;
            Remember(k);
            // a new body: the design starts over from it (an unborn design was never paid for)
            if (design.HasBase && design.parentId != id && design.AnyChange && design.born == 0) notice = "Your design for your young went unused: its points are kept";
            if (design.parentId != id) design.Reset(ref k, s, ShapeOf(id));
            hooked = run; run.onBirth = OnBirth;
            everLit = tribes.fireKnowers.Contains(id);   // what it knows is its own (EvoTribes.Knowledge)
            if (guest) became?.Invoke(id);
        }

        /// <summary>Watch the run's births without taking anyone over, so custom shapes pass to young (a spawned species'
        /// shape lives on before the player is anyone). Taking an animal over hooks it anyway.</summary>
        public void Watch(SimRun run) { if (hooked != run) { hooked = run; run.onBirth = OnBirth; } }

        /// <summary>A birth in the sim (mother: her slot, -1 for a hatchling): young of the design's maker get the design (and
        /// the first one pays for it); every young gets its custom shape from its parents'.</summary>
        void OnBirth(int s, int mother)
        {
            if (hooked == null) return;
            ref var k = ref hooked.k;
            long cid = k.ids[s], mid = k.parent[s], fid = mother >= 0 ? k.pregMateId[mother] : -1;
            // yours (you the mother or the father): it takes after you, not the mate. Your limbs exactly (their genes copied
            // from you, unmixed and unmutated: what they look like and what they can do) and your shape exactly (no drift)
            bool mine = id >= 0 && (mid == id || fid == id);
            bool designed = design.HasBase && (mid == design.parentId || fid == design.parentId) && design.AnyChange;
            if (mine)
            {
                myYoung[cid] = id;
                CopyLimbs(ref k, s);
            }
            var sh = designed ? (design.ShapeChanged ? design.shape.Clone() : ShapeOf(design.parentId)?.Clone())
                   : mine ? ShapeOf(id)?.Clone()
                   : CreatureBlueprint.Inherit(ShapeOf(mid), fid >= 0 ? ShapeOf(fid) : null, new System.Random((int)(cid * 7919 + 17)));
            if (sh != null) { sh.line = sh.line || designed || mine; shapes[cid] = sh; }
            if (mine && !designed) hooked.DerivedManaged(s);
            if (!designed) return;
            int first = design.born;
            int[] owed = new int[LimbChains.MAXC];
            for (int c = 0; c < LimbChains.MAXC; c++) owed[c] = design.Owed(c);
            int spineOwed = design.SpineOwed;
            if (!design.ApplyTo(ref k, s, true)) { if (mine) hooked.DerivedManaged(s); return; }
            hooked.DerivedManaged(s);
            int total = Pay(owed, spineOwed, 0);
            if (first == 0 || total > 0) notice = "A young one is born with your design";
            quests.Done("design", levels);
        }

        /// <summary>A young of yours gets your limb chains' genes exactly (every chain's block: segments, lengths, thickness,
        /// socket, tip), so it looks like you and can do what you can. From your body if you're alive, else from your design's
        /// base (your genome when it was last reset). The caller re-derives its stats.</summary>
        void CopyLimbs(ref SimKernel k, int s)
        {
            bool alive = slot >= 0 && k.alive[slot] && k.ids[slot] == id;
            if (!alive && design.parentId != id) return;
            int gi = s * SimKernel.NG, pi = slot * SimKernel.NG;
            for (int c = 0; c < LimbChains.MAXC; c++)
            {
                int o = LimbChains.Off(c);
                for (int f = 0; f < LimbChains.PER; f++)
                    k.genes[gi + o + f] = alive ? k.genes[pi + o + f] : design.baseRow[o + f];
            }
            // and its features (the parts you added or took away, the mouth and every style you picked)
            foreach (int q in EvoCreatorDesign.FeatureGenes)
                k.genes[gi + q] = alive ? k.genes[pi + q] : design.baseRow[q];
        }

        /// <summary>Spend what the design owes from the limbs' levels (the spine from whichever limbs have points to spare,
        /// the richest first). Returns the points spent.</summary>
        int Pay(int[] owed, int spineOwed, int featOwed)
        {
            int total = 0;
            for (int c = 0; c < LimbChains.MAXC; c++) { levels.spent[c] += owed[c]; design.paid[c] += owed[c]; total += owed[c]; }
            for (int q = 0; q < spineOwed + featOwed; q++)
            {
                int best = -1, most = 0;
                for (int c = 0; c < LimbChains.MAXC; c++) { int f = levels.Points(c); if (f > most) { most = f; best = c; } }
                if (best < 0) break;
                levels.spent[best]++; total++;
                if (q < spineOwed) design.paidSpine++; else design.paidFeat++;
            }
            return total;
        }

        /// <summary>The den studio closed on a changed design: pay for it now, and you are remade in it (SimRun.Remake):
        /// your old body dies and a new one, built to the design, stands where you stood, under your control at once.
        /// The design then starts over from the new body (its young simply inherit it). Returns the old id (-1: nothing
        /// changed, or you aren't alive).</summary>
        public int Remake(SimRun run, ReplayData data)
        {
            if (!AliveIn(run) || !design.HasBase || design.parentId != id || !design.AnyChange) return -1;
            int[] owed = new int[LimbChains.MAXC];
            for (int c = 0; c < LimbChains.MAXC; c++) owed[c] = design.Owed(c);
            Pay(owed, design.SpineOwed, design.FeatOwed);
            var row = design.Designed(design.edits);
            var extra = design.FeatTouched();
            var sh = design.ShapeChanged ? design.shape.Clone() : ShapeOf(id)?.Clone();
            int old = id;
            ref var k = ref run.k;
            id = (int)run.Remake(slot, row, extra);
            k.ctrlSlot = slot; k.ctrlId = id;
            if (sh != null) { sh.line = true; shapes[id] = sh; }
            line.Remade(old, id);
            if (backedId == old) backedId = -1;
            design.Reset(ref k, slot, ShapeOf(id));
            Remember(k);
            quests.Done("design", levels);
            return old;
        }

        /// <summary>How far you are from your kind's den (the journal's current home), or -1 if there is none.</summary>
        public double DenDistance(SimRun run)
        {
            var h = journal.current;
            if (run == null || h == null || !run.k.homeOn || !AliveIn(run)) return -1;
            ref var k = ref run.k;
            double dx = k.pos[slot * 3] - h.x, dy = k.pos[slot * 3 + 1] - h.y, dz = k.pos[slot * 3 + 2] - h.z;
            return System.Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        public bool AtDen(SimRun run) { double d = DenDistance(run); return d >= 0 && d <= EvoJournal.HomeRadius; }

        public void Release(SimRun run)
        {
            DropHeld(run);
            if (run != null) { run.k.ctrlOn = false; run.k.ctrlBreedNow = false; run.k.ctrlMateOn = false; run.k.ctrlEatOn = false; run.k.ctrlStore = false; run.onBirth = null; }
            hooked = null;
            EndMove();
            if (guest && id >= 0) became?.Invoke(-1);
            id = -1; slot = -1; wantFly = false; curTurn = curSpeed = 0; breedPending = false; eatT = -1f; eatFood = false; EatPlant = -1;
            choosing = false;                         // a chooser left open would block taking over again
            wallKind = -1; wallDraft.Clear(); wallDraftClosed = false;   // (a wall half laid is dropped)
            unlockAll = false;                        // (F10's test unlocks last only while you play that animal)
        }

        static void Neutral(ref SimKernel k)
        {
            k.ctrlTurn = 0; k.ctrlSpeed = 0; k.ctrlBite = -1; k.ctrlFly = -1; k.ctrlCall = -1; k.ctrlEatOn = false; k.ctrlStore = false;
        }

        void Remember(in SimKernel k)
        {
            lastX = k.pos[slot * 3]; lastY = k.pos[slot * 3 + 1]; lastZ = k.pos[slot * 3 + 2];
            refGenes ??= new double[SimKernel.NG];
            for (int q = 0; q < SimKernel.NG; q++) refGenes[q] = k.genes[slot * SimKernel.NG + q];
        }

        bool AliveIn(SimRun run) => slot >= 0 && run.k.alive[slot] && run.k.ids[slot] == id;
        bool CanFly(in SimKernel k) => k.stats[slot * SimKernel.NS + 6] > 0.05;

        // eased outputs: turning and speed swing toward the keys over a fraction of a second, so the body leans into a
        // turn and gathers speed instead of snapping (the brain's outputs never jump either: they come out of a tanh)
        double curTurn, curSpeed;
        const float TurnRate = 7f, SpeedRate = 5f;      // output units per second

        /// <summary>Before the sim ticks this frame: the keys become the animal's outputs, and B / Q / Tab act.</summary>
        public void ApplyInput(SimRun run, ReplayData data, float dt)
        {
            if (!Active) return;
            ref var k = ref run.k;
            var kb = Keyboard.current;
            if (frozen)
            {   // the opening plays: hands off; it only walks where it's sent (out of the water)
                if (AliveIn(run) && SteerToTarget(k, dt, out double ft, out double fs))
                {
                    Neutral(ref k);
                    curTurn = Toward(curTurn, ft, TurnRate * dt); curSpeed = Toward(curSpeed, fs, SpeedRate * dt);
                    k.ctrlTurn = curTurn; k.ctrlSpeed = curSpeed;
                }
                else { Neutral(ref k); curTurn = curSpeed = 0; }
                return;
            }
            if (choosing) { Neutral(ref k); curTurn = curSpeed = 0; if (kb != null) ChooserKeys(run, data, kb); return; }
            if (Planning || Walling) { Neutral(ref k); curTurn = curSpeed = 0; if (kb != null && !Planning) WallKeys(run, kb); return; }   // the village view has the keys (EvoReplayDirector.Town)
            if (Crafting) { Neutral(ref k); curTurn = curSpeed = 0; return; }   // the craft table has the mouse and keys (EvoCraftTable)
            if (!guest) CapacityTick(run);                             // how many your tribe holds, and whether it's full
            if (kb == null || !AliveIn(run)) { Neutral(ref k); curTurn = curSpeed = 0; return; }
            if (kb.eKey.wasPressedThisFrame && !OpenChooser(run, data, true)) { notice = "None of your line is grown yet (500 ticks)"; }
            bool fwd = kb.wKey.isPressed || kb.upArrowKey.isPressed;
            bool run_ = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
            double turn = 0;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) turn += Turn;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) turn -= Turn;      // positive turns left (SimPlanet.TurnDir)
            if (kb.rKey.wasPressedThisFrame)
            {
                if (CanFly(k)) wantFly = !wantFly;
                else notice = "This body can't fly";
            }
            if (wantFly && !CanFly(k)) wantFly = false;
            // flying: flight speed is 0..1 of full as the output runs -1..1, so no key hovers, W cruises, Shift races
            double speed = wantFly ? (fwd ? (run_ ? 1.0 : 0.3) : -1.0) : fwd ? (run_ ? Run : Walk) : 0.0;
            // a clicked spot steers until a key does (EvoPossession.Move); Shift on the way breaks into a run
            if (fwd || turn != 0 || kb.sKey.isPressed || kb.downArrowKey.isPressed) EndMove();
            else if (SteerToTarget(k, dt, out double mt, out double ms))
            {
                turn = mt;
                speed = run_ && !moveRun && !wantFly ? ms / Walk * Run : ms;
            }
            curTurn = Toward(curTurn, turn, TurnRate * dt);
            curSpeed = Toward(curSpeed, speed, SpeedRate * dt);
            k.ctrlTurn = curTurn;
            k.ctrlSpeed = curSpeed;
            k.ctrlBite = kb.spaceKey.isPressed ? 1.0 : -1.0;
            k.ctrlFly = wantFly ? 1.0 : -1.0;
            k.ctrlCall = kb.xKey.isPressed ? 1.0 : -1.0;
            if (kb.xKey.wasPressedThisFrame && k.soc[slot * SimKernel.NSOC + 6] >= 3) journal.Done("alarm");

            EatKey(run, kb, dt);
            if (!guest) HandsKey(run, kb);
            if (kb.bKey.wasPressedThisFrame) Breed(run, data);
            RallyKey(run, data, kb, dt); OrderKey(run, kb);            // (a guest's are done by the host: EvoPossession.Together)
            if (guest && kb.gKey.wasPressedThisFrame) notice = "Only the host picks things up";
            TabKey(run, data, kb, dt);
#if UNITY_EDITOR
            if (guest) return;
            if (kb.f9Key.wasPressedThisFrame) TestFireKit(run, data);     // editor testing: fire + hearth kit
            if (kb.f10Key.wasPressedThisFrame) TestTribeKit(run, data);   // editor testing: skip to the tribe
#endif
        }

        // ------------------------------------------------------------ eating
        // the player eats on purpose, one fruit at a time: F starts a bout at the plant in front that lasts as long as
        // the animation of eating one fruit (EatSeconds of play: reach, pluck or grasp, bite, chew, swallow; holding F
        // goes on to the next fruit). The sim takes its bites through every tick of the bout, and only from that plant
        // (SimKernel.ctrlEatOn), so what the bout is worth is whatever the animation's time is worth at the game speed.
        // When the plant is picked clean the bites stop, but the last fruit is still finished. Eating, EatPlant, EatT01
        // and EatSerial are for the animation (EvoCreatures.playerEat) to key off.
        float eatT = -1f;
        bool eatFood, storing;
        /// <summary>Full enough that what it picks goes into its load (for the stores at its den), as the sim's hoarders do.</summary>
        static bool FedFor(in SimKernel k, int s) => k.energy[s] >= 0.75 * k.stats[s * SimKernel.NS + 3];
        bool Fed(in SimKernel k) => FedFor(k, slot);
        /// <summary>The fruit (energy) you carry home, and how much a load holds.</summary>
        public double Carrying(SimRun run) => AliveIn(run) ? run.k.carry[slot] : 0.0;
        long eatUid;
        public const float EatSeconds = 2.6f;
        /// <summary>Paused: the bout's clock stands still (set by the director before ApplyInput).</summary>
        public bool paused;
        /// <summary>Is it eating right now (a bout running)?</summary>
        public bool Eating => eatT >= 0f;
        /// <summary>How far through eating this fruit (0..1; -1: not eating).</summary>
        public float EatT01 => eatT < 0f ? -1f : Mathf.Clamp01(eatT / EatSeconds);
        /// <summary>Counts fruit: a new value is a new fruit to go for.</summary>
        public int EatSerial { get; private set; }
        /// <summary>The plant slot it's eating from (-1: none).</summary>
        public int EatPlant { get; private set; } = -1;

        /// <summary>The plant F would eat from: 0 in reach with fruit, 1 has fruit but too far, 2 in reach but picked
        /// clean, 3 this body can't eat plants. fruit: how full it is (0..1).</summary>
        public bool EatTarget(SimRun run, out int plant, out float fruit, out int state)
        {
            plant = -1; fruit = 0f; state = -1;
            if (!AliveIn(run)) return false;
            ref var k = ref run.k;
            int si = slot * SimKernel.NS, gi = slot * SimKernel.NG;
            double px = k.pos[slot * 3], py = k.pos[slot * 3 + 1], pz = k.pos[slot * 3 + 2];
            double hx = k.hdir[slot * 3], hy = k.hdir[slot * 3 + 1], hz = k.hdir[slot * 3 + 2];
            double reach = k.stats[si + 4] + 1.0, look = reach + 6.0;
            bool fly = k.flying[slot];
            int best = -1, bestState = 9; double bestScore = double.MinValue;
            for (int b = 0; b < k.nb; b++)
            {
                if (k.bfallow[b] != 0 || k.bkind[b] == 3) continue;                       // dead, or kelp
                double dx = k.bpos[b * 3] - px, dy = k.bpos[b * 3 + 1] - py, dz = k.bpos[b * 3 + 2] - pz;
                double d = System.Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (d > look) continue;
                double fullB = k.berries[b] / SimRun.BERRY_MAX;
                bool can = fly ? k.bfh[b] >= 1.3 : true;                                   // fliers feed only in tall crowns
                int st = d < reach ? (fullB > 0.03 && can ? 0 : 2) : (fullB > 0.03 && can ? 1 : 9);
                if (st == 9) continue;
                double facing = d > 1e-6 ? (dx * hx + dy * hy + dz * hz) / d : 1.0;       // in front is better
                double score = -st * 100.0 + fullB * 3.0 + facing * 1.5 - d * 0.4;
                if (st < bestState || (st == bestState && score > bestScore)) { best = b; bestState = st; bestScore = score; }
            }
            if (best < 0) return false;
            plant = best; fruit = (float)(k.berries[best] / SimRun.BERRY_MAX); state = bestState;
            if (k.genes[gi + 7] >= 0.95) state = 3;                                       // a meat eater's body
            return true;
        }

        void EatKey(SimRun run, Keyboard kb, float dt)
        {
            ref var k = ref run.k;
            bool press = kb.fKey.wasPressedThisFrame, hold = kb.fKey.isPressed;
            // the fruit being eaten: its clock runs with play; at the end, held F goes on to the next one
            bool next = false;
            if (eatT >= 0f)
            {
                if (!paused) eatT += dt;
                if (eatT >= EatSeconds) { eatT = -1f; eatFood = false; next = hold && EatPlant >= 0; if (!next) EatPlant = -1; }
            }
            if (eatT < 0f && (press || next))
            {
                if (!EatTarget(run, out int p, out _, out int st))
                { if (press) notice = "Nothing to eat here"; EatPlant = -1; }
                else if (st == 0)
                {
                    storing = Fed(k);
                    if (EatPlant != p && press) notice = storing ? "You're full: you carry this fruit home to your stores" : "Eating";
                    EatPlant = p; eatUid = k.buid[p]; eatT = 0f; eatFood = true; EatSerial++;
                }
                else
                {
                    if (press) notice = st == 1 ? "Too far: get closer to the fruit" : st == 2 ? "No fruit left on this one" : "This body can't eat plants";
                    EatPlant = -1;
                }
            }
            bool on = eatT >= 0f && eatFood && EatPlant >= 0;
            k.ctrlEatOn = on;
            k.ctrlStore = on && storing;
            k.ctrlEatPlant = on ? EatPlant : -1;
            k.ctrlEatUid = on ? eatUid : -1;
        }

        static double Toward(double v, double target, double step) =>
            v < target ? System.Math.Min(target, v + step) : System.Math.Max(target, v - step);

        // ------------------------------------------------------------ breeding
        bool breedPending, prevPreg, prevNest; string pendingMate;

        /// <summary>Could it start young right now, by the sim's own rule (SimKernel.PhaseB)?</summary>
        public bool BreedReady(in SimKernel k)
        {
            int si = slot * SimKernel.NS;
            double max = k.stats[si + 3], e = k.energy[slot], child = 12.0 * k.stats[si];
            return k.preg[slot] == 0 && k.nestOf[slot] < 0 && k.age[slot] > 100 && e > 0.7 * max && e > 2.5 * child;
        }

        void Breed(SimRun run, ReplayData data)
        {
            ref var k = ref run.k;
            if (k.preg[slot] > 0 || k.nestOf[slot] >= 0) { notice = "You're already expecting young"; return; }
            if (!BreedReady(k))
            {
                k.ctrlBreedManual = !k.ctrlBreedManual;
                notice = k.ctrlBreedManual ? "Breeding by hand: press B when you're well fed" : "Breeding on its own again";
                return;
            }
            // a partner close by? (the nearest animal it senses)
            int aa = k.aaA[slot];
            pendingMate = null;
            k.ctrlMateOn = false;
            if (aa >= 0 && aa != slot && k.alive[aa])
            {
                double reach = 3.0 + k.genes[slot * SimKernel.NG] + k.genes[aa * SimKernel.NG];
                if (k.adA[slot] < reach)
                {
                    string no = Refuses(k, aa);
                    string who = Name(data, (int)k.ids[aa]);
                    if (no != null) { notice = $"The {who} won't: {no}"; return; }
                    k.ctrlMateOn = true; k.ctrlMateSlot = aa; k.ctrlMateId = k.ids[aa];
                    pendingMate = who + (data.SpeciesOf((int)k.ids[aa]) != species ? " (another kind)" : "");
                    line.Mated(run, aa, who);
                }
            }
            k.ctrlBreedNow = true;
            breedPending = true; breedAskedAt = Time.realtimeSinceStartup;
        }

        /// <summary>Why a partner won't breed with you, or null if it will.</summary>
        string Refuses(in SimKernel k, int j) => Refuses(k, slot, j);
        static string Refuses(in SimKernel k, int slot, int j)
        {
            int sj = j * SimKernel.NS;
            if (k.age[j] < EvoLineage.Grown) return "it's too young";
            if (k.energy[j] < 0.5 * k.stats[sj + 3]) return "it's too hungry";
            if (k.preg[j] > 0 || k.nestOf[j] >= 0) return "it's already raising young";
            if (k.parent[j] == k.ids[slot] || k.parent[slot] == k.ids[j] || (k.parent[slot] >= 0 && k.parent[slot] == k.parent[j]))
                return "you're too closely related";
            // how different the bodies are: mean gene difference (body and parts, not colour or layout) over each range
            double d = 0; int n = 0;
            for (int q = 0; q <= 38; q++)
            {
                if (k.isColour[q] == 1) continue;
                double span = k.hi[q] - k.lo[q];
                if (span <= 0) continue;
                d += System.Math.Abs(k.genes[slot * SimKernel.NG + q] - k.genes[j * SimKernel.NG + q]) / span; n++;
            }
            if (n > 0 && d / n > MateDiff) return "your bodies are too different";
            return null;
        }
        const double MateDiff = 0.25;

        static string Name(ReplayData data, int animalId)
        {
            int s = data.SpeciesOf(animalId);
            return s >= 0 && s < data.species.Count && !string.IsNullOrEmpty(data.species[s].name) ? data.species[s].name : "animal";
        }

        /// <summary>After each sim tick: a breeding the player asked for has happened (or not); the request is spent.</summary>
        public void OnTicked(SimRun run)
        {
            ref var k = ref run.k;
            if (!guest) { tribes.Tick(run, AliveIn(run) ? slot : -1); tribes.OnWays(k); }          // (your people live on when you die)
            if (guest && breedPending && AliveIn(run) && k.preg[slot] <= 0 && k.nestOf[slot] < 0 && Time.realtimeSinceStartup - breedAskedAt < GuestBreedWait) goto Bites;   // (the host has yet to answer)
            if (breedPending && AliveIn(run))
            {
                if (k.preg[slot] > 0) notice = pendingMate != null ? $"You mated with a {pendingMate}: young on the way" : "You're expecting young";
                else if (k.nestOf[slot] >= 0) notice = pendingMate != null ? $"You mated with a {pendingMate} and laid a clutch" : "You laid a clutch";
                else notice = "Nowhere to nest here: try beside a plant, in water, or (with digging claws) soft ground";
                prevPreg = k.preg[slot] > 0; prevNest = k.nestOf[slot] >= 0;
            }
            breedPending = false;
            k.ctrlBreedNow = false; k.ctrlMateOn = false;
        Bites:
            // the bites stop when the plant is picked clean (or gone); the fruit in hand is still finished
            if (eatFood)
            {
                int p = EatPlant;
                if (p < 0 || k.bfallow[p] != 0 || k.buid[p] != eatUid) eatFood = false;
                else if (k.berries[p] / SimRun.BERRY_MAX < 0.01) { eatFood = false; notice = "Picked clean"; }
                if (!eatFood) { k.ctrlEatOn = false; k.ctrlStore = false; }
            }
        }

        // ------------------------------------------------------------ rally call and home
        // Q: a tap calls your kind (a rally). Held with no home yet, standing still on good ground, you gather bedding in
        // round you for HomeHoldSecs (a loader in the middle of the screen fills meanwhile): EvoCreatures shows you raking
        // it in from round about, EvoNests the twigs and bedding coming in. Let go or move before it's full and nothing is
        // made. Held once you have a home, it opens the build menu instead (EvoPossession.Build: nest, hearth, larder).
        float qHeld = -1f; bool qDone;
        long rallyReady;
        float homeMadeAt = -1f, gatherT = -1f;
        Vector3 gatherAt;
        public const float TapSecs = 0.3f, HomeHoldSecs = 2.4f;
        /// <summary>Seconds (real time) since you made a home here, or -1: the ring of stones goes down over the first few
        /// (EvoNests), the nesting ground spreads (EvoReplayDirector).</summary>
        public float HomeBuildT => homeMadeAt < 0f ? -1f : Time.realtimeSinceStartup - homeMadeAt;
        /// <summary>Holding Q to make a home: seconds into the gathering (-1: not), and where (Unity space).</summary>
        public float HomeGatherT => gatherT;
        public Vector3 HomeGatherAt => gatherAt;
        public float HomeGather01 => gatherT >= 0f ? Mathf.Clamp01(gatherT / HomeHoldSecs) : hearthT >= 0f ? Mathf.Clamp01(hearthT / HomeHoldSecs)
                                   : larderT >= 0f ? Mathf.Clamp01(larderT / HomeHoldSecs) : campT >= 0f ? Mathf.Clamp01(campT / HomeHoldSecs) : -1f;
        const long RallyCooldown = 200, RallyTicks = 300;
        const double RallyCost = 0.6;

        void RallyKey(SimRun run, ReplayData data, Keyboard kb, float dt)
        {
            ref var k = ref run.k;
            if (kb.qKey.wasPressedThisFrame)
            {
                qHeld = 0f; qDone = false;
                if (Building)
                {   // a press stops whatever is going up (and calls no one)
                    if (buildAuto) notice = $"You stopped: the {BuildNames[(int)building].ToLower()} wasn't built";
                    StopBuild(); qDone = true;
                }
                CloseMenu();
            }
            BuildStep(run, data, dt);                      // a build picked from the menu goes on by itself
            if (qHeld < 0f) { if (menuOpen) CloseMenu(); return; }
            if (kb.qKey.isPressed)
            {
                qHeld += dt;
                if (qDone || qHeld < TapSecs) return;
                // with a home: the hold opens the build menu (EvoPossession.Build)
                if (k.homeOn && !buildAuto)
                {
                    if (!menuOpen) OpenMenu(run);
                    MenuKeys(run, data, kb);
                    return;
                }
                if (buildAuto) return;
                // the first home is always a nest: held, standing still on good ground, the bedding comes in
                if (gatherT < 0f)
                {
                    if (k.last_spd[slot] > 0.05) { notice = "Stand still to make a home here"; qDone = true; return; }
                    if (!HomeGround(run, out string why)) { notice = why; qDone = true; return; }
                    gatherT = 0f;
                    gatherAt = EvoPlanet.ToUnity(new Vector3((float)k.pos[slot * 3], (float)k.pos[slot * 3 + 1], (float)k.pos[slot * 3 + 2]));
                    return;
                }
                if (k.last_spd[slot] > 0.05) { notice = "You moved off: the home wasn't made"; gatherT = -1f; qDone = true; return; }
                gatherT += dt;
                if (gatherT >= HomeHoldSecs) { gatherT = -1f; qDone = true; Rally(run, data, true); }
            }
            else
            {
                if (menuOpen) CloseMenu();                 // (nothing is picked but by a click or a number)
                else if (!buildAuto && gatherT >= 0f) { notice = "Hold Q until the ring fills to make a home"; gatherT = -1f; }
                else if (!qDone && qHeld < TapSecs) Rally(run, data, false);
                qHeld = -1f;
            }
        }

        /// <summary>Can a home go where the animal stands? An aquatic kind (one that would spawn in the water: fins or a
        /// filter mouth, or no legs, as SimKernel.NestType) can make it in the water. Anyone else needs dry ground: not
        /// in or right beside water (rivers, lakes, the sea), and not on a slope steeper than 30°.</summary>
        bool HomeGround(SimRun run, out string why)
        {
            ref var k = ref run.k;
            double px = k.pos[slot * 3], py = k.pos[slot * 3 + 1], pz = k.pos[slot * 3 + 2];
            int wc = SimPlanet.CellOf(px, py, pz, SimKernel.NWW);
            int gi = slot * SimKernel.NG;
            bool aquatic = k.genes[gi + 17] >= 0.2 || k.genes[gi + 32] >= 0.2 || k.genes[gi + 1] < 0.5;
            why = null;
            if (aquatic && k.wsd[wc] > 0f) return true;                     // a spawning ground: the water is home
            if (k.wsd[wc] > -1.0f) { why = "Too wet for a home: find dry ground away from the water"; return false; }
            double g0 = k.grad[wc * 3], g1 = k.grad[wc * 3 + 1], g2 = k.grad[wc * 3 + 2];
            if (System.Math.Sqrt(g0 * g0 + g1 * g1 + g2 * g2) > 0.58) { why = "Too steep for a home: find flatter ground"; return false; }
            return true;
        }

        /// <summary>The rally call: your look-alikes within earshot follow you for a while; with home, they settle here.</summary>
        void Rally(SimRun run, ReplayData data, bool home)
        {
            if (guest) { if (home) AskHost(Ask.Build, (int)Build.Nest); else AskHost(Ask.Call); return; }
            ref var k = ref run.k;
            // a home is made even when the voice is tired (it just calls no one to it)
            bool call = run.tick >= rallyReady;
            if (!call && !home) { notice = "Your voice needs a rest"; return; }
            int si = slot * SimKernel.NS, gi = slot * SimKernel.NG;
            if (call) { rallyReady = run.tick + RallyCooldown; k.energy[slot] -= RallyCost; callBy = acting; }
            double hear = 25.0 + k.stats[si + 24];
            double px = k.pos[slot * 3], py = k.pos[slot * 3 + 1], pz = k.pos[slot * 3 + 2];
            int n = 0;
            for (int j = 0; j < SimKernel.MAXN && call; j++)
            {
                if (j == slot || !k.alive[j]) continue;
                int gj = j * SimKernel.NG;
                double cd = System.Math.Abs(k.genes[gj + 12] - k.genes[gi + 12]) + System.Math.Abs(k.genes[gj + 13] - k.genes[gi + 13])
                            + System.Math.Abs(k.genes[gj + 14] - k.genes[gi + 14]);
                if (cd >= SimKernel.KIN_CD) continue;
                if (SimPlanet.Dist3(k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2], px, py, pz) > hear) continue;
                k.rally[j] = RallyTicks;
                if (home && (k.homeBound[j] || TribePop < TribeCap)) { if (!k.homeBound[j]) TribePop++; k.homeBound[j] = true; }
                n++;
            }
            journal.Rallied(n);
            quests.Answered(n, levels);
            if (home)
            {
                k.homeOn = true; k.homeX = px; k.homeY = py; k.homeZ = pz;
                run.ClearForHome(px, py, pz);                      // your kind clears the ground: the plants round it go
                var b = EvoJournal.BiomeAt(data, run, px, py, pz, run.tick);
                journal.SetHome(px, py, pz, b);
                journal.current.colour = new Color((float)k.genes[gi + 12], (float)k.genes[gi + 13], (float)k.genes[gi + 14]);
                homeMadeAt = Time.realtimeSinceStartup;            // you scrape it out (EvoCreatures) as the ring goes down (EvoNests)
                LarderFollowsHome(run, EvoPlanet.ToUnity(new Vector3((float)px, (float)py, (float)pz)));
                CampFollowsHome(run, EvoPlanet.ToUnity(new Vector3((float)px, (float)py, (float)pz)));
                if (hearthOn && (hearthAt - EvoPlanet.ToUnity(new Vector3((float)px, (float)py, (float)pz))).magnitude > HearthRange)
                {   // a home moved away: the old hearth is left behind (cold)
                    hearthOn = false; hearthLit = false;
                }
                notice = n > 0 ? $"A home in the {EvoJournal.BiomeNames[(int)b]} · {n} will stay near it" : $"A home in the {EvoJournal.BiomeNames[(int)b]} (no one heard you)";
            }
            else notice = n == 0 ? "No one of your kind heard you" : n == 1 ? "One answered your call" : $"{n} answered your call";
        }

        // ------------------------------------------------------------ your young: back one, become it
        public int selected = -1;                  // the slot Tab has picked out (drawn with a ring and a card)
        float tabHeld = -1f; bool tabSwapped;
        readonly List<int> nearby = new List<int>();

        void TabKey(SimRun run, ReplayData data, Keyboard kb, float dt)
        {
            ref var k = ref run.k;
            if (selected >= 0 && (!k.alive[selected] || !line.InLine((int)k.ids[selected]))) selected = -1;
            if (kb.tabKey.wasPressedThisFrame)
            {
                line.Nearby(run, slot, nearby);
                if (nearby.Count == 0) { notice = "None of your line is near"; selected = -1; }
                else
                {
                    int at = nearby.IndexOf(selected);
                    selected = nearby[(at + 1) % nearby.Count];
                    backedId = (int)k.ids[selected];
                    quests.Done("back", levels);
                }
                tabHeld = 0f; tabSwapped = false;
            }
            if (tabHeld < 0f) return;
            if (!kb.tabKey.isPressed) { tabHeld = -1f; return; }
            tabHeld += dt;
            if (tabSwapped || tabHeld < 0.5f || selected < 0) return;
            tabSwapped = true;
            if (k.age[selected] < EvoLineage.Grown) { notice = $"Not grown yet ({EvoLineage.Grown - k.age[selected]} ticks to go)"; return; }
            int g = line.GenOf((int)k.ids[selected]);
            TakeSlot(run, data, selected);
            selected = -1;
            notice = $"You are now this one of your line (gen {g}); your old self lives on";
            quests.Done("become", levels);
        }

        // ------------------------------------------------------------ each frame, after the sim stepped
        /// <summary>The line, the journal, news of young; and if you died, who you become.</summary>
        public void AfterTick(SimRun run, ReplayData data, float tick)
        {
            if (!Active) return;
            ref var k = ref run.k;
            bool alive = AliveIn(run);
            line.Scan(run, alive ? slot : -1, species, data);
            journal.Update(run, data, line, alive ? slot : -1, tick);
            foreach (var s in line.news) notice = s;
            line.news.Clear();
            foreach (var s in journal.news) notice = s;
            journal.news.Clear();
            if (alive && !guest) quests.Update(run, slot, EatSerial, journal, levels, line, Holding);
            if (alive) { if (guest) GuestStep(run); else TribeStep(run, data, tick); }
            foreach (var s in quests.news) notice = s;
            quests.news.Clear();
            if (choosing) return;
            if (alive)
            {
                Remember(k);
                StickySpecies(data);
                if (Time.realtimeSinceStartup - levelsAt > 0.25f)
                {
                    levelsAt = Time.realtimeSinceStartup;
                    var lv = levels.Update(ref k, slot);
                    if (lv != null) notice = lv;
                }
                PerilNotices(run);
                bool p = k.preg[slot] > 0, n = k.nestOf[slot] >= 0;
                if (p && !prevPreg) notice = "You're expecting young";
                if (n && !prevNest) notice = "You laid a clutch";
                prevPreg = p; prevNest = n;
                return;
            }
            // died: who carries on?
            byte c = data.cause != null && id < data.cause.Length ? data.cause[id] : (byte)0;
            string how = c == 1 ? "You starved" : c == 2 ? "You died of old age" : c == 3 ? "You were killed" : c == 4 ? "You died of thirst"
                       : c == 5 ? "The heat or cold killed you" : c == 6 ? "You were poisoned" : c == SimRun.CAUSE_FIRE ? "You burned to death" : "You died";
            int oldGen = line.GenOf(id);
            // any of your line alive: you choose who carries it on (the game waits)
            deathMsg = how;
            if (OpenChooser(run, data, false)) return;
            int heir = line.PickHeir(run, lastX, lastY, lastZ, species, backedId, data, out bool ofLine);
            if (heir < 0)
            {
                gameOver = $"{how}, and your kind is gone.\n{line.deepest + 1} generations · {line.born} born to your line · at most {line.peak} alive at once";
                Release(run);
                return;
            }
            TakeSlot(run, data, heir);
            int g = line.GenOf(id);
            string who = !ofLine ? null : g - oldGen == 1 ? "your young one" : g - oldGen == 2 ? "your grandchild" : g > oldGen ? "your descendant" : "one of your line";
            notice = who != null ? $"{how}. You live on as {who} (gen {g})" : $"{how}. None of your line is near: you return as another of your kind";
        }

        /// <summary>The slot the player is in (or -1).</summary>
        public int Slot => slot;

        // ------------------------------------------------------------ the species name, held steady
        // The background species analysis (RunPrepare) can move an animal to another species, or recycle a species'
        // slot. The name you see only changes once the new grouping has held for a few seconds, and it's announced.
        int pendingSpecies = -1; float pendingSince;
        void StickySpecies(ReplayData data)
        {
            int now = data.SpeciesOf(id);
            if (now == species || now < 0 || now >= data.species.Count || string.IsNullOrEmpty(data.species[now].name)) { pendingSpecies = -1; return; }
            if (now != pendingSpecies) { pendingSpecies = now; pendingSince = Time.realtimeSinceStartup; return; }
            if (Time.realtimeSinceStartup - pendingSince < 4f) return;
            species = now; pendingSpecies = -1;
            notice = data.IsNamed(now) ? $"Your line is now counted as its own kind: the {data.species[now].name}"
                   : $"Your line is now counted as its own kind ({data.species[now].common}). Name it in your journal (J)";
        }

        // ------------------------------------------------------------ choosing who carries the line on
        // On death (or E, any time: jump ahead) you choose among the freshest of your line, picked to differ from each
        // other as much as possible, so the choice is between real variants the sim's random mutation made. The game waits
        // while you choose; the camera visits each one, drawn in its own body (Bodies). Jumping ahead, your old self
        // lives on as an ordinary animal.
        public bool choosing; bool chooseAlive; string deathMsg;
        public readonly List<int> choices = new List<int>(), choiceIds = new List<int>();
        public readonly List<string> choiceText = new List<string>();
        public int choice;
        public bool ChooseAlive => chooseAlive;
        public string DeathMessage => deathMsg;
        double[] refGenes;                         // you, as they're compared
        const int MaxChoices = 3;

        /// <summary>The animal the camera should be on: you, or the one you're looking at while choosing.</summary>
        public int FocusId => choosing && choice >= 0 && choice < choiceIds.Count ? choiceIds[choice] : id;

        double Health(in SimKernel k, int i) =>
            k.energy[i] / k.stats[i * SimKernel.NS + 3] * (0.3 + 0.7 * Mathf.Clamp01(k.age[i] / (float)EvoLineage.Grown));

        double GeneDist(in SimKernel k, int a, int b)
        {
            double d = 0;
            for (int q = 0; q < SimKernel.NG; q++)
            {
                double span = k.hi[q] - k.lo[q];
                if (span > 0) d += System.Math.Abs(k.genes[a * SimKernel.NG + q] - k.genes[b * SimKernel.NG + q]) / span;
            }
            return d;
        }

        bool OpenChooser(SimRun run, ReplayData data, bool alive)
        {
            ref var k = ref run.k;
            var pool = new List<int>(); int maxGen = -1;
            for (int i = 0; i < SimKernel.MAXN; i++)
            {
                if (!k.alive[i] || (alive && i == slot)) continue;
                int aid = (int)k.ids[i];
                if (!line.InLine(aid)) continue;
                if (alive && k.age[i] < EvoLineage.Grown) continue;          // jumping ahead: only grown ones
                pool.Add(i); maxGen = Mathf.Max(maxGen, line.GenOf(aid));
            }
            if (pool.Count == 0) return false;
            // the freshest: the newest generation, widened back until there are a few to choose from
            int floor = maxGen;
            int Count(int f) { int n = 0; foreach (int i in pool) if (line.GenOf((int)run.k.ids[i]) >= f) n++; return n; }
            while (floor > 0 && Count(floor) < 6) floor--;
            var fresh = new List<int>();
            foreach (int i in pool) if (line.GenOf((int)k.ids[i]) >= floor) fresh.Add(i);
            // the healthiest first, then each next one the most unlike those picked (weighted a little by health)
            choices.Clear(); choiceIds.Clear(); choiceText.Clear();
            int first = fresh[0];
            foreach (int i in fresh) if (Health(k, i) > Health(k, first)) first = i;
            choices.Add(first); fresh.Remove(first);
            while (choices.Count < MaxChoices && fresh.Count > 0)
            {
                int best = -1; double bs = -1;
                foreach (int i in fresh)
                {
                    double md = double.MaxValue;
                    foreach (int c in choices) md = System.Math.Min(md, GeneDist(k, i, c));
                    double sc = md * (0.5 + 0.5 * Health(k, i));
                    if (sc > bs) { bs = sc; best = i; }
                }
                choices.Add(best); fresh.Remove(best);
            }
            foreach (int c in choices) { choiceIds.Add((int)k.ids[c]); choiceText.Add(Describe(run, data, c)); }
            choosing = true; chooseAlive = alive; choice = 0;
            return true;
        }

        /// <summary>One candidate: its generation, age, health, and how it differs from you (the biggest changes).</summary>
        string Describe(SimRun run, ReplayData data, int c)
        {
            ref var k = ref run.k;
            int cid = (int)k.ids[c];
            long age = k.age[c];
            float e = (float)(k.energy[c] / k.stats[c * SimKernel.NS + 3]);
            double dist = SimPlanet.Dist3(k.pos[c * 3], k.pos[c * 3 + 1], k.pos[c * 3 + 2], lastX, lastY, lastZ);
            string head = $"gen {line.GenOf(cid)} · {(age >= EvoLineage.Grown ? "grown" : $"young ({age} ticks)")} · energy {e * 100f:0}% · {dist:0} away";
            var diffs = new List<(double w, string t)>();
            if (refGenes != null)
                for (int q = 0; q < SimKernel.NG; q++)
                {
                    double span = k.hi[q] - k.lo[q];
                    if (span <= 0) continue;
                    double a = refGenes[q], b = k.genes[c * SimKernel.NG + q], w = System.Math.Abs(b - a) / span;
                    string n = EvoLineage.Nice(SimTables.GENES[q]);
                    if (k.isPart[q] == 1)
                    {
                        if (a <= 0 && b > 0) diffs.Add((1 + w, "new " + n));
                        else if (a > 0 && b <= 0) diffs.Add((1 + w, "lost its " + n));
                        else if (w > 0.03) diffs.Add((w, (b > a ? "bigger " : "smaller ") + n));
                    }
                    else if (k.isColour[q] == 1) { if (w > 0.05) diffs.Add((w * 0.5, "a different colour")); }
                    else if (w > 0.03) diffs.Add((w, Trait(SimTables.GENES[q], b > a)));
                }
            diffs.Sort((x, y) => y.w.CompareTo(x.w));
            var seen = new HashSet<string>(); var parts = new List<string>();
            foreach (var d in diffs) { if (parts.Count >= 4) break; if (seen.Add(d.t)) parts.Add(d.t); }
            string diff = parts.Count > 0 ? string.Join(" · ", parts) : "much like you";
            string note = line.notes.TryGetValue(cid, out var nt) ? "\n" + nt.text : "";
            return head + "\n" + diff + note;
        }

        static string Trait(string gene, bool up)
        {
            switch (gene)
            {
                case "size": return up ? "bigger body" : "smaller body";
                case "legs": return up ? "more legs" : "fewer legs";
                case "leg_len": return up ? "longer legs" : "shorter legs";
                case "eyes": return up ? "more eyes" : "fewer eyes";
                case "eye_size": return up ? "bigger eyes" : "smaller eyes";
                case "mouth": return up ? "wider mouth" : "smaller mouth";
                case "diet": return up ? "more of a meat eater" : "more of a plant eater";
                case "carrion": return up ? "more of a carrion eater" : "more of a hunter's gut";
                case "hoard": return up ? "stores more food" : "stores less food";
                case "fat": return up ? "fatter" : "leaner";
                case "coat": return up ? "thicker coat" : "thinner coat";
                case "neck_len": return up ? "longer neck" : "shorter neck";
                case "tail_len": return up ? "longer tail" : "shorter tail";
                case "body_len": return up ? "longer body" : "shorter body";
                case "nest": return up ? "leans to laying eggs" : "leans to live birth";
                case "body_depth": return up ? "slimmer, taller body" : "broader, lower body";
                // the form genes (SimTables.FORM: looks only)
                case "neck_root": return up ? "neck set higher" : "neck set lower";
                case "knees": return up ? "knees bent forward" : "knees bent back";
                case "hump": return up ? "a shoulder hump" : "heavier haunches";
                case "pinch": return up ? "a more segmented body" : "a smoother body";
                case "skull_len": return up ? "longer skull" : "shorter, deeper skull";
                case "snout": return up ? "longer snout" : "flatter face";
                case "hook": return up ? "a hooked snout" : "an upturned snout";
                case "jaw": return up ? "heavier jaw" : "slimmer jaw";
                case "crest": return up ? "a bigger crest" : "a smaller crest";
                case "cheek": return up ? "wider cheeks" : "narrower cheeks";
                case "keratin": return up ? "more of a beak" : "less of a beak";
                case "row_peak": return up ? "back growths further forward" : "back growths further back";
                case "row_span": return up ? "growths along more of the back" : "growths along less of the back";
                case "row_flat": return up ? "flatter back plates" : "rounder back spines";
                case "row_web": return up ? "more webbing between back spines" : "less webbing between back spines";
                case "row_count": return up ? "more, smaller back growths" : "fewer, bigger back growths";
                case "row_curl": return up ? "back growths swept back" : "back growths leaning forward";
                case "horn_curl": return up ? "more curled horns" : "straighter horns";
                case "horn_flat": return up ? "flatter horns" : "rounder horns";
                case "horn_branch": return up ? "more branched horns" : "less branched horns";
                case "frill_web": return up ? "a webbed frill" : "a spiny frill";
                default: return (up ? "more " : "less ") + gene.Replace('_', ' ');
            }
        }

        void ChooserKeys(SimRun run, ReplayData data, Keyboard kb)
        {
            if (choices.Count == 0) { choosing = false; return; }
            if (kb.aKey.wasPressedThisFrame || kb.leftArrowKey.wasPressedThisFrame) choice = (choice + choices.Count - 1) % choices.Count;
            if (kb.dKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame) choice = (choice + 1) % choices.Count;
            if (kb.digit1Key.wasPressedThisFrame) choice = 0;
            if (kb.digit2Key.wasPressedThisFrame && choices.Count > 1) choice = 1;
            if (kb.digit3Key.wasPressedThisFrame && choices.Count > 2) choice = 2;
            if (kb.escapeKey.wasPressedThisFrame && chooseAlive) { choosing = false; notice = "You stay as you are"; return; }
            if (!EvoDisplay.AltHeld && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)) Choose(run, data, choice);
        }

        /// <summary>Become the chosen one (from the chooser's cards or the keys).</summary>
        public void Choose(SimRun run, ReplayData data, int which)
        {
            ref var k = ref run.k;
            if (which < 0 || which >= choices.Count) return;
            int c = choices[which];
            if (!k.alive[c] || k.ids[c] != choiceIds[which])
            {
                // it died meanwhile: choose again
                if (!OpenChooser(run, data, chooseAlive)) { choosing = false; notice = "None of your line is left to choose"; }
                return;
            }
            bool wasAlive = chooseAlive;
            choosing = false;
            TakeSlot(run, data, c);
            int g = line.GenOf(id);
            notice = wasAlive ? $"You carry on as one of your line (gen {g}); your old self lives on"
                              : $"{deathMsg}. You live on in gen {g}";
        }

        // ------------------------------------------------------------ personal bodies
        int[] geneMap; float[] bodyBuf;
        /// <summary>The den studio: draw you as this genome (SimTables order: the design) instead of your own.</summary>
        public double[] showAs;

        /// <summary>You (and, while choosing, each candidate) are drawn in your own bodies, not the species' average:
        /// fills id -> personal slot (EvoCreatures.SetPersonal).</summary>
        public void Bodies(SimRun run, ReplayData data, EvoCreatures cr, Dictionary<int, int> map)
        {
            map.Clear();
            if (cr == null || !Active) return;
            if (geneMap == null)
            {
                geneMap = new int[data.geneNames.Count]; bodyBuf = new float[data.geneNames.Count];
                for (int i = 0; i < geneMap.Length; i++) geneMap[i] = SimTables.G.TryGetValue(data.geneNames[i], out int q) ? q : -1;
            }
            void Set(int p, int s)
            {
                var k = run.k;                      // (a local function can't use the ref local)
                int gi = s * SimKernel.NG;
                int aid = (int)k.ids[s];
                bool asDesign = aid == id && showAs != null;
                for (int i = 0; i < geneMap.Length; i++)
                    bodyBuf[i] = geneMap[i] < 0 ? 0f : asDesign ? (float)showAs[geneMap[i]] : (float)k.genes[gi + geneMap[i]];
                int sp = data.SpeciesOf(aid);
                cr.SetPersonal(p, aid, bodyBuf, aid == id ? species : sp, asDesign && showShape != null ? showShape : ShapeOf(aid));
                map[aid] = p;
            }
            if (AliveIn(run)) Set(0, slot);
            ref var k = ref run.k;
            // the young you parented (as you are now) are drawn in your own body (slot 0: the same build, no extra cost),
            // so they always look like you; not while the studio draws you as an unfinished design
            if (AliveIn(run) && showAs == null && myYoung.Count > 0 && cr.PersonalReady(0))
                for (int i = 0; i < SimKernel.MAXN; i++)
                    if (k.alive[i] && i != slot && myYoung.TryGetValue(k.ids[i], out int par) && par == id) map[(int)k.ids[i]] = 0;
            if (choosing)
                for (int c = 0; c < choices.Count && c + 1 < EvoCreatures.IntroBase; c++)
                    if (k.alive[choices[c]] && k.ids[choices[c]] == choiceIds[c]) Set(c + 1, choices[c]);
            else if (AliveIn(run) && shapes.Count > 0)
            {   // the rest: the nearest of your line who carry a shape, drawn in their own bodies
                int p = 1;
                foreach (int s in NearestShaped(run, EvoCreatures.IntroBase - 1)) Set(p++, s);
            }
            if (Time.realtimeSinceStartup - shapesAt > 3f) { shapesAt = Time.realtimeSinceStartup; ShapesTidy(run, data, cr); }
        }

        readonly List<(double d, int s)> nearTmp = new List<(double, int)>();
        IEnumerable<int> NearestShaped(SimRun run, int max)
        {
            ref var k = ref run.k;
            nearTmp.Clear();
            for (int i = 0; i < SimKernel.MAXN; i++)
            {
                if (!k.alive[i] || i == slot || !shapes.ContainsKey(k.ids[i])) continue;
                if (myYoung.TryGetValue(k.ids[i], out int par) && par == id) continue;     // drawn in your body already
                double dx = k.pos[i * 3] - k.pos[slot * 3], dy = k.pos[i * 3 + 1] - k.pos[slot * 3 + 1], dz = k.pos[i * 3 + 2] - k.pos[slot * 3 + 2];
                double d = dx * dx + dy * dy + dz * dz;
                if (d < 60.0 * 60.0) nearTmp.Add((d, i));
            }
            nearTmp.Sort((a, b) => a.d.CompareTo(b.d));
            var o = new List<int>();
            for (int q = 0; q < nearTmp.Count && q < max; q++) o.Add(nearTmp[q].s);
            return o;
        }

        /// <summary>Every few seconds: forget the shapes of the dead, and give each species the average shape of its living
        /// members (those without one count as plain), so bodies drawn as their species' show how far a shape has spread.</summary>
        void ShapesTidy(SimRun run, ReplayData data, EvoCreatures cr)
        {
            ref var k = ref run.k;
            var alive = new HashSet<long>();
            var bySp = new Dictionary<int, List<CreatureBlueprint>>(); var count = new Dictionary<int, int>();
            for (int i = 0; i < SimKernel.MAXN; i++)
            {
                if (!k.alive[i]) continue;
                long aid = k.ids[i]; alive.Add(aid);
                int sp = data.SpeciesOf((int)aid);
                if (sp < 0) continue;
                count[sp] = count.TryGetValue(sp, out int n) ? n + 1 : 1;
                if (shapes.TryGetValue(aid, out var b)) { if (!bySp.TryGetValue(sp, out var l)) bySp[sp] = l = new List<CreatureBlueprint>(); l.Add(b); }
            }
            var dead = new List<long>();
            foreach (var kv in shapes) if (!alive.Contains(kv.Key) && kv.Key != id) dead.Add(kv.Key);
            foreach (var d in dead) shapes.Remove(d);
            if (myYoung.Count > 0)
            {
                var gone = new List<long>();
                foreach (var kv in myYoung) if (!alive.Contains(kv.Key)) gone.Add(kv.Key);
                foreach (var g in gone) myYoung.Remove(g);
            }
            var spKeys = new HashSet<int>(speciesShape.Keys); spKeys.UnionWith(bySp.Keys);
            foreach (int sp in spKeys)
            {
                var mean = bySp.TryGetValue(sp, out var l) ? CreatureBlueprint.Mean(l, count.TryGetValue(sp, out int n) ? n : l.Count) : null;
                speciesShape.TryGetValue(sp, out var had);
                if (CreatureBlueprint.Distance(had, mean) < 3f) continue;      // not enough to rebuild the species' body for
                if (mean == null) speciesShape.Remove(sp); else speciesShape[sp] = mean;
                cr.SetSpeciesShape(sp, mean);
            }
        }

        // ------------------------------------------------------------ the world drawn from the sim's present
        // While an animal is taken over, every animal is drawn from the sim itself (not from replay snapshots, which run
        // a snapshot or two behind): the playhead is the sim's own clock, the sim is stepped just ahead of it, and each
        // animal is drawn between where it was the tick before and where it is now. So a key shows on the next tick,
        // and everyone you see is where the sim has them when you bite.
        double[] prevPos, prevHdir; long[] prevIds;

        /// <summary>Remember where everyone is, just before the sim ticks (the "from" end of the frame's interpolation).</summary>
        public void BeforeTick(SimRun run)
        {
            ref var k = ref run.k;
            if (prevPos == null)
            {
                prevPos = new double[SimKernel.MAXN * 3]; prevHdir = new double[SimKernel.MAXN * 3]; prevIds = new long[SimKernel.MAXN];
            }
            k.pos.CopyTo(prevPos); k.hdir.CopyTo(prevHdir); k.ids.CopyTo(prevIds);
            for (int i = 0; i < SimKernel.MAXN; i++) if (!k.alive[i]) prevIds[i] = -1;
        }

        /// <summary>The animals at the playhead, from the sim: between the last two ticks (tick is in (run.tick - 1, run.tick]).</summary>
        /// <summary>Sample's slots split into chunks on worker threads (the sim is paused while the frame is drawn, and each
        /// chunk only reads it), then joined in slot order: the same list, off the main thread. Off: one loop, as before.</summary>
        public static bool parallelSample = true;
        const int SampleChunks = 8;
        readonly List<AnimalState>[] sampleParts = new List<AnimalState>[SampleChunks];

        public void Sample(float tick, List<AnimalState> output, SimRun run, ReplayData data)
        {
            output.Clear();
            if (prevPos == null) BeforeTick(run);
            float f = Mathf.Clamp01(tick - (run.tick - 1));
            float R = data.planet.R;
            if (!parallelSample) { SampleRange(0, SimKernel.MAXN, output, f, R, run, data); return; }
            int span = (SimKernel.MAXN + SampleChunks - 1) / SampleChunks;
            System.Threading.Tasks.Parallel.For(0, SampleChunks, c =>
            {
                var l = sampleParts[c] ??= new List<AnimalState>(span);
                l.Clear();
                SampleRange(c * span, Mathf.Min(SimKernel.MAXN, (c + 1) * span), l, f, R, run, data);
            });
            for (int c = 0; c < SampleChunks; c++) output.AddRange(sampleParts[c]);
        }

        void SampleRange(int from, int to, List<AnimalState> output, float f, float R, SimRun run, ReplayData data)
        {
            ref var k = ref run.k;
            for (int i = from; i < to; i++)
            {
                if (!k.alive[i]) continue;
                long aid = k.ids[i];
                int o = i * 3;
                var p1 = new Vector3((float)k.pos[o], (float)k.pos[o + 1], (float)k.pos[o + 2]);
                var h1 = new Vector3((float)k.hdir[o], (float)k.hdir[o + 1], (float)k.hdir[o + 2]);
                bool had = prevIds[i] == aid;        // a newborn has no "before"
                var p0 = had ? new Vector3((float)prevPos[o], (float)prevPos[o + 1], (float)prevPos[o + 2]) : p1;
                var h0 = had ? new Vector3((float)prevHdir[o], (float)prevHdir[o + 1], (float)prevHdir[o + 2]) : h1;
                var pU = EvoPlanet.ToUnity(Vector3.Lerp(p0, p1, f)).normalized * R;
                var hU = EvoPlanet.ToUnity(Vector3.Lerp(h0, h1, f));
                EvoPlanet.Frame(pU, out var east, out var north, out _);
                float spd = (EvoPlanet.ToUnity(p1).normalized - EvoPlanet.ToUnity(p0).normalized).magnitude * R;   // per tick, as the replay measures it
                long act = k.act[i];
                var st = new AnimalState
                {
                    id = (int)aid, species = data.SpeciesOf((int)aid), p = pU, speed = spd, moving = spd > 0.02f,
                    moveHeading = Mathf.Atan2(Vector3.Dot(hU, north), Vector3.Dot(hU, east)),
                    flying = k.flying[i], leaping = k.hop[i] > 0, inked = k.ink_flash[i] > 0, burrowed = k.burrowed[i],
                    calling = k.soc[i * SimKernel.NSOC] > 0,                       // SOC_CALL
                    act = (byte)((act & 255) > 0 ? (act >> 8) & 7 : 0),
                    energy = Mathf.Clamp01((float)(k.energy[i] / k.stats[i * SimKernel.NS + 3])),
                };
                if (i == slot && aid == id) { chaseDir = hU; st.steered = System.Math.Abs(k.ctrlTurn) > 0.03; }
                output.Add(st);
            }
        }

        /// <summary>The way the taken-over animal faces as drawn this frame, in Unity space (for the chase camera).</summary>
        public Vector3 chaseDir;

        /// <summary>The nearest animal it senses, the only one a bite can reach: its id, how far, and whether a bite lands
        /// (0 in reach, 1 too far, 2 kin: never bitten).</summary>
        public bool BiteTarget(SimRun run, out int targetId, out double dist, out int state)
        {
            targetId = -1; dist = 0; state = 1;
            if (!AliveIn(run)) return false;
            ref var k = ref run.k;
            int aa = k.aaA[slot];
            if (aa < 0 || !k.alive[aa]) return false;
            int si = slot * SimKernel.NS, gi = slot * SimKernel.NG, ga = aa * SimKernel.NG;
            dist = k.adA[slot];
            double reach = k.stats[si + 4] + k.stats[si + 21] + 0.5 * k.genes[ga];
            bool family = k.parent[aa] == k.ids[slot] || k.parent[slot] == k.ids[aa] || (k.parent[slot] >= 0 && k.parent[slot] == k.parent[aa])
                          || System.Math.Abs(k.genes[ga + 12] - k.genes[gi + 12]) + System.Math.Abs(k.genes[ga + 13] - k.genes[gi + 13])
                             + System.Math.Abs(k.genes[ga + 14] - k.genes[gi + 14]) < SimKernel.KIN_CD;
            targetId = (int)k.ids[aa];
            state = family ? 2 : dist < reach ? 0 : 1;
            return true;
        }

        // ------------------------------------------------------------ the HUD
        /// <summary>What it feels and what it can do, read straight from the sim (drawn by EvoGameHud).</summary>
        public bool Read(SimRun run, ReplayData data, HudInfo h)
        {
            if (!AliveIn(run)) return false;
            ref var k = ref run.k;
            int si = slot * SimKernel.NS, gi = slot * SimKernel.NG;
            int sp = species;                          // sticky: see StickySpecies
            var spc = sp >= 0 && sp < data.species.Count ? data.species[sp] : null;
            h.id = id;
            h.name = spc != null && !string.IsNullOrEmpty(spc.name) ? spc.name : "You";
            h.colour = spc != null ? spc.colour : EvoUI.Paper;
            h.energy = Mathf.Clamp01((float)(k.energy[slot] / k.stats[si + 3]));
            h.water = Mathf.Clamp01((float)k.hyd[slot]);

            double diet = k.genes[gi + 7];
            string eats = diet < 0.3 ? "plant eater" : diet > 0.7 ? "meat eater" : "eats plants and meat";
            long age = k.age[slot];
            string life = age < SimKernel.YOUNG ? "young" : $"{age:N0} ticks old";
            string doing = k.flying[slot] ? "flying" : k.burrowed[slot] ? "dug in" : InWater(k) ? "in the water" : k.last_spd[slot] > 0.05 ? "on the move" : "standing";
            if (k.preg[slot] > 0) doing += " · pregnant";
            h.about = $"{eats} · {life} · {doing}";

            // the nearest animal it can sense: the only one a bite can reach
            if (!BiteTarget(run, out int tid, out double ad, out int bs)) { h.target = "No one nearby to bite"; h.biteState = -1; }
            else
            {
                int tsp = data.SpeciesOf(tid);
                string who = tsp >= 0 && tsp < data.species.Count && !string.IsNullOrEmpty(data.species[tsp].name) ? data.species[tsp].name : "an animal";
                string can = bs == 2 ? "kin, can't bite" : bs == 0 ? "in reach · Space to bite" : "too far to bite";
                h.target = $"{who} · {ad:0.0} away · {can}";
                h.biteState = bs;
            }
            string fly = CanFly(k) ? (wantFly ? " · R land" : " · R fly") : "";
            h.keys = "W walk · Shift run · A/D turn · click: go there · F eat · Space bite (beside a nest: smash) · X alarm · B breed · Q rally (hold: home, then build) · hold V orders (a tribe) · Tab your young · J journal" + fly;
            // food: the plant F would eat from
            if (!EatTarget(run, out _, out float ff, out int es)) { h.food = "No fruit nearby"; h.foodState = -1; }
            else
            {
                h.food = Eating ? $"Eating · fruit {ff * 100f:0}%" : es == 0 ? $"Fruit {ff * 100f:0}% in reach · F to eat" : es == 1 ? $"Fruit {ff * 100f:0}% nearby · get closer"
                       : es == 2 ? "This one's picked clean" : "Your body can't eat plants";
                h.foodState = Eating ? 0 : es;
            }

            // the bloodline, breeding, and the road to settling
            int g = line.GenOf(id);
            h.line = $"Line: {line.alive} alive · gen {Mathf.Max(0, g)}";
            h.breedManual = k.ctrlBreedManual;
            h.breedReady = BreedReady(k);
            h.expecting = k.preg[slot] > 0 || k.nestOf[slot] >= 0;
            // how far along: a pregnancy counts down from the gestation; a clutch incubates from 0 to 1
            h.expectT = k.preg[slot] > 0 ? 1f - (float)k.preg[slot] / Mathf.Max(1f, k.gestTicks)
                      : k.nestOf[slot] >= 0 ? Mathf.Clamp01((float)k.ntime[(int)k.nestOf[slot]]) : 0f;
            for (int p = 0; p < EvoJournal.PillarCount; p++) h.pillars[p] = journal.Fill((EvoJournal.Pillar)p);
            Peril(run, h);
            return true;
        }

        /// <summary>How close to death it is, and from what (the near-death warning on the HUD). It dies at the sim's
        /// MAX_AGE, or when its energy runs out: starving, thirst (dehydration burns energy), bites, and poison still in
        /// it (drained into energy a little each tick, so a dose bigger than what's left will kill it).</summary>
        void Peril(SimRun run, HudInfo h)
        {
            ref var k = ref run.k;
            double e = System.Math.Max(0.0, k.energy[slot]);
            h.life = Mathf.Clamp01((float)k.age[slot] / SimKernel.MAX_AGE);
            h.starve = Mathf.Clamp01((0.25f - h.energy) / 0.2f);                                // from a quarter, deadly at 5%
            h.thirst = h.water < 0.12f ? Mathf.Clamp01(0.4f + (0.25f - h.energy) * 2.4f) : 0f;  // no water left: it eats into energy
            long ago = run.tick - k.painT[slot];
            h.bittenTick = k.painT[slot];
            h.wounds = ago < 80 ? Mathf.Clamp01((0.45f - h.energy) / 0.3f) * (1f - ago / 80f) + (ago < 15 ? 0.35f : 0f) : 0f;
            double tox = k.poison[slot];
            h.poison = tox > 0.0 ? Mathf.Clamp01((float)(tox / System.Math.Max(1e-3, e)) * 1.4f - 0.3f) : 0f;
            h.wounds = Mathf.Clamp01(h.wounds);
        }

        // warnings as a banner, once each time a danger sets in (not every frame); see Peril
        bool warnedOld, warnedVeryOld, warnedPeril;
        double burnWas; long burnWarnT;

        void PerilNotices(SimRun run)
        {
            ref var k = ref run.k;
            float life = (float)k.age[slot] / SimKernel.MAX_AGE;
            if (life < 0.7f) { warnedOld = warnedVeryOld = false; }
            if (life >= 0.8f && !warnedOld) { warnedOld = true; notice = line.alive > 1 ? "You're growing old: Tab to pick out one of your young to carry on" : "You're growing old: breed while you can"; }
            if (life >= 0.95f && !warnedVeryOld) { warnedVeryOld = true; notice = "Your time is nearly up"; }
            // in the fire: what it took this tick (SimKernel drain slot 4 only grows while you burn)
            double burn = k.drain[slot * SimKernel.DR + 4];
            if (burn > burnWas + 1e-9 && run.tick >= burnWarnT) { notice = "You're burning: get out of the fire!"; burnWarnT = run.tick + 300; }
            burnWas = burn;
            var h = perilProbe;
            h.energy = Mathf.Clamp01((float)(k.energy[slot] / k.stats[slot * SimKernel.NS + 3]));
            h.water = Mathf.Clamp01((float)k.hyd[slot]);
            Peril(run, h);
            float d = h.Danger;
            if (d < 0.25f) warnedPeril = false;
            else if (d >= 0.6f && !warnedPeril)
            {
                warnedPeril = true;
                notice = d == h.poison ? "Poisoned: you'll need food to outlast it"
                       : d == h.wounds ? "Badly hurt: get away and eat"
                       : d == h.thirst ? "Dying of thirst: find water"
                       : "Starving: eat now or die";
            }
        }
        readonly HudInfo perilProbe = new HudInfo();

        bool InWater(in SimKernel k)
        {
            int wc = SimPlanet.CellOf(k.pos[slot * 3], k.pos[slot * 3 + 1], k.pos[slot * 3 + 2], SimKernel.NWW);
            return k.wsd[wc] > 0f;
        }
    }
}
