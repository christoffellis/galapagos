using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>What the player starts as: the three land kinds the live sim founds (SimRun.FoundAnimal).
    /// A bottom feeder is the sim's scavenger (a carrion gut, eats the dead).</summary>
    public enum PlayerKind { Grazer, Predator, BottomFeeder }

    /// <summary>The main menu: a starfield and a ringed planet, a seed to grow the world from and the kind of animal to
    /// play. Once the world is made and populated the player is put in the body of one of that kind (EnterAsCreature).
    /// Drawn in IMGUI with GL like the loader, so nothing in the scene has to exist before the seed is picked.</summary>
    public sealed partial class EvoReplayDirector
    {
        [Header("Main menu (a build always shows the menu and starts you as a creature)")]
        [Tooltip("Live: once the world is populated, put the player in the body of an animal of Creature Kind. Off = watch from above. Always on in a build.")]
        public bool startAsCreature = true;
        [Tooltip("The kind of animal to start as. The menu sets it; with Skip Homepage this one is used.")]
        public PlayerKind creatureKind = PlayerKind.Grazer;
        [Tooltip("Editor testing: go straight into the world with Live Seed and Creature Kind, without the main menu. Always off in a build.")]
        public bool skipHomepage = false;
        [Tooltip("The big title on the main menu.")]
        public string menuTitle = "Evolution";

        bool menuOpen;
        float menuOpenedAt, menuClosingAt = -1f;
        const float MenuFadeSecs = 0.45f;
        string menuSeedText = "";
        int menuPlanetSeed = int.MinValue;
        float menuSeedEditedAt;
        Texture2D menuPlanet, menuRingBack, menuRingFront;
        float menuStyleScale = -1f;
        GUIStyle mTitle, mSub, mLabel, mField, mHint, mKindName, mKindDesc, mButton;

        /// <summary>Production builds always open on the menu and put you in a body; batch runs (the shot tools) never wait on it.</summary>
        void Awake()
        {
#if !UNITY_EDITOR
            live = true; startAsCreature = true; skipHomepage = false;
#endif
            EvoDisplay.ApplySaved();                 // the build: fullscreen or windowed, as it was left
        }

        bool ShowMenu => live && !skipHomepage && !Application.isBatchMode;

        void OpenMenu()
        {
            menuOpen = true; menuOpenedAt = Time.realtimeSinceStartup; menuClosingAt = -1f;
            menuSeedText = liveSeed.ToString();
            BuildMenuRing();
        }

        void BeginFromMenu()
        {
            if (menuClosingAt >= 0f) return;
            string s = menuSeedText.Trim();
            liveSeed = SeedFrom(s);
            if (s.Length == 0) menuSeedText = liveSeed.ToString();              // empty: a random world, shown as it fades
            menuClosingAt = Time.realtimeSinceStartup;
            Debug.Log($"[EvolutionReplay] menu: seed {liveSeed}, {(startAsCreature ? KindName(creatureKind) : "watching")}");
        }

        void CloseMenu()
        {
            menuOpen = false;
            // the loader takes over from this frame (Start begins the steps on the next): no gap with nothing to draw
            loading = true; loadStart = phaseStart = Time.realtimeSinceStartup; loadPhase = null; loadLog.Clear();
            DestroyTex(ref menuPlanet); DestroyTex(ref menuRingBack); DestroyTex(ref menuRingFront);
        }

        static void DestroyTex(ref Texture2D t) { if (t != null) Destroy(t); t = null; }

        /// <summary>A number is the seed itself; anything else (a word, a name) is hashed into one, so any text makes a world.</summary>
        static int SeedFrom(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0) return Random.Range(1, 1000000);
            if (int.TryParse(s, out int n)) return n;
            uint h = 2166136261;
            foreach (char c in s.ToLowerInvariant()) { h ^= c; h *= 16777619; }
            return (int)(h & 0x7fffffff);
        }

        static string KindName(PlayerKind k) => k == PlayerKind.Grazer ? "Grazer" : k == PlayerKind.Predator ? "Predator" : "Bottom feeder";

        static string KindBlurb(PlayerKind k) => k == PlayerKind.Grazer ? "Eats plants. Safety in the herd, danger at the edges."
                                              : k == PlayerKind.Predator ? "Hunts the plant eaters. Feast, then fast."
                                              : "Eats the dead. Follows the scent of carcasses.";

        // the founders' own hues (SimRun.FoundAnimal: plant eaters green, hunters red, scavengers violet)
        static Color KindColour(PlayerKind k) => k == PlayerKind.Grazer ? EvoPalette.Get(31) : k == PlayerKind.Predator ? EvoPalette.Get(12) : EvoPalette.Get(52);

        static string KindIntro(PlayerKind k) => k == PlayerKind.Grazer ? "You are a grazer: eat plants, keep near your herd, watch for hunters"
                                              : k == PlayerKind.Predator ? "You are a predator: hunt the plant eaters (Space bites)"
                                              : "You are a bottom feeder: follow the scent of the dead and eat what the hunters leave";

        // ------------------------------------------------------------ into a body, once the world is populated
        /// <summary>After loading: take over a healthy animal of the chosen kind (or the nearest thing to one if the seed made none).</summary>
        void EnterAsCreature()
        {
            if (!startAsCreature || liveRun == null || Application.isBatchMode) return;
            int id = PickBody(creatureKind, out bool exact);
            if (id < 0) { Notify("No one is alive to take over"); return; }
            rig.followId = id;
            TakeOver();
            if (!possess.Active) return;
            BeginIntro();                                    // a short opening: from space, your line evolves into you
            Notify(exact ? KindIntro(creatureKind) : $"No {KindName(creatureKind).ToLowerInvariant()} lives on this world: you start as the nearest thing to one");
        }

        /// <summary>The best-fed land animal of this kind (its id), or, with none of the kind, the one whose diet is closest.</summary>
        int PickBody(PlayerKind kind, out bool exact)
        {
            ref var k = ref liveRun.k;
            int NG = SimKernel.NG, NS = SimKernel.NS;
            int gDiet = SimTables.G["diet"], gCarrion = SimTables.G_CARRION, gFins = SimTables.G["fins"], gLegs = SimTables.G["legs"];
            int best = -1, near = -1; double bestFed = double.MinValue, nearScore = double.MaxValue;
            for (int i = 0; i < SimKernel.MAXN; i++)
            {
                if (!k.alive[i]) continue;
                int gi = i * NG;
                double diet = k.genes[gi + gDiet], carrion = k.genes[gi + gCarrion];
                if (k.genes[gi + gFins] >= 0.5 && k.genes[gi + gLegs] < 0.5) continue;     // a swimmer: not one of the land kinds
                var its = carrion >= 0.5 ? PlayerKind.BottomFeeder : diet >= 0.5 ? PlayerKind.Predator : PlayerKind.Grazer;
                double cap = k.stats[i * NS + 3];
                double fed = cap > 0 ? k.energy[i] / cap : k.energy[i];
                if (its == kind)
                {
                    if (fed > bestFed) { bestFed = fed; best = i; }
                    continue;
                }
                double score = kind == PlayerKind.Grazer ? diet
                             : kind == PlayerKind.Predator ? System.Math.Abs(0.9 - diet) + carrion
                             : System.Math.Abs(0.85 - diet) + (1.0 - carrion);
                if (score < nearScore) { nearScore = score; near = i; }
            }
            exact = best >= 0;
            int s = best >= 0 ? best : near;
            return s >= 0 ? (int)k.ids[s] : -1;
        }

        // ------------------------------------------------------------ drawing
        void MenuGUI()
        {
            EvoUI.Init();
            float W = Screen.width, H = Screen.height, now = Time.realtimeSinceStartup;
            float u = Mathf.Clamp(H / 1080f, 0.6f, 2.5f);
            MenuStyles(u);
            var ev = Event.current;

            float fade = menuClosingAt < 0f ? 1f : 1f - Mathf.Clamp01((now - menuClosingAt) / MenuFadeSecs);
            float intro = Mathf.Clamp01((now - menuOpenedAt) / 0.8f);
            intro = 1f - (1f - intro) * (1f - intro) * (1f - intro);                                  // ease out
            if (menuClosingAt >= 0f && fade <= 0f && ev.type == EventType.Layout) { CloseMenu(); return; }

            if (ev.type == EventType.KeyDown && (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter)) { BeginFromMenu(); ev.Use(); }

            // the planet follows the seed, a moment after typing stops
            int seedNow = MenuPreviewSeed();
            if (seedNow != menuPlanetSeed && (menuPlanet == null || now - menuSeedEditedAt > 0.25f)) BuildMenuPlanet(seedNow);

            var back = new Color(0.04f, 0.05f, 0.08f, 1f);                                              // the loader's backdrop
            var prev = GUI.color; GUI.color = back; GUI.DrawTexture(new Rect(0, 0, W, H), Texture2D.whiteTexture); GUI.color = prev;
            if (ev.type == EventType.Repaint) DrawStarfield(W, H, u, now, 1f);

            // the ringed planet, right of centre, bobbing gently
            float pr = Mathf.Min(H * 0.25f, W * 0.15f);
            float pcx = W * 0.67f, pcy = H * 0.5f + Mathf.Sin(now * 0.35f) * 5f * u + (1f - intro) * 40f * u;
            if (ev.type == EventType.Repaint)
            {
                GUI.color = new Color(1, 1, 1, fade * intro);
                float re = RingExtent * pr, pe = PlanetExtent * pr;
                if (menuRingBack != null) GUI.DrawTexture(new Rect(pcx - re, pcy - re, 2 * re, 2 * re), menuRingBack);
                if (menuPlanet != null) GUI.DrawTexture(new Rect(pcx - pe, pcy - pe, 2 * pe, 2 * pe), menuPlanet);
                if (menuRingFront != null) GUI.DrawTexture(new Rect(pcx - re, pcy - re, 2 * re, 2 * re), menuRingFront);
                GUI.color = prev;
            }

            // the panel: title, seed, kind, begin
            GUI.color = new Color(1, 1, 1, fade * intro);
            float x = Mathf.Max(48f * u, W * 0.08f) - (1f - intro) * 30f * u, w = Mathf.Min(470f * u, W * 0.42f);
            float y = H * 0.5f - (startAsCreature ? 380f : 250f) * u;
            GUI.Label(new Rect(x - 4 * u, y, W, 96 * u), menuTitle, mTitle);
            y += 96 * u;
            GUI.Label(new Rect(x, y, w, 30 * u), "Every world grows from a seed", mSub);
            y += 62 * u;

            GUI.Label(new Rect(x, y, w, 20 * u), "WORLD SEED", mLabel);
            y += 28 * u;
            float bw = 120f * u, fh = 56f * u;
            var field = new Rect(x, y, w - bw - 12 * u, fh);
            EvoUI.Round(field, new Color(1, 1, 1, 0.07f), 14 * u);
            EvoUI.Round(field, new Color(1, 1, 1, GUI.GetNameOfFocusedControl() == "menuSeed" ? 0.35f : 0.14f), 14 * u, 1.5f);
            var oldCursor = GUI.skin.settings.cursorColor; GUI.skin.settings.cursorColor = EvoUI.Paper;
            GUI.SetNextControlName("menuSeed");
            string typed = GUI.TextField(field, menuSeedText, 24, mField);
            GUI.skin.settings.cursorColor = oldCursor;
            if (typed != menuSeedText) { menuSeedText = typed.Replace("\n", "").Replace("\r", ""); menuSeedEditedAt = now; }
            if (MenuButton(new Rect(x + w - bw, y, bw, fh), "Random", new Color(1, 1, 1, 0.1f), EvoUI.Paper, u))
            {
                menuSeedText = Random.Range(1, 1000000).ToString(); menuSeedEditedAt = now - 1f;
                GUI.FocusControl(null);
            }
            y += fh + 8 * u;
            GUI.Label(new Rect(x, y, w, 20 * u), "The same seed grows the same world. A word works too.", mHint);
            y += 46 * u;

            if (startAsCreature)
            {
                GUI.Label(new Rect(x, y, w, 20 * u), "PLAY AS", mLabel);
                y += 28 * u;
                for (int q = 0; q < 3; q++)
                {
                    var kind = (PlayerKind)q;
                    var r = new Rect(x, y, w, 76 * u);
                    if (KindCard(r, kind, creatureKind == kind, u)) { creatureKind = kind; GUI.FocusControl(null); }
                    y += 76 * u + 10 * u;
                }
                y += 22 * u;
            }
            else
            {
                GUI.Label(new Rect(x, y, w, 40 * u), "Start As Creature is off: you'll watch the world from above.", mHint);
                y += 50 * u;
            }

            if (MenuButton(new Rect(x, y, 240 * u, 62 * u), startAsCreature ? "Begin" : "Watch", EvoUI.Teal, EvoUI.Ink, u, true)) BeginFromMenu();
            GUI.Label(new Rect(x + 260 * u, y, w, 62 * u), "or press Enter", mHint);

#if !UNITY_EDITOR
            if (MenuButton(new Rect(W - 130 * u, 28 * u, 100 * u, 44 * u), "Quit", new Color(1, 1, 1, 0.08f), EvoUI.Paper, u)) Application.Quit();
            if (MenuButton(new Rect(W - 300 * u, 28 * u, 160 * u, 44 * u), EvoDisplay.Fullscreen ? "Windowed" : "Fullscreen", new Color(1, 1, 1, 0.08f), EvoUI.Paper, u)) EvoDisplay.Toggle();
            GUI.Label(new Rect(W - 300 * u, 74 * u, 160 * u, 24 * u), "F11", mHint);
#endif
            GUI.color = prev;
        }

        int MenuPreviewSeed()
        {
            string s = menuSeedText.Trim();
            if (s.Length == 0) return menuPlanetSeed == int.MinValue ? 0 : menuPlanetSeed;      // empty: keep the planet shown
            return SeedFrom(s);
        }

        void MenuStyles(float u)
        {
            if (Mathf.Approximately(u, menuStyleScale) && mTitle != null) return;
            menuStyleScale = u;
            var font = EvoUI.title.font;
            GUIStyle S(int size, FontStyle st, Color c, TextAnchor a = TextAnchor.MiddleLeft) =>
                new GUIStyle(GUI.skin.label) { font = font, fontSize = Mathf.RoundToInt(size * u), fontStyle = st, alignment = a, wordWrap = false,
                                               padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0),
                                               normal = { textColor = c }, hover = { textColor = c } };
            var dim = new Color(EvoUI.Paper.r, EvoUI.Paper.g, EvoUI.Paper.b, 0.62f);
            mTitle = S(84, FontStyle.Bold, EvoUI.Paper);
            mSub = S(22, FontStyle.Normal, dim);
            mLabel = S(14, FontStyle.Bold, new Color(EvoPalette.Get(42).r, EvoPalette.Get(42).g, EvoPalette.Get(42).b, 0.85f));
            mHint = S(15, FontStyle.Normal, new Color(1, 1, 1, 0.42f));
            mHint.wordWrap = true;
            mKindName = S(23, FontStyle.Bold, EvoUI.Paper);
            mKindDesc = S(15, FontStyle.Normal, dim);
            mButton = S(22, FontStyle.Bold, EvoUI.Ink, TextAnchor.MiddleCenter);
            mField = new GUIStyle(GUI.skin.textField)
            {
                font = font, fontSize = Mathf.RoundToInt(28 * u), alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(Mathf.RoundToInt(20 * u), Mathf.RoundToInt(16 * u), 0, 0), border = new RectOffset(0, 0, 0, 0)
            };
            foreach (var st in new[] { mField.normal, mField.hover, mField.focused, mField.active, mField.onNormal, mField.onFocused })
            { st.background = null; st.textColor = EvoUI.Paper; }
        }

        bool MenuButton(Rect r, string text, Color fill, Color ink, float u, bool big = false)
        {
            var mouse = Event.current.mousePosition;
            bool hover = r.Contains(mouse) && menuClosingAt < 0f;
            var c = hover ? Color.Lerp(fill, Color.white, fill.a < 0.5f ? 0.08f : 0.18f) : fill;
            if (hover && fill.a < 0.5f) c.a += 0.08f;
            if (big && Event.current.type == EventType.Repaint)
            {   // a soft glow under the main button
                for (int i = 1; i <= 4; i++)
                {
                    float s = i * 4f * u;
                    EvoUI.Round(new Rect(r.x - s, r.y - s + 3 * u, r.width + 2 * s, r.height + 2 * s), new Color(fill.r, fill.g, fill.b, (hover ? 0.07f : 0.045f)), r.height * 0.5f + s);
                }
            }
            EvoUI.Round(r, c, r.height * 0.5f);
            var st = new GUIStyle(mButton) { fontSize = Mathf.RoundToInt((big ? 24 : 18) * u), normal = { textColor = ink } };
            GUI.Label(r, text, st);
            return GUI.Button(r, GUIContent.none, GUIStyle.none) && menuClosingAt < 0f;
        }

        bool KindCard(Rect r, PlayerKind kind, bool on, float u)
        {
            bool hover = r.Contains(Event.current.mousePosition) && menuClosingAt < 0f;
            var kc = KindColour(kind);
            EvoUI.Round(r, new Color(1, 1, 1, on ? 0.12f : hover ? 0.075f : 0.04f), 16 * u);
            if (on) EvoUI.Round(r, new Color(kc.r, kc.g, kc.b, 0.95f), 16 * u, 2f * u);
            // the kind's colour, as a small planet of its own
            float d = 34 * u;
            var dot = new Rect(r.x + 22 * u, r.center.y - d * 0.5f, d, d);
            if (on) EvoUI.Round(new Rect(dot.x - 6 * u, dot.y - 6 * u, d + 12 * u, d + 12 * u), new Color(kc.r, kc.g, kc.b, 0.22f), d);
            EvoUI.Round(dot, kc, d * 0.5f);
            EvoUI.Round(new Rect(dot.x + d * 0.2f, dot.y + d * 0.16f, d * 0.32f, d * 0.26f), new Color(1, 1, 1, 0.35f), d * 0.2f);
            float tx = dot.xMax + 20 * u;
            GUI.Label(new Rect(tx, r.y + 12 * u, r.width - (tx - r.x), 30 * u), KindName(kind), mKindName);
            GUI.Label(new Rect(tx, r.y + 42 * u, r.width - (tx - r.x) - 10 * u, 22 * u), KindBlurb(kind), mKindDesc);
            return GUI.Button(r, GUIContent.none, GUIStyle.none) && menuClosingAt < 0f;
        }

        // ------------------------------------------------------------ the starfield (the menu and the loader)
        struct MenuStar { public float x, y, depth, size, bright, phase, speed; public Color col; }
        static MenuStar[] menuStars;
        static float shootAt = 3f, shootStart = -10f; static Vector2 shootFrom, shootDir;

        static void DrawStarfield(float W, float H, float u, float now, float alpha)
        {
            if (menuStars == null)
            {
                var rng = new System.Random(20261203);
                menuStars = new MenuStar[520];
                for (int i = 0; i < menuStars.Length; i++)
                {
                    float b = (float)rng.NextDouble();
                    float t = (float)rng.NextDouble();
                    menuStars[i] = new MenuStar
                    {
                        x = (float)rng.NextDouble(), y = (float)rng.NextDouble(), depth = 0.3f + 0.7f * (float)rng.NextDouble(),
                        bright = Mathf.Lerp(0.18f, 1f, b * b * b), size = 0.8f + 1.6f * Mathf.Pow((float)rng.NextDouble(), 4f),
                        phase = (float)rng.NextDouble() * 6.283f, speed = 0.6f + 2.2f * (float)rng.NextDouble(),
                        col = t < 0.2f ? EvoPalette.Get(48) : t > 0.86f ? EvoPalette.Get(62) : EvoPalette.Get(9),
                    };
                }
            }
            LoaderMat();
            GL.PushMatrix();
            loaderMat.SetPass(0);
            GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0);
            GL.Begin(GL.QUADS);
            for (int i = 0; i < menuStars.Length; i++)
            {
                var s = menuStars[i];
                float px = Mathf.Repeat(s.x - now * 0.0025f * s.depth, 1f) * W, py = s.y * H;
                float tw = 0.72f + 0.28f * Mathf.Sin(now * s.speed + s.phase);
                float a = s.bright * tw * alpha, h = s.size * u * 0.5f * (0.6f + 0.4f * s.depth);
                GL.Color(new Color(s.col.r, s.col.g, s.col.b, a));
                Quad(px - h, py - h, px + h, py + h);
                if (s.bright > 0.8f)
                {   // the brightest twinkle with a little cross
                    float l = h * 4.5f * tw, th = Mathf.Max(0.5f, h * 0.3f);
                    GL.Color(new Color(s.col.r, s.col.g, s.col.b, a * 0.35f));
                    Quad(px - l, py - th, px + l, py + th);
                    Quad(px - th, py - l, px + th, py + l);
                }
            }
            GL.End();
            // now and then a shooting star
            if (now >= shootAt && now - shootStart > 1f)
            {
                shootStart = now; shootAt = now + 6f + Random.value * 8f;
                shootFrom = new Vector2(Random.Range(0.15f, 0.95f) * W, Random.Range(0.02f, 0.35f) * H);
                shootDir = new Vector2(-Random.Range(0.6f, 1f), Random.Range(0.25f, 0.5f)).normalized;
            }
            float st = (now - shootStart) / 0.8f;
            if (st >= 0f && st < 1f)
            {
                var head = shootFrom + shootDir * (st * 420f * u);
                float len = 140f * u * Mathf.Sin(st * Mathf.PI), wdt = 1.2f * u;
                var tail = head - shootDir * len;
                var nrm = new Vector2(-shootDir.y, shootDir.x) * wdt;
                float a = Mathf.Sin(st * Mathf.PI) * 0.9f * alpha;
                GL.Begin(GL.QUADS);
                GL.Color(new Color(1, 1, 1, a)); GL.Vertex3(head.x + nrm.x, head.y + nrm.y, 0); GL.Vertex3(head.x - nrm.x, head.y - nrm.y, 0);
                GL.Color(new Color(1, 1, 1, 0)); GL.Vertex3(tail.x, tail.y, 0); GL.Vertex3(tail.x, tail.y, 0);
                GL.End();
            }
            GL.PopMatrix();
        }

        static void Quad(float x0, float y0, float x1, float y1)
        {
            GL.Vertex3(x0, y0, 0); GL.Vertex3(x1, y0, 0); GL.Vertex3(x1, y1, 0); GL.Vertex3(x0, y1, 0);
        }

        // ------------------------------------------------------------ the ringed planet, baked once (the ring) and per seed (the planet)
        // Seen from far off along -z, in planet radii. The ring lies in the planet's equator (as the world's own ring does,
        // BuildRing: 1.75 to 2.6 radii), tilted toward us; the sun is up and to the left, a little in front.
        const float RingIn = 1.6f, RingOut = 2.6f, RingExtent = 2.7f, PlanetExtent = 1.14f;
        static Vector3 RingNormal
        {
            get { float a = 21f * Mathf.Deg2Rad, roll = -15f * Mathf.Deg2Rad; return new Vector3(-Mathf.Cos(a) * Mathf.Sin(roll), Mathf.Cos(a) * Mathf.Cos(roll), Mathf.Sin(a)); }
        }
        static readonly Vector3 MenuSun = new Vector3(-0.62f, 0.42f, 0.66f).normalized;

        /// <summary>The ring's density at radius r (planet radii): bands, a dark gap two thirds out, soft edges (as Evolution/Ring).</summary>
        static float RingDensity(float r)
        {
            float t = (r - RingIn) / (RingOut - RingIn);
            if (t <= 0f || t >= 1f) return 0f;
            float bands = 0.55f + 0.25f * Mathf.Sin(t * 97f) * Mathf.Sin(t * 41f + 1.3f) + 0.2f * Mathf.Sin(t * 13f + 0.4f);
            float gap = 1f - 0.85f * Mathf.Exp(-Mathf.Pow((t - 0.66f) / 0.025f, 2f));
            float edge = Mathf.SmoothStep(0f, 1f, t / 0.06f) * Mathf.SmoothStep(0f, 1f, (1f - t) / 0.1f);
            return Mathf.Clamp01(bands * gap * edge) * 0.85f;
        }

        void BuildMenuRing()
        {
            if (menuRingBack != null) return;
            const int N = 1024, SS = 2;
            var n = RingNormal; var L = MenuSun;
            Color inner = EvoPalette.Get(63), outer = EvoPalette.Get(52);
            var back = new Color32[N * N]; var front = new Color32[N * N];
            for (int py = 0; py < N; py++)
                for (int px = 0; px < N; px++)
                {
                    float fr = 0, fg = 0, fb = 0, fa = 0, br = 0, bg = 0, bb = 0, ba = 0;
                    for (int sy = 0; sy < SS; sy++)
                        for (int sx = 0; sx < SS; sx++)
                        {
                            float x = ((px + (sx + 0.5f) / SS) / N * 2f - 1f) * RingExtent, y = ((py + (sy + 0.5f) / SS) / N * 2f - 1f) * RingExtent;
                            float z = -(x * n.x + y * n.y) / n.z;
                            var P = new Vector3(x, y, z);
                            float r = P.magnitude, dens = RingDensity(r);
                            if (dens <= 0f) continue;
                            var c = Color.Lerp(inner, outer, (r - RingIn) / (RingOut - RingIn));
                            float lit = 0.45f + 0.55f * Mathf.Clamp01(Vector3.Dot(P / r, L) * 0.5f + 0.5f);
                            float along = Vector3.Dot(P, L), off = (P - along * L).magnitude;      // the planet's shadow across it
                            if (along < 0f) lit *= Mathf.Lerp(0.18f, 1f, Mathf.SmoothStep(0f, 1f, (off - 0.96f) / 0.08f));
                            c *= lit * 1.15f;
                            if (z > 0f) { fr += c.r * dens; fg += c.g * dens; fb += c.b * dens; fa += dens; }
                            else { br += c.r * dens; bg += c.g * dens; bb += c.b * dens; ba += dens; }
                        }
                    int i = py * N + px; float k = 1f / (SS * SS);
                    front[i] = fa > 0 ? new Color(fr / fa, fg / fa, fb / fa, fa * k) : new Color(0, 0, 0, 0);
                    back[i] = ba > 0 ? new Color(br / ba, bg / ba, bb / ba, ba * k) : new Color(0, 0, 0, 0);
                }
            menuRingBack = MenuTex(N, back, "Menu ring (back)");
            menuRingFront = MenuTex(N, front, "Menu ring (front)");
        }

        static Texture2D MenuTex(int n, Color32[] px, string name)
        {
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
            t.SetPixels32(px); t.Apply(false, true);
            return t;
        }

        /// <summary>A world for this seed, as seen from space: seas, land and ice, clouds, an atmosphere, the ring's shadow on it.
        /// A picture only (the real ground is the sim's), but each seed gets its own.</summary>
        void BuildMenuPlanet(int seed)
        {
            menuPlanetSeed = seed;
            const int N = 512;
            var n = RingNormal; var L = MenuSun;
            var e1 = Vector3.Cross(n, Vector3.forward).normalized; var e2 = Vector3.Cross(e1, n);
            var rng = new System.Random(seed);
            var off = new Vector3((float)rng.NextDouble() * 100f, (float)rng.NextDouble() * 100f, (float)rng.NextDouble() * 100f);
            var cloudOff = new Vector3((float)rng.NextDouble() * 100f, (float)rng.NextDouble() * 100f, (float)rng.NextDouble() * 100f);
            float landShare = 0.47f + 0.08f * (float)rng.NextDouble();                // how much is sea
            float iceLat = 0.74f + 0.12f * (float)rng.NextDouble();
            Color deep = EvoPalette.Get(39), shallow = EvoPalette.Get(40), coast = EvoPalette.Get(41), low = EvoPalette.Get(30),
                  high = EvoPalette.Get(36), dry = EvoPalette.Get(26), ice = EvoPalette.Get(8), air = EvoPalette.Get(48), night = EvoPalette.Get(44),
                  dusk = EvoPalette.Get(62);
            var px = new Color32[N * N];
            float pix = 2f * PlanetExtent / N;
            for (int py = 0; py < N; py++)
                for (int pxx = 0; pxx < N; pxx++)
                {
                    float x = ((pxx + 0.5f) / N * 2f - 1f) * PlanetExtent, y = ((py + 0.5f) / N * 2f - 1f) * PlanetExtent;
                    float d = Mathf.Sqrt(x * x + y * y);
                    // the glow of the air round the limb, brighter on the sunny side
                    var flat = d > 1e-4f ? new Vector2(x / d, y / d) : Vector2.zero;
                    float sunSide = Mathf.Clamp01(Vector2.Dot(flat, new Vector2(L.x, L.y)) * 0.8f + 0.45f);
                    float halo = d > 1f ? Mathf.Exp(-(d - 1f) * 38f) * 0.6f * sunSide : 0f;
                    float cover = Mathf.Clamp01((1f - d) / pix + 0.5f);
                    Color c = new Color(air.r, air.g, air.b, halo);
                    if (cover > 0f)
                    {
                        float dz = Mathf.Sqrt(Mathf.Max(0f, 1f - d * d));
                        var N3 = new Vector3(x, y, dz).normalized;
                        var q = new Vector3(Vector3.Dot(N3, e1), Vector3.Dot(N3, n), Vector3.Dot(N3, e2));
                        float lat = Mathf.Abs(q.y);
                        float h = Fbm(q * 2.1f + off, seed, 5);
                        float landT = (h - landShare) / 0.03f;
                        Color sea = Color.Lerp(deep, shallow, Mathf.Clamp01(1f + (h - landShare) / 0.09f));
                        sea = Color.Lerp(sea, coast, Mathf.Clamp01(1f + (h - landShare) / 0.025f) * 0.6f);
                        float hill = Mathf.Clamp01((h - landShare - 0.04f) / 0.14f);
                        Color land = Color.Lerp(low, high, hill);
                        land = Color.Lerp(land, dry, Mathf.Clamp01(1f - lat / 0.3f) * 0.55f * Mathf.Clamp01(Fbm(q * 4f + off * 0.5f, seed + 7, 3) * 2f - 0.6f));
                        Color surf = Color.Lerp(sea, land, Mathf.Clamp01(landT * 0.5f + 0.5f));
                        float icy = Mathf.Clamp01((lat + (h - 0.5f) * 0.25f - iceLat) / 0.04f);
                        surf = Color.Lerp(surf, ice, icy);
                        // clouds: soft streaks along the latitudes
                        var cq = new Vector3(q.x * 1.6f, q.y * 4.5f, q.z * 1.6f) + cloudOff;
                        float cl = Mathf.Clamp01((Fbm(cq, seed + 31, 4) - 0.52f) / 0.16f) * 0.85f;
                        surf = Color.Lerp(surf, Color.white, cl);
                        // light: soft wrap, a warm terminator, a dim blue night side, the ring's shadow
                        float ndl = Vector3.Dot(N3, L);
                        float lit = Mathf.Clamp01(ndl * 0.9f + 0.1f);
                        float ln = Vector3.Dot(L, n);
                        if (Mathf.Abs(ln) > 1e-3f)
                        {
                            float t = -Vector3.Dot(N3, n) / ln;
                            if (t > 0f) lit *= 1f - 0.6f * RingDensity((N3 + t * L).magnitude);
                        }
                        Color col = surf * (0.12f + 0.98f * lit);
                        col = Color.Lerp(col, night * 0.6f + surf * 0.1f, Mathf.Clamp01(-ndl * 2.5f) * 0.6f);
                        col += dusk * (Mathf.Exp(-ndl * ndl * 40f) * 0.18f);
                        float rim = Mathf.Pow(1f - dz, 2.5f);
                        col = Color.Lerp(col, air, rim * 0.7f * Mathf.Clamp01(ndl + 0.35f));
                        col.a = 1f;
                        c = Color.Lerp(c, col, cover);
                        c.a = Mathf.Max(halo, cover);
                    }
                    px[py * N + pxx] = c;
                }
            DestroyTex(ref menuPlanet);
            menuPlanet = MenuTex(N, px, "Menu planet");
        }

        // value noise in 3D (seeded), summed in octaves: 0..1
        static float Fbm(Vector3 p, int seed, int oct)
        {
            float sum = 0f, amp = 0.5f, norm = 0f;
            for (int o = 0; o < oct; o++) { sum += amp * VNoise(p, seed + o * 101); norm += amp; amp *= 0.5f; p *= 2.03f; }
            return sum / norm;
        }

        static float VNoise(Vector3 p, int seed)
        {
            int x0 = Mathf.FloorToInt(p.x), y0 = Mathf.FloorToInt(p.y), z0 = Mathf.FloorToInt(p.z);
            float fx = p.x - x0, fy = p.y - y0, fz = p.z - z0;
            fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy); fz = fz * fz * (3f - 2f * fz);
            float L(int dx, int dy, int dz) => Hash3(x0 + dx, y0 + dy, z0 + dz, seed);
            float a = Mathf.Lerp(L(0, 0, 0), L(1, 0, 0), fx), b = Mathf.Lerp(L(0, 1, 0), L(1, 1, 0), fx);
            float c = Mathf.Lerp(L(0, 0, 1), L(1, 0, 1), fx), d = Mathf.Lerp(L(0, 1, 1), L(1, 1, 1), fx);
            return Mathf.Lerp(Mathf.Lerp(a, b, fy), Mathf.Lerp(c, d, fy), fz);
        }

        static float Hash3(int x, int y, int z, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + z * 1274126177 + seed * 144665);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xffffff) / 16777215f;
            }
        }
    }
}
