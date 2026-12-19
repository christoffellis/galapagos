using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PlanetForge
{
    /// <summary>The side panel (IMGUI): scenarios, transport, body formula editor, physics and look settings, stats.</summary>
    public sealed class ForgeUI
    {
        readonly PlanetForgeApp app;
        Vector2 scroll;
        int selected;
        bool showBodies = true, showPhysics, showLook, showHelp;
        bool dirty;
        public bool typing;
        Rect panel;
        float scale = 1f;
        readonly Dictionary<string, string> numBuf = new Dictionary<string, string>();
        readonly Dictionary<string, Formula> compiled = new Dictionary<string, Formula>();

        GUIStyle box, title, sub, head, label, small, err, ok, mono, button, accent;
        Texture2D bgTex, btnTex, btnHot, accentTex;

        static readonly string[] viewModes = { "Lit", "Heat", "Bonds", "Stress", "Speed", "Material" };

        public ForgeUI(PlanetForgeApp a) { app = a; }

        Texture2D fieldTex, fieldHot;
        GUIStyle field;

        GUIStyle LightField(GUIStyle from)
        {
            // the label style plus our own light box: the skin's field style keeps its dark (hi-dpi) box images
            var st = new GUIStyle(GUI.skin.label) { padding = new RectOffset(6, 6, 3, 3), margin = from.margin, wordWrap = from.wordWrap,
                                                    alignment = from == GUI.skin.textArea ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
            var ink = new Color(0.08f, 0.09f, 0.12f);
            foreach (var s in new[] { st.normal, st.hover, st.active, st.focused, st.onNormal, st.onHover, st.onActive, st.onFocused })
            {
                s.background = fieldTex; s.textColor = ink;
#if UNITY_EDITOR
                s.scaledBackgrounds = new Texture2D[0];   // editor-only API: players have no hi-dpi skin textures
#endif
            }
            st.focused.background = st.onFocused.background = fieldHot;
            return st;
        }

        static Texture2D Solid(Color c)
        {
            var t = new Texture2D(1, 1) { hideFlags = HideFlags.DontSave };
            t.SetPixel(0, 0, c); t.Apply();
            return t;
        }

        void Styles()
        {
            if (box != null) return;
            bgTex = Solid(new Color(0.035f, 0.04f, 0.06f, 0.86f));
            btnTex = Solid(new Color(0.13f, 0.15f, 0.2f, 0.95f));
            btnHot = Solid(new Color(0.22f, 0.26f, 0.36f, 1f));
            accentTex = Solid(new Color(0.85f, 0.42f, 0.12f, 1f));
            box = new GUIStyle { normal = { background = bgTex }, padding = new RectOffset(14, 14, 12, 12) };
            title = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, normal = { textColor = new Color(1f, 0.72f, 0.4f) } };
            sub = new GUIStyle(GUI.skin.label) { fontSize = 11, normal = { textColor = new Color(0.6f, 0.66f, 0.78f) }, wordWrap = true };
            head = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft,
                normal = { background = null, textColor = new Color(0.95f, 0.8f, 0.55f) },
                hover = { background = btnTex, textColor = Color.white }, active = { background = btnHot, textColor = Color.white },
            };
            label = new GUIStyle(GUI.skin.label) { fontSize = 12, normal = { textColor = new Color(0.85f, 0.88f, 0.94f) }, wordWrap = true };
            small = new GUIStyle(label) { fontSize = 11, normal = { textColor = new Color(0.62f, 0.68f, 0.8f) } };
            err = new GUIStyle(small) { normal = { textColor = new Color(1f, 0.42f, 0.35f) } };
            ok = new GUIStyle(small) { normal = { textColor = new Color(0.45f, 0.85f, 0.55f) } };
            // inputs: a light box with dark text (the skin's own field textures, hi-dpi ones too, cut out)
            fieldTex = Solid(new Color(0.94f, 0.95f, 0.97f, 1f)); fieldHot = Solid(Color.white);
            mono = LightField(GUI.skin.textArea); mono.fontSize = 12; mono.wordWrap = true;
            field = LightField(GUI.skin.textField); field.fontSize = 12;
            GUI.skin.settings.cursorColor = new Color(0.08f, 0.09f, 0.12f);        // visible on the light fields
            button = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12, normal = { background = btnTex, textColor = new Color(0.9f, 0.92f, 0.98f) },
                hover = { background = btnHot, textColor = Color.white }, active = { background = accentTex, textColor = Color.white },
                onNormal = { background = accentTex, textColor = Color.white }, onHover = { background = accentTex, textColor = Color.white },
            };
            accent = new GUIStyle(button) { fontStyle = FontStyle.Bold, normal = { background = accentTex, textColor = Color.white } };
        }

        public bool PointerOverPanel()
        {
            if (!app.showUI) return false;
            var m = Mouse.current;
            if (m == null) return false;
            Vector2 p = m.position.ReadValue();
            var gp = new Vector2(p.x / scale, (Screen.height - p.y) / scale);
            return panel.Contains(gp);
        }

        public void Draw()
        {
            Styles();
            scale = Mathf.Clamp(Screen.height / 1000f, 0.75f, 2f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float h = Screen.height / scale;
            panel = new Rect(10, 10, 410, h - 20);

            GUILayout.BeginArea(panel, box);
            scroll = GUILayout.BeginScrollView(scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar);

            GUILayout.Label("PLANET FORGE", title);
            GUILayout.Label("formula-defined worlds · GPU particle physics · bonds, friction, heat", sub);
            GUILayout.Space(6);

            // scenarios
            int cols = 2;
            for (int i = 0; i < Presets.All.Length; i += cols)
            {
                GUILayout.BeginHorizontal();
                for (int k = i; k < Mathf.Min(i + cols, Presets.All.Length); k++)
                    if (GUILayout.Toggle(app.scenario == k, $"{k + 1}  {Presets.All[k].name}", button, GUILayout.Height(24)) && app.scenario != k)
                    { app.LoadScenario(k); selected = 0; dirty = false; numBuf.Clear(); }
                GUILayout.EndHorizontal();
            }
            if (app.scenario >= 0) GUILayout.Label(Presets.All[app.scenario].blurb, sub);
            GUILayout.Space(6);

            // transport
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(app.paused ? "▶  Play" : "❚❚  Pause", accent, GUILayout.Height(26))) app.paused = !app.paused;
            if (GUILayout.Button("Step", button, GUILayout.Height(26), GUILayout.Width(52))) app.StepOnce();
            if (GUILayout.Button(dirty ? "Apply + Rebuild" : "Rebuild", dirty ? accent : button, GUILayout.Height(26))) { app.Rebuild(); dirty = false; }
            if (GUILayout.Button("Fire", button, GUILayout.Height(26), GUILayout.Width(48)))
                app.Fire(new Ray(app.rig.cam.transform.position, app.rig.cam.transform.forward));
            GUILayout.EndHorizontal();
            var s = app.settings;
            s.timeScale = Slider("Time scale", s.timeScale, 0.02f, 4f, "0.00x");
            var sim = app.sim;
            GUILayout.Label($"t = {sim.simTime:0.0} s   substeps {sim.lastSubsteps}{(sim.timeLimited ? "  (capped: slower than real time)" : "")}   {app.smoothedFrameMs:0.0} ms",
                sim.timeLimited ? err : small);
            if (app.lastBuild != null && app.lastBuild.errors.Count > 0)
                foreach (var e in app.lastBuild.errors) GUILayout.Label("⚠ " + e, err);

            GUILayout.Space(4);
            if (Section("Bodies & formulas", ref showBodies)) BodiesPanel();
            if (Section("Physics", ref showPhysics)) PhysicsPanel();
            if (Section("Look", ref showLook)) LookPanel();
            if (Section("Help", ref showHelp)) HelpPanel();
            GUILayout.Space(6);
            StatsPanel();

            GUILayout.EndScrollView();
            GUILayout.EndArea();

            typing = GUIUtility.keyboardControl != 0;
            var ev = Event.current;
            if (typing && ev.type == EventType.KeyDown && ev.keyCode == KeyCode.Return && (ev.control || ev.command))
            { app.Rebuild(); dirty = false; ev.Use(); }
            if (ev.type == EventType.KeyDown && ev.keyCode == KeyCode.Escape) GUIUtility.keyboardControl = 0;
            if (ev.type == EventType.MouseDown && !panel.Contains(ev.mousePosition)) GUIUtility.keyboardControl = 0;
        }

        bool Section(string name, ref bool open)
        {
            if (GUILayout.Button((open ? "▾  " : "▸  ") + name, head, GUILayout.Height(24))) open = !open;
            return open;
        }

        // ------------------------------------------------------------------------------------------------ bodies

        void BodiesPanel()
        {
            var bodies = app.bodies;
            if (bodies.Count == 0) { if (GUILayout.Button("+ New body", button)) { bodies.Add(new PlanetSpec { name = "Body 1" }); dirty = true; } return; }
            selected = Mathf.Clamp(selected, 0, bodies.Count - 1);
            var names = new string[bodies.Count];
            for (int i = 0; i < names.Length; i++) names[i] = bodies[i].copies > 1 ? $"{bodies[i].name} ×{bodies[i].copies}" : bodies[i].name;
            int ns = GUILayout.SelectionGrid(selected, names, 3, button);
            if (ns != selected) { selected = ns; numBuf.Clear(); }

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("+ New", button)) { bodies.Add(new PlanetSpec { name = $"Body {bodies.Count + 1}", position = new Vector3(0, 0, 60), seed = bodies.Count * 7 }); selected = bodies.Count - 1; dirty = true; numBuf.Clear(); }
            if (GUILayout.Button("Duplicate", button)) { var c = bodies[selected].Clone(); c.name += "'"; c.position += new Vector3(0, 0, c.radius * 3f); c.seed += 1; bodies.Add(c); selected = bodies.Count - 1; dirty = true; numBuf.Clear(); }
            GUI.enabled = bodies.Count > 1;
            if (GUILayout.Button("Delete", button)) { bodies.RemoveAt(selected); selected = Mathf.Max(0, selected - 1); dirty = true; numBuf.Clear(); }
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            var b = bodies[selected];
            string before = Snapshot(b);

            b.name = GUILayout.TextField(b.name, field, GUILayout.Height(20));
            b.sdf = GUILayout.Toggle(b.sdf, b.sdf ? "  shape is a signed distance: inside where sdf(p) < 0" : "  shape is a surface height: radius = R·(1 + h(p))", label);
            b.shape = FormulaField(b.sdf ? "Shape  sdf(p)" : "Shape  h(p)", b.shape);
            b.material = FormulaField("Material  0 water/ice · 0.5 rock · 1 iron", b.material);
            b.heat = FormulaField("Heat  kelvin", b.heat);
            b.tint = FormulaField("Tint  brightness", b.tint);
            if (!b.sdf)
            {
                GUILayout.BeginHorizontal();
                b.ocean = GUILayout.Toggle(b.ocean, " Ocean", label, GUILayout.Width(80));
                GUI.enabled = b.ocean;
                b.seaLevel = GUILayout.HorizontalSlider(b.seaLevel, -0.1f, 0.1f);
                GUILayout.Label(b.seaLevel.ToString("+0.000;-0.000"), small, GUILayout.Width(50));
                GUI.enabled = true;
                GUILayout.EndHorizontal();
            }
            GUILayout.Label("Palette", small);
            var pal = new string[Palettes.All.Length];
            for (int i = 0; i < pal.Length; i++) pal[i] = Palettes.All[i].name;
            b.palette = GUILayout.SelectionGrid(b.palette, pal, 4, button);
            PaletteStrip(b.palette);

            b.radius = Slider("Radius", b.radius, 1f, 60f, "0.0");
            b.position = Vec3Field("Position", b.position, "pos" + selected);
            b.velocity = Vec3Field("Velocity", b.velocity, "vel" + selected);
            b.spin = Vec3Field("Spin rad/s", b.spin, "spin" + selected);
            b.copies = Mathf.RoundToInt(Slider("Copies (swarm)", b.copies, 1, 400, "0"));
            if (b.copies > 1)
            {
                b.scatter = Slider("Swarm radius", b.scatter, 5f, 300f, "0");
                b.sizeJitter = Slider("Size jitter", b.sizeJitter, 0f, 0.9f, "0.00");
            }
            b.seed = Mathf.RoundToInt(Slider("Seed", b.seed, 0, 200, "0"));

            if (Snapshot(b) != before) dirty = true;
            if (dirty) GUILayout.Label("Edited: press Apply + Rebuild (or Ctrl+Enter)", ok);
        }

        static string Snapshot(PlanetSpec b) => JsonUtility.ToJson(b);

        string FormulaField(string caption, string src)
        {
            GUILayout.Label(caption, small);
            string v = GUILayout.TextArea(src ?? "", mono, GUILayout.MinHeight(22));
            if (!compiled.TryGetValue(v, out var f)) { f = Formula.Compile(v); if (compiled.Count > 256) compiled.Clear(); compiled[v] = f; }
            if (!f.ok) GUILayout.Label("✗ " + f.error, err);
            return v;
        }

        void PaletteStrip(int palette)
        {
            Rect r = GUILayoutUtility.GetRect(380, 10);
            for (int i = 0; i < 32; i++)
            {
                var c = Palettes.Sample(palette, i / 31f);
                var old = GUI.color; GUI.color = c;
                GUI.DrawTexture(new Rect(r.x + r.width * i / 32f, r.y, r.width / 32f + 1, r.height), Texture2D.whiteTexture);
                GUI.color = old;
            }
            GUILayout.Label("composition 0 → 1", small);
        }

        Vector3 Vec3Field(string caption, Vector3 v, string key)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(caption, small, GUILayout.Width(90));
            v.x = Num(key + "x", v.x); v.y = Num(key + "y", v.y); v.z = Num(key + "z", v.z);
            GUILayout.EndHorizontal();
            return v;
        }

        float Num(string key, float v)
        {
            string name = "num_" + key;
            bool focused = GUI.GetNameOfFocusedControl() == name;
            if (!focused || !numBuf.TryGetValue(key, out string buf)) buf = v.ToString("0.###", CultureInfo.InvariantCulture);
            GUI.SetNextControlName(name);
            string nb = GUILayout.TextField(buf, field, GUILayout.Width(88));
            numBuf[key] = nb;
            return float.TryParse(nb, NumberStyles.Float, CultureInfo.InvariantCulture, out float r) ? r : v;
        }

        float Slider(string caption, float v, float lo, float hi, string fmt)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(caption, small, GUILayout.Width(120));
            v = GUILayout.HorizontalSlider(v, lo, hi, GUILayout.MinWidth(150));
            GUILayout.Label(v.ToString(fmt, CultureInfo.InvariantCulture), small, GUILayout.Width(64));
            GUILayout.EndHorizontal();
            return v;
        }

        // ------------------------------------------------------------------------------------------------ settings

        void PhysicsPanel()
        {
            var s = app.settings;
            int before = s.particleBudget;
            s.particleBudget = Mathf.RoundToInt(Slider("Particle budget", s.particleBudget, 4000, 200000, "0") / 1000f) * 1000;
            if (s.particleBudget != before) dirty = true;
            s.gravity = Slider("Gravity G", s.gravity, 0f, 0.15f, "0.000");
            s.stiffness = Slider("Stiffness ω", s.stiffness, 10f, 90f, "0");
            s.damping = Slider("Contact damping", s.damping, 0f, 1f, "0.00");
            s.friction = Slider("Friction μ", s.friction, 0f, 1.5f, "0.00");
            s.cohesion = Slider("Cohesion (solid)", s.cohesion, 0f, 0.1f, "0.000");
            s.liquidCohesion = Slider("Cohesion (melt)", s.liquidCohesion, 0f, 0.25f, "0.000");
            s.stickSpeed = Slider("Fuse below speed", s.stickSpeed, 0f, 15f, "0.0");
            s.bondStrength = Slider("Bond strength", s.bondStrength, 0.005f, 0.3f, "0.000");
            s.heatGain = Slider("Heat per energy", s.heatGain, 0f, 30f, "0.0");
            s.conduction = Slider("Conduction", s.conduction, 0f, 10f, "0.00");
            s.radiation = Slider("Radiative cooling", s.radiation, 0f, 10f, "0.00");
            s.maxSubsteps = Mathf.RoundToInt(Slider("Max substeps", s.maxSubsteps, 2, 64, "0"));
            GUILayout.Label("Stable substep " + (app.sim.MaxStableDt(s) * 1000f).ToString("0.00") + " ms of sim time. Budget changes need a rebuild.", small);
        }

        void LookPanel()
        {
            var s = app.settings;
            s.viewMode = GUILayout.Toolbar(s.viewMode, viewModes, button);
            s.mergedSurface = GUILayout.Toggle(s.mergedSurface, "  Merged surface (off: show individual particles)", label);
            if (s.mergedSurface)
            {
                s.surfaceSmoothing = Slider("Surface smoothing", s.surfaceSmoothing, 1f, 6f, "0.0");
                s.surfaceDetail = Slider("Rock detail", s.surfaceDetail, 0f, 2f, "0.00");
            }
            s.exposure = Slider("Exposure", s.exposure, -3f, 3f, "0.00");
            s.bloom = Slider("Bloom", s.bloom, 0f, 6f, "0.00");
            s.glow = Slider("Heat glow", s.glow, 0f, 4f, "0.00");
            s.emission = Slider("Emission", s.emission, 0f, 4f, "0.00");
            s.smoothNormals = Slider("Smooth surfaces", s.smoothNormals, 0f, 1f, "0.00");
            s.shadows = Slider("Shadows", s.shadows, 0f, 3f, "0.00");
            s.renderScale = Slider("Grain size", s.renderScale, 0.7f, 1.8f, "0.00");
            app.view.streak = Slider("Motion streaks", app.view.streak, 0f, 0.2f, "0.000");
            s.followCenter = GUILayout.Toggle(s.followCenter, "  Follow the largest body (C re-centres after panning)", label);
            app.rig.autoOrbit = Slider("Idle orbit °/s", app.rig.autoOrbit, 0f, 10f, "0.0");
            s.projectileSpeed = Slider("Slug speed", s.projectileSpeed, 5f, 200f, "0");
            s.projectileRadius = Slider("Slug radius", s.projectileRadius, 1f, 10f, "0.0");
        }

        void HelpPanel()
        {
            GUILayout.Label("Mouse: drag to orbit · Shift/middle-drag to pan · wheel to zoom\n" +
                            "Keys: Space pause · . step · R rebuild · F fire a slug at the cursor · Tab view mode · H hide panel · C re-centre · 1-6 scenarios", small);
            GUILayout.Space(4);
            GUILayout.Label("Formulas", label);
            GUILayout.Label(Formula.Help, small);
            GUILayout.Space(4);
            GUILayout.Label("Height shapes are evaluated on the unit sphere (p = direction). SDF shapes are evaluated in the body " +
                            "(p = position / radius, |p| up to 1.6). Material, heat and tint are evaluated in the body with " +
                            "h = surface height above p and depth = distance below the surface. Noise functions are offset by " +
                            "the body's seed, so swarm copies all differ.", small);
            GUILayout.Space(4);
            GUILayout.Label("Composition sets the physics: water/ice melts at 273 K and boils at 373 K, rock melts ~1400 K and " +
                            "vaporises ~3500 K, iron melts 1800 K. Iron is ~8x denser than water. Melt has no bonds, little friction " +
                            "and strong surface tension. Bonds fuse between slow-touching solids and break past their strain limit.", small);
        }

        void StatsPanel()
        {
            var st = app.stats;
            var b = app.lastBuild;
            GUILayout.Label("STATE", head);
            if (b != null) GUILayout.Label($"{st.alive:N0} particles  ·  r = {b.particleRadius:0.00}  ·  built in {b.buildMs:0} ms", small);
            GUILayout.Label($"{st.bodies} bodies (largest {st.largest:N0} particles), {st.fragments:N0} loose fragments", small);
            GUILayout.Label($"{st.bondCount:N0} bonds  ·  {st.molten:N0} molten  ·  {st.vapor:N0} vapour", small);
            GUILayout.Label($"Temperature  mean {st.meanTemp:0} K  ·  max {st.maxTemp:0} K", small);
            GUILayout.Label($"Kinetic energy {st.kinetic:0.##e0}", small);
        }
    }
}
