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
        public string menuTitle = "Galapagos";

        bool menuOpen;
        float menuOpenedAt, menuClosingAt = -1f;
        const float MenuFadeSecs = 0.45f;
        string menuSeedText = "";
        int menuPlanetSeed = int.MinValue;
        float menuSeedEditedAt;
        Texture2D menuRingBack, menuRingFront;
        float menuStyleScale = -1f;
        GUIStyle mTitle, mTitleShadow, mSub, mLabel, mField, mHint, mHintC, mPlaceholder, mVersion, mWorld, mKindName, mKindDesc, mButton;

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
            if (menuClosingAt >= 0f || OnlineOpen) return;
            string s = menuSeedText.Trim();
            liveSeed = SeedFrom(s);
            if (s.Length == 0) menuSeedText = liveSeed.ToString();              // empty: a random world, shown as it fades
            menuClosingAt = Time.realtimeSinceStartup;
            Debug.Log($"[EvolutionReplay] menu: seed {liveSeed}, {(startAsCreature ? KindName(creatureKind) : "watching")}{(startSpecies != null ? $", species \"{startSpecies.name}\"" : "")}");
        }

        void CloseMenu()
        {
            menuOpen = false;
            // the loader takes over from this frame (Start begins the steps on the next): no gap with nothing to draw
            loading = true; loadStart = phaseStart = Time.realtimeSinceStartup; loadPhase = null; loadLog.Clear();
            menuBake = null;                                          // a bake still running is dropped
            DestroyTex(ref menuPlanet); DestroyTex(ref menuPlanetNext); DestroyTex(ref menuStormNoise); DestroyTex(ref menuRingBack); DestroyTex(ref menuRingFront);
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

        static string KindBlurb(PlayerKind k) => k == PlayerKind.Grazer ? "Eats plants. Safe in the herd, hunted at its edges."
                                              : k == PlayerKind.Predator ? "Hunts the plant eaters. Feast, then fast."
                                              : "Eats the dead. Follows the hunters, and the smell.";


        static string KindIntro(PlayerKind k) => k == PlayerKind.Grazer ? "You are a grazer: eat plants, keep near your herd, watch for hunters"
                                              : k == PlayerKind.Predator ? "You are a predator: hunt the plant eaters (Space bites)"
                                              : "You are a bottom feeder: follow the scent of the dead and eat what the hunters leave";

        // ------------------------------------------------------------ into a body, once the world is populated
        /// <summary>After loading: take over a healthy animal of the chosen kind (or the nearest thing to one if the seed made none).</summary>
        void EnterAsCreature()
        {
            if (!startAsCreature || liveRun == null || Application.isBatchMode) return;
            bool mineStart = PickStartBody(out int id);
            bool exact = true;
            if (!mineStart) id = PickBody(creatureKind, out exact);
            if (id < 0) { Notify("No one is alive to take over"); return; }
            rig.followId = id;
            TakeOver();
            if (!possess.Active) return;
            BeginIntro();                                    // a short opening: from space, your line evolves into you
            if (mineStart)
            {
                string how = KindIntro(creatureKind); how = how.Substring(how.IndexOf(':') + 2);
                Notify($"You are one of the {startSpecies.name}. {char.ToUpperInvariant(how[0])}{how.Substring(1)}");
            }
            else if (startSpecies != null) Notify($"No {startSpecies.name} survived the start: you're the nearest thing to one");
            else Notify(exact ? KindIntro(creatureKind) : $"No {KindName(creatureKind).ToLowerInvariant()} lives on this world: you start as the nearest thing to one");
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
        string menuPlanetName = "";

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

            if (!OnlineOpen && ev.type == EventType.KeyDown && (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter)) { BeginFromMenu(); ev.Use(); }
            if (!OnlineOpen && menuCustom && ev.type == EventType.KeyDown && ev.keyCode == KeyCode.Escape) { SetCustom(false); ev.Use(); }
            float cust = CustomT;                                              // 0 the menu, 1 the planet dashboard

            // the planet follows the seed, a moment after typing stops (baked off the main thread)
            float pr = Mathf.Min(H * 0.25f, W * 0.15f);
            if (menuBake != null && menuBake.IsCompleted && ev.type == EventType.Layout) FinishPlanetBake();
            int seedNow = MenuPreviewSeed();
            if (menuBake == null && seedNow != menuPlanetSeed && (menuPlanet == null || now - menuSeedEditedAt > 0.25f))
            {
                if (menuPlanet != null) BeginStorm();                  // cloud it over now, while the new picture bakes
                StartPlanetBake(seedNow, pr);
            }

            menuAlpha = fade * intro;
            var tint = MenuTint;
            var back = new Color(0.04f, 0.05f, 0.08f, 1f);                                              // the loader's backdrop
            var prev = GUI.color; GUI.color = back; GUI.DrawTexture(new Rect(0, 0, W, H), Texture2D.whiteTexture); GUI.color = prev;
            if (ev.type == EventType.Repaint) DrawStarfield(W, H, u, now, 1f);

            float x = Mathf.Max(48f * u, W * 0.08f) - (1f - intro) * 30f * u, w = Mathf.Min(470f * u, W * 0.42f);
            float y = H * 0.5f - 300f * u;
            float fh = 56f * u;
            float fieldY = y + 100f * u + 30f * u + 52f * u + 28f * u;
            var field = new Rect(x, fieldY, w - fh - 12f * u, fh);
            var dieR = new Rect(x + w - fh, fieldY, fh, fh);

            // the ringed planet, right of centre, bobbing gently; customising, it slides to the left of the screen
            float pcx = Mathf.Lerp(W * 0.67f, W * 0.25f, cust), pcy = H * 0.5f - 30f * u * cust + Mathf.Sin(now * 0.35f) * 5f * u + (1f - intro) * 40f * u;
            float shown = pr * Mathf.Lerp(1f, 0.9f, cust);                     // drawn a little smaller beside the dashboard
            GlobeHud(pcx, pcy, shown, Color.Lerp(tint, HoloCyan, 0.6f), u, cust);
            if (ev.type == EventType.Repaint)
            {
                float re = RingExtent * shown, pe = PlanetExtent * shown;
                GUI.color = new Color(1, 1, 1, menuAlpha);
                if (menuRingBack != null) GUI.DrawTexture(new Rect(pcx - re, pcy - re, 2 * re, 2 * re), menuRingBack);
                if (menuPlanet != null)
                {
                    GUI.color = new Color(1, 1, 1, menuAlpha * Mathf.SmoothStep(0f, 1f, (now - menuPlanetShownAt) / 0.5f));
                    GUI.DrawTexture(new Rect(pcx - pe, pcy - pe, 2 * pe, 2 * pe), menuPlanet);
                    GUI.color = new Color(1, 1, 1, menuAlpha);
                }
                DrawStorm(new Rect(pcx - pe, pcy - pe, 2 * pe, 2 * pe));
                if (menuRingFront != null) GUI.DrawTexture(new Rect(pcx - re, pcy - re, 2 * re, 2 * re), menuRingFront);
                GUI.color = prev;
            }

            // the world's name under it, arriving with the new planet
            float nameA = !Storming ? 1f : !menuSwapped ? 1f - Mathf.SmoothStep(0f, 1f, StormT / 0.3f) : Mathf.SmoothStep(0f, 1f, (StormT - 0.55f) / 0.35f);
            GUI.color = new Color(1, 1, 1, menuAlpha * nameA);
            float ny = pcy + shown * 1.34f;
            GUI.Label(new Rect(pcx - 300f * u, ny, 600f * u, 40f * u), menuPlanetName, mWorld);
            GUI.Label(new Rect(pcx - 300f * u, ny + 40f * u, 600f * u, 22f * u), $"seed {menuPlanetSeed}", mHintC);

            // under it, the one way into the planet's settings (and what they are now)
            float baseAlpha = menuAlpha, still = Mathf.Sin(now * 0.35f) * 5f * u;
            menuAlpha = baseAlpha * Mathf.Clamp01(1f - cust * 2.5f);
            GUI.color = new Color(1, 1, 1, menuAlpha);
            if (menuAlpha > 0.004f)
            {
                var cb = new Rect(pcx - 140f * u, ny + 82f * u - still, 280f * u, 54f * u);
                GUI.enabled = !menuCustom;
                if (GlassIconButton(cb, MenuIcons.Planet, "Customise planet", tint, u, false, 20)) SetCustom(true);
                GUI.enabled = true;
                GUI.Label(new Rect(pcx - 300f * u, cb.yMax + 12f * u, 600f * u, 22f * u), WorldSummary(), mHintC);
            }

            // the planet dashboard, sliding in from the right
            if (cust > 0.001f)
            {
                menuAlpha = baseAlpha * Mathf.Clamp01(cust * 1.4f - 0.2f);
                GUI.color = new Color(1, 1, 1, menuAlpha);
                float dw = Mathf.Min(640f * u, W * 0.48f), dh = Mathf.Min(DashHeight(u), H - 40f * u);
                var dr = new Rect(W - dw - Mathf.Max(48f * u, W * 0.05f) + (1f - cust) * 120f * u, (H - dh) * 0.5f, dw, dh);
                PlanetDash(dr, tint, u, menuCustom && cust > 0.6f && !OnlineOpen);
            }

            // the panel: title, seed, kind, hatch (sliding out to the left while customising)
            menuAlpha = baseAlpha * (1f - cust);
            GUI.color = new Color(1, 1, 1, menuAlpha);
            bool leftOn = cust < 0.999f;
            if (!leftOn) goto TopRight;
            GUI.enabled = !menuCustom;
            x -= cust * 160f * u; field.x -= cust * 160f * u; dieR.x -= cust * 160f * u;
            var tr = new Rect(x - 4 * u, y, W, 100 * u);
            GUI.Label(new Rect(tr.x, tr.y + 6f * u, tr.width, tr.height), menuTitle.ToUpperInvariant(), mTitleShadow);
            GUI.Label(tr, menuTitle.ToUpperInvariant(), mTitle);
            y += 100 * u;
            GUI.Label(new Rect(x, y, w, 30 * u), "Grow a world. Carry a bloodline through it.", mSub);
            y += 30 * u + 52 * u;

            GUI.Label(new Rect(x, y, w, 20 * u), "SEED", mLabel);
            y = fieldY;
            bool focused = GUI.GetNameOfFocusedControl() == "menuSeed";
            if (focused) Glass(field, 14 * u, tint, 0.8f, u);           // the glow round it while typing
            string typed = EvoUI.TextInput("menuSeed", field, menuSeedText, 24, "any word or number", style: mField, radius: 14 * u, alpha: menuAlpha);
            if (typed != menuSeedText) { menuSeedText = typed.Replace("\n", "").Replace("\r", ""); menuSeedEditedAt = now; }
            if (DieButton(dieR, tint, u))
            {
                menuSeedText = Random.Range(1, 1000000).ToString(); menuSeedEditedAt = now - 1f;
                GUI.FocusControl(null);
            }
            y += fh + 10 * u;
            GUI.Label(new Rect(x, y, w, 20 * u), "The same seed always grows the same world.", mHint);
            y += 46 * u;

            // what you start as: the classic kinds, a founding species, one of your animals or a marketplace creature
            GUI.Label(new Rect(x, y, w, 20 * u), startAsCreature ? "HATCH AS" : "STARTING SPECIES", mLabel);
            y += 28 * u;
            MenuSpeciesCard(new Rect(x, y, w, 84 * u), tint, u);
            y += 84 * u + 10 * u;
            GUI.Label(new Rect(x, y, w, 20 * u), startAsCreature ? "Pick from the founders, your saved animals or the marketplace." : "You'll watch this world from above.", mHint);
            y += 46 * u;

            if (GlassIconButton(new Rect(x, y, 240 * u, 62 * u), MenuIcons.Egg, startAsCreature ? "Hatch" : "Watch", EvoUI.Teal, u, true, 26)) BeginFromMenu();
            if (GlassButton(new Rect(x + 256 * u, y, w - 256 * u, 62 * u), "Play together", tint, u)) Online.OpenTogether();
            if (GlassButton(new Rect(x, y + 74 * u, w, 46 * u), "Your saved worlds", tint, u)) OpenWorlds();
            GUI.enabled = true;

        TopRight:
            menuAlpha = baseAlpha;
            GUI.color = new Color(1, 1, 1, menuAlpha);
#if !UNITY_EDITOR
            if (GlassIconButton(new Rect(W - 76 * u, 28 * u, 48 * u, 48 * u), MenuIcons.Power, "", tint, u)) Application.Quit();
            if (GlassIconButton(new Rect(W - 140 * u, 28 * u, 48 * u, 48 * u), EvoDisplay.Fullscreen ? MenuIcons.Shrink : MenuIcons.Expand, "", tint, u)) EvoDisplay.Toggle();
            GUI.Label(new Rect(W - 140 * u, 80 * u, 48 * u, 20 * u), "F11", mHintC);
#endif
            MenuAccountChip(W, tint, u);
            if (!string.IsNullOrEmpty(Application.version))
                GUI.Label(new Rect(W - 330 * u, H - 44 * u, 300 * u, 20 * u), "v" + Application.version, mVersion);
            GUI.color = prev;
            MenuOnlineDraw();                      // the account and library dialogs, over everything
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
            mTitle = S(92, FontStyle.Bold, EvoUI.Paper);
            mTitleShadow = S(92, FontStyle.Bold, Color.Lerp(EvoUI.Teal, EvoUI.Ink, 0.55f));      // the cover's teal drop shadow
            mSub = S(22, FontStyle.Normal, dim);
            mLabel = S(14, FontStyle.Bold, new Color(EvoPalette.Get(42).r, EvoPalette.Get(42).g, EvoPalette.Get(42).b, 0.85f));
            mHint = S(15, FontStyle.Normal, new Color(1, 1, 1, 0.42f));
            mHint.wordWrap = true;
            mHintC = S(15, FontStyle.Normal, new Color(1, 1, 1, 0.42f), TextAnchor.MiddleCenter);
            mVersion = S(13, FontStyle.Normal, new Color(1, 1, 1, 0.28f), TextAnchor.MiddleRight);
            mPlaceholder = S(22, FontStyle.Normal, new Color(EvoUI.Ink.r, EvoUI.Ink.g, EvoUI.Ink.b, 0.38f));
            mWorld = S(30, FontStyle.Bold, EvoUI.Paper, TextAnchor.MiddleCenter);
            mKindName = S(23, FontStyle.Bold, EvoUI.Paper);
            mKindDesc = S(15, FontStyle.Normal, dim);
            mButton = S(22, FontStyle.Bold, EvoUI.Ink, TextAnchor.MiddleCenter);
            mField = EvoUI.FieldStyle(Mathf.RoundToInt(28 * u), false, font, Mathf.RoundToInt(20 * u));   // a light field, ink text (EvoUI.TextInput draws the box)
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
            GL.LoadPixelMatrix(0, W, H, 0);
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
            // about screen size (the planet's radius as MenuGUI sizes it), rows in parallel
            BakeMenuRing(Mathf.Min(Screen.height * 0.25f, Screen.width * 0.15f), out menuRingBack, out menuRingFront);
        }

        static void BakeMenuRing(float pr, out Texture2D ringBack, out Texture2D ringFront)
        {
            int N = Mathf.Clamp(Mathf.CeilToInt(2f * RingExtent * pr / 64f) * 64, 1024, 3072);
            const int SS = 2;
            var n = RingNormal; var L = MenuSun;
            Color inner = EvoPalette.Get(63), outer = EvoPalette.Get(52);
            var back = new Color32[N * N]; var front = new Color32[N * N];
            System.Threading.Tasks.Parallel.For(0, N, py =>
            {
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
            });
            ringBack = MenuTex(N, back, "Menu ring (back)");
            ringFront = MenuTex(N, front, "Menu ring (front)");
        }

        static Texture2D MenuTex(int n, Color32[] px, string name)
        {
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
            t.SetPixels32(px); t.Apply(false, true);
            return t;
        }

        // The planet picture is baked off the main thread (rows in parallel) at about the size it shows on screen, so a
        // reroll never stalls the menu: the storm covers the globe until the new picture is in.
        sealed class PlanetBake { public int seed, n; public string typed; public Color32[] px; public Color avg; }
        System.Threading.Tasks.Task<PlanetBake> menuBake;
        int menuBakeSeed;

        struct PlanetColours { public Color deep, shallow, coast, low, high, dry, ice, air, night, dusk; }

        void StartPlanetBake(int seed, float pr)
        {
            int n = PlanetBakeSize(pr);
            var pal = MenuPlanetColours();
            string typed = menuSeedText;
            menuBakeSeed = seed;
            menuBake = System.Threading.Tasks.Task.Run(() =>
            {
                var b = new PlanetBake { seed = seed, n = n, typed = typed };
                b.px = BakePlanet(seed, n, pal, out b.avg);
                return b;
            });
        }

        static int PlanetBakeSize(float pr) => Mathf.Clamp(Mathf.CeilToInt(2f * PlanetExtent * pr * 1.25f / 64f) * 64, 512, 2048);

        static PlanetColours MenuPlanetColours() => new PlanetColours
        {
            deep = EvoPalette.Get(39), shallow = EvoPalette.Get(40), coast = EvoPalette.Get(41), low = EvoPalette.Get(30),
            high = EvoPalette.Get(36), dry = EvoPalette.Get(26), ice = EvoPalette.Get(8), air = EvoPalette.Get(48),
            night = EvoPalette.Get(44), dusk = EvoPalette.Get(62)
        };

        /// <summary>The bake is done: to the screen (or to the storm, to swap in under cover).</summary>
        void FinishPlanetBake()
        {
            var task = menuBake; menuBake = null;
            if (task.IsFaulted) { Debug.LogException(task.Exception); menuPlanetSeed = menuBakeSeed; return; }      // don't retry it every frame
            var b = task.Result;
            menuPlanetSeed = b.seed;
            PlanetReady(MenuTex(b.n, b.px, "Menu planet"), TintFrom(b.avg), WorldName(b.typed, b.seed));
        }

        /// <summary>A world for this seed, as seen from space: warped continents, seas with a sun glint, land and ice,
        /// clouds, an atmosphere, the ring's shadow on it. A picture only (the real ground is the sim's), but each seed
        /// gets its own. Pure maths: safe off the main thread.</summary>
        static Color32[] BakePlanet(int seed, int N, PlanetColours P, out Color avg)
        {
            var n = RingNormal; var L = MenuSun;
            var e1 = Vector3.Cross(n, Vector3.forward).normalized; var e2 = Vector3.Cross(e1, n);
            var rng = new System.Random(seed);
            var off = new Vector3((float)rng.NextDouble() * 100f, (float)rng.NextDouble() * 100f, (float)rng.NextDouble() * 100f);
            var cloudOff = new Vector3((float)rng.NextDouble() * 100f, (float)rng.NextDouble() * 100f, (float)rng.NextDouble() * 100f);
            float landShare = 0.47f + 0.08f * (float)rng.NextDouble();                // how much is sea
            float iceLat = 0.74f + 0.12f * (float)rng.NextDouble();
            var px = new Color32[N * N];
            var rowSum = new Color[N]; var rowCnt = new int[N];
            float pix = 2f * PlanetExtent / N;
            var W1 = new Vector3(13.1f, 0f, 0f); var W2 = new Vector3(0f, 27.3f, 0f); var W3 = new Vector3(0f, 0f, 41.7f);
            System.Threading.Tasks.Parallel.For(0, N, py =>
            {
                Color sum = Color.clear; int cnt = 0;
                for (int pxx = 0; pxx < N; pxx++)
                {
                    float x = ((pxx + 0.5f) / N * 2f - 1f) * PlanetExtent, y = ((py + 0.5f) / N * 2f - 1f) * PlanetExtent;
                    float d = Mathf.Sqrt(x * x + y * y);
                    // the glow of the air round the limb, brighter on the sunny side
                    var flat = d > 1e-4f ? new Vector2(x / d, y / d) : Vector2.zero;
                    float sunSide = Mathf.Clamp01(Vector2.Dot(flat, new Vector2(L.x, L.y)) * 0.8f + 0.45f);
                    float halo = d > 1f ? Mathf.Exp(-(d - 1f) * 38f) * 0.6f * sunSide : 0f;
                    float cover = Mathf.Clamp01((1f - d) / pix + 0.5f);
                    Color c = new Color(P.air.r, P.air.g, P.air.b, halo);
                    if (cover > 0f)
                    {
                        float dz = Mathf.Sqrt(Mathf.Max(0f, 1f - d * d));
                        var N3 = new Vector3(x, y, dz).normalized;
                        var q = new Vector3(Vector3.Dot(N3, e1), Vector3.Dot(N3, n), Vector3.Dot(N3, e2));
                        float lat = Mathf.Abs(q.y);
                        // continents: the noise read through a warp of itself, so coasts curl and break into islands
                        var bp = q * 2.1f + off;
                        var warp = new Vector3(Fbm(bp * 0.7f + W1, seed + 3, 3), Fbm(bp * 0.7f + W2, seed + 5, 3), Fbm(bp * 0.7f + W3, seed + 9, 3)) - new Vector3(0.5f, 0.5f, 0.5f);
                        float h = Fbm(bp + warp * 1.6f, seed, 8);
                        float landT = (h - landShare) / 0.012f;
                        float depth = Mathf.Clamp01(-(h - landShare) / 0.12f);
                        Color sea = Color.Lerp(P.shallow, P.deep, Mathf.SmoothStep(0f, 1f, depth));
                        sea = Color.Lerp(sea, P.coast, Mathf.Clamp01(1f - depth / 0.18f) * 0.65f);
                        float hill = Mathf.Clamp01((h - landShare - 0.02f) / 0.16f);
                        float wet = Fbm(q * 5f + off * 0.5f, seed + 7, 5);
                        Color land = Color.Lerp(P.low, P.high, Mathf.SmoothStep(0f, 1f, hill));
                        land = Color.Lerp(land, P.dry, Mathf.Clamp01(1.1f - lat / 0.35f) * 0.6f * Mathf.Clamp01(wet * 2.4f - 0.85f));
                        land *= 0.9f + 0.22f * Fbm(q * 22f + off, seed + 13, 3);              // fine relief, so land isn't flat paint
                        float isLand = Mathf.Clamp01(landT * 0.5f + 0.5f);
                        Color surf = Color.Lerp(sea, land, isLand);
                        float icy = Mathf.Clamp01((lat + (h - 0.5f) * 0.3f + (wet - 0.5f) * 0.08f - iceLat) / 0.03f);
                        surf = Color.Lerp(surf, P.ice, icy);
                        const float cl = 0f;                                  // the clouds are their own drifting layer (MenuStorm)
                        if (cover >= 1f) { sum += surf; cnt++; }
                        // light: soft wrap, a warm terminator, a dim blue night side, the ring's shadow, the sun on open sea
                        float ndl = Vector3.Dot(N3, L);
                        float lit = Mathf.Clamp01(ndl * 0.9f + 0.1f);
                        float ln = Vector3.Dot(L, n);
                        if (Mathf.Abs(ln) > 1e-3f)
                        {
                            float t = -Vector3.Dot(N3, n) / ln;
                            if (t > 0f) lit *= 1f - 0.6f * RingDensity((N3 + t * L).magnitude);
                        }
                        Color col = surf * (0.12f + 0.98f * lit);
                        var R = 2f * ndl * N3 - L;
                        float glint = Mathf.Pow(Mathf.Max(0f, R.z), 48f) * 0.4f * (1f - isLand) * (1f - icy) * (1f - cl) * lit;
                        col += new Color(1f, 0.95f, 0.85f) * glint;
                        col = Color.Lerp(col, P.night * 0.6f + surf * 0.1f, Mathf.Clamp01(-ndl * 2.5f) * 0.6f);
                        col += P.dusk * (Mathf.Exp(-ndl * ndl * 40f) * 0.18f);
                        float rim = Mathf.Pow(1f - dz, 2.5f);
                        col = Color.Lerp(col, P.air, rim * 0.7f * Mathf.Clamp01(ndl + 0.35f));
                        col.a = 1f;
                        c = Color.Lerp(c, col, cover);
                        c.a = Mathf.Max(halo, cover);
                    }
                    px[py * N + pxx] = c;
                }
                rowSum[py] = sum; rowCnt[py] = cnt;
            });
            Color all = Color.clear; int count = 0;
            for (int i = 0; i < N; i++) { all += rowSum[i]; count += rowCnt[i]; }
            avg = count > 0 ? all / count : P.coast;
            return px;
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
