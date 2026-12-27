using System;
using System.Collections.Generic;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Buildings put together from basic shapes (HutDesign, TRIBAL.md section 15), covered in the same stuff and by
    /// the same hands as the tribe's own huts: every face of every shape is a Sheet, and a sheet is thatched, leafed, sodded,
    /// daubed or walled in stone as its people do (CampCulture). Doors, crowns and what's left by the door are CampHut's.</summary>
    public sealed partial class CampHut
    {
        readonly Func<float, float> surf; readonly bool aloft;        // (part of a composed one: how far out its face is at a height; up off the ground)

        /// <summary>A hut's entrance and trimmings alone, on someone else's walls.</summary>
        CampHut(CampKit kit, CampCulture aged, HutShape s, bool far, float weathered, Func<float, float> face, bool aloft)
        {
            k = kit; h = s; c = aged; this.far = far; surf = face; this.aloft = aloft; age = weathered; R = Rad * s.size; roofLen = 1f; roofH = 1f; no = k.R() * 30f;
        }

        public static Mesh Build(HutDesign d, CampCulture cult, int seed, bool far, float sx = -1f) => new Blocks(d, cult, seed, far, sx).Make().Done();

        /// <summary>A small picture of one as it'd be built, `scale` metres across; made on another thread.</summary>
        public static System.Threading.Tasks.Task<Color32[]> Picture(HutDesign d, CampCulture cult, int W, int H) { var b = new Blocks(d, cult, 5, false, 1f) { bare = true }; float top = d.Top; return System.Threading.Tasks.Task.Run(() => { b.Make(); return Paint(b.Kit.mb, top, W, H); }); }
        static Color32[] Paint(EvoWorld.MeshBuilder m, float top, int W, int H)
        {
            const int S = 3; int w = W * S, h = H * S; var z = new float[w * h]; var px = new Vector3[w * h]; for (int i = 0; i < z.Length; i++) z[i] = -1e9f;
            var from = new Vector3(0.80f, 0.40f, 0.46f).normalized; var right = Vector3.Cross(Vector3.up, from).normalized; var up = Vector3.Cross(from, right); var sun = new Vector3(0.35f, 0.75f, 0.62f).normalized;
            float x0 = 1e9f, x1 = -1e9f, y0 = 1e9f, y1 = -1e9f; var p = new Vector3[m.v.Count]; for (int i = 0; i < p.Length; i++) { var v = m.v[i]; p[i] = new Vector3(Vector3.Dot(v, right), Vector3.Dot(v, up), Vector3.Dot(v, from)); if (v.y < 0f) continue; x0 = Mathf.Min(x0, p[i].x); x1 = Mathf.Max(x1, p[i].x); y0 = Mathf.Min(y0, p[i].y); y1 = Mathf.Max(y1, p[i].y); }
            float sc = Mathf.Min(w * 0.96f / Mathf.Max(3.2f, x1 - x0), h * 0.96f / Mathf.Max(2.6f, y1 - y0)), cx = (x0 + x1) * 0.5f, by = Mathf.Max(h * 0.02f, (h - (y1 - y0) * sc) * 0.5f);
            for (int i = 0; i < p.Length; i++) p[i] = new Vector3((p[i].x - cx) * sc + w * 0.5f, (p[i].y - y0) * sc + by, p[i].z);
            for (int t = 0; t + 2 < m.t.Count; t += 3)
            {
                int ia = m.t[t], ib = m.t[t + 1], ic = m.t[t + 2]; Vector3 a = p[ia], b = p[ib], c = p[ic]; float ar = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x); if (Mathf.Abs(ar) < 1e-5f || m.v[ia].y < -0.05f) continue;
                int xa = Mathf.Max(0, (int)Mathf.Min(a.x, Mathf.Min(b.x, c.x))), xb = Mathf.Min(w - 1, (int)Mathf.Max(a.x, Mathf.Max(b.x, c.x)) + 1), ya = Mathf.Max(0, (int)Mathf.Min(a.y, Mathf.Min(b.y, c.y))), yb = Mathf.Min(h - 1, (int)Mathf.Max(a.y, Mathf.Max(b.y, c.y)) + 1);
                float L(int i) { var n = m.n[i]; return 0.84f + 0.55f * Mathf.Max(0f, Vector3.Dot(n, sun)) + 0.14f * n.y; } Vector3 C(int i) { var q = m.c[i]; return new Vector3(q.r * 1.2f, q.g * 1.02f, q.b * 0.8f) * L(i); } Vector3 ca = C(ia), cb = C(ib), cc = C(ic);
                for (int y = ya; y <= yb; y++) for (int x = xa; x <= xb; x++)
                {
                    float qx = x + 0.5f, qy = y + 0.5f, wb = ((qx - a.x) * (c.y - a.y) - (qy - a.y) * (c.x - a.x)) / ar, wc = ((b.x - a.x) * (qy - a.y) - (b.y - a.y) * (qx - a.x)) / ar, wa = 1f - wb - wc; if (wa < 0f || wb < 0f || wc < 0f) continue;
                    float d = a.z * wa + b.z * wb + c.z * wc; int i = y * w + x; if (d <= z[i]) continue; z[i] = d; px[i] = ca * wa + cb * wb + cc * wc;
                }
            }
            var o = new Color32[W * H];
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
            {
                var s = Vector3.zero; int n = 0; for (int j = 0; j < S; j++) for (int i = 0; i < S; i++) { int q = (y * S + j) * w + x * S + i; if (z[q] > -1e8f) { s += px[q]; n++; } }
                if (n > 0) { s /= n; o[y * W + x] = new Color32((byte)Mathf.Clamp(s.x, 0f, 255f), (byte)Mathf.Clamp(s.y, 0f, 255f), (byte)Mathf.Clamp(s.z, 0f, 255f), (byte)(255 * n / (S * S))); }
            }
            return o;
        }

        /// <summary>One being made on another thread (a detailed one takes a few tenths of a second): Take it once it's Ready.</summary>
        public sealed class Making
        {
            readonly Blocks b; readonly System.Threading.Tasks.Task t;
            public Making(HutDesign d, CampCulture cult, int seed, float sx) { b = new Blocks(d, cult, seed, false, sx); t = System.Threading.Tasks.Task.Run(() => { b.Make(); }); }
            public bool Ready => t.IsCompleted;
            /// <summary>Its mesh (null, and why in the log, if it couldn't be made).</summary>
            public Mesh Take() { if (t.IsFaulted) { Debug.LogWarning("A hut couldn't be made: " + t.Exception.InnerException); return null; } t.Wait(); return b.Done(); }
        }

        /// <summary>Where a door is: the foot of the wall it's in, and the way it looks (level).</summary>
        public struct Doorway { public Vector3 at, dir; public int piece; public float z; }

        /// <summary>A design's doors, those on the ground first; none that open into another shape.</summary>
        public static List<Doorway> DoorsOf(HutDesign d)
        {
            var l = new List<Doorway>(); if (d == null) return l;
            for (int up = 0; up < 2; up++)
                for (int i = 0; i < d.Count; i++)
                {
                    var p = d.pieces[i]; float z = d.Z(i); if (!p.door || (z > 0.05f) != (up == 1)) continue;
                    if (!FaceAt(d, i, p.side, 0.12f, out var at, out var n)) continue;
                    var o = at + n * 0.2f + Up * 0.25f; if (Within(d, o, i, 0.02f)) continue;
                    l.Add(new Doorway { at = new Vector3(at.x, at.y, z), dir = n, piece = i, z = z });
                }
            return l;
        }

        /// <summary>The face of shape i at an angle from its middle, t of the way up: where, and which way it looks (level).</summary>
        static bool FaceAt(HutDesign d, int i, float deg, float t, out Vector3 at, out Vector3 n)
        {
            var p = d.pieces[i]; float z = t * p.h, z0 = d.Z(i);
            Vector2 Edge(float a) { float c = Mathf.Cos(a), s = Mathf.Sin(a), lo = 0f, hi = 3f; for (int q = 0; q < 16; q++) { float m = (lo + hi) * 0.5f; if (p.Has(new Vector3(c * m, s * m, z))) lo = m; else hi = m; } return new Vector2(c * lo, s * lo); }
            float r = deg * Mathf.Deg2Rad; var e = Edge(r); var g = Edge(r + 0.03f) - Edge(r - 0.03f); at = n = default; if (e.magnitude < 0.05f || g.sqrMagnitude < 1e-8f) return false;
            var w = p.Off(e.x, e.y); var o = new Vector2(g.y, -g.x).normalized; if (Vector2.Dot(o, e) < 0f) o = -o; float a2 = p.turn * Mathf.Deg2Rad, ct = Mathf.Cos(a2), st = Mathf.Sin(a2);
            at = new Vector3(w.x, w.y, z0 + z); n = new Vector3(o.x * ct - o.y * st, o.x * st + o.y * ct, 0f); return true;
        }

        /// <summary>Is a point inside any shape but `but`, by m at least?</summary>
        static bool Within(HutDesign d, Vector3 p, int but, float m)
        {
            for (int j = 0; j < d.Count; j++) { if (j == but) continue; var o = d.pieces[j].Own(p.x, p.y); if (d.pieces[j].Has(new Vector3(o.x, o.y, p.z - d.Z(j)), m)) return true; }
            return false;
        }

        sealed partial class Blocks
        {
            /// <summary>One face: P(u, s), u 0..1 along its foot, s metres up it (less than 0: out along the eave).</summary>
            sealed class Sheet
            {
                public Func<float, float, Vector3> P; public Func<Vector3, Vector3> outw; public float len, foot, top, eave; public bool closed, roof; public float[] cols; public int piece;
                public float Run(float s) => Mathf.Lerp(foot, top, Mathf.Clamp01(s / len));
                public float Cm(float i) { float f = i * (cols.Length - 1); int q = Mathf.Clamp((int)Mathf.Floor(f), 0, cols.Length - 2); return cols[q] + (cols[q + 1] - cols[q]) * (f - q); }
                public Vector3 N(float u, float s)
                {
                    float du = 0.02f / Mathf.Max(0.2f, foot), s1 = Mathf.Min(len * 0.985f, s + 0.02f); var n = Vector3.Cross(P(u + du, s) - P(u - du, s), P(u, s1) - P(u, s1 - 0.04f)); var o = outw(P(u, s));
                    if (n.sqrMagnitude < 1e-12f) return o.normalized; n.Normalize(); return Vector3.Dot(n, o) < 0f ? -n : n;
                }
                public Vector3 At(float u, float s, float lift) => P(u, s) + N(u, s) * lift;
                /// <summary>Level, outward.</summary>
                public Vector3 Side(float u, float s) { var n = N(u, s); n.z = 0f; return n.sqrMagnitude < 1e-6f ? outw(P(u, s)).normalized : n.normalized; }
            }

            readonly HutDesign d; readonly CampCulture c; readonly CampKit k; readonly bool far; readonly int seed; readonly float age, no; readonly CampHut trim;
            readonly List<Doorway> doors; readonly float[] z; readonly List<(Matrix4x4 to, float w, float hd, float x1)> holes = new List<(Matrix4x4, float, float, float)>();
            readonly Color roofC; readonly int roofL;

            public Blocks(HutDesign design, CampCulture cult, int seed, bool far, float sx)
            {
                d = design; this.seed = seed; this.far = far; k = new CampKit(seed, sx) { distant = far }; c = cult.Aged(seed); float q = Mathf.Abs(seed * 0.618f) % 1f; age = q * q; no = q * 30f;
                doors = DoorsOf(d); z = new float[d.Count]; for (int i = 0; i < z.Length; i++) z[i] = d.Z(i);
                trim = new CampHut(k, c, c.shape, far, age, _ => 0f, false);
                roofL = c.roof == HutRoof.Grass || c.roof == HutRoof.Reed ? CampKit.Straw : c.roof == HutRoof.Leaf ? CampKit.Leaf : c.roof == HutRoof.Hide ? CampKit.Hide : c.roof == HutRoof.Bark ? CampKit.Pole : c.roof == HutRoof.Clay ? CampKit.Daub : CampKit.Earth;
                roofC = c.roof == HutRoof.Grass ? c.straw : c.roof == HutRoof.Reed ? c.reed : c.roof == HutRoof.Leaf ? c.leaf : c.roof == HutRoof.Hide ? c.hide : c.roof == HutRoof.Bark ? c.bark : c.roof == HutRoof.Clay ? c.mud : c.earth;
            }

            public bool bare;                 // (for a picture: nothing strewn about it)
            public CampKit Kit => k;
            public Mesh Done() => k.Done("Built_" + c.roof + (far ? "_Far" : ""));

            /// <summary>All of it but the mesh itself: nothing here is Unity's own, so it can run on any thread.</summary>
            public Blocks Make()
            {
                var made = new List<(CampHut hut, Matrix4x4 xf)>();
                foreach (var w in doors) made.Add(DoorFor(w));
                var wins = Windows();
                for (int i = 0; i < d.Count; i++)
                {
                    k.Seed(seed * 7919 + i * 131 + (int)d.pieces[i].kind * 17);
                    var sheets = Sheets(i);
                    foreach (var s in sheets) { if (s.roof) Roofing(s); else Walling(s); Dye(s); }
                    if (d.pieces[i].Flat) Deck(i); else Peak(i);
                    if (d.pieces[i].kind == PieceKind.Posts) Stilts(i);
                    if (z[i] < 0.01f) Footing(i);
                }
                for (int i = 0; i < made.Count; i++)
                {
                    k.Seed(seed * 613 + i * 71); k.xf = made[i].xf; made[i].hut.Door(roofC, roofL); if (i == 0 && !made[i].hut.aloft && !far) made[i].hut.Belongings(); k.xf = Matrix4x4.identity;
                    if (doors[i].z > 0.3f) Ladder(doors[i]);
                }
                k.Seed(seed * 419); foreach (var w in wins) Window(w.at, w.n, w.w, w.h);
                Life();
                if (!far && !bare) k.Litter(18, 1.4f, 2.1f, c.straw);
                return this;
            }

            // ------------------------------------------------------------ doors and windows
            (CampHut, Matrix4x4) DoorFor(Doorway w)
            {
                var p = d.pieces[w.piece]; var o = w.at - w.dir * 0.6f; float tall = p.h * (p.Flat ? 0.88f : 0.66f);
                float Face(float zz) { var q = o + Up * Mathf.Clamp(zz, 0.01f, p.h * 0.98f); for (float s = 2.2f; s > 0f; s -= 0.02f) { var v = q + w.dir * s; var own = p.Own(v.x, v.y); if (p.Has(new Vector3(own.x, own.y, v.z - w.z))) return s; } return 0f; }
                var s = c.shape; s.door = 0.78f; s.size = Mathf.Clamp(tall / (0.78f * 0.98f), 0.3f, 1f); s.porch = w.z > 0.05f ? 0f : Mathf.Min(s.porch, 0.2f);
                var hut = new CampHut(k, c, s, far, age, Face, w.z > 0.05f); var xf = Matrix4x4.TRS(o, Quaternion.AngleAxis(Mathf.Atan2(w.dir.y, w.dir.x) * Mathf.Rad2Deg, Up), Vector3.one);
                holes.Add((xf.inverse, hut.DoorW + 0.13f, hut.DoorH + 0.15f, hut.Front + 0.12f)); return (hut, xf);
            }

            List<(Vector3 at, Vector3 n, float w, float h)> Windows()
            {
                var l = new List<(Vector3, Vector3, float, float)>();
                for (int i = 0; i < d.Count; i++)
                {
                    var p = d.pieces[i]; if (p.windows == 0 || p.h < 0.4f) continue;
                    for (int q = 0; q < p.windows; q++)
                    {
                        float a = p.door ? p.side + 360f * (q + 1) / (p.windows + 1) : p.side + 360f * q / p.windows;
                        if (!FaceAt(d, i, a, p.Flat ? 0.6f : 0.36f, out var at, out var n) || Within(d, at + n * 0.08f, i, 0f) || !Open(at)) continue;
                        float w = Mathf.Min(0.16f, Mathf.Min(p.w, p.d) * 0.16f), h = Mathf.Min(0.14f, p.h * 0.17f); l.Add((at, n, w, h));
                        var xf = Matrix4x4.TRS(at - Up * h - n * 0.6f, Quaternion.AngleAxis(Mathf.Atan2(n.y, n.x) * Mathf.Rad2Deg, Up), Vector3.one); holes.Add((xf.inverse, w + 0.03f, h * 2f + 0.03f, 1f));
                    }
                }
                return l;
            }

            /// <summary>A hole in the wall: dark, a little light in it at night, sticks round it and across.</summary>
            void Window(Vector3 at, Vector3 n, float w, float h)
            {
                var s = new Vector3(-n.y, n.x, 0f); float o = c.wall == HutWall.Stone ? 0.1f : 0.07f;
                k.Surface((u, v) => at + n * o + s * ((u - 0.5f) * 2f * w) + Up * ((v - 0.5f) * 2f * h), far ? 1 : 6, far ? 1 : 5, (u, v) => { float g = Mathf.Clamp01(1.15f - 2.2f * new Vector2(u - 0.5f, v - 0.35f).magnitude); g *= g; return new Color(0.085f + 0.42f * g, 0.055f + 0.17f * g, 0.04f + 0.04f * g, 1f - 0.75f * g); }, CampKit.Plain, 1f, 1f, _ => n);
                foreach (float e in new[] { -1f, 1f })
                {
                    k.Stick(at + n * (o + 0.01f) + s * (e * w) - Up * (h + 0.05f), at + n * (o + 0.01f) + s * (e * w) + Up * (h + 0.05f), 0.026f, c.pole, far, 0.02f, 0f);
                    k.Stick(at + n * (o + 0.02f) - s * (w + 0.06f) + Up * (e * h), at + n * (o + 0.02f) + s * (w + 0.06f) + Up * (e * h), 0.026f, c.pole, far, 0.02f, 0f);
                }
                if (!far) k.Stick(at + n * (o + 0.012f) - Up * h, at + n * (o + 0.012f) + Up * h, 0.013f, c.pole, false, 0.02f, 0f);
            }

            /// <summary>A pole ladder up to a door that's off the ground, from the edge of what it stands on.</summary>
            void Ladder(Doorway w)
            {
                var side = new Vector3(-w.dir.y, w.dir.x, 0f); float e = 0.1f; bool Over(Vector3 p) { for (int j = 0; j < d.Count; j++) if (d.pieces[j].TopOver(p.x, p.y) && z[j] + d.pieces[j].h > w.z - 0.05f && z[j] < w.z - 0.05f) return true; return false; }
                while (e < 2.5f && Over(w.at + w.dir * e)) e += 0.05f;
                var top = w.at + w.dir * (e + 0.03f); if (!Open(new Vector3(top.x, top.y, 0.3f))) top += side * 0.55f;
                var foot = top + w.dir * (0.12f + 0.2f * w.z); foot.z = -0.05f; top += Up * 0.28f; const float hw = 0.17f;
                foreach (float s in new[] { -1f, 1f }) k.Stick(foot + side * (s * hw), top + side * (s * hw * 0.9f), 0.034f, c.pole, far, 0.015f, 0.4f);
                int n = Mathf.Max(2, Mathf.RoundToInt((w.z + 0.1f) / 0.21f)); for (int q = 0; q < n; q++) { var m = Vector3.Lerp(foot, top, (q + 0.8f) / (n + 0.6f)); k.Stick(m - side * (hw + 0.05f), m + side * (hw + 0.05f), 0.021f, c.pole, far, 0.01f, 0f); }
            }

            /// <summary>Clear of every doorway and window?</summary>
            bool Open(Vector3 p)
            {
                foreach (var h in holes) { var q = h.to.MultiplyPoint3x4(p); if (Mathf.Abs(q.y) < h.w && q.z > -0.3f && q.z < h.hd && q.x > 0.2f && q.x < h.x1) return false; }
                return true;
            }

            /// <summary>The stretches of a sheet at u, from lo to hi, that show: not in a doorway, nor deep in another shape.</summary>
            void Runs(Sheet s, float u, float lo, float hi, float least, Action<float, float> lay)
            {
                float from = float.NaN; const float st = 0.06f;
                for (float q = lo; ; q += st)
                {
                    bool end = q >= hi; float at = Mathf.Min(q, hi); var p = s.P(u, at); bool ok = Open(p) && !Within(d, p, s.piece, 0.07f);
                    if (ok && float.IsNaN(from)) from = at;
                    if ((!ok || end) && !float.IsNaN(from)) { float to = ok ? at : at - st; if (to - from >= least) lay(from, to); from = float.NaN; }
                    if (end) break;
                }
            }

            // ------------------------------------------------------------ the shapes' faces
            /// <summary>Nothing hand built is quite true: everything's pushed about a little, by where it is.</summary>
            Vector3 Bent(Vector3 p) => p + new Vector3(CampKit.N(p.y * 1.3f + no, p.z * 1.7f + 3f), CampKit.N(p.x * 1.3f - no, p.z * 1.7f + 8f), 0.7f * CampKit.N(p.x * 1.1f + no, p.y * 1.1f)) * 0.085f;
            Func<float, float, float, Vector3> Placer(int i) { var p = d.pieces[i]; float z0 = z[i]; return (x, y, zz) => { var o = p.Off(x, y); return Bent(new Vector3(o.x, o.y, z0 + zz)); }; }
            static Vector3 Turned(in HutPiece p, float x, float y, float zz) { float a = p.turn * Mathf.Deg2Rad, ct = Mathf.Cos(a), st = Mathf.Sin(a); return new Vector3(x * ct - y * st, x * st + y * ct, zz); }

            /// <summary>The outline of its plan, by how far round it: corners finely stepped, sides as they need.</summary>
            void Outline(in HutPiece p, out Vector2[] pts, out float[] cum)
            {
                var l = new List<Vector2>(); float A = p.w * 0.5f, B = p.d * 0.5f;
                if (p.Oval) { int n = far ? 14 : 40; for (int i = 0; i <= n; i++) { float a = i / (float)n * 6.28319f; l.Add(new Vector2(A * Mathf.Cos(a), B * Mathf.Sin(a))); } }
                else
                {
                    float r = p.Ridge || p.kind == PieceKind.Wedge ? 0.05f : p.Rc; int nc = far ? (r > 0.3f ? 3 : 1) : Mathf.Clamp(Mathf.RoundToInt(r * 12f), 3, 9);
                    void Side(Vector2 a, Vector2 b) { int n = far ? 1 : Mathf.Max(1, Mathf.RoundToInt((b - a).magnitude / 0.24f)); for (int i = 1; i <= n; i++) l.Add(Vector2.Lerp(a, b, i / (float)n)); }
                    void Corner(float x, float y, float a0) { for (int i = 1; i <= nc; i++) { float a = a0 + i / (float)nc * 1.5708f; l.Add(new Vector2(x + r * Mathf.Cos(a), y + r * Mathf.Sin(a))); } }
                    l.Add(new Vector2(A, 0f)); Side(l[0], new Vector2(A, B - r)); Corner(A - r, B - r, 0f); Side(l[l.Count - 1], new Vector2(-A + r, B)); Corner(-A + r, B - r, 1.5708f); Side(l[l.Count - 1], new Vector2(-A, -B + r)); Corner(-A + r, -B + r, 3.14159f); Side(l[l.Count - 1], new Vector2(A - r, -B)); Corner(A - r, -B + r, 4.71239f); Side(l[l.Count - 1], l[0]);
                }
                for (int i = l.Count - 1; i > 0; i--) if ((l[i] - l[i - 1]).sqrMagnitude < 1e-6f) l.RemoveAt(i);
                pts = l.ToArray(); cum = new float[pts.Length]; for (int i = 1; i < pts.Length; i++) cum[i] = cum[i - 1] + (pts[i] - pts[i - 1]).magnitude;
            }
            static Vector2 Round(Vector2[] pts, float[] cum, float u)
            {
                float t = Mathf.Repeat(u, 1f) * cum[cum.Length - 1]; int a = 0, b = cum.Length - 1; while (b - a > 1) { int m = (a + b) / 2; if (cum[m] <= t) a = m; else b = m; }
                return Vector2.LerpUnclamped(pts[a], pts[b], (t - cum[a]) / Mathf.Max(1e-5f, cum[b] - cum[a]));
            }
            static float[] Fr(float[] cum) { var f = new float[cum.Length]; for (int i = 0; i < f.Length; i++) f[i] = cum[i] / cum[cum.Length - 1]; return f; }
            float[] Even(float run) { int n = far ? 4 : Mathf.Max(4, Mathf.RoundToInt(run / 0.2f)); var f = new float[n + 1]; for (int i = 0; i <= n; i++) f[i] = i / (float)n; return f; }

            /// <summary>A roof's section: how far out (0..1) and how high (0..1) it is s metres up from its foot.</summary>
            static Func<float, Vector2> Section(HutPiece p, float half, out float len)
            {
                const int n = 48; var arc = new float[n + 1]; var q = new Vector2(1f, 0f);
                for (int i = 1; i <= n; i++) { float r = 1f - i / (float)n; var e = new Vector2(r, p.Prof(r)); arc[i] = arc[i - 1] + new Vector2((e.x - q.x) * half, (e.y - q.y) * p.h).magnitude; q = e; }
                len = arc[n];
                return s => { int a = 0, b = n; while (b - a > 1) { int m = (a + b) / 2; if (arc[m] <= s) a = m; else b = m; } float r = Mathf.Clamp01(1f - (a + Mathf.Clamp01((s - arc[a]) / Mathf.Max(1e-5f, arc[b] - arc[a]))) / n); return new Vector2(r, p.Prof(r)); };
            }

            /// <summary>Carry a face on out past its foot, for the eave: on down its slope, but flatter.</summary>
            static Func<float, float, Vector3> Eaved(Func<float, float, Vector3> P, Func<Vector3, Vector3> outw) => (u, s) =>
            {
                if (s >= 0f) return P(u, s); var a = P(u, 0f); var dn = (a - P(u, 0.06f)).normalized; var o = outw(a); o.z = 0f; return a + (dn * 0.65f + o.normalized * 0.6f).normalized * -s;
            };

            List<Sheet> Sheets(int i)
            {
                var p = d.pieces[i]; var W = Placer(i); var l = new List<Sheet>(); if (p.kind == PieceKind.Posts) return l; var mid = p.Off(0f, 0f); bool wall = p.AsWall; float A = p.w * 0.5f, B = p.d * 0.5f;
                if (p.Flat || !p.Ridge && p.kind != PieceKind.Wedge)
                {   // all the way round
                    Outline(p, out var pts, out var cum); float per = cum[cum.Length - 1]; var s = new Sheet { piece = i, closed = true, cols = Fr(cum), foot = per, roof = !wall };
                    if (p.Flat)
                    {
                        s.len = p.h; s.top = per * (1f - p.taper); s.outw = q => new Vector3(q.x - mid.x, q.y - mid.y, 0.02f);
                        s.P = (u, t) => { var o = Round(pts, cum, u) * p.Girth(t / p.h); return W(o.x, o.y, t); };
                    }
                    else
                    {
                        var sec = Section(p, (A + B) * 0.5f, out s.len); s.top = 0.05f; s.eave = p.eave; s.outw = q => new Vector3(q.x - mid.x, q.y - mid.y, 0.3f);
                        s.P = Eaved((u, t) => { var e = sec(t); var o = Round(pts, cum, u) * e.x; return W(o.x, o.y, e.y * p.h); }, s.outw);
                    }
                    l.Add(s); return l;
                }
                void End(float x, float sg)
                {   // the wall that closes an end, under the roof's own line
                    var n = Turned(p, sg, 0f, 0f); var s = new Sheet { piece = i, cols = Even(p.d), foot = p.d, top = 0.05f, len = p.h * 0.985f, outw = _ => n };
                    s.P = (u, t) => W(x, (u - 0.5f) * p.d * p.Out(Mathf.Clamp01(t / p.h)), t); l.Add(s);
                }
                if (p.Ridge)
                {
                    var sec = Section(p, B, out float len); float over = wall ? 0f : Mathf.Max(0.05f, p.eave * 0.8f), L = p.w + 2f * over;
                    for (int q = -1; q <= 1; q += 2)
                    {
                        int sd = q; var n = Turned(p, 0f, sd, 0.4f); var s = new Sheet { piece = i, cols = Even(L), foot = L, top = L, len = len, eave = p.eave, roof = !wall, outw = _ => n };
                        s.P = Eaved((u, t) => { var e = sec(t); return W((u - 0.5f) * L, sd * B * e.x, e.y * p.h - 0.05f * Mathf.Sin(Mathf.Clamp01(u) * 3.14159f) * e.y); }, s.outw); l.Add(s);
                    }
                    End(A, 1f); End(-A, -1f); return l;
                }
                {   // a slope, high at the back; where it stands on the ground its high side is left open
                    float len = Mathf.Sqrt(p.w * p.w + p.h * p.h), over = wall ? 0f : 0.08f, L = p.d + 2f * over; var n = Turned(p, p.h, 0f, p.w);
                    var s = new Sheet { piece = i, cols = Even(L), foot = L, top = L, len = len, eave = p.eave, roof = !wall, outw = _ => n };
                    s.P = Eaved((u, t) => W(A - p.w * t / len, (u - 0.5f) * L, p.h * t / len - 0.06f * Mathf.Sin(3.14159f * Mathf.Clamp01(t / len))), s.outw); l.Add(s);
                    foreach (float sg in new[] { -1f, 1f }) { float y = sg * (B - 0.02f); var ns = Turned(p, 0f, sg, 0f); l.Add(new Sheet { piece = i, cols = Even(p.w), foot = p.w, top = 0.05f, len = p.h * 0.97f, outw = _ => ns, P = (u, t) => W(-A + u * p.w * (1f - t / p.h), y, t) }); }
                    if (!Bare(i)) { var nb = Turned(p, -1f, 0f, 0f); l.Add(new Sheet { piece = i, cols = Even(p.d), foot = p.d, top = p.d, len = p.h, outw = _ => nb, P = (u, t) => W(-A, (u - 0.5f) * p.d, t) }); }
                    return l;
                }
            }
            bool Bare(int i) => d.pieces[i].kind == PieceKind.Wedge && z[i] < 0.01f && d.pieces[i].h > 0.65f;

            // ------------------------------------------------------------ covering a face
            /// <summary>The face itself, from lo to hi up it, lifted off it by `lift`.</summary>
            void Skin(Sheet s, Func<float, float, Color> col, int layer, float tile, float lift, int nv, float lo, float hi, Func<float, float, float> more = null, bool both = false)
            {
                float tu = s.foot / tile; if (s.closed) tu = Mathf.Max(1f, Mathf.Round(tu));
                float Lo(float u) => lo < 0f && !Open(s.P(u, lo)) ? 0f : lo;
                k.Surface((i, v) => { float u = s.Cm(i), t = Mathf.Lerp(Lo(u), hi, v), l = lift + (more != null ? more(u, t) : 0f); return l == 0f ? s.P(u, t) : s.At(u, t, l); }, s.cols.Length - 1, far ? Mathf.Min(nv, s.roof ? 4 : 2) : nv,
                    (i, v) => col(s.Cm(i), Mathf.Lerp(lo, hi, v)), layer, tu, (hi - lo) / tile, s.outw, both, s.Cm);
            }

            /// <summary>Courses of bundles, leaves or bark, from the foot up, each lying over the one below.</summary>
            void Courses(Sheet s, float eave, float spacing, float length, float wide, Action<float, float, float, float, int, int> lay)
            {
                float top = s.len - (s.closed ? 0.05f : 0f), shag = c.shape.shag; int nc = Mathf.Max(1, Mathf.RoundToInt(top / spacing));
                for (int j = 0; j < nc; j++)
                {
                    float s0 = top * j / nc, run = Mathf.Max(0.05f, s.Run(s0)); int nb = Mathf.Max(s.closed ? 6 : 1, Mathf.RoundToInt(run / wide));
                    for (int q = 0; q < nb; q++)
                    {
                        float u = (q + (s.closed ? 0.5f * (j % 2) : 0.5f) + k.R(-0.25f, 0.25f)) / nb, low = s0 - (j == 0 ? eave : 0.09f) - k.R(0f, 0.04f + 0.12f * shag) * (s.roof ? 1f : 0.3f); if (!s.roof || eave <= 0f && j == 0) low = Mathf.Max(0f, low);
                        float hi = Mathf.Min(Mathf.Max(s0, low) + length * k.R(0.85f, 1.15f), s.len); int jj = j; Runs(s, u, low, hi, 0.12f, (a, b) => lay(u, a, b, run / nb, jj, nc));
                    }
                }
            }

            /// <summary>One bundle (or leaf, or slab of bark) lying down a face, from hi to low.</summary>
            void Lay(Sheet s, float u, float low, float hi, int n, float skew, Func<float, float> lift, Func<float, float> hw, Color c0, Color c1, int layer, float arch, float ta, float tb, bool blade, float uw)
            {
                var p = new Vector3[n]; var nr = new Vector3[n]; var w = new float[n]; float r0 = Mathf.Max(0.05f, s.Run(low));
                for (int i = 0; i < n; i++) { float t = i / (n - 1f), q = Mathf.Lerp(hi, low, t), uu = u + skew * t / Mathf.Max(0.35f, s.Run(q)); nr[i] = s.N(uu, q); p[i] = s.P(uu, q) + nr[i] * lift(t); if (q < 0f) p[i] += Up * (0.3f * q); w[i] = hw(t) * (s.closed ? Mathf.Clamp(s.Run(q) / r0 + 0.05f, 0.3f, 1f) : 1f); }
                k.Strip(p, w, nr, c0, c1, layer, arch, ta, tb, blade, false, uw);
            }

            void Soffit(Sheet s, Color cc, int layer)
            {
                var p = d.pieces[s.piece]; var mid = p.Off(0f, 0f); float zf = z[s.piece] + 0.01f; if (zf < 0.05f && s.eave < 0.03f) return;
                k.Surface((i, v) => { float u = s.Cm(i); var e = s.P(u, Open(s.P(u, -s.eave)) ? -s.eave : 0f); var f = s.P(u, 0f); f.z = Mathf.Max(f.z, zf); if (v < 0.5f) return Vector3.Lerp(e, f, v * 2f) - Up * 0.02f; var m = s.closed ? new Vector3(mid.x, mid.y, zf) : new Vector3(f.x, f.y, zf) - Level(s.outw(f)) * p.d * 0.5f; return Vector3.Lerp(f, m, v * 2f - 1f) - Up * 0.02f; },
                    s.cols.Length - 1, 2, (u, v) => CampKit.Mul(cc, 0.72f - 0.3f * v), layer, 8f, 0.6f, _ => -Up, false, s.Cm);
            }
            static Vector3 Level(Vector3 v) { v.z = 0f; return v.sqrMagnitude < 1e-8f ? Vector3.zero : v.normalized; }

            void Roofing(Sheet s)
            {
                float eave = s.eave, len = s.len; bool turf = c.roof == HutRoof.Turf; float dark = far ? 0.92f : turf || c.roof == HutRoof.Clay ? 1f : roofL == CampKit.Straw ? 0.72f : 0.55f;
                if (c.roof == HutRoof.Hide) { Hides(s); }
                else if (turf) { if (eave > 0.1f) eave = s.eave = 0.1f; Sods(s); }
                else
                {
                    Skin(s, (u, t) => CampKit.Mul(roofC, dark * (0.8f + 0.25f * t / len)), roofL, 0.85f, c.roof == HutRoof.Clay ? 0f : -0.02f, 10, -eave * 0.8f, len);
                    if (c.roof == HutRoof.Leaf) Leafed(s); else if (c.roof == HutRoof.Bark) Barked(s); else if (c.roof == HutRoof.Clay) Ribbed(s); else Thatched(s);
                }
                if (s.eave > 0.02f || z[s.piece] > 0.05f) Soffit(s, turf ? Soil : roofC, roofL);
                if (Bare(s.piece)) k.Surface((i, v) => s.At(s.Cm(i), v * len, -0.07f), s.cols.Length - 1, far ? 2 : 4, (u, v) => CampKit.Mul(turf || c.roof == HutRoof.Clay ? c.straw : roofC, 0.66f - 0.2f * v), turf ? CampKit.Straw : roofL, 5f, 2f, q => -s.outw(q));
            }

            void Thatched(Sheet s)
            {
                if (far) return; float shag = c.shape.shag;
                Courses(s, s.eave, 0.25f, 0.52f, 0.165f, (u, low, hi, w, j, nc) =>
                {
                    float thick = 0.05f + 0.03f * shag, hw = w * k.R(0.6f, 0.82f); var cc = k.Vary(CampKit.Mul(roofC, Mathf.Lerp(0.82f, 1.06f, j / (float)nc)), 0.16f, 0.05f); if (k.R() < 0.09f) cc = Color.Lerp(cc, CampKit.Mul(c.earth, 0.8f), 0.22f);
                    Lay(s, u, low, hi, 4, k.R(-0.06f, 0.06f), t => 0.012f + thick * t, t => hw * (0.8f + 0.25f * t), CampKit.Mul(cc, 0.62f), CampKit.Mul(cc, 1.1f), CampKit.Straw, 0.42f, k.R(0.02f, 0.05f + 0.1f * shag), k.R(0.02f, 0.05f + 0.1f * shag), false, 0.36f);
                });
                if (!s.roof) return;
                int stray = (int)(s.foot / 0.1f * (0.4f + shag));
                for (int q = 0; q < stray; q++)
                {
                    float u = k.R(); var p = s.At(u, -s.eave * k.R(0.4f, 0.9f), 0.05f); if (!Open(p) || Within(d, p, s.piece, 0f)) continue; var o = s.Side(u, 0f); float L = k.R(0.08f, 0.2f); var e = p + o * (L * k.R(0.05f, 0.45f)) - Up * L + new Vector3(-o.y, o.x, 0f) * k.R(-0.05f, 0.05f);
                    k.Stem(p, Vector3.Lerp(p, e, 0.5f) + o * 0.012f, e, k.R(0.005f, 0.01f), k.Vary(roofC, 0.2f));
                }
                foreach (float f in new[] { 0.36f, 0.72f }) Cord(s, s.len * f, 0.125f, 0.014f);
            }

            /// <summary>A cord or withy along a face, t up it.</summary>
            void Cord(Sheet s, float t, float lift, float r)
            {
                int n = s.closed ? 36 : 12; var run = new List<Vector3>(); float ph = k.R() * 6f; void Flush() { if (run.Count > 1) k.Tube(run.ToArray(), _ => r, 4, c.cord, CampKit.Straw, null, 0.4f); run.Clear(); }
                for (int i = 0; i <= n; i++) { float u = i / (float)n, q = t + 0.03f * Mathf.Sin(u * 31f + ph); if (Open(s.P(u, q))) run.Add(s.At(u, q, lift)); else Flush(); }
                Flush();
            }

            void Leafed(Sheet s)
            {
                if (far) return;
                Courses(s, s.eave + 0.05f, 0.23f, 0.5f, 0.24f, (u, low, hi, w, j, nc) =>
                {
                    float sz = k.R(0.7f, 1.3f), curl = k.R(-0.02f, 0.12f), hw = Mathf.Clamp(w * 0.62f * sz, 0.07f, 0.2f); hi = low + (hi - low) * Mathf.Lerp(1f, sz, 0.5f); hi = Mathf.Min(hi, s.len); var cc = k.Vary(c.leaf, 0.2f, 0.06f); if (k.R() < 0.17f) cc = Color.Lerp(cc, new Color(0.62f, 0.45f, 0.25f), k.R(0.4f, 0.85f));
                    Lay(s, u, low, hi, 5, k.R(-0.18f, 0.18f), t => 0.015f + 0.06f * t + curl * t * t * t, t => hw * (t < 0.5f ? Mathf.Lerp(0.3f, 1f, Mathf.Sqrt(t * 2f)) : Mathf.Lerp(1f, 0.42f, (t - 0.5f) * (t - 0.5f) * 4f)), CampKit.Mul(cc, 0.6f), CampKit.Mul(cc, 1.12f), CampKit.Leaf, -0.26f, hw * 0.7f, 0f, true, 0.4f);
                });
            }

            void Barked(Sheet s)
            {
                if (!far) Courses(s, s.eave, 0.42f, 0.72f, 0.36f, (u, low, hi, w, j, nc) =>
                {
                    float hw = w * k.R(0.55f, 0.72f), warp = k.R(0f, 0.05f); var cc = k.Vary(c.bark, 0.2f, 0.06f);
                    Lay(s, u, low, hi, 4, k.R(-0.06f, 0.06f), t => 0.015f + 0.05f * t + warp * t * t, _ => hw, CampKit.Mul(cc, 0.65f), CampKit.Mul(cc, 1.08f), CampKit.Pole, 0.13f, k.R(0.01f, 0.07f), k.R(0.01f, 0.07f), false, 0.55f);
                });
                if (!s.roof) return; int np = Mathf.Max(2, Mathf.RoundToInt(s.foot / (far ? 1.6f : 0.85f)));
                for (int q = 0; q < np; q++)
                {   // poles laid over it to hold it down
                    float u = (q + 0.5f + k.R(-0.1f, 0.1f)) / np; Runs(s, u, -s.eave - 0.02f, s.len * 0.94f, 0.4f, (a, b) => { var p = new Vector3[5]; for (int i = 0; i < 5; i++) p[i] = s.At(u, Mathf.Lerp(a, b, i / 4f), 0.12f); k.Tube(p, f => 0.033f - 0.012f * f, far ? 4 : 6, k.Vary(c.pole, 0.12f), CampKit.Pole, new Color(0.76f, 0.63f, 0.46f), 0.9f, 0.12f); });
                }
            }

            void Ribbed(Sheet s)
            {
                if (!s.roof) return; int n = Mathf.Max(2, Mathf.RoundToInt(s.foot / (far ? 1.3f : 0.75f)));
                for (int q = 0; q < n; q++) { float u = (q + 0.5f) / n; Runs(s, u, s.len * 0.03f, s.len * 0.78f, 0.3f, (a, b) => { var p = new Vector3[6]; for (int i = 0; i < 6; i++) p[i] = s.At(u + 0.05f / s.foot * (i % 2 == 0 ? 1f : -1f), Mathf.Lerp(a, b, i / 5f), 0.01f); k.Tube(p, f => 0.045f - 0.015f * f, far ? 3 : 6, CampKit.Mul(c.mud, 1.12f), CampKit.Daub); }); }
            }

            void Hides(Sheet s)
            {
                Color[] skins = { c.hide, CampKit.Mul(c.hide, 0.82f), Color.Lerp(c.hide, c.bone, 0.3f), Color.Lerp(c.hide, new Color(0.42f, 0.3f, 0.24f), 0.5f) };
                int np = Mathf.Max(2, Mathf.RoundToInt(s.foot / 0.85f)); var pick = new int[np]; for (int i = 0; i < np; i++) pick[i] = k.rng.Next(4); float eave = s.roof ? s.eave : 0f;
                Skin(s, (u, t) => { float f = Mathf.Repeat(u, 1f) * np; int i = Mathf.Min(np - 1, (int)f); float e = Mathf.Abs(f % 1f - 0.5f) * 2f, v = Mathf.Clamp01(t / s.len); return CampKit.Mul(skins[pick[i]], (0.82f + 0.24f * v) * (1f - 0.22f * Sm(0.8f, 1f, e))); }, CampKit.Hide, 1.1f, 0.03f, 9, -eave, s.len * (s.closed && s.roof ? 0.98f : 1f),
                    (u, t) => -0.06f * Mathf.Abs(Mathf.Sin(u * np * Mathf.PI)) * Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / s.len)));
                if (far) return;
                for (int q = s.closed ? 0 : 1; q < np; q++)
                    for (float t = 0.08f; t < s.len * 0.85f; t += 0.11f)
                    {
                        float u = q / (float)np, du = 0.045f / Mathf.Max(0.1f, s.Run(t)); if (!Open(s.P(u, t)) || Within(d, s.P(u, t), s.piece, 0.04f)) continue;
                        k.Tube(new[] { s.At(u - du, t, 0.045f), s.At(u, t, 0.058f), s.At(u + du, t, 0.045f) }, _ => 0.008f, 3, c.cord, CampKit.Straw);
                    }
            }

            /// <summary>Turf: cut sods in thick courses where it's open country, all gone to moss where it's wooded.</summary>
            void Sods(Sheet s)
            {
                float up = -Mathf.Min(s.eave, 0.08f), len = s.len; Color G(float u, float t) => trim.TurfC(u * 6.28319f, Mathf.Clamp01(t / len));
                if (far) { Skin(s, G, CampKit.Turf, 0.5f, 0.06f, 4, up, len); return; }
                Skin(s, (u, t) => CampKit.Mul(G(u, t), 0.74f), CampKit.Turf, 0.5f, 0.0f, 6, up, len);
                if (!c.boneFrame)
                {
                    float Sw(float u, float t) { var p = s.P(u, t); return Sm(-0.14f, 0.2f, CampKit.N(p.x * 3.2f + no, (p.y + p.z) * 3.2f - no) + 0.3f * CampKit.N(p.x * 7f - no, (p.y - p.z) * 7f)); }
                    int nu = Mathf.Clamp(Mathf.RoundToInt(s.foot / 0.1f), 8, 80), nv = Mathf.Clamp(Mathf.RoundToInt((len - up) / 0.09f), 4, 22); bool closed = s.closed;
                    k.Surface((u, v) => { float t = Mathf.Lerp(up, len, v); return s.At(u, t, 0.07f + 0.085f * Sw(u, t) * Sm(0f, 0.12f, v)); }, nu, nv, (u, v) => { float t = Mathf.Lerp(up, len, v), w = Sw(u, t); return Color.Lerp(CampKit.Mul(G(u, t), (0.85f + 0.15f * v) * (0.76f + 0.36f * w)), new Color(0.32f, 0.43f, 0.2f), 0.2f + 0.35f * w); }, CampKit.Turf, Mathf.Round(s.foot / 0.27f), (len - up) / 0.27f, s.outw);
                    k.Surface((u, v) => s.At(u, up, 0.07f - 0.12f * v), nu, 1, (u, v) => CampKit.Mul(Soil, 1.12f - 0.45f * v), CampKit.Earth, 7f, 0.15f, q => Level(s.outw(q)) - Up * 0.4f);
                    int nf = Mathf.RoundToInt(s.foot / 0.18f); for (int q = 0; q < nf; q++) { float u = (q + k.R(0.2f, 0.8f)) / nf; var p = s.At(u, up, 0.06f); if (!Open(p) || Within(d, p, s.piece, 0f)) continue; trim.Fringe(p, s.N(u, 0f), (s.Side(u, 0f) - Up * 0.5f).normalized, G(u, 0f)); }
                    return;
                }
                int nt = Mathf.Max(1, Mathf.RoundToInt((len - up) / 0.46f)); float dt = (len - up) / nt;
                for (int j = 0; j < nt; j++)
                {
                    float s0 = up + j * dt, run = Mathf.Max(0.2f, s.Run(s0 + 0.3f * dt)); int nb = Mathf.Max(s.closed ? 4 : 1, Mathf.RoundToInt(run / 0.62f)); float off = s.closed ? 0.5f * (j % 2) : 0f;
                    for (int q = 0; q < nb; q++)
                    {
                        float um = (q + 0.5f + off) / nb, hu = 0.51f / nb, sag = k.R(-0.035f, 0.03f), tk = 0.115f * k.R(0.8f, 1.2f), tone = k.R(0.93f, 1.07f), dry = k.R() < 0.16f ? k.R(0.25f, 0.6f) : 0f; int qq = q, jj = j;
                        Runs(s, um, Mathf.Max(up, s0 + sag), Mathf.Min(len, s0 + dt + 0.1f), 0.12f, (a, b) =>
                        {
                            Vector3 P(float u, float v)
                            {
                                float x = 2f * u - 1f, e = Mathf.Pow(Mathf.Abs(x), 11f), t = v < 0.4f ? 0f : (v - 0.4f) / 0.6f, f = v < 0.4f ? Mathf.Sin(v / 0.4f * 1.5708f) : 1f;
                                return s.At(um + x * hu, Mathf.Lerp(a + 0.03f * f + 0.03f * e, b, t), Mathf.Lerp(-0.03f, tk * (1f - 0.55f * e), f) * Mathf.Lerp(1f, 0.38f, t));
                            }
                            k.Surface(P, 8, 7, (u, v) => { var g = CampKit.Mul(Color.Lerp(G(um + (2f * u - 1f) * hu, a + v * dt), new Color(0.52f, 0.47f, 0.3f), dry), tone); return Color.Lerp(CampKit.Mul(Soil, 0.95f + 0.5f * v), g, Sm(0.13f, 0.27f, v + 0.12f * CampKit.N(u * 9f + qq, jj))); }, CampKit.Turf, 1.35f, 1.25f, s.outw);
                            for (int g = 0; g < 6; g++) { float u = (g + k.R(0.1f, 0.9f)) / 6f; var n = s.N(um, (a + b) * 0.5f); trim.Fringe(P(u, k.R(0.26f, 0.38f)) - n * 0.02f, n, (n * 0.45f + s.Side(um, a) * 0.8f - Up).normalized, CampKit.Mul(G(um, a), tone)); }
                        });
                    }
                }
            }

            void Walling(Sheet s)
            {
                float hh = s.len, zf = z[s.piece]; Color Shade(Color cc, float t) { float v = t / hh; return CampKit.Mul(cc, (zf < 0.05f ? 0.72f + 0.34f * Mathf.SmoothStep(0f, 1f, v * 1.6f) : 0.95f) * (1f - 0.3f * Sm(0.75f, 1f, v))); }
                int nv = Mathf.Clamp(Mathf.RoundToInt(hh / 0.16f), 2, 9);
                switch (c.wall)
                {
                    case HutWall.Daub:
                        Skin(s, (u, t) => Shade(zf > 0.05f ? c.mud : Color.Lerp(c.mud, CampKit.Mul(c.earth, 0.95f), 1f - Sm(0f, 0.22f, t + 0.15f * CampKit.N(u * s.foot * 2f, no))), t), CampKit.Daub, 0.9f, 0f, nv, 0f, hh);
                        if (far || hh < 0.45f) break;
                        int nd = s.roof || !s.closed ? 0 : Mathf.RoundToInt(s.foot / 0.21f);
                        for (int q = 0; q < nd; q++)
                        {   // painted bands: slanting strokes above a row of dots
                            float u = (q + 0.5f) / nd; if (!Free(s, u, hh * 0.84f)) continue; var n = s.N(u, hh * 0.84f); var sd = Vector3.Cross(Up, n);
                            k.Dab(s.P(u, hh * 0.84f), n, (Up + sd * (q % 2 == 0 ? 0.9f : -0.9f)).normalized, 0.075f, 0.017f, c.paint); if (q % 2 == 0 && Free(s, u, hh * 0.72f)) k.Dab(s.P(u, hh * 0.72f), n, Up, 0.021f, 0.021f, c.paint2);
                        }
                        break;
                    case HutWall.Wattle:
                        Skin(s, (u, t) => Shade(c.pole, t), CampKit.Wicker, 0.8f, 0f, nv, 0f, hh); if (far) break;
                        int ns = Mathf.Max(2, Mathf.RoundToInt(s.foot / 0.42f));
                        for (int q = 0; q < ns; q++) { float u = (q + (s.closed ? 0.5f : 0.25f)) / ns; Runs(s, u, 0f, hh, 0.12f, (a, b) => k.Stick(s.At(u, a, 0.03f), s.At(u, b, 0.03f) + (b >= hh && s.closed ? Up * 0.03f : Vector3.zero), k.R(0.024f, 0.036f), c.pole, false, 0.02f, 0.3f)); }
                        break;
                    case HutWall.Stone:
                        Skin(s, (u, t) => Color.Lerp(new Color(0.33f, 0.235f, 0.165f), CampKit.Mul(c.turf, 0.7f), 0.7f * Sm(0.02f, 0.2f, CampKit.N(u * s.foot * 2.4f + no, t * 5f))), CampKit.Earth, 0.8f, 0.05f, Mathf.Min(nv, 4), 0f, hh);
                        float y = 0f; var laid = new List<Vector4>();
                        while (y < hh - 0.05f)
                        {
                            float r = Mathf.Lerp(0.27f, 0.13f, (zf + y) / 1.6f) * k.R(0.88f, 1.1f), at = k.R(0f, 0.2f), per = s.Run(y); if (y + r * 1.4f > hh) r = hh - y + 0.02f;
                            while (at < per - (s.closed ? 0f : 0.05f))
                            {
                                float L = far ? 0.55f : Mathf.Clamp(r * (k.R() < 0.3f ? k.R(1.9f, 2.7f) : k.R(0.75f, 1.6f)), 0.15f, 0.62f), u = (at + L * 0.5f) / per, hv = r * k.R(0.9f, 1.2f); at += L * 0.9f; if (u > 1f && !s.closed || !Free(s, u, y + r * 0.5f)) continue; var n = s.Side(u, y); k.cull = n; if (L < r) hv = L * k.R(0.85f, 1.1f); laid.Add(new Vector4(u * per, y + r * 0.5f, L * 0.5f, hv * 0.55f));
                                k.Blob(s.P(u, y + r * 0.5f) + n * k.R(-0.01f, 0.03f), new Vector3(0.1f + 0.2f * r, L * 0.55f, hv * 0.6f), Mathf.Atan2(n.y, n.x), Color.Lerp(CampKit.Mul(c.stone, k.R(0.66f, 0.94f)), c.earth, k.R(0.05f, 0.5f)), CampKit.Stone, 0.3f, far || L < 0.2f);
                            }
                            y += r * 0.95f; k.cull = null;
                        }
                        Chinks(s, laid, hh);
                        break;
                    case HutWall.Hide: Hides(s); break;
                    case HutWall.Reed:
                        Skin(s, (u, t) => Shade(CampKit.Mul(c.reed, far ? 0.95f : 0.7f), t), CampKit.Straw, 0.5f, 0f, nv, 0f, hh); if (far) break;
                        Upright(s, 0.17f, (u, a, b) => Lay(s, u, a, b, 3, 0f, t => 0.02f + 0.025f * t, t => 0.09f + 0.02f * t, k.Vary(CampKit.Mul(c.reed, 0.8f), 0.12f), k.Vary(c.reed, 0.14f), CampKit.Straw, 0.5f, 0.03f, 0.02f, false, 0.4f));
                        if (s.top > 0.3f) foreach (float t in new[] { 0.3f, 0.72f }) Cord(s, hh * t, 0.085f, 0.017f);
                        break;
                    case HutWall.Bark:
                        Skin(s, (u, t) => Shade(CampKit.Mul(c.bark, far ? 0.95f : 0.6f), t), CampKit.Pole, 0.9f, 0f, nv, 0f, hh); if (far) break;
                        Upright(s, 0.3f, (u, a, b) => Lay(s, u, a, b, 3, 0f, t => 0.02f + 0.03f * t, _ => 0.18f, k.Vary(CampKit.Mul(c.bark, 0.8f), 0.15f), k.Vary(c.bark, 0.15f), CampKit.Pole, 0.16f, 0.03f, 0.05f, false, 0.5f));
                        break;
                }
            }
            /// <summary>Small stones where the courses left a wall bare: round a door, under a window, at the corners.</summary>
            void Chinks(Sheet s, List<Vector4> laid, float hh)
            {
                float gap = far ? 0.12f : 0.075f;
                for (float t = 0.05f; t < hh - 0.03f; t += gap)
                {
                    float per = s.Run(t); int n = Mathf.Max(1, Mathf.RoundToInt(per / gap));
                    for (int q = 0; q < n; q++)
                    {
                        float at = (q + k.R(0.3f, 0.7f)) / n * per; bool bare = true;
                        foreach (var l in laid) { float dx = Mathf.Abs(at - l.x), dy = (t - l.y) / l.w; if (s.closed) dx = Mathf.Min(dx, per - dx); dx /= l.z; if (dx * dx + dy * dy < 1.05f) { bare = false; break; } }
                        if (!bare) continue; float u = at / per; var p = s.P(u, t); if (!Clear(p, 0.075f) || Within(d, p, s.piece, 0.03f)) continue;
                        float a = k.R(0.07f, 0.115f) * (far ? 1.5f : 1f), b = a * k.R(0.7f, 0.95f); var o = s.Side(u, t); k.cull = o; laid.Add(new Vector4(at, t, a, b));
                        k.Blob(p + o * k.R(-0.01f, 0.02f), new Vector3(0.1f, a, b), Mathf.Atan2(o.y, o.x), Color.Lerp(CampKit.Mul(c.stone, k.R(0.62f, 0.9f)), c.earth, k.R(0.1f, 0.5f)), CampKit.Stone, 0.28f, true); k.cull = null;
                    }
                }
            }
            /// <summary>Clear of every opening itself, by m (a door's is arched, and Open keeps well off it).</summary>
            bool Clear(Vector3 p, float m)
            {
                for (int i = 0; i < holes.Count; i++)
                {
                    var h = holes[i]; var q = h.to.MultiplyPoint3x4(p); if (q.x <= 0.2f || q.x >= h.x1 || q.z < -0.3f) continue; bool door = i < doors.Count; if (!door && q.z < -0.13f) continue; float w = door ? h.w - 0.13f + m : h.w + 0.07f, hd = door ? h.hd - 0.15f + m : h.hd + 0.07f;
                    if (door) { float up = Mathf.Clamp01((q.z - hd * 0.45f) / (hd * 0.55f)); w = (w + 0.05f) * Mathf.Sqrt(Mathf.Max(0f, 1f - up * up)); hd += 0.04f; }
                    if (Mathf.Abs(q.y) < w && q.z < hd) return false;
                }
                return true;
            }
            bool Free(Sheet s, float u, float t) { var p = s.P(u, t); return Open(p) && !Within(d, p, s.piece, 0.09f); }
            /// <summary>Things standing side by side up a wall, each as tall as the wall is there (a gable's get shorter to its ends).</summary>
            void Upright(Sheet s, float wide, Action<float, float, float> lay)
            {
                bool gable = !s.closed && s.top < s.foot * 0.5f; int n = Mathf.Max(2, Mathf.RoundToInt(s.foot / wide));
                if (!gable) { for (int q = 0; q < n; q++) { float u = (q + 0.5f + k.R(-0.2f, 0.2f)) / n; Runs(s, u, 0.01f, s.len, 0.1f, (a, b) => lay(u, a, b)); } return; }
                for (float t = 0f; t < s.len - 0.08f; t += 0.38f) { int m = Mathf.Max(1, Mathf.RoundToInt(s.Run(t) / wide)); for (int q = 0; q < m; q++) { float u = (q + 0.5f) / m; Runs(s, u, t, Mathf.Min(s.len, t + 0.46f), 0.08f, (a, b) => lay(u, a, b)); } }
            }

            /// <summary>The tribe's colour, where one was chosen: a dyed band round each roof, and round the top of a wall with none.</summary>
            void Dye(Sheet s)
            {
                if (!(c.dyed is Color dy)) return; bool flat = d.pieces[s.piece].Flat; if (flat && d.Holds(s.piece) || !flat && !s.roof) return;
                float s0 = flat ? s.len - 0.24f : s.len * 0.6f, up = s.roof ? c.roof == HutRoof.Clay || c.roof == HutRoof.Hide ? 0.05f : c.roof == HutRoof.Leaf ? 0.2f : 0.15f : c.wall == HutWall.Stone ? 0.17f : 0.09f; if (s0 < 0.05f) return;
                k.Surface((i, v) => { float u = s.Cm(i); return s.At(u, s0 + 0.17f * v, up + 0.03f * Mathf.Sin(v * 3.14159f)); }, s.cols.Length - 1, far ? 1 : 3, (i, v) => { float u = s.Cm(i); return CampKit.Mul(dy, (0.62f + 0.16f * CampKit.N(u * 23f, no)) * ((int)(u * s.foot * 3f) % 2 == 0 ? 1f : 0.72f)); }, CampKit.Wicker, Mathf.Round(s.foot), 0.3f, s.outw, true, s.Cm);
            }

            // ------------------------------------------------------------ tops and feet
            /// <summary>A flat top: poles laid side by side; or mud with a low rim round it, or sods, for those who build so.</summary>
            void Deck(int i)
            {
                var p = d.pieces[i]; var W = Placer(i); Outline(p, out var pts, out var cum); var fr = Fr(cum); float g = 1f - p.taper; int n = pts.Length - 1; var s = new Sheet { cols = fr };
                bool mud = p.kind != PieceKind.Posts && (c.roof == HutRoof.Clay || c.wall == HutWall.Daub), turf = p.kind != PieceKind.Posts && c.roof == HutRoof.Turf; float rise = mud || turf ? 0.03f : -0.02f;
                float da = p.w * 0.5f * g, db = p.d * 0.5f * g; float Half(float y) { if (p.Oval) return da * Mathf.Sqrt(Mathf.Max(0f, 1f - y * y / (db * db))); float r = Mathf.Min(p.Rc * g, Mathf.Min(da, db)), e = Mathf.Abs(y) - (db - r); return e <= 0f ? da : da - r + Mathf.Sqrt(Mathf.Max(0f, r * r - e * e)); }
                float Row(float v) => -db * Mathf.Cos(v * 3.14159f); float Lie(float x, float y) => (turf ? 0.05f : 0.02f) * (mud || turf ? 1f : 0f) * CampKit.N(x * 2.6f + no, y * 2.6f);
                k.Surface((u, v) => { float y = Row(Mathf.Clamp01(v)), x = (u * 2f - 1f) * Half(y); return W(x, y, p.h + rise + Lie(x, y)); }, far ? 6 : 14, far ? 6 : 16, (u, v) => { float oy = Row(v); var o = new Vector2((u * 2f - 1f) * Half(oy), oy); return turf ? CampKit.Mul(trim.TurfC(o.x * 1.3f + 4f, 0.45f + 0.35f * CampKit.N(o.x * 1.7f, o.y * 1.7f + no)), 0.95f + 0.25f * CampKit.N(o.x * 3.1f + no, o.y * 3.1f)) : mud ? CampKit.Mul(c.mud, 1.02f + 0.2f * CampKit.N(o.x * 2f, o.y * 2f + no)) : CampKit.Mul(c.pole, far ? 0.95f : 0.5f); }, turf ? CampKit.Turf : mud ? CampKit.Daub : CampKit.Pole, p.w * 1.1f, p.d * 1.1f, _ => Up);
                if (turf && !far) Grown(i, W, Half, db, p.h + rise);
                Vector3[] Rim(float k1, float zz) { var q = new Vector3[pts.Length]; for (int j = 0; j < q.Length; j++) { var o = pts[j] * (g * k1); q[j] = W(o.x, o.y, zz); } return q; }
                if (mud || turf) { if (turf && !far) Kerb(pts, cum, g, W, p.h); else k.Tube(Rim(0.985f, p.h + 0.02f), _ => turf ? 0.09f : 0.075f, far ? 4 : 8, turf ? CampKit.Mul(c.turf, 0.8f) : CampKit.Mul(c.mud, 1.04f), turf ? CampKit.Turf : CampKit.Daub, null, 0.7f, 0.1f); if (mud && c.roof != HutRoof.Clay && !far) Vigas(i); return; }
                // poles
                float A = p.w * 0.5f * g, B = p.d * 0.5f * g, step = 0.125f, over = p.kind == PieceKind.Posts ? 0.07f : 0.05f; k.Tube(Rim(1f, p.h - 0.07f), _ => 0.045f, far ? 4 : 6, c.pole, CampKit.Pole, null, 0.9f, 0.1f); if (far) return;
                for (float x = -A + step * 0.4f; x < A; x += step)
                {
                    float y = B; if (p.Oval) y = B * Mathf.Sqrt(Mathf.Max(0f, 1f - x * x / (A * A))); else { float r = Mathf.Min(p.Rc * g, Mathf.Min(A, B)), e = Mathf.Abs(x) - (A - r); if (e > 0f) y = B - r + Mathf.Sqrt(Mathf.Max(0f, r * r - e * e)); }
                    if (y < 0.08f) continue; float a = -y - over - k.R(0f, 0.05f), b = y + over + k.R(0f, 0.05f);
                    k.Stick(W(x, a, p.h - 0.005f), W(x + k.R(-0.015f, 0.015f), b, p.h - 0.005f), step * 0.5f, c.pole, false, 0.004f, 0f);
                }
            }
            /// <summary>Grass and a few flowers on a sod top.</summary>
            void Grown(int i, Func<float, float, float, Vector3> W, Func<float, float> half, float db, float h)
            {
                var p = d.pieces[i]; int n = Mathf.RoundToInt(p.w * p.d * 16f);
                for (int q = 0; q < n; q++)
                {
                    float y = k.R(-0.94f, 0.94f) * db, x = k.R(-0.94f, 0.94f) * half(y); var at = W(x, y, h - 0.01f); if (Within(d, at + Up * 0.05f, i, 0f)) continue; bool bloom = k.R() < 0.07f; var cc = trim.TurfC(x + 4f, 0.6f);
                    for (int b = 0; b < 4; b++) { var t = new Vector3(k.R(-0.6f, 0.6f), k.R(-0.6f, 0.6f), 1f); float L = k.R(0.06f, 0.14f); var a = at + new Vector3(t.x, t.y, 0f) * 0.03f; k.Stem(a, a + t * (L * 0.55f), a + t * L + new Vector3(t.x, t.y, 0f) * 0.03f, 0.011f, k.Vary(CampKit.Mul(cc, 1.08f), 0.2f)); }
                    if (bloom) k.Blob(at + Up * 0.1f, new Vector3(0.022f, 0.022f, 0.016f), q, k.R() < 0.5f ? new Color(0.95f, 0.86f, 0.5f) : new Color(0.93f, 0.9f, 0.88f), CampKit.Plain, 0f, true);
                }
            }
            /// <summary>Sods laid along a flat top's edge, hanging over it a little.</summary>
            void Kerb(Vector2[] pts, float[] cum, float g, Func<float, float, float, Vector3> W, float h)
            {
                float per = cum[cum.Length - 1] * g; int n = Mathf.Max(6, Mathf.RoundToInt(per / 0.24f));
                for (int q = 0; q < n; q++)
                {
                    float u = (q + k.R(-0.12f, 0.12f)) / n; var o = Round(pts, cum, u) * g; var e = Round(pts, cum, u + 0.01f) - Round(pts, cum, u - 0.01f); var at = W(o.x * 0.985f, o.y * 0.985f, h + k.R(-0.005f, 0.02f)); var tg = W(e.x, e.y, 0f) - W(0f, 0f, 0f); 
                    k.Blob(at, new Vector3(0.1f, per / n * 0.6f, 0.062f), Mathf.Atan2(tg.y, tg.x) - 1.5708f, k.Vary(CampKit.Mul(trim.TurfC(u * 9f, 0.4f), 0.86f), 0.14f), CampKit.Turf, 0.2f, true);
                    var ou = new Vector3(tg.y, -tg.x, 0f).normalized; for (int b = 0; b < 5; b++) { var a = at + tg.normalized * k.R(-0.12f, 0.12f) + ou * 0.075f; float L = k.R(0.07f, 0.13f); k.Stem(a, a + ou * 0.03f - Up * (L * 0.4f), a + ou * 0.035f - Up * L, 0.012f, k.Vary(CampKit.Mul(trim.TurfC(u * 9f, 0.5f), 0.95f), 0.2f)); }
                }
            }
            /// <summary>The beams of a mud roof, their ends standing out of the wall.</summary>
            void Vigas(int i)
            {
                var p = d.pieces[i]; if (p.h < 0.5f || d.Holds(i)) return; var W = Placer(i); float g = p.Girth(0.86f), B = p.d * 0.5f * g; int n = Mathf.Max(2, Mathf.RoundToInt(p.w / 0.45f));
                for (int q = 0; q < n; q++) { float x = ((q + 0.5f) / n - 0.5f) * p.w * 0.85f * g, y = p.Oval ? B * Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow(x / (p.w * 0.5f * g), 2f))) : B; foreach (float s in new[] { -1f, 1f }) { var a = W(x, s * (y - 0.1f), p.h * 0.87f); var b = W(x, s * (y + 0.16f), p.h * 0.87f); if (Within(d, b, i, 0f) || !Open(b)) continue; k.Stick(a, b, 0.042f, c.pole, false, 0f, 0f); } }
            }

            /// <summary>Posts all round, a beam on them, braces between.</summary>
            void Stilts(int i)
            {
                var p = d.pieces[i]; var W = Placer(i); Outline(p, out var pts, out var cum); int n = Mathf.Clamp(Mathf.RoundToInt(cum[cum.Length - 1] / 0.95f), 4, 12); bool ground = z[i] < 0.01f; var at = new List<Vector2>();
                if (p.Oval || p.corner > 0.6f) for (int q = 0; q < n; q++) at.Add(Round(pts, cum, (q + 0.5f) / n) * 0.94f);
                else
                {
                    float A = p.w * 0.5f - 0.06f, B = p.d * 0.5f - 0.06f; int nx = Mathf.Max(1, Mathf.RoundToInt(p.w / 1.1f)), ny = Mathf.Max(1, Mathf.RoundToInt(p.d / 1.1f));
                    for (int q = 0; q < nx; q++) at.Add(new Vector2(Mathf.Lerp(-A, A, q / (float)nx), -B)); for (int q = 0; q < ny; q++) at.Add(new Vector2(A, Mathf.Lerp(-B, B, q / (float)ny))); for (int q = 0; q < nx; q++) at.Add(new Vector2(Mathf.Lerp(A, -A, q / (float)nx), B)); for (int q = 0; q < ny; q++) at.Add(new Vector2(-A, Mathf.Lerp(B, -B, q / (float)ny)));
                }
                for (int q = 0; q < at.Count; q++)
                {
                    var a = at[q]; var b = at[(q + 1) % at.Count]; float g = 1f - p.taper; var foot = W(a.x, a.y, ground ? -0.15f : 0f); var top = W(a.x * g, a.y * g, p.h - 0.05f); k.Stick(foot, top, 0.062f, c.pole, far, 0.012f, 0.5f); if (ground) k.Foot(new Vector3(foot.x, foot.y, 0f), new Vector3(foot.x, foot.y, 0f), 0.09f);
                    if (far) continue; k.Lash(Vector3.Lerp(foot, top, 0.95f), top - foot, 0.066f, c.cord, 0.09f, 4f, 0.011f);
                    if (p.h > 0.55f && q % 2 == 0) { var e = Vector2.Lerp(a, b, Mathf.Min(0.5f, 0.42f / Mathf.Max(0.1f, (b - a).magnitude))) * g; var m = W(a.x, a.y, p.h * 0.56f); var t = W(e.x, e.y, p.h - 0.08f); if (Open(m) && Open(t)) k.Stick(m, t, 0.034f, c.pole, false, 0.01f, 0f); }
                    if (ground && q % 2 == 1) k.Blob(new Vector3(foot.x + 0.08f, foot.y, 0.02f), new Vector3(0.1f, 0.12f, 0.07f), q, c.stone, CampKit.Stone, 0.25f, true);
                }
            }

            /// <summary>What finishes a roof: the people's own crown on a point, a pole along a ridge; a lean-to's front posts.</summary>
            void Peak(int i)
            {
                var p = d.pieces[i]; var W = Placer(i); float A = p.w * 0.5f, B = p.d * 0.5f;
                if (p.kind == PieceKind.Wedge)
                {
                    if (!Bare(i)) return; foreach (float s in new[] { -1f, 1f }) { var a = W(-A - 0.02f, s * (B - 0.06f), 0f); k.Stick(a - Up * 0.1f, a + Up * (p.h + 0.12f), 0.05f, c.pole, far, 0.02f, 0.5f); if (!far) k.Lash(a + Up * (p.h - 0.06f), Up, 0.056f, c.cord, 0.1f, 5f, 0.011f); }
                    k.Stick(W(-A, -B - 0.2f, p.h - 0.04f), W(-A, B + 0.2f, p.h - 0.04f), 0.05f, c.pole, far, 0.015f, 0.3f); if (far) return;
                    k.Surface((u, v) => { float a = u * 6.28319f, r = v * (1f + 0.15f * Mathf.Sin(a * 3f + no)); var o = W(-A * 0.3f + Mathf.Cos(a) * A * 0.45f * r, Mathf.Sin(a) * B * 0.7f * r, 0f); o.z = 0.1f * (1f - v * v) + 0.01f; return o; }, 18, 4, (u, v) => CampKit.Mul(c.straw, 0.9f - 0.25f * v), CampKit.Straw, 4f, 0.8f, _ => Up);        // (a bed under it)
                    return;
                }
                if (p.Ridge)
                {
                    float o = Mathf.Max(0.05f, p.eave * 0.8f) + 0.12f; k.Stick(W(-A - o, 0f, p.h + 0.05f), W(A + o, 0f, p.h + 0.05f), 0.045f, c.pole, far, 0.012f, 0.5f); if (far || c.roof == HutRoof.Clay) return;
                    if (roofL == CampKit.Straw || roofL == CampKit.Leaf)
                    {   // the ridge capped with bundles bent over it
                        int n = Mathf.RoundToInt(p.w / 0.15f); for (int q = 0; q < n; q++) { float x = Mathf.Lerp(-A - o + 0.12f, A + o - 0.12f, (q + 0.5f) / n); var cc = k.Vary(roofC, 0.16f); foreach (float s in new[] { -1f, 1f }) { var a = W(x, 0f, p.h + 0.13f); float r = Mathf.Min(0.4f, B * 0.45f) / B; var b = W(x, s * B * r * 0.5f, p.Prof(r * 0.5f) * p.h + 0.11f); var e = W(x + k.R(-0.03f, 0.03f), s * B * r, p.Prof(r) * p.h + 0.09f); var nn = Turned(p, 0f, s * p.h, B).normalized; k.Strip(new[] { a, b, e }, new[] { 0.08f, 0.09f, 0.1f }, new[] { Up, nn, nn }, CampKit.Mul(cc, 1.05f), CampKit.Mul(cc, 0.95f), roofL, 0.4f, k.R(0.02f, 0.08f), k.R(0.02f, 0.08f), false, false, 0.36f); } }
                    }
                    foreach (float s in new[] { -1f, 1f }) if (c.boneFrame || c.shape.crown == HutCrown.Poles || c.shape.crown == HutCrown.Spire)
                        foreach (float y in new[] { -1f, 1f }) { var a = W(s * (A + o - 0.12f), y * B * 0.28f, p.Prof(0.28f) * p.h + 0.04f); var b = W(s * (A + o - 0.1f), -y * 0.2f, p.h + 0.36f); if (c.boneFrame) k.Horn(a, Vector3.Lerp(a, b, 0.4f), Vector3.Lerp(a, b, 0.8f), b, 0.04f, c.bone); else k.Stick(a, b, 0.03f, c.pole, false, 0.02f, 0f); }
                    return;
                }
                if (Mathf.Min(p.w, p.d) >= 0.95f) trim.CrownAt(W(0f, 0f, p.h));
            }

            /// <summary>Earth heaped round its foot and grown over, a few stones and tufts: nothing just stands on the ground.</summary>
            void Footing(int i)
            {
                var p = d.pieces[i]; if (p.kind == PieceKind.Posts) return; float lx = Mathf.Max(0f, (p.w - p.d) * 0.5f), ly = Mathf.Max(0f, (p.d - p.w) * 0.5f); var a0 = p.Off(lx, ly); var b0 = p.Off(-lx, -ly); k.Foot(new Vector3(a0.x, a0.y, 0f), new Vector3(b0.x, b0.y, 0f), Mathf.Min(p.w, p.d) * 0.5f + 0.08f);
                Outline(p, out var pts, out var cum); var s = new Sheet { cols = Fr(cum) }; var W = Placer(i); float per = cum[cum.Length - 1]; bool bare = Bare(i);
                Vector3 Ft(float u, out Vector3 o) { var q = Round(pts, cum, u); var e = Round(pts, cum, u + 0.01f) - Round(pts, cum, u - 0.01f); o = Turned(p, e.y, -e.x, 0f).normalized; return W(q.x, q.y, 0f); }
                bool Gap(Vector3 q, float u) => !Open(new Vector3(q.x, q.y, 0.1f)) || bare && Round(pts, cum, u).x < -p.w * 0.5f + 0.1f;
                if (c.roof != HutRoof.Hide)
                {
                    float top = c.wall == HutWall.Stone ? 0.16f : 0.11f; k.edge = (u, v) => (1f - v) * 0.4f;
                    k.Surface((ui, v) => { float u = s.Cm(ui); var f = Ft(u, out var o); float g = Gap(f + o * 0.05f, u) ? 0f : 1f; var q = f + o * Mathf.Lerp(-0.05f, 0.26f * (1f + 0.7f * CampKit.N(f.x * 1.5f - no, f.y * 1.5f)), v); q.z = (top * (1f + 0.8f * CampKit.N(f.x * 2f, f.y * 2f + no)) * (1f - Sm(0f, 1f, v)) + 0.012f) * g - 0.03f * (1f - g); return q; }, s.cols.Length - 1, far ? 2 : 4,
                        (ui, v) => { float g = CampKit.N(s.Cm(ui) * per * 1.6f + no, v * 1.6f); return Color.Lerp(CampKit.Mul(c.earth, 0.72f + 0.3f * v), CampKit.Mul(c.turf, 0.85f), 0.8f * Sm(-0.02f, 0.18f, g) * (1f - Sm(0.35f, 0.85f, v))); }, CampKit.Earth, 9f, 0.4f, _ => Up, false, s.Cm);
                    k.edge = null;
                }
                if (far) return;
                int ns = Mathf.RoundToInt(per / 0.5f);
                for (int q = 0; q < ns; q++)
                {
                    float u = (q + k.R(0.1f, 0.9f)) / ns, r = k.R() < 0.25f ? k.R(0.13f, 0.18f) : k.R(0.05f, 0.11f); var f = Ft(u, out var o) + Vector3.zero; f += o * k.R(0.08f, 0.17f); if (Gap(f, u) || Within(d, f + Up * 0.05f, i, 0f)) continue; f.z = 0.045f;
                    k.Blob(f, new Vector3(r, r * 1.3f, r * 0.75f), Mathf.Atan2(o.y, o.x), Color.Lerp(c.stone, c.earth, k.R(0f, 0.4f)), CampKit.Stone, 0.25f, r < 0.08f);
                }
                for (int q = 0; q < ns * 2; q++)
                {
                    float u = k.R(); var f = Ft(u, out var o); f += o * k.R(0.14f, 0.34f); if (Gap(f, u) || Within(d, f + Up * 0.05f, i, 0f)) continue; f.z = 0f; float L = k.R(0.09f, 0.22f); var cc = k.Vary(Color.Lerp(c.turf, c.straw, k.R() * 0.7f), 0.15f);
                    for (int j = 0; j < 3; j++) { var t = (Up + o * k.R(0f, 0.6f) + new Vector3(-o.y, o.x, 0f) * k.R(-0.6f, 0.6f)).normalized; k.Stem(f, f + t * L * 0.5f, f + t * L + o * 0.03f, 0.011f, cc); }
                }
            }
        }
    }
}
