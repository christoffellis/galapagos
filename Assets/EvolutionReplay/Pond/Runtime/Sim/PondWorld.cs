using System;
using EvolutionReplay.Sim;

namespace EvolutionReplay.Pond.Sim
{
    /// <summary>The tide pool itself: the floor's shape, the chalk seeps, the sediment grid (fertility N and calcium Ca
    /// under each 0.2 m cell), and the light (sun by time of day, fading with depth).</summary>
    public sealed class PondWorld
    {
        public readonly PondConfig cfg;
        public readonly float W, D;
        /// <summary>The water's surface now (y). D is high water; the tide moves this (PondSim sets it every tick).</summary>
        public float water;
        /// <summary>Where the sand bank starts (x); past W is the sea. W when there is no bank.</summary>
        public readonly float bankX0;
        public const float SedCell = 0.2f;
        public readonly int SN;                       // sediment cells a side
        public readonly float[] sedN, sedCa, sedCa0;  // fertility, calcium (current and the seeps' standing level)
        public readonly V3[] seeps;
        readonly float[] bumpA, bumpF, bumpPx, bumpPz;

        /// <summary>A boulder: a dome on the floor, r across (metres), top h above the sand. Rim boulders wall the pool
        /// and break the surface; the others lie about the floor, some breaking it too. kind picks the model.</summary>
        public struct Rock { public float x, z, r, h, yaw; public int kind; public bool rim; }
        public readonly Rock[] rocks;
        // the floor baked on a grid (rocks and all), read bilinearly
        public const float HCell = 0.02f;
        readonly int HN; readonly float[] hgt;

        public PondWorld(PondConfig cfg, SimRng rng)
        {
            this.cfg = cfg; W = cfg.width; D = cfg.depth;
            water = D; bankX0 = W - cfg.bankWidth;
            SN = (int)MathF.Ceiling(W / SedCell);
            // floor relief: a few soft sine ridges (sand ripples) plus broad bowls
            int nb = 7;
            bumpA = new float[nb]; bumpF = new float[nb]; bumpPx = new float[nb]; bumpPz = new float[nb];
            for (int i = 0; i < nb; i++)
            {
                bumpA[i] = cfg.floorBump * (float)rng.Uniform(0.15, 0.5) / (1 + i * 0.4f);
                bumpF[i] = (float)rng.Uniform(0.6, 3.5) * (1 + i * 0.5f);
                float a = (float)rng.Uniform(0, Math.PI * 2);
                bumpPx[i] = MathF.Cos(a); bumpPz[i] = MathF.Sin(a);
            }
            // rocks: a broken wall of boulders round the rim (centres on either side of the edge, tops above the
            // surface), then boulders and stones about the floor
            var rl = new System.Collections.Generic.List<Rock>();
            float per = 4 * W, at = 0;
            while (at < per)
            {
                float r = (float)rng.Uniform(cfg.rimRock * 0.6, cfg.rimRock * 1.4);
                float side = at / W; int edge = (int)side; float f = (side - edge) * W;
                float inward = (float)rng.Uniform(-0.25, 0.65) * r;              // most sit a little into the pool
                float x, z;
                switch (edge)
                {
                    case 0: x = f; z = inward; break;
                    case 1: x = W - inward; z = f; break;
                    case 2: x = W - f; z = W - inward; break;
                    default: x = inward; z = W - f; break;
                }
                var rim = new Rock { x = x, z = z, r = r, h = D * (float)rng.Uniform(1.05, 1.6), yaw = (float)rng.Uniform(0, 360), kind = rng.Integers(3), rim = true };
                // the bank's side is open sand down to the sea; its ends keep a boulder or two so the bank has shoulders
                if (!(cfg.bankWidth > 0 && edge == 1 && f > 0.6f && f < W - 0.6f)) rl.Add(rim);
                at += r * (float)rng.Uniform(1.0, 1.5);
            }
            int nBig = (int)MathF.Round(cfg.rockDensity * W * W), nSmall = (int)MathF.Round(cfg.stoneDensity * W * W);
            for (int i = 0; i < nBig + nSmall; i++)
            {
                bool big = i < nBig;
                float r = big ? (float)rng.Uniform(0.2, 0.55) : (float)rng.Uniform(0.05, 0.14);
                float h = big ? D * (float)rng.Uniform(0.35, 1.3) : r * (float)rng.Uniform(0.5, 0.9);
                double xMax = cfg.bankWidth > 0 ? bankX0 - 0.1 : W - 0.4;         // nothing big on the bank: it is open sand
                rl.Add(new Rock { x = (float)rng.Uniform(0.4, xMax), z = (float)rng.Uniform(0.4, W - 0.4), r = r, h = h,
                                  yaw = (float)rng.Uniform(0, 360), kind = rng.Integers(3) });
            }
            rocks = rl.ToArray();
            HN = (int)MathF.Ceiling(W / HCell) + 1;
            hgt = new float[HN * HN];
            for (int j = 0; j < HN; j++)
                for (int i = 0; i < HN; i++) hgt[j * HN + i] = FloorRaw(i * HCell, j * HCell);

            seeps = new V3[cfg.Seeps];
            for (int i = 0; i < seeps.Length; i++)
            {
                float x, z, tries = 0;
                do { x = (float)rng.Uniform(0.3, W - 0.3); z = (float)rng.Uniform(0.3, W - 0.3); }
                while (FloorY(x, z) > 0.6f * D && ++tries < 50);                // on the sand, not up a rock
                seeps[i] = new V3(x, FloorY(x, z), z);
            }
            sedN = new float[SN * SN]; sedCa = new float[SN * SN]; sedCa0 = new float[SN * SN];
            for (int j = 0; j < SN; j++)
                for (int i = 0; i < SN; i++)
                {
                    float x = (i + 0.5f) * SedCell, z = (j + 0.5f) * SedCell;
                    float ca = cfg.sedimentCa;
                    foreach (var s in seeps)
                    {
                        float dx = x - s.x, dz = z - s.z;
                        ca += MathF.Exp(-(dx * dx + dz * dz) / (cfg.seepRadius * cfg.seepRadius));
                    }
                    sedCa0[j * SN + i] = sedCa[j * SN + i] = MathF.Min(ca, 1.5f);
                    sedN[j * SN + i] = cfg.sedimentN;
                }
        }

        /// <summary>The floor's height at (x, z), rocks and all (baked; outside the pool: the edge's).</summary>
        public float FloorY(float x, float z)
        {
            float fx = Math.Clamp(x / HCell, 0, HN - 1.001f), fz = Math.Clamp(z / HCell, 0, HN - 1.001f);
            int i = (int)fx, j = (int)fz; float u = fx - i, v = fz - j;
            int k = j * HN + i;
            return (hgt[k] * (1 - u) + hgt[k + 1] * u) * (1 - v) + (hgt[k + HN] * (1 - u) + hgt[k + HN + 1] * u) * v;
        }

        /// <summary>A rock's dome height at (x, z) (0 off it): a rounded boulder, steep at the sides.</summary>
        public static float RockDome(in Rock r, float x, float z)
        {
            float dx = x - r.x, dz = z - r.z, q = (dx * dx + dz * dz) / (r.r * r.r);
            return q >= 1 ? 0 : r.h * MathF.Pow(1 - q, 0.3f);
        }

        /// <summary>The floor computed (anywhere, also past the edge): sand ripples and bowls, a rise to the rim, rocks.</summary>
        public float FloorRaw(float x, float z)
        {
            float h = SandY(x, z);
            if (rocks != null) foreach (var r in rocks) { float d = RockDome(r, x, z); if (d > h) h = d; }
            return h;
        }

        /// <summary>The sand alone (no rocks), anywhere: ripples and bowls rising to the rim.</summary>
        public float SandY(float x, float z)
        {
            float h = 0.5f * cfg.floorBump;
            for (int i = 0; i < bumpA.Length; i++) h += bumpA[i] * MathF.Sin(bumpF[i] * (x * bumpPx[i] + z * bumpPz[i]) + i * 1.7f);
            float e = MathF.Min(MathF.Min(x, cfg.bankWidth > 0 ? float.MaxValue : W - x), MathF.Min(z, W - z));   // distance to the edge (the bank's side has none: it opens to the sea)
            if (e < 0.35f) h += 0.25f * D * Sq(1 - MathF.Max(e, 0) / 0.35f);
            if (cfg.bowl > 0)
            {
                // a bowl: shallower toward the walls (r: 0 at the middle, 1 at the walls), so a falling tide shrinks the pool
                float half = 0.5f * MathF.Min(W, bankX0 > 1 ? bankX0 : W);
                float cx = half, cz = 0.5f * W;
                float rx = MathF.Abs(x - cx) / half, rz = MathF.Abs(z - cz) / (0.5f * W);
                float r2 = MathF.Min(1.2f, MathF.Max(rx, rz)); r2 *= r2;
                h += cfg.bowl * D * r2;
            }
            if (cfg.bankWidth > 0 && x > bankX0 - 0.3f)
            {
                // the sand bank: a smooth ramp from the floor up past high water to the crest at the sea line
                float t = Math.Clamp((x - (bankX0 - 0.3f)) / (cfg.bankWidth + 0.3f), 0, 1);
                float bank = cfg.bankCrest * D * t * t * (3 - 2 * t) + 0.01f * MathF.Sin(x * 23f + z * 7f);   // wind ripples
                if (bank > h) h = bank;
            }
            return MathF.Max(h, 0);
        }
        static float Sq(float v) => v * v;

        public int SedIndex(float x, float z)
        {
            int i = Math.Clamp((int)(x / SedCell), 0, SN - 1), j = Math.Clamp((int)(z / SedCell), 0, SN - 1);
            return j * SN + i;
        }

        /// <summary>Sun 0..1 by time of day: dawn at 0, noon at a quarter day, dusk at half; moonlight at night.</summary>
        public float Sun(long tick)
        {
            float ph = (float)(tick % cfg.dayTicks) / cfg.dayTicks;
            float s = MathF.Sin(ph * MathF.PI * 2);
            return s > 0 ? MathF.Max(cfg.moon, MathF.Pow(s, 0.6f)) : cfg.moon;
        }
        public static float TimeOfDay(long tick, int dayTicks) => (float)(tick % dayTicks) / dayTicks;
        public float LightAt(float sun, float y) => sun * MathF.Exp(-MathF.Max(0, water - y) / cfg.lightAtten);

        /// <summary>The surface at a tick: high water at tick 0, low half a period later, slack (eased) at both ends.</summary>
        public float Water(long tick)
        {
            if (cfg.tidePeriod <= 0) return D;
            float s = 0.5f + 0.5f * MathF.Cos((float)(tick % cfg.tidePeriod) / cfg.tidePeriod * MathF.PI * 2);
            s = s * s * (3 - 2 * s);
            return D * (cfg.tideLow + (1 - cfg.tideLow) * s);
        }
        /// <summary>0..1 through the tide (0 = high water, 0.5 = low) and whether it is rising.</summary>
        public float TidePhase(long tick) => cfg.tidePeriod <= 0 ? 0 : (float)(tick % cfg.tidePeriod) / cfg.tidePeriod;
        public bool TideRising(long tick) => TidePhase(tick) > 0.5f;

        /// <summary>Which way the floor falls at (x, z) (a unit vector across, x and z): where a stranded creature flops.</summary>
        public (float x, float z) Downhill(float x, float z)
        {
            const float e = 0.03f;
            float gx = FloorY(x + e, z) - FloorY(x - e, z), gz = FloorY(x, z + e) - FloorY(x, z - e);
            float l = MathF.Sqrt(gx * gx + gz * gz);
            if (l < 1e-6f) return (0, 0);
            return (-gx / l, -gz / l);
        }

        /// <summary>Dissolved calcium a tick at p (inside a seep's plume, weaker higher up).</summary>
        public float Plume(V3 p)
        {
            float best = 0;
            foreach (var s in seeps)
            {
                float dx = p.x - s.x, dz = p.z - s.z, r2 = dx * dx + dz * dz;
                if (r2 > cfg.plumeRadius * cfg.plumeRadius * 4) continue;
                float k = MathF.Exp(-r2 / (cfg.plumeRadius * cfg.plumeRadius)) * MathF.Max(0, 1 - (p.y - s.y) / D);
                if (k > best) best = k;
            }
            return best;
        }

        /// <summary>Slow return of the sediment to its standing levels (fertility to the background, calcium to the seeps').</summary>
        public void Relax()
        {
            for (int i = 0; i < sedN.Length; i++)
            {
                sedN[i] += (cfg.sedimentN - sedN[i]) * 0.0005f;
                sedCa[i] += (sedCa0[i] - sedCa[i]) * 0.0005f;
            }
        }

        public bool InPool(float x, float z) => x >= 0 && z >= 0 && x <= W && z <= W;
    }
}
