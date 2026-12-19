using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>The main menu's world panel, under the planet: the kind of star and the air (nitrogen, oxygen, carbon
    /// dioxide, methane as partial pressures), and the leaf colour that light favours (Sim.LeafLight), worked out as the
    /// sliders move. The choices go into the live sim's config (liveStar, liveN2..liveCH4) when the world is made.</summary>
    public sealed partial class EvoReplayDirector
    {
        static readonly StarType[] MenuStars = { StarType.F, StarType.G, StarType.K, StarType.EarlyM, StarType.LateM };
        // each star's colour as the eye sees it (blackbody, roughly): blue-white to deep orange
        static readonly Color[] StarTint = { new Color(0.86f, 0.90f, 1f), new Color(1f, 0.96f, 0.88f), new Color(1f, 0.80f, 0.58f),
                                             new Color(1f, 0.66f, 0.40f), new Color(1f, 0.52f, 0.30f) };

        double[] menuFit;                   // LeafLight.Fitness for the panel's star and air (overhead sun)
        StarType menuFitStar; Atmosphere menuFitAir; bool menuFitOk;
        GUIStyle mChip, mSlideName, mSlideVal;

        /// <summary>How tall the panel is (GUI units at scale u).</summary>
        static float WorldPanelHeight(float u) => 306f * u;

        Atmosphere LiveAir => new Atmosphere { n2 = liveN2, o2 = liveO2, co2 = liveCO2, ch4 = liveCH4 };

        void WorldPanel(Rect r, Color tint, float u)
        {
            if (mChip == null || !Mathf.Approximately(mChip.fontSize, Mathf.RoundToInt(16 * u)))
            {
                mChip = new GUIStyle(mButton) { fontSize = Mathf.RoundToInt(16 * u), normal = { textColor = EvoUI.Paper } };
                mSlideName = new GUIStyle(mLabel) { fontSize = Mathf.RoundToInt(13 * u) };
                mSlideVal = new GUIStyle(mHint) { fontSize = Mathf.RoundToInt(14 * u), alignment = TextAnchor.MiddleRight, wordWrap = false };
            }
            float x = r.x, y = r.y, w = r.width;

            // the star: a row of chips
            GUI.Label(new Rect(x, y, w, 20 * u), "STAR", mLabel);
            y += 26 * u;
            float gap = 8 * u, cw = (w - gap * (MenuStars.Length - 1)) / MenuStars.Length, ch = 40 * u;
            for (int i = 0; i < MenuStars.Length; i++)
            {
                var cr = new Rect(x + i * (cw + gap), y, cw, ch);
                if (StarChip(cr, i, liveStar == MenuStars[i], tint, u)) { liveStar = MenuStars[i]; GUI.FocusControl(null); }
            }
            y += ch + 8 * u;
            GUI.Label(new Rect(x, y, w, 20 * u), LeafLight.Blurb(liveStar), mHint);
            y += 30 * u;

            // the air: two by two sliders
            GUI.Label(new Rect(x, y, w, 20 * u), "AIR", mLabel);
            var reset = new Rect(x + w - 92 * u, y - 4 * u, 92 * u, 26 * u);
            if (GlassButton(reset, "Earth", tint, u, false, 14))
            {
                var e = Atmosphere.Earth; liveN2 = e.n2; liveO2 = e.o2; liveCO2 = e.co2; liveCH4 = e.ch4; liveStar = StarType.G;
            }
            y += 30 * u;
            double total = System.Math.Max(1e-9, LiveAir.Total);
            float sw = (w - 24 * u) * 0.5f, sh = 46 * u;
            liveN2 = GasSlider(new Rect(x, y, sw, sh), "NITROGEN  N2", liveN2, 0, 3, false, total, tint, u);
            liveO2 = GasSlider(new Rect(x + sw + 24 * u, y, sw, sh), "OXYGEN  O2", liveO2, 0, 0.5, false, total, tint, u);
            y += sh + 8 * u;
            liveCO2 = GasSlider(new Rect(x, y, sw, sh), "CARBON DIOXIDE  CO2", liveCO2, 1e-5, 1, true, total, tint, u);
            liveCH4 = GasSlider(new Rect(x + sw + 24 * u, y, sw, sh), "METHANE  CH4", liveCH4, 1e-7, 0.1, true, total, tint, u);
            y += sh + 12 * u;

            // what grows here: the leaf colour this light favours
            var air = LiveAir;
            if (!menuFitOk || menuFitStar != liveStar || !Same(menuFitAir, air))
            {
                menuFit = LeafLight.Fitness(liveStar, air, 1.0);
                menuFitStar = liveStar; menuFitAir = air; menuFitOk = true;
            }
            int best = 0;
            for (int q = 1; q < menuFit.Length; q++) if (menuFit[q] > menuFit[best]) best = q;
            float hue = (best + 0.5f) / LeafLight.HUES;
            float d = 26 * u;
            var sr = new Rect(x, y + 2 * u, d, d);
            MR(sr, EvoPalette.SnapHue(hue, 0.62f, 0.56f), d * 0.3f);
            MR(sr, new Color(1, 1, 1, 0.35f), d * 0.3f, 1.2f * u);
            string note = Notes(air, total);
            GUI.Label(new Rect(x + d + 12 * u, y, w - d - 12 * u, 30 * u), $"Leaves here grow best <b>{HueName(hue)}</b>",
                      new GUIStyle(mSub) { fontSize = Mathf.RoundToInt(16 * u), richText = true });
            if (note.Length > 0)                          // what the air does: warnings first, then climate and light
                GUI.Label(new Rect(x, y + 32 * u, w, 40 * u), note, new GUIStyle(mHint) { fontSize = Mathf.RoundToInt(14 * u), richText = true, wordWrap = true, alignment = TextAnchor.UpperLeft });
        }

        static bool Same(in Atmosphere a, in Atmosphere b) => a.n2 == b.n2 && a.o2 == b.o2 && a.co2 == b.co2 && a.ch4 == b.ch4;

        bool StarChip(Rect r, int i, bool on, Color tint, float u)
        {
            bool hover = r.Contains(Event.current.mousePosition) && menuClosingAt < 0f;
            Glass(r, r.height * 0.5f, tint, on ? 1f : hover ? 0.5f : 0f, u, on ? 1.4f : 1f);
            string name = LeafLight.Name(MenuStars[i]);
            float tw = mChip.CalcSize(new GUIContent(name)).x, dot = 10 * u, x0 = r.center.x - (dot + 8 * u + tw) * 0.5f;
            var sc = StarTint[i]; sc.a = on || hover ? 1f : 0.7f;
            for (int g = 2; g >= 1; g--) MR(Grow(new Rect(x0, r.center.y - dot * 0.5f, dot, dot), g * 2.5f * u), new Color(sc.r, sc.g, sc.b, 0.12f), dot);   // a little glow
            MR(new Rect(x0, r.center.y - dot * 0.5f, dot, dot), sc, dot * 0.5f);
            GUI.Label(new Rect(x0 + dot + 8 * u, r.y, tw + 4, r.height), name, new GUIStyle(mChip) { alignment = TextAnchor.MiddleLeft });
            return GUI.Button(r, GUIContent.none, GUIStyle.none) && menuClosingAt < 0f;
        }

        /// <summary>One gas: its name, its share of the air, and a glass slider over its partial pressure (lo..hi bar;
        /// logarithmic for the trace gases, whose interesting range spans powers of ten).</summary>
        double GasSlider(Rect r, string name, double p, double lo, double hi, bool log, double total, Color tint, float u)
        {
            GUI.Label(new Rect(r.x, r.y, r.width, 18 * u), name, mSlideName);
            GUI.Label(new Rect(r.x, r.y, r.width, 18 * u), Share(p, total), mSlideVal);
            var tr = new Rect(r.x, r.y + 24 * u, r.width, 20 * u);
            double t = log ? (System.Math.Log10(System.Math.Max(p, lo)) - System.Math.Log10(lo)) / (System.Math.Log10(hi) - System.Math.Log10(lo))
                           : (p - lo) / (hi - lo);
            float nt = GlassSlider(tr, Mathf.Clamp01((float)t), tint, u);
            if (Mathf.Abs(nt - (float)t) < 1e-6f) return p;
            if (log) return nt <= 0f ? lo : System.Math.Pow(10, System.Math.Log10(lo) + nt * (System.Math.Log10(hi) - System.Math.Log10(lo)));
            return lo + nt * (hi - lo);
        }

        float GlassSlider(Rect r, float t, Color tint, float u)
        {
            int id = GUIUtility.GetControlID(FocusType.Passive);
            var e = Event.current;
            float pad = 9 * u;
            float At(Vector2 m) => Mathf.Clamp01((m.x - r.x - pad) / (r.width - 2 * pad));
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (r.Contains(e.mousePosition) && menuClosingAt < 0f) { GUIUtility.hotControl = id; t = At(e.mousePosition); GUI.FocusControl(null); e.Use(); }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == id) { t = At(e.mousePosition); e.Use(); }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id) { GUIUtility.hotControl = 0; e.Use(); }
                    break;
                case EventType.Repaint:
                {
                    bool hot = GUIUtility.hotControl == id, hover = r.Contains(e.mousePosition);
                    float th = 6 * u, cy = r.center.y;
                    var track = new Rect(r.x + pad, cy - th * 0.5f, r.width - 2 * pad, th);
                    var body = Color.Lerp(GlassBase, tint, 0.2f); body.a = 0.8f;
                    MR(track, body, th * 0.5f);
                    MR(new Rect(track.x, track.y, track.width * t, th), new Color(tint.r, tint.g, tint.b, 0.75f), th * 0.5f);
                    var rim = Color.Lerp(tint, Color.white, 0.4f); rim.a = 0.3f;
                    MR(track, rim, th * 0.5f, 1f * u);
                    float k = (hot ? 18 : hover ? 17 : 15) * u, kx = track.x + track.width * t;
                    MR(Grow(new Rect(kx - k * 0.5f, cy - k * 0.5f, k, k), 3 * u), new Color(tint.r, tint.g, tint.b, hot ? 0.35f : 0.18f), k);
                    MR(new Rect(kx - k * 0.5f, cy - k * 0.5f, k, k), EvoUI.Paper, k * 0.5f);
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

        /// <summary>What the air does to the light, in a few words (the most telling first).</summary>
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
            double dT = AirEffects.GreenhouseK(a);
            if (System.Math.Abs(dT) >= 1.0) parts.Add(dT > 0 ? $"{dT:0} °C warmer" : $"{-dT:0} °C colder");
            double grow = AirEffects.CO2Growth(a);
            if (grow < 0.9 || grow > 1.1) parts.Add(grow > 1 ? $"plants grow {(grow - 1) * 100:0}% faster" : $"plants grow {(1 - grow) * 100:0}% slower");
            if (LeafLight.Haze(a) > 0.3) parts.Add("orange methane haze");
            if (a.o2 < 0.002) parts.Add("no ozone layer");
            if (total > 1.8) parts.Add(total.ToString("0.0") + " bar air");
            else if (total < 0.4) parts.Add("thin air");
            double vis = LeafLight.VisibleShare(liveStar, a);
            if (vis < 0.6) parts.Add($"{vis * 100:0}% of the light reaches the ground");
            return string.Join(", ", parts);
        }

        static string HueName(float h)
        {
            h = Mathf.Repeat(h, 1f);
            return h < 0.035f ? "red" : h < 0.10f ? "orange" : h < 0.18f ? "yellow" : h < 0.26f ? "yellow-green" : h < 0.40f ? "green"
                 : h < 0.47f ? "teal" : h < 0.55f ? "cyan" : h < 0.62f ? "sky blue" : h < 0.70f ? "blue" : h < 0.78f ? "violet"
                 : h < 0.88f ? "purple" : h < 0.955f ? "magenta" : "red";
        }
    }
}
