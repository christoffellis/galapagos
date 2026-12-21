using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Planet: where the country is dry (savannah gold grass, flat-topped trees, bladder pods and spiny nubs), for
    /// the ground and grass shaders and the CPU's ground cover and crowns alike. Runs made with the rain map (SimRun.Rain,
    /// ReplayData.rain) say it: aridity is 1 - the climate's mean rain (as plants feel it: more CO2, less thirst), and dry
    /// warm ground is the dry country. Older runs
    /// have no rain map: the dry belt is the hottest ground (mean temperature above about 0.86), as it always was.
    /// The map goes to the shaders as a latitude-longitude texture (_EvoArid, as EvoCanopy's, wrapping east-west), and the
    /// CPU samples the same pixels, so the ground cover's dry kinds and the shader's dry soil agree.</summary>
    public static class EvoArid
    {
        public const int W = 512, H = 256;
        static float[] px;                     // aridity per texel, 0..1 (null: no rain map)
        static Texture2D tex;
        static ReplayData builtFor;
        static readonly int TexId = Shader.PropertyToID("_EvoArid"), OnId = Shader.PropertyToID("_EvoAridOn");

        /// <summary>A rain map is loaded (the run was made with SimConfig.rainMap).</summary>
        public static bool On => px != null;

        /// <summary>Take the run's rain map (or none). Cheap to call again for the same run.</summary>
        public static void Init(ReplayData data)
        {
            if (data == builtFor && (px != null) == (data?.rain != null)) return;
            builtFor = data;
            if (data == null || data.rain == null || data.waterNW <= 0)
            {
                px = null;
                Shader.SetGlobalFloat(OnId, 0f);
                return;
            }
            px = new float[W * H];
            var bytes = new byte[W * H];
            // as the sim's plants feel it: CO2 stretches the water (Sim.AirEffects.WaterUse; 1 for Earth's air)
            float wue = data.planet != null ? (float)Sim.AirEffects.WaterUse(data.planet.air) : 1f;
            for (int y = 0; y < H; y++)
            {
                float lat = ((y + 0.5f) / H - 0.5f) * Mathf.PI, cl = Mathf.Cos(lat), sl = Mathf.Sin(lat);
                for (int x = 0; x < W; x++)
                {
                    float lon = ((x + 0.5f) / W - 0.5f) * 2f * Mathf.PI;
                    var dirU = new Vector3(cl * Mathf.Cos(lon), sl, cl * Mathf.Sin(lon));      // as EvoGrassCanopyUV inverts
                    float a = 1f - Mathf.Clamp01(EvoPlanet.Sample(data.rain, EvoPlanet.ToSim(dirU), data.waterNW) * wue);
                    px[y * W + x] = a;
                    bytes[y * W + x] = (byte)Mathf.RoundToInt(a * 255f);
                }
            }
            if (tex == null)
                tex = new Texture2D(W, H, TextureFormat.R8, false, true)
                      { name = "EvoArid", wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixelData(bytes, 0);
            tex.Apply(false, false);
            Shader.SetGlobalTexture(TexId, tex);
            Shader.SetGlobalFloat(OnId, 1f);
        }

        /// <summary>Aridity at a Unity-space point, 0 wet .. 1 desert (bilinear over the texels; 0 without a rain map).</summary>
        public static float Aridity(Vector3 pU)
        {
            if (px == null) return 0f;
            var un = pU.normalized;
            float u = Mathf.Atan2(un.z, un.x) * 0.15915494f + 0.5f, v = Mathf.Asin(Mathf.Clamp(un.y, -1f, 1f)) * 0.31830989f + 0.5f;
            float fx = u * W - 0.5f, fy = Mathf.Clamp(v * H - 0.5f, 0f, H - 1.001f);
            int x0 = Mathf.FloorToInt(fx), y0 = (int)fy;
            float tx = fx - x0, ty = fy - y0;
            int xa = ((x0 % W) + W) % W, xb = (xa + 1) % W, y1 = Mathf.Min(H - 1, y0 + 1);
            return Mathf.Lerp(Mathf.Lerp(px[y0 * W + xa], px[y0 * W + xb], tx), Mathf.Lerp(px[y1 * W + xa], px[y1 * W + xb], tx), ty);
        }

        /// <summary>How much a place is dry country, 0..1, at temperature T (EvoGrass.hlsl EvoAridDry does the same per
        /// pixel). With a rain map: dry and warm; without: the old dry belt, the hottest ground.</summary>
        public static float Dry(Vector3 pU, float T)
        {
            if (px == null) return Mathf.Clamp01((T - 0.86f) * 6f);
            return Smooth(0.45f, 0.85f, Aridity(pU)) * Smooth(0.3f, 0.55f, T);
        }

        static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }
    }
}
