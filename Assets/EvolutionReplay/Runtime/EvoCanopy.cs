using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Planet runs: how wooded the ground is everywhere, for the ground shader (EvoVertexLit, _EVO_GROUND), which
    /// darkens it to forest floor under the woods. A latitude-longitude map (_EvoCanopy, W x H, about 4 m a texel at the
    /// equator): each plant adds its shade round where it stands (trees and nut trees most, bushes less, dead ones a
    /// little, kelp none), softened by a blur. Rebuilt as the playhead moves on (every Every ticks) or jumps, so the
    /// ground follows the woods as they spread and die.</summary>
    public sealed class EvoCanopy
    {
        public const int W = 512, H = 256;
        public const float Every = 500f;
        readonly ReplayData data;
        readonly Texture2D tex;
        readonly float[] acc = new float[W * H], tmp = new float[W * H];
        readonly byte[] px = new byte[W * H];
        float builtTick = float.NegativeInfinity;
        static readonly int TexId = Shader.PropertyToID("_EvoCanopy"), OnId = Shader.PropertyToID("_EvoCanopyOn");

        public EvoCanopy(ReplayData data)
        {
            this.data = data;
            tex = new Texture2D(W, H, TextureFormat.R8, false, true) { name = "Evo Canopy", wrapModeU = TextureWrapMode.Repeat,
                                                                      wrapModeV = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            Shader.SetGlobalTexture(TexId, tex);
            Shader.SetGlobalFloat(OnId, 0f);
        }

        static void Texel(Vector3 p, out int x, out int y)
        {
            var n = p.normalized;
            float u = Mathf.Atan2(n.z, n.x) / (2f * Mathf.PI) + 0.5f, v = Mathf.Asin(Mathf.Clamp(n.y, -1f, 1f)) / Mathf.PI + 0.5f;
            x = Mathf.Clamp(Mathf.FloorToInt(u * W), 0, W - 1); y = Mathf.Clamp(Mathf.FloorToInt(v * H), 0, H - 1);
        }

        public void Update(float tick)
        {
            if (!data.IsPlanet || Mathf.Abs(tick - builtTick) < Every) return;
            builtTick = tick;
            System.Array.Clear(acc, 0, acc.Length);
            for (int b = 0; b < data.bushes.Count; b++)
            {
                int kind = data.HasPlantGenes ? data.PlantAt(b, tick).kind : (int)data.bushes[b].z;
                string kn = kind >= 0 && kind < data.bushKinds.Count ? data.bushKinds[kind] : "";
                if (kn == "kelp") continue;
                var p = data.BushPosP(b, tick);
                if (p.sqrMagnitude < 1f) continue;
                data.BushAt(b, tick, out _, out _, out float vig, out bool dead, out float grown);
                float w = (kn == "tree" || kn == "nut" ? 1f : kn == "island" ? 0.7f : 0.45f) * (dead ? 0.3f : 0.5f + 0.5f * vig) * Mathf.Max(0.2f, grown);
                Texel(p, out int x, out int y);
                acc[y * W + x] += w;
            }
            // soften: a few passes of a small blur (wrapping round in longitude)
            for (int pass = 0; pass < 3; pass++)
            {
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                        tmp[y * W + x] = (acc[y * W + (x + W - 1) % W] + 2f * acc[y * W + x] + acc[y * W + (x + 1) % W]) * 0.25f;
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                        acc[y * W + x] = (tmp[Mathf.Max(0, y - 1) * W + x] + 2f * tmp[y * W + x] + tmp[Mathf.Min(H - 1, y + 1) * W + x]) * 0.25f;
            }
            for (int i = 0; i < px.Length; i++) px[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(acc[i] * 1.6f) * 255f), 0, 255);
            tex.SetPixelData(px, 0);
            tex.Apply(false);
            Shader.SetGlobalFloat(OnId, 1f);
        }
    }
}
