using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Trees
{
    /// <summary>Builds a vertex-coloured mesh (for Evolution/VertexLit: colour in rgb, alpha = glow, so 0) from grown trees:
    /// tapered bark tubes on the pipe-model radii, leaf clusters shaped by the leaf genes and facing mostly up,
    /// fruit (with dandelion fluff when F is spiky), thorns, and aerial roots that hang, prop or wrap a neighbour's
    /// trunk. Strangled trees stand bare and grey. Looks follow the reference viewer (evolved_trees.html).</summary>
    public sealed class TreeMesher
    {
        public bool bare;          // wood only
        public bool roots = true;
        public bool thorns = true;
        /// <summary>2: full (the viewer). 1: near on the planet (simpler blades and tubes, no thorns or fluff).
        /// 0: far (main wood only, one leaf card per cluster, no fruit or roots).</summary>
        public int detail = 2;

        readonly List<Vector3> v = new List<Vector3>();
        readonly List<Vector3> nrm = new List<Vector3>();
        readonly List<Color> col = new List<Color>();
        readonly List<int> tri = new List<int>();

        static readonly Vector3[] Ico = IcoVerts();
        static readonly int[] IcoTris =
        {
            0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
            3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1,
        };

        public void Clear() { v.Clear(); nrm.Clear(); col.Clear(); tri.Clear(); }

        /// <summary>Adds one tree planted at (x, z).</summary>
        public void AddTree(TreePlant p, float x, float z, bool dead) => AddBody(p.genome, p.body, x, z, dead);

        /// <summary>Adds a grown body (in metres) planted at (x, z).</summary>
        public void AddBody(TreeGenome g, TreeBody b, float x, float z, bool dead)
        {
            var off = new Vector3(x, 0, z);
            var woodAbove = new bool[b.count];
            for (int i = 1; i < b.count; i++) if (b.type[i] == Cell.T || b.type[i] == Cell.B) woodAbove[b.parent[i]] = true;
            for (int i = 0; i < b.count; i++)
            {
                Vector3 s = P(b.start[i]) + off, e = P(b.end[i]) + off;
                var t = b.type[i];
                var tr = g[t];
                if (t == Cell.T || t == Cell.B)
                {
                    float r1 = (float)b.radius[i];
                    if (detail == 0 && r1 < 0.03f) continue;                  // far: twigs vanish
                    float r0 = b.parent[i] >= 0 ? (float)b.radius[b.parent[i]] : r1 * 1.35f;
                    var c = Bark(tr, dead);
                    int sides = detail == 0 ? (r1 > 0.12f ? 5 : 3) : detail == 1 ? (r1 > 0.12f ? 6 : r1 > 0.04f ? 4 : 3) : (r1 > 0.12f ? 9 : r1 > 0.04f ? 6 : 4);
                    Tube(s, e, r0, r1, sides, c, c, !woodAbove[i] || detail == 0);
                    // a knuckle where wood carries on, so a zigzagging trunk has no gaps at its joints
                    if (woodAbove[i] && detail > 0 && r1 > 0.04f) Knuckle(e, r1, sides, c);
                    if (thorns && detail == 2 && tr.spikiness > 0.3) Thorns(s, e, r1, (float)tr.spikiness);
                }
                else if (!bare && !dead)
                {
                    if (detail == 0)
                    {
                        if (t == Cell.L) LeafCard(g, b, i, e);
                        continue;
                    }
                    Tube(s, e, 0.012f, 0.008f, 3, Hsl(90, 30, 40), Hsl(90, 30, 40));
                    if (t == Cell.L) Leaves(g, b, i, s, e);
                    else Fruit(g, e);
                }
            }
            if (roots && detail > 0)
                foreach (var rt in b.roots)
                {
                    Vector3 s = P(rt.start) + off;
                    Hang(s, P(TreeExport.HangEnd(rt, rt.start)) + off, (float)rt.radius, dead ? DeadRoot : FreeRoot, rt.cell);
                }
        }

        /// <summary>Adds a whole stand: trees at their planting spots, strangled ones bare, grappling roots wrapping
        /// their victims' trunks.</summary>
        public void AddStand(TreePlant[] plants, StandResult r)
        {
            var grappled = new Dictionary<long, Grapple>();
            foreach (var gr in r.grapples) grappled[((long)gr.from << 32) | (uint)gr.root] = gr;
            bool keep = roots;
            roots = false;
            for (int i = 0; i < plants.Length; i++) AddTree(plants[i], (float)r.x[i], (float)r.z[i], r.dead[i]);
            roots = keep;
            if (!roots) return;
            for (int i = 0; i < plants.Length; i++)
            {
                var rs = plants[i].body.roots;
                for (int k = 0; k < rs.Count; k++)
                {
                    var rt = rs[k];
                    var s3 = new V3(rt.start.x + r.x[i], rt.start.y, rt.start.z + r.z[i]);
                    if (grappled.TryGetValue(((long)i << 32) | (uint)k, out var gr))
                    {
                        var to = gr.to;
                        var target = TreeExport.GrappleTarget(rt, s3, r.x[to], r.z[to]);
                        var c = r.dead[i] ? DeadRoot : r.dead[to] ? KillRoot : GripRoot;
                        Wrap(P(s3), P(target), (float)rt.radius, (float)plants[to].body.BaseRadius, c, k);
                    }
                    else Hang(P(s3), P(TreeExport.HangEnd(rt, s3)), (float)rt.radius, r.dead[i] ? DeadRoot : FreeRoot, k);
                }
            }
        }

        public Mesh ToMesh(Mesh m = null)
        {
            if (m == null) m = new Mesh { name = "Evolved trees" };
            m.Clear();
            m.indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            m.SetVertices(v); m.SetNormals(nrm); m.SetColors(col); m.SetTriangles(tri, 0);
            m.RecalculateBounds();
            return m;
        }

        // ---- colours (sRGB, as the shader expects; alpha 0 = no glow)

        static readonly Color FreeRoot = Hsl(32, 38, 50), GripRoot = Hsl(8, 72, 50), KillRoot = Hsl(6, 55, 36), DeadRoot = Hsl(30, 6, 46);

        static Color Bark(CellTraits t, bool dead)
        {
            if (dead) return Hsl(28, 7, 22);
            float dis = (float)t.discolour;
            return Hsl((28 + dis * 250) % 360, 28 + dis * 35, 34 + (1 - (float)t.woodiness) * 8);
        }

        public static Color Hsl(float h, float s, float l)
        {
            s /= 100f; l /= 100f; h = ((h % 360) + 360) % 360;
            float c = (1 - Mathf.Abs(2 * l - 1)) * s, x = c * (1 - Mathf.Abs((h / 60f) % 2 - 1)), m = l - c / 2;
            float r, g, b;
            if (h < 60) { r = c; g = x; b = 0; }
            else if (h < 120) { r = x; g = c; b = 0; }
            else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; }
            else if (h < 300) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }
            return new Color(r + m, g + m, b + m, 0);
        }

        static Vector3 P(V3 p) => new Vector3((float)p.x, (float)p.y, (float)p.z);

        // ---- parts

        void Tube(Vector3 a, Vector3 b, float r0, float r1, int sides, Color c0, Color c1, bool cap = true)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 1e-5f) return;
            d /= len;
            // one reference axis for every near-vertical segment, so stacked trunk segments line up instead of twisting
            Vector3 u = Vector3.Cross(d, Mathf.Abs(d.z) < 0.95f ? Vector3.forward : Vector3.right).normalized, w = Vector3.Cross(d, u);
            int baseV = v.Count;
            for (int k = 0; k < sides; k++)
            {
                float ang = k * Mathf.PI * 2 / sides;
                Vector3 n = u * Mathf.Cos(ang) + w * Mathf.Sin(ang);
                v.Add(a + n * r0); nrm.Add(n); col.Add(c0);
                v.Add(b + n * r1); nrm.Add(n); col.Add(c1);
            }
            for (int k = 0; k < sides; k++)
            {
                int i0 = baseV + k * 2, i1 = baseV + ((k + 1) % sides) * 2;
                // clockwise seen from outside (Unity's front face)
                tri.Add(i0); tri.Add(i1 + 1); tri.Add(i0 + 1);
                tri.Add(i0); tri.Add(i1); tri.Add(i1 + 1);
            }
            // a cap hides the open end of a tip; where wood carries on above, a cap would show as a ring
            if (!cap) return;
            int cv = v.Count;
            v.Add(b); nrm.Add(d); col.Add(c1);
            for (int k = 0; k < sides; k++)
            {
                int i0 = baseV + k * 2 + 1, i1 = baseV + ((k + 1) % sides) * 2 + 1;
                tri.Add(cv); tri.Add(i0); tri.Add(i1);
            }
        }

        void Thorns(Vector3 s, Vector3 e, float r, float spike)
        {
            Vector3 d = (e - s).normalized, mid = (s + e) * 0.5f;
            Vector3 side = Vector3.Cross(d, Mathf.Abs(d.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
            float tl = 0.12f + 0.3f * spike;
            var c = Hsl(20, 30, 22);
            for (int q = -1; q <= 1; q += 2)
            {
                Vector3 baseP = mid + side * q * r * 0.9f;
                Tube(baseP, baseP + side * q * tl, Mathf.Max(0.01f, r * 0.25f), 0.002f, 3, c, c);
            }
        }

        // leaf outline from the reference viewer: a beta-like profile, notched by lobes, widest where point says
        static void Outline(TreeGenome g, List<Vector2> pts, int S)
        {
            pts.Clear();
            double len = g.leafLen, asp = g.leafAspect, lobes = g.leafLobes, point = g.leafPoint;
            double Lh = 0.15 + 0.4 * len, Wd = Lh * (0.25 + 0.75 * asp), t0 = Math.Min(0.8, Math.Max(0.2, 0.5 - 0.3 * point));
            double N = 2 + Math.Round(lobes * 4), a = t0 * 2.2, b = (1 - t0) * 2.2, mx = Math.Pow(t0, a) * Math.Pow(1 - t0, b);
            for (int k = 0; k <= S; k++)
            {
                double t = k / (double)S, w = Math.Pow(t, a) * Math.Pow(1 - t, b) / mx;
                w *= 1 - 0.6 * lobes * (0.5 - 0.5 * Math.Cos(2 * Math.PI * N * t));
                pts.Add(new Vector2((float)(t * Lh), (float)(w * Wd / 2)));
            }
        }

        readonly List<Vector2> outline = new List<Vector2>();

        void Leaves(TreeGenome g, TreeBody b, int i, Vector3 s, Vector3 e)
        {
            // big crowns get simpler blades: a 1,000-cluster tree would otherwise be ~300k triangles
            int leafCells = 0;
            for (int c = 0; c < b.count; c++) if (b.type[c] == Cell.L) leafCells++;
            Outline(g, outline, detail < 2 || leafCells > 400 ? 3 : leafCells > 150 ? 5 : 7);
            var lt = g.traits[(int)Cell.L];
            float dis = (float)lt.discolour;
            Color lc = Hsl(((0.33f + dis * 0.7f) % 1) * 360, 45 + dis * 40, 46);
            // leaves face the sky, tilted outward along their branch, with a little per-leaf jitter
            V3 s3 = b.start[i], e3 = b.end[i];
            float dx = (float)(e3.x - s3.x), dz = (float)(e3.z - s3.z), hl = Mathf.Sqrt(dx * dx + dz * dz);
            if (hl < 1e-5f) { dx = 1; hl = 1; }
            float jx = Mathf.Sin((float)(s3.x * 12.9 + s3.z * 78.2)) * 0.3f, jz = Mathf.Sin((float)(s3.y * 37.7 + e3.x * 19.3)) * 0.3f;
            Vector3 nv = new Vector3(dx / hl * 0.45f + jx, 1, dz / hl * 0.45f + jz).normalized;
            Vector3 hv = new Vector3(dx / hl, 0, dz / hl);
            Vector3 mv = (hv - nv * Vector3.Dot(hv, nv)).normalized, wv = Vector3.Cross(nv, mv);
            int kc = g.LeafK;
            float ph0 = (float)(s3.x * 5.1 + s3.z * 2.3);
            for (int j = 0; j < kc; j++)
            {
                float ph = ph0 + j * Mathf.PI * 2 / kc, cp = Mathf.Cos(ph), sp = Mathf.Sin(ph);
                Vector3 m2 = mv * cp + wv * sp, w2 = -mv * sp + wv * cp;
                // tip leaves of a cluster droop a little so the cluster isn't one flat plate
                Vector3 n2 = (nv + m2 * 0.15f * (j % 2 == 0 ? 1 : -1)).normalized;
                Color c = lc * (j % 2 == 0 ? 1.04f : 0.94f); c.a = 0;
                Blade(e, m2, w2, n2, c);
            }
        }

        void Blade(Vector3 o, Vector3 along, Vector3 across, Vector3 n, Color c)
        {
            int cnt = outline.Count;
            // midrib, then left and right edges; both faces
            for (int f = 0; f < 2; f++)
            {
                Vector3 fn = f == 0 ? n : -n;
                int fb = v.Count;
                for (int k = 0; k < cnt; k++)
                {
                    var p = outline[k];
                    v.Add(o + along * p.x); nrm.Add(fn); col.Add(c);
                    v.Add(o + along * p.x + across * p.y); nrm.Add(fn); col.Add(c);
                    v.Add(o + along * p.x - across * p.y); nrm.Add(fn); col.Add(c);
                }
                for (int k = 0; k < cnt - 1; k++)
                {
                    int m0 = fb + k * 3, m1 = fb + (k + 1) * 3;
                    if (f == 0)
                    {
                        Quad(m0, m1, m1 + 1, m0 + 1);
                        Quad(m0, m0 + 2, m1 + 2, m1);
                    }
                    else
                    {
                        Quad(m0, m0 + 1, m1 + 1, m1);
                        Quad(m0, m1, m1 + 2, m0 + 2);
                    }
                }
            }
        }

        void Quad(int a, int b, int c, int d) { tri.Add(a); tri.Add(b); tri.Add(c); tri.Add(a); tri.Add(c); tri.Add(d); }

        void Fruit(TreeGenome g, Vector3 e)
        {
            var ft = g.traits[(int)Cell.F];
            float fr = 0.06f + 0.12f * (float)ft.size, dis = (float)ft.discolour;
            Color c = dis > 0.05f ? Hsl((dis * 0.7f % 1) * 360, 70, 50) : Hsl(352, 70, 48);
            Ball(e, fr, c);
            float spk = (float)ft.spikiness;
            if (spk > 0.12f && detail == 2)
            {
                // dandelion fluff: pale filaments with seed tufts
                float fl = fr + 0.34f * spk;
                var fc = new Color(0.62f, 0.64f, 0.66f, 0);
                for (int k = 0; k < 10; k++)
                {
                    float y = 1 - 2 * (k + 0.5f) / 10, rr = Mathf.Sqrt(1 - y * y), a = k * 2.39996f;
                    var d = new Vector3(rr * Mathf.Cos(a), y, rr * Mathf.Sin(a));
                    Tube(e + d * fr, e + d * fl, 0.004f, 0.003f, 3, fc, fc);
                    Ball(e + d * fl, 0.012f, fc);
                }
            }
        }

        void Knuckle(Vector3 c, float r, int sides, Color colr)
        {
            int stacks = Mathf.Max(2, sides / 2), b0 = v.Count;
            for (int i = 0; i <= stacks; i++)
            {
                float t = Mathf.PI * i / stacks, y = Mathf.Cos(t), rr = Mathf.Sin(t);
                for (int k = 0; k <= sides; k++)
                {
                    float a = 2 * Mathf.PI * k / sides;
                    var n = new Vector3(rr * Mathf.Cos(a), y, rr * Mathf.Sin(a));
                    v.Add(c + n * r); nrm.Add(n); col.Add(colr);
                }
            }
            for (int i = 0; i < stacks; i++)
                for (int k = 0; k < sides; k++)
                {
                    int a0 = b0 + i * (sides + 1) + k, a1 = a0 + sides + 1;
                    tri.Add(a0); tri.Add(a0 + 1); tri.Add(a1);
                    tri.Add(a0 + 1); tri.Add(a1 + 1); tri.Add(a1);
                }
        }

        /// <summary>Far: a leaf cluster as one flat card the size of the cluster, facing up (both faces).</summary>
        void LeafCard(TreeGenome g, TreeBody b, int i, Vector3 e)
        {
            var lt = g.traits[(int)Cell.L];
            float dis = (float)lt.discolour;
            Color c = Hsl(((0.33f + dis * 0.7f) % 1) * 360, 45 + dis * 40, 46);
            float L = (0.15f + 0.4f * (float)g.leafLen) * (0.8f + 0.25f * g.LeafK);
            V3 s3 = b.start[i], e3 = b.end[i];
            var along = new Vector3((float)(e3.x - s3.x), 0, (float)(e3.z - s3.z));
            along = along.sqrMagnitude > 1e-8f ? along.normalized : Vector3.right;
            var across = Vector3.Cross(Vector3.up, along);
            Vector3 a = e - along * (L * 0.2f) - across * (L * 0.5f), bb = e - along * (L * 0.2f) + across * (L * 0.5f);
            Vector3 cc = e + along * L + across * (L * 0.5f), d = e + along * L - across * (L * 0.5f);
            for (int f = 0; f < 2; f++)
            {
                var n = f == 0 ? Vector3.up : Vector3.down;
                int b0 = v.Count;
                v.Add(a); v.Add(bb); v.Add(cc); v.Add(d);
                for (int q = 0; q < 4; q++) { nrm.Add(n); col.Add(c); }
                if (f == 0) Quad(b0, b0 + 3, b0 + 2, b0 + 1); else Quad(b0, b0 + 1, b0 + 2, b0 + 3);
            }
        }

        void Ball(Vector3 c, float r, Color colr)
        {
            int b0 = v.Count;
            foreach (var p in Ico) { v.Add(c + p * r); nrm.Add(p); col.Add(colr); }
            foreach (int t in IcoTris) tri.Add(b0 + t);
        }

        void Hang(Vector3 s, Vector3 e, float r, Color c, int seed)
        {
            const int N = 6;
            float ph = seed * 1.7f;
            Vector3 prev = s;
            for (int k = 1; k <= N; k++)
            {
                float f = k / (float)N, sway = Mathf.Sin(f * Mathf.PI) * 0.18f;
                var cur = Vector3.Lerp(s, e, f) + new Vector3(Mathf.Cos(ph), 0, Mathf.Sin(ph)) * sway;
                Tube(prev, cur, r * (1 - 0.45f * (f - 1f / N)), r * (1 - 0.45f * f), 4, c, c);
                prev = cur;
            }
        }

        void Wrap(Vector3 s, Vector3 t, float r, float trunkR, Color c, int seed)
        {
            const int N = 6, M = 12;
            float ph = seed * 1.7f;
            Vector3 prev = s;
            for (int k = 1; k <= N; k++)
            {
                float f = k / (float)N, sway = Mathf.Sin(f * Mathf.PI) * 0.35f;
                var cur = Vector3.Lerp(s, t, f) + new Vector3(Mathf.Cos(ph) * sway, -Mathf.Sin(f * Mathf.PI) * 0.25f, Mathf.Sin(ph) * sway);
                if (k == N) cur = t + (new Vector3(prev.x - t.x, 0, prev.z - t.z).normalized * (trunkR + r));
                Tube(prev, cur, r, r, 4, c, c);
                prev = cur;
            }
            // spiral down the victim's trunk to the ground
            float H = Mathf.Max(t.y - 0.15f, 0.1f), rr = trunkR * Mathf.Max(0.35f, 1 - t.y / 12f) + r;
            float a0 = Mathf.Atan2(prev.z - t.z, prev.x - t.x);
            for (int k = 1; k <= M; k++)
            {
                float f = k / (float)M, a = a0 + f * 2.2f * Mathf.PI * 2;
                var cur = new Vector3(t.x + Mathf.Cos(a) * rr, t.y - f * H, t.z + Mathf.Sin(a) * rr);
                Tube(prev, cur, r * 1.4f, r * 1.4f, 4, c, c);
                prev = cur;
            }
        }

        static Vector3[] IcoVerts()
        {
            float t = (1 + Mathf.Sqrt(5)) / 2;
            var p = new[]
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
            };
            for (int i = 0; i < p.Length; i++) p[i] = p[i].normalized;
            return p;
        }
    }
}
