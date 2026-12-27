using System.Collections.Generic;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Idle life: what an animal does with itself between the things the sim says it does. Standing about it
    /// sniffs the ground, looks round, scratches with a hind foot, grooms its flank, shakes itself off (always after a
    /// swim), stretches in a bow, lies down to rest (more at night, and then stretches when it's done), sniffs a herd-mate
    /// (who sniffs back), eyes a stranger with its head on one side, freezes and stares at a bigger animal, or growls at a
    /// smaller one. Ambling, it goes along nose down, glances about and watches its neighbours. It breathes, and pants
    /// after a run.
    ///
    /// What it picks follows its genes and its own temper: plant-eaters watch more, meat-eaters lounge and growl more,
    /// social animals greet more, and every animal is a little bolder or shyer than the next.
    ///
    /// Purely visual: it reads AnimalState and the animals drawn last frame, and writes only to the pose. Nothing goes
    /// back to the sim, and its dice are its own (not the sim's random stream).</summary>
    public sealed partial class EvoCreatures
    {
        [Tooltip("Idle life: animals sniff, scratch, rest, greet and eye each other when they aren't busy (visual only)")]
        public bool idleLife = true;
        [Tooltip("How busy idle life is: 1 = default, higher = shorter pauses between behaviours")]
        public float idleRate = 1f;
        /// <summary>Stills and checks: every animal that can picks only this behaviour (IdSniff..IdGroom; 0 = free choice).</summary>
        [System.NonSerialized] public int idleForce = 0;
        /// <summary>Stills and checks: draw only this animal (-1: all). The others still pose, so it still sees them.</summary>
        [System.NonSerialized] public int soloId = -1;

        const int IdNone = 0, IdSniff = 1, IdLook = 2, IdScratch = 3, IdShake = 4, IdStretch = 5, IdRest = 6,
                  IdGreet = 7, IdCurious = 8, IdWary = 9, IdGrowl = 10, IdGroom = 11, IdDig = 12, IdWork = 13, IdPlay = 14, IdKinds = 15;
        const float DigStroke = 0.42f;                  // one forefoot's rake (they take turns)

        /// <summary>The player making a home (holding Q: EvoPossession.HomeGatherT, set by EvoReplayDirector): animal `id`,
        /// `t` seconds into gathering (-1: not), turns this way and that (EvoNests.GatherDir), raking the bedding in from
        /// each side in turn while EvoNests brings the twigs and bedding in to it.</summary>
        public struct HomeDig { public int id; public float t; }
        [System.NonSerialized] public HomeDig homeDig = new HomeDig { id = -1, t = -1f };
        const int TargetCamera = -2;

        /// <summary>What a villager at its work does with itself (`jobs`): the idle behaviour its job calls for just now, or IdNone to
        /// please itself. Some jobs change over every few seconds, each animal at its own times.</summary>
        int JobIdle(int id, float clock)
        {
            if (jobs.Count == 0 || !jobs.TryGetValue(id, out int vk)) return IdNone;
            float turn = Hash01(id, 911 + (int)(clock / 7f + Hash01(id, 5)));
            switch (vk)
            {
                case Sim.SimKernel.VK_SLEEP: case Sim.SimKernel.VK_HIDE: return IdRest;
                case Sim.SimKernel.VK_HEARTH: return turn < 0.6f ? IdRest : IdNone;
                case Sim.SimKernel.VK_CRAFT: return turn < 0.8f ? IdWork : IdLook;
                case Sim.SimKernel.VK_GUARD: return IdLook;
                case Sim.SimKernel.VK_PLAY: return IdPlay;
                case Sim.SimKernel.VK_DROP: case Sim.SimKernel.VK_LAND: return IdSniff;
                case Sim.SimKernel.VK_FISH: return turn < 0.75f ? IdLook : IdNone;
                case Sim.SimKernel.VK_KEEP: return turn < 0.4f ? IdWork : turn < 0.6f ? IdSniff : IdNone;
                default: return IdNone;
            }
        }

        /// <summary>An animal drawn up close last frame: where it stands, its nose and its rump, what it was doing idly
        /// and to whom (so a sniffed animal can sniff back, a growled-at one can stand its ground or freeze).</summary>
        struct Neighbour { public int id, baseSp, kind, target; public float S; public Vector3 pos, head, rear; }
        List<Neighbour> nearPrev = new List<Neighbour>(256), nearNow = new List<Neighbour>(256);
        readonly Dictionary<int, int> nearIndex = new Dictionary<int, int>(256);
        readonly float[] idleWeights = new float[IdKinds];

        void BeginIdleFrame()
        {
            (nearPrev, nearNow) = (nearNow, nearPrev);
            nearNow.Clear();
            nearIndex.Clear();
            for (int i = 0; i < nearPrev.Count; i++) nearIndex[nearPrev[i].id] = i;
        }

        void RecordNear(in AnimalState a, Pose pose, in Traits tr, Vector3 groundPos, in Matrix4x4 body, List<Part> list, bool hasHead)
        {
            Vector3 rear, nose;
            if (list.Count > 0 && list[0].info.kind == "body")
            {
                var b = list[0].mesh.bounds;
                rear = body.MultiplyPoint3x4(new Vector3(b.min.x * 0.85f, b.center.y, 0f));
                nose = hasHead ? pose.mouthW : body.MultiplyPoint3x4(new Vector3(b.max.x, b.center.y, 0f));
            }
            else
            {
                rear = body.MultiplyPoint3x4(new Vector3(-0.4f, 0.3f, 0f));
                nose = hasHead ? pose.mouthW : body.MultiplyPoint3x4(new Vector3(0.4f, 0.3f, 0f));
            }
            nearNow.Add(new Neighbour { id = a.id, baseSp = BaseSpecies(a.species), kind = pose.idle, target = pose.idleOther,
                                        S = tr.S, pos = groundPos, head = nose, rear = rear });
        }

        static float Rnd(Pose p)
        {
            uint x = p.rng; x ^= x << 13; x ^= x >> 17; x ^= x << 5; p.rng = x == 0 ? 1u : x;
            return (x & 0xffffff) / 16777216f;
        }

        /// <summary>How far (degrees) the body must dip its front for the mouth to reach a low target the neck can't.</summary>
        static float LeanFor(PartInfo head, Quaternion q, Vector3 origin, float sc, Vector3 tgt)
        {
            var lt = Quaternion.Inverse(q) * (tgt - origin) / Mathf.Max(0.05f, sc);
            Vector3 r0 = head.foot - head.pivot, r1 = lt - head.pivot;
            float a0 = Mathf.Atan2(r0.y, new Vector2(r0.x, r0.z).magnitude), a1 = Mathf.Atan2(r1.y, new Vector2(r1.x, r1.z).magnitude);
            return Mathf.Clamp((a0 - a1) * Mathf.Rad2Deg - 40f, 0f, 22f);
        }

        static bool Ambles(int kind) => kind == IdSniff || kind == IdLook || kind == IdCurious || kind == IdWary;

        static float GreetRange(float S) => 0.8f + 3f * S;
        static float StrangerRange(float S) => 1.2f + 5f * S;

        bool Other(int id, out Neighbour n)
        {
            if (id >= 0 && nearIndex.TryGetValue(id, out int i)) { n = nearPrev[i]; return true; }
            n = default; return false;
        }

        /// <summary>One frame of idle life for an animal: carry on with (or wind down) what it's doing, or pick something
        /// new after a pause; then set this frame's pose: where the head looks and its rhythm, how the body sits, lifts,
        /// rolls and bows, the tail, the breath and a scratching foot.</summary>
        void UpdateIdle(in AnimalState a, Pose pose, in Traits tr, in EvoWorld.Spot spot, Quaternion Q, Vector3 O, float sc,
                        PartInfo head, List<Part> list, bool landOk, bool ikOk, bool swimming, bool isPlayer, float light,
                        Vector3 camPos, float dt)
        {
            pose.clock += dt;

            // breathing: slow and deep lying down, quick shallow panting after a run
            bool running = pose.run > 0.45f && pose.stepAmt > 0.5f;
            pose.exert = Mathf.MoveTowards(pose.exert, running ? 1f : 0f, dt * (running ? 0.3f : 0.07f));
            bool lying = pose.idle == IdRest && pose.idleW > 0.5f;
            float rate = lying ? 1.1f : Mathf.Lerp(1.7f, 11f, pose.exert * pose.exert);
            float amp = lying ? 0.02f : Mathf.Lerp(0.009f, 0.028f, pose.exert) * (1f - 0.6f * pose.stepAmt);
            pose.breathPh += dt * rate;
            pose.breath = Mathf.Sin(pose.breathPh) * amp;

            // wet from a swim: it'll want to shake off once it's out (for a while)
            if (swimming) pose.wetT = 1f;
            else pose.wetT = Mathf.Max(0f, pose.wetT - dt / 8f);

            bool still = landOk && !a.moving;
            bool amble = landOk && a.moving && pose.run < 0.25f;
            pose.stillT = still ? pose.stillT + dt : 0f;
            int ctx = !idleLife || !landOk || pose.act != 0 || a.burrowed ? 0 : still ? 1 : amble ? 2 : 0;

            // carry on, wind down, or pick something new
            int sp = a.species;
            int pairs = sp < speciesPairs.Length ? speciesPairs[sp] : 0;
            // making a home: whatever it was doing, it sets to scraping the ground out (standing still, as it must be)
            bool gathering = a.id == homeDig.id && homeDig.t >= 0f;
            if (gathering && ctx == 1 && pose.idle != IdDig)
            {
                pose.idle = IdDig; pose.idleT = 0f; pose.idleW = 0f; pose.idleDur = 1e4f;
                pose.idleOther = -1; pose.idleSide = 1f; pose.scanAt = 0f;
            }
            int job = ctx == 1 && !gathering && !isPlayer ? JobIdle(a.id, pose.clock) : IdNone;
            if (job != IdNone && pose.idle == IdNone)
            {
                pose.idle = job; pose.idleT = 0f; pose.idleW = 0f; pose.idleDur = 1e4f; pose.idleSeed++;
                pose.idleOther = -1; pose.idleSide = Rnd(pose) < 0.5f ? -1f : 1f; pose.scanAt = 0f; pose.scanZ = 0f; pose.idleJob = true;
            }
            if (pose.idle != IdNone)
            {
                pose.idleT += dt;
                bool ok = ctx != 0 && (ctx == 1 || Ambles(pose.idle)) && pose.idleT < pose.idleDur;
                if (pose.idleJob ? job != pose.idle : job != IdNone && job != pose.idle) ok = false;      // called to something else, or its work's done
                if (ok && pose.idleOther >= 0)
                {
                    float range = pose.idle == IdGreet ? GreetRange(tr.S) * 1.6f : StrangerRange(tr.S) * 1.5f;
                    ok = Other(pose.idleOther, out var n) && (n.pos - O).sqrMagnitude < range * range;
                }
                if (ok && pose.idle == IdScratch) ok = ikOk;
                if (pose.idle == IdDig) ok = ok && gathering;              // done (or let go): it winds down, then shakes off
                float inRate = pose.idle == IdRest ? 0.55f : pose.idle == IdShake ? 6f : pose.idle == IdScratch ? 2.2f : pose.idle == IdDig || pose.idle == IdWork || pose.idle == IdPlay ? 4f : 2.5f;
                float outRate = ctx == 0 ? 4f : pose.idle == IdRest ? 1.2f : 2f;
                pose.idleW = Mathf.MoveTowards(pose.idleW, ok ? 1f : 0f, dt * (ok ? inRate : outRate));
                if (!ok && pose.idleW <= 0f)
                {
                    if (pose.idle == IdShake) { pose.wetT = 0f; pose.dusty = false; }
                    if (pose.idle == IdDig) pose.dusty = true;               // it'll shake the dirt off
                    pose.idleLast = pose.idle; pose.idle = IdNone; pose.idleOther = -1; pose.idleJob = false;
                    pose.idleGap = (pose.idleLast == IdRest ? 0.3f : 0.6f + Rnd(pose) * 3.2f) / Mathf.Max(0.1f, idleRate);
                }
            }
            else if (ctx != 0)
            {
                if (pose.idleGap < 0f) pose.idleGap = (0.4f + Rnd(pose) * 2.5f) / Mathf.Max(0.1f, idleRate);
                else if ((pose.idleGap -= dt) <= 0f) PickIdle(a, pose, tr, O, camPos, ctx == 1, isPlayer, head != null,
                                                              ikOk && pairs >= 2, pairs, light);
            }
            else pose.idleGap = -1f;

            // this frame's pose
            float w = pose.idleW; w = w * w * (3f - 2f * w);
            float lookAmt = 0f, lift = 0f, pitch = 0f, roll = 0f, bow = 0f, wag = 0f, stiff = 0f, hackle = 0f, face = 0f, leanK = 1f, lookRate = 5f;
            float bendA = 0f, bendV = 0f, jaw = 0f, bendToLook = 0.08f;    // the spine's curve (EvoCreatures.Flex), the jaw (degrees)
            var rhythm = Quaternion.identity;
            bool pt = false; Vector3 want = pose.lookW;
            float Sl = tr.S / Mathf.Max(0.05f, bodyScale);              // its size in body space
            Vector3 N = head != null ? head.pivot : Vector3.zero, M = head != null ? head.foot : new Vector3(0.4f * Sl, 0.3f * Sl, 0f);
            var sp0 = spot;
            Vector3 L2W(Vector3 local) => O + Q * (local * sc);
            Vector3 GroundUnder(Vector3 p) => data.IsPlanet ? p.normalized * (world.BaseR + world.HeightP(p)) : new Vector3(p.x, sp0.ground, p.z);
            // sniffing: quick little nods in bursts, a pause between
            Quaternion Sniffs(float deg)
            {
                float burst = Smooth(0.1f, 0.5f, Mathf.Sin(pose.clock * 1.9f + pose.idleSide * 2f));
                return Ax(Mathf.Sin(pose.clock * 38f) * deg * burst, Vector3.forward);
            }
            float u = pose.idleDur > 0f ? Mathf.Clamp01(pose.idleT / pose.idleDur) : 0f;
            Neighbour other = default;
            bool hasOther = pose.idleOther >= 0 && Other(pose.idleOther, out other);

            switch (pose.idle)
            {
                case IdSniff:
                    pt = true; lookAmt = ctx == 2 ? 0.7f : 0.9f; rhythm = Sniffs(2.5f); wag = 0.15f;
                    if (ctx == 2)
                        want = GroundUnder(L2W(new Vector3(M.x + 0.7f * Sl, 0f, Mathf.Sin(pose.clock * 1.4f + pose.idleSide) * 0.4f * Sl)));
                    else
                    {   // nose to one spot, then the next
                        if ((pose.scanAt -= dt) <= 0f)
                        {
                            pose.scanAt = 0.8f + Rnd(pose) * 1.2f;
                            pose.scanX = M.x + Sl * (0.1f + 0.5f * Rnd(pose)); pose.scanZ = (Rnd(pose) - 0.5f) * 0.9f * Sl;
                        }
                        want = GroundUnder(L2W(new Vector3(pose.scanX, 0f, pose.scanZ)));
                        lift = -0.03f * tr.S;
                    }
                    break;

                case IdLook:
                {   // head up, looking round in quick turns with a hold between (vigilance)
                    if ((pose.scanAt -= dt) <= 0f)
                    {
                        pose.scanAt = 0.7f + Rnd(pose) * 1.4f;
                        pose.scanX = (Rnd(pose) - 0.5f) * (ctx == 2 ? 1.2f : 2.4f);         // yaw
                        pose.scanZ = 0.12f + Rnd(pose) * 0.3f;                              // pitch
                    }
                    var dir = new Vector3(Mathf.Cos(pose.scanX) * Mathf.Cos(pose.scanZ), Mathf.Sin(pose.scanZ), Mathf.Sin(pose.scanX) * Mathf.Cos(pose.scanZ));
                    pt = true; want = L2W(N + dir * 3f * Sl); lookRate = 9f; lookAmt = ctx == 2 ? 0.6f : 1f;
                    if (ctx == 1) { lift = 0.035f * tr.S; pitch = 3f; }
                    stiff = 0.5f;
                    break;
                }

                case IdScratch:
                {   // a hind foot up to the flank, raking, the head tipped toward it, the weight on the other side
                    PartInfo leg = null;
                    foreach (var p in list)
                        if (p.info.kind == "leg" && p.info.ik && !p.info.dangle && p.info.pair * 2 + (p.info.side > 0 ? 0 : 1) == pose.scratchLeg) { leg = p.info; break; }
                    if (leg == null) { pose.idleDur = 0f; break; }
                    float r = (leg.knee - leg.pivot).magnitude + (leg.foot - leg.knee).magnitude;
                    pose.scratchLocal = leg.pivot + new Vector3(0.55f * r, -0.3f * r, leg.side * 0.22f * r);
                    pt = true; want = L2W(pose.scratchLocal); lookAmt = 0.75f;
                    float tip = Mathf.MoveTowards(pose.tilt, leg.side * 14f, dt * 40f); pose.tilt = tip;
                    rhythm = Ax(tip, Vector3.right);
                    roll = -leg.side * 5f; lift = -0.06f * tr.S; bow = 5f; leanK = 0f;
                    bendA = leg.side * 0.09f; bendToLook = 0f;
                    break;
                }

                case IdShake:
                {   // a rolling shake from the head down, water flung off if it's wet
                    float env = Mathf.Sin(Mathf.PI * u), osc = Mathf.Sin(pose.clock * 30f);
                    roll = osc * 15f * env; lift = 0.02f * tr.S * env; wag = 1f;
                    bendA = Mathf.Sin(pose.clock * 30f - 0.8f) * 0.11f * env;           // the wiggle runs down the body
                    rhythm = Ax(-osc * 16f * env, Vector3.right) * Ax(Mathf.Sin(pose.clock * 30f + 0.6f) * 9f * env, Vector3.up);
                    lookAmt = 1f; pt = false;
                    if (pose.wetT > 0f)
                    {
                        float t0 = pose.idleT - dt;
                        if ((t0 < 0.3f && pose.idleT >= 0.3f) || (t0 < 0.65f && pose.idleT >= 0.65f))
                            Spawn(FxSplash, world.At(sp0, sp0.ground + 0.55f * tr.S), tr.S, sp0.q);
                    }
                    break;
                }

                case IdStretch:
                {   // a bow: front down, rump up, then the head goes up in a yawn
                    float down = Smooth(0f, 0.3f, u) * (1f - Smooth(0.7f, 1f, u));
                    float yawn = Smooth(0.25f, 0.5f, u) * (1f - Smooth(0.6f, 0.85f, u));
                    bow = -13f * down; lift = -0.02f * tr.S * down; wag = 0.4f * down;
                    bendV = 0.06f * down; jaw = 42f * yawn;                             // the back dips; a big yawn
                    rhythm = Ax(25f * yawn, Vector3.forward) * Ax(Mathf.Sin(pose.clock * 9f) * 2f * yawn, Vector3.right);
                    lookAmt = 1f; pt = false;
                    break;
                }

                case IdRest:
                {   // down on its belly, chin low, now and then lifting its head to look round
                    float depth = pairs > 0 && sp < speciesBodyMin.Length
                                ? Mathf.Min(0.85f * speciesBodyMin[sp], 0.55f * speciesLegLen[sp]) * sc : 0f;
                    lift = -depth; stiff = 0.7f; leanK = 0f;
                    bendA = pose.idleSide * 0.13f; bendToLook = 0f;                     // curled up
                    if ((pose.scanAt -= dt) <= 0f) { pose.scanAt = 3f + Rnd(pose) * 6f; pose.scanX = (Rnd(pose) - 0.5f) * 1.8f; pose.scanZ = 2.2f; }
                    bool up = pose.scanZ > 0f && (pose.scanZ -= dt) > 0f && pose.scanZ < 1.6f;
                    pt = true; lookRate = up ? 4f : 2f; lookAmt = 0.8f;
                    want = up ? L2W(N + new Vector3(Mathf.Cos(pose.scanX), 0.25f, Mathf.Sin(pose.scanX)) * 3f * Sl)
                              : GroundUnder(L2W(new Vector3(M.x + 0.35f * Sl, 0f, pose.idleSide * 0.2f * Sl)));
                    break;
                }

                case IdGreet:
                    if (!hasOther) break;
                    pt = true; want = pose.idleRear ? other.rear : other.head; lookAmt = 1f; lookRate = 4f;
                    rhythm = Sniffs(4f); wag = 0.9f;
                    face = isPlayer || ctx != 1 ? 0f : 1f; pose.faceTo = other.pos;
                    break;

                case IdCurious:
                {   // looking at something with its head on one side, then the other
                    Vector3 at;
                    if (pose.idleOther == TargetCamera) at = camPos;
                    else if (hasOther) { at = other.head; if (!isPlayer && ctx == 1) { face = 1f; pose.faceTo = other.pos; } }
                    else break;
                    pt = true; want = at; lookAmt = 1f; lookRate = 6f; lift = 0.02f * tr.S;
                    float tilt = (u < 0.45f ? 1f : -1f) * pose.idleSide * 16f * Smooth(0.1f, 0.25f, u);
                    pose.tilt = Mathf.MoveTowards(pose.tilt, tilt, dt * 50f);
                    rhythm = Ax(pose.tilt, Vector3.right);
                    break;
                }

                case IdWary:
                    // frozen, tall, staring at the bigger animal; tail still, breath quickened
                    if (!hasOther) break;
                    pt = true; want = other.head + (other.head - other.pos).normalized * 0.3f * other.S; lookAmt = 1f; lookRate = 8f;
                    lift = 0.045f * tr.S; pitch = 4f; stiff = 1f;
                    pose.exert = Mathf.Max(pose.exert, 0.35f);
                    if (!isPlayer && ctx == 1) { face = 1f; pose.faceTo = other.pos; }
                    break;

                case IdGrowl:
                    // head low and aimed at it, front down, hackles up, a tremble running through it
                    if (!hasOther) break;
                    pt = true; want = Vector3.Lerp(other.head, other.pos, 0.35f); lookAmt = 1f; lookRate = 6f;
                    bow = -6f; lift = -0.04f * tr.S; stiff = 1f; hackle = 0.05f;
                    bendV = -0.05f; jaw = 11f + 3f * Mathf.Sin(pose.clock * 21f);       // back up, a snarl
                    rhythm = Ax(Mathf.Sin(pose.clock * 70f) * 1.6f, Vector3.up) * Ax(Mathf.Sin(pose.clock * 53f) * 1.2f, Vector3.forward);
                    pose.exert = Mathf.Max(pose.exert, 0.5f);
                    if (!isPlayer && ctx == 1) { face = 1f; pose.faceTo = other.pos; }
                    break;

                case IdDig:
                {   // scraping out a home: front down, nose to the ground, the forefeet taking turns to reach out and rake the
                    // earth back under the chest, a puff of dust off each; with no forefeet to dig with, it roots with its snout
                    float sk = pose.idleT / DigStroke, f = sk - Mathf.Floor(sk);
                    int side = (int)sk & 1;
                    float t0 = pose.idleT - dt;
                    bool kick = Mathf.Floor(t0 / DigStroke - 0.75f) != Mathf.Floor(pose.idleT / DigStroke - 0.75f) && pose.idleT > DigStroke * 0.5f;
                    PartInfo leg = null;
                    if (ikOk)
                        foreach (var p in list)
                            if (p.info.kind == "leg" && p.info.ik && !p.info.dangle && p.info.pair == 0 && (p.info.side > 0 ? 0 : 1) == side) { leg = p.info; break; }
                    pt = true; lookAmt = 0.9f; lookRate = 7f; wag = 0.7f; leanK = 0f; bendToLook = 0f;
                    want = GroundUnder(L2W(new Vector3(M.x + 0.3f * Sl, 0f, 0f)));
                    if (gathering)
                    {   // round about: it turns to each side the bedding comes in from (the same sides as EvoNests)
                        var gd = EvoNests.GatherDir(O, homeDig.t);
                        face = 1f; pose.faceTo = O + gd * 3f;
                        want = GroundUnder(O + gd * (0.6f + 1.2f * Sl));
                    }
                    bow = -10f; lift = -0.035f * tr.S; pitch = -2f;
                    Vector3 dirt;
                    if (leg != null)
                    {
                        float r = (leg.knee - leg.pivot).magnitude + (leg.foot - leg.knee).magnitude;
                        // out and up on the reach, then down and dragged back under the chest
                        float x = Mathf.Lerp(0.35f, -0.4f, Smooth(0.3f, 1f, f)) * r;
                        float y = Mathf.Sin(Mathf.Clamp01(f / 0.35f) * Mathf.PI) * 0.3f * r;
                        pose.scratchLocal = leg.foot + new Vector3(x, y, 0f);
                        pose.scratchLeg = leg.pair * 2 + side;
                        pose.digEnv = Mathf.Sqrt(Mathf.Sin(Mathf.PI * f));
                        roll = (side == 0 ? -1f : 1f) * leg.side * 3f;
                        dirt = leg.foot + new Vector3(-0.5f * r, 0f, 0f);
                    }
                    else
                    {
                        pose.digEnv = 0f;
                        rhythm = Sniffs(6f) * Ax(Mathf.Sin(pose.clock * 9f) * 6f, Vector3.up);
                        lift = -0.06f * tr.S; bow = -14f;
                        dirt = new Vector3(M.x + 0.2f * Sl, 0f, 0f);
                    }
                    if (kick) Spawn(FxDust, GroundUnder(L2W(dirt)), 0.35f * tr.S, sp0.q);
                    break;
                }

                case IdWork:
                {   // at the bench: a forefoot up and down on the work before it, a few strokes and a pause, eyes on it; with none
                    // to work with, it worries at it with its jaws
                    float beat = pose.clock * 1.7f + pose.idleSide, f = beat - Mathf.Floor(beat);
                    bool pause = Mathf.Repeat(beat, 7f) > 5f; int side = (int)Mathf.Repeat(beat, 14f) / 7;
                    PartInfo leg = null;
                    if (ikOk)
                        foreach (var p in list)
                            if (p.info.kind == "leg" && p.info.ik && !p.info.dangle && p.info.pair == 0 && (p.info.side > 0 ? 0 : 1) == side) { leg = p.info; break; }
                    pt = true; lookAmt = 0.9f; lookRate = 5f; leanK = 0f; bendToLook = 0f; bow = -5f;
                    want = GroundUnder(L2W(new Vector3(M.x + 0.35f * Sl, 0f, 0f))) + O.normalized * 0.2f * tr.S;
                    if (leg != null)
                    {
                        float r = (leg.knee - leg.pivot).magnitude + (leg.foot - leg.knee).magnitude;
                        float up = pause ? 0.1f : 0.1f + 0.45f * Mathf.Sin(Mathf.PI * Mathf.Pow(f, 0.6f));      // slow up, quick down
                        pose.scratchLocal = leg.foot + new Vector3(0.35f * r, up * r, -leg.side * 0.1f * r);
                        pose.scratchLeg = leg.pair * 2 + side;
                        pose.digEnv = pause ? 0.6f : 1f;
                        roll = leg.side * 2.5f;
                    }
                    else { pose.digEnv = 0f; rhythm = pause ? Quaternion.identity : Sniffs(7f); jaw = pause ? 0f : 10f + 8f * Mathf.Sin(pose.clock * 13f); }
                    break;
                }

                case IdPlay:
                {   // a play bow, tail going, then bouncing on the spot, over and over
                    float cyc = Mathf.Repeat(pose.clock * 0.55f + pose.idleSide * 0.3f, 1f);
                    float down = Smooth(0f, 0.12f, cyc) * (1f - Smooth(0.4f, 0.5f, cyc)), hop = cyc > 0.5f ? Mathf.Abs(Mathf.Sin((cyc - 0.5f) * 4f * Mathf.PI)) : 0f;
                    bow = -15f * down; lift = (0.16f * hop - 0.03f * down) * tr.S; pitch = 5f * hop; wag = 1f; lookAmt = 0.8f;
                    bendV = 0.05f * down; bendA = 0.08f * Mathf.Sin(pose.clock * 7f); jaw = 14f * down;
                    rhythm = Ax(Mathf.Sin(pose.clock * 6f) * 8f, Vector3.right);
                    break;
                }

                case IdGroom:
                {   // the head round to its flank, nibbling
                    if (head == null) break;
                    Bounds b = list.Count > 0 && list[0].info.kind == "body" ? list[0].mesh.bounds : new Bounds(Vector3.up * 0.3f * Sl, Vector3.one * 0.5f * Sl);
                    var spotL = new Vector3(b.center.x - 0.15f * b.extents.x, b.center.y + 0.2f * b.extents.y, pose.idleSide * b.extents.z * 1.2f);
                    pt = true; want = L2W(spotL); lookAmt = 1f; lookRate = 4f; leanK = 0f;
                    float burst = Smooth(0f, 0.4f, Mathf.Sin(pose.clock * 2.3f));
                    rhythm = Ax(Mathf.Sin(pose.clock * 40f) * 3f * burst, Vector3.forward) * Ax(Mathf.Sin(pose.clock * 23f) * 2f * burst, Vector3.up);
                    roll = pose.idleSide * 3f;
                    bendA = pose.idleSide * 0.15f; bendToLook = 0f;                     // curled round to the flank
                    break;
                }
            }
            if (pose.idle != IdScratch && pose.idle != IdCurious) pose.tilt = Mathf.MoveTowards(pose.tilt, 0f, dt * 40f);

            // set it, eased by how far into (or out of) the behaviour it is
            if (head == null) lookAmt = 0f;
            pose.lookAmt = lookAmt * w;
            pose.lookPt = pt;
            pose.lookW = pose.lookAmt < 0.02f ? want : Vector3.Lerp(pose.lookW, want, Mathf.Clamp01(dt * lookRate));
            pose.lookRhythm = rhythm;
            pose.leanK = leanK;
            pose.idleLift = lift * w;
            pose.idlePitch = pitch * w;
            pose.idleRoll = roll * w;
            pose.idleBow = bow * w;
            pose.hackle = hackle * w;
            pose.faceAmt = face * w;
            pose.tailStiff = Mathf.MoveTowards(pose.tailStiff, stiff * w, dt * 2f);
            pose.wag = Mathf.MoveTowards(pose.wag, wag * w, dt * 2.5f);
            pose.scratchW = pose.idle == IdScratch && ikOk ? pose.idleW : (pose.idle == IdDig || pose.idle == IdWork) && ikOk ? pose.idleW * pose.digEnv : 0f;
            // the trunk turns a little toward whatever the head is looking at
            if (pt && bendToLook > 0f)
            {
                var lt = Quaternion.Inverse(Q) * (want - O);
                bendA += bendToLook * Mathf.Clamp(lt.z / (new Vector2(lt.x, lt.z).magnitude + 1e-3f), -1f, 1f);
            }
            pose.idleBendA = bendA * w;
            pose.idleBendV = bendV * w;
            pose.idleJaw = jaw * w;
        }

        /// <summary>Pick what to do next, from what's round it, how long it's stood, the time of day, its diet and its temper.</summary>
        void PickIdle(in AnimalState a, Pose pose, in Traits tr, Vector3 O, Vector3 camPos, bool still, bool isPlayer,
                      bool hasHead, bool canScratch, int pairs, float light)
        {
            int me = a.id, mySp = BaseSpecies(a.species);
            float bold = Hash01(me, 77);                               // its own temper: 0 shy .. 1 bold
            float prey = 1f - tr.diet;

            // who's about: the nearest herd-mate, the nearest stranger; anyone sniffing or growling at it
            float gr = GreetRange(tr.S), sr = StrangerRange(tr.S);
            int mate = -1, stranger = -1, greeter = -1, growler = -1;
            float dMate = gr * gr, dStr = sr * sr;
            for (int i = 0; i < nearPrev.Count; i++)
            {
                var n = nearPrev[i];
                if (n.id == me) continue;
                float d2 = (n.pos - O).sqrMagnitude;
                if (n.target == me && n.kind == IdGreet && d2 < gr * gr * 2.5f) greeter = i;
                if (n.target == me && n.kind == IdGrowl && d2 < sr * sr * 2.2f) growler = i;
                if (n.baseSp == mySp) { if (d2 < dMate) { dMate = d2; mate = i; } }
                else if (d2 < dStr) { dStr = d2; stranger = i; }
            }
            if (greeter >= 0) mate = greeter;
            if (growler >= 0) stranger = growler;
            bool bigger = stranger >= 0 && nearPrev[stranger].S > tr.S * 1.15f;
            bool camNear = !isPlayer && (camPos - O).sqrMagnitude < Sq(3f + 8f * tr.S);

            var W = idleWeights;
            System.Array.Clear(W, 0, W.Length);
            if (still)
            {
                if (hasHead)
                {
                    W[IdSniff] = 3f;
                    W[IdLook] = 1.2f + 2.5f * prey;                     // grazers keep watch
                    W[IdGroom] = 1.1f;
                }
                if (canScratch) W[IdScratch] = 1.2f;
                if (pairs > 0) W[IdShake] = pose.wetT > 0f || pose.dusty ? 60f : 0.25f;
                if (pairs >= 2 && pose.idleLast != IdStretch) W[IdStretch] = pose.idleLast == IdRest ? 14f : 0.5f;
                if (pose.stillT > 5f && pose.idleLast != IdRest)
                    W[IdRest] = (0.6f + 3f * (1f - light)) * (0.6f + tr.diet);   // more at night; hunters lounge
                if (hasHead && mate >= 0) W[IdGreet] = greeter >= 0 ? 16f : 3f * (0.6f + 2f * tr.social);
                if (hasHead && stranger >= 0)
                {
                    if (growler >= 0) { if (bigger) W[IdWary] = 14f; else W[IdGrowl] = 8f; }
                    else
                    {
                        W[IdCurious] = 2f * (0.4f + bold);
                        if (bigger) W[IdWary] = 2.5f * (1.5f - bold) * (1f + prey);
                        else W[IdGrowl] = 1.2f * (0.3f + 1.7f * tr.diet) * (0.5f + bold);
                    }
                }
                if (hasHead && camNear) W[IdCurious] += 0.6f * bold;
            }
            else if (hasHead)
            {
                W[IdSniff] = 4f;
                W[IdLook] = 0.6f + 1.5f * prey;
                if (stranger >= 0 || mate >= 0) W[IdCurious] = 2f * (0.4f + bold);
                if (bigger) W[IdWary] = 1.5f * (1f + prey);
            }

            if (idleForce > 0 && idleForce < IdKinds)
            {
                bool can = W[idleForce] > 0f || (still && (idleForce == IdRest || (idleForce == IdStretch && pairs >= 2) || (idleForce == IdShake && pairs > 0)));
                System.Array.Clear(W, 0, W.Length);
                if (can) W[idleForce] = 1f;
            }
            float total = 0f;
            for (int k = 0; k < W.Length; k++) total += W[k];
            if (total <= 0f) { pose.idleGap = 1f + Rnd(pose) * 2f; return; }
            float pick = Rnd(pose) * total;
            int kind = IdNone;
            for (int k = 0; k < W.Length; k++) { pick -= W[k]; if (pick < 0f && W[k] > 0f) { kind = k; break; } }
            if (kind == IdNone) return;

            pose.idle = kind; pose.idleT = 0f; pose.idleW = 0f; pose.idleSeed++;
            pose.idleSide = Rnd(pose) < 0.5f ? -1f : 1f;
            pose.scanAt = 0f; pose.scanZ = 0f; pose.idleOther = -1;
            float R(float lo, float hi) => lo + (hi - lo) * Rnd(pose);
            switch (kind)
            {
                case IdSniff:   pose.idleDur = still ? R(2.5f, 6f) : R(2f, 5f); break;
                case IdLook:    pose.idleDur = R(2.5f, 5f); break;
                case IdScratch:
                    pose.idleDur = R(1.4f, 2.6f);
                    pose.scratchLeg = (pairs - 1) * 2 + (pose.idleSide > 0 ? 0 : 1);
                    break;
                case IdShake:   pose.idleDur = 1.1f; break;
                case IdStretch: pose.idleDur = 2.8f; break;
                case IdRest:    pose.idleDur = R(10f, 30f) * (1f + 0.6f * (1f - light)); pose.scanAt = R(2f, 5f); break;
                case IdGreet:
                    pose.idleDur = R(2.5f, 5f); pose.idleOther = nearPrev[mate].id;
                    pose.idleRear = greeter < 0 && Rnd(pose) < 0.45f;    // a reply goes nose to nose
                    break;
                case IdCurious:
                    pose.idleDur = R(2f, 4.5f);
                    if (camNear && (stranger < 0 && mate < 0 || Rnd(pose) < 0.25f) && still) pose.idleOther = TargetCamera;
                    else pose.idleOther = stranger >= 0 ? nearPrev[stranger].id : mate >= 0 ? nearPrev[mate].id : TargetCamera;
                    if (pose.idleOther == TargetCamera && !camNear) { pose.idle = IdNone; pose.idleGap = 1f; }
                    break;
                case IdWary:    pose.idleDur = R(2.5f, 5f); pose.idleOther = nearPrev[stranger].id; break;
                case IdGrowl:   pose.idleDur = R(2f, 4f); pose.idleOther = nearPrev[stranger].id; break;
                case IdGroom:   pose.idleDur = R(2f, 3.5f); break;
            }
            if (pose.idle != IdNone) IdleVoice(a, pose, tr, O, pose.idle, light);
        }

        static float Sq(float x) => x * x;

        /// <summary>Leg pairs of the body drawn in this slot (as last drawn).</summary>
        public int LegPairs(int slot) => slot >= 0 && slot < speciesPairs.Length ? speciesPairs[slot] : 0;

        /// <summary>Checks: how many animals seen in the last second are doing each idle behaviour, and how many are busy.</summary>
        public string IdleCensus()
        {
            var n = new int[IdKinds]; int busy = 0, all = 0;
            float now = Time.realtimeSinceStartup;
            foreach (var p in poses.Values)
            {
                if (now - p.lastSeen > 1f) continue;
                all++; n[p.idle]++;
                if (p.act != 0) busy++;
            }
            var sb = new System.Text.StringBuilder($"{all} seen, {busy} acting, near {nearPrev.Count}:");
            for (int k = 0; k < IdKinds; k++) if (n[k] > 0) sb.Append($" k{k}={n[k]}");
            return sb.ToString();
        }
    }
}
