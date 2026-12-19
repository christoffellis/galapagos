using EvolutionReplay.Pond.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace EvolutionReplay.Pond
{
    /// <summary>The body studio (K), the pond's take on the land den: the pool stops and turns to paper (EvoPaper) except
    /// a patch of real water round you, and the camera swings round to look at you side on. You change the body on the
    /// body itself (PondDirector.StudioHands: drag to shape, free; the wheel for how much of a part, DNA). A small card
    /// on the left keeps the score: DNA, each trait's level (with + / − as a fallback), and what the body costs to run.
    /// Sells give back half (all of what you bought this visit). Each change remakes you at once, in place, with a pop.
    /// K or Esc goes back to the pool. Every level is a real body part with its real upkeep (PondSim.Live). Not while
    /// you're being bitten (PondGame.CanUpgrade): the studio is no hiding place.</summary>
    public sealed partial class PondDirector
    {
        public Shader paperShader;
        EvoPaper paper;
        bool studio;
        float studioT, studioOutT = -1f, studioYaw;
        string studioToast; float studioToastT = -10f;
        const float WaveFar = 60f, WaveIn = 0.5f, WaveOut = 0.6f;

        void InitStudio()
        {
            if (paperShader == null) paperShader = Shader.Find("Hidden/Evolution/Paper");
            if (paper == null && paperShader != null) paper = new EvoPaper(paperShader, cam);
        }

        public void OpenStudio()
        {
            var g = Game;
            if (g == null || !g.Alive) return;
            if (!g.CanUpgrade)
            {
                studioToast = g.player.dry > 0 ? "Not on the sand: get back in the water first" : "Not now: you're being bitten";
                studioToastT = Time.unscaledTime;
                return;
            }
            g.BeginVisit();
            studio = true; studioT = 0f; studioOutT = -1f;
            creatures.HoldPop();
            studioPitch = 12f; studioZoom = 1f; grabA = -1; orbiting = false; hoverA = -1; shapeUndo.Clear(); anchorsKey = int.MinValue;
            studioYaw = g.player.yaw * Mathf.Rad2Deg + 115f;       // from the side and a little ahead: you see your face
            if (paper != null) { paper.enabled = true; paper.wave = 0f; }
        }

        public void CloseStudio()
        {
            if (!studio) return;
            studio = false; studioOutT = 0f;
            grabA = -1; orbiting = false; hoverA = -1;
            if (creatures != null) { creatures.restPlayer = false; creatures.ReleasePop(); }
            var g = Game;
            if (g != null && g.Alive) aimYaw = g.player.yaw * Mathf.Rad2Deg;   // back behind you
        }

        /// <summary>Each frame: the paper wipe in and out, centred on you.</summary>
        void StudioFrame(float dt)
        {
            if (paper == null) return;
            if (studio) studioT += dt;
            else if (studioOutT >= 0f) { studioOutT += dt; if (studioOutT >= WaveOut) { studioOutT = -1f; paper.enabled = false; return; } }
            else { paper.enabled = false; creatures.hideR = 0f; return; }
            var g = Game;
            float len = g != null && g.Alive ? g.player.len * PondBody.Scale : 0.3f;
            paper.enabled = true;
            paper.up = Vector3.up;
            paper.centre = lastPlayerPos - Vector3.up * len * 0.6f;
            paper.keep = Mathf.Max(0.35f, len * 1.1f);
            paper.keepHeight = len * 1.4f;
            creatures.hideAt = lastPlayerPos; creatures.hideR = studio ? Mathf.Max(0.6f, len * 2.5f) : 0f;
            paper.wave = studio ? WaveFar * Mathf.Pow(Mathf.Clamp01(studioT / WaveIn), 2f)
                                : WaveFar * Mathf.Pow(1f - Mathf.Clamp01(studioOutT / WaveOut), 2f);
        }

        /// <summary>The studio's camera: side on and close, turned by dragging the water (or the right button, A / D).</summary>
        void StudioCamera(float dt)
        {
            var g = Game;
            if (g == null || !g.Alive) { CloseStudio(); return; }
            StudioHands(dt);
            const float S = PondBody.Scale;
            lastPlayerPos = creatures.DrawnPos(g.player, frac);
            float d = Mathf.Max(0.45f, g.player.len * S * 2.6f) * studioZoom;
            MarkRocksAtPlayer(lastPlayerPos);
            var w = sim.world;
            float ceiling = (w.water - 0.012f) * S;
            rig.Chase(lastPlayerPos, studioYaw, studioPitch, d, dt, p => (w.FloorY(p.x / S, p.z / S) + 0.012f) * S, ceiling, InRockAt);
            Shader.SetGlobalVector(PondFocusId, new Vector4(lastPlayerPos.x, lastPlayerPos.y, lastPlayerPos.z, Mathf.Max(0.12f, d * 0.4f)));
        }

        // ------------------------------------------------------------------ the card

        void StudioGui()
        {
            var g = Game;
            if (g == null || !g.Alive) return;
            StudioOverlay();
            var c = g.player; var cfg = sim.cfg;
            var traits = PondGame.Traits;
            float rowH = 30f;
            var r = Panel(new Rect(16, 16, 330, 118 + traits.Length * rowH + 96 + 26));
            float x = r.x + 18, y = r.y + 12, w = r.width - 36;
            GUI.Label(new Rect(x, y, w, 30), "Your body", EvoUI.title);
            var rs = new GUIStyle(EvoUI.title) { alignment = TextAnchor.MiddleRight };
            GUI.Label(new Rect(x, y, w, 30), $"{Mathf.FloorToInt(g.dna)} DNA", rs);
            y += 34;
            GUI.Label(new Rect(x, y, w, 52), "Drag the bones to shape your body (free). Wheel on a part to grow it (DNA), on the body for size.", EvoUI.small);
            y += 56;
            rowHoverTrait = -1;
            for (int t = 0; t < traits.Length; t++)
            {
                var tr = traits[t];
                int lv = g.level[t];
                if (t == PondGame.LegsT)
                {   // the way out: player-only traits, unlocked by surviving tides
                    GUI.Label(new Rect(x, y + 2, w, 20), $"Escape · for the walk to the sea · {g.Tides} tides survived", EvoUI.small);
                    y += 26;
                }
                bool locked = g.Locked(t);
                if (locked)
                {
                    GUI.Label(new Rect(x, y, 80, 22), tr.name, EvoUI.small);
                    GUI.Label(new Rect(x + 80, y + 2, w - 80, 20), LockText(g, t), EvoUI.small);
                    y += rowH;
                    continue;
                }
                var row = new Rect(x - 8, y - 3, w + 16, rowH - 2);
                if (row.Contains(Event.current.mousePosition)) { EvoUI.Round(row, EvoUI.Hover, 8f); rowHoverTrait = t; }
                GUI.Label(new Rect(x, y, 80, 22), tr.name, EvoUI.bold);
                float px = x + 80;
                for (int i = 0; i <= tr.max; i++)
                {
                    if (i == 0 && !tr.slider) continue;
                    bool on = tr.slider ? i == lv : i <= lv;
                    EvoUI.Dot(new Rect(px, y + 6, 10, 10), on ? EvoUI.Teal : EvoUI.Wash);
                    px += 14;
                }
                // + / − (small: the body is where you do this)
                int down = g.RefundDown(t), up = g.PriceUp(t);
                var br = new Rect(x + w - 62, y, 28, 22);
                if (down != PondGame.Cannot && EvoUI.Button(br, "−", EvoUI.Wash, EvoUI.centreSmall) && g.dna + down >= 0) g.Lower(t);
                br.x += 32;
                if (up != PondGame.Cannot && EvoUI.Button(br, "+", g.dna >= up ? EvoUI.Teal : EvoUI.Hairline, g.dna >= up ? EvoUI.centreSmallLight : EvoUI.centreSmall) && g.dna >= up) g.Raise(t);
                y += rowH;
            }
            if (rowHoverTrait >= 0)
            {   // the row's price and what it does, under the list
                var tr = traits[rowHoverTrait];
                GUI.Label(new Rect(x, y, w, 20), tr.upkeep.Length > 0 ? $"{tr.does} · upkeep: {tr.upkeep}" : tr.does, EvoUI.small);
            }
            y += 22;
            EvoUI.Round(new Rect(x, y, w, 1), EvoUI.Hairline, 0f);
            y += 8;
            float upkeep = BodyUpkeep(c.gen, c.m75, cfg) * 60f / cfg.dt;     // energy a minute
            string runs = upkeep > 1e-5f ? Clock(c.maxE / upkeep * 60f) : "-";
            GUI.Label(new Rect(x, y, w, 20), $"Burns {upkeep:0.0} energy a minute · a full tank lasts {runs}", EvoUI.small); y += 18;
            float vmax = (cfg.vBase + cfg.vTail * c.gen[PondGenome.Tail]) * Mathf.Sqrt(c.len / 0.05f) / (1 + cfg.armorDrag * c.gen[PondGenome.Armor]);
            string burst = c.gen[PondGenome.Fins] >= 0.05f ? $" · burst {vmax * (1 + cfg.dashBoost * c.gen[PondGenome.Fins]) * 100:0}" : " · no burst";
            GUI.Label(new Rect(x, y, w, 20), $"Speed {vmax * 100:0.0} cm/s{burst} · sees {sim.SightRange(c) * 100:0} cm", EvoUI.small); y += 18;
            GUI.Label(new Rect(x, y, w, 20), $"Armor stops {cfg.armorBlock * c.gen[PondGenome.Armor] * 100:0}% · Ctrl+Z undo · K back", EvoUI.small);
        }

        /// <summary>Energy a tick the body burns at rest (PondSim.Live's basal + part upkeep).</summary>
        static float BodyUpkeep(PondGenome g, float m75, PondConfig cfg)
        {
            float parts = g[PondGenome.Tail] + g[PondGenome.Fins] + g[PondGenome.Eyes] + g[PondGenome.Spikes] + g[PondGenome.Armor];
            return cfg.basal * m75 + cfg.partCost * m75 * parts;
        }
    }
}
