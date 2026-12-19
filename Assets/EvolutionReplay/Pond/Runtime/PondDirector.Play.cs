using System.Collections.Generic;
using EvolutionReplay.Pond.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace EvolutionReplay.Pond
{
    /// <summary>The survival game (PondGame) in the scene: you are a tadpole in the pool.
    /// Steering, two ways (the pause menu switches; mouse sensitivity and invert Y there too):
    ///   mouse aim (default): the mouse turns the camera and you swim where it looks. The usual slightly-down view
    ///     swims level (a deadzone); look well up or down to climb or dive.
    ///   keys: A / D turn, the mouse looks round freely, and the camera drifts back behind you while you swim.
    /// Both: W swim · S stop · Space / Ctrl up / down · hold the left button: bite whatever is at your mouth (a leaf,
    /// meat, an egg, or a smaller creature if your jaw can tear flesh) · wheel: camera closer / further · Tab: your body's
    /// numbers · Esc: pause (frees the cursor).
    /// The sim runs at 1x. Dying leaves your banked DNA; a new tadpole hatches in the deep water after a few seconds.</summary>
    public sealed partial class PondDirector
    {
        bool survival, paused, showSelf;
        float aimYaw, aimPitch = ViewLevel, chaseZoom = 1f;
        const float ViewLevel = 15f, LevelDeadzone = 12f;      // the camera pitch that swims level, and the band round it
        Vector3 lastPlayerPos;
        readonly List<(float amount, float t)> dnaPops = new List<(float, float)>();
        float dnaPopAcc, dnaPopT;
        float lastMouseMove;
        readonly List<(int trait, float t)> unlockToasts = new List<(int, float)>();

        // settings (kept between sessions)
        static float MouseSens { get => PlayerPrefs.GetFloat("PondMouseSens", 0.09f); set => PlayerPrefs.SetFloat("PondMouseSens", value); }
        static bool InvertY { get => PlayerPrefs.GetInt("PondInvertY", 0) == 1; set => PlayerPrefs.SetInt("PondInvertY", value ? 1 : 0); }
        static bool KeySteer { get => PlayerPrefs.GetInt("PondKeySteer", 0) == 1; set => PlayerPrefs.SetInt("PondKeySteer", value ? 1 : 0); }

        PondGame Game => sim?.game;

        /// <summary>Point the chase camera (batch shots; in play the mouse does this).</summary>
        public void SetAim(float yawDeg, float pitchDeg) { aimYaw = yawDeg; aimPitch = pitchDeg; }

        void StartGame()
        {
            sim.game = new PondGame(sim);
            sim.game.Earned += d => { dnaPopAcc += d; };
            sim.game.Unlocked += t => unlockToasts.Add((t, Time.unscaledTime));
            unlockToasts.Clear();
            aimYaw = sim.game.player.yaw * Mathf.Rad2Deg; aimPitch = ViewLevel; chaseZoom = 1f;
            paused = false; showSelf = false; speedIndex = OneX; studio = false;
            dnaPops.Clear(); dnaPopAcc = 0;
            rig?.ResetChase();                                    // (StartPool makes a fresh rig after this anyway)
        }

        void PlayKeys(Keyboard kb)
        {
            if (kb == null) return;
            if (studio)
            {   // the studio: K or Esc goes back to the pool
                if (kb.kKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame) CloseStudio();
                return;
            }
            if (kb.escapeKey.wasPressedThisFrame) paused = !paused;
            if (kb.tabKey.wasPressedThisFrame) showSelf = !showSelf;
            if (kb.kKey.wasPressedThisFrame && !paused) OpenStudio();
            if ((kb.leftShiftKey.wasPressedThisFrame || kb.rightShiftKey.wasPressedThisFrame) && !paused && Game != null) Game.input.dash = true;
        }

        bool CursorFree => paused || studio || !interactive || !Application.isFocused || (Game != null && Game.won);

        void PlayInput(float dt)
        {
            var g = Game;
            speedIndex = paused || studio ? 0 : diagramOn ? playSpeed : OneX;
            if (!interactive) return;                              // batch shots steer the player themselves
            Cursor.lockState = CursorFree ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = CursorFree;
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (paused || studio || g == null) { if (g != null) { g.input.thrust = 0; g.input.bite = false; g.input.dash = false; } return; }
            if (mouse != null && !CursorFree)
            {
                var d = mouse.delta.ReadValue();
                float sens = MouseSens;
                if (d.sqrMagnitude > 0.5f) lastMouseMove = Time.unscaledTime;
                aimYaw += d.x * sens;
                aimPitch = Mathf.Clamp(aimPitch - d.y * sens * (InvertY ? -1f : 1f), -50f, 80f);
                float wheel = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(wheel) > 0.01f) chaseZoom = Mathf.Clamp(chaseZoom * Mathf.Pow(0.9f, Mathf.Sign(wheel)), 0.5f, 3f);
            }
            bool swim = kb != null && (kb.wKey.isPressed || kb.upArrowKey.isPressed);
            bool stop = kb != null && (kb.sKey.isPressed || kb.downArrowKey.isPressed);
            bool up = kb != null && kb.spaceKey.isPressed, down = kb != null && (kb.leftCtrlKey.isPressed || kb.cKey.isPressed);
            var c = g.Alive ? g.player : null;
            float yaw, pitch;
            if (KeySteer)
            {
                // A / D turn the creature; level unless Space / Ctrl; the camera drifts back behind it while it swims
                float turn = (kb != null && (kb.dKey.isPressed || kb.rightArrowKey.isPressed) ? 1f : 0f) - (kb != null && (kb.aKey.isPressed || kb.leftArrowKey.isPressed) ? 1f : 0f);
                yaw = c != null ? c.yaw + turn * 0.9f : aimYaw * Mathf.Deg2Rad;
                pitch = 0f;
                if (c != null && swim && Time.unscaledTime - lastMouseMove > 0.8f)
                    aimYaw = Mathf.LerpAngle(aimYaw, c.yaw * Mathf.Rad2Deg, 1f - Mathf.Exp(-dt * 2.5f));
            }
            else
            {
                // the camera's heading; its pitch past the deadzone round the usual view climbs or dives
                yaw = aimYaw * Mathf.Deg2Rad;
                float off = aimPitch - ViewLevel;
                float p = Mathf.Sign(off) * Mathf.Max(0f, Mathf.Abs(off) - LevelDeadzone) * 1.4f;
                pitch = -Mathf.Clamp(p, -60f, 60f) * Mathf.Deg2Rad;     // the camera looks down at positive pitch; the sim swims up at positive
            }
            if (up) pitch = 0.9f;
            if (down) pitch = -0.9f;
            g.input.yaw = Mathf.Repeat(yaw + Mathf.PI, 2 * Mathf.PI) - Mathf.PI;
            g.input.pitch = pitch;
            g.input.thrust = swim ? 1f : stop ? 0f : 0.12f;      // a slow drift when idle: tadpoles never quite hang still
            g.input.bite = mouse != null && !CursorFree && mouse.leftButton.isPressed;
            // the floating "+DNA": gather what came in over a moment into one pop
            dnaPopT += dt;
            if (dnaPopAcc > 0 && dnaPopT > 0.4f) { dnaPops.Add((dnaPopAcc, Time.unscaledTime)); dnaPopAcc = 0; dnaPopT = 0; }
        }

        void PlayCamera(float dt)
        {
            var g = Game;
            const float S = PondBody.Scale;
            float len = 0.03f;
            if (g != null && g.Alive) { lastPlayerPos = creatures.DrawnPos(g.player, frac); len = g.player.len; }
            else if (!paused) aimYaw += dt * 8f;                  // dead: drift slowly round where you were
            float d = Mathf.Max(0.7f, len * S * 3.2f) * chaseZoom;   // close enough that you fill a fair bit of the frame
            MarkRocksAtPlayer(lastPlayerPos);
            var w = sim.world;
            bool under = lastPlayerPos.y / S < w.water - 0.01f;
            float ceiling = under ? (w.water - 0.012f) * S : float.PositiveInfinity;   // under water the surface caps the camera
            rig.Chase(lastPlayerPos, aimYaw, aimPitch, d, dt, p => (w.FloorY(p.x / S, p.z / S) + 0.012f) * S, ceiling, InRockAt);
            // stems and leaves between the lens and you thin out (EvoVertexLit's EvoPondFade)
            Shader.SetGlobalVector(PondFocusId, new Vector4(lastPlayerPos.x, lastPlayerPos.y, lastPlayerPos.z, Mathf.Max(0.12f, d * 0.3f)));
        }
        static readonly int PondFocusId = Shader.PropertyToID("_EvoPondFocus");
        static void ClearFocus() => Shader.SetGlobalVector(PondFocusId, Vector4.zero);

        /// <summary>Is this point (render units) inside a boulder as drawn? (The models stand a little wider and taller
        /// than the sim's rock domes.) Boulders the player is up against don't count: the sand still does.</summary>
        bool InRockAt(Vector3 p)
        {
            const float S = PondBody.Scale;
            float x = p.x / S, y = p.y / S, z = p.z / S;
            var rocks = sim.world.rocks;
            for (int i = 0; i < rocks.Length; i++)
            {
                // a boulder you're up against still blocks the lens, by its true shape (the drawn one's skirt is
                // where you are): else the camera ends up over its far side, looking at stone
                if (i < rockAtPlayer.Length && rockAtPlayer[i] ? InRock(rocks[i], x, y, z, 0.85f, 0.9f) : InRock(rocks[i], x, y, z)) return true;
            }
            return false;
        }
        bool InRock(in PondWorld.Rock rk, float x, float y, float z, float rK = 1.2f, float hK = 1.05f)
        {
            float dx = x - rk.x, dz = z - rk.z;
            return dx * dx + dz * dz < rK * rK * rk.r * rk.r && y < sim.world.SandY(rk.x, rk.z) + rk.h * hK + (hK > 1f ? 0.01f : 0f);
        }
        bool[] rockAtPlayer = new bool[0];
        void MarkRocksAtPlayer(Vector3 p)
        {
            const float S = PondBody.Scale;
            var rocks = sim.world.rocks;
            if (rockAtPlayer.Length != rocks.Length) rockAtPlayer = new bool[rocks.Length];
            for (int i = 0; i < rocks.Length; i++) rockAtPlayer[i] = InRock(rocks[i], p.x / S, p.y / S + 0.01f, p.z / S);
        }

        // ------------------------------------------------------------------ the game's screens

        static int CheapestUpgrade(PondGame g)
        {
            int best = int.MaxValue;
            for (int t = 0; t < PondGame.Traits.Length; t++) { int p = g.PriceUp(t); if (p != PondGame.Cannot && !PondGame.Traits[t].slider) best = Mathf.Min(best, p); }
            return best;
        }

        static string Clock(float seconds) { int s = Mathf.Max(0, Mathf.RoundToInt(seconds)); return $"{s / 60}:{s % 60:00}"; }

        void PlayGui()
        {
            var g = Game;
            if (g == null) return;
            if (studio) { StudioGui(); return; }
            if (g.won) { WinScreen(); return; }
            var cfg = sim.cfg;
            var c = g.Alive ? g.player : null;

            // you: DNA and the body's stores
            var r = Panel(new Rect(16, 16, 300, 252));
            float x = r.x + 18, y = r.y + 12, w = r.width - 36;
            GUI.Label(new Rect(x, y, w, 30), $"DNA  {Mathf.FloorToInt(g.dna)}", EvoUI.title);
            if (c != null && CheapestUpgrade(g) <= g.dna)
            {   // something is affordable: say so (pulsing)
                var old = GUI.color; GUI.color = new Color(1, 1, 1, 0.65f + 0.35f * Mathf.Sin(Time.unscaledTime * 4f));
                EvoUI.Tag(new Rect(x + 108, y + 6, 96, 20), "K: upgrade", EvoUI.Teal, true);
                GUI.color = old;
            }
            var rs = new GUIStyle(EvoUI.small) { alignment = TextAnchor.MiddleRight, wordWrap = false };
            GUI.Label(new Rect(x, y + 6, w, 20), $"life {g.lives} · {g.kills} kills", rs);
            // the pops float up off the DNA line and fade
            for (int i = dnaPops.Count - 1; i >= 0; i--)
            {
                float age = Time.unscaledTime - dnaPops[i].t;
                if (age > 1.4f) { dnaPops.RemoveAt(i); continue; }
                var col = EvoUI.Sun; col.a = 1f - age / 1.4f;
                var old = GUI.color; GUI.color = col;
                GUI.Label(new Rect(x + 150, y + 4 - age * 26f, 120, 22), $"+{dnaPops[i].amount:0.#}", EvoUI.bold);
                GUI.color = old;
            }
            y += 36;
            if (c != null)
            {
                Meter(ref y, x, w, "energy", c.energy / Mathf.Max(1e-4f, c.maxE), EvoUI.Sun);
                Meter(ref y, x, w, "health", c.health / Mathf.Max(1e-4f, c.maxH), EvoUI.Leaf);
                Meter(ref y, x, w, "retinol", c.RetFill(cfg), EvoPalette.Get(21));
                Meter(ref y, x, w, "calcium", c.CaFill(cfg), EvoPalette.Get(57));
                Meter(ref y, x, w, "creatine", c.CrFill(cfg), EvoUI.Coral);
                y += 6;
                string jaw = c.gen.MeatGain >= cfg.attackMinMeat ? "can bite small creatures" : "grazes";
                GUI.Label(new Rect(x, y, w, 18), $"{c.len * 100:0.0} cm ({c.grown * 100:0}% grown) · {jaw}", EvoUI.small); y += 18;
                GUI.Label(new Rect(x, y, w, 18), $"sees {c.sight * 100:0} cm · swims {c.speed * 100:0.0} cm/s", EvoUI.small); y += 18;
                string burst = c.gen[PondGenome.Fins] < 0.05f ? "no burst yet (buy fins)" : c.dashT > 0 ? "bursting!" : c.dashCd > 0 ? $"burst in {c.dashCd * cfg.dt:0.0} s" : "burst ready (Shift)";
                GUI.Label(new Rect(x, y, w, 18), burst, EvoUI.small);
            }

            TideCard();
            LandMeters(c);
            SeaMarker(c);
            UnlockToasts();

            // warnings, centre top
            if (c != null)
            {
                string warn = null; Color wc = EvoUI.Coral;
                if (c.dry > 0) warn = g.breath <= 0 ? "Out of breath! Get to the water, or the sea, now" : g.moisture <= 0 ? "Drying out! Get to the water, or the sea, now"
                                    : g.Legs < 0.05f ? "On the sand: you can only flop. Legs (K) let you walk. The sea is past the bank's crest" : "On the sand: walk up over the bank's crest to the sea (W)";
                else if (c.energy < 0.15f * c.maxE) warn = "Starving: eat something (hold the left button at a leaf or meat)";
                else if (c.health < 0.35f * c.maxH) warn = "Badly hurt: get away and eat to heal";
                else if (c.hurt > 0.6f) { warn = "You're being bitten!"; }
                if (warn == null && Time.unscaledTime - studioToastT < 2.5f) { warn = studioToast; wc = EvoUI.Sun; }
                if (warn != null) Banner(warn, wc);
            }
            else
            {
                string why = g.lastDeath == DeathCause.Killed ? "You were eaten" : g.lastDeath == DeathCause.Starved ? "You starved"
                           : g.lastDeath == DeathCause.Stranded ? "You dried out on the sand" : "You died";
                float left = (g.respawnAt - sim.tick) * cfg.dt;
                var dr = new Rect((Screen.width - 460) * 0.5f, Screen.height * 0.32f, 460, 96);
                EvoUI.Card(dr);
                GUI.Label(new Rect(dr.x, dr.y + 14, dr.width, 32), why, new GUIStyle(EvoUI.title) { alignment = TextAnchor.MiddleCenter });
                GUI.Label(new Rect(dr.x, dr.y + 54, dr.width, 22), $"A new tadpole hatches in {Mathf.CeilToInt(Mathf.Max(0, left))} s · your {Mathf.FloorToInt(g.dna)} DNA is kept", EvoUI.centreSmall);
            }

            // aim mark and controls
            if (!paused && c != null)
            {
                var old = GUI.color; GUI.color = new Color(1, 1, 1, 0.55f);
                EvoUI.Dot(new Rect(Screen.width * 0.5f - 3, Screen.height * 0.5f - 3, 6, 6), EvoUI.Paper);
                GUI.color = old;
            }
            var hint = new Rect(0, Screen.height - 30, Screen.width, 22);
            GUI.Label(hint, (KeySteer ? "A / D turn · mouse look" : "Mouse aim") + " · W swim · S stop · Space / Ctrl up / down · hold left button bite · Shift burst · K upgrade · wheel zoom · Tab stats · Esc pause", EvoUI.centreSmallLight);

            if (showSelf && c != null) { selectedId = c.id; selected = c; Inspector(); if (selectedId < 0) showSelf = false; }
            if (paused) PauseMenu();
        }

        void TideCard()
        {
            var cfg = sim.cfg; var w = sim.world;
            var r = Panel(new Rect(Screen.width - 16 - 250, 16, 250, 118));
            float x = r.x + 16, y = r.y + 12, cw = r.width - 32;
            float day = (float)sim.tick / cfg.dayTicks, ph = day - Mathf.Floor(day);
            string when = ph < 0.05f ? "dawn" : ph < 0.45f ? "day" : ph < 0.55f ? "dusk" : "night";
            if (!cfg.TideOn) { GUI.Label(new Rect(x, y, cw, 22), $"No tide · {when}", EvoUI.heading); return; }
            bool rising = w.TideRising(sim.tick);
            float tp = w.TidePhase(sim.tick);
            float toNext = (rising ? 1f - tp : 0.5f - tp) * cfg.tidePeriod * cfg.dt;
            GUI.Label(new Rect(x, y, cw, 22), rising ? "Tide rising" : "Tide falling", EvoUI.heading);
            var rs = new GUIStyle(EvoUI.small) { alignment = TextAnchor.MiddleRight, wordWrap = false };
            GUI.Label(new Rect(x, y + 2, cw, 20), when, rs);
            y += 26;
            float lvl = Mathf.InverseLerp(cfg.depth * cfg.tideLow, cfg.depth, w.water);
            EvoUI.Bar(new Rect(x, y + 4, cw, 10), lvl, EvoUI.Teal);
            y += 20;
            GUI.Label(new Rect(x, y, cw, 18), (rising ? "high water in " : "low water in ") + Clock(toNext), EvoUI.small);
            y += 20;
            var g = Game;
            if (g != null) GUI.Label(new Rect(x, y, cw, 18), $"{g.Tides} tide{(g.Tides == 1 ? "" : "s")} survived · sea creatures: {sim.arrived}", EvoUI.small);
        }

        /// <summary>On the sand: how long your breath and your skin's moisture last, as two big bars over the hint line.</summary>
        void LandMeters(Creature c)
        {
            var g = Game;
            if (g == null || c == null || (c.dry == 0 && g.breath >= 0.999f && g.moisture >= 0.999f)) return;
            var cfg = sim.cfg;
            float w = 420, h = 74;
            var r = Panel(new Rect((Screen.width - w) * 0.5f, Screen.height - 46 - h, w, h));
            float x = r.x + 16, y = r.y + 10, bw = r.width - 32;
            float airS = g.breath * cfg.airTime * (1f + cfg.lungTime * g.Lungs);
            float rate = (0.4f + 0.6f * sim.sun) * (sim.WetSand(c.pos.x, c.pos.z) ? cfg.wetSand : 1f);
            float wetS = g.moisture * cfg.dryTime * (1f + cfg.skinTime * g.Skin) / Mathf.Max(0.05f, rate);
            string wetNote = sim.WetSand(c.pos.x, c.pos.z) ? " (wet sand)" : sim.sun < 0.2f ? " (night)" : "";
            GUI.Label(new Rect(x, y, bw, 18), c.dry > 0 ? $"Breath · {airS:0} s" : "Breath · refilling", EvoUI.small);
            EvoUI.Bar(new Rect(x + 130, y + 4, bw - 130, 10), g.breath, g.breath < 0.3f ? EvoUI.Coral : EvoUI.Teal);
            y += 24;
            GUI.Label(new Rect(x, y, bw, 18), c.dry > 0 ? $"Moisture · {wetS:0} s{wetNote}" : "Moisture · soaking", EvoUI.small);
            EvoUI.Bar(new Rect(x + 130, y + 4, bw - 130, 10), g.moisture, g.moisture < 0.3f ? EvoUI.Coral : EvoUI.Sun);
        }

        /// <summary>Once the way out matters (an escape trait unlocked, or you're on the sand): a mark where the bank's
        /// crest meets the sea, straight across from you (at the screen's edge if it's out of view).</summary>
        void SeaMarker(Creature c)
        {
            var g = Game; var cfg = sim.cfg;
            if (g == null || c == null || cfg.bankWidth <= 0 || (g.Tides < 2 && c.dry == 0)) return;
            const float S = PondBody.Scale;
            var crest = new Vector3(cfg.width - 0.02f, sim.world.FloorY(cfg.width - 0.02f, c.pos.z) + 0.03f, c.pos.z) * S;
            var sp = cam.WorldToScreenPoint(crest);
            var p = new Vector2(sp.x, Screen.height - sp.y);
            bool behind = sp.z < 0;
            if (behind) p = new Vector2(Screen.width - p.x, Screen.height - p.y);
            bool off = behind || p.x < 40 || p.x > Screen.width - 40 || p.y < 40 || p.y > Screen.height - 40;
            p.x = Mathf.Clamp(p.x, 60, Screen.width - 60); p.y = Mathf.Clamp(p.y, 60, Screen.height - 90);
            float dist = (cfg.width - c.pos.x) * 100f;
            var r = new Rect(p.x - 60, p.y - 12, 120, 24);
            EvoUI.Tag(r, off ? $"the sea · {dist:0} cm ›" : $"the sea · {dist:0} cm", EvoUI.Teal, true);
        }

        void UnlockToasts()
        {
            for (int i = unlockToasts.Count - 1; i >= 0; i--)
            {
                float age = Time.unscaledTime - unlockToasts[i].t;
                if (age > 6f) { unlockToasts.RemoveAt(i); continue; }
                var tr = PondGame.Traits[unlockToasts[i].trait];
                float a = Mathf.Clamp01(age * 4f) * Mathf.Clamp01((6f - age) * 2f);
                var r = new Rect((Screen.width - 420) * 0.5f, 70 + i * 44, 420, 38);
                EvoUI.Toast(r, $"{tr.name} unlocked! {tr.does}. Press K", a);
            }
        }

        /// <summary>You made it over the bank: the run's numbers, and what next.</summary>
        void WinScreen()
        {
            var g = Game; var cfg = sim.cfg;
            float w = 460, h = 300;
            var r = Panel(new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.4f, w, h));
            float x = r.x + 26, y = r.y + 22, cw = w - 52;
            GUI.Label(new Rect(x, y, cw, 34), "You reached the sea!", EvoUI.title); y += 42;
            float mins = (g.wonTick - g.started) * cfg.dt;
            GUI.Label(new Rect(x, y, cw, 22), $"Time {Clock(mins)} · {g.Tides} tides survived", EvoUI.body); y += 26;
            GUI.Label(new Rect(x, y, cw, 22), $"{Mathf.FloorToInt(g.dnaEarned)} DNA earned · {g.kills} kills · {g.deaths} deaths", EvoUI.body); y += 26;
            GUI.Label(new Rect(x, y, cw, 22), $"Legs {g.level[PondGame.LegsT]} · skin {g.level[PondGame.SkinT]} · lungs {g.level[PondGame.LungsT]}", EvoUI.small); y += 36;
            if (EvoUI.Button(new Rect(x, y, cw, 38), "Play again", EvoUI.Teal, EvoUI.centreLight)) StartPool(true);
            y += 46;
            if (EvoUI.Button(new Rect(x, y, cw, 38), "Watch the pool go on without you", EvoUI.Wash, EvoUI.centre))
            {
                survival = false; Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
                speedIndex = OneX;
            }
        }

        static void Banner(string text, Color c)
        {
            var st = new GUIStyle(EvoUI.bold) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            float w = Mathf.Min(620, Screen.width - 40);
            var r = new Rect((Screen.width - w) * 0.5f, 18, w, 40);
            EvoUI.Card(r);
            var old = GUI.color; GUI.color = c;
            GUI.Label(r, text, st);
            GUI.color = old;
        }

        void PauseMenu()
        {
            var r = Panel(new Rect((Screen.width - 380) * 0.5f, (Screen.height - 360) * 0.5f, 380, 360));
            float x = r.x + 24, y = r.y + 20, w = r.width - 48;
            GUI.Label(new Rect(x, y, w, 30), "Paused", EvoUI.title); y += 36;
            GUI.Label(new Rect(x, y, w, 36), "Eat to earn DNA, press K to spend it on your body. Get across the sand bank to the sea to escape.", EvoUI.small); y += 42;
            // steering
            GUI.Label(new Rect(x, y, w, 18), "Steering", EvoUI.bold); y += 22;
            float cw1 = EvoUI.ChipWidth("Mouse aim", 22), cw2 = EvoUI.ChipWidth("A / D turn", 22);
            if (EvoUI.Chip(new Rect(x, y, cw1, 24), "Mouse aim", !KeySteer)) KeySteer = false;
            if (EvoUI.Chip(new Rect(x + cw1 + 8, y, cw2, 24), "A / D turn", KeySteer)) KeySteer = true;
            float cw3 = EvoUI.ChipWidth("Invert Y", 22);
            if (EvoUI.Chip(new Rect(x + w - cw3, y, cw3, 24), "Invert Y", InvertY)) InvertY = !InvertY;
            y += 34;
            // sensitivity (the founder screen's slider, drawn in a group so its rows start at 0)
            GUI.BeginGroup(new Rect(x, y, w, 44));
            float yy = 0;
            MouseSens = Slider(ref yy, w, "Mouse sensitivity", MouseSens, 0.02f, 0.3f, v => $"{v / 0.09f:0.0}x");
            GUI.EndGroup();
            y += 52;
            if (EvoUI.Button(new Rect(x, y, w, 38), "Resume", EvoUI.Teal, EvoUI.centreLight)) paused = false;
            y += 48;
            if (EvoUI.Button(new Rect(x, y, w, 38), "Quit to the start screen", EvoUI.Wash, EvoUI.centre))
            {
                paused = false; survival = false;
                Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
                StopPool();
            }
        }
    }
}
