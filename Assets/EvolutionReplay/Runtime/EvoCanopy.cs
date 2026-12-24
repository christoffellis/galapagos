using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Planet runs: how wooded the ground is everywhere, and what colour its woods are, for the ground and grass
    /// shaders. A latitude-longitude map (_EvoCanopy, W x H, about 4 m a texel at the equator):
    /// - a: shade. Each plant adds its shade round where it stands (trees and nut trees most, bushes less, dead ones a
    ///   little, kelp none), softened by a blur. The ground (EvoVertexLit, _EVO_GROUND) darkens to forest floor under it.
    /// - rgb: the leaf colour of the woods round about (each plant's drawn leaf colour, EvoPlants.LeafColourOf, weighted by
    ///   its shade), averaged over a much wider area (a coarse map, blurred: tens of metres), and faded to grey where there
    ///   are few plants. The grass (EvoGrass) leans its hue toward it, so a teal wood's meadow is blue-green and an orange
    ///   one's olive, while staying green.
    /// Rebuilt as the playhead moves on (every Every ticks) or jumps, so the ground follows the woods as they spread and die.</summary>
    public sealed class EvoCanopy
    {
        public const int W = 512, H = 256;
        const int CW = 256, CH = 128;                         // the colour's coarse map (about 8 m a texel at the equator)
        const int SplatR = 3;                                 // how far (texels) a plant's colour reaches
        public const float Every = 500f;
        readonly ReplayData data;
        readonly EvoPlants plants;
        readonly Texture2D tex;
        readonly float[] acc = new float[W * H], tmp = new float[W * H];
        readonly float[] cr = new float[CW * CH], cg = new float[CW * CH], cb = new float[CW * CH], cw = new float[CW * CH], ctmp = new float[CW * CH];
        readonly Color32[] px = new Color32[W * H];
        float builtTick = float.NegativeInfinity;
        static readonly int TexId = Shader.PropertyToID("_EvoCanopy"), OnId = Shader.PropertyToID("_EvoCanopyOn");

        public EvoCanopy(ReplayData data, EvoPlants plants = null)
        {
            this.data = data; this.plants = plants;
            tex = new Texture2D(W, H, TextureFormat.RGBA32, false, true) { name = "Evo Canopy", wrapModeU = TextureWrapMode.Repeat,
                                                                          wrapModeV = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            Shader.SetGlobalTexture(TexId, tex);
            Shader.SetGlobalFloat(OnId, 0f);
        }

        static void UV(Vector3 p, out float u, out float v)
        {
            var n = p.normalized;
            u = Mathf.Atan2(n.z, n.x) / (2f * Mathf.PI) + 0.5f; v = Mathf.Asin(Mathf.Clamp(n.y, -1f, 1f)) / Mathf.PI + 0.5f;
        }

        /// <summary>A few passes of a small [1 2 1] blur, wrapping round in longitude.</summary>
        static void Blur(float[] a, float[] t, int w, int h, int passes)
        {
            for (int pass = 0; pass < passes; pass++)
            {
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        t[y * w + x] = (a[y * w + (x + w - 1) % w] + 2f * a[y * w + x] + a[y * w + (x + 1) % w]) * 0.25f;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        a[y * w + x] = (t[Mathf.Max(0, y - 1) * w + x] + 2f * t[y * w + x] + t[Mathf.Min(h - 1, y + 1) * w + x]) * 0.25f;
            }
        }

        static float Bilinear(float[] a, int w, int h, float u, float v)
        {
            float x = u * w - 0.5f, y = Mathf.Clamp(v * h - 0.5f, 0f, h - 1);
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.Min(Mathf.FloorToInt(y), h - 2);
            float fx = x - x0, fy = y - y0;
            int xa = ((x0 % w) + w) % w, xb = (xa + 1) % w;
            return Mathf.Lerp(Mathf.Lerp(a[y0 * w + xa], a[y0 * w + xb], fx), Mathf.Lerp(a[(y0 + 1) * w + xa], a[(y0 + 1) * w + xb], fx), fy);
        }

        /// <summary>The leaf colour of the woods round p (within reach metres): the strongest tree's, as the map picks it
        /// (an average of a mixed wood is grey); fallback where there's nothing living near. For things made of the local
        /// leaves (a leaf-thatched hut).</summary>
        public Color LocalLeaf(Vector3 p, float tick, float reach, Color fallback)
        {
            if (plants == null) return fallback;
            float best = 0f; var col = fallback;
            for (int b = 0; b < data.bushes.Count; b++)
            {
                var bp = data.BushPosP(b, tick);
                if (bp.sqrMagnitude < 1f) continue;
                float d = (bp - p).magnitude / reach;
                if (d >= 1f) continue;
                int kind = data.HasPlantGenes ? data.PlantAt(b, tick).kind : (int)data.bushes[b].z;
                string kn = kind >= 0 && kind < data.bushKinds.Count ? data.bushKinds[kind] : "";
                if (kn == "kelp") continue;
                data.BushAt(b, tick, out _, out _, out float vig, out bool dead, out float grown);
                if (dead) continue;
                float sc = (kn == "tree" || kn == "nut" ? 1.5f : 0.25f) * (0.5f + 0.5f * vig) * Mathf.Max(0.2f, grown) * (1f - d) * (1f - d);
                if (sc > best) { best = sc; col = plants.LeafColourOf(b, tick); }
            }
            col.a = 1f;
            return col;
        }

        public void Update(float tick)
        {
            if (!data.IsPlanet || Mathf.Abs(tick - builtTick) < Every) return;
            builtTick = tick;
            System.Array.Clear(acc, 0, acc.Length);
            System.Array.Clear(cr, 0, cr.Length); System.Array.Clear(cg, 0, cg.Length); System.Array.Clear(cb, 0, cb.Length); System.Array.Clear(cw, 0, cw.Length);
            for (int b = 0; b < data.bushes.Count; b++)
            {
                int kind = data.HasPlantGenes ? data.PlantAt(b, tick).kind : (int)data.bushes[b].z;
                string kn = kind >= 0 && kind < data.bushKinds.Count ? data.bushKinds[kind] : "";
                if (kn == "kelp") continue;
                var p = data.BushPosP(b, tick);
                if (p.sqrMagnitude < 1f) continue;
                data.BushAt(b, tick, out _, out _, out float vig, out bool dead, out float grown);
                float w = (kn == "tree" || kn == "nut" ? 1f : kn == "island" ? 0.7f : 0.45f) * (dead ? 0.3f : 0.5f + 0.5f * vig) * Mathf.Max(0.2f, grown);
                UV(p, out float u, out float v);
                int x = Mathf.Clamp(Mathf.FloorToInt(u * W), 0, W - 1), y = Mathf.Clamp(Mathf.FloorToInt(v * H), 0, H - 1);
                acc[y * W + x] += w;
                if (plants != null && !dead)
                {
                    // the colour is the strongest tree's round about, not an average: a mixed wood (pink, yellow, teal)
                    // averaged to grey, which pulls nothing. Each plant claims the texels within SplatR of it, scored by
                    // its weight and nearness; each texel keeps its best claim. Trees count most (a carpet of small
                    // bushes outvoted them)
                    float wc = kn == "tree" || kn == "nut" ? w * 1.5f : w * 0.25f;
                    var c = plants.LeafColourOf(b, tick);
                    float fx = u * CW - 0.5f, fy = v * CH - 0.5f;
                    int x0 = Mathf.FloorToInt(fx), y0 = Mathf.FloorToInt(fy);
                    for (int dy = -SplatR; dy <= SplatR + 1; dy++)
                    {
                        int yy = y0 + dy; if (yy < 0 || yy >= CH) continue;
                        for (int dx = -SplatR; dx <= SplatR + 1; dx++)
                        {
                            int xx = ((x0 + dx) % CW + CW) % CW;
                            float d = Mathf.Sqrt((x0 + dx - fx) * (x0 + dx - fx) + (yy - fy) * (yy - fy)) / (SplatR + 1f);
                            if (d >= 1f) continue;
                            float sc = wc * (1f - d) * (1f - d);
                            int k = yy * CW + xx;
                            if (sc > cw[k]) { cw[k] = sc; cr[k] = c.r; cg[k] = c.g; cb[k] = c.b; }
                        }
                    }
                }
            }
            Blur(acc, tmp, W, H, 3);
            for (int k = 0; k < cw.Length; k++) if (cw[k] <= 0f) { cr[k] = cg[k] = cb[k] = 0.5f; }   // unclaimed: grey (no pull), not black at the borders
            Blur(cr, ctmp, CW, CH, 1); Blur(cg, ctmp, CW, CH, 1); Blur(cb, ctmp, CW, CH, 1); Blur(cw, ctmp, CW, CH, 1);   // soften the borders between claims
            for (int y = 0; y < H; y++)
            {
                float v = (y + 0.5f) / H;
                for (int x = 0; x < W; x++)
                {
                    float u = (x + 0.5f) / W;
                    float wsum = Bilinear(cw, CW, CH, u, v);
                    Color c = new Color(0.5f, 0.5f, 0.5f);
                    if (wsum > 1e-4f)
                    {
                        var leaf = new Color(Bilinear(cr, CW, CH, u, v), Bilinear(cg, CW, CH, u, v), Bilinear(cb, CW, CH, u, v));
                        c = Color.Lerp(c, leaf, Mathf.Clamp01(wsum * 4f));       // fading out past a plant's reach: toward grey (no pull)
                    }
                    int i = y * W + x;
                    px[i] = new Color32((byte)Mathf.RoundToInt(Mathf.Clamp01(c.r) * 255f), (byte)Mathf.RoundToInt(Mathf.Clamp01(c.g) * 255f),
                                        (byte)Mathf.RoundToInt(Mathf.Clamp01(c.b) * 255f), (byte)Mathf.RoundToInt(Mathf.Clamp01(acc[i] * 1.6f) * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false);
            Shader.SetGlobalFloat(OnId, 1f);
        }
    }
}
