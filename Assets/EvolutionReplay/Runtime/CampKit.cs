using System;
using System.Collections.Generic;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>The camp's mesh kit: strips of grass and leaf, poles, stones, bones and shaped surfaces, all with real texture
    /// coordinates into the camp's painted textures (EvoCampTex; EvoVertexLit surface kinds 20 + layer). Works in the camp
    /// models' own frame: metres, x forward, y to the side, z up (as object-gen's parts), turned into Unity's as they're added.</summary>
    public sealed class CampKit
    {
        public const int Straw = 0, Leaf = 1, Daub = 2, Pole = 3, Hide = 4, Stone = 5, Earth = 6, Wicker = 7, Turf = 8, Plain = -1;
        public readonly EvoWorld.MeshBuilder mb = new EvoWorld.MeshBuilder();
        readonly List<Vector4> uv1 = new List<Vector4>();
        readonly float sx;
        public System.Random rng;
        public float relief = 1f;
        /// <summary>For the far version: the small lumps coarser still.</summary>
        public bool distant;
        /// <summary>Set while adding: how light each point is (soot, shade); and where what's added goes in the part.</summary>
        public Func<Vector3, float> shade; public Matrix4x4 xf = Matrix4x4.identity;
        /// <summary>Set while adding a Surface of earth: metres in from its rim, where it crumbles away into the ground (the shader).</summary>
        public Func<float, float, float> edge;
        public float ground = 0.16f;                       // how high the soft dark band where things meet the ground reaches

        /// <summary>sx: which way the imported parts' +X points (EvoNests.campSx), so both kinds are placed alike.</summary>
        public CampKit(int seed, float sx = -1f) { rng = new System.Random(seed); this.sx = sx < 0f ? -1f : 1f; mb.uv1 = uv1; }

        /// <summary>Begin its chances again from a seed: a part made after this is the same whatever was made before it.</summary>
        public void Seed(int s) => rng = new System.Random(s);
        public float R() => (float)rng.NextDouble();
        public float R(float a, float b) => a + (b - a) * (float)rng.NextDouble();
        public static Vector3 Dir(float a) => new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
        public static readonly Vector3 Up = new Vector3(0, 0, 1);
        public static float N(float x, float y) => Mathf.PerlinNoise(x + 71.3f, y + 37.9f) - 0.5f;

        /// <summary>A colour made lighter or darker (its alpha, the glow, kept).</summary>
        public static Color Mul(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);
        public Color Vary(Color c, float dv, float warm = 0.03f)
        {
            float v = 1f + (R() - 0.5f) * 2f * dv, w = (R() - 0.5f) * 2f * warm;
            return new Color(c.r * v * (1f + w), c.g * v, c.b * v * (1f - w), c.a);
        }

        int V(Vector3 p, Vector3 n, Color c, int layer, float u, float v, float w = -1f)
        {
            p = xf.MultiplyPoint3x4(p); n = xf.MultiplyVector(n);
            float k = 0.55f + 0.45f * Mathf.SmoothStep(0f, 1f, p.z / ground); if (shade != null) k *= shade(p);
            c = new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k), Mathf.Clamp01(1f - c.a));   // (vertex alpha is glow: 1 - a, so a plain colour has none)
            mb.v.Add(new Vector3(sx * p.x, p.z, sx * p.y)); mb.n.Add(new Vector3(sx * n.x, n.z, sx * n.y).normalized); mb.c.Add((Color32)c);
            uv1.Add(layer < 0 ? Vector4.zero : new Vector4(20f + layer, u, v, w < 0f ? relief : w));
            return mb.v.Count - 1;
        }

        void Tri(int a, int b, int c)
        {   // wound to face the way its normals point
            Vector3 fn = Vector3.Cross(mb.v[b] - mb.v[a], mb.v[c] - mb.v[a]);
            if (Vector3.Dot(fn, mb.n[a] + mb.n[b] + mb.n[c]) < 0f) (b, c) = (c, b);
            mb.t.Add(a); mb.t.Add(b); mb.t.Add(c);
        }

        /// <summary>A strip along pts (top to tip), with half-widths w and outward normals nr: its middle raised by arch
        /// half-widths; its end ragged (tipA, tipB long: straw frays into its stems in the shader, w = 2 + metres to the end;
        /// else two broken points), or one point (a leaf blade). c0 to c1 along it.</summary>
        public void Strip(Vector3[] pts, float[] w, Vector3[] nr, Color c0, Color c1, int layer, float arch, float tipA, float tipB, bool blade = false, bool both = false, float uw = 0.4f, bool tongue = false)
        {   // (tongue: ends in soft rounded tongues as straw does, whatever it's of)
            int k = pts.Length;
            float u0 = R(), v0 = R(), total = Mathf.Max(tipA, tipB); bool fray = (layer == Straw || tongue) && !blade;
            for (int i = 1; i < k; i++) total += (pts[i] - pts[i - 1]).magnitude;
            for (int side = 0; side < (both ? 2 : 1); side++)
            {
                float sg = side == 0 ? 1f : -1f, len = 0f;
                int[] pl = null; Vector3 t = Up, s = Vector3.zero; float W() => fray ? 2f + total - len : -1f;
                for (int i = 0; i < k; i++)
                {
                    if (i > 0) len += (pts[i] - pts[i - 1]).magnitude;
                    t = (pts[Mathf.Min(i + 1, k - 1)] - pts[Mathf.Max(i - 1, 0)]).normalized;
                    var n = nr[i].normalized; s = Vector3.Cross(t, n).normalized; n = Vector3.Cross(s, t).normalized;
                    var c = Color.Lerp(c0, c1, i / (k - 1f));
                    float tu = blade ? 0.5f : w[i] / uw, uv = blade ? i / (float)k : v0 - len / (uw * 2f), um = blade ? 0.5f : u0;
                    var cur = new[] { V(pts[i] - s * w[i], (n - s * (0.75f * arch)) * sg, c, layer, um - tu, uv, W()), V(pts[i] + n * (w[i] * arch), n * sg, c, layer, um, uv, W()),
                                      V(pts[i] + s * w[i], (n + s * (0.75f * arch)) * sg, c, layer, um + tu, uv, W()) };
                    if (pl != null)
                        for (int j = 0; j < 2; j++) { Tri(pl[j], cur[j], cur[j + 1]); Tri(pl[j], cur[j + 1], pl[j + 1]); }
                    pl = cur;
                }
                var nl = nr[k - 1].normalized * sg; float we = w[k - 1];
                if (blade) { int tip = V(pts[k - 1] + t * tipA, nl, c1, layer, 0.5f, 1f); Tri(pl[0], tip, pl[1]); Tri(pl[1], tip, pl[2]); }
                else if (fray)
                {
                    float L = total - len, e = we * 1.06f, vv = v0 - total / (uw * 2f);
                    int a = V(pts[k - 1] - s * e + t * L, nl, c1, layer, u0 - e / uw, vv, 2f), m = V(pts[k - 1] + t * L + nr[k - 1].normalized * (we * arch * 0.6f), nl, c1, layer, u0, vv, 2f), b = V(pts[k - 1] + s * e + t * L, nl, c1, layer, u0 + e / uw, vv, 2f);
                    Tri(pl[0], a, m); Tri(pl[0], m, pl[1]); Tri(pl[1], m, b); Tri(pl[1], b, pl[2]);
                }
                else
                {
                    int a = V(pts[k - 1] - s * (we * 0.5f) + t * tipA, nl, c1, layer, u0 - 0.5f * we / uw, v0 - (len + tipA) / (uw * 2f));
                    int b = V(pts[k - 1] + s * (we * 0.5f) + t * tipB, nl, c1, layer, u0 + 0.5f * we / uw, v0 - (len + tipB) / (uw * 2f));
                    Tri(pl[0], a, pl[1]); Tri(pl[1], b, pl[2]);
                }
            }
        }

        static readonly Color CutWood = new Color(0.76f, 0.63f, 0.46f);

        /// <summary>A round pole, stem, bone or cord along pts with radii r; its ends rounded off, or cut across and pale (cut).</summary>
        public void Tube(IList<Vector3> pts, Func<float, float> r, int sides, Color c, int layer = Pole, Color? cut = null, float tile = 0.9f, float wob = 0f, Color? c1 = null)
        {
            int k = pts.Count; float len = 0f, v0 = R(), u0 = R(), total = 0f;
            Vector3 side = Vector3.zero; int[] pl = null;
            for (int i = 1; i < k; i++) total += (pts[i] - pts[i - 1]).magnitude;
            for (int i = 0; i < k; i++)
            {
                if (i > 0) len += (pts[i] - pts[i - 1]).magnitude;
                var t = (pts[Mathf.Min(i + 1, k - 1)] - pts[Mathf.Max(i - 1, 0)]).normalized;
                if (i == 0) side = Vector3.Cross(t, Mathf.Abs(t.z) < 0.85f ? Up : new Vector3(1, 0, 0));
                side = (side - t * Vector3.Dot(side, t)).normalized; var up = Vector3.Cross(t, side);
                float f = len / Mathf.Max(1e-4f, total), rr = r(f);
                var ci = c1.HasValue ? Color.Lerp(c, c1.Value, f) : c;
                var cur = new int[sides + 1];
                for (int q = 0; q <= sides; q++)
                {
                    float a = q / (float)sides * Mathf.PI * 2f; var n = side * Mathf.Cos(a) + up * Mathf.Sin(a);
                    float ww = wob > 0f ? 1f + wob * 2f * N(Mathf.Cos(a) * 1.3f + u0 * 50f, Mathf.Sin(a) * 1.3f + f * 4f) : 1f;
                    cur[q] = V(pts[i] + n * (rr * ww), n, ci, layer, u0 + q / (float)sides, v0 + len / tile);
                }
                if (pl != null) for (int q = 0; q < sides; q++) { Tri(pl[q], cur[q], cur[q + 1]); Tri(pl[q], cur[q + 1], pl[q + 1]); }
                pl = cur;
                if (i != 0 && i != k - 1) continue;
                var e = i == 0 ? -t : t;
                int m = V(pts[i] + e * (cut.HasValue ? rr * 0.08f : rr * 0.7f), e, cut ?? ci, cut.HasValue ? Plain : layer, u0, v0);
                var ring = cur; float ri = r(f); bool rings = cut.HasValue && ri >= 0.05f && !distant;
                if (cut.HasValue)
                {
                    ring = new int[sides + 1];
                    for (int q = 0; q <= sides; q++) { float a = q / (float)sides * Mathf.PI * 2f; ring[q] = V(pts[i] + (side * Mathf.Cos(a) + up * Mathf.Sin(a)) * (rr * 0.98f), e, Mul(cut.Value, 0.8f), Plain, 0, 0); }
                }
                if (rings)
                {   // a thick log's end: heart, a pale ring, darker sapwood
                    var mid = new int[sides + 1]; m = V(pts[i] + e * (ri * 0.02f), e, Mul(cut.Value, 0.72f), Plain, 0, 0);
                    for (int q = 0; q <= sides; q++) { float a = q / (float)sides * Mathf.PI * 2f, w2 = 1f + wob * 2f * N(Mathf.Cos(a) * 1.3f + u0 * 50f, Mathf.Sin(a) * 1.3f + f * 4f); mb.v[ring[q]] = mb.v[cur[q]]; mid[q] = V(pts[i] + e * (ri * 0.03f) + (side * Mathf.Cos(a) + up * Mathf.Sin(a)) * (ri * 0.6f * w2), e, Mul(cut.Value, 1.08f), Plain, 0, 0); }
                    for (int q = 0; q < sides; q++) { Tri(mid[q], ring[q], ring[q + 1]); Tri(mid[q], ring[q + 1], mid[q + 1]); }
                    ring = mid;
                }
                for (int q = 0; q < sides; q++) Tri(m, ring[q], ring[q + 1]);
            }
        }

        /// <summary>A stick from a to b: never quite straight, a little thicker at one end, with a stub or two of branch.</summary>
        public void Stick(Vector3 a, Vector3 b, float r, Color c, bool far = false, float bend = 0.03f, float stubs = 0.5f, Color? cut = null)
        {
            float L = (b - a).magnitude; int k = far ? 2 : Mathf.Clamp(2 + Mathf.RoundToInt(L * 2.2f), 3, 7);
            var t = (b - a).normalized; var s = Vector3.Cross(t, Mathf.Abs(t.z) < 0.85f ? Up : new Vector3(1, 0, 0)).normalized; var u = Vector3.Cross(t, s);
            float ph = R() * 9f, a1 = R(-1f, 1f) * bend * L, a2 = R(-1f, 1f) * bend * L;
            var p = new Vector3[k];
            for (int i = 0; i < k; i++) { float f = i / (k - 1f), w = Mathf.Sin(f * Mathf.PI); p[i] = Vector3.Lerp(a, b, f) + s * (a1 * w + 0.3f * bend * L * Mathf.Sin(f * 7f + ph) * w) + u * (a2 * w); }
            Tube(p, f => r * (1.08f - 0.26f * f), far ? 4 : 7, Vary(c, 0.12f), Pole, cut ?? CutWood, 0.9f, far ? 0f : 0.14f);
            if (!far && r > 0.02f && R() < stubs)
            {
                float x = R(0.25f, 0.8f) * (k - 1); int i0 = Mathf.Min(k - 2, (int)x); var q = Vector3.Lerp(p[i0], p[i0 + 1], x - i0);
                var d = (s * R(-1f, 1f) + u * R(-1f, 1f)).normalized;
                Tube(new[] { q, q + (d + t * 0.7f).normalized * (r + R(0.03f, 0.09f)) }, f => r * (0.55f - 0.15f * f), 5, c, Pole, CutWood);
            }
        }

        /// <summary>A pot of clay, or a wicker basket, standing at p, r round.</summary>
        public void Pot(Vector3 p, float r, bool wicker, CampCulture c, bool far)
        {
            var cc = Vary(wicker ? c.pole : new Color(0.63f, 0.38f, 0.26f), 0.12f); float h = r * (wicker ? 1.6f : 2.1f);
            float Prof(float v) => wicker ? 0.8f + 0.25f * Mathf.Sin(v * 2.4f) : v < 0.75f ? 0.55f + 0.5f * Mathf.Sin(v / 0.75f * 2.6f) : 0.56f + 0.2f * (v - 0.75f) / 0.25f;
            Surface((u, v) => p + Dir(u * 6.28319f) * (r * Prof(v)) + Up * (h * v), far ? 7 : 14, far ? 3 : 9, (u, v) => !wicker && v > 0.5f && v < 0.62f ? c.paint : Mul(cc, 0.8f + 0.25f * v), wicker ? Wicker : Daub, 1.6f, 0.6f, q => new Vector3(q.x - p.x, q.y - p.y, 0f));
            Surface((u, v) => p + Dir(u * 6.28319f) * (r * Prof(1f) * v) + Up * (h * 0.93f), far ? 7 : 14, 1, (u, v) => Mul(cc, 0.3f), Plain, 1f, 1f, _ => Up);
        }

        /// <summary>A felled log from a to b: thicker at one end, never quite round, a stub of branch, its ringed ends showing.</summary>
        public void Log(Vector3 a, Vector3 b, float r, Color c)
        {
            var d = (b - a).normalized; var s = Vector3.Cross(d, Up).normalized; int n = distant ? 2 : 6; var p = new Vector3[n]; float bend = R(-0.08f, 0.08f); Foot(a + d * r, b - d * r, r * 0.9f); float tp = R(0.12f, 0.24f);
            for (int i = 0; i < n; i++) { float t = i / (n - 1f); p[i] = Vector3.Lerp(a, b, t) + s * (bend * Mathf.Sin(3.14f * t)); }
            Tube(p, f => r * (1f - tp * f), distant ? 6 : 16, Vary(c, 0.12f), Pole, new Color(0.60f, 0.475f, 0.335f), 0.8f, distant ? 0f : 0.05f); if (distant) return;
            for (int q = 0; q < 2; q++) { var m = Vector3.Lerp(a, b, R(0.25f, 0.75f)); var o = (Up * R(0.4f, 1f) + s * R(-1f, 1f)).normalized; Tube(new[] { m + o * r * 0.6f, m + (o + d * 0.4f).normalized * (r + R(0.03f, 0.09f)) }, f => r * (0.34f - 0.1f * f), 7, c, Pole, new Color(0.62f, 0.46f, 0.3f)); }
        }

        /// <summary>What of a mesh stands on the ground (EvoNests.Contact): the two ends of each footprint and its half width, as
        /// the mesh has them. Meshes with none use their bounds.</summary>
        public static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Mesh, (Vector3 a, Vector3 b, float r)[]> Feet = new System.Runtime.CompilerServices.ConditionalWeakTable<Mesh, (Vector3 a, Vector3 b, float r)[]>();
        readonly List<(Vector3, Vector3, float)> feet = new List<(Vector3, Vector3, float)>();
        /// <summary>Something here stands on the ground from a to b, r its half width (less than 0: a mound of earth, which
        /// spreads its colour round it).</summary>
        public void Foot(Vector3 a, Vector3 b, float r) { Vector3 At(Vector3 p) { p = xf.MultiplyPoint3x4(p); return new Vector3(sx * p.x, 0f, sx * p.y); } feet.Add((At(a), At(b), r)); }

        /// <summary>Cord wound round a pole at p (axis: the pole's way), r its radius.</summary>
        public void Lash(Vector3 p, Vector3 axis, float r, Color c, float width = 0.07f, float turns = 3f, float rr = 0.009f)
        {
            axis = axis.normalized; var u = Vector3.Cross(axis, Mathf.Abs(axis.z) < 0.9f ? Up : new Vector3(1, 0, 0)).normalized; var w = Vector3.Cross(axis, u);
            int per = distant ? 6 : rr >= 0.0075f ? 13 : 7, k = Mathf.RoundToInt(turns * per); var q = new Vector3[k + 1];
            for (int i = 0; i <= k; i++) { float a = i / (float)per * Mathf.PI * 2f; q[i] = p + (u * Mathf.Cos(a) + w * Mathf.Sin(a)) * (r + rr * 0.6f) + axis * ((i / (float)k - 0.5f) * width); }
            Tube(q, _ => rr, rr >= 0.0085f ? 4 : 3, c, Straw, null, 0.4f);
        }

        /// <summary>While set: the side of a surface facing away from this (buried in a wall, or in a roof) is left out.</summary>
        public Vector3? cull;
        readonly List<bool> hid = new List<bool>();

        /// <summary>A surface P(u, v) over the unit square, nu x nv, facing the way `outward` says; coloured and textured by (u, v)
        /// (us: how far round it u really is, where its columns aren't evenly spaced).</summary>
        public void Surface(Func<float, float, Vector3> P, int nu, int nv, Func<float, float, Color> col, int layer, float tu, float tv, Func<Vector3, Vector3> outward, bool both = false, Func<float, float> us = null)
        {
            const float e = 0.004f; float u0 = R(), v0 = R();
            for (int side = 0; side < (both ? 2 : 1); side++)
            {
                int b0 = mb.v.Count; hid.Clear();
                for (int j = 0; j <= nv; j++)
                    for (int i = 0; i <= nu; i++)
                    {
                        float u = i / (float)nu, v = j / (float)nv; var p = P(u, v);
                        var n = Vector3.Cross(P(u + e, v) - P(u - e, v), P(u, Mathf.Min(1f, v + e)) - P(u, Mathf.Max(0f, v - e)));
                        var o = outward(p); float nl = n.magnitude; n = nl > 1e-9f ? n / nl : o.normalized;
                        if (Vector3.Dot(n, o) < 0f) n = -n;
                        hid.Add(cull.HasValue && Vector3.Dot(n, cull.Value) < 0f);
                        if (edge != null && layer == Earth) { float sk = 1f - Mathf.Clamp01(edge(u, v) / 0.5f); p.z -= 0.075f * sk * sk; }       // (heaped earth runs in under the ground)
                        V(p, side == 0 ? n : -n, col(u, v), layer, u0 + (us != null ? us(u) : u) * tu, v0 + v * tv, edge != null ? 2f + Mathf.Max(0f, edge(u, v)) : -1f);
                    }
                for (int j = 0; j < nv; j++)
                    for (int i = 0; i < nu; i++)
                    {
                        int a = b0 + j * (nu + 1) + i, b = a + 1, c = a + nu + 1, d = c + 1; if (hid[a - b0] && hid[b - b0] && hid[c - b0] && hid[d - b0]) continue;
                        if ((mb.v[a] - mb.v[b]).sqrMagnitude > 1e-10f) Tri(a, b, d);
                        if ((mb.v[c] - mb.v[d]).sqrMagnitude > 1e-10f) Tri(a, d, c);
                    }
            }
        }

        /// <summary>A rounded, lumpy stone (or lump of earth, a fruit) round c: s its half-sizes, turned by yaw; lump: how uneven.</summary>
        public void Blob(Vector3 c, Vector3 s, float yaw, Color col, int layer = Stone, float lump = 0.22f, bool far = false, float tile = 0.7f)
        {
            bool stone = (layer == Stone || layer == Turf) && lump > 0.1f; float Sq(float x) => stone ? Mathf.Sign(x) * Mathf.Pow(Mathf.Abs(x), 0.78f) : x;      // (stones: fuller, no pointed ends)
            float o = R() * 40f, cy = Mathf.Cos(yaw), sy = Mathf.Sin(yaw); int nu = !far ? cull.HasValue ? 12 : 13 : distant ? 6 : 9, nv = !far ? cull.HasValue ? 7 : 8 : distant ? 4 : 5; lump *= 0.7f;
            Vector3 P(float u, float v)
            {
                float a = u * Mathf.PI * 2f, b = v * Mathf.PI; var d = new Vector3(Sq(Mathf.Cos(a)) * Mathf.Sin(b), Sq(Mathf.Sin(a)) * Mathf.Sin(b), -Mathf.Cos(b));
                float k = 1f + lump * (N(d.x * 1.3f + o, d.y * 1.3f + d.z * 0.9f) + N(d.z * 1.4f + o, d.x * 1.1f - d.y) + 0.5f * N(d.x * 3f + o, d.y * 3f + d.z * 2f));
                d.x *= s.x * k; d.y *= s.y * k; d.z *= s.z * k;
                return c + new Vector3(d.x * cy - d.y * sy, d.x * sy + d.y * cy, d.z);
            }
            var cc = Vary(col, 0.1f);
            Surface(P, nu, nv, (u, v) => Mul(cc, 0.8f + 0.28f * v), layer, Mathf.Max(1f, Mathf.Round((s.x + s.y) * 3.14f / tile)), s.z * 3.14f / tile, p => p - c);
        }

        static readonly float[] BoneT = { 0f, 0.1f, 0.24f, 0.76f, 0.9f, 1f };

        /// <summary>A long bone from a to b: a slim shaft, knuckled ends.</summary>
        public void Bone(Vector3 a, Vector3 b, float r, Color c, bool far = false)
        {
            var p = new Vector3[far ? 2 : 6]; for (int i = 0; i < p.Length; i++) p[i] = Vector3.Lerp(a, b, far ? i : BoneT[i]);
            Tube(p, f => r * (0.72f + 0.68f * Mathf.Pow(Mathf.Abs(2f * f - 1f), 4f)), far ? 4 : 7, Vary(c, 0.06f), Stone);
            if (far) return;
            var t = (b - a).normalized; var s = Vector3.Cross(t, Up); s = s.sqrMagnitude > 1e-3f ? s.normalized : new Vector3(1, 0, 0);
            for (int q = 0; q < 4; q++) Blob((q < 2 ? a : b) + s * ((q % 2 == 0 ? -1f : 1f) * r * 0.75f), Vector3.one * (r * 1.05f), 0f, c, Stone, 0.1f, true);
        }

        /// <summary>A bent rib, tusk or horn along a curve; r at its root, tapering to `tip` of it.</summary>
        public void Horn(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float r, Color col, bool far = false, float tip = 0.25f)
        {
            int k = far ? 4 : 9; var p = new Vector3[k];
            for (int i = 0; i < k; i++) { float t = i / (k - 1f), m = 1f - t; p[i] = a * (m * m * m) + b * (3f * m * m * t) + c * (3f * m * t * t) + d * (t * t * t); }
            Tube(p, f => r * Mathf.Lerp(1f, tip, f * f), far ? 4 : 8, Mul(col, 0.9f), Stone, null, 0.8f, 0.06f, Mul(col, 1.08f));
        }

        /// <summary>A disc of paint on a surface at p (normal n), rx its half-length along t, ry its half-width.</summary>
        public void Dab(Vector3 p, Vector3 n, Vector3 t, float rx, float ry, Color c, int layer = Daub)
        {
            var s = Vector3.Cross(n, t).normalized; t = Vector3.Cross(s, n).normalized; const int k = 9; float o = R() * 20f;
            int m = V(p + n * 0.012f, n, c, layer, 0.5f, 0.5f), last = 0;
            for (int i = 0; i <= k; i++)
            {
                float a = i / (float)k * Mathf.PI * 2f, w = 1f + 0.35f * N(Mathf.Cos(a) + o, Mathf.Sin(a) + o);
                int q = V(p + n * 0.006f + t * (Mathf.Sin(a) * rx * w) + s * (Mathf.Cos(a) * ry * w), n, c, layer, 0.5f + 0.15f * Mathf.Cos(a), 0.5f + 0.15f * Mathf.Sin(a));
                if (i > 0) Tri(m, last, q);
                last = q;
            }
        }

        /// <summary>A paw print pressed in paint: a broad pad and its toes.</summary>
        public void Paw(Vector3 p, Vector3 n, Vector3 up, float s, Color c, int toes = 4)
        {
            var side = Vector3.Cross(n, up).normalized; up = Vector3.Cross(side, n).normalized;
            Dab(p, n, up, s * 0.42f, s * 0.5f, c);
            for (int i = 0; i < toes; i++)
            {
                float a = (i - (toes - 1) / 2f) * (1.7f / toes); var d = (up * Mathf.Cos(a) + side * Mathf.Sin(a)).normalized;
                Dab(p + d * (s * 0.88f), n, d, s * 0.27f, s * 0.16f, c);
            }
        }

        /// <summary>A loose stem lying about, or hanging: thin, two-sided, curved through m.</summary>
        public void Stem(Vector3 a, Vector3 m, Vector3 b, float w, Color c, int layer = Straw)
        {
            var t = (b - a).normalized; var o = Mathf.Abs(t.z) < 0.8f ? Up : (new Vector3(a.x, a.y, 0f) + Dir(R() * 6.283f) * 0.02f).normalized;
            var s = Vector3.Cross(t, o).normalized; o = Vector3.Cross(s, t).normalized; float u = R(), v = R();
            for (int side = 1; side >= -1; side -= 2)
            {
                var n = o * side; int q0 = V(a - s * (w * 0.8f), n, c, layer, u, v), q1 = V(a + s * (w * 0.8f), n, c, layer, u + 0.04f, v), q2 = V(m - s * w, n, c, layer, u, v + 0.1f), q3 = V(m + s * w, n, c, layer, u + 0.04f, v + 0.1f), q4 = V(b, n, c, layer, u + 0.02f, v + 0.2f);
                Tri(q0, q1, q3); Tri(q0, q3, q2); Tri(q2, q3, q4);
            }
        }

        /// <summary>Loose litter scattered in a ring: broken stems and bits of leaf round something that's in use.</summary>
        public void Litter(int n, float r0, float r1, Color c, int layer = Straw, float w = 0.008f, float L = 0.16f)
        {
            for (int q = 0; q < n; q++)
            {
                var p = Dir(R() * 6.283f) * R(r0, r1); var d = Dir(R() * 6.283f) * (L * R(0.4f, 1f) * 0.5f); p.z = 0.012f + 0.012f * R();
                Stem(p - d, p + Up * 0.015f, p + d, w, Vary(c, 0.22f), layer);
            }
        }

        public Mesh Done(string name) { var m = mb.ToMesh(name); if (feet.Count > 0) Feet.Add(m, feet.ToArray()); return m; }
    }
}
