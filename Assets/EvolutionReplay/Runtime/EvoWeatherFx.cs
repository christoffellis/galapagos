using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>Rain and snow falling round the camera on a planet, where the weather map rains (EvoClimate.hlsl EvoRain).
    ///
    /// Cheap by design: one static mesh of quads made once and one draw a frame, every drop placed and moved in the vertex
    /// shader (Evolution/Weather): the drops wrap round a box about the camera, fall along the local down and drift with
    /// the wind. Each asks the weather map at its own place whether it rains there, and the cold whether it is snow, so
    /// showers start and stop at the bands' edges and turn to snow on their own. The CPU only checks the weather at the
    /// camera and what it looks at: when it's dry there (or the camera is up above the cloud deck) nothing is drawn.</summary>
    public sealed class EvoWeatherFx : IDisposable
    {
        public const int Drops = 5000;
        /// <summary>Profiling: draw nothing (EvoFrameProfile -profAlt noweather).</summary>
        public static bool skipDraw;
        /// <summary>Tests and profiling: rain (or snow) everywhere, whatever the weather map says.</summary>
        public static bool force;

        const float CloudDeck = 64f;           // EvoReplayDirector.BuildClouds: the rain falls from under it
        readonly Mesh mesh;
        readonly Material mat;
        RenderParams rp;
        float shown;                            // eased in and out (a shower starts, it doesn't switch on)
        static readonly int RainShowId = Shader.PropertyToID("_EvoRainShow"), RainForceId = Shader.PropertyToID("_EvoRainForce");
        static readonly int ShowId = Shader.PropertyToID("_Show"), ForceId = Shader.PropertyToID("_Force"), SnowId = Shader.PropertyToID("_Snow");
        float snowK = -1f;

        public EvoWeatherFx(Shader shader)
        {
            mat = new Material(shader) { name = "Evo Weather" };
            // a quad a drop: corners in the position (x across, y along), the drop's seed in uv0 (xyz where in the box,
            // w which kind and whether it shows)
            var v = new Vector3[Drops * 4]; var uv = new Vector4[Drops * 4]; var t = new int[Drops * 6];
            var rng = new System.Random(7);
            for (int i = 0; i < Drops; i++)
            {
                var seed = new Vector4((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble());
                for (int c = 0; c < 4; c++)
                {
                    v[i * 4 + c] = new Vector3((c & 1) - 0.5f, (c >> 1) - 0.5f, 0f);
                    uv[i * 4 + c] = seed;
                }
                int b = i * 4;
                t[i * 6] = b; t[i * 6 + 1] = b + 2; t[i * 6 + 2] = b + 1;
                t[i * 6 + 3] = b + 1; t[i * 6 + 4] = b + 2; t[i * 6 + 5] = b + 3;
            }
            mesh = new Mesh { name = "Evo Weather" };
            mesh.vertices = v; mesh.SetUVs(0, uv); mesh.triangles = t;
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);    // (placed in the shader: never culled on the CPU)
            mesh.UploadMeshData(true);
            rp = new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
                                         worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
        }

        /// <summary>The rain at the camera and where it looks (0..1), as the shader will find it: is it worth drawing.</summary>
        public static float WetNear(EvoPlanet planet, Vector3 camPos, Vector3 target, float tick)
            => Mathf.Max(planet.Weather(camPos, tick).y, planet.Weather(target, tick).y);

        public void Draw(ReplayData data, Vector3 camPos, Vector3 target, float tick, float dt)
        {
            Shader.SetGlobalFloat(RainForceId, force ? 1f : 0f);
            if (!data.IsPlanet || data.planet == null) { shown = 0f; Shader.SetGlobalFloat(RainShowId, 0f); return; }
            float alt = camPos.magnitude - data.planet.R;
            bool want = force || (alt < CloudDeck - 2f && WetNear(data.planet, camPos, target, tick) > 0.58f);
            shown = Mathf.MoveTowards(shown, want ? 1f : 0f, Mathf.Max(0f, dt) * 0.7f);
            if (force) shown = 1f;
            // rings on the water come and go with the drops (EvoWaterStyle.hlsl EvoRainRings)
            Shader.SetGlobalFloat(RainShowId, skipDraw ? 0f : shown);
            if (shown <= 0.001f || skipDraw) return;
            // snow or rain: by the cold of the ground in view (as the HUD's "freezing"), eased so a front turns it over
            // gradually; a share of the drops by how cold, so the change is sleet, not a switch
            float T = data.planet.Temperature(target, tick, data.ElevationAt(target));
            float want01 = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.2f, 0.11f, T));
            snowK = snowK < 0f || force ? want01 : Mathf.MoveTowards(snowK, want01, Mathf.Max(0f, dt) * 0.3f);
            mat.SetFloat(SnowId, snowK);
            mat.SetFloat(ShowId, shown);
            mat.SetFloat(ForceId, force ? 1f : 0f);
            Graphics.RenderMesh(rp, mesh, 0, Matrix4x4.identity);
        }

        public void Dispose()
        {
            Shader.SetGlobalFloat(RainShowId, 0f); Shader.SetGlobalFloat(RainForceId, 0f);
            if (mesh != null) { if (Application.isPlaying) UnityEngine.Object.Destroy(mesh); else UnityEngine.Object.DestroyImmediate(mesh); }
            if (mat != null) { if (Application.isPlaying) UnityEngine.Object.Destroy(mat); else UnityEngine.Object.DestroyImmediate(mat); }
        }
    }
}
