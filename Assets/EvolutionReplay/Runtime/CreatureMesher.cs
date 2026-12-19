using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Burst port of the sim's mesh.py: sample a group's distance field on a grid, surface nets,
    /// one smoothing pass, snap vertices onto the true surface, then normals and baked colours
    /// (skin spots, belly, shell plates, eye pupils, leaf and membrane veins, glow in alpha).
    /// Runs as jobs on worker threads; nothing here touches the main thread.</summary>
    public static class CreatureMesher
    {
        const int Np = CreatureShape.Np;

        // ------------------------------------------------------------ distance field (same maths as creature3d.py)
        static float SdEllipsoid(float3 p, float3 r)
        {
            float k0 = math.length(p / r);
            float k1 = math.length(p / (r * r));
            if (k1 < 1e-9f) return -math.cmin(r);
            return k0 * (k0 - 1f) / k1;
        }

        static float SdRoundCone(float3 p, float3 a, float3 b, float r1, float r2)
        {
            float3 ba = b - a;
            float l2 = math.dot(ba, ba);
            if (l2 < 1e-12f) return math.length(p - a) - r1;
            float rr = r1 - r2;
            float a2 = l2 - rr * rr;
            float il2 = 1f / l2;
            float3 pa = p - a;
            float y = math.dot(pa, ba);
            float z = y - l2;
            float3 q = pa * l2 - ba * y;
            float x2 = math.dot(q, q);
            float y2 = y * y * l2;
            float z2 = z * z * l2;
            float k = math.sign(rr) * rr * rr * x2;
            if (math.sign(z) * a2 * z2 > k) return math.sqrt(x2 + z2) * il2 - r2;
            if (math.sign(y) * a2 * y2 < k) return math.sqrt(x2 + y2) * il2 - r1;
            return (math.sqrt(x2 * a2 * il2) + y * rr) * il2 - r1;
        }

        /// <summary>A trunk tube segment: the nearest point on a -> b, the radius and the ring's height (width = 1 / height)
        /// eased along it, so neighbouring segments agree where they meet (one smooth skin, no ridge at the nodes).
        /// Past the ends it rounds off. Not an exact distance (close to one: the snap and the blends are fine with it).</summary>
        /// <summary>Cubic Hermite between v1 and v2 with slopes m1, m2 (per unit t).</summary>
        public static float Hermite(float v1, float v2, float m1, float m2, float t)
        {
            float t2 = t * t, t3 = t2 * t;
            return (2f * t3 - 3f * t2 + 1f) * v1 + (t3 - 2f * t2 + t) * m1 + (-2f * t3 + 3f * t2) * v2 + (t3 - t2) * m2;
        }

        public static float SdTube(float3 p, float3 a, float3 b, float r1, float r2, float h1, float h2, float4 slopes, float4 dirs)
        {
            float3 ba = b - a;
            float l2 = math.max(math.dot(ba, ba), 1e-12f);
            float u = math.dot(p - a, ba) / l2, t = math.saturate(u);
            // the ring faces the spine's smooth direction here (eased between the nodes' directions), not this chord
            float3 T = math.normalizesafe(math.lerp(new float3(dirs.x, dirs.y, 0), new float3(dirs.z, dirs.w, 0), t), ba * math.rsqrt(l2));
            float3 L = math.normalizesafe(math.cross(T, new float3(0, 1, 0)), new float3(0, 0, 1));
            float3 V = math.cross(L, T);
            // the centre follows the spine's curve through the nodes (Hermite with the nodes' directions), like the radius
            float len = math.sqrt(l2);
            float3 ta = new float3(dirs.x, dirs.y, 0) * len, tb = new float3(dirs.z, dirs.w, 0) * len;
            float tq = t * t, tc = tq * t;
            float3 cen = (2f * tc - 3f * tq + 1f) * a + (tc - 2f * tq + t) * ta + (-2f * tc + 3f * tq) * b + (tc - tq) * tb;
            float3 q = p - cen;
            float h = math.max(0.05f, Hermite(h1, h2, slopes.z, slopes.w, t)), w = 1f / h;
            float r = math.max(1e-4f, Hermite(r1, r2, slopes.x, slopes.y, t));
            float3 l = new float3(math.dot(q, T), math.dot(q, V) / h, math.dot(q, L) / w);
            return (math.length(l) - r) * math.min(1f, math.min(h, w));
        }

        static float PrimD(in NativeArray<float> P, int i, float3 p)
        {
            int o = i * Np;
            float t = P[o];
            if (t == 3f) return 1e9f;          // paint: no shape
            if (t == 1f)
            {
                float3 a = new float3(P[o + 1], P[o + 2], P[o + 3]), b = new float3(P[o + 4], P[o + 5], P[o + 6]);
                if (P[o + 9] != 1f) return SdRoundCone(p, a, b, P[o + 7], P[o + 8]);
                return SdTube(p, a, b, P[o + 7], P[o + 8], P[o + 10], P[o + 11], new float4(P[o + 12], P[o + 13], P[o + 14], P[o + 15]),
                              new float4(P[o + 16], P[o + 17], P[o + 18], P[o + 19]));
            }
            float3 d = p - new float3(P[o + 1], P[o + 2], P[o + 3]);
            float3 l = new float3(P[o + 12] * d.x + P[o + 13] * d.y + P[o + 14] * d.z,
                                  P[o + 15] * d.x + P[o + 16] * d.y + P[o + 17] * d.z,
                                  P[o + 18] * d.x + P[o + 19] * d.y + P[o + 20] * d.z);
            float dd = SdEllipsoid(l, new float3(P[o + 9], P[o + 10], P[o + 11]));
            if (t == 2f) dd = math.max(dd, P[o + 31] - p.y);
            return dd;
        }

        public static float MapD(in NativeArray<float> P, int n, float3 p)
        {
            float d = 1e9f;
            for (int i = 0; i < n; i++)
            {
                int o = i * Np;
                float k = P[o + 21];
                float bd = math.length(p - new float3(P[o + 32], P[o + 33], P[o + 34])) - P[o + 35];
                if (bd > d + k) continue;
                float di = PrimD(P, i, p);
                if (k > 0f)
                {
                    float h = math.saturate(0.5f + 0.5f * (d - di) / k);
                    d = d * (1 - h) + di * h - k * h * (1f - h);
                }
                else d = math.min(d, di);
            }
            return d;
        }

        /// <summary>Blended colour (linear), emit, pattern and the dominant primitive at p.</summary>
        static void MapMat(in NativeArray<float> P, int n, float3 p, out float3 col, out float emit, out int pat, out int dom)
        {
            float d = 1e9f; col = 0; emit = 0; dom = 0;
            for (int i = 0; i < n; i++)
            {
                int o = i * Np;
                float k = P[o + 21];
                float di = PrimD(P, i, p);
                float h;
                if (k > 0f)
                {
                    h = math.saturate(0.5f + 0.5f * (d - di) / k);
                    d = d * (1 - h) + di * h - k * h * (1f - h);
                }
                else
                {
                    h = di < d ? 1f : 0f;
                    d = math.min(d, di);
                }
                if (h > 0f)
                {
                    col = col * (1 - h) + new float3(P[o + 22], P[o + 23], P[o + 24]) * h;
                    emit = emit * (1 - h) + P[o + 26] * h;
                    if (h >= 0.5f) dom = i;
                }
            }
            pat = (int)P[dom * Np + 27];
            // paint: soft-edged colour inside paint ellipsoids (nostrils, markings); only on skin (a face mask runs
            // through the eyes, stockings over the hooves)
            for (int i = 0; i < n && (pat == CreatureShape.PatSkin || pat == CreatureShape.PatWarn); i++)   // (skin only: not eyes, hooves, claws, horn)
            {
                int o = i * Np;
                if (P[o] != 3f) continue;
                float3 dp = p - new float3(P[o + 1], P[o + 2], P[o + 3]);
                float3 l = new float3(P[o + 12] * dp.x + P[o + 13] * dp.y + P[o + 14] * dp.z,
                                      P[o + 15] * dp.x + P[o + 16] * dp.y + P[o + 17] * dp.z,
                                      P[o + 18] * dp.x + P[o + 19] * dp.y + P[o + 20] * dp.z);
                float k0 = math.length(l / new float3(P[o + 9], P[o + 10], P[o + 11]));
                if (k0 < 1f)
                {
                    float w = math.saturate((1f - k0) / (P[o + 21] > 0f ? P[o + 21] : 0.45f)); w = w * w * (3f - 2f * w);
                    col = math.lerp(col, new float3(P[o + 22], P[o + 23], P[o + 24]), w);
                }
            }
        }

        static float3 Normal(in NativeArray<float> P, int n, float3 p, float e)
        {
            float a = MapD(P, n, p + new float3(e, -e, -e)), b = MapD(P, n, p + new float3(-e, -e, e));
            float c = MapD(P, n, p + new float3(-e, e, -e)), d = MapD(P, n, p + new float3(e, e, e));
            var nn = new float3(a - b - c + d, -a - b + c + d, -a + b - c + d);
            return nn / (math.length(nn) + 1e-12f);
        }

        // hash in double precision, like the Python (float sin of big numbers would band)
        static double Hash3(double x, double y, double z)
        {
            double h = math.sin(x * 127.1 + y * 311.7 + z * 74.7) * 43758.5453;
            return h - math.floor(h);
        }

        static float VNoise(double x, double y, double z)
        {
            double ix = math.floor(x), iy = math.floor(y), iz = math.floor(z);
            double fx = x - ix, fy = y - iy, fz = z - iz;
            double ux = fx * fx * (3 - 2 * fx), uy = fy * fy * (3 - 2 * fy), uz = fz * fz * (3 - 2 * fz);
            double v = 0;
            for (int a = 0; a < 2; a++)
                for (int b = 0; b < 2; b++)
                    for (int c = 0; c < 2; c++)
                    {
                        double w = (a == 1 ? ux : 1 - ux) * (b == 1 ? uy : 1 - uy) * (c == 1 ? uz : 1 - uz);
                        v += w * Hash3(ix + a, iy + b, iz + c);
                    }
            return (float)v;
        }

        static float VoronoiEdge(double x, double y, double z)
        {
            double ix = math.floor(x), iy = math.floor(y), iz = math.floor(z);
            double f1 = 9, f2 = 9;
            for (int a = -1; a < 2; a++)
                for (int b = -1; b < 2; b++)
                    for (int c = -1; c < 2; c++)
                    {
                        double cx = ix + a, cy = iy + b, cz = iz + c;
                        double px = cx + Hash3(cx, cy, cz), py = cy + Hash3(cy + 7.0, cz, cx), pz = cz + Hash3(cz, cx + 3.0, cy);
                        double dd = math.sqrt((x - px) * (x - px) + (y - py) * (y - py) + (z - pz) * (z - pz));
                        if (dd < f1) { f2 = f1; f1 = dd; }
                        else if (dd < f2) f2 = dd;
                    }
            return (float)(f2 - f1);
        }

        // ------------------------------------------------------------ part mesher (mesh.py "part mesher")
        // Every primitive gets its own closed lathe mesh sized to its own detail (round cones around their axis,
        // ellipsoids around their longest axis, eyes around their gaze with rings at the iris and pupil edges).
        // The vertices are snapped onto the group's blended surface; each patch is kept by whichever primitive
        // is nearest it; normals and colours come from the blended field, so the joins shade as one skin.
        public const int MaxAround = 40;

        static float EyeRing(int k)
        {
            switch (k)
            {
                // dense over the iris (cos 0.5 .. 1) so the pupil shape and the iris edge come out clean
                case 0: return 1f; case 1: return 0.99f; case 2: return 0.97f; case 3: return 0.945f; case 4: return 0.915f;
                case 5: return 0.885f; case 6: return 0.855f; case 7: return 0.82f; case 8: return 0.78f; case 9: return 0.735f;
                case 10: return 0.685f; case 11: return 0.63f; case 12: return 0.575f; case 13: return 0.53f; case 14: return 0.495f;
                case 15: return 0.45f; case 16: return 0.25f; case 17: return -0.1f; case 18: return -0.5f; case 19: return -0.85f;
                default: return -1f;
            }
        }
        const int EyeRings = 21;

        static void Frame(float3 u, out float3 x, out float3 y, out float3 z)
        {
            z = math.normalizesafe(u, new float3(0, 1, 0));
            float3 t = math.abs(z.y) < 0.9f ? new float3(0, 1, 0) : new float3(1, 0, 0);
            x = math.normalize(math.cross(t, z));
            y = math.cross(z, x);
        }

        [BurstCompile]
        public struct PartGenJob : IJob
        {
            [ReadOnly] public NativeArray<float> P;
            public int nPrim;
            public float e;
            public NativeList<float3> v0, vp;
            public NativeList<int> own;
            public NativeList<int3> tris;
            public NativeList<float> f;
            public NativeList<byte> soft;

            /// <summary>Surface of revolution about local +z from the profile in zs/rs (poles first and last).
            /// Emits local points through Emit(); returns the index of the first vertex.</summary>
            void Lathe(NativeList<float> zs, NativeList<float> rs, int n, int prim, float3 c, float3 ax, float3 ay, float3 az, float3 scale, int mode, float cut, bool flip)
            {
                int m = zs.Length, b0 = v0.Length;
                Emit(new float3(0, 0, zs[0]), prim, c, ax, ay, az, scale, mode, cut);
                for (int k = 1; k < m - 1; k++)
                    for (int j = 0; j < n; j++)
                    {
                        float ph = j * (2f * math.PI / n);
                        Emit(new float3(rs[k] * math.cos(ph), rs[k] * math.sin(ph), zs[k]), prim, c, ax, ay, az, scale, mode, cut);
                    }
                Emit(new float3(0, 0, zs[m - 1]), prim, c, ax, ay, az, scale, mode, cut);
                int last = v0.Length - 1;
                for (int j = 0; j < n; j++)
                {
                    int j1 = (j + 1) % n;
                    Tri(b0, b0 + 1 + j, b0 + 1 + j1, flip);
                    for (int k = 0; k < m - 3; k++)
                    {
                        int a = b0 + 1 + k * n, b = a + n;
                        Tri(a + j, b + j, b + j1, flip); Tri(a + j, b + j1, a + j1, flip);
                    }
                    int a2 = b0 + 1 + (m - 3) * n;
                    Tri(last, a2 + j1, a2 + j, flip);
                }
            }

            void Tri(int a, int b, int c, bool flip) => tris.Add(flip ? new int3(a, c, b) : new int3(a, b, c));

            // mode 0: frame axes (x, y, z) * uniform scale.x; mode 1: ellipsoid (scale = radii already permuted, axes = rotation rows)
            void Emit(float3 l, int prim, float3 c, float3 ax, float3 ay, float3 az, float3 scale, int mode, float cut)
            {
                float3 p = c + (l.x * scale.x) * ax + (l.y * scale.y) * ay + (l.z * scale.z) * az;
                if (mode == 2) p.y = math.max(p.y, cut);
                v0.Add(p); own.Add(prim);
            }

            static bool IsTube(in NativeArray<float> P, int i) => P[i * Np] == 1f && P[i * Np + 9] == 1f;

            float3 NodeAt(int k, int i0) => k <= 0 ? new float3(P[i0 * Np + 1], P[i0 * Np + 2], P[i0 * Np + 3])
                                                   : new float3(P[(i0 + k - 1) * Np + 4], P[(i0 + k - 1) * Np + 5], P[(i0 + k - 1) * Np + 6]);
            float RadAt(int k, int i0) => k <= 0 ? P[i0 * Np + 7] : P[(i0 + k - 1) * Np + 8];
            /// <summary>Node k's ring section (height, width factors): the rows on either side of it, averaged.</summary>
            float2 SecAt(int k, int i0, int m)
            {
                float h = k <= 0 ? P[i0 * Np + 10] : P[(i0 + k - 1) * Np + 11];
                h = math.max(0.05f, h);
                return new float2(h, 1f / h);
            }

            void Ring(float3 c, float3 T, float rad, float sy, float sz, int n, int prim)
            {
                float3 L = math.normalizesafe(math.cross(T, new float3(0, 1, 0)), new float3(0, 0, 1));
                float3 Vv = math.cross(L, T);
                for (int j = 0; j < n; j++)
                {
                    float ph = j * (2f * math.PI / n);
                    v0.Add(c + rad * (sy * math.cos(ph) * Vv + sz * math.sin(ph) * L)); own.Add(prim);
                }
            }

            /// <summary>The trunk as one tube: an elliptical ring at each spine node (and between them, along a smooth
            /// curve through the nodes), joined ring to ring, closed with a rounded cap at each end. One clean surface
            /// instead of a capsule per segment cut where they overlap; the snap then settles it on the blended field.</summary>
            void Tube(int i0, int i1)
            {
                int m = i1 - i0 + 1;                     // segments; nodes 0..m
                float rmax = 0f;
                for (int k = 0; k <= m; k++) { var sk = SecAt(k, i0, m); rmax = math.max(rmax, RadAt(k, i0) * math.max(sk.x, sk.y)); }
                int n = math.clamp((int)math.ceil(2f * math.PI * rmax / e), 8, MaxAround);
                float2 s0 = SecAt(0, i0, m), sm = SecAt(m, i0, m);
                int nc = math.max(2, n / 4);
                int b0 = v0.Length;
                float3 T0 = math.normalizesafe(NodeAt(1, i0) - NodeAt(0, i0), new float3(1, 0, 0));
                float3 Tm = math.normalizesafe(NodeAt(m, i0) - NodeAt(m - 1, i0), new float3(1, 0, 0));
                float r0 = RadAt(0, i0), rm = RadAt(m, i0);
                // rear pole and cap
                v0.Add(NodeAt(0, i0) - T0 * r0); own.Add(i0);
                int rings = 0;
                for (int q = nc - 1; q >= 1; q--)
                {
                    float be = q / (float)nc * math.PI * 0.5f;
                    Ring(NodeAt(0, i0) - T0 * r0 * math.sin(be), T0, r0 * math.cos(be), s0.x, s0.y, n, i0); rings++;
                }
                // along the spine: Catmull-Rom through the nodes, the girth eased between them
                for (int sgm = 0; sgm < m; sgm++)
                {
                    float3 p1 = NodeAt(sgm, i0), p2 = NodeAt(sgm + 1, i0);
                    float ra = RadAt(sgm, i0), rb = RadAt(sgm + 1, i0);
                    int ro = (i0 + sgm) * Np;
                    float ha = P[ro + 10], hb = P[ro + 11];
                    int side = math.clamp((int)math.ceil(math.length(p2 - p1) / e), 1, 8);
                    for (int q = 0; q < side; q++)
                    {
                        float u = q / (float)side, u2 = u * u, u3 = u2 * u;
                        float len = math.length(p2 - p1);
                        float3 da = new float3(P[ro + 16], P[ro + 17], 0), db = new float3(P[ro + 18], P[ro + 19], 0);
                        float3 c = (2f * u3 - 3f * u2 + 1f) * p1 + (u3 - 2f * u2 + u) * da * len + (-2f * u3 + 3f * u2) * p2 + (u3 - u2) * db * len;
                        float3 T = math.normalizesafe(math.lerp(da, db, u), T0);
                        float hh = math.max(0.05f, Hermite(ha, hb, P[ro + 14], P[ro + 15], u));
                        Ring(c, T, math.max(1e-4f, Hermite(ra, rb, P[ro + 12], P[ro + 13], u)), hh, 1f / hh, n, i0 + sgm); rings++;
                    }
                }
                Ring(NodeAt(m, i0), Tm, rm, sm.x, sm.y, n, i1); rings++;
                // front cap and pole
                for (int q = 1; q < nc; q++)
                {
                    float al = q / (float)nc * math.PI * 0.5f;
                    Ring(NodeAt(m, i0) + Tm * rm * math.sin(al), Tm, rm * math.cos(al), sm.x, sm.y, n, i1); rings++;
                }
                v0.Add(NodeAt(m, i0) + Tm * rm); own.Add(i1);
                int last = v0.Length - 1;
                for (int j = 0; j < n; j++)
                {
                    int j1 = (j + 1) % n;
                    Tri(b0, b0 + 1 + j1, b0 + 1 + j, false);
                    for (int k = 0; k < rings - 1; k++)
                    {
                        int a = b0 + 1 + k * n, b = a + n;
                        Tri(a + j, b + j1, b + j, false); Tri(a + j, a + j1, b + j1, false);
                    }
                    int a2 = b0 + 1 + (rings - 1) * n;
                    Tri(last, a2 + j, a2 + j1, false);
                }
            }

            public void Execute()
            {
                var zs = new NativeList<float>(64, Allocator.Temp); var rs = new NativeList<float>(64, Allocator.Temp);
                // the trunk tube (consecutive tube cones), built once as a whole
                int tb0 = -1, tb1 = -1;
                for (int i = 0; i < nPrim; i++)
                    if (IsTube(P, i)) { if (tb0 < 0) tb0 = i; else if (i != tb1 + 1) break; tb1 = i; }
                if (tb0 >= 0) Tube(tb0, tb1);
                for (int i = 0; i < nPrim; i++)
                {
                    int o = i * Np;
                    float t = P[o];
                    zs.Clear(); rs.Clear();
                    if (t == 3f) continue;           // paint: no shape
                    if (tb0 >= 0 && i >= tb0 && i <= tb1) continue;   // part of the tube
                    if (t == 1f)
                    {
                        // round cone a -> b
                        float3 a = new float3(P[o + 1], P[o + 2], P[o + 3]), b = new float3(P[o + 4], P[o + 5], P[o + 6]);
                        float r1 = P[o + 7], r2 = P[o + 8];
                        float L = math.length(b - a);
                        if (L < 1e-9f) { b = a + new float3(0, 1e-4f, 0); L = 1e-4f; }
                        int n = math.clamp((int)math.ceil(2f * math.PI * math.max(r1, r2) / e), 6, MaxAround);
                        int nc = math.max(2, n / 4);
                        int side = math.clamp((int)math.ceil(L / e), 1, 32);
                        for (int q = nc; q >= 0; q--) { float be = q / (float)nc * math.PI / 2; zs.Add(L + r2 * math.sin(be)); rs.Add(r2 * math.cos(be)); }
                        for (int q = 1; q < side; q++) { float f = 1f - q / (float)side; zs.Add(L * f); rs.Add(r1 + (r2 - r1) * f); }
                        for (int q = 0; q <= nc; q++) { float al = q / (float)nc * math.PI / 2; zs.Add(-r1 * math.sin(al)); rs.Add(r1 * math.cos(al)); }
                        Frame(b - a, out var x, out var y, out var z);
                        Lathe(zs, rs, n, i, a, x, y, z, new float3(1), 0, 0, false);
                        continue;
                    }
                    float3 c = new float3(P[o + 1], P[o + 2], P[o + 3]);
                    float3 radii = new float3(P[o + 9], P[o + 10], P[o + 11]);
                    float3 eye = new float3(P[o + 28], P[o + 29], P[o + 30]);
                    if ((int)P[o + 27] == CreatureShape.PatEye && math.length(eye) > 0.5f)
                    {
                        // eye: rings round the gaze, exactly at the iris and pupil edges
                        float rr = math.cmax(radii);
                        int n = math.clamp((int)math.ceil(2f * math.PI * rr / e * 1.5f), 16, MaxAround);
                        for (int k = 0; k < EyeRings; k++) { float zc = EyeRing(k); zs.Add(zc); rs.Add(math.sqrt(math.max(0f, 1f - zc * zc))); }
                        Frame(eye, out var x, out var y, out var z);
                        Lathe(zs, rs, n, i, c, x, y, z, new float3(rr), 0, 0, false);
                        continue;
                    }
                    // ellipsoid: a lathe around its longest axis (spine segments become neat tubes)
                    int ia = radii.x >= radii.y && radii.x >= radii.z ? 0 : radii.y >= radii.z ? 1 : 2;
                    int ib = (ia + 1) % 3, ic = (ia + 2) % 3;
                    float rmin = math.max(radii[ib], radii[ic]);
                    int na = math.clamp((int)math.ceil(2f * math.PI * rmin / e), 6, MaxAround);
                    int mm = math.clamp((int)math.ceil(math.PI * 0.5f * (radii[ia] + rmin) / e), 3, MaxAround / 2 + 2);
                    for (int k = 0; k <= mm; k++) { float th = k / (float)mm * math.PI; zs.Add(math.cos(th)); rs.Add(math.sin(th)); }
                    // rotation rows are the local axes in world space
                    float3 R0 = new float3(P[o + 12], P[o + 13], P[o + 14]), R1 = new float3(P[o + 15], P[o + 16], P[o + 17]), R2 = new float3(P[o + 18], P[o + 19], P[o + 20]);
                    float3 Ra = ia == 0 ? R0 : ia == 1 ? R1 : R2, Rb = ib == 0 ? R0 : ib == 1 ? R1 : R2, Rc = ic == 0 ? R0 : ic == 1 ? R1 : R2;
                    bool flip = math.determinant(new float3x3(R0, R1, R2)) < 0;
                    Lathe(zs, rs, na, i, c, Rb, Rc, Ra, new float3(radii[ib], radii[ic], radii[ia]), t == 2f ? 2 : 1, P[o + 31], flip);
                }
                vp.ResizeUninitialized(v0.Length);
                for (int k = 0; k < v0.Length; k++) vp[k] = v0[k];
                f.ResizeUninitialized(v0.Length); soft.ResizeUninitialized(v0.Length);
                zs.Dispose(); rs.Dispose();
            }
        }

        /// <summary>Snap vertices onto the group's blended surface.</summary>
        [BurstCompile]
        public struct ProjectJob : IJobParallelForDefer
        {
            [ReadOnly] public NativeArray<float> P;
            public int nPrim;
            public float e;
            [NativeDisableParallelForRestriction] public NativeArray<float3> vp;

            public void Execute(int v)
            {
                float3 p = vp[v];
                for (int it = 0; it < 10; it++)
                {
                    float d = MapD(P, nPrim, p);
                    if (math.abs(d) < e * 0.01f) break;
                    p -= Normal(P, nPrim, p, e * 0.25f) * math.clamp(d, -e, e);
                }
                vp[v] = p;
            }
        }

        /// <summary>How far each vertex is inside its own primitive's territory (d_own - d_nearest_other; the seam
        /// is where it is 0), and whether that seam is soft (both blend: overlap a little so no crack shows) or hard
        /// (an eye against its lid: cut exactly so neither pokes through).</summary>
        [BurstCompile]
        public struct MarginJob : IJobParallelForDefer
        {
            [ReadOnly] public NativeArray<float> P;
            public int nPrim;
            [ReadOnly] public NativeArray<float3> vp;
            [ReadOnly] public NativeArray<int> own;
            [NativeDisableParallelForRestriction] public NativeArray<float> f;
            [NativeDisableParallelForRestriction] public NativeArray<byte> soft;

            public void Execute(int v)
            {
                float3 p = vp[v];
                int o = own[v];
                // a tube vertex belongs to the whole tube: its own distance is to the nearest node segment, and the
                // other segments are no seam to it
                bool tube = P[o * Np] == 1f && P[o * Np + 9] == 1f;
                float dOwn = PrimD(P, o, p), dm = 1e9f; int im = -1;
                if (tube)
                    for (int i = 0; i < nPrim; i++)
                        if (P[i * Np] == 1f && P[i * Np + 9] == 1f) dOwn = math.min(dOwn, PrimD(P, i, p));
                for (int i = 0; i < nPrim; i++)
                {
                    if (i == o) continue;
                    if (tube && P[i * Np] == 1f && P[i * Np + 9] == 1f) continue;
                    int q = i * Np;
                    float bd = math.length(p - new float3(P[q + 32], P[q + 33], P[q + 34])) - P[q + 35];
                    if (bd > dm) continue;
                    float di = PrimD(P, i, p);
                    if (di < dm) { dm = di; im = i; }
                }
                f[v] = dOwn - dm;
                bool s = im >= 0 && P[o * Np + 21] > 0f && P[im * Np + 21] > 0f
                         && (int)P[o * Np + 27] != CreatureShape.PatEye && (int)P[im * Np + 27] != CreatureShape.PatEye;
                soft[v] = (byte)(s ? 1 : 0);
            }
        }

        /// <summary>Cut every triangle exactly along the seam instead of keeping or dropping it whole, so two
        /// neighbouring parts end on the same smooth curve. Cut points are shared along each edge.</summary>
        [BurstCompile]
        public struct ClipJob : IJob
        {
            public float e;
            public NativeList<float3> vp, v0;
            public NativeList<int> own;
            [ReadOnly] public NativeArray<float> f;
            [ReadOnly] public NativeArray<byte> soft;
            [ReadOnly] public NativeArray<int3> rawTris;
            public NativeList<int3> outTris;
            public NativeList<byte> keep;
            public NativeReference<int> baseNew;

            public void Execute()
            {
                int n0 = vp.Length;
                baseNew.Value = n0;
                var g = new NativeArray<float>(n0, Allocator.Temp);
                for (int i = 0; i < n0; i++) g[i] = f[i] - (soft[i] != 0 ? 0.25f : 0.02f) * e;
                var cache = new NativeParallelHashMap<long, int>(1024, Allocator.Temp);
                var poly = new NativeList<int>(8, Allocator.Temp);
                for (int t = 0; t < rawTris.Length; t++)
                {
                    int3 tr = rawTris[t];
                    bool ia = g[tr.x] <= 0, ib = g[tr.y] <= 0, ic = g[tr.z] <= 0;
                    int cnt = (ia ? 1 : 0) + (ib ? 1 : 0) + (ic ? 1 : 0);
                    if (cnt == 3) { outTris.Add(tr); continue; }
                    if (cnt == 0) continue;
                    poly.Clear();
                    for (int k = 0; k < 3; k++)
                    {
                        int a = tr[k], b = tr[(k + 1) % 3];
                        bool ina = g[a] <= 0, inb = g[b] <= 0;
                        if (ina) poly.Add(a);
                        if (ina != inb)
                        {
                            long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                            if (!cache.TryGetValue(key, out int idx))
                            {
                                float s = -g[a] / (g[b] - g[a]);
                                idx = vp.Length;
                                vp.Add(math.lerp(vp[a], vp[b], s)); v0.Add(math.lerp(v0[a], v0[b], s)); own.Add(own[a]);
                                cache.Add(key, idx);
                            }
                            poly.Add(idx);
                        }
                    }
                    for (int k = 1; k < poly.Length - 1; k++) outTris.Add(new int3(poly[0], poly[k], poly[k + 1]));
                }
                keep.Resize(outTris.Length, NativeArrayOptions.ClearMemory);
                g.Dispose(); cache.Dispose(); poly.Dispose();
            }
        }

        /// <summary>Snap the new cut points onto the blended surface.</summary>
        [BurstCompile]
        public struct ProjectNewJob : IJob
        {
            [ReadOnly] public NativeArray<float> P;
            public int nPrim;
            public float e;
            public NativeList<float3> vp;
            [ReadOnly] public NativeReference<int> baseNew;

            public void Execute()
            {
                for (int v = baseNew.Value; v < vp.Length; v++)
                {
                    float3 p = vp[v];
                    for (int it = 0; it < 10; it++)
                    {
                        float d = MapD(P, nPrim, p);
                        if (math.abs(d) < e * 0.01f) break;
                        p -= Normal(P, nPrim, p, e * 0.25f) * math.clamp(d, -e, e);
                    }
                    vp[v] = p;
                }
            }
        }

        /// <summary>Drop triangles the snap stretched badly; turn every triangle to face out of the surface.</summary>
        [BurstCompile]
        public struct FinishJob : IJobParallelForDefer
        {
            [ReadOnly] public NativeArray<float> P;
            public int nPrim;
            public float e;
            [ReadOnly] public NativeArray<float3> vp, v0;
            [NativeDisableParallelForRestriction] public NativeArray<int3> tris;
            [NativeDisableParallelForRestriction] public NativeArray<byte> keep;

            public void Execute(int t)
            {
                int3 tr = tris[t];
                float3 a = vp[tr.x], b = vp[tr.y], c = vp[tr.z];
                keep[t] = 0;
                if (math.length(a - b) > 2.5f * math.length(v0[tr.x] - v0[tr.y]) + e) return;
                if (math.length(b - c) > 2.5f * math.length(v0[tr.y] - v0[tr.z]) + e) return;
                if (math.length(c - a) > 2.5f * math.length(v0[tr.z] - v0[tr.x]) + e) return;
                keep[t] = 1;
                if (math.dot(math.cross(b - a, c - a), Normal(P, nPrim, (a + b + c) / 3f, e * 0.25f)) < 0) tris[t] = new int3(tr.x, tr.z, tr.y);
            }
        }

        /// <summary>Drop hidden triangles and unused vertices; the final lists the later jobs fill in.</summary>
        [BurstCompile]
        public struct CompactJob : IJob
        {
            [ReadOnly] public NativeArray<float3> vp;
            [ReadOnly] public NativeArray<int> own;
            [ReadOnly] public NativeArray<int3> tris;
            [ReadOnly] public NativeArray<byte> keep;
            public NativeList<float3> verts, normals, joinN;
            public NativeList<int> outOwn, outTris;
            public NativeList<float> joinW;
            public NativeList<Color32> colours;
            public NativeList<float4> skinUV, surfUV;

            public void Execute()
            {
                var remap = new NativeArray<int>(vp.Length, Allocator.Temp);
                for (int i = 0; i < remap.Length; i++) remap[i] = -1;
                for (int t = 0; t < tris.Length; t++)
                {
                    if (keep[t] == 0) continue;
                    int3 tr = tris[t];
                    for (int k = 0; k < 3; k++)
                    {
                        int v = tr[k];
                        if (remap[v] < 0) { remap[v] = verts.Length; verts.Add(vp[v]); outOwn.Add(own[v]); }
                        outTris.Add(remap[v]);
                    }
                }
                normals.ResizeUninitialized(verts.Length);
                colours.ResizeUninitialized(verts.Length);
                joinN.Resize(verts.Length, NativeArrayOptions.ClearMemory);
                joinW.Resize(verts.Length, NativeArrayOptions.ClearMemory);
                skinUV.Resize(verts.Length, NativeArrayOptions.ClearMemory);
                surfUV.Resize(verts.Length, NativeArrayOptions.ClearMemory);
                remap.Dispose();
            }
        }

        static float SminD(in NativeArray<float> A, int na, in NativeArray<float> B, int nb, float k, float3 p)
        {
            float da = MapD(A, na, p), db = MapD(B, nb, p);
            float h = math.saturate(0.5f + 0.5f * (db - da) / k);
            return db * (1 - h) + da * h - k * h * (1f - h);
        }

        static float3 SminNormal(in NativeArray<float> A, int na, in NativeArray<float> B, int nb, float k, float3 p, float ex)
        {
            float3 gr = new float3(
                SminD(A, na, B, nb, k, p + new float3(ex, 0, 0)) - SminD(A, na, B, nb, k, p - new float3(ex, 0, 0)),
                SminD(A, na, B, nb, k, p + new float3(0, ex, 0)) - SminD(A, na, B, nb, k, p - new float3(0, ex, 0)),
                SminD(A, na, B, nb, k, p + new float3(0, 0, ex)) - SminD(A, na, B, nb, k, p - new float3(0, 0, ex)));
            return gr / (math.length(gr) + 1e-12f);
        }

        /// <summary>Where a part meets its neighbour group (a tail and the body): vertices just outside the
        /// neighbour slide onto a smooth fillet between the two and take its normals; joinW says how much of the
        /// neighbour's skin colour they take (1 at its surface).</summary>
        [BurstCompile]
        public struct JoinJob : IJobParallelForDefer
        {
            [ReadOnly] public NativeArray<float> P, ctx;
            public int nPrim, nCtx;
            public float k, e;
            [NativeDisableParallelForRestriction] public NativeArray<float3> verts, joinN;
            [NativeDisableParallelForRestriction] public NativeArray<float> joinW;

            public void Execute(int v)
            {
                joinW[v] = 0;
                if (nCtx == 0) return;
                float3 p = verts[v];
                float db = MapD(ctx, nCtx, p);
                if (db > 2f * k || db < -0.5f * k) return;
                if (db > 0f)
                {
                    for (int it = 0; it < 8; it++)
                    {
                        float d = SminD(P, nPrim, ctx, nCtx, k, p);
                        if (math.abs(d) < e * 0.01f) break;
                        p -= SminNormal(P, nPrim, ctx, nCtx, k, p, e * 0.25f) * math.clamp(d, -e, e);
                    }
                    verts[v] = p;
                }
                joinN[v] = SminNormal(P, nPrim, ctx, nCtx, k, p, e * 0.25f);
                float t = math.saturate(1f - MapD(ctx, nCtx, p) / k);
                joinW[v] = t * t * (3f - 2f * t);
            }
        }

        // ------------------------------------------------------------ grid mesher jobs (the old way, kept for comparison)
        [BurstCompile]
        public struct FieldJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float> P;
            public int nPrim, nx, ny, nz;
            public float3 origin;
            public float h;
            [NativeDisableParallelForRestriction] public NativeArray<float> F;

            public void Execute(int i)
            {
                for (int j = 0; j < ny; j++)
                    for (int k = 0; k < nz; k++)
                        F[(i * ny + j) * nz + k] = MapD(P, nPrim, origin + new float3(i, j, k) * h);
            }
        }

        [BurstCompile]
        public struct NetsJob : IJob
        {
            [ReadOnly] public NativeArray<float> F;
            public int nx, ny, nz;
            public float3 origin;
            public float h;
            public NativeArray<int> vid;
            public NativeList<float3> verts;
            public NativeList<int> tris;
            public NativeList<float3> normals;
            public NativeList<Color32> colours;

            int Idx(int i, int j, int k) => (i * ny + j) * nz + k;

            public void Execute()
            {
                // one vertex per cell the surface passes through: mean of the edge crossings
                for (int i = 0; i < nx - 1; i++)
                    for (int j = 0; j < ny - 1; j++)
                        for (int k = 0; k < nz - 1; k++)
                        {
                            int inside = 0;
                            for (int c = 0; c < 8; c++)
                                if (F[Idx(i + (c & 1), j + ((c >> 1) & 1), k + ((c >> 2) & 1))] < 0) inside++;
                            int id = Idx(i, j, k);
                            if (inside == 0 || inside == 8) { vid[id] = -1; continue; }
                            float3 sum = 0; int cnt = 0;
                            for (int e = 0; e < 12; e++)
                            {
                                int ax = e / 4, a = e % 4;
                                int3 p0, p1;
                                if (ax == 0) { p0 = new int3(0, a & 1, a >> 1); p1 = new int3(1, a & 1, a >> 1); }
                                else if (ax == 1) { p0 = new int3(a & 1, 0, a >> 1); p1 = new int3(a & 1, 1, a >> 1); }
                                else { p0 = new int3(a & 1, a >> 1, 0); p1 = new int3(a & 1, a >> 1, 1); }
                                float f0 = F[Idx(i + p0.x, j + p0.y, k + p0.z)], f1 = F[Idx(i + p1.x, j + p1.y, k + p1.z)];
                                if ((f0 < 0) != (f1 < 0))
                                {
                                    float t = f0 / (f0 - f1);
                                    sum += (float3)p0 + (float3)(p1 - p0) * t;
                                    cnt++;
                                }
                            }
                            vid[id] = verts.Length;
                            verts.Add(origin + (new float3(i, j, k) + sum / cnt) * h);
                        }
                // one quad per grid edge the surface crosses, joining the 4 cells around it
                for (int i = 0; i < nx - 1; i++)
                    for (int j = 0; j < ny - 1; j++)
                        for (int k = 0; k < nz - 1; k++)
                        {
                            float f0 = F[Idx(i, j, k)];
                            for (int ax = 0; ax < 3; ax++)
                            {
                                float f1; int a, b, c, d;
                                if (ax == 0)
                                {
                                    if (j == 0 || k == 0) continue;
                                    f1 = F[Idx(i + 1, j, k)];
                                    a = vid[Idx(i, j - 1, k - 1)]; b = vid[Idx(i, j, k - 1)]; c = vid[Idx(i, j, k)]; d = vid[Idx(i, j - 1, k)];
                                }
                                else if (ax == 1)
                                {
                                    if (i == 0 || k == 0) continue;
                                    f1 = F[Idx(i, j + 1, k)];
                                    a = vid[Idx(i - 1, j, k - 1)]; b = vid[Idx(i - 1, j, k)]; c = vid[Idx(i, j, k)]; d = vid[Idx(i, j, k - 1)];
                                }
                                else
                                {
                                    if (i == 0 || j == 0) continue;
                                    f1 = F[Idx(i, j, k + 1)];
                                    a = vid[Idx(i - 1, j - 1, k)]; b = vid[Idx(i, j - 1, k)]; c = vid[Idx(i, j, k)]; d = vid[Idx(i - 1, j, k)];
                                }
                                if ((f0 < 0) == (f1 < 0) || a < 0 || b < 0 || c < 0 || d < 0) continue;
                                if (f0 < 0) { tris.Add(a); tris.Add(b); tris.Add(c); tris.Add(a); tris.Add(c); tris.Add(d); }
                                else { tris.Add(a); tris.Add(c); tris.Add(b); tris.Add(a); tris.Add(d); tris.Add(c); }
                            }
                        }
                // gentle Laplacian smoothing (evens out the grid-aligned spacing before snapping)
                int nv = verts.Length;
                var acc = new NativeArray<float3>(nv, Allocator.Temp);
                var cntv = new NativeArray<int>(nv, Allocator.Temp);
                for (int t = 0; t < tris.Length; t += 3)
                    for (int e = 0; e < 3; e++)
                    {
                        int a = tris[t + e], b = tris[t + (e + 1) % 3];
                        acc[a] += verts[b]; acc[b] += verts[a]; cntv[a]++; cntv[b]++;
                    }
                for (int v = 0; v < nv; v++)
                    if (cntv[v] > 0) verts[v] += (acc[v] / cntv[v] - verts[v]) * 0.5f;
                acc.Dispose(); cntv.Dispose();
                normals.Resize(nv, NativeArrayOptions.UninitializedMemory);
                colours.Resize(nv, NativeArrayOptions.UninitializedMemory);
            }
        }

        /// <summary>Linear colour (xyz) and glow (w) of the surface at p, with the same patterns as mesh.py.
        /// ownIdx: the primitive the vertex belongs to (-1 if unknown), so skin beside an eye stays skin.</summary>
        static float4 Surface(in NativeArray<float> P, int nPrim, float3 p, float3 n, int ownIdx, float sc, float spotAmt, float3 spotCol, float seed)
            => Surface(P, nPrim, p, n, ownIdx, sc, spotAmt, spotCol, seed, out _, out _);

        static float4 Surface(in NativeArray<float> P, int nPrim, float3 p, float3 n, int ownIdx, float sc, float spotAmt, float3 spotCol, float seed, out int patOut, out float specOut)
        {
            MapMat(P, nPrim, p, out float3 c, out float emit, out int pat, out int dom);
            if (ownIdx >= 0 && ownIdx < nPrim)
            {
                int oo = ownIdx * Np;
                if (ownIdx != dom && (pat == CreatureShape.PatEye || (int)P[oo + 27] == CreatureShape.PatEye))
                {
                    dom = ownIdx; pat = (int)P[oo + 27]; c = new float3(P[oo + 22], P[oo + 23], P[oo + 24]); emit = P[oo + 26];
                }
            }
            double hx = p.x, hy = p.y, hz = p.z;
            if (pat == CreatureShape.PatSkin)
            {
                double q = 4.0 / sc;
                float nse = VNoise(hx * q + seed, hy * q, hz * q) * 0.65f + VNoise(hx * q * 2.3, hy * q * 2.3 + seed, hz * q * 2.3) * 0.35f;
                float s = math.saturate((nse - (0.62f - 0.12f * spotAmt)) * 16f) * spotAmt;
                c = c * (1 - s) + spotCol * s;
                float bel = math.saturate(-n.y * 1.6f - 0.1f) * 0.55f;
                c += (1 - c) * bel * new float3(0.7f, 0.7f, 0.6f);
            }
            else if (pat == CreatureShape.PatWarn)
            {
                // poison skin: bright warning stripes
                double q = 4.0 / sc;
                float nse = VNoise(hx * q + seed, hy * q, hz * q);
                float band = (float)math.sin((hx * q * 1.7 + nse * 2.5) * 3.0);
                int o = dom * Np;
                float w = math.saturate((band - 0.15f) * 4f) * P[o + 31];
                w *= math.lerp(0.25f, 1f, math.smoothstep(-0.6f, 0.4f, n.y));   // brightest over the back, faint on the belly (CreatureCoat)
                c = c * (1 - w) + new float3(P[o + 28], P[o + 29], P[o + 30]) * w;
                float bel = math.saturate(-n.y * 1.6f - 0.1f) * 0.45f;
                c += (1 - c) * bel * new float3(0.7f, 0.7f, 0.6f);
            }
            else if (pat == CreatureShape.PatShell)
            {
                double q = 5.0 / sc;
                float gro = 1f - math.min(1f, VoronoiEdge(hx * q, hy * q, hz * q) * 6f);
                c *= 1 - 0.6f * gro;
            }
            else if (pat == CreatureShape.PatEye)
            {
                int o = dom * Np;
                float3 e = new float3(P[o + 28], P[o + 29], P[o + 30]);
                float3 dd = p - new float3(P[o + 1], P[o + 2], P[o + 3]);
                float3 dn = dd / (math.length(dd) + 1e-9f);
                float cs = math.dot(dn, e);
                // a sliver of warm white, a big iris (60 degrees round the gaze) framed by a dark ring, with faint fibres
                // and darkening toward the pupil; the pupil round, a slit (hunters) or a bar (grazers)
                float3 up = new float3(0, 1, 0) - e * e.y;
                up = math.lengthsq(up) > 1e-4f ? math.normalize(up) : new float3(1, 0, 0);
                float3 sd = math.cross(e, up);
                float pu = math.dot(dn, up), pv = math.dot(dn, sd);
                float style = P[o + 31];
                float sx = style > 0.5f && style < 1.5f ? 0.3f : style > 1.5f ? 1.45f : 1f;     // across
                float sy = style > 0.5f && style < 1.5f ? 1.2f : style > 1.5f ? 0.38f : 1f;     // up and down
                float pr = math.sqrt((pv / sx) * (pv / sx) + (pu / sy) * (pu / sy));
                // (the CG look: a clear ring of white round a smaller iris, so the eye reads at a distance)
                float iris = math.saturate((cs - 0.7f) * 45f);
                float pupil = math.saturate((0.36f - pr) * 30f) * iris;
                float limbal = math.saturate(1f - math.abs(cs - 0.725f) * 22f) * 0.6f;
                float3 irisCol = new float3(P[o + 22], P[o + 23], P[o + 24]);
                float fib = 0.88f + 0.12f * math.sin(math.atan2(pu, pv) * 15f);
                float3 irisC = math.lerp(irisCol * 1.15f, irisCol * 0.6f, math.saturate((cs - 0.78f) / 0.2f)) * fib;
                c = math.lerp(new float3(0.9f, 0.88f, 0.83f), irisC, iris) * (1 - limbal);
                c = math.lerp(c, new float3(0.012f, 0.012f, 0.018f), pupil);
            }
            else if (pat == CreatureShape.PatLeaf)
            {
                double q = 6.0 / sc;
                float vv = VNoise(hx * q, hy * q, hz * q);
                c *= new float3(0.8f + 0.4f * vv, 0.85f + 0.3f * vv, 0.8f + 0.4f * vv);
            }
            else if (pat == CreatureShape.PatMembrane)
            {
                double q = 7.0 / sc;
                float vein = 1f - math.min(1f, VoronoiEdge(hx * q, hy * q, hz * q) * 10f);
                c *= 1 - 0.35f * vein;
            }
            patOut = pat;
            specOut = P[dom * Np + 25];
            return new float4(c, emit);
        }

        [BurstCompile]
        public struct ShadeJob : IJobParallelForDefer
        {
            [ReadOnly] public NativeArray<float> P, ctx;
            public int nPrim, nCtx;
            public float h, sc, spotAmt, seed;
            public float3 spotCol;
            [NativeDisableParallelForRestriction] public NativeArray<float3> verts;
            [NativeDisableParallelForRestriction] public NativeArray<float3> normals;
            [NativeDisableParallelForRestriction] public NativeArray<Color32> colours;
            [ReadOnly] public NativeArray<int> own;          // the primitive each vertex belongs to
            [ReadOnly] public NativeArray<float> joinW;      // how much of the neighbour group's skin (JoinJob)
            [ReadOnly] public NativeArray<float3> joinN;
            public int snapIters;
            public float4 skin;                              // skin texture mix (scales, fur, feathers, lizard)
            [NativeDisableParallelForRestriction] public NativeArray<float4> skinUV;
            // the CG skin (Inspo/STYLE.md 11): x cavity (SDF ambient occlusion: 0 deep in a crease .. 1 open), y the
            // primitive's spec (teeth, horn and claws are high), z its pattern; the spots are painted per pixel from
            // the body's spot colour (UV3) instead of baked into the vertex colour here
            [NativeDisableParallelForRestriction] public NativeArray<float4> surfUV;
            public bool pixelSpots;
            public int cavitySteps;

            public void Execute(int v)
            {
                float3 p = verts[v];
                for (int it = 0; it < snapIters; it++)
                {
                    float d = MapD(P, nPrim, p);
                    if (math.abs(d) < h * 0.01f) break;
                    p -= Normal(P, nPrim, p, h * 0.25f) * math.clamp(d, -h, h);
                }
                verts[v] = p;
                float w = v < joinW.Length ? joinW[v] : 0f;
                float3 n = w > 0f ? joinN[v] : Normal(P, nPrim, p, h * 0.5f);
                normals[v] = n;
                float sa = pixelSpots ? 0f : spotAmt;
                float4 a = Surface(P, nPrim, p, n, v < own.Length ? own[v] : -1, sc, sa, spotCol, seed, out int pat, out float spec);
                if (v < surfUV.Length)
                {
                    // cavity: how far the field closes in along the normal over a few steps out (soft creases where the
                    // head meets the neck, legs meet the body, round the eyes and under the jaw); the neighbour group
                    // (ctx) counts too, so the seams between groups darken as well
                    float aoR = 0.32f * sc, occ = 0f;
                    for (int k = 1; k <= cavitySteps; k++)
                    {
                        float hh = aoR * k / cavitySteps;
                        float3 q = p + n * hh;
                        float d = MapD(P, nPrim, q);
                        if (nCtx > 0) d = math.min(d, MapD(ctx, nCtx, q));
                        occ += math.max(0f, hh - d) / aoR / k * (5f / cavitySteps);
                    }
                    surfUV[v] = new float4(math.saturate(1f - 2.6f * occ), spec, pat, 0f);
                }
                // only skin gets the skin texture (not eyes, horns, teeth, shell, membranes or leaves)
                if (v < skinUV.Length) skinUV[v] = pat == CreatureShape.PatSkin || pat == CreatureShape.PatWarn ? skin : float4.zero;
                // linear -> sRGB for the vertex colour; alpha carries glow
                float3 srgb = math.pow(math.saturate(a.xyz), 1f / 2.2f);
                float emit = a.w;
                if (w > 0f && nCtx > 0)
                {
                    float4 b = Surface(ctx, nCtx, p, n, -1, sc, sa, spotCol, seed);
                    srgb = math.lerp(srgb, math.pow(math.saturate(b.xyz), 1f / 2.2f), w);
                }
                colours[v] = new Color32((byte)(srgb.x * 255f), (byte)(srgb.y * 255f), (byte)(srgb.z * 255f), (byte)(math.saturate(emit / 3f) * 255f));
            }
        }
    }
}
