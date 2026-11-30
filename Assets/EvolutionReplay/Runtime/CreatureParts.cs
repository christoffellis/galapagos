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
            var hip = c.pose != null ? c.pose.Point(rest) : rest;   // the hip where the posture put it
            float x = hip.x;
            float L = c.lh * (0.35f + 0.65f * amt);        // a pair still growing in is short and thin
            float lift = (c.lh - L) * 0.8f;                 // ...and its feet don't reach the ground yet
            // a hip the posture raised lets its leg hang (it swings, LegFK, instead of stepping); a lowered one crouches
            float drop = hip.y - rest.y;
            bool dangle = false;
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
            int thigh = B.Begin("leg", hip, side, phase: Pi * ((idx + (side > 0 ? 1 : 0)) % 2), length: math.max(L, 0.1f));
            // every design is split at the knee into a thigh (turns at the hip) and a shin (turns at the knee), so
            // the near bodies can bend their legs with IK (EvoCreatures): Shin(knee, foot) starts the lower part
            float th = (0.085f + 0.02f * c.size) * math.pow(S, 0.5f) * (0.5f + 0.5f * amt);
            if (c.chainLegTh != null && idx < c.chainLegTh.Length) th *= c.chainLegTh[idx];
            var nail = pal.dark * 0.6f + pal.horn * 0.4f;
            switch (c.d.legs)
            {
                case LegDesign.Hoof:
                {
                    // a grazer's leg: muscled thigh, slim cannon bone, a dark hoof (always upright)
                    float z = side * (br * 0.74f + 0.06f * L);
                    var knee = V(x + 0.06f * L, hip.y - L * 0.45f, z);
                    var ankle = V(x - 0.07f * L, 0.24f * L + lift + 0.05f * S, z);
                    var hoofTop = V(x - 0.01f * L, th * 1.1f + 0.03f * S + lift, z);
                    var hoofBot = V(x + th * 0.15f, 0.03f * S + lift, z);
                    B.Cone(hip, knee, th * 1.6f, th * 0.72f, main, 0.08f * S);
                    Shin(B, thigh, idx, knee, hoofBot);
                    B.Cone(knee, ankle, th * 0.62f, th * 0.45f, main, 0.03f * S);
                    B.Ell(ankle, th * 0.55f, main, 0.03f * S, 0.3f);                       // fetlock
                    B.Cone(ankle, hoofTop, th * 0.48f, th * 0.5f, main, 0.02f * S);
                    B.Cone(hoofTop, hoofBot, th * 0.62f, th * 0.82f, pal.dark * 0.8f + pal.horn * 0.2f, 0.01f * S, 0.55f, 0, PatNone);
                    break;
                }
                case LegDesign.Talon:
                {
                    // a hunter's bird-like leg: heavy thigh, backward ankle, scaly shank, long hooked toes
                    float z = side * (br * 0.74f + 0.06f * L + 0.3f * L * sprawl);
                    var knee = V(x + 0.18f * L, hip.y - L * 0.36f, z);
                    var ankle = V(x - 0.15f * L, 0.3f * L + lift + 0.05f * S, z);
                    var foot = V(x - 0.03f * L, 0.06f * S + lift, z);
                    var scale = pal.shell * 0.5f + pal.horn * 0.5f;
                    B.Cone(hip, knee, th * 1.7f, th * 0.9f, main, 0.08f * S);
                    Shin(B, thigh, idx, knee, foot);
                    B.Cone(knee, ankle, th * 0.62f, th * 0.42f, scale, 0.03f * S, 0.45f, 0, PatNone);
                    B.Cone(ankle, foot, th * 0.42f, th * 0.36f, scale, 0.02f * S, 0.45f, 0, PatNone);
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
                    float z = side * (br * 0.78f + 0.04f * L + 0.4f * L * sprawl);
                    var foot = V(x + 0.02f * L, 0.06f * S + lift, z);
                    var top = foot + V(0, th * 0.9f, 0);
                    var knee = hip + (top - hip) * 0.5f + V(0.03f * L, 0, 0);    // a slight forward knee so it bends the right way
                    B.Cone(hip, knee, th * 2.0f, th * 1.9f, main, 0.08f * S);
                    Shin(B, thigh, idx, knee, foot);
                    B.Cone(knee, top, th * 1.85f, th * 1.75f, main, 0.04f * S);
                    B.Ell(foot + V(0, th * 0.45f, 0), V(th * 1.95f, th * 0.6f, th * 1.95f), main * 0.92f, 0.04f * S, 0.3f);
                    foreach (int q in new[] { -1, 0, 1 })
                        B.Ell(foot + V(th * 1.7f, th * 0.42f, q * th * 0.85f), V(th * 0.38f, th * 0.32f, th * 0.32f), pal.horn, 0.01f * S, 0.6f, 0, PatNone);
                    break;
                }
                case LegDesign.Jointed:
                {
                    // an arthropod leg: knee raised high, knobbly joints, a bristle, tapering to a point
                    th *= 0.7f;
                    var knee = hip + V(0, L * 0.4f, side * L * 0.55f);
                    var foot = V(x + (x0 / c.bl) * L * 0.25f, 0.03f * S + lift, side * (br * 0.65f + L * 1.05f));
                    var mid = knee + (foot - knee) * 0.55f + V(0, L * 0.05f, side * L * 0.06f);
                    var joint = pal.dark * 0.5f + main * 0.5f;
                    B.Cone(hip, knee, th * 1.25f, th * 0.85f, main, 0.04f * S);
                    Shin(B, thigh, idx, knee, foot);
                    B.Ell(knee, th * 1.0f, joint, 0.01f * S, 0.45f, 0, PatNone);
                    B.Cone(knee, mid, th * 0.85f, th * 0.6f, main, 0.01f * S);
                    B.Ell(mid, th * 0.68f, joint, 0.01f * S, 0.45f, 0, PatNone);
                    B.Cone(mid, foot, th * 0.55f, th * 0.1f, pal.dark * 0.7f + main * 0.3f, 0.01f * S, 0.5f, 0, PatNone);
                    var b0 = knee + (mid - knee) * 0.5f;
                    B.Cone(b0, b0 + V(-th * 0.4f, th * 1.4f, side * th * 0.5f), th * 0.2f, th * 0.02f, pal.dark, 0, 0.5f, 0, PatNone);
                    break;
                }
                default:   // Padded (the original) and Webbed share the stance
                {
                    var knee = V(x + 0.12f * L, hip.y - L * 0.5f * (1f - sprawl) + 0.05f * L * sprawl,
                                 side * (br * 0.72f + 0.08f * L + 0.6f * L * sprawl));
                    var foot = V(x - 0.04f * L + 0.1f * L * sprawl, 0.07f * S + lift, side * (br * 0.78f + 0.12f * L + 0.75f * L * sprawl));
                    B.Cone(hip, knee, th * 1.35f, th * 0.85f, main, 0.08f * S);
                    Shin(B, thigh, idx, knee, foot);
                    B.Cone(knee, foot, th * 0.85f, th * 0.6f, main, 0.03f * S);
                    B.Ell(foot + V(0.04f * S, 0, 0), V(th * 1.5f, th * 0.6f, th * 1.1f), main, 0.03f * S, 0.3f);
                    bool web = c.d.legs == LegDesign.Webbed;
                    foreach (int q in new[] { -1, 0, 1 })
                    {
                        float spread = web ? 0.8f : 0.55f, reach = web ? 1.7f : 1.3f;
                        var tpos = foot + V(th * reach, -th * 0.2f, q * th * spread);
                        B.Cone(foot + V(th * 0.6f, 0, q * th * 0.4f), tpos, th * 0.35f, th * (web ? 0.2f : 0.12f), nail, 0, 0.5f, 0, PatNone);
                    }
                    if (web)   // webbing stretched between the toes
                        B.Ell(foot + V(th * 1.25f, -th * 0.18f, 0), V(th * 0.95f, th * 0.1f, th * 1.15f), c.pal.fin, 0.015f * S, 0.45f, 0, PatMem);
                    break;
                }
            }
            if (c.legChains != null && idx < c.legChains.Count)
            {   // the chain's tip at the foot (ground grip is expected of a leg: only traction past 0.5 shows)
                var lg = c.legChains[idx].g;
                var tg = B.s.groups[thigh];
                var footP = (float3)tg.foot;
                var kneeP = (float3)tg.knee;
                var fd = math.normalizesafe(footP - kneeP, V(0, -1, 0));
                lg.tract = math.max(0.0, (lg.tract - 0.5) * 2.0);
                TipShape(c, footP, math.normalize(fd + V(0.6f, 0, 0)), th * 0.7f, lg, side);
            }
            B.End();
            if (dangle) B.s.groups[thigh].dangle = true;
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

        // ------------------------------------------------------------ horns
        static void Horns(Ctx c, float horns)
        {
            if (horns <= 0.05f) return;
            var B = c.B; var pal = c.pal; float S = c.S, hr = c.hr;
            float hl = (0.25f + 0.3f * horns) * math.pow(S, 0.8f) * Ramp(horns);
            float hw = (0.045f + 0.02f * horns) * S * (0.5f + 0.5f * Ramp(horns));
            var head = c.head;
            switch (c.d.horns)
            {
                case HornDesign.Ram:
                    // heavy ridged horns coiling back, down and forward round the ears
                    foreach (int side in Sides)
                    {
                        var bse = head + V(-hr * 0.05f, hr * 0.72f, side * hr * 0.5f);
                        float R0 = hl * 0.42f;
                        var cen = bse - V(0, R0, 0);
                        var pts = new List<float3>();
                        for (int i = 0; i <= 10; i++)
                        {
                            float t = i / 10f, th = Pi * 0.5f + 1.6f * Pi * t, r = R0 * (1f - 0.42f * t);
                            pts.Add(cen + V(math.cos(th) * r, math.sin(th) * r, side * (hl * 0.08f + hl * 0.4f * t)));
                        }
                        Ridged(B, pts, hw * 1.9f, hw * 0.4f, pal.horn * 0.85f + pal.shell * 0.15f, 0.015f * S, 0.5f, PatNone);
                    }
                    break;
                case HornDesign.Antler:
                    // branching antlers: a beam up and back with tines forward, forked at the top
                    var antler = pal.horn * 0.65f + pal.shell * 0.35f;
                    foreach (int side in Sides)
                    {
                        var bse = head + V(-hr * 0.15f, hr * 0.75f, side * hr * 0.4f);
                        var beam = new List<float3>();
                        for (int i = 0; i <= 5; i++)
                        {
                            float u = i / 5f;
                            beam.Add(bse + V(-hl * 0.45f * u + hl * 0.3f * u * u, hl * 1.15f * u, side * hl * 0.55f * u));
                        }
                        B.Ell(bse, V(hw * 1.5f, hw * 0.7f, hw * 1.5f), antler * 0.8f, 0.01f * S, 0.3f, 0, PatNone);   // burr
                        B.Chain(beam, hw * 1.15f, hw * 0.45f, antler, 0, 0.02f * S, 0.4f, PatNone);
                        foreach (var (at, dir, len) in new[] { (1, V(0.8f, 0.55f, 0.1f), 0.45f), (3, V(0.7f, 0.7f, 0.15f), 0.4f), (5, V(-0.35f, 0.6f, 0.6f), 0.3f), (5, V(0.55f, 0.75f, 0f), 0.32f) })
                        {
                            var p = beam[at];
                            var d = math.normalize(dir * V(1, 1, side));
                            B.Chain(new[] { p, p + d * hl * len * 0.55f + V(0, hl * 0.04f, 0), p + d * hl * len + V(0, hl * 0.1f, 0) },
                                    hw * 0.75f, hw * 0.22f, antler, 0, 0.015f * S, 0.4f, PatNone);
                        }
                    }
                    break;
                case HornDesign.Nose:
                {
                    // a great curved horn on the snout, a smaller one behind it, and brow nubs
                    var bse = c.snout + V(c.sl * 0.35f, c.snh * 0.75f, 0);
                    var pts = new List<float3>();
                    foreach (float u in Linspace(0, 1, 6)) pts.Add(bse + V(hl * (0.25f * u - 0.3f * u * u), hl * 1.05f * u, 0));
                    B.Chain(pts, hw * 2.3f, hw * 0.15f, pal.horn, 0.02f * S, 0.03f * S, 0.6f, PatNone);
                    var b2 = head + V(hr * 0.55f, hr * 0.72f, 0);
                    var p2 = new List<float3>();
                    foreach (float u in Linspace(0, 1, 4)) p2.Add(b2 + V(-hl * 0.15f * u * u, hl * 0.45f * u, 0));
                    B.Chain(p2, hw * 1.4f, hw * 0.15f, pal.horn, 0.02f * S, 0.02f * S, 0.6f, PatNone);
                    foreach (int side in Sides)
                    {
                        var nb = head + V(-hr * 0.05f, hr * 0.78f, side * hr * 0.5f);
                        B.Cone(nb, nb + V(-hl * 0.05f, hl * 0.16f, side * hl * 0.08f), hw * 0.9f, hw * 0.3f, pal.horn, 0.01f * S, 0.5f, 0, PatNone);
                    }
                    break;
                }
                case HornDesign.Lyre:
                    // tall ringed horns in an S, flaring out at the tips, tipped with the accent colour
                    foreach (int side in Sides)
                    {
                        var bse = head + V(-hr * 0.1f, hr * 0.78f, side * hr * 0.35f);
                        var pts = new List<float3>();
                        foreach (float u in Linspace(0, 1, 9))
                            pts.Add(bse + V(-hl * 0.25f * u + hl * 0.12f * math.sin(Pi * u), hl * 1.35f * u,
                                            side * hl * (0.38f * math.sin(Pi * u * 0.85f) + 0.25f * u * u * u)));
                        Ridged(B, pts, hw * 1.15f, hw * 0.35f, pal.horn, 0, 0.55f, PatNone, 0.8f);
                        B.Ell(pts[pts.Count - 1], hw * 0.6f, pal.accent, 0.01f * S, 0.7f, 0, PatNone);
                    }
                    break;
                default:   // Swept: the original back-swept pair, plus a nose horn on big horn genes
                    foreach (int side in Sides)
                    {
                        var bse = head + V(-hr * 0.1f, hr * 0.75f, side * hr * 0.45f);
                        var pts = new List<float3> { bse };
                        for (int i = 1; i < 6; i++)
                        {
                            float u = i / 5f;
                            pts.Add(bse + V(-hl * 0.7f * u * u, hl * (0.9f * u - 0.25f * u * u), side * hl * 0.35f * u));
                        }
                        B.Chain(pts, hw, hw * 0.12f, pal.horn, 0, 0.03f * S, 0.6f, PatNone);
                    }
                    if (horns > 1.4f)
                    {
                        var bse = c.snout + V(c.sl * 0.3f, hr * 0.3f, 0);
                        var pts = new List<float3>();
                        foreach (float u in Linspace(0, 1, 4)) pts.Add(bse + V(hl * 0.25f * u, hl * 0.55f * u + hl * 0.1f * u * u, 0));
                        B.Chain(pts, hw * 1.1f, hw * 0.12f, pal.horn, 0, 0.03f * S, 0.6f, PatNone);
                    }
                    break;
            }
        }

        // ------------------------------------------------------------ antennae
        static void Antennae(Ctx c, float ant, float glow)
        {
            if (ant <= 0.05f) return;
            var B = c.B; var pal = c.pal; float S = c.S, hr = c.hr;
            float al = (0.3f + 0.3f * ant) * math.pow(S, 0.7f) * Ramp(ant);
            foreach (int side in Sides)
            {
                var bse = c.head + V(hr * 0.35f, hr * 0.8f, side * hr * 0.25f);
                var pts = new List<float3>();
                B.Begin("antenna", bse, side, side > 0 ? 0f : 1.7f, al);
                switch (c.d.antennae)
                {
                    case AntennaDesign.Plume:
                    {
                        // feathery combs like a moth's: a curved rachis with a fringe of barbs on both sides
                        foreach (float u in Linspace(0, 1, 7)) pts.Add(bse + V(al * 0.45f * u - al * 0.2f * u * u, al * (0.85f * u - 0.1f * u * u), side * al * 0.4f * u));
                        B.Chain(pts, 0.02f * S, 0.01f * S, pal.dark, 0, 0.02f * S, 0.4f, PatNone);
                        for (int i = 1; i < pts.Count; i++)
                        {
                            var t = math.normalize(pts[i] - pts[i - 1]);
                            var sv = math.normalize(math.cross(t, V(0, 1, 0)) + V(0, 0.001f, 0));
                            float u = i / (float)(pts.Count - 1), bl_ = al * 0.2f * math.sin(Pi * (0.15f + 0.8f * u));
                            foreach (int s2 in Sides)
                                B.Cone(pts[i], pts[i] + (sv * s2 + t * 0.6f) * bl_, 0.012f * S, 0.003f * S, pal.membrane, 0, 0.3f, 0, PatNone);
                        }
                        break;
                    }
                    case AntennaDesign.Club:
                    {
                        // a string of beads swelling into a coloured club
                        foreach (float u in Linspace(0, 1, 7)) pts.Add(bse + V(al * 0.55f * u * u, al * (0.9f * u - 0.15f * u * u), side * al * 0.3f * u));
                        B.Chain(pts, 0.016f * S, 0.012f * S, pal.dark, 0, 0.01f * S, 0.4f, PatNone);
                        for (int i = 1; i < pts.Count - 1; i++) B.Ell(pts[i], (0.018f + 0.004f * i) * S, pal.dark, 0.008f * S, 0.4f, 0, PatNone);
                        var tip = pts[pts.Count - 1];
                        var tt = math.normalize(tip - pts[pts.Count - 2]);
                        Orient(tt, V(0, 1, 0), out var f, out var uu, out var ss);
                        B.Ell(tip, V(0.08f * S, 0.04f * S, 0.04f * S), pal.accent, 0.01f * S, 0.7f, glow > 0.3f ? 1.2f : 0f, PatNone, axes: new float3x3(f, ss, uu));
                        break;
                    }
                    case AntennaDesign.Whip:
                    {
                        // long thin whips sweeping back over the body
                        float L = al * 1.7f;
                        foreach (float u in Linspace(0, 1, 9)) pts.Add(bse + V(L * (0.3f * u - 0.95f * u * u), L * (0.7f * u - 0.3f * u * u), side * L * 0.28f * u));
                        B.Chain(pts, 0.018f * S, 0.005f * S, pal.dark, 0, 0.015f * S, 0.4f, PatNone);
                        break;
                    }
                    default:   // Bulb: the original, a glowing bulb on the tip
                        foreach (float u in Linspace(0, 1, 6)) pts.Add(bse + V(al * 0.6f * u * u, al * (0.9f * u - 0.15f * u * u), side * al * 0.35f * u));
                        B.Chain(pts, 0.022f * S, 0.012f * S, pal.dark, 0, 0.02f * S, 0.4f, PatNone);
                        B.Ell(pts[pts.Count - 1], 0.045f * S * (0.8f + 0.2f * ant), pal.glow, 0, 0.8f, 1.6f, PatNone);
                        break;
                }
                B.End();
            }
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

        // ------------------------------------------------------------ tail
        static void Tail(Ctx c, float tailG, float fins)
        {
            var B = c.B; var pal = c.pal; var main = c.main;
            float S = c.S, bl = c.bl; bool legless = c.legless;
            var t0 = c.spine[0];
            // even a starting tail (gene near 0) is a proper tail, not a stub; the gene grows it from there
            float tl = bl * (legless ? 1.3f : 1.0f + 0.8f * c.sprawl) + 0.25f * fins * S + 0.6f * math.pow(math.max(tailG, 0), 0.8f) * S;
            float r0 = t0.w * (0.85f + 0.1f * math.min(tailG, 2)), r1 = (0.03f + 0.03f * math.min(tailG, 2)) * S;
            var pts = new List<float3> { t0.xyz };
            c.tailGid = B.Begin("tail", t0.xyz, length: tl);
            switch (c.d.tail)
            {
                case TailDesign.Stinger:
                {
                    // a segmented tail arching up over the back, ending in a venom bulb and a barb
                    float R = tl * 0.4f;
                    var cen = t0.xyz + V(0, R, 0);
                    for (int i = 1; i <= 9; i++)
                    {
                        float ph = Pi * 1.12f * i / 9f;
                        pts.Add(cen + V(-math.sin(ph) * R * 1.15f, -math.cos(ph) * R, 0));
                    }
                    Ridged(B, pts, r0 * 0.85f, 0.05f * S, main, 0.03f * S, 0.4f, CreatureShape.PatSkin, 0.8f);
                    var end = pts[pts.Count - 1];
                    float bR = (0.1f + 0.04f * math.min(tailG, 2f)) * S;
                    var bulb = end + V(bR * 0.5f, bR * 0.2f, 0);
                    B.Ell(bulb, V(bR * 1.25f, bR, bR), Mix(main, pal.warn, 0.55f), 0.02f * S, 0.8f, 0.15f, PatNone);
                    B.Cone(bulb + V(bR * 0.9f, -bR * 0.3f, 0), bulb + V(bR * 2.2f, -bR * 1.4f, 0), bR * 0.4f, 0.004f * S, pal.teeth, 0, 0.8f, 0, PatNone);
                    c.tailTip = bulb;
                    break;
                }
                case TailDesign.Club:
                {
                    // a stiff tail ending in a bony mace, with plates along it
                    for (int i = 1; i < 5; i++)
                    {
                        float u = i / 4f;
                        pts.Add(V(t0.x - tl * u, t0.y + (legless ? 0.02f : 0.1f) * tl * u * u - (legless ? 0f : 0.05f * tl * u), 0));
                    }
                    B.Chain(pts, r0, r1 * 1.4f, main, 0.06f * S, spec: 0.35f);
                    var bone = Mix(pal.shell, pal.horn, 0.35f);
                    for (int i = 1; i < 4; i++)
                        B.Ell(pts[i] + V(0, r0 * (1f - i / 4.5f) * 0.75f, 0), V(0.07f * S, 0.03f * S, 0.06f * S), bone, 0.01f * S, 0.5f, 0, PatShell);
                    float mR = (0.13f + 0.05f * math.min(tailG, 2f)) * S;
                    var mace = pts[pts.Count - 1] + V(-mR * 0.6f, 0, 0);
                    B.Ell(mace, V(mR * 1.15f, mR * 0.85f, mR), bone, 0.04f * S, 0.5f, 0, PatShell);
                    foreach (var d in new[] { V(0, 1, 0), V(0, -0.3f, 1), V(0, -0.3f, -1), V(-1, 0.2f, 0) })
                    {
                        var dn = math.normalize(d);
                        var b0 = mace + dn * mR * 0.8f;
                        B.Cone(b0, b0 + dn * mR * 0.7f, mR * 0.3f, 0.005f * S, pal.horn, 0.01f * S, 0.6f, 0, PatNone);
                    }
                    c.tailTip = mace;
                    break;
                }
                case TailDesign.Fluke:
                {
                    // a flat swimming tail: two broad horizontal flukes (so it beats up and down, like a whale's)
                    B.s.groups[c.tailGid].upDown = true;
                    for (int i = 1; i < 5; i++)
                    {
                        float u = i / 4f;
                        pts.Add(V(t0.x - tl * u, t0.y + 0.06f * tl * u * u, 0));
                    }
                    B.Chain(pts, r0, r1, main, 0.06f * S, spec: 0.35f);
                    var tip = pts[pts.Count - 1];
                    float fl = (0.22f + 0.12f * math.min(fins, 2f) + 0.06f * math.min(tailG, 2f)) * S;
                    foreach (int side in Sides)
                        Blade(B, tip + V(fl * 0.1f, 0, 0), V(-0.55f, 0.02f, side * 0.85f), V(0, 1, 0), fl * 1.4f, fl * 0.42f, 0.032f * S, pal.fin, 0.04f * S, 0.5f, PatMem);
                    c.tailTip = tip;
                    break;
                }
                case TailDesign.Plume:
                {
                    // a short tail with a fanned spray of tail feathers
                    for (int i = 1; i < 4; i++)
                    {
                        float u = i / 3f;
                        pts.Add(V(t0.x - tl * 0.55f * u, t0.y + 0.12f * tl * u, 0));
                    }
                    B.Chain(pts, r0, r1 * 1.5f, main, 0.06f * S, spec: 0.35f);
                    var tip = pts[pts.Count - 1];
                    float lp = tl * (0.55f + 0.15f * math.min(tailG, 2f));
                    for (int i = 0; i < 5; i++)
                    {
                        float a = (i - 2) * 0.32f;
                        var dir = math.normalize(V(-1f, 0.25f + 0.05f * math.abs(i - 2), math.sin(a)));
                        Blade(B, tip, dir, V(0, 1, 0), lp * (1f - 0.1f * math.abs(i - 2)), lp * 0.1f, 0.012f * S, i % 2 == 0 ? main : Mix(main, pal.membrane, 0.5f), 0.006f * S, 0.4f);
                        B.Ell(tip + dir * lp * (0.95f - 0.1f * math.abs(i - 2)), V(0.04f * S, 0.015f * S, 0.04f * S), pal.accent, 0.005f * S, 0.4f, 0, PatNone);
                    }
                    c.tailTip = tip;
                    break;
                }
                default:   // Taper: the original, with a knob on a big tail gene
                {
                    for (int i = 1; i < 5; i++)
                    {
                        float u = i / 4f;
                        pts.Add(V(t0.x - tl * u, t0.y + (legless ? 0.05f : 0.25f) * tl * u * u - (legless ? 0f : 0.05f * tl * u), 0));
                    }
                    B.Chain(pts, r0, r1, main, 0.06f * S, spec: 0.35f);
                    var tip = pts[pts.Count - 1];
                    if (tailG > 1.2f)
                        B.Ell(tip, (0.06f + 0.05f * tailG) * S, pal.horn * 0.5f + main * 0.5f, 0.03f * S, 0.5f, 0, PatNone);
                    c.tailTip = tip;
                    break;
                }
            }
            B.End();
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
                    foreach (int side in Sides)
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
                    foreach (int side in Sides)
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
        }

        // ------------------------------------------------------------ trunk
        static void Trunk(Ctx c, float trunk)
        {
            if (trunk <= 0.05f) return;
            var B = c.B; var pal = c.pal; float S = c.S, hr = c.hr;
            float tl = (0.25f + 0.3f * trunk) * math.pow(S, 0.8f) * Ramp(trunk);
            var bse = c.snout + V(c.sl * 0.75f, hr * 0.05f, 0);
            var pts = new List<float3>();
            B.Begin("trunk", bse, length: tl);
            switch (c.d.trunk)
            {
                case TrunkDesign.Proboscis:
                {
                    // a slim sipping tube ending in a flared trumpet
                    foreach (float u in Linspace(0, 1, 7)) pts.Add(bse + V(tl * (0.5f * u + 0.1f * u * u), -tl * (0.75f * u - 0.25f * u * u * u), 0));
                    Ridged(B, pts, hr * 0.15f, hr * 0.08f, c.main, 0.04f * S, 0.4f, CreatureShape.PatSkin, 0.88f);
                    var end = pts[pts.Count - 1];
                    var t = math.normalize(end - pts[pts.Count - 2]);
                    Orient(t, V(0, 1, 0), out var f, out var uu, out var ss);
                    B.Ell(end + t * hr * 0.04f, V(hr * 0.06f, hr * 0.22f, hr * 0.22f), pal.lip, 0.02f * S, 0.4f, 0, PatNone, axes: new float3x3(f, uu, ss));
                    B.Paint(end + t * hr * 0.09f, V(hr * 0.1f, hr * 0.1f, hr * 0.1f), pal.dark);
                    break;
                }
                case TrunkDesign.Snorkel:
                {
                    // a short, thick upturned snorkel with a flat nostril disc
                    float L = tl * 0.6f;
                    foreach (float u in Linspace(0, 1, 5)) pts.Add(bse + V(L * 0.6f * u, L * 0.55f * u * u, 0));
                    B.Chain(pts, hr * 0.34f, hr * 0.24f, c.main, 0.06f * S, spec: 0.35f);
                    var end = pts[pts.Count - 1];
                    var t = math.normalize(end - pts[pts.Count - 2]);
                    Orient(t, V(0, 1, 0), out var f, out var uu, out var ss);
                    B.Ell(end, V(hr * 0.07f, hr * 0.25f, hr * 0.25f), pal.lip, 0.03f * S, 0.3f, 0, PatNone, axes: new float3x3(f, uu, ss));
                    foreach (int side in Sides) B.Paint(end + t * hr * 0.06f + V(0, 0, side * hr * 0.1f), V(hr * 0.06f, hr * 0.06f, hr * 0.06f), pal.dark);
                    break;
                }
                default:   // Hose: the original curling trunk, with wrinkle rings
                {
                    foreach (float u in Linspace(0, 1, 7)) pts.Add(bse + V(tl * (0.35f * u + 0.25f * u * u * u), -tl * (0.9f * u - 0.35f * u * u * u), 0));
                    B.Chain(pts, hr * 0.32f, hr * 0.13f, c.main, 0, 0.06f * S, 0.35f);
                    for (int i = 1; i < pts.Count - 1; i++)
                    {
                        float r = hr * (0.32f - 0.19f * i / (pts.Count - 1));
                        B.Paint(pts[i], V(r * 1.05f, r * 0.25f, r * 1.05f), c.main * 0.82f);
                    }
                    B.Ell(pts[pts.Count - 1], V(hr * 0.15f, hr * 0.12f, hr * 0.15f), pal.lip, 0.02f * S, 0.2f, 0, PatNone);
                    break;
                }
            }
            B.End();
        }

        // ------------------------------------------------------------ claws
        static void Claws(Ctx c, float claws)
        {
            if (claws <= 0.05f) return;
            var B = c.B; var pal = c.pal; float S = c.S, bl = c.bl, br = c.br, by = c.by;
            float cl = (0.3f + 0.18f * claws) * math.pow(S, 0.8f) * Ramp(claws);
            float cw = (0.05f + 0.025f * claws) * S * (0.5f + 0.5f * Ramp(claws));
            var shellc = pal.shell * 0.8f + pal.horn * 0.2f;
            foreach (int side in Sides)
            {
                var sh = V(bl * 0.6f, by - br * 0.1f, side * br * 0.75f);
                B.Begin("claw", sh, side, side > 0 ? 0f : 2.1f, cl);
                switch (c.d.claws)
                {
                    case ClawDesign.Scythe:
                    {
                        // a mantis's raptorial arm: a raised, toothed upper arm and a folded hooked blade
                        var elbow = sh + V(cl * 0.55f, cl * 0.65f, side * cl * 0.22f);
                        B.Cone(sh, elbow, cw * 1.4f, cw * 1.1f, c.main, 0.05f * S);
                        var blade = new[] { elbow, elbow + V(cl * 0.1f, -cl * 0.55f, 0), elbow + V(-cl * 0.12f, -cl * 0.9f, 0) };
                        B.Chain(blade, cw * 1.1f, cw * 0.25f, shellc, 0, 0.02f * S, 0.55f, PatNone);
                        var end = blade[2];
                        B.Cone(end, end + V(cl * 0.2f, cl * 0.02f, 0), cw * 0.35f, 0.004f * S, pal.teeth, 0, 0.7f, 0, PatNone);
                        for (int i = 1; i <= 4; i++)
                        {
                            var p = Mix(sh, elbow, i / 5f);
                            B.Cone(p, p + V(cl * 0.04f, -cw * 1.5f, 0), cw * 0.3f, 0.004f * S, pal.teeth, 0, 0.6f, 0, PatNone);
                        }
                        break;
                    }
                    case ClawDesign.Mallet:
                    {
                        // a club fist for smashing shells: thick forearm, round fist, studded knuckles
                        var elbow = sh + V(cl * 0.3f, -cl * 0.3f, side * cl * 0.3f);
                        var wrist = elbow + V(cl * 0.45f, cl * 0.06f, 0);
                        B.Cone(sh, elbow, cw * 1.35f, cw * 1.15f, c.main, 0.06f * S);
                        B.Cone(elbow, wrist, cw * 1.15f, cw * 1.45f, shellc, 0.02f * S, 0.5f, 0, PatNone);
                        var fist = wrist + V(cl * 0.18f, 0, 0);
                        B.Ell(fist, V(cl * 0.26f, cl * 0.22f, cl * 0.22f), shellc, 0.03f * S, 0.55f, 0, PatShell);
                        foreach (int q in new[] { -1, 0, 1 })
                            B.Ell(fist + V(cl * 0.24f, cl * 0.05f, q * cl * 0.1f), V(cl * 0.06f, cl * 0.05f, cl * 0.05f), pal.horn, 0.01f * S, 0.6f, 0, PatNone);
                        break;
                    }
                    default:   // Pincer: the original crab claw
                    {
                        var elbow = sh + V(cl * 0.35f, -cl * 0.35f, side * cl * 0.35f);
                        var wrist = elbow + V(cl * 0.55f, cl * 0.1f, -side * cl * 0.05f);
                        B.Cone(sh, elbow, cw * 1.2f, cw, c.main, 0.06f * S);
                        B.Cone(elbow, wrist, cw, cw * 0.9f, shellc, 0.02f * S, 0.5f, 0, PatNone);
                        var palm = wrist + V(cl * 0.15f, 0, 0);
                        B.Ell(palm, V(cl * 0.28f, cw * 1.6f + 0.02f * claws * S, cw * 1.3f), shellc, 0.03f * S, 0.55f, 0, PatNone);
                        foreach (int up in new[] { 1, -1 })
                        {
                            var a = palm + V(cl * 0.18f, up * cw * 0.9f, 0);
                            var m = a + V(cl * 0.22f, up * cw * 1.1f, 0);
                            var e = m + V(cl * 0.15f, -up * cw * 1.1f, 0);
                            B.Chain(new[] { a, m, e }, cw * 0.75f, cw * 0.12f, shellc, 0, 0.02f * S, 0.55f, PatNone);
                        }
                        break;
                    }
                }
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
            c.topY = by + radii.y;
            switch (c.d.shell)
            {
                case ShellDesign.Banded:
                {
                    // an armadillo's overlapping bands over a dark under-shell (the grooves between them)
                    const int nb = 6;
                    B.Ell(shC, radii * 0.98f, pal.shell * 0.55f, 0, 0.4f, 0, PatShell, cut: cut);
                    for (int i = 0; i < nb; i++)
                    {
                        float u = i / (float)(nb - 1), x = shC.x - radii.x * 0.8f + radii.x * 1.6f * u;
                        float bulge = 0.88f + 0.12f * math.sin(Pi * u);
                        B.Ell(V(x, shC.y, 0), V(radii.x * 0.27f, radii.y * bulge * 1.06f, radii.z * bulge * 1.06f), i % 2 == 0 ? pal.shell : pal.shell * 0.86f,
                              0, 0.55f, 0, PatShell, cut: cut);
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

        // ------------------------------------------------------------ spikes
        static void Spikes(Ctx c, float spikes)
        {
            if (spikes <= 0.05f) return;
            var B = c.B; var pal = c.pal; float S = c.S, bl = c.bl, br = c.br, by = c.by, topY = c.topY;
            float sl = (0.15f + 0.13f * spikes) * math.pow(S, 0.8f) * Ramp(spikes);
            switch (c.d.spikes)
            {
                case SpikeDesign.Plates:
                {
                    // two staggered rows of tall plates along the back
                    int np = 4 + (int)(3 * spikes);
                    var plate = Mix(pal.shell, pal.accent, 0.4f);
                    for (int i = 0; i < np; i++)
                    {
                        float u = i / (float)math.max(1, np - 1), x = -bl * 0.85f + bl * 1.55f * u;
                        float h = sl * 1.35f * (0.55f + 0.45f * math.sin(Pi * u));
                        float yb = topY * (1 - 0.15f * (2 * u - 1) * (2 * u - 1)) - 0.05f * S;
                        int side = i % 2 == 0 ? 1 : -1;
                        Blade(B, V(x, yb, side * br * 0.1f), V(-0.25f, 1f, side * 0.12f), V(0, 0, 1), h, h * 0.42f, 0.02f * S, plate, 0.015f * S, 0.5f);
                    }
                    break;
                }
                case SpikeDesign.Quills:
                {
                    // a coat of long, swept-back two-tone quills over the back and flanks
                    int nq = 18 + (int)(14 * math.min(spikes, 2f));
                    float ql = sl * 2.1f;
                    for (int i = 0; i < nq; i++)
                    {
                        float u = (i + 0.5f) / nq, x = -bl * 0.75f + bl * 1.35f * u;
                        float a = ((i * 0.618f) % 1f - 0.5f) * 2.4f;               // around the back, -70..70 degrees
                        var b0 = V(x, by + (topY - by) * 0.95f * math.cos(a), br * 0.85f * math.sin(a));
                        var d = math.normalize(V(-0.9f, math.cos(a) * 0.8f, math.sin(a) * 0.8f));
                        B.Cone(b0, b0 + d * ql * (0.8f + 0.3f * ((i * 0.37f) % 1f)), 0.026f * S, 0.003f * S, i % 3 == 0 ? pal.dark : pal.horn, 0, 0.55f, 0, PatNone);
                    }
                    break;
                }
                case SpikeDesign.Studs:
                {
                    // rows of rounded bony studs, each with a short point
                    int ns = 4 + (int)(3 * spikes);
                    var stud = Mix(pal.shell, pal.horn, 0.3f);
                    for (int i = 0; i < ns; i++)
                    {
                        float u = i / (float)math.max(1, ns - 1), x = -bl * 0.8f + bl * 1.5f * u;
                        float yb = topY * (1 - 0.15f * (2 * u - 1) * (2 * u - 1)) - 0.02f * S;
                        float r = sl * 0.35f * (0.7f + 0.3f * math.sin(Pi * u));
                        foreach (int side in new[] { -1, 0, 1 })
                        {
                            if (side != 0 && i % 2 == 1) continue;
                            var p = side == 0 ? V(x, yb, 0) : V(x, by + br * 0.45f, side * br * 0.8f);
                            var up = side == 0 ? V(0, 1, 0) : math.normalize(V(0, 0.6f, side));
                            B.Ell(p, V(r, r * 0.65f, r), stud, 0.02f * S, 0.5f, 0, PatShell);
                            B.Cone(p + up * r * 0.5f, p + up * r * 1.25f, r * 0.35f, 0.004f * S, pal.horn, 0.005f * S, 0.6f, 0, PatNone);
                        }
                    }
                    break;
                }
                default:   // Cones: the original row of back spikes (and flank spikes on big genes)
                {
                    int ns = (int)(2 + 3 * spikes);
                    for (int i = 0; i < ns; i++)
                    {
                        float u = i / (float)math.max(1, ns - 1);
                        float x = -bl * 0.8f + bl * 1.5f * u;
                        float yb = topY * (1 - 0.15f * (2 * u - 1) * (2 * u - 1)) - 0.05f * S;
                        const float lean = -0.35f;
                        B.Cone(V(x, yb, 0), V(x + lean * sl, yb + sl * (0.8f + 0.3f * math.sin(Pi * u)), 0),
                               0.05f * S * (0.8f + 0.2f * spikes), 0.006f * S, pal.horn, 0, 0.6f, 0, PatNone);
                        if (spikes > 1.4f && i > 0 && i < ns - 1)
                            foreach (int side in Sides)
                            {
                                var bse = V(x, by + br * 0.35f, side * br * 0.85f);
                                B.Cone(bse, bse + V(lean * sl * 0.6f, sl * 0.45f, side * sl * 0.6f), 0.04f * S, 0.005f * S, pal.horn, 0, 0.6f, 0, PatNone);
                            }
                    }
                    break;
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
        static void Glow(Ctx c, float glow)
        {
            if (glow <= 0.05f) return;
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

        // ------------------------------------------------------------ tentacles
        static void Tentacles(Ctx c, float tent)
        {
            if (tent <= 0.05f) return;
            var B = c.B; var pal = c.pal; float S = c.S, hr = c.hr;
            int nT = 2 + 2 * (int)math.min(2f, tent);
            float tl = 0.5f * S * math.pow(tent, 0.8f) * Ramp(tent);
            var tc = Pal(c.main * 0.75f + pal.accent * 0.25f);
            float r0 = 0.075f * S * Ramp(tent), r1 = 0.015f * S;
            for (int q = 0; q < nT; q++)
            {
                int side = q % 2 == 1 ? -1 : 1;
                float off = nT > 2 ? (q / 2) / (float)math.max(1, nT / 2 - 1) : 0.5f;
                var bse = c.head + V(hr * (0.2f + 0.4f * off), -hr * 0.6f, side * hr * (0.15f + 0.3f * off));
                var pts = new List<float3>();
                foreach (float u in Linspace(0, 1, 7))
                    pts.Add(bse + V(tl * (0.25f * u + 0.15f * math.sin(u * 5 + q)), -tl * 0.9f * u, side * tl * (0.25f * u + 0.1f * math.sin(u * 4 + q))));
                B.Begin("tentacle", bse, side, q * 1.31f, tl);
                B.Chain(pts, r0, r1, tc, 0, 0.04f * S, 0.55f);
                switch (c.d.tentacles)
                {
                    case TentacleDesign.Suckered:
                        // a row of pale suckers down the inner side
                        for (int i = 1; i < pts.Count - 1; i++)
                        {
                            float r = r0 + (r1 - r0) * i / (pts.Count - 1);
                            var toward = math.normalize(V(0.6f, 0, -side * 1f));
                            B.Ell(pts[i] + toward * r * 0.75f, V(r * 0.5f, r * 0.5f, r * 0.5f), Pal(Mix(pal.lip, V(0.95f, 0.85f, 0.8f), 0.6f)), 0.008f * S, 0.6f, 0, PatNone);
                        }
                        break;
                    case TentacleDesign.Fronded:
                    {
                        // feathery feeding fronds near the end and a flat paddle tip
                        var end = pts[pts.Count - 1];
                        var t = math.normalize(end - pts[pts.Count - 2]);
                        for (int i = pts.Count - 3; i < pts.Count; i++)
                            foreach (int sd in Sides)
                                B.Cone(pts[i], pts[i] + math.normalize(V(0.4f, 0.2f, sd)) * tl * 0.14f, 0.012f * S, 0.003f * S, pal.fin, 0, 0.4f, 0, PatNone);
                        Blade(B, end, t, V(0, 0, 1), tl * 0.18f, tl * 0.07f, 0.012f * S, pal.fin, 0.01f * S, 0.5f, PatMem);
                        break;
                    }
                }
                B.End();
            }
        }

        // ------------------------------------------------------------ ears
        static void Ears(Ctx c, float ears)
        {
            if (ears <= 0.05f) return;
            var B = c.B; var pal = c.pal; float S = c.S, hr = c.hr;
            float el = (0.2f + 0.25f * ears) * math.pow(S, 0.8f) * Ramp(ears);
            var inner = Pal(Mix(pal.lip, pal.membrane, 0.5f));
            foreach (int side in Sides)
            {
                var bse = c.head + V(-hr * 0.25f, hr * 0.55f, side * hr * 0.7f);
                float3 outv; float3 nrm;
                switch (c.d.ears)
                {
                    case EarDesign.Long: outv = math.normalize(V(-0.3f, 1f, side * 0.3f)); nrm = V(1, 0, side * 0.35f); break;
                    case EarDesign.Round: outv = math.normalize(V(-0.2f, 0.8f, side * 0.7f)); nrm = V(1, 0, side * 0.2f); break;
                    case EarDesign.Tufted: outv = math.normalize(V(-0.2f, 1f, side * 0.45f)); nrm = V(1, 0, side * 0.4f); break;
                    default: outv = math.normalize(V(-0.45f, 0.75f, side * 0.65f)); nrm = V(0.6f, 0, side * -0.8f); break;
                }
                nrm -= outv * math.dot(nrm, outv); nrm = math.normalize(nrm);
                var s = math.cross(nrm, outv);
                var ax = new float3x3(outv, s, nrm);
                B.Begin("ear", bse, side, side > 0 ? 0f : 2.3f, el);
                B.Cone(bse, bse + outv * el * 0.3f, 0.06f * S, 0.04f * S, c.main, 0.04f * S, 0.35f);
                switch (c.d.ears)
                {
                    case EarDesign.Long:
                    {
                        // tall upright ears with a pale inner lining
                        var ce = bse + outv * el * 1.15f;
                        B.Ell(ce, V(el * 1.2f, el * 0.32f, 0.03f * S), c.main, 0.03f * S, 0.35f, axes: ax);
                        B.Ell(ce + nrm * 0.014f * S, V(el * 1.0f, el * 0.2f, 0.016f * S), inner, 0.01f * S, 0.3f, 0, PatNone, axes: ax);
                        break;
                    }
                    case EarDesign.Round:
                    {
                        // big round ears, like a mouse's
                        var ce = bse + outv * el * 0.75f;
                        B.Ell(ce, V(el * 0.72f, el * 0.72f, 0.03f * S), c.main, 0.03f * S, 0.35f, axes: ax);
                        B.Ell(ce + nrm * 0.014f * S, V(el * 0.56f, el * 0.56f, 0.016f * S), inner, 0.01f * S, 0.3f, 0, PatNone, axes: ax);
                        break;
                    }
                    case EarDesign.Tufted:
                    {
                        // pointed ears with a dark tuft at the tip
                        var ce = bse + outv * el * 0.7f;
                        B.Ell(ce, V(el * 0.75f, el * 0.36f, 0.035f * S), c.main, 0.03f * S, 0.35f, axes: ax);
                        B.Ell(ce + nrm * 0.016f * S, V(el * 0.55f, el * 0.22f, 0.016f * S), inner, 0.01f * S, 0.3f, 0, PatNone, axes: ax);
                        var tip = bse + outv * el * 1.4f;
                        B.Cone(tip, tip + outv * el * 0.45f + s * el * 0.05f, 0.03f * S, 0.004f * S, pal.dark, 0.01f * S, 0.3f, 0, PatNone);
                        break;
                    }
                    default:   // Fan: the original membrane fan
                        B.Ell(bse + outv * el * 0.85f, V(el * 0.95f, el * 0.62f, 0.02f * S), pal.membrane, 0.03f * S, 0.45f, 0, PatMem, axes: ax);
                        break;
                }
                B.End();
            }
        }

        // ------------------------------------------------------------ frill
        static void Frill(Ctx c, float frill)
        {
            if (frill <= 0.05f) return;
            var B = c.B; var pal = c.pal; float S = c.S;
            float fr = (0.25f + 0.35f * frill) * math.pow(S, 0.8f) * Ramp(frill);
            var neck = (c.spine[c.spine.Length - 1].xyz + c.head) * 0.5f;
            var frc = Pal(pal.fin * 0.6f + pal.accent * 0.4f);
            B.Begin("frill", neck, length: fr);
            switch (c.d.frill)
            {
                case FrillDesign.Shield:
                {
                    // a solid bony shield behind the head, edged with spikes and marked with eye-spots
                    var ce = neck + V(-fr * 0.12f, fr * 0.4f, 0);
                    var shieldCol = Mix(pal.shell, c.main, 0.4f);
                    B.Ell(ce, V(0.035f * S, fr * 0.85f, fr), shieldCol, 0.04f * S, 0.5f, 0, PatShell);
                    for (int q = 0; q < 7; q++)
                    {
                        float a = math.radians(-80f + 160f * q / 6f);
                        var d = V(0, math.cos(a), math.sin(a));
                        var b0 = ce + d * V(1, fr * 0.82f, fr * 0.96f);
                        B.Cone(b0, b0 + d * fr * 0.3f + V(-fr * 0.05f, 0, 0), 0.035f * S, 0.004f * S, pal.horn, 0.01f * S, 0.6f, 0, PatNone);
                    }
                    foreach (int side in Sides) B.Paint(ce + V(0, fr * 0.2f, side * fr * 0.45f), V(0.06f * S, fr * 0.16f, fr * 0.16f), pal.accent);
                    break;
                }
                case FrillDesign.Ruff:
                {
                    // a ruff of long warning-tipped spines with thin webbing between
                    const int ns = 13;
                    for (int q = 0; q < ns; q++)
                    {
                        float a = math.radians(-135f + 270f * q / (ns - 1));
                        var d = math.normalize(V(-0.2f, math.cos(a), math.sin(a)));
                        var tip = neck + d * fr * 1.15f;
                        B.Cone(neck, tip, 0.022f * S, 0.004f * S, Pal(Mix(pal.dark, pal.warn, 0.4f)), 0, 0.45f, 0, PatNone);
                        B.Ell(tip, 0.022f * S, pal.warn, 0.005f * S, 0.6f, 0, PatNone);
                        if (q < ns - 1)
                        {
                            float a2 = math.radians(-135f + 270f * (q + 0.5f) / (ns - 1));
                            var d2 = math.normalize(V(-0.2f, math.cos(a2), math.sin(a2)));
                            var tang = V(0, -math.sin(a2), math.cos(a2));
                            B.Ell(neck + d2 * fr * 0.45f, V(fr * 0.45f, fr * 0.13f, 0.012f * S), frc, 0.02f * S, 0.5f, 0, PatMem,
                                  axes: new float3x3(d2, tang, math.cross(d2, tang)));
                        }
                    }
                    break;
                }
                default:   // Petals: the original fan of membrane petals
                {
                    const int npet = 9;
                    for (int q = 0; q < npet; q++)
                    {
                        float a = math.radians(-115f + 230f * q / (npet - 1));
                        var dirv = math.normalize(V(-0.15f, math.cos(a), math.sin(a)));
                        var tang = V(0, -math.sin(a), math.cos(a));
                        var ce = neck + dirv * fr * 0.6f;
                        var xa = math.cross(dirv, tang);
                        B.Ell(ce, V(fr * 0.62f, fr * 0.3f, 0.018f * S), frc, 0.03f * S, 0.5f, 0, PatMem, axes: new float3x3(dirv, tang, xa));
                        B.Cone(neck, neck + dirv * fr * 1.1f, 0.016f * S, 0.006f * S, pal.dark, 0, 0.4f, 0, PatNone);
                    }
                    break;
                }
            }
            B.End();
        }

        // ------------------------------------------------------------ jumping legs
        static void Jump(Ctx c, float jump)
        {
            if (jump <= 0.05f) return;
            var B = c.B; var pal = c.pal; float S = c.S, bl = c.bl, br = c.br, by = c.by;
            float jl = (0.5f + 0.4f * jump) * math.pow(S, 0.7f) * Ramp(jump);
            float jt = (0.07f + 0.04f * jump) * S * (0.5f + 0.5f * Ramp(jump));
            foreach (int side in Sides)
            {
                var hip = V(-bl * 0.5f, by - br * 0.15f, side * br * 0.72f);
                B.Begin("jumpleg", hip, side, length: jl);
                if (c.d.jump == JumpDesign.Cricket)
                {
                    // a cricket's leg: a long club-shaped thigh folded high, a thin spined shin
                    var knee = hip + V(jl * 0.4f, jl * 0.5f, side * jl * 0.12f);
                    var foot = V(hip.x - jl * 0.35f, 0.04f * S, side * (br * 0.82f + jl * 0.15f));
                    B.Cone(hip, knee, jt * 1.7f, jt * 0.7f, c.main, 0.05f * S, 0.4f);
                    B.Cone(knee, foot, jt * 0.42f, jt * 0.25f, Mix(c.main, pal.dark, 0.4f), 0.01f * S, 0.45f, 0, PatNone);
                    for (int i = 1; i <= 3; i++)
                    {
                        var p = Mix(knee, foot, i / 4f);
                        B.Cone(p, p + V(-jt * 0.9f, jt * 0.6f, 0), jt * 0.18f, 0.003f * S, pal.dark, 0, 0.5f, 0, PatNone);
                    }
                    B.Ell(foot + V(jt * 0.6f, 0, 0), V(jt * 1.1f, jt * 0.3f, jt * 0.4f), pal.dark, 0.01f * S, 0.4f, 0, PatNone);
                }
                else   // Frog: the original big folded pair
                {
                    var knee = hip + V(jl * 0.45f, jl * 0.3f, side * jl * 0.18f);
                    var foot = V(hip.x - jl * 0.25f, 0.05f * S, side * (br * 0.82f + jl * 0.2f));
                    B.Cone(hip, knee, jt * 1.6f, jt * 0.9f, c.main, 0.06f * S, 0.35f);
                    B.Cone(knee, foot, jt * 0.85f, jt * 0.5f, c.main, 0.03f * S, 0.35f);
                    B.Ell(foot + V(jt * 1.2f, 0, 0), V(jt * 2.4f, jt * 0.5f, jt * 0.9f), c.main, 0.03f * S, 0.3f);
                }
                B.End();
            }
        }

        // ------------------------------------------------------------ digging claws
        static void Dig(Ctx c, float dig, bool hasLegs)
        {
            if (dig <= 0.05f) return;
            var B = c.B; var pal = c.pal; float S = c.S, bl = c.bl, br = c.br, by = c.by;
            float dl = 0.16f * S * math.pow(dig, 0.7f) * Ramp(dig);
            var dclaw = pal.dark * 0.5f + pal.horn * 0.5f;
            float fx = hasLegs ? bl * 0.55f : bl * 0.7f;
            foreach (int side in Sides)
            {
                var paw = V(fx + 0.05f * S, by - br * 0.8f, side * br * 0.62f);   // under the chest
                B.Begin("dig", paw - V(dl * 0.6f, -dl * 0.3f, 0), side, side > 0 ? 0f : Pi);
                if (c.d.dig == DigDesign.Spade)
                {
                    // a broad flat spade of a paw with five blunt claws
                    B.Ell(paw, V(dl * 1.1f, dl * 0.32f, dl * 1.0f), c.main, 0.05f * S, 0.3f);
                    for (int q = -2; q <= 2; q++)
                    {
                        var a = paw + V(dl * 0.75f, -dl * 0.05f, q * dl * 0.35f);
                        B.Cone(a, a + V(dl * 0.55f, -dl * 0.25f, q * dl * 0.12f), dl * 0.2f, dl * 0.09f, dclaw, 0, 0.55f, 0, PatNone);
                    }
                }
                else   // Rake: the original three long claws
                {
                    B.Ell(paw, V(dl * 0.9f, dl * 0.45f, dl * 0.75f), c.main, 0.05f * S, 0.3f);
                    foreach (int q in new[] { -1, 0, 1 })
                    {
                        var a = paw + V(dl * 0.5f, 0, q * dl * 0.4f);
                        B.Cone(a, a + V(dl * 1.1f, -dl * 0.45f, q * dl * 0.15f), dl * 0.22f, dl * 0.04f, dclaw, 0, 0.6f, 0, PatNone);
                    }
                }
                B.End();
            }
        }
    }
}
