using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>The main menu's planet dashboard, opened by "Customise planet" (the globe slides left, this slides in on
    /// the right): the kind of star and the air (nitrogen, oxygen, carbon dioxide, methane as partial pressures), a graph
    /// of the starlight above the air and at the ground, the leaf that light favours (Sim.LeafLight), drawn as a leaf,
    /// and how thick the plants grow (plant cover). The choices go into the live sim's config (liveStar, liveN2..liveCH4,
    /// livePlantCover) when the world is made.</summary>
    public sealed partial class EvoReplayDirector
    {
        static readonly StarType[] MenuStars = { StarType.F, StarType.G, StarType.K, StarType.EarlyM, StarType.LateM };
        // each star's colour as the eye sees it (blackbody, roughly): blue-white to deep orange
        static readonly Color[] StarTint = { new Color(0.86f, 0.90f, 1f), new Color(1f, 0.96f, 0.88f), new Color(1f, 0.80f, 0.58f),
                                             new Color(1f, 0.66f, 0.40f), new Color(1f, 0.52f, 0.30f) };
        static readonly Color HoloCyan = new Color(0.45f, 0.93f, 1f);

        double[] menuFit, menuTop, menuGround;          // LeafLight.Fitness and Spectra for the dashboard's star and air
        StarType menuFitStar; Atmosphere menuFitAir; bool menuFitOk;
        float menuLeafHue;
        GUIStyle mChip, mSlideName, mSlideVal, mDashHead, mDashTag, mDashVal, mDashTiny, mDashTinyC;
        float menuDashScale = -1f;

        // the customise view: 0 the plain menu, 1 the dashboard (eased in MenuGUI)
        bool menuCustom;
        float menuCustomAt = -10f;
        const float CustomSecs = 0.75f;

        float CustomT
        {
            get
            {
                float t = Mathf.Clamp01((Time.realtimeSinceStartup - menuCustomAt) / CustomSecs);
                float v = menuCustom ? t : 1f - t;
                return v * v * v * (v * (v * 6f - 15f) + 10f);                 // smootherstep
            }
        }

        void SetCustom(bool on)
        {
            if (on == menuCustom) return;
            float now = Time.realtimeSinceStartup, t = Mathf.Clamp01((now - menuCustomAt) / CustomSecs);
            menuCustom = on;
            menuCustomAt = now - (1f - t) * CustomSecs;                           // reversing mid-slide carries on from where it is
            GUI.FocusControl(null);
        }

        Atmosphere LiveAir => new Atmosphere { n2 = liveN2, o2 = liveO2, co2 = liveCO2, ch4 = liveCH4 };

        /// <summary>The leaf fitness and the spectra for the chosen star and air, worked out again only when they change.</summary>
        void EnsureFit()
        {
            var air = LiveAir;
            if (menuFitOk && menuFitStar == liveStar && Same(menuFitAir, air)) return;
            menuFit = LeafLight.Fitness(liveStar, air, 1.0);
            if (menuTop == null) { menuTop = new double[LeafLight.Bands]; menuGround = new double[LeafLight.Bands]; }
            LeafLight.Spectra(liveStar, air, menuTop, menuGround);
            int best = 0;
            for (int q = 1; q < menuFit.Length; q++) if (menuFit[q] > menuFit[best]) best = q;
            menuLeafHue = (best + 0.5f) / LeafLight.HUES;
            menuFitStar = liveStar; menuFitAir = air; menuFitOk = true;
        }

        /// <summary>One line under the globe saying what the planet is set to.</summary>
        string WorldSummary()
        {
            EnsureFit();
            var a = LiveAir;
            bool earth = liveStar == StarType.G && Same(a, Atmosphere.Earth);
            string air = earth ? "Earth air" : a.Total.ToString("0.0#") + " bar air";
            return $"{LeafLight.Name(liveStar)} star  ·  {air}  ·  {HueName(menuLeafHue)} leaves  ·  {CoverName(livePlantCover).Split(' ')[0].ToLowerInvariant()} plants";
        }

        void DashStyles(float u)
        {
            if (Mathf.Approximately(u, menuDashScale) && mChip != null) return;
            menuDashScale = u;
            var holo = new Color(HoloCyan.r, HoloCyan.g, HoloCyan.b, 0.9f);
            mChip = new GUIStyle(mButton) { fontSize = Mathf.RoundToInt(16 * u), normal = { textColor = EvoUI.Paper } };
            mSlideName = new GUIStyle(mLabel) { fontSize = Mathf.RoundToInt(12 * u), normal = { textColor = new Color(1, 1, 1, 0.62f) } };
            mSlideVal = new GUIStyle(mHint) { fontSize = Mathf.RoundToInt(14 * u), alignment = TextAnchor.MiddleRight, wordWrap = false, normal = { textColor = holo } };
            mDashHead = new GUIStyle(mLabel) { fontSize = Mathf.RoundToInt(15 * u), normal = { textColor = EvoUI.Paper } };
            mDashTag = new GUIStyle(mLabel) { fontSize = Mathf.RoundToInt(12 * u), normal = { textColor = holo } };
            mDashVal = new GUIStyle(mKindName) { fontSize = Mathf.RoundToInt(20 * u) };
            mDashTiny = new GUIStyle(mHint) { fontSize = Mathf.RoundToInt(11 * u), wordWrap = false, normal = { textColor = new Color(1, 1, 1, 0.5f) } };
            mDashTinyC = new GUIStyle(mDashTiny) { alignment = TextAnchor.MiddleCenter };
        }

        /// <summary>How tall the dashboard is (GUI units at scale u).</summary>
        static float DashHeight(float u) => 772f * u;

        /// <summary>The dashboard: a dark holo pane with corner brackets, a header with Done, four readouts, then the star,
        /// the air, the light graph, the leaf and the plant cover. menuAlpha is already faded by the slide.</summary>
        void PlanetDash(Rect r, Color tint, float u, bool interactive)
        {
            DashStyles(u);
            EnsureFit();
            var accent = Color.Lerp(tint, HoloCyan, 0.6f);
            var ev = Event.current;
            float now = Time.realtimeSinceStartup;

            // the pane
            if (ev.type == EventType.Repaint)
            {
                for (int i = 3; i >= 1; i--) MR(Grow(r, i * 4f * u), new Color(accent.r, accent.g, accent.b, 0.018f), 10 * u + i * 4f * u);
                MR(r, new Color(0.02f, 0.035f, 0.06f, 0.78f), 10 * u);
                MR(r, new Color(accent.r, accent.g, accent.b, 0.22f), 10 * u, 1f * u);
                HoloFrame(r, accent, u, now);
            }
            float pad = 28 * u, x = r.x + pad, w = r.width - 2 * pad, y = r.y + 22 * u;

            // header
            GUI.Label(new Rect(x, y, w, 22 * u), "PLANET CONFIGURATION", mDashHead);
            GUI.Label(new Rect(x, y + 20 * u, w, 16 * u), $"SYS-{Mathf.Abs(menuPlanetSeed) % 100000:00000}  //  {menuPlanetName.ToUpperInvariant()}", mDashTiny);
            var done = new Rect(r.xMax - pad - 110 * u, y - 2 * u, 110 * u, 38 * u);
            if (GlassButton(done, "Done", tint, u, false, 16) && interactive) SetCustom(false);
            y += 56 * u;

            // readouts
            var air = LiveAir;
            double total = System.Math.Max(1e-9, air.Total);
            double dT = AirEffects.GreenhouseK(air), vis = LeafLight.VisibleShare(liveStar, air);
            float tg = 10 * u, tw = (w - 3 * tg) / 4f, th = 58 * u;
            Readout(new Rect(x, y, tw, th), "STAR", $"{LeafLight.Temperature(liveStar):#,0} K", accent, u);
            Readout(new Rect(x + (tw + tg), y, tw, th), "PRESSURE", $"{total:0.00} bar", accent, u);
            Readout(new Rect(x + 2 * (tw + tg), y, tw, th), "CLIMATE", System.Math.Abs(dT) < 0.5 ? "Earth-like" : $"{(dT > 0 ? "+" : "-")}{System.Math.Abs(dT):0} °C", accent, u);
            Readout(new Rect(x + 3 * (tw + tg), y, tw, th), "LIGHT AT GROUND", $"{vis * 100:0}%", accent, u);
            y += th + 22 * u;

            // 01 the star
            Section(x, y, w, "01", "STELLAR CLASS", accent, u);
            y += 26 * u;
            float gap = 8 * u, cw = (w - gap * (MenuStars.Length - 1)) / MenuStars.Length, ch = 38 * u;
            for (int i = 0; i < MenuStars.Length; i++)
            {
                var cr = new Rect(x + i * (cw + gap), y, cw, ch);
                if (StarChip(cr, i, liveStar == MenuStars[i], tint, u) && interactive) { liveStar = MenuStars[i]; GUI.FocusControl(null); }
            }
            y += ch + 6 * u;
            GUI.Label(new Rect(x, y, w, 20 * u), LeafLight.Blurb(liveStar), mHint);
            y += 34 * u;

            // 02 the air
            Section(x, y, w, "02", "ATMOSPHERE", accent, u);
            var reset = new Rect(x + w - 92 * u, y - 5 * u, 92 * u, 26 * u);
            if (GlassButton(reset, "Earth", tint, u, false, 13) && interactive)
            {
                var e = Atmosphere.Earth; liveN2 = e.n2; liveO2 = e.o2; liveCO2 = e.co2; liveCH4 = e.ch4; liveStar = StarType.G;
            }
            y += 30 * u;
            float sw = (w - 24 * u) * 0.5f, sh = 44 * u;
            liveN2 = GasSlider(new Rect(x, y, sw, sh), "NITROGEN  N2", liveN2, 0, 3, false, total, accent, u, interactive);
            liveO2 = GasSlider(new Rect(x + sw + 24 * u, y, sw, sh), "OXYGEN  O2", liveO2, 0, 0.5, false, total, accent, u, interactive);
            y += sh + 6 * u;
            liveCO2 = GasSlider(new Rect(x, y, sw, sh), "CARBON DIOXIDE  CO2", liveCO2, 1e-5, 1, true, total, accent, u, interactive);
            liveCH4 = GasSlider(new Rect(x + sw + 24 * u, y, sw, sh), "METHANE  CH4", liveCH4, 1e-7, 0.1, true, total, accent, u, interactive);
            y += sh + 16 * u;

            // 03 the light: above the air and at the ground
            EnsureFit();
            Section(x, y, w, "03", "STARLIGHT SPECTRUM", accent, u);
            GraphLegend(new Rect(x, y, w, 18 * u), accent, u);
            y += 26 * u;
            var gr = new Rect(x, y, w, 132 * u);
            SpectrumGraph(gr, accent, u);
            y += gr.height + 26 * u;

            // 04 what grows: a leaf the colour this light favours, and what the air does
            Section(x, y, w, "04", "BIOSPHERE", accent, u);
            y += 26 * u;
            float lb = 92 * u;
            var leafBox = new Rect(x, y, lb, lb);
            if (ev.type == EventType.Repaint)
            {
                MR(leafBox, new Color(0.02f, 0.05f, 0.08f, 0.6f), 8 * u);
                MR(leafBox, new Color(accent.r, accent.g, accent.b, 0.25f), 8 * u, 1f * u);
                var lc = EvoPalette.SnapHue(menuLeafHue, 0.62f, 0.56f);
                MR(Grow(new Rect(leafBox.center.x, leafBox.center.y, 0, 0), lb * 0.36f), new Color(lc.r, lc.g, lc.b, 0.10f), lb * 0.36f);
                DrawLeaf(leafBox.center, lb * 0.84f, (-42f + Mathf.Sin(now * 0.9f) * 3f) * Mathf.Deg2Rad, lc, u);
            }
            float tx = leafBox.xMax + 16 * u, txw = x + w - tx;
            GUI.Label(new Rect(tx, y, txw, 26 * u), $"Leaves grow best <b>{HueName(menuLeafHue)}</b>",
                      new GUIStyle(mSub) { fontSize = Mathf.RoundToInt(17 * u), richText = true });
            string note = Notes(air, total);
            if (note.Length > 0)
                GUI.Label(new Rect(tx, y + 28 * u, txw, lb - 28 * u), note, new GUIStyle(mHint) { fontSize = Mathf.RoundToInt(13 * u), richText = true, wordWrap = true, alignment = TextAnchor.UpperLeft });
            y += lb + 16 * u;

            // how thick the plants grow: the planet's plant slots (the climate decides where: SimRun.Rain)
            GUI.Label(new Rect(x, y, w, 18 * u), "PLANT COVER", mSlideName);
            GUI.Label(new Rect(x, y, w, 18 * u), CoverName(livePlantCover), mSlideVal);
            float ct = Mathf.InverseLerp(CoverLo, CoverHi, livePlantCover);
            float nct = GlassSlider(new Rect(x, y + 22 * u, w, 20 * u), ct, accent, u, interactive);
            if (Mathf.Abs(nct - ct) > 1e-6f) livePlantCover = Mathf.Round(Mathf.Lerp(CoverLo, CoverHi, nct) * 4f) / 4f;   // quarter steps
        }

        void Section(float x, float y, float w, string num, string name, Color accent, float u)
        {
            GUI.Label(new Rect(x, y, 30 * u, 18 * u), num, mDashTag);
            GUI.Label(new Rect(x + 26 * u, y, w, 18 * u), name, mDashHead);
            if (Event.current.type != EventType.Repaint) return;
            float nw = mDashHead.CalcSize(new GUIContent(name)).x, lx = x + 26 * u + nw + 12 * u;
            MR(new Rect(lx, y + 9 * u, Mathf.Max(0f, x + w - lx), 1f * u), new Color(accent.r, accent.g, accent.b, 0.22f), 0f);
        }

        void Readout(Rect r, string name, string val, Color accent, float u)
        {
            if (Event.current.type == EventType.Repaint)
            {
                MR(r, new Color(accent.r, accent.g, accent.b, 0.06f), 6 * u);
                MR(r, new Color(accent.r, accent.g, accent.b, 0.22f), 6 * u, 1f * u);
                MR(new Rect(r.x, r.y + 10 * u, 2f * u, r.height - 20 * u), new Color(accent.r, accent.g, accent.b, 0.85f), 1f * u);
            }
            GUI.Label(new Rect(r.x + 12 * u, r.y + 8 * u, r.width - 16 * u, 14 * u), name, mDashTiny);
            GUI.Label(new Rect(r.x + 12 * u, r.y + 24 * u, r.width - 14 * u, 26 * u), val, mDashVal);
        }

        /// <summary>Corner brackets, tick marks along the top and a slow scan line: the pane's holo trim.</summary>
        void HoloFrame(Rect r, Color accent, float u, float now)
        {
            float L = 22 * u, t = 2f * u, o = -1f * u;
            var c = new Color(accent.r, accent.g, accent.b, 0.95f);
            MR(new Rect(r.x + o, r.y + o, L, t), c, 0f); MR(new Rect(r.x + o, r.y + o, t, L), c, 0f);
            MR(new Rect(r.xMax - o - L, r.y + o, L, t), c, 0f); MR(new Rect(r.xMax - o - t, r.y + o, t, L), c, 0f);
            MR(new Rect(r.x + o, r.yMax - o - t, L, t), c, 0f); MR(new Rect(r.x + o, r.yMax - o - L, t, L), c, 0f);
            MR(new Rect(r.xMax - o - L, r.yMax - o - t, L, t), c, 0f); MR(new Rect(r.xMax - o - t, r.yMax - o - L, t, L), c, 0f);
            for (int i = 0; i < 12; i++)                                         // ticks after the top-right bracket
                MR(new Rect(r.xMax - 40 * u - i * 7 * u, r.y + 6 * u, 1.2f * u, i % 4 == 0 ? 7 * u : 4 * u), new Color(accent.r, accent.g, accent.b, 0.4f), 0f);
            float sy = r.y + Mathf.Repeat(now * 0.12f, 1f) * r.height;           // the scan line, drifting down
            MR(new Rect(r.x + 1, sy, r.width - 2, 1f * u), new Color(accent.r, accent.g, accent.b, 0.07f), 0f);
            MR(new Rect(r.x + 1, sy - 10 * u, r.width - 2, 10 * u), new Color(accent.r, accent.g, accent.b, 0.02f), 0f);
        }

        // ------------------------------------------------------------ the light graph
        static readonly (string name, double nm, double below)[] GasBands =
        {
            ("O3", 603, 0.95), ("O2", 762, 0.85), ("CH4", 727, 0.85), ("CH4", 887, 0.8), ("H2O", 940, 0.85), ("CO2", 1061, 0.9),
        };
        const double GraphLo = 380, GraphHi = 1100;

        void GraphLegend(Rect r, Color accent, float u)
        {
            float lw = 22 * u, xr = r.xMax;
            string a = "AT GROUND", b = "ABOVE AIR";
            float aw = mDashTiny.CalcSize(new GUIContent(a)).x, bw = mDashTiny.CalcSize(new GUIContent(b)).x;
            float xa = xr - aw, xb = xa - 18 * u - bw - lw - 6 * u;
            GUI.Label(new Rect(xa, r.y, aw + 4, r.height), a, mDashTiny);
            GUI.Label(new Rect(xb + lw + 6 * u, r.y, bw + 4, r.height), b, mDashTiny);
            if (Event.current.type != EventType.Repaint) return;
            float cy = r.y + r.height * 0.5f;
            MR(new Rect(xa - lw - 6 * u, cy - 1f * u, lw, 2f * u), new Color(accent.r, accent.g, accent.b, 1f), 1f * u);
            for (int i = 0; i < 3; i++) MR(new Rect(xb + i * 8 * u, cy - 0.6f * u, 5 * u, 1.2f * u), new Color(1, 1, 1, 0.55f), 0f);
        }

        /// <summary>Photon flux against wavelength, 380-1100 nm: the star above the air (dashed) and what reaches the
        /// ground (filled in the colours the eye would see, infrared a dim crimson), with the gas bands that bite.</summary>
        void SpectrumGraph(Rect r, Color accent, float u)
        {
            int n = LeafLight.Bands;
            float X(double nm) => r.x + r.width * (float)((nm - GraphLo) / (GraphHi - GraphLo));
            float Y(double v) => r.yMax - r.height * 0.9f * Mathf.Clamp01((float)v);
            var ev = Event.current;
            float a = menuAlpha;

            // axis labels (and the gas bands that take a real bite out of the light)
            for (int nm = 400; nm <= 1100; nm += 100)
                GUI.Label(new Rect(X(nm) - 30 * u, r.yMax + 3 * u, 60 * u, 14 * u), nm == 1100 ? "1100 nm" : nm.ToString(), mDashTinyC);
            GUI.Label(new Rect(X(390), r.y + 2 * u, 120 * u, 14 * u), "VISIBLE", mDashTiny);
            GUI.Label(new Rect(X(712), r.y + 2 * u, 120 * u, 14 * u), "INFRARED", mDashTiny);
            var air = LiveAir;
            var bandX = new System.Collections.Generic.List<(float x, float y, string name)>();
            foreach (var b in GasBands)
            {
                double t = LeafLight.Transmission(b.nm, air, 1.0);
                if (t > b.below) continue;
                int i = Mathf.Clamp(Mathf.RoundToInt((float)((b.nm - GraphLo) / 5.0)), 0, n - 1);
                float bx = X(b.nm), by = Y(menuTop[i]) - 16 * u;
                foreach (var q in bandX) if (Mathf.Abs(q.x - bx) < 30 * u && Mathf.Abs(q.y - by) < 13 * u) by = q.y - 14 * u;   // stack neighbours
                by = Mathf.Max(r.y + 16 * u, by);
                bandX.Add((bx, by, b.name));
                GUI.Label(new Rect(bx - 20 * u, by, 40 * u, 13 * u), b.name, mDashTinyC);
            }
            if (HasHaze(air)) GUI.Label(new Rect(X(400), r.y + 16 * u, 160 * u, 14 * u), "HAZE SCATTERS BLUE", mDashTiny);
            if (ev.type != EventType.Repaint) return;

            LoaderMat();
            GL.PushMatrix();
            loaderMat.SetPass(0);
            GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0);
            GL.Begin(GL.QUADS);
            GL.Color(new Color(0.01f, 0.03f, 0.05f, 0.6f * a)); Quad(r.x, r.y, r.xMax, r.yMax);
            var grid = new Color(accent.r, accent.g, accent.b, 0.08f * a);
            GL.Color(grid);
            for (int nm = 400; nm <= 1100; nm += 50) { float gx = X(nm); Quad(gx, r.y, gx + (nm % 100 == 0 ? 1f : 0.5f) * u, r.yMax); }
            for (int k = 0; k <= 4; k++) { float gy = r.yMax - r.height * 0.9f * k / 4f; Quad(r.x, gy, r.xMax, gy + 1f * u); }
            // the visible window, faintly lit
            GL.Color(new Color(1, 1, 1, 0.025f * a)); Quad(r.x, r.y, X(700), r.yMax);

            // the light at the ground, filled with its own colours
            for (int i = 0; i + 1 < n; i++)
            {
                double l0 = LeafLight.Wavelength(i), l1 = LeafLight.Wavelength(i + 1);
                if (l1 > GraphHi) break;
                var c = WaveColour((l0 + l1) * 0.5);
                float x0 = X(l0), x1 = X(l1), y0 = Y(menuGround[i]), y1 = Y(menuGround[i + 1]);
                GL.Color(new Color(c.r, c.g, c.b, 0.12f * a)); GL.Vertex3(x0, r.yMax, 0);
                GL.Color(new Color(c.r, c.g, c.b, 0.75f * a)); GL.Vertex3(x0, y0, 0); GL.Vertex3(x1, y1, 0);
                GL.Color(new Color(c.r, c.g, c.b, 0.12f * a)); GL.Vertex3(x1, r.yMax, 0);
            }
            // the ground curve: a glow and a bright line; above the air: dashed
            for (int pass = 0; pass < 2; pass++)
            {
                GL.Color(pass == 0 ? new Color(accent.r, accent.g, accent.b, 0.12f * a) : new Color(Mathf.Lerp(accent.r, 1f, 0.4f), Mathf.Lerp(accent.g, 1f, 0.4f), Mathf.Lerp(accent.b, 1f, 0.4f), 0.95f * a));
                for (int i = 0; i + 1 < n && LeafLight.Wavelength(i + 1) <= GraphHi; i++)
                    Seg(new Vector2(X(LeafLight.Wavelength(i)), Y(menuGround[i])), new Vector2(X(LeafLight.Wavelength(i + 1)), Y(menuGround[i + 1])), (pass == 0 ? 6f : 1.8f) * u);
            }
            GL.Color(new Color(1, 1, 1, 0.55f * a));
            for (int i = 0; i + 1 < n && LeafLight.Wavelength(i + 1) <= GraphHi; i++)
                if ((i / 2) % 2 == 0) Seg(new Vector2(X(LeafLight.Wavelength(i)), Y(menuTop[i])), new Vector2(X(LeafLight.Wavelength(i + 1)), Y(menuTop[i + 1])), 1.3f * u);
            // the line between seen and unseen
            GL.Color(new Color(1, 1, 1, 0.18f * a));
            for (float yy = r.y; yy < r.yMax; yy += 6 * u) Quad(X(700), yy, X(700) + 1f * u, Mathf.Min(r.yMax, yy + 3 * u));
            // ticks from each band label down to the dip
            GL.Color(new Color(1, 1, 1, 0.3f * a));
            foreach (var q in bandX)
            {
                int i = Mathf.Clamp(Mathf.RoundToInt((q.x - r.x) / r.width * (float)((GraphHi - GraphLo) / 5.0)), 0, n - 1);
                float yb = Y(menuGround[i]) - 2 * u;
                if (yb > q.y + 14 * u) Quad(q.x - 0.5f * u, q.y + 14 * u, q.x + 0.5f * u, yb);
            }
            GL.End();
            GL.PopMatrix();
            // a thin frame
            MR(r, new Color(accent.r, accent.g, accent.b, 0.25f), 2f * u, 1f * u);
        }

        static bool HasHaze(in Atmosphere a) => LeafLight.Haze(a) > 0.3;

        /// <summary>A thick line segment, as a quad (inside GL.QUADS).</summary>
        static void Seg(Vector2 p, Vector2 q, float w)
        {
            var d = q - p; float l = d.magnitude;
            if (l < 1e-4f) return;
            var nn = new Vector2(-d.y, d.x) / l * (w * 0.5f);
            GL.Vertex3(p.x + nn.x, p.y + nn.y, 0); GL.Vertex3(q.x + nn.x, q.y + nn.y, 0);
            GL.Vertex3(q.x - nn.x, q.y - nn.y, 0); GL.Vertex3(p.x - nn.x, p.y - nn.y, 0);
        }

        /// <summary>The colour of light at a wavelength (nm), as the eye sees it; infrared as a dim crimson.</summary>
        static Color WaveColour(double nm)
        {
            float l = (float)nm, r, g, b;
            if (l < 440) { r = -(l - 440) / 60f; g = 0; b = 1; }
            else if (l < 490) { r = 0; g = (l - 440) / 50f; b = 1; }
            else if (l < 510) { r = 0; g = 1; b = -(l - 510) / 20f; }
            else if (l < 580) { r = (l - 510) / 70f; g = 1; b = 0; }
            else if (l < 645) { r = 1; g = -(l - 645) / 65f; b = 0; }
            else { r = 1; g = 0; b = 0; }
            float k = l < 420 ? 0.35f + 0.65f * (l - 380) / 40f : 1f;
            var c = new Color(Mathf.Pow(r * k, 0.8f), Mathf.Pow(g * k, 0.8f), Mathf.Pow(b * k, 0.8f));
            if (l > 700) c = Color.Lerp(new Color(0.85f, 0.1f, 0.15f), new Color(0.35f, 0.12f, 0.22f), Mathf.Clamp01((l - 700) / 250f));
            return c;
        }

        // ------------------------------------------------------------ the leaf
        /// <summary>A leaf, centred at c, len long, pointing along angle ang (radians, screen space): a curved blade with a
        /// light upper half and a shaded lower one, a midrib, side veins, a stalk and a soft shadow.</summary>
        void DrawLeaf(Vector2 c, float len, float ang, Color col, float u)
        {
            const int N = 30;
            var dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)); var nrm = new Vector2(-dir.y, dir.x);
            float bladeLen = len * 0.8f, halfW = bladeLen * 0.27f;
            var basep = c - dir * (len * 0.5f) + dir * (len * 0.2f);
            Vector2 Mid(float t) => basep + dir * (t * bladeLen) + nrm * (Mathf.Sin(t * Mathf.PI) * bladeLen * 0.06f);
            float Half(float t) => halfW * Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Pow(t, 0.72f)), 0.85f);
            float a = menuAlpha;
            Color A(Color k, float al) => new Color(k.r, k.g, k.b, al * a);
            var light = Color.Lerp(col, new Color(1f, 1f, 0.85f), 0.28f);
            var dark = col * 0.55f;

            LoaderMat();
            GL.PushMatrix();
            loaderMat.SetPass(0);
            GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0);
            GL.Begin(GL.QUADS);
            // shadow
            var sh = new Vector2(3f, 5f) * u;
            GL.Color(new Color(0, 0, 0, 0.28f * a));
            for (int i = 0; i < N; i++)
            {
                float t0 = i / (float)N, t1 = (i + 1) / (float)N;
                Vector2 m0 = Mid(t0) + sh, m1 = Mid(t1) + sh;
                GL.Vertex3(m0.x + nrm.x * Half(t0), m0.y + nrm.y * Half(t0), 0); GL.Vertex3(m1.x + nrm.x * Half(t1), m1.y + nrm.y * Half(t1), 0);
                GL.Vertex3(m1.x - nrm.x * Half(t1), m1.y - nrm.y * Half(t1), 0); GL.Vertex3(m0.x - nrm.x * Half(t0), m0.y - nrm.y * Half(t0), 0);
            }
            // stalk
            GL.Color(A(Color.Lerp(dark, new Color(0.35f, 0.28f, 0.15f), 0.3f), 1f));
            var st0 = basep - dir * (len * 0.2f) - nrm * (len * 0.03f);
            Seg(st0, basep - dir * (len * 0.08f), 2.6f * u); Seg(basep - dir * (len * 0.08f), Mid(0.05f), 2.2f * u);
            // the blade: each half shaded from the midrib out
            for (int side = -1; side <= 1; side += 2)
            {
                Color mc = side > 0 ? light : col, ec = side > 0 ? col : dark;
                for (int i = 0; i < N; i++)
                {
                    float t0 = i / (float)N, t1 = (i + 1) / (float)N;
                    Vector2 m0 = Mid(t0), m1 = Mid(t1), e0 = m0 + nrm * (side * Half(t0)), e1 = m1 + nrm * (side * Half(t1));
                    float shade0 = 0.9f + 0.1f * Mathf.Sin(t0 * Mathf.PI), shade1 = 0.9f + 0.1f * Mathf.Sin(t1 * Mathf.PI);
                    GL.Color(A(mc * shade0, 1f)); GL.Vertex3(m0.x, m0.y, 0);
                    GL.Color(A(mc * shade1, 1f)); GL.Vertex3(m1.x, m1.y, 0);
                    GL.Color(A(ec * shade1, 1f)); GL.Vertex3(e1.x, e1.y, 0);
                    GL.Color(A(ec * shade0, 1f)); GL.Vertex3(e0.x, e0.y, 0);
                }
            }
            // the rim, a touch darker
            GL.Color(A(dark, 0.7f));
            for (int side = -1; side <= 1; side += 2)
                for (int i = 0; i < N; i++)
                {
                    float t0 = i / (float)N, t1 = (i + 1) / (float)N;
                    Seg(Mid(t0) + nrm * (side * Half(t0)), Mid(t1) + nrm * (side * Half(t1)), 1f * u);
                }
            // side veins, then the midrib over them
            GL.Color(A(light, 0.55f));
            for (int k = 0; k < 6; k++)
            {
                float t0 = 0.14f + k * 0.13f, t1 = Mathf.Min(0.97f, t0 + 0.12f);
                for (int side = -1; side <= 1; side += 2)
                {
                    var p0 = Mid(t0); var p1 = Mid(t1) + nrm * (side * Half(t1) * 0.78f);
                    var pm = Vector2.Lerp(p0, p1, 0.5f) + nrm * (side * Half(t0) * 0.12f);
                    Seg(p0, pm, 0.9f * u); Seg(pm, p1, 0.8f * u);
                }
            }
            GL.Color(A(Color.Lerp(light, Color.white, 0.25f), 0.85f));
            for (int i = 0; i < N - 2; i++) Seg(Mid(i / (float)N), Mid((i + 1) / (float)N), Mathf.Lerp(2.2f, 0.8f, i / (float)N) * u);
            // a glint along the upper half
            GL.Color(new Color(1, 1, 1, 0.16f * a));
            for (int i = 4; i < N - 6; i++)
            {
                float t0 = i / (float)N, t1 = (i + 1) / (float)N;
                Seg(Mid(t0) + nrm * (Half(t0) * 0.42f), Mid(t1) + nrm * (Half(t1) * 0.42f), 3f * u * Mathf.Sin(t0 * Mathf.PI));
            }
            GL.End();
            GL.PopMatrix();
        }

        // ------------------------------------------------------------ controls
        const float CoverLo = 0.5f, CoverHi = 4f;

        /// <summary>The plant cover in words, with its multiple of the old planet-wide count.</summary>
        static string CoverName(float c) =>
            (c < 0.9f ? "Sparse" : c < 1.6f ? "Open" : c < 2.6f ? "Lush" : "Jungle") + $"  x{c:0.##}";

        static bool Same(in Atmosphere a, in Atmosphere b) => a.n2 == b.n2 && a.o2 == b.o2 && a.co2 == b.co2 && a.ch4 == b.ch4;

        bool StarChip(Rect r, int i, bool on, Color tint, float u)
        {
            bool hover = r.Contains(Event.current.mousePosition) && menuClosingAt < 0f;
            Glass(r, 6 * u, tint, on ? 1f : hover ? 0.5f : 0f, u, on ? 1.4f : 1f);
            if (on && Event.current.type == EventType.Repaint)
                MR(new Rect(r.x + 10 * u, r.yMax - 3 * u, r.width - 20 * u, 2f * u), new Color(HoloCyan.r, HoloCyan.g, HoloCyan.b, 0.9f), 1f * u);
            string name = LeafLight.Name(MenuStars[i]);
            float tw = mChip.CalcSize(new GUIContent(name)).x, dot = 10 * u, x0 = r.center.x - (dot + 8 * u + tw) * 0.5f;
            var sc = StarTint[i]; sc.a = on || hover ? 1f : 0.7f;
            for (int g = 2; g >= 1; g--) MR(Grow(new Rect(x0, r.center.y - dot * 0.5f, dot, dot), g * 2.5f * u), new Color(sc.r, sc.g, sc.b, 0.12f), dot);   // a little glow
            MR(new Rect(x0, r.center.y - dot * 0.5f, dot, dot), sc, dot * 0.5f);
            GUI.Label(new Rect(x0 + dot + 8 * u, r.y, tw + 4, r.height), name, new GUIStyle(mChip) { alignment = TextAnchor.MiddleLeft });
            return GUI.Button(r, GUIContent.none, GUIStyle.none) && menuClosingAt < 0f;
        }

        /// <summary>One gas: its name, its share of the air, and a slider over its partial pressure (lo..hi bar;
        /// logarithmic for the trace gases, whose interesting range spans powers of ten).</summary>
        double GasSlider(Rect r, string name, double p, double lo, double hi, bool log, double total, Color tint, float u, bool interactive)
        {
            GUI.Label(new Rect(r.x, r.y, r.width, 18 * u), name, mSlideName);
            GUI.Label(new Rect(r.x, r.y, r.width, 18 * u), Share(p, total), mSlideVal);
            var tr = new Rect(r.x, r.y + 22 * u, r.width, 20 * u);
            double t = log ? (System.Math.Log10(System.Math.Max(p, lo)) - System.Math.Log10(lo)) / (System.Math.Log10(hi) - System.Math.Log10(lo))
                           : (p - lo) / (hi - lo);
            float nt = GlassSlider(tr, Mathf.Clamp01((float)t), tint, u, interactive);
            if (Mathf.Abs(nt - (float)t) < 1e-6f) return p;
            if (log) return nt <= 0f ? lo : System.Math.Pow(10, System.Math.Log10(lo) + nt * (System.Math.Log10(hi) - System.Math.Log10(lo)));
            return lo + nt * (hi - lo);
        }

        /// <summary>A slim holo slider: a segmented track, a lit fill and a diamond-ish knob.</summary>
        float GlassSlider(Rect r, float t, Color tint, float u, bool interactive = true)
        {
            int id = GUIUtility.GetControlID(FocusType.Passive);
            var e = Event.current;
            float pad = 9 * u;
            float At(Vector2 m) => Mathf.Clamp01((m.x - r.x - pad) / (r.width - 2 * pad));
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (interactive && r.Contains(e.mousePosition) && menuClosingAt < 0f) { GUIUtility.hotControl = id; t = At(e.mousePosition); GUI.FocusControl(null); e.Use(); }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == id) { t = At(e.mousePosition); e.Use(); }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id) { GUIUtility.hotControl = 0; e.Use(); }
                    break;
                case EventType.Repaint:
                {
                    bool hot = GUIUtility.hotControl == id, hover = interactive && r.Contains(e.mousePosition);
                    float th = 4 * u, cy = r.center.y;
                    var track = new Rect(r.x + pad, cy - th * 0.5f, r.width - 2 * pad, th);
                    MR(track, new Color(1, 1, 1, 0.07f), 1f * u);
                    for (int i = 1; i < 10; i++)                                   // segment notches
                        MR(new Rect(track.x + track.width * i / 10f, cy - 4 * u, 1f * u, 8 * u), new Color(1, 1, 1, 0.12f), 0f);
                    MR(new Rect(track.x, track.y, track.width * t, th), new Color(tint.r, tint.g, tint.b, 0.85f), 1f * u);
                    MR(new Rect(track.x, track.y - 2 * u, track.width * t, th + 4 * u), new Color(tint.r, tint.g, tint.b, 0.12f), 2f * u);
                    float k = (hot ? 15 : hover ? 14 : 12) * u, kx = track.x + track.width * t;
                    MR(Grow(new Rect(kx - k * 0.5f, cy - k * 0.5f, k, k), 4 * u), new Color(tint.r, tint.g, tint.b, hot ? 0.35f : 0.16f), k);
                    MR(new Rect(kx - k * 0.5f, cy - k * 0.5f, k, k), new Color(0.03f, 0.06f, 0.09f, 0.95f), k * 0.5f);
                    MR(new Rect(kx - k * 0.5f, cy - k * 0.5f, k, k), new Color(Mathf.Lerp(tint.r, 1, 0.4f), Mathf.Lerp(tint.g, 1, 0.4f), Mathf.Lerp(tint.b, 1, 0.4f), 1f), k * 0.5f, 1.6f * u);
                    MR(new Rect(kx - 1.5f * u, cy - 1.5f * u, 3 * u, 3 * u), EvoUI.Paper, 1.5f * u);
                    break;
                }
            }
            return t;
        }

        /// <summary>A gas's share of the air: percent, or parts per million when it's a trace.</summary>
        static string Share(double p, double total)
        {
            double f = p / total;
            if (p <= 0) return "none";
            if (f >= 0.1) return (f * 100).ToString("0") + "%";
            if (f >= 0.01) return (f * 100).ToString("0.0") + "%";
            if (f >= 1e-4) return (f * 100).ToString("0.00") + "%";
            double ppm = f * 1e6;
            return (ppm >= 10 ? ppm.ToString("0") : ppm.ToString("0.0")) + " ppm";
        }

        /// <summary>What the air does, in a few words (the most telling first). The readouts above carry temperature,
        /// pressure and ground light, so those aren't repeated here.</summary>
        string Notes(in Atmosphere a, double total)
        {
            var parts = new System.Collections.Generic.List<string>();
            // animals first: a world they can't live on is the thing to know
            double o2 = AirEffects.O2Rel(a);
            if (o2 < 0.15) parts.Add("<color=#ff8a70>too little oxygen for animals</color>");
            else if (o2 < 0.5) parts.Add("<color=#ffc070>thin oxygen: big animals struggle</color>");
            else if (o2 > 1.3) parts.Add("rich oxygen: big bodies are cheap");
            double fire = AirEffects.FireFactor(a);
            if (fire <= 0.0) parts.Add("nothing burns");
            else if (fire > 1.3) parts.Add("wildfires spread fast");
            double rainK = AirEffects.RainScale(a);           // with the rain map: wetter or drier, belts moved
            if (rainK > 1.12) parts.Add("rainier, dry belts pushed poleward");
            else if (rainK < 0.88) parts.Add("drier, deserts spread");
            double wue = AirEffects.WaterUse(a);
            if (wue > 1.15) parts.Add("plants need less water");
            else if (wue < 0.85) parts.Add("plants need more water");
            double grow = AirEffects.CO2Growth(a);
            if (grow < 0.9 || grow > 1.1) parts.Add(grow > 1 ? $"plants grow {(grow - 1) * 100:0}% faster" : $"plants grow {(1 - grow) * 100:0}% slower");
            if (LeafLight.Haze(a) > 0.3) parts.Add("orange methane haze");
            if (a.o2 < 0.002) parts.Add("no ozone layer");
            if (total < 0.4) parts.Add("thin air");
            if (parts.Count == 0) parts.Add("Air much like Earth's: nothing unusual for plants or animals");
            string s = string.Join(", ", parts);
            return char.ToUpperInvariant(s[0]) + s.Substring(1) + ".";
        }

        static string HueName(float h)
        {
            h = Mathf.Repeat(h, 1f);
            return h < 0.035f ? "red" : h < 0.10f ? "orange" : h < 0.18f ? "yellow" : h < 0.26f ? "yellow-green" : h < 0.40f ? "green"
                 : h < 0.47f ? "teal" : h < 0.55f ? "cyan" : h < 0.62f ? "sky blue" : h < 0.70f ? "blue" : h < 0.78f ? "violet"
                 : h < 0.88f ? "purple" : h < 0.955f ? "magenta" : "red";
        }

        // ------------------------------------------------------------ the holo ring round the globe while customising
        /// <summary>Two thin rings round the planet, slowly turning, with tick marks: the "scanner" look of the dashboard.</summary>
        void GlobeHud(float cx, float cy, float rad, Color accent, float u, float k)
        {
            if (Event.current.type != EventType.Repaint || k <= 0.001f) return;
            float now = Time.realtimeSinceStartup, a = menuAlpha * k;
            LoaderMat();
            GL.PushMatrix();
            loaderMat.SetPass(0);
            GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0);
            GL.Begin(GL.QUADS);
            void Arc(float r0, float a0, float a1, float w, Color c)
            {
                GL.Color(c);
                int s = Mathf.Max(2, Mathf.CeilToInt((a1 - a0) * r0 / (6f * u)));
                for (int i = 0; i < s; i++)
                {
                    float t0 = Mathf.Lerp(a0, a1, i / (float)s), t1 = Mathf.Lerp(a0, a1, (i + 1) / (float)s);
                    Seg(new Vector2(cx + Mathf.Cos(t0) * r0, cy + Mathf.Sin(t0) * r0), new Vector2(cx + Mathf.Cos(t1) * r0, cy + Mathf.Sin(t1) * r0), w);
                }
            }
            var c1 = new Color(accent.r, accent.g, accent.b, 0.5f * a);
            float r1 = rad * 1.22f, spin = now * 0.12f;
            for (int q = 0; q < 4; q++) Arc(r1, spin + q * Mathf.PI * 0.5f + 0.12f, spin + (q + 1) * Mathf.PI * 0.5f - 0.12f, 1.4f * u, c1);
            float r2 = rad * 1.3f;
            GL.Color(new Color(accent.r, accent.g, accent.b, 0.35f * a));
            for (int i = 0; i < 72; i++)
            {
                float t = -spin * 0.6f + i * Mathf.PI * 2f / 72f, l = (i % 6 == 0 ? 9f : 4f) * u;
                var d = new Vector2(Mathf.Cos(t), Mathf.Sin(t));
                Seg(new Vector2(cx, cy) + d * r2, new Vector2(cx, cy) + d * (r2 + l), 1f * u);
            }
            // a sweeping bright arc
            Arc(r2 - 4 * u, now * 0.9f, now * 0.9f + 0.6f, 2.2f * u, new Color(accent.r, accent.g, accent.b, 0.65f * a));
            GL.End();
            GL.PopMatrix();
        }
    }
}
