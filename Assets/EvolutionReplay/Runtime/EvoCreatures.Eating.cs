using System.Collections.Generic;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Eating fruit, drawn so the mouth really goes to a fruit and bites it.
    ///
    /// The animal you play eats one real fruit per bout (EvoPossession.EatSeconds), picked off the plant it's eating
    /// from (EvoPlants.PickFruit, lowest and nearest first) and taken off the plant while it's eaten (EvoPlants.Hide):
    /// - with arms (limb chains that aren't legs, tails or head chains; or claws) and a fruit small enough to hold, an
    ///   arm reaches out, grasps it, brings it to the mouth and the head bites it three times;
    /// - otherwise a fruit small enough for the mouth is plucked with a snap and chewed, head raised, then swallowed;
    /// - a fruit too big for that has three bites taken out of it where it hangs.
    /// The body leans in (and rears up for a high fruit, hops for one out of reach) so the mouth meets the fruit.
    ///
    /// Everyone else eating from a plant (the sim's act 1) goes for the real fruit nearest its mouth in a loop of
    /// lean in, snap, pull back and chew, rearing or hopping for high fruit; their fruit stays on the plant.</summary>
    public sealed partial class EvoCreatures
    {
        /// <summary>The animal you play, set by the director every frame (id -1: none). t: how far through eating
        /// one fruit (0..1; -1 not eating); serial: a new value is a new fruit; plant: the plant slot it eats from.</summary>
        public struct PlayerEat { public int id, plant, serial; public float t; }
        public PlayerEat playerEat = new PlayerEat { id = -1, plant = -1, t = -1f };

        // the fruit the player has eaten off its current plant stay off it (until its fruit level changes)
        int eatenPlant = -1, maskA, maskB; Mesh srcA, srcB;

        /// <summary>One frame of an eating move. reach: body and head go to the fruit (1 = mouth on it); amt: how far
        /// the head turns to it; chomp: a bite (0..1 pulse); raise: head up (degrees); chew: a chewing nod (-1..1);
        /// scale: what's left of the fruit; hand: an arm reaches (1 = at the fruit); toMouth: the hand brings it to the
        /// mouth; attach: where the fruit is (0 on the plant, 1 in the mouth, 2 in the hand).</summary>
        struct EatFrame { public float reach, amt, chomp, raise, chew, scale, hand, toMouth; public int attach; }

        static float Bump(float a, float b, float x) => x <= a || x >= b ? 0f : Mathf.Sin((x - a) / (b - a) * Mathf.PI);

        /// <summary>Eating one fruit, u = 0..1 through the bout.</summary>
        static EatFrame PlayerFrame(float u, bool grasp, bool pluck)
        {
            var f = new EatFrame { scale = 1f };
            if (grasp)
            {
                // reach out, grasp, bring it up to the mouth, three bites, let the arm down
                f.hand = Smooth(0f, 0.24f, u) * (1f - Smooth(0.88f, 1f, u));
                f.toMouth = Smooth(0.3f, 0.48f, u);
                f.attach = u >= 0.25f && u < 0.9f ? 2 : 0;
                float b1 = Bump(0.5f, 0.6f, u), b2 = Bump(0.62f, 0.72f, u), b3 = Bump(0.74f, 0.84f, u);
                f.chomp = Mathf.Max(b1, Mathf.Max(b2, b3));
                f.amt = Mathf.Max(0.5f * Smooth(0f, 0.18f, u) * (1f - Smooth(0.3f, 0.45f, u)), 0.35f + 0.65f * f.chomp) * (1f - Smooth(0.86f, 0.94f, u));
                f.scale = 1f - 0.3f * Smooth(0.54f, 0.57f, u) - 0.3f * Smooth(0.66f, 0.69f, u) - 0.4f * Smooth(0.78f, 0.81f, u);
                f.chew = u > 0.5f && u < 0.9f ? Mathf.Sin((u - 0.5f) * 40f) * (1f - f.chomp) : 0f;
                f.raise = 18f * Bump(0.86f, 1f, u);                                       // the swallow
                return f;
            }
            if (pluck)
            {
                // lean in, snap it off, pull back with it, chew with the head up, swallow
                f.reach = Smooth(0f, 0.24f, u) * (1f - Smooth(0.3f, 0.46f, u));
                f.amt = f.reach;
                f.chomp = Bump(0.2f, 0.3f, u);
                f.attach = u >= 0.27f ? 1 : 0;
                float c = Mathf.Clamp01((u - 0.44f) / 0.44f);
                f.chew = u > 0.44f && u < 0.88f ? Mathf.Sin(c * Mathf.PI * 6f) : 0f;   // three chews
                f.scale = u < 0.44f ? 1f : u < 0.9f ? Mathf.Lerp(1f, 0.35f, c) : 0f;
                f.raise = 14f * Smooth(0.3f, 0.44f, u) * (1f - Smooth(0.84f, 0.9f, u)) + 24f * Bump(0.88f, 1f, u);
                return f;
            }
            // too big to take: three bites out of it where it hangs, pulling back a little to chew between them
            float a1 = Bump(0.22f, 0.34f, u), a2 = Bump(0.44f, 0.56f, u), a3 = Bump(0.66f, 0.78f, u);
            f.chomp = Mathf.Max(a1, Mathf.Max(a2, a3));
            f.reach = Smooth(0f, 0.2f, u) * (1f - Smooth(0.8f, 0.95f, u)) * (0.78f + 0.22f * f.chomp);
            f.amt = f.reach;
            f.scale = 1f - 0.3f * Smooth(0.27f, 0.3f, u) - 0.3f * Smooth(0.49f, 0.52f, u) - 0.4f * Smooth(0.71f, 0.74f, u);
            f.chew = u > 0.3f && u < 0.92f ? Mathf.Sin(u * 50f) * (1f - f.chomp) : 0f;
            f.raise = 8f * (Bump(0.32f, 0.46f, u) + Bump(0.54f, 0.68f, u)) + 16f * Bump(0.8f, 1f, u);
            return f;
        }

        /// <summary>Everyone else at a plant: lean in, snap, pull back, chew; c = 0..1 through one round.</summary>
        static EatFrame NpcFrame(float c)
        {
            var f = new EatFrame { scale = 1f };
            f.reach = Smooth(0f, 0.22f, c) * (1f - Smooth(0.4f, 0.6f, c));
            f.chomp = Bump(0.18f, 0.3f, c);
            f.amt = 0.25f + 0.75f * f.reach;
            f.chew = c > 0.58f ? Mathf.Sin((c - 0.58f) / 0.42f * Mathf.PI * 4f) * 0.8f : 0f;
            f.raise = 10f * Smooth(0.34f, 0.5f, c) * (1f - Smooth(0.86f, 1f, c));
            return f;
        }

        /// <summary>This frame of its eating (and a hop at the bite when the fruit hangs out of reach). Zero when it
        /// isn't eating from a plant.</summary>
        EatFrame EatFrameFor(Pose pose, in AnimalState a, bool player, in Traits tr)
        {
            EatFrame f;
            if (pose.act != 1 || !pose.hasTgt) { f = new EatFrame { scale = 1f }; pose.eatAmt = pose.eatChomp = pose.eatRaise = pose.eatChew = 0f; return f; }
            float c;
            if (player) { c = Mathf.Clamp01(playerEat.t); f = PlayerFrame(c, pose.grasp, pose.pluck); }
            else
            {
                float period = 1.4f + 0.9f * Hash01(a.id, 3);
                c = pose.actTime / period + Hash01(a.id, 5);
                c -= Mathf.Floor(c);
                f = NpcFrame(c);
            }
            // fruit hanging higher than it can reach even rearing: jump for it, timed to land the bite at the top
            bool hopNow = player ? !pose.grasp && pose.eatCycle < 0.06f && c >= 0.06f : pose.eatCycle < 0.08f && c >= 0.08f;
            if (hopNow && pose.eatShort > 0.08f * tr.S && pose.hop < 0f && speciesPairs[a.species] > 0 && !a.flying) pose.hop = 0f;
            pose.eatCycle = c;
            pose.eatAmt = f.amt; pose.eatChomp = f.chomp; pose.eatRaise = f.raise; pose.eatChew = f.chew;
            return f;
        }

        /// <summary>How the body has to move for the mouth to meet the fruit (or, grasping, for the arm to reach it):
        /// lunge forward (world units) and rear up about the hips (degrees), eased; eatShort = how far it still falls short
        /// above (a hop's worth).</summary>
        void SolveEat(Pose pose, PartInfo head, List<Part> list, Quaternion Q, Vector3 O, float sc, float hindX, float dt)
        {
            var lt = Quaternion.Inverse(Q) * (pose.tgt - O) / Mathf.Max(0.05f, sc);
            float lunge, rear = 0f, shortBy = 0f;
            if (pose.grasp && pose.armIdx >= 0 && ArmsOf(list) is var arms && pose.armIdx < arms.Count)
            {
                var arm = arms[pose.armIdx];
                var d = Quaternion.Inverse(Q) * (pose.fruit.p - O) / Mathf.Max(0.05f, sc) - arm.segs[0].pivot;
                float reach = 0.8f * arm.len;
                lunge = Mathf.Clamp(d.x - Mathf.Sqrt(Mathf.Max(0f, reach * reach - d.y * d.y - d.z * d.z)), 0f, 2.2f * arm.len);
            }
            else
            {
                Vector3 N = head.pivot, M = head.foot;
                float frM = pose.hasFruit ? pose.fruit.r / Mathf.Max(0.05f, sc) : 0.15f;
                float hl = (M - N).magnitude + 0.6f * frM;
                float a0 = Mathf.Atan2(M.y - N.y, new Vector2(M.x - N.x, M.z - N.z).magnitude);
                var d = lt - N;
                float e = Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude);
                rear = Mathf.Clamp((e - a0) * Mathf.Rad2Deg - 40f, 0f, 30f);                // high fruit: up on the hind legs
                var ph = new Vector3(hindX, 0f, 0f);
                var Nr = Quaternion.AngleAxis(rear, Vector3.forward) * (N - ph) + ph;
                d = lt - Nr;
                float side = Mathf.Sqrt(d.y * d.y + d.z * d.z);
                lunge = Mathf.Clamp(d.x - Mathf.Sqrt(Mathf.Max(0f, hl * hl - side * side)), -0.5f * hl, 3f * hl);
                if (d.y > 0f) shortBy = Mathf.Max(0f, side - hl);
            }
            float k = Mathf.Clamp01(dt * 6f);
            pose.eatLunge = Mathf.Lerp(pose.eatLunge, lunge * sc, k);
            pose.rear = Mathf.Lerp(pose.rear, rear, k);
            pose.eatShort = shortBy * sc;
        }

        void RelaxEat(Pose pose, float dt)
        {
            float k = Mathf.Clamp01(dt * 4f);
            pose.eatLunge = Mathf.Lerp(pose.eatLunge, 0f, k);
            pose.rear = Mathf.Lerp(pose.rear, 0f, k);
            pose.eatShort = 0f;
        }

        /// <summary>The player's fruit: at a new fruit, pick it (lowest, nearest the mouth, on the plant being eaten from),
        /// take it off the plant and decide how it's eaten; every frame, aim at where it is now.</summary>
        void PlayerTarget(Pose pose, Vector3 bodyPos, PartInfo head, List<Part> list, Quaternion Q, Vector3 O, float sc)
        {
            var plants = world.plants;
            if (plants == null) { pose.hasTgt = false; return; }
            if (pose.eatSerial != playerEat.serial)
            {
                pose.eatSerial = playerEat.serial;
                if (playerEat.plant != eatenPlant) { eatenPlant = playerEat.plant; srcA = srcB = null; maskA = maskB = 0; }
                var near = pose.mouthOk ? pose.mouthW : bodyPos;
                var upv = data.IsPlanet ? bodyPos.normalized : Vector3.up;
                bool ok = plants.PickFruit(near, 0f, playerEat.plant, upv, 0.8f, out var pick);
                if (!ok && (maskA | maskB) != 0)
                {   // every fruit it shows is eaten already: start over on them
                    maskA = maskB = 0;
                    plants.Hide(eatenPlant, null, 0, null, 0);
                    ok = plants.PickFruit(near, 0f, playerEat.plant, upv, 0.8f, out pick);
                }
                pose.hasFruit = ok;
                pose.fruitMesh = null; pose.grasp = false; pose.pluck = false; pose.armIdx = -1; pose.handOk = false;
                if (ok)
                {
                    pose.fruit = pick;
                    pose.fruitMesh = plants.Loose(pick);
                    if (pick.fallen) { if (srcB != pick.src) { srcB = pick.src; maskB = 0; } maskB |= 1 << pick.idx; }
                    else { if (srcA != pick.src) { srcA = pick.src; maskA = 0; } maskA |= 1 << pick.idx; }
                    // hands if it has them and the fruit fits one; else the mouth: plucked if it fits, else bitten
                    var arms = ArmsOf(list);
                    float best = float.MaxValue;
                    var lp = Quaternion.Inverse(Q) * (pick.p - O) / Mathf.Max(0.05f, sc);
                    for (int i = 0; i < arms.Count; i++)
                    {
                        if (pick.r > 0.3f * arms[i].len * sc || arms[i].len * sc < 0.08f) continue;
                        float d = (lp - arms[i].segs[0].pivot).sqrMagnitude;
                        if (d < best) { best = d; pose.armIdx = i; }
                    }
                    pose.grasp = pose.armIdx >= 0;
                    pose.pluck = !pose.grasp && pick.r <= 1.1f * (head.foot - head.knee).magnitude * sc;
                }
            }
            pose.hasTgt = pose.hasFruit;
            // what the head goes for: the fruit where it hangs, or in the hand once it's held
            pose.tgt = pose.grasp && pose.handOk && Mathf.Clamp01(playerEat.t) >= 0.25f ? pose.handW : pose.fruit.p;
        }

        /// <summary>Hide what the player has eaten off its plant (call once a frame, after drawing).</summary>
        void UpdateEatenHide()
        {
            if (world.plants == null) return;
            if (playerEat.id < 0) { eatenPlant = -1; srcA = srcB = null; maskA = maskB = 0; }
            world.plants.Hide(eatenPlant, srcA, maskA, srcB, maskB);
        }

        // ------------------------------------------------------------ arms
        /// <summary>A limb that can hold food: a chain of segments (or one claw) from its socket, with its tip (body space)
        /// and full length.</summary>
        sealed class Arm { public PartInfo[] segs; public Vector3 tip; public float len; }
        readonly Dictionary<List<Part>, List<Arm>> armCache = new Dictionary<List<Part>, List<Arm>>();

        List<Arm> ArmsOf(List<Part> list)
        {
            if (armCache.TryGetValue(list, out var arms)) return arms;
            if (armCache.Count > 128) armCache.Clear();
            arms = new List<Arm>();
            foreach (var p in list)
            {
                if (p.info.kind == "claw")
                {
                    var tip = Farthest(p.mesh, p.info.pivot);
                    arms.Add(new Arm { segs = new[] { p.info }, tip = tip, len = (tip - p.info.pivot).magnitude });
                }
                else if (p.info.kind == "segarm" && p.info.pair == 0)
                {
                    var segs = new List<PartInfo> { p.info };
                    Part last = p;
                    for (bool more = true; more; )
                    {
                        more = false;
                        foreach (var q in list)
                            if (q.info.kind == "segarm" && q.info.parent == segs[segs.Count - 1]) { segs.Add(q.info); last = q; more = true; break; }
                    }
                    var tip = Farthest(last.mesh, last.info.pivot);
                    float len = 0f;
                    for (int s = 0; s + 1 < segs.Count; s++) len += (segs[s + 1].pivot - segs[s].pivot).magnitude;
                    len += (tip - segs[segs.Count - 1].pivot).magnitude;
                    arms.Add(new Arm { segs = segs.ToArray(), tip = tip, len = len });
                }
            }
            return armCache[list] = arms;
        }

        static Vector3 Farthest(Mesh m, Vector3 from)
        {
            var v = m.vertices; float best = -1f; var b = from;
            foreach (var p in v) { float d = (p - from).sqrMagnitude; if (d > best) { best = d; b = p; } }
            return b;
        }

        // where the grasping arm's segments were drawn this frame (overwritten once the arm is solved)
        readonly Part[] armPart = new Part[16];
        readonly int[] armSlot = new int[16];
        readonly Matrix4x4[] armLoc = new Matrix4x4[16], armDelta = new Matrix4x4[16];
        readonly Vector3[] armCur = new Vector3[17];

        /// <summary>Bend the arm (CCD, from the pose it was drawn in) so its tip reaches goal (world), weight w.</summary>
        void SolveArm(Arm arm, in Matrix4x4 body, Vector3 goalW, float w, Pose pose)
        {
            int n = arm.segs.Length;
            if (n > armPart.Length) return;
            for (int s = 0; s < n; s++) if (armPart[s] == null) return;
            var inv = body.inverse;
            for (int s = 0; s < n; s++)
            {
                armLoc[s] = inv * armPart[s].matrices[armSlot[s]];
                armDelta[s] = Matrix4x4.identity;
                armCur[s] = armLoc[s].MultiplyPoint3x4(arm.segs[s].pivot);
            }
            armCur[n] = armLoc[n - 1].MultiplyPoint3x4(arm.tip);
            var G = Vector3.Lerp(armCur[n], inv.MultiplyPoint3x4(goalW), w);
            float tol = arm.len * 0.01f;
            for (int it = 0; it < 8 && (armCur[n] - G).sqrMagnitude > tol * tol; it++)
                for (int j = n - 1; j >= 0; j--)
                {
                    Vector3 a = armCur[n] - armCur[j], b = G - armCur[j];
                    if (a.sqrMagnitude < 1e-10f || b.sqrMagnitude < 1e-10f) continue;
                    var r = Quaternion.RotateTowards(Quaternion.identity, Quaternion.FromToRotation(a, b), 35f);
                    var M = Matrix4x4.Translate(armCur[j]) * Matrix4x4.Rotate(r) * Matrix4x4.Translate(-armCur[j]);
                    for (int s = j; s < n; s++) armDelta[s] = M * armDelta[s];
                    for (int q = j + 1; q <= n; q++) armCur[q] = M.MultiplyPoint3x4(armCur[q]);
                }
            for (int s = 0; s < n; s++) armPart[s].matrices[armSlot[s]] = body * armDelta[s] * armLoc[s];
            pose.handW = body.MultiplyPoint3x4(armCur[n]);
            pose.handOk = true;
        }

        // ------------------------------------------------------------ held sticks and stones
        readonly Part[] heldPart = new Part[16];
        readonly int[] heldSlot = new int[16];

        /// <summary>The arm holding the player's stick or rock: the grasping chain's (heldChain), else the first arm; never
        /// the one busy with a fruit.</summary>
        Arm HoldingArm(List<Part> list, Arm busy)
        {
            var arms = ArmsOf(list);
            Arm pick = null;
            foreach (var arm in arms)
            {
                if (arm == busy) continue;
                if (heldChain >= 0 && arm.segs[0].chain == heldChain) return arm;
                pick ??= arm;
            }
            return pick;
        }

        /// <summary>The held item at the arm's tip as drawn this frame: a stick gripped near its end, raised like a club
        /// ahead of the body; a rock in the hand.</summary>
        void DrawHeld(Arm arm, in Matrix4x4 body, float S)
        {
            var cover = world.cover;
            int last = arm.segs.Length - 1;
            if (cover == null || last < 0 || last >= heldPart.Length || heldPart[last] == null) return;
            var M = heldPart[last].matrices[heldSlot[last]];
            var tip = M.MultiplyPoint3x4(arm.tip);
            var mesh = cover.ItemMesh(heldItem, out var axis, out float len);
            if (mesh == null || len < 1e-4f) return;
            var fwd = body.MultiplyVector(Vector3.right).normalized;
            var up = body.MultiplyVector(Vector3.up).normalized;
            bool rock = heldItem.IsRock;
            float want = rock ? 0.3f * S : 0.95f * S;                       // a rock fills the hand; a stick about a body long
            float sc = want / len;
            var dir = rock ? fwd : (fwd * 0.75f + up * 0.65f).normalized;
            var rot = Quaternion.FromToRotation(axis, dir);
            var pos = rock ? tip + fwd * (want * 0.35f) : tip + dir * (want * 0.3f);
            var m = Matrix4x4.TRS(pos, rot, Vector3.one * sc) * Matrix4x4.Translate(-mesh.bounds.center);
            cover.DrawItem(heldItem, m);
        }

        /// <summary>Draw the fruit being eaten: where it hung, in the mouth, or in the hand, shrinking with each bite.</summary>
        void DrawEatenFruit(Pose pose, in EatFrame f)
        {
            if (!pose.hasFruit || pose.fruitMesh == null || f.scale <= 0.02f || world.plants == null) return;
            var pos = pose.fruit.p;
            if (f.attach == 2 && pose.handOk) pos = pose.handW;
            else if (f.attach == 1 && pose.mouthOk)
            {
                var dir = pose.mouthW - pose.neckW;
                pos = pose.mouthW + (dir.sqrMagnitude > 1e-8f ? dir.normalized : Vector3.zero) * pose.fruit.r * 0.45f;
            }
            var m = pose.fruit.m;
            world.plants.DrawLoose(pose.fruitMesh, Matrix4x4.TRS(pos, m.rotation, m.lossyScale * f.scale));
        }
    }
}
