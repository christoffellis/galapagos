using System;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Everything in a camp but its huts, built for one people (CampCulture): the nest, the hearth, the wind wall, the
    /// drying rack, stores, pen, weir, workshop, marker, torches and the midden. What each is made of follows what they
    /// have, what hangs and lies about follows what they eat. Frames, sizes and origins as EvoCamp / EvoHome / EvoHearth.glb's
    /// parts of the same names (metres, z up, z = 0 the ground), so EvoNests places them the same way.</summary>
    public sealed partial class CampGear
    {
        readonly CampKit k; readonly CampCulture c; readonly bool far;
        static readonly Vector3 Up = CampKit.Up;
        static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);
        static Vector3 Dir(float a) => CampKit.Dir(a);
        static Color Mul(Color a, float f) => CampKit.Mul(a, f);
        static Color H(string h) { ColorUtility.TryParseHtmlString(h, out var o); return o; }
        static float Sm(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }
        static readonly Color Char = H("#2b2523"), Ash = H("#a8a199"), Cut = H("#c3a67c"), MeatD = H("#57302a"), MeatL = H("#85503f"), Fat = H("#dcb798"), Fish = H("#8fa0a0"), Ember = H("#ff6a1e"), Shell = H("#d6cab4"), Sprout = H("#5e9a4a"), Flint = H("#a9a59b");

        CampGear(CampCulture cu, bool f, int seed, float sx) { c = cu; far = f; k = new CampKit(seed, sx) { distant = f }; }

        /// <summary>The part `name` (as the model files name them) for this people; null: no such part here.</summary>
        public static Mesh Build(string name, CampCulture cu, bool far, float sx = -1f)
        {
            int seed = cu.seed * 131; foreach (char ch in name) seed = unchecked(seed * 31 + ch);
            var g = new CampGear(cu, far, seed, sx);
            if (!g.Make(name)) return null;
            return g.k.Done(name + (far ? "_Far" : ""));
        }

        bool Make(string n)
        {
            switch (n)
            {
                case "Home_Bed": Nest(); return true;
                case "Nest_Mound": EggMound(); return true;
                case "Home_Stone": RingStone(); return true;
                case "Home_Cairn": Cairn(); return true;
                case "Home_Standing": Standing(); return true;
                case "Hearth_Ash": HAsh(); return true;
                case "Hearth_Ring": HRing(); return true;
                case "Hearth_Teepee": HTeepee(); return true;
                case "Hearth_Star": HStar(); return true;
                case "Hearth_Kindling": for (int q = 0; q < N(9); q++) { float a = k.R(-0.5f, 0.5f); var p = V(-0.62f + k.R(-0.14f, 0.14f), k.R(-0.16f, 0.16f), 0.025f + 0.05f * k.R()); k.Stick(p - Dir(a) * 0.2f, p + Dir(a) * 0.22f, 0.014f, c.pole, far, 0.05f, 0.3f); } return true;
                case "Hearth_Woodpile": Logs(new[] { 4, 3, 2 }, 0.05f, 0.3f, false); return true;
                case "Hearth_Quern": Quern(); return true;
                case "Hearth_Bones": Bones(); return true;
                case "Hearth_Shells": for (int q = 0; q < N(16); q++) { var d = Dir(k.R() * 6.3f) * (0.33f * Mathf.Sqrt(k.R())); ShellAt(V(d.x, d.y, 0.012f + 0.02f * k.R()), k.R(0.045f, 0.075f)); } return true;
                case "Hearth_Slab": k.Blob(V(0.36f, 0f, 0.15f), V(0.2f, 0.23f, 0.03f), 0f, Mul(c.stone, 0.62f), CampKit.Stone, 0.12f, far); return true;
                case "Hearth_Spit": HSpit(); return true;
                case "Hearth_Roast": Haunch(V(0f, -0.24f, 0.86f), V(0f, 0.24f, 0.86f), 0.1f, H("#6d3320")); return true;
                case "Hearth_Smoker": Smoker(); return true;
                case "Hearth_Oven": Oven(); return true;
                case "Hearth_Seat": Seat(); return true;
                case "Hearth_Litter": Trampled(); return true;
                case "Hearth_Wall": for (int r = 0; r < 3; r++) for (int q = 0; q < 6 - r; q++) { float a = (q - (5 - r) / 2f) * 0.21f; k.Blob(V(Mathf.Cos(a) * 0.86f, Mathf.Sin(a) * 0.86f, 0.06f + r * 0.1f), V(0.095f, 0.11f, 0.065f) * k.R(0.85f, 1.15f), a, Soot(c.stone, 0.35f), CampKit.Stone, 0.25f, far || r > 0); } return true;
                case "Larder_Pit": Pit(); return true;
                case "Larder_Lid": Lid(); return true;
                case "Larder_Heap": Heap(); return true;
                case "Windbreak": Windbreak(); return true;
                case "Rack_Frame": RackFrame(); return true;
                case "Rack_Strips": RackStrips(); return true;
                case "Grove_Bed": GroveBed(); return true;
                case "Grove_Sapling": Sapling(); return true;
                case "Digging_Stick": k.Stick(V(0f, 0f, -0.08f), V(0.3f, 0.06f, 1.12f), 0.026f, c.pole, far, 0.03f, 0f); for (int q = 0; q < N(9); q++) k.Blob(V(-0.28f + k.R(-0.2f, 0.2f), k.R(-0.2f, 0.2f), 0.03f), V(1.2f, 1f, 0.7f) * k.R(0.04f, 0.1f), k.R() * 6f, Mul(c.earth, 0.75f), CampKit.Earth, 0.4f, true); return true;
                case "Fence_Post": Post(); return true;
                case "Fence_Rails": Rails(); return true;
                case "Fence_Gate": Gate(true); return true;
                case "Fence_Arch": Gate(false); return true;
                case "Weir_Arm": WeirArm(); return true;
                case "Weir_Trap": WeirTrap(); return true;
                case "Midden": Midden(); return true;
                case "Work_Anvil": Anvil(); return true;
                case "Work_HideFrame": HideFrame(); return true;
                case "Marker": Marker(); return true;
                case "Granary": Granary(); return true;
                case "Torch": Torch(); return true;
                case "Woodpile": Logs(new[] { 5, 4, 3, 2 }, 0.075f, 0.58f, true); return true;
                case "Yard_Basket": YardBasket(); return true;
                case "Yard_Hide": YardHide(); return true;
                case "Yard_Flint": YardFlint(); return true;
                case "Yard_Mat": YardMat(); return true;
                case "Work_Yard": YardHide(); return true;
                case "Carry_Meat": Haunch(V(-0.2f, 0f, 0f), V(0.2f, 0f, 0f), 0.085f, MeatL); return true;
                case "Carry_Fruit": for (int q = 0; q < 4; q++) LeafAt(V(-0.02f, 0f, -0.05f), Dir(q * 1.57f + 0.4f) + Up * 0.25f, 0.24f, 0.075f, c.leaf); for (int q = 0; q < 3; q++) Fruit(V((q - 1) * 0.1f, 0.02f * q, 0.01f), 0.062f, q); return true;
            }
            return false;
        }

        // ================================================================ helpers
        int N(int n) => far ? Mathf.Max(2, Mathf.RoundToInt(n * 0.35f)) : n;
        static Color Soot(Color a, float s) => Color.Lerp(a, Char, s);
        Color Wood => k.Vary(c.pole, 0.14f);

        void Lathe(float[] r, float[] z, Vector3 at, int nu, int per, Func<float, float, Color> col, int layer, float tu, float tv, float lump = 0.04f, bool inside = false)
        {
            int n = r.Length - 1; float o = k.R() * 30f;
            Vector3 P(float u, float v)
            {
                float f = Mathf.Clamp01(v) * n; int i = Mathf.Min(n - 1, (int)f); f -= i; float a = u * 6.28319f;
                float rr = Mathf.Lerp(r[i], r[i + 1], f) * (1f + lump * 2f * CampKit.N(Mathf.Cos(a) * 1.4f + o, Mathf.Sin(a) * 1.4f + v * 2f)); return at + Dir(a) * rr + Up * Mathf.Lerp(z[i], z[i + 1], f);
            }
            k.Surface(P, nu, n * per, col, layer, tu, tv, p => { var d = p - at; float s = inside ? -1f : 1f; return new Vector3(d.x * s, d.y * s, 0.12f); });
        }

        /// <summary>One leaf from p out along d (drooping), L long, w its half-width.</summary>
        void LeafAt(Vector3 p, Vector3 d, float L, float w, Color col, float droop = 0.25f, bool both = true)
        {
            d = d.normalized; var n = Vector3.Cross(Vector3.Cross(d, Up), d).normalized; if (n.sqrMagnitude < 0.1f) n = V(1, 0, 0); var cc = k.Vary(col, 0.16f, 0.05f);
            k.Strip(new[] { p, p + d * L * 0.4f - Up * droop * L * 0.12f, p + d * L * 0.8f - Up * droop * L * 0.6f }, new[] { w * 0.4f, w, w * 0.65f }, new[] { n, n, n }, Mul(cc, 0.75f), Mul(cc, 1.1f), CampKit.Leaf, -0.25f, L * 0.2f, 0f, true, both && !far);
        }

        void Tuft(Vector3 p, float L, Color col, float lean = 0.5f, int n = 5)
        {
            if (far) n = 2;
            for (int j = 0; j < n; j++) { var d = Dir(k.R() * 6.283f); var t = (Up + d * k.R(0.1f, lean)).normalized; k.Stem(p, p + t * L * 0.5f, p + t * L * k.R(0.7f, 1.1f) + d * L * 0.15f, k.R(0.007f, 0.013f), k.Vary(col, 0.2f)); }
        }

        /// <summary>A bundle of dry grass (or leaves) from a to b, splaying a little, frayed at b.</summary>
        void Bundle(Vector3 a, Vector3 b, float r0, float r1, Color col, int n = 8)
        {
            var t = (b - a).normalized; var s = Vector3.Cross(t, Mathf.Abs(t.z) < 0.9f ? Up : V(1, 0, 0)).normalized; var u = Vector3.Cross(t, s); if (far) n = 4;
            for (int q = 0; q < n; q++)
            {
                float an = (q + k.R(-0.2f, 0.2f)) / n * 6.283f; var d = s * Mathf.Cos(an) + u * Mathf.Sin(an); var cc = k.Vary(col, 0.16f); float w = Mathf.PI * Mathf.Max(r0, r1) / n * 1.2f;
                k.Strip(new[] { a + d * r0, Vector3.Lerp(a, b, 0.5f) + d * Mathf.Lerp(r0, r1, 0.4f), b + d * r1 }, new[] { w * 0.7f, w * 0.9f, w }, new[] { d, d, d }, Mul(cc, 0.75f), Mul(cc, 1.08f), CampKit.Straw, 0.35f, 0.1f, 0.06f, false, true, 0.36f);
            }
        }

        void Fruit(Vector3 p, float r, int kind)
        {
            var col = (kind % 4) switch { 0 => H("#a8452f"), 1 => H("#c4833a"), 2 => H("#7d4358"), _ => H("#93994a") };
            k.Blob(p, V(r, r, r * (kind % 4 == 1 ? 1.2f : 0.92f)), k.R() * 6f, col, CampKit.Leaf, 0.06f, far, 2.4f);
            if (!far) k.Tube(new[] { p + Up * r * 0.8f, p + Up * r * 1.25f + Dir(k.R() * 6f) * r * 0.25f }, _ => r * 0.1f, 3, Mul(c.pole, 0.7f));
        }

        void ShellAt(Vector3 p, float s)
        {
            float yaw = k.R() * 6.283f, tilt = k.R(0.15f, 0.5f); var f = Dir(yaw); var sd = Dir(yaw + 1.5708f); var cc = k.Vary(k.R() < 0.3f ? H("#8d8a93") : Shell, 0.1f);
            k.Surface((u, v) => { float a = (u - 0.5f) * 2.5f, rr = v * s * (1f + 0.07f * Mathf.Cos(a * 14f)); return p + f * (Mathf.Cos(a) * rr - s * 0.4f) + sd * (Mathf.Sin(a) * rr) + Up * (s * 0.42f * Mathf.Sin(v * 2.4f) * Mathf.Cos(a) + f.x * 0f + tilt * v * s * 0.15f); }, far ? 4 : 9, far ? 1 : 3, (u, v) => Mul(cc, 0.75f + 0.3f * v + 0.08f * Mathf.Cos(u * 38f)), CampKit.Stone, 0.4f, 0.2f, _ => Up, false);
        }

        void Haunch(Vector3 a, Vector3 b, float r, Color col)
        {
            var d = b - a;
            k.Tube(new[] { a - d * 0.12f, a + d * 0.04f, a + d * 0.3f, a + d * 0.55f, a + d * 0.78f, a + d * 0.9f }, f => r * (f < 0.02f ? 0.55f : 1.12f - 0.72f * Mathf.Pow(Mathf.Clamp01(f), 1.6f)) * (f > 0.97f ? 0.7f : 1f), far ? 5 : 10, col, CampKit.Hide, Fat, 0.5f, 0.16f, Mul(col, 0.8f));
            k.Bone(a + d * 0.8f, b + d * 0.3f, r * 0.27f, c.bone, true);
        }

        static readonly float[] PeltLegs = { 0.72f, 2.42f, 3.93f, 5.5f };
        static float Pelt(float a, float R)
        {
            float r = 0.74f + 0.05f * Mathf.Sin(a * 3f + 1f); foreach (float l in PeltLegs) { float d = Mathf.Abs(Mathf.DeltaAngle(a * Mathf.Rad2Deg, l * Mathf.Rad2Deg)) * Mathf.Deg2Rad; r += 0.33f * Mathf.Exp(-d * d * 22f); }
            { float d = Mathf.Abs(Mathf.DeltaAngle(a * Mathf.Rad2Deg, 90f)) * Mathf.Deg2Rad; r += 0.16f * Mathf.Exp(-d * d * 14f); d = Mathf.Abs(Mathf.DeltaAngle(a * Mathf.Rad2Deg, 270f)) * Mathf.Deg2Rad; r += 0.12f * Mathf.Exp(-d * d * 40f); }
            return r * R * (1f + 0.03f * Mathf.Sin(a * 17f));
        }

        // ================================================================ the home
        /// <summary>The nest: a trampled hollow walled with sticks laid round and through each other, their ends poking out,
        /// lined with what's soft: grass with leaves over it, down and fur where they hunt.</summary>
        void Nest()
        {
            float o = k.R() * 20f; const float R = 1.08f; bool leafy = c.roof == HutRoof.Leaf, furs = c.diet.y + c.diet.z > 0.4f || c.roof == HutRoof.Hide;
            float Rim(float a) => 0.27f + 0.1f * CampKit.N(Mathf.Cos(a) * 1.6f + o, Mathf.Sin(a) * 1.6f) * 2f;
            float Hgt(float r, float a) { float x = r / R; return Mathf.Max(0f, x < 0.62f ? 0.045f + 0.03f * CampKit.N(x * 6f + o, a) : 0.045f + (Rim(a) - 0.05f) * Sm(0.62f, 0.93f, x) * (1f - Sm(0.98f, 1.24f, x))); }
            var bed = Color.Lerp(c.straw, c.earth, 0.35f);
            k.Surface((u, v) => { float a = u * 6.28319f, r = v * R * 1.12f; return Dir(a) * (r * (1f + 0.04f * CampKit.N(Mathf.Cos(a) + o, Mathf.Sin(a)))) + Up * (Hgt(r, a) - 0.012f - 0.12f * Sm(0.93f, 1f, v)); }, far ? 16 : 40, far ? 6 : 16, (u, v) => Mul(bed, v < 0.55f ? 0.85f - 0.2f * v : 0.55f), CampKit.Straw, 6f, 1.6f, _ => Up);
            int nc = far ? 2 : 4, per = far ? 6 : 15;
            for (int j = 0; j < nc; j++) for (int q = 0; q < per; q++)
            {   // the wall: courses of branches as thick as a wrist, each woven out over its neighbour and in under the next
                float a = (q + 0.5f * (j % 2) + k.R(-0.2f, 0.2f)) / per * 6.283f, span = 6.283f / per * k.R(1.9f, 2.7f), rd = far ? 0.08f : k.R(0.022f, 0.042f), lay = (j + 0.4f) / nc; int n = far ? 3 : 7; var p = new Vector3[n]; float sg = q % 2 == 0 ? 1f : -1f;
                for (int i = 0; i < n; i++) { float t = i / (n - 1f), aa = a + span * (t - 0.5f); p[i] = Dir(aa) * (R * (1.13f - 0.13f * lay) + 0.045f * sg * Mathf.Cos(t * 9.4f) + 0.02f * Mathf.Sin(q * 3f + i)) + Up * (Rim(aa) * lay * 0.98f + 0.03f + 0.035f * sg * (t - 0.5f) * 2f); }
                k.Tube(p, f => rd * (1.1f - 0.5f * f), far ? 4 : 6, k.Vary(q % 5 == 0 ? Color.Lerp(c.straw, c.pole, 0.4f) : Mul(c.pole, k.R(0.72f, 1.05f)), 0.14f), CampKit.Pole, Cut, 0.6f, 0.16f);
            }
            for (int q = 0; q < N(120); q++)
            {   // the sticks: each bends round part of the wall, one end in it and the other out past it
                float a = k.R() * 6.283f, span = k.R(0.35f, 1.0f), lay = k.R(), r0 = R * k.R(0.82f, 1.1f), r1 = r0 + k.R(-0.12f, 0.26f) + (k.R() < 0.5f ? k.R(0.12f, 0.32f) : 0f); int n = far ? 3 : 5; var p = new Vector3[n];
                for (int i = 0; i < n; i++) { float t = i / (n - 1f), aa = a + span * (t - 0.5f) * (q % 2 == 0 ? 1f : -1f), rr = Mathf.Lerp(r0, r1, t * t); p[i] = Dir(aa) * rr + Up * (Mathf.Lerp(0.03f, Rim(aa) + 0.03f, lay) * (0.55f + 0.45f * Mathf.Sin(3.14f * Mathf.Clamp01(t + 0.15f))) + 0.13f * (t - 0.5f) * (lay - 0.2f)); }
                var cc = Color.Lerp(Mul(c.pole, k.R(0.62f, 1.1f)), c.straw, k.R() < 0.2f ? 0.5f : 0f); float rd = k.R(0.011f, 0.026f); k.Tube(p, f => rd * (1.1f - 0.55f * f), far ? 3 : 4, cc, CampKit.Pole, k.R() < 0.35f ? Cut : (Color?)null, 0.8f, 0f);
            }
            for (int q = 0; q < N(70); q++)
            {   // grass worked in over the wall and down into the hollow
                float a = k.R() * 6.283f, ra = R * k.R(0.86f, 1f), tw = k.R(-0.5f, 0.5f); var d = Dir(a); var s = V(-d.y, d.x, 0f); var p = new Vector3[4]; var nr = new Vector3[4];
                for (int i = 0; i < 4; i++) { float t = i / 3f, rr = Mathf.Lerp(ra, R * 0.4f, t); var w = d * rr + s * (tw * t * 0.6f); p[i] = V(w.x, w.y, Hgt(w.magnitude, a) + 0.02f + 0.025f * k.R()); nr[i] = (Up - d * (t < 0.6f ? 0.7f : 0.1f)).normalized; }
                var cc = k.Vary(leafy ? Color.Lerp(c.straw, c.leaf, 0.3f) : c.straw, 0.2f); k.Strip(p, new[] { 0.06f, 0.08f, 0.09f, 0.08f }, nr, Mul(cc, 0.8f), Mul(cc, 1.04f), CampKit.Straw, 0.25f, 0.08f, 0.05f, false, false, 0.36f);
            }
            for (int q = 0; q < N(leafy ? 60 : 26); q++) { float a = k.R() * 6.283f, r = 0.68f * Mathf.Sqrt(k.R()); var p = Dir(a) * r + Up * (0.075f + 0.03f * k.R()); LeafAt(p, Dir(k.R() * 6.283f) + Up * k.R(0f, 0.25f), k.R(0.14f, 0.26f), k.R(0.035f, 0.06f), k.R() < 0.3f ? Color.Lerp(c.leaf, H("#9a7440"), 0.7f) : c.leaf, 0.2f, false); }
            if (furs)
                k.Surface((u, v) => { float a = u * 6.28319f, r = v * Pelt(a, 0.62f); var p = Dir(a + 0.6f) * r; return p + Up * (0.115f + 0.03f * CampKit.N(p.x * 4f + o, p.y * 4f) - 0.045f * v * v); }, far ? 14 : 34, far ? 2 : 5, (u, v) => Mul(c.hide, v > 0.9f ? 0.65f : 0.95f), CampKit.Hide, 2f, 0.7f, _ => Up);
            for (int q = 0; q < N(20); q++) { float a = k.R() * 6.283f, r = 0.66f * Mathf.Sqrt(k.R()); var p = Dir(a) * r + Up * 0.12f; var d = Dir(k.R() * 6.283f); k.Strip(new[] { p, p + d * 0.05f + Up * 0.025f, p + d * 0.1f + Up * 0.02f }, new[] { 0.008f, 0.02f, 0.012f }, new[] { Up, Up, Up }, H("#cfc5b2"), H("#e6ddcb"), CampKit.Leaf, 0.2f, 0.03f, 0f, true); }   // down
            k.Litter(N(46), R * 1.1f, R * 1.7f, c.straw, CampKit.Straw, 0.007f, 0.2f);
        }

        /// <summary>A heap of leaf litter and sticks hollowed on top, where eggs are kept warm (the eggs are drawn in it).</summary>
        void EggMound()
        {
            float o = k.R() * 20f; float Hm(float r, float a) { float x = r / 0.56f; return 0.4f * Mathf.Pow(Mathf.Clamp01(1f - x * x), 0.7f) * (1f + 0.9f * CampKit.N(Mathf.Cos(a) * 1.6f + o, Mathf.Sin(a) * 1.6f + x)) - 0.13f * (1f - Sm(0.1f, 0.5f, x)); }
            k.Foot(Vector3.zero, Vector3.zero, -0.62f); k.edge = (u, v) => 0.8f * (1f - v);
            k.Surface((u, v) => { float a = u * 6.28319f, r = 0.8f * v; return Dir(a) * (r * (1f + 0.35f * CampKit.N(Mathf.Cos(a) * 1.3f - o, Mathf.Sin(a) * 1.3f))) + Up * Mathf.Max(Hm(r, a) - 0.015f, 0.05f * (1f - v)); }, far ? 12 : 30, far ? 4 : 11, (u, v) => { float g = CampKit.N(u * 9f + o, v * 3f); return Mul(Color.Lerp(c.earth, g > 0f ? H("#8a6a45") : H("#4a3a2c"), Mathf.Abs(g) * 1.6f), v < 0.3f ? 0.72f : 1f); }, CampKit.Earth, 4f, 0.8f, _ => Up); k.edge = null;
            for (int q = 0; q < N(9); q++) { float a = q * 0.7f + k.R(-0.2f, 0.2f), r = k.R(0.3f, 0.5f); k.Blob(Dir(a) * r + Up * (Hm(r, a) + 0.01f), V(k.R(0.09f, 0.16f), k.R(0.08f, 0.13f), 0.06f), a, q % 2 == 0 ? c.earth : H("#7a5c3c"), CampKit.Earth, 0.4f, true); }      // big soft lumps
            for (int q = 0; q < N(64); q++)
            {
                float a = k.R() * 6.283f, r = 0.6f * Mathf.Sqrt(k.R(0.08f, 1f)); var d = Dir(a + k.R(-0.9f, 0.9f)); var p = Dir(a) * r + Up * (Hm(r, a) + 0.012f); float t = k.R();
                LeafAt(p, d - Up * k.R(0.1f, 0.6f), k.R(0.08f, 0.14f), k.R(0.025f, 0.04f), t < 0.35f ? H("#8f6a3c") : t < 0.65f ? H("#6f5636") : t < 0.85f ? H("#a88a4c") : c.leaf, 0.3f, false);
            }
            for (int q = 0; q < N(16); q++) { float a = k.R() * 6.283f, r = k.R(0.25f, 0.55f), b = a + 1.57f + k.R(-0.6f, 0.6f); var p = Dir(a) * r + Up * (Hm(r, a) + 0.03f); k.Stick(p - Dir(b) * 0.14f, p + Dir(b) * k.R(0.1f, 0.2f) + Up * 0.02f, k.R(0.007f, 0.014f), c.pole, far, 0.05f, 0.4f); }
        }

        void RingStone()
        {
            k.Blob(V(0f, 0f, 0.07f), V(0.24f, 0.2f, 0.14f), 0.3f, c.stone, CampKit.Stone, 0.3f, far);
            if (far) return;
            k.Blob(V(0.2f, 0.14f, 0.02f), V(0.09f, 0.07f, 0.055f), 1f, Mul(c.stone, 0.9f), CampKit.Stone, 0.3f, true);
            for (int q = 0; q < 3; q++) Tuft(Dir(q * 2.2f + 0.8f) * 0.21f, k.R(0.1f, 0.18f), c.turf);
        }

        void Cairn()
        {
            float z = 0f; for (int r = 0; r < 5; r++) { int n = new[] { 7, 5, 4, 2, 1 }[r]; float rr = new[] { 0.36f, 0.26f, 0.17f, 0.09f, 0f }[r]; for (int q = 0; q < n; q++) { float a = (q + 0.5f * (r % 2)) / n * 6.283f + k.R(-0.2f, 0.2f); k.Blob(Dir(a) * rr + Up * (z + 0.08f), V(0.15f, 0.18f, 0.095f) * k.R(0.85f, 1.12f) * (1f - 0.07f * r), a, Color.Lerp(c.stone, c.earth, k.R(0f, 0.25f)), CampKit.Stone, 0.28f, far); } z += 0.135f; }
            if (c.boneFrame) { k.Horn(V(0.05f, 0.1f, z - 0.05f), V(0.1f, 0.3f, z), V(0.05f, 0.42f, z + 0.15f), V(-0.05f, 0.4f, z + 0.35f), 0.035f, c.bone, far); k.Horn(V(0.05f, -0.1f, z - 0.05f), V(0.1f, -0.3f, z), V(0.05f, -0.42f, z + 0.15f), V(-0.05f, -0.4f, z + 0.35f), 0.035f, c.bone, far); }
            else if (!far) Bundle(V(0f, 0f, z - 0.05f), V(0.03f, 0f, z + 0.26f), 0.025f, 0.09f, c.straw, 7);
        }

        /// <summary>One of the settlement's standing marks: a painted stone, or a great tusk where they build with bone.</summary>
        void Standing()
        {
            if (c.boneFrame) { k.Horn(V(0f, 0f, -0.1f), V(0.22f, 0f, 0.3f), V(0.2f, 0f, 0.7f), V(-0.12f, 0f, 1.02f), 0.075f, c.bone, far, 0.25f); if (!far) { k.Lash(V(0.12f, 0f, 0.3f), V(0.4f, 0f, 1f), 0.07f, c.cord, 0.1f, 5f); k.Lash(V(0.16f, 0f, 0.52f), Up, 0.062f, c.paint, 0.07f, 4f); } }
            else
            {
                k.Blob(V(0f, 0f, 0.32f), V(0.15f, 0.2f, 0.42f), 0.2f, c.stone, CampKit.Stone, 0.22f, far);
                if (!far) { k.Paw(V(0.165f, 0.03f, 0.42f), V(1f, 0.15f, 0.1f), Up, 0.13f, c.paint, c.toes); for (int q = 0; q < 4; q++) k.Dab(V(0.16f, -0.09f + q * 0.055f, 0.24f), V(1f, 0f, 0f), Up, 0.03f, 0.018f, c.paint2); }
            }
            for (int q = 0; q < N(4); q++) { float a = q * 1.6f + 0.4f; k.Blob(Dir(a) * 0.19f, V(0.09f, 0.07f, 0.06f), a, Mul(c.stone, 0.9f), CampKit.Stone, 0.3f, true); if (!far) Tuft(Dir(a + 0.7f) * 0.22f, 0.14f, c.turf); }
        }

        // ================================================================ the hearth
        void HAsh()
        {
            float o = k.R() * 9f; k.Surface((u, v) => { float a = u * 6.28319f, r = v * 0.62f * (1f + 0.25f * CampKit.N(Mathf.Cos(a) * 1.5f + o, Mathf.Sin(a) * 1.5f) * 2f); return Dir(a) * r + Up * (0.006f + 0.03f * (1f - v) * (1f + CampKit.N(a * 2f, v * 5f))); }, far ? 10 : 26, far ? 2 : 6, (u, v) => { float g = 0.5f + CampKit.N(u * 17f, v * 6f + o) * 1.6f; return Color.Lerp(Color.Lerp(Char, Ash, Mathf.Clamp01(g + 0.25f - 0.5f * v)), c.earth, Sm(0.8f, 1f, v) * 0.7f); }, CampKit.Earth, 3f, 0.8f, _ => Up);
            for (int q = 0; q < N(18); q++) { var p = Dir(k.R() * 6.283f) * (0.4f * Mathf.Sqrt(k.R())); bool hot = k.R() < 0.45f && p.magnitude < 0.27f; var cc = hot ? Ember : k.Vary(Char, 0.3f); if (hot) cc.a = 0.35f; k.Blob(p + Up * 0.045f, V(0.03f, 0.022f, 0.02f) * k.R(0.7f, 1.5f), k.R() * 6f, cc, hot ? CampKit.Plain : CampKit.Earth, 0.4f, true); }
        }

        void HRing()
        {
            const int n = 11; float a = 0f; k.shade = p => 0.42f + 0.58f * Sm(0.5f, 0.68f, new Vector2(p.x, p.y).magnitude);          // sooty where the fire licks them
            for (int q = 0; q < n; q++) { float s = k.R(0.75f, 1.3f); a = (q + k.R(-0.18f, 0.18f)) / n * 6.283f; k.Blob(Dir(a) * (0.6f + k.R(-0.03f, 0.03f)) + Up * (0.045f * s), V(0.1f, 0.15f, 0.095f) * s, a, Color.Lerp(c.stone, c.earth, k.R(0f, 0.3f)), CampKit.Stone, 0.32f, far); }
            for (int q = 0; q < N(7); q++) { a = k.R() * 6.283f; k.Blob(Dir(a) * k.R(0.72f, 0.82f), V(0.05f, 0.06f, 0.04f), a, c.stone, CampKit.Stone, 0.3f, true); }
            k.shade = null;
        }

        /// <summary>A log with its `burnt` end (b) charred to embers.</summary>
        void Burning(Vector3 a, Vector3 b, float r)
        {
            int n = far ? 3 : 6; var p = new Vector3[n]; var s = V(k.R(-1f, 1f), k.R(-1f, 1f), 0f) * 0.02f; for (int i = 0; i < n; i++) { float t = i / (n - 1f); p[i] = Vector3.Lerp(a, b, t) + s * Mathf.Sin(t * 3.14f); }
            var L = (b - a).magnitude; k.shade = q => Mathf.Lerp(0.2f, 1f, Sm(0.18f, 0.55f, (q - b).magnitude / L)); k.Tube(p, f => r * (1.05f - 0.25f * f), far ? 4 : 7, Wood, CampKit.Pole, Cut, 0.7f, 0.14f); k.shade = null;
            var e = Ember; e.a = 0.2f; k.Blob(b, Vector3.one * (r * 0.72f), 0f, e, CampKit.Plain, 0.3f, true);
        }

        void HTeepee() { int n = far ? 4 : 7; for (int q = 0; q < n; q++) { float a = (q + k.R(-0.2f, 0.2f)) / n * 6.283f; var d = Dir(a); var ft = d * k.R(0.25f, 0.31f); k.Stick(ft, -d * 0.05f + Up * k.R(0.48f, 0.62f), k.R(0.02f, 0.03f), Soot(c.pole, k.R(0.25f, 0.65f)), far, 0.04f, 0.3f, Char); } var e = Ember; e.a = 0.2f; k.Blob(Up * 0.05f, V(0.12f, 0.12f, 0.04f), 0f, e, CampKit.Plain, 0.4f, true); }
        void HStar() { int n = far ? 4 : 6; for (int q = 0; q < n; q++) { float a = (q + k.R(-0.18f, 0.18f)) / n * 6.283f; var d = Dir(a); Burning(d * k.R(0.62f, 0.84f) + Up * k.R(0.1f, 0.17f), d * 0.07f + Up * (0.08f + 0.03f * (q % 3)), k.R(0.04f, 0.056f)); } }

        void Quern()
        {
            k.Foot(V(-0.12f, 0f, 0f), V(0.12f, 0f, 0f), 0.17f);
            k.Blob(V(0f, 0f, 0.06f), V(0.3f, 0.19f, 0.085f), 0f, Mul(c.stone, 1.05f), CampKit.Stone, 0.16f, far);
            k.Surface((u, v) => Dir(u * 6.28319f) .x * 0.19f * v * V(1, 0, 0) + Dir(u * 6.28319f).y * 0.11f * v * V(0, 1, 0) + Up * (0.15f - 0.012f * (1f - v)), 12, 2, (u, v) => Color.Lerp(H("#cfb27a"), c.stone, v * v), CampKit.Earth, 1f, 0.3f, _ => Up);
            k.Blob(V(0.05f, 0.02f, 0.185f), V(0.075f, 0.05f, 0.04f), 0.7f, Mul(c.stone, 0.8f), CampKit.Stone, 0.1f, far);
            for (int q = 0; q < N(8); q++) k.Blob(V(k.R(-0.35f, 0.35f), 0.25f + k.R(-0.05f, 0.08f), 0.012f), Vector3.one * k.R(0.014f, 0.024f), 0f, H("#94683f"), CampKit.Leaf, 0.1f, true);
        }

        void Bones()
        {
            for (int q = 0; q < N(5); q++) { float a = k.R() * 6.283f, L = k.R(0.13f, 0.25f); var p = V(k.R(-0.2f, 0.2f), k.R(-0.18f, 0.18f), 0.04f + 0.03f * q * 0.6f); k.Bone(p - Dir(a) * L, p + Dir(a) * L + Up * k.R(-0.02f, 0.04f), k.R(0.018f, 0.03f), Mul(c.bone, k.R(0.8f, 1f)), far); }
            for (int q = 0; q < N(4); q++) k.Horn(V(-0.2f + q * 0.07f, 0.14f, 0.02f), V(-0.22f + q * 0.07f, 0.2f, 0.18f), V(-0.2f + q * 0.07f, 0.34f, 0.2f), V(-0.16f + q * 0.07f, 0.43f, 0.03f), 0.015f, c.bone, far);
        }

        void HSpit()
        {
            foreach (float s in new[] { -1f, 1f }) { k.Stick(V(0f, s * 0.82f, -0.08f), V(0f, s * 0.8f, 0.84f), 0.034f, c.pole, far, 0.03f, 0f); k.Stick(V(0f, s * 0.8f, 0.78f), V(0.09f, s * 0.8f, 0.97f), 0.022f, c.pole, far, 0f, 0f); k.Stick(V(0f, s * 0.8f, 0.78f), V(-0.08f, s * 0.8f, 0.96f), 0.02f, c.pole, far, 0f, 0f); }
            k.Stick(V(0f, -0.96f, 0.87f), V(0f, 0.98f, 0.86f), 0.021f, Soot(c.pole, 0.35f), far, 0.015f, 0f);
        }

        void Smoker()
        {
            for (int q = 0; q < 3; q++) { float a = q * 2.094f + 0.3f; k.Stick(Dir(a) * 0.42f, Dir(a + 3.14f) * 0.07f + Up * 0.95f, 0.024f, c.pole, far, 0.03f, 0.3f); }
            if (!far) k.Lash(Up * 0.83f, Up, 0.055f, c.cord, 0.07f, 4f);
            for (int q = 0; q < 3; q++) { float a = q * 2.094f + 0.3f; var p0 = Vector3.Lerp(Dir(a) * 0.42f, Up * 0.95f, 0.5f); var p1 = Vector3.Lerp(Dir(a + 2.094f) * 0.42f, Up * 0.95f, 0.5f); k.Stick(p0, p1, 0.014f, c.pole, far, 0.02f, 0f); for (int j = 0; j < N(3); j++) MeatStrip(Vector3.Lerp(p0, p1, 0.25f + 0.25f * j), (p1 - p0).normalized, 0.012f, k.R(0.14f, 0.24f), k.R(0.1f, 0.2f), 0.035f); }
            k.Blob(Up * 0.02f, V(0.17f, 0.15f, 0.04f), 0f, Ash, CampKit.Earth, 0.4f, true);
        }

        void Oven()
        {
            float o = k.R() * 20f; float W(float a) => 1f + 0.5f * CampKit.N(Mathf.Cos(a) * 1.3f + o, Mathf.Sin(a) * 1.3f); float[] rr = { 0.33f, 0.41f, 0.52f, 0.68f, 0.9f }, zz = { 0.12f, 0.2f, 0.17f, 0.07f, 0.0f };
            k.Foot(Vector3.zero, Vector3.zero, -0.72f); k.edge = (u, v) => 0.62f * (1f - v);
            k.Surface((u, v) => { float a = u * 6.28319f, f = v * 4f; int i = Mathf.Min(3, (int)f); f -= i; return Dir(a) * (Mathf.Lerp(rr[i], rr[i + 1], f) * Mathf.Lerp(1f, W(a), v)) + Up * (Mathf.Lerp(zz[i], zz[i + 1], f) * (1f + 1.1f * CampKit.N(Mathf.Cos(a) * 2.1f - o, Mathf.Sin(a) * 2.1f))); }, far ? 12 : 32, far ? 3 : 10, (u, v) => { float g = CampKit.N(u * 8f + o, v * 3f); return Color.Lerp(Color.Lerp(c.earth, H("#8d5a3e"), 0.55f * Sm(0.02f, 0.2f, g)), Char, 0.65f * (1f - Sm(0.05f, 0.35f, v))); }, CampKit.Earth, 5f, 0.8f, p => p.magnitude < 0.4f ? V(-p.x, -p.y, 0.5f) : Up); k.edge = null;
            for (int q = 0; q < N(11); q++) { float a = (q + k.R(-0.25f, 0.25f)) / 11f * 6.283f, s = k.R(0.07f, 0.13f); k.Blob(Dir(a) * k.R(0.4f, 0.47f) + Up * 0.17f, V(s, s * 1.3f, s * 0.7f), a, Soot(c.stone, k.R(0f, 0.35f)), CampKit.Stone, 0.3f, far); }      // stones round its mouth, scorched
            k.Surface((u, v) => Dir(u * 6.28319f) * (0.37f * v) + Up * (0.1f + 0.05f * v), 28, 2, (u, v) => Color.Lerp(Char, Ash, 0.4f * CampKit.N(u * 9f, v * 4f) + 0.3f), CampKit.Earth, 2f, 0.4f, _ => Up);
            for (int q = 0; q < N(9); q++) { var p = Dir(k.R() * 6.283f) * (0.24f * Mathf.Sqrt(k.R())); k.Blob(p + Up * 0.15f, V(0.075f, 0.06f, 0.05f), k.R() * 6f, Soot(c.stone, 0.4f), CampKit.Stone, 0.25f, true); }
            for (int q = 0; q < N(6); q++) LeafAt(Dir(q * 1.05f) * 0.1f + Up * 0.22f, Dir(q * 1.05f) + Up * 0.1f, 0.26f, 0.07f, Mul(c.leaf, 0.8f));
        }

        /// <summary>What's dropped round a fire that's lived at: ash trodden out, chips, bones or husks, half-made things.</summary>
        void Trampled()
        {
            for (int q = 0; q < N(34); q++) { float a = k.R() * 6.283f, r = k.R(0.75f, 2.2f), b = k.R() * 6.283f; var p = Dir(a) * r + Up * 0.015f; k.Tube(new[] { p - Dir(b) * 0.03f, p + Dir(b) * k.R(0.02f, 0.07f) }, _ => k.R(0.006f, 0.012f), 3, k.Vary(q % 3 == 0 ? Cut : c.bark, 0.2f), CampKit.Pole); }
            for (int q = 0; q < N(9); q++) { float a = k.R() * 6.283f, r = k.R(0.95f, 2.1f), b = k.R() * 6.283f; var p = Dir(a) * r + Up * 0.02f; if (c.diet.y + c.diet.z > 0.25f && q % 2 == 0) k.Bone(p, p + Dir(b) * k.R(0.12f, 0.24f), 0.016f, Mul(c.bone, 0.92f), true); else k.Blob(p, V(0.03f, 0.022f, 0.014f) * k.R(0.7f, 1.4f), b, q % 3 == 0 ? Flint : c.stone, CampKit.Stone, 0.35f, true); }
            { var p = Dir(2.5f) * 1.75f; k.Stick(p + Up * 0.02f, p + Dir(0.7f) * 0.62f + Up * 0.03f, 0.02f, c.pole, far, 0.02f, 0f); k.Lash(p + Dir(0.7f) * 0.55f + Up * 0.03f, Dir(0.7f), 0.024f, c.cord, 0.06f, 4f); k.Blob(p + Dir(0.7f) * 0.66f + Up * 0.03f, V(0.075f, 0.035f, 0.014f), 0.7f, Flint, CampKit.Stone, 0.25f, true); }
        }

        void Seat()
        {
            k.Log(V(-0.52f, 0f, 0.11f), V(0.52f, 0.01f, 0.11f), 0.14f, Mul(c.bark, 0.95f));
            if (c.diet.y > 0.35f || c.roof == HutRoof.Hide) k.Surface((u, v) => { float x = (u - 0.5f) * 0.55f, a = (v - 0.5f) * 3.6f * (1f + 0.12f * Mathf.Sin(u * 11f)); return V(x + 0.02f * Mathf.Sin(v * 14f), Mathf.Sin(a) * 0.15f, 0.12f + Mathf.Cos(a) * 0.15f); }, far ? 4 : 9, far ? 4 : 9, (u, v) => Mul(c.hide, 0.95f), CampKit.Hide, 0.6f, 0.6f, p => V(0f, p.y, p.z - 0.12f));
            else for (int q = 0; q < N(9); q++) { float x = -0.24f + q * 0.06f; k.Strip(new[] { V(x, -0.12f, 0.2f), V(x + 0.01f, 0f, 0.27f), V(x, 0.15f, 0.17f) }, new[] { 0.045f, 0.045f, 0.05f }, new[] { V(0, -0.7f, 1), Up, V(0, 1, 0.8f) }, c.straw, k.Vary(c.straw, 0.2f), CampKit.Straw, 0.2f, 0.09f, 0.06f); }
            foreach (float s in new[] { -0.3f, 0.32f }) k.Blob(V(s, 0.12f, 0.02f), V(0.07f, 0.06f, 0.05f), 0f, c.stone, CampKit.Stone, 0.3f, true);
        }

        // ================================================================ wood
        /// <summary>Split and round logs stacked between stakes, ends out.</summary>
        void Logs(int[] rows, float r, float L, bool staked)
        {
            float z = r * 0.95f; if (far) rows = new[] { rows[0], rows[1] };
            foreach (int n in rows)
            {
                for (int q = 0; q < n; q++) { float y = (q - (n - 1) / 2f) * r * 2.1f, rr = r * (k.R() < 0.35f ? k.R(0.5f, 0.75f) : k.R(0.86f, 1.28f)), j = k.R(-0.09f, 0.09f) * L * 1.6f; var a = V(-L + j, y + k.R(-0.01f, 0.01f), z + k.R(-0.008f, 0.008f)); var b = V(L + j + k.R(-0.05f, 0.05f), y + k.R(-0.025f, 0.025f), z); var bw = V(0f, k.R(-0.03f, 0.03f), k.R(-0.012f, 0.02f)); k.Tube(new[] { a, Vector3.Lerp(a, b, 0.3f) + bw * 0.85f, Vector3.Lerp(a, b, 0.68f) + bw, b }, f => rr * (1.05f - 0.2f * f), far ? 5 : staked ? 16 : 10, k.Vary(k.R() < 0.45f ? Mul(c.bark, 0.82f) : c.pole, 0.24f), CampKit.Pole, k.Vary(H("#8f7350"), 0.16f), 0.8f, 0.05f); }
                z += r * 1.72f;
            }
            if (!staked) return;
            foreach (float sx in new[] { -L * 0.72f, L * 0.7f }) foreach (float sy in new[] { -1f, 1f }) k.Stick(V(sx, sy * (rows[0] * r * 1.05f + 0.05f), -0.08f), V(sx + 0.03f, sy * (rows[0] * r * 1.1f + 0.07f), k.R(0.56f, 0.72f)), 0.026f, c.pole, far, 0.04f, 0.6f);
            if (far) return;
            for (int q = 0; q < 3; q++) k.Stick(V(L + 0.2f, 0.16f - 0.17f * q, 0f), V(L + 0.03f, 0.12f - 0.14f * q, k.R(0.42f, 0.6f)), 0.035f, c.pole, false, 0.04f, 0.4f);
            k.Litter(30, 0.4f, 0.95f, Cut, CampKit.Pole, 0.012f, 0.09f);
        }

        // ================================================================ the wind wall
        /// <summary>A stretch of wind wall 2.5 m long (along y; +x the wind's side), its top ragged but running on level into the
        /// next: hides laced over poles, bark slabs, bundled reeds, stones with brush, or brushwood woven through stakes.</summary>
        void Windbreak()
        {
            float X(float y) => 0.1f * (1f - y * y / 1.56f); float Top(float y) => 1.1f + 0.42f * CampKit.N(y * 1.9f, 3f) * 2f * (1f - 0.7f * Mathf.Abs(y) / 1.25f);
            var w = c.wall; int ns = far ? 5 : 9; float y0 = -1.24f, dy = 2.48f / (ns - 1);
            bool woven = w == HutWall.Wattle || w == HutWall.Daub;
            for (int q = 0; q < ns; q++)
            {
                float y = y0 + q * dy + (w == HutWall.Stone ? k.R(-0.14f, 0.14f) : k.R(-0.03f, 0.03f)), x = X(y), tall = w == HutWall.Stone ? k.R(-0.42f, 0.2f) : 0f; if (w == HutWall.Stone && (q % 2 == 1 || q == 4)) continue;
                if (c.boneFrame && q % 2 == 0) k.Horn(V(x - 0.1f, y, -0.08f), V(x + 0.03f, y, 0.4f), V(x + 0.05f, y, 0.9f), V(x - 0.16f, y + 0.02f + k.R(-0.12f, 0.12f), Top(y) + 0.28f + tall), k.R(0.04f, 0.056f), c.bone, far, 0.35f);
                else k.Stick(V(x, y, -0.1f), V(x - 0.05f + k.R(-0.04f, 0.04f), y + k.R(-0.05f, 0.05f), Top(y) + k.R(0.04f, 0.24f)), k.R(0.026f, 0.036f), c.pole, far, 0.04f, 0.6f);
                if (!far && (q == 1 || q == ns - 2 || q == ns / 2)) k.Stick(V(x - 0.55f, y + 0.1f, -0.05f), V(x - 0.02f, y, 0.86f), 0.026f, c.pole, false, 0.04f, 0.3f);
            }
            if (woven)
            {
                int nr = far ? 5 : 19; float amp = 0.035f;
                for (int r = 0; r < nr; r++)
                {   // brushwood: in and out of the stakes, each row the other way, ends sticking out
                    float zz = 0.06f + (r + k.R(-0.2f, 0.2f)) / nr * 1.08f; int m = far ? 5 : ns * 2 - 1; float ya = -1.3f - k.R(0f, 0.1f), yb = 1.3f + k.R(0f, 0.1f); if (!far && k.R() < 0.4f) { if (k.R() < 0.5f) yb = k.R(0.2f, 0.9f); else ya = -k.R(0.2f, 0.9f); }
                    var p = new Vector3[m]; for (int i = 0; i < m; i++) { float y = Mathf.Lerp(ya, yb, i / (m - 1f)); p[i] = V(X(y) + (far ? 0f : amp * Mathf.Cos((y - y0) / dy * 3.14159f + 3.14159f * (r % 2))), y, Mathf.Min(zz, Top(y) - 0.02f) + 0.025f * Mathf.Sin(y * 5f + r)); }
                    float rr = far ? 0.11f : k.R(0.022f, 0.036f); k.Tube(p, f => rr * (1.05f - 0.4f * f), far ? 4 : 5, k.Vary(Mul(c.pole, k.R(0.75f, 1.08f)), 0.14f), CampKit.Pole, Cut, 0.8f, 0.1f);
                }
                if (w == HutWall.Daub) k.Surface((u, v) => { float y = Mathf.Lerp(-1.27f, 1.27f, u), z = v * (0.56f + 0.35f * CampKit.N(u * 5f, 8f) * 2f); return V(X(y) + 0.075f * Mathf.Sin(3.14f * Mathf.Clamp01(0.25f + v * 0.75f)) + 0.02f * CampKit.N(u * 14f, v * 5f), y, z); }, far ? 6 : 26, far ? 2 : 6, (u, v) => Mul(c.mud, 0.75f + 0.25f * v), CampKit.Daub, 3f, 0.7f, _ => V(1, 0, 0.1f));
                for (int q = 0; q < N(46); q++) { float y = k.R(-1.25f, 1.25f), z = k.R(0.2f, 1.1f), s = k.R() < 0.7f ? 1f : -1f; var b = V(X(y) + s * 0.04f, y, Mathf.Min(z, Top(y))); var d = V(s * k.R(0.2f, 0.7f), k.R(-0.9f, 0.9f), k.R(0.1f, 1f)).normalized; float L = k.R(0.14f, 0.34f); if (k.R() < 0.5f && c.roof == HutRoof.Leaf) LeafAt(b, d, L, 0.05f, c.leaf); else if (k.R() < 0.4f) k.Strip(new[] { b, b + d * L * 0.5f, b + d * L - Up * 0.05f }, new[] { 0.03f, 0.05f, 0.055f }, new[] { V(s, 0, 0.3f), V(s, 0, 0.3f), V(s, 0, 0.3f) }, Mul(c.straw, 0.75f), k.Vary(c.straw, 0.15f), CampKit.Straw, 0.3f, 0.09f, 0.05f, false, true); else k.Tube(new[] { b, b + d * L * 0.5f + Up * 0.02f, b + d * L }, f => 0.012f * (1f - 0.6f * f), 3, Wood); }
            }
            else if (w == HutWall.Hide)
            {
                for (int pc = 0; pc < 2; pc++)
                {
                    float a0 = pc == 0 ? -1.26f : -0.06f, a1 = pc == 0 ? 0.06f : 1.26f; var hc = pc == 0 ? c.hide : Color.Lerp(c.hide, c.bone, 0.25f);
                    k.Surface((u, v) => { float y = Mathf.Lerp(a0, a1, u), sag = Mathf.Sin(u * 6.283f * 2f); sag *= sag; return V(X(y) + 0.045f - 0.06f * sag * Mathf.Sin(v * 3.14f) + pc * 0.02f - 0.05f * v, y, Mathf.Lerp(0.05f + 0.05f * Mathf.Sin(u * 13f), Top(y) - 0.06f - 0.05f * sag, v)); }, far ? 4 : 16, far ? 2 : 7, (u, v) => Mul(hc, 0.75f + 0.25f * v), CampKit.Hide, 1f, 0.9f, _ => V(1, 0, 0), true);
                }
                if (!far) { k.Stick(V(X(-1.2f) - 0.02f, -1.34f, Top(-1.2f) - 0.03f), V(X(1.2f) - 0.02f, 1.34f, Top(1.2f) - 0.03f), 0.027f, c.pole, false, 0.015f, 0.3f); for (int q = 0; q < 17; q++) { float y = -1.2f + q * 0.15f; k.Lash(V(X(y) - 0.01f, y, Top(y) - 0.05f), V(0, 1, 0.15f), 0.045f, c.cord, 0.02f, 1.2f, 0.008f); } for (int q = 0; q < 3; q++) k.Paw(V(X(0f) + 0.07f, -0.75f + q * 0.62f, 0.66f), V(1, 0, 0.05f), Up, 0.12f, q % 2 == 0 ? c.paint : c.paint2, c.toes); }
                for (int q = 0; q < N(9); q++) k.Blob(V(X(0f) + 0.09f, -1.15f + q * 2.3f / (N(9) - 1f), 0.04f), V(0.1f, 0.13f, 0.08f) * k.R(0.7f, 1.2f), 0f, c.stone, CampKit.Stone, 0.3f, true);
            }
            else if (w == HutWall.Reed || w == HutWall.Bark)
            {
                bool reed = w == HutWall.Reed; int n = far ? 8 : reed ? 26 : 13; for (int side = 0; side < (far ? 1 : 2); side++)
                    for (int q = 0; q < n; q++)
                    {
                        float y = -1.24f + (q + k.R(0.2f, 0.8f)) / n * 2.48f, s = side == 0 ? 1f : -1f, wd = 1.24f / n * 1.5f; var cc = k.Vary(reed ? c.reed : c.bark, 0.16f); var nn = V(s, 0, 0.1f); float tp = Top(y) + k.R(-0.06f, 0.1f);
                        k.Strip(new[] { V(X(y) + s * 0.07f, y, -0.02f), V(X(y) + s * 0.05f, y + k.R(-0.02f, 0.02f), 0.55f), V(X(y) + s * 0.025f, y + k.R(-0.04f, 0.04f), tp - 0.1f) }, new[] { wd, wd * 0.95f, wd * 1.05f }, new[] { nn, nn, nn }, Mul(cc, 0.8f), Mul(cc, 1.06f), reed ? CampKit.Straw : CampKit.Pole, reed ? 0.45f : 0.12f, 0.16f, 0.1f, false, far, reed ? 0.36f : 0.55f);
                    }
                foreach (float z in new[] { 0.32f, 0.8f }) foreach (float s in new[] { -1f, 1f }) k.Stick(V(X(-1.2f) + s * 0.085f, -1.32f, z), V(X(1.2f) + s * 0.085f, 1.32f, z + 0.03f), 0.022f, c.pole, far, 0.02f, 0.3f);
            }
            else
            {   // stones, and brush laid along the top
                float z = 0f; int row = 0; float Lim(float y) => 0.6f + 0.75f * CampKit.N(y * 1.5f, 21f) * (1f - 0.75f * Mathf.Abs(y) / 1.25f);
                k.Surface((u, v) => { float b = v * 3.14159f, y = Mathf.Lerp(-1.26f, 1.26f, u); return V(X(y) + Mathf.Cos(b) * 0.1f, y, Mathf.Sin(b) * (Lim(y) - 0.03f)); }, far ? 5 : 16, far ? 3 : 6, (u, v) => Color.Lerp(Mul(c.earth, 0.62f), c.turf, 0.35f * Sm(0.05f, 0.25f, CampKit.N(u * 9f, v * 4f))), CampKit.Earth, 3f, 1.4f, p => V(p.x - X(p.y), 0f, 0.1f));     // (earth and moss packed between them)
                while (z < 0.78f)
                {
                    float hh = Mathf.Lerp(0.2f, 0.09f, z / 0.78f), y = -1.28f - k.R(0f, 0.1f);
                    while (y < 1.24f)
                    {   // each its own length: long flat ones among small
                        float L = far ? 0.42f : hh * (k.R() < 0.25f ? k.R(2f, 2.7f) : k.R(0.8f, 1.6f)), ym = y + L * 0.5f, hv = hh * k.R(0.8f, 1.2f); y += L * 0.97f; if (z + hh * 0.4f > Lim(ym)) continue;
                        k.Blob(V(X(ym) + k.R(-0.025f, 0.025f), ym, z + hh * 0.5f), V(0.19f - 0.09f * z, L * 0.54f, hv * 0.6f), k.R(-0.12f, 0.12f), Color.Lerp(Mul(c.stone, k.R(0.78f, 1.1f)), c.earth, k.R(0f, 0.45f)), CampKit.Stone, 0.34f, far || L < 0.2f);
                    }
                    z += hh * 0.93f; row++;
                }
                z = 0.6f;
                for (int q = 0; q < N(40); q++) { float y = k.R(-1.25f, 1.25f), s = k.R() < 0.5f ? 1f : -1f; var b = V(X(y), y, z - 0.03f + k.R(0f, 0.16f)); var d = V(s * k.R(0f, 0.35f), k.R(-1f, 1f), k.R(0.05f, 0.45f)).normalized; k.Tube(new[] { b - d * 0.3f, b + Up * 0.03f, b + d * k.R(0.2f, 0.42f) }, f => 0.018f * (1.1f - 0.7f * f), far ? 3 : 4, Wood); }
                for (int q = 0; q < N(14); q++) Tuft(V(X(0f) + k.R(-0.1f, 0.1f), k.R(-1.2f, 1.2f), z + 0.02f), 0.3f, c.turf);
            }
            for (int q = 0; q < N(16); q++) { float y = k.R(-1.3f, 1.3f); Tuft(V(X(y) + (q % 2 == 0 ? 0.12f : -0.12f), y, -0.01f), k.R(0.12f, 0.24f), Color.Lerp(c.turf, c.straw, k.R() * 0.6f)); }
        }

        // ================================================================ the drying rack
        const float RX = 0.82f, RidgeZ = 1.39f, BarZ = 0.78f, BarY = 0.318f;
        void RackFrame()
        {
            foreach (float x in new[] { -RX, RX })
            {
                foreach (float s in new[] { -1f, 1f }) k.Stick(V(x, s * 0.65f, -0.2f), V(x + 0.02f, -s * 0.11f, 1.6f), 0.036f, c.pole, far, 0.025f, 0.6f);
                if (!far) { k.Lash(V(x, 0f, 1.33f), Up, 0.07f, c.cord, 0.11f, 5f, 0.011f); foreach (float s in new[] { -1f, 1f }) k.Lash(V(x, s * (BarY - 0.03f), BarZ), V(1, 0, 0), 0.05f, c.cord, 0.08f, 4f); }
                for (int q = 0; q < N(4); q++) k.Blob(V(x + k.R(-0.1f, 0.1f), (q % 2 == 0 ? 1f : -1f) * 0.62f + k.R(-0.05f, 0.05f), 0.02f), V(0.08f, 0.07f, 0.055f) * k.R(0.8f, 1.2f), q, c.stone, CampKit.Stone, 0.3f, true);
            }
            if (c.boneFrame) k.Horn(V(-RX - 0.22f, 0f, RidgeZ - 0.02f), V(-0.3f, 0f, RidgeZ + 0.05f), V(0.3f, 0f, RidgeZ + 0.05f), V(RX + 0.24f, 0.02f, RidgeZ - 0.04f), 0.042f, c.bone, far, 0.7f); else k.Stick(V(-RX - 0.22f, 0f, RidgeZ), V(RX + 0.24f, 0.02f, RidgeZ), 0.034f, c.pole, far, 0.012f, 0.5f);
            foreach (float s in new[] { -1f, 1f }) k.Stick(V(-RX - 0.16f, s * BarY, BarZ), V(RX + 0.18f, s * BarY, BarZ), 0.028f, c.pole, far, 0.012f, 0.4f);
            if (!far) { Bundle(V(-RX - 0.2f, 0f, RidgeZ + 0.02f), V(-RX - 0.28f, 0f, RidgeZ - 0.32f), 0.02f, 0.05f, c.straw, 6); k.Litter(18, 0.3f, 0.9f, c.straw); }
        }

        /// <summary>Meat cut thin and hung over a bar (along `bar`, its radius rb) at p: curling as it dries, a pale fat edge.</summary>
        void MeatStrip(Vector3 p, Vector3 bar, float rb, float L1, float L2, float w)
        {
            var o = Vector3.Cross(bar, Up).normalized; float c1 = k.R(-1f, 1f), c2 = k.R(-1f, 1f), tw = k.R(-1.3f, 1.3f), t0 = L1 / (L1 + L2 + 0.1f); var col = Color.Lerp(MeatD, MeatL, k.R()); int fat = k.R() < 0.5f ? 0 : 1;
            k.Surface((u, v) =>
            {
                float s = v * (L1 + L2 + 3.14f * rb) - L1; Vector3 q; if (s < 0f) q = -o * (rb + 0.006f - 0.025f * c1 * s * s / L1) + Up * s; else if (s < 3.14f * rb) { float a = s / rb; q = -o * (Mathf.Cos(a) * (rb + 0.006f)) + Up * (Mathf.Sin(a) * (rb + 0.006f)); } else { float d = s - 3.14f * rb; q = o * (rb + 0.006f + 0.03f * c2 * d * d / L2) - Up * d; }
                float e = Mathf.Min(1f, Mathf.Min(v, 1f - v) * 5f), ww = w * (0.55f + 0.45f * e) * (1f + 0.16f * Mathf.Sin(v * 17f + c1 * 4f)), x = (u - 0.5f) * 2f, dn = Mathf.Max(0f, -s, s - 3.14f * rb); q += bar * (x * ww * Mathf.Cos(tw * dn * 3f)) + o * (x * ww * Mathf.Sin(tw * dn * 3f) + 0.014f * x * x); return p + q;
            }, far ? 1 : 4, far ? 4 : 12, (u, v) => { bool f = fat == 0 ? u < 0.2f : u > 0.8f; return f ? Color.Lerp(col, Fat, 0.7f) : Mul(col, 0.85f + 0.3f * Mathf.Abs(CampKit.N(u * 5f, v * 9f + c1 * 9f)) * 2f); }, CampKit.Hide, 0.25f, 0.9f, q => o, true);
        }

        /// <summary>A fish hung by its tail at p, L long, flat to `side`.</summary>
        void FishAt(Vector3 p, float L, Vector3 side)
        {   // two kinds: a slim silver one, a deep-bodied brown one
            int kind = k.rng.Next(3); var o = Vector3.Cross(side, Up).normalized; var cc = k.Vary(kind == 0 ? H("#8d7a55") : kind == 1 ? Fish : H("#6f8790"), 0.14f, 0.08f); float[] w = kind == 0 ? new[] { 0.12f, 0.2f, 0.7f, 1.3f, 1.35f, 0.9f, 0.14f } : new[] { 0.1f, 0.16f, 0.42f, 0.8f, 0.92f, 0.72f, 0.12f };
            k.Surface((u, v) => { float f = v * 6f; int i = Mathf.Min(5, (int)f); float r = Mathf.Lerp(w[i], w[i + 1], f - i) * L * 0.155f, a = u * 6.28319f; return p + side * (Mathf.Cos(a) * r) + o * (Mathf.Sin(a) * r * 0.5f) - Up * (0.07f * L + v * L * 0.9f); }, far ? 5 : 10, far ? 3 : 10, (u, v) => { float bk = 0.5f + 0.5f * Mathf.Cos(u * 6.283f); return Color.Lerp(H("#d0d0c2"), Mul(cc, 0.75f), bk) * (v > 0.76f && v < 0.79f ? 0.7f : 1f); }, CampKit.Leaf, 3f, 2.2f, q => { var d = q - p; return d - Up * Vector3.Dot(d, Up); });
            foreach (float s in new[] { -1f, 1f }) k.Strip(new[] { p - Up * 0.1f * L, p + side * s * 0.05f * L + Up * 0.02f * L }, new[] { 0.02f * L, 0.05f * L }, new[] { o, o }, cc, Mul(cc, 0.8f), CampKit.Leaf, 0f, 0.09f * L, 0f, true, true);
            if (far) return;
            k.Strip(new[] { p + side * 0.1f * L - Up * 0.42f * L, p + side * 0.2f * L - Up * 0.4f * L }, new[] { 0.09f * L, 0.05f * L }, new[] { o, o }, cc, Mul(cc, 0.75f), CampKit.Leaf, 0f, 0.02f, 0f, true, true);
            k.Strip(new[] { p - side * 0.1f * L - Up * 0.6f * L, p - side * 0.19f * L - Up * 0.5f * L }, new[] { 0.05f * L, 0.03f * L }, new[] { o, o }, cc, Mul(cc, 0.75f), CampKit.Leaf, 0f, 0.02f, 0f, true, true);
            foreach (float s in new[] { -1f, 1f }) k.Dab(p + o * s * 0.052f * L + side * 0.02f * L - Up * 0.86f * L, o * s, Up, 0.017f * L * 1.4f, 0.017f * L * 1.4f, H("#1d1a1c"), CampKit.Plain);
            k.Lash(p - Up * 0.09f * L, Up, 0.02f * L + 0.006f, c.cord, 0.03f, 2f, 0.007f);
        }

        void RackStrips()
        {
            int n = far ? 5 : 11; for (int q = 0; q < n; q++) MeatStrip(V(-RX + 0.13f + (2f * RX - 0.26f) * (q + k.R(-0.2f, 0.2f)) / (n - 1f), 0f, RidgeZ + 0.002f), V(1, 0, 0), 0.036f, k.R(0.18f, 0.5f), k.R(0.16f, 0.5f), k.R(0.026f, 0.06f));
            foreach (float s in new[] { -1f, 1f }) { int m = far ? 3 : 6; for (int q = 0; q < m; q++) { float x = -0.62f + 1.24f * (q + k.R(-0.15f, 0.15f)) / (m - 1f); if ((q + (s > 0 ? 1 : 0)) % 2 == 0) MeatStrip(V(x, s * BarY, BarZ), V(1, 0, 0), 0.03f, k.R(0.2f, 0.34f), k.R(0.2f, 0.36f), k.R(0.03f, 0.045f)); else { if (!far) k.Lash(V(x, s * BarY, BarZ), V(1, 0, 0), 0.03f, c.cord, 0.02f, 1.5f, 0.007f); FishAt(V(x, s * (BarY + 0.045f), BarZ + 0.01f), k.R(0.25f, 0.52f), V(Mathf.Cos(0.5f * Mathf.Sin(x * 9f)), Mathf.Sin(0.5f * Mathf.Sin(x * 9f)), 0f)); } } }
        }
    }
}
