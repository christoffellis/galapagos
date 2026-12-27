using System;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>A hut made from its sliders (HutShape) and its people's materials (CampCulture). Frame as the camp's models:
    /// metres, z up, the door on +x, origin in the middle of the floor.</summary>
    public sealed partial class CampHut
    {
        const float Rad = 1.3f;
        readonly CampKit k; readonly HutShape h; readonly CampCulture c; readonly bool far;
        readonly float R, wallH, roofH, no; readonly float[] arc = new float[41]; float roofLen;
        static readonly Vector3 Up = CampKit.Up;
        const float Deck = 0.26f; readonly bool raised; readonly float patchA, ridge; readonly bool open; readonly float age; float front = -1f;     // (by the water: up on a platform; where its roof was mended)

        public static Mesh Build(HutShape shape, CampCulture cult, int seed, bool far, float sx = -1f, float glow = 0f)
        {
            var hut = new CampHut(shape, cult, seed, far, sx);
            if (shape.kind == 2) hut.LeanTo(); else hut.Make();
            return hut.k.Done("Hut_" + cult.roof + (far ? "_Far" : ""));
        }

        CampHut(HutShape s, CampCulture cu, int seed, bool far, float sx)
        {
            k = new CampKit(seed, sx) { distant = far }; h = s; c = cu.Aged(seed); this.far = far; raised = cu.roof == HutRoof.Reed; if (raised) k.xf = Matrix4x4.Translate(Up * Deck); patchA = k.R(0.9f, 5.4f); { float q = Mathf.Abs(seed * 0.618f) % 1f; age = Mathf.Max(q * q, s.old); } R = Rad * s.size; ridge = R * 0.6f * Sm(1.42f, 1.62f, s.oval); open = s.kind == 1 && cu.roof != HutRoof.Hide; if (s.kind == 2) { raised = false; k.xf = Matrix4x4.identity; } wallH = s.wall * s.size; roofH = s.pitch * R; no = k.R() * 30f;
            float len = 0f; var p = new Vector2(1f, 0f);
            for (int i = 1; i <= 40; i++) { float r = 1f - i / 40f; var q = new Vector2(r, Prof(r)); len += new Vector2((q.x - p.x) * R, (q.y - p.y) * roofH).magnitude; arc[i] = len; p = q; }
            roofLen = len;
        }

        static float Sm(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }

        /// <summary>The roof's height (0 eave .. 1 top) at r of the way out from its middle.</summary>
        float Prof(float r)
        {
            float d = 1f - r, cv = h.roofCurve * 0.88f;
            return cv >= 0f ? Mathf.Lerp(d, Mathf.Sqrt(Mathf.Max(0f, 1f - r * r)), cv) : Mathf.Lerp(d, 1f - Mathf.Sqrt(Mathf.Max(0f, 1f - d * d)), -cv);
        }

        /// <summary>The plan's radius at angle a: round to squared off, longer along x, a little uneven.</summary>
        float Plan(float a)
        {
            float n = Mathf.Lerp(2f, 5f, h.square), ax = R * Mathf.Sqrt(h.oval), ay = R / Mathf.Sqrt(h.oval);
            float r = Mathf.Pow(Mathf.Pow(Mathf.Abs(Mathf.Cos(a) / ax), n) + Mathf.Pow(Mathf.Abs(Mathf.Sin(a) / ay), n), -1f / n);
            return r * (1f + 0.07f * CampKit.N(Mathf.Cos(a) * 1.2f + no, Mathf.Sin(a) * 1.2f));
        }

        Vector3 Lean(Vector3 p) { float t = Mathf.Clamp01(p.z / (wallH + roofH)); p.x += h.lean * 0.4f * t * t; p.y += h.lean * t * t; return p; }

        Vector3 WallP(float a, float t)
        {
            float rr = Plan(a) * (1f + 0.16f * h.bulge * Mathf.Sin(Mathf.PI * Mathf.Clamp01(t * 0.9f + 0.05f)) + (h.bulge < 0f ? 0.1f * h.bulge * t : 0f));
            rr *= 1f + 0.05f * CampKit.N(a * 2.1f + no, t * wallH * 2.5f) * Mathf.Min(1f, 6f * Mathf.Abs(Mathf.Sin(a / 2f)) + 0.2f);
            return Lean(CampKit.Dir(a) * rr + Up * (t * wallH));
        }

        /// <summary>The roof at angle a, s metres up it from the wall's top (less than 0: out along the eave).</summary>
        Vector3 RoofP(float a, float s, float lift = 0f)
        {
            float pr = Plan(a), r, z;
            if (s < 0f) { float d1 = Prof(0.93f) * roofH, dl = Mathf.Sqrt(0.07f * 0.07f * R * R + d1 * d1); r = 1f + (-s) * 0.07f / dl; z = wallH + s * d1 / dl; r = Mathf.Lerp(r, 1f + -s * 0.75f / R, 0.35f); }
            else
            {
                float w = Mathf.Min(s, roofLen); int i = 1; while (i < 40 && arc[i] < w) i++;
                float f = (w - arc[i - 1]) / Mathf.Max(1e-5f, arc[i] - arc[i - 1]); r = Mathf.Max(0f, 1f - (i - 1 + f) / 40f); z = wallH + Prof(r) * roofH;
            }
            z += (c.roof == HutRoof.Turf ? 0.22f : 0.05f) * roofH * CampKit.N(Mathf.Cos(a) * 1.7f + no + 5f, Mathf.Sin(a) * 1.7f + s) * Mathf.Clamp01(r * 2f);
            var p = CampKit.Dir(a) * (pr * r) + Up * z; if (ridge > 0f) p.x += ridge * Mathf.Max(0f, 1f - r) * Mathf.Cos(a);        // (a long house: along a ridge, not up to one point)
            p = Lean(p);
            return lift != 0f ? p + RoofN(a, s) * lift : p;
        }

        Vector3 RoofN(float a, float s)
        {
            var da = RoofP(a + 0.02f, s) - RoofP(a - 0.02f, s); var ds = RoofP(a, s + 0.03f) - RoofP(a, s - 0.03f);
            var n = Vector3.Cross(da, ds); if (n.sqrMagnitude < 1e-10f) return Up;
            n.Normalize(); return Vector3.Dot(n, CampKit.Dir(a) + Up * 0.4f) < 0f ? -n : n;
        }

        float DoorW => 0.29f * h.size * (h.door / 0.78f);
        float DoorH => h.door * h.size * 0.98f;
        /// <summary>0 away from the door .. 1 in front of it (by angle).</summary>
        float AtDoor(float a, float wide = 1f) { float y = Mathf.Abs(Mathf.Sin(a)) * Plan(a); return Mathf.Cos(a) < 0f ? 0f : 1f - Mathf.SmoothStep(0f, 1f, (y - DoorW * wide) / 0.16f); }

        void Make()
        {
            Color inner = CampKit.Mul(c.straw, 0.42f);
            for (int q = 0; q < 2; q++) { float ry = 0f; for (int i = 0; i < 8; i++) ry = Mathf.Max(ry, Mathf.Abs(WallP(i * 0.785f, 0f).y)); float rx = Mathf.Abs(WallP(3.14159f, 0f).x); if (q == 0 && !raised) k.Foot(new Vector3(-Mathf.Max(0f, rx - ry), 0f, 0f), new Vector3(Mathf.Max(0f, rx - ry), 0f, 0f), Mathf.Min(rx, ry) + 0.12f); else if (!raised) k.Foot(new Vector3(R, 0f, 0f), new Vector3(Front - 0.3f, 0f, 0f), DoorW + 0.1f); }
            // ------------------------------------------------ the wall
            if (wallH > 0.05f) Wall();
            // ------------------------------------------------ the roof
            float eave = wallH > 0.05f ? h.eave : 0.02f;
            int layer = c.roof == HutRoof.Grass || c.roof == HutRoof.Reed ? CampKit.Straw : c.roof == HutRoof.Leaf ? CampKit.Leaf : c.roof == HutRoof.Hide ? CampKit.Hide : c.roof == HutRoof.Bark ? CampKit.Pole : c.roof == HutRoof.Clay ? CampKit.Daub : CampKit.Earth;
            Color body = c.roof == HutRoof.Grass ? c.straw : c.roof == HutRoof.Reed ? c.reed : c.roof == HutRoof.Leaf ? c.leaf : c.roof == HutRoof.Hide ? c.hide : c.roof == HutRoof.Bark ? c.bark : c.roof == HutRoof.Clay ? c.mud : c.earth;
            if (c.roof == HutRoof.Hide) HideRoof(eave);
            else
            {
                float Low(float u) { float a = u * 6.28319f; return Mathf.Lerp(c.roof == HutRoof.Turf ? -0.05f : -eave * 0.8f, 0f, Mathf.Clamp01(4f * AtDoor(a, 1.7f))); }      // (no overhang at the door: what's behind it stays closed)
                float under = c.roof == HutRoof.Turf ? 0.03f : c.roof == HutRoof.Clay ? 0f : -0.045f, dark = far ? 0.92f : c.roof == HutRoof.Turf || c.roof == HutRoof.Clay ? 1f : c.roof == HutRoof.Grass || c.roof == HutRoof.Reed ? 0.72f : 0.55f;
                bool turf = c.roof == HutRoof.Turf; float sTop = open ? OpenTo : roofLen;
                Color Under(float a, float s) => CampKit.Mul(turf ? CampKit.Mul(TurfC(a, s), 0.74f) : body, dark * (0.8f + 0.25f * s / roofLen));
                // (round from one side of the opening to the other, where a side is stripped; then the part above it)
                float Ro(float u) => open ? OpenA + OpenW + u * (6.28319f - 2f * OpenW) : u * 6.28319f;
                k.Surface((u, v) => { float a = Ro(u), l = Low(a / 6.28319f); return RoofP(a, l * (1f - v) + sTop * v, under * (1f - 0.6f * v)); }, far ? 14 : 40, far ? 5 : 12, (u, v) => Under(Ro(u), sTop * v), turf ? CampKit.Turf : layer, Mathf.Round(R * (turf ? 13f : 7f)), roofLen / (turf ? 0.45f : 0.8f), p => new Vector3(p.x, p.y, 0.3f), open);
                if (open) { k.Surface((u, v) => RoofP(u * 6.28319f, Mathf.Lerp(sTop - 0.02f, roofLen, v), under * 0.4f), far ? 14 : 40, far ? 2 : 4, (u, v) => Under(u * 6.28319f, roofLen), turf ? CampKit.Turf : layer, Mathf.Round(R * 7f), 0.5f, p => new Vector3(p.x, p.y, 0.3f), true); Stripped(body, layer); }
                k.Surface((u, v) => { float a = Ro(u); return Vector3.Lerp(RoofP(a, Low(a / 6.28319f), under), WallP(a, 0.97f) * 0.99f, v); }, far ? 14 : 40, 1, (u, v) => CampKit.Mul(turf ? Soil : body, (turf ? 0.95f : 0.8f) - 0.15f * v), layer, 12f, 0.3f, p => -Up);
                if (c.roof == HutRoof.Grass || c.roof == HutRoof.Reed) Thatch(eave, body);
                else if (c.roof == HutRoof.Leaf) Leaves(eave);
                else if (c.roof == HutRoof.Bark) Bark(eave);
                else if (c.roof == HutRoof.Clay) Ribs();
                else Turf(eave);
            }
            Dyed();
            if (!far) Bindings();
            Crown(body, layer);
            Door(body, layer);
            if (raised) Platform();
            if (!raised && c.roof != HutRoof.Hide) Bank();
            if (!far) { Dress(); Belongings(); }
        }

        /// <summary>The roof's colour at (a, s): one part of it mended with newer (or older) stuff.</summary>
        Color Mended(Color cc, float a, float s)
        {
            float d = Mathf.Abs(Mathf.DeltaAngle(a * Mathf.Rad2Deg, patchA * Mathf.Rad2Deg)) * Mathf.Deg2Rad * PlanAt(s) / 0.55f, e = Mathf.Abs(s - roofLen * 0.42f) / 0.42f;
            if (d * d + e * e > 1f) return cc;
            return h.shag > 0.55f ? Color.Lerp(cc, new Color(0.45f, 0.35f, 0.24f), 0.35f) : CampKit.Mul(Color.Lerp(cc, new Color(0.80f, 0.69f, 0.46f), 0.45f), 1.05f);
        }

        /// <summary>A floor of poles on stilts, out of the wet, and a ramp up to the door.</summary>
        void Platform()
        {
            float ax = R * Mathf.Sqrt(h.oval) * 1.14f, ay = R / Mathf.Sqrt(h.oval) * 1.2f, x1 = WallOrRoofX(0.05f) + h.porch + 0.34f, w = DoorW * 1.7f, step = far ? 0.3f : 0.115f;
            for (float x = -ax; x < x1; x += step)
            {
                float e = 1f - x * x / (ax * ax), L = Mathf.Max(e > 0f ? ay * Mathf.Sqrt(e) : 0f, x > 0f ? w : 0.1f) + k.R(-0.04f, 0.07f);
                k.Stick(new Vector3(x, -L, -0.055f), new Vector3(x + k.R(-0.02f, 0.02f), L, -0.055f), step * 0.5f, c.pole, far, 0.006f, 0f);
            }
            for (int q = 0; q < 11; q++) { float a = (q + 0.5f) / 11f * 6.283f; var p = new Vector3(Mathf.Cos(a) * ax * 0.93f, Mathf.Sin(a) * ay * 0.95f, 0f); k.Stick(p - Up * 0.5f, p + Up * (q % 3 == 0 ? 0.24f : 0.02f), 0.045f, c.pole, far, 0.02f, 0.4f); }
            for (int q = 0; q < (far ? 3 : 7); q++) { float y = Mathf.Lerp(-w * 0.8f, w * 0.8f, q / (far ? 2f : 6f)); k.Stick(new Vector3(x1 - 0.06f, y, -0.02f), new Vector3(x1 + 0.6f, y * 1.05f, -Deck - 0.03f), 0.045f, c.pole, far, 0.01f, 0f); }
            if (far) return;
            for (int q = 0; q < 3; q++) { float t = 0.25f + 0.27f * q; var m = Vector3.Lerp(new Vector3(x1 - 0.06f, 0f, 0.03f), new Vector3(x1 + 0.6f, 0f, -Deck + 0.02f), t); k.Stick(m - new Vector3(0f, w, 0f), m + new Vector3(0f, w, 0f), 0.02f, c.pole, false, 0.02f, 0.3f); }
        }

        /// <summary>What a family leaves by its door: two of a stack of firewood, a basket, poles against the wall, gourds or bones.</summary>
        void Belongings()
        {
            float x = WallOrRoofX(0.05f) + 0.26f, w = DoorW; int first = k.rng.Next(4);
            for (int j = 0; j < 2; j++)
            {
                float s = j == 0 ? 1f : -1f; var p = new Vector3(x - 0.16f, s * (w + 0.5f), 0f);
                switch ((first + j) % 4)
                {
                    case 0:
                        for (int r = 0; r < 3; r++) for (int q = 0; q < 4 - r; q++) { var b = p + new Vector3((q - (3 - r) / 2f) * 0.1f, 0f, 0.045f + r * 0.085f); float L = k.R(0.17f, 0.25f); k.Tube(new[] { b - new Vector3(0, L, 0), b + new Vector3(0, L, 0.01f) }, _ => 0.046f, 6, k.Vary(CampKit.Mul(c.bark, 0.9f), 0.18f), CampKit.Pole, new Color(0.76f, 0.63f, 0.46f), 0.7f, 0.12f); }
                        break;
                    case 1:
                        float[] rr = { 0.13f, 0.18f, 0.19f, 0.16f }; k.Surface((u, v) => { int i = Mathf.Min(2, (int)(v * 3f)); return p + CampKit.Dir(u * 6.28319f) * Mathf.Lerp(rr[i], rr[i + 1], v * 3f - i) + Up * (0.3f * v); }, 12, 5, (u, v) => c.pole, CampKit.Wicker, 2f, 0.5f, q => new Vector3(q.x - p.x, q.y - p.y, 0f));
                        k.Surface((u, v) => p + CampKit.Dir(u * 6.28319f) * (0.155f * v) + Up * (0.27f - 0.05f * v), 10, 1, (u, v) => c.diet.y > 0.45f ? c.hide : c.straw, CampKit.Straw, 1f, 0.3f, _ => Up);
                        if (c.diet.y <= 0.45f) for (int q = 0; q < 5; q++) k.Blob(p + CampKit.Dir(q * 1.26f) * 0.075f + Up * 0.29f, Vector3.one * k.R(0.035f, 0.05f), 0f, q % 2 == 0 ? new Color(0.55f, 0.26f, 0.2f) : new Color(0.62f, 0.52f, 0.25f), CampKit.Leaf, 0.12f, true);
                        break;
                    case 2:
                        if (k.R() < 0.6f) { k.Tube(new[] { p + new Vector3(0f, -0.2f, 0.08f), p + new Vector3(0.02f, 0f, 0.09f), p + new Vector3(0f, 0.2f, 0.08f) }, f => 0.085f, 9, CampKit.Mul(c.hide, 0.85f), CampKit.Hide, CampKit.Mul(c.hide, 0.55f), 0.6f, 0.16f); foreach (float y in new[] { -0.1f, 0.1f }) k.Lash(p + new Vector3(0.01f, y, 0.085f), new Vector3(0, 1, 0), 0.09f, c.cord, 0.04f, 2f, 0.01f); break; }      // (a rolled hide)
                        for (int q = 0; q < 1 + k.rng.Next(2); q++) { var b = p + new Vector3(0.12f + k.R(-0.08f, 0.08f), s * 0.2f + (q - 1f) * 0.12f, -0.04f); k.Stick(b, new Vector3(b.x - 0.62f, b.y + s * k.R(0.3f, 0.75f), k.R(0.7f, 1.05f)), k.R(0.016f, 0.026f), c.pole, false, 0.03f, 0.5f); }
                        break;
                    default:
                        if (c.diet.y > 0.35f) { for (int q = 0; q < 4; q++) { float a = k.R() * 6.283f; k.Bone(p + CampKit.Dir(a) * 0.2f + Up * (0.03f + 0.03f * q), p - CampKit.Dir(a) * 0.2f + Up * (0.03f + 0.035f * q), 0.024f, c.bone, true); } }
                        else for (int q = 0; q < 4; q++) { var b = p + CampKit.Dir(q * 1.6f) * 0.13f; float g = k.R(0.075f, 0.115f); var cc = k.Vary(new Color(0.56f, 0.44f, 0.29f), 0.2f); k.Blob(b + Up * g * 0.85f, new Vector3(g, g, g * 0.9f), 0f, cc, CampKit.Leaf, 0.08f); k.Tube(new[] { b + Up * g * 1.6f, b + Up * g * 2.2f + CampKit.Dir(q) * 0.02f }, f => g * (0.36f - 0.12f * f), 6, cc, CampKit.Leaf); }
                        break;
                }
            }
        }

        // ---------------------------------------------------------------- walls
        void Wall()
        {
            int nu = far ? 14 : 44, nv = far ? 2 : 7;
            Vector3 Out(Vector3 p) => new Vector3(p.x, p.y, 0f);
            Color Shade(Color cc, float v) => CampKit.Mul(cc, (0.72f + 0.34f * Mathf.SmoothStep(0f, 1f, v * 1.6f)) * (1f - 0.45f * Sm(0.72f, 1f, v)));   // damp foot, the eave's shadow
            float peri = R * 6.28f;
            switch (c.wall)
            {
                case HutWall.Daub:
                    k.Surface((u, v) => WallP(u * 6.28319f, v), nu, nv, (u, v) => Shade(Color.Lerp(c.mud, CampKit.Mul(c.earth, 0.95f), 1f - Sm(0f, 0.28f, v + 0.2f * CampKit.N(u * 14f, no))), v), CampKit.Daub, Mathf.Round(peri / 0.9f), wallH / 0.9f, Out);
                    if (!far)
                        for (int q = 0; q < 3; q++)
                        {   // where the mud has fallen off: the woven sticks it was pressed on to, a crumbled lip of mud round them
                            float a0 = 1.3f + q * 1.45f + k.R(-0.3f, 0.3f), t0 = k.R(0.42f, 0.6f), wa = k.R(0.15f, 0.24f), wt = k.R(0.13f, 0.2f);
                            Vector3 P(float u, float v) { float b = u * 6.28319f, rr = v * (1f + 0.35f * CampKit.N(Mathf.Cos(b) * 1.5f + q * 7f, Mathf.Sin(b) * 1.5f)); float a = a0 + Mathf.Cos(b) * wa * rr; return WallP(a, t0 + Mathf.Sin(b) * wt * rr / wallH) * 1f + CampKit.Dir(a) * (0.012f * (1f - v * v)); }
                            k.Surface((u, v) => { var p = WallP(a0 + (u - 0.5f) * 2f * wa, t0 + (v - 0.5f) * 2f * wt / wallH); float e = Mathf.Max(Mathf.Abs(u - 0.5f), Mathf.Abs(v - 0.5f)) * 2f; return p + CampKit.Dir(a0) * (0.014f * (1f - e * e * e)); }, 8, 5, (u, v) => CampKit.Mul(c.pole, 0.78f), CampKit.Wicker, 1f, 0.55f, Out);
                            for (int j = 0; j < 9; j++) { float b = j / 9f * 6.283f; var p = P(j / 9f, 1f); k.Blob(p, new Vector3(0.03f, 0.075f, 0.05f) * k.R(0.7f, 1.3f), a0, CampKit.Mul(c.mud, 0.95f), CampKit.Daub, 0.4f, true); }
                        }
                    break;
                case HutWall.Wattle:
                    k.Surface((u, v) => WallP(u * 6.28319f, v), nu, nv, (u, v) => Shade(c.pole, v), CampKit.Wicker, Mathf.Round(peri / 0.95f), wallH / 0.62f, Out);
                    int ns = far ? 0 : Mathf.RoundToInt(peri / 0.42f);
                    for (int q = 0; q < ns; q++) { float a = (q + 0.5f) / ns * 6.283f; if (AtDoor(a) > 0.2f) continue; k.Stick(WallP(a, -0.1f) + CampKit.Dir(a) * 0.03f, WallP(a, 1.05f) + CampKit.Dir(a) * 0.03f, k.R(0.024f, 0.036f), c.pole, false, 0.02f, 0.3f); }
                    break;
                case HutWall.Stone:
                    k.Surface((u, v) => { var p = WallP(u * 6.28319f, v); return p + CampKit.Dir(u * 6.28319f) * (0.075f + 0.05f * CampKit.N(u * 26f + no, v * 5f)); }, nu, far ? 1 : 4, (u, v) => Color.Lerp(new Color(0.33f, 0.235f, 0.165f), CampKit.Mul(c.turf, 0.7f), 0.7f * Sm(0.02f, 0.2f, CampKit.N(u * 17f + no, v * 4f))), CampKit.Earth, Mathf.Round(peri / 0.8f), wallH / 0.8f, Out);
                    float z = 0f; int row = 0;
                    float topZ = wallH - (c.roof == HutRoof.Turf && c.boneFrame ? 0.07f : 0.03f), per = 0f; var run = new float[65]; for (int i = 0; i < 64; i++) { per += (WallP((i + 1) / 64f * 6.28319f, 0.4f) - WallP(i / 64f * 6.28319f, 0.4f)).magnitude; run[i + 1] = per; }
                    float Round(float d) { int i = 1; while (i < 64 && run[i] < d) i++; return (i - 1 + Mathf.Clamp01((d - run[i - 1]) / Mathf.Max(1e-4f, run[i] - run[i - 1]))) / 64f * 6.28319f; }      // (so far along the wall: its angle, whatever the plan)
                    while (z < topZ - 0.03f)
                    {   // rows of all sizes, long flat ones among small, each sunk a third or more into the earth that packs them
                        float hh = Mathf.Lerp(0.27f, 0.11f, z / Mathf.Max(0.3f, wallH)) * k.R(0.88f, 1.1f), at = k.R(0f, 0.2f); if (z + hh * 0.95f > topZ - 0.13f) hh = topZ + 0.03f - z;
                        while (at < per)
                        {
                            float L = far ? 0.5f : Mathf.Clamp(hh * (k.R() < 0.3f ? k.R(1.9f, 2.7f) : k.R(0.75f, 1.6f)), 0.14f, 0.62f), a = Round(at + L * 0.5f), hv = hh * k.R(0.9f, 1.2f); at += L * 0.9f; if (AtDoor(a, 0.7f) > 0.5f) continue; k.cull = CampKit.Dir(a); if (L < hh) hv = L * k.R(0.85f, 1.1f);
                            int lay = !far && hh > 0.2f && L > 0.24f && k.R() < 0.7f ? 2 : 1;      // (a tall gap: two flat ones, one on the other)
                            for (int y = 0; y < lay; y++) k.Blob(WallP(a, (z + hh * (lay == 1 ? 0.5f : 0.24f + 0.5f * y)) / wallH) + CampKit.Dir(a) * k.R(-0.01f, 0.03f) + Up * k.R(-0.015f, 0.015f), new Vector3(0.1f + 0.2f * hh, L * (lay == 1 ? 0.55f : k.R(0.5f, 0.62f)), hv * (lay == 1 ? 0.6f : 0.31f)), a, Color.Lerp(CampKit.Mul(c.stone, k.R(0.66f, 0.94f)), c.earth, k.R(0.05f, 0.5f)), CampKit.Stone, 0.3f, far || L < 0.17f);
                        }
                        z += hh * 0.95f; row++; k.cull = null;
                    }
                    break;
                case HutWall.Hide:
                    k.Surface((u, v) => WallP(u * 6.28319f, v), nu, nv, (u, v) => Shade(CampKit.Mul(c.hide, 0.92f), v), CampKit.Hide, Mathf.Round(peri / 1.1f), wallH / 1.1f, Out);
                    break;
                case HutWall.Reed:
                    k.Surface((u, v) => WallP(u * 6.28319f, v), nu, nv, (u, v) => Shade(CampKit.Mul(c.reed, far ? 0.95f : 0.7f), v), CampKit.Straw, Mathf.Round(peri / 0.45f), wallH / 0.8f, Out);
                    if (far) break;
                    int nb = Mathf.RoundToInt(peri / 0.17f);
                    for (int q = 0; q < nb; q++)
                    {
                        float a = (q + k.R(-0.2f, 0.2f)) / nb * 6.283f; if (AtDoor(a, 1.2f) > 0.3f) continue; var d = CampKit.Dir(a);
                        k.Strip(new[] { WallP(a, 1f) + d * 0.02f, WallP(a, 0.5f) + d * 0.035f, WallP(a, 0.02f) + d * 0.045f }, new[] { 0.09f, 0.095f, 0.11f }, new[] { d, d, d }, k.Vary(CampKit.Mul(c.reed, 0.8f), 0.12f), k.Vary(c.reed, 0.14f), CampKit.Straw, 0.5f, 0.03f, 0.02f);
                    }
                    foreach (float t in new[] { 0.3f, 0.72f }) { var ring = new Vector3[33]; for (int i = 0; i < 33; i++) { float a = Mathf.Lerp(0.42f, 5.86f, i / 32f); ring[i] = WallP(a, t + 0.03f * Mathf.Sin(i * 1.3f)) + CampKit.Dir(a) * 0.075f; } k.Tube(ring, _ => 0.017f, 4, c.cord, CampKit.Straw, null, 0.4f); }
                    break;
                case HutWall.Bark:
                    k.Surface((u, v) => WallP(u * 6.28319f, v), nu, nv, (u, v) => Shade(CampKit.Mul(c.bark, far ? 0.95f : 0.6f), v), CampKit.Pole, Mathf.Round(peri / 0.9f), wallH / 0.9f, Out);
                    if (far) break;
                    int nk = Mathf.RoundToInt(peri / 0.3f);
                    for (int q = 0; q < nk; q++)
                    {
                        float a = (q + k.R(-0.2f, 0.2f)) / nk * 6.283f; if (AtDoor(a, 1.25f) > 0.3f) continue; var d = CampKit.Dir(a); float t = k.R(-0.02f, 0.02f);
                        k.Strip(new[] { WallP(a - t, 1f) + d * 0.02f, WallP(a, 0.5f) + d * 0.04f, WallP(a + t, 0.02f) + d * 0.05f }, new[] { 0.17f, 0.19f, 0.18f }, new[] { d, d, d }, k.Vary(CampKit.Mul(c.bark, 0.8f), 0.15f), k.Vary(c.bark, 0.15f), CampKit.Pole, 0.16f, 0.03f, 0.05f, false, false, 0.5f);
                    }
                    break;
            }
        }

        // ---------------------------------------------------------------- roofs
        /// <summary>Courses of bundles (or leaves, or bark) from the eave up, each lying over the one below.</summary>
        void Courses(float eave, float spacing, float length, float wide, Action<float, float, float, float, int, int> lay)
        {
            float top = roofLen - 0.05f; int nc = Mathf.Max(2, Mathf.RoundToInt(top / spacing));
            for (int j = 0; j < nc; j++)
            {
                float s0 = top * j / nc; float pr = 0f; { var a0 = RoofP(0f, s0); var a1 = RoofP(3.14159f, s0); pr = (a0 - a1).magnitude * 0.5f; }
                int nb = Mathf.Max(6, Mathf.RoundToInt(6.283f * pr / wide));
                for (int q = 0; q < nb; q++)
                {
                    float a = (q + 0.5f * (j % 2) + k.R(-0.25f, 0.25f)) / nb * 6.283f, dl = AtDoor(a, 0.95f);
                    float low = s0 - (j == 0 ? eave : 0.09f) - k.R(0f, 0.04f + 0.12f * h.shag), dz = DoorTop(a);
                    if (dl > 0.02f && low < dz) low = Mathf.Lerp(low, dz + k.R(-0.04f, 0.05f), dl);
                    float hi = Mathf.Min(Mathf.Max(s0, low) + length * k.R(0.85f, 1.15f), roofLen);
                    if (hi - low < 0.12f) continue;
                    if (InOpen(a, 0.06f) && low < OpenTo - 0.08f) continue;
                    lay(a, low, hi, 6.283f * pr / nb, j, nc);
                }
            }
        }

        /// <summary>How far up the roof the entrance reaches at angle a (0 where it stands wholly in the wall).</summary>
        float DoorTop(float a)
        {
            if (DoorH + 0.12f < wallH - h.eave) return -9f;
            float s = -h.eave - 0.05f; while (s < roofLen * 0.7f && RoofP(0f, s).z < DoorH + 0.06f) s += 0.04f;
            return Mathf.Lerp(-h.eave - 0.05f, s, Mathf.Sqrt(Mathf.Clamp01(1f - Mathf.Pow(Mathf.Abs(Mathf.Sin(a)) * Plan(a) / (DoorW * 1.5f), 2f))));
        }

        void Thatch(float eave, Color body)
        {
            if (far) return;
            Courses(eave, 0.25f, 0.52f, 0.165f, (a, low, hi, w, j, nc) =>
            {
                float skew = k.R(-0.05f, 0.05f), thick = 0.05f + 0.03f * h.shag, tone = Mathf.Lerp(0.82f, 1.06f, j / (float)nc);
                var p = new Vector3[4]; var n = new Vector3[4]; var ww = new float[4];
                float wr0 = PlanAt(low), hw = w * k.R(0.6f, 0.82f);
                for (int i = 0; i < 4; i++)
                {
                    float t = i / 3f, s = Mathf.Lerp(hi, low, t), aa = a + skew * t;
                    n[i] = RoofN(aa, s); p[i] = RoofP(aa, s, 0.012f + thick * t); if (s < 0f) p[i] += Up * (0.35f * s) - CampKit.Dir(aa) * (-0.3f * s);
                    ww[i] = hw * Mathf.Clamp(PlanAt(s) / Mathf.Max(0.05f, wr0), 0.3f, 1f) * (0.8f + 0.25f * t);
                }
                var cc = k.Vary(CampKit.Mul(body, tone), 0.16f, 0.05f); if (k.R() < 0.09f) cc = Color.Lerp(cc, CampKit.Mul(c.earth, 0.8f), 0.22f);   // an old, rotted bundle
                k.Strip(p, ww, n, CampKit.Mul(cc = Mended(cc, a, low), 0.62f), CampKit.Mul(cc, 1.1f), CampKit.Straw, 0.42f, k.R(0.02f, 0.05f + 0.1f * h.shag), k.R(0.02f, 0.05f + 0.1f * h.shag), false, false, 0.36f);
            });
            int stray = (int)(R * 6.28f / 0.09f * (0.4f + h.shag));
            for (int q = 0; q < stray; q++)
            {   // stems hanging loose out of the eave
                float a = k.R() * 6.283f; if (AtDoor(a, 1.3f) > 0f || InOpen(a, 0.05f)) continue; var d = CampKit.Dir(a);
                var p = RoofP(a, -eave * k.R(0.4f, 0.9f), 0.05f); float L = k.R(0.08f, 0.2f); var e = p + d * (L * k.R(0.05f, 0.45f)) - Up * L + new Vector3(-d.y, d.x, 0f) * k.R(-0.05f, 0.05f);
                k.Stem(p, Vector3.Lerp(p, e, 0.5f) + d * 0.012f, e, k.R(0.005f, 0.01f), k.Vary(body, 0.2f));
            }
        }

        float PlanAt(float s) { var p = RoofP(1.571f, Mathf.Max(0f, s)); var q = RoofP(-1.571f, Mathf.Max(0f, s)); return (p - q).magnitude * 0.5f; }

        void Leaves(float eave)
        {
            if (far) return;
            Courses(eave + 0.05f, 0.23f, 0.5f, 0.24f, (a, low, hi, w, j, nc) =>
            {
                float sz = k.R(0.7f, 1.3f), skew = k.R(-0.22f, 0.22f) * (0.5f + 0.5f * h.shag); hi = low + (hi - low) * Mathf.Lerp(1f, sz, 0.5f);
                var p = new Vector3[5]; var n = new Vector3[5]; float curl = k.R(-0.02f, 0.12f), hw = Mathf.Clamp(w * 0.62f * sz, 0.07f, 0.2f);
                for (int i = 0; i < 5; i++)
                {
                    float t = i / 4f, s = Mathf.Lerp(hi, low, t), aa = a + skew * (t - 0.4f) / Mathf.Max(0.35f, PlanAt(s));
                    n[i] = RoofN(aa, s); p[i] = RoofP(aa, s, 0.015f + 0.06f * t + curl * t * t * t); if (s < 0f) p[i] += Up * (0.5f * s) - CampKit.Dir(aa) * (-0.45f * s);
                }
                var cc = k.Vary(c.leaf, 0.2f, 0.06f); if (k.R() < 0.17f) cc = Color.Lerp(cc, new Color(0.62f, 0.45f, 0.25f), k.R(0.4f, 0.85f));      // dried ones
                k.Strip(p, new[] { hw * 0.3f, hw * 0.86f, hw, hw * 0.8f, hw * 0.42f }, n, CampKit.Mul(cc, 0.6f), CampKit.Mul(cc, 1.12f), CampKit.Leaf, -0.26f, hw * 0.7f, 0f, true);
            });
        }

        void Bark(float eave)
        {
            if (!far)
                Courses(eave, 0.42f, 0.72f, 0.36f, (a, low, hi, w, j, nc) =>
                {
                    var p = new Vector3[4]; var n = new Vector3[4]; var ww = new float[4]; float hw = w * k.R(0.55f, 0.72f), skew = k.R(-0.06f, 0.06f), warp = k.R(0f, 0.05f), r0 = PlanAt(low);
                    for (int i = 0; i < 4; i++) { float t = i / 3f, s = Mathf.Lerp(hi, low, t); n[i] = RoofN(a, s); p[i] = RoofP(a + skew * t, s, 0.015f + 0.05f * t + warp * t * t); ww[i] = hw * Mathf.Clamp(PlanAt(s) / Mathf.Max(0.05f, r0) + 0.1f, 0.35f, 1f); }
                    var cc = Mended(k.Vary(c.bark, 0.2f, 0.06f), a, low); k.Strip(p, ww, n, CampKit.Mul(cc, 0.65f), CampKit.Mul(cc, 1.08f), CampKit.Pole, 0.13f, k.R(0.01f, 0.07f), k.R(0.01f, 0.07f), false, false, 0.55f);
                });
            int np = far ? 5 : 9;
            for (int q = 0; q < np; q++)
            {   // poles laid over the bark to hold it down
                float a = (q + 0.5f) / np * 6.283f + k.R(-0.1f, 0.1f); if (AtDoor(a, 1.2f) > 0.2f || InOpen(a, 0f)) continue; var p = new Vector3[5]; float a1 = a + k.R(-0.12f, 0.12f);
                for (int i = 0; i < 5; i++) p[i] = RoofP(Mathf.Lerp(a, a1, i / 4f), Mathf.Lerp(-eave - 0.02f, roofLen * 0.94f, i / 4f), 0.12f);
                if (wallH < 0.05f) p[0].z = -0.05f;
                k.Tube(p, f => 0.033f - 0.012f * f, far ? 4 : 6, k.Vary(c.pole, 0.12f), CampKit.Pole, new Color(0.76f, 0.63f, 0.46f), 0.9f, 0.12f);
            }
        }

        static readonly Color Soil = new Color(0.235f, 0.17f, 0.125f);
        const float OpenA = 1.42f, OpenW = 0.5f; float OpenTo => roofLen * 0.7f;
        /// <summary>In the side stripped for new roofing (kind 1)?</summary>
        bool InOpen(float a, float m) => open && Mathf.Abs(Mathf.DeltaAngle(a * Mathf.Rad2Deg, OpenA * Mathf.Rad2Deg)) * Mathf.Deg2Rad < OpenW - m;

        /// <summary>What a turf roof's green is at (a, s): deeper at the foot, paler at the crown, dry in broad patches.</summary>
        Color TurfC(float a, float s)
        {
            float t = Mathf.Clamp01(s / roofLen), g = CampKit.N(Mathf.Cos(a) * 1.25f + no + 9f, Mathf.Sin(a) * 1.25f + s * 0.9f);
            var cc = c.boneFrame ? Color.Lerp(new Color(0.265f, 0.41f, 0.275f), new Color(0.42f, 0.53f, 0.325f), t) : Color.Lerp(new Color(0.235f, 0.33f, 0.2f), new Color(0.35f, 0.42f, 0.24f), t);
            cc = Color.Lerp(cc, c.turf, 0.2f); cc = Color.Lerp(cc, new Color(0.405f, 0.4f, 0.225f), age * (c.boneFrame ? 0.85f : 0.2f) * Mathf.Lerp(0.6f, 1f, t)); if (h.crown == HutCrown.SmokeHole) cc = Color.Lerp(cc, new Color(0.2f, 0.18f, 0.14f), 0.8f * Sm(0.6f, 0.95f, t)); cc = Color.Lerp(cc, new Color(0.60f, 0.54f, 0.35f), (c.boneFrame ? 0.6f : 0.2f) * Sm(0.08f, 0.32f, g)); return CampKit.Mul(cc, 1f + 0.4f * CampKit.N(Mathf.Cos(a) * 2.3f - no, Mathf.Sin(a) * 2.3f + s));
        }

        /// <summary>Turf: cut sods laid in thick steps, their soil showing at each edge, the grass still growing on them in soft
        /// broad clumps; where it's cold and wooded, all gone to cushions of moss.</summary>
        void Turf(float eave)
        {
            bool moss = !c.boneFrame; float up = -Mathf.Min(eave, 0.06f); int nt = moss ? 1 : Mathf.Max(3, Mathf.RoundToInt(roofLen / 0.46f)); float th = moss ? 0.1f : 0.125f, dt = (roofLen - up) / nt;
            float S0(int j, float a) => up + j * dt + (j == 0 ? 0.02f : 0.09f) * CampKit.N(Mathf.Cos(a) * 2.2f + j * 5f + no, Mathf.Sin(a) * 2.2f) * 2f;
            float Lo(int j, float a) { float s = S0(j, a); if (AtDoor(a, 1.1f) > 0.02f) s = Mathf.Max(s, Mathf.Lerp(s, DoorTop(a) + 0.02f, AtDoor(a, 1.1f))); return s; }
            float Lift(int j, float a, float s) { float t = Mathf.Clamp01((s - S0(j, a)) / dt); return Mathf.Lerp(th * (0.85f + 0.6f * CampKit.N(a * 2.5f + j, no)), moss ? 0.08f : 0.03f, t); }
            float Ro(float u) => open ? OpenA + OpenW + u * (6.28319f - 2f * OpenW) : u * 6.28319f;
            // moss grown over it in soft low swells, 0 in the hollows between, 1 on their crowns
            float Swell(float a, float s) { float x = Mathf.Cos(a) * PlanAt(s), y = Mathf.Sin(a) * PlanAt(s); return Sm(-0.14f, 0.2f, CampKit.N(x * 3.2f + no, y * 3.2f - no) + 0.3f * CampKit.N(x * 7f - no, y * 7f)); }
            for (int j = 0; j < nt; j++)
            {
                int jj = j; float hiS = Mathf.Min(roofLen, up + (j + 1) * dt + 0.1f); bool cut = open && up + (j + 1) * dt < OpenTo + 0.2f; float A(float u) => cut ? Ro(u) : u * 6.28319f;
                if (far || moss)
                {
                    k.Surface((u, v) => { float a = A(u), l = Mathf.Min(Lo(jj, a), hiS), s = Mathf.Lerp(l, hiS, v); return RoofP(a, s, Lift(jj, a, s) + (far ? 0f : 0.085f * Swell(a, s) * Sm(0f, 0.12f, v))); }, far ? 14 : 84, far ? 2 : 22, (u, v) => { float s = up + (jj + v) * dt, w = far ? 0.5f : Swell(A(u), s); return Color.Lerp(CampKit.Mul(TurfC(A(u), s), (0.85f + 0.15f * v) * (0.76f + 0.36f * w)), new Color(0.32f, 0.43f, 0.2f), 0.2f + 0.35f * w); }, CampKit.Turf, 32f, 9f, p => new Vector3(p.x, p.y, 0.3f));
                    k.Surface((u, v) => { float a = A(u), l = Mathf.Min(Lo(jj, a), hiS); return Vector3.Lerp(RoofP(a, l, Lift(jj, a, l)), RoofP(a, l + 0.03f, -0.03f), v); }, far ? 14 : 44, 1, (u, v) => CampKit.Mul(Soil, 1.12f - 0.45f * v), CampKit.Earth, 7f, 0.15f, p => new Vector3(p.x, p.y, -0.4f * p.magnitude));
                    if (far) continue;
                    for (int q = 0; q < 46; q++) { float a = (q + k.R(-0.3f, 0.3f)) / 46f * 6.283f; if (InOpen(a, 0f)) continue; float l = Lo(0, a); Fringe(RoofP(a, l, Lift(0, a, l) - 0.01f), RoofN(a, l), (CampKit.Dir(a) - Up * 0.5f).normalized, TurfC(a, l)); }
                    continue;
                }
                // each sod its own thick slab: a rounded lip of cut soil at its lower edge, the grass on top, joints staggered
                int nb = Mathf.Max(4, Mathf.RoundToInt(6.283f * Mathf.Max(0.12f, PlanAt(up + (j + 0.3f) * dt)) * (1f + 0.3f * ridge) / 0.62f)); float off = 0.5f * (j % 2) + k.R(-0.1f, 0.1f), sumW = 0f; var wd = new float[nb]; var jo = new float[nb]; for (int q = 0; q < nb; q++) { sumW += wd[q] = k.R(0.62f, 1.5f); jo[q] = k.R() < 0.55f ? 0.12f : k.R(0.6f, 1f); }
                float at = off / nb * 6.283f;
                for (int q = 0; q < nb; q++)
                {
                    float ww = wd[q] / sumW * 6.283f, am = at + ww * 0.5f, w2 = ww * 0.51f, jl = jo[q], jr = jo[(q + 1) % nb]; at += ww; float sag = k.R(-0.035f, 0.03f), dry = k.R() < 0.16f ? k.R(0.25f, 0.6f) : 0f, tk = 0.115f * k.R(0.8f, 1.2f), tilt = k.R(-0.03f, 0.03f), tone = k.R(0.93f, 1.07f), fresh = age > 0.4f && k.R() < 0.28f ? k.R(0.5f, 0.85f) : 0f; if (cut && InOpen(am, -w2 * 0.5f)) continue; float mid = up + (j + 0.5f) * dt;
                    Vector3 P(float u, float v)
                    {
                        float x = 2f * u - 1f, e = Mathf.Pow(Mathf.Abs(x), 11f) * (x < 0f ? jl : jr), a = am + x * w2, l = Mathf.Min(Lo(jj, am) * 0.7f + Lo(jj, a) * 0.3f + sag + tilt * x + 0.07f * e, hiS - 0.05f); if (AtDoor(a, 1.1f) > 0.02f) l = Mathf.Min(Mathf.Max(l, Lo(jj, a)), hiS - 0.05f);
                        float t = v < 0.4f ? 0f : (v - 0.4f) / 0.6f, f = v < 0.4f ? Mathf.Sin(v / 0.4f * 1.5708f) : 1f, th2 = tk * (1f - 0.55f * e);       // (the lip: up its rounded front, then back along the top)
                        float s = v < 0.4f ? l + 0.05f * (1f - Mathf.Cos(v / 0.4f * 1.5708f)) - 0.02f * f : Mathf.Lerp(l + 0.03f, hiS, t);
                        return RoofP(a, s, Mathf.Lerp(-0.03f, th2, f) * Mathf.Lerp(1f, 0.38f, t) + 0.02f * CampKit.N(a * 6f, s * 6f + no));
                    }
                    k.Surface(P, 8, 7, (u, v) => { float x = Mathf.Abs(2f * u - 1f), oj = u < 0.5f ? jl : jr; var g = CampKit.Mul(TurfC(am + (2f * u - 1f) * w2, mid + (v - 0.5f) * dt), tone * (0.97f + 0.08f * Sm(0.3f, 0.6f, v))); g = Color.Lerp(Color.Lerp(g, new Color(0.52f, 0.47f, 0.3f), dry), new Color(0.32f, 0.4f, 0.21f), fresh); g = Color.Lerp(g, new Color(0.33f, 0.255f, 0.15f), 0.4f * oj * Sm(0.9f, 1f, x)); return Color.Lerp(CampKit.Mul(Soil, 0.95f + 0.5f * v), g, Sm(0.13f, 0.27f, v + 0.12f * CampKit.N(u * 9f + q, j))); }, CampKit.Turf, 1.35f, 1.25f, p => new Vector3(p.x, p.y, 0.3f));
                    for (int b = 0; b < 7; b++)
                    {   // the grass hanging over its lip, in clumps of the sod's own colour
                        float u = (b + k.R(0.1f, 0.9f)) / 7f, v = k.R(0.26f, 0.38f), a = am + (2f * u - 1f) * w2; var n = RoofN(a, mid); Fringe(P(u, v) - n * 0.02f, n, (n * 0.45f + CampKit.Dir(a) * 0.8f - Up).normalized, CampKit.Mul(Color.Lerp(TurfC(a, mid), new Color(0.52f, 0.47f, 0.3f), dry), tone));
                    }
                }
            }
            if (far) return;
            for (int q = 0; q < (moss ? 16 : 11); q++)
            {   // tufts gone to seed, a few with a small flower
                float a = k.R() * 6.283f, s = roofLen * k.R(0.12f, 0.9f); if (AtDoor(a, 1.2f) > 0f || InOpen(a, -0.1f)) continue; var n = (RoofN(a, s) + Up).normalized; var b = RoofP(a, s, 0.05f);
                for (int j = 0; j < 4; j++) { var t = (n + new Vector3(k.R(-0.5f, 0.5f), k.R(-0.5f, 0.5f), 0f)).normalized; float L = k.R(0.12f, 0.2f); k.Stem(b, b + t * L * 0.6f, b + t * L + CampKit.Dir(a) * 0.03f, 0.012f, k.Vary(Color.Lerp(TurfC(a, s * 0.5f), new Color(0.5f, 0.5f, 0.28f), 0.4f), 0.1f), CampKit.Stone); if (j == 0 && q % 3 == 0) k.Blob(b + t * L, new Vector3(0.02f, 0.02f, 0.014f), 0f, q % 2 == 0 ? new Color(0.74f, 0.58f, 0.28f) : new Color(0.76f, 0.70f, 0.72f), CampKit.Plain, 0.2f, true); }
            }
        }

        /// <summary>A little tuft of short soft grass at p, growing out along `d`.</summary>
        void Fringe(Vector3 p, Vector3 n, Vector3 d, Color cc)
        {
            var s = Vector3.Cross(d, n).normalized;
            for (int i = 0; i < 5; i++)
            {
                var o = p + s * ((i - 2f) * 0.022f + k.R(-0.01f, 0.01f)); var t = (d + s * k.R(-0.45f, 0.45f) + n * k.R(-0.1f, 0.35f)).normalized; float L = k.R(0.07f, 0.145f); var c1 = k.Vary(cc, 0.07f, 0.02f);
                k.Strip(new[] { o, o + t * (L * 0.75f) }, new[] { 0.014f, 0.013f }, new[] { n, n }, CampKit.Mul(c1, 0.94f), CampKit.Mul(c1, 1.05f), CampKit.Stone, 0f, L * 0.3f, 0f, true);
            }
        }

        /// <summary>A cut sod lying flat at p: squared, its soil showing round the sides, its grass on top.</summary>
        void Slab(Vector3 p, float yaw, float lx, float ly, float th, Color grass)
        {
            float o = k.R() * 20f; var ax = CampKit.Dir(yaw); var ay = CampKit.Dir(yaw + 1.5708f);
            Vector3 P(float u, float v)
            {
                float a = u * 6.28319f, cx = Mathf.Cos(a), cy = Mathf.Sin(a), rr = Mathf.Pow(Mathf.Pow(Mathf.Abs(cx), 6f) + Mathf.Pow(Mathf.Abs(cy), 6f), -1f / 6f) * (1f + 0.12f * CampKit.N(cx * 2f + o, cy * 2f)), t = v < 0.45f ? 1f : 1f - (v - 0.45f) / 0.55f;
                return p + ax * (cx * rr * lx * t) + ay * (cy * rr * ly * t) + Up * (th * (v < 0.45f ? v / 0.45f : 1f + 0.12f * (1f - t * t)) + 0.02f * CampKit.N(cx * t * 2f + o, cy * t * 2f));
            }
            k.Surface(P, 20, 6, (u, v) => v < 0.4f ? CampKit.Mul(Soil, 1.1f + 0.6f * v) : CampKit.Mul(grass, 0.88f + 0.2f * v), CampKit.Turf, 1.4f, 0.8f, q => (q - p) + Up * 0.02f);
        }

        /// <summary>The side being roofed again: ribs and withies bare, the dark of the room behind, what's to go on lying below it.</summary>
        void Stripped(Color body, int layer)
        {
            k.Surface((u, v) => CampKit.Dir(u * 6.28319f) * (Plan(u * 6.28319f) * 0.95f * v) + Up * 0.03f, far ? 8 : 16, 2, (u, v) => CampKit.Mul(c.straw, 0.5f), CampKit.Straw, 4f, 1f, _ => Up);
            int n = far ? 3 : 6; for (int q = 0; q < n; q++) { float a = OpenA + OpenW * Mathf.Lerp(-0.98f, 0.98f, q / (n - 1f)); var p = new Vector3[6]; for (int i = 0; i < 6; i++) p[i] = RoofP(a, Mathf.Lerp(wallH < 0.05f ? 0f : -h.eave * 0.7f, OpenTo + 0.25f, i / 5f), -0.01f); if (wallH < 0.05f) p[0].z = -0.05f; k.Tube(p, f => 0.032f - 0.01f * f, far ? 4 : 6, k.Vary(c.pole, 0.12f), CampKit.Pole, new Color(0.76f, 0.63f, 0.46f), 0.9f, 0.12f); }
            for (int r = 0; r < (far ? 2 : 5); r++) { var p = new Vector3[8]; float s = OpenTo * (r + 0.4f) / (far ? 2f : 5f); for (int i = 0; i < 8; i++) p[i] = RoofP(OpenA + OpenW * Mathf.Lerp(-1.12f, 1.12f, i / 7f), s + 0.03f * Mathf.Sin(i * 1.9f + r), 0.02f + 0.02f * (i % 2)); k.Tube(p, _ => 0.016f, 4, k.Vary(c.pole, 0.15f), CampKit.Pole, null, 0.8f); }
            if (far) return;
            var o = CampKit.Dir(OpenA); var t = CampKit.Dir(OpenA + 1.571f); float d = Plan(OpenA) + 0.62f;
            for (int q = 0; q < 7; q++)
            {   // sods, or bundles, stacked ready
                var p = o * (d + 0.1f * (q % 2)) + t * ((q % 4 - 1.5f) * 0.27f) + Up * (0.06f + 0.11f * (q / 4)); if (q >= 4) p += t * 0.13f;
                if (c.roof == HutRoof.Turf) { float ya = OpenA + k.R(-0.25f, 0.25f); Slab(p - Up * 0.05f, ya, 0.25f, 0.17f, 0.095f, Color.Lerp(TurfC(q, 0.5f), new Color(0.45f, 0.42f, 0.25f), 0.35f)); }
                else k.Strip(new[] { p - o * 0.28f + Up * 0.03f, p + Up * 0.05f, p + o * 0.3f }, new[] { 0.09f, 0.1f, 0.13f }, new[] { Up, Up, Up }, CampKit.Mul(body, 0.8f), k.Vary(body, 0.12f), layer, 0.6f, 0.08f, 0.05f);
            }
            var b0 = o * (d + 0.15f) - t * 0.75f; k.Stick(b0, RoofP(OpenA - OpenW * 0.8f, OpenTo * 0.75f, 0.05f), 0.036f, c.pole, false, 0.015f, 1f); var b1 = o * (d + 0.15f) - t * 0.42f; k.Stick(b1, RoofP(OpenA - OpenW * 0.35f, OpenTo * 0.75f, 0.05f), 0.036f, c.pole, false, 0.015f, 1f);
            for (int q = 1; q < 5; q++) { float f = q / 5f; k.Stick(Vector3.Lerp(b0, RoofP(OpenA - OpenW * 0.8f, OpenTo * 0.75f, 0.05f), f) - t * 0.05f, Vector3.Lerp(b1, RoofP(OpenA - OpenW * 0.35f, OpenTo * 0.75f, 0.05f), f) + t * 0.05f, 0.022f, c.pole, false, 0.01f, 0f); }     // a ladder
        }

        /// <summary>Earth banked up round the foot, grown over, that the lowest stones sit in: no hut just stands on the ground.</summary>
        void Bank()
        {
            if (!far) for (int q = 0; q < 6; q++)
            {   // great footing stones, half sunk
                float a = (q + k.R(0.1f, 0.9f)) / 6f * 6.283f; if (AtDoor(a, 1.7f) > 0f) continue; float s = k.R(0.17f, 0.28f); var p = (wallH > 0.05f ? WallP(a, 0f) : RoofP(a, 0f)) + CampKit.Dir(a) * 0.13f; p.z = 0.05f; k.Blob(p, new Vector3(0.15f, s, k.R(0.1f, 0.15f)), a, Color.Lerp(CampKit.Mul(c.stone, 0.85f), c.earth, k.R(0.1f, 0.4f)), CampKit.Stone, 0.3f);
            }
            float top = c.wall == HutWall.Stone ? 0.17f : 0.12f; Vector3 Ft(float a) => wallH > 0.05f ? WallP(a, 0f) : RoofP(a, 0f);
            float W(float a) => 0.36f * (1f + 0.9f * CampKit.N(Mathf.Cos(a) * 2f - no, Mathf.Sin(a) * 2f));
            k.edge = (u, v) => (1f - v) * 0.42f;
            k.Surface((u, v) => { float a = u * 6.28319f, d = 1f - AtDoor(a, 1.5f), e = 1f - Sm(0f, 1f, v); var p = Ft(a) + CampKit.Dir(a) * Mathf.Lerp(-0.05f, W(a), v); p.z = (top * (1f + 0.8f * CampKit.N(a * 3f, no)) * e + 0.012f) * d - 0.03f * (1f - d); return p; }, far ? 14 : 44, far ? 1 : 4, (u, v) => { float g = CampKit.N(u * 15f + no, v * 1.6f); return Color.Lerp(CampKit.Mul(c.earth, 0.72f + 0.3f * v), CampKit.Mul(c.turf, 0.85f), 0.8f * Sm(-0.02f, 0.18f, g) * (1f - Sm(0.35f, 0.85f, v))); }, CampKit.Earth, 9f, 0.4f, _ => Up);
            k.edge = null;
        }

        /// <summary>A lean-to: a roof of what they roof with on a ridge pole between two forked posts, open at the front, a bed under it.</summary>
        void LeanTo()
        {
            const float Hw = 1.12f; float zt = 1.3f * Mathf.Min(1.08f, h.size + 0.05f), xb = -1.2f, xt = 0.55f; var dn = new Vector3(zt, 0f, xt - xb).normalized; dn = new Vector3(-dn.x, 0f, dn.z); bool turf = c.roof == HutRoof.Turf, hide = c.roof == HutRoof.Hide;
            Vector3 P(float y, float t, float l = 0f) => new Vector3(Mathf.LerpUnclamped(xb, xt, t), y * (1f - 0.08f * Mathf.Clamp01(t)), Mathf.LerpUnclamped(0f, zt, t) - 0.09f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(t)) * (1f + 0.5f * Mathf.Sin(y * 3f + no)) - 0.11f * Mathf.Clamp01(t) * (1f - y * y / (Hw * Hw))) + dn * (l + 0.04f);
            int layer = c.roof == HutRoof.Grass || c.roof == HutRoof.Reed ? CampKit.Straw : c.roof == HutRoof.Leaf ? CampKit.Leaf : hide ? CampKit.Hide : c.roof == HutRoof.Bark ? CampKit.Pole : c.roof == HutRoof.Clay ? CampKit.Straw : CampKit.Stone; Color body = c.roof == HutRoof.Grass ? c.straw : c.roof == HutRoof.Reed ? c.reed : c.roof == HutRoof.Leaf ? c.leaf : hide ? c.hide : c.roof == HutRoof.Bark ? c.bark : c.roof == HutRoof.Clay ? c.straw : c.turf;
            foreach (float s in new[] { -1f, 1f })
            {
                k.Stick(new Vector3(xt + 0.04f, s * (Hw - 0.12f), -0.1f), new Vector3(xt, s * (Hw - 0.14f), zt + 0.02f), 0.048f, c.pole, far, 0.03f, 0.6f); k.Stick(new Vector3(xt, s * (Hw - 0.14f), zt - 0.1f), new Vector3(xt + 0.1f, s * (Hw - 0.1f), zt + 0.2f), 0.03f, c.pole, far, 0f, 0f);
                if (!far) k.Lash(new Vector3(xt, s * (Hw - 0.14f), zt - 0.02f), Up, 0.056f, c.cord, 0.1f, 5f, 0.011f);
            }
            k.Tube(new[] { new Vector3(xt - 0.02f, -Hw - 0.2f, zt + 0.02f), new Vector3(xt - 0.02f, -Hw * 0.5f, zt - 0.07f), new Vector3(xt - 0.02f, 0f, zt - 0.1f), new Vector3(xt - 0.02f, Hw * 0.5f, zt - 0.07f), new Vector3(xt - 0.02f, Hw + 0.22f, zt + 0.03f) }, f => 0.05f - 0.01f * f, far ? 4 : 8, c.pole, CampKit.Pole, new Color(0.7f, 0.52f, 0.33f), 0.9f, 0.14f);       // (the ridge sags)
            for (int q = 0; q < (far ? 3 : 6); q++) { float y = Mathf.Lerp(-Hw + 0.06f, Hw - 0.06f, q / (far ? 2f : 5f)); k.Stick(P(y, -0.02f, -0.1f), P(y, 1.1f, -0.1f), 0.034f, CampKit.Mul(c.pole, 1.1f), far, 0.01f, 0.3f); if (!far && q < 5) k.Stick(P(-Hw, 0.14f + q * 0.18f, -0.075f), P(Hw, 0.15f + q * 0.18f, -0.075f), 0.016f, c.pole, far, 0.015f, 0.3f); }
            k.Surface((u, v) => P((u - 0.5f) * 2f * Hw, v * 1.05f, hide ? 0.02f - 0.05f * Mathf.Abs(Mathf.Sin(u * 9.4f)) * Mathf.Sin(3.14f * v) : 0f), far ? 4 : 14, far ? 3 : 8, (u, v) => CampKit.Mul(turf ? TurfC(u * 3f, v) : body, hide ? 0.85f + 0.15f * v : 0.65f), layer, 2.4f, 2f, p => dn);
            k.Surface((u, v) => P((u - 0.5f) * 2f * Hw, v * 1.05f, -0.03f), far ? 4 : 10, far ? 2 : 4, (u, v) => CampKit.Mul(turf ? c.straw : body, (turf ? 0.62f : 0.7f) - 0.18f * v), turf ? CampKit.Straw : layer, 5f, 2f, p => -dn);       // (from below: the thatch the light comes through)
            foreach (float s in new[] { -1f, 1f })
            {   // its sides closed with brush woven up to the slope
                for (int q = 0; q < (far ? 2 : 6); q++) { float t = (q + 0.6f) / (far ? 2f : 6f) * 0.82f, x = Mathf.Lerp(xb, xt, t), z = zt * t - 0.06f; k.Stick(new Vector3(x, s * (Hw - 0.05f), -0.05f), new Vector3(x, s * (Hw - 0.1f), z), 0.022f, c.pole, far, 0.03f, 0.3f); }
                for (int r = 0; r < (far ? 2 : 11); r++) { float z = 0.05f + r * (far ? 0.3f : 0.09f), x0 = Mathf.Lerp(xb, xt, (z + 0.08f) / zt), x9 = xt - k.R(0.25f, 0.5f); if (x9 - x0 < 0.15f) break; var pp = new Vector3[7]; for (int i = 0; i < 7; i++) pp[i] = new Vector3(Mathf.Lerp(x0, x9, i / 6f), s * (Hw - 0.07f) + 0.03f * (i % 2 == r % 2 ? 1f : -1f), z + k.R(-0.025f, 0.025f)); float pr = far ? 0.1f : k.R(0.018f, 0.036f); k.Tube(pp, f => pr * (1.1f - 0.4f * f), far ? 4 : 5, k.Vary(CampKit.Mul(c.pole, 0.95f), 0.18f), CampKit.Pole); }
            }
            if (!far && !hide)
            {
                if (turf)
                    for (int j = 0; j < 5; j++) for (int q = 0; q < 5; q++)
                    {   // the same sods as the huts
                        float t0 = j * 0.205f - 0.02f + k.R(-0.02f, 0.02f), t1 = t0 + 0.25f, y0 = Mathf.Lerp(-Hw - 0.05f, Hw + 0.05f, (q + (j % 2) * 0.5f - 0.25f) / 4.75f), y1 = Mathf.Min(Hw + 0.07f, y0 + 0.47f), tk = k.R(0.1f, 0.14f), tone = k.R(0.9f, 1.08f); y0 = Mathf.Max(-Hw - 0.07f, y0); if (y1 - y0 < 0.12f) continue; int jj = j, qq = q;
                        Vector3 S(float u, float v) { float x = Mathf.Abs(2f * u - 1f), e = Mathf.Pow(x, 11f), f = v < 0.4f ? Mathf.Sin(v / 0.4f * 1.5708f) : 1f, t = v < 0.4f ? t0 : Mathf.Lerp(t0, t1, (v - 0.4f) / 0.6f); return P(Mathf.Lerp(y0, y1, u), t + 0.03f * e, Mathf.Lerp(-0.02f, tk * (1f - 0.55f * e), f) * (v < 0.4f ? 1f : Mathf.Lerp(1f, 0.35f, (v - 0.4f) / 0.6f))); }
                        k.Surface(S, 8, 7, (u, v) => Color.Lerp(CampKit.Mul(Soil, 1f + 0.4f * v), CampKit.Mul(TurfC(qq * 0.5f + u * 0.5f, jj * 0.3f + v * 0.3f), tone), Sm(0.13f, 0.27f, v)), CampKit.Turf, 1.1f, 1.1f, _ => dn);
                        for (int b = 0; b < 6; b++) { float u = (b + k.R(0.1f, 0.9f)) / 6f, v = k.R(0.27f, 0.38f); Fringe(S(u, v) - dn * 0.02f, dn, (dn * 0.45f + new Vector3(-0.8f, 0f, -0.7f)).normalized, CampKit.Mul(TurfC(qq * 0.5f + u * 0.5f, jj * 0.3f), tone)); }
                    }
                float wd = turf ? 9f : layer == CampKit.Leaf ? 0.2f : layer == CampKit.Pole ? 0.32f : 0.17f, dv = turf ? 0.17f : 0.16f;
                for (float t = 0f; t < 0.98f && !turf; t += dv)
                    for (float y = -Hw - 0.02f; y < Hw + 0.05f; y += wd * k.R(0.8f, 1.05f))
                    {
                        float lo = t - k.R(0.02f, 0.07f), hi = Mathf.Min(1.07f, t + dv * k.R(1.6f, 2.1f)), sk = k.R(-0.06f, 0.06f); if (t == 0f) lo = -0.02f; var cc = k.Vary(turf ? TurfC(y * 2f, t * roofLen) : body, 0.16f, 0.04f); if (layer == CampKit.Leaf && k.R() < 0.17f) cc = new Color(0.62f, 0.45f, 0.25f); float hw = wd * k.R(0.6f, 0.75f);
                        k.Strip(new[] { P(y, hi, 0.02f), P(y + sk * 0.5f, (hi + lo) * 0.5f, 0.05f), P(y + sk, lo, 0.085f) }, layer == CampKit.Leaf ? new[] { hw * 0.4f, hw, hw * 0.6f } : new[] { hw * 0.8f, hw, hw }, new[] { dn, dn, dn }, CampKit.Mul(cc, 0.72f), CampKit.Mul(cc, 1.08f), layer, layer == CampKit.Leaf ? -0.25f : 0.28f, 0.08f, 0.05f, layer == CampKit.Leaf, false, turf ? 0.9f : layer == CampKit.Pole ? 0.55f : 0.36f, turf);
                    }
            }
            for (int q = 0; q < (far ? 2 : 4); q++) { float y = Mathf.Lerp(-Hw + 0.2f, Hw - 0.2f, q / (far ? 1f : 3f)); k.Stick(P(y - 0.1f, -0.02f, 0.13f), P(y + 0.08f, 1.02f, 0.1f), 0.026f, c.pole, far, 0.02f, 0.3f); }          // poles to hold it down
            for (int q = 0; q < (far ? 4 : 9); q++) k.Blob(new Vector3(xb - 0.06f, Mathf.Lerp(-Hw, Hw, q / (far ? 3f : 8f)), 0.05f), new Vector3(0.12f, 0.15f, 0.09f) * k.R(0.65f, 1.25f), k.R(-0.4f, 0.4f), Color.Lerp(c.stone, c.earth, k.R(0f, 0.35f)), CampKit.Stone, 0.28f, far);
            // under it: a bed of grass with a skin (or leaves) over it, what they carry, a small cold fire
            k.Surface((u, v) => { float a = u * 6.28319f, r = v * (1f + 0.15f * Mathf.Sin(a * 3f + no)); return new Vector3(-0.12f + Mathf.Cos(a) * 0.5f * r, Mathf.Sin(a) * 0.82f * r, 0.1f * (1f - v * v) + 0.03f * CampKit.N(u * 9f, v * 4f) + 0.01f); }, far ? 8 : 20, far ? 2 : 4, (u, v) => CampKit.Mul(c.straw, 0.9f - 0.25f * v), CampKit.Straw, 4f, 0.8f, _ => Up);
            if (far) return;
            if (c.diet.y + c.diet.z > 0.3f || hide) k.Surface((u, v) => { float x = -0.1f + (u - 0.5f) * 0.7f, y = -0.1f + (v - 0.5f) * 0.95f; return new Vector3(x + 0.03f * Mathf.Sin(v * 11f), y + 0.03f * Mathf.Sin(u * 9f), 0.125f - 0.09f * (x + 0.1f) * (x + 0.1f) * 4f * 0.5f - 0.06f * y * y + 0.012f * Mathf.Sin(u * 14f + v * 5f)); }, 8, 8, (u, v) => CampKit.Mul(c.hide, 1f), CampKit.Hide, 0.8f, 1f, _ => Up);
            for (int q = 0; q < 5; q++) { float g = k.R(0.05f, 0.09f); k.Blob(new Vector3(-0.35f + 0.13f * q, 0.92f + k.R(-0.05f, 0.05f), g), Vector3.one * g, 0f, q % 2 == 0 ? new Color(0.56f, 0.44f, 0.29f) : c.bark, CampKit.Leaf, 0.1f, true); }
            k.Litter(20, 0.5f, 1.3f, c.straw); k.Stick(new Vector3(0.62f, -1.12f, 0f), new Vector3(0.4f, -0.94f, 1.28f), 0.02f, c.pole, false, 0.01f, 0f);
            for (int q = 0; q < 12; q++) { float y = k.R(-Hw, Hw); var p = new Vector3(xb - 0.16f + k.R(-0.08f, 0.05f), y, 0f); for (int j = 0; j < 3; j++) { var t = (Up + CampKit.Dir(k.R() * 6.283f) * 0.4f).normalized; k.Stem(p, p + t * 0.08f, p + t * k.R(0.12f, 0.2f), 0.012f, k.Vary(c.turf, 0.15f)); } }
        }

        /// <summary>How far out the dark inside the door stands: just clear of whatever wall and roof is behind it.</summary>
        float Pane { get { float x = 0f; for (int i = 0; i <= 8; i++) x = Mathf.Max(x, WallOrRoofX(0.02f + DoorH * i / 8f)); return x + (c.roof == HutRoof.Turf || c.wall == HutWall.Stone ? 0.2f : 0.09f); } }
        /// <summary>The front of the entrance.</summary>
        float Front { get { if (front < 0f) front = Mathf.Max(WallOrRoofX(0.05f) + 0.05f + h.porch, Pane + 0.3f); return front; } }

        void HideRoof(float eave)
        {
            int np = 9; float a0 = 0.35f;
            Color[] skins = { c.hide, CampKit.Mul(c.hide, 0.82f), Color.Lerp(c.hide, c.bone, 0.3f), Color.Lerp(c.hide, new Color(0.42f, 0.3f, 0.24f), 0.5f) };
            var pick = new int[np]; for (int i = 0; i < np; i++) pick[i] = k.rng.Next(4);
            Vector3 P(float u, float v) { float a = u * 6.28319f, f = (a - a0) / 6.28319f * np; float sag = Mathf.Abs(Mathf.Sin(f * Mathf.PI)); return RoofP(a, Mathf.Lerp(-eave, roofLen * 0.97f, v), 0.03f - 0.1f * sag * Mathf.Sin(Mathf.PI * Mathf.Min(1f, v + 0.12f)) * (1f - v)); }
            Color Col(float u, float v) { float f = (u * 6.28319f - a0) / 6.28319f * np + 9f; int i = (int)f % np; float e = Mathf.Abs(f % 1f - 0.5f) * 2f; return CampKit.Mul(skins[pick[i]], (0.82f + 0.24f * v) * (1f - 0.22f * Sm(0.8f, 1f, e))); }
            k.Surface(P, far ? 18 : 72, far ? 4 : 10, Col, CampKit.Hide, 7f, roofLen / 1.1f, p => new Vector3(p.x, p.y, 0.3f));
            for (int q = 0; q < np; q++)
            {   // the ribs it's stretched over, standing out through the top; each seam laced up
                float a = a0 + q / (float)np * 6.28319f; var p = new Vector3[7]; for (int i = 0; i < 7; i++) p[i] = RoofP(a, Mathf.Lerp(-eave, roofLen * 0.95f, i / 6f), 0.035f);
                if (far) continue; if (AtDoor(a, 1.1f) > 0.3f) continue;
                if (c.boneFrame && wallH < 0.05f) k.Tube(p, f => 0.05f - 0.028f * f, 6, k.Vary(c.bone, 0.06f), CampKit.Stone, null, 0.8f, 0.1f);
                else for (int i = 1; i < 14; i++) { float s = roofLen * 0.85f * i / 14f; var m = RoofP(a, s, 0.045f); var t = (RoofP(a + 0.05f, s) - RoofP(a - 0.05f, s)).normalized; k.Tube(new[] { m - t * 0.045f, m + RoofN(a, s) * 0.012f, m + t * 0.045f }, _ => 0.008f, 3, c.cord, CampKit.Straw); }
            }
            int ns = far ? 9 : 17;
            for (int q = 0; q < ns; q++)
            {   // stones (or great bones) weighing its hem
                float a = (q + k.R(-0.2f, 0.2f)) / ns * 6.283f; if (AtDoor(a, 1.4f) > 0.1f) continue; var p = wallH < 0.05f ? RoofP(a, 0f) : WallP(a, 0f); p.z = 0.05f; p += CampKit.Dir(a) * 0.05f;
                if (c.boneFrame && q % 3 == 0) k.Bone(p + new Vector3(-Mathf.Sin(a), Mathf.Cos(a), 0f) * 0.26f, p - new Vector3(-Mathf.Sin(a), Mathf.Cos(a), 0f) * 0.26f, 0.055f, c.bone, far);
                else k.Blob(p, new Vector3(0.11f, 0.15f, 0.085f) * k.R(0.75f, 1.25f), a, c.stone, CampKit.Stone, 0.25f, far);
            }
        }

        /// <summary>A mud shell's ridges, pressed on by hand: they shed the rain, and are the way up to mend it.</summary>
        void Ribs()
        {
            int n = far ? 6 : 10;
            for (int q = 0; q < n; q++)
            {
                float a0 = (q + 0.5f) / n * 6.28319f; if (AtDoor(a0, 1.3f) > 0f) continue; var p = new Vector3[6];
                for (int i = 0; i < 6; i++) p[i] = RoofP(a0 + 0.12f * (i % 2 == 0 ? 1f : -1f), roofLen * (0.03f + 0.75f * i / 5f), 0.01f);
                k.Tube(p, f => 0.045f - 0.015f * f, far ? 3 : 6, CampKit.Mul(c.mud, 1.12f), CampKit.Daub);
            }
        }

        /// <summary>The tribe's colour, where one was chosen: a dyed band tied round the roof, seen from above too.</summary>
        void Dyed()
        {
            if (!(c.dyed is Color d)) return;
            float s0 = roofLen * 0.6f, w = 0.2f, up = c.roof == HutRoof.Clay || c.roof == HutRoof.Hide ? 0.05f : c.roof == HutRoof.Leaf ? 0.26f : 0.15f;
            k.Surface((u, v) => { float a = u * 6.28319f; return RoofP(a, s0 + w * v + 0.02f * Mathf.Sin(a * 4f), up + 0.03f * Mathf.Sin(v * 3.14159f)); }, far ? 14 : 40, far ? 1 : 3, (u, v) => CampKit.Mul(d, (0.62f + 0.16f * CampKit.N(u * 23f, no)) * (((int)(u * 24f)) % 2 == 0 ? 1f : 0.72f)), CampKit.Wicker, 9f, 0.3f, p => new Vector3(p.x, p.y, 0.3f), true);
        }

        /// <summary>Withies or cords tied round the roof to hold it, hung with stones.</summary>
        void Bindings()
        {
            if (c.roof == HutRoof.Hide || c.roof == HutRoof.Turf || c.roof == HutRoof.Bark || c.roof == HutRoof.Clay) return;
            foreach (float f in c.roof == HutRoof.Leaf ? new[] { 0.6f } : new[] { 0.36f, 0.72f })
            {
                var ring = new Vector3[41]; float ph = k.R() * 6f; for (int i = 0; i <= 40; i++) { float a = i / 40f * 6.28319f; ring[i] = RoofP(a, roofLen * f + 0.03f * Mathf.Sin(a * 5f + ph), 0.125f); }
                k.Tube(ring, _ => 0.014f, 4, c.cord, CampKit.Straw, null, 0.4f);
            }
            if (c.motif % 2 == 0 && c.roof != HutRoof.Leaf)
                for (int q = 0; q < 6; q++)
                {
                    float a = (q + 0.5f) / 6f * 6.283f + k.R(-0.15f, 0.15f); if (AtDoor(a, 2f) > 0f) continue; var p = new Vector3[6];
                    for (int i = 0; i < 6; i++) p[i] = RoofP(a, Mathf.Lerp(roofLen * 0.72f, -h.eave * 0.7f, i / 5f), 0.13f);
                    k.Tube(p, _ => 0.011f, 4, c.cord, CampKit.Straw, null, 0.4f);
                    var e = p[5]; var b = e - Up * k.R(0.1f, 0.22f) + CampKit.Dir(a) * 0.03f; k.Tube(new[] { e, b }, _ => 0.009f, 4, c.cord, CampKit.Straw); k.Blob(b - Up * 0.05f, new Vector3(0.055f, 0.07f, 0.075f) * k.R(0.85f, 1.2f), a, c.stone, CampKit.Stone, 0.25f, true);
                }
        }

        void Crown(Color body, int layer)
        {
            var mid = RoofP(1.571f, roofLen); mid.z = wallH + roofH;
            for (int e = -1; e <= 1; e += 2) { if (ridge < 0.15f && e < 0) continue; CrownAt(mid + new Vector3(ridge < 0.15f ? 0f : e * ridge * 0.85f, 0f, 0f)); }
            if (ridge >= 0.15f) { k.Stick(mid + new Vector3(-ridge * 1.25f, 0f, 0.05f), mid + new Vector3(ridge * 1.25f, 0f, 0.06f), 0.045f, c.pole, far, 0.015f, 0.5f); }      // the ridge pole
        }

        void CrownAt(Vector3 top)
        {
            Color wood = c.boneFrame ? c.bone : c.pole; int wl = c.boneFrame ? CampKit.Stone : CampKit.Pole;
            switch (h.crown)
            {
                case HutCrown.Topknot: case HutCrown.Spire:
                    float up = h.crown == HutCrown.Spire ? 0.42f : 0.24f; int n = far ? 5 : 12;
                    for (int q = 0; q < n; q++)
                    {   // the last bundle, tied at its neck and splaying above it
                        float a = q / (float)n * 6.283f + k.R(-0.1f, 0.1f); var d = CampKit.Dir(a); var cc = k.Vary(c.roof == HutRoof.Leaf ? Color.Lerp(c.leaf, c.straw, 0.5f) : c.roof == HutRoof.Reed ? c.reed : c.straw, 0.16f);
                        k.Strip(new[] { top + d * 0.17f - Up * 0.1f, top + d * 0.075f + Up * 0.07f, top + d * 0.09f + Up * (up * 0.7f), top + d * k.R(0.12f, 0.2f) + Up * up * k.R(0.85f, 1.1f) }, new[] { 0.06f, 0.03f, 0.04f, 0.045f }, new[] { d + Up * 0.5f, d, d, d - Up * 0.3f }, cc, CampKit.Mul(cc, 1.1f), CampKit.Straw, 0.5f, k.R(0.05f, 0.14f), k.R(0.05f, 0.14f), false, true, 0.3f);
                    }
                    if (!far) k.Lash(top + Up * 0.06f, Up, 0.095f, c.cord, 0.05f, 3f, 0.013f);
                    break;
                case HutCrown.Poles:
                    int m = far ? 4 : 7;
                    for (int q = 0; q < m; q++) { float a = (q + k.R(-0.2f, 0.2f)) / m * 6.283f; var d = CampKit.Dir(a); float L = k.R(0.32f, 0.62f); var b0 = top - d * 0.1f - Up * 0.12f; var b1 = top + d * (L * 0.5f) + Up * L; if (c.boneFrame) k.Horn(b0, Vector3.Lerp(b0, b1, 0.4f) + d * 0.06f, Vector3.Lerp(b0, b1, 0.8f) + d * 0.05f, b1 - d * 0.06f, 0.036f, wood, far); else k.Stick(b0, b1, 0.03f, wood, far, 0.04f); }
                    if (!far) k.Lash(top + Up * 0.03f, Up, 0.085f, c.cord, 0.07f, 4f, 0.012f);
                    break;
                case HutCrown.SmokeHole:
                    k.Surface((u, v) => { float a = u * 6.28319f, b = v * 6.28319f; return top + CampKit.Dir(a) * (0.17f + 0.05f * Mathf.Cos(b)) + Up * (0.05f * Mathf.Sin(b) - 0.005f + 0.02f * CampKit.N(a, no)); }, far ? 8 : 16, far ? 4 : 6, (u, v) => CampKit.Mul(c.roof == HutRoof.Turf || c.wall == HutWall.Daub ? c.mud : c.pole, 0.75f), c.wall == HutWall.Daub ? CampKit.Daub : CampKit.Straw, 3f, 0.4f, p => { var d = p - top; var f = new Vector3(d.x, d.y, 0f); return d - f.normalized * 0.17f; });
                    k.Surface((u, v) => top + CampKit.Dir(u * 6.28319f) * (0.16f * v) + Up * 0.012f, 10, 1, (u, v) => new Color(0.05f, 0.04f, 0.035f), CampKit.Plain, 1, 1, p => Up);
                    if (!far) for (int q = 0; q < 3; q++) { float a = q * 2.1f + 0.5f; k.Stick(top + CampKit.Dir(a) * 0.24f, top - CampKit.Dir(a + 0.5f) * 0.22f + Up * 0.09f, 0.022f, c.pole, false, 0.05f, 0f); }
                    break;
            }
        }

        // ---------------------------------------------------------------- the entrance
        void Door(Color body, int layer)
        {
            float w = DoorW, hd = DoorH, x1 = Front, xt = WallOrRoofX(hd) - 0.12f, xp = Pane; bool turf = c.roof == HutRoof.Turf;
            Vector3 Arch(float u, float v, float g) { float a = u * Mathf.PI; float s = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(a)), 0.75f); return new Vector3(Mathf.LerpUnclamped(xt - 0.1f * (1f - s), x1 - 0.1f * s * h.porch, v), Mathf.Cos(a) * (w + g) * (1f + 0.12f * s), s * (hd + g) - 0.12f * (1f - s)); }
            Vector3 Mid(Vector3 p) => new Vector3(0f, p.y, p.z - hd * 0.35f);
            bool soft = c.roof == HutRoof.Hide; Color pc = CampKit.Mul(layer == CampKit.Earth ? Soil : body, 0.92f);
            k.Surface((u, v) => Arch(u, v, 0.08f), far ? 6 : 14, far ? 1 : 4, (u, v) => CampKit.Mul(pc, 0.7f + 0.3f * v), layer, 3f, 0.8f, Mid);
            k.Surface((u, v) => Arch(u, 1f - 0.7f * v, 0f), far ? 6 : 12, 2, (u, v) => { float g = (1f - Mathf.Sin(u * 3.14159f)) * (0.35f + 0.65f * v); var cc = Color.Lerp(CampKit.Mul(pc, 0.55f - 0.3f * v), new Color(0.55f, 0.27f, 0.11f), 0.55f * g); cc.a = 1f - 0.5f * g; return cc; }, layer, 2f, 0.6f, p => -Mid(p));      // (its jambs warm from the coals)
            // the dark inside; a warm glow low in it at night (vertex alpha)
            k.Surface((u, v) => { var p = Arch(u, 0.42f, 0.03f); return new Vector3(xp, p.y * v, p.z * v); }, far ? 6 : 16, 5, (u, v) => { float g = (1f - Sm(0f, 1f, v)) * (1.05f + 0.3f * CampKit.N(Mathf.Cos(u * 3.14159f) * v * 2.2f + no, Mathf.Sin(u * 3.14159f) * v * 2.2f)), q = Mathf.Clamp01(g * g); return new Color(0.085f + 0.5f * q, 0.055f + 0.2f * q, 0.04f + 0.05f * q, 1f - 0.9f * Mathf.Clamp01(Mathf.Sqrt(Mathf.Max(0f, g)))); }, CampKit.Plain, 1, 1, p => new Vector3(1, 0, 0));
            if (!far)
            {   // a small fire well in, its coals crusted over; what stands inside, dark against it
                for (int q = 0; q < 13; q++) { bool hot = q % 4 == 0; var e = hot ? new Color(0.72f, 0.25f, 0.08f, 0.2f) : k.Vary(new Color(0.23f, 0.165f, 0.14f), 0.25f); k.Blob(new Vector3(xp + 0.04f + k.R(0f, 0.07f), k.R(-0.42f, 0.42f) * w, hot ? 0.008f : 0.03f), new Vector3(k.R(0.03f, 0.05f), k.R(0.035f, 0.065f), hot ? 0.022f : k.R(0.025f, 0.05f)), k.R() * 6f, e, hot ? CampKit.Plain : CampKit.Earth, 0.5f, true); }
            }
            k.Surface((u, v) => Arch(u, 1f, 0.08f * v), far ? 6 : 14, 1, (u, v) => CampKit.Mul(pc, 0.62f), layer, 3f, 0.1f, p => new Vector3(1, 0, 0));
            if (!far && turf)
            {   // the entrance under the same sods, three courses up each side, each lapped over the one below
                float Ua(int sd, float t) => sd < 0 ? t * 0.5f : 1f - t * 0.5f;
                float Up3(float t) { float f = Mathf.Clamp01(t) * 3f; f -= Mathf.Min(2, (int)f); return 0.09f + 0.085f * Mathf.Lerp(1f, 0.4f, f); }
                for (int sd = -1; sd <= 1; sd += 2)
                    for (int j = 0; j < 3; j++)
                    {
                        int ss = sd; float lo = j == 0 ? 0f : j / 3f - 0.025f + k.R(-0.015f, 0.015f), hi = Mathf.Min(1f, (j + 1) / 3f + 0.05f), tone = k.R(0.9f, 1.08f), tw = k.R(0.35f, 0.65f), ta = sd * (1f - lo) * 0.6f;
                        Vector3 P(float x, float v)
                        {
                            float f = v < 0.4f ? Mathf.Sin(v / 0.4f * 1.5708f) : 1f, q = v < 0.4f ? 0f : (v - 0.4f) / 0.6f, e = Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(x - tw) * 14f), 2f);
                            return Arch(Ua(ss, Mathf.Lerp(lo, hi, q)), x * 1.04f, 0.085f + 0.09f * f * Mathf.Lerp(1f, 0.4f, q) - 0.03f * e * f + 0.02f * CampKit.N(x * 3f + j, q * 2f + no + ss));
                        }
                        k.Surface(P, 10, 7, (x, v) => Color.Lerp(CampKit.Mul(Soil, 0.95f + 0.5f * v), CampKit.Mul(TurfC(ta, 0.2f + 0.2f * v), tone * (x < tw ? 1f : 0.94f)), Sm(0.13f, 0.27f, v + 0.12f * CampKit.N(x * 6f + j, ss))), CampKit.Turf, 1.5f, 1.3f, Mid);
                        for (int b = 0; b < 6; b++) { float x = (b + k.R(0.1f, 0.9f)) / 6f; var p = P(x, k.R(0.27f, 0.38f)); var nn = Mid(p).normalized; var dn = (P(x, 0.4f) - P(x, 0.7f)).normalized; if (p.z > 0.12f) Fringe(p - nn * 0.02f, nn, (dn + nn * 0.35f).normalized, CampKit.Mul(TurfC(ta, 0.25f), tone)); }
                    }
                k.Surface((u, v) => Arch(u, 1.04f, Mathf.Lerp(Up3(1f - Mathf.Abs(2f * u - 1f)) + 0.005f, 0.0f, v)), 40, 3, (u, v) => Color.Lerp(CampKit.Mul(TurfC((u - 0.5f) * 1.2f, 0.25f), 0.85f), CampKit.Mul(Soil, 1.5f - 0.4f * v), Sm(0.1f, 0.55f, v)), CampKit.Earth, 3f, 0.15f, p => new Vector3(1, 0, 0));
            }
            if (!far && (c.roof == HutRoof.Grass || c.roof == HutRoof.Reed || c.roof == HutRoof.Leaf))
                for (int q = 0; q < 19; q++)
                {   // the entrance thatched too
                    float u = (q + 0.5f) / 19f + k.R(-0.02f, 0.02f); bool lf = c.roof == HutRoof.Leaf; var cc = k.Vary(c.roof == HutRoof.Turf ? Color.Lerp(c.turf, c.straw, 0.55f) : body, 0.18f);
                    var p0 = Arch(u, 0.1f, 0.1f); var p1 = Arch(u, 0.6f, 0.13f); var p2 = Arch(u, 1f, 0.12f) + new Vector3(k.R(0.03f, 0.09f), 0f, -0.02f); var nn = Mid(p1).normalized;
                    k.Strip(new[] { p0, p1, p2 }, new[] { 0.09f, 0.1f, lf ? 0.07f : 0.1f }, new[] { nn, nn, nn }, CampKit.Mul(cc, 0.65f), CampKit.Mul(cc, 1.08f), lf ? CampKit.Leaf : CampKit.Straw, lf ? -0.25f : 0.42f, k.R(0.03f, 0.1f), k.R(0.03f, 0.1f), lf, false, 0.36f);
                }
            // its frame: great curved bones, or a bent pole
            float fx = x1 + 0.05f;
            if (h.frame == 1)
            {   // two posts and a beam, lashed
                foreach (float s in new[] { -1f, 1f }) { var a = new Vector3(fx + 0.03f, s * (w + 0.13f), -0.08f); var b = new Vector3(fx, s * (w + 0.09f), hd + 0.24f); k.Stick(a, b, 0.052f, c.pole, far, 0.025f, 0.4f); if (!far) k.Lash(b - Up * 0.09f, Up, 0.062f, s < 0f ? c.paint : c.cord, 0.1f, 5f, 0.011f); }
                k.Stick(new Vector3(fx + 0.02f, -w - 0.36f, hd + 0.15f), new Vector3(fx + 0.02f, w + 0.38f, hd + 0.17f), 0.05f, c.pole, far, 0.02f, 0f);
            }
            else if (h.frame == 2)
            {   // stones piled either side, a slab across
                foreach (float s in new[] { -1f, 1f }) { float z = 0f; for (int q = 0; z < hd - 0.04f; q++) { float hs = Mathf.Min(k.R(0.1f, 0.17f), (hd - z) * 0.5f + 0.02f); k.Blob(new Vector3(fx - 0.03f + k.R(-0.02f, 0.02f), s * (w + 0.14f + k.R(-0.015f, 0.02f)), z + hs * 0.8f), new Vector3(0.14f, k.R(0.13f, 0.17f), hs), 0f, Color.Lerp(c.stone, c.earth, k.R(0f, 0.3f)), CampKit.Stone, 0.26f, far); z += hs * 1.62f; } }
                k.Blob(new Vector3(fx - 0.03f, 0f, hd + 0.1f), new Vector3(0.17f, w + 0.32f, 0.085f), 0.03f, c.stone, CampKit.Stone, 0.22f, far);
                if (!far) { k.Dab(new Vector3(fx + 0.135f, -0.12f, hd + 0.11f), new Vector3(1, 0, 0.1f), Up, 0.045f, 0.03f, c.paint); k.Dab(new Vector3(fx + 0.135f, 0.1f, hd + 0.1f), new Vector3(1, 0, 0.1f), Up, 0.03f, 0.045f, c.paint2); }
            }
            else if (c.boneFrame)
                foreach (float s in new[] { -1f, 1f })
                    k.Horn(new Vector3(fx + 0.05f, s * (w + 0.1f), -0.2f), new Vector3(fx + 0.1f, s * (w + 0.2f), hd * 0.55f), new Vector3(fx + 0.03f, s * (w + 0.06f), hd * 1.05f), new Vector3(fx, -s * 0.05f, hd + 0.17f + 0.03f * s), 0.062f, c.bone, far, 0.42f);
            else
            {
                var p = new Vector3[far ? 6 : 13]; for (int i = 0; i < p.Length; i++) { p[i] = Arch(i / (p.Length - 1f), 1f, 0.05f); p[i].x += 0.05f; } p[0].z = p[p.Length - 1].z = -0.2f;
                k.Tube(p, f => 0.036f, far ? 4 : 7, k.Vary(c.pole, 0.08f), CampKit.Pole, null, 0.9f, 0.12f);
                if (!far) for (int q = 0; q < 5; q++) { int i = 2 + q * 2; k.Lash(p[i], p[i + 1] - p[i - 1], 0.042f, c.cord, 0.05f, 3f, 0.009f); }
            }
            if (far || aloft) return;
            // the threshold: a worn flat stone, bedding trailing out, and a hide drawn aside for those with hides
            k.Blob(new Vector3(x1 + 0.16f, 0f, 0.01f), new Vector3(0.2f, w * 0.95f, 0.045f), 0f, CampKit.Mul(c.stone, 0.9f), CampKit.Stone, 0.2f);
            for (int q = 0; q < 16; q++) { var a = new Vector3(x1 + k.R(-0.3f, 0.35f), k.R(-w, w), 0.02f + 0.02f * k.R()); var d = CampKit.Dir(k.R(-0.7f, 0.7f)) * k.R(0.07f, 0.15f); k.Stem(a - d, a + Up * 0.02f, a + d, 0.008f, k.Vary(c.straw, 0.2f)); }
            if (h.frame != 2 && (c.diet.y + c.diet.z > 0.4f || c.roof == HutRoof.Hide))
            {
                float s = c.motif % 2 == 0 ? 1f : -1f;
                k.Surface((u, v) => { float y = s * (w * (1.02f - 0.62f * u * (1f - 0.55f * v))); float z = Mathf.Lerp(hd * Mathf.Pow(Mathf.Max(0.02f, 1f - Mathf.Pow(Mathf.Abs(y) / (w * 1.12f), 2f)), 0.4f), 0.06f + 0.04f * Mathf.Sin(u * 9f), v); return new Vector3(x1 - 0.05f + 0.025f * Mathf.Sin(u * 8f + 0.6f * v), y, z); }, 12, 6, (u, v) => CampKit.Mul(c.hide, 0.74f + 0.08f * Mathf.Sin(u * 8f + 0.6f * v)), CampKit.Hide, 0.4f, 0.8f, p => new Vector3(1, 0, 0), true);
            }
        }

        float WallOrRoofX(float z)
        {
            if (surf != null) return surf(z);
            if (z < wallH) return WallP(0f, z / wallH).x;
            float s = 0f; while (s < roofLen && RoofP(0f, s).z < z) s += 0.03f; return RoofP(0f, s).x;
        }

        // ---------------------------------------------------------------- the people's own touches
        void Dress()
        {
            float x1 = Front; bool walled = wallH > 0.45f;
            if (c.wall == HutWall.Daub && walled && h.eave < 0.2f)
                for (int q = 0; q < 34; q++)
                {   // painted bands round a mud wall: slanting strokes above a row of dots
                    float a = (q + 0.5f) / 34f * 6.283f; if (AtDoor(a, 1.8f) > 0f) continue; var n = CampKit.Dir(a);
                    k.Dab(WallP(a, 0.76f), n, (Up + new Vector3(-n.y, n.x, 0f) * (q % 2 == 0 ? 0.9f : -0.9f)).normalized, 0.085f, 0.018f, c.paint); if (q % 2 == 0) k.Dab(WallP(a, 0.62f), n, Up, 0.022f, 0.022f, c.paint2);
                }
            // paint: in their own colours, on the wall (or the hides), either side of the door
            bool canPaint = walled && (c.wall == HutWall.Daub || c.wall == HutWall.Hide) || c.roof == HutRoof.Hide;
            if (canPaint)
            {
                bool roofP = !(walled && c.wall != HutWall.Stone);
                Vector3 At(float a, float z, out Vector3 n) { if (!roofP) { var p = WallP(a, z / wallH); n = CampKit.Dir(a); return p + n * 0.004f; } float s = 0f; while (s < roofLen && RoofP(a, s).z < z) s += 0.03f; n = RoofN(a, s); return RoofP(a, s, 0.035f); }
                float zb = roofP ? 0.62f : wallH * 0.52f, s0 = roofP ? 0.62f : 0.4f;
                for (int side = -1; side <= 1; side += 2)
                    for (int q = 0; q < 5; q++)
                    {
                        float a = side * (s0 + q * 0.17f) + k.R(-0.02f, 0.02f), z = zb + (c.motif == 1 ? 0.07f * Mathf.Sin(q * 2.2f) : k.R(-0.03f, 0.03f)); var p = At(a, z, out var n); var col = q % 2 == 0 ? c.paint : c.paint2;
                        if (c.motif == 0 || q == 1) k.Paw(p, n, Up + new Vector3(0, k.R(-0.4f, 0.4f), 0), k.R(0.075f, 0.1f), col, c.toes);
                        else if (c.motif == 1) { k.Dab(p, n, Up, 0.05f, 0.05f, col); k.Dab(At(a, z + 0.13f, out n), n, Up, 0.025f, 0.025f, c.paint2); }
                        else if (c.motif == 2) for (int j = 0; j < 3; j++) k.Dab(At(a + (j - 1) * 0.045f, z, out n), n, Up, 0.12f, 0.017f, col);
                        else { k.Dab(p, n, Up, 0.03f, 0.03f, c.paint2); for (int j = 0; j < 8; j++) { float b = j / 8f * 6.283f; k.Dab(At(a + Mathf.Cos(b) * 0.055f / R, z + Mathf.Sin(b) * 0.07f, out n), n, Up, 0.014f, 0.014f, c.paint); } }
                    }
            }
            // a string hung over the door: teeth and bone, shells, or seed heads and flowers, by what they live on
            var hang = new Vector3(x1 + 0.12f, 0f, DoorH + 0.08f);
            for (int q = 0; q < 5; q++)
            {
                float y = (q - 2) * DoorW * 0.42f; var a = hang + new Vector3(0f, y, -0.06f * y * y / (DoorW * DoorW) - 0.01f); float L = k.R(0.07f, 0.17f); k.Tube(new[] { a, a - Up * L }, _ => 0.005f, 3, c.cord, CampKit.Straw); var e = a - Up * L;
                if (c.diet.y > 0.45f) k.Horn(e, e - Up * 0.03f, e - Up * 0.06f + Vector3.up * 0.01f, e - Up * 0.1f + Vector3.up * 0.03f, 0.017f, c.bone, true, 0.2f);
                else if (c.diet.z > 0.3f) k.Blob(e - Up * 0.03f, new Vector3(0.014f, 0.036f, 0.04f), 0f, Color.Lerp(c.bone, c.paint, 0.25f), CampKit.Stone, 0.2f, true);
                else k.Blob(e - Up * 0.03f, new Vector3(0.03f, 0.03f, 0.042f), 0f, q % 2 == 0 ? c.paint : c.straw, CampKit.Straw, 0.2f, true);
            }
            // stones and tufts round the foot, so it sits in the ground
            if (raised) { k.Litter(14, R * 0.2f, R * 1.0f, c.straw); return; }
            bool banked = c.roof != HutRoof.Hide;
            int ns = c.wall == HutWall.Stone ? 9 : c.roof == HutRoof.Hide ? 4 : 17;
            for (int q = 0; q < ns; q++)
            {
                float a = (q + k.R(-0.35f, 0.35f)) / ns * 6.283f; if (AtDoor(a, 1.5f) > 0f) continue; var p = wallH > 0.05f ? WallP(a, 0f) : RoofP(a, 0f); float s = k.R() < 0.25f ? k.R(0.14f, 0.2f) : k.R(0.05f, 0.12f); p += CampKit.Dir(a) * (banked ? k.R(0.1f, 0.2f) : k.R(0.02f, 0.09f)); p.z = banked ? 0.05f : 0.02f;
                k.Blob(p, new Vector3(s, s * 1.3f, s * 0.75f), a, Color.Lerp(c.stone, c.earth, k.R(0f, 0.4f)), CampKit.Stone, 0.25f, s < 0.08f);
            }
            for (int q = 0; q < 26; q++)
            {
                float a = k.R() * 6.283f; if (AtDoor(a, 1.7f) > 0f) continue; var d = CampKit.Dir(a); var p = (wallH > 0.05f ? WallP(a, 0f) : RoofP(a, 0f)) + d * (banked ? k.R(0.16f, 0.36f) : k.R(0.03f, 0.14f)); p.z = 0f; float L = k.R(0.09f, 0.22f); var cc = k.Vary(Color.Lerp(c.turf, c.straw, k.R() * 0.7f), 0.15f);
                for (int j = 0; j < 3; j++) { var t = (Up + d * k.R(0f, 0.6f) + new Vector3(-d.y, d.x, 0) * k.R(-0.6f, 0.6f)).normalized; k.Stem(p, p + t * L * 0.5f, p + t * L + d * 0.03f, 0.011f, cc); }
            }
            k.Litter(22, R * 1.1f, R * 1.5f, c.straw);
        }
    }
}
