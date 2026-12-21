using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Unity.VectorGraphics;

namespace EvolutionReplay
{
    /// <summary>The menu's line icons, kept as SVG source (24x24 view box, 2-unit round strokes). Each is parsed and
    /// tessellated by Unity's Vector Graphics module, then rasterised here on the CPU with 4x4 supersampling into a white
    /// alpha texture, so no import settings and no vector shader are needed in a build. Tint them when drawing.</summary>
    public static class MenuIcons
    {
        const string S = "fill='none' stroke='#ffffff' stroke-width='2' stroke-linecap='round' stroke-linejoin='round'";
        static string Svg(string body) => "<svg xmlns='http://www.w3.org/2000/svg' width='24' height='24' viewBox='0 0 24 24'>" + body + "</svg>";

        /// <summary>Grazer: a leaf with its midrib.</summary>
        public static readonly string Leaf = Svg(
            $"<path {S} d='M5 19 C5 11 10.5 5 19 5 C19 13.5 13 19 5 19 Z'/>" +
            $"<path {S} d='M5 19 L12.5 11.5'/>");

        /// <summary>Predator: open jaws, two fangs.</summary>
        public static readonly string Jaws = Svg(
            $"<path {S} d='M3 5 C8 9 16 9 21 5'/>" +
            $"<path {S} d='M5.8 6.8 L7.8 13 L9.6 7.8'/>" +
            $"<path {S} d='M14.4 7.8 L16.2 13 L18.2 6.8'/>" +
            $"<path {S} d='M3 19.5 C8 15.5 16 15.5 21 19.5'/>");

        /// <summary>Bottom feeder: a carcass (a picked-clean fish).</summary>
        public static readonly string Carcass = Svg(
            $"<path {S} d='M4 12 L17 12'/>" +
            $"<path {S} d='M4 12 L2 8.5'/><path {S} d='M4 12 L2 15.5'/>" +
            $"<path {S} d='M7.5 8 C8.5 10 8.5 14 7.5 16'/>" +
            $"<path {S} d='M10.8 7 C11.8 9.5 11.8 14.5 10.8 17'/>" +
            $"<path {S} d='M14 8 C15 10 15 14 14 16'/>" +
            $"<path {S} d='M17 8.3 C19.8 7.4 21.8 9.4 21.8 12 C21.8 14.6 19.8 16.6 17 15.7 Z'/>");

        /// <summary>Hatch: an egg, cracking.</summary>
        public static readonly string Egg = Svg(
            $"<path {S} d='M12 3 C8 3 5 9 5 14 C5 18 8 21 12 21 C16 21 19 18 19 14 C19 9 16 3 12 3 Z'/>" +
            $"<path {S} d='M5.6 11.5 L8.5 13.5 L10.5 11 L13 14 L15.5 11.5 L18.4 13'/>");

        /// <summary>Customise the planet: a ringed globe with a little spark.</summary>
        public static readonly string Planet = Svg(
            $"<circle {S} cx='11' cy='13' r='5.5'/>" +
            $"<path {S} d='M5.2 10.2 C1.5 12.4 1 14.8 3.3 15.6 C6.5 16.8 13.5 14.6 18.4 11.4 C21.6 9.3 21.6 7.4 18.7 7.6'/>" +
            $"<path {S} d='M19 2.5 L19 5.5'/><path {S} d='M17.5 4 L20.5 4'/>");

        public static readonly string Power = Svg(
            $"<path {S} d='M12 3 L12 11'/>" +
            $"<path {S} d='M6.5 6.5 A7.8 7.8 0 1 0 17.5 6.5'/>");

        public static readonly string Expand = Svg(
            $"<path {S} d='M4 9 L4 4 L9 4'/><path {S} d='M15 4 L20 4 L20 9'/><path {S} d='M20 15 L20 20 L15 20'/><path {S} d='M9 20 L4 20 L4 15'/>");

        public static readonly string Shrink = Svg(
            $"<path {S} d='M9 4 L9 9 L4 9'/><path {S} d='M15 4 L15 9 L20 9'/><path {S} d='M20 15 L15 15 L15 20'/><path {S} d='M4 15 L9 15 L9 20'/>");

        static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();

        /// <summary>The icon as a size x size texture (white, coverage in alpha); null if the SVG would not parse.</summary>
        public static Texture2D Get(string svg, int size = 128)
        {
            string key = size + svg;
            if (cache.TryGetValue(key, out var have) && have != null) return have;
            Texture2D tex = null;
            try { tex = Rasterise(svg, size); }
            catch (System.Exception e) { Debug.LogWarning("[EvolutionReplay] menu icon failed: " + e.Message); }
            cache[key] = tex;
            return tex;
        }

        static Texture2D Rasterise(string svg, int size)
        {
            var info = SVGParser.ImportSVG(new StringReader(svg), 0f, 1f, 0, 0, false);
            var opts = new VectorUtils.TessellationOptions { StepDistance = 0.05f, MaxCordDeviation = 0.01f, MaxTanAngleDeviation = 0.02f, SamplingStepSize = 0.005f };
            var geoms = VectorUtils.TessellateScene(info.Scene, opts, null);
            const int SS = 4;
            int G = size * SS;
            var hit = new bool[G * G];
            float k = G / 24f;
            foreach (var g in geoms)
            {
                if (g.Vertices == null || g.Indices == null || g.Color.a <= 0f) continue;
                var v = new Vector2[g.Vertices.Length];
                for (int i = 0; i < v.Length; i++) v[i] = g.WorldTransform.MultiplyPoint(g.Vertices[i]) * k;
                for (int t = 0; t + 2 < g.Indices.Length; t += 3)
                    FillTri(hit, G, v[g.Indices[t]], v[g.Indices[t + 1]], v[g.Indices[t + 2]]);
            }
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int n = 0;
                    for (int sy = 0; sy < SS; sy++)
                        for (int sx = 0; sx < SS; sx++)
                            if (hit[(y * SS + sy) * G + x * SS + sx]) n++;
                    px[(size - 1 - y) * size + x] = new Color32(255, 255, 255, (byte)(n * 255 / (SS * SS)));     // SVG is y down
                }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "Menu icon", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, hideFlags = HideFlags.HideAndDontSave };
            tex.SetPixels32(px); tex.Apply(true, true);
            return tex;
        }

        static void FillTri(bool[] hit, int G, Vector2 a, Vector2 b, Vector2 c)
        {
            float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
            if (Mathf.Abs(area) < 1e-6f) return;
            float s = Mathf.Sign(area);
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)))), x1 = Mathf.Min(G - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y)))), y1 = Mathf.Min(G - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float w0 = ((b.x - a.x) * (py - a.y) - (b.y - a.y) * (px - a.x)) * s;
                    float w1 = ((c.x - b.x) * (py - b.y) - (c.y - b.y) * (px - b.x)) * s;
                    float w2 = ((a.x - c.x) * (py - c.y) - (a.y - c.y) * (px - c.x)) * s;
                    if (w0 >= 0f && w1 >= 0f && w2 >= 0f) hit[y * G + x] = true;
                }
        }
    }
}
