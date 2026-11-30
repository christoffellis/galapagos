using System;

namespace EvolutionReplay.Sim
{
    /// <summary>Seeded RNG for world generation and the driver (xoshiro256**, seeded by SplitMix64):
    /// the same seed gives the same world and run on every machine and .NET version.
    /// (The animals' own dice in SimKernel are a separate MT19937, as in the original Numba code.)</summary>
    public sealed class SimRng
    {
        ulong s0, s1, s2, s3;
        bool hasGauss; double gauss;

        public SimRng(long seed)
        {
            ulong x = (ulong)seed;
            ulong Next() { x += 0x9E3779B97F4A7C15UL; ulong z = x; z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL; z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL; return z ^ (z >> 31); }
            s0 = Next(); s1 = Next(); s2 = Next(); s3 = Next();
        }

        static ulong Rotl(ulong v, int k) => (v << k) | (v >> (64 - k));

        public ulong NextU64()
        {
            ulong r = Rotl(s1 * 5, 7) * 9, t = s1 << 17;
            s2 ^= s0; s3 ^= s1; s1 ^= s2; s0 ^= s3; s2 ^= t; s3 = Rotl(s3, 45);
            return r;
        }

        /// <summary>[0, 1)</summary>
        public double Random() => (NextU64() >> 11) * (1.0 / 9007199254740992.0);
        public double Uniform(double lo, double hi) => lo + (hi - lo) * Random();
        /// <summary>[0, n)</summary>
        public int Integers(int n) => n <= 1 ? 0 : (int)(Random() * n);
        /// <summary>[lo, hi)</summary>
        public int Integers(int lo, int hi) => lo + Integers(hi - lo);

        public double Normal()
        {
            if (hasGauss) { hasGauss = false; return gauss; }
            double x1, x2, r2;
            do { x1 = 2 * Random() - 1; x2 = 2 * Random() - 1; r2 = x1 * x1 + x2 * x2; } while (r2 >= 1 || r2 == 0);
            double f = Math.Sqrt(-2 * Math.Log(r2) / r2);
            gauss = f * x1; hasGauss = true;
            return f * x2;
        }
        public double Normal(double mu, double sd) => mu + sd * Normal();
        public double Exponential(double scale) => -scale * Math.Log(1.0 - Random());

        public int Choice(double[] p)
        {
            double u = Random(), c = 0;
            for (int i = 0; i < p.Length; i++) { c += p[i]; if (u < c) return i; }
            return p.Length - 1;
        }

        public int[] Permutation(int n)
        {
            var a = new int[n];
            for (int i = 0; i < n; i++) a[i] = i;
            for (int i = n - 1; i > 0; i--) { int j = Integers(i + 1); (a[i], a[j]) = (a[j], a[i]); }
            return a;
        }
    }
}
