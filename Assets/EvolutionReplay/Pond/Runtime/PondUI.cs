using System.Collections.Generic;
using EvolutionReplay.Pond.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace EvolutionReplay.Pond
{
    /// <summary>The pool's screens, in the EvoUI look: the founder sliders before a run; then the HUD (speed, time of
    /// day, population per species over time, how many are short of each nutrient) and the inspector for the creature
    /// being followed (genes, energy and nutrient stores, what its parts still do, and its brain firing live).</summary>
    public sealed partial class PondDirector
    {
        readonly List<Rect> panels = new List<Rect>();
        bool showBrain = true;
        Vector2 founderScroll;

        bool OverUi(Mouse mouse)
        {
            if (!started) return true;
            if (mouse == null) return false;
            var p = mouse.position.ReadValue();
            p.y = Screen.height - p.y;
            foreach (var r in panels) if (r.Contains(p)) return true;
            return GUIUtility.hotControl != 0;
        }

        void OnGUI()
        {
            EvoUI.Init();
            if (Event.current.type == EventType.Layout) panels.Clear();
            if (!started) { FounderScreen(); return; }
            if (diagramOn) return;                                   // (the diagram draws its own legend)
            if (survival) { PlayGui(); return; }
            Hud();
            Graph();
            if (selectedId >= 0) Inspector();
        }

        Rect Panel(Rect r) { panels.Add(r); EvoUI.Card(r); return r; }

        // ------------------------------------------------------------------ founder screen

        void FounderScreen()
        {
            float w = 480, h = Mathf.Min(Screen.height - 40, 720);
            var r = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
            Panel(r);
            float x = r.x + 24, y = r.y + 20, cw = w - 48;
            GUI.Label(new Rect(x, y, cw, 30), "Tide pool", EvoUI.title); y += 32;
            GUI.Label(new Rect(x, y, cw, 34), "Founders swim to plants and eat. Pick who starts the pool; evolution does the rest.", EvoUI.small); y += 40;

            var view = new Rect(x, y, cw, r.yMax - y - 70);
            float rows = 17 * 40 + 3 * 28;
            founderScroll = GUI.BeginScrollView(view, founderScroll, new Rect(0, 0, cw - 16, rows));
            float yy = 0, sw = cw - 20;
            Head(ref yy, sw, "The pool");
            cfg.width = Slider(ref yy, sw, "Pool size", cfg.width, 3f, 12f, v => $"{v:0.#} x {v:0.#} m");
            cfg.plantDensity = Slider(ref yy, sw, "Plants", cfg.plantDensity, 1f, 9f, v => $"{v * cfg.Area:0} ({v:0.#} per m²)");
            cfg.seepDensity = Slider(ref yy, sw, "Chalk seeps (calcium)", cfg.seepDensity, 0.05f, 1f, v => $"{Mathf.Max(1, Mathf.RoundToInt(v * cfg.Area))}");
            string[] kinds = { "Ribbon kelp", "Fan fern", "Sea lettuce", "Whorl stalk" };
            for (int k = 0; k < 4; k++) cfg.kindMix[k] = Slider(ref yy, sw, kinds[k], cfg.kindMix[k], 0f, 1f, v => $"{v:0.00}");
            Head(ref yy, sw, "Founders");
            cfg.founderDensity = Slider(ref yy, sw, "Founders", cfg.founderDensity, 0.5f, 10f, v => $"{v * cfg.Area:0}");
            cfg.founderDiet = Slider(ref yy, sw, "Diet (plants .. meat)", cfg.founderDiet, 0f, 1f, v => v < 0.35f ? $"grazer {v:0.00}" : v < 0.65f ? $"omnivore {v:0.00}" : $"hunter {v:0.00}");
            cfg.hunterShare = Slider(ref yy, sw, "Hunters among them", cfg.hunterShare, 0f, 0.5f, v => $"{v * 100:0}%");
            cfg.founderSize = Slider(ref yy, sw, "Size", cfg.founderSize, 0f, 1f, v => $"{(cfg.minLen + (cfg.maxLen - cfg.minLen) * v) * 100:0.0} cm");
            cfg.presetParts = Slider(ref yy, sw, "Preset parts (tail/fins/eyes/spikes)", cfg.presetParts, 0f, 1f, v => v >= 0.5f ? "on" : "off") >= 0.5f ? 1 : 0;
            if (cfg.presetParts != 0) {
            cfg.founderTail = Slider(ref yy, sw, "Tail (speed, creatine)", cfg.founderTail, 0f, 1f, v => $"{v:0.00}");
            cfg.founderFins = Slider(ref yy, sw, "Fins (turning, creatine)", cfg.founderFins, 0f, 1f, v => $"{v:0.00}");
            cfg.founderEyes = Slider(ref yy, sw, "Eyes (sight, retinol)", cfg.founderEyes, 0f, 1f, v => $"{v:0.00}");
            cfg.founderSpikes = Slider(ref yy, sw, "Spikes (damage, calcium)", cfg.founderSpikes, 0f, 1f, v => $"{v:0.00}");
            }
            Head(ref yy, sw, "Run");
            cfg.seed = Mathf.RoundToInt(Slider(ref yy, sw, "Seed", cfg.seed, 1, 99, v => $"{Mathf.RoundToInt(v)}"));
            GUI.EndScrollView();

            if (EvoUI.Button(new Rect(r.xMax - 24 - 160, r.yMax - 56, 160, 38), "Fill the pool", EvoUI.Teal, EvoUI.centreLight)) StartPool();
            if (EvoUI.Button(new Rect(x, r.yMax - 56, 110, 38), "Defaults", EvoUI.Wash, EvoUI.centre)) cfg = new PondConfig();
            // the game: its own pool (4 x 4 m, tide, sand bank); the founder sliders above still pick who lives there
            if (EvoUI.Button(new Rect(x + 122, r.yMax - 56, r.width - 48 - 122 - 172, 38), "Play: escape the pool", EvoUI.Coral, EvoUI.centreLight)) StartPool(true);
        }

        static void Head(ref float y, float w, string text)
        {
            y += 6; GUI.Label(new Rect(0, y, w, 20), text, EvoUI.heading); y += 22;
        }

        static float Slider(ref float y, float w, string label, float v, float lo, float hi, System.Func<float, string> fmt)
        {
            GUI.Label(new Rect(0, y, w * 0.6f, 18), label, EvoUI.body);
            var vs = new GUIStyle(EvoUI.small) { alignment = TextAnchor.MiddleRight, wordWrap = false };
            GUI.Label(new Rect(w * 0.4f, y, w * 0.6f, 18), fmt(v), vs);
            var bar = new Rect(0, y + 21, w, 10);
            v = Drag(bar, v, lo, hi);
            float f = Mathf.InverseLerp(lo, hi, v);
            EvoUI.Bar(bar, f, EvoUI.Teal);
            EvoUI.Dot(new Rect(bar.x + f * bar.width - 7, bar.y - 2, 14, 14), EvoUI.Ink);
            y += 40;
            return v;
        }

        static float Drag(Rect bar, float v, float lo, float hi)
        {
            int id = GUIUtility.GetControlID(FocusType.Passive);
            var e = Event.current;
            var hit = new Rect(bar.x - 6, bar.y - 8, bar.width + 12, bar.height + 16);
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (e.button == 0 && hit.Contains(e.mousePosition)) { GUIUtility.hotControl = id; v = At(); e.Use(); }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == id) { v = At(); e.Use(); }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id) { GUIUtility.hotControl = 0; e.Use(); }
                    break;
            }
            return v;
            float At() => Mathf.Lerp(lo, hi, Mathf.Clamp01((e.mousePosition.x - bar.x) / bar.width));
        }

        // ------------------------------------------------------------------ HUD

        static Color SpeciesColour(PondSpecies.Info s) => s == null ? EvoUI.Muted : Color.HSVToRGB(s.hue, 0.55f + 0.35f * s.hue2, 0.85f);

        void Hud()
        {
            var r = Panel(new Rect(16, 16, 330, 196));
            float x = r.x + 18, y = r.y + 14, w = r.width - 36;
            GUI.Label(new Rect(x, y, w, 26), "Tide pool", EvoUI.title);
            float day = (float)sim.tick / sim.cfg.dayTicks;
            float ph = day - Mathf.Floor(day);
            string when = ph < 0.05f ? "dawn" : ph < 0.2f ? "morning" : ph < 0.3f ? "noon" : ph < 0.45f ? "afternoon" : ph < 0.55f ? "dusk" : "night";
            var rs = new GUIStyle(EvoUI.small) { alignment = TextAnchor.MiddleRight, wordWrap = false };
            GUI.Label(new Rect(x, y + 4, w, 20), $"day {Mathf.FloorToInt(day) + 1}, {when}", rs);
            y += 32;
            int eggs = 0; foreach (var m in sim.meat) if (m.egg) eggs++;
            GUI.Label(new Rect(x, y, w, 18), $"{sim.creatures.Count} creatures · {sim.species.living.Count} species · {eggs} eggs · {sim.plants.Count} plants", EvoUI.body);
            y += 24;
            // speed chips
            float cx = x;
            for (int i = 0; i < Speeds.Length; i++)
            {
                string t = Speeds[i] == 0 ? "❚❚" : Speeds[i].ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "x";
                float cw = EvoUI.ChipWidth(t, 22);
                if (EvoUI.Chip(new Rect(cx, y, cw, 24), t, speedIndex == i)) speedIndex = i;
                cx += cw + 6;
            }
            y += 34;
            // nutrient pressure: share of the population short of each
            int n = Mathf.Max(1, sim.creatures.Count), dr = 0, dc = 0, dk = 0;
            foreach (var c in sim.creatures)
            {
                if (c.RetFill(sim.cfg) < sim.cfg.deficient) dr++;
                if (c.CaFill(sim.cfg) < sim.cfg.deficient) dc++;
                if (c.CrFill(sim.cfg) < sim.cfg.deficient) dk++;
            }
            GUI.Label(new Rect(x, y, w, 16), "Short of", EvoUI.small); y += 18;
            Meter(ref y, x, w, "retinol", (float)dr / n, EvoPalette.Get(21));
            Meter(ref y, x, w, "calcium", (float)dc / n, EvoPalette.Get(57));
            Meter(ref y, x, w, "creatine", (float)dk / n, EvoUI.Coral);
        }

        static void Meter(ref float y, float x, float w, string label, float f, Color c)
        {
            GUI.Label(new Rect(x, y, 70, 16), label, EvoUI.small);
            EvoUI.Bar(new Rect(x + 74, y + 4, w - 120, 8), f, c);
            var rs = new GUIStyle(EvoUI.small) { alignment = TextAnchor.MiddleRight, wordWrap = false };
            GUI.Label(new Rect(x + w - 44, y, 44, 16), $"{f * 100:0}%", rs);
            y += 18;
        }

        void Graph()
        {
            if (history.Count < 2) return;
            var r = Panel(new Rect(16, Screen.height - 16 - 150, 420, 150));
            GUI.Label(new Rect(r.x + 16, r.y + 8, 300, 18), "Population by species", EvoUI.bold);
            var g = new Rect(r.x + 16, r.y + 32, r.width - 32, r.height - 46);
            if (Event.current.type != EventType.Repaint) return;
            int peak = 1;
            foreach (var hp in history) { int s = 0; foreach (var v in hp.counts.Values) s += v; peak = Mathf.Max(peak, s); }
            float bw = g.width / HistoryMax;
            var ids = new List<int>();
            for (int i = 0; i < history.Count; i++)
            {
                var hc = history[i].counts;
                ids.Clear(); ids.AddRange(hc.Keys); ids.Sort();
                float y0 = g.yMax, x0 = g.x + (HistoryMax - history.Count + i) * bw;
                foreach (var id in ids)
                {
                    float hgt = hc[id] / (float)peak * g.height;
                    var old = GUI.color; GUI.color = SpeciesColour(sim.species.Get(id));
                    GUI.DrawTexture(new Rect(x0, y0 - hgt, Mathf.Ceil(bw), hgt), Texture2D.whiteTexture);
                    GUI.color = old;
                    y0 -= hgt;
                }
            }
            var rs = new GUIStyle(EvoUI.small) { alignment = TextAnchor.UpperRight, wordWrap = false };
            GUI.Label(new Rect(g.xMax - 80, r.y + 10, 80, 16), $"peak {peak}", rs);
        }

        // ------------------------------------------------------------------ inspector

        void Inspector()
        {
            float w = 360, h = showBrain ? 860 : 470;
            h = Mathf.Min(h, Screen.height - 32);
            var r = Panel(new Rect(Screen.width - w - 16, 16, w, h));
            float x = r.x + 18, y = r.y + 14, cw = w - 36;
            if (EvoUI.IconButton(new Rect(r.xMax - 40, r.y + 10, 26, 26), "×")) { selectedId = -1; selected = null; rig.follow = null; return; }
            var c = selected;
            if (c == null) { GUI.Label(new Rect(x, y, cw, 26), "It died", EvoUI.heading); return; }
            var sp = sim.species.Get(c.species);
            GUI.Label(new Rect(x, y, cw - 30, 26), sp != null ? sp.name : PondSpecies.Name(c.species), EvoUI.title); y += 28;
            float ageDays = (sim.tick - c.born) / (float)sim.cfg.dayTicks;
            string diet = c.gen[PondGenome.Diet] < 0.35f ? "grazer" : c.gen[PondGenome.Diet] < 0.65f ? "omnivore" : "hunter";
            GUI.Label(new Rect(x, y, cw, 18), $"{diet} · {c.len * 100:0.0} cm · gen {c.generation} · {ageDays:0.0} days old · {c.kids} young", EvoUI.small); y += 24;

            Meter(ref y, x, cw, "energy", c.energy / Mathf.Max(1e-4f, c.maxE), EvoUI.Sun);
            Meter(ref y, x, cw, "health", c.health / Mathf.Max(1e-4f, c.maxH), EvoUI.Leaf);
            Meter(ref y, x, cw, "retinol", c.RetFill(sim.cfg), EvoPalette.Get(21));
            Meter(ref y, x, cw, "calcium", c.CaFill(sim.cfg), EvoPalette.Get(57));
            Meter(ref y, x, cw, "creatine", c.CrFill(sim.cfg), EvoUI.Coral);
            y += 4;
            GUI.Label(new Rect(x, y, cw, 18), $"eyes work {c.eyeFn * 100:0}% · spikes {c.spikeFn * 100:0}% · muscle {c.muscleFn * 100:0}%", EvoUI.small); y += 18;
            GUI.Label(new Rect(x, y, cw, 18), $"sees {c.sight * 100:0} cm · swims {c.speed * 100:0.0} cm/s", EvoUI.small); y += 24;

            GUI.Label(new Rect(x, y, cw, 18), "Genes", EvoUI.bold); y += 20;
            for (int i = 0; i < PondGenome.NG; i++) Meter(ref y, x, cw, PondGenome.Names[i], c.gen[i], EvoUI.Teal);
            y += 6;
            showBrain = EvoUI.Chip(new Rect(x, y, 90, 24), "Brain", showBrain);
            y += 32;
            if (showBrain) Brain(new Rect(x, y, cw, r.yMax - y - 14), c);
        }

        void Brain(Rect r, Creature c)
        {
            if (r.height < 120) return;
            int NI = PondBrain.NI, NH = PondBrain.NH, NO = PondBrain.NO;
            float lx = r.x + 92, hx = r.x + r.width * 0.62f, ox = r.xMax - 60;
            float iy(int i) => r.y + 6 + i * (r.height - 12) / (NI - 1);
            float hy(int h) => r.y + 20 + h * (r.height - 40) / (NH - 1);
            float oy(int o) => r.y + r.height * 0.25f + o * (r.height * 0.5f) / (NO - 1);
            var w = c.gen.w;
            if (Event.current.type == EventType.Repaint)
            {
                for (int i = 0; i < NI; i++)
                    for (int h = 0; h < NH; h++)
                    {
                        float wt = w[PondBrain.WIn(i, h)];
                        if (Mathf.Abs(wt) < 0.5f) continue;
                        float act = Mathf.Abs(c.inp[i] * wt);
                        Line(new Vector2(lx, iy(i)), new Vector2(hx, hy(h)), Signed(wt, 0.12f + 0.6f * Mathf.Clamp01(act)), 1f + Mathf.Min(2f, Mathf.Abs(wt) * 0.4f));
                    }
                for (int h = 0; h < NH; h++)
                    for (int o = 0; o < NO; o++)
                    {
                        float wt = w[PondBrain.WOut(h, o)];
                        if (Mathf.Abs(wt) < 0.4f) continue;
                        float act = Mathf.Abs(c.hid[h] * wt);
                        Line(new Vector2(hx, hy(h)), new Vector2(ox, oy(o)), Signed(wt, 0.12f + 0.6f * Mathf.Clamp01(act)), 1f + Mathf.Min(2f, Mathf.Abs(wt) * 0.4f));
                    }
            }
            var ls = new GUIStyle(EvoUI.small) { alignment = TextAnchor.MiddleRight, wordWrap = false, fontSize = 9 };
            for (int i = 0; i < NI; i++)
            {
                GUI.Label(new Rect(r.x, iy(i) - 6, 84, 12), PondBrain.InputNames[i], ls);
                Node(new Vector2(lx, iy(i)), c.inp[i], 8);
            }
            for (int h = 0; h < NH; h++) Node(new Vector2(hx, hy(h)), c.hid[h], 11);
            var os = new GUIStyle(EvoUI.small) { alignment = TextAnchor.MiddleLeft, wordWrap = false };
            for (int o = 0; o < NO; o++)
            {
                Node(new Vector2(ox, oy(o)), c.outv[o], 13);
                GUI.Label(new Rect(ox + 10, oy(o) - 8, 60, 16), PondBrain.OutputNames[o], os);
            }
        }

        static Color Signed(float v, float a)
        {
            var c = v >= 0 ? EvoUI.Teal : EvoUI.Coral;
            c.a = a; return c;
        }

        static void Node(Vector2 p, float act, float size)
        {
            float a = Mathf.Clamp(act, -1f, 1f);
            var c = a >= 0 ? Color.Lerp(EvoUI.PaperDim, EvoUI.Teal, a) : Color.Lerp(EvoUI.PaperDim, EvoUI.Coral, -a);
            EvoUI.Round(new Rect(p.x - size * 0.5f, p.y - size * 0.5f, size, size), c, size * 0.5f);
        }

        static void Line(Vector2 a, Vector2 b, Color c, float width)
        {
            var d = b - a; float len = d.magnitude;
            if (len < 0.5f) return;
            var m = GUI.matrix; var old = GUI.color;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
            GUI.color = c;
            GUI.DrawTexture(new Rect(a.x, a.y - width * 0.5f, len, width), Texture2D.whiteTexture);
            GUI.matrix = m; GUI.color = old;
        }
    }
}
