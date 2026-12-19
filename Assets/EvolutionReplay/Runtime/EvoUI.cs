using UnityEngine;
using UnityEngine.InputSystem;

namespace EvolutionReplay
{
    /// <summary>The replay's on-screen look: sleek, flat and soft. Frosted white cards with round corners, a soft
    /// layered shadow and a faint hairline edge; flat pill buttons; chips that fill with ink when on; thin rounded
    /// meters; a dark toast for events; the rounded Fredoka font. Every colour is from EvoPalette.
    /// IMGUI draws the rounded shapes itself (GUI.DrawTexture with a border radius), so there are no textures to make.</summary>
    public static class EvoUI
    {
        public static readonly Color Ink = EvoPalette.Get(0), InkSoft = EvoPalette.Get(2), Muted = EvoPalette.Get(6),
                                     Paper = EvoPalette.Get(9), PaperDim = EvoPalette.Get(8), Sun = EvoPalette.Get(18),
                                     Teal = EvoPalette.Get(41), Coral = EvoPalette.Get(13), Leaf = EvoPalette.Get(31);
        public const float Radius = 14f;

        /// <summary>A very light fill for quiet controls (off chips, the speed readout, meter tracks).</summary>
        public static Color Wash => new Color(Ink.r, Ink.g, Ink.b, 0.06f);
        public static Color Hover => new Color(Ink.r, Ink.g, Ink.b, 0.1f);
        public static Color Hairline => new Color(Ink.r, Ink.g, Ink.b, 0.09f);

        public static GUIStyle title, heading, body, bold, small, centre, centreLight, centreSmall, centreSmallLight, caption, captionSub;
        static Font font;

        public static void Init()
        {
            if (title != null) return;
            font = Resources.Load<Font>("Fonts/Fredoka");
            GUIStyle S(int size, FontStyle st, Color c, TextAnchor a = TextAnchor.MiddleLeft) =>
                new GUIStyle(GUI.skin.label) { font = font, fontSize = size, fontStyle = st, alignment = a, wordWrap = false,
                                               padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0),
                                               normal = { textColor = c }, hover = { textColor = c } };
            title = S(22, FontStyle.Bold, Ink);
            heading = S(16, FontStyle.Bold, Ink);
            body = S(13, FontStyle.Normal, Ink);
            bold = S(13, FontStyle.Bold, Ink);
            small = S(11, FontStyle.Normal, Muted);
            small.wordWrap = true;
            centre = S(13, FontStyle.Bold, Ink, TextAnchor.MiddleCenter);
            centreLight = S(13, FontStyle.Bold, Paper, TextAnchor.MiddleCenter);
            centreSmall = S(11, FontStyle.Bold, Ink, TextAnchor.MiddleCenter);
            centreSmallLight = S(11, FontStyle.Bold, Paper, TextAnchor.MiddleCenter);
            caption = S(32, FontStyle.Bold, Paper, TextAnchor.MiddleCenter);
            captionSub = S(17, FontStyle.Normal, Paper, TextAnchor.MiddleCenter);
        }

        static bool Repaint => Event.current.type == EventType.Repaint;
        static Vector2 MousePos => Event.current.mousePosition;
        static bool MouseHeld => Mouse.current != null && Mouse.current.leftButton.isPressed;

        /// <summary>A rounded rectangle, filled (line 0) or outlined.</summary>
        public static void Round(Rect r, Color c, float radius, float line = 0f)
        {
            if (!Repaint || c.a <= 0f) return;
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, c, line, Mathf.Min(radius, Mathf.Min(r.width, r.height) * 0.5f));
        }

        /// <summary>A texture with round corners (the timeline's population graph).</summary>
        public static void Image(Rect r, Texture tex, float radius)
        {
            if (!Repaint || tex == null) return;
            GUI.DrawTexture(r, tex, ScaleMode.StretchToFill, true, 0f, Color.white, 0f, radius);
        }

        /// <summary>A soft shadow: a few faint layers spreading out and a little down, so it reads as blur.</summary>
        public static void Shadow(Rect r, float radius, float strength = 1f)
        {
            for (int i = 1; i <= 5; i++)
            {
                float s = i * 2f;
                Round(new Rect(r.x - s, r.y - s + 1f + i * 0.8f, r.width + 2 * s, r.height + 2 * s), new Color(Ink.r, Ink.g, Ink.b, 0.028f * strength), radius + s);
            }
        }

        /// <summary>A frosted white card (panels).</summary>
        public static void Card(Rect r, float radius = Radius)
        {
            Shadow(r, radius);
            Round(r, new Color(Paper.r, Paper.g, Paper.b, 0.94f), radius);
            Round(r, Hairline, radius, 1f);
        }

        /// <summary>A flat pill button; true when clicked. Darkens a touch under the mouse and when held.</summary>
        public static bool Button(Rect r, string text, Color fill, GUIStyle style = null)
        {
            bool hover = r.Contains(MousePos), down = hover && MouseHeld;
            var c = down ? Color.Lerp(fill, Ink, 0.18f) : hover ? Color.Lerp(fill, Ink, 0.08f) : fill;
            Round(r, c, r.height * 0.5f);
            GUI.Label(r, text, style ?? (Luma(fill) < 0.5f ? centreLight : centre));
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        /// <summary>A quiet round icon button (the speed arrows): no fill until the mouse is over it.</summary>
        public static bool IconButton(Rect r, string text)
        {
            bool hover = r.Contains(MousePos), down = hover && MouseHeld;
            if (hover) Round(r, down ? new Color(Ink.r, Ink.g, Ink.b, 0.16f) : Hover, r.height * 0.5f);
            GUI.Label(r, text, centre);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        /// <summary>A toggle chip: filled with ink (white text) when on, a light wash when off. Returns the new value.</summary>
        public static bool Chip(Rect r, string text, bool on)
        {
            bool hover = r.Contains(MousePos);
            var fill = on ? (hover ? Color.Lerp(Ink, Paper, 0.12f) : Ink) : (hover ? Hover : Wash);
            Round(r, fill, r.height * 0.5f);
            GUI.Label(r, text, on ? centreSmallLight : centreSmall);
            if (GUI.Button(r, GUIContent.none, GUIStyle.none)) return !on;
            return on;
        }

        /// <summary>Width a chip needs for its text.</summary>
        public static float ChipWidth(string text, float h) => centreSmall.CalcSize(new GUIContent(text)).x + h;

        /// <summary>A small rounded tag (LIVE, counts): a soft tint of its colour with the text in the full colour,
        /// or solid when asked.</summary>
        public static void Tag(Rect r, string text, Color c, bool solid = false)
        {
            Round(r, solid ? c : new Color(c.r, c.g, c.b, 0.16f), r.height * 0.5f);
            var st = solid ? (Luma(c) < 0.5f ? centreSmallLight : centreSmall) : new GUIStyle(centreSmall) { normal = { textColor = Color.Lerp(c, Ink, 0.35f) } };
            GUI.Label(r, text, st);
        }

        /// <summary>A thin rounded meter (energy, progress).</summary>
        public static void Bar(Rect r, float f, Color fill)
        {
            Round(r, Wash, r.height * 0.5f);
            f = Mathf.Clamp01(f);
            if (f > 0f) Round(new Rect(r.x, r.y, Mathf.Max(r.height, r.width * f), r.height), fill, r.height * 0.5f);
        }

        /// <summary>A round colour swatch with a thin white ring (reads on any fill).</summary>
        public static void Dot(Rect r, Color c)
        {
            Round(r, c, r.width * 0.5f);
            Round(r, new Color(Ink.r, Ink.g, Ink.b, 0.12f), r.width * 0.5f, 1f);
        }

        // ------------------------------------------------------------ text inputs: one look for every field in the game
        // A near-white box with a hairline edge (a teal ring while typing) and ink text, on any backdrop: the paper cards,
        // the dark panels and the menu alike. The styles are cut free of the skin's text field textures (background and
        // the hi-dpi scaledBackgrounds): FieldStyle starts from the label style, which has none.
        public static readonly Color FieldFill = new Color(1f, 1f, 1f, 0.94f), FieldFillFocused = Color.white;

        /// <summary>A text input style: ink text, no background of its own (InputBox draws it).</summary>
        public static GUIStyle FieldStyle(int size, bool area = false, Font f = null, int padX = 12, int padY = 10)
        {
            Init();
            // from the plain label style, never the skin's text field: that one carries its dark box images (and hi-dpi
            // copies of them) which still draw over our light box even with its backgrounds cleared
            var st = new GUIStyle(GUI.skin.label)
            {
                font = f ?? font, fontSize = size, alignment = area ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft, wordWrap = area,
                padding = new RectOffset(padX, padX, area ? padY : 0, area ? padY : 0), border = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0), clipping = TextClipping.Clip,
            };
            ClearBackgrounds(st, Ink);
            return st;
        }

        /// <summary>Strip a style's backgrounds (every state, the hi-dpi ones too) and set its text colour.</summary>
        public static void ClearBackgrounds(GUIStyle st, Color text)
        {
            foreach (var s in new[] { st.normal, st.hover, st.active, st.focused, st.onNormal, st.onHover, st.onActive, st.onFocused })
            {
                s.background = null; s.textColor = text;
#if UNITY_EDITOR
                s.scaledBackgrounds = new Texture2D[0];   // editor-only API: players have no hi-dpi skin textures
#endif
            }
        }

        /// <summary>The box behind an input: light fill, a hairline edge, a teal ring while focused. alpha fades it.</summary>
        public static void InputBox(Rect r, bool focused, float radius = 10f, float alpha = 1f)
        {
            var fill = focused ? FieldFillFocused : FieldFill; fill.a *= alpha;
            var edge = focused ? Teal : new Color(Ink.r, Ink.g, Ink.b, 0.18f); edge.a *= alpha;
            Round(r, fill, radius);
            Round(r, edge, radius, focused ? 1.5f : 1f);
        }

        static GUIStyle inputStyle, areaStyle, placeholderStyle;

        /// <summary>A text input (name: its control name, for focus): the box, the field, a placeholder while empty and
        /// unfocused. style: a FieldStyle of your own (size, font); null for the standard one.</summary>
        public static string TextInput(string name, Rect r, string value, int max, string placeholder = null, bool password = false,
                                       bool area = false, GUIStyle style = null, float radius = 10f, float alpha = 1f)
        {
            Init();
            inputStyle ??= FieldStyle(15);
            areaStyle ??= FieldStyle(15, true);
            placeholderStyle ??= new GUIStyle(body) { fontSize = 15, normal = { textColor = new Color(Ink.r, Ink.g, Ink.b, 0.38f) } };
            var st = style ?? (area ? areaStyle : inputStyle);
            value ??= "";
            bool focused = GUI.GetNameOfFocusedControl() == name;
            InputBox(r, focused, radius, alpha);
            if (value.Length == 0 && !focused && !string.IsNullOrEmpty(placeholder))
            {
                var ph = new GUIStyle(placeholderStyle) { font = st.font, fontSize = st.fontSize, alignment = st.alignment, padding = st.padding };
                ph.normal.textColor = new Color(Ink.r, Ink.g, Ink.b, 0.38f * alpha);
                GUI.Label(r, placeholder, ph);
            }
            var cc = GUI.skin.settings.cursorColor; var sc = GUI.skin.settings.selectionColor;
            GUI.skin.settings.cursorColor = Ink; GUI.skin.settings.selectionColor = new Color(Teal.r, Teal.g, Teal.b, 0.35f);
            GUI.SetNextControlName(name);
            string v = password ? GUI.PasswordField(r, value, '*', max, st) : area ? GUI.TextArea(r, value, max, st) : GUI.TextField(r, value, max, st);
            GUI.skin.settings.cursorColor = cc; GUI.skin.settings.selectionColor = sc;
            return password || area ? v : v.Replace("\n", "").Replace("\r", "").Replace("\t", "");
        }

        /// <summary>A dark rounded toast (event banners).</summary>
        public static void Toast(Rect r, string text, float alpha = 1f)
        {
            Shadow(r, r.height * 0.5f, 1.4f * alpha);
            Round(r, new Color(Ink.r, Ink.g, Ink.b, 0.92f * alpha), r.height * 0.5f);
            var old = GUI.color; GUI.color = new Color(1, 1, 1, alpha);
            GUI.Label(r, text, new GUIStyle(heading) { alignment = TextAnchor.MiddleCenter, normal = { textColor = Paper } });
            GUI.color = old;
        }

        /// <summary>Big text over the scene with a soft dark shadow under it (story captions).</summary>
        public static void Shadowed(Rect r, string text, GUIStyle style, Color fill, float alpha)
        {
            var old = GUI.color;
            for (int i = 0; i < 8; i++)
            {
                float a = i / 8f * Mathf.PI * 2f;
                GUI.color = new Color(Ink.r, Ink.g, Ink.b, alpha * 0.18f);
                GUI.Label(new Rect(r.x + Mathf.Cos(a) * 2.5f, r.y + Mathf.Sin(a) * 2.5f + 2f, r.width, r.height), text, style);
            }
            GUI.color = new Color(Ink.r, Ink.g, Ink.b, alpha * 0.35f);
            GUI.Label(new Rect(r.x, r.y + 2f, r.width, r.height), text, style);
            GUI.color = new Color(fill.r, fill.g, fill.b, alpha);
            GUI.Label(r, text, style);
            GUI.color = old;
        }

        static float Luma(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
    }
}
