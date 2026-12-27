using System;
using UnityEngine;

namespace EvolutionReplay
{
    public sealed partial class CampGear
    {
        // ================================================================ the larder
        /// <summary>A store pit dug in the ground: the earth thrown up in a low uneven lip that runs out into the grass, stones
        /// lining the sides, dark inside.</summary>
        void Pit()
        {
            float o = k.R() * 20f; float[] r = { 0.5f, 0.56f, 0.64f, 0.76f, 1.02f, 1.7f }, z = { 0.012f, 0.13f, 0.245f, 0.235f, 0.095f, 0.004f };
            k.Foot(Vector3.zero, Vector3.zero, -1.4f); k.edge = (u, v) => 0.95f * (1f - v);
            k.Surface((u, v) =>
            {
                float a = u * 6.28319f, f = v * 5f; int i = Mathf.Min(4, (int)f); f -= i; float w = 1f + (0.1f + 0.14f * v) * 2f * CampKit.N(Mathf.Cos(a) * 1.5f + o, Mathf.Sin(a) * 1.5f);
                return Dir(a) * (Mathf.Lerp(r[i], r[i + 1], f) * (v < 0.3f ? 1f : w)) + Up * (Mathf.Lerp(z[i], z[i + 1], f) * (1f + 0.55f * CampKit.N(Mathf.Cos(a) * 2.3f + o, Mathf.Sin(a) * 2.3f + v)) );
            }, far ? 14 : 40, far ? 5 : 15, (u, v) => { float g = CampKit.N(u * 9f + o, v * 3f); return Mul(Color.Lerp(c.earth, g > 0f ? H("#8b6c4a") : H("#54402f"), Mathf.Abs(g) * 1.5f), v < 0.2f ? 0.5f : v < 0.45f ? 0.82f : 1f); }, CampKit.Earth, 7f, 1.2f, p => { float d = new Vector2(p.x, p.y).magnitude; return d < 0.62f ? V(-p.x, -p.y, 0.3f) : Up; }); k.edge = null;
            k.Surface((u, v) => Dir(u * 6.28319f) * (0.53f * v) + Up * 0.014f, 14, 1, (u, v) => Color.Lerp(H("#1c1613"), H("#2e241d"), v), CampKit.Plain, 1, 1, _ => Up);
            for (int t = 0; t < 2; t++) { int n = far ? 6 : 13 - t; for (int q = 0; q < n; q++) { float a = (q + 0.5f * t + k.R(-0.15f, 0.15f)) / n * 6.283f; k.Blob(Dir(a) * (0.54f + 0.07f * t) + Up * (0.055f + 0.125f * t), V(0.055f, 0.13f, 0.075f) * k.R(0.85f, 1.15f), a, Color.Lerp(c.stone, c.earth, k.R(0.15f, 0.45f)), CampKit.Stone, 0.28f, far || t == 0); } }
            for (int q = 0; q < N(30); q++) { float a = k.R() * 6.283f, d = k.R(0.84f, 1.45f); k.Blob(Dir(a) * d + Up * Mathf.Max(0.008f, 0.1f * (1.2f - d) * 1.6f), V(1.2f, 1f, 0.7f) * k.R(0.02f, 0.06f) * (1.5f - 0.7f * d), a, Mul(c.earth, k.R(0.7f, 1f)), CampKit.Earth, 0.4f, true); }
            for (int q = 0; q < N(14); q++) Tuft(Dir(k.R() * 6.283f) * k.R(1.05f, 1.22f) - Up * 0.01f, k.R(0.1f, 0.2f), Color.Lerp(c.turf, c.straw, k.R() * 0.4f));
        }

        void Lid()
        {   // branches over the pit's back half, thatched with what they thatch with, stones to hold it
            int n = far ? 5 : 9; for (int q = 0; q < n; q++) { float y = 0.02f + 0.62f * q / (n - 1f), L = Mathf.Sqrt(Mathf.Max(0.05f, 0.72f - y * y)) + 0.08f; k.Stick(V(-L, y, 0.265f + k.R(0f, 0.02f)), V(L, y + k.R(-0.05f, 0.05f), 0.27f + k.R(0f, 0.03f)), k.R(0.022f, 0.032f), c.pole, far, 0.025f, 0.4f); }
            bool hide = c.roof == HutRoof.Hide; if (hide) k.Surface((u, v) => { float x = (u - 0.5f) * 1.35f, y = 0.16f + 0.62f * v; return V(x + 0.03f * Mathf.Sin(v * 12f), y + 0.03f * Mathf.Sin(u * 14f), 0.315f + 0.012f * Mathf.Sin(u * 31f) - 0.3f * Mathf.Max(0f, new Vector2(x, y).magnitude - 0.66f)); }, far ? 4 : 14, far ? 2 : 7, (u, v) => Mul(c.hide, 0.95f), CampKit.Hide, 1.2f, 0.6f, _ => Up);
            else for (int q = 0; q < N(24); q++)
                {
                    float x = k.R(-0.55f, 0.55f), y = k.R(0.2f, 0.55f); var p = V(x, y, 0.31f + 0.02f * k.R()); var d = (Dir(1.57f + k.R(-0.7f, 0.7f)) - Up * 0.18f).normalized; var cc = k.Vary(c.straw, 0.18f);
                    if (c.roof == HutRoof.Leaf) LeafAt(p, d, 0.36f, 0.1f, c.leaf, 0.2f); else k.Strip(new[] { p, p + d * 0.17f, p + d * 0.33f - Up * 0.02f }, new[] { 0.07f, 0.09f, 0.1f }, new[] { Up, Up, Up }, Mul(cc, 0.75f), cc, CampKit.Straw, 0.25f, 0.12f, 0.07f);
                }
            for (int q = 0; q < 4; q++) k.Blob(V(-0.42f + 0.28f * q, 0.4f + 0.1f * Mathf.Sin(q * 2f), 0.37f), V(0.13f, 0.1f, 0.05f) * k.R(0.8f, 1.15f), q * 1.3f, c.stone, CampKit.Stone, 0.25f, far);
        }

        /// <summary>What's in store: fruit, roots and nuts, joints and dried meat, fish, by what they live on.</summary>
        void Heap()
        {
            float Z(float d) => 0.02f + 0.3f * Mathf.Sqrt(Mathf.Max(0f, 1f - d * d / 0.34f)); var lt = Color.Lerp(c.leaf, c.straw, 0.5f);
            k.Surface((u, v) => Dir(u * 6.28319f) * (0.56f * v) + Up * (Z(0.56f * v) + 0.03f * CampKit.N(u * 9f, v * 7f)), far ? 10 : 22, far ? 3 : 7, (u, v) => Mul(lt, 0.7f), CampKit.Straw, 4f, 0.9f, _ => Up);
            for (int q = 0; q < N(26); q++) { float a = k.R() * 6.283f, d = 0.5f * Mathf.Sqrt(k.R()); LeafAt(Dir(a) * d + Up * (Z(d) + 0.01f), Dir(a + k.R(-0.8f, 0.8f)), 0.24f, 0.06f, k.R() < 0.3f ? H("#97803f") : c.leaf, 0.7f, false); }
            float sum = c.diet.x + c.diet.y + c.diet.z + 1e-4f, px = c.diet.x / sum, py = c.diet.y / sum; int n = far ? 9 : 30;
            for (int q = 0; q < n; q++)
            {
                float t = (q + 0.5f) / n, a = q * 2.399f, d = 0.44f * Mathf.Sqrt(t); var p = Dir(a) * d + Up * (Z(d) + 0.035f); float pick = k.R();
                if (pick < px) { if (q % 5 == 4) { var e = Dir(k.R() * 6.283f) * 0.13f; k.Tube(new[] { p - e, p, p + e * 1.1f + Up * 0.02f }, f => 0.042f * Mathf.Sin(0.35f + 2.4f * f), far ? 5 : 8, H("#a9794f"), CampKit.Daub, null, 0.5f, 0.15f); } else Fruit(p, k.R(0.05f, 0.075f), q); }
                else if (pick < px + py * 0.8f) { var e = Dir(k.R() * 6.283f) * 0.15f; Haunch(p - e, p + e + Up * 0.03f, k.R(0.055f, 0.08f), Color.Lerp(MeatD, MeatL, k.R())); }
                else if (k.R() < 0.4f) ShellAt(p + Up * 0.02f, 0.08f);
                else { var dd = Dir(k.R() * 6.283f); var save = k.xf; k.xf = Matrix4x4.TRS(p + Up * 0.03f, Quaternion.FromToRotation(-Up, dd), Vector3.one) * Matrix4x4.Translate(V(0f, 0f, 0.16f)); FishAt(Vector3.zero, 0.32f, V(1, 0, 0)); k.xf = save; }
            }
        }

        // ================================================================ the grove
        void GroveBed()
        {
            const float RX = 1f, RY = 0.62f; float o = k.R() * 9f; float Hh(float x, float y) { float e = Mathf.Clamp01(1f - x * x / (RX * RX) - y * y / (RY * RY)); return (0.03f + 0.1f * Mathf.Pow(0.5f + 0.5f * Mathf.Cos(y / 0.3f * 6.283f), 0.8f)) * Mathf.Min(1f, e * 5f) + 0.03f * CampKit.N(x * 7f + o, y * 7f) * Mathf.Min(1f, e * 5f); }
            float We(float a) => 1f + 0.42f * CampKit.N(Mathf.Cos(a) * 1.3f + o, Mathf.Sin(a) * 1.3f); Vector3 Wp(float x, float y, float z) { float e = We(Mathf.Atan2(y / RY, x / RX)); return V(x * e, y * e, z); }
            k.Surface((u, v) => { float a = (u - 0.5f) * 2f, b = (v - 0.5f) * 2f, x = a * Mathf.Sqrt(1f - b * b / 2f) * RX * 1.06f, y = b * Mathf.Sqrt(1f - a * a / 2f) * RY * 1.06f; return Wp(x, y, Hh(x, y) - 0.004f); }, far ? 10 : 26, far ? 8 : 26, (u, v) => { float y = (v - 0.5f) * 2f * RY; return Mul(c.earth, 0.6f + 0.22f * Mathf.Cos(y / 0.3f * 6.283f)); }, CampKit.Earth, 2.6f, 1.6f, _ => Up);
            for (int r = -1; r <= 1; r++) for (int q = 0; q < N(8); q++)
                {
                    float x = (-0.72f + 1.44f * q / (N(8) - 1f)) * (r == 0 ? 1f : 0.8f) + k.R(-0.04f, 0.04f), y = r * 0.3f + k.R(-0.02f, 0.02f), s = k.R(0.13f, 0.3f); if (r == 0 && q / (N(8) - 1f) > 0.5f && q / (N(8) - 1f) < 0.75f) continue; var b = Wp(x, y, Hh(x, y) - 0.01f);
                    if (!far) k.Tube(new[] { b, b + Up * s * 0.75f + Dir(q) * 0.01f }, f => 0.008f, 4, Mul(Sprout, 0.8f), CampKit.Leaf);
                    int m = far ? 3 : 7; for (int j = 0; j < m; j++) { float a = j * 2.4f + q, h = 0.3f + 0.6f * j / m; LeafAt(b + Up * s * h, Dir(a) + Up * k.R(0.35f, 1f), s * k.R(0.45f, 0.75f) * (1.2f - h * 0.6f), s * 0.17f, Color.Lerp(Sprout, c.leaf, 0.35f), 0.3f); }
                }
            int nb = far ? 5 : 9; for (int q = 0; q < nb; q++) { float a0 = q / (float)nb * 6.283f + k.R(-0.06f, 0.06f), a1 = a0 + 6.283f / nb * 1.15f; var p = new Vector3[4]; for (int i = 0; i < 4; i++) { float a = Mathf.Lerp(a0, a1, i / 3f); p[i] = V(Mathf.Cos(a) * (RX + 0.08f) * We(a), Mathf.Sin(a) * (RY + 0.08f) * We(a), 0.035f + 0.025f * ((q + i) % 2)); } float rr = k.R(0.024f, 0.038f); k.Tube(p, f => rr * (1.1f - 0.4f * f), far ? 4 : 6, Wood, CampKit.Pole, Cut, 0.8f, 0.12f); }
            if (!far) for (int q = 0; q < 12; q++) { float a = q / 12f * 6.283f; var p = V(Mathf.Cos(a) * (RX + 0.12f) * We(a), Mathf.Sin(a) * (RY + 0.12f) * We(a), 0f); if (q % 2 == 0) k.Stick(p - Up * 0.05f, p + Up * k.R(0.16f, 0.24f), 0.018f, c.pole, false, 0.02f, 0f); else Tuft(p, 0.16f, c.turf); }
            BasketAt(V(0.55f, 0.98f, -0.01f), 0.13f, 0.16f, false);
        }

        void Sapling()
        {
            k.Tube(new[] { V(0f, 0f, -0.05f), V(0.015f, 0.01f, 0.35f), V(-0.01f, 0.02f, 0.7f), V(0.01f, 0f, 1.05f) }, f => 0.026f * (1.1f - 0.6f * f), far ? 4 : 7, c.bark, CampKit.Pole, null, 0.7f, 0.1f);
            var lc = Color.Lerp(Sprout, c.leaf, 0.2f); int nb = far ? 4 : 9;
            for (int q = 0; q < nb; q++)
            {
                float a = q * 2.4f, z = 0.55f + 0.5f * q / nb, L = 0.34f - 0.18f * q / nb; var b = V(0f, 0.01f, z); var e = b + Dir(a) * L + Up * (0.16f + 0.1f * k.R()); if (!far) k.Tube(new[] { b, Vector3.Lerp(b, e, 0.5f) + Up * 0.03f, e }, f => 0.011f * (1.1f - 0.6f * f), 4, c.bark);
                for (int j = 0; j < (far ? 4 : 11); j++) { var p = Vector3.Lerp(b, e, 0.35f + 0.65f * k.R()); LeafAt(p, Dir(a + k.R(-1.5f, 1.5f)) + Up * k.R(-0.1f, 0.9f), k.R(0.13f, 0.2f) * (far ? 1.6f : 1f), k.R(0.035f, 0.05f) * (far ? 1.6f : 1f), lc, 0.45f); }
                if (q % 3 == 1) Fruit(e - Up * 0.07f, 0.034f, 0);
            }
            for (int j = 0; j < N(9); j++) LeafAt(V(0.01f, 0f, 1.03f), Dir(j * 0.8f) + Up * k.R(0.5f, 1.4f), 0.2f, 0.045f, lc);
            for (int q = 0; q < 3; q++) { float a = q * 2.094f + 0.5f; k.Stick(Dir(a) * 0.3f - Up * 0.06f, Dir(a) * 0.22f + Up * 0.72f, 0.019f, c.pole, far, 0.03f, 0.3f); }
            foreach (float z in new[] { 0.36f, 0.62f }) { var ring = new Vector3[13]; for (int i = 0; i < 13; i++) ring[i] = Dir(i / 12f * 6.283f + 0.5f) * ((0.27f - 0.06f * z) * (i % 4 == 0 ? 1.06f : 0.72f)) + Up * z; if (!far) k.Tube(ring, _ => 0.009f, 4, c.cord, CampKit.Straw, null, 0.4f); }
            k.Blob(V(0f, 0f, 0f), V(0.24f, 0.24f, 0.07f), 0f, Mul(c.earth, 0.8f), CampKit.Earth, 0.3f, far);
        }

        // ================================================================ the pen
        const float ForkZ = 0.86f;
        void Post()
        {
            if (c.boneFrame)
            {   // a great long bone: a flared foot, a slim bent shaft, spreading into two horns for the rail to lie in
                var lo = H("#8a7048"); var hi = H("#ddcfa8"); k.Tube(new[] { V(0f, 0f, -0.12f), V(0.01f, 0f, 0.08f), V(0.035f, 0.01f, 0.3f), V(0.03f, 0.012f, 0.52f), V(0.008f, 0f, 0.7f), V(0f, 0f, 0.8f), V(0f, 0f, ForkZ + 0.01f) }, f => 0.05f + 0.03f * Mathf.Pow(Mathf.Max(0f, 1f - 2f * f), 3f) - 0.022f * Mathf.Max(0f, f - 0.85f) / 0.15f, far ? 5 : 10, lo, CampKit.Stone, null, 0.9f, 0.2f, hi);
                foreach (float s in new[] { -1f, 1f }) k.Horn(V(0f, s * 0.015f, ForkZ - 0.1f), V(0f, s * 0.1f, ForkZ + 0.01f), V(0.01f, s * (s > 0f ? 0.13f : 0.1f), ForkZ + (s > 0f ? 0.14f : 0.05f)), V(0.03f, s * (s > 0f ? 0.07f : 0.13f), ForkZ + (s > 0f ? 0.36f : 0.13f)), s > 0f ? 0.048f : 0.04f, hi, far, 0.3f);
            }
            else k.Tube(new[] { V(0f, 0f, -0.12f), V(0.012f, 0f, 0.3f), V(-0.008f, 0.01f, 0.62f), V(0f, 0f, ForkZ) }, f => 0.066f - 0.012f * f, far ? 5 : 9, c.pole, CampKit.Pole, null, 0.9f, 0.16f);
            if (!c.boneFrame) foreach (float s in new[] { -1f, 1f }) k.Tube(new[] { V(0f, 0f, ForkZ - 0.07f), V(0f, s * 0.06f, ForkZ + 0.07f), V(0.005f, s * 0.1f, ForkZ + 0.22f + 0.03f * s) }, f => 0.042f - 0.012f * f, far ? 4 : 7, c.pole, CampKit.Pole, Cut, 0.9f, 0.1f);
            for (int q = 0; q < N(6); q++) { float a = q * 1.05f + 0.4f; k.Blob(Dir(a) * 0.14f + Up * 0.02f, V(0.09f, 0.08f, 0.065f) * k.R(0.75f, 1.2f), a, c.stone, CampKit.Stone, 0.3f, true); }
            if (far) return; for (int b = 0; b < 2; b++) k.Lash(V(0f, 0f, 0.3f + 0.3f * b), Up, 0.062f, b == 0 ? c.cord : c.paint, 0.07f, 4f, 0.01f); Tuft(V(0.18f, 0.1f, 0f), 0.2f, c.turf); Tuft(V(-0.17f, -0.09f, 0f), 0.17f, c.turf);
        }

        static readonly Vector2[] RailZY = { new Vector2(0.95f, 0f), new Vector2(0.62f, 0.09f), new Vector2(0.3f, 0.085f) };
        void Rails()
        {
            for (int j = 0; j < 3; j++) { float z = RailZY[j].x, y = RailZY[j].y; k.Stick(V(-0.17f, y, z + k.R(-0.02f, 0.02f)), V(2.18f, y + k.R(-0.02f, 0.02f), z + k.R(-0.03f, 0.03f)), 0.042f - 0.004f * j, c.pole, far, 0.012f, 0.8f); if (!far) foreach (float x in new[] { 0f, 2.02f }) k.Lash(V(x, y * 0.6f, z), V(0.3f, 0f, 1f), 0.066f, c.cord, 0.09f, 4f, 0.009f); }
            int n = N(15); for (int q = 0; q < n; q++)
            {   // brush pushed through between the rails so nothing small slips out
                float x = 0.14f + 1.78f * (q + k.R(-0.3f, 0.3f)) / (n - 1f); k.Tube(new[] { V(x, 0.05f, -0.02f), V(x + k.R(-0.05f, 0.05f), q % 2 == 0 ? 0.14f : -0.02f, 0.45f), V(x + k.R(-0.12f, 0.12f), 0.04f, k.R(0.76f, 1.16f)) }, f => 0.02f * (1.1f - 0.6f * f), far ? 3 : 5, Wood, CampKit.Pole, null, 0.8f);
                if (!far && k.R() < 0.4f) Tuft(V(x, 0.12f, 0f), k.R(0.12f, 0.22f), c.turf);
            }
        }

        const float GateW = 2.02f, GateH = 1.95f;
        /// <summary>The way through a fence: two tall posts in the place of the fence's own, an arch over them (tusks, for a
        /// people that builds with bone) hung with charms, and with `leaf` a light gate standing ajar.</summary>
        void Gate(bool leaf)
        {
            // how far a tusk has come in over the way at height z (the curve of the Horn below), and how thick it is there
            float In(float z, out float r)
            {
                float t = 0f; for (; t < 1f; t += 0.01f) { float m = 1f - t; if (-0.5f * m * m * m + 0.75f * 3f * m * m * t + 1.75f * 3f * m * t * t + (GateH + 0.2f) * t * t * t >= z) break; }
                float n = 1f - t; r = 0.1f * Mathf.Lerp(1f, 0.3f, t * t); return -0.16f * 3f * n * n * t + 0.02f * 3f * n * t * t + (GateW * 0.5f + 0.16f) * t * t * t;
            }
            foreach (float s in new[] { -1f, 1f })
            {
                float x = s < 0f ? 0f : GateW, i = -s;
                if (c.boneFrame)
                {
                    k.Horn(V(x, 0f, -0.5f), V(x - i * 0.16f, 0f, 0.75f), V(x + i * 0.02f, 0f, 1.75f), V(GateW * 0.5f + i * 0.16f, 0.05f * s, GateH + 0.2f), 0.1f, H("#ddcfa8"), false, 0.3f);
                    if (far) { float lo = In(0.6f, out float r0), hi = In(0.74f, out _); k.Tube(new[] { V(x + i * lo, 0f, 0.6f), V(x + i * hi, 0f, 0.74f) }, _ => r0 + 0.012f, 6, c.paint); } else foreach (float z in new[] { 0.28f, 0.66f, 1.02f }) { float at = In(z, out float r), up2 = In(z + 0.1f, out _); k.Lash(V(x + i * at, 0f, z), V(i * (up2 - at), 0f, 0.1f).normalized, r + 0.004f, z > 0.5f && z < 0.8f ? c.paint : c.cord, 0.09f, 4f, 0.011f); }
                }
                else
                {
                    k.Tube(new[] { V(x, 0f, -0.5f), V(x - i * 0.02f, 0.01f, 0.5f), V(x - i * 0.01f, -0.01f, 1.2f), V(x, 0f, GateH) }, t => 0.085f - 0.018f * t, far ? 6 : 10, c.pole, CampKit.Pole, Cut, 0.9f, 0.14f);
                    k.Stick(V(x, 0f, 1.45f), V(x + i * 0.42f, 0f, GateH + 0.05f), 0.032f, c.pole, far, 0.03f, 0.3f);
                    if (far) k.Tube(new[] { V(x, 0f, 1.05f), V(x, 0f, 1.19f) }, _ => 0.092f, 6, c.paint); else { k.Lash(V(x, 0f, 0.32f), Up, 0.088f, c.cord, 0.08f, 4f, 0.011f); k.Lash(V(x, 0f, 1.12f), Up, 0.08f, c.paint, 0.12f, 6f, 0.011f); }
                }
                for (int q = 0; q < N(7); q++) { float an = q * 0.9f + s; k.Blob(V(x, 0f, 0.02f) + Dir(an) * 0.17f, V(0.11f, 0.09f, 0.08f) * k.R(0.7f, 1.25f), an, c.stone, CampKit.Stone, 0.3f, true); }
                if (!far) { Tuft(V(x - i * 0.2f, 0.1f, 0f), 0.22f, c.turf); Tuft(V(x - i * 0.14f, -0.15f, 0f), 0.18f, c.turf); }
            }
            float mid = GateW * 0.5f, hang = c.boneFrame ? GateH + 0.02f : GateH + 0.03f;
            if (c.boneFrame)
            {   // bound where they cross, and a cord from tusk to tusk that the rest hangs on
                if (!far) k.Lash(V(mid, 0f, GateH + 0.06f), V(1f, 0f, 0f), 0.08f, c.cord, 0.2f, 7f, 0.013f); hang = 1.62f; float half = GateW * 0.5f - In(1.72f, out _); var cord = new Vector3[far ? 5 : 11]; for (int q = 0; q < cord.Length; q++) { float u = q / (cord.Length - 1f) * 2f - 1f; cord[q] = V(mid + u * half, 0f, hang + 0.1f * u * u); } k.Tube(cord, _ => 0.016f, far ? 3 : 5, c.cord, CampKit.Straw);
            }
            else
            {   // a bowed beam laid over both, and a thinner one under it
                var beam = new Vector3[far ? 5 : 11]; for (int q = 0; q < beam.Length; q++) { float u = q / (beam.Length - 1f) * 2f - 1f; beam[q] = V(mid + u * (mid + 0.32f), 0f, GateH + 0.12f - 0.15f * u * u); }
                k.Tube(beam, _ => 0.062f, far ? 6 : 9, c.pole, CampKit.Pole, Cut, 0.9f, 0.12f);
                if (!far) foreach (float x in new[] { 0f, GateW }) k.Lash(V(x, 0f, GateH), V(0.3f, 0f, 1f), 0.1f, c.cord, 0.11f, 5f, 0.012f);
            }
            for (int q = 0; q < (far ? 3 : 5); q++)
            {   // what hangs from it: strips of colour, and a painted hide in the middle
                float u = far ? 0.25f + q * 0.25f : q * 0.25f, x = mid + (u - 0.5f) * (c.boneFrame ? 0.84f : 0.96f), w = Mathf.Abs(u - 0.5f) < 0.01f ? 0.15f : 0.055f, h = w > 0.1f ? 0.36f : 0.24f - 0.05f * (q % 2), top = hang + (c.boneFrame ? 0.17f * (u - 0.5f) * (u - 0.5f) : 0.04f * (1f - 2f * Mathf.Abs(u - 0.5f))), sw = k.R(-0.03f, 0.03f);
                var tone = w > 0.1f ? c.hide : q % 2 == 0 ? c.paint2 : c.paint;
                k.Surface((a, v) => V(x + (a - 0.5f) * 2f * w * (w > 0.1f ? 1f - 0.25f * v * v : 1f - 0.7f * v), 0.02f * Mathf.Sin(a * 4f + q) + sw * v, top - h * v), far ? 2 : 5, far ? 2 : 6, (a, v) => Mul(tone, 1.05f - 0.2f * v), CampKit.Hide, 0.5f, 0.5f, _ => V(0f, 1f, 0f), true);
                if (w > 0.1f && !far) foreach (float s in new[] { -1f, 1f }) k.Paw(V(x, s * 0.032f + sw * 0.5f, top - h * 0.52f), V(0f, s, 0f), Up, 0.075f, c.paint, c.toes);
            }
            if (!leaf) return;
            // the leaf: hung on the near post, open a third of the way
            const float L = 1.66f, Open = 0.62f; var al = V(Mathf.Cos(Open), Mathf.Sin(Open), 0f); var o = V(0.15f, 0.03f, 0f); Vector3 P(float x, float z) => o + al * x + Up * (z + 0.035f * x);
            k.Stick(P(0f, 0.12f), P(0f, 1.16f), 0.042f, c.pole, far, 0.012f, 0f); k.Stick(P(L, 0.14f), P(L, 1f), 0.036f, c.pole, far, 0.012f, 0f);
            foreach (float z in new[] { 0.26f, 0.88f }) { k.Stick(P(-0.09f, z), P(L + 0.08f, z), 0.034f, c.pole, far, 0.012f, 0f); if (!far) { k.Lash(P(-0.08f, z), Up, 0.085f, c.cord, 0.07f, 4f, 0.011f); k.Lash(P(L, z), Up, 0.05f, c.cord, 0.07f, 4f, 0.009f); } }
            var off = V(-al.y, al.x, 0f) * 0.045f; k.Stick(P(0.04f, 0.27f) + off, P(L - 0.05f, 0.87f) + off, 0.028f, c.pole, far, 0.012f, 0f);
            int np = far ? 5 : 7; for (int q = 1; q <= np; q++) { float x = L * q / (np + 1f); k.Stick(P(x, 0.13f + k.R(0f, 0.04f)) - off * 0.8f, P(x + k.R(-0.02f, 0.02f), 0.98f + 0.13f * Mathf.Sin(x / L * 3.14159f) + k.R(-0.03f, 0.03f)) - off * 0.8f, 0.022f, k.Vary(c.pole, 0.1f), far, 0.015f, 0f); }
        }

        // ================================================================ the fish weir
        void WeirArm()
        {   // z 0: the stream's bed; the water ~0.4 m deep, so the stakes stand well out of it
            int ns = far ? 7 : 13; for (int i = 0; i < ns; i++) { float x = 0.03f + 1.95f * i / (ns - 1f) + k.R(-0.03f, 0.03f); k.Stick(V(x, 0f, -1.1f), V(x + k.R(-0.06f, 0.06f), k.R(-0.05f, 0.05f), k.R(0.86f, 1.2f)), k.R(0.026f, 0.036f), c.pole, far, 0.03f, 0.4f); }
            int nr = far ? 4 : 13; float dx = 1.95f / (ns - 1f); for (int r = 0; r < nr; r++) { var p = new Vector3[far ? 3 : ns * 2 - 1]; float z = 0.05f + 0.68f * r / (nr - 1f), xb = 2.04f - (r > nr - 4 ? k.R(0f, 0.5f) : 0f); for (int i = 0; i < p.Length; i++) { float x = Mathf.Lerp(-0.06f, xb, i / (p.Length - 1f)); p[i] = V(x, far ? 0f : 0.032f * Mathf.Cos((x - 0.03f) / dx * 3.14159f + 3.14159f * (r % 2)), z + 0.02f * Mathf.Sin(x * 4f + r)); } float rr = far ? 0.1f : k.R(0.019f, 0.031f); k.Tube(p, f => rr * (1f - 0.25f * f), far ? 4 : 5, k.Vary(Mul(c.pole, z < 0.4f ? 0.7f : 0.98f), 0.14f), CampKit.Pole, Cut, 0.8f); }
            for (int q = 0; q < N(18); q++) { float s = k.R() < 0.5f ? 1f : -1f; var b = V(k.R(0.1f, 1.95f), s * 0.03f, k.R(0.4f, 0.72f)); var d = V(k.R(-0.8f, 0.8f), s * k.R(0.3f, 0.8f), k.R(0.3f, 1.1f)).normalized; k.Tube(new[] { b, b + d * 0.13f, b + d * k.R(0.18f, 0.32f) }, f => 0.011f * (1.1f - 0.7f * f), 3, Wood); }
            for (int q = 0; q < N(9); q++) k.Blob(V(0.1f + 1.8f * q / (N(9) - 1f) + k.R(-0.12f, 0.12f), (q % 2 == 0 ? 1f : -1f) * 0.15f, -0.2f + k.R(-0.12f, 0.02f)), V(0.16f, 0.13f, 0.12f) * k.R(0.7f, 1.4f), q, c.stone, CampKit.Stone, 0.3f, true);
        }

        void WeirTrap()
        {   // a long basket on its side, its mouth at x = 0; staked down and standing half out of the water
            float[] xs = { 0f, 0.1f, 0.35f, 0.65f, 0.95f, 1.2f }, rs = { 0.33f, 0.335f, 0.3f, 0.235f, 0.15f, 0.06f }; const float zc = 0.36f;
            k.Surface((u, v) => { float f = v * 5f; int i = Mathf.Min(4, (int)f); f -= i; float a = u * 6.28319f, r = Mathf.Lerp(rs[i], rs[i + 1], f); return V(Mathf.Lerp(xs[i], xs[i + 1], f), Mathf.Cos(a) * r, zc + Mathf.Sin(a) * r); }, far ? 8 : 20, far ? 3 : 10, (u, v) => Mul(c.pole, 0.95f), CampKit.Wicker, 2f, 1.7f, p => V(0f, p.y, p.z - zc));
            k.Surface((u, v) => { float a = u * 6.28319f, r = Mathf.Lerp(0.315f, 0.09f, v); return V(0.01f + 0.3f * v, Mathf.Cos(a) * r, zc + Mathf.Sin(a) * r); }, far ? 8 : 20, 3, (u, v) => Mul(c.pole, 0.6f - 0.45f * v), CampKit.Wicker, 2f, 0.5f, p => V(-1f, -p.y, zc - p.z));
            k.Surface((u, v) => V(0.31f, Mathf.Cos(u * 6.28319f) * 0.095f * v, zc + Mathf.Sin(u * 6.28319f) * 0.095f * v), 8, 1, (u, v) => H("#120e0c"), CampKit.Plain, 1, 1, _ => V(-1, 0, 0));
            foreach (int i in far ? new[] { 0 } : new[] { 0, 2, 3, 4 }) { var ring = new Vector3[far ? 9 : 19]; for (int j = 0; j < ring.Length; j++) { float a = j / (ring.Length - 1f) * 6.28319f; ring[j] = V(xs[i], Mathf.Cos(a) * (rs[i] + 0.012f), zc + Mathf.Sin(a) * (rs[i] + 0.012f)); } k.Tube(ring, _ => i == 0 ? 0.028f : 0.015f, far ? 4 : 5, k.Vary(c.pole, 0.1f), CampKit.Pole); }
            foreach (float x in new[] { 0.06f, 0.8f }) foreach (float s in new[] { -1f, 1f }) { float y = s * (x < 0.5f ? 0.37f : 0.24f); k.Stick(V(x, y, -0.1f), V(x, y * 0.98f, k.R(0.86f, 1.05f)), 0.028f, c.pole, far, 0.02f, 0.3f); if (!far) k.Lash(V(x, y * 0.98f, zc + 0.12f), Up, 0.03f, c.cord, 0.07f, 4f); }
            if (!far) k.Lash(V(1.14f, 0f, zc), V(1, 0, 0), 0.075f, c.cord, 0.06f, 4f);
        }

        // ================================================================ the midden
        void Midden()
        {
            float o = k.R() * 20f; float Hm(float x, float y) { float d = Mathf.Sqrt(x * x + y * y * 1.35f); float e = Mathf.Clamp01(1f - d / 1.08f); return 0.36f * Mathf.Pow(e, 0.8f) * (1f + 1.5f * CampKit.N(x * 1.7f + o, y * 1.7f)) + 0.17f * CampKit.N(x * 4.2f, y * 4.2f + o) * Mathf.Min(1f, e * 3f); }
            k.Foot(Vector3.zero, Vector3.zero, -1.2f); k.edge = (u, v) => 1.3f * (1f - v);
            k.Surface((u, v) => { float a = u * 6.28319f, r = v * 1.32f * (1f + 0.3f * CampKit.N(Mathf.Cos(a) * 1.4f + o, Mathf.Sin(a) * 1.4f)); float x = Mathf.Cos(a) * r, y = Mathf.Sin(a) * r * 0.86f; return V(x, y, Mathf.Max(Hm(x, y) - 0.012f, 0.05f * (1f - v))); }, far ? 14 : 38, far ? 5 : 16, (u, v) =>
            {   // thrown down in layers: ash, burnt earth, soil
                float g = CampKit.N(u * 11f + o, v * 4f) * 2f + 0.35f * Mathf.Sin(v * 16f); return Color.Lerp(g > 0.18f ? Color.Lerp(c.earth, Ash, 0.75f) : g < -0.24f ? Color.Lerp(c.earth, Char, 0.6f) : c.earth, c.earth, Sm(0.8f, 1f, v)); }, CampKit.Earth, 5f, 1.3f, _ => Up); k.edge = null;
            for (int q = 0; q < N(7); q++) { float a = q * 0.95f + k.R(-0.3f, 0.3f), d = k.R(0.25f, 0.7f), x = Mathf.Cos(a) * d, y = Mathf.Sin(a) * d * 0.86f; k.Blob(V(x, y, Hm(x, y) - 0.03f), V(k.R(0.16f, 0.3f), k.R(0.13f, 0.22f), k.R(0.08f, 0.13f)), a, q % 3 == 0 ? Color.Lerp(c.earth, Ash, 0.5f) : q % 3 == 1 ? c.earth : Color.Lerp(c.earth, Char, 0.35f), CampKit.Earth, 0.4f, far); }      // each basketful thrown down
            Vector3 On(float a, float d, float up = 0f) { float x = Mathf.Cos(a) * d, y = Mathf.Sin(a) * d * 0.86f; return V(x, y, Hm(x, y) + up); }
            float sum = c.diet.x + c.diet.y + c.diet.z + 1e-4f, px = c.diet.x / sum, py = c.diet.y / sum, pz = c.diet.z / sum;
            int nb = far ? 4 : 4 + Mathf.RoundToInt(13f * py + 5f * pz); for (int q = 0; q < nb; q++) { float a = k.R() * 6.283f, d = 0.85f * Mathf.Sqrt(k.R()), b = k.R() * 6.283f, L = k.R(0.07f, 0.2f); var p = On(a, d, 0.02f); k.Bone(p - Dir(b) * L, p + Dir(b) * L + Up * k.R(-0.02f, 0.07f), k.R(0.014f, 0.026f), Mul(c.bone, k.R(0.78f, 1f)), far || q > 7); }
            if (py + pz > 0.25f) for (int q = 0; q < N(5); q++) { var b = V(-0.3f + q * 0.1f, 0.02f, Hm(-0.3f + q * 0.1f, 0.02f) - 0.02f); k.Horn(b, b + V(0.02f, 0.05f, 0.24f), b + V(0.04f, 0.24f, 0.3f), b + V(0.05f, 0.42f, 0.02f), 0.019f, c.bone, far, 0.5f); }
            for (int q = 0; q < N(4 + Mathf.RoundToInt(34f * pz)); q++) ShellAt(On(0.6f + k.R(-0.8f, 0.8f), k.R(0.2f, 0.9f), 0.012f), k.R(0.045f, 0.085f));
            for (int q = 0; q < N(Mathf.RoundToInt(38f * px)); q++)
            {
                var p = On(k.R() * 6.283f, 0.95f * Mathf.Sqrt(k.R()), 0.012f); int t = q % 4;
                if (t == 0) k.Blob(p, Vector3.one * k.R(0.018f, 0.03f), 0f, H("#7d5a3a"), CampKit.Leaf, 0.2f, true); else if (t == 1) LeafAt(p, Dir(k.R() * 6.3f) + Up * 0.2f, 0.16f, 0.04f, H("#8b7440"), 0.3f);
                else if (t == 2) { var d = Dir(k.R() * 6.3f); k.Surface((u, v) => { float a = u * 3.4f, b = (v - 0.5f) * 2.6f; return p + d * (Mathf.Sin(b) * 0.05f) + Vector3.Cross(d, Up) * (Mathf.Cos(a) * Mathf.Cos(b) * 0.045f) + Up * (0.045f - Mathf.Sin(a) * Mathf.Cos(b) * 0.04f); }, far ? 3 : 6, far ? 2 : 4, (u, v) => H("#9a7a4c"), CampKit.Leaf, 0.5f, 0.4f, _ => Up, true); }   // husks
                else k.Stem(p, p + Up * 0.04f + Dir(q) * 0.08f, p + Dir(q) * 0.19f, 0.012f, c.straw);
            }
            for (int q = 0; q < N(12); q++) k.Blob(On(k.R() * 6.283f, k.R(0.5f, 1.05f), 0.01f), V(0.045f, 0.035f, 0.025f) * k.R(0.6f, 1.5f), q, q % 3 == 0 ? Char : c.stone, CampKit.Stone, 0.4f, true);
            for (int q = 0; q < N(12); q++) Tuft(On(k.R() * 6.283f, k.R(0.98f, 1.12f)), k.R(0.12f, 0.24f), c.turf);
        }

        // ================================================================ the workshop
        void Anvil()
        {
            k.Foot(Vector3.zero, Vector3.zero, 0.34f);
            k.Blob(Up * 0.1f, V(0.37f, 0.3f, 0.24f), 0.2f, Mul(c.stone, 0.9f), CampKit.Stone, 0.3f, far);
            if (far) k.Surface((u, v) =>
            {   // a boulder sunk in the ground, its top worn flat and pale by the work
                float a = u * 6.28319f, b = v * 3.14159f, s = Mathf.Sin(b); float r = 1f + 0.36f * CampKit.N(Mathf.Cos(a) * 1.3f + 4f, Mathf.Sin(a) * 1.3f + v); return V(Mathf.Cos(a) * 0.36f * r * Mathf.Pow(s, 0.6f), Mathf.Sin(a) * 0.29f * r * Mathf.Pow(s, 0.6f), Mathf.Min(0.12f - 0.27f * Mathf.Cos(b), 0.335f + 0.025f * CampKit.N(Mathf.Cos(a) * s * 3f, Mathf.Sin(a) * s * 3f)));
            }, far ? 9 : 24, far ? 5 : 13, (u, v) => Mul(c.stone, v > 0.72f ? 1.12f : 0.72f + 0.3f * v), CampKit.Stone, 3f, 1.4f, p => p - Up * 0.1f);
            k.Dab(V(0f, 0f, 0.325f), Up, V(1, 0.2f, 0), 0.24f, 0.18f, Mul(c.stone, 1.16f), CampKit.Stone); k.Blob(V(0.14f, 0.08f, 0.385f), V(0.075f, 0.055f, 0.055f), 0.5f, Mul(c.stone, 0.75f), CampKit.Stone, 0.1f, far);
            k.Blob(V(-0.12f, -0.03f, 0.375f), V(0.07f, 0.06f, 0.05f), 0.2f, Flint, CampKit.Plain, 0.5f, true);
            for (int q = 0; q < N(34); q++) { float a = -1.57f + k.R(-1.3f, 1.3f), d = k.R(0.36f, 0.74f), L = k.R(0.025f, 0.07f); if (q < 5) { d = k.R(0.05f, 0.22f); } var p = Dir(a) * d + Up * (q < 5 ? 0.345f : 0.012f); var t = Dir(k.R() * 6.3f); k.Strip(new[] { p - t * L, p + Up * 0.006f, p + t * L * 0.6f }, new[] { L * 0.3f, L * 0.48f, L * 0.4f }, new[] { Up + t * 0.3f, Up, Up - t * 0.3f }, k.Vary(Flint, 0.16f), k.Vary(Color.Lerp(Flint, c.bone, 0.5f), 0.1f), CampKit.Plain, 0.3f, L * 0.5f, 0f, true); }
            k.Bone(V(0.42f, -0.26f, 0.03f), V(0.3f, 0.02f, 0.3f), 0.024f, c.bone, far);
            k.Stick(V(-0.5f, 0.2f, 0.03f), V(-0.32f, -0.42f, 0.035f), 0.014f, c.pole, far, 0.01f, 0f); k.Strip(new[] { V(-0.32f, -0.42f, 0.04f), V(-0.305f, -0.47f, 0.042f), V(-0.29f, -0.53f, 0.04f) }, new[] { 0.018f, 0.032f, 0.02f }, new[] { Up, Up, Up }, Flint, Flint, CampKit.Plain, 0.25f, 0.05f, 0f, true);  // a hafted point
            k.Blob(V(0.02f, 0.55f, 0.06f), V(0.24f, 0.14f, 0.08f), 0f, c.bark, CampKit.Pole, 0.2f, far); k.Litter(N(12), 0.35f, 0.8f, c.straw);
        }

        void HideFrame()
        {
            const float half = 0.68f, cz = 0.72f, hz = 0.66f; var save = k.xf; k.xf = Matrix4x4.Rotate(Quaternion.AngleAxis(-15f, V(1, 0, 0)));      // leaning back on its prop
            foreach (float s in new[] { -1f, 1f }) { k.Stick(V(s * half, 0.02f, -0.06f), V(s * half * 0.98f, 0.02f, cz + hz + 0.16f), 0.034f, c.pole, far, 0.015f, 0.5f); k.Stick(V(-half - 0.15f, -0.03f, cz + s * hz), V(half + 0.15f, -0.03f, cz + s * hz + 0.02f), 0.032f, c.pole, far, 0.015f, 0.4f); if (!far) foreach (float t in new[] { -1f, 1f }) k.Lash(V(s * half, 0f, cz + t * hz), V(1, 0, 1), 0.052f, c.cord, 0.08f, 4f, 0.01f); }
            float o = k.R() * 9f; Vector3 P(float u, float v) { float a = u * 6.28319f, r = v * Pelt(a, 0.62f); return V(Mathf.Cos(a) * r, 0.03f * CampKit.N(Mathf.Cos(a) * v * 2f + o, Mathf.Sin(a) * v * 2f) + 0.02f * v * v, cz + Mathf.Sin(a) * r); }
            k.Surface(P, far ? 18 : 56, far ? 2 : 7, (u, v) => { var cc = Color.Lerp(Color.Lerp(c.hide, H("#c69a6c"), 0.65f), H("#6b4427"), Sm(0.6f, 1f, v)); return Mul(cc, 1f + 0.2f * CampKit.N(Mathf.Cos(u * 6.283f) * v * 3f + o, Mathf.Sin(u * 6.283f) * v * 3f)); }, CampKit.Hide, 2f, 0.8f, _ => V(0, -1, 0), true);
            if (!far) for (int q = 0; q < 26; q++)
                {   // laced to the frame all the way round
                    float a = q / 26f * 6.283f + 0.05f; var p = P(a / 6.28319f, 0.975f); float cs = Mathf.Cos(a), sn = Mathf.Sin(a), m = Mathf.Min(half / Mathf.Max(1e-3f, Mathf.Abs(cs)), hz / Mathf.Max(1e-3f, Mathf.Abs(sn))); var e = V(cs * m, Mathf.Abs(cs) * m >= half - 0.01f ? 0.02f : -0.03f, cz + sn * m); k.Tube(new[] { p, Vector3.Lerp(p, e, 0.5f) - Up * 0.006f, e }, _ => 0.0065f, 3, c.cord, CampKit.Straw); k.Blob(p, Vector3.one * 0.013f, 0f, c.cord, CampKit.Straw, 0f, true);
                }
            k.xf = save;
            k.Stick(V(0.02f, 1.08f, -0.06f), V(0f, 0.36f, 1.3f), 0.032f, c.pole, far, 0.02f, 0.5f);
            if (!far) { k.Blob(V(0.55f, -0.22f, 0.035f), V(0.06f, 0.045f, 0.04f), 0.3f, Mul(c.stone, 0.9f), CampKit.Stone, 0.2f, true); k.Bone(V(0.3f, -0.3f, 0.02f), V(0.05f, -0.24f, 0.025f), 0.017f, c.bone, true); for (int q = 0; q < 5; q++) Tuft(V(-half + q * 0.33f, k.R(-0.05f, 0.08f), 0f), 0.15f, c.turf); }
        }

        // ================================================================ the yards: what's being made beside each hut
        /// <summary>A mat of what they thatch with, its rows bound across, an end frayed.</summary>
        void MatAt(Vector3 p, float yaw, float L, float W)
        {
            k.Foot(p - Dir(yaw) * (L - W) * 0.5f, p + Dir(yaw) * (L - W) * 0.5f, W * 0.42f);
            var d = Dir(yaw); var s = Dir(yaw + 1.571f); var col = c.roof == HutRoof.Reed ? c.reed : c.roof == HutRoof.Leaf ? Color.Lerp(c.leaf, c.straw, 0.6f) : c.straw; int n = far ? 4 : 9;
            for (int q = 0; q < n; q++) { float y = (q - (n - 1) / 2f) * W / n, e = k.R(-0.04f, 0.04f); var cc = k.Vary(col, 0.13f); var a = p + s * y; k.Strip(new[] { a - d * (L / 2f + e) + Up * 0.022f, a + Up * (0.03f + 0.008f * Mathf.Sin(q)), a + d * (L / 2f + e) + Up * 0.024f }, new[] { W / n * 0.62f, W / n * 0.62f, W / n * 0.62f }, new[] { Up, Up, Up }, Mul(cc, 0.92f), Mul(cc, 1.05f), CampKit.Straw, 0.22f, 0.06f, 0.04f, false, false, 0.36f); }
            if (!far) foreach (float t in new[] { -0.36f, 0f, 0.36f }) k.Tube(new[] { p + d * (t * L) - s * (W * 0.52f) + Up * 0.03f, p + d * (t * L) + Up * 0.045f, p + d * (t * L) + s * (W * 0.52f) + Up * 0.03f }, _ => 0.009f, 4, c.cord, CampKit.Straw, null, 0.4f);
        }

        void BasketAt(Vector3 p, float r, float h, bool half)
        {
            if (p.z < 0.02f) k.Foot(p, p, r * 0.85f);
            float R(float v) => r * (0.72f + 0.42f * Mathf.Sin(Mathf.Min(1f, v * 1.1f) * 1.9f)); k.Surface((u, v) => p + Dir(u * 6.28319f) * R(v) + Up * (h * v), far ? 7 : 16, far ? 2 : 5, (u, v) => c.pole, CampKit.Wicker, 2f, h / 0.62f, q => V(q.x - p.x, q.y - p.y, 0f));
            k.Surface((u, v) => p + Dir(u * 6.28319f) * (R(0.95f) * 0.94f * v) + Up * (h * 0.2f + h * 0.7f * v), far ? 7 : 16, 1, (u, v) => Mul(c.pole, 0.4f + 0.2f * v), CampKit.Wicker, 2f, 0.4f, _ => Up);
            if (half) for (int q = 0; q < (far ? 5 : 13); q++) { float a = q / 13f * 6.283f; k.Tube(new[] { p + Dir(a) * R(0.95f) + Up * h * 0.9f, p + Dir(a) * (R(1f) * 1.1f) + Up * (h + 0.1f), p + Dir(a + 0.1f) * (R(1f) * 1.3f) + Up * (h + k.R(0.16f, 0.26f)) }, _ => 0.009f, 3, Wood); }
            else { var ring = new Vector3[13]; for (int i = 0; i < 13; i++) ring[i] = p + Dir(i / 12f * 6.283f) * R(1f) + Up * h; k.Tube(ring, _ => 0.02f, 4, c.cord, CampKit.Straw, null, 0.4f); }
        }

        /// <summary>Someone's half-made basket on a mat, its withies laid by.</summary>
        void YardBasket()
        {
            MatAt(Vector3.zero, 0.3f, 1.35f, 0.85f); BasketAt(V(0.18f, 0.08f, 0.03f), 0.21f, 0.2f, true); BasketAt(V(-0.62f, 0.52f, -0.01f), 0.2f, 0.32f, false);
            for (int q = 0; q < N(5); q++) Fruit(V(-0.62f, 0.52f, 0.3f) + Dir(q * 1.3f) * 0.1f, k.R(0.045f, 0.06f), c.diet.x > 0.4f ? q : 1);
            for (int q = 0; q < N(12); q++) { float y = -0.24f + 0.016f * q; k.Stick(V(-0.55f + k.R(-0.05f, 0.05f), y, 0.05f + 0.012f * (q % 3)), V(0.12f + k.R(-0.1f, 0.12f), y - 0.06f, 0.05f), 0.009f, c.pole, far, 0.02f, 0f); }
            k.Blob(V(0.72f, -0.42f, 0.07f), V(0.2f, 0.17f, 0.1f), 0.4f, c.stone, CampKit.Stone, 0.25f, far); k.Litter(N(22), 0.6f, 1.15f, c.straw);
        }

        /// <summary>A skin pegged out flat to dry, a scraper and a second skin rolled by it, a log to sit on.</summary>
        void YardHide()
        {
            k.Foot(V(-0.18f, 0f, 0f), V(0.18f, 0f, 0f), 0.5f);
            float o = k.R() * 9f; var hc = Color.Lerp(c.hide, H("#c69a6c"), 0.5f); Vector3 P(float a, float v) { float r = v * Pelt(a, 0.66f); return Dir(a) * r + Up * (0.035f + 0.03f * CampKit.N(Mathf.Cos(a) * v * 3f + o, Mathf.Sin(a) * v * 3f) - 0.012f * v); }
            k.Surface((u, v) => P(u * 6.28319f, v), far ? 18 : 48, far ? 2 : 6, (u, v) => Color.Lerp(hc, H("#6b4427"), Sm(0.62f, 1f, v)), CampKit.Hide, 2f, 0.8f, _ => Up);
            for (int q = 0; q < N(13); q++) { float a = q / 13f * 6.283f; var p = P(a, 0.96f); k.Stick(p + Dir(a) * 0.05f + Up * 0.09f, p - Up * 0.06f, 0.013f, c.pole, far, 0f, 0f); }
            k.Log(V(0.4f, -0.95f, 0.095f), V(1.12f, -0.45f, 0.085f), 0.125f, c.bark);
            k.Tube(new[] { V(-0.95f, 0.35f, 0.09f), V(-0.9f, 0f, 0.1f), V(-0.95f, -0.35f, 0.09f) }, _ => 0.095f, far ? 5 : 9, Mul(c.hide, 0.8f), CampKit.Hide, Mul(c.hide, 0.55f), 0.6f, 0.2f); if (!far) k.Lash(V(-0.9f, 0f, 0.1f), V(0, 1, 0), 0.1f, c.cord, 0.06f, 3f, 0.011f);
            k.Blob(V(0.3f, 0.95f, 0.05f), V(0.09f, 0.07f, 0.06f), 0.6f, Mul(c.stone, 0.85f), CampKit.Stone, 0.2f, true); k.Blob(V(0.12f, 0.98f, 0.04f), V(0.07f, 0.055f, 0.045f), 0.2f, c.stone, CampKit.Stone, 0.2f, true); for (int q = 0; q < N(4); q++) k.Bone(V(-0.25f + 0.1f * q, 0.9f, 0.03f + 0.02f * (q % 2)), V(-0.4f + 0.12f * q, 1.18f, 0.035f), 0.02f, Mul(c.bone, 0.95f), true);
        }

        /// <summary>Where stone is worked: a seat, a block, a wide scatter of flakes, points laid out.</summary>
        void YardFlint()
        {
            k.Foot(V(-0.72f, 0f, 0f), V(-0.72f, 0f, 0f), 0.18f); k.Foot(V(0f, 0.05f, 0f), V(0f, 0.05f, 0f), 0.2f);
            k.Tube(new[] { V(-0.72f, 0f, -0.05f), V(-0.715f, 0.005f, 0.05f), V(-0.72f, 0f, 0.27f) }, f => 0.215f - 0.05f * Mathf.Min(1f, f * 2.2f), far ? 7 : 16, Mul(c.bark, 0.95f), CampKit.Pole, Mul(Cut, 0.8f), 0.7f, 0.2f);       // (a stump to sit on)
            k.Blob(V(0f, 0.05f, 0.08f), V(0.22f, 0.19f, 0.13f), 0.3f, c.stone, CampKit.Stone, 0.26f, far);
            for (int q = 0; q < N(5); q++) k.Blob(V(-0.2f + 0.14f * q, 0.52f + k.R(-0.06f, 0.06f), 0.04f), V(0.07f, 0.055f, 0.045f) * k.R(0.8f, 1.35f), q, q % 2 == 0 ? Flint : Mul(c.stone, 0.8f), CampKit.Stone, 0.35f, true);
            for (int q = 0; q < N(40); q++) { var p = Dir(k.R() * 6.283f) * (0.62f * Mathf.Sqrt(k.R(0.08f, 1f))) + Up * 0.012f; var t = Dir(k.R() * 6.283f); float L = k.R(0.025f, 0.065f); k.Strip(new[] { p - t * L, p + Up * 0.008f, p + t * L * 0.6f }, new[] { L * 0.3f, L * 0.5f, L * 0.4f }, new[] { Up, Up, Up }, k.Vary(Flint, 0.16f), k.Vary(Flint, 0.12f), CampKit.Stone, 0.3f, L * 0.5f, 0f, true); }
            for (int q = 0; q < N(3); q++) { var a = V(0.55f, -0.35f + 0.16f * q, 0.03f); k.Stick(a, a + V(-0.62f, 0.03f, 0f), 0.013f, c.pole, far, 0.01f, 0f); k.Blob(a + V(0.05f, 0f, 0f), V(0.07f, 0.028f, 0.012f), 0f, Flint, CampKit.Stone, 0.2f, true); }
        }

        /// <summary>Food spread on mats to dry in the sun, by what they eat; a grinding stone beside it.</summary>
        void YardMat()
        {
            MatAt(V(0f, 0.32f, 0f), 0f, 1.25f, 0.6f); MatAt(V(0.1f, -0.42f, 0f), 0.12f, 1.2f, 0.6f);
            for (int q = 0; q < N(30); q++) { var p = V(k.R(-0.5f, 0.5f), 0.32f + k.R(-0.22f, 0.22f), 0.055f); if (c.diet.y > 0.45f) k.Blob(p, V(0.07f, 0.03f, 0.012f), k.R() * 3f, Color.Lerp(MeatD, MeatL, k.R()), CampKit.Hide, 0.3f, true); else k.Blob(p, Vector3.one * k.R(0.022f, 0.035f), 0f, q % 3 == 0 ? H("#a8452f") : q % 3 == 1 ? H("#7d5a3a") : H("#b98a45"), CampKit.Leaf, 0.12f, true); }
            for (int q = 0; q < N(9); q++) { var p = V(-0.4f + 0.1f * q, -0.42f + k.R(-0.15f, 0.15f), 0.045f); if (c.diet.z > 0.3f) ShellAt(p, 0.07f); else LeafAt(p, Dir(k.R() * 6.283f), 0.22f, 0.055f, q % 2 == 0 ? H("#8b7440") : c.leaf, 0.1f, false); }
            var sv = k.xf; k.xf = sv * Matrix4x4.Translate(V(0.95f, 0.1f, 0f)); Quern(); k.xf = sv; BasketAt(V(-0.9f, -0.2f, -0.01f), 0.18f, 0.28f, false);
        }

        // ================================================================ the marker
        void Marker()
        {   // looks out along -y
            const float Hh = 1.92f; bool skull = c.diet.y + c.diet.z > 0.2f || c.boneFrame;
            k.Tube(new[] { V(0f, 0f, -0.12f), V(0.02f, 0.01f, 0.5f), V(-0.01f, 0.02f, 1.1f), V(0.02f, 0f, Hh) }, f => 0.066f - 0.018f * f, far ? 5 : 9, c.pole, CampKit.Pole, null, 0.9f, 0.16f);
            if (!far) for (int q = 0; q < 6; q++) { float z = 0.75f + q * 0.13f; var cc = q % 2 == 0 ? c.paint : c.paint2; float rr = 0.0615f; k.Surface((u, v) => Dir(u * 6.28319f) * (rr + 0.004f) + V(0.0f, 0.016f, z + (0.055f + 0.012f * Mathf.Sin(u * 19f)) * v), 10, 1, (u, v) => cc, CampKit.Daub, 1f, 0.2f, p => V(p.x, p.y - 0.016f, 0f)); }
            if (skull) { var sv = k.xf; k.xf = sv * Matrix4x4.TRS(V(0.02f, -0.045f, Hh - 0.13f), Quaternion.identity, Vector3.one * 1.45f); Skull(Vector3.zero); k.xf = sv; }
            else
            {   // plant eaters: a great plume of seeding grass in a wreath of leaves
                Bundle(V(0.02f, 0f, Hh - 0.16f), V(0.02f, 0f, Hh + 0.34f), 0.045f, 0.17f, c.straw, 12); Bundle(V(0.02f, 0f, Hh - 0.1f), V(0.05f, 0f, Hh + 0.5f), 0.02f, 0.08f, Color.Lerp(c.straw, c.leaf, 0.4f), 7);
                for (int q = 0; q < N(16); q++) LeafAt(Dir(q * 0.785f) * 0.05f + V(0.02f, 0f, Hh - 0.12f + 0.05f * (q % 2)), Dir(q * 0.785f) + Up * k.R(-0.6f, 0.5f), 0.27f, 0.06f, c.leaf); for (int q = 0; q < N(8); q++) k.Blob(Dir(q * 0.785f + 0.3f) * 0.085f + V(0.02f, 0f, Hh - 0.07f), Vector3.one * 0.03f, 0f, q % 2 == 0 ? c.paint : H("#a8452f"), CampKit.Leaf, 0.1f, true);
                if (!far) k.Lash(V(0.02f, 0f, Hh - 0.14f), Up, 0.062f, c.cord, 0.07f, 5f, 0.011f);
            }
            k.Stick(V(-0.38f, -0.075f, 1.63f), V(0.38f, -0.075f, 1.66f), 0.025f, c.pole, far, 0.02f, 0f); if (!far) k.Lash(V(0.01f, -0.04f, 1.645f), V(1, 0, 0.3f), 0.055f, c.cord, 0.08f, 5f, 0.011f);
            for (int q = 0; q < 5; q++)
            {
                if (q == 2) continue; float x = -0.33f + q * 0.165f, L = q % 4 == 0 ? 0.42f : 0.26f; var a = V(x, -0.075f, 1.63f); if (q % 4 == 0) { Bundle(a, a - Up * L, 0.018f, 0.055f, c.straw, 7); if (!far) k.Lash(a - Up * 0.06f, Up, 0.03f, c.cord, 0.03f, 3f, 0.008f); continue; }
                k.Tube(new[] { a, a - Up * L }, _ => 0.006f, 3, c.cord, CampKit.Straw); for (int j = 0; j < 3; j++) { var p = a - Up * (L - 0.075f * j); if (skull) k.Blob(p, V(0.02f, 0.02f, 0.03f), 0f, j % 2 == 0 ? c.bone : c.paint, CampKit.Stone, 0.15f, true); else k.Blob(p, V(0.026f, 0.026f, 0.034f), 0f, j % 2 == 0 ? c.paint : H("#8f6a3e"), CampKit.Leaf, 0.1f, true); }
            }
            for (int q = 0; q < N(8); q++) { float a = q * 0.8f; k.Blob(Dir(a) * k.R(0.13f, 0.2f) + Up * 0.03f, V(0.1f, 0.08f, 0.075f) * k.R(0.8f, 1.25f), a, c.stone, CampKit.Stone, 0.3f, true); if (!far) Tuft(Dir(a + 0.4f) * 0.25f, 0.2f, c.turf); }
        }

        void Skull(Vector3 p)
        {   // long in the snout, facing -y: brow, sockets, nose, teeth, horns
            float[] y = { 0.15f, 0.1f, 0.0f, -0.08f, -0.17f, -0.27f, -0.34f, -0.36f }, w = { 0.02f, 0.085f, 0.115f, 0.1f, 0.062f, 0.05f, 0.044f, 0.01f }, hh = { 0.02f, 0.085f, 0.1f, 0.088f, 0.062f, 0.046f, 0.036f, 0.01f }, zz = { 0.1f, 0.11f, 0.115f, 0.1f, 0.075f, 0.058f, 0.045f, 0.04f };
            k.Surface((u, v) => { float f = v * 7f; int i = Mathf.Min(6, (int)f); f -= i; float a = u * 6.28319f, cs = Mathf.Cos(a), sn = Mathf.Sin(a), ww = Mathf.Lerp(w[i], w[i + 1], f), h1 = Mathf.Lerp(hh[i], hh[i + 1], f); return p + V(Mathf.Sign(cs) * Mathf.Pow(Mathf.Abs(cs), 0.8f) * ww, Mathf.Lerp(y[i], y[i + 1], f), Mathf.Lerp(zz[i], zz[i + 1], f) + sn * h1 * (sn < 0f ? 0.72f : 1f)); }, far ? 7 : 16, far ? 5 : 14, (u, v) => Mul(c.bone, 0.88f + 0.12f * Mathf.Sin(u * 6.283f)), CampKit.Stone, 1f, 1f, q => q - p - V(0f, 0f, 0.08f) - V(0f, (q - p).y * 0.6f, 0f));
            var dk = H("#1e1816");
            foreach (float s in new[] { -1f, 1f })
            {
                k.Dab(p + V(s * 0.088f, -0.07f, 0.128f), V(s * 0.86f, -0.42f, 0.3f), Up, 0.037f, 0.034f, dk, CampKit.Plain); if (!far) k.Dab(p + V(s * 0.017f, -0.335f, 0.074f), V(s * 0.3f, -0.6f, 0.75f), V(0, 1, 0.2f), 0.022f, 0.01f, dk, CampKit.Plain);
                k.Tube(new[] { p + V(s * 0.112f, -0.01f, 0.165f), p + V(s * 0.1f, -0.085f, 0.178f), p + V(s * 0.055f, -0.125f, 0.15f) }, _ => 0.014f, far ? 3 : 5, c.bone, CampKit.Stone);   // brow
                for (int q = 0; q < N(6); q++) { float yy = -0.13f - 0.035f * q; var b = p + V(s * (0.05f - 0.002f * q), yy, 0.028f); k.Tube(new[] { b, b - Up * (q == 4 ? 0.05f : 0.027f) }, f => 0.0085f * (1.1f - 0.8f * f), 4, Mul(c.bone, 1.05f), CampKit.Stone); }
                k.Horn(p + V(s * 0.09f, 0.04f, 0.17f), p + V(s * 0.27f, 0.06f, 0.19f), p + V(s * 0.38f, 0.02f, 0.3f), p + V(s * 0.31f, -0.05f, 0.5f), 0.04f, Color.Lerp(c.bone, c.earth, 0.35f), far, 0.2f);
            }
            if (!far) { k.Dab(p + V(0f, -0.02f, 0.217f), V(0, -0.25f, 1), V(0, 1, 0), 0.05f, 0.018f, c.paint); foreach (float s in new[] { -1f, 1f }) k.Dab(p + V(s * 0.05f, -0.01f, 0.205f), V(s * 0.4f, -0.2f, 1), V(0, 1, 0), 0.035f, 0.012f, c.paint); }
        }

        // ================================================================ the granary
        void Granary()
        {
            const float s = 0.36f, gz = 0.44f, zb = 0.6f; var bone = c.boneFrame;
            for (int q = 0; q < 4; q++) { float x = q % 3 == 0 ? s : -s, y = q < 2 ? s : -s; if (bone) k.Bone(V(x, y, -0.08f), V(x, y, gz), 0.048f, c.bone, far); else k.Stick(V(x * 1.05f, y * 1.05f, -0.08f), V(x, y, gz), 0.046f, c.pole, far, 0.02f, 0.2f); k.Blob(V(x, y, gz), V(0.16f, 0.15f, 0.04f), q, c.stone, CampKit.Stone, 0.15f, far); }
            foreach (float x in new[] { -s, s }) k.Stick(V(x, -0.56f, gz + 0.075f), V(x, 0.56f, gz + 0.075f), 0.035f, c.pole, far, 0.01f, 0f); int nd = far ? 4 : 9; for (int q = 0; q < nd; q++) k.Stick(V(-0.62f, -0.5f + q / (nd - 1f), gz + 0.135f), V(0.62f, -0.5f + q / (nd - 1f) + k.R(-0.02f, 0.02f), gz + 0.135f), 0.026f, c.pole, far, 0.02f, 0f);
            bool mud = c.wall == HutWall.Daub || c.wall == HutWall.Stone; int lay = mud ? CampKit.Daub : CampKit.Wicker; float[] r = { 0.42f, 0.535f, 0.585f, 0.56f, 0.49f, 0.45f }, z = { zb, zb + 0.13f, zb + 0.32f, zb + 0.52f, zb + 0.74f, zb + 0.86f };
            Lathe(r, z, Vector3.zero, far ? 12 : 30, far ? 1 : 3, (u, v) => Mul(mud ? c.mud : c.pole, (0.75f + 0.3f * v) * (v > 0.8f ? 0.65f : 1f)), lay, 4f, mud ? 1f : 1.5f, 0.06f);
            if (!far) for (int q = 0; q < 9; q++) { float a = -1.57f + (q - 4) * 0.24f; k.Dab(Dir(a) * 0.592f + Up * (zb + 0.4f + (q % 2) * 0.08f), Dir(a), Up, 0.045f, 0.022f, q % 2 == 0 ? c.paint : c.paint2); }
            if (!far) foreach (float t in new[] { 0.2f, 0.62f }) { var ring = new Vector3[27]; for (int i = 0; i < 27; i++) ring[i] = Dir(i / 26f * 6.28319f) * ((t < 0.5f ? 0.555f : 0.55f) + 0.022f) + Up * (zb + t); k.Tube(ring, _ => 0.015f, 4, c.cord, CampKit.Straw, null, 0.4f); }
            Cap(zb + 0.72f, 0.76f, 0.82f);
        }

        /// <summary>A small roof as this people makes them: z0 its eave, r its reach, h its height.</summary>
        void Cap(float z0, float r, float h)
        {
            float cv = c.shape.roofCurve * 0.6f; float Pr(float d) => Mathf.Lerp(1f - d, cv > 0f ? Mathf.Sqrt(Mathf.Max(0f, 1f - d * d)) : (1f - d) * (1f - d), Mathf.Abs(cv)); Vector3 P(float a, float d, float l = 0f) => Dir(a) * (d * r * (1f + 0.05f * Mathf.Sin(a * 2f + 1f))) + Up * (z0 + Pr(d) * h + l);
            bool grass = c.roof == HutRoof.Grass || c.roof == HutRoof.Reed || c.roof == HutRoof.Turf, leaf = c.roof == HutRoof.Leaf, hide = c.roof == HutRoof.Hide; var col = leaf ? c.leaf : hide ? c.hide : c.roof == HutRoof.Bark ? c.bark : c.roof == HutRoof.Reed ? c.reed : c.straw; int lay = leaf ? CampKit.Leaf : hide ? CampKit.Hide : c.roof == HutRoof.Bark ? CampKit.Pole : CampKit.Straw;
            k.Surface((u, v) => P(u * 6.28319f, 1f - v * 0.97f, hide ? -0.03f * Mathf.Abs(Mathf.Sin(u * 3.14159f * 7f)) * (1f - v) : 0f), far ? 12 : 28, far ? 3 : 7, (u, v) => Mul(col, far || hide ? 0.95f : 0.5f), lay, 5f, 1f, p => V(p.x, p.y, 0.4f));
            k.Surface((u, v) => Vector3.Lerp(P(u * 6.28319f, 1f), Dir(u * 6.28319f) * 0.4f + Up * (z0 + 0.08f), v), far ? 12 : 28, 1, (u, v) => Mul(col, 0.35f), lay, 5f, 0.4f, _ => -Up);
            if (!far && !hide) for (int j = 0; j < 5; j++)
                {
                    float d0 = 1.06f - j * 0.2f; int n = Mathf.Max(6, Mathf.RoundToInt(6.283f * r * d0 / (leaf ? 0.2f : 0.15f)));
                    for (int q = 0; q < n; q++)
                    {
                        float a = (q + 0.5f * (j % 2) + k.R(-0.2f, 0.2f)) / n * 6.283f, d1 = Mathf.Max(0.03f, d0 - 0.36f); var dd = Dir(a); var nn = (dd * h + Up * r).normalized; var cc = k.Vary(col, 0.17f, 0.05f); if (leaf && k.R() < 0.15f) cc = H("#94713f"); float w = 3.14159f * r * d0 / n * 1.3f, dm = (d0 + d1) / 2f; float drop = j == 0 ? -0.05f : 0f;
                        k.Strip(new[] { P(a, d1, 0.02f), P(a, dm, 0.035f), P(a, Mathf.Min(d0, 1f), 0.05f + drop * 0.5f) + dd * Mathf.Max(0f, d0 - 1f) * r + Up * drop }, new[] { w * 0.55f, w * 0.9f, w * (leaf ? 0.6f : 1f) }, new[] { nn, nn, nn }, Mul(cc, 0.65f), Mul(cc, 1.1f), lay, leaf ? -0.25f : 0.35f, k.R(0.04f, 0.12f), k.R(0.04f, 0.12f), leaf, false, 0.36f);
                    }
                }
            if (hide) { if (!far) for (int q = 0; q < 7; q++) { float a = (q + 0.5f) / 7f * 6.283f; k.Tube(new[] { P(a, 1f, 0.01f), P(a, 0.5f, 0.02f), P(a, 0.08f, 0.03f) }, _ => 0.012f, 4, c.cord, CampKit.Straw); } for (int q = 0; q < 4; q++) { var d = Dir(q * 1.57f + 0.4f); k.Stick(Up * (z0 + h - 0.1f) - d * 0.05f, Up * (z0 + h + 0.28f) + d * 0.13f, 0.018f, c.boneFrame ? c.bone : c.pole, far, 0.02f, 0f); } }
            else Bundle(Up * (z0 + h - 0.12f), Up * (z0 + h + 0.18f), 0.06f, 0.11f, leaf ? Color.Lerp(c.leaf, c.straw, 0.5f) : col, 9);
            if (!far) k.Lash(Up * (z0 + h - 0.01f), Up, 0.085f, c.cord, 0.05f, 4f, 0.011f);
        }

        // ================================================================ the torch
        void Torch()
        {
            k.Stick(V(0f, 0f, -0.1f), V(0.02f, 0.01f, 1.36f), 0.036f, c.pole, far, 0.012f, 0.4f);
            if (!far) for (int q = 0; q < 3; q++) k.Lash(V(0.01f, 0.005f, 0.86f + 0.12f * q), Up, 0.035f, q == 1 ? c.paint2 : c.paint, 0.055f, 5f, 0.008f);
            var tp = V(0.02f, 0.01f, 0f); k.shade = p => p.z < 1.3f ? 1f : Mathf.Lerp(1f, 0.2f, Sm(1.42f, 1.58f, p.z)); var hc = c.diet.y > 0.5f ? Mul(c.hide, 0.9f) : Mul(c.straw, 0.9f);
            Lathe(new[] { 0.03f, 0.07f, 0.092f, 0.085f, 0.04f, 0.0f }, new[] { 1.16f, 1.25f, 1.4f, 1.52f, 1.585f, 1.6f }, tp, far ? 6 : 12, far ? 1 : 2, (u, v) => hc, c.diet.y > 0.5f ? CampKit.Hide : CampKit.Straw, 1f, 0.6f, 0.16f);
            Bundle(tp + Up * 1.2f, tp + Up * 1.54f, 0.06f, 0.098f, hc, 10); k.shade = null;
            if (!far) { foreach (float z in new[] { 1.24f, 1.37f }) k.Lash(tp + Up * z, V(0.15f, 0, 1), z < 1.3f ? 0.075f : 0.098f, c.cord, 0.045f, 3f, 0.011f); for (int q = 0; q < 5; q++) { var e = Ember; e.a = 0.2f; k.Blob(tp + Dir(q * 1.3f) * 0.05f + Up * 1.585f, Vector3.one * 0.018f, 0f, e, CampKit.Plain, 0.2f, true); } }
            for (int q = 0; q < N(6); q++) { float a = q * 1.05f; k.Blob(Dir(a) * 0.115f + Up * 0.02f, V(0.08f, 0.07f, 0.055f) * k.R(0.8f, 1.25f), a, c.stone, CampKit.Stone, 0.3f, true); }
            if (!far) for (int q = 0; q < 4; q++) Tuft(Dir(q * 1.6f + 0.5f) * 0.18f, 0.16f, c.turf);
        }
    }
}
