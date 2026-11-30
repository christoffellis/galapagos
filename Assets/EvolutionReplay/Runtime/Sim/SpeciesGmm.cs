// Gaussian mixture clustering for telling species apart (RunPrepare.SpeciateGmm): every animal becomes a normalised
// genome vector, the vectors are projected onto their top principal components, and mixtures of 1, 2 and 3 Gaussians
// (diagonal covariance) are fitted by EM. The Bayesian information criterion (BIC) picks how many clusters there are.
// Pure managed code (no Unity calls): it runs on the species worker thread.
using System;

namespace EvolutionReplay.Sim
{
    public static class SpeciesGmm
    {
        public sealed class Fit
        {
            public int k, n, d;
            public double logLik, bic;
            public double[] w; public double[][] mean, var;
            public int[] label;                 // most likely cluster of each point
        }

        // ---------------------------------------------------------------- principal components
        /// <summary>Points (rows of X) centred and projected onto their top `dims` principal components (power iteration
        /// with deflation on the covariance).</summary>
        public static double[][] Pca(double[][] X, int dims, Random rng)
        {
            int n = X.Length, D = X[0].Length;
            var mu = new double[D];
            foreach (var x in X) for (int j = 0; j < D; j++) mu[j] += x[j];
            for (int j = 0; j < D; j++) mu[j] /= n;
            var C = new double[D, D];
            var xc = new double[D];
            foreach (var x in X)
            {
                for (int j = 0; j < D; j++) xc[j] = x[j] - mu[j];
                for (int a = 0; a < D; a++)
                {
                    double v = xc[a];
                    if (v == 0) continue;
                    for (int b = a; b < D; b++) C[a, b] += v * xc[b];
                }
            }
            for (int a = 0; a < D; a++) for (int b = a; b < D; b++) { C[a, b] /= n; C[b, a] = C[a, b]; }
            dims = Math.Min(dims, D);
            var V = new double[dims][];
            var v0 = new double[D]; var v1 = new double[D];
            for (int m = 0; m < dims; m++)
            {
                for (int j = 0; j < D; j++) v0[j] = rng.NextDouble() - 0.5;
                double lam = 0;
                for (int it = 0; it < 60; it++)
                {
                    for (int a = 0; a < D; a++) { double s = 0; for (int b = 0; b < D; b++) s += C[a, b] * v0[b]; v1[a] = s; }
                    double nn = 0; for (int a = 0; a < D; a++) nn += v1[a] * v1[a];
                    nn = Math.Sqrt(nn);
                    if (nn < 1e-14) break;
                    lam = nn;
                    for (int a = 0; a < D; a++) v0[a] = v1[a] / nn;
                }
                V[m] = (double[])v0.Clone();
                for (int a = 0; a < D; a++) for (int b = 0; b < D; b++) C[a, b] -= lam * V[m][a] * V[m][b];
            }
            var Z = new double[n][];
            for (int i = 0; i < n; i++)
            {
                Z[i] = new double[dims];
                for (int m = 0; m < dims; m++) { double s = 0; for (int j = 0; j < D; j++) s += (X[i][j] - mu[j]) * V[m][j]; Z[i][m] = s; }
            }
            return Z;
        }

        // ---------------------------------------------------------------- mixtures
        const double VarFloor = 1e-4;

        /// <summary>The best of `restarts` EM fits with k clusters (by log-likelihood).</summary>
        public static Fit FitK(double[][] Z, int k, Random rng, int restarts = 3)
        {
            Fit best = null;
            for (int r = 0; r < restarts; r++)
            {
                var f = Em(Z, k, rng);
                if (best == null || f.logLik > best.logLik) best = f;
                if (k == 1) break;
            }
            return best;
        }

        /// <summary>Fits with 1..kmax clusters; the one with the lowest BIC wins. all: every fit, by k - 1.</summary>
        public static Fit Best(double[][] Z, int kmax, Random rng, out Fit[] all)
        {
            all = new Fit[kmax];
            Fit best = null;
            for (int k = 1; k <= kmax; k++)
            {
                all[k - 1] = FitK(Z, k, rng);
                if (best == null || all[k - 1].bic < best.bic) best = all[k - 1];
            }
            return best;
        }

        static Fit Em(double[][] Z, int k, Random rng)
        {
            int n = Z.Length, d = Z[0].Length;
            var f = new Fit { k = k, n = n, d = d, w = new double[k], mean = new double[k][], var = new double[k][], label = new int[n] };
            // k-means++ seeds, then a few k-means rounds
            var centres = new double[k][];
            centres[0] = (double[])Z[rng.Next(n)].Clone();
            var dist = new double[n];
            for (int c = 1; c < k; c++)
            {
                double tot = 0;
                for (int i = 0; i < n; i++)
                {
                    double m = double.MaxValue;
                    for (int q = 0; q < c; q++) m = Math.Min(m, D2(Z[i], centres[q]));
                    dist[i] = m; tot += m;
                }
                double u = rng.NextDouble() * tot; int pick = n - 1;
                for (int i = 0; i < n; i++) { u -= dist[i]; if (u <= 0) { pick = i; break; } }
                centres[c] = (double[])Z[pick].Clone();
            }
            var lab = new int[n];
            for (int it = 0; it < 8; it++)
            {
                for (int i = 0; i < n; i++)
                {
                    int bc = 0; double bd = double.MaxValue;
                    for (int c = 0; c < k; c++) { double dd = D2(Z[i], centres[c]); if (dd < bd) { bd = dd; bc = c; } }
                    lab[i] = bc;
                }
                for (int c = 0; c < k; c++) { centres[c] = new double[d]; }
                var cnt = new int[k];
                for (int i = 0; i < n; i++) { cnt[lab[i]]++; for (int j = 0; j < d; j++) centres[lab[i]][j] += Z[i][j]; }
                for (int c = 0; c < k; c++)
                    if (cnt[c] > 0) for (int j = 0; j < d; j++) centres[c][j] /= cnt[c];
                    else centres[c] = (double[])Z[rng.Next(n)].Clone();
            }
            // responsibilities from the k-means labels, then EM
            var R = new double[n, k];
            for (int i = 0; i < n; i++) R[i, lab[i]] = 1;
            double prev = double.NegativeInfinity, ll = 0;
            var lp = new double[k];
            for (int it = 0; it < 200; it++)
            {
                // M step
                for (int c = 0; c < k; c++)
                {
                    double nk = 1e-9; var m = new double[d]; var v = new double[d];
                    for (int i = 0; i < n; i++) { double r = R[i, c]; nk += r; for (int j = 0; j < d; j++) m[j] += r * Z[i][j]; }
                    for (int j = 0; j < d; j++) m[j] /= nk;
                    for (int i = 0; i < n; i++) { double r = R[i, c]; if (r == 0) continue; for (int j = 0; j < d; j++) { double e = Z[i][j] - m[j]; v[j] += r * e * e; } }
                    for (int j = 0; j < d; j++) v[j] = v[j] / nk + VarFloor;
                    f.w[c] = nk / n; f.mean[c] = m; f.var[c] = v;
                }
                // E step
                ll = 0;
                for (int i = 0; i < n; i++)
                {
                    double mx = double.NegativeInfinity;
                    for (int c = 0; c < k; c++) { lp[c] = Math.Log(Math.Max(f.w[c], 1e-300)) + LogN(Z[i], f.mean[c], f.var[c]); mx = Math.Max(mx, lp[c]); }
                    double s = 0; for (int c = 0; c < k; c++) s += Math.Exp(lp[c] - mx);
                    double lse = mx + Math.Log(s);
                    ll += lse;
                    int bc = 0;
                    for (int c = 0; c < k; c++) { R[i, c] = Math.Exp(lp[c] - lse); if (R[i, c] > R[i, bc]) bc = c; }
                    f.label[i] = bc;
                }
                if (ll - prev < 1e-6 * n) break;
                prev = ll;
            }
            f.logLik = ll;
            int p = k * 2 * d + (k - 1);
            f.bic = -2 * ll + p * Math.Log(n);
            return f;
        }

        static double D2(double[] a, double[] b) { double s = 0; for (int j = 0; j < a.Length; j++) { double e = a[j] - b[j]; s += e * e; } return s; }

        static double LogN(double[] x, double[] m, double[] v)
        {
            double s = 0;
            for (int j = 0; j < x.Length; j++) { double e = x[j] - m[j]; s += -0.5 * (e * e / v[j] + Math.Log(2 * Math.PI * v[j])); }
            return s;
        }
    }
}
