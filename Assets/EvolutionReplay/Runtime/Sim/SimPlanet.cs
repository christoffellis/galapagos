// Port of planet.py (the sim side; EvoPlanet is the renderer side): cube map, moving on the sphere, climate. Kept operation-for-operation identical to the
// Numba code (same order of floating-point operations) so results match to rounding.
using Unity.Collections;
using Unity.Mathematics;

namespace EvolutionReplay.Sim
{
    public struct Climate
    {
        [ReadOnly] public NativeArray<double> wdirs;   // 6 x 3
        [ReadOnly] public NativeArray<double> wfreq;   // 6
        [ReadOnly] public NativeArray<double> wspeed;  // 6
        [ReadOnly] public NativeArray<double> phase;   // 6 (this planet's wphase)
        public double warm;                            // the air's greenhouse warmth, temperature units (AirEffects.Warmth; 0 for Earth's air)
    }

    public static class SimPlanet
    {
        public const double R = 315.94616678674356;
        public const int DAY = 600;
        public const int YEAR = DAY * 20;
        public const double TILT = 0.41;
        public const double LAPSE = 0.02;
        public const double PI = 3.141592653589793;
        public const double QP = PI / 4;

        public static int FaceOf(double x, double y, double z)
        {
            double ax = math.abs(x), ay = math.abs(y), az = math.abs(z);
            if (ax >= ay && ax >= az) return x > 0 ? 0 : 1;
            if (ay >= az) return y > 0 ? 2 : 3;
            return z > 0 ? 4 : 5;
        }

        // FACES[f] = (n, u, v) from planet.py
        static void Face(int f, out double n0, out double n1, out double n2, out double u0, out double u1, out double u2,
                         out double v0, out double v1, out double v2)
        {
            switch (f)
            {
                case 0: n0 = 1; n1 = 0; n2 = 0; u0 = 0; u1 = 1; u2 = 0; v0 = 0; v1 = 0; v2 = 1; break;
                case 1: n0 = -1; n1 = 0; n2 = 0; u0 = 0; u1 = 0; u2 = 1; v0 = 0; v1 = 1; v2 = 0; break;
                case 2: n0 = 0; n1 = 1; n2 = 0; u0 = 0; u1 = 0; u2 = 1; v0 = 1; v1 = 0; v2 = 0; break;
                case 3: n0 = 0; n1 = -1; n2 = 0; u0 = 1; u1 = 0; u2 = 0; v0 = 0; v1 = 0; v2 = 1; break;
                case 4: n0 = 0; n1 = 0; n2 = 1; u0 = 1; u1 = 0; u2 = 0; v0 = 0; v1 = 1; v2 = 0; break;
                default: n0 = 0; n1 = 0; n2 = -1; u0 = 0; u1 = 1; u2 = 0; v0 = 1; v1 = 0; v2 = 0; break;
            }
        }

        public static int CellOf(double x, double y, double z, int N)
        {
            int f = FaceOf(x, y, z);
            Face(f, out var n0, out var n1, out var n2, out var u0, out var u1, out var u2, out var v0, out var v1, out var v2);
            double pn = x * n0 + y * n1 + z * n2;
            double pu = x * u0 + y * u1 + z * u2;
            double pv = x * v0 + y * v1 + z * v2;
            double a = math.atan2(pu, pn), b = math.atan2(pv, pn);
            int i = (int)((a / (2 * QP) + 0.5) * N), j = (int)((b / (2 * QP) + 0.5) * N);
            i = math.min(N - 1, math.max(0, i)); j = math.min(N - 1, math.max(0, j));
            return f * N * N + i * N + j;
        }

        // where q is, seen from p facing f: ahead, to the left, straight-line distance
        public static void Local(double px, double py, double pz, double fx, double fy, double fz, double qx, double qy, double qz,
                                 out double ahead, out double left, out double d)
        {
            double dx = qx - px, dy = qy - py, dz = qz - pz;
            double nx = px / R, ny = py / R, nz = pz / R;
            double lx = ny * fz - nz * fy, ly = nz * fx - nx * fz, lz = nx * fy - ny * fx;
            ahead = dx * fx + dy * fy + dz * fz;
            left = dx * lx + dy * ly + dz * lz;
            d = math.sqrt(dx * dx + dy * dy + dz * dz);
        }

        public static double Dist3(double ax, double ay, double az, double bx, double by, double bz)
        {
            double a = ax - bx, b = ay - by, c = az - bz;
            return math.sqrt(a * a + b * b + c * c);
        }

        public static void TurnDir(NativeArray<double> pos, NativeArray<double> fdir, int i, double ang)
        {
            int o = i * 3;
            double nx = pos[o] / R, ny = pos[o + 1] / R, nz = pos[o + 2] / R;
            double fx = fdir[o], fy = fdir[o + 1], fz = fdir[o + 2];
            double lx = ny * fz - nz * fy, ly = nz * fx - nx * fz, lz = nx * fy - ny * fx;
            double c = math.cos(ang), s = math.sin(ang);
            fdir[o] = fx * c + lx * s; fdir[o + 1] = fy * c + ly * s; fdir[o + 2] = fz * c + lz * s;
        }

        public static void StepAlong(NativeArray<double> pos, NativeArray<double> fdir, int i, double d)
        {
            int o = i * 3;
            double x = pos[o] + fdir[o] * d, y = pos[o + 1] + fdir[o + 1] * d, z = pos[o + 2] + fdir[o + 2] * d;
            double l = math.sqrt(x * x + y * y + z * z);
            x *= R / l; y *= R / l; z *= R / l;
            pos[o] = x; pos[o + 1] = y; pos[o + 2] = z;
            Tangent(pos, fdir, i);
        }

        public static void Tangent(NativeArray<double> pos, NativeArray<double> fdir, int i)
        {
            int o = i * 3;
            double nx = pos[o] / R, ny = pos[o + 1] / R, nz = pos[o + 2] / R;
            double fx = fdir[o], fy = fdir[o + 1], fz = fdir[o + 2];
            double dn = fx * nx + fy * ny + fz * nz;
            fx -= dn * nx; fy -= dn * ny; fz -= dn * nz;
            double l = math.sqrt(fx * fx + fy * fy + fz * fz);
            if (l < 1e-9)
            {
                if (math.abs(nz) < 0.9) { fx = -ny; fy = nx; fz = 0.0; } else { fx = 0.0; fy = -nz; fz = ny; }
                l = math.sqrt(fx * fx + fy * fy + fz * fz);
            }
            fdir[o] = fx / l; fdir[o + 1] = fy / l; fdir[o + 2] = fz / l;
        }

        public static void OffsetPoint(double px, double py, double pz, double ox, double oy, out double rx, out double ry, out double rz)
        {
            double nx = px / R, ny = py / R, nz = pz / R;
            double ex, ey, ez;
            if (math.abs(nz) < 0.9) { ex = -ny; ey = nx; ez = 0.0; } else { ex = 0.0; ey = -nz; ez = ny; }
            double l = math.sqrt(ex * ex + ey * ey + ez * ez); ex /= l; ey /= l; ez /= l;
            double gx = ny * ez - nz * ey, gy = nz * ex - nx * ez, gz = nx * ey - ny * ex;
            double x = px + ex * ox + gx * oy, y = py + ey * ox + gy * oy, z = pz + ez * ox + gz * oy;
            l = math.sqrt(x * x + y * y + z * z);
            rx = x * R / l; ry = y * R / l; rz = z * R / l;
        }

        public static void SunDir(long t, out double sx, out double sy, out double sz)
        {
            double decl = TILT * math.sin(2 * PI * t / YEAR);
            double h = 2 * PI * t / DAY;
            double c = math.cos(decl);
            sx = c * math.cos(h); sy = c * math.sin(h); sz = math.sin(decl);
        }

        public static double Daylight(double x, double y, double z, double sx, double sy, double sz)
        {
            return math.max(0.0, (x * sx + y * sy + z * sz) / R);
        }

        public static void Weather(in Climate c, double x, double y, double z, long t, out double wt, out double rain)
        {
            double nx = x / R, ny = y / R, nz = z / R;
            wt = 0.0; double wr = 0.0;
            for (int k = 0; k < 6; k++)
            {
                double d = nx * c.wdirs[k * 3] + ny * c.wdirs[k * 3 + 1] + nz * c.wdirs[k * 3 + 2];
                double v = math.sin(d * c.wfreq[k] + c.wspeed[k] * t + c.phase[k]);
                if (k < 3) wt += v / 3.0; else wr += v / 3.0;
            }
            rain = math.min(1.0, math.max(0.0, 0.5 + 0.7 * wr));
        }

        public static double Temperature(in Climate c, double x, double y, double z, long t, double light, double elev)
        {
            double lat = math.asin(math.max(-1.0, math.min(1.0, z / R)));
            double decl = TILT * math.sin(2 * PI * t / YEAR);
            double bas = math.max(0.0, math.cos(lat - 0.8 * decl));
            Weather(c, x, y, z, t, out double wt, out _);
            return math.min(1.1, math.max(0.0, 0.02 + 0.98 * math.pow(bas, 1.6) + 0.12 * wt - 0.07 * (1.0 - light)
                                                     - LAPSE * math.max(0.0, elev - 3.0) + c.warm));
        }

        public static double Growth(double temp, double rain)
        {
            double t = math.min(1.0, math.max(0.0, (temp - 0.12) / 0.33)); t = t * t * (3 - 2 * t);
            double h = math.min(1.0, math.max(0.0, (temp - 0.92) / 0.18));
            return t * (0.55 + 0.9 * rain) * (1.0 - 0.5 * h);
        }

        // ------------------------------------------------------------ cube-map tables (built once)
        /// <summary>Unit direction through (fractional) cell coordinates fi, fj of face f (may lie beyond the face).</summary>
        public static void CellDir(int f, double fi, double fj, int N, out double x, out double y, out double z)
        {
            Face(f, out var n0, out var n1, out var n2, out var u0, out var u1, out var u2, out var v0, out var v1, out var v2);
            double a = (fi / N - 0.5) * 2 * QP, b = (fj / N - 0.5) * 2 * QP;
            double ta = math.tan(a), tb = math.tan(b);
            x = n0 + ta * u0 + tb * v0; y = n1 + ta * u1 + tb * v1; z = n2 + ta * u2 + tb * v2;
            double l = math.sqrt(x * x + y * y + z * z);
            x /= l; y /= l; z /= l;
        }

        /// <summary>Centre of every cell on an N x N per face grid, on the sphere (3 doubles per cell).</summary>
        public static double[] CellCentres(int N)
        {
            var C = new double[6 * N * N * 3];
            for (int f = 0; f < 6; f++)
                for (int i = 0; i < N; i++)
                    for (int j = 0; j < N; j++)
                    {
                        CellDir(f, i + 0.5, j + 0.5, N, out double x, out double y, out double z);
                        int k = (f * N * N + i * N + j) * 3;
                        C[k] = x * R; C[k + 1] = y * R; C[k + 2] = z * R;
                    }
            return C;
        }

        /// <summary>For every cell, the cells of the (2K+1)^2 block around it, carried across face edges
        /// (each listed once; -1 where there is nothing new). Row-major [cell, (ox+K)*(2K+1) + oy+K].</summary>
        public static int[] NeighbourTable(int N, int K) => NeighbourTable(N, K, K);

        /// <summary>The table walked out to K but keeping only the offsets within keep (same entries, same duplicate
        /// marks, as the K table's: a cell near a cube corner can see the same neighbour twice), (2 keep + 1)^2 a cell.</summary>
        public static int[] NeighbourTable(int N, int K, int keep)
        {
            int nc = 6 * N * N, S = 2 * K + 1, W = S * S, SK = 2 * keep + 1, WK = SK * SK;
            var T = new int[nc * WK];
            System.Threading.Tasks.Parallel.For(0, 6 * N, fi =>
            {
                int f = fi / N, i = fi % N;
                var row = new int[W];
                for (int j = 0; j < N; j++)
                {
                    int c = f * N * N + i * N + j, m = 0;
                    for (int q = 0; q < W; q++) row[q] = -1;
                    for (int ox = -K; ox <= K; ox++)
                        for (int oy = -K; oy <= K; oy++)
                        {
                            int ii = i + ox, jj = j + oy, cc;
                            if (0 <= ii && ii < N && 0 <= jj && jj < N) cc = f * N * N + ii * N + jj;
                            else
                            {
                                double a = ((ii + 0.5) / N - 0.5) * 2 * QP, b = ((jj + 0.5) / N - 0.5) * 2 * QP;
                                if (math.abs(a) > 1.4 || math.abs(b) > 1.4) { m++; continue; }
                                CellDir(f, ii + 0.5, jj + 0.5, N, out double x, out double y, out double z);
                                cc = CellOf(x, y, z, N);
                            }
                            bool dup = false;
                            for (int q = 0; q < m; q++) if (row[q] == cc) { dup = true; break; }
                            row[m] = dup ? -1 : cc;
                            m++;
                        }
                    for (int ox = -keep; ox <= keep; ox++)
                        for (int oy = -keep; oy <= keep; oy++)
                            T[c * WK + (ox + keep) * SK + (oy + keep)] = row[(ox + K) * S + (oy + K)];
                }
            });
            return T;
        }
    }

    // Numba's np.random: MT19937, random() = 53-bit double, normal() = polar Box-Muller keeping one of each pair.
    public struct MtRng
    {
        public NativeArray<uint> mt;      // 624
        public NativeArray<int> meta;     // [0] index, [1] has_gauss
        public NativeArray<double> gauss; // [0]

        public void Seed(uint s)
        {
            for (int p = 0; p < 624; p++) { mt[p] = s; s = 1812433253u * (s ^ (s >> 30)) + (uint)p + 1u; }
            meta[0] = 624; meta[1] = 0; gauss[0] = 0.0;
        }

        void Shuffle()
        {
            const uint UPPER = 0x80000000u, LOWER = 0x7fffffffu, A = 0x9908b0dfu;
            int i; uint y;
            for (i = 0; i < 624 - 397; i++)
            {
                y = (mt[i] & UPPER) | (mt[i + 1] & LOWER);
                mt[i] = mt[i + 397] ^ (y >> 1) ^ ((y & 1u) != 0 ? A : 0u);
            }
            for (; i < 623; i++)
            {
                y = (mt[i] & UPPER) | (mt[i + 1] & LOWER);
                mt[i] = mt[i + (397 - 624)] ^ (y >> 1) ^ ((y & 1u) != 0 ? A : 0u);
            }
            y = (mt[623] & UPPER) | (mt[0] & LOWER);
            mt[623] = mt[396] ^ (y >> 1) ^ ((y & 1u) != 0 ? A : 0u);
        }

        public uint NextU32()
        {
            int idx = meta[0];
            if (idx >= 624) { Shuffle(); idx = 0; }
            uint y = mt[idx]; meta[0] = idx + 1;
            y ^= y >> 11;
            y ^= (y << 7) & 0x9d2c5680u;
            y ^= (y << 15) & 0xefc60000u;
            y ^= y >> 18;
            return y;
        }

        public double Random()
        {
            uint a = NextU32() >> 5, b = NextU32() >> 6;
            return ((double)b + (double)a * 67108864.0) / 9007199254740992.0;
        }

        public double Normal()
        {
            if (meta[1] != 0) { meta[1] = 0; return gauss[0]; }
            double x1, x2, r2;
            while (true)
            {
                x1 = 2.0 * Random() - 1.0;
                x2 = 2.0 * Random() - 1.0;
                r2 = x1 * x1 + x2 * x2;
                if (r2 < 1.0 && r2 != 0.0) break;
            }
            double f = math.sqrt(-2.0 * math.log(r2) / r2);
            gauss[0] = f * x1; meta[1] = 1;
            return f * x2;
        }
    }
}
