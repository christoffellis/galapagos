using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace PlanetForge
{
    /// <summary>GPU particle layout; must match `Particle` in ForgeSim.compute and the render shaders (64 bytes).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct GpuParticle
    {
        public Vector3 pos; public float radius;
        public Vector3 vel; public float mass;
        public float temp; public float comp; public uint albedo; public uint flags;   // flags: bit0 alive, 8-11 bonds, 16+ body
    }

    /// <summary>Material model from composition (0 volatiles .. 0.3-0.7 rock .. 1 iron). Mirrored in ForgeCommon.hlsl.</summary>
    public static class Materials
    {
        static float Sat(float v) => Mathf.Clamp01(v);
        public static float Melt(float c) => Mathf.Lerp(273f, 1350f, Sat(c * 4f)) + 450f * Sat((c - 0.25f) / 0.75f);
        public static float Vapor(float c) => Mathf.Lerp(373f, 3200f, Sat(c * 4f)) + 1300f * Sat((c - 0.25f) / 0.75f);
        public static float HeatCap(float c) => c < 0.5f ? Mathf.Lerp(4f, 1f, c * 2f) : Mathf.Lerp(1f, 0.5f, (c - 0.5f) * 2f);
        public static float Density(float c) => Mathf.Lerp(1f, 3f, Sat(c * 2f)) + 4.8f * Sat((c - 0.5f) * 2f);
    }

    public sealed class BuildResult
    {
        public GpuParticle[] particles;
        public int[] bonds;                 // BondSlots per particle, -1 = empty
        public Vector4[] anchors;           // material coordinates: where each particle sat in its body (texture space)
        public int count;
        public float particleRadius;
        public float domainSize;            // gravity / shadow volume cube edge, centred on the origin
        public int bodyCount;
        public readonly List<string> errors = new List<string>();
        public float buildMs;
    }

    public static class PlanetBuilder
    {
        public const int BondSlots = 12;
        const float FccPacking = 0.7405f;

        sealed class Instance
        {
            public PlanetSpec spec;
            public Formula shape, material, heat, tint;
            public float R;
            public Vector3 center, vel;
            public Quaternion rot;
            public float seed;
            public bool swarm;
            public int tableW, tableH;
            public float[] table;            // surface height h over (lon, lat)
            public float hMax;
            public float volume;
            public int first, count;          // particle range
            public float mass;
        }

        struct Candidate { public Vector3 q; public int inst; public bool water; }

        // ------------------------------------------------------------------------------------------------ public API

        public static BuildResult Build(List<PlanetSpec> specs, ForgeSettings s)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var res = new BuildResult();
            var inst = new List<Instance>();

            // 1. compile and lay out the instances
            for (int si = 0; si < specs.Count; si++)
            {
                var sp = specs[si];
                var f = new[] { Formula.Compile(sp.shape), Formula.Compile(sp.material), Formula.Compile(sp.heat), Formula.Compile(sp.tint) };
                string[] label = { "shape", "material", "heat", "tint" };
                bool bad = false;
                for (int k = 0; k < 4; k++) if (!f[k].ok) { res.errors.Add($"{sp.name} {label[k]}: {f[k].error}"); bad = true; }
                if (bad) continue;

                var rng = new System.Random(sp.seed * 7919 + si);
                int copies = Mathf.Max(1, sp.copies);
                for (int c = 0; c < copies; c++)
                {
                    var I = new Instance { spec = sp, shape = f[0], material = f[1], heat = f[2], tint = f[3], seed = sp.seed + c * 13.7f };
                    I.swarm = copies > 1;
                    I.R = Mathf.Max(0.5f, sp.radius * (I.swarm ? 1f - sp.sizeJitter * (float)rng.NextDouble() : 1f));
                    I.rot = RandomRotation(rng);
                    I.center = sp.position;
                    if (I.swarm)
                    {
                        float a = (float)(rng.NextDouble() * Math.PI * 2);
                        float d = sp.scatter * Mathf.Sqrt(Mathf.Lerp(0.04f, 1f, (float)rng.NextDouble()));
                        float yJ = (float)(rng.NextDouble() * 2 - 1) * 0.05f * sp.scatter;
                        I.center += new Vector3(Mathf.Cos(a) * d, yJ, Mathf.Sin(a) * d);
                    }
                    I.vel = sp.velocity;
                    inst.Add(I);
                }
            }
            if (inst.Count == 0) { res.errors.Add("nothing to build"); return Finish(res, sw, null, 0, 0.5f); }

            // 2. surface tables (height mode) and volumes, in parallel per instance
            Parallel.For(0, inst.Count, () => new FormulaContext(), (k, _, ctx) => { Survey(inst[k], ctx); return ctx; }, _ => { });

            double vol = 0; foreach (var I in inst) vol += I.volume;
            float r = Mathf.Max(0.22f, Mathf.Pow((float)(FccPacking * vol / (Mathf.Max(1000, s.particleBudget) * 4.18879)), 1f / 3f));

            // 3. lattice candidates inside each body
            var cands = new List<Candidate>(s.particleBudget + 1024);
            for (int k = 0; k < inst.Count; k++)
            {
                inst[k].first = cands.Count;
                Lattice(inst[k], k, r, cands);
                inst[k].count = cands.Count - inst[k].first;
            }
            int n = cands.Count;

            // 4. evaluate material / heat / tint per particle, in parallel
            var P = new GpuParticle[n];
            var anchors = new Vector4[n];
            Parallel.For(0, n, () => new FormulaContext(), (i, _, ctx) =>
            {
                var c = cands[i];
                P[i] = MakeParticle(inst[c.inst], c, r, ctx, c.inst);
                anchors[i] = Anchor(c.q, inst[c.inst].seed, c.water);
                return ctx;
            }, _ => { });
            res.anchors = anchors;

            // 5. masses, swarm orbits, spin
            foreach (var I in inst) { double m = 0; for (int i = I.first; i < I.first + I.count; i++) m += P[i].mass; I.mass = (float)m; }
            foreach (var I in inst)
            {
                if (!I.swarm) continue;
                // enclosed mass: non-swarm bodies sitting at the swarm's centre plus the swarm inside this radius
                float central = 0f, swarmMass = 0f, scatter = Mathf.Max(1f, I.spec.scatter);
                foreach (var J in inst)
                {
                    if (!J.swarm && (J.center - I.spec.position).sqrMagnitude < 4f) central += J.mass;
                    if (J.swarm && J.spec == I.spec) swarmMass += J.mass;
                }
                Vector3 off = I.center - I.spec.position; off.y = 0;
                float d = Mathf.Max(1f, off.magnitude);
                float menc = central + swarmMass * Mathf.Clamp01(d * d / (scatter * scatter));
                float v = Mathf.Sqrt(s.gravity * menc / d);
                Vector3 dir = Vector3.Cross(Vector3.up, off / d);
                I.vel += dir * v * Mathf.Lerp(0.92f, 1.04f, Frac(I.seed * 0.37f));
            }
            for (int k = 0; k < inst.Count; k++)
            {
                var I = inst[k];
                for (int i = I.first; i < I.first + I.count; i++)
                    P[i].vel = I.vel + Vector3.Cross(I.spec.spin, P[i].pos - I.center);
            }

            // 6. recentre on the centre of mass, at rest
            double M = 0; Vector3 cm = Vector3.zero, cv = Vector3.zero;
            for (int i = 0; i < n; i++) { M += P[i].mass; cm += P[i].pos * P[i].mass; cv += P[i].vel * P[i].mass; }
            if (M > 0) { cm /= (float)M; cv /= (float)M; }
            float rb = 10f;
            for (int i = 0; i < n; i++) { P[i].pos -= cm; P[i].vel -= cv; rb = Mathf.Max(rb, P[i].pos.magnitude); }

            // 7. bonds between lattice neighbours of each body (solid-solid only)
            var bonds = new int[n * BondSlots];
            for (int i = 0; i < bonds.Length; i++) bonds[i] = -1;
            foreach (var I in inst) BondBody(P, bonds, I.first, I.count, r);

            res.bodyCount = inst.Count;
            return Finish(res, sw, P, n, r, bonds, Mathf.Max(160f, rb * 3f));
        }

        /// <summary>Material coordinates of a particle: its offset in its body plus a per-body shift (w = 1 water).</summary>
        static Vector4 Anchor(Vector3 q, float seed, bool water)
        {
            var o = new Vector3(Frac(seed * 0.1373f), Frac(seed * 0.7191f), Frac(seed * 0.3317f)) * 997f;
            var a = q + o;
            return new Vector4(a.x, a.y, a.z, water ? 1f : 0f);
        }

        /// <summary>A bonded ball of particles (a projectile) with the given particle radius; positions are absolute.</summary>
        public static (GpuParticle[] p, int[] bonds, Vector4[] anchors) Ball(float radius, float r, Vector3 pos, Vector3 vel, float comp, float temp, Color colour, uint body)
        {
            var I = new Instance { R = radius, rot = Quaternion.identity, hMax = 0 };
            var cands = new List<Candidate>();
            Lattice(I, 0, r, cands, sphereOnly: true);
            var P = new GpuParticle[cands.Count];
            Color sc = colour;
            for (int i = 0; i < P.Length; i++)
            {
                float m = Materials.Density(comp) * 4.18879f * r * r * r;
                P[i] = new GpuParticle
                {
                    pos = pos + cands[i].q, radius = r, vel = vel, mass = m, temp = temp, comp = comp,
                    albedo = Pack(sc * (0.9f + 0.2f * Frac(i * 0.618f))), flags = 1u | (body << 16),
                };
            }
            var bonds = new int[P.Length * BondSlots];
            for (int i = 0; i < bonds.Length; i++) bonds[i] = -1;
            BondBody(P, bonds, 0, P.Length, r);
            var anc = new Vector4[P.Length];
            float seed = UnityEngine.Random.value * 1000f;
            for (int i = 0; i < P.Length; i++) anc[i] = Anchor(cands[i].q, seed, false);
            return (P, bonds, anc);
        }

        // ------------------------------------------------------------------------------------------------ steps

        static BuildResult Finish(BuildResult res, System.Diagnostics.Stopwatch sw, GpuParticle[] P, int n, float r, int[] bonds = null, float domain = 200f)
        {
            res.particles = P ?? new GpuParticle[0];
            res.bonds = bonds ?? new int[0];
            res.count = n;
            res.particleRadius = r;
            res.domainSize = domain;
            res.buildMs = (float)sw.Elapsed.TotalMilliseconds;
            return res;
        }

        static Quaternion RandomRotation(System.Random rng)
        {
            // uniform random rotation (Shoemake)
            double u1 = rng.NextDouble(), u2 = rng.NextDouble() * Math.PI * 2, u3 = rng.NextDouble() * Math.PI * 2;
            double a = Math.Sqrt(1 - u1), b = Math.Sqrt(u1);
            return new Quaternion((float)(a * Math.Sin(u2)), (float)(a * Math.Cos(u2)), (float)(b * Math.Sin(u3)), (float)(b * Math.Cos(u3)));
        }

        static float Frac(float v) => v - Mathf.Floor(v);

        static void Survey(Instance I, FormulaContext ctx)
        {
            ctx.seed = I.seed; ctx.h = 0; ctx.depth = 0;
            var sp = I.spec;
            if (!sp.sdf)
            {
                int w = Mathf.Clamp(Mathf.CeilToInt(I.R * 6f), 32, 192), h = w / 2;
                I.tableW = w; I.tableH = h; I.table = new float[w * h];
                double vol = 0; float hMax = -1f;
                float sea = sp.ocean ? sp.seaLevel : -10f;
                for (int y = 0; y < h; y++)
                {
                    float lat = ((y + 0.5f) / h - 0.5f) * Mathf.PI;
                    float cl = Mathf.Cos(lat), sl = Mathf.Sin(lat);
                    double dOmega = (2 * Math.PI / w) * (Math.PI / h) * cl;
                    for (int x = 0; x < w; x++)
                    {
                        float lon = (x + 0.5f) / w * 2f * Mathf.PI - Mathf.PI;
                        ctx.p = new Vector3(cl * Mathf.Cos(lon), sl, cl * Mathf.Sin(lon));
                        float hv = Mathf.Clamp(I.shape.Eval(ctx), -0.9f, 2f);
                        I.table[y * w + x] = hv;
                        float top = Mathf.Max(hv, sea);
                        hMax = Mathf.Max(hMax, top);
                        double rr = I.R * (1 + top);
                        vol += rr * rr * rr / 3.0 * dOmega;
                    }
                }
                I.hMax = hMax; I.volume = (float)vol;
            }
            else
            {
                const int G = 20; const float B = 1.6f;
                int inside = 0;
                for (int z = 0; z < G; z++)
                for (int y = 0; y < G; y++)
                for (int x = 0; x < G; x++)
                {
                    ctx.p = new Vector3((x + 0.5f) / G * 2 - 1, (y + 0.5f) / G * 2 - 1, (z + 0.5f) / G * 2 - 1) * B;
                    if (I.shape.Eval(ctx) < 0f) inside++;
                }
                float cell = 2f * B * I.R / G;
                I.volume = inside * cell * cell * cell;
                I.hMax = B - 1f;
            }
        }

        /// <summary>Bilinear lookup of the surface height in a unit direction.</summary>
        static float Height(Instance I, Vector3 n)
        {
            float lat = Mathf.Asin(Mathf.Clamp(n.y, -1f, 1f)), lon = Mathf.Atan2(n.z, n.x);
            float fx = (lon + Mathf.PI) / (2f * Mathf.PI) * I.tableW - 0.5f;
            float fy = (lat / Mathf.PI + 0.5f) * I.tableH - 0.5f;
            int x0 = Mathf.FloorToInt(fx), y0 = Mathf.FloorToInt(fy);
            float tx = fx - x0, ty = fy - y0;
            int w = I.tableW, h = I.tableH;
            int xa = ((x0 % w) + w) % w, xb = (xa + 1) % w;
            int ya = Mathf.Clamp(y0, 0, h - 1), yb = Mathf.Clamp(y0 + 1, 0, h - 1);
            float a = Mathf.Lerp(I.table[ya * w + xa], I.table[ya * w + xb], tx);
            float b = Mathf.Lerp(I.table[yb * w + xa], I.table[yb * w + xb], tx);
            return Mathf.Lerp(a, b, ty);
        }

        static readonly Vector3[] fccBasis = { new Vector3(0, 0, 0), new Vector3(0, 0.5f, 0.5f), new Vector3(0.5f, 0, 0.5f), new Vector3(0.5f, 0.5f, 0) };

        static void Lattice(Instance I, int index, float r, List<Candidate> outList, bool sphereOnly = false)
        {
            float a = 2f * Mathf.Sqrt(2f) * r;                 // fcc cube edge: nearest neighbours at 2r
            float B = I.R * (1f + Mathf.Max(0f, I.hMax)) + r;
            int m = Mathf.CeilToInt(B / a) + 1;
            var pts = new List<Vector3>();
            for (int z = -m; z <= m; z++)
            for (int y = -m; y <= m; y++)
            for (int x = -m; x <= m; x++)
            for (int b = 0; b < 4; b++)
            {
                Vector3 lp = (new Vector3(x, y, z) + fccBasis[b]) * a;
                if (lp.sqrMagnitude <= B * B) pts.Add(I.rot * lp);
            }
            var sp = I.spec;
            float sea = sp != null && sp.ocean ? sp.seaLevel : -10f;
            var kind = new byte[pts.Count];   // 0 outside, 1 solid, 2 water
            Parallel.For(0, pts.Count, () => new FormulaContext { seed = I.seed }, (k, _, ctx) =>
            {
                Vector3 q = pts[k];
                float len = q.magnitude;
                if (sphereOnly) kind[k] = (byte)(len <= I.R ? 1 : 0);
                else if (!sp.sdf)
                {
                    Vector3 dir = len > 1e-5f ? q / len : Vector3.up;
                    if (len <= I.R * (1f + Height(I, dir))) kind[k] = 1;
                    else if (len <= I.R * (1f + sea)) kind[k] = 2;
                }
                else
                {
                    ctx.p = q / I.R;
                    kind[k] = (byte)(I.shape.Eval(ctx) < 0f ? 1 : 0);
                }
                return ctx;
            }, _ => { });
            for (int k = 0; k < pts.Count; k++)
                if (kind[k] != 0) outList.Add(new Candidate { q = pts[k], inst = index, water = kind[k] == 2 });
        }

        static GpuParticle MakeParticle(Instance I, Candidate c, float r, FormulaContext ctx, int body)
        {
            var sp = I.spec;
            ctx.seed = I.seed;
            Vector3 pn = c.q / I.R;
            float len = pn.magnitude;
            if (!sp.sdf)
            {
                Vector3 dir = len > 1e-5f ? pn / len : Vector3.up;
                ctx.h = Height(I, dir);
                ctx.depth = 1f + ctx.h - len;
            }
            else
            {
                ctx.p = pn; ctx.h = 0;
                ctx.depth = -I.shape.Eval(ctx);
            }
            ctx.p = pn;
            float comp = c.water ? 0f : Mathf.Clamp01(I.material.Eval(ctx));
            float temp = Mathf.Clamp(I.heat.Eval(ctx), 3f, 20000f);
            float tint = c.water ? 1f : Mathf.Clamp(I.tint.Eval(ctx), 0f, 4f);
            Color col = Palettes.Sample(sp.palette, comp) * tint;
            if (c.water) col *= Mathf.Lerp(1.15f, 0.55f, Mathf.Clamp01((sp.seaLevel - ctx.h) * 12f));   // deeper water darker
            return new GpuParticle
            {
                pos = I.center + c.q, radius = r, vel = Vector3.zero,
                mass = Materials.Density(comp) * 4.18879f * r * r * r,
                temp = temp, comp = comp, albedo = Pack(col), flags = 1u | ((uint)(body & 0xffff) << 16),
            };
        }

        /// <summary>sRGB colour into RGBA8 (the shader linearises it).</summary>
        public static uint Pack(Color c)
        {
            uint R = (uint)Mathf.Clamp(Mathf.RoundToInt(c.r * 255f), 0, 255);
            uint G = (uint)Mathf.Clamp(Mathf.RoundToInt(c.g * 255f), 0, 255);
            uint B = (uint)Mathf.Clamp(Mathf.RoundToInt(c.b * 255f), 0, 255);
            return R | (G << 8) | (B << 16) | (255u << 24);
        }

        static void BondBody(GpuParticle[] P, int[] bonds, int first, int count, float r)
        {
            if (count <= 1) return;
            float cell = 2.2f * r, reach = 2f * r * 1.05f, reach2 = reach * reach;
            var grid = new Dictionary<long, List<int>>(count);
            long Key(int x, int y, int z) => ((long)(x & 0x1fffff) << 42) | ((long)(y & 0x1fffff) << 21) | (long)(z & 0x1fffff);
            for (int i = first; i < first + count; i++)
            {
                var p = P[i].pos;
                long k = Key(Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.y / cell), Mathf.FloorToInt(p.z / cell));
                if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>(4);
                l.Add(i);
            }
            var nb = new int[count];
            for (int i = first; i < first + count; i++)
            {
                if (P[i].temp >= Materials.Melt(P[i].comp)) continue;
                var p = P[i].pos;
                int cx = Mathf.FloorToInt(p.x / cell), cy = Mathf.FloorToInt(p.y / cell), cz = Mathf.FloorToInt(p.z / cell);
                for (int dz = -1; dz <= 1; dz++)
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!grid.TryGetValue(Key(cx + dx, cy + dy, cz + dz), out var l)) continue;
                    foreach (int j in l)
                    {
                        if (j <= i) continue;                                   // each pair once
                        if ((P[j].pos - p).sqrMagnitude > reach2) continue;
                        if (P[j].temp >= Materials.Melt(P[j].comp)) continue;
                        if (nb[i - first] >= BondSlots || nb[j - first] >= BondSlots) continue;
                        bonds[i * BondSlots + nb[i - first]++] = j;
                        bonds[j * BondSlots + nb[j - first]++] = i;
                    }
                }
            }
        }
    }
}
