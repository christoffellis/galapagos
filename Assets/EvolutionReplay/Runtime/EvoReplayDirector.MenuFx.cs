using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>The main menu's look ("glass"): frosted glass controls tinted by the planet on show, SVG icons, a name for
    /// each world, and the storm that clouds the planet over while the seed changes.</summary>
    public sealed partial class EvoReplayDirector
    {
        // ------------------------------------------------------------ glass
        static readonly Color GlassBase = new Color(0.05f, 0.065f, 0.10f, 1f);
        float menuAlpha = 1f;                                           // the menu's fade, applied to every shape drawn here

        /// <summary>EvoUI.Round, faded with the menu (the coloured DrawTexture ignores GUI.color).</summary>
        void MR(Rect r, Color c, float radius, float line = 0f) { c.a *= menuAlpha; EvoUI.Round(r, c, radius, line); }

        static Rect Grow(Rect r, float s) => new Rect(r.x - s, r.y - s, r.width + 2 * s, r.height + 2 * s);

        /// <summary>A frosted glass pane: a dark body leaning to the tint, a frosted upper half, a thin bright rim with a
        /// glint along the top, a soft glow round it. lit 0 at rest, 1 hovered or picked.</summary>
        void Glass(Rect r, float rad, Color tint, float lit, float u, float glow = 1f)
        {
            if (Event.current.type != EventType.Repaint) return;
            for (int i = 3; i >= 1; i--)
            {
                float s = i * 3.5f * u;
                MR(Grow(r, s), new Color(tint.r, tint.g, tint.b, (0.016f + 0.03f * lit) * glow), rad + s);
            }
            var body = Color.Lerp(GlassBase, tint, 0.14f + 0.1f * lit); body.a = 0.66f;
            MR(r, body, rad);
            MR(new Rect(r.x + 1.5f * u, r.y + 1.5f * u, r.width - 3f * u, r.height * 0.5f), new Color(1, 1, 1, 0.03f + 0.025f * lit), Mathf.Max(0f, rad - 1.5f * u));
            var rim = Color.Lerp(tint, Color.white, 0.4f); rim.a = (0.26f + 0.44f * lit) * Mathf.Min(1f, glow);
            MR(r, rim, rad, 1.2f * u);
            MR(new Rect(r.x + rad, r.y + 0.6f * u, r.width - 2f * rad, 1.1f * u), new Color(1, 1, 1, 0.16f + 0.16f * lit), 0.5f * u);
        }

        bool GlassButton(Rect r, string text, Color tint, float u, bool primary = false, int fontSize = 18)
        {
            bool hover = r.Contains(Event.current.mousePosition) && menuClosingAt < 0f;
            if (primary)
            {   // the one to press: a coloured core in the glass, breathing slowly
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.realtimeSinceStartup * 2.2f);
                Glass(r, r.height * 0.5f, tint, hover ? 1f : 0.45f + 0.25f * pulse, u, 1.8f);
                MR(Grow(r, -3f * u), new Color(tint.r, tint.g, tint.b, hover ? 0.42f : 0.3f), r.height * 0.5f - 3f * u);
            }
            else Glass(r, r.height * 0.5f, tint, hover ? 1f : 0f, u);
            var st = new GUIStyle(mButton) { fontSize = Mathf.RoundToInt(fontSize * u), normal = { textColor = EvoUI.Paper } };
            GUI.Label(r, text, st);
            return GUI.Button(r, GUIContent.none, GUIStyle.none) && menuClosingAt < 0f;
        }

        bool KindCard(Rect r, PlayerKind kind, bool on, Color tint, float u)
        {
            bool hover = r.Contains(Event.current.mousePosition) && menuClosingAt < 0f;
            Glass(r, 16 * u, tint, on ? 1f : hover ? 0.5f : 0f, u, on ? 1.4f : 1f);
            float d = 34 * u;
            var ic = new Rect(r.x + 22 * u, r.center.y - d * 0.5f, d, d);
            Icon(ic, KindIcon(kind), on ? 1f : hover ? 0.8f : 0.55f);
            float tx = ic.xMax + 20 * u;
            GUI.Label(new Rect(tx, r.y + 12 * u, r.width - (tx - r.x), 30 * u), KindName(kind), mKindName);
            GUI.Label(new Rect(tx, r.y + 42 * u, r.width - (tx - r.x) - 10 * u, 22 * u), KindBlurb(kind), mKindDesc);
            return GUI.Button(r, GUIContent.none, GUIStyle.none) && menuClosingAt < 0f;
        }

        static string KindIcon(PlayerKind k) => k == PlayerKind.Grazer ? MenuIcons.Leaf : k == PlayerKind.Predator ? MenuIcons.Jaws : MenuIcons.Carcass;

        /// <summary>An SVG icon (MenuIcons), cream, faded with the menu.</summary>
        void Icon(Rect r, string svg, float alpha)
        {
            if (Event.current.type != EventType.Repaint) return;
            var tex = MenuIcons.Get(svg);
            if (tex == null) return;
            var c = EvoUI.Paper; c.a = alpha * menuAlpha;
            GUI.DrawTexture(r, tex, ScaleMode.ScaleToFit, true, 0f, c, 0f, 0f);
        }

        /// <summary>A glass button with an icon before its text (or the icon alone, centred, when text is empty).</summary>
        bool GlassIconButton(Rect r, string svg, string text, Color tint, float u, bool primary = false, int fontSize = 18)
        {
            bool hit = GlassButton(r, "", tint, u, primary, fontSize);
            bool hover = r.Contains(Event.current.mousePosition) && menuClosingAt < 0f;
            float isz = Mathf.Round(r.height * (string.IsNullOrEmpty(text) ? 0.46f : 0.42f));
            var st = new GUIStyle(mButton) { fontSize = Mathf.RoundToInt(fontSize * u), normal = { textColor = EvoUI.Paper } };
            float tw = string.IsNullOrEmpty(text) ? 0f : st.CalcSize(new GUIContent(text)).x, gap = tw > 0f ? 12f * u : 0f;
            float x0 = r.center.x - (isz + gap + tw) * 0.5f;
            Icon(new Rect(x0, r.center.y - isz * 0.5f, isz, isz), svg, hover || primary ? 1f : 0.8f);
            if (tw > 0f) GUI.Label(new Rect(x0 + isz + gap, r.y, tw + 4f, r.height), text, new GUIStyle(st) { alignment = TextAnchor.MiddleLeft });
            return hit;
        }

        // ------------------------------------------------------------ the reroll die
        int menuDieFace = 5; float menuDieRolledAt = -10f;

        bool DieButton(Rect r, Color tint, float u)
        {
            bool hover = r.Contains(Event.current.mousePosition) && menuClosingAt < 0f;
            Glass(r, 14 * u, tint, hover ? 1f : 0f, u);
            if (Event.current.type == EventType.Repaint)
            {
                float t = Mathf.Clamp01((Time.realtimeSinceStartup - menuDieRolledAt) / 0.45f);
                float spin = (1f - t) * (1f - t) * 300f, hop = Mathf.Sin(t * Mathf.PI) * 5f * u;
                float s = r.height * 0.42f;
                var die = new Rect(r.center.x - s * 0.5f, r.center.y - s * 0.5f - hop, s, s);
                var keep = GUI.matrix;
                if (spin > 0.5f) GUIUtility.RotateAroundPivot(spin, die.center);
                var ink = new Color(EvoUI.Paper.r, EvoUI.Paper.g, EvoUI.Paper.b, hover ? 1f : 0.82f);
                MR(die, ink, s * 0.24f, 1.6f * u);
                float p = s * 0.15f, lo = s * 0.27f, mid = s * 0.5f, hi = s * 0.73f;
                void Pip(float px, float py) => MR(new Rect(die.x + px - p * 0.5f, die.y + py - p * 0.5f, p, p), ink, p * 0.5f);
                int f = menuDieFace;
                if (f % 2 == 1) Pip(mid, mid);
                if (f >= 2) { Pip(lo, lo); Pip(hi, hi); }
                if (f >= 4) { Pip(hi, lo); Pip(lo, hi); }
                if (f == 6) { Pip(lo, mid); Pip(hi, mid); }
                GUI.matrix = keep;
            }
            bool hit = GUI.Button(r, GUIContent.none, GUIStyle.none) && menuClosingAt < 0f;
            if (hit) { menuDieFace = 1 + (menuDieFace + Random.Range(0, 5)) % 6; menuDieRolledAt = Time.realtimeSinceStartup; }
            return hit;
        }

        // ------------------------------------------------------------ a name for each world
        static readonly string[] NameOnset = { "", "b", "c", "d", "f", "g", "l", "m", "n", "p", "r", "s", "t", "v", "z", "qu", "ch", "br", "tr", "es" };
        static readonly string[] NameVowel = { "a", "e", "i", "o", "u", "a", "o", "ia", "ue" };
        static readonly string[] NameCoda = { "", "", "", "", "n", "r", "s", "l" };

        /// <summary>A typed word names its own world; a number gets a name grown from it (the same seed, the same name).</summary>
        static string WorldName(string typed, int seed)
        {
            typed = (typed ?? "").Trim();
            if (typed.Length > 0 && !int.TryParse(typed, out _))
                return char.ToUpperInvariant(typed[0]) + (typed.Length > 1 ? typed.Substring(1) : "");
            var rng = new System.Random(seed * 7919 + 17);
            int syl = 2 + (rng.Next(3) == 0 ? 1 : 0);
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < syl; i++)
            {
                string on = NameOnset[rng.Next(NameOnset.Length)];
                if (i > 0 && on.Length == 0) on = NameOnset[1 + rng.Next(NameOnset.Length - 2)];
                sb.Append(on).Append(NameVowel[rng.Next(NameVowel.Length)]);
                if (i == syl - 1 || rng.Next(4) == 0) sb.Append(NameCoda[rng.Next(NameCoda.Length)]);
            }
            string s = sb.ToString();
            return char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        // ------------------------------------------------------------ the storm: clouds flood the globe while the seed changes
        // The planet is a still picture. When the seed changes, clouds swirl in over it (MenuStorm shader, a small tileable
        // noise texture) until the globe is covered; under them the picture is swapped for the new world as soon as its bake
        // is in (the storm stays closed until then), then the clouds wind off it. A new seed mid-storm just thickens it again.
        Texture2D menuPlanet, menuPlanetNext, menuStormNoise;
        bool menuStorm, menuSwapped;
        float menuStormT, menuStormLast = -1f, menuPlanetShownAt = -100f;
        Color menuTintFrom = EvoPalette.Get(41), menuTintTo = EvoPalette.Get(41), menuNextTint;
        // the clouds: how cloudy this world is at rest, where its weather sits in the noise, how far it has drifted
        float menuCloudBase = 0.36f, menuNextCloudBase, menuCloudSwirl;
        Vector4 menuCloudShift, menuNextCloudShift;
        string menuNextName = "";
        static Material menuStormMat;
        static bool menuStormMatTried;
        const float StormSecs = 1.7f, StormHold = 0.45f;

        bool Storming => menuStorm;
        float StormT => menuStorm ? menuStormT : 1f;

        /// <summary>How much of the globe the clouds cover at t: in over the first part, held, then off.</summary>
        static float StormCover(float t) => t < StormHold ? Mathf.SmoothStep(0f, 1f, t / 0.38f) : 1f - Mathf.SmoothStep(0f, 1f, (t - 0.55f) / 0.45f);

        Color MenuTint => menuStorm && menuSwapped ? Color.Lerp(menuTintFrom, menuTintTo, Mathf.Clamp01((menuStormT - StormHold) / 0.4f)) : menuTintTo;

        /// <summary>A new seed: bring the clouds in now, while its picture bakes.</summary>
        void BeginStorm()
        {
            if (!menuStorm) { menuStorm = true; menuStormT = 0f; }
            else if (menuStormT > StormHold) menuStormT = 0.38f * StormCover(menuStormT);   // clearing: close in again from as covered as it is
            menuSwapped = false;
        }

        /// <summary>The bake is in: show it at once if nothing is showing, else hand it to the storm to swap in under cover.</summary>
        void PlanetReady(Texture2D tex, Color tint, string name)
        {
            if (menuPlanet == null || !menuStorm)
            {
                DestroyTex(ref menuPlanet);
                if (menuPlanetShownAt < 0f) menuPlanetShownAt = Time.realtimeSinceStartup;
                menuPlanet = tex; menuTintTo = tint; menuPlanetName = name;
                CloudLook(menuPlanetSeed, out menuCloudBase, out menuCloudShift);
                return;
            }
            DestroyTex(ref menuPlanetNext);
            menuPlanetNext = tex; menuNextTint = tint; menuNextName = name;
            CloudLook(menuPlanetSeed, out menuNextCloudBase, out menuNextCloudShift);
        }

        /// <summary>Once a frame: on through the storm (held covered until the new picture is in), swapping under it.</summary>
        void StepStorm(float now)
        {
            float dt = menuStormLast < 0f ? 0f : Mathf.Clamp(now - menuStormLast, 0f, 0.1f);
            menuStormLast = now;
            // the drift: a turn every few minutes, and in a storm a gust that winds them about half a turn more
            menuCloudSwirl += (0.004f + (menuStorm ? 0.9f * Mathf.Sin(Mathf.PI * menuStormT) / StormSecs : 0f)) * dt;
            if (!menuStorm) return;
            float next = menuStormT + dt / StormSecs;
            if (!menuSwapped && next >= StormHold)
            {
                if (menuPlanetNext != null)
                {
                    DestroyTex(ref menuPlanet);
                    menuPlanet = menuPlanetNext; menuPlanetNext = null;
                    menuTintFrom = menuTintTo; menuTintTo = menuNextTint; menuPlanetName = menuNextName;
                    menuCloudBase = menuNextCloudBase; menuCloudShift = menuNextCloudShift;          // under full cover: unseen
                    menuSwapped = true;
                }
                else next = StormHold;                              // still baking: stay covered
            }
            menuStormT = next;
            if (menuStormT >= 1f) { menuStorm = false; menuSwapped = false; }
        }

        void DrawStorm(Rect r)
        {
            if (Event.current.type != EventType.Repaint) return;
            float now = Time.realtimeSinceStartup;
            StepStorm(now);
            if (menuStormMat == null)
            {
                if (menuStormMatTried) return;
                menuStormMatTried = true;
                var sh = Shader.Find("Hidden/Evolution/MenuStorm");
                if (sh == null) { Debug.LogWarning("[EvolutionReplay] menu cloud shader missing: the menu planet has no clouds, and seed changes cut straight over"); return; }
                menuStormMat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
            }
            if (menuStormNoise == null) menuStormNoise = BakeStormNoise(512);
            var m = menuStormMat;
            m.SetTexture("_Noise", menuStormNoise);
            m.SetFloat("_Cover", menuStorm ? Mathf.Lerp(menuCloudBase, 1f, StormCover(menuStormT)) : menuCloudBase);
            m.SetFloat("_Swirl", menuCloudSwirl);                                      // in turns round the planet's axis
            m.SetVector("_Shift", menuCloudShift);
            var n = RingNormal; var e1 = Vector3.Cross(n, Vector3.forward).normalized; var e2 = Vector3.Cross(e1, n);
            m.SetVector("_E1", e1); m.SetVector("_N", n); m.SetVector("_E2", e2);
            m.SetFloat("_T", now);
            m.SetVector("_Sun", MenuSun);
            m.SetVector("_Night", Raw(EvoPalette.Get(44) * 0.6f)); m.SetVector("_Air", Raw(EvoPalette.Get(48)));
            m.SetFloat("_Alpha", menuAlpha); m.SetFloat("_Extent", PlanetExtent);
            m.SetFloat("_Linear", QualitySettings.activeColorSpace == ColorSpace.Linear ? 1f : 0f);
            Graphics.DrawTexture(r, Texture2D.whiteTexture, m);
        }

        /// <summary>A world's weather: how cloudy at rest, and where in the noise its clouds sit.</summary>
        static void CloudLook(int seed, out float cover, out Vector4 shift)
        {
            var rng = new System.Random(seed * 31 + 7);
            cover = 0.28f + 0.16f * (float)rng.NextDouble();
            shift = new Vector4((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble());
        }

        static Vector4 Raw(Color c) => new Vector4(c.r, c.g, c.b, c.a);                // sRGB as is: the shader lights in sRGB like the bake

        /// <summary>The storm's clouds: two tileable value-noise fields (r: broad billows, g: finer), made once.</summary>
        static Texture2D BakeStormNoise(int n)
        {
            var px = new Color32[n * n];
            System.Threading.Tasks.Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n, v = (y + 0.5f) / n;
                    px[y * n + x] = new Color32((byte)(TileFbm(u, v, 4, 6, 911) * 255f), (byte)(TileFbm(u, v, 8, 5, 1777) * 255f), 0, 255);
                }
            });
            var t = new Texture2D(n, n, TextureFormat.RGBA32, true, true)
            { name = "Menu storm noise", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, hideFlags = HideFlags.HideAndDontSave };
            t.SetPixels32(px); t.Apply(true, true);
            return t;
        }

        /// <summary>Value noise on a torus (the lattice wraps at the period), summed in octaves: 0..1, seamless at 0 and 1.</summary>
        static float TileFbm(float u, float v, int period, int oct, int seed)
        {
            float sum = 0f, amp = 0.5f, norm = 0f;
            for (int o = 0; o < oct; o++)
            {
                int P = period << o;
                float x = u * P, y = v * P;
                int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
                float fx = x - x0, fy = y - y0;
                fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
                int xa = x0 % P, xb = (x0 + 1) % P, ya = y0 % P, yb = (y0 + 1) % P;
                int s = seed + o * 101;
                float a = Mathf.Lerp(Hash3(xa, ya, 0, s), Hash3(xb, ya, 0, s), fx), b = Mathf.Lerp(Hash3(xa, yb, 0, s), Hash3(xb, yb, 0, s), fx);
                sum += amp * Mathf.Lerp(a, b, fy); norm += amp; amp *= 0.5f;
            }
            return sum / norm;
        }

        /// <summary>The planet's own colour, a little brighter and richer, for the glass.</summary>
        static Color TintFrom(Color avg)
        {
            Color.RGBToHSV(avg, out float h, out float s, out float v);
            return Color.HSVToRGB(h, Mathf.Clamp(s * 1.25f, 0.3f, 0.65f), Mathf.Clamp(v * 1.5f, 0.6f, 0.88f));
        }
    }
}
