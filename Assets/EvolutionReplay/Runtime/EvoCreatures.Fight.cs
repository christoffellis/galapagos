using System.Collections.Generic;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Fights with some action. The sim only says an animal is biting (act 4); drawn, the biter fights in
    /// attacks of three kinds, one after another, with a beat of circling and snarling between:
    ///   a pounce: it crouches and coils, springs off its feet, bites and snaps shut, shakes its head with the grip, recoils;
    ///   a rear and slam (four legs): up on its hind legs roaring with its arms up, then down hard with a swipe;
    ///   a grip and thrash: it darts in, clamps on and wrenches side to side, pulling back;
    ///   a club blow (only the player, holding a stick or rock: EvoPossession.Hands): it rears back with the thing raised
    ///   overhead, then lunges and brings it down hard (a rock pounds, with a second smaller blow).
    /// Its tail lashes, its hackles are up. Every blow that lands knocks the animal it's fighting back and twists it away
    /// (its head whips round, it yelps), with a burst at the hit; it cowers between blows. Dust kicks up where they
    /// spring, land and slam.
    ///
    /// Purely visual: the bodies move off where the sim has them and come back (offsets of a fraction of a body), the
    /// dice are the pose's own (Rnd), and nothing goes back to the sim.</summary>
    public sealed partial class EvoCreatures
    {
        [Tooltip("How much fights move: pounces, rearing, thrashing, knock-backs (0 = just the bite)")]
        public float fightAction = 1f;
        /// <summary>Checks: this animal is drawn biting (fighting its nearest neighbour) whatever the sim says (-1 = none).</summary>
        [System.NonSerialized] public int forceBiteId = -1;

        const int FightPounce = 0, FightRear = 1, FightThrash = 2, FightClub = 3;

        /// <summary>A blow landed this frame on an animal (by id), taken by it when it is next drawn.</summary>
        struct Hit { public Vector3 dir; public float k; }
        readonly Dictionary<int, Hit> hits = new Dictionary<int, Hit>();

        /// <summary>Checks: where an animal stands (drawn) and what it's going for (its target), if it has one.</summary>
        /// <summary>Where an animal's body was last drawn (world, before the display curve), if it has been.</summary>
        public bool DrawnAt(int id, out Vector3 at)
        {
            at = Vector3.zero;
            if (!poses.TryGetValue(id, out var p)) return false;
            at = p.drawn.GetColumn(3);
            return at != Vector3.zero;
        }

        public bool FightInfo(int id, out Vector3 at, out Vector3 tgt)
        {
            at = tgt = Vector3.zero;
            if (!poses.TryGetValue(id, out var p) || !p.hasTgt) return false;
            at = p.drawn.GetColumn(3); tgt = p.tgt;
            return true;
        }

        static float Trap(float t, float a, float b, float c, float d) => Smooth(a, b, t) * (1f - Smooth(c, d, t));

        /// <summary>One frame of fighting, for the biter (attacks) and for anything being hit (knock-backs). Outputs go on
        /// the pose (fight* and flinch*), applied where the body is placed.</summary>
        void UpdateFight(in AnimalState a, Pose pose, in Traits tr, in EvoWorld.Spot spot, Quaternion Q, Vector3 bodyPos,
                         List<Part> list, bool onLand, bool acting, float dt)
        {
            float S = tr.S;
            // ---- being hit
            if (hits.TryGetValue(a.id, out var h))
            {
                hits.Remove(a.id);
                pose.flinchT = 0f; pose.flinchK = Mathf.Max(h.k, pose.flinchK * 0.5f); pose.flinchDir = h.dir;
                pose.cowerT = 1.8f;
            }
            pose.flinchT += dt;
            pose.cowerT = Mathf.Max(0f, pose.cowerT - dt);
            float fl = pose.flinchK * (1f - Mathf.Exp(-pose.flinchT / 0.035f)) * Mathf.Exp(-pose.flinchT / 0.22f) * fightAction;
            if (pose.flinchT > 1.5f) pose.flinchK = 0f;
            var dl = Quaternion.Inverse(Q) * pose.flinchDir;
            float cower = Smooth(0f, 0.6f, pose.cowerT) * (pose.act == 4 ? 0f : 1f) * fightAction;   // one fighting back stands up to it
            pose.flinchOff = pose.flinchDir * 0.16f * S * fl;
            pose.flinchRoll = dl.z * 16f * fl;
            pose.flinchPitch = -dl.x * 10f * fl;
            pose.flinchHead = (dl.z >= 0f ? 1f : -1f) * 22f * fl;
            pose.flinchJaw = 30f * fl;
            pose.flinchLift = -0.05f * S * cower + 0.04f * S * fl;
            pose.cower = cower;

            // ---- attacking
            bool fighting = acting && onLand && pose.act == 4 && pose.hasTgt && fightAction > 0f;
            pose.fightW = Mathf.MoveTowards(pose.fightW, fighting ? 1f : 0f, dt * 4f);
            pose.fightFwd = pose.fightSide = pose.fightLift = pose.fightHop = pose.fightPitch = pose.fightRoll = pose.fightTilt = 0f;
            pose.fightStrike = pose.fightShake = pose.fightJaw = pose.fightBendA = pose.fightBendV = 0f;
            pose.swipeRaise = pose.swipeSlash = pose.clubRaise = pose.clubSwing = 0f;
            if (pose.fightW <= 0f) { pose.fightDur = 0f; ThrowPose(a, pose, S); return; }

            int pairs = a.species < speciesPairs.Length ? speciesPairs[a.species] : 0;
            if (fighting && (pose.fightDur <= 0f || pose.fightT >= pose.fightDur))
            {   // the next attack
                float r = Rnd(pose);
                bool armed = a.id == heldId && heldItem.Valid && heldChain >= 0;   // the player, with a stick or rock in hand
                pose.fightKind = armed && r < 0.8f ? FightClub
                               : pairs >= 2 && r < 0.3f ? FightRear : r < 0.62f ? FightPounce : FightThrash;
                float act = pose.fightKind == FightRear ? 1.05f : pose.fightKind == FightThrash ? 1.2f
                          : pose.fightKind == FightClub ? (heldItem.IsRock ? 1.1f : 0.9f) : 0.95f;
                pose.fightDur = act + 0.2f + Rnd(pose) * 0.7f;            // then a beat of circling
                pose.fightT = 0f;
                pose.fightSideK = Rnd(pose) < 0.5f ? -1f : 1f;
            }
            float t0 = pose.fightT;
            if (fighting) pose.fightT += dt;
            float t = pose.fightT, T = pose.clock;
            var sp0 = spot;
            bool Crossed(float at) => fighting && t0 < at && t >= at;
            void Strike(float k)
            {   // a blow lands: the one it's fighting takes it (next time it's drawn); a burst where it lands
                var d = pose.tgt - bodyPos;
                var up = data.IsPlanet ? bodyPos.normalized : Vector3.up;
                d -= up * Vector3.Dot(d, up);
                if (pose.fightTgt >= 0 && d.sqrMagnitude > 1e-6f)
                {
                    hits[pose.fightTgt] = new Hit { dir = d.normalized, k = k };
                    if (hits.Count > 512) hits.Clear();
                }
                Spawn(FxHit, pose.tgt, 0.7f * S, sp0.q);
            }
            void Dust(float size) => Spawn(FxDust, world.At(sp0, sp0.ground), size * S, sp0.q);

            float circle = 1f;                                          // between attacks: circling, head low, snarling
            switch (pose.fightKind)
            {
                case FightPounce:
                {
                    float crouch = Trap(t, 0f, 0.2f, 0.26f, 0.32f);
                    float ext = Trap(t, 0.26f, 0.4f, 0.55f, 0.95f);
                    float hop = t > 0.28f && t < 0.44f ? Mathf.Sin((t - 0.28f) / 0.16f * Mathf.PI) : 0f;
                    float grip = Trap(t, 0.44f, 0.48f, 0.66f, 0.72f);
                    pose.fightFwd = -0.12f * S * crouch + 0.5f * S * ext;
                    pose.fightHop = 0.16f * S * hop * (0.7f + 0.5f * Mathf.Clamp01(tr.jump));
                    pose.fightLift = -0.08f * S * crouch;
                    pose.fightTilt = -9f * crouch;
                    pose.fightPitch = 10f * hop;
                    pose.fightStrike = Trap(t, 0.34f, 0.42f, 0.5f, 0.65f);
                    pose.fightJaw = 40f * Trap(t, 0.2f, 0.34f, 0.4f, 0.43f) + 8f * grip;
                    pose.fightShake = Mathf.Sin(T * 42f) * 16f * grip;
                    pose.fightBendA = Mathf.Sin(T * 42f) * 0.07f * grip;
                    pose.fightRoll = Mathf.Sin(T * 42f) * 5f * grip;
                    pose.fightBendV = -0.05f * crouch;                     // coiled
                    if (Crossed(0.29f)) Dust(0.45f);
                    if (Crossed(0.42f)) Strike(1f);
                    if (Crossed(0.45f)) Dust(0.4f);
                    circle = 1f - Trap(t, 0f, 0.1f, 0.8f, 0.95f);
                    break;
                }
                case FightRear:
                {
                    float rise = Trap(t, 0.05f, 0.4f, 0.56f, 0.66f);
                    float slash = Trap(t, 0.56f, 0.64f, 0.75f, 0.9f);
                    pose.fightTilt = 30f * rise;
                    pose.fightFwd = 0.35f * S * Trap(t, 0.55f, 0.66f, 0.75f, 1.05f) - 0.05f * S * rise;
                    pose.swipeRaise = rise; pose.swipeSlash = slash;
                    pose.fightJaw = 36f * Trap(t, 0.2f, 0.35f, 0.5f, 0.6f) + 20f * Trap(t, 0.6f, 0.64f, 0.7f, 0.8f);
                    pose.fightStrike = Trap(t, 0.6f, 0.66f, 0.72f, 0.85f);
                    pose.fightBendV = -0.06f * rise;                       // arched up
                    if (Crossed(0.66f)) { Strike(1.3f); Dust(0.65f); }
                    circle = 1f - Trap(t, 0f, 0.1f, 0.9f, 1.05f);
                    break;
                }
                case FightClub:
                {   // wound back overhead (rearing a little), then a lunge and a chop down; a rock pounds twice
                    bool rock = heldItem.IsRock;
                    float wind = Trap(t, 0f, 0.32f, 0.42f, 0.48f);
                    float chop = Trap(t, 0.42f, 0.5f, 0.6f, 0.82f);
                    pose.clubRaise = wind;
                    pose.clubSwing = chop;
                    if (rock)
                    {   // a second, smaller pound
                        float w2 = Trap(t, 0.62f, 0.72f, 0.74f, 0.78f), c2 = Trap(t, 0.76f, 0.8f, 0.86f, 1.05f);
                        pose.clubRaise = Mathf.Max(pose.clubRaise, 0.6f * w2);
                        pose.clubSwing = Mathf.Max(pose.clubSwing * (1f - w2), 0.8f * c2);
                    }
                    pose.fightTilt = 14f * wind - 8f * chop;                 // leaning back, then over into the blow
                    pose.fightFwd = -0.06f * S * wind + 0.3f * S * chop;
                    pose.fightLift = -0.04f * S * chop;
                    pose.fightPitch = -6f * chop;
                    pose.fightRoll = 4f * pose.fightSideK * wind;
                    pose.fightBendV = -0.04f * wind + 0.03f * chop;
                    pose.fightJaw = 30f * Trap(t, 0.1f, 0.3f, 0.45f, 0.55f) + 14f * chop;   // a roar on the wind-up
                    pose.fightStrike = chop;
                    if (Crossed(0.5f)) { Strike(rock ? 1.5f : 1.25f); Dust(rock ? 0.55f : 0.4f); }
                    if (rock && Crossed(0.8f)) { Strike(0.8f); Dust(0.4f); }
                    circle = 1f - Trap(t, 0f, 0.1f, rock ? 0.95f : 0.8f, rock ? 1.1f : 0.9f);
                    break;
                }
                default:   // grip and thrash
                {
                    float dart = Trap(t, 0f, 0.18f, 0.95f, 1.15f);
                    float thr = Trap(t, 0.22f, 0.3f, 0.95f, 1.1f), osc = Mathf.Sin(T * 30f);
                    pose.fightFwd = 0.35f * S * dart - 0.2f * S * Trap(t, 0.3f, 0.7f, 0.95f, 1.15f);   // tugging back
                    pose.fightStrike = dart;
                    pose.fightJaw = 36f * Trap(t, 0f, 0.1f, 0.16f, 0.2f) + 6f * Trap(t, 0.2f, 0.25f, 1f, 1.15f);
                    pose.fightShake = osc * 20f * thr;
                    pose.fightRoll = osc * 9f * thr;
                    pose.fightBendA = osc * 0.1f * thr;
                    pose.fightSide = osc * 0.05f * S * thr;
                    pose.fightLift = -0.03f * S * thr;
                    if (Crossed(0.2f)) { Strike(1f); Dust(0.4f); }
                    if (Crossed(0.55f)) Strike(0.5f);
                    if (Crossed(0.85f)) Strike(0.5f);
                    circle = 1f - Trap(t, 0f, 0.1f, 1f, 1.15f);
                    break;
                }
            }
            // between attacks: weaving side to side, low at the front, snarling
            pose.fightSide += Mathf.Sin(T * 2.4f) * 0.1f * S * circle * pose.fightSideK;
            pose.fightTilt -= 4f * circle;
            pose.fightJaw = Mathf.Max(pose.fightJaw, (10f + 3f * Mathf.Sin(T * 19f)) * circle);

            float k = pose.fightW * fightAction;
            pose.fightFwd *= k; pose.fightSide *= k; pose.fightLift *= k; pose.fightHop *= k; pose.fightPitch *= k;
            pose.fightRoll *= k; pose.fightTilt *= k; pose.fightShake *= k; pose.fightJaw *= pose.fightW;
            pose.fightBendA *= k; pose.fightBendV *= k; pose.swipeRaise *= k; pose.swipeSlash *= k;
            pose.clubRaise *= k; pose.clubSwing *= k;
            pose.fightStrike *= pose.fightW;
            ThrowPose(a, pose, S);
        }

        /// <summary>The player throwing (throwId, throwT): the club blow's swing (FightClub), wound back over the shoulder
        /// and brought through; the thing leaves the hand early in the chop (EvoPossession.ThrowRelease), and the arm
        /// follows through. Laid over whatever else the body is doing.</summary>
        void ThrowPose(in AnimalState a, Pose pose, float S)
        {
            if (a.id != throwId || throwT < 0f) return;
            float t = throwT;
            float wind = Trap(t, 0f, 0.3f, 0.4f, 0.5f);
            float chop = Trap(t, 0.4f, 0.5f, 0.6f, 0.88f);
            pose.clubRaise = Mathf.Max(pose.clubRaise, wind);
            pose.clubSwing = Mathf.Max(pose.clubSwing, chop);
            pose.fightTilt += 12f * wind - 6f * chop;                    // leaning back, then over into the throw
            pose.fightFwd += -0.05f * S * wind + 0.18f * S * chop;
            pose.fightPitch += -4f * chop;
            pose.fightJaw = Mathf.Max(pose.fightJaw, 18f * Trap(t, 0.25f, 0.4f, 0.5f, 0.65f));   // a grunt as it goes
        }
    }
}
