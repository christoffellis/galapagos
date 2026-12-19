using System.Collections.Generic;
using EvolutionReplay.Pond.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Pond
{
    /// <summary>The diagram view (M): the pool as a flat, top-down explainer, for showing what the sim does rather than how
    /// it looks (a video's whiteboard). An orthographic camera straight down, no lighting, fog or post; on paper:
    ///  - the water as a depth map: a band and a contour every 10 cm, a strong shoreline that moves with the tide, dry
    ///    rock grey and dry sand beige (the rocks are the floor's own bumps, so they read as they are: islands, shallows);
    ///  - chalk seeps; plants as a muted dot per leaf where it hangs (eaten down: a hollow ring);
    ///  - creatures as bold pointed eggs facing the way they swim, in their species' colour, a dot at the head for the
    ///    diet (green plant eater .. red meat eater), drawn larger than life (glyphScale, said on screen); the player
    ///    ringed in gold; eggs, carcasses, plankton;
    ///  - a legend card (clock, tide, counts, species, symbols, overlays with a line saying what each shows) and a scale bar.
    /// Overlays (keys 1-4): senses (one creature's sight and touch, and what it is going for), the current, the calcium
    /// in the sand, trails. Three draws a frame (the depth map, shapes, text), one shader (Hidden/Evolution/PondDiagram).
    /// Sizes are in points of a 720-line screen (pt), so it reads the same at any resolution.</summary>
    public sealed class PondDiagram : System.IDisposable
    {
        const float S = PondBody.Scale;
        const float Y = 200f;                          // the drawing plane (world y), far above the pool
        const float Lines = 720f;                      // the screen is this many points tall
        readonly PondSim sim;
        readonly Material mapMat, shapeMat, textMat;
        readonly Font font;
        readonly Mesh shapes, text, map;
        readonly List<Vector3> v = new List<Vector3>(); readonly List<Color> c = new List<Color>();
        readonly List<Vector4> uv = new List<Vector4>(); readonly List<int> t = new List<int>();
        readonly List<Vector3> tv = new List<Vector3>(); readonly List<Color> tc = new List<Color>();
        readonly List<Vector4> tuv = new List<Vector4>(); readonly List<int> tt = new List<int>();

        public bool senses = true, current, sediment, trails, inset = true, graph = true;
        /// <summary>Set by the director before Draw: the speed chip lit (PondDirector.Speeds index; 0 = paused) and the
        /// population history (per species, sampled every few hundred ticks).</summary>
        public int speedIndex = 1;
        /// <summary>Map features shown (click their row in the legend): leaves, eggs, carcasses, plankton, sea visitors,
        /// seeps, the depth bands. And species hidden (click their row).</summary>
        public readonly bool[] show = { true, true, true, true, true, true, true };
        public const int FLeaves = 0, FEggs = 1, FCarcass = 2, FPlankton = 3, FVisitors = 4, FSeeps = 5, FDepth = 6;
        public readonly HashSet<int> hiddenSpecies = new HashSet<int>();
        bool Hidden(Creature cr) => hiddenSpecies.Contains(cr.species) || (cr.visitor && !show[FVisitors]);
        public float[] speeds = { 0, 0.5f, 1, 2, 4, 8, 16, 32 };
        public List<(long tick, Dictionary<int, int> counts)> history;
        // the clickable chips (points, from the bottom left): overlays 0-5, speeds 100 + index
        readonly List<(float x0, float y0, float x1, float y1, int act)> hits = new List<(float, float, float, float, int)>();

        /// <summary>The diet threshold being dragged (0 bites, 1 carcasses, 2 full jaw, 3 no plants), or -1; the bar's ends (points).</summary>
        public int dragTick = -1;
        float barX0, barX1 = 1f;

        /// <summary>Moves the dragged threshold to the diet under the pointer: the sim's rule (PondConfig) changes on the spot.</summary>
        public void DragTick(Camera cam, Vector2 px)
        {
            float x = px.x / Mathf.Max(1, cam.pixelWidth) * ScreenWpt;
            float d = Mathf.Clamp(Mathf.InverseLerp(barX0, barX1, x), 0.01f, 0.99f);
            float gc = Mathf.Max(0.05f, PondGenome.GutCurve);
            var cfg = sim.cfg;
            switch (dragTick)
            {
                case 0: cfg.attackMinMeat = Mathf.Pow(d, gc); break;
                case 1: cfg.carrionMinMeat = Mathf.Pow(d, gc); break;
                case 2: cfg.jawFull = Mathf.Max(0.02f, Mathf.Pow(d, gc)); break;
                case 3: cfg.plantMinGain = Mathf.Pow(1f - d, gc); break;
            }
        }

        /// <summary>The chip under a screen position (pixels), or -1.</summary>
        public int Hit(Camera cam, Vector2 px)
        {
            float x = px.x / Mathf.Max(1, cam.pixelWidth) * ScreenWpt, y = px.y / Mathf.Max(1, cam.pixelHeight) * Lines;
            foreach (var h in hits) if (x >= h.x0 && x <= h.x1 && y >= h.y0 && y <= h.y1) return h.act;
            return -1;
        }
        /// <summary>Creatures are drawn this many times life size (else a 3 cm tadpole is a few pixels); said on screen.</summary>
        public float glyphScale = 2.5f;
        /// <summary>Whose senses to show (a creature id); -1: the player in the game, else the busiest hunter.</summary>
        public int focusId = -1;

        public static readonly Color Paper = new Color(0.965f, 0.945f, 0.9f), Ink = new Color(0.16f, 0.2f, 0.24f),
                                     InkSoft = new Color(0.33f, 0.37f, 0.41f), OffC = new Color(0.33f, 0.37f, 0.41f, 0.4f), ChipOff = new Color(0.925f, 0.92f, 0.905f), Card = new Color(1f, 0.995f, 0.98f);
        static readonly Color Gold = new Color(0.98f, 0.7f, 0.12f), Hunt = new Color(0.85f, 0.22f, 0.18f), Graze = new Color(0.5f, 0.8f, 0.16f), Omni = new Color(0.97f, 0.7f, 0.14f);
        static readonly Color SightC = new Color(0.85f, 0.62f, 0.05f), TouchC = new Color(0.2f, 0.42f, 0.85f), MateC = new Color(0.85f, 0.3f, 0.65f);
        static readonly Color Chalk = new Color(1f, 1f, 0.98f), EggC = new Color(0.99f, 0.92f, 0.62f),
                              Carcass = new Color(0.52f, 0.36f, 0.3f), PlanktonC = new Color(0.45f, 0.7f, 0.35f), CalciumC = new Color(0.86f, 0.12f, 0.58f),
                              CurrentC = new Color(0.12f, 0.36f, 0.56f);
        static readonly Color WaterShallow = new Color(0.82f, 0.93f, 0.93f), WaterDeep = new Color(0.45f, 0.7f, 0.8f),
                              Sand = new Color(0.93f, 0.87f, 0.72f), RockC = new Color(0.76f, 0.75f, 0.72f);
        /// <summary>The plant kinds' leaf colours: muted, so the creatures stand out against them.</summary>
        public static readonly Color[] KindC = { new Color(0.52f, 0.56f, 0.3f), new Color(0.26f, 0.5f, 0.38f), new Color(0.38f, 0.6f, 0.34f), new Color(0.24f, 0.46f, 0.46f) };

        // the camera's frame (set each Draw)
        float pt;                                      // world units a point
        Vector3 camPos; float ortho, aspect;
        float ScreenWpt => Lines * aspect;             // the screen's width in points

        // trails: each creature's last positions, sampled every few ticks
        sealed class Trail { public readonly Vector2[] p = new Vector2[TrailN]; public int n, head; public long seen; }
        const int TrailN = 60, TrailEvery = 15;
        readonly Dictionary<int, Trail> trailBy = new Dictionary<int, Trail>();
        long lastTrailTick = -1;
        float lastWater = float.NaN;
        // the depth map's grid
        float[] floorH, rockK; float mapX1;

        public bool Available => shapeMat != null;

        public PondDiagram(PondSim sim, Shader shader = null)
        {
            this.sim = sim;
            if (shader == null) shader = Shader.Find("Hidden/Evolution/PondDiagram");
            if (shader == null || !shader.isSupported) return;
            mapMat = new Material(shader) { renderQueue = 3000 };
            mapMat.SetColor("_Shallow", WaterShallow); mapMat.SetColor("_Deep", WaterDeep);
            mapMat.SetColor("_Land", Sand); mapMat.SetColor("_Rock", RockC);
            shapeMat = new Material(shader) { renderQueue = 3001 };
            textMat = new Material(shader) { renderQueue = 3002 };
            font = Resources.Load<Font>("Fonts/Fredoka");
            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            shapes = new Mesh { name = "Pond Diagram", indexFormat = IndexFormat.UInt32 }; shapes.MarkDynamic();
            text = new Mesh { name = "Pond Diagram Text", indexFormat = IndexFormat.UInt32 }; text.MarkDynamic();
            map = new Mesh { name = "Pond Diagram Map", indexFormat = IndexFormat.UInt32 };
            BuildMap();
        }

        // ------------------------------------------------------------------ the camera

        // the map's share of the screen (the legend card takes the left, a strip under it the scale bar)
        const float MapU0 = 0.3f, MapU1 = 0.985f, MapV0 = 0.085f, MapV1 = 0.975f;

        /// <summary>Points the camera straight down, orthographic, framing the pool to the right of the legend.</summary>
        public void Frame(Camera cam)
        {
            float W = sim.cfg.width;
            float x0 = 0f, x1 = mapX1, z0 = 0f, z1 = W;
            aspect = Mathf.Max(0.5f, cam.aspect);
            float needH = (z1 - z0) * S / (MapV1 - MapV0);
            float needW = (x1 - x0) * S / ((MapU1 - MapU0) * aspect);
            float H = Mathf.Max(needH, needW);                       // the screen's height in world units
            ortho = H * 0.5f;
            float cu = (MapU0 + MapU1) * 0.5f, cv = (MapV0 + MapV1) * 0.5f;
            var cc = new Vector2((x0 + x1) * 0.5f * S, (z0 + z1) * 0.5f * S);
            camPos = new Vector3(cc.x - (cu - 0.5f) * H * aspect, Y + 100f, cc.y - (cv - 0.5f) * H);
            cam.orthographic = true;
            cam.orthographicSize = ortho;
            cam.transform.SetPositionAndRotation(camPos, Quaternion.Euler(90f, 0f, 0f));
            cam.nearClipPlane = 1f; cam.farClipPlane = 400f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Paper;
            pt = 2f * ortho / Lines;
        }

        /// <summary>A screen point in points from the bottom left, on the drawing plane.</summary>
        Vector3 P(float x, float y) => new Vector3(camPos.x + (x / ScreenWpt - 0.5f) * 2f * ortho * aspect, Y, camPos.z + (y / Lines - 0.5f) * 2f * ortho);
        static Vector3 Wp(float x, float z) => new Vector3(x * S, Y, z * S);
        static Vector3 Wp(V3 p) => new Vector3(p.x * S, Y, p.z * S);

        /// <summary>The sim point (metres, x and z) under a screen position (pixels), for picking.</summary>
        public Vector2 ScreenToPool(Camera cam, Vector2 px)
        {
            var w = cam.ScreenToWorldPoint(new Vector3(px.x, px.y, 100f));
            return new Vector2(w.x / S, w.z / S);
        }

        // ------------------------------------------------------------------ drawing primitives (the shape mesh)

        void Quad(Vector3 a, Vector3 b, Vector3 cc, Vector3 d, Color col, Vector4 ua, Vector4 ub, Vector4 uc, Vector4 ud)
        {
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(cc); v.Add(d);
            c.Add(col); c.Add(col); c.Add(col); c.Add(col);
            uv.Add(ua); uv.Add(ub); uv.Add(uc); uv.Add(ud);
            t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
        }

        /// <summary>A disc (a ring if inner &gt; 0, as a share of r) of radius r (world units).</summary>
        void Disc(Vector3 p, float r, Color col, float inner = 0f)
        {
            Quad(p + new Vector3(-r, 0, -r), p + new Vector3(-r, 0, r), p + new Vector3(r, 0, r), p + new Vector3(r, 0, -r), col,
                 new Vector4(-1, -1, 3, inner), new Vector4(-1, 1, 3, inner), new Vector4(1, 1, 3, inner), new Vector4(1, -1, 3, inner));
        }

        /// <summary>A disc with an ink rim (rim: its width in points).</summary>
        void InkDisc(Vector3 p, float r, Color col, float rim = 1.2f, float ink = 0.45f)
        {
            Disc(p, r, Color.Lerp(col, Ink, ink));
            Disc(p, Mathf.Max(r * 0.3f, r - rim * pt), col);
        }

        /// <summary>A line a to b, w wide (world units); dash: the dash period in world units (0 = solid).</summary>
        void Line(Vector3 a, Vector3 b, float w, Color col, float dash = 0f)
        {
            var d = b - a; float len = d.magnitude;
            if (len < 1e-5f || float.IsNaN(len)) return;
            var n = new Vector3(-d.z, 0, d.x) / len * (w * 0.5f);
            Quad(a - n, a + n, b + n, b - n, col,
                 new Vector4(0, -1, 5, dash), new Vector4(0, 1, 5, dash), new Vector4(len, 1, 5, dash), new Vector4(len, -1, 5, dash));
        }

        void RectW(Vector3 lo, Vector3 hi, Color col)
            => Quad(new Vector3(lo.x, Y, lo.z), new Vector3(lo.x, Y, hi.z), new Vector3(hi.x, Y, hi.z), new Vector3(hi.x, Y, lo.z), col, Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero);
        void RectP(float x0, float y0, float x1, float y1, Color col) => RectW(P(x0, y0), P(x1, y1), col);

        /// <summary>A rounded bar (pill) in points: a rectangle capped with half discs.</summary>
        void PillP(float x0, float y0, float x1, float y1, Color col)
        {
            float r = (y1 - y0) * 0.5f;
            RectP(x0 + r, y0, x1 - r, y1, col);
            Disc(P(x0 + r, y0 + r), r * pt, col); Disc(P(x1 - r, y0 + r), r * pt, col);
        }

        void Glow(Vector3 p, float r, Color col)
            => Quad(p + new Vector3(-r, 0, -r), p + new Vector3(-r, 0, r), p + new Vector3(r, 0, r), p + new Vector3(r, 0, -r), col,
                    new Vector4(-1, -1, 6, 0), new Vector4(-1, 1, 6, 0), new Vector4(1, 1, 6, 0), new Vector4(1, -1, 6, 0));

        void Tri(Vector3 a, Vector3 b, Vector3 cc, Color col)
        {
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(cc); c.Add(col); c.Add(col); c.Add(col);
            uv.Add(Vector4.zero); uv.Add(Vector4.zero); uv.Add(Vector4.zero);
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
        }

        void Arrow(Vector3 a, Vector3 b, float w, Color col)
        {
            var d = b - a; float len = d.magnitude;
            if (len < 1e-4f) return;
            var f = d / len; var n = new Vector3(-f.z, 0, f.x);
            float head = Mathf.Min(len * 0.5f, w * 3.6f);
            Line(a, b - f * head * 0.7f, w, col);
            Tri(b, b - f * head + n * head * 0.6f, b - f * head - n * head * 0.6f, col);
        }

        /// <summary>A creature: a pointed egg facing dir (unit, world xz), length L, its head dot in the diet colour.</summary>
        void Glyph(Vector3 p, Vector3 dir, float L, Color col, Color headC)
        {
            var side = new Vector3(-dir.z, 0, dir.x);
            float hl = L * 0.5f, hw = L * 0.5f;
            Quad(p - dir * hl - side * hw, p - dir * hl + side * hw, p + dir * hl + side * hw, p + dir * hl - side * hw, col,
                 new Vector4(-1, -1, 4, 0), new Vector4(-1, 1, 4, 0), new Vector4(1, 1, 4, 0), new Vector4(1, -1, 4, 0));
            Disc(p + dir * L * 0.2f, L * 0.2f, new Color(1f, 1f, 1f, col.a));
            Disc(p + dir * L * 0.2f, L * 0.15f, headC);
        }

        void DashedCircle(Vector3 p, float r, float w, Color col, int segs = 48)
        {
            for (int k = 0; k < segs; k += 2)
            {
                float a0 = k * Mathf.PI * 2f / segs, a1 = (k + 1.2f) * Mathf.PI * 2f / segs;
                Line(p + new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)) * r, p + new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1)) * r, w, col);
            }
        }

        // ------------------------------------------------------------------ text

        struct Label { public string s; public Vector3 p; public float size; public Color col; public float align; public bool bold, halo; }
        readonly List<Label> labels = new List<Label>();
        const int FontPx = 64;

        /// <summary>Text at p (world), size in points, align 0 left .. 0.5 centre .. 1 right (baseline at p); halo: on a
        /// paper pill, for labels over the map.</summary>
        void Text(string s, Vector3 p, float size, Color col, float align = 0f, bool bold = false, bool halo = false)
            => labels.Add(new Label { s = s, p = p, size = size, col = col, align = align, bold = bold, halo = halo });

        void TextP(string s, float x, float y, float size, Color col, float align = 0f, bool bold = false) => Text(s, P(x, y), size, col, align, bold);

        /// <summary>The width of a string in world units.</summary>
        float TextWidth(string s, float size, bool bold)
        {
            var st = bold ? FontStyle.Bold : FontStyle.Normal;
            font.RequestCharactersInTexture(s, FontPx, st);
            float w = 0;
            foreach (char ch in s) if (font.GetCharacterInfo(ch, out var ci, FontPx, st)) w += ci.advance;
            return w * size * pt / FontPx;
        }

        /// <summary>The halo pills behind the map's labels (drawn over the map's shapes, under the text).</summary>
        void Halos()
        {
            foreach (var l in labels)
            {
                if (!l.halo) continue;
                float w = TextWidth(l.s, l.size, l.bold), x = l.p.x - w * l.align;
                float pad = l.size * 0.35f * pt, lo = l.p.z - l.size * 0.32f * pt, hi = l.p.z + l.size * 0.92f * pt;
                float r = (hi - lo) * 0.5f;
                var col = new Color(Card.r, Card.g, Card.b, 0.88f);
                RectW(new Vector3(x - pad + r, Y, lo), new Vector3(x + w + pad - r, Y, hi), col);
                Disc(new Vector3(x - pad + r, Y, lo + r), r, col); Disc(new Vector3(x + w + pad - r, Y, lo + r), r, col);
            }
        }

        void BuildText()
        {
            tv.Clear(); tc.Clear(); tuv.Clear(); tt.Clear();
            foreach (var l in labels) font.RequestCharactersInTexture(l.s, FontPx, l.bold ? FontStyle.Bold : FontStyle.Normal);
            foreach (var l in labels)
            {
                var st = l.bold ? FontStyle.Bold : FontStyle.Normal;
                float k = l.size * pt / FontPx;
                float w = 0; foreach (char ch in l.s) if (font.GetCharacterInfo(ch, out var cw, FontPx, st)) w += cw.advance;
                float x = -w * k * l.align;
                foreach (char ch in l.s)
                {
                    if (!font.GetCharacterInfo(ch, out var ci, FontPx, st)) continue;
                    int i = tv.Count;
                    var o = l.p + new Vector3(x, 0, 0);
                    tv.Add(o + new Vector3(ci.minX * k, 0, ci.minY * k)); tv.Add(o + new Vector3(ci.minX * k, 0, ci.maxY * k));
                    tv.Add(o + new Vector3(ci.maxX * k, 0, ci.maxY * k)); tv.Add(o + new Vector3(ci.maxX * k, 0, ci.minY * k));
                    tuv.Add(new Vector4(ci.uvBottomLeft.x, ci.uvBottomLeft.y, 2, 0)); tuv.Add(new Vector4(ci.uvTopLeft.x, ci.uvTopLeft.y, 2, 0));
                    tuv.Add(new Vector4(ci.uvTopRight.x, ci.uvTopRight.y, 2, 0)); tuv.Add(new Vector4(ci.uvBottomRight.x, ci.uvBottomRight.y, 2, 0));
                    for (int q = 0; q < 4; q++) tc.Add(l.col);
                    tt.Add(i); tt.Add(i + 1); tt.Add(i + 2); tt.Add(i); tt.Add(i + 2); tt.Add(i + 3);
                    x += ci.advance * k;
                }
            }
            text.Clear();
            text.SetVertices(tv); text.SetColors(tc); text.SetUVs(0, tuv); text.SetTriangles(tt, 0);
            text.bounds = new Bounds(new Vector3(camPos.x, Y, camPos.z), new Vector3(1e4f, 10f, 1e4f));
            textMat.SetTexture("_MainTex", font.material.mainTexture);
        }

        // ------------------------------------------------------------------ the depth map

        int mapNX;
        void BuildMap()
        {
            var cfg = sim.cfg; var w = sim.world;
            float W = cfg.width;
            mapX1 = W + (cfg.bankWidth > 0 ? Mathf.Max(0.45f, W * 0.15f) : 0f);
            float cell = Mathf.Max(0.012f, W / 240f);
            mapNX = Mathf.CeilToInt(mapX1 / cell) + 1;
            int nz = Mathf.CeilToInt(W / cell) + 1;
            floorH = new float[mapNX * nz]; rockK = new float[mapNX * nz];
            BuildStones();
            var verts = new Vector3[mapNX * nz]; var cols = new Color[mapNX * nz];
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < mapNX; i++)
                {
                    float x = Mathf.Min(i * cell, mapX1), z = Mathf.Min(j * cell, W);
                    int k = j * mapNX + i;
                    if (x <= W)
                    {
                        float s = w.SandY(x, z), f = StonyFloor(s, x, z, out float edge);
                        floorH[k] = f; rockK[k] = f > s + 0.002f || edge > 0f ? Mathf.Clamp01(0.5f + edge / (2.5f * cell)) : 0f;   // (by distance to the stone's outline: crisp facets)
                    }
                    else floorH[k] = -0.6f * cfg.depth;                    // past the bank: the open sea, deep
                    verts[k] = Wp(x, z) - new Vector3(0, 1f, 0);
                    cols[k] = Color.white;
                }
            var tris = new int[(mapNX - 1) * (nz - 1) * 6]; int q = 0;
            for (int j = 0; j < nz - 1; j++)
                for (int i = 0; i < mapNX - 1; i++)
                {
                    int a = j * mapNX + i;
                    tris[q++] = a; tris[q++] = a + mapNX; tris[q++] = a + mapNX + 1; tris[q++] = a; tris[q++] = a + mapNX + 1; tris[q++] = a + 1;
                }
            map.vertices = verts; map.colors = cols; map.triangles = tris;
            map.bounds = new Bounds(Wp(mapX1 * 0.5f, W * 0.5f), new Vector3(1e4f, 10f, 1e4f));
            lastWater = float.NaN;
        }

        // The sim's boulders are smooth domes (their hit shapes), but they're drawn as broken stones: on the map each one's
        // footprint is warped into an irregular polygon (display only), so the rocks read as rocks, faceted and jagged.
        Vector2[][] stonePoly;
        void BuildStones()
        {
            var rocks = sim.world.rocks;
            stonePoly = new Vector2[rocks.Length][];
            for (int k = 0; k < rocks.Length; k++)
            {
                var rng = new System.Random(9173 + k * 7919);
                int n = 7 + rng.Next(4);
                float a0 = rocks[k].yaw * Mathf.Deg2Rad;
                var poly = new Vector2[n];
                for (int i = 0; i < n; i++)
                {
                    float a = a0 + (i + 0.35f * (float)(rng.NextDouble() - 0.5)) * Mathf.PI * 2f / n;
                    float r = 0.82f + 0.3f * (float)rng.NextDouble();
                    poly[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
                }
                stonePoly[k] = poly;
            }
        }

        /// <summary>How far out the polygon reaches along unit direction d (its edges are straight: facets).</summary>
        static float PolyReach(Vector2[] poly, Vector2 d)
        {
            static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
            for (int i = 0; i < poly.Length; i++)
            {
                var a = poly[i]; var e = poly[(i + 1) % poly.Length] - a;
                float den = Cross(d, e);
                if (Mathf.Abs(den) < 1e-6f) continue;
                float tt = Cross(a, e) / den, u = Cross(a, d) / den;
                if (tt > 0f && u >= 0f && u <= 1f) return tt;
            }
            return 1f;
        }

        /// <summary>The floor as the map draws it: the sim's own (the sand, or the highest boulder dome over it), with each
        /// dome's footprint the stone's polygon instead of a circle. A max of continuous heights: no seams where rocks meet.</summary>
        float StonyFloor(float sand, float x, float z) => StonyFloor(sand, x, z, out _);
        /// <param name="edge">How far inside the nearest stone's outline (metres; negative outside).</param>
        float StonyFloor(float sand, float x, float z, out float edge)
        {
            float h = sand; edge = -1f;
            var rocks = sim.world.rocks;
            for (int k = 0; k < rocks.Length; k++)
            {
                ref readonly var r = ref rocks[k];
                float dx = x - r.x, dz = z - r.z, d2 = dx * dx + dz * dz;
                if (d2 > 1.3f * 1.3f * r.r * r.r) continue;
                float d = Mathf.Sqrt(d2);
                float reach = d < 1e-5f ? 1f : PolyReach(stonePoly[k], new Vector2(dx, dz) / d);
                float q = d2 / (r.r * r.r * reach * reach);
                edge = Mathf.Max(edge, r.r * reach - d);
                // (the sim's dome, h (1 - q)^0.3, stands vertical at its foot: its waterline zigzags between the map's
                // samples. Drawn with a finite slope there, 1 - q^4: the same flat top and steep sides, clean outlines)
                if (q < 1f) h = Mathf.Max(h, r.h * (1f - q * q * q * q));
            }
            return h;
        }

        void UpdateMap()
        {
            float w = sim.world.water;
            if (Mathf.Abs(w - lastWater) < 0.0005f) return;
            lastWater = w;
            var u = new List<Vector4>(floorH.Length);
            for (int k = 0; k < floorH.Length; k++) u.Add(new Vector4(rockK[k], 0, 1, w - floorH[k]));
            map.SetUVs(0, u);
        }

        // ------------------------------------------------------------------ trails

        /// <summary>Takes the creatures' positions for their trails (every few ticks; Draw calls it, batch shots that step
        /// the sim without drawing call it themselves).</summary>
        public void SampleTrails()
        {
            if (sim.tick - lastTrailTick < TrailEvery && sim.tick >= lastTrailTick) return;
            lastTrailTick = sim.tick;
            foreach (var cr in sim.creatures)
            {
                if (!trailBy.TryGetValue(cr.id, out var tr)) trailBy[cr.id] = tr = new Trail();
                tr.p[tr.head] = new Vector2(cr.pos.x, cr.pos.z); tr.head = (tr.head + 1) % TrailN; tr.n = Mathf.Min(TrailN, tr.n + 1); tr.seen = sim.tick;
            }
            if (trailBy.Count > sim.creatures.Count + 64)
            {
                var gone = new List<int>();
                foreach (var kv in trailBy) if (sim.tick - kv.Value.seen > TrailEvery * 4) gone.Add(kv.Key);
                foreach (int id in gone) trailBy.Remove(id);
            }
        }

        // ------------------------------------------------------------------ the frame

        PondSpecies.Info InfoOf(Creature cr) => sim.species.all.TryGetValue(cr.species, out var si) ? si : null;
        /// <summary>Species colours: a categorical set with no green (the plants) or red (meat, danger), handed out as
        /// species appear (the least used among the living first), so a species keeps its colour all its life.</summary>
        static readonly Color[] SpeciesSet =
        {
            new Color(0.96f, 0.55f, 0.16f), new Color(0.5f, 0.38f, 0.86f), new Color(0.18f, 0.5f, 0.9f),
            new Color(0.9f, 0.38f, 0.7f), new Color(0.62f, 0.44f, 0.26f), new Color(0.08f, 0.62f, 0.66f),
        };
        readonly Dictionary<int, int> speciesSlot = new Dictionary<int, int>();
        readonly int[] slotUse = new int[6];
        Color SpeciesColour(PondSpecies.Info s)
        {
            if (s == null) return InkSoft;
            if (!speciesSlot.TryGetValue(s.id, out int k))
            {
                System.Array.Clear(slotUse, 0, slotUse.Length);
                foreach (var o in sim.species.living) if (speciesSlot.TryGetValue(o.id, out int ok)) slotUse[ok]++;
                k = 0; for (int i = 1; i < slotUse.Length; i++) if (slotUse[i] < slotUse[k]) k = i;
                speciesSlot[s.id] = k;
            }
            return SpeciesSet[k];
        }
        /// <summary>The body colour: what it eats. Lime (plants; brighter than the sage leaves) .. amber .. red (meat).</summary>
        static Color DietColour(float meat) { meat = Mathf.Clamp01(meat); return meat < 0.5f ? Color.Lerp(Graze, Omni, meat * 2f) : Color.Lerp(Omni, Hunt, meat * 2f - 1f); }
        /// <summary>The diet gene (0 plants .. 1 meat): the body colour and the legend's bar, where the sim's gut thresholds sit.</summary>
        static float MeatShare(Creature cr) => cr.gen[PondGenome.Diet];
        float GlyphLen(Creature cr) => Mathf.Max(cr.len * S * glyphScale, 11f * pt);

        /// <summary>The creature whose senses are shown: the chosen one, else the player, else a meat eater on a chase.</summary>
        public Creature Focus()
        {
            if (focusId >= 0) foreach (var cr in sim.creatures) if (cr.id == focusId) return cr;
            if (sim.game != null && sim.game.Alive) return sim.game.player;
            Creature best = null; float bs = -1;
            foreach (var cr in sim.creatures)
            {
                float s = (cr.otherT != null ? 2f : 0f) + (cr.leafT != null || cr.meatT != null ? 1f : 0f) + MeatShare(cr) + cr.grown;
                if (s > bs) { bs = s; best = cr; }
            }
            return best;
        }

        public void Draw(Camera cam, float simSeconds)
        {
            if (shapeMat == null) return;
            Frame(cam);
            UpdateMap();
            mapMat.SetFloat("_Flat", show[FDepth] ? 0f : 1f);
            SampleTrails();
            v.Clear(); c.Clear(); uv.Clear(); t.Clear(); labels.Clear(); hits.Clear();
            var cfg = sim.cfg; float W = cfg.width;

            // calcium in the sand (overlay 3)
            if (sediment)
            {
                var w = sim.world; float sc = PondWorld.SedCell;
                float lo = float.MaxValue, hi = 0f;
                foreach (float x in w.sedCa) { lo = Mathf.Min(lo, x); hi = Mathf.Max(hi, x); }
                float span = Mathf.Max(0.05f, hi - lo);
                for (int j = 0; j < w.SN; j++)
                    for (int i = 0; i < w.SN; i++)
                    {
                        float ca = (w.sedCa[j * w.SN + i] - lo) / span;
                        float cx = (i + 0.5f) * sc, cz = (j + 0.5f) * sc;
                        if (ca < 0.08f || StonyFloor(w.SandY(cx, cz), cx, cz) > w.water) continue;    // (only where there's water over sand)
                        var col = CalciumC; col.a = Mathf.Min(1f, 1.1f * ca);
                        Glow(Wp((i + 0.5f) * sc, (j + 0.5f) * sc), sc * S * 1.25f, col);
                    }
            }

            // seeps
            if (show[FSeeps]) foreach (var s in sim.world.seeps) InkDisc(Wp(s), Mathf.Max(0.06f * S, 7f * pt), Chalk, 1.6f, 0.3f);

            // plants: every leaf where it hangs (eaten down: a hollow ring), the root a darker dot
            float dotR = Mathf.Max(0.008f * S, 2.4f * pt);
            if (show[FLeaves]) foreach (var pl in sim.plants)
            {
                var kc = KindC[Mathf.Clamp(pl.kind, 0, KindC.Length - 1)];
                Disc(Wp(pl.root), dotR * 1.5f, Color.Lerp(kc, Ink, 0.45f));
                foreach (var l in pl.leaves)
                {
                    var p = Wp(l.at.x == 0 && l.at.z == 0 ? l.pos : l.at);
                    if (l.full < 0.12f) Disc(p, dotR, new Color(kc.r, kc.g, kc.b, 0.7f), 0.5f);
                    else Disc(p, dotR * (0.65f + 0.35f * l.full), kc);
                }
            }

            // eggs, carcasses, plankton
            foreach (var m in sim.meat)
            {
                if (m.dead) continue;
                var p = Wp(m.pos);
                if (m.plankton) { if (show[FPlankton] && m.pos.y < sim.world.water) Disc(p, 2.4f * pt, PlanktonC); continue; }
                if (m.egg) { if (show[FEggs]) InkDisc(p, Mathf.Max(3.4f * pt, m.size * S * 1.5f), EggC, 1.1f, 0.4f); continue; }
                if (!show[FCarcass]) continue;
                float cr = Mathf.Max(5f * pt, m.size * S * 0.5f * glyphScale);
                Disc(p, cr, Carcass);
                Line(p + new Vector3(-cr, 0, -cr) * 0.5f, p + new Vector3(cr, 0, cr) * 0.5f, 1.5f * pt, Paper);
                Line(p + new Vector3(-cr, 0, cr) * 0.5f, p + new Vector3(cr, 0, -cr) * 0.5f, 1.5f * pt, Paper);
            }

            // the current (overlay 2): a grid of arrows, the drift plus the surge rocking it to and fro
            if (current)
            {
                var cur = PondLSystems.Current(simSeconds);
                float surge = Mathf.Sin(simSeconds * PondLSystems.SurgeW) * PondLSystems.SurgeA * 0.6f;
                var dv = new Vector2(cur.x + 0.8f * surge, cur.z + 0.6f * surge);
                float mag = dv.magnitude;
                var dir = mag > 1e-5f ? dv / mag : Vector2.right;
                float step = W / 8f, alen = step * 0.7f;
                var ac = CurrentC; ac.a = 0.85f;
                for (int j = 0; j < 8; j++)
                    for (int i = 0; i < 8; i++)
                    {
                        float x = (i + 0.5f) * step, z = (j + 0.5f) * step;
                        if (sim.world.FloorY(x, z) > sim.world.water - 0.02f) continue;
                        Arrow(Wp(x - dir.x * alen * 0.5f, z - dir.y * alen * 0.5f), Wp(x + dir.x * alen * 0.5f, z + dir.y * alen * 0.5f), 3.2f * pt, ac);
                    }
                Text($"current {mag * 100f:0} cm/s", Wp(W * 0.5f, W * 0.5f) + new Vector3(0, 0, -6f * pt), 17, CurrentC, 0.5f, true, true);
            }

            var focus = senses ? Focus() : null;

            // trails (overlay 4): the spotlit one and its nearest dozen or so (all of them is spaghetti)
            if (trails)
                foreach (var cr in TrailSet(focus ?? Focus()))
                {
                    if (!trailBy.TryGetValue(cr.id, out var tr) || tr.n < 2 || (Hidden(cr) && cr != focus)) continue;
                    var col = cr.player ? Gold : DietColour(MeatShare(cr));
                    var start = tr.p[(tr.head - tr.n + 2 * TrailN) % TrailN];
                    InkDisc(Wp(start.x, start.y), 5f * pt, Color.Lerp(col, Color.white, 0.55f), 1.6f, 0.75f);   // where it was a while ago
                    for (int k = 1; k < tr.n; k++)
                    {
                        int i0 = (tr.head - tr.n + k - 1 + 2 * TrailN) % TrailN, i1 = (tr.head - tr.n + k + 2 * TrailN) % TrailN;
                        var a = tr.p[i0]; var b = tr.p[i1];
                        if ((a - b).sqrMagnitude > 0.25f) continue;                                // (a respawn: no streak)
                        float fa = 0.3f + 0.7f * k / tr.n, tw = (cr.player ? 4.5f : 3.6f) * pt;
                        Line(Wp(a.x, a.y), Wp(b.x, b.y), tw + 2.4f * pt, new Color(Ink.r, Ink.g, Ink.b, 0.55f * fa));   // a dark halo..
                        var lc = Color.Lerp(col, Color.white, 0.55f); lc.a = fa;                                          // ..round a pale line
                        Line(Wp(a.x, a.y), Wp(b.x, b.y), tw, lc);
                    }
                }

            // senses (overlay 1): the focus creature's sight and touch, and what it is going for
            List<(V3 at, Color col, string what)> goals = null;
            if (focus != null)
            {
                var p = Wp(focus.pos);
                float sight = Mathf.Max(focus.sight, 0.05f) * S, touch = cfg.touchRange * S;
                Disc(p, sight, new Color(SightC.r, SightC.g, SightC.b, 0.22f));
                DashedCircle(p, sight, 2.6f * pt, SightC, 72);
                Disc(p, touch, new Color(TouchC.r, TouchC.g, TouchC.b, 0.22f));
                Disc(p, touch, TouchC, 1f - 2.4f * pt / Mathf.Max(touch, 1e-4f));
                var lbl = p + new Vector3(-0.72f * sight - 4f * pt, 0, -0.72f * sight - 14f * pt);
                Line(p + new Vector3(-0.707f, 0, -0.707f) * sight, lbl + new Vector3(2f * pt, 0, 9f * pt), 1.6f * pt, Color.Lerp(SightC, Ink, 0.3f));
                Text("sees " + Cm(focus.sight), lbl - new Vector3(0, 0, 6f * pt), 15, Color.Lerp(SightC, Ink, 0.45f), 1f, true, true);
                // the one thing it is going for (meat eaters: prey first), the rest it noticed as faint lines
                Creature prey = focus.otherT != null && !focus.otherT.dead ? focus.otherT : null;
                Meat meat = focus.meatT != null && !focus.meatT.dead ? focus.meatT : null;
                Leaf leaf = focus.leafT != null && focus.leafT.full > 0.04f ? focus.leafT : null;
                Creature mate = focus.mateT != null && !focus.mateT.dead ? focus.mateT : null;
                bool hunter = MeatShare(focus) > 0.45f;
                goals = new List<(V3 at, Color col, string what)>();
                if (hunter && prey != null) goals.Add((prey.pos, Hunt, "prey"));
                if (meat != null) goals.Add((meat.pos, Carcass, meat.egg ? "eggs" : meat.plankton ? "plankton" : "carcass"));
                if (leaf != null) goals.Add((leaf.at, Color.Lerp(Graze, Ink, 0.25f), "leaf"));
                if (!hunter && prey != null) goals.Add((prey.pos, Hunt, "danger"));
                if (mate != null) goals.Add((mate.pos, MateC, "mate"));
                for (int g = 0; g < goals.Count; g++)
                {
                    var q = Wp(goals[g].at);
                    var col = goals[g].col;
                    if (g == 0)
                    {
                        Arrow(p, Vector3.Lerp(p, q, 0.9f), 3f * pt, col);
                        Disc(q, 8f * pt, col, 0.7f);
                        var off = (q - p).x >= 0 ? 12f : -12f;
                        Text(goals[g].what, q + new Vector3(off * pt, 0, -5f * pt), 15, col, off > 0 ? 0f : 1f, true, true);
                    }
                    else { col.a = 0.45f; Line(p, q, 1.6f * pt, col, 5f * pt); }
                }
            }

            // the creatures, smallest first so the big ones sit on top; the player last
            var order = new List<Creature>(sim.creatures);
            order.Sort((a, b) => a.len.CompareTo(b.len));
            Creature player = null;
            foreach (var cr in order)
            {
                if (cr.player) { player = cr; continue; }
                if (Hidden(cr) && cr != focus) continue;
                bool dim = focus != null && cr != focus && !(focus.otherT == cr || focus.mateT == cr) && !cr.visitor;   // senses: the one shown, spotlit
                if (focus == null && trails && !trailSet.Contains(cr) && !cr.visitor) dim = true;                        // trails: the travellers
                if (cr.visitor) Disc(Wp(cr.pos), GlyphLen(cr) * 0.75f, Hunt, 0.82f);   // a sea visitor: ringed red
                DrawCreature(cr, dim ? 0.7f : 1f);
            }
            if (focus != null && !focus.player) Disc(Wp(focus.pos), GlyphLen(focus) * 0.8f, Ink, 0.86f);
            if (player != null)
            {
                var p = Wp(player.pos);
                float L = Mathf.Max(GlyphLen(player), 16f * pt);
                Disc(p, L * 0.95f, new Color(Gold.r, Gold.g, Gold.b, 0.28f));
                Disc(p, L * 0.95f, Gold, 0.84f);
                DrawCreature(player);
                Text("YOU", p + new Vector3(0, 0, L * 0.95f + 6f * pt), 16, Color.Lerp(Gold, Ink, 0.5f), 0.5f, true, true);
            }

            if (graph) Graph(cfg);
            if (focus != null && inset) Inset(focus, goals, cfg);

            if (cfg.bankWidth > 0)
            {
                var sp = Wp((W + mapX1) * 0.5f, W * 0.5f);
                Text("open", sp + new Vector3(0, 0, 4f * pt), 17, Card, 0.5f, true);
                Text("sea", sp - new Vector3(0, 0, 14f * pt), 17, Card, 0.5f, true);
                Arrow(Wp(sim.world.bankX0 - 0.1f, W * 0.1f), Wp(mapX1 - 0.06f, W * 0.1f), 2.8f * pt, Ink);
                Text("way out to sea", Wp(sim.world.bankX0 - 0.1f, W * 0.1f) + new Vector3(0, 0, 8f * pt), 14, Ink, 0f, true, true);
            }

            Halos();
            Legend(cfg, W);
            BottomStrip(W);

            shapes.Clear();
            shapes.SetVertices(v); shapes.SetColors(c); shapes.SetUVs(0, uv); shapes.SetTriangles(t, 0);
            shapes.bounds = new Bounds(new Vector3(camPos.x, Y, camPos.z), new Vector3(1e4f, 10f, 1e4f));
            BuildText();
            var rp = new RenderParams(mapMat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, worldBounds = map.bounds, camera = cam };
            Graphics.RenderMesh(rp, map, 0, Matrix4x4.identity);
            rp.material = shapeMat; rp.worldBounds = shapes.bounds;
            Graphics.RenderMesh(rp, shapes, 0, Matrix4x4.identity);
            rp.material = textMat; rp.worldBounds = text.bounds;
            Graphics.RenderMesh(rp, text, 0, Matrix4x4.identity);
        }

        readonly List<Creature> trailSet = new List<Creature>();
        /// <summary>Whose trails to draw: the spotlit one (and the player) and the dozen that went farthest lately (most
        /// just graze in place: their trails are knots; the travellers show the pool being crossed).</summary>
        List<Creature> TrailSet(Creature anchor)
        {
            trailSet.Clear();
            var far = new List<(float d, Creature c)>();
            foreach (var cr in sim.creatures)
            {
                if (cr == anchor || cr.player || !trailBy.TryGetValue(cr.id, out var tr) || tr.n < 4) continue;
                var a = tr.p[(tr.head - tr.n + 2 * TrailN) % TrailN]; var b = tr.p[(tr.head - 1 + TrailN) % TrailN];
                far.Add(((a - b).sqrMagnitude, cr));
            }
            far.Sort((a, b) => b.d.CompareTo(a.d));
            if (anchor != null) trailSet.Add(anchor);
            if (sim.game != null && sim.game.Alive && sim.game.player != anchor) trailSet.Add(sim.game.player);
            for (int i = 0; i < Mathf.Min(12, far.Count); i++) trailSet.Add(far[i].c);
            return trailSet;
        }

        /// <summary>The senses close-up: a round zoomed window in the map corner farthest from the spotlit creature, with
        /// its sight and touch rings, the leaves and creatures round it, and what it is going for; a leader to the spot.</summary>
        void Inset(Creature focus, List<(V3 at, Color col, string what)> goals, PondConfig cfg)
        {
            float R = 105f;                                                     // its radius, points
            var fp = Wp(focus.pos);
            // the corner farthest from it
            Vector3 best = default; float bd = -1f;
            float W = cfg.width, inM = (R + 12f) * pt;
            foreach (var (u, vv) in new[] { (0, 0), (1, 0), (0, 1), (1, 1) })
            {
                if (u == 1 && vv == 0 && cfg.bankWidth > 0) continue;            // (the way-out arrow lives there)
                if (u == 0 && vv == 0 && graph) continue;                          // (and the population graph there)
                var cp = new Vector3(u == 0 ? inM : mapX1 * S - inM, Y, vv == 0 ? inM : W * S - inM);   // inside the map's corner
                float d = (cp - fp).sqrMagnitude;
                if (d > bd) { bd = d; best = cp; }
            }
            var C = best;
            C.y = Y;
            float A = Mathf.Max(focus.sight * 1.3f, 0.12f);                    // metres shown from the centre to the rim
            float k = R * pt / (A * S);                                         // world units in the inset a world unit of the pool
            Vector3 Map(V3 q) => C + (Wp(q) - fp) * k;
            bool In(V3 q, float m = 0.92f) { float dx = q.x - focus.pos.x, dz = q.z - focus.pos.z; return dx * dx + dz * dz < m * m * A * A; }

            // the leader from the window to the spot, then the window
            var toF = (fp - C); toF.y = 0; var dirF = toF.normalized;
            Line(C + dirF * R * pt, fp - dirF * (GlyphLen(focus) * 0.9f), 2.6f * pt, new Color(Ink.r, Ink.g, Ink.b, 0.85f));
            Disc(C + new Vector3(3f, 0, -4f) * pt, R * pt + 2f * pt, new Color(0, 0, 0, 0.12f));
            Disc(C, R * pt + 3f * pt, Ink);
            float depth = sim.world.water - sim.world.FloorY(focus.pos.x, focus.pos.z);
            Disc(C, R * pt, Color.Lerp(WaterShallow, WaterDeep, Mathf.Clamp01(depth / 0.6f)));
            // the seeing and feeling
            float sr = focus.sight * S * k, tr = cfg.touchRange * S * k;
            Disc(C, Mathf.Min(sr, R * pt), new Color(SightC.r, SightC.g, SightC.b, 0.2f));
            DashedCircle(C, sr, 2.6f * pt, SightC, 72);
            Disc(C, tr, new Color(TouchC.r, TouchC.g, TouchC.b, 0.2f));
            Disc(C, tr, TouchC, 1f - 2.4f * pt / Mathf.Max(tr, 1e-4f));
            // leaves, food, creatures round it
            float lr = Mathf.Max(3.5f * pt, 0.01f * S * k);
            foreach (var pl in sim.plants)
            {
                if (!show[FLeaves] || !In(pl.root, 1.4f)) continue;
                var kc = KindC[Mathf.Clamp(pl.kind, 0, KindC.Length - 1)];
                foreach (var l in pl.leaves)
                {
                    var at = l.at.x == 0 && l.at.z == 0 ? l.pos : l.at;
                    if (!In(at)) continue;
                    if (l.full < 0.12f) Disc(Map(at), lr, kc, 0.5f); else Disc(Map(at), lr * (0.7f + 0.3f * l.full), kc);
                }
            }
            foreach (var m in sim.meat)
                if (!m.dead && In(m.pos) && show[m.plankton ? FPlankton : m.egg ? FEggs : FCarcass])
                {
                    if (m.plankton) Disc(Map(m.pos), 3f * pt, PlanktonC);
                    else if (m.egg) InkDisc(Map(m.pos), 4.5f * pt, EggC, 1.1f, 0.4f);
                    else Disc(Map(m.pos), Mathf.Max(6f * pt, m.size * S * k * 0.5f), Carcass);
                }
            foreach (var cr in sim.creatures)
            {
                if (cr == focus || !In(cr.pos) || Hidden(cr)) continue;
                var col = DietColour(MeatShare(cr));
                var dir = new Vector3(Mathf.Sin(cr.yaw), 0, Mathf.Cos(cr.yaw));
                if (cr.visitor) Disc(Map(cr.pos), Mathf.Max(cr.len * S * k * 1.3f, 14f * pt) * 0.75f, Hunt, 0.82f);
                Glyph(Map(cr.pos), dir, Mathf.Max(cr.len * S * k * 1.3f, 14f * pt), col, SpeciesColour(InfoOf(cr)));
            }
            if (goals != null && goals.Count > 0 && In(goals[0].at, 1f))
            {
                var q = Map(goals[0].at);
                Arrow(C, Vector3.Lerp(C, q, 0.88f), 3.2f * pt, goals[0].col);
                Disc(q, 10f * pt, goals[0].col, 0.72f);
            }
            var fdir = new Vector3(Mathf.Sin(focus.yaw), 0, Mathf.Cos(focus.yaw));
            float fl = Mathf.Max(focus.len * S * k * 1.3f, 20f * pt);
            Disc(C, fl * 0.8f, focus.player ? Gold : Ink, 0.86f);
            Glyph(C, fdir, fl, DietColour(MeatShare(focus)), SpeciesColour(InfoOf(focus)));
            bool low = C.z < W * S * 0.5f;                                        // a bottom corner: the caption goes above (inside the frame)
            Text($"close-up: sees {Cm(focus.sight)}, feels {Cm(cfg.touchRange)}", C + new Vector3(0, 0, low ? R * pt + 9f * pt : -R * pt - 20f * pt), 14, Ink, 0.5f, true, true);
        }

        /// <summary>The population graph: a card in the map's bottom left corner, a line per species (its head-dot colour,
        /// the four biggest now) and the total, over the history the director keeps, with the counts now.</summary>
        void Graph(PondConfig cfg)
        {
            const float GW = 250f, GH = 128f;
            var o = Wp(0f, 0f) + new Vector3(10f, 0, 10f) * pt;                 // the card's bottom left (world)
            Vector3 G(float gx, float gy) => o + new Vector3(gx, 0, gy) * pt;
            RectW(G(2f, -3f), G(GW + 2f, GH - 3f), new Color(0, 0, 0, 0.1f));
            RectW(G(0, 0), G(GW, GH), new Color(Card.r, Card.g, Card.b, 0.94f));
            Text("Population", G(12f, GH - 24f), 16, Ink, 0f, true);
            // the series: the history plus now
            var pts = new List<(long tick, Dictionary<int, int> counts)>();
            if (history != null) pts.AddRange(history);
            var now = new Dictionary<int, int>();
            foreach (var cr in sim.creatures) { now.TryGetValue(cr.species, out int n); now[cr.species] = n + 1; }
            pts.Add((sim.tick, now));
            Text($"{sim.creatures.Count} now", G(GW - 12f, GH - 24f), 15, InkSoft, 1f, true);
            if (pts.Count < 2) { Text("(gathering...)", G(GW * 0.5f, GH * 0.4f), 14, InkSoft, 0.5f); return; }
            int maxT = 1;
            foreach (var p in pts) { int tot = 0; foreach (var kv in p.counts) tot += kv.Value; maxT = Mathf.Max(maxT, tot); }
            float px0 = 14f, px1 = GW - 14f, py0 = 22f, py1 = GH - 36f;
            long t0 = pts[0].tick, t1 = Mathf.Max(1, (int)(pts[pts.Count - 1].tick - t0)) + t0;
            Vector3 At(long tk, int n) => G(Mathf.Lerp(px0, px1, (float)(tk - t0) / (t1 - t0)), Mathf.Lerp(py0, py1, n / (float)maxT));
            Line(G(px0, py0), G(px1, py0), 1.2f * pt, new Color(Ink.r, Ink.g, Ink.b, 0.35f));
            // the total, then the biggest species now
            for (int i = 1; i < pts.Count; i++)
            {
                int a = 0, b = 0; foreach (var kv in pts[i - 1].counts) a += kv.Value; foreach (var kv in pts[i].counts) b += kv.Value;
                Line(At(pts[i - 1].tick, a), At(pts[i].tick, b), 2.2f * pt, new Color(Ink.r, Ink.g, Ink.b, 0.55f));
            }
            var live = new List<PondSpecies.Info>(sim.species.living);
            live.Sort((x, y) => y.count.CompareTo(x.count));
            for (int s = Mathf.Min(4, live.Count) - 1; s >= 0; s--)
            {
                int id = live[s].id; var col = SpeciesColour(live[s]);
                for (int i = 1; i < pts.Count; i++)
                {
                    pts[i - 1].counts.TryGetValue(id, out int a); pts[i].counts.TryGetValue(id, out int b);
                    if (a == 0 && b == 0) continue;
                    Line(At(pts[i - 1].tick, a), At(pts[i].tick, b), 2.8f * pt, col);
                }
            }
            Text(maxT.ToString(), G(px0 + 2f, py1 - 13f), 12, InkSoft);
            float days = (pts[pts.Count - 1].tick - t0) / (float)cfg.dayTicks;
            Text(days >= 1f ? $"last {days:0.#} days" : $"last {days * 24f:0} hours", G(px0, 6f), 12, InkSoft);
            Text("total", G(px1, 6f), 12, Color.Lerp(Ink, Paper, 0.2f), 1f, true);
        }

        void DrawCreature(Creature cr, float alpha = 1f)
        {
            var col = DietColour(MeatShare(cr)); col.a = alpha;               // body: diet
            var dir = new Vector3(Mathf.Sin(cr.yaw), 0, Mathf.Cos(cr.yaw));
            var hc = SpeciesColour(InfoOf(cr)); hc.a = alpha;                // head dot: species
            Glyph(Wp(cr.pos), dir, GlyphLen(cr), col, hc);
        }

        static string Cm(float m) => m < 1f ? $"{m * 100f:0} cm" : $"{m:0.0} m";

        // ------------------------------------------------------------------ the legend card, the scale bar

        static readonly string[] OverlayNames = { "senses", "current", "calcium", "trails", "close-up", "graph" };
        static readonly string[] OverlaySays =
        {
            "rings: how far it sees and feels",
            "arrows: the water's drift and surge",
            "pink: most calcium in the sand",
            "lines: the farthest travellers lately",
            "circle: the spotlit one, up close",
            "graph: how many of each species",
        };

        void Legend(PondConfig cfg, float W)
        {
            float x0 = 14f, x1 = ScreenWpt * (MapU0 - 0.018f), top = Lines - 14f, bot = 14f;
            RectP(x0 + 2f, bot - 2f, x1 + 2f, top - 2f, new Color(0, 0, 0, 0.07f));      // the card's shadow
            RectP(x0, bot, x1, top, Card);
            float x = x0 + 16f, r = x1 - 16f, y = top - 40f;

            // the title, the clock, the counts, the tide
            TextP(sim.game != null ? "Tide pool: survival" : "Tide pool", x, y, 28, Ink, 0f, true); y -= 28f;
            float tod = PondWorld.TimeOfDay(sim.tick, cfg.dayTicks);
            float hours = (tod * 24f + 6f) % 24f;
            int day = (int)(sim.tick / cfg.dayTicks) + 1;
            TextP($"Day {day}  {(int)hours:00}:{(int)((hours % 1f) * 60f):00}  {(sim.sun > 0.05f ? "day" : "night")}", x, y, 16, InkSoft); y -= 22f;
            int nl = 0; foreach (var pl in sim.plants) foreach (var l in pl.leaves) if (l.full >= 0.12f) nl++;
            TextP($"{sim.creatures.Count} creatures   {nl} leaves", x, y, 16, InkSoft); y -= 34f;
            // time: pause and the speeds (space, +/-; or click)
            TextP("Time", x, y, 17, Ink, 0f, true);
            {
                float tx = x + 48f;
                for (int i = 0; i < speeds.Length; i++)
                {
                    string lab = i == 0 ? "" : speeds[i].ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "x";
                    float w = i == 0 ? 24f : TextWidth(lab, 13, true) / pt + 11f;
                    bool lit = i == speedIndex;
                    PillP(tx, y - 5f, tx + w, y + 19f, lit ? Ink : ChipOff);
                    var fg = lit ? Card : InkSoft;
                    if (i == 0) { RectP(tx + 7.5f, y + 1f, tx + 10.5f, y + 13f, fg); RectP(tx + 13.5f, y + 1f, tx + 16.5f, y + 13f, fg); }
                    else TextP(lab, tx + 5.5f, y + 1f, 13, fg, 0f, true);
                    hits.Add((tx, y - 5f, tx + w, y + 19f, 100 + i));
                    tx += w + 3f;
                }
            }
            y -= 34f;
            if (cfg.TideOn)
            {
                float k = Mathf.Clamp01((sim.world.water / cfg.depth - cfg.tideLow) / Mathf.Max(0.01f, 1f - cfg.tideLow));
                TextP("Tide", x, y, 17, Ink, 0f, true);
                float b0 = x + 48f, b1 = r - 70f;
                PillP(b0, y - 1f, b1, y + 11f, new Color(0.86f, 0.92f, 0.93f));
                PillP(b0, y - 1f, Mathf.Max(b0 + 12f, Mathf.Lerp(b0, b1, k)), y + 11f, WaterDeep);
                bool rising = sim.world.TideRising(sim.tick);
                TextP(rising ? "rising" : "falling", r, y, 15, InkSoft, 1f, true);
                var ap = P(b1 + 10f, y + 5f);
                Arrow(ap - new Vector3(0, 0, (rising ? 6f : -6f) * pt), ap + new Vector3(0, 0, (rising ? 6f : -6f) * pt), 2f * pt, InkSoft);
                y -= 34f;
            }

            // the body colour: diet
            TextP("Body colour = diet", x, y, 17, Ink, 0f, true); y -= 22f;
            TextP("plants", x, y, 14, Color.Lerp(Graze, Ink, 0.65f)); TextP("meat", r, y, 14, Color.Lerp(Hunt, Ink, 0.25f), 1f);
            float d0 = x + 46f, d1 = r - 40f;
            for (int k = 0; k < 24; k++) RectP(Mathf.Lerp(d0, d1, k / 24f), y + 1f, Mathf.Lerp(d0, d1, (k + 1) / 24f) + 0.5f, y + 11f, DietColour(k / 23f));
            // the gut's thresholds (PondConfig, through the gut curve): where a jaw first bites, a gut takes carrion, the
            // jaw is a full hunter's, and leaves stop being worth a bite
            float gc = Mathf.Max(0.05f, PondGenome.GutCurve);
            float At(float meatGain) => Mathf.Pow(Mathf.Clamp01(meatGain), 1f / gc);
            var ticks = new (float at, string what)[]
            {
                (At(cfg.attackMinMeat), "bites"),
                (At(cfg.carrionMinMeat), "carcasses"),
                (At(cfg.jawFull), "full jaw"),
                (1f - Mathf.Pow(Mathf.Clamp01(cfg.plantMinGain), 1f / gc), "no plants"),
            };
            barX0 = d0; barX1 = d1;
            for (int k = 0; k < ticks.Length; k++)
            {
                float tx = Mathf.Lerp(d0, d1, ticks[k].at);
                bool lo = (k & 1) == 1;                                            // staggered: two rows of labels
                float ly = y - (lo ? 28f : 14f);
                bool drag = dragTick == k;
                RectP(tx - (drag ? 1.4f : 0.8f), ly + 2f, tx + (drag ? 1.4f : 0.8f), y + 13f, Ink);
                InkDisc(P(tx, y + 15f), (drag ? 5.5f : 4f) * pt, drag ? Gold : Card, 1.3f, 0.9f);     // the handle: drag to change the rule
                hits.Add((tx - 7f, ly - 2f, tx + 7f, y + 21f, 400 + k));
                // beside its tick, clear of the others' ticks: the first and last to the left, the middle two to the right
                bool left = k == 0 || k == ticks.Length - 1;
                string what = drag ? $"{ticks[k].what} {ticks[k].at * 100f:0}%" : ticks[k].what;
                TextP(what, tx + (left ? -3f : 3f), ly, 13, drag ? Ink : InkSoft, left ? 1f : 0f, drag);
            }
            y -= 56f;

            // species (the head dot), biggest first
            TextP("Species = head dot", x, y, 17, Ink, 0f, true); TextP("click to hide", r, y, 13, InkSoft, 1f); y -= 26f;
            var live = new List<PondSpecies.Info>(sim.species.living);
            live.Sort((a, b) => b.count.CompareTo(a.count));
            int shown = Mathf.Min(4, live.Count);
            for (int i = 0; i < shown; i++)
            {
                var s = live[i];
                bool off = hiddenSpecies.Contains(s.id);
                var bc = DietColour(s.diet); var hc = SpeciesColour(s); if (off) { bc.a = 0.3f; hc.a = 0.3f; }
                Glyph(P(x + 10f, y + 5f), Vector3.right, 22f * pt, bc, hc);
                string nm = s.name ?? ("species " + s.id);
                if (nm.Length > 18) nm = nm.Substring(0, 17) + ".";
                TextP(nm, x + 28f, y, 15, off ? OffC : Ink);
                TextP(off ? "hidden" : s.count.ToString(), r, y, 15, off ? OffC : InkSoft, 1f);
                hits.Add((x - 4f, y - 6f, r + 4f, y + 17f, 1000 + s.id));
                y -= 23f;
            }
            if (live.Count > shown) { TextP($"+ {live.Count - shown} more", x + 28f, y, 13, InkSoft); y -= 20f; }
            y -= 12f;

            // the symbols
            TextP("On the map", x, y, 17, Ink, 0f, true); TextP("click to hide", r, y, 13, InkSoft, 1f); y -= 25f;
            void Key(string label, int f, System.Action<Vector3> glyph)
            {
                bool off = f >= 0 && !show[f];
                if (!off) glyph(P(x + 10f, y + 5f));
                else { var gp = P(x + 10f, y + 5f); Line(gp - new Vector3(6f, 0, 0) * pt, gp + new Vector3(6f, 0, 0) * pt, 1.6f * pt, OffC); }
                TextP(label, x + 28f, y, 15, off ? OffC : Ink);
                if (f >= 0) hits.Add((x - 4f, y - 5f, r + 4f, y + 15f, 300 + f));
                y -= 21f;
            }
            Key("leaf, food for grazers", FLeaves, p => Disc(p, 4.5f * pt, KindC[2]));
            Key("eaten leaf (grows back)", FLeaves, p => Disc(p, 4.5f * pt, KindC[2], 0.5f));
            bool eggs = false; foreach (var m in sim.meat) if (m.egg && !m.dead) { eggs = true; break; }
            if (eggs || !show[FEggs]) Key("eggs", FEggs, p => InkDisc(p, 5f * pt, EggC, 1.1f, 0.4f));
            Key("carcass", FCarcass, p => Disc(p, 6f * pt, Carcass));
            if (cfg.plankton > 0) Key("plankton (high tide)", FPlankton, p => Disc(p, 3f * pt, PlanktonC));
            if (cfg.immigrants > 0) Key("sea visitor (hunter)", FVisitors, p => { Disc(p, 8f * pt, Hunt, 0.8f); Glyph(p, Vector3.right, 11f * pt, Hunt, InkSoft); });
            Key("chalk seep (calcium)", FSeeps, p => InkDisc(p, 6.5f * pt, Chalk, 1.4f, 0.3f));
            Key("water, a band per 10 cm", FDepth, p =>
            {
                RectW(p - new Vector3(7f, 0, 6f) * pt, p + new Vector3(0f, 0, 6f) * pt, WaterShallow);
                RectW(p - new Vector3(0f, 0, 6f) * pt, p + new Vector3(7f, 0, 6f) * pt, WaterDeep);
            });

            // the overlays: a chip each (on: inked), and what the ones that are on show
            float yo = y - 46f;
            TextP("Overlays  (keys 1-6)", x, yo + 34f, 17, Ink, 0f, true);
            bool[] on = { senses, current, sediment, trails, inset, graph };
            float cx = x;
            for (int k = 0; k < 6; k++)
            {
                string s = $"{k + 1} {OverlayNames[k]}";
                float w = TextWidth(s, 15, true) / pt + 16f;
                if (cx + w > r + 4f) { cx = x; yo -= 32f; }
                PillP(cx, yo, cx + w, yo + 26f, on[k] ? Ink : ChipOff);
                hits.Add((cx, yo, cx + w, yo + 26f, k));
                TextP(s, cx + 8f, yo + 7f, 15, on[k] ? Card : InkSoft, 0f, true);
                cx += w + 6f;
            }
            float yc = yo - 24f;
            for (int k = 0; k < 6; k++)
            {
                if (!on[k] || k >= 4) continue;                                   // (the close-up and graph explain themselves)
                TextP(OverlaySays[k], x, yc, 15, InkSoft);
                if (k == 2)
                {   // the calcium scale
                    yc -= 16f;
                    for (int q = 0; q < 12; q++) { var cc = CalciumC; cc.a = (q + 0.5f) / 12f; RectP(Mathf.Lerp(x + 30f, r - 30f, q / 12f), yc, Mathf.Lerp(x + 30f, r - 30f, (q + 1) / 12f) + 0.5f, yc + 9f, cc); }
                    TextP("less", x, yc, 13, InkSoft); TextP("more", r, yc, 13, InkSoft, 1f);
                }
                yc -= 20f;
            }
        }

        /// <summary>Under the map: a 1 m scale bar, how much the creatures are blown up, the key back.</summary>
        void BottomStrip(float W)
        {
            float y = MapV0 * Lines - 30f;
            var s0 = Wp(0f, 0f); s0.z = P(0, y).z;
            float metre = 1f * S;
            Line(s0, s0 + new Vector3(metre, 0, 0), 3f * pt, Ink);
            Line(s0 + new Vector3(0, 0, -6f * pt), s0 + new Vector3(0, 0, 6f * pt), 2.2f * pt, Ink);
            Line(s0 + new Vector3(metre, 0, -6f * pt), s0 + new Vector3(metre, 0, 6f * pt), 2.2f * pt, Ink);
            Text("1 m", s0 + new Vector3(metre + 8f * pt, 0, -5f * pt), 15, Ink, 0f, true);
            Text($"creatures drawn {glyphScale:0.#}x life size", s0 + new Vector3(metre + 46f * pt, 0, -5f * pt), 16, InkSoft);
            var e = Wp(mapX1, 0f); e.z = s0.z - 5f * pt;
            Text("M: back to the pool", e, 16, InkSoft, 1f);
        }

        public void Dispose()
        {
            foreach (var o in new Object[] { mapMat, shapeMat, textMat, shapes, text, map })
                if (o != null) { if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o); }
        }
    }
}
