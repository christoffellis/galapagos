using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>A starfield for planet runs: a few thousand tiny points on a big sphere that follows the camera,
    /// turning with the sky (the sim's sun goes round once a day, so the stars do too). They show at night and
    /// in space, fade out in daylight, and the planet hides those below the horizon.</summary>
    public sealed class EvoStars
    {
        readonly Mesh mesh;
        readonly Material mat;
        RenderParams rp;
        public float radius = 1250f;          // inside the camera's far clip (1500)
        static readonly int FadeId = Shader.PropertyToID("_Fade");

        public EvoStars(Shader shader, int count = 3200, int seed = 9)
        {
            mat = new Material(shader) { name = "Evo Stars" };
            rp = new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
                                         worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
            var rng = new System.Random(seed);
            var v = new Vector3[count * 4]; var c = new Color32[count * 4]; var t = new int[count * 6];
            for (int i = 0; i < count; i++)
            {
                // uniform on the sphere, a little denser along a band (a milky way)
                Vector3 d;
                do d = new Vector3((float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1);
                while (d.sqrMagnitude > 1f || d.sqrMagnitude < 1e-4f);
                d.Normalize();
                if (i % 3 == 0) { d.y *= 0.18f; d.Normalize(); d = Quaternion.Euler(0, 0, 62f) * d; }
                // brightness: mostly faint, a few bright; colour from blue-white to warm
                float u = (float)rng.NextDouble();
                float bright = Mathf.Lerp(0.25f, 1f, u * u * u) * (i % 3 == 0 ? 0.7f : 1f);
                float size = Mathf.Lerp(0.0012f, 0.0034f, Mathf.Pow((float)rng.NextDouble(), 3f)) * (0.7f + 0.6f * bright);
                float tint = (float)rng.NextDouble();
                Color col = tint < 0.2f ? EvoPalette.Light(48, 1.01f) : tint > 0.85f ? EvoPalette.Light(63, 1.02f) : EvoPalette.Light(9, 0.97f);
                col *= bright * 1.6f;
                var a = Vector3.Cross(d, Mathf.Abs(d.y) < 0.9f ? Vector3.up : Vector3.right).normalized * size;
                var b = Vector3.Cross(d, a).normalized * size;
                int o = i * 4;
                v[o] = d - a - b; v[o + 1] = d + a - b; v[o + 2] = d + a + b; v[o + 3] = d - a + b;
                for (int k = 0; k < 4; k++) c[o + k] = col;
                int q = i * 6;
                t[q] = o; t[q + 1] = o + 1; t[q + 2] = o + 2; t[q + 3] = o; t[q + 4] = o + 2; t[q + 5] = o + 3;
            }
            mesh = new Mesh { name = "Stars", indexFormat = IndexFormat.UInt32 };
            mesh.vertices = v; mesh.colors32 = c; mesh.triangles = t;
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
        }

        /// <summary>visible 0..1; spin: the sky's rotation (the sun's hour angle, radians).</summary>
        public void Draw(Vector3 camPos, float visible, float spin)
        {
            if (visible < 0.01f) return;
            mat.SetFloat(FadeId, visible);
            var m = Matrix4x4.TRS(camPos, Quaternion.AngleAxis(-spin * Mathf.Rad2Deg, Vector3.up), Vector3.one * radius);
            Graphics.RenderMesh(rp, mesh, 0, m);
        }
    }
}
