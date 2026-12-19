using UnityEngine;

namespace PlanetForge
{
    /// <summary>CPU noise for formulas: improved Perlin, fBm, ridged and turbulent sums, Worley cells and impact craters.
    /// All are thread-safe (read-only tables).</summary>
    public static class ForgeNoise
    {
        static readonly int[] perm = BuildPerm();

        static int[] BuildPerm()
        {
            var p = new int[512];
            var rng = new System.Random(1337);
            var src = new int[256];
            for (int i = 0; i < 256; i++) src[i] = i;
            for (int i = 255; i > 0; i--) { int j = rng.Next(i + 1); (src[i], src[j]) = (src[j], src[i]); }
            for (int i = 0; i < 512; i++) p[i] = src[i & 255];
            return p;
        }

        static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);
        static float Grad(int h, float x, float y, float z)
        {
            h &= 15;
            float u = h < 8 ? x : y, v = h < 4 ? y : h == 12 || h == 14 ? x : z;
            return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v);
        }

        /// <summary>Improved Perlin noise, roughly -1..1.</summary>
        public static float Perlin(Vector3 p)
        {
            float fx = Mathf.Floor(p.x), fy = Mathf.Floor(p.y), fz = Mathf.Floor(p.z);
            int X = (int)fx & 255, Y = (int)fy & 255, Z = (int)fz & 255;
            float x = p.x - fx, y = p.y - fy, z = p.z - fz;
            float u = Fade(x), v = Fade(y), w = Fade(z);
            int A = perm[X] + Y, AA = perm[A] + Z, AB = perm[A + 1] + Z, B = perm[X + 1] + Y, BA = perm[B] + Z, BB = perm[B + 1] + Z;
            float r = Mathf.Lerp(
                Mathf.Lerp(Mathf.Lerp(Grad(perm[AA], x, y, z), Grad(perm[BA], x - 1, y, z), u),
                           Mathf.Lerp(Grad(perm[AB], x, y - 1, z), Grad(perm[BB], x - 1, y - 1, z), u), v),
                Mathf.Lerp(Mathf.Lerp(Grad(perm[AA + 1], x, y, z - 1), Grad(perm[BA + 1], x - 1, y, z - 1), u),
                           Mathf.Lerp(Grad(perm[AB + 1], x, y - 1, z - 1), Grad(perm[BB + 1], x - 1, y - 1, z - 1), u), v), w);
            return r * 0.97f;
        }

        static readonly Vector3 octShift = new Vector3(19.19f, 7.31f, 13.73f);

        /// <summary>Fractal sum of Perlin octaves, normalised to about -1..1.</summary>
        public static float Fbm(Vector3 p, int octaves, float gain)
        {
            octaves = Mathf.Clamp(octaves, 1, 10);
            float sum = 0f, amp = 1f, norm = 0f;
            for (int i = 0; i < octaves; i++)
            {
                sum += amp * Perlin(p); norm += amp;
                p = p * 2.02f + octShift; amp *= gain;
            }
            return sum / norm;
        }

        /// <summary>Ridged multifractal: sharp crests, 0..1.</summary>
        public static float Ridged(Vector3 p, int octaves)
        {
            octaves = Mathf.Clamp(octaves, 1, 10);
            float sum = 0f, amp = 0.5f, norm = 0f, prev = 1f;
            for (int i = 0; i < octaves; i++)
            {
                float n = 1f - Mathf.Abs(Perlin(p));
                n *= n;
                sum += n * amp * prev; norm += amp;
                prev = Mathf.Clamp01(n * 1.6f);
                p = p * 2.03f + octShift; amp *= 0.5f;
            }
            return sum / norm;
        }

        /// <summary>Sum of |noise| octaves, 0..1.</summary>
        public static float Turbulence(Vector3 p, int octaves)
        {
            octaves = Mathf.Clamp(octaves, 1, 10);
            float sum = 0f, amp = 1f, norm = 0f;
            for (int i = 0; i < octaves; i++)
            {
                sum += amp * Mathf.Abs(Perlin(p)); norm += amp;
                p = p * 2.01f + octShift; amp *= 0.5f;
            }
            return sum / norm;
        }

        static uint HashU(int x, int y, int z, uint salt)
        {
            unchecked
            {
                uint h = (uint)x * 0x8da6b343u ^ (uint)y * 0xd8163841u ^ (uint)z * 0xcb1ab31fu ^ salt * 0x27d4eb2du;
                h ^= h >> 15; h *= 0x2c1b3c6du; h ^= h >> 12; h *= 0x297a2d39u; h ^= h >> 15;
                return h;
            }
        }
        static float H01(int x, int y, int z, uint salt) => (HashU(x, y, z, salt) & 0xffffff) / 16777216f;

        /// <summary>White noise 0..1, constant per unit cell.</summary>
        public static float Hash(Vector3 p) => H01(Mathf.FloorToInt(p.x * 97.3f), Mathf.FloorToInt(p.y * 97.3f), Mathf.FloorToInt(p.z * 97.3f), 7);

        /// <summary>Worley F1 distance (0 at a feature point, ~1 far) and the nearest cell's random id.</summary>
        public static float Cells(Vector3 p, out float id)
        {
            int cx = Mathf.FloorToInt(p.x), cy = Mathf.FloorToInt(p.y), cz = Mathf.FloorToInt(p.z);
            float best = 9f; id = 0f;
            for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int x = cx + dx, y = cy + dy, z = cz + dz;
                var f = new Vector3(x + H01(x, y, z, 1), y + H01(x, y, z, 2), z + H01(x, y, z, 3));
                float d = (f - p).sqrMagnitude;
                if (d < best) { best = d; id = H01(x, y, z, 4); }
            }
            return Mathf.Min(1f, Mathf.Sqrt(best));
        }

        /// <summary>Impact craters: bowls (down to -1) with raised rims (+0.3), on a jittered grid of the given density.
        /// Evaluate on the unit sphere (p = n); about density^2 craters per face of the cube around it.</summary>
        public static float Craters(Vector3 p, float density)
        {
            density = Mathf.Max(0.5f, density);
            Vector3 q = p * density;
            int cx = Mathf.FloorToInt(q.x), cy = Mathf.FloorToInt(q.y), cz = Mathf.FloorToInt(q.z);
            float h = 0f;
            for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int x = cx + dx, y = cy + dy, z = cz + dz;
                if (H01(x, y, z, 9) < 0.35f) continue;   // not every cell has a crater
                var c = new Vector3(x + H01(x, y, z, 5), y + H01(x, y, z, 6), z + H01(x, y, z, 7));
                float s = H01(x, y, z, 8);
                float rad = Mathf.Lerp(0.18f, 0.7f, s * s);
                float d = (q - c).magnitude / rad;
                if (d > 1.6f) continue;
                float bowl = d < 1f ? (d * d - 1f) : 0f;
                float rim = 0.3f * Mathf.Exp(-(d - 1f) * (d - 1f) / 0.06f);
                h += (bowl + rim) * Mathf.Lerp(0.4f, 1f, s);
            }
            return Mathf.Clamp(h, -1.2f, 0.6f);
        }
    }
}
