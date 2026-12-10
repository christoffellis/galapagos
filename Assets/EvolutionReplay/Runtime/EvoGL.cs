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
