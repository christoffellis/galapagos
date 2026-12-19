using System.Collections.Generic;
using EvolutionReplay.Pond.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Pond
{
    /// <summary>The pool's corals and their kin (cosmetic only: the sim never sees them): branching finger corals, round
    /// brain corals, anemones whose tentacles wave in the current, sea fans that rock with it, and clusters of tube
    /// sponges. Grown once from the pool's seed, in patches on the sand and up the boulders' sunlit faces, below the
    /// water; colour runs from a deeper base to a pale tip, the anemones' tips faintly glowing. Baked into a few static
    /// meshes by area (culled as a whole), drawn with the plants' material, so the soft ones sway the way the stems do
    /// (uv0: height up it, phase, -, PondScenery.PackRootH) and the stony ones stand still (height 0).</summary>
    public sealed class PondCorals : System.IDisposable
    {
        const float S = PondBody.Scale;
        const float Cell = 4f;                     // metres: one mesh per patch of floor this wide
        readonly List<Mesh> meshes = new List<Mesh>();
        public int Count { get; private set; }
        public long Tris { get; private set; }

        /// <summary>A coral's colours: base and tip (palette indices) and how much the tip glows (vertex alpha).</summary>
        struct Scheme { public int a, b; public byte glow; public Scheme(int a, int b, byte g = 0) { this.a = a; this.b = b; glow = g; } }
        static readonly Scheme[] Stony = { new Scheme(56, 63), new Scheme(59, 62), new Scheme(16, 23), new Scheme(51, 53), new Scheme(17, 28), new Scheme(55, 57), new Scheme(21, 18) };
        static readonly Scheme[] Soft = { new Scheme(59, 61, 18), new Scheme(42, 43, 22), new Scheme(51, 53, 18), new Scheme(13, 23, 14), new Scheme(60, 63, 16) };
        static readonly Scheme[] Brain = { new Scheme(25, 26), new Scheme(21, 23), new Scheme(55, 56), new Scheme(36, 38), new Scheme(50, 52) };

        /// <summary>Where one may grow: a world point (render units) and the surface's normal there.</summary>
        public struct Spot { public Vector3 p, n; public bool rock; }

        public PondCorals(PondSim sim, List<Spot> spots)
        {
            var cfg = sim.cfg;
            int nc = Mathf.Max(1, Mathf.CeilToInt(cfg.width / Cell) + 2);
            var builders = new Dictionary<int, B>();
            var rng = new System.Random(cfg.seed * 7919 + 17);
            foreach (var sp in spots)
            {
                int cx = Mathf.Clamp(Mathf.FloorToInt(sp.p.x / S / Cell) + 1, 0, nc - 1), cz = Mathf.Clamp(Mathf.FloorToInt(sp.p.z / S / Cell) + 1, 0, nc - 1);
                if (!builders.TryGetValue(cz * nc + cx, out var b)) builders[cz * nc + cx] = b = new B();
                float roll = (float)rng.NextDouble();
                var up = Vector3.Slerp(Vector3.up, sp.n, sp.rock ? 0.55f : 0.2f).normalized;
                float sz = (0.75f + 0.6f * (float)rng.NextDouble()) * 2.4f;   // render units: ~4 to 20 cm across
                float phase = (float)rng.NextDouble() * 6.2831853f;
                // the mix: anemones and finger corals most, then brains, sponges, the odd sea fan
                if (roll < 0.3f) Anemone(b, rng, sp.p, up, sz * 1.35f, phase);
                else if (roll < 0.6f) Branching(b, rng, sp.p, up, sz);
                else if (roll < 0.78f) BrainCoral(b, rng, sp.p, up, sz);
                else if (roll < 0.88f) Sponges(b, rng, sp.p, up, sz * 0.8f);
                else Fan(b, rng, sp.p, up, sz, phase);
                Count++;
            }
            foreach (var kv in builders)
            {
                if (kv.Value.v.Count == 0) continue;
                var m = kv.Value.ToMesh("Pond Corals " + kv.Key);
                Tris += kv.Value.t.Count / 3;
                meshes.Add(m);
            }
        }

        public void Draw(Material mat, Plane[] frustum, Vector3 camPos, float maxDist)
        {
            var rp = new RenderParams(mat) { receiveShadows = true, shadowCastingMode = ShadowCastingMode.On };
            float md2 = maxDist * maxDist;
            foreach (var m in meshes)
            {
                if (!GeometryUtility.TestPlanesAABB(frustum, m.bounds) || m.bounds.SqrDistance(camPos) > md2) continue;
                rp.worldBounds = m.bounds;
                Graphics.RenderMesh(rp, m, 0, Matrix4x4.identity);
                PondStats.Add(PondStats.Layer.Crusts, m, 1);
            }
        }

        public void Dispose() { foreach (var m in meshes) if (m != null) Object.Destroy(m); meshes.Clear(); }

        // ------------------------------------------------------------------ shapes (sizes in render units: 10 a metre)

        static Color Pal(int i) => EvoPalette.Get(i);
        static Color Mix(Scheme s, float k) => Color.Lerp(Pal(s.a), Pal(s.b), Mathf.Clamp01(k));
        static float R(System.Random r, float a, float b) => a + (b - a) * (float)r.NextDouble();
        static Vector3 Perp(Vector3 a) => Vector3.Cross(a, Mathf.Abs(a.y) < 0.95f ? Vector3.up : Vector3.right).normalized;

        /// <summary>Finger coral: a short trunk forking two or three times into blunt fingers, the tips pale.</summary>
        static void Branching(B b, System.Random rng, Vector3 p, Vector3 up, float sz)
        {
            var s = Stony[rng.Next(Stony.Length)];
            float len = 0.22f * sz, r = 0.034f * sz;
            int forks = 3;
            void Arm(Vector3 a, Vector3 dir, float l, float rad, int depth, float k0)
            {
                // a slight upward curve
                var bend = Vector3.Lerp(dir, Vector3.up, 0.35f).normalized;
                var c = a + dir * l * 0.5f + bend * l * 0.15f;
                var e = a + bend * l;
                float k1 = Mathf.Clamp01(k0 + 1f / (forks + 1));
                bool tip = depth >= forks;
                b.Tube(new[] { a - dir * rad * 0.5f, c, e }, new[] { rad * 1.1f, rad * 0.95f, rad * (tip ? 0.85f : 0.8f) },
                       new[] { Mix(s, k0 * 0.8f), Mix(s, (k0 + k1) * 0.45f), Mix(s, tip ? 1f : k1 * 0.8f) }, 5, tip, null, tip ? (byte)6 : (byte)0);
                if (tip) return;
                int kids = depth == 1 ? rng.Next(2, 4) : 2;
                var side = Perp(bend);
                float spin = R(rng, 0, 360);
                for (int q = 0; q < kids; q++)
                {
                    var axis = Quaternion.AngleAxis(spin + q * 360f / kids, bend) * side;
                    var nd = Quaternion.AngleAxis(R(rng, 24, 42), axis) * bend;
                    Arm(e, nd, l * R(rng, 0.7f, 0.85f), rad * 0.74f, depth + 1, k1);
                }
            }
            int trunks = rng.Next(2, 4);
            for (int q = 0; q < trunks; q++)
            {
                var d = Quaternion.AngleAxis(R(rng, -18, 18), Perp(up)) * Quaternion.AngleAxis(R(rng, 0, 360), up) * up;
                Arm(p - up * 0.05f * sz + Perp(up) * (q * r * 1.2f), d, len, r, 1, 0f);
            }
        }

        /// <summary>Brain coral: a squat dome, its meandering ridges paler than the grooves between.</summary>
        static void BrainCoral(B b, System.Random rng, Vector3 p, Vector3 up, float sz)
        {
            var s = Brain[rng.Next(Brain.Length)];
            float rad = 0.32f * sz, hgt = rad * R(rng, 0.55f, 0.75f);
            var side = Perp(up); var fwd = Vector3.Cross(side, up);
            const int nu = 18, nv = 7;
            float seed = R(rng, 0, 50);
            int b0 = b.v.Count;
            for (int j = 0; j <= nv; j++)
            {
                float lat = j / (float)nv * Mathf.PI * 0.5f;               // 0 at the rim .. pi/2 at the top
                for (int i = 0; i < nu; i++)
                {
                    float lon = i / (float)nu * Mathf.PI * 2f;
                    var dirL = Mathf.Cos(lat) * (Mathf.Cos(lon) * side + Mathf.Sin(lon) * fwd) + Mathf.Sin(lat) * up;
                    // the meanders: a ridge pattern from two crossing waves, warped
                    float w = Mathf.Sin(lon * 5f + Mathf.Sin(lat * 6f + seed) * 1.8f) * Mathf.Sin(lat * 9f + Mathf.Cos(lon * 3f + seed) * 1.5f);
                    float ridge = Mathf.Abs(w);
                    float bump = 1f + 0.05f * ridge - 0.04f;
                    var off = (Mathf.Cos(lat) * (Mathf.Cos(lon) * side + Mathf.Sin(lon) * fwd)) * rad * bump + up * Mathf.Sin(lat) * hgt * bump;
                    var nrm = (Mathf.Cos(lat) * (Mathf.Cos(lon) * side + Mathf.Sin(lon) * fwd) / rad + up * Mathf.Sin(lat) / hgt).normalized;
                    var col = Color.Lerp(Pal(s.a) * 0.78f, Pal(s.b), ridge * 0.85f + 0.15f * j / nv);
                    b.Add(p + off - up * 0.04f * sz, nrm, col, 0, 0f, 0f, 0.01f, p.y);
                }
            }
            for (int j = 0; j < nv; j++)
                for (int i = 0; i < nu; i++)
                {
                    int i0 = b0 + j * nu + i, i1 = b0 + j * nu + (i + 1) % nu, j0 = i0 + nu, j1 = i1 + nu;
                    b.t.Add(i0); b.t.Add(j0); b.t.Add(i1); b.t.Add(i1); b.t.Add(j0); b.t.Add(j1);
                }
        }

        /// <summary>Anemone: a stout column, its disc ringed by tapering tentacles that curl outward and wave in the
        /// current (the plants' sway, each tentacle a little plant), their tips faintly glowing.</summary>
        static void Anemone(B b, System.Random rng, Vector3 p, Vector3 up, float sz, float phase)
        {
            var s = Soft[rng.Next(Soft.Length)];
            float cr = 0.11f * sz, ch = 0.12f * sz * R(rng, 0.7f, 1.2f);
            var colC = Color.Lerp(Pal(s.a), Pal(50), 0.45f) * 0.8f;        // the column: deeper, toward purple
            var top = p + up * ch;
            b.Tube(new[] { p - up * 0.05f * sz, p + up * ch * 0.5f, top }, new[] { cr * 1.15f, cr * 0.92f, cr * 1.05f },
                   new[] { colC * 0.7f, colC, Color.Lerp(colC, Pal(s.a), 0.7f) }, 9, true, null, 0);
            int nT = rng.Next(18, 25);
            var side = Perp(up); var fwd = Vector3.Cross(side, up);
            float tl = 0.3f * sz * R(rng, 0.8f, 1.2f);
            var tipC = Color.Lerp(Pal(s.b), Color.white, 0.35f);
            for (int q = 0; q < nT; q++)
            {
                float ang = q / (float)nT * Mathf.PI * 2f * 2.3f + R(rng, -0.2f, 0.2f);   // (spiralling round twice: rows)
                var outD = Mathf.Cos(ang) * side + Mathf.Sin(ang) * fwd;
                float ring = Mathf.Lerp(0.95f, 0.35f, q / (float)nT);
                var a = top + outD * cr * ring + up * 0.01f * sz;
                float l = tl * Mathf.Lerp(1f, 0.7f, q / (float)nT) * R(rng, 0.8f, 1.15f);
                float curl = R(rng, 0.2f, 0.75f), twist = R(rng, -0.35f, 0.35f);
                var outT = (outD + Vector3.Cross(up, outD) * twist).normalized;
                var pts = new Vector3[4]; var rads = new float[4]; var cols = new Color[4];
                for (int k = 0; k < 4; k++)
                {
                    float u = k / 3f;
                    // up and out, curling over at the end, each its own way
                    pts[k] = a + up * (l * (0.8f * u - curl * 0.45f * u * u * u)) + outT * (l * (0.2f * u + curl * 0.6f * u * u));
                    rads[k] = cr * 0.1f * (1f - 0.8f * u);
                    cols[k] = Color.Lerp(Pal(s.a) * 0.85f, tipC, u * u);
                }
                b.Tube(pts, rads, cols, 3, true, new Sway { phase = phase + q * 0.4f, H = l, root = a }, (byte)(s.glow * 1.6f), false, 2);
            }
        }

        /// <summary>A sea fan: a flat lattice of thin branches in one plane, rocking gently with the current.</summary>
        static void Fan(B b, System.Random rng, Vector3 p, Vector3 up, float sz, float phase)
        {
            var s = Stony[rng.Next(Stony.Length)];
            var plane = Perp(Vector3.up);
            plane = Quaternion.AngleAxis(R(rng, 0, 360), Vector3.up) * plane;
            float H = 0.75f * sz;
            void Br(Vector3 a, Vector3 dir, float l, float rad, int depth)
            {
                var e = a + dir * l;
                var m = (a + e) * 0.5f + plane * R(rng, -0.04f, 0.04f) * l;
                float ka = (a.y - p.y) / H, ke = (e.y - p.y) / H;
                b.Tube(new[] { a, m, e }, new[] { rad, rad * 0.9f, rad * 0.8f }, new[] { Mix(s, ka), Mix(s, (ka + ke) * 0.5f), Mix(s, ke) }, 4, depth >= 4,
                       new Sway { phase = phase, H = H, root = p }, 0);
                if (depth >= 4) return;
                float spread = R(rng, 18, 34);
                Br(e, (Quaternion.AngleAxis(spread, Vector3.Cross(plane, Vector3.up)) * dir).normalized, l * 0.78f, rad * 0.72f, depth + 1);
                Br(e, (Quaternion.AngleAxis(-spread, Vector3.Cross(plane, Vector3.up)) * dir).normalized, l * 0.78f, rad * 0.72f, depth + 1);
            }
            Br(p - up * 0.04f * sz, up, H * 0.3f, 0.035f * sz, 1);
        }

        /// <summary>Tube sponges: a few open vases standing together, darker inside.</summary>
        static void Sponges(B b, System.Random rng, Vector3 p, Vector3 up, float sz)
        {
            var s = Stony[rng.Next(Stony.Length)];
            int n = rng.Next(2, 5);
            var side = Perp(up);
            for (int q = 0; q < n; q++)
            {
                var a = p + Quaternion.AngleAxis(q * 137f + R(rng, 0, 40), up) * side * (q == 0 ? 0 : R(rng, 0.08f, 0.14f) * sz);
                var d = (Quaternion.AngleAxis(R(rng, -14, 14), side) * up).normalized;
                float h = 0.24f * sz * R(rng, 0.5f, 1.1f), r = 0.05f * sz * R(rng, 0.8f, 1.2f);
                var e = a + d * h;
                var deep = Pal(s.a) * 0.7f; var rim = Color.Lerp(Pal(s.b), Color.white, 0.25f);
                b.Tube(new[] { a - d * 0.05f * sz, a + d * h * 0.35f, a + d * h * 0.75f, e }, new[] { r * 0.75f, r * R(rng, 0.9f, 1.05f), r * R(rng, 0.95f, 1.1f), r * 1.25f },
                       new[] { deep * 0.75f, Color.Lerp(deep, Pal(s.b), 0.35f), Color.Lerp(deep, Pal(s.b), 0.7f), rim }, 10, false, null, 0);
                // the lip and the dark hollow inside it: an inner wall turned inward, going down into the dark
                b.Tube(new[] { e, e - d * h * 0.35f }, new[] { r * 1.08f, r * 0.85f }, new[] { rim * 0.8f, Pal(s.a) * 0.18f }, 10, false, null, 0, true, 1);
                b.Disc(e - d * h * 0.35f, d, r * 0.86f, Pal(s.a) * 0.12f, 10);
            }
        }

        // ------------------------------------------------------------------ the mesh

        sealed class Sway { public float phase, H; public Vector3 root; }

        sealed class B
        {
            public readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            public readonly List<Color32> c = new List<Color32>();
            public readonly List<Vector4> uv0 = new List<Vector4>(), uv1 = new List<Vector4>();
            public readonly List<int> t = new List<int>();

            public void Add(Vector3 p, Vector3 nrm, Color col, byte glow, float h, float phase, float H, float rootY)
            {
                v.Add(p); n.Add(nrm);
                c.Add(new Color32((byte)(Mathf.Clamp01(col.r) * 255), (byte)(Mathf.Clamp01(col.g) * 255), (byte)(Mathf.Clamp01(col.b) * 255), glow));
                uv0.Add(new Vector4(h, phase, 0f, Mathf.Floor(Mathf.Max(0, rootY) * 256f) * 16f + Mathf.Clamp(H, 0.01f, 15.99f)));
                uv1.Add(new Vector4(0f, 0f, 1f, 0f));
            }

            /// <summary>A tube through pts (Catmull-Rom, 3 steps a span), radius and colour eased along; capped at the
            /// end with a round knob if cap. sway: it moves with the current as a plant H tall rooted there.</summary>
            public void Tube(Vector3[] pts, float[] rad, Color[] col, int sides, bool cap, Sway sw, byte tipGlow, bool inward = false, int Sub = 2)
            {
                var sp = new List<Vector3>(); var sr = new List<float>(); var sc = new List<Color>(); var sg = new List<float>();
                for (int k = 0; k < pts.Length - 1; k++)
                {
                    Vector3 p0 = pts[Mathf.Max(0, k - 1)], p1 = pts[k], p2 = pts[k + 1], p3 = pts[Mathf.Min(pts.Length - 1, k + 2)];
                    for (int q = 0; q < Sub; q++)
                    {
                        float u = q / (float)Sub;
                        sp.Add(0.5f * (2 * p1 + (-p0 + p2) * u + (2 * p0 - 5 * p1 + 4 * p2 - p3) * u * u + (-p0 + 3 * p1 - 3 * p2 + p3) * u * u * u));
                        float e = u * u * (3 - 2 * u);
                        sr.Add(Mathf.Lerp(rad[k], rad[k + 1], e)); sc.Add(Color.Lerp(col[k], col[k + 1], u));
                        sg.Add((k + u) / (pts.Length - 1));
                    }
                }
                sp.Add(pts[pts.Length - 1]); sr.Add(rad[rad.Length - 1]); sc.Add(col[col.Length - 1]); sg.Add(1f);
                Vector3 ax = (sp[1] - sp[0]).normalized, side = Perp(ax);
                int b0 = v.Count, rings = 0;
                void Ring(Vector3 centre, Vector3 axis, Vector3 sd, float r, Color cc, float g, float nTilt)
                {
                    var up2 = Vector3.Cross(sd, axis);
                    byte gl = (byte)(tipGlow * Mathf.Clamp01((g - 0.6f) / 0.4f));
                    float h = sw != null ? Mathf.Max(0f, (centre - sw.root).magnitude) : 0f;
                    for (int s = 0; s < sides; s++)
                    {
                        float ang = s * Mathf.PI * 2f / sides;
                        var nn = sd * Mathf.Cos(ang) + up2 * Mathf.Sin(ang);
                        Add(centre + nn * r, (inward ? -1f : 1f) * (nn * Mathf.Cos(nTilt) + axis * Mathf.Sin(nTilt)).normalized, cc, gl,
                            h, sw != null ? sw.phase : 0f, sw != null ? sw.H : 0.01f, sw != null ? sw.root.y : centre.y);
                    }
                    rings++;
                }
                for (int k = 0; k < sp.Count; k++)
                {
                    var nax = (k < sp.Count - 1 ? sp[k + 1] - sp[k] : sp[k] - sp[k - 1]).normalized;
                    if (k > 0) { side = Quaternion.FromToRotation(ax, nax) * side; side = (side - nax * Vector3.Dot(side, nax)).normalized; }
                    ax = nax;
                    Ring(sp[k], ax, side, Mathf.Max(0.004f, sr[k]), sc[k], sg[k], 0f);
                }
                var end = sp[sp.Count - 1]; float rt = Mathf.Max(0.004f, sr[sr.Count - 1]); var ce = sc[sc.Count - 1];
                if (cap)
                {
                    Ring(end + ax * rt * 0.45f, ax, side, rt * 0.8f, ce, 1f, 0.7f);
                    Ring(end + ax * rt * 0.8f, ax, side, rt * 0.4f, ce, 1f, 1.2f);
                }
                for (int k = 0; k < rings - 1; k++)
                    for (int s = 0; s < sides; s++)
                    {
                        int i0 = b0 + k * sides + s, i1 = b0 + k * sides + (s + 1) % sides, j0 = i0 + sides, j1 = i1 + sides;
                        if (inward) { t.Add(i0); t.Add(i1); t.Add(j0); t.Add(i1); t.Add(j1); t.Add(j0); }
                        else { t.Add(i0); t.Add(j0); t.Add(i1); t.Add(i1); t.Add(j0); t.Add(j1); }
                    }
                if (cap)
                {
                    int last = b0 + (rings - 1) * sides, apex = v.Count;
                    v.Add(end + ax * rt * 0.95f); n.Add(ax); c.Add(c[last]); uv0.Add(uv0[last]); uv1.Add(uv1[last]);
                    for (int s = 0; s < sides; s++) { t.Add(last + s); t.Add(apex); t.Add(last + (s + 1) % sides); }
                }
            }

            public void Disc(Vector3 centre, Vector3 nrm, float r, Color col, int sides)
            {
                var sd = Perp(nrm); var up2 = Vector3.Cross(sd, nrm);
                int b0 = v.Count;
                Add(centre, nrm, col, 0, 0, 0, 0.01f, centre.y);
                for (int s = 0; s < sides; s++)
                {
                    float ang = s * Mathf.PI * 2f / sides;
                    Add(centre + (sd * Mathf.Cos(ang) + up2 * Mathf.Sin(ang)) * r, nrm, col, 0, 0, 0, 0.01f, centre.y);
                }
                for (int s = 0; s < sides; s++) { t.Add(b0); t.Add(b0 + 1 + (s + 1) % sides); t.Add(b0 + 1 + s); }
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                m.SetVertices(v); m.SetNormals(n); m.SetColors(c); m.SetUVs(0, uv0); m.SetUVs(1, uv1); m.SetTriangles(t, 0);
                m.RecalculateBounds();
                var bb = m.bounds; bb.Expand(1f); m.bounds = bb;
                return m;
            }
        }
    }
}
