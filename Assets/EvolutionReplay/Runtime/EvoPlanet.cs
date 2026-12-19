using System.Collections.Generic;
using UnityEngine;
using static EvolutionReplay.MiniJson;

namespace EvolutionReplay
{
    /// <summary>The planet runs' geometry and climate, mirroring the sim's planet.py.
    /// Sim space is right-handed with z up (the poles); Unity space is the same point with y and z swapped
    /// (Unity y up = the sim's north pole). The planet sits at the Unity origin.</summary>
    public sealed class EvoPlanet
    {
        public float R = 158f;
        public float day = 600f, year = 12000f, tilt = 0.41f, lapse = 0.02f;
        // the star and the air the run was made with (main menu; SimConfig), and what follows from them for the viewer
        public Sim.StarType star = Sim.StarType.G;
        public Sim.Atmosphere air = Sim.Atmosphere.Earth;
        public float warm;                               // greenhouse warmth, temperature units (Sim.AirEffects.Warmth)
        public float leafCentre = 0.31f;                 // the leaf hue the light favours most (EvoPlants.LeafCentre)
        public Color sunTint = Color.white, skyTint = Color.white;   // the light's colour against the Sun through Earth's air (EvoLighting)
        /// <summary>The loaded planet's warmth, for the static MeanTemperature (0 until a planet run is loaded).</summary>
        public static float Warm;
        static double D(object o) => o == null ? 0.0 : System.Convert.ToDouble(o, System.Globalization.CultureInfo.InvariantCulture);
        public readonly Vector3[] weatherDir = new Vector3[6];   // sim space
        public readonly float[] weatherFreq = new float[6], weatherSpeed = new float[6], weatherPhase = new float[6];
        static readonly Vector3[,] Faces =
        {
            { new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1) },
            { new Vector3(-1, 0, 0), new Vector3(0, 0, 1), new Vector3(0, 1, 0) },
            { new Vector3(0, 1, 0), new Vector3(0, 0, 1), new Vector3(1, 0, 0) },
            { new Vector3(0, -1, 0), new Vector3(1, 0, 0), new Vector3(0, 0, 1) },
            { new Vector3(0, 0, 1), new Vector3(1, 0, 0), new Vector3(0, 1, 0) },
            { new Vector3(0, 0, -1), new Vector3(0, 1, 0), new Vector3(1, 0, 0) },
        };
        const float QP = Mathf.PI / 4f;

        public static EvoPlanet FromJson(Dictionary<string, object> o)
        {
            var p = new EvoPlanet { R = F(Get(o, "R")), day = F(Get(o, "day")), year = F(Get(o, "year")), tilt = F(Get(o, "tilt")) };
            if (Get(o, "lapse") != null) p.lapse = F(Get(o, "lapse"));
            // the star and the air (runs made before they could be chosen: the Sun and Earth's air)
            if (Get(o, "star") != null && System.Enum.TryParse(S(Get(o, "star")), out Sim.StarType st)) p.star = st;
            if (Get(o, "air") != null) { var a = L(Get(o, "air")); p.air = new Sim.Atmosphere { n2 = D(a[0]), o2 = D(a[1]), co2 = D(a[2]), ch4 = D(a[3]) }; }
            if (Get(o, "warm") != null) p.warm = F(Get(o, "warm"));
            if (Get(o, "leaf_centre") != null) p.leafCentre = F(Get(o, "leaf_centre"));
            Warm = p.warm;
            Sim.LeafLight.LightTints(p.star, p.air, out p.sunTint, out p.skyTint);
            var w = O(Get(o, "weather"));
            var dirs = L(Get(w, "dirs")); var fr = L(Get(w, "freq")); var sp = L(Get(w, "speed")); var ph = L(Get(w, "phase"));
            for (int k = 0; k < 6; k++)
            {
                var d = L(dirs[k]);
                p.weatherDir[k] = new Vector3(F(d[0]), F(d[1]), F(d[2]));
                p.weatherFreq[k] = F(fr[k]); p.weatherSpeed[k] = F(sp[k]); p.weatherPhase[k] = F(ph[k]);
            }
            return p;
        }

        // ------------------------------------------------------------ spaces
        public static Vector3 ToUnity(Vector3 s) => new Vector3(s.x, s.z, s.y);
        public static Vector3 ToSim(Vector3 u) => new Vector3(u.x, u.z, u.y);

        /// <summary>Local frame at a Unity-space point: east, north (along the surface) and up.
        /// Headings in the replay are angles from east toward north.</summary>
        public static void Frame(Vector3 pU, out Vector3 east, out Vector3 north, out Vector3 up)
        {
            up = pU.normalized;
            var s = ToSim(up);
            var e = Vector3.Cross(new Vector3(0, 0, 1), s);              // sim maths (right-handed), then swap
            if (e.sqrMagnitude < 1e-10f) e = new Vector3(1, 0, 0);
            e.Normalize();
            var nn = Vector3.Cross(s, e);
            east = ToUnity(e); north = ToUnity(nn);
        }

        /// <summary>Rotation whose local x/y/z are east/up/north at a point: lay flat-world placement onto the sphere.</summary>
        public static Quaternion FrameRotation(Vector3 pU)
        {
            Frame(pU, out _, out var north, out var up);
            return Quaternion.LookRotation(north, up);
        }

        // ------------------------------------------------------------ cube map (sim space)
        public static int FaceOf(Vector3 s)
        {
            float ax = Mathf.Abs(s.x), ay = Mathf.Abs(s.y), az = Mathf.Abs(s.z);
            if (ax >= ay && ax >= az) return s.x > 0 ? 0 : 1;
            if (ay >= az) return s.y > 0 ? 2 : 3;
            return s.z > 0 ? 4 : 5;
        }

        /// <summary>Face and fractional cell coordinates (0..N across the face) of a sim-space point.</summary>
        public static int FaceCoords(Vector3 s, int N, out float fi, out float fj)
        {
            int f = FaceOf(s);
            float pn = Vector3.Dot(s, Faces[f, 0]), pu = Vector3.Dot(s, Faces[f, 1]), pv = Vector3.Dot(s, Faces[f, 2]);
            fi = (Mathf.Atan2(pu, pn) / (2 * QP) + 0.5f) * N;
            fj = (Mathf.Atan2(pv, pn) / (2 * QP) + 0.5f) * N;
            return f;
        }

        public static int CellOf(Vector3 s, int N)
        {
            int f = FaceCoords(s, N, out float fi, out float fj);
            int i = Mathf.Clamp((int)fi, 0, N - 1), j = Mathf.Clamp((int)fj, 0, N - 1);
            return f * N * N + i * N + j;
        }

        /// <summary>Unit sim-space direction through fractional cell coordinates of a face.</summary>
        public static Vector3 FaceDir(int f, float fi, float fj, int N)
        {
            float a = (fi / N - 0.5f) * 2 * QP, b = (fj / N - 0.5f) * 2 * QP;
            return (Faces[f, 0] + Mathf.Tan(a) * Faces[f, 1] + Mathf.Tan(b) * Faces[f, 2]).normalized;
        }

        /// <summary>Bilinear sample of a per-cell field (N x N per face) at a sim-space point (edges clamp within the face).</summary>
        public static float Sample(float[] field, Vector3 s, int N)
        {
            int f = FaceCoords(s, N, out float fi, out float fj);
            fi -= 0.5f; fj -= 0.5f;
            int i = Mathf.FloorToInt(fi), j = Mathf.FloorToInt(fj);
            float u = fi - i, v = fj - j;
            int i0 = Mathf.Clamp(i, 0, N - 1), i1 = Mathf.Clamp(i + 1, 0, N - 1), j0 = Mathf.Clamp(j, 0, N - 1), j1 = Mathf.Clamp(j + 1, 0, N - 1);
            int o = f * N * N;
            return Mathf.Lerp(Mathf.Lerp(field[o + i0 * N + j0], field[o + i1 * N + j0], u),
                              Mathf.Lerp(field[o + i0 * N + j1], field[o + i1 * N + j1], u), v);
        }

        // ------------------------------------------------------------ climate (same formulas as planet.py)
        public float Declination(float t) => tilt * Mathf.Sin(2 * Mathf.PI * t / year);

        /// <summary>Unity-space unit vector toward the sun.</summary>
        public Vector3 SunDir(float t)
        {
            float decl = Declination(t), h = 2 * Mathf.PI * t / day, c = Mathf.Cos(decl);
            return ToUnity(new Vector3(c * Mathf.Cos(h), c * Mathf.Sin(h), Mathf.Sin(decl)));
        }

        public float Daylight(Vector3 pU, float t) => Mathf.Max(0f, Vector3.Dot(pU.normalized, SunDir(t)));

        /// <summary>(temperature anomaly -1..1, rain 0..1) at a Unity-space point.</summary>
        public Vector2 Weather(Vector3 pU, float t)
        {
            var n = ToSim(pU.normalized);
            float wt = 0, wr = 0;
            for (int k = 0; k < 6; k++)
            {
                float v = Mathf.Sin(Vector3.Dot(n, weatherDir[k]) * weatherFreq[k] + weatherSpeed[k] * t + weatherPhase[k]);
                if (k < 3) wt += v / 3f; else wr += v / 3f;
            }
            return new Vector2(wt, Mathf.Clamp01(0.5f + 0.7f * wr));
        }

        public float Temperature(Vector3 pU, float t) => Temperature(pU, t, 0f);

        public float Temperature(Vector3 pU, float t, float elev)
        {
            var n = pU.normalized;
            float lat = Mathf.Asin(Mathf.Clamp(n.y, -1f, 1f));
            float b = Mathf.Max(0f, Mathf.Cos(lat - 0.8f * Declination(t)));
            float light = Daylight(pU, t);
            return Mathf.Clamp(0.02f + 0.98f * Mathf.Pow(b, 1.6f) + 0.12f * Weather(pU, t).x - 0.07f * (1f - light)
                               - lapse * Mathf.Max(0f, elev - 3f) + warm, 0f, 1.1f);
        }

        /// <summary>The year-round average temperature of a place (latitude only): sets its ground colour.</summary>
        public static float MeanTemperature(Vector3 pU, float elev = 0f)
        {
            float lat = Mathf.Asin(Mathf.Clamp(pU.normalized.y, -1f, 1f));
            return Mathf.Clamp01(0.02f + 0.98f * Mathf.Pow(Mathf.Max(0f, Mathf.Cos(lat)), 1.6f) - 0.035f - 0.02f * Mathf.Max(0f, elev - 3f) + Warm);
        }

        /// <summary>Shader globals for snow, cloud shadows and the cloud layer (EvoClimate.hlsl).</summary>
        public void UploadShaderGlobals(float t)
        {
            var dirs = new Vector4[6]; var waves = new Vector4[6];
            for (int k = 0; k < 6; k++)
            {
                var d = ToUnity(weatherDir[k]);
                dirs[k] = new Vector4(d.x, d.y, d.z, weatherFreq[k]);
                // phase advanced on the CPU in double precision (big tick counts lose precision on the GPU)
                double ph = (double)weatherSpeed[k] * t + weatherPhase[k];
                ph -= System.Math.Floor(ph / (2 * System.Math.PI)) * 2 * System.Math.PI;
                waves[k] = new Vector4((float)ph, 0, 0, 0);
            }
            Shader.SetGlobalVectorArray("_EvoWeatherDir", dirs);
            Shader.SetGlobalVectorArray("_EvoWeatherPhase", waves);
            var sun = SunDir(t);
            Shader.SetGlobalVector("_EvoSunDir", new Vector4(sun.x, sun.y, sun.z, Declination(t)));
            Shader.SetGlobalFloat("_EvoPlanetR", R);
            Shader.SetGlobalFloat("_EvoWarm", warm);
        }
    }
}
