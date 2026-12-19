using System;
using System.Collections.Generic;
using Unity.Mathematics;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Limb chains (Sim/LimbChains) as bodies: each chain is drawn segment by segment from its socket, one
    /// animation group per segment (each turns at its joint, riding on the one before), ending in its tip (TipShape).
    /// Chains that work as legs (on the belly, reaching the ground) are drawn by the leg designs instead (Leg), at
    /// the chain's place along the body, its length and thickness, with its tip at the foot, so the IK and the posture
    /// solve keep working on them.
    ///
    /// The tip is one shape from five values (grip, pierce, blunt, sense, traction), each growing one feature from
    /// nothing: prongs that open with grip (thick and forked is a pincer), a point, a club knob, feelers, a pad.
    /// Every feature's size follows its value, so a tip morphs smoothly as the values drift (the same effect as blend
    /// shapes on one tip mesh, without a skinned render path).</summary>
    public static partial class CreatureBuilder
    {
        public sealed class ChainView
        {
            public int k;
            public LimbChains.Geom g;
            public double[] blk = new double[LimbChains.PER];
            public float Len(int s) => (float)blk[LimbChains.LEN + s];
            public float Rad(int s) => (float)blk[LimbChains.RAD + s];
            public bool Leg => g.legW >= 0.5;
            public bool Tail => !Leg && g.tailW >= 0.5;
            public bool Head => !Leg && !Tail && g.headW >= 0.5;
        }

        /// <summary>The genome's chains (none for runs from before them).</summary>
        static List<ChainView> ReadChains(Func<string, float> raw, float size)
        {
            var list = new List<ChainView>();
            for (int k = 0; k < LimbChains.MAXC; k++)
            {
                var v = new ChainView { k = k };
                v.g = LimbChains.Measure(raw, k, size, v.blk);
                if (v.g.Present) list.Add(v);
            }
            return list;
        }

        /// <summary>A genome from before the limb chains, read with chains: built from its old limb genes the way the sim
        /// builds its founders' (LimbChains.FromLegacy), so every body is drawn by the chain system. (The old way, parts
        /// budding from the limb genes one design each, is retired.) Every other gene reads as it was. For a run whose gene
        /// list has no chain genes (CreatureForge).</summary>
        public static Func<string, float> WithChains(Func<string, float> raw)
        {
            var row = new float[SimTables.NG];
            for (int q = 0; q < row.Length; q++) row[q] = raw(SimTables.GENES[q]);
            var w = LimbChains.Widen(row, preChains: true);
            return n => SimTables.G.TryGetValue(n, out int q) && q >= LimbChains.BASE && q < LimbChains.END ? w[q] : raw(n);
        }

        static bool IsSeg(string kind) => kind == "segtail" || kind == "seghead" || kind == "segarm";
        public static bool IsChainSegment(string kind) => IsSeg(kind);

        /// <summary>Leg chains as leg pairs: legAmt (1 = full size), each pair's x and a thickness factor, front first.</summary>
        static void ChainLegs(Ctx c, List<ChainView> legs)
        {
            legs.Sort((a, b) => b.g.u.CompareTo(a.g.u));
            c.legAmt = new List<float>(); var xs = new List<float>(); var th = new List<float>();
            double meanL = 0, w = 0;
            foreach (var l in legs) { meanL += l.g.L; w += 1; }
            meanL = w > 0 ? meanL / w : 1;
            foreach (var l in legs)
            {
                c.legAmt.Add(math.clamp(((float)(l.g.L / meanL) - 0.35f) / 0.65f, 0.2f, 1.6f));
                xs.Add(c.bl * math.clamp(2f * (float)l.g.u - 1f, -0.95f, 0.9f));
                // thickness against the old legs' (~0.11 sim units at the shin for a size-1 body)
                // (a narrower range than the strength's: a weak leg is still a chunky one, a strong one doesn't balloon)
                th.Add(math.clamp(math.pow((float)math.sqrt(l.g.S) / 0.11f, 0.6f), 0.6f, 1.8f));
            }
            if (c.bp == null && xs.Count > 0) SpreadUnderWeight(c, xs);
            c.chainLegX = xs.ToArray(); c.chainLegTh = th.ToArray(); c.legChains = legs;
        }

        /// <summary>Drawn legs stand under the body's weight. The sim's sockets can bunch every leg at one end (all at the
        /// rump: the front half hung unsupported, so the posture reared it up onto its haunches and it read as falling).
        /// So: one pair goes under the middle (a biped's hips, its tail the counterweight); a set bunched at one end is
        /// stretched until it spans the trunk from the haunch to the chest (0.75 of the half-length either way). Drawing only: the sim's sockets are unchanged.
        /// (Not on the player's line: its legs stand where the studio put them.)</summary>
        static void SpreadUnderWeight(Ctx c, List<float> xs)
        {
            float bl = c.bl;
            if (xs.Count == 1) { xs[0] = math.lerp(xs[0], 0.12f * bl, 0.75f); return; }
            float front = xs[0], rear = xs[xs.Count - 1];
            float nf = math.max(front, 0.75f * bl), nr = math.min(rear, -0.75f * bl);   // (the chest and the haunch: at 0.45 the feet bunched under the middle, a goat on a pinnacle)
            if (nf == front && nr == rear) return;
            for (int i = 0; i < xs.Count; i++)
            {
                float t = front - rear > 0.05f * bl ? (xs[i] - rear) / (front - rear) : 1f - i / (float)(xs.Count - 1);
                xs[i] = math.lerp(nr, nf, t);
            }
        }

        /// <summary>Pitch a direction up by a (radians), keeping its heading.</summary>
        static float3 Pitch(float3 d, float a)
        {
            float p = math.asin(math.clamp(d.y, -1f, 1f)) + a;
            var h = new float2(d.x, d.z);
            h = math.lengthsq(h) > 1e-8f ? math.normalize(h) : new float2(1, 0);
            return V(h.x * math.cos(p), math.sin(p), h.y * math.cos(p));
        }

        /// <summary>The body's surface at every socket (CreatureShape.sockets), as Surface places a limb's root.</summary>
        static void SocketGrid(Ctx c)
        {
            var g = new UnityEngine.Vector3[CreatureShape.SockU * CreatureShape.SockT];
            for (int iu = 0; iu < CreatureShape.SockU; iu++)
                for (int it = 0; it < CreatureShape.SockT; it++)
                {
                    float u = iu / (float)(CreatureShape.SockU - 1), th = it / (float)(CreatureShape.SockT - 1);
                    g[iu * CreatureShape.SockT + it] = Surface(c, new Socket(u, Pi * (1f - th)), 1f);
                }
            c.B.s.sockets = g;
        }

        /// <summary>Every chain that isn't a leg, segment by segment.</summary>
        static void ChainLimbs(Ctx c, List<ChainView> chains)
        {
            var B = c.B; float S = c.S;
            float kL = 0.85f * math.pow(S, 0.6f);      // sim units -> model units (radii: ChainR)
            foreach (var v in chains)
            {
                if (v.Leg) continue;
                var g = v.g;
                string kind = v.Tail ? "segtail" : v.Head ? "seghead" : "segarm";
                int sides = g.mult > 1.5 ? 2 : 1;
                for (int si = 0; si < sides; si++)
                {
                    float side = sides == 2 && si == 1 ? -1f : 1f;
                    float3 bse, dir;
                    bool free = c.bp != null && c.bp.RootFree(v.k);     // the player's line: on its socket, whatever it is
                    if (v.Tail && !free)
                    {
                        var t0 = c.spine[0];
                        bse = t0.xyz + V(t0.w * 0.3f, 0, sides == 2 ? side * t0.w * 0.5f : 0f);
                        // on from the back line, drooping a little (the concepts' tails carry level, never cocked up)
                        dir = math.normalize(V(-1f, -0.3f + 0.4f * ((float)g.th - 0.5f), sides == 2 ? side * 0.3f : 0f));
                    }
                    else if (v.Head && !free)
                    {
                        // on the skull: th 1 = the crown, 0.5 = the side, 0 = under the jaw (an unpaired low one: a trunk
                        // from the snout)
                        float ang = Pi * (1f - (float)g.th);
                        if (sides == 1 && g.th < 0.6)
                        {
                            bse = c.snout + V(c.sl * 0.8f, 0, 0);
                            dir = math.normalize(V(1f, -0.35f, 0));
                        }
                        else
                        {
                            var n = math.normalize(V(0.3f, math.cos(ang), sides == 2 ? side * math.sin(ang) : 0f));
                            bse = c.head + n * c.hr * 0.85f;
                            dir = math.normalize(n + V(0.45f, 0.25f, 0));
                        }
                    }
                    else
                    {
                        var sock = new Socket((float)g.u, Pi * (1f - (float)g.th));
                        // (an unpaired limb sits on the midline, unless the player's line set it free: then on the side it was put)
                        bse = Surface(c, sock, sides == 1 && free ? c.bp.Side(v.k) : side);
                        if (sides == 1 && !free) bse.z = 0;
                        var cen = V(bse.x, SpineAt(c, bse.x).x, 0);
                        var n = bse - cen; n = math.lengthsq(n) > 1e-8f ? math.normalize(n) : V(0, 1, 0);
                        dir = math.normalize(n * 0.7f + V(0.55f, -0.3f, 0));
                        // an arm hangs from the shoulder, a little forward and out; the joints below fold it forward
                        // (ArmBend). Posed against gravity, not the trunk: Warp carries it to the posed shoulder without
                        // tipping it, so a reared-up body doesn't swing its arms out level
                        if (Arm(c, v)) dir = math.normalize(V(-0.25f, -1f, sides == 2 ? side * 0.35f : 0f));   // elbow back
                    }
                    bool arm = Arm(c, v);
                    float armK = arm ? ArmScale(c, v, kL) : 1f;
                    // a head chain that isn't a horn (a trunk, feelers, mouth-arms) stops short of the ground: reaching it,
                    // it propped the head up like a third pair of legs and arched the whole body (the critic's bridge)
                    bool headLimb = v.Head && !free && c.bp == null && !(g.pierce > math.max(g.grip, g.sense));
                    if (v.Head && !free && c.bp == null)     // (horns too: curled down to the ground, they were a bridge)
                    {
                        float tot = 0f;
                        for (int s = 0; s < g.n; s++) tot += math.max(0.01f, v.Len(s) * kL);
                        float cap = math.max(0.15f * S, 0.75f * (bse.y - 0.05f * S));
                        if (tot > cap) armK = (cap + (tot - cap) * 0.15f) / tot;
                        // a grasping trunk hangs from the snout and curls forward at its tip
                        if (headLimb && sides == 1 && g.th < 0.6 && g.grip >= g.sense) dir = math.normalize(V(0.35f, -1f, 0));
                    }
                    // an arm long enough to reach the ground stands on it, like a knuckle-walker's forelimb: its joints
                    // laid along a curve from the shoulder, elbow back, down to a hand planted ahead of it (it counts as a
                    // leg pair in the posture: CreatureBuilder.Posture). A shorter one folds at the elbow (ArmBend)
                    float3[] plant = null;
                    if (arm)
                    {
                        float tot = 0f;
                        for (int s = 0; s < g.n; s++) tot += math.max(0.01f, v.Len(s) * kL * armK);
                        float h = bse.y - 0.04f * S;
                        if (h > 0.1f * S && tot >= 0.85f * h)
                        {
                            if (si == 0) c.plantedArms.Add(bse.x);
                            var F = V(bse.x + 0.12f * h, 0.05f * S, bse.z * 1.15f);
                            var C = V(bse.x - 0.3f * h, 0.55f * h, bse.z * 1.1f);
                            plant = new float3[g.n + 1];
                            for (int s = 0; s <= g.n; s++)
                            {
                                float t = math.pow(s / (float)g.n, 0.85f);
                                plant[s] = (1 - t) * (1 - t) * bse + 2 * (1 - t) * t * C + t * t * F;
                            }
                        }
                    }
                    if (arm && plant == null)
                    {   // an arm that doesn't reach the ground is held folded to the chest: drawn no longer than about the
                        // trunk's depth (longer, it stuck out like a zombie's)
                        float tot = 0f;
                        for (int s = 0; s < g.n; s++) tot += math.max(0.01f, v.Len(s) * kL * armK);
                        float cap = 2.2f * c.br;
                        if (tot > cap) armK *= (cap + (tot - cap) * 0.15f) / tot;
                    }
                    var root = bse; var p = bse;
                    int parentG = -1;
                    float lastR = 0.02f * S;
                    // a head chain ending in a point is a horn: it keratinises toward the tip and takes the lineage's horn
                    // form (CreatureForm: curl, flat blade, branching tines). (Not on the player's line: its bends are its own.)
                    float hornK = v.Head && c.bp == null && g.pierce > math.max(g.grip, g.sense) ? math.saturate((float)g.pierce * 1.6f) : 0f;
                    var hornCol = Mix(c.pal.horn, c.pal.dark, 0.25f);
                    for (int s = 0; s < g.n; s++)
                    {
                        float len = math.max(0.01f, v.Len(s) * kL * armK * (v.Tail ? TailLenK : 1f));
                        float ra = ChainR(c, v, s), rb = s + 1 < g.n ? ChainR(c, v, s + 1) : ra * 0.85f;
                        if (v.Head && armK < 1f) { float k = math.lerp(1f, armK, 0.7f); ra *= k; rb *= k; }   // (a shortened trunk is slimmer too: stubby, it was a ball)
                        if (arm) { ra *= ArmSlim; rb *= ArmSlim; }
                        rb = math.max(rb, ra * 0.72f);                          // cartoon limbs taper little
                        if (plant != null) dir = math.normalizesafe(plant[s + 1] - plant[s], dir);
                        else if (s > 0 && arm) dir = ArmBend(dir, s, sides == 2 ? side : 0f);
                        else if (s > 0)
                        {
                            float bend = v.Tail ? 0.09f : v.Head ? (hornK > 0f ? 0.1f - 0.45f * c.f.hornCurl : headLimb && sides == 1 && g.th < 0.6 ? 0.45f : g.grip > g.sense ? -0.18f : 0.12f) : (s == 1 ? -0.6f : -0.15f);
                            dir = Pitch(dir, bend);
                        }
                        if (c.bp != null) dir = math.normalizesafe(math.mul(Q(c.bp.Bend(v.k, s, side)), dir), dir);   // its custom bend
                        var q = plant != null ? plant[s + 1] : p + dir * len;
                        int gid = B.Begin(kind, p, side, (side > 0 ? 0f : 2.1f) + v.k * 0.7f, len);
                        var info = B.s.groups[gid];
                        info.pair = s; info.knee = root;                      // segment index; the chain's root (Warp)
                        info.chain = v.k; info.tip = q;
                        if (parentG >= 0) info.parent = B.s.groups[parentG];
                        // a tail darkens toward its tip (the lineage's taste: CreatureCoat.RegionTones)
                        var segCol = v.Tail ? math.lerp(c.main, c.tailTone, c.tailToneK * math.pow((s + 0.5f) / g.n, 1.4f)) : c.main;
                        if (hornK > 0f) segCol = math.lerp(segCol, hornCol, hornK * math.saturate((s + 0.7f) / g.n));
                        B.Cone(p, q, ra, rb, segCol, s == 0 ? 0.06f * S : v.Tail ? 0.05f * S : 0.02f * S, 0.35f);
                        if (hornK > 0f && c.f.hornFlat > 0.1f)
                        {   // a flattened horn: a blade along the segment, broad in the plane of its curl (like an antler's palm)
                            float hw = (ra + rb) * 0.5f * (1f + 2.2f * c.f.hornFlat) * hornK;
                            Blade(B, p, q - p, V(0, 0, 1), math.length(q - p), hw, 0.35f * math.min(ra, rb), segCol, 0.01f * S, 0.5f);
                        }
                        if (hornK > 0f && c.f.hornBranch > 0.15f)
                        {   // a tine off each joint, up and forward (a branched horn)
                            // at least a third of the horn's length, 30-50 degrees off the shaft (shorter, they didn't show)
                            float tl = math.max(len * 0.7f, 0.35f * len * g.n) * math.smoothstep(0.15f, 0.7f, c.f.hornBranch) * hornK;
                            var td = math.normalizesafe(Pitch(dir, 0.6f + 0.25f * c.f.hornBranch) + V(0, 0, side * 0.2f));
                            var tb = s > 0 ? p : p + (q - p) * 0.5f;                       // (a one-piece horn branches halfway)
                            B.Cone(tb, tb + td * tl, math.max(ra * 0.75f, 0.1f * c.br), 0.006f * S, hornCol, 0.01f * S, 0.6f, 0, PatNone);
                        }
                        // the joint: a round knuckle (a tail is one smooth taper: no rings, its cones blend into each other)
                        if (s > 0 && !v.Tail && !(headLimb && armK < 0.8f)) B.Ell(p, ra * (c.bp != null ? 1.22f : 1.12f), segCol, 0.015f * S, 0.35f);
                        if (s == g.n - 1) TipShape(c, q, dir, rb, g, side, ownProngs: arm);
                        B.End();
                        if (v.Tail && s == g.n - 1) { c.tailGid = gid; c.tailTip = q; }
                        parentG = gid; p = q; lastR = rb;
                    }
                }
            }
        }

        // ------------------------------------------------------------ arms
        // An arm is a chain that is neither leg, tail nor head: usually a front leg pair that stopped reaching the ground.
        // It keeps the long, thick build it had as a leg (the sim reads its length as reach). Drawn straight out from a
        // reared-up chest that looked like a zombie: so it hangs from the shoulder, its forearm folds forward, a longer
        // arm curls into a hand, and its length is drawn eased past the length of a leg.
        // (The player's line keeps the old placement: its studio bends are measured from it.)
        const float TailLenK = 1.6f;        // tails are drawn longer than their genes (the concepts' long counterweight tails)
        const float ArmSlim = 0.85f;           // a little slimmer than a leg of the same genes
        const float ArmReach = 0.9f;           // drawn full length up to this x the leg length; beyond it ...
        const float ArmPast = 0.35f;           // ... only this share of the extra shows

        static bool Arm(Ctx c, ChainView v) => !v.Leg && !v.Tail && !v.Head && c.bp == null;

        /// <summary>The factor on an arm's segment lengths: whole up to ArmReach x the leg length, eased past it.</summary>
        static float ArmScale(Ctx c, ChainView v, float kL)
        {
            float tot = 0f;
            for (int s = 0; s < v.g.n; s++) tot += math.max(0.01f, v.Len(s) * kL);
            float cap = ArmReach * math.max(0.2f * c.S, c.lh);
            return tot <= cap ? 1f : (cap + (tot - cap) * ArmPast) / tot;
        }

        /// <summary>The direction of an arm's segment s (s >= 1) that doesn't reach the ground: the forearm folds up and
        /// forward from an elbow held back, the hand at the chest (held straight out level it read as a zombie's); any
        /// further joints curl it down, like a hand.</summary>
        static float3 ArmBend(float3 dir, int s, float side)
        {
            if (s == 1) return math.normalize(V(0.3f, 0.9f, side * 0.2f));      // the forearm folds up against the chest (out level, a zombie's)
            return Pitch(dir, 0.55f);     // (further joints curl back to the chest: curling forward, a long arm reached out level)
        }

        /// <summary>A chain's drawn radius at segment s (model units): the sim's radius (LimbK), never a hairline, and a
        /// tail thick at its root where it runs out of the rump (TailK), easing down along it.</summary>
        static float ChainR(Ctx c, ChainView v, int s)
        {
            float r = (float)v.Rad(s) * 0.95f * math.sqrt(c.S);
            float k = LimbK;
            if (v.Tail) k = math.lerp(TailK, LimbK, s / math.max(1f, v.g.n - 1f));
            r = math.max(r * k, 0.028f * c.S);
            if (v.Tail) r = math.max(r, c.br * 0.48f * math.pow(0.8f, s));  // runs out of the rump, tapering (not a stick)
            return r;
        }

        /// <summary>The tip at end (pointing along dir, limb radius r): each value grows its feature from nothing, so mixes
        /// morph smoothly. Drawn into the current group.</summary>
        static void TipShape(Ctx c, float3 end, float3 dir, float r, in LimbChains.Geom g, float side, float floor = 0f, bool ownProngs = false)
        {
            var B = c.B; var pal = c.pal; float S = c.S;
            float grip = Over(g.grip, floor), pierce = Over(g.pierce, floor), blunt = Over(g.blunt, floor);
            float sense = Over(g.sense, floor), tract = Over(g.tract, floor);
            Orient(dir, V(0, 1, 0), out var f, out var u, out var sd);
            var horn = Mix(pal.horn, pal.shell, 0.3f);
            // blunt: a club knob (bony, shell-coloured)
            if (blunt > 0.02f)
            {
                float kr = r * (0.9f + 1.4f * blunt);
                B.Ell(end + f * kr * 0.55f * blunt, kr, Mix(c.main, pal.shell, 0.6f), 0.03f * S, 0.5f, 0, PatShell);
            }
            // traction: a flat pad across the end, with toe nubs as it grows
            if (tract > 0.02f)
            {
                float pr = r * (0.8f + 1.2f * tract);
                B.Ell(end + f * r * 0.2f, V(pr * 0.35f, pr, pr), c.main * 0.9f, 0.03f * S, 0.3f, 0, CreatureShape.PatSkin, axes: new float3x3(f, u, sd));
                if (tract > 0.25f)
                    foreach (float a in new[] { -0.6f, 0f, 0.6f })
                    {
                        var dd = math.normalize(f + u * math.sin(a) * 0.8f);
                        B.Cone(end + dd * pr * 0.3f, end + dd * pr * (0.3f + 0.8f * tract), r * 0.3f, r * 0.12f, pal.dark * 0.6f + pal.horn * 0.4f, 0.01f * S, 0.5f, 0, PatNone);
                    }
            }
            // pierce: a point along the limb
            if (pierce > 0.02f)
                B.Cone(end, end + f * r * (0.8f + 4.5f * pierce), r * (0.55f + 0.35f * pierce), 0.004f * S, horn, 0.01f * S, 0.7f, 0, PatNone);
            // grip: two opposed prongs (a third grows in near full grip) that open wider with it; thick ones are a pincer
            if (grip > 0.02f)
            {
                float open = 0.2f + 0.5f * grip, pl = r * (1.2f + 2.8f * grip), pw = r * (0.35f + 0.35f * grip);
                for (int q = 0; q < 3; q++)
                {
                    float amt = q < 2 ? 1f : math.saturate((grip - 0.7f) / 0.3f);
                    if (amt <= 0.01f) continue;
                    float az = q == 0 ? 0f : q == 1 ? Pi : Pi * 0.5f;
                    var outv = u * math.cos(az) + sd * math.sin(az) * side;
                    var a0 = end + outv * r * 0.5f;
                    var m = a0 + (f * math.cos(open) + outv * math.sin(open)) * pl * 0.55f * amt;
                    var e = m + (f - outv * 0.6f) * pl * 0.5f * amt;
                    // on an arm each prong is a part of its own ("prong", hinged at its root on the segment), so it can
                    // close round what the hand holds (EvoCreatures: clawCurl)
                    int segG = B.Cur;
                    if (ownProngs && segG > 0)
                    {
                        int pg = B.Begin("prong", a0, side, 0f, pl);
                        var pi = B.s.groups[pg];
                        pi.parent = B.s.groups[segG];
                        pi.tip = (UnityEngine.Vector3)end;              // the hand's centre: prongs close toward it
                    }
                    B.Chain(new[] { a0, m, e }, pw * amt, 0.004f * S, Mix(c.main, pal.shell, 0.5f), 0, 0.02f * S, 0.55f, PatNone);
                    if (ownProngs && segG > 0) B.Use(segG);
                }
            }
            // sense: a pair of thin feelers with a faintly glowing bulb at each tip
            if (sense > 0.02f)
            {
                float fl = r * (1.5f + 5f * sense);
                foreach (float s2 in new[] { -1f, 1f })
                {
                    var d2 = math.normalize(f + sd * s2 * 0.45f + u * 0.3f);
                    var e = end + d2 * fl;
                    B.Cone(end, e, r * 0.18f, r * 0.08f, c.main, 0.005f * S, 0.4f);
                    B.Ell(e, r * (0.15f + 0.35f * sense) * (1f + 0.5f * c.tipGlow), c.tipGlow > 0.05f ? TipGlowCol(c) : pal.accent, 0.005f * S, 0.8f, 0.3f * sense + 1.3f * c.tipGlow, PatNone);
                }
            }
        }

        /// <summary>The mating signal (sig_hue, sig_amp): a pair of glowing cheek spots in the signal's hue, brighter the
        /// more the animal spends on it, so the kinds that court by different colours can be told apart at a glance.</summary>
        static void SignalSpots(Ctx c, Func<string, float> raw)
        {
            float amp = raw("sig_amp"), hue = raw("sig_hue");
            if (amp < 0.03f) return;
            var col = Lin(Hsv(hue, 0.85f, 1f));
            float rr = c.hr * (0.12f + 0.1f * amp);
            foreach (int side in Sides)
                c.B.Ell(c.head + V(-c.hr * 0.15f, -c.hr * 0.15f, side * c.hr * 0.86f), V(rr * 1.3f, rr, rr * 0.5f), col, 0.01f * c.S, 0.6f, 0.4f + 1.2f * amp, PatNone);
        }

        /// <summary>A tip value above a floor (legs are expected to grip the ground: only extra traction shows), 0..1.</summary>
        static float Over(double v, float floor) => math.saturate(((float)v - floor) / math.max(1e-3f, 1f - floor));
    }
}
