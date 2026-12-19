using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>Immediate 2D drawing for the den studio's overlays (OnGUI, Repaint only): soft discs, rings, arcs, thick and
    /// dashed lines, and small pictograms (tip kinds, causes of death) so the studio can say things without words.
    /// GUI pixel coordinates (y down). Call Begin, draw, End.</summary>
    public static class EvoGL
    {
        static Material mat;
        const float Feather = 1.2f;

        public static bool Begin()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return false;
            if (mat == null)
            {
                mat = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_Cull", (int)CullMode.Off);
                mat.SetInt("_ZWrite", 0);
                mat.SetInt("_ZTest", (int)CompareFunction.Always);
            }
            GL.PushMatrix();
            mat.SetPass(0);
            GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0);
            return true;
        }

        public static void End() => GL.PopMatrix();

        static void V(Vector2 p) => GL.Vertex3(p.x, p.y, 0f);
        static Color A(Color c, float a) => new Color(c.r, c.g, c.b, c.a * a);
        public static Vector2 At(Vector2 c, float r, float deg)
        {
            float a = deg * Mathf.Deg2Rad;
            return new Vector2(c.x + Mathf.Cos(a) * r, c.y - Mathf.Sin(a) * r);
        }

        /// <summary>A filled disc with a soft rim (an ellipse if sy != 1).</summary>
        public static void Disc(Vector2 c, float r, Color col, float sy = 1f)
        {
            if (col.a <= 0.003f || r <= 0) return;
            int seg = Mathf.Clamp((int)(r * 1.2f), 10, 48);
            var clear = A(col, 0);
            GL.Begin(GL.TRIANGLES);
            for (int i = 0; i < seg; i++)
            {
                float a0 = i * Mathf.PI * 2 / seg, a1 = (i + 1) * Mathf.PI * 2 / seg;
                var d0 = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0) * sy); var d1 = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1) * sy);
                GL.Color(col); V(c); V(c + d0 * r); V(c + d1 * r);
                GL.Color(col); V(c + d0 * r); V(c + d1 * r);
                GL.Color(clear); V(c + d1 * (r + Feather));
                GL.Color(col); V(c + d0 * r);
                GL.Color(clear); V(c + d1 * (r + Feather)); V(c + d0 * (r + Feather));
            }
            GL.End();
        }

        /// <summary>A soft bead of light (a node on the body): a wide faint halo, a brighter middle, a hot core.</summary>
        public static void Glow(Vector2 c, float r, Color col, float a = 1f)
        {
            if (a <= 0.003f) return;
            Disc(c, r * 2.6f, new Color(col.r, col.g, col.b, 0.07f * a));
            Disc(c, r * 1.7f, new Color(col.r, col.g, col.b, 0.16f * a));
            Disc(c, r, new Color(col.r, col.g, col.b, 0.55f * a));
            Disc(c, r * 0.55f, new Color(1f, 1f, 1f, 0.9f * a));
        }

        /// <summary>A band of a circle from a0 to a1 degrees (counter-clockwise from +x), thickness th.</summary>
        public static void Arc(Vector2 c, float r, float th, float a0, float a1, Color col)
        {
            if (a1 < a0) { var t = a0; a0 = a1; a1 = t; }
            if (a1 - a0 < 0.05f || col.a <= 0.003f) return;
            int seg = Mathf.Max(2, Mathf.CeilToInt((a1 - a0) / 4f));
            float ri = r - th * 0.5f, ro = r + th * 0.5f;
            var clear = A(col, 0);
            GL.Begin(GL.QUADS);
            for (int i = 0; i < seg; i++)
            {
                float t0 = Mathf.Lerp(a0, a1, i / (float)seg), t1 = Mathf.Lerp(a0, a1, (i + 1) / (float)seg);
                Quad(At(c, ri - Feather, t0), At(c, ri - Feather, t1), At(c, ri, t1), At(c, ri, t0), clear, col);
                Quad(At(c, ri, t0), At(c, ri, t1), At(c, ro, t1), At(c, ro, t0), col, col);
                Quad(At(c, ro, t0), At(c, ro, t1), At(c, ro + Feather, t1), At(c, ro + Feather, t0), col, clear);
            }
            GL.End();
        }

        public static void Ring(Vector2 c, float r, float th, Color col) => Arc(c, r, th, 0, 360, col);

        static void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color ab, Color cd)
        {
            GL.Color(ab); V(a); V(b);
            GL.Color(cd); V(c); V(d);
        }

        /// <summary>A thick line with round-ish soft edges.</summary>
        public static void Line(Vector2 a, Vector2 b, float w, Color col)
        {
            var d = b - a; float len = d.magnitude;
            if (len < 0.01f || col.a <= 0.003f) return;
            var n = new Vector2(-d.y, d.x) / len;
            float h = w * 0.5f;
            var clear = A(col, 0);
            GL.Begin(GL.QUADS);
            Quad(a + n * (h + Feather), b + n * (h + Feather), b + n * h, a + n * h, clear, col);
            Quad(a + n * h, b + n * h, b - n * h, a - n * h, col, col);
            Quad(a - n * h, b - n * h, b - n * (h + Feather), a - n * (h + Feather), col, clear);
            GL.End();
            Disc(a, h, col); Disc(b, h, col);
        }

        /// <summary>A dashed polyline.</summary>
        public static void Dashed(IList<Vector2> pts, float w, Color col, float dash = 7f, float gap = 6f)
        {
            float phase = 0;
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                var a = pts[i]; var b = pts[i + 1];
                float len = (b - a).magnitude;
                if (len < 0.01f) continue;
                var u = (b - a) / len;
                float t = -phase;
                while (t < len)
                {
                    float s0 = Mathf.Max(0, t), s1 = Mathf.Min(len, t + dash);
                    if (s1 > s0) Line(a + u * s0, a + u * s1, w, col);
                    t += dash + gap;
                }
                phase = (t - len);
                phase = phase > 0 ? (dash + gap) - phase : 0;
            }
        }

        public static void Tri(Vector2 a, Vector2 b, Vector2 c, Color col)
        {
            GL.Begin(GL.TRIANGLES); GL.Color(col); V(a); V(b); V(c); GL.End();
        }

        /// <summary>A polyline stroked as one strip (mitred joins, soft edges): no overlaps, so it stays even when
        /// translucent. closed: the last point joins the first.</summary>
        public static void Stroke(IList<Vector2> p, bool closed, float w, Color col)
        {
            int n = p.Count;
            if (n < 2 || col.a <= 0.003f || w <= 0) return;
            if (offs.Length < n) offs = new Vector2[Mathf.NextPowerOfTwo(n)];
            for (int i = 0; i < n; i++)
            {
                bool first = i == 0 && !closed, last = i == n - 1 && !closed;
                var a = p[first ? 0 : (i - 1 + n) % n]; var b = p[i]; var c = p[last ? n - 1 : (i + 1) % n];
                var d0 = first ? (c - b) : (b - a); var d1 = last ? (b - a) : (c - b);
                d0 = d0.sqrMagnitude > 1e-8f ? d0.normalized : d1.normalized; d1 = d1.sqrMagnitude > 1e-8f ? d1.normalized : d0;
                var n0 = new Vector2(-d0.y, d0.x); var n1 = new Vector2(-d1.y, d1.x);
                var m = n0 + n1; m = m.sqrMagnitude > 1e-6f ? m.normalized : n1;
                offs[i] = m / Mathf.Max(0.4f, Vector2.Dot(m, n1));
            }
            float h = w * 0.5f; var clear = A(col, 0);
            GL.Begin(GL.QUADS);
            int segs = closed ? n : n - 1;
            for (int i = 0; i < segs; i++)
            {
                int j = (i + 1) % n;
                Vector2 a = p[i], b = p[j], oa = offs[i], ob = offs[j];
                Quad(a + oa * (h + Feather), b + ob * (h + Feather), b + ob * h, a + oa * h, clear, col);
                Quad(a + oa * h, b + ob * h, b - ob * h, a - oa * h, col, col);
                Quad(a - oa * h, b - ob * h, b - ob * (h + Feather), a - oa * (h + Feather), col, clear);
            }
            GL.End();
        }
        static Vector2[] offs = new Vector2[64];

        static readonly List<Vector2> boneUp = new List<Vector2>(), boneLoop = new List<Vector2>();
        /// <summary>A hollow bone from a to b (a shaft with a two-knobbed head at each end, the knobs' outer edge on a and
        /// b), width w across the knobs: outlined in line (with a soft darker halo so it reads over any skin), filled
        /// faintly with fill. shaft: the shaft's half width as a share of w.</summary>
        public static void Bone(Vector2 a, Vector2 b, float w, float stroke, Color line, Color fill, float shaft = 0.15f)
        {
            var d = b - a; float L = d.magnitude;
            if (L < 4f || (line.a <= 0.003f && fill.a <= 0.003f)) return;
            w = Mathf.Min(w, L * 0.55f);
            var u = d / L; var nn = new Vector2(-u.y, u.x);
            float r = 0.3f * w, c = 0.26f * w, h = Mathf.Clamp(shaft, 0.08f, 0.4f) * w;   // knob radius, knob offset, the shaft's half width
            float aS = -Mathf.Asin((c - h) / r) * Mathf.Rad2Deg;    // where a knob meets the shaft
            const int seg = 12;
            // the upper half in the bone's frame (x along it, y across): the left knob from the notch round to the shaft,
            // then the right knob from the shaft round to its notch
            boneUp.Clear();
            for (int i = 0; i <= seg; i++) { float t = Mathf.Lerp(240f, aS, i / (float)seg) * Mathf.Deg2Rad; boneUp.Add(new Vector2(r + r * Mathf.Cos(t), c + r * Mathf.Sin(t))); }
            int leftN = boneUp.Count;
            for (int i = 0; i <= seg; i++) { float t = Mathf.Lerp(180f - aS, -60f, i / (float)seg) * Mathf.Deg2Rad; boneUp.Add(new Vector2(L - r + r * Mathf.Cos(t), c + r * Mathf.Sin(t))); }
            Vector2 P(Vector2 q) => a + u * q.x + nn * q.y;
            Vector2 M(Vector2 q) => P(new Vector2(q.x, -q.y));
            if (fill.a > 0.003f)
            {   // each end fanned from inside both its knobs, the shaft between
                var cl = P(new Vector2(r, 0)); var cr = P(new Vector2(L - r, 0));
                GL.Begin(GL.TRIANGLES); GL.Color(fill);
                for (int i = 0; i + 1 < boneUp.Count; i++)
                {
                    if (i == leftN - 1) continue;
                    var ctr = i < leftN ? cl : cr;
                    V(ctr); V(P(boneUp[i])); V(P(boneUp[i + 1]));
                    V(ctr); V(M(boneUp[i])); V(M(boneUp[i + 1]));
                }
                V(cl); V(P(boneUp[leftN - 1])); V(M(boneUp[leftN - 1]));
                V(cr); V(P(boneUp[leftN])); V(M(boneUp[leftN]));
                V(P(boneUp[leftN - 1])); V(P(boneUp[leftN])); V(M(boneUp[leftN]));
                V(P(boneUp[leftN - 1])); V(M(boneUp[leftN])); V(M(boneUp[leftN - 1]));
                GL.End();
            }
            boneLoop.Clear();
            for (int i = 0; i < boneUp.Count; i++) boneLoop.Add(P(boneUp[i]));
            for (int i = boneUp.Count - 2; i >= 1; i--) boneLoop.Add(M(boneUp[i]));
            if (line.a > 0.003f)
            {
                Stroke(boneLoop, true, stroke + 2.2f, new Color(0.12f, 0.1f, 0.08f, 0.32f * line.a));
                Stroke(boneLoop, true, stroke, line);
            }
        }

        // ------------------------------------------------------------ pictograms (centre c, size s ~ the icon's radius)
        /// <summary>What a limb's end is: 0 hand, 1 claw, 2 club, 3 feeler, 4 foot (EvoCreatorDesign.TipKinds order).</summary>
        public static void TipGlyph(int kind, Vector2 c, float s, Color col)
        {
            float w = Mathf.Max(1.6f, s * 0.16f);
            switch (kind)
            {
                case 0:   // hand: a palm and three fingers
                    Disc(c + new Vector2(0, s * 0.25f), s * 0.38f, col);
                    for (int i = -1; i <= 1; i++) Line(c + new Vector2(i * s * 0.25f, s * 0.05f), c + new Vector2(i * s * 0.42f, -s * 0.7f), w * 1.3f, col);
                    break;
                case 1:   // claw: a hooked point
                    Line(c + new Vector2(-s * 0.15f, s * 0.75f), c + new Vector2(-s * 0.2f, 0), w * 2.2f, col);
                    Tri(c + new Vector2(-s * 0.48f, s * 0.05f), c + new Vector2(s * 0.12f, s * 0.05f), c + new Vector2(s * 0.45f, -s * 0.8f), col);
                    break;
                case 2:   // club: a handle and a heavy knob
                    Line(c + new Vector2(-s * 0.5f, s * 0.7f), c + new Vector2(s * 0.1f, -s * 0.1f), w * 1.8f, col);
                    Disc(c + new Vector2(s * 0.25f, -s * 0.3f), s * 0.42f, col);
                    break;
                case 3:   // feeler: two antennae with bulbs
                    Line(c + new Vector2(-s * 0.1f, s * 0.75f), c + new Vector2(-s * 0.45f, -s * 0.55f), w, col);
                    Line(c + new Vector2(s * 0.1f, s * 0.75f), c + new Vector2(s * 0.45f, -s * 0.55f), w, col);
                    Disc(c + new Vector2(-s * 0.48f, -s * 0.62f), s * 0.17f, col); Disc(c + new Vector2(s * 0.48f, -s * 0.62f), s * 0.17f, col);
                    break;
                default:  // foot: a pad and three toes
                    Disc(c + new Vector2(0, s * 0.22f), s * 0.42f, col, 0.8f);
                    for (int i = -1; i <= 1; i++) Disc(c + new Vector2(i * s * 0.36f, -s * 0.42f + Mathf.Abs(i) * s * 0.1f), s * 0.15f, col);
                    break;
            }
        }

        /// <summary>A feature (EvoCreatorDesign.Features order): 0 mouth, 1 horns, 2 feelers, 3 crest, 4 ears, 5 frill,
        /// 6 eye stalks, 7 back row, 8 tail, 9 fins, 10 wings, 11 shell, 12 glow.</summary>
        public static void FeatureGlyph(int kind, Vector2 c, float s, Color col)
        {
            float w = Mathf.Max(1.6f, s * 0.16f);
            Vector2 O(float x, float y) => c + new Vector2(x * s, y * s);
            switch (kind)
            {
                case 0:   // a head in profile, its snout and mouth line
                    Disc(O(-0.25f, -0.05f), s * 0.45f, col);
                    Tri(O(-0.1f, -0.35f), O(-0.1f, 0.28f), O(0.78f, 0.12f), col);
                    Line(O(-0.05f, 0.2f), O(0.6f, 0.14f), w * 0.7f, Color.white);
                    break;
                case 1:   // a head and two horns
                    Disc(O(0, 0.38f), s * 0.38f, col);
                    for (int sd = -1; sd <= 1; sd += 2) Tri(O(sd * 0.06f, 0.12f), O(sd * 0.36f, 0.16f), O(sd * 0.62f, -0.78f), col);
                    break;
                case 2:   // a head and two feelers
                    Disc(O(0, 0.45f), s * 0.34f, col);
                    for (int sd = -1; sd <= 1; sd += 2) { Line(O(sd * 0.1f, 0.2f), O(sd * 0.45f, -0.55f), w, col); Disc(O(sd * 0.48f, -0.62f), s * 0.16f, col); }
                    break;
                case 3:   // a head with a ridge along its crown
                    Disc(O(0, 0.28f), s * 0.46f, col);
                    Tri(O(-0.42f, 0.0f), O(0.3f, -0.12f), O(-0.22f, -0.78f), col);
                    break;
                case 4:   // a head and two ears
                    Disc(O(0, 0.28f), s * 0.42f, col);
                    for (int sd = -1; sd <= 1; sd += 2) Tri(O(sd * 0.08f, 0.0f), O(sd * 0.5f, 0.12f), O(sd * 0.55f, -0.72f), col);
                    break;
                case 5:   // a fan behind a head
                    Arc(O(0, 0.35f), s * 0.62f, s * 0.32f, 15f, 165f, col);
                    for (int i = 0; i < 5; i++) Line(O(0, 0.35f), At(O(0, 0.35f), s * 0.85f, 25f + i * 32.5f), w * 0.8f, col);
                    Disc(O(0, 0.35f), s * 0.3f, Color.white); Disc(O(0, 0.35f), s * 0.22f, col);
                    break;
                case 6:   // eyes on stalks
                    for (int sd = -1; sd <= 1; sd += 2)
                    {
                        Line(O(sd * 0.12f, 0.7f), O(sd * 0.42f, -0.3f), w * 1.2f, col);
                        Disc(O(sd * 0.45f, -0.42f), s * 0.25f, col); Disc(O(sd * 0.47f, -0.42f), s * 0.11f, Color.white);
                    }
                    break;
                case 7:   // a back with a row of spikes
                    Arc(O(0, 0.75f), s * 0.7f, w * 1.6f, 15f, 165f, col);
                    for (int i = -1; i <= 1; i++) { var bp = At(O(0, 0.75f), s * 0.7f, 90f - i * 38f); var nr = (bp - O(0, 0.75f)).normalized; var tg = new Vector2(-nr.y, nr.x);
                                                    Tri(bp + tg * s * 0.17f, bp - tg * s * 0.17f, bp + nr * s * 0.5f, col); }
                    break;
                case 8:   // a body and a curling tail
                    Disc(O(-0.4f, 0.2f), s * 0.36f, col);
                    Arc(O(0.15f, -0.05f), s * 0.5f, w * 1.6f, -100f, 120f, col);
                    break;
                case 9:   // a fin
                    Tri(O(-0.65f, 0.45f), O(0.55f, 0.45f), O(-0.25f, -0.75f), col);
                    Line(O(-0.75f, 0.5f), O(0.7f, 0.5f), w, col);
                    break;
                case 10:  // a pair of wings
                    Disc(O(0, 0.15f), s * 0.18f, col, 1.8f);
                    for (int sd = -1; sd <= 1; sd += 2) { Tri(O(sd * 0.1f, 0.05f), O(sd * 0.85f, -0.55f), O(sd * 0.7f, 0.25f), col); Tri(O(sd * 0.1f, 0.05f), O(sd * 0.7f, 0.25f), O(sd * 0.3f, 0.4f), col); }
                    break;
                case 11:  // a domed shell
                    Arc(O(0, 0.45f), s * 0.36f, s * 0.72f, 0f, 180f, col);
                    for (int i = -1; i <= 1; i++) Line(O(0, 0.45f), At(O(0, 0.45f), s * 0.7f, 90f + i * 45f), w * 0.7f, Color.white);
                    Line(O(-0.8f, 0.48f), O(0.8f, 0.48f), w, col);
                    break;
                default:  // glow: a bright spot and its rays
                    Disc(c, s * 0.32f, col);
                    for (int i = 0; i < 8; i++) Line(At(c, s * 0.5f, i * 45f), At(c, s * 0.74f, i * 45f), w * 0.8f, col);
                    break;
            }
        }

        /// <summary>One of a feature's styles (EvoCreatorDesign.Styles): what it would look like.</summary>
        public static void StyleGlyph(int feature, int style, Vector2 c, float s, Color col)
        {
            float w = Mathf.Max(1.6f, s * 0.16f);
            Vector2 O(float x, float y) => c + new Vector2(x * s, y * s);
            switch (feature)
            {
                case 0:   // mouths, a head in profile facing right
                    if (style == 2) { Disc(O(-0.1f, 0), s * 0.55f, col); Disc(O(0.45f, 0.05f), s * 0.12f, col); break; }   // flat face
                    Disc(O(-0.35f, -0.05f), s * 0.45f, col);
                    switch (style)
                    {
                        case 0: Disc(O(0.15f, 0.12f), s * 0.3f, col); break;                                                  // muzzle
                        case 1: Tri(O(-0.1f, -0.28f), O(-0.1f, 0.3f), O(0.95f, 0.18f), col); break;                          // long snout
                        case 3: Tri(O(-0.05f, -0.25f), O(-0.05f, 0.3f), O(0.75f, 0.05f), col);                               // beak
                                Line(O(0f, 0.05f), O(0.7f, 0.05f), w * 0.6f, Color.white); break;
                        case 4: Tri(O(-0.05f, -0.28f), O(-0.05f, 0.25f), O(0.65f, -0.1f), col);                              // hooked beak
                                Tri(O(0.35f, -0.2f), O(0.68f, -0.12f), O(0.55f, 0.35f), col); break;
                        default: Tri(O(-0.1f, -0.25f), O(-0.1f, 0.12f), O(0.6f, 0.0f), col);                                 // heavy jaw
                                 Tri(O(-0.3f, 0.1f), O(-0.1f, 0.62f), O(0.7f, 0.25f), col); break;
                    }
                    break;
                case 1:   // horns
                    Disc(O(0, 0.55f), s * 0.3f, col);
                    for (int sd = -1; sd <= 1; sd += 2)
                        switch (style)
                        {
                            case 0: Tri(O(sd * 0.08f, 0.35f), O(sd * 0.32f, 0.4f), O(sd * 0.45f, -0.8f), col); break;          // straight
                            case 1: Arc(O(sd * 0.45f, 0.05f), s * 0.32f, w * 1.5f, sd > 0 ? -60f : 60f, sd > 0 ? 200f : 240f, col); break; // curled
                            case 2: Tri(O(sd * 0.1f, 0.35f), O(sd * 0.85f, -0.45f), O(sd * 0.3f, -0.7f), col); break;        // blades
                            default: Line(O(sd * 0.15f, 0.35f), O(sd * 0.4f, -0.8f), w * 1.3f, col);                           // antlers
                                     Line(O(sd * 0.28f, -0.2f), O(sd * 0.75f, -0.5f), w, col); Line(O(sd * 0.34f, -0.5f), O(sd * 0.05f, -0.8f), w, col); break;
                        }
                    break;
                case 5:   // frills
                    if (style == 0) for (int i = 0; i < 6; i++) { var e = At(O(0, 0.4f), s * 0.9f, 20f + i * 28f); Line(O(0, 0.4f), e, w, col); Disc(e, s * 0.09f, col); }
                    else Arc(O(0, 0.4f), s * 0.55f, s * 0.7f, 15f, 165f, col);
                    Disc(O(0, 0.4f), s * 0.26f, Color.white); Disc(O(0, 0.4f), s * 0.2f, col);
                    break;
                case 7:   // back rows, on a line of back
                    Line(O(-0.85f, 0.55f), O(0.85f, 0.55f), w * 1.4f, col);
                    switch (style)
                    {
                        case 0: for (int i = -1; i <= 1; i++) Tri(O(i * 0.5f - 0.17f, 0.5f), O(i * 0.5f + 0.17f, 0.5f), O(i * 0.5f, -0.6f), col); break;   // spikes
                        case 1: for (int i = -1; i <= 1; i++) Disc(O(i * 0.52f, 0.05f), s * 0.25f, col, 1.8f); break;                               // plates
                        case 2: Arc(O(0, 0.55f), s * 0.45f, s * 0.9f, 0f, 180f, col);                                                                // sail
                                for (int i = -1; i <= 1; i++) Line(O(i * 0.4f, 0.5f), O(i * 0.5f, -0.3f + Mathf.Abs(i) * 0.3f), w * 0.6f, Color.white); break;
                        case 3: for (int i = 0; i < 6; i++) { float x = -0.75f + i * 0.3f; Tri(O(x - 0.1f, 0.5f), O(x + 0.1f, 0.5f), O(x, 0.05f), col); } break;  // many small
                        default: for (int i = -1; i <= 1; i++) Tri(O(i * 0.5f - 0.2f, 0.5f), O(i * 0.5f + 0.15f, 0.5f), O(i * 0.5f + 0.45f, -0.5f), col); break; // hooked
                    }
                    break;
            }
        }

        /// <summary>A cross (take it away).</summary>
        public static void Cross(Vector2 c, float s, Color col)
        {
            float w = Mathf.Max(1.8f, s * 0.22f);
            Line(c + new Vector2(-s, -s) * 0.55f, c + new Vector2(s, s) * 0.55f, w, col);
            Line(c + new Vector2(-s, s) * 0.55f, c + new Vector2(s, -s) * 0.55f, w, col);
        }

        /// <summary>A plus (add it).</summary>
        public static void Plus(Vector2 c, float s, Color col)
        {
            float w = Mathf.Max(1.6f, s * 0.2f);
            Line(c + new Vector2(-s * 0.6f, 0), c + new Vector2(s * 0.6f, 0), w, col);
            Line(c + new Vector2(0, -s * 0.6f), c + new Vector2(0, s * 0.6f), w, col);
        }

        /// <summary>A turning-back arrow round a mark: 0 a bookmark (the kept design), 1 an egg (as you were born).</summary>
        public static void ResetGlyph(Vector2 c, float s, Color col, int mark)
        {
            float w = Mathf.Max(1.6f, s * 0.16f);
            Arc(c, s, w, 60f, 330f, col);
            var tip = At(c, s, 60f); var dir = (At(c, s, 66f) - tip).normalized; var n = new Vector2(-dir.y, dir.x);
            Tri(tip + n * s * 0.38f, tip - n * s * 0.38f, tip - dir * s * 0.45f, col);
            if (mark == 0)
            {
                var r = new Vector2(s * 0.26f, s * 0.42f);
                Tri(c + new Vector2(-r.x, -r.y), c + new Vector2(r.x, -r.y), c + new Vector2(r.x, r.y), col);
                Tri(c + new Vector2(-r.x, -r.y), c + new Vector2(r.x, r.y), c + new Vector2(0, r.y * 0.4f), col);
                Tri(c + new Vector2(-r.x, -r.y), c + new Vector2(0, r.y * 0.4f), c + new Vector2(-r.x, r.y), col);
            }
            else Disc(c, s * 0.38f, col, 1.3f);
        }

        /// <summary>A cause of death: 1 starved, 2 old age, 3 killed, 4 thirst, 5 heat or cold, 6 poison.</summary>
        public static void CauseGlyph(int cause, Vector2 c, float s, Color col, Color bg)
        {
            float w = Mathf.Max(1.5f, s * 0.17f);
            switch (cause)
            {
                case 1:   // an empty bowl
                    Arc(c + new Vector2(0, -s * 0.1f), s * 0.6f, w * 1.3f, 190f, 350f, col);
                    Line(c + new Vector2(-s * 0.68f, -s * 0.0f), c + new Vector2(s * 0.68f, 0), w, col);
                    break;
                case 2:   // a leaf (a long life)
                    Disc(c, s * 0.55f, col, 0.5f);
                    Line(c + new Vector2(-s * 0.6f, s * 0.3f), c + new Vector2(s * 0.55f, -s * 0.25f), w * 0.7f, bg);
                    break;
                case 3:   // claw marks
                    for (int i = -1; i <= 1; i++) Line(c + new Vector2(i * s * 0.35f - s * 0.2f, s * 0.6f), c + new Vector2(i * s * 0.35f + s * 0.25f, -s * 0.6f), w, col);
                    break;
                case 4:   // a drop
                    Disc(c + new Vector2(0, s * 0.2f), s * 0.45f, col);
                    Tri(c + new Vector2(-s * 0.39f, s * 0.0f), c + new Vector2(s * 0.39f, s * 0.0f), c + new Vector2(0, -s * 0.75f), col);
                    break;
                case 5:   // a sun
                    Disc(c, s * 0.32f, col);
                    for (int i = 0; i < 8; i++) Line(At(c, s * 0.48f, i * 45f), At(c, s * 0.72f, i * 45f), w * 0.8f, col);
                    break;
                case 6:   // a skull
                    Disc(c + new Vector2(0, -s * 0.1f), s * 0.5f, col);
                    Line(c + new Vector2(-s * 0.2f, s * 0.45f), c + new Vector2(s * 0.2f, s * 0.45f), w * 1.6f, col);
                    Disc(c + new Vector2(-s * 0.2f, -s * 0.12f), s * 0.13f, bg); Disc(c + new Vector2(s * 0.2f, -s * 0.12f), s * 0.13f, bg);
                    break;
            }
        }
    }
}
