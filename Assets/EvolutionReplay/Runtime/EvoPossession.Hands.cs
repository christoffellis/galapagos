using UnityEngine;
using UnityEngine.InputSystem;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Live play: things held in a grasping limb. With a limb whose tip is mostly a hand (and isn't a leg or a
    /// tail), G picks up the stick or rock nearest you on the ground (EvoGroundCover.Pickups); G again throws it (how far:
    /// the limb's strength against its weight, ThrowHeld), Shift+G puts it down.
    /// Held, it's drawn in that hand (EvoCreatures.held) and your bites hit harder (SimKernel.ctrlWeapon): a stick
    /// also reaches further, a rock hits hardest. Without a grasping limb none of it shows.</summary>
    public sealed partial class EvoPossession
    {
        // ---- tuning
        /// <summary>How much of a hand a limb's tip must be (grip, not a leg, not a tail) to hold things.</summary>
        public const double GraspMin = 0.08;
        /// <summary>The grip at which a held thing gives its full bonus (weaker hands swing it with half to all of it).</summary>
        const double GraspFull = 0.35;
        /// <summary>The least grip a front paw has (just over GraspMin: it can carry, if clumsily).</summary>
        const double PawGrip = 0.09;
        const double StickHit = 0.35, StickReach = 0.8, RockHit = 0.6;
        /// <summary>How far from you (beyond your reach) a stick or rock can be picked up.</summary>
        const float PickExtra = 1.5f;

        public EvoGroundCover cover;                 // set by the director (the floor the sticks and stones lie on)
        public EvoFire fire;                         // set by the director: a stick held near flames or lava catches

        // ---- a lit stick
        /// <summary>Seconds a lit stick burns (by kind: a twig the least, still over a minute); it's used up when it goes out.</summary>
        static float BurnTime(in EvoGroundCover.Item it) => it.Name switch { "twig" => 75f, "branch" => 120f, "log" => 240f, _ => 100f };
        /// <summary>Seconds of burning left (0: not lit) and how long it had in all.</summary>
        public float torchLeft, torchAll;
        public bool Lit => Holding && torchLeft > 0f;
        /// <summary>0..1: how strongly it burns (full, then dying down over its last fifth).</summary>
        public float TorchStrength => torchLeft <= 0f || torchAll <= 0f ? 0f : Mathf.Clamp01(torchLeft / (0.2f * torchAll));
        /// <summary>A lit stick hits harder still (it burns).</summary>
        const double TorchHit = 0.25;
        public EvoGroundCover.Item held;             // what you hold (Valid: something)
        public bool Holding => held.Valid;
        bool gLook;                                  // G held down, empty-handed: looking for sticks and stones
        /// <summary>How far around you the held-G look lights things up (world units).</summary>
        public const float LookRadius = 10f;
        /// <summary>G is held, empty-handed, with a hand to pick things up: the director lights up what's around.</summary>
        public bool Looking(SimRun run) => gLook && !Holding && cover != null && HasGrasper(run);

        /// <summary>Where you stand (world) and how far you can pick things up from.</summary>
        public Vector3 HandsAt(SimRun run, out float reach)
        {
            ref var k = ref run.k;
            reach = (float)k.stats[slot * SimKernel.NS + 4] + PickExtra;
            // where your body is drawn (what you see standing on the stick); the sim's position if it isn't drawn yet
            if (drawnAt != null && drawnAt(id, out var seen)) return seen;
            return EvoPlanet.ToUnity(new Vector3((float)k.pos[slot * 3], (float)k.pos[slot * 3 + 1], (float)k.pos[slot * 3 + 2]));
        }
        public delegate bool DrawnAtFn(int id, out Vector3 at);
        public DrawnAtFn drawnAt;                     // set by the director (EvoCreatures.DrawnAt)
        public delegate bool HeldTipFn(out Vector3 tip);
        public HeldTipFn heldTip;                     // set by the director (EvoCreatures.HeldTip): the stick's far end as drawn
        public delegate bool HeldDrawnFn(out Vector3 pos, out Quaternion rot, out float scale, out Vector3 facing);
        public HeldDrawnFn heldDrawn;                 // set by the director (EvoCreatures.HeldDrawn): the held thing in the hand, as drawn

        // how close you must be for your stick to catch: within 3 m of the edge of a burning or lava cell (you can't
        // stand in it), or its end in the hearth's flame (~0.4 m round, a little slack)
        const float CatchFromEdge = 3f, CatchFromHearth = 0.9f;
        Vector3 HearthFlameAt => hearthAt + hearthAt.normalized * 0.35f;     // the middle of its flame (EvoFire.Torch on the hearth)

        /// <summary>Where the stick you hold burns from, and how much further than its end counts (the body and its
        /// reach when the stick isn't drawn).</summary>
        Vector3 StickTip(SimRun run, out float slack)
        {
            if (heldTip != null && heldTip(out var tip)) { slack = 0f; return tip; }
            var at = HandsAt(run, out float reach);
            slack = reach - PickExtra;
            return at;
        }

        /// <summary>Your body's diet mix for the hearth's furniture: (plant eating, hunting, scavenging).</summary>
        public Vector3 DietMix(SimRun run)
        {
            if (run == null || slot < 0) return new Vector3(1, 0, 0);
            var k = run.k; int gi = slot * SimKernel.NG;
            float diet = Mathf.Clamp01((float)k.genes[gi + 7]), carrion = Mathf.Clamp01((float)k.genes[gi + SimTables.G_CARRION]);
            return new Vector3(1f - diet, diet * (1f - carrion), diet * carrion);
        }

        /// <summary>The limb chain best at holding things (-1: none can).</summary>
        public static int GraspLimb(in SimKernel k, int s) => GraspLimb(k, s, out _);

        /// <summary>As GraspLimb, also giving the best grip any limb has (what G reports when none is enough).</summary>
        public static unsafe int GraspLimb(in SimKernel k, int s, out double bestGrip)
        {
            int best = -1; double bestG = GraspMin; bestGrip = 0;
            int gi = s * SimKernel.NG;
            double size = k.genes[gi];
            var row = stackalloc double[SimKernel.NG];
            for (int q = 0; q < SimKernel.NG; q++) row[q] = k.genes[gi + q];
            for (int c = 0; c < LimbChains.MAXC; c++)
            {
                var m = LimbChains.Measure(row + LimbChains.Off(c), size);
                if (!m.Present) continue;
                // an arm grips with its tip; a front leg can clutch too (worse, but a plain paw still holds a little);
                // hind legs (toward the tail) can't
                double grip = LimbChains.Grip(m);
                double front = System.Math.Clamp((m.u - 0.45) / 0.15, 0.0, 1.0);
                double g = System.Math.Max(grip * (1 - m.legW) * (1 - m.tailW),
                                           front * m.legW * System.Math.Max(0.7 * grip, PawGrip));
                if (g > bestGrip) bestGrip = g;
                if (g > bestG) { bestG = g; best = c; }
            }
            return best;
        }

        public bool HasGrasper(SimRun run) => AliveIn(run) && GraspLimb(run.k, slot) >= 0;

        /// <summary>The stick or rock G would pick up now (none: false). Only with a grasping limb.</summary>
        public bool PickTarget(SimRun run, out EvoGroundCover.Item item)
        {
            item = default;
            if (cover == null || Holding || !HasGrasper(run)) return false;
            var at = HandsAt(run, out float r);
            return cover.NearestItem(at, r, out item);
        }

        void HandsKey(SimRun run, Keyboard kb)
        {
            ref var k = ref run.k;
            if (Holding && GraspLimb(k, slot) < 0) { DropHeld(run); notice = "No hand to hold it with: you let it fall"; }
            // G: throw what you hold (on the press; Shift+G sets it down at your feet). Empty-handed: hold G to light up the
            // sticks and stones around you, let go of it to pick up the nearest in reach
            bool pickNow = false;
            if (kb.gKey.wasPressedThisFrame && throwT < 0f)
            {
                if (Holding && kb.shiftKey.isPressed) { notice = $"You put the {held.Name} down"; DropHeld(run); gLook = false; }
                else if (Holding) { throwT = 0f; gLook = false; }          // wind up; it leaves the hand at ThrowRelease
                else gLook = true;
            }
            ThrowStep(run);
            Landings(run);
            if (gLook && !kb.gKey.isPressed) { gLook = false; pickNow = !Holding; }
            if (pickNow)
            {
                if (PickTarget(run, out var it))
                {
                    cover.Take(it); held = it;
                    quests.Done("pickup", levels);
                    notice = it.IsRock ? $"You pick up a {it.Name}: your bites hit much harder" : $"You pick up a {it.Name}: your bites reach further and hit harder";
                }
                else if (!AliveIn(run)) { }
                else if (GraspLimb(k, slot, out double grip) < 0)
                    notice = grip <= 0.001 ? "You have no hand to pick things up with"
                           : $"Your limbs can't grip well enough to hold things (grip {grip:0.00}, needs {GraspMin:0.00})";
                else if (cover == null) notice = "Nothing here to pick up";
                else
                {   // say how far the nearest one is (and how far you reach), so a miss can be walked to
                    var at = HandsAt(run, out float r);
                    notice = cover.NearestItem(at, 60f, out var near)
                        ? $"No stick or rock in reach: nearest {near.Name} is {(near.Pos - at).magnitude:0.0} m away (you reach {r:0.0} m)"
                        : "No stick or rock anywhere near";
                }
            }
            TorchStep(run);
            HearthStep(run);
            double q = 1.0;                                    // a weak grip swings it with less force (half at the least)
            if (Holding) { GraspLimb(k, slot, out double g); q = 0.5 + 0.5 * System.Math.Clamp((g - GraspMin) / (GraspFull - GraspMin), 0.0, 1.0); }
            k.ctrlWeapon = !Holding ? 0.0 : (held.IsRock ? RockHit : StickHit) * q + (Lit ? TorchHit * TorchStrength : 0.0);
            k.ctrlWeaponReach = Holding && !held.IsRock ? StickReach : 0.0;
        }

        /// <summary>A stick held to fire (flames, or lava) catches; it burns down while held and is used up when it goes
        /// out. Water puts it out. The first time is a discovery.</summary>
        void TorchStep(SimRun run)
        {
            if (!Holding || held.IsRock) { torchLeft = 0f; return; }
            ref var k = ref run.k;
            if (torchLeft > 0f)
            {
                if (InWater(k)) { torchLeft = 0f; notice = $"The water puts out your {held.Name}"; return; }
                if (!paused) torchLeft -= Time.deltaTime;
                if (torchLeft <= 0f)
                {   // burnt away
                    torchLeft = 0f;
                    notice = $"Your {held.Name} burns away to nothing";
                    held = default; k.ctrlWeapon = 0; k.ctrlWeaponReach = 0;
                }
                return;
            }
            if (InWater(k)) return;
            var at = StickTip(run, out float slack);
            bool fromHearth = hearthOn && hearthLit && (at - HearthFlameAt).magnitude <= CatchFromHearth + slack;
            bool lava = false;
            if (!fromHearth && (fire == null || !fire.NearFire(HandsAt(run, out _), CatchFromEdge + fire.CellHalf, out lava))) return;
            torchAll = torchLeft = BurnTime(held);
            bool first = !everLit; everLit = true; tribes.fireKnowers.Add(id);
            journal.Done("fire");
            string from = fromHearth ? "your hearth" : lava ? "the lava" : "the flames";
            notice = first ? $"You hold your {held.Name} to {from} and it catches: you have fire! It burns about {torchAll / 60f:0.#} min"
                           : $"Your {held.Name} catches from {from}";
        }
        bool everLit;
        /// <summary>You've had a stick burning (fire is known: a hearth can be built at home). Known by the animal, not the
        /// line: an heir knows it only if it learned it (EvoTribes.fireKnowers: watching someone tend a flame).</summary>
        public bool FireKnown => guest ? tribeFire : everLit || (acting != null && tribes.fireKnowers.Count > 0);

        /// <summary>Testing (editor: F9, or Tools > Evolution Replay > Test: fire + hearth kit): a home where you stand if
        /// you have none, fire known, and a burning twig in your hand. Then walk 7-10 m off, hold Q and pick the hearth.</summary>
        public void TestFireKit(SimRun run, ReplayData data)
        {
            if (run == null || !AliveIn(run)) { notice = "Test kit: take over a living animal first"; return; }
            unlockAll = true;                          // (testing: every building in the menu)
            ref var k = ref run.k;
            if (!k.homeOn) Rally(run, data, true);
            var at = HandsAt(run, out _);
            if (cover != null)
            {
                if (Holding) DropHeld(run);
                held = cover.MakeItem(EvoGroundCover.TestTwig, at);
            }
            everLit = true; tribes.fireKnowers.Add(id);
            TestCraftKit();                            // (every material on the craft table)
            if (Holding && !held.IsRock) { torchAll = torchLeft = BurnTime(held); }
            notice = Holding ? "Test kit: home here, fire known, a burning twig in hand, every craft material · walk 7-10 m off, hold Q and pick the hearth"
                             : "Test kit: home here, fire known (no ground cover for a twig) · walk 7-10 m off, hold Q and pick the hearth";
        }

        // ------------------------------------------------------------ the hearth
        // Once you know fire: pick it from the build menu (hold Q, EvoPossession.Build) within HearthRange of your home to build a hearth there (a ring of stones round a
        // fire bed). Built holding a burning stick, it's lit; else bring one to it. A lit hearth lights sticks held to it.
        public const float HearthRange = 14f, HearthMinFromHome = 6.5f;   // the home's ring grows to ~5.6 m; the hearth reaches ~1.5 m toward it
        public bool hearthOn, hearthLit;
        public Vector3 hearthAt;                     // world (Unity space), on the ground
        float hearthMadeAt = -1f, hearthT = -1f;
        Vector3 hearthGatherAt;
        /// <summary>Seconds since the hearth was built (-1: none); and, building it, seconds into the hold (-1: not).</summary>
        public float HearthBuildT => hearthMadeAt < 0f ? -1f : Time.realtimeSinceStartup - hearthMadeAt;
        public float HearthGatherT => hearthT;
        public Vector3 HearthGatherAt => hearthGatherAt;

        void BuildHearth(SimRun run)
        {
            bool burning = hearthOn && hearthLit;
            hearthOn = true; hearthFace = Vector3.zero; hearthAt = hearthGatherAt; hearthMadeAt = Time.realtimeSinceStartup;
            hearthLit = acting != null ? burning : Lit;
            journal.Done("hearth");
            if (acting != null) { notice = "A hearth by your home: the host can light it with a burning stick"; return; }    // (guests hold nothing)
            notice = hearthLit ? $"A hearth by your home: you set your burning {held.Name} in it and it takes"
                               : "A hearth by your home: bring a burning stick to light it";
        }

        /// <summary>Each frame: a burning stick brought to a cold hearth lights it; a lit hearth lights a stick held to it.</summary>
        void HearthStep(SimRun run)
        {
            if (!hearthOn || !Holding || held.IsRock) return;
            var at = StickTip(run, out float slack);
            if ((at - HearthFlameAt).magnitude > CatchFromHearth + slack) return;
            if (Lit && !hearthLit) { hearthLit = true; notice = "Your hearth is lit"; }
        }

        // ------------------------------------------------------------ throwing
        // The throw's energy is the arm's work: its muscle (the chain's thinnest cross-section, against the reference
        // limb's) times how far it swings (its length, a long arm a long lever), times the grip (a clumsy paw loses some).
        // Speed = sqrt(2 E / mass): a pebble flies, a log barely leaves the hand. Thrown ahead of you, rising ~35°.
        /// <summary>Joules per unit of arm work (a reference arm, S = R_REF², 0.6 long, puts ~50 J into a throw).</summary>
        const float ThrowWork = 85f;
        const float ThrowMinSpeed = 1.5f, ThrowMaxSpeed = 24f, ThrowPitch = 35f;
        float throwSpeed;                                              // the last throw's speed (reported when it lands)
        EvoGroundCover.Item thrownLast;                                // ...and what was thrown
        // the throw's swing (the club blow's wind-up and chop, EvoCreatures.ThrowPose): it leaves the hand early in the chop
        public const float ThrowRelease = 0.46f, ThrowDur = 0.9f;
        float throwT = -1f;
        /// <summary>Seconds into a throw's swing (-1: not throwing): the director hands it to EvoCreatures.</summary>
        public float ThrowT => throwT;
        /// <summary>A burning stick thrown sets what it lands in alight with at least this much to burn; sparks off a
        /// rock need as much as lightning does (SimRun.SetAlight).</summary>
        const double LitCatches = 0.12, SparkCatches = 0.35;

        /// <summary>How hard your grasping limb throws (J, before the thing's weight): 0 with no grasping limb.</summary>
        public unsafe float ThrowEnergy(SimRun run)
        {
            if (run == null || slot < 0) return 0f;
            ref var k = ref run.k;
            int c = GraspLimb(k, slot, out double grip);
            if (c < 0) return 0f;
            int gi = slot * SimKernel.NG;
            var row = stackalloc double[SimKernel.NG];
            for (int q = 0; q < SimKernel.NG; q++) row[q] = k.genes[gi + q];
            var m = LimbChains.Measure(row + LimbChains.Off(c), k.genes[gi]);
            double muscle = m.S / (LimbChains.R_REF * LimbChains.R_REF);
            double lever = System.Math.Clamp(m.L, 0.2, 1.5);
            double q01 = 0.5 + 0.5 * System.Math.Clamp((grip - GraspMin) / (GraspFull - GraspMin), 0.0, 1.0);
            return (float)(ThrowWork * System.Math.Min(muscle, 4.0) * lever * q01);
        }

        /// <summary>Throw what you hold: from the hand as drawn, ahead of you and up, as fast as the arm's strength and
        /// the thing's weight allow. A lit stick burns on in the air and sets the ground it lands on alight.</summary>
        void ThrowHeld(SimRun run)
        {
            if (!Holding) return;
            if (cover == null || run == null || slot < 0 || !AliveIn(run)) { DropHeld(run); return; }
            var body = HandsAt(run, out _);
            var up = body.normalized;
            Vector3 from, facing; Quaternion rot; float sc;
            if (heldDrawn == null || !heldDrawn(out from, out rot, out sc, out facing))
            {   // not drawn just now: from a little above where you stand, facing the camera's way
                facing = Camera.main != null ? Camera.main.transform.forward : Vector3.Cross(up, Vector3.right);
                from = body + up * 0.6f; rot = Quaternion.identity; sc = held.m.lossyScale.x;
            }
            facing -= Vector3.Dot(facing, up) * up;
            if (facing.sqrMagnitude < 1e-6f) facing = Vector3.Cross(up, Vector3.right);
            facing.Normalize();
            var side = Vector3.Cross(up, facing);
            var dir = Quaternion.AngleAxis(-ThrowPitch, side) * facing;      // pitched up
            float mass = EvoGroundCover.Mass(held);
            float E = ThrowEnergy(run);
            float speed = Mathf.Clamp(Mathf.Sqrt(2f * E / mass), ThrowMinSpeed, ThrowMaxSpeed);
            // tumbling: a stick turns end over end (faster the faster it goes), a rock spins less
            cover.ItemMesh(held, out _, out float len);
            float spin = held.IsRock ? speed * 40f : Mathf.Clamp(speed * 120f / Mathf.Max(0.3f, len * sc), 180f, 900f);
            cover.Throw(held, from, rot, sc, dir * speed, -spin, Lit ? TorchStrength : 0f);
            throwSpeed = speed; thrownLast = held;
            notice = mass > 3f && speed < 4f ? $"You heave the {held.Name}: it's too heavy to throw far"
                   : $"You throw the {held.Name}";
            held = default; torchLeft = 0f;
            run.k.ctrlWeapon = 0; run.k.ctrlWeaponReach = 0;
        }

        /// <summary>The throw's swing: let go at ThrowRelease, done at ThrowDur.</summary>
        void ThrowStep(SimRun run)
        {
            if (throwT < 0f) return;
            float t0 = throwT;
            throwT += Time.deltaTime;
            if (t0 < ThrowRelease && throwT >= ThrowRelease) ThrowHeld(run);
            if (throwT >= ThrowDur) throwT = -1f;
        }

        /// <summary>What thrown things did when they came down (EvoGroundCover.landings): a burning stick sets the brush or
        /// grass alight (and burns up in it), a rock striking another may spark a fire; else, how far it went.</summary>
        void Landings(SimRun run)
        {
            if (cover == null || cover.landings.Count == 0) return;
            foreach (var l in cover.landings)
            {
                if (!l.lit && !l.spark && CatchInNest(run, l)) continue;   // thrown over the nest: the craft table takes it
                var s = EvoPlanet.ToSim(l.at);
                if (l.lit)
                {
                    int r = run != null ? run.SetAlight(s.x, s.y, s.z, LitCatches) : 0;
                    if (r > 0)
                    {
                        cover.Take(l.item);                                     // it burns up in the fire it lit
                        notice = r == SimKernel.FIRE_WOOD ? $"Your burning {l.item.Name} lands in the brush {l.dist:0} m away: it goes up in flames"
                                                           : $"Your burning {l.item.Name} lands {l.dist:0} m away: the grass catches";
                    }
                    else if (r < 0) { cover.Take(l.item); notice = $"Your burning {l.item.Name} lands in the fire"; }
                    else notice = $"Your burning {l.item.Name} lands {l.dist:0.0} m away, but nothing there catches: it goes out";
                }
                else if (l.spark)
                {
                    int r = run != null ? run.SetAlight(s.x, s.y, s.z, SparkCatches) : 0;
                    notice = r > 0 ? $"Rock strikes rock: sparks fly and the {(r == SimKernel.FIRE_WOOD ? "brush" : "grass")} catches fire!"
                                   : "Rock strikes rock: sparks fly, but nothing catches";
                }
                else if (l.rest && l.item.kind == thrownLast.kind)
                    notice = $"Your {l.item.Name} lands {l.dist:0.0} m away (thrown at {throwSpeed:0.0} m/s)";
            }
            cover.landings.Clear();
        }

        /// <summary>Put down what you hold, at your feet (or lose it, gone from the world, if there's no body).</summary>
        void DropHeld(SimRun run)
        {
            if (!Holding) return;
            if (cover != null && run != null && slot >= 0)
            {
                ref var k = ref run.k;
                var at = EvoPlanet.ToUnity(new Vector3((float)lastX, (float)lastY, (float)lastZ));
                if (AliveIn(run)) at = EvoPlanet.ToUnity(new Vector3((float)k.pos[slot * 3], (float)k.pos[slot * 3 + 1], (float)k.pos[slot * 3 + 2]));
                cover.Drop(held, at, id * 37f % 360f);
            }
            held = default; torchLeft = 0f; throwT = -1f;   // put down, a lit stick goes out
            if (run != null) { run.k.ctrlWeapon = 0; run.k.ctrlWeaponReach = 0; }
        }
    }
}
