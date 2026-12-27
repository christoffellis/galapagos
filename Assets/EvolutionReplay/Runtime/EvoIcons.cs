using System;
using System.IO;
using UnityEngine;
using Unity.VectorGraphics;

namespace EvolutionReplay
{
    /// <summary>The game's icons: water, food, the three journal pillars (Social, Hands, Range), and breeding (a heart:
    /// ready; a little one: expecting), and the lifespan (an hourglass, once it is getting old), and the build menu's three (a nest, a hearth, a larder: EvoPossession.Build), and the tribe's orders (EvoPossession.Tribe). Each is a thick rounded line in one colour on a white disc (StreamingAssets/EvolutionReplay/Icons), so it reads on any ground or sky. They're parsed and
    /// tessellated with Unity's vector graphics module and filled on the CPU (4x supersampled, mipmapped) into a texture
    /// once, the first time each is drawn: no importer settings or vector shaders involved, so the .svg files are the
    /// source to edit.</summary>
    public static class EvoIcons
    {
        public enum Icon { Water, Food, Social, Hands, Range, Breed, Child, Age, BuildNest, BuildHearth, BuildLarder, OrderFree, OrderFollow, OrderGather, OrderGuard, OrderRaid,
                           BuildWindbreak, BuildRack, BuildGrove, BuildPen, BuildWeir, BuildWorkshop, BuildMarker, BuildGranary, BuildLocked, BuildUnknown, BuildBack, BuildTorch, BuildOutpost, BuildPath, BuildAxe, BuildHammer,
                           TownArrange, TownHut, TownMidden, TownWood, TownEdit, TurnRight, TurnLeft, Undo, Redo, Sun, Trash, Tick, More, UiMove, UiPath, UiTorch, UiPen, UiWindbreak, UiAxe, StyleLocal, StyleGrass, StyleReed, StyleLeaf, StyleHide, StyleBark, StyleStone, StyleMud,
                           ShapeBox, ShapeRound, ShapePosts, ShapeDome, ShapeCone, ShapePyramid, ShapeGable, ShapeArch, ShapeSlope, UiDoor, UiWindow, UiCopy }
        static readonly string[] Files = { "water", "food", "social", "hands", "range", "breed", "child", "age", "build_nest", "build_hearth", "build_larder", "order_free", "order_follow", "order_gather", "order_guard", "order_raid",
            "build_windbreak", "build_rack", "build_grove", "build_pen", "build_weir", "build_workshop", "build_marker", "build_granary", "build_locked", "build_unknown", "build_back", "build_torch", "build_outpost", "build_path", "build_axe", "build_hammer",
            "town_arrange", "town_hut", "town_midden", "town_wood", "town_edit", "ui_turn_right", "ui_turn_left", "ui_undo", "ui_redo", "ui_sun", "ui_trash", "ui_tick", "ui_more", "ui_move", "ui_path", "ui_torch", "ui_pen", "ui_windbreak", "ui_axe", "style_local", "style_grass", "style_reed", "style_leaf", "style_hide", "style_bark", "style_stone", "style_mud",
            "ui_shape_box", "ui_shape_round", "ui_shape_posts", "ui_shape_dome", "ui_shape_cone", "ui_shape_pyramid", "ui_shape_gable", "ui_shape_arch", "ui_shape_slope", "ui_door", "ui_window", "ui_copy" };
        static readonly Texture2D[] tex = new Texture2D[Files.Length];
        static readonly bool[] tried = new bool[Files.Length];
        /// <summary>Texture size (pixels); the HUD draws them smaller, through the mipmaps.</summary>
        public const int Size = 128;
        const int SS = 4;                                 // supersampling per axis

        public static Texture2D Get(Icon i)
        {
            int k = (int)i;
            if (!tried[k])
            {
                tried[k] = true;
                try { tex[k] = Load(Files[k]); }
                catch (Exception e) { Debug.LogWarning($"EvoIcons: couldn't load {Files[k]}.svg: {e.Message}"); }
            }
            return tex[k];
        }

        /// <summary>A journal pillar's icon (none for the fourth, still to come).</summary>
        public static bool ForPillar(int p, out Icon i)
        {
            i = p == 0 ? Icon.Social : p == 1 ? Icon.Hands : Icon.Range;
            return p >= 0 && p <= 2;
        }

        /// <summary>Draw an icon into a GUI rect (call in OnGUI). False if it couldn't be loaded.</summary>
        public static bool Draw(Rect r, Icon i, float alpha = 1f)
        {
            var t = Get(i);
            if (t == null) return false;
            if (Event.current == null || Event.current.type == EventType.Repaint)
                GUI.DrawTexture(r, t, ScaleMode.ScaleToFit, true, 0f, new Color(1f, 1f, 1f, alpha), 0f, 0f);
            return true;
        }

        /// <summary>A white glyph (the ui_ icons) tinted `c`.</summary>
        public static void Glyph(Rect r, Icon i, Color c)
        {
            var t = Get(i);
            if (t != null && Event.current.type == EventType.Repaint) GUI.DrawTexture(r, t, ScaleMode.ScaleToFit, true, 0f, c, 0f, 0f);
        }

        static Texture2D Load(string name)
        {
            string path = Path.Combine(Application.streamingAssetsPath, "EvolutionReplay", "Icons", name + ".svg");
            return Rasterize(File.ReadAllText(path), Size, "Evo icon " + name);
        }

        /// <summary>An SVG (solid fills and strokes) as a texture, size x size.</summary>
        public static Texture2D Rasterize(string svg, int size, string name)
        {
            var info = SVGParser.ImportSVG(new StringReader(svg), ViewportOptions.PreserveViewport);
            var opt = new VectorUtils.TessellationOptions { StepDistance = 100f, MaxCordDeviation = 0.02f, MaxTanAngleDeviation = 0.02f, SamplingStepSize = 0.01f };
            var geoms = VectorUtils.TessellateScene(info.Scene, opt);
            var vp = info.SceneViewport;
            if (vp.width <= 0f || vp.height <= 0f) vp = new Rect(0, 0, 64, 64);

            // fill every triangle, in order, into a supersampled premultiplied buffer (hard edges: the downsample smooths them)
            int N = size * SS;
            var buf = new Color[N * N];
            foreach (var g in geoms)
            {
                var c = g.Color;
                if (c.a <= 0f) continue;
                var pm = new Color(c.r * c.a, c.g * c.a, c.b * c.a, c.a);
                var v = g.Vertices; var idx = g.Indices;
                var px = new Vector2[v.Length];
                for (int i = 0; i < v.Length; i++)
                {
                    var p = g.WorldTransform.MultiplyPoint(v[i]);
                    px[i] = new Vector2((p.x - vp.x) / vp.width * N, (p.y - vp.y) / vp.height * N);   // y down, like the SVG
                }
                for (int t = 0; t + 2 < idx.Length; t += 3) Fill(buf, N, px[idx[t]], px[idx[t + 1]], px[idx[t + 2]], pm);
            }

            // downsample, back to straight alpha; clear pixels keep the badge's white so mip edges don't darken
            var outp = new Color32[size * size];
            float inv = 1f / (SS * SS);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float r = 0, gg = 0, b = 0, a = 0;
                    for (int sy = 0; sy < SS; sy++)
                        for (int sx = 0; sx < SS; sx++)
                        {
                            var s = buf[(y * SS + sy) * N + x * SS + sx];
                            r += s.r; gg += s.g; b += s.b; a += s.a;
                        }
                    a *= inv;
                    Color o = a > 1e-4f ? new Color(r * inv / a, gg * inv / a, b * inv / a, a) : new Color(1f, 1f, 1f, 0f);
                    outp[(size - 1 - y) * size + x] = o;                  // texture rows run bottom-up
                }
            var tx = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, hideFlags = HideFlags.DontSave };
            tx.SetPixels32(outp);
            tx.Apply(true, true);
            return tx;
        }

        /// <summary>Composite one triangle (premultiplied colour) over the buffer, sampling pixel centres.</summary>
        static void Fill(Color[] buf, int N, Vector2 a, Vector2 b, Vector2 c, Color pm)
        {
            float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
            if (Mathf.Abs(area) < 1e-6f) return;
            float s = Mathf.Sign(area);
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)))), x1 = Mathf.Min(N - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y)))), y1 = Mathf.Min(N - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));
            float k = 1f - pm.a;
            for (int y = y0; y <= y1; y++)
            {
                float py = y + 0.5f;
                for (int x = x0; x <= x1; x++)
                {
                    float qx = x + 0.5f;
                    float w0 = ((b.x - a.x) * (py - a.y) - (b.y - a.y) * (qx - a.x)) * s;
                    if (w0 < 0f) continue;
                    float w1 = ((c.x - b.x) * (py - b.y) - (c.y - b.y) * (qx - b.x)) * s;
                    if (w1 < 0f) continue;
                    float w2 = ((a.x - c.x) * (py - c.y) - (a.y - c.y) * (qx - c.x)) * s;
                    if (w2 < 0f) continue;
                    int i = y * N + x;
                    var d = buf[i];
                    buf[i] = new Color(pm.r + d.r * k, pm.g + d.g * k, pm.b + d.b * k, pm.a + d.a * k);
                }
            }
        }
    }
}
