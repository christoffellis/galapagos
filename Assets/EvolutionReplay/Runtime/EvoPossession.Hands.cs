using UnityEngine;
using UnityEngine.InputSystem;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Live play: things held in a grasping limb. With a limb whose tip is mostly a hand (and isn't a leg or a
    /// tail), G picks up the stick or rock nearest you on the ground (EvoGroundCover.Pickups) and G again puts it down.
    /// Held, it's drawn in that hand (EvoCreatures.held) and your bites hit harder (SimKernel.ctrlWeapon): a stick
    /// also reaches further, a rock hits hardest. Without a grasping limb none of it shows.</summary>
    public sealed partial class EvoPossession
    {
        // ---- tuning
        /// <summary>How much of a hand a limb's tip must be (grip, not a leg, not a tail) to hold things.</summary>
        public const double GraspMin = 0.25;
        const double StickHit = 0.35, StickReach = 0.8, RockHit = 0.6;
        /// <summary>How far from you (beyond your reach) a stick or rock can be picked up.</summary>
        const float PickExtra = 1.5f;

        public EvoGroundCover cover;                 // set by the director (the floor the sticks and stones lie on)
        public EvoGroundCover.Item held;             // what you hold (Valid: something)
        public bool Holding => held.Valid;

        /// <summary>The limb chain best at holding things (-1: none can).</summary>
        public static unsafe int GraspLimb(in SimKernel k, int s)
        {
            int best = -1; double bestG = GraspMin;
            int gi = s * SimKernel.NG;
            double size = k.genes[gi];
            var row = stackalloc double[SimKernel.NG];
            for (int q = 0; q < SimKernel.NG; q++) row[q] = k.genes[gi + q];
            for (int c = 0; c < LimbChains.MAXC; c++)
            {
                var m = LimbChains.Measure(row + LimbChains.Off(c), size);
                if (!m.Present) continue;
                double g = LimbChains.Grip(m) * (1 - m.legW) * (1 - m.tailW);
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
            ref var k = ref run.k;
            var at = EvoPlanet.ToUnity(new Vector3((float)k.pos[slot * 3], (float)k.pos[slot * 3 + 1], (float)k.pos[slot * 3 + 2]));
            float r = (float)k.stats[slot * SimKernel.NS + 4] + PickExtra;
            return cover.NearestItem(at, r, out item);
        }

        void HandsKey(SimRun run, Keyboard kb)
        {
            ref var k = ref run.k;
            if (Holding && GraspLimb(k, slot) < 0) { DropHeld(run); notice = "No hand to hold it with: you let it fall"; }
            if (kb.gKey.wasPressedThisFrame)
            {
                if (Holding) { notice = $"You put the {held.Name} down"; DropHeld(run); }
                else if (PickTarget(run, out var it))
                {
                    cover.Take(it); held = it;
                    quests.Done("pickup", levels);
                    notice = it.IsRock ? "You pick up a rock: your bites hit much harder" : "You pick up a stick: your bites reach further and hit harder";
                }
                else if (HasGrasper(run)) notice = "No stick or rock in reach";
            }
            k.ctrlWeapon = !Holding ? 0.0 : held.IsRock ? RockHit : StickHit;
            k.ctrlWeaponReach = Holding && !held.IsRock ? StickReach : 0.0;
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
            held = default;
            if (run != null) { run.k.ctrlWeapon = 0; run.k.ctrlWeaponReach = 0; }
        }
    }
}
