using System.Collections.Generic;
using Unity.Mathematics;

namespace EvolutionReplay
{
    /// <summary>The part designs: each part family comes in several shapes (CreatureDesigns picks which from the
    /// genes). All are blended primitives like the body, so they keep the soft, cartoony look and the skin
    /// texture, and every design keeps its family's animation group (kind, pivot, side, length), so the animator
    /// moves them all the same way.
    /// Model axes: +x forward, +y up, +z to the creature's side.</summary>
    public static partial class CreatureBuilder
    {
        static readonly int[] Sides = { -1, 1 };
        const int PatNone = CreatureShape.PatNone, PatMem = CreatureShape.PatMembrane, PatShell = CreatureShape.PatShell;

        // ------------------------------------------------------------ shared shape helpers
        /// <summary>A chain whose segments alternate thick and thin: ridged horn, segmented tail, jointed limb.</summary>
        static void Ridged(B B, IList<float3> pts, float r0, float r1, float3 col, float k, float spec, int pat, float groove = 0.84f)
        {
            int n = pts.Count - 1;
            for (int i = 0; i < n; i++)
            {
                float ra = r0 + (r1 - r0) * i / n, rb = r0 + (r1 - r0) * (i + 1) / n;
                float g = i % 2 == 0 ? 1f : groove;
                B.Cone(pts[i], pts[i + 1], ra * g, rb * g, col, k, spec, 0, pat);
            }
        }

        /// <summary>A thin flat ellipse filling the triangle a, b, c (wing membranes between finger bones).</summary>
        static void Panel(B B, float3 a, float3 b, float3 c, float thick, float3 col, float spec = 0.5f, int pat = CreatureShape.PatMembrane)
        {
            var mid = (b + c) * 0.5f;
            var centre = (a + b + c) / 3f;
            var f = math.normalize(b - c);
            var nrm = math.normalize(math.cross(b - a, c - a));
            var s = math.normalize(math.cross(nrm, f));
            float len = math.length(b - c) * 0.56f, wid = math.length(a - mid) * 0.62f;
            B.Ell(centre, V(len, wid, thick), col, 0, spec, 0, pat, axes: new float3x3(f, s, nrm));
        }

        /// <summary>A flat blade (feather, leaflet, plate) from root along dir, lying in the plane with normal ~nrm.</summary>
        static void Blade(B B, float3 root, float3 dir, float3 nrm, float len, float wid, float thick, float3 col, float k = 0f,
                          float spec = 0.45f, int pat = PatNone)
        {
            var f = math.normalize(dir);
            nrm -= f * math.dot(nrm, f);
            nrm = math.normalize(nrm);
            var s = math.cross(nrm, f);
            B.Ell(root + f * len * 0.5f, V(len * 0.5f, wid, thick), col, k, spec, 0, pat, axes: new float3x3(f, s, nrm));
        }

        static float3 Mix(float3 a, float3 b, float t) => a * (1f - t) + b * t;

        // ------------------------------------------------------------ legs
        static void Legs(Ctx c)
        {
            int pairs = c.legAmt.Count;
            if (pairs == 0) return;
            float[] xs = LegXs(c);
            for (int k = 0; k < pairs; k++) { Leg(c, xs[k], 1, k, c.legAmt[k]); Leg(c, xs[k], -1, k, c.legAmt[k]); }
        }

        /// <summary>Where each leg pair's hips sit along the body (rest space): front pair first, the newest (smallest)
        /// pair at the back. The layout sets the middle of the set (leg_bias: legs far back make it rear up) and how far
        /// apart the pairs are (leg_spread), never so close that the legs collide.</summary>
        static float[] LegXs(Ctx c)
        {
            int pairs = c.legAmt.Count;
            if (c.chainLegX != null && c.chainLegX.Length == pairs) return c.chainLegX;
            var L = c.lay;
            float mid = L?.legCentre ?? -0.025f, span = L?.legSpan ?? 0.575f;
            if (pairs == 1) return new[] { c.bl * math.clamp(mid + 0.025f, -0.8f, 0.8f) };
            span = math.max(span, 0.13f * (pairs - 1));
            float front = mid + span, rear = mid - span;
            if (front > 0.9f) { rear -= front - 0.9f; front = 0.9f; }
            if (rear < -0.95f) { front = math.min(0.9f, front + (-0.95f - rear)); rear = -0.95f; }
            return Linspace(c.bl * front, c.bl * rear, pairs);
        }

        static void Leg(Ctx c, float x0, int side, int idx, float amt)
        {
            var B = c.B; var pal = c.pal; var main = c.main;
            float S = c.S, br = c.br, by = c.by, sprawl = c.sprawl;
            var rest = V(x0, by - br * 0.35f, side * br * 0.65f);
            if (c.bp != null)
            {   // the player's line (CreatureBlueprint): a leg set free sits on its socket on the skin; else it rides the spine
                if (c.legChains != null && idx < c.legChains.Count && c.bp.RootFree(c.legChains[idx].k))
                {
                    var lgr = c.legChains[idx].g;
                    rest = Surface(c, new Socket((float)lgr.u, Pi * (1f - (float)lgr.th)), side);
                }
                else { rest.x = MapX(c, x0); rest.y += DyAt(c, x0); }
            }
            var hip = c.pose != null ? c.pose.Point(rest) : rest;   // the hip where the posture put it
            float x = hip.x;
            float L = c.lh * (0.35f + 0.65f * amt);        // a pair still growing in is short and thin
            float lift = (c.lh - L) * 0.8f;                 // ...and its feet don't reach the ground yet
            // a hip the posture raised lets its leg hang (it swings, LegFK, instead of stepping); a lowered one crouches
            float drop = hip.y - rest.y;
            bool dangle = false;
            if (lift < 0f)
            {   // a leg longer than the trunk's height needs: a raised hip (the posture's slope) takes it up first; what is
                // left over it crouches
                float cc = math.min(math.max(drop, 0f), -lift);
                lift += cc; drop -= cc;
                if (lift < 0f) { L *= math.max(0.45f, rest.y / math.max(1e-3f, rest.y - lift)); lift = 0f; }
            }
            if (drop > 0f)
            {
                // a standing leg straightens to keep its foot down (up to a quarter longer), then hangs
                float span = math.max(1e-3f, rest.y - lift), reach = amt >= 0.5f ? math.min(drop, 0.25f * span) : 0f;
                L *= (span + reach) / span;
                drop -= reach;
                lift += drop; dangle = drop > 0.12f * L + 0.02f * S;
            }
            else
            {
                float span = math.max(1e-3f, rest.y - lift), down = math.min(-drop, lift);
                lift -= down;                               // a short pair's foot comes down to the ground first...
                L *= math.max(0.45f, (span + drop + down) / span);   // ...then the leg crouches
            }
            // a grown pair stands: an evolved short pair isn't one still growing in, so its foot reaches the ground (the
            // leg drawn a little longer) instead of hanging in the air under a body the slope cap couldn't tip far enough
            if (c.bp == null && amt >= 0.15f && lift > 0f)
            {
                float sp = math.max(1e-3f, rest.y - lift);
                L *= (sp + lift) / sp; lift = 0f; dangle = false;
            }
            int legRow0 = B.s.rows.Count;
            int thigh = B.Begin("leg", hip, side, phase: Pi * ((idx + (side > 0 ? 1 : 0)) % 2), length: math.max(L, 0.1f));
            // every design is split at the knee into a thigh (turns at the hip) and a shin (turns at the knee), so
            // the near bodies can bend their legs with IK (EvoCreatures): Shin(knee, foot) starts the lower part
            float th = (0.085f + 0.02f * c.size) * math.pow(S, 0.5f) * (0.5f + 0.5f * amt);
            if (c.chainLegTh != null && idx < c.chainLegTh.Length) th *= c.chainLegTh[idx];
            th *= LimbK * LegThK;
            var nail = pal.dark * 0.6f + pal.horn * 0.4f;
            // a thigh's root never more than about a third of the trunk's depth where it hangs (a fixed root ballooned
            // under slim bodies like trousers)
            float rootCap; { var yr = SpineAt(c, x); var sc = SecAt(c, x); rootCap = 0.7f * yr.y * sc.x; }
            // a front pair bends back at the elbow with the wrist under the shoulder; the hind ones forward at the knee
            // and back at the hock (the concepts: never the same zig-zag twice)
            // (not on the player's line: its studio bends are measured on the chain's forward-bending joints)
            bool fore = c.legAmt.Count >= 2 && idx == 0 && !c.insect && c.bp == null;
            // which way the knee bends (+ forward): by default the hind knees forward, the elbows back; the knees form
            // gene can turn either (CreatureForm.KneeSign: elbows forward like a mantis, hocks back like a bird's)
            float ks = c.bp != null ? 1f : c.f.KneeSign(fore);
            {   // the muscle the leg hangs from, set into the flank above the hip: the haunch behind, the shoulder blade
                // in front (the leg reads as part of the trunk, not a post stuck under it). In the leg's group: it swings
                // with it, a little, around the hip just below it
                // sunk into the flank (it shows only a little past the skin), long axis tilted along the thigh so it
                // narrows into the knee: the haunch leans forward, the shoulder blade back
                float m = br * (0.42f + 0.3f * amt) * (1f - 0.35f * sprawl);
                bool front_ = c.legAmt.Count >= 2 && idx == 0;
                float3 mc = front_ ? hip + V(-0.04f * br, 0.5f * m, -side * 0.12f * br)
                                   : hip + V(0.02f * br, 0.45f * m, -side * 0.1f * br);
                float3 mr = front_ ? V(0.55f * m, 1.1f * m, 0.36f * m) : V(0.7f * m, 1.15f * m, 0.38f * m);
                float tilt = front_ ? -0.35f : 0.45f;                // about z: + leans the top back (along a forward knee's thigh)
                var ax = new float3x3(V(math.cos(tilt), math.sin(tilt), 0), V(-math.sin(tilt), math.cos(tilt), 0), V(0, 0, 1));
                if (c.d.legs != LegDesign.Jointed) B.Ell(mc, mr, main, 0.12f * S, 0.35f, 0, CreatureShape.PatSkin, axes: ax);
            }
            switch (c.d.legs)
            {
                case LegDesign.Hoof:
                {
                    // a grazer's leg: muscled thigh, slim cannon bone, a dark hoof (always upright) that tapers forward
                    // to its toe (not a puck)
                    float z = side * (br * 0.74f + 0.06f * L);
                    // (the player's line keeps the joints its studio bends were measured on)
                    bool pl = c.bp != null;
                    // (the thigh leans ~20 degrees forward; a low fetlock, then a pastern sloping forward to a short
                    // hoof that flares to its sole: not a boot)
                    float ta = fore ? 0.85f : 1f;                         // the upper arm slimmer than the thigh
                    var knee = pl ? V(x + 0.06f * L, hip.y - L * 0.45f, z) : V(x + (ks > 0f ? (fore ? 0.07f : 0.15f) : 0.1f) * ks * L, hip.y - L * 0.42f, z);   // (a forward-kneed fore leg bends less: both pairs folded forward read as a hovering crouch)
                    // a hind leg: knee forward, then the hock high and back (a visible zig-zag, not a post); a fore leg:
                    // the wrist low over the hoof
                    bool hind = ks > 0f;
                    // knee forward: the shin rakes back to a hock high behind it; knee back: forward to a wrist over the
                    // hoof. Either way a bend of 25 degrees or more at that joint, then a cannon standing a little forward
                    // of upright (a visible zig-zag, not a post)
                    var ankle = pl ? V(x - 0.07f * L, 0.24f * L + lift + 0.05f * S, z)
                                   : V(x + (hind ? (fore ? -0.05f : -0.14f) : 0.07f) * L, (hind ? 0.3f : 0.24f) * L + lift + 0.04f * S, z);   // (a forward-kneed fore leg: its hoof stays under the shoulder)
                    var fet = pl ? ankle : V(ankle.x + (hind ? 0.05f : 0.035f) * L, 0.085f * L + lift + 0.03f * S, z);   // the fetlock
                    var hoofTop = pl ? V(ankle.x + 0.06f * L, th * 1.1f + 0.03f * S + lift, z) : V(fet.x + 0.025f * L, 0.05f * L + 0.02f * S + lift, z);
                    var hoofBot = V(pl ? x + th * 0.15f : hoofTop.x + 0.02f * L, 0.02f * S + lift, z);
                    var hoofCol = pal.dark * 0.8f + pal.horn * 0.2f;
                    // a heavy thigh tapering to a slim shin and a slimmer cannon (under half the leg's width below the
                    // belly): muscle up top, bone below
                    B.Cone(hip, knee, math.min(th * 1.85f * ta, rootCap), th * 0.55f * ta, main, 0.08f * S);
                    Shin(B, thigh, idx, knee, hoofBot);
                    if (pl) Mids(B, thigh, ankle, hoofTop); else Mids(B, thigh, ankle, fet, hoofTop);
                    B.Ell(knee, th * 0.68f * ta, main, 0.03f * S, 0.3f);                    // the knee's knob
                    B.Cone(knee, ankle, th * 0.5f * ta, th * 0.32f, main, 0.02f * S);
                    B.Ell(ankle, th * 0.42f, main, 0.02f * S, 0.3f);                      // the hock (or wrist): a knob 1.3x the bone
                    if (!pl)
                    {
                        B.Cone(ankle, fet, th * 0.3f, th * 0.27f, main, 0.015f * S);       // the cannon
                        B.Ell(fet, th * 0.36f, main, 0.015f * S, 0.3f);                    // fetlock
                    }
                    B.Cone(pl ? ankle : fet, hoofTop, th * 0.3f, th * 0.3f, main, 0.01f * S);   // pastern
                    // a wedge hoof: barely wider than the pastern, low, its front sloped, a flat sole (balls and bells read
                    // as clogs)
                    B.Cone(hoofTop, hoofBot, th * 0.32f, th * 0.4f, hoofCol, 0.005f * S, 0.55f, 0, PatNone);
                    B.Ell(hoofBot + V(0.005f * L, th * 0.06f, 0), V(th * 0.46f, th * 0.1f, th * 0.38f), hoofCol, 0.005f * S, 0.55f, 0, PatNone);
                    break;
                }
                case LegDesign.Talon:
                {
                    // a hunter's bird-like leg: heavy thigh, backward ankle, scaly shank, long hooked toes
                    float z = side * (br * 0.74f + 0.06f * L + 0.3f * L * sprawl);
                    var knee = V(x + (ks > 0f ? 0.18f : 0.14f) * ks * L, hip.y - L * (c.bp != null ? 0.36f : 0.38f), z);
                    var ankle = V(x - (ks > 0f ? 0.15f : 0.04f) * ks * L, 0.3f * L + lift + 0.05f * S, z);
                    var foot = V(x + (fore ? 0.08f : -0.03f) * L, 0.06f * S + lift, z);
                    var scale = main * 0.78f + pal.shell * 0.22f;     // the shank the body's colour, a shade darker (grey shanks read as a separate part)
                    B.Cone(hip, knee, th * 1.7f, th * 0.9f, main, 0.08f * S);
                    Shin(B, thigh, idx, knee, foot);
                    Mids(B, thigh, ankle);
                    B.Cone(knee, ankle, th * 0.8f, th * 0.55f, scale, 0.03f * S, 0.45f, 0, PatNone);
                    B.Cone(ankle, foot, th * 0.52f, th * 0.45f, scale, 0.02f * S, 0.45f, 0, PatNone);
                    foreach (float a in new[] { -0.55f, 0f, 0.55f, Pi })
                    {
                        bool back = a > 3f;
                        var dir = V(math.cos(a), 0, math.sin(a) * side);
                        float tl = th * (back ? 1.1f : 2.0f);
                        var end = foot + dir * tl + V(0, -th * 0.15f, 0);
                        B.Cone(foot, end, th * 0.34f, th * 0.24f, scale, 0.01f * S, 0.45f, 0, PatNone);
                        B.Cone(end, end + dir * th * 0.55f + V(0, -th * 0.45f, 0), th * 0.24f, th * 0.03f, nail, 0, 0.6f, 0, PatNone);
                    }
                    break;
                }
                case LegDesign.Column:
                {
                    // a heavy animal's pillar leg: straight, thick, a round pad with pale toenails
                    th *= 0.6f;             // already the thickest design: LegThK would make the pillars merge (and read as stumps)
                    float z = side * (br * 0.78f + 0.04f * L + 0.4f * L * sprawl);
                    var foot = V(x + 0.02f * L, 0.06f * S + lift, z);
                    var top = foot + V(0, th * 0.9f, 0);
                    var knee = hip + (top - hip) * 0.5f + V(0.03f * L, 0, 0);    // a slight forward knee so it bends the right way
                    // (a heavy thigh easing into a narrower pillar, so it reads as a leg, not a drum)
                    B.Cone(hip, knee, th * 2.2f, th * 1.3f, main, 0.08f * S);
                    Shin(B, thigh, idx, knee, foot);
                    var wrist = knee + (top - knee) * 0.62f;
                    Mids(B, thigh, wrist, top);
                    B.Ell(knee, th * 1.32f, main, 0.04f * S, 0.3f);                       // the knee
                    B.Cone(knee, wrist, th * 1.25f, th * 0.95f, main, 0.04f * S);          // tapering into the wrist
                    B.Ell(wrist, V(th * 1.12f, th * 0.9f, th * 1.12f), main, 0.03f * S, 0.3f);   // the wrist's bulge
                    B.Cone(wrist, top, th * 1.0f, th * 1.25f, main, 0.04f * S);            // flaring to the pad
                    B.Ell(foot + V(0, th * 0.45f, 0), V(th * 1.95f, th * 0.6f, th * 1.95f), main * 0.92f, 0.04f * S, 0.3f);
                    foreach (int q in new[] { -1, 0, 1 })
                        B.Ell(foot + V(th * 1.7f, th * 0.42f, q * th * 0.85f), V(th * 0.38f, th * 0.32f, th * 0.32f), pal.horn, 0.01f * S, 0.6f, 0, PatNone);
                    break;
                }
                case LegDesign.Jointed:
                {
                    // an arthropod leg: knee raised high, knobbly joints, a bristle, tapering to a point
                    th *= 0.7f;
                    // the knee up and out, the foot back in under the hip (a wide splay read as a spider pinned flat)
                    var knee = hip + V(0, L * 0.42f, side * L * 0.42f);
                    var foot = V(x + (x0 / c.bl) * L * 0.12f, 0.03f * S + lift, side * (br * 0.65f + L * 0.28f));
                    var mid = knee + (foot - knee) * 0.55f + V(0, L * 0.05f, side * L * 0.06f);
                    var joint = pal.dark * 0.5f + main * 0.5f;
                    B.Cone(hip, knee, th * 1.5f, th * 1.05f, main, 0.04f * S);              // the upper segment twice the lower
                    Shin(B, thigh, idx, knee, foot);
                    Mids(B, thigh, mid);
                    B.Ell(knee, th * 1.15f, joint, 0.01f * S, 0.45f, 0, PatNone);
                    B.Cone(knee, mid, th * 0.8f, th * 0.55f, main, 0.01f * S);
                    B.Ell(mid, th * 0.62f, joint, 0.01f * S, 0.45f, 0, PatNone);
                    B.Cone(mid, foot, th * 0.48f, th * 0.26f, pal.dark * 0.7f + main * 0.3f, 0.01f * S, 0.5f, 0, PatNone);
                    B.Ell(foot, th * 0.4f, pal.dark * 0.7f + main * 0.3f, 0.01f * S, 0.5f, 0, PatNone);       // a round toe, not a needle point
                    var b0 = knee + (mid - knee) * 0.5f;
                    B.Cone(b0, b0 + V(-th * 0.4f, th * 1.4f, side * th * 0.5f), th * 0.2f, th * 0.02f, pal.dark, 0, 0.5f, 0, PatNone);
                    break;
                }
                case LegDesign.Strider:
                {
                    // a long leg standing on its toes (the concepts' striders): a muscled thigh, a long slim shin, a raised
                    // heel and a long foot bone down to a few dark claws. A front pair bends back at the elbow, the rest
                    // forward at the knee. A leg chain of three or more segments sets how high the heel sits (its last
                    // segment's share of the leg).
                    float ank = 0.3f;
                    if (c.legChains != null && idx < c.legChains.Count && c.legChains[idx].g.n >= 3)
                    {
                        var lv = c.legChains[idx]; float tot = 0f;
                        for (int s = 0; s < lv.g.n; s++) tot += lv.Len(s);
                        ank = math.clamp(1.1f * lv.Len(lv.g.n - 1) / math.max(1e-3f, tot), 0.18f, 0.45f);
                    }
                    bool front = c.legAmt.Count >= 2 && idx == 0;
                    float kf = c.bp != null ? (front ? -1f : 1f) : c.f.KneeSign(front);
                    float z = side * (br * 0.7f + 0.05f * L + 0.3f * L * sprawl);
                    float footY = 0.05f * S + lift, h = math.max(0.05f * S, hip.y - footY);
                    var knee = V(x + (kf > 0f ? 0.17f : 0.12f) * kf * L, hip.y - 0.38f * h, z);
                    var ankle = V(x - (kf > 0f ? 0.13f : 0.03f) * kf * L, footY + ank * h, z);
                    var foot = V(x + (front ? 0.07f : 0.02f) * L, footY + th * 0.3f, z);
                    var claw = pal.dark * 0.85f + pal.horn * 0.15f;
                    B.Cone(hip, knee, math.min(th * 1.65f, rootCap), th * 0.8f, main, 0.08f * S);
                    Shin(B, thigh, idx, knee, foot);
                    Mids(B, thigh, ankle);
                    B.Cone(knee, ankle, th * 0.8f, th * 0.55f, main, 0.03f * S);
                    B.Ell(ankle, th * 0.6f, main, 0.02f * S, 0.3f);                        // the heel
                    B.Cone(ankle, foot, th * 0.52f, th * 0.48f, main, 0.02f * S);
                    foreach (float a in new[] { -0.5f, 0f, 0.5f })
                    {   // dark toes, splayed a little, each ending in a hooked claw
                        var dir = V(math.cos(a), 0, math.sin(a) * side);
                        var end = foot + dir * th * 1.3f + V(0, -th * 0.2f, 0);
                        B.Cone(foot, end, th * 0.42f, th * 0.3f, claw, 0.01f * S, 0.5f, 0, PatNone);
                        B.Cone(end, end + dir * th * 0.5f + V(0, -th * 0.25f, 0), th * 0.3f, th * 0.04f, claw, 0, 0.6f, 0, PatNone);
                    }
                    break;
                }
                default:   // Padded (the original) and Webbed share the stance
                {
                    float kx = (ks > 0f ? 0.12f : 0.1f) * ks * (1f - sprawl) + 0.12f * sprawl;
                    var knee = V(x + kx * L, hip.y - L * 0.5f * (1f - sprawl) + 0.05f * L * sprawl,
                                 side * (br * 0.72f + 0.08f * L + 0.6f * L * sprawl));
                    var foot = V(x + (fore ? 0.03f : -0.04f) * L * (1f - sprawl) + 0.06f * L * sprawl, 0.07f * S + lift, side * (br * 0.78f + 0.12f * L + 0.75f * L * sprawl));
                    B.Cone(hip, knee, th * 1.6f, th * 0.76f, main, 0.08f * S);
                    Shin(B, thigh, idx, knee, foot);
                    B.Ell(knee, th * 0.8f, main, 0.03f * S, 0.3f);                        // the knee's knob
                    // an ankle above the foot (a hock behind on a hind leg), so the shin isn't one straight post
                    float up_ = 1f - 0.6f * sprawl;
                    var ankle = foot + V(-(fore ? -0.02f : 0.07f) * L * up_, (0.2f * up_ + 0.06f) * L, 0);
                    Mids(B, thigh, ankle);
                    B.Cone(knee, ankle, th * 0.72f, th * 0.46f, main, 0.03f * S);
                    B.Ell(ankle, th * 0.5f, main, 0.02f * S, 0.3f);
                    B.Cone(ankle, foot, th * 0.46f, th * 0.44f, main, 0.02f * S);
                    // a long, narrow foot pointing forward (not a disc, at least 0.15 of the leg), its toes spread from the
                    // front of it
                    float fl = math.max(th * 1.2f, 0.085f * L);
                    B.Ell(foot + V(fl * 0.45f, -th * 0.05f, 0), V(fl, th * 0.45f, th * 0.75f), main, 0.03f * S, 0.3f);
                    bool web = c.d.legs == LegDesign.Webbed;
                    foreach (int q in new[] { -1, 0, 1 })
                    {
                        float spread = web ? 0.8f : 0.55f, reach = web ? 2.1f : 1.9f;
                        var tpos = foot + V(fl * 0.45f + th * (reach - 0.55f), -th * 0.2f, q * th * spread);
                        B.Cone(foot + V(fl * 0.45f + th * 0.05f, 0, q * th * 0.4f), tpos, th * 0.35f, th * (web ? 0.2f : 0.12f), nail, 0, 0.5f, 0, PatNone);
                    }
                    if (web)   // webbing stretched between the toes
                        B.Ell(foot + V(fl * 0.45f + th * 0.7f, -th * 0.18f, 0), V(th * 0.95f, th * 0.1f, th * 1.15f), c.pal.fin, 0.015f * S, 0.45f, 0, PatMem);
                    break;
                }
            }
            Stockings(c, legRow0, thigh);
            if (c.legChains != null && idx < c.legChains.Count)
            {   // the chain's tip at the foot (ground grip is expected of a leg: only traction past 0.5 shows)
                var lg = c.legChains[idx].g;
                var tg = B.s.groups[thigh];
                tg.chain = c.legChains[idx].k; tg.tip = tg.foot;
                var last = B.s.groups[B.s.groups.Count - 1];
                if (last.parent == tg) { last.chain = tg.chain; last.tip = tg.foot; }
                var footP = (float3)tg.foot;
                var kneeP = (float3)tg.knee;
                var fd = math.normalizesafe(footP - kneeP, V(0, -1, 0));
                lg.tract = math.max(0.0, (lg.tract - 0.5) * 2.0);
                TipShape(c, footP, math.normalize(fd + V(0.6f, 0, 0)), th * 0.7f, lg, side);
            }
            B.End();
            if (dangle) B.s.groups[thigh].dangle = true;
            if (c.bp != null && c.legChains != null && idx < c.legChains.Count) BendLeg(c, thigh, c.legChains[idx].k, side);
        }

        /// <summary>The player's line: turn the leg at the hip (the whole leg) and then the shin at the knee, by the shape's
        /// bends (CreatureBlueprint: segment 0 the thigh, 1 the shin).</summary>
        static void BendLeg(Ctx c, int thigh, int chain, float side)
        {
            var s = c.B.s;
            var tg = s.groups[thigh];
            int shin = -1;
            for (int g = thigh + 1; g < s.groups.Count; g++) if (s.groups[g].parent == tg && s.groups[g].kind == "shin") { shin = g; break; }
            var q0 = Q(c.bp.Bend(chain, 0, side)); var q1 = Q(c.bp.Bend(chain, 1, side));
            float3 hip = tg.pivot, knee = tg.knee, foot = tg.foot;
            TurnRows(s, thigh, hip, q0, hip);
            if (shin >= 0) TurnRows(s, shin, hip, q0, hip);
            float3 knee1 = hip + math.mul(q0, knee - hip), foot1 = hip + math.mul(q0, foot - hip);
            if (shin >= 0) TurnRows(s, shin, knee1, q1, knee1);
            foot1 = knee1 + math.mul(q1, foot1 - knee1);
            if (tg.mids != null)
                for (int i = 0; i < tg.mids.Length; i++)
                {
                    float3 p = hip + math.mul(q0, (float3)tg.mids[i] - hip);
                    tg.mids[i] = (UnityEngine.Vector3)(knee1 + math.mul(q1, p - knee1));
                }
            tg.knee = (UnityEngine.Vector3)knee1; tg.foot = (UnityEngine.Vector3)foot1; tg.tip = (UnityEngine.Vector3)foot1;
            if (shin >= 0) { s.groups[shin].pivot = (UnityEngine.Vector3)knee1; if (s.groups[shin].chain >= 0) s.groups[shin].tip = (UnityEngine.Vector3)foot1; }
        }

        /// <summary>Close the thigh (hip to knee) and start the shin group, pivoting at the knee. foot: where the leg
        /// meets the ground at rest (the IK target's home).</summary>
        static void Shin(B B, int thigh, int pair, float3 knee, float3 foot)
        {
            var t = B.s.groups[thigh];
            t.ik = true; t.knee = knee; t.foot = foot; t.pair = pair;
            B.Begin("shin", knee, t.side, t.phase, math.length(foot - knee));
            B.s.groups[B.s.groups.Count - 1].parent = t;
        }

        /// <summary>The shin's own joints between the knee and the foot (PartInfo.mids: the studio's bones bend there).</summary>
        static void Mids(B B, int thigh, params float3[] p)
        {
            var m = new UnityEngine.Vector3[p.Length];
            for (int i = 0; i < p.Length; i++) m[i] = (UnityEngine.Vector3)p[i];
            B.s.groups[thigh].mids = m;
        }

        // ------------------------------------------------------------ wings
        static void Wings(Ctx c, float wings)
        {
            if (wings <= 0.05f) return;
            var B = c.B; var pal = c.pal; float S = c.S, bl = c.bl, br = c.br;
            float span = (0.55f + 0.45f * wings) * math.pow(S, 0.8f) * Ramp(wings);
            foreach (int side in Sides)
            {
                var sh = V(bl * 0.25f, c.topY - 0.05f * S, side * br * 0.6f);
                B.Begin("wing", sh, side);
                switch (c.d.wings)
                {
                    case WingDesign.Feather:
                    {
                        // a bird's wing: a short arm, a fan of long flight feathers, a row of rounded coverts
                        var elbow = sh + V(-span * 0.15f, span * 0.4f, side * span * 0.35f);
                        var wrist = sh + V(-span * 0.1f, span * 0.62f, side * span * 0.7f);
                        B.Chain(new[] { sh, elbow, wrist }, 0.055f * S, 0.03f * S, c.main, 0, 0.04f * S, 0.4f);
                        var nrm = V(0.1f, -0.4f, side * -0.9f);
                        var flight = Mix(c.main, pal.membrane, 0.45f);
                        for (int i = 0; i < 8; i++)
                        {
                            float u = i / 7f;
                            var root = Mix(elbow, wrist, 0.3f + 0.7f * u);
                            var dir = math.normalize(Mix(V(-1f, -0.05f, side * 0.35f), V(-0.3f, 0.45f, side * 1f), u));
                            float lf = span * (0.55f + 0.45f * u);
                            Blade(B, root, dir, nrm, lf, lf * 0.16f, 0.016f * S, i % 2 == 0 ? flight : flight * 0.88f, 0.004f * S, 0.4f);
                            B.Ell(root + dir * lf * 0.92f, V(0.025f * S, 0.012f * S, 0.025f * S) * (1f + u), pal.dark, 0.004f * S, 0.3f, 0, PatNone);
                        }
                        for (int i = 0; i < 4; i++)
                        {
                            float u = i / 3f;
                            var root = Mix(sh, wrist, 0.2f + 0.75f * u);
                            Blade(B, root, V(-1f, 0.05f, side * 0.25f), nrm, span * 0.32f, span * 0.09f, 0.016f * S, c.main, 0.006f * S, 0.4f);
                        }
                        break;
                    }
                    case WingDesign.Insect:
                    {
                        // two pairs of glassy, veined panes
                        var pane = Mix(pal.membrane, V(0.78f, 0.86f, 0.9f), 0.45f);
                        var nrm = V(0.05f, 1f, side * -0.15f);
                        Blade(B, sh + V(0, 0.01f * S, 0), V(-0.4f, 0.32f, side * 0.86f), nrm, span * 1.2f, span * 0.17f, 0.012f * S, pane, 0, 0.7f, PatMem);
                        Blade(B, sh + V(-span * 0.08f, 0, 0), V(-0.78f, 0.15f, side * 0.6f), nrm, span * 0.9f, span * 0.2f, 0.012f * S, pane * 0.92f, 0, 0.7f, PatMem);
                        B.Cone(sh, sh + math.normalize(V(-0.4f, 0.32f, side * 0.86f)) * span * 1.05f, 0.016f * S, 0.004f * S, pal.dark, 0, 0.4f, 0, PatNone);
                        B.Ell(sh, 0.05f * S, c.main, 0.02f * S, 0.4f);
                        break;
                    }
                    default:   // Membrane: a bat's wing, skin stretched between three long fingers, scalloped edge
                    {
                        var elbow = sh + V(-span * 0.15f, span * 0.45f, side * span * 0.35f);
                        var wrist = sh + V(-span * 0.22f, span * 0.72f, side * span * 0.72f);
                        var f1 = sh + V(-span * 0.15f, span * 1.0f, side * span * 1.2f);
                        var f2 = sh + V(-span * 0.62f, span * 0.78f, side * span * 1.05f);
                        var f3 = sh + V(-span * 0.9f, span * 0.35f, side * span * 0.7f);
                        var rear = sh + V(-span * 0.55f, -0.02f * S, side * br * 0.15f);
                        B.Chain(new[] { sh, elbow, wrist }, 0.05f * S, 0.025f * S, c.main, 0, 0.04f * S, 0.4f);
                        foreach (var ft in new[] { f1, f2, f3 }) B.Cone(wrist, ft, 0.022f * S, 0.008f * S, c.main, 0.01f * S, 0.4f);
                        B.Ell(wrist + V(span * 0.06f, span * 0.04f, 0), 0.03f * S, pal.horn, 0.01f * S, 0.5f, 0, PatNone);   // thumb claw
                        float thick = 0.012f * S;
                        Panel(B, wrist, f1, f2, thick, pal.membrane);
                        Panel(B, wrist, f2, f3, thick, pal.membrane);
                        Panel(B, sh, wrist, f3, thick, pal.membrane);
                        Panel(B, sh, f3, rear, thick, pal.membrane);
                        break;
                    }
                }
                B.End();
            }
        }

        // ------------------------------------------------------------ fins
        static void Fins(Ctx c, float fins, float shell, float spikes)
        {
            if (fins <= 0.05f) return;
            var B = c.B; var pal = c.pal; float S = c.S, bl = c.bl, br = c.br, by = c.by, topY = c.topY;
            float fs = (0.2f + 0.18f * fins) * math.pow(S, 0.8f) * Ramp(fins);
            bool dorsal = shell <= 0.25f && spikes <= 1.0f, caudal = c.d.tail != TailDesign.Fluke && c.d.tail != TailDesign.Plume && c.tailGid > 0;
            var ray = Mix(pal.dark, pal.fin, 0.4f);
            var tip = c.tailTip;
            switch (c.d.fins)
            {
                case FinDesign.Rayed:
                {
                    // spiny fins: stiff rays standing proud of the webbing
                    if (dorsal)
                    {
                        const int nr = 7;
                        for (int i = 0; i < nr; i++)
                        {
                            float u = i / (float)(nr - 1), x = -bl * 0.55f + bl * 0.85f * u;
                            float h = fs * (0.7f + 0.75f * math.sin(Pi * (0.1f + 0.85f * u)));
                            var b0 = V(x, topY - 0.03f * S, 0);
                            B.Cone(b0, b0 + V(-h * 0.35f, h, 0), 0.02f * S, 0.004f * S, ray, 0.01f * S, 0.5f, 0, PatNone);
                        }
                        B.Ell(V(-bl * 0.12f, topY + fs * 0.3f, 0), V(fs * 1.35f, fs * 0.6f, 0.015f * S), pal.fin, 0.05f * S, 0.5f, 0, PatMem);
                    }
                    if (caudal)
                    {
                        B.Use(c.tailGid);
                        for (int i = 0; i < 5; i++)
                        {
                            float a = (i - 2) * 0.42f;
                            B.Cone(tip, tip + V(-fs * 0.9f * math.cos(a), fs * 0.9f * math.sin(a), 0), 0.018f * S, 0.004f * S, ray, 0.01f * S, 0.5f, 0, PatNone);
                        }
                        B.Ell(tip + V(-fs * 0.35f, 0, 0), V(fs * 0.45f, fs * 0.75f, 0.015f * S), pal.fin, 0.06f * S, 0.5f, 0, PatMem);
                        B.End();
                    }
                    if (!c.legless) foreach (int side in Sides)
                    {
                        var root = V(bl * 0.35f, by - br * 0.35f, side * br * 0.85f);
                        B.Begin("fin", root, side);
                        for (int i = 0; i < 4; i++)
                        {
                            var d = math.normalize(V(-0.7f - 0.15f * i, -0.25f + 0.12f * i, side * 0.7f));
                            B.Cone(root, root + d * fs * 0.95f, 0.016f * S, 0.004f * S, ray, 0.01f * S, 0.5f, 0, PatNone);
                        }
                        Blade(B, root, V(-0.75f, -0.1f, side * 0.7f), V(0, 1, 0), fs * 0.9f, fs * 0.3f, 0.014f * S, pal.fin, 0.03f * S, 0.5f, PatMem);
                        B.End();
                    }
                    break;
                }
                case FinDesign.Lobed:
                {
                    // fleshy lobe fins, half fin and half limb, fringed with webbing
                    if (dorsal)
                    {
                        B.Ell(V(-bl * 0.15f, topY + fs * 0.05f, 0), V(fs * 0.85f, fs * 0.4f, fs * 0.16f), c.main, 0.05f * S, 0.4f);
                        B.Ell(V(-bl * 0.18f, topY + fs * 0.25f, 0), V(fs * 0.95f, fs * 0.35f, 0.015f * S), pal.fin, 0.03f * S, 0.5f, 0, PatMem);
                    }
                    if (caudal)
                    {
                        B.Use(c.tailGid);
                        B.Ell(tip + V(-fs * 0.3f, 0, 0), V(fs * 0.55f, fs * 0.45f, fs * 0.08f), c.main, 0.05f * S, 0.4f);
                        B.Ell(tip + V(-fs * 0.45f, 0, 0), V(fs * 0.6f, fs * 0.6f, 0.015f * S), pal.fin, 0.04f * S, 0.5f, 0, PatMem);
                        B.End();
                    }
                    if (!c.legless) foreach (int side in Sides)
                    {
                        var root = V(bl * 0.35f, by - br * 0.35f, side * br * 0.85f);
                        var d = math.normalize(V(-0.55f, -0.3f, side * 0.8f));
                        B.Begin("fin", root, side);
                        B.Cone(root, root + d * fs * 0.6f, fs * 0.2f, fs * 0.14f, c.main, 0.03f * S, 0.4f);
                        Blade(B, root + d * fs * 0.35f, d, V(0, 1, 0), fs * 0.75f, fs * 0.3f, 0.014f * S, pal.fin, 0.04f * S, 0.5f, PatMem);
                        B.End();
                    }
                    break;
                }
                default:   // Sail: the original rounded membrane fins
                {
                    if (dorsal)
                    {
                        float a = -0.35f;
                        B.Ell(V(-bl * 0.1f, topY + fs * 0.25f, 0), V(fs * 1.2f, fs * 0.75f, 0.02f * S), pal.fin, 0.05f * S, 0.5f, 0, PatMem,
                              axes: new float3x3(V(math.cos(a), math.sin(a), 0), V(-math.sin(a), math.cos(a), 0), V(0, 0, 1)));
                    }
                    if (caudal)
                    {
                        B.Use(c.tailGid);
                        B.Ell(tip + V(-fs * 0.25f, 0, 0), V(fs * 0.45f, fs * 0.8f, 0.02f * S), pal.fin, 0.06f * S, 0.5f, 0, PatMem);
                        B.End();
                    }
                    foreach (int side in Sides)
                    {
                        var ce = V(bl * 0.35f, by - br * 0.35f, side * (br * 0.95f + fs * 0.4f));
                        Orient(V(-0.6f, -0.25f, side * 0.75f), V(0, 1, 0), out var f, out var u, out var s);
                        B.Begin("fin", V(bl * 0.35f, by - br * 0.35f, side * br * 0.85f), side);
                        B.Ell(ce, V(fs * 0.8f, fs * 0.4f, 0.02f * S), pal.fin, 0.04f * S, 0.5f, 0, PatMem, axes: new float3x3(f, u, s));
                        B.End();
                    }
                    break;
                }
            }
            if (c.legless)
                foreach (int side in Sides)
                {   // a legless body on land crawls: its front fins are fleshy paddles splayed out flat to the ground
                    // (a mudskipper's), not a fish's fins folded back (it read as a fish stranded on dry land)
                    var root = V(bl * 0.5f, by - br * 0.45f, side * br * 0.95f);
                    var d = math.normalize(V(0.35f, -0.15f, side * 1f));
                    float pl = math.max(fs, 3.2f * SpineAt(c, bl * 0.5f).y);   // (from the trunk as drawn: at least its depth)
                    B.Begin("fin", root, side);
                    B.Cone(root, root + d * pl * 0.55f, pl * 0.24f, pl * 0.17f, c.main, 0.03f * S, 0.4f);
                    Blade(B, root + d * pl * 0.4f, d + V(0.2f, 0, 0), V(0, 1, 0), pl * 0.75f, pl * 0.38f, 0.02f * S, pal.fin, 0.04f * S, 0.5f, PatMem);
                    B.End();
                }
        }

        // ------------------------------------------------------------ shell
        static void Shell(Ctx c, float shell)
        {
            if (shell <= 0.05f) return;
            var B = c.B; var pal = c.pal; float S = c.S, bl = c.bl, br = c.br, by = c.by;
            float rs = Ramp(shell);
            var shC = V(-bl * 0.05f, by + br * 0.05f, 0);
            float fatK = 1f + 0.15f * c.fat;           // the body swells with fat; the shell must still cover it
            var radii = V(bl * (0.4f + 0.62f * rs), br * (0.95f + 0.18f * shell) * fatK, br * (0.7f + 0.48f * rs) * fatK);
            float cut = by + br * (0.45f - 0.6f * rs);
            {   // tall enough to cover the back where it rises (a shoulder hump)
                float top = -1e9f;
                for (float x = shC.x - radii.x * 0.7f; x <= shC.x + radii.x * 0.7f; x += radii.x * 0.1f) top = math.max(top, BackTop(c, x));
                radii.y = math.max(radii.y, top + 0.08f * br - shC.y);
            }
            c.topY = by + radii.y; c.shellOn = true;
            switch (c.d.shell)
            {
                case ShellDesign.Banded:
                {
                    // an armadillo's overlapping bands over a dark under-shell (the grooves between them), each hugging the
                    // trunk where it sits, so the armour follows the back's line (the concepts' plated beasts)
                    int nb = 6 + (int)(2 * rs);
                    B.Ell(shC, radii * 0.98f, pal.shell * 0.55f, 0, 0.4f, 0, PatShell, cut: cut);
                    for (int i = 0; i < nb; i++)
                    {
                        float u = i / (float)(nb - 1), x = shC.x - radii.x * 0.8f + radii.x * 1.6f * u;
                        float bulge = 0.88f + 0.12f * math.sin(Pi * u);
                        var yr = SpineAt(c, x); var sc = SecAt(c, x);
                        float ry = math.max(yr.y * sc.x * 1.18f, radii.y * bulge * 0.9f), rz = math.max(yr.y * sc.y * 1.2f, radii.z * bulge);
                        B.Ell(V(x, yr.x, 0), V(radii.x * 0.24f, ry, rz), i % 2 == 0 ? pal.shell : pal.shell * 0.86f, 0, 0.55f, 0, PatShell, cut: cut);
                    }
                    break;
                }
                case ShellDesign.Spiral:
                {
                    // a coiled snail shell riding on the back
                    float R = br * (1.15f + 0.5f * rs);
                    var cen = V(-bl * 0.12f, by + br * 0.75f + R * 0.55f, 0);
                    for (int i = 0; i < 12; i++)
                    {
                        // whorls shrinking inward: each a ball, banded light and dark, blended only a little
                        float th = 0.4f + i * 0.62f, rho = R * 0.78f * math.pow(0.84f, i), rad = R * 0.5f * math.pow(0.86f, i);
                        B.Ell(cen + V(math.cos(th) * rho, math.sin(th) * rho, rad * 0.15f), V(rad, rad, rad * 1.05f), i % 2 == 1 ? Mix(pal.shell, pal.accent, 0.4f) : pal.shell,
                              0.015f * S, 0.6f, 0, PatShell);
                    }
                    c.topY = cen.y + R * 0.9f;
                    break;
                }
                case ShellDesign.Plated:
                {
                    // a tortoise's dome studded with raised scutes, with a rim
                    B.Ell(shC, radii, pal.shell, 0, 0.55f, 0, PatShell, cut: cut);
                    var scute = pal.shell * 0.82f;
                    foreach (var d in new[] { V(0, 1, 0), V(0.55f, 0.85f, 0), V(-0.55f, 0.85f, 0), V(0.35f, 0.7f, 0.65f), V(0.35f, 0.7f, -0.65f), V(-0.35f, 0.7f, 0.65f), V(-0.35f, 0.7f, -0.65f) })
                    {
                        var dn = math.normalize(d);
                        var p = shC + dn * radii * 0.96f;
                        B.Ell(p, V(radii.x * 0.2f, radii.y * 0.12f, radii.z * 0.24f), scute, 0.015f * S, 0.5f, 0, PatShell);
                    }
                    B.Ell(shC + V(0, -br * 0.18f, 0), V(bl * 1.07f, br * 0.12f, br * 1.24f), pal.shell * 0.6f, 0.02f * S, 0.4f, 0, PatNone);
                    c.topY += radii.y * 0.08f;
                    break;
                }
                default:   // Dome: the original
                    B.Ell(shC, radii, pal.shell, 0, 0.55f, 0, PatShell, cut: cut);
                    if (rs > 0.6f)
                        B.Ell(shC + V(0, -br * 0.18f, 0), V(bl * 1.07f, br * 0.12f, br * 1.24f), pal.shell * 0.6f, 0.02f * S, 0.4f, 0, PatNone);
                    break;
            }
        }

        // ------------------------------------------------------------ the dorsal row
        /// <summary>The outgrowths down the back, one continuous generator (CreatureForm's row_* genes; the spikes
        /// gene only sets how big they are): how many (row_count), how much of the back (row_span), where the tallest
        /// stands (row_peak), spine to plate (row_flat), skin webbed between them (row_web: a sail at full), and the
        /// way they lean (row_curl). A full count of thin spines spreads onto the flanks: quills. Every in-between
        /// exists, so a lineage's back morphs as its genes drift, where the old menu flipped from one design to the next.</summary>
        static void Spikes(Ctx c, float spikes)
        {
            if (spikes <= 0.05f) return;
            var B = c.B; var pal = c.pal; var F = c.f; float S = c.S, bl = c.bl, br = c.br, by = c.by, topY = c.topY;
            // never too small to read (a third of the trunk's depth at least), grown in from nothing with the gene
            float sl = math.max(1.4f * (0.15f + 0.13f * spikes) * math.pow(S, 0.8f), 0.7f * br) * Ramp(spikes);
            float Yb(float x, float u, float drop) => c.shellOn ? topY * (1 - 0.15f * (2 * u - 1) * (2 * u - 1)) - drop : BackTop(c, x) - drop;
            float cnt = 0.5f + 0.5f * F.rowCount, span = 0.5f + 0.5f * F.rowSpan, flat = F.rowFlat, web = F.rowWeb;
            int n = 4 + (int)math.round(10f * cnt);
            // the row's reach: from a crest over the withers (short) to the whole back, nape to tail root (long)
            float x0 = -bl * (0.2f + 0.75f * span), x1 = bl * (0.35f + 0.3f * span);
            float peakU = 0.5f - 0.35f * F.rowPeak;                    // (x0 is the back end: a high peak is near the shoulders)
            float hmax = sl * (1.1f + 0.9f * web) * (1.15f - 0.3f * cnt);
            // never lost against the body: plates at least half the trunk's depth, spines and a short crest 0.4 of it
            // (measured on the trunk as drawn mid-back, its knots and bulges included; plus what is sunk into the back)
            { var yr = SpineAt(c, 0.5f * (x0 + x1)); var sc = SecAt(c, 0.5f * (x0 + x1));
              hmax = math.max(hmax, ((1.2f - 0.3f * flat) * yr.y * sc.x + 0.16f * br) * Ramp(spikes) * (1.25f - 0.25f * span)); }
            // plates are flat blades in one row, a gap of at least 0.6 of a plate's width between them (packed tight
            // they read as a heap of pebbles)
            if (flat > 0.4f)
            {
                { var yr2 = SpineAt(c, 0.5f * (x0 + x1)); var sc2 = SecAt(c, 0.5f * (x0 + x1)); hmax = math.min(hmax, 1.3f * yr2.y * sc2.x + 0.16f * br); }   // ~half the trunk's depth
                float pwAvg = 2f * 0.75f * hmax * (0.05f + 0.18f * flat);
                n = math.max(3, math.min(n, 1 + (int)((x1 - x0) / (1.6f * pwAvg))));
            }
            float lean = -0.2f - 0.45f * F.rowCurl;                    // swept back, upright or raked forward
            var spineCol = Mix(pal.horn, Mix(c.main, pal.dark, 0.5f), web);
            var plateCol = Mix(Mix(c.main, pal.dark, 0.45f), pal.horn, 0.25f);   // bony (shell-green, they read as leaves)
            var elCol = Mix(spineCol, plateCol, flat);
            var skinA = Mix(c.main, pal.membrane, 0.55f); var skinB = Mix(c.main, pal.dark, 0.6f);
            float stagger = math.smoothstep(0.4f, 0.9f, flat) * (1f - web);   // plates stand in two staggered rows
            float3 pb = 0, pt = 0;
            for (int i = 0; i < n; i++)
            {
                float u = i / (float)(n - 1), x = math.lerp(x0, x1, u);
                // tallest at the peak, falling to both ends (more sharply for a short crest)
                float d = (u - peakU) / (u < peakU ? math.max(0.05f, peakU) : math.max(0.05f, 1f - peakU));
                float h = hmax * (0.2f + 0.8f * math.exp(-2.2f * (1f - 0.65f * math.saturate(flat)) * d * d));   // (plates: a more even row)
                int side = stagger > 0.05f ? (i % 2 == 0 ? 1 : -1) : 0;
                var b0 = V(x, Yb(x, u, (0.16f - 0.1f * flat) * br), side * br * 0.1f * stagger);   // (plates sit on the back: half sunk, they read as lumps)
                var dir = math.normalize(V(lean, 1f, side * 0.28f * stagger));
                // a curled row bends over at the tips
                var mid = b0 + dir * h * 0.55f;
                var t0 = mid + Pitch(dir, -0.6f * F.rowCurl) * h * 0.45f;
                float wid = h * (0.05f + 0.25f * flat);
                if (flat > 0.15f)
                {
                    // one blade, taller than wide (half as wide as tall at most), tapering to a point
                    float pw = h * (0.05f + 0.18f * flat);
                    var ax = t0 - b0;
                    Blade(B, b0, ax, V(0, 0, 1), math.length(ax) * 0.85f, pw, math.min(0.018f * S, 0.2f * pw), elCol, 0.004f * S, 0.5f);
                    B.Cone(b0 + ax * 0.6f, t0 + ax * 0.1f, pw * 0.45f, 0.004f * S, elCol, 0.004f * S, 0.5f, 0, PatNone);   // the point
                }
                else
                {
                    // (never a twig: at least ~0.06 of the trunk's depth at the root, or it is lost at play distance)
                    float r0 = math.max((0.03f + 0.02f * (1f - cnt)) * S, (0.13f - 0.04f * cnt) * br) * math.sqrt(math.max(0.3f, h / hmax));
                    B.Cone(b0, mid, r0, r0 * 0.6f, elCol, 0.01f * S, 0.55f, 0, PatNone);
                    B.Cone(mid, t0, r0 * 0.6f, 0.004f * S, elCol, 0.005f * S, 0.6f, 0, PatNone);
                }
                if (i > 0 && web > 0.12f)
                {   // skin webbed between this element and the last, up to web of their height (scalloped)
                    var root = 0.5f * (pb + b0); var up = 0.5f * (pt + t0) - root;
                    Blade(B, root, up, V(0, 0, 1), math.length(up) * (0.25f + 0.72f * web), math.length(b0 - pb) * 0.6f, 0.012f * S,
                          i % 2 == 0 ? skinA : skinB, 0.006f * S, 0.4f, PatMem);
                }
                if (i % 2 == 0 || flat > 0.4f || web > 0.3f) TipBead(c, t0, math.max(0.03f * S, 0.12f * hmax));   // (a webbed sail: a bead on every ray, a glowing rim)
                pb = b0; pt = t0;
            }
            // a full count of thin spines spreads down the flanks: a coat of quills
            float quill = math.smoothstep(0.65f, 0.95f, cnt) * (1f - flat) * (1f - web);
            if (quill > 0.05f)
            {
                int nq = (int)(24 * quill);
                float ql = hmax * 0.8f;
                for (int i = 0; i < nq; i++)
                {
                    float u = (i + 0.5f) / nq, x = math.lerp(x0, x1, u);
                    float a = (((i * 0.618f) % 1f) < 0.5f ? -1f : 1f) * (0.5f + 0.7f * ((i * 0.37f) % 1f));   // down either flank
                    var yr = SpineAt(c, x); var sc = SecAt(c, x);
                    var b0 = c.shellOn ? V(x, by + (topY - by) * 0.95f * math.cos(a), br * 0.85f * math.sin(a))
                                       : V(x, yr.x + yr.y * sc.x * 0.95f * math.cos(a), yr.y * sc.y * 0.9f * math.sin(a));
                    var dq = math.normalize(V(lean - 0.5f, math.cos(a) * 0.8f, math.sin(a) * 0.8f));
                    B.Cone(b0, b0 + dq * ql * (0.8f + 0.3f * ((i * 0.37f) % 1f)), math.max(0.024f * S, 0.07f * br), 0.003f * S, i % 3 == 0 ? pal.dark : pal.horn, 0, 0.55f, 0, PatNone);
                }
            }
        }

        // ------------------------------------------------------------ leaves
        static void Leaves(Ctx c, float leaf)
        {
            if (leaf <= 0.05f) return;
            var B = c.B; var pal = c.pal; float S = c.S, bl = c.bl, br = c.br;
            int nl = (int)(2 + 2.5f * leaf);
            if (c.d.leaves == LeafDesign.Pad) nl = math.max(2, nl - 2);
            float ll = (0.22f + 0.12f * leaf) * math.pow(S, 0.8f) * Ramp(leaf);
            for (int i = 0; i < nl; i++)
            {
                float ang = (i / (float)nl) * 2 * Pi + c.Uniform(-0.3f, 0.3f);
                var col = i % 2 == 1 ? pal.leaf : pal.leaf2;
                var outv = math.normalize(V(math.cos(ang) * 0.55f, c.d.leaves == LeafDesign.Pad ? 0.45f : 0.85f, math.sin(ang) * 0.75f));
                var root = V(-bl * 0.1f + math.cos(ang) * bl * 0.25f, c.topY - 0.04f * S, math.sin(ang) * br * 0.3f);
                Orient(outv, V(0, 1, 0), out var f, out var u, out var s);
                // each leaf is its own group: they spread to the sun when the animal stands still
                B.Begin("leaf", root, math.sin(ang) >= 0 ? 1f : -1f, ang, ll);
                switch (c.d.leaves)
                {
                    case LeafDesign.Frond:
                    {
                        // a fern frond: a long rachis with paired leaflets shrinking to the tip
                        float L = ll * 1.6f;
                        B.Cone(root, root + outv * L, 0.018f * S, 0.005f * S, pal.leaf * 0.7f, 0.01f * S, 0.3f, 0, PatNone);
                        for (int k = 1; k <= 5; k++)
                        {
                            float t = k / 6f;
                            var p = root + outv * L * t;
                            foreach (int sd in Sides)
                                Blade(B, p, s * sd + outv * 0.45f, u, ll * 0.36f * (1f - 0.55f * t), ll * 0.08f, 0.012f * S, col, 0, 0.45f, CreatureShape.PatLeaf);
                        }
                        break;
                    }
                    case LeafDesign.Pad:
                    {
                        // round lily-pad leaves held out flat on short stems
                        var ce = root + outv * ll * 0.9f;
                        B.Cone(root, ce, 0.02f * S, 0.014f * S, pal.leaf * 0.7f, 0.02f * S, 0.3f, 0, PatNone);
                        B.Ell(ce + V(0, 0.01f * S, 0), V(ll * 0.8f, 0.02f * S, ll * 0.8f), col, 0.01f * S, 0.55f, 0, CreatureShape.PatLeaf);
                        break;
                    }
                    default:   // Oval: the original
                    {
                        var ce = root + outv * ll;
                        B.Ell(ce, V(ll, ll * 0.38f, 0.018f * S), col, 0, 0.45f, 0, CreatureShape.PatLeaf, axes: new float3x3(f, s, u));
                        B.Cone(root, ce - outv * ll * 0.6f, 0.02f * S, 0.012f * S, pal.leaf * 0.7f, 0.02f * S, 0.3f, 0, PatNone);
                        break;
                    }
                }
                B.End();
            }
        }

        // ------------------------------------------------------------ gas sac
        static void Sac(Ctx c, float gas)
        {
            if (gas <= 0.05f) return;
            var B = c.B; var pal = c.pal; float S = c.S;
            float gr = 0.3f * S * math.pow(gas, 0.6f) * Ramp(gas);
            var bse = V(-c.bl * 0.15f, c.topY - 0.02f * S, 0);
            var ce = bse + V(-gr * 0.15f, gr * 0.95f, 0);
            var sac = Pal(pal.membrane * 0.5f + V(0.95f, 0.75f, 0.8f) * 0.5f);
            B.Begin("sac", bse, length: gr);     // pulses as it breathes
            switch (c.d.sac)
            {
                case SacDesign.Cluster:
                {
                    // a bunch of smaller bladders, like grapes
                    var offs = new[] { V(0, 0.15f, 0), V(-0.75f, -0.15f, 0.35f), V(0.6f, -0.2f, -0.4f), V(-0.2f, -0.3f, -0.75f) };
                    var sizes = new[] { 0.72f, 0.58f, 0.52f, 0.45f };
                    for (int i = 0; i < offs.Length; i++)
                    {
                        var p = ce + offs[i] * gr * 0.85f;
                        B.Cone(bse, p, 0.035f * S, 0.03f * S, c.main, 0.03f * S);
                        B.Ell(p, gr * sizes[i], i % 2 == 0 ? sac : sac * 0.9f, 0.03f * S, 0.95f, 0.15f, PatMem);
                    }
                    break;
                }
                case SacDesign.Bell:
                {
                    // a jellyfish bell with a frilled rim and trailing streamers
                    B.Cone(bse, ce, 0.05f * S, 0.04f * S, c.main, 0.04f * S);
                    B.Ell(ce, V(gr * 1.15f, gr * 0.85f, gr * 1.15f), sac, 0.03f * S, 0.95f, 0.15f, PatMem, cut: ce.y - gr * 0.25f);
                    B.Ell(ce + V(0, -gr * 0.25f, 0), V(gr * 1.2f, gr * 0.1f, gr * 1.2f), sac * 0.85f, 0.02f * S, 0.8f, 0.1f, PatMem);
                    for (int q = 0; q < 6; q++)
                    {
                        float a = q * 2 * Pi / 6 + 0.3f;
                        var p0 = ce + V(math.cos(a) * gr * 0.95f, -gr * 0.3f, math.sin(a) * gr * 0.95f);
                        var pts = new List<float3>();
                        foreach (float u in Linspace(0, 1, 4)) pts.Add(p0 + V(math.cos(a) * gr * 0.25f * u + 0.03f * S * math.sin(u * 6 + q), -gr * 0.55f * u, math.sin(a) * gr * 0.25f * u));
                        B.Chain(pts, 0.022f * S, 0.006f * S, sac * 0.8f, 0, 0.01f * S, 0.6f, PatMem);
                    }
                    break;
                }
                default:   // Balloon: the original
                    B.Cone(bse, ce, 0.05f * S, 0.04f * S, c.main, 0.04f * S);
                    B.Ell(ce, V(gr * 1.1f, gr * 0.9f, gr), sac, 0.03f * S, 0.95f, 0.15f, PatMem);
                    break;
            }
            B.End();
        }

        // ------------------------------------------------------------ glow
        /// <summary>The lineage's accent glow colour: a cold cyan-white or a warm gold (its taste), tinted by the accent.</summary>
        static float3 TipGlowCol(Ctx c) =>
            Pal(c.pal.accent * 0.35f + (CreatureLayout.Taste(c.seed, 24) > 0f ? V(0.25f, 0.95f, 1f) : V(1f, 0.85f, 0.35f)) * 0.65f);

        /// <summary>A glowing bead (the lineage's accents: feeler, frill and spine tips), when it has them.</summary>
        static void TipBead(Ctx c, float3 p, float r)
        {
            if (c.tipGlow < 0.05f) return;
            r = math.max(r, 0.2f * c.hr);                                  // readable at play distance (a few pixels was lost)
            c.B.Ell(p, r * (0.6f + 0.4f * c.tipGlow), TipGlowCol(c), 0.004f * c.S, 0.8f, 3f * c.tipGlow, PatNone);
            { float rb = r * (0.6f + 0.4f * c.tipGlow); c.B.Ell(p - V(0, 0.45f * rb, 0), rb * 1.12f, c.pal.dark, 0f, 0.3f, 0, PatNone); }   // a thin dark cup under it: the bead reads by contrast in daylight (bigger cups read as black ticks)
        }

        /// <summary>The accents' flank spots: a short row of small glowing dots low on each flank (the concepts' bioluminescent
        /// freckles), on lineages with the taste and no glow gene of their own.</summary>
        static void FlankSpots(Ctx c)
        {
            if (c.tipGlow < 0.3f || c.legless) return;
            float bl = c.bl; int n = 6 + (int)(6.99f * (CreatureLayout.Taste(c.seed, 25) + 0.5f));
            float rowY = 0.05f + 0.25f * (CreatureLayout.Taste(c.seed, 26) + 0.5f);   // how high on the flank
            foreach (int side in Sides)
                for (int i = 0; i < n; i++)
                {
                    float u = (i + 0.5f) / n, x = bl * (-0.6f + 1.1f * u);
                    var yr = SpineAt(c, x); var sc = SecAt(c, x);
                    float rh = yr.y * sc.x, rw = yr.y * sc.y, a = rowY + 0.08f * math.sin(6.3f * u);
                    float rr = (0.15f + 0.05f * (i % 2)) * c.br * (0.7f + 0.3f * c.tipGlow);
                    c.B.Ell(V(x, yr.x + rh * a, side * rw * 0.97f * math.sqrt(1f - a * a)), V(rr, rr, rr * 0.5f), TipGlowCol(c), 0.004f * c.S, 0.8f, 3f * c.tipGlow, PatNone);
                }
        }

        static void Glow(Ctx c, float glow)
        {
            if (glow <= 0.05f) { FlankSpots(c); return; }
            var B = c.B; var pal = c.pal; float S = c.S, bl = c.bl, br = c.br, by = c.by;
            var gc = Pal(pal.accent * 0.4f + V(0.2f, 0.9f, 1.0f) * 0.6f);
            float gr = (0.03f + 0.012f * glow) * S * (0.5f + 0.5f * Ramp(glow));
            int ng = (int)(1 + 2.5f * glow) + 1;
            switch (c.d.glow)
            {
                case GlowDesign.Stripes:
                    // glowing dashes running in lines down each flank
                    foreach (int side in Sides)
                        foreach (float row in new[] { 0.05f, -0.35f })
                            for (int i = 0; i < ng + 2; i++)
                            {
                                float u = (i + 0.5f) / (ng + 2), x = -bl * 0.85f + bl * 1.7f * u;
                                float yy = by + br * row + br * 0.12f * math.sin(Pi * u);
                                float zz = side * br * (0.86f + 0.1f * math.sin(Pi * u) - 0.1f * math.abs(row)) * (1 + 0.2f * c.fat);
                                B.Ell(V(x, yy, zz), V(gr * 2.2f, gr * 0.55f, gr * 0.6f), gc, 0, 0.9f, 0.9f + 0.25f * glow, PatNone);
                            }
                    break;
                case GlowDesign.Lure:
                {
                    // an angler's lure: a rod arching from the brow over the snout, a glowing bait at the end
                    float L = (0.35f + 0.2f * glow) * math.pow(S, 0.8f) * Ramp(glow);
                    var bse = c.head + V(c.hr * 0.15f, c.hr * 0.85f, 0);
                    var pts = new List<float3>();
                    foreach (float u in Linspace(0, 1, 7)) pts.Add(bse + V(L * 0.9f * u, L * (0.75f * u - 0.65f * u * u), 0));
                    B.Begin("antenna", bse, 1f, 0.4f, L);       // it twitches like an antenna
                    B.Chain(pts, 0.025f * S, 0.01f * S, pal.dark, 0, 0.015f * S, 0.4f, PatNone);
                    var bait = pts[pts.Count - 1] + V(0, -0.04f * S, 0);
                    B.Ell(bait, gr * 2.2f, gc, 0.01f * S, 0.9f, 1.4f + 0.3f * glow, PatNone);
                    B.Cone(bait + V(-gr, -gr, 0), bait + V(-gr * 2.5f, -gr * 3f, 0), gr * 0.6f, 0.004f * S, gc, 0, 0.6f, 0.8f, PatNone);
                    B.End();
                    ng = 2;                                       // and only a few spots along the flanks
                    goto default;
                }
                default:   // Spots: the original row of glowing spots
                    foreach (int side in Sides)
                        for (int i = 0; i < ng; i++)
                        {
                            float u = (i + 0.5f) / ng;
                            float x = -bl * 0.85f + bl * 1.7f * u;
                            float yy = by - br * 0.05f + br * 0.15f * math.sin(Pi * u);
                            float zz = side * br * (0.82f + 0.1f * math.sin(Pi * u)) * (1 + 0.2f * c.fat);
                            B.Ell(V(x, yy, zz), gr, gc, 0, 0.9f, 0.9f + 0.25f * glow, PatNone);
                        }
                    break;
            }
            if (glow > 1.2f && c.d.glow != GlowDesign.Lure && c.tailGid > 0)
            {
                B.Use(c.tailGid);
                B.Ell(c.tailTip, gr * 2.2f, gc, 0.03f * S, 0.9f, 1.2f, PatNone);
                B.End();
            }
        }

        // ------------------------------------------------------------ ears
        /// <summary>Ears: one blade shape from the form genes: narrow and spiky to a broad round fan (horn_flat), held
        /// upright to swept out sideways or drooping (horn_curl), with a dark tuft growing at the tip (horn_branch),
        /// thin skin you can see the light through as frill_web grows.</summary>
        static void Ears(Ctx c, float ears)
        {
            if (ears <= 0.05f) return;
            var B = c.B; var pal = c.pal; var F = c.f; float S = c.S, hr = c.hr;
            float el = (0.2f + 0.25f * ears) * math.pow(S, 0.8f) * Ramp(ears);
            float wide = F.hornFlat, tuft = math.smoothstep(0.4f, 0.9f, F.hornBranch), mem = math.smoothstep(0.3f, 0.9f, F.frillWeb);
            float len = el * (1.35f - 0.55f * wide), wid = math.max(el * (0.25f + 0.5f * wide), 0.4f * len * (0.5f + 0.5f * wide));
            float spread = 0.3f + 0.9f * (0.5f + 0.5f * F.hornCurl);     // upright .. out to the side (and down past it)
            var inner = Pal(Mix(pal.lip, pal.membrane, 0.5f));
            var skin = Mix(Mix(c.main, pal.dark, 0.2f), pal.membrane, 0.7f * mem);
            foreach (int side in Sides)
            {
                var bse = c.head + V(-hr * 0.25f, hr * 0.55f, side * hr * 0.7f);
                var outv = math.normalize(V(-0.25f - 0.15f * wide, math.cos(spread), side * math.sin(spread)));
                var nrm = V(1, 0, side * (0.2f + 0.25f * (1f - wide)));
                nrm -= outv * math.dot(nrm, outv); nrm = math.normalize(nrm);
                var sd = math.cross(nrm, outv);
                var ax = new float3x3(outv, sd, nrm);
                B.Begin("ear", bse, side, side > 0 ? 0f : 2.3f, el);
                B.Cone(bse, bse + outv * el * 0.3f, 0.06f * S, 0.04f * S, c.main, 0.04f * S, 0.35f);
                var ce = bse + outv * len * (0.55f + 0.2f * (1f - wide));
                B.Ell(ce, V(len * 0.8f, wid, 0.03f * S), skin, 0.03f * S, 0.35f + 0.1f * mem, 0, mem > 0.5f ? PatMem : CreatureShape.PatSkin, axes: ax);
                B.Ell(ce + nrm * 0.014f * S, V(len * 0.65f, wid * 0.7f, 0.016f * S), inner, 0.01f * S, 0.3f, 0, PatNone, axes: ax);
                if (tuft > 0.03f)
                {
                    var tip = ce + outv * len * 0.7f;
                    B.Cone(tip, tip + outv * el * 0.5f * tuft + sd * el * 0.05f, 0.03f * S, 0.004f * S, pal.dark, 0.01f * S, 0.3f, 0, PatNone);
                }
                B.End();
            }
        }

        // ------------------------------------------------------------ frill
        /// <summary>The frill: a ring of spokes fanned out behind the head, its count from row_count (so a spiny back
        /// has a spiny frill); frill_web fills the gaps: bare warning-tipped spines at 0, membrane petals in between,
        /// a solid bony shield with eye-spots at full.</summary>
        static void Frill(Ctx c, float frill)
        {
            if (frill <= 0.05f) return;
            var B = c.B; var pal = c.pal; var F = c.f; float S = c.S;
            // never smaller than most of the skull's length (smaller, it was lost behind the head)
            float fr = math.max((0.25f + 0.35f * frill) * math.pow(S, 0.8f), 1.6f * c.headR.x) * Ramp(frill);
            var neck = (c.spine[c.spine.Length - 1].xyz + c.head) * 0.5f;
            var frc = Pal(pal.fin * 0.6f + pal.accent * 0.4f);
            float web = 0.5f + 0.5f * F.frillWeb, shield = math.smoothstep(0.65f, 0.95f, web);
            int ns = 7 + (int)math.round(6f * (0.5f + 0.5f * F.rowCount));
            float bare = 1f - math.smoothstep(0.15f, 0.5f, web);
            ns = (int)math.round(math.lerp(ns, 5f, bare));                 // (bare: a few solid spines, not a fringe of strands)
            float arc = math.lerp(240f, 170f, web);                      // a ruff wraps the neck, a shield stands behind it
            float reach = fr * (1.15f - 0.25f * shield);
            // the disc leans back ~35 degrees (stood straight across the neck, it was a dinner plate seen edge-on)
            const float tilt = 0.6f;
            var nrm = V(math.cos(tilt), math.sin(tilt), 0); var up = V(-math.sin(tilt), math.cos(tilt), 0); var zz = V(0, 0, 1);
            float3 Dir(float a) => math.normalize(up * math.cos(a) + zz * math.sin(a) - nrm * 0.15f);
            B.Begin("frill", neck, length: fr);
            if (shield > 0.02f)
            {
                var ce = neck + up * fr * 0.4f * shield;
                B.Ell(ce, V(0.04f * S, fr * 0.85f * shield, fr * shield), Mix(pal.shell, c.main, 0.4f), 0.04f * S, 0.5f, 0, PatShell,
                      axes: new float3x3(nrm, up, zz));
                foreach (int side in Sides) B.Paint(ce + up * fr * 0.2f + zz * side * fr * 0.45f + nrm * 0.03f * S, V(0.06f * S, fr * 0.16f * shield, fr * 0.16f * shield), pal.accent);
            }
            // it grows out of the skull: a collar of skin behind the head that the spokes rise from (a ring of sticks on
            // their own read as strands around the head)
            B.Ell(neck + up * fr * 0.15f, V(0.08f * S + 0.12f * fr, fr * 0.45f, fr * 0.55f), Mix(c.main, pal.fin, 0.25f), 0.06f * S, 0.4f, 0,
                  CreatureShape.PatSkin, axes: new float3x3(nrm, up, zz));
            var spokeCol = Pal(Mix(Mix(pal.dark, pal.warn, 0.4f), pal.horn, shield));
            for (int q = 0; q < ns; q++)
            {
                float a = math.radians(-0.5f * arc + arc * q / (ns - 1));
                var d = Dir(a);
                var b0 = neck + d * fr * 0.8f * shield;
                var tip = neck + d * (reach + fr * 0.3f * shield);
                // a ridged spoke: thick at its root (bare spines were hairlines)
                B.Cone(neck + d * fr * 0.35f, tip, (0.04f * S + 0.07f * fr) * (1f + 1.2f * bare), 0.008f * S, spokeCol, 0.01f * S, 0.45f, 0, PatNone);
                if (web < 0.5f) B.Ell(tip, 0.03f * S * (1f - 2f * web) + 0.006f * S, pal.warn, 0.005f * S, 0.6f, 0, PatNone);
                TipBead(c, tip, 0.035f * S + 0.05f * fr);
                if (q < ns - 1 && web > 0.1f && shield < 0.95f)
                {   // membrane between this spoke and the next: a fan, wider toward the rim
                    var d2 = Dir(math.radians(-0.5f * arc + arc * (q + 0.5f) / (ns - 1)));
                    var tang = math.normalize(math.cross(nrm, d2));
                    float gap = math.radians(arc / (ns - 1)) * reach;
                    B.Ell(neck + d2 * reach * 0.62f, V(reach * 0.45f, gap * (0.3f + 0.45f * web), 0.014f * S), frc, 0.02f * S, 0.5f, 0, PatMem,
                          axes: new float3x3(d2, tang, math.cross(d2, tang)));
                }
            }
            B.End();
        }
    }
}
