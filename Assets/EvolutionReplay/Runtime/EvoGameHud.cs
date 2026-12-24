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
        public float expectT;                       // expecting: how far to the birth or the hatch (0..1)
        // close to death: how much of its lifespan is behind it (0..1, it dies of old age at 1), and how near something
        // else is to killing it (0 safe .. 1 about to die): starving, thirst, wounds, poison
        public float life, starve, thirst, wounds, poison;
        public long bittenTick = long.MinValue;     // the sim tick it was last bitten (a flash on each new one)
        public float Danger => Mathf.Max(Mathf.Max(starve, thirst), Mathf.Max(wounds, poison));
        public float Old => Mathf.Clamp01((life - 0.8f) / 0.2f);
        public readonly float[] pillars = new float[EvoJournal.PillarCount];
    }

    /// <summary>The HUD while you control an animal, in the bottom-left corner: two curved bars on the left side of a
    /// circle (135° to 225°) that fill from the bottom up, energy outer and water inner, on one white crescent that wraps
    /// just them (high contrast on any ground). Each is marked only by its icon (EvoIcons) at its bottom end: no words or
    /// numbers. The fill eases toward the real value, and a sudden loss (a bite, a call) leaves a pale "ghost" that drains
    /// slowly after it, as in fighting games. A low bar pulses. Just past the crescent's end, a round breeding indicator:
    /// a pulsing heart when ready to breed, an egg when expecting, nothing otherwise. Drawn with GL in OnGUI.</summary>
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
        GUIStyle label;
        static Material mat;

        public void Draw(HudInfo h)
        {
            if (h.id != forId) { forId = h.id; energy.shown = water.shown = -1f; lastBite = h.bittenTick; flash = 0f; }
            Styles();
            float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            if (Event.current.type == EventType.Repaint)
            {
                energy.Update(h.energy, dt); water.Update(h.water, dt);
                Vignette(h, dt);
            }

            // compact, hugging the corner
            float R = Mathf.Clamp(Screen.height * 0.14f, 92f, 150f);
            const float m = 12f, gap = 13f, thE = 14f, thW = 10f, isz = 25f, pad = 8f, bsz = 30f;
            float rW = R - thE * 0.5f - gap - thW * 0.5f;
            // both bars start and end at the same angles; each icon sits right at its bar's end, side by side (the gap
            // between the bars leaves them room)
            float dW = (isz * 0.5f + thW * 0.5f) / rW * Mathf.Rad2Deg, dE = (isz * 0.5f + thE * 0.5f) / R * Mathf.Rad2Deg;
            var iW = Point(Vector2.zero, rW, A0 + dW);
            var iE = Point(Vector2.zero, R, A0 + dE);
            // the white backing: one crescent round both bars, carrying on round the same curve to hold the breeding
            // badge at its end (a wide arc with round ends)
            float bIn = rW - thW * 0.5f - pad, bOut = R + thE * 0.5f + pad, rm = (bIn + bOut) * 0.5f, bw = bOut - bIn;
            float rr = bsz * 0.5f + 7f;                                     // the badge with its ring
            float aB = A0 + Mathf.Max(dE, dW);
            while (aB < 320f && ((Point(Vector2.zero, rm, aB) - iE).magnitude < isz * 0.5f + rr + 3f
                                 || (Point(Vector2.zero, rm, aB) - iW).magnitude < isz * 0.5f + rr + 3f)) aB += 0.5f;
            var pB = Point(Vector2.zero, rm, aB);
            float low = pB.y + bw * 0.5f;                                    // the crescent's round end, under the badge
            var c = new Vector2(m + bOut, Screen.height - m - low);

            if (Event.current.type == EventType.Repaint)
            {
                Begin();
                float t = Time.realtimeSinceStartup;
                Arc(c, rm, bw, A1, aB, new Color(1f, 1f, 1f, 0.95f), true, true);
                Bar(c, R, thE, energy, h.energy, EnergyColour(h.energy), t, A0);
                Bar(c, rW, thW, water, h.water, EvoUI.Teal, t, A0);
                GL.PopMatrix();
            }

            // each bar's icon at its end: no words, no numbers
            EvoIcons.Draw(Centred(Point(c, R, A0 + dE), isz), EvoIcons.Icon.Food);
            EvoIcons.Draw(Centred(Point(c, rW, A0 + dW), isz), EvoIcons.Icon.Water);

            // breeding, always there: a faint heart while not ready; a full, pulsing heart when ready; while expecting, a
            // little one with a ring round it filling clockwise from the top toward the birth (or the hatch)
            {
                var at = c + pB;
                bool ready = h.breedReady && !h.expecting;
                float a = h.expecting || ready ? 1f : 0.35f;
                float s = bsz * (ready ? 1f + 0.08f * Mathf.Sin(Time.realtimeSinceStartup * 4f) : 1f);
                // its own light pink disc, out to the outer edge of the progress ring: one shape,
                // no borders
                float ring = bsz * 0.5f + 5f, th = 4f, disc = 2f * (ring + th * 0.5f);
                var pink = EvoPalette.Get(60);
                EvoUI.Round(Centred(at, disc), new Color(0.98f, 0.89f, 0.92f, 1f), disc * 0.5f);
                if (h.expecting && Event.current.type == EventType.Repaint)
                {
                    Begin();
                    Arc(at, ring, th, 0f, 360f, new Color(pink.r, pink.g, pink.b, 0.25f), false, false);   // the ring's track
                    float f = Mathf.Clamp01(h.expectT);
                    if (f > 0.005f) Arc(at, ring, th, 90f - 360f * f, 90f, pink, true, true);            // filling to the birth
                    GL.PopMatrix();
                }
                EvoIcons.Draw(Centred(at, s), h.expecting ? EvoIcons.Icon.Child : EvoIcons.Icon.Breed, a);

                // the lifespan, once it's past its prime: an hourglass beside the heart, its ring the life left (draining
                // clockwise from the top, gold to coral), faint at first, then solid, then pulsing at the very end
                float show = Mathf.Clamp01((h.life - 0.6f) / 0.15f);
                if (show > 0.01f)
                {
                    var lat = at + new Vector2(disc + 8f, 0f);
                    float left = 1f - h.life, end = Mathf.Clamp01((h.life - 0.93f) / 0.07f);
                    float beat = end > 0f ? 0.5f + 0.5f * Mathf.Sin(Time.realtimeSinceStartup * 5f) : 0f;
                    float la = Mathf.Lerp(0.45f, 1f, h.Old) * show;
                    EvoUI.Round(Centred(lat, disc), new Color(0.93f, 0.91f, 0.95f, la), disc * 0.5f);
                    if (Event.current.type == EventType.Repaint)
                    {
                        Begin();
                        var lc = Color.Lerp(EvoUI.Sun, EvoUI.Coral, h.Old);
                        Arc(lat, ring, th, 0f, 360f, new Color(lc.r, lc.g, lc.b, 0.2f * la), false, false);
                        if (left > 0.003f) Arc(lat, ring, th, 90f - 360f * left, 90f, new Color(lc.r, lc.g, lc.b, la * (1f - 0.4f * beat)), true, true);
                        GL.PopMatrix();
                    }
                    EvoIcons.Draw(Centred(lat, bsz * (1f + 0.1f * beat)), EvoIcons.Icon.Age, la);
                }
            }
        }

        /// <summary>Holding Q to make a home: a ring in the middle of the screen filling clockwise from the top as the
        /// bedding comes in (f 0..1), in your kind's colour, round the home icon on a soft white disc.</summary>
        public void HoldRing(float f, Color kind, EvoIcons.Icon icon = EvoIcons.Icon.Range)
        {
            Styles();
            var c = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            const float r = 30f, th = 6f, isz = 34f;
            float pop = Mathf.Clamp01(f / 0.06f);                         // grows in as the hold turns into gathering
            float disc = 2f * (r + th * 0.5f + 4f) * (0.8f + 0.2f * pop);
            EvoUI.Round(Centred(c, disc), new Color(1f, 1f, 1f, 0.85f * pop), disc * 0.5f);
            if (Event.current.type == EventType.Repaint)
            {
                Begin();
                var col = Color.Lerp(kind, EvoUI.Teal, 0.25f); col.a = 1f;
                Arc(c, r, th, 0f, 360f, new Color(0.05f, 0.06f, 0.09f, 0.14f * pop), false, false);
                if (f > 0.003f) Arc(c, r, th, 90f - 360f * f, 90f, col, true, true);
                GL.PopMatrix();
            }
            float beat = 1f + 0.06f * Mathf.Sin(Time.realtimeSinceStartup * 9f);
            EvoIcons.Draw(Centred(c, isz * beat * (0.8f + 0.2f * pop)), icon, pop);
        }

        // ------------------------------------------------------------ the build menu (hold Q with a home: EvoPossession.Build)
        GUIStyle menuName, menuWhy, menuKey, menuWhyWrap;
        float menuOpenAt = -1f; int menuPageShown = -2;
        readonly float[] menuGrow = new float[EvoPossession.BuildCount];

        /// <summary>The build menu: the options on an arc over the middle of the screen, each its icon on a white disc
        /// with its name under it and its key (1-3) on a little tab. The one under the pointer swells and gets a ring in
        /// your kind's colour; one that can't go here is faded, its reason shown in the middle when pointed at. Sets
        /// p.menuHover from the pointer (the nearest option within reach), and p.menuClick on a click.</summary>
        public void BuildMenu(EvoPossession p, Color kind)
        {
            if (p.menuPage != menuPageShown) { menuPageShown = p.menuPage; if (menuOpenAt >= 0f) menuOpenAt = Time.realtimeSinceStartup - 0.06f; }   // a new page pops in
            string idle = p.menuPage < 0 ? "Point at a group" : "Point at one, let go of Q";
            p.menuHover = Radial(p.BuildMenuOpen, ref menuOpenAt, menuGrow, p.menuIcons, p.menuNames, p.menuAbout, p.menuSlotLock, kind,
                                 null, idle, out bool click, -1, false);
            if (click) p.menuClick = p.menuHover;
        }

        float orderOpenAt = -1f;
        readonly float[] orderGrow = new float[4];
        /// <summary>The tribe's orders (hold V): the same ring as the build menu, the one in force marked.</summary>
        public void OrderMenu(EvoPossession p, Color kind)
        {
            for (int i = 0; i < p.orderLock.Length; i++) p.orderLock[i] = null;
            p.orderHover = Radial(p.OrderMenuOpen, ref orderOpenAt, orderGrow, EvoPossession.OrderIcons, EvoTribes.OrderNames,
                                  EvoTribes.OrderAbout, p.orderLock, kind, "let go of V to order", "Point at an order, let go of V  ·  or press 1-4", out bool click,
                                  p.tribes.order);
            if (click) p.orderClick = p.orderHover;
        }

        /// <summary>A ring of options over the middle of the screen (an arc above it): each its icon on a white disc, its
        /// name under it and its key on a little tab. The one under the pointer swells and gets a ring in your kind's
        /// colour; a locked one (locks[i] != null) is faded and shows why in the middle; `current` gets a dot. Returns the
        /// option under the pointer (-1 none); `clicked` when it was clicked.</summary>
        int Radial(bool isOpen, ref float openAt, float[] grow, EvoIcons.Icon[] icons, string[] names, string[] about, string[] locks,
                   Color kind, string pickHint, string idleHint, out bool clicked, int current = -1, bool labels = true)
        {
            clicked = false;
            Styles();
            if (menuName == null)
            {
                menuName = new GUIStyle(EvoUI.bold) { fontSize = 15, alignment = TextAnchor.MiddleCenter, wordWrap = false, normal = { textColor = Color.white } };
                menuWhy = new GUIStyle(EvoUI.bold) { fontSize = 13, alignment = TextAnchor.MiddleCenter, wordWrap = false, normal = { textColor = Color.white } };
                menuKey = new GUIStyle(EvoUI.bold) { fontSize = 11, alignment = TextAnchor.MiddleCenter, wordWrap = false, normal = { textColor = EvoUI.Ink } };
            }
            if (!isOpen) { openAt = -1f; return -1; }
            float now = Time.realtimeSinceStartup;
            if (openAt < 0f) { openAt = now; for (int i = 0; i < grow.Length; i++) grow[i] = 0f; }
            float open = Ease01((now - openAt) / 0.18f);
            var c = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            int n = icons.Length;
            bool ring = n > 6;                                         // many: a whole ring round the middle, not an arc over it
            float R = Mathf.Clamp(Screen.height * (ring ? 0.24f : 0.16f), ring ? 170f : 105f, ring ? 230f : 150f) * Mathf.Lerp(0.7f, 1f, open);
            float disc = ring ? 60f : 70f, isz = ring ? 48f : 58f;
            float span = n <= 3 ? 104f : 132f;                         // the arc they sit on (degrees), centred on the top

            var at = new Vector2[n];
            for (int i = 0; i < n; i++) at[i] = ring ? Point(c, R, 90f - 360f * i / n) : Point(c, R, 90f + span * 0.5f - span * i / Mathf.Max(1, n - 1));

            var mp = Event.current.mousePosition;
            int hover = -1; float best = disc * 0.5f + 30f;
            for (int i = 0; i < n; i++) { float d = (mp - at[i]).magnitude; if (d < best) { best = d; hover = i; } }
            if (hover >= 0 && Event.current.type == EventType.MouseDown && Event.current.button == 0) { clicked = true; Event.current.Use(); }

            float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            if (Event.current.type == EventType.Repaint)
                for (int i = 0; i < n; i++) grow[i] = Mathf.MoveTowards(grow[i], i == hover ? 1f : 0f, dt * 8f);

            if (ring) EvoUI.Round(Centred(c, R * 2f + disc * 2.2f), new Color(0.05f, 0.06f, 0.09f, 0.32f * open), R + disc * 1.1f);
            else EvoUI.Round(Centred(c + new Vector2(0f, -R * 0.45f), R * 2f + disc * 1.6f), new Color(0.05f, 0.06f, 0.09f, 0.28f * open), R + disc * 0.8f);
            for (int i = 0; i < n; i++)
            {
                bool locked = locks[i] != null;
                float g = grow[i], a = open * (locked ? 0.45f : 1f);
                float d = disc * (1f + 0.14f * g);
                EvoUI.Round(Centred(at[i], d), new Color(1f, 1f, 1f, (locked ? 0.7f : 0.96f) * open), d * 0.5f);
                if ((g > 0.01f || i == current) && Event.current.type == EventType.Repaint)
                {
                    Begin();
                    var col = locked ? new Color(0.6f, 0.6f, 0.65f, 1f) : Color.Lerp(kind, EvoUI.Teal, 0.25f);
                    col.a = Mathf.Max(g, i == current ? 0.55f : 0f) * open;
                    Arc(at[i], d * 0.5f + 4f, 5f, 0f, 360f, col, false, false);
                    GL.PopMatrix();
                }
                EvoIcons.Draw(Centred(at[i], isz * (1f + 0.14f * g)), icons[i], a);
                var kp = at[i] + new Vector2(d * 0.36f, d * 0.36f);
                EvoUI.Round(Centred(kp, 20f), new Color(1f, 1f, 1f, open), 10f);
                var oc = GUI.color; GUI.color = new Color(1f, 1f, 1f, a);
                GUI.Label(Centred(kp, 20f), EvoPossession.BuildKey(i), menuKey);
                GUI.color = oc;
                if (labels) EvoUI.Shadowed(new Rect(at[i].x - 80f, at[i].y + d * 0.5f + 4f, 160f, 22f), names[i] + (i == current ? "  ·  now" : ""), menuName, Color.white, a);
            }

            string mid; Color mc = Color.white;
            if (!labels)
            {   // unlabelled: the one pointed at gets its name over the line about it (or why not here)
                if (hover >= 0) EvoUI.Shadowed(new Rect(c.x - 200f, c.y - 18f, 400f, 24f), names[hover], menuName, Color.white, open);
                if (hover >= 0 && locks[hover] != null) { mid = locks[hover]; mc = new Color(1f, 0.82f, 0.74f); }
                else mid = hover >= 0 ? about[hover] : idleHint;
                EvoUI.Shadowed(new Rect(c.x - 260f, c.y + 10f, 520f, 22f), mid, menuWhy, mc, open);
                return hover;
            }
            if (hover >= 0 && locks[hover] != null) { mid = locks[hover]; mc = new Color(1f, 0.82f, 0.74f); }
            else if (hover >= 0) mid = about[hover] + "  ·  " + pickHint;
            else mid = idleHint;
            if (ring)
            {   // in the middle of the ring: the one pointed at, big, then what it does (or why not)
                if (hover >= 0) EvoUI.Shadowed(new Rect(c.x - 160f, c.y - 26f, 320f, 24f), names[hover], menuName, Color.white, open);
                EvoUI.Shadowed(new Rect(c.x - R + 30f, c.y + 2f, 2f * R - 60f, 44f), mid, menuWhyWrap ??= new GUIStyle(menuWhy) { wordWrap = true }, mc, open);
            }
            else EvoUI.Shadowed(new Rect(c.x - 260f, c.y + 10f, 520f, 22f), mid, menuWhy, mc, open);
            return hover;
        }

        static float Ease01(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

        // ------------------------------------------------------------ close to death
        long lastBite;
        float flash, beatPh;

        /// <summary>Close to death, the edges of the screen close in. Something killing it (starving, thirst, wounds,
        /// poison: HudInfo.Danger) brings in a red border that throbs like a heartbeat, quicker and deeper the nearer the
        /// end; a bite flashes it. Old age dims the edges instead, slowly, darker as the lifespan runs out.</summary>
        void Vignette(HudInfo h, float dt)
        {
            if (h.bittenTick != lastBite) { if (h.bittenTick > lastBite) flash = 1f; lastBite = h.bittenTick; }
            flash = Mathf.Max(0f, flash - dt * 2.5f);
            float d = h.Danger, old = h.Old;
            if (d < 0.01f && old < 0.01f && flash <= 0f) return;
            beatPh += dt * Mathf.Lerp(1.1f, 2.4f, d);                  // beats per second
            float p = Mathf.Repeat(beatPh, 1f);
            float beat = Mathf.Max(Mathf.Exp(-Sq((p - 0.06f) / 0.06f)), 0.65f * Mathf.Exp(-Sq((p - 0.27f) / 0.06f)));   // lub-dub
            float side = Mathf.Min(Screen.width, Screen.height);
            Begin();
            GL.Begin(GL.QUADS);
            if (old > 0.01f)
            {
                float breathe = 0.85f + 0.15f * Mathf.Sin(Time.realtimeSinceStartup * 0.9f);
                Border(side * Mathf.Lerp(0.08f, 0.2f, old), new Color(0.09f, 0.07f, 0.12f, 0.55f * old * breathe));
            }
            if (d > 0.01f || flash > 0f)
            {
                float a = Mathf.Clamp01(d * (0.3f + 0.35f * beat) + 0.4f * flash);
                float w = side * (Mathf.Lerp(0.07f, 0.17f, d) + 0.03f * beat * d + 0.04f * flash);
                Border(w, new Color(0.78f, 0.06f, 0.1f, a));
            }
            GL.End();
            GL.PopMatrix();
        }

        static float Sq(float x) => x * x;

        /// <summary>A band round the screen's edge, `w` pixels deep, from the colour at the edge to clear (inside GL.QUADS).</summary>
        static void Border(float w, Color c)
        {
            float W = Screen.width, H = Screen.height;
            var clear = new Color(c.r, c.g, c.b, 0f);
            // the edge's corners and the inner rectangle's; each side is a trapezoid between them
            Vector2 o0 = new Vector2(0, 0), o1 = new Vector2(W, 0), o2 = new Vector2(W, H), o3 = new Vector2(0, H);
            Vector2 i0 = new Vector2(w, w), i1 = new Vector2(W - w, w), i2 = new Vector2(W - w, H - w), i3 = new Vector2(w, H - w);
            void Side(Vector2 a, Vector2 b, Vector2 bi, Vector2 ai)
            {
                GL.Color(c); V(a); V(b);
                GL.Color(clear); V(bi); V(ai);
            }
            Side(o0, o1, i1, i0); Side(o1, o2, i2, i1); Side(o2, o3, i3, i2); Side(o3, o0, i0, i3);
        }

        static Rect Centred(Vector2 p, float s) => new Rect(p.x - s * 0.5f, p.y - s * 0.5f, s, s);

        /// <summary>The den's scent: motes in the den's colour curl out from you (at `from`, screen pixels) in a widening
        /// spiral along `dir` (screen direction to the den), thicker and brighter the closer you are (near 0..1). At the den
        /// (`home`) they gather into a slow ring round you instead, with the creator's key under it.</summary>
        public void Scent(Vector2 from, Vector2 dir, float near, Color col, bool home, string prompt)
        {
            Styles();
            float t = Time.realtimeSinceStartup;
            const int N = 46;
            if (Event.current.type == EventType.Repaint)
            {
                Begin();
                GL.Begin(GL.TRIANGLES);
                if (home)
                {
                    for (int i = 0; i < N; i++)
                    {
                        float f = i / (float)N, a = (f + t * 0.06f) * Mathf.PI * 2f;
                        float r = 64f + 10f * Mathf.Sin(t * 1.3f + i * 2.1f) + 6f * Mathf.Sin(a * 3f + t);
                        var p = from + new Vector2(Mathf.Cos(a), Mathf.Sin(a) * 0.55f) * r;      // a flat ring: it lies on the ground
                        float al = 0.35f + 0.35f * Mathf.Sin(t * 2f + i * 1.7f);
                        Mote(p, 2.5f + 1.5f * Mathf.Sin(i * 3.3f + t), Tint(col, i), al);
                    }
                }
                else if (dir.sqrMagnitude > 1e-4f)
                {
                    dir.Normalize();
                    var side = new Vector2(-dir.y, dir.x);
                    int n = Mathf.RoundToInt(Mathf.Lerp(16, N, near));
                    float len = Mathf.Lerp(110f, 190f, near);
                    for (int i = 0; i < n; i++)
                    {
                        float f = Mathf.Repeat(t * 0.32f + i / (float)n + 0.37f * Mathf.Sin(i * 7.1f), 1f);   // each mote's way along
                        float curl = f * Mathf.PI * 2f * 1.4f + i * 0.9f + t * 1.8f;
                        float amp = 6f + 26f * f;                                                             // the spiral widens as it goes
                        var p = from + dir * (28f + len * f) + side * Mathf.Sin(curl) * amp + dir * Mathf.Cos(curl) * amp * 0.35f;
                        float al = Mathf.Sin(f * Mathf.PI) * Mathf.Lerp(0.35f, 0.85f, near);
                        Mote(p, Mathf.Lerp(2f, 4.5f, 1f - f) + near, Tint(col, i), al);
                    }
                }
                GL.End();
                GL.PopMatrix();
            }
            if (home && !string.IsNullOrEmpty(prompt))
            {
                var st = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter, fontSize = 13 };
                Text(new Rect(from.x - 160, from.y + 52, 320, 22), prompt, st);
            }
        }

        static Color Tint(Color c, int i)
        {
            // a little drift in hue and lightness from mote to mote, so the stream shimmers
            Color.RGBToHSV(c, out float h, out float s, out float v);
            h = Mathf.Repeat(h + 0.04f * Mathf.Sin(i * 1.93f), 1f);
            return Color.HSVToRGB(h, Mathf.Clamp01(s * 0.85f + 0.1f), Mathf.Clamp01(v * 0.5f + 0.55f));
        }

        /// <summary>A soft round dot (inside a GL.TRIANGLES block).</summary>
        static void Mote(Vector2 p, float r, Color c, float a)
        {
            if (a <= 0.01f) return;
            var core = new Color(c.r, c.g, c.b, a);
            var clear = new Color(c.r, c.g, c.b, 0f);
            const int seg = 10;
            for (int k = 0; k < seg; k++)
            {
                float a0 = k * Mathf.PI * 2f / seg, a1 = (k + 1) * Mathf.PI * 2f / seg;
                var d0 = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)); var d1 = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1));
                GL.Color(core); V(p); V(p + d0 * r); V(p + d1 * r);
                // halo ring out to 2.4 r
                GL.Color(core); V(p + d0 * r); V(p + d1 * r);
                GL.Color(clear); V(p + d1 * r * 2.4f);
                GL.Color(core); V(p + d0 * r);
                GL.Color(clear); V(p + d1 * r * 2.4f); V(p + d0 * r * 2.4f);
            }
        }

        /// <summary>The four pillars as small rings (filled clockwise from the top), each round its icon (EvoIcons); the
        /// fourth, still to come, greyed with its initial.</summary>
        public void Pillars(Vector2 at, float[] fill)
        {
            Styles();
            const float r = 15f, th = 4f, step = 40f;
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
                float ins = th * 0.5f + 1.5f;
                if (EvoIcons.ForPillar(p, out var icon) && EvoIcons.Draw(new Rect(rc.x + ins, rc.y + ins, rc.width - 2 * ins, rc.height - 2 * ins), icon)) continue;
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

        /// <summary>One bar from its bottom end (a0) up to A1, filled from the bottom.</summary>
        void Bar(Vector2 c, float r, float th, Gauge g, float real, Color fill, float t, float a0)
        {
            bool low = real < Low;
            float pulse = low ? 0.5f + 0.5f * Mathf.Sin(t * 7f) : 0f;
            // the see-through track (a coral tint when it's running out)
            var track = Color.Lerp(new Color(0.05f, 0.06f, 0.09f, 0.12f), new Color(EvoUI.Coral.r, EvoUI.Coral.g, EvoUI.Coral.b, 0.4f), pulse * 0.6f);
            Arc(c, r, th + 4f, A1, a0, track, true, true);
            float aF = Mathf.Lerp(a0, A1, Mathf.Clamp01(g.shown)), aG = Mathf.Lerp(a0, A1, Mathf.Clamp01(g.ghost));
            if (aG < aF - 0.2f) Arc(c, r, th, aG, aF, new Color(fill.r, fill.g, fill.b, 0.35f), true, false);   // the ghost: a pale trail of what was lost
            if (g.shown > 0.004f)
                Arc(c, r, th, aF, a0, new Color(fill.r, fill.g, fill.b, low ? 0.7f + 0.3f * pulse : 1f), true, true);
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
            if (label != null) return;
            EvoUI.Init();
            GUIStyle S(GUIStyle b, int size, FontStyle fs, float a) =>
                new GUIStyle(b) { fontSize = size, fontStyle = fs, wordWrap = false, normal = { textColor = new Color(1, 1, 1, a) } };
            label = S(EvoUI.bold, 11, FontStyle.Bold, 0.85f);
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
