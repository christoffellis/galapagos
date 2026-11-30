using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>What the game HUD shows about the animal you control (filled in by EvoPossession.Read).</summary>
    public sealed class HudInfo
    {
        public int id;
        public float energy, water;                 // 0..1
        public string name, about, target, keys;
        public Color colour;
        public int biteState = -1;                  // -1 no one near, 0 in reach, 1 too far, 2 kin
        public string food;                         // the plant F would eat from
        public int foodState = -1;                  // -1 none near, 0 in reach (or eating), 1 too far, 2 picked clean, 3 can't eat plants
        public string line;                         // "Line: 7 alive · gen 4"
        public bool breedManual, breedReady, expecting;
        public readonly float[] pillars = new float[EvoJournal.PillarCount];
    }

    /// <summary>The HUD while you control an animal: two curved bars in the bottom-left corner on the left side
    /// of a circle (135° to 225°) that fill from the bottom up. Energy is the outer bar and water the inner one. They
    /// have no panel behind them: only a see-through track under the fill. The fill eases toward the real value, and a
    /// sudden loss (a bite, a call) leaves a pale "ghost" that drains slowly after it, as in fighting games. A low bar
    /// pulses. The animal's name and state sit inside the curve. Drawn with GL in OnGUI (no textures, smooth edges).</summary>
    public sealed class EvoGameHud
    {
        const float A0 = 225f, A1 = 135f;           // bottom and top ends of the bars (degrees, counter-clockwise from +x)
        const float Low = 0.22f;

        sealed class Gauge
        {
            public float shown = -1f, ghost, hold, prev;
            public void Update(float v, float dt)
            {
                if (shown < 0f) { shown = ghost = prev = v; return; }
                float drop = prev - v; prev = v;
                shown = Mathf.Lerp(shown, v, 1f - Mathf.Exp(-dt * 6f));              // fill: quick but smooth
                if (v >= ghost) { ghost = shown; hold = 0f; return; }                  // rising (eating, drinking)
                if (drop > 0.012f) hold = 0.6f;                                        // a chunk was lost just now: hold the ghost a moment
                hold -= dt;
                if (hold <= 0f) ghost = Mathf.Max(shown, ghost - dt * 0.12f);         // ...then drain it slowly
            }
        }

        readonly Gauge energy = new Gauge(), water = new Gauge();
        int forId = -1;
        GUIStyle name, line, faint, label, value;
        static Material mat;

        public void Draw(HudInfo h)
        {
            if (h.id != forId) { forId = h.id; energy.shown = water.shown = -1f; }
            Styles();
            float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            if (Event.current.type == EventType.Repaint) { energy.Update(h.energy, dt); water.Update(h.water, dt); }

            float R = Mathf.Clamp(Screen.height * 0.2f, 120f, 210f);
            const float pad = 34f, gap = 9f, thE = 16f, thW = 11f;
            float rW = R - thE * 0.5f - gap - thW * 0.5f;
            var c = new Vector2(pad + R + thE * 0.5f, Screen.height - pad - R * 0.7071f - thE * 0.5f);

            if (Event.current.type == EventType.Repaint)
            {
                Begin();
                float t = Time.realtimeSinceStartup;
                Bar(c, R, thE, energy, h.energy, EnergyColour(h.energy), t);
                // well fed enough to breed: a soft pulsing halo just outside the energy bar
                if (h.breedReady && !h.expecting)
                    Arc(c, R + thE * 0.5f + 5f, 3f, A1, A0, new Color(EvoUI.Leaf.r, EvoUI.Leaf.g, EvoUI.Leaf.b, 0.35f + 0.3f * Mathf.Sin(t * 4f)), true, true);
                Bar(c, rW, thW, water, h.water, EvoUI.Teal, t);
                GL.PopMatrix();
            }

            // labels beside the bottom end of each bar
            Label(c, R, "ENERGY", h.energy, 4f);
            Label(c, rW, "WATER", h.water, -6f);

            // name and state inside the curve
            float x = c.x - rW + thW + 22f, w = 360f, y = c.y - 96f;
            var dot = new Rect(x, y + 7, 14, 14);
            EvoUI.Round(new Rect(dot.x - 2, dot.y - 2, 18, 18), new Color(0, 0, 0, 0.35f), 9f);
            EvoUI.Dot(dot, h.colour);
            Text(new Rect(x + 22, y, w, 28), h.name, name);
            y += 28;
            // the line, and how it breeds
            Text(new Rect(x, y, 200, 18), h.line, line);
            string chip = h.expecting ? "expecting young" : h.breedReady ? (h.breedManual ? "ready · B to breed" : "ready to breed") : h.breedManual ? "breeding by hand" : "breeding on its own";
            var cs = faint.CalcSize(new GUIContent(chip));
            var cr = new Rect(x + Mathf.Min(200f, line.CalcSize(new GUIContent(h.line)).x + 12f), y + 1, cs.x + 16, 17);
            Color cc = h.expecting ? EvoUI.Sun : h.breedReady ? EvoUI.Leaf : new Color(0.05f, 0.06f, 0.09f, 1f);
            EvoUI.Round(cr, new Color(cc.r, cc.g, cc.b, h.breedReady || h.expecting ? 0.75f : 0.35f), 8.5f);
            GUI.Label(new Rect(cr.x + 8, cr.y, cs.x + 4, 17), chip, faint);
            y += 20;
            Text(new Rect(x, y, w, 18), h.about, line);
            y += 20;
            Color tc = h.biteState == 0 ? EvoUI.Coral : h.biteState == 2 ? EvoUI.Leaf : Color.white;
            Text(new Rect(x, y, w, 18), h.target, line, h.biteState == 0 ? Color.Lerp(tc, Color.white, 0.25f) : tc);
            y += 20;
            Color fc = h.foodState == 0 ? EvoUI.Leaf : Color.white;
            Text(new Rect(x, y, w, 18), h.food, line, h.foodState == 0 ? Color.Lerp(fc, Color.white, 0.25f) : fc);
            y += 24;
            Text(new Rect(x, y, w, 16), h.keys, faint);
        }

        /// <summary>The four pillars as small rings (filled clockwise from the top), each with its initial; the
        /// fourth, still to come, greyed.</summary>
        public void Pillars(Vector2 at, float[] fill)
        {
            Styles();
            const float r = 11f, th = 4f, step = 34f;
            if (Event.current.type == EventType.Repaint)
            {
                Begin();
                for (int p = 0; p < fill.Length; p++)
                {
                    var c = new Vector2(at.x + p * step + r, at.y + r);
                    bool stub = p == (int)EvoJournal.Pillar.Fourth;
                    Arc(c, r, th, 0f, 360f, new Color(0.05f, 0.06f, 0.09f, stub ? 0.18f : 0.38f), false, false);
                    float f = Mathf.Clamp01(fill[p]);
                    var col = f >= 1f ? EvoUI.Sun : PillarColour(p);
                    if (f > 0.005f) Arc(c, r, th, 90f - 360f * f, 90f, col, true, true);
                }
                GL.PopMatrix();
            }
            for (int p = 0; p < fill.Length; p++)
            {
                var rc = new Rect(at.x + p * step, at.y, 2 * r, 2 * r);
                var st = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter };
                Text(rc, EvoJournal.PillarNames[p].Substring(0, 1), st, p == (int)EvoJournal.Pillar.Fourth ? new Color(1, 1, 1, 0.35f) : Color.white);
            }
        }

        public static Color PillarColour(int p) => p == 0 ? EvoUI.Coral : p == 1 ? EvoUI.Sun : p == 2 ? EvoUI.Teal : EvoUI.Muted;

        static Color EnergyColour(float v)
        {
            // green when fed, through gold, to coral when starving
            return v > 0.5f ? Color.Lerp(EvoUI.Sun, EvoUI.Leaf, (v - 0.5f) * 2f) : Color.Lerp(EvoUI.Coral, EvoUI.Sun, Mathf.Clamp01((v - Low) / (0.5f - Low)));
        }

        void Bar(Vector2 c, float r, float th, Gauge g, float real, Color fill, float t)
        {
            bool low = real < Low;
            float pulse = low ? 0.5f + 0.5f * Mathf.Sin(t * 7f) : 0f;
            // the see-through track (a coral tint when it's running out)
            var track = Color.Lerp(new Color(0.05f, 0.06f, 0.09f, 0.32f), new Color(EvoUI.Coral.r, EvoUI.Coral.g, EvoUI.Coral.b, 0.4f), pulse * 0.6f);
            Arc(c, r, th + 4f, A1, A0, track, true, true);
            float aF = Mathf.Lerp(A0, A1, Mathf.Clamp01(g.shown)), aG = Mathf.Lerp(A0, A1, Mathf.Clamp01(g.ghost));
            if (aG < aF - 0.2f) Arc(c, r, th, aG, aF, new Color(1f, 0.96f, 0.9f, 0.55f), true, false);
            if (g.shown > 0.004f)
            {
                var f = new Color(fill.r, fill.g, fill.b, low ? 0.7f + 0.3f * pulse : 0.95f);
                Arc(c, r, th, aF, A0, f, true, true);
                // a faint highlight along the outer edge
                Arc(c, r + th * 0.3f, th * 0.22f, aF, A0, new Color(1f, 1f, 1f, 0.18f), false, false);
            }
        }

        void Label(Vector2 c, float r, string text, float v, float dy)
        {
            var p = Point(c, r, A0);
            Text(new Rect(p.x + 16f, p.y - 9f + dy, 70, 18), text, label);
            Text(new Rect(p.x + 16f + 58f, p.y - 9f + dy, 40, 18), Mathf.RoundToInt(Mathf.Clamp01(v) * 100f).ToString(), value);
        }

        static void Text(Rect r, string s, GUIStyle st) => Text(r, s, st, Color.white);

        static void Text(Rect r, string s, GUIStyle st, Color c)
        {
            if (string.IsNullOrEmpty(s)) return;
            var old = GUI.color;
            GUI.color = new Color(0, 0, 0, 0.55f);
            GUI.Label(new Rect(r.x + 1f, r.y + 1.5f, r.width, r.height), s, st);       // a soft drop shadow for any background
            GUI.color = new Color(0, 0, 0, 0.25f);
            GUI.Label(new Rect(r.x, r.y + 2.5f, r.width, r.height), s, st);
            GUI.color = c;
            GUI.Label(r, s, st);
            GUI.color = old;
        }

        void Styles()
        {
            if (name != null) return;
            EvoUI.Init();
            GUIStyle S(GUIStyle b, int size, FontStyle fs, float a) =>
                new GUIStyle(b) { fontSize = size, fontStyle = fs, wordWrap = false, normal = { textColor = new Color(1, 1, 1, a) } };
            name = S(EvoUI.heading, 19, FontStyle.Bold, 1f);
            line = S(EvoUI.body, 13, FontStyle.Normal, 0.95f);
            faint = S(EvoUI.body, 11, FontStyle.Normal, 0.7f);
            label = S(EvoUI.bold, 11, FontStyle.Bold, 0.85f);
            value = S(EvoUI.bold, 13, FontStyle.Bold, 1f);
        }

        // ------------------------------------------------------------ drawing (GL, GUI pixel coordinates)
        static Vector2 Point(Vector2 c, float r, float deg)
        {
            float a = deg * Mathf.Deg2Rad;
            return new Vector2(c.x + Mathf.Cos(a) * r, c.y - Mathf.Sin(a) * r);    // GUI y runs down
        }

        static void Begin()
        {
            if (mat == null)
            {
                mat = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_Cull", (int)CullMode.Off);
                mat.SetInt("_ZWrite", 0);
                mat.SetInt("_ZTest", (int)CompareFunction.Always);
            }
            GL.PushMatrix();
            mat.SetPass(0);
            GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0);        // top-left origin, like GUI
        }

        const float Feather = 1.3f;

        /// <summary>A band of the circle from angle a to b (degrees, a &lt; b), with soft edges and optional round caps.</summary>
        static void Arc(Vector2 c, float r, float th, float a, float b, Color col, bool capA, bool capB)
        {
            if (b - a < 0.01f) return;
            var clear = new Color(col.r, col.g, col.b, 0f);
            float rIn = r - th * 0.5f, rOut = r + th * 0.5f;
            int seg = Mathf.Max(2, Mathf.CeilToInt((b - a) / 1.2f));
            GL.Begin(GL.QUADS);
            for (int i = 0; i < seg; i++)
            {
                float t0 = Mathf.Lerp(a, b, i / (float)seg), t1 = Mathf.Lerp(a, b, (i + 1) / (float)seg);
                Ring(c, t0, t1, rIn - Feather, rIn, clear, col);
                Ring(c, t0, t1, rIn, rOut, col, col);
                Ring(c, t0, t1, rOut, rOut + Feather, col, clear);
            }
            GL.End();
            // round caps: half discs facing out along the arc
            if (capA) Cap(c, r, a, th * 0.5f, -1f, col);
            if (capB) Cap(c, r, b, th * 0.5f, 1f, col);
        }

        static void Ring(Vector2 c, float t0, float t1, float r0, float r1, Color c0, Color c1)
        {
            GL.Color(c0); V(Point(c, r0, t0)); V(Point(c, r0, t1));
            GL.Color(c1); V(Point(c, r1, t1)); V(Point(c, r1, t0));
        }

        /// <summary>A half disc at the arc's end at angle deg; side +1 faces toward larger angles.</summary>
        static void Cap(Vector2 c, float r, float deg, float rad, float side, Color col)
        {
            var p = Point(c, r, deg);
            var radial = (p - c).normalized;
            var along = Point(c, r, deg + side) - p; along.Normalize();
            var clear = new Color(col.r, col.g, col.b, 0f);
            const int n = 14;
            GL.Begin(GL.TRIANGLES);
            for (int i = 0; i < n; i++)
            {
                // sweep from +radial through "along" to -radial
                float u0 = Mathf.PI * i / n, u1 = Mathf.PI * (i + 1) / n;
                var d0 = radial * Mathf.Cos(u0) + along * Mathf.Sin(u0);
                var d1 = radial * Mathf.Cos(u1) + along * Mathf.Sin(u1);
                GL.Color(col); V(p); V(p + d0 * rad); V(p + d1 * rad);
                // feathered rim
                GL.Color(col); V(p + d0 * rad); V(p + d1 * rad);
                GL.Color(clear); V(p + d1 * (rad + Feather));
                GL.Color(col); V(p + d0 * rad);
                GL.Color(clear); V(p + d1 * (rad + Feather)); V(p + d0 * (rad + Feather));
            }
            GL.End();
        }

        static void V(Vector2 p) => GL.Vertex3(p.x, p.y, 0f);
    }
}
