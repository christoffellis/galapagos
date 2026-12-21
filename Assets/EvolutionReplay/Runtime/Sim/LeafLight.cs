using System;
using Unity.Collections;
using Unity.Mathematics;

namespace EvolutionReplay.Sim
{
    /// <summary>The kind of star the world circles (set on the main menu). Each is a blackbody at its temperature.</summary>
    public enum StarType { F, G, K, EarlyM, LateM }

    /// <summary>The air: partial pressures in bar (Earth: 0.78 N2, 0.21 O2, 420 ppm CO2, 1.9 ppm CH4).</summary>
    [Serializable]
    public struct Atmosphere
    {
        public double n2, o2, co2, ch4;
        public static Atmosphere Earth => new Atmosphere { n2 = 0.78, o2 = 0.21, co2 = 4.2e-4, ch4 = 1.9e-6 };
        public double Total => n2 + o2 + co2 + ch4;
        public override string ToString() => FormattableString.Invariant($"N2 {n2:0.###} O2 {o2:0.###} CO2 {co2:0.######} CH4 {ch4:0.#######} bar");
    }

    /// <summary>Which leaf colour a world's light rewards. A plant's leaf_hue gene is the colour it reflects; what it
    /// doesn't reflect it absorbs. Plants grow best (SimKernel.Plant: leafSel) at the hue this model rates highest for
    /// the light that reaches their ground: the star's spectrum through this air, at their latitude.
    ///
    /// The light at the ground (380-1100 nm, 5 nm steps): a blackbody star (Planck, photon flux) through the air:
    /// Rayleigh scattering by each gas (N2, O2, CO2 and CH4 each by its own cross-section, half of what scatters still
    /// reaches the ground as sky light); ozone's Chappuis band, the ozone column following O2 (about as O2^0.4 below
    /// today's level, Segura et al. 2003); the O2 A and B bands; Earth's water vapour (held fixed); CH4's bands
    /// (coefficients after Karkoschka 1994); and the orange organic haze methane makes once CH4/CO2 passes 0.1
    /// (Trainer et al. 2006; Arney et al. 2016), which takes the blue out. Low suns (high latitudes) see more air.
    ///
    /// A leaf's worth: the power it stores minus the cost of a noisy energy input.
    /// - Stored power (Kiang et al. 2007; Lehmer et al. 2021, after Marosvolgyi &amp; van Gorkom 2010): photons absorbed
    ///   from 400 nm to the red edge, each giving the red edge's photon energy less ~0.6 eV of unavoidable loss (Ross &amp;
    ///   Calvin 1967). The red edge is where that stored power peaks for this light: about 750 nm under an F star, ~900 nm
    ///   under the Sun, past 1 micron under red dwarfs.
    /// - Noise (Arp et al. 2020, "Quieting a noisy antenna"): absorbing where the power spectrum is high and flat makes
    ///   the input swing hardest, so antennas sit on its slopes and the leaf reflects the flat top. That is why Earth's
    ///   plants are green.
    /// Each leaf reflects a window ~28 nm wide (purples reflect both ends); its hue is what the eye sees (CIE 1931,
    /// the Wyman, Sloan &amp; Shirley 2013 fit, to sRGB). One calibration: the noise rule alone puts the Sun's best leaf
    /// ~30 nm too blue (cyan-green), so every window is judged 30 nm redder than it looks (CAL), which lands the
    /// Sun with Earth's air on the green of real leaves. With Earth's air the model then gives: F teal-cyan, G green,
    /// K red, early M crimson, late M violet.</summary>
    public static class LeafLight
    {
        public const int HUES = 64, AIRMASSES = 4;
        public static readonly double[] AIRMASS = { 1.0, 1.5, 2.5, 4.0 };
        const double LOSS = 0.6, W = 3.0, FLAT = 0.25, WIDTH = 28.0, RMAX = 0.85, CAL = 30.0;
        static readonly double DL = 2.0 * Math.Sqrt(2.0) * 13.0;     // Arp: the doublet's spacing, 2 sqrt2 x a 13 nm pigment width
        const double L0 = 380.0, DLAM = 5.0;
        const int NL = 145;                                           // 380..1100 nm

        // ------------------------------------------------------------ stars
        public static double Temperature(StarType s) => s switch
        {
            StarType.F => 6600.0, StarType.G => 5780.0, StarType.K => 4500.0, StarType.EarlyM => 3600.0, _ => 2800.0,
        };
        public static string Name(StarType s) => s switch
        {
            StarType.F => "F", StarType.G => "G", StarType.K => "K", StarType.EarlyM => "M", _ => "M late",
        };
        public static string Blurb(StarType s) => s switch
        {
            StarType.F => "Hot white star, 6,600 K. Strong blue light.",
            StarType.G => "A star like the Sun, 5,800 K.",
            StarType.K => "Orange dwarf, 4,500 K. Warm, red-gold light.",
            StarType.EarlyM => "Red dwarf, 3,600 K. Most of its light is infrared.",
            _ => "Cool red dwarf, 2,800 K. Dim deep red, nearly all infrared.",
        };

        // ------------------------------------------------------------ the light at the ground
        static double Lam(int i) => L0 + DLAM * i;
        static double G(double l, double c, double s, double h) { double d = (l - c) / s; return h * Math.Exp(-0.5 * d * d); }

        static readonly double[,] CH4B = { { 543, 6, 0.008 }, { 576, 6, 0.01 }, { 619, 8, 0.06 }, { 703, 8, 0.03 }, { 727, 8, 0.45 }, { 780, 10, 0.08 },
                                           { 842, 10, 0.12 }, { 862, 8, 0.35 }, { 887, 10, 2.6 }, { 1000, 15, 0.4 }, { 1015, 10, 0.3 }, { 1052, 10, 0.1 } };
        static readonly double[,] H2OB = { { 720, 10, 0.1 }, { 820, 12, 0.25 }, { 940, 18, 1.2 }, { 1125, 25, 2.0 } };

        /// <summary>The organic haze's optical depth at 550 nm (0: none): CH4/CO2 over 0.1, thick by 0.4.</summary>
        public static double Haze(in Atmosphere a)
        {
            double r = a.ch4 / Math.Max(a.co2, 1e-9);
            return 4.0 * Math.Clamp((r - 0.1) / 0.3, 0.0, 1.0) * Math.Min(1.0, a.ch4 / 1e-3);
        }

        /// <summary>The share of light at each wavelength that reaches the ground through this air.</summary>
        public static double Transmission(double lam, in Atmosphere a, double airmass)
        {
            Taus(lam, a, out double absorb, out double scatter);
            double ts = Math.Exp(-scatter * airmass);
            return Math.Exp(-absorb * airmass) * (ts + 0.5 * (1 - ts));
        }

        /// <summary>The air's optical depth straight up at this wavelength: what it absorbs, and what it scatters.</summary>
        static void Taus(double lam, in Atmosphere a, out double absorb, out double scatter)
        {
            double lu = lam / 1000.0;
            double trAir = 0.00864 * Math.Pow(lu, -(3.916 + 0.074 * lu + 0.05 / lu));                 // Rayleigh, 1 atm of air
            double tauR = trAir * (1.02 * a.n2 + 0.89 * a.o2 + 2.48 * a.co2 + 2.32 * a.ch4) / 1.013;
            double du = 300.0 * Math.Min(1.5, Math.Pow(Math.Max(a.o2, 1e-6) / 0.21, 0.4));
            double tauO3 = 5.2e-21 * Math.Exp(-0.5 * Math.Pow((lam - 603) / 55.0, 2)) * du * 2.687e16;
            double o2 = a.o2 / 0.21;
            double tauO2 = G(lam, 762, 4, 2.5 * o2) + G(lam, 688, 3, 0.3 * o2);
            double tauW = 0; for (int q = 0; q < H2OB.GetLength(0); q++) tauW += G(lam, H2OB[q, 0], H2OB[q, 1], H2OB[q, 2]);
            double col = a.ch4 * 8.0, tauCH4 = 0;                                                     // km-amagat
            for (int q = 0; q < CH4B.GetLength(0); q++) tauCH4 += G(lam, CH4B[q, 0], CH4B[q, 1], CH4B[q, 2] * col);
            double tauCO2 = G(lam, 1061, 10, 0.05 * a.co2);
            double tauHaze = Haze(a) * Math.Pow(lam / 550.0, -2.5);
            absorb = tauO3 + tauO2 + tauW + tauCH4 + tauCO2 + 0.6 * tauHaze;
            scatter = tauR + 0.4 * tauHaze;
        }

        static double Planck(double lam, double T)
        {
            const double H = 6.626e-34, C = 2.998e8, KB = 1.381e-23;
            double l = lam * 1e-9;
            return 1.0 / (l * l * l * l) / (Math.Exp(H * C / (l * KB * T)) - 1.0);
        }

        /// <summary>Photon flux at the ground per 5 nm step (380-1100 nm), peak 1.</summary>
        public static double[] Spectrum(StarType s, in Atmosphere a, double airmass)
        {
            var S = new double[NL]; double T = Temperature(s), mx = 0;
            for (int i = 0; i < NL; i++) { S[i] = Planck(Lam(i), T) * Transmission(Lam(i), a, airmass); mx = Math.Max(mx, S[i]); }
            for (int i = 0; i < NL; i++) S[i] /= mx;
            return S;
        }

        /// <summary>The wavelength bands Spectrum and Spectra use (5 nm steps from 380 nm).</summary>
        public static int Bands => NL;
        public static double Wavelength(int i) => Lam(i);

        /// <summary>For the menu's graph: the star's photon flux at the top of the air and at the ground (overhead sun),
        /// both scaled so the top's peak is 1 (the arrays are Bands long).</summary>
        public static void Spectra(StarType s, in Atmosphere a, double[] top, double[] ground)
        {
            double T = Temperature(s), mx = 0;
            for (int i = 0; i < NL; i++) { top[i] = Planck(Lam(i), T); mx = Math.Max(mx, top[i]); }
            for (int i = 0; i < NL; i++) { top[i] /= mx; ground[i] = top[i] * Transmission(Lam(i), a, 1.0); }
        }

        /// <summary>How much of the star's visible light (400-700 nm photons) reaches the ground, overhead sun.</summary>
        public static double VisibleShare(StarType s, in Atmosphere a)
        {
            double T = Temperature(s), got = 0, all = 0;
            for (int i = 0; i < NL; i++)
            {
                double l = Lam(i); if (l < 400 || l > 700) continue;
                double p = Planck(l, T); all += p; got += p * Transmission(l, a, 1.0);
            }
            return got / all;
        }

        static double RedEdge(double[] S)
        {
            double best = 700, bp = -1e9;
            for (int i = 0; i < NL; i++)
            {
                double le = Lam(i); if (le < 450) continue;
                double sum = 0; for (int j = 0; j < NL; j++) { double l = Lam(j); if (l >= 400 && l <= le) sum += S[j]; }
                double P = sum * (1240.0 / le - LOSS);
                if (P > bp) { bp = P; best = le; }
            }
            return best;
        }

        // ------------------------------------------------------------ leaves and how they look
        // the leaves: a window reflected at 410..700 nm, then violet/red mixes (the purples); shift: judged this much redder
        const int NSPEC = 117, NMIX = 60, NWIN = NSPEC + NMIX;
        static double Window(int w, double lam, double shift)
        {
            if (w < NSPEC) { double c = 410.0 + 2.5 * w; return RMAX * Math.Exp(-0.5 * Math.Pow((lam - c + shift) / WIDTH, 2)); }
            double t = (w - NSPEC) / (double)(NMIX - 1);
            return RMAX * ((1 - t) * Math.Exp(-0.5 * Math.Pow((lam - 420 + shift) / WIDTH, 2)) + t * Math.Exp(-0.5 * Math.Pow((lam - 660 + shift) / WIDTH, 2)));
        }

        static double Pw(double x, double mu, double s1, double s2) { double d = (x - mu) / (x < mu ? s1 : s2); return Math.Exp(-0.5 * d * d); }
        static void Cmf(double l, out double x, out double y, out double z)
        {
            x = 1.056 * Pw(l, 599.8, 37.9, 31.0) + 0.362 * Pw(l, 442.0, 16.0, 26.7) - 0.065 * Pw(l, 501.1, 20.4, 26.2);
            y = 0.821 * Pw(l, 568.8, 46.9, 40.5) + 0.286 * Pw(l, 530.9, 16.3, 31.1);
            z = 1.217 * Pw(l, 437.0, 11.8, 36.0) + 0.681 * Pw(l, 459.0, 26.0, 13.8);
        }

        /// <summary>The hue (0..1) of a leaf with this reflectance, seen in white light.</summary>
        static double HueOf(Func<double, double> R)
        {
            double X = 0, Y = 0, Z = 0, sy = 0;
            for (int i = 0; i < NL; i++)
            {
                Cmf(Lam(i), out double cx, out double cy, out double cz); double r = R(Lam(i));
                X += r * cx; Y += r * cy; Z += r * cz; sy += cy;
            }
            X /= sy; Y /= sy; Z /= sy;
            double rr = 3.2406 * X - 1.5372 * Y - 0.4986 * Z, gg = -0.9689 * X + 1.8758 * Y + 0.0415 * Z, bb = 0.0557 * X - 0.2040 * Y + 1.0570 * Z;
            double m = Math.Min(rr, Math.Min(gg, bb));
            if (m < 0) { rr -= m; gg -= m; bb -= m; }
            double mx = Math.Max(rr, Math.Max(gg, bb)), mn = Math.Min(rr, Math.Min(gg, bb)), d = mx - mn;
            if (d <= 0) return 0;
            double h = mx == rr ? (gg - bb) / d : mx == gg ? 2.0 + (bb - rr) / d : 4.0 + (rr - gg) / d;
            h /= 6.0; return h < 0 ? h + 1 : h;
        }

        static double[] winHue;
        static double[] WindowHues()
        {
            if (winHue != null) return winHue;
            var h = new double[NWIN];
            for (int w = 0; w < NWIN; w++) { int ww = w; h[w] = HueOf(l => Window(ww, l, 0.0)); }
            return winHue = h;
        }

        // ------------------------------------------------------------ the light's colour (EvoLighting)
        /// <summary>Linear sRGB of a spectrum (photon flux per step: weighted by photon energy to power first).</summary>
        static void Rgb(Func<int, double> photons, out double r, out double g, out double b)
        {
            double X = 0, Y = 0, Z = 0;
            for (int i = 0; i < NL; i++)
            {
                double l = Lam(i); if (l > 780) break;
                Cmf(l, out double cx, out double cy, out double cz); double e = photons(i) / l;
                X += e * cx; Y += e * cy; Z += e * cz;
            }
            r = Math.Max(0, 3.2406 * X - 1.5372 * Y - 0.4986 * Z); g = Math.Max(0, -0.9689 * X + 1.8758 * Y + 0.0415 * Z); b = Math.Max(0, 0.0557 * X - 0.2040 * Y + 1.0570 * Z);
        }

        static void Light(StarType s, in Atmosphere a, bool sky, out double r, out double g, out double b)
        {
            const double AM = 1.5;                       // a sun part way up the sky
            double T = Temperature(s); var air = a;
            Rgb(i =>
            {
                Taus(Lam(i), air, out double ab, out double sc);
                double p = Planck(Lam(i), T) * Math.Exp(-ab * AM);
                return sky ? p * (1 - Math.Exp(-sc * AM)) : p * Math.Exp(-sc * AM);
            }, out r, out g, out b);
        }

        /// <summary>The colour of the sunlight and of the sky light under this star and air, against the Sun's through
        /// Earth's air (white = as now): channel ratios at the same brightness, softened (power 0.6: the eye adapts to its
        /// light, so a red dwarf's day looks warm, not a deep red), within 0.2..3. A methane haze turns the sky orange, a
        /// hot star's light is bluer, a red dwarf's amber.</summary>
        public static void LightTints(StarType s, in Atmosphere a, out UnityEngine.Color sun, out UnityEngine.Color sky)
        {
            sun = Tint(s, a, false); sky = Tint(s, a, true);
        }

        static UnityEngine.Color Tint(StarType s, in Atmosphere a, bool sky)
        {
            Light(s, a, sky, out double r, out double g, out double b);
            Light(StarType.G, Atmosphere.Earth, sky, out double r0, out double g0, out double b0);
            double tr = r / Math.Max(r0, 1e-30), tg = g / Math.Max(g0, 1e-30), tb = b / Math.Max(b0, 1e-30);
            double lum = 0.2126 * tr + 0.7152 * tg + 0.0722 * tb;
            if (!(lum > 0)) return UnityEngine.Color.white;
            tr = Math.Clamp(Math.Pow(tr / lum, 0.6), 0.2, 3.0); tg = Math.Clamp(Math.Pow(tg / lum, 0.6), 0.2, 3.0); tb = Math.Clamp(Math.Pow(tb / lum, 0.6), 0.2, 3.0);
            lum = 0.2126 * tr + 0.7152 * tg + 0.0722 * tb;
            return new UnityEngine.Color((float)(tr / lum), (float)(tg / lum), (float)(tb / lum), 1f);
        }

        // ------------------------------------------------------------ fitness
        /// <summary>Each of the HUES leaf hues' worth in this light, 0 (the worst) to 1 (the best).</summary>
        public static double[] Fitness(StarType s, in Atmosphere a, double airmass)
        {
            var S = Spectrum(s, a, airmass);
            double edge = RedEdge(S), E = 1240.0 / edge - LOSS;
            var band = new bool[NL]; int nBand = 0; double sBand = 0, pwMax = 0;
            var P = new double[NL];
            for (int i = 0; i < NL; i++)
            {
                band[i] = Lam(i) >= 400 && Lam(i) <= edge; P[i] = S[i] / Lam(i);
                if (band[i]) { nBand++; sBand += S[i]; pwMax = Math.Max(pwMax, P[i]); }
            }
            for (int i = 0; i < NL; i++) P[i] /= pwMax;                                    // the power spectrum
            var flat = new double[NL];
            for (int i = 0; i < NL; i++)
            {
                double grad = i == 0 ? (P[1] - P[0]) / DLAM : i == NL - 1 ? (P[NL - 1] - P[NL - 2]) / DLAM : (P[i + 1] - P[i - 1]) / (2 * DLAM);
                double slope = Math.Abs(grad) * DL;
                flat[i] = P[i] * Math.Clamp(1.0 - slope / Math.Max(P[i], 1e-9) / FLAT, 0.0, 1.0);   // high and flat: noisy
            }
            var hues = WindowHues();
            var F = new double[HUES];
            for (int q = 0; q < HUES; q++) F[q] = double.NegativeInfinity;
            for (int w = 0; w < NWIN; w++)
            {
                double cap = 0, noise = 0;
                for (int i = 0; i < NL; i++)
                {
                    if (!band[i]) continue;
                    double A = 1.0 - Window(w, Lam(i), CAL);
                    cap += A * S[i]; noise += A * flat[i] * P[i];
                }
                double f = cap / sBand * E - W * noise / nBand;
                int bin = (int)(hues[w] * HUES) % HUES;
                F[bin] = Math.Max(F[bin], f);
            }
            for (int pass = 0; pass < HUES; pass++)                                       // hues no leaf lands on: from their neighbours
                for (int q = 0; q < HUES; q++)
                {
                    if (!double.IsNegativeInfinity(F[q])) continue;
                    double l = F[(q + HUES - 1) % HUES], r = F[(q + 1) % HUES]; int n = 0; double sum = 0;
                    if (!double.IsNegativeInfinity(l)) { sum += l; n++; }
                    if (!double.IsNegativeInfinity(r)) { sum += r; n++; }
                    if (n > 0) F[q] = sum / n;
                }
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (var v in F) { lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
            for (int q = 0; q < HUES; q++) F[q] = hi > lo ? (F[q] - lo) / (hi - lo) : 1.0;
            return F;
        }

        /// <summary>The kernel's table: AIRMASSES rows (AIRMASS) of HUES fitnesses.</summary>
        public static double[] Table(StarType s, in Atmosphere a)
        {
            var t = new double[AIRMASSES * HUES];
            for (int m = 0; m < AIRMASSES; m++) Array.Copy(Fitness(s, a, AIRMASS[m]), 0, t, m * HUES, HUES);
            return t;
        }

        /// <summary>The air a low sun shines through at this latitude (|z| / R): about 1 / cos(latitude), at most 4.</summary>
        public static double AirmassAt(double sinLat)
        {
            double s = math.min(1.0, math.abs(sinLat));
            return 1.0 / math.max(0.25, math.sqrt(1.0 - s * s));
        }

        /// <summary>A leaf hue's fitness from a Table (Burst-safe): linear in hue (wrapping) and in air mass.</summary>
        public static double Lookup(in NativeArray<double> t, double hue, double sinLat)
        {
            double am = AirmassAt(sinLat);
            int m0; double mt;
            if (am < 1.5) { m0 = 0; mt = (am - 1.0) / 0.5; }
            else if (am < 2.5) { m0 = 1; mt = am - 1.5; }
            else { m0 = 2; mt = math.min(1.0, (am - 2.5) / 1.5); }
            double x = (hue - math.floor(hue)) * HUES - 0.5;
            int h0 = (int)math.floor(x); double ht = x - h0;
            int a0 = (h0 + HUES) % HUES, a1 = (h0 + 1 + HUES) % HUES;
            double r0 = t[m0 * HUES + a0] * (1 - ht) + t[m0 * HUES + a1] * ht;
            double r1 = t[(m0 + 1) * HUES + a0] * (1 - ht) + t[(m0 + 1) * HUES + a1] * ht;
            return r0 * (1 - mt) + r1 * mt;
        }

        /// <summary>The best leaf hue in a Table at this latitude (managed copy of the table).</summary>
        public static double BestHue(double[] t, double sinLat)
        {
            double am = AirmassAt(sinLat);
            int m = am < 1.25 ? 0 : am < 2.0 ? 1 : am < 3.25 ? 2 : 3;
            int best = 0;
            for (int q = 1; q < HUES; q++) if (t[m * HUES + q] > t[m * HUES + best]) best = q;
            return (best + 0.5) / HUES;
        }
    }
}
