using EvolutionReplay.Pond.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Pond
{
    /// <summary>The light shafts under the surface (Hidden/Evolution/PondRays): a box round the pool's water, drawn while
    /// the camera is in it, each pixel marching its view ray through the sunlight the ripples focus. The ripple focus
    /// pattern is a small tiling texture made here once (two layers of soft cell seams, like the caustics on the bed).
    /// One draw a frame, nothing when the camera is above the water or at night.</summary>
    public sealed class PondRays : System.IDisposable
    {
        const float S = PondBody.Scale;
        readonly PondSim sim;
        readonly Material mat;
        readonly Texture2D tex;
        readonly Mesh box;
        [Tooltip("How bright the shafts are (0 = off)")]
        public float strength = 1.4f;
        public int steps = 10;
        static readonly int SurfaceId = Shader.PropertyToID("_Surface"), BoxMinId = Shader.PropertyToID("_BoxMin"),
                            BoxMaxId = Shader.PropertyToID("_BoxMax"), ClarityId = Shader.PropertyToID("_Clarity"),
                            StrengthId = Shader.PropertyToID("_Strength"), StepsId = Shader.PropertyToID("_Steps");

        public bool Available => mat != null;
        static float MeanF = 0.1f;            // the focus pattern's mean (the shader takes the even haze away)

        public PondRays(PondSim sim, Shader shader = null)
        {
            this.sim = sim;
            if (shader == null) shader = Shader.Find("Hidden/Evolution/PondRays");
            if (shader == null || !shader.isSupported) return;
            tex = FocusTexture(128);
            mat = new Material(shader) { renderQueue = 2995 };
            mat.SetTexture("_RayTex", tex);
            mat.SetFloat("_MeanF", MeanF);
            box = Cube();
        }

        /// <summary>Soft seams between jittered cells (Voronoi F2 - F1), tiling: r and g from two different cell sets.</summary>
        static Texture2D FocusTexture(int n)
        {
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "Pond Ray Focus" };
            var px = new Color32[n * n];
            float[] a = Seams(n, 8, 11, 0.13f), b = Seams(n, 4, 29, 0.45f);
            double ma = 0, mb = 0;
            for (int i = 0; i < n * n; i++) { px[i] = new Color32((byte)(a[i] * 255), (byte)(b[i] * 255), 0, 255); ma += a[i] * a[i]; mb += b[i]; }
            MeanF = (float)(ma / (n * n) * (0.3 + 0.7 * mb / (n * n)));
            t.SetPixels32(px); t.Apply(false, true);
            return t;
        }

        static float[] Seams(int n, int cells, int seed, float width)
        {
            var rng = new System.Random(seed);
            var pts = new Vector2[cells * cells];
            for (int j = 0; j < cells; j++)
                for (int i = 0; i < cells; i++) pts[j * cells + i] = new Vector2(i + 0.15f + 0.7f * (float)rng.NextDouble(), j + 0.15f + 0.7f * (float)rng.NextDouble());
            var o = new float[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    var p = new Vector2((x + 0.5f) / n * cells, (y + 0.5f) / n * cells);
                    float f1 = 1e9f, f2 = 1e9f;
                    int cx = Mathf.FloorToInt(p.x), cy = Mathf.FloorToInt(p.y);
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                        {
                            int ix = cx + dx, iy = cy + dy;
                            int wx = ((ix % cells) + cells) % cells, wy = ((iy % cells) + cells) % cells;
                            var c = pts[wy * cells + wx] + new Vector2(ix - wx, iy - wy);
                            float d = (c - p).magnitude;
                            if (d < f1) { f2 = f1; f1 = d; } else if (d < f2) f2 = d;
                        }
                    float e = Mathf.Clamp01(1f - (f2 - f1) / width);
                    o[y * n + x] = e * e * (3 - 2 * e);
                }
            return o;
        }

        static Mesh Cube()
        {
            var m = new Mesh { name = "Pond Rays Box" };
            var v = new Vector3[8];
            for (int i = 0; i < 8; i++) v[i] = new Vector3((i & 1) - 0.5f, ((i >> 1) & 1) - 0.5f, ((i >> 2) & 1) - 0.5f);
            m.vertices = v;
            m.triangles = new[] { 0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5 };
            m.RecalculateBounds();
            return m;
        }

        static readonly int GradId = Shader.PropertyToID("_Grad"), FogDenId = Shader.PropertyToID("_FogDen");

        /// <summary>grad: what the far haze gains toward the surface (PondDirector.Underwater), fogDensity its exp2 fog.</summary>
        public void Draw(Camera cam, float clarity, Color grad, float fogDensity)
        {
            if (mat == null) return;
            float surface = sim.world.water * S;
            if (cam.transform.position.y > surface - 0.05f) return;
            mat.SetColor(GradId, grad); mat.SetFloat(FogDenId, fogDensity);
            float margin = 0.8f * S, w = sim.cfg.width * S;
            var mn = new Vector3(-margin, -0.6f * sim.cfg.depth * S, -margin);
            var mx = new Vector3(w + margin, surface, w + margin);
            if (sim.cfg.bankWidth > 0) mx.x += sim.cfg.bankWidth * S;
            var cp = cam.transform.position;                       // drawn from the inside only (each pixel one face)
            if (cp.x < mn.x || cp.z < mn.z || cp.x > mx.x || cp.z > mx.z || cp.y < mn.y) return;
            mat.SetFloat(SurfaceId, surface);
            mat.SetVector(BoxMinId, mn); mat.SetVector(BoxMaxId, mx);
            mat.SetFloat(ClarityId, clarity);
            mat.SetFloat(StrengthId, sim.sun > 0.02f ? strength * Mathf.Clamp01(sim.sun * 2.5f) : 0f);
            mat.SetFloat(StepsId, steps);
            var c = (mn + mx) * 0.5f;
            var rp = new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, worldBounds = new Bounds(c, mx - mn) };
            Graphics.RenderMesh(rp, box, 0, Matrix4x4.TRS(c, Quaternion.identity, mx - mn));
            PondStats.Add(PondStats.Layer.Water, box, 1);
        }

        public void Dispose()
        {
            if (mat != null) Object.Destroy(mat);
            if (tex != null) Object.Destroy(tex);
            if (box != null) Object.Destroy(box);
        }
    }
}
