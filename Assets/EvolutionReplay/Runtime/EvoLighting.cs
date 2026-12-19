using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace EvolutionReplay
{
    /// <summary>Soft lighting that follows the sim's day/night cycle (600 ticks a day):
    /// warm low sun with soft shadows, blue moonlight, sky/ground ambient, fog, and a post-processing
    /// volume (bloom for glowing animals, ACES, gentle colour grade, vignette, depth of field).</summary>
    public sealed class EvoLighting
    {
        public const float DayTicks = 600f;
        public Light sun;
        public Volume volume;
        public DepthOfField dof;
        Material sky;
        static readonly int SkyAmbient = Shader.PropertyToID("_EvoSkyAmbient");
        static readonly int GroundAmbient = Shader.PropertyToID("_EvoGroundAmbient");

        public bool depthOfField = true;
        /// <summary>Planet: light the place the camera looks at as if the sun were high overhead (any time of day).</summary>
        public bool fullSun;
        /// <summary>Planet: how bright nights are (moonlight and the night sky's ambient). 1 = the default.</summary>
        public float nightBrightness = 1f;
        /// <summary>Planet, with fullSun (shot tools): the sun straight under where we look instead (midnight).</summary>
        public bool forceNight;
        public Light moon;
        /// <summary>How visible the stars should be (night, or out in space), and the sky's spin: set by ApplyPlanet.</summary>
        public float starVisibility, skySpin;

        public EvoLighting(Camera cam)
        {
            var go = new GameObject("Evo Sun");
            sun = go.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.85f;
            sun.shadowBias = 0.03f;
            sun.shadowNormalBias = 0.3f;
            RenderSettings.sun = sun;
            // moonlight: a soft blue fill from the opposite side, so the night side of the planet isn't black
            var mgo = new GameObject("Evo Moon");
            moon = mgo.AddComponent<Light>();
            moon.type = LightType.Directional;
            moon.shadows = LightShadows.None;
            moon.color = EvoPalette.Light(48, 0.89f);
            moon.intensity = 0f;

            var skyShader = Shader.Find("Skybox/Procedural");
            if (skyShader != null)
            {
                sky = new Material(skyShader);
                sky.SetFloat("_SunSize", 0.035f);
                sky.SetFloat("_SunSizeConvergence", 6f);
                sky.SetFloat("_AtmosphereThickness", 0.9f);
                RenderSettings.skybox = sky;
            }
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 90f;
            RenderSettings.fogEndDistance = 380f;     // hides where the tiled terrain ends

            // post-processing
            var vgo = new GameObject("Evo Post");
            volume = vgo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 50;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var bloom = profile.Add<Bloom>(true);
            // slight, wide bloom: bright sunlit facets, sky and water glints get a soft halo (the low-poly look);
            // glowing animal parts sit well above the threshold and still bloom strongly
            bloom.intensity.Override(0.55f); bloom.threshold.Override(0.72f); bloom.scatter.Override(0.78f);
            bloom.tint.Override(EvoPalette.Light(63, 1.15f));
            var tm = profile.Add<Tonemapping>(true);
            tm.mode.Override(TonemappingMode.Neutral);              // ACES greys out a stylized palette
            var ca = profile.Add<ColorAdjustments>(true);
            ca.postExposure.Override(0f); ca.contrast.Override(12f); ca.saturation.Override(4f);   // stylized realism: rich, not neon
            var vg = profile.Add<Vignette>(true);
            vg.intensity.Override(0.16f); vg.smoothness.Override(0.5f);
            dof = profile.Add<DepthOfField>(true);
            dof.mode.Override(DepthOfFieldMode.Bokeh);
            dof.focusDistance.Override(30f); dof.focalLength.Override(60f); dof.aperture.Override(9f);
            volume.sharedProfile = profile;

            if (cam != null)
            {
                var data = cam.GetUniversalAdditionalCameraData();
                data.renderPostProcessing = true;
                // edges come from the pipeline's 4x MSAA (the leaf cards need it: alpha-to-coverage); SMAA on top was a
                // full-screen pass that changed nothing visible (side-by-side, 2026-12-14)
                data.antialiasing = AntialiasingMode.None;
                cam.clearFlags = CameraClearFlags.Skybox;
                cam.farClipPlane = 1500f;
                cam.nearClipPlane = 0.1f;
            }
        }

        /// <summary>Set lights, sky, ambient and fog for a sim tick. focus = distance to what the camera looks at.</summary>
        public void Apply(float tick, Vector3 focusPoint, float focusDistance) => Apply(tick, focusPoint, focusDistance, null, Vector3.zero);

        /// <summary>planet != null: the sun is a fixed direction in space (the night side of the globe is dark),
        /// sky, ambient and fog follow the daylight where the camera looks, and the sky turns to space as the
        /// camera climbs away from the surface.</summary>
        public void Apply(float tick, Vector3 focusPoint, float focusDistance, EvoPlanet planet, Vector3 camPos)
        {
            if (planet != null) { ApplyPlanet(tick, focusPoint, focusDistance, planet, camPos); return; }
            // the sim's daylight is max(0, sin(2 pi t / 600)); the sun follows the same curve
            float phase = tick / DayTicks * Mathf.PI * 2f;
            float light = Mathf.Max(0f, Mathf.Sin(phase));
            float elev = Mathf.Sin(phase);                       // -1..1
            bool day = elev > -0.05f;
            float sunElevDeg = day ? Mathf.Lerp(4f, 62f, Mathf.Clamp01(elev)) : Mathf.Lerp(18f, 45f, Mathf.Clamp01(-elev));
            float azimuth = (tick / DayTicks) * 360f * 0.5f + 30f;
            sun.transform.rotation = Quaternion.Euler(sunElevDeg, azimuth, 0);

            Color warm = EvoPalette.Light(62, 0.95f), noon = EvoPalette.Light(63, 1.13f), moon = EvoPalette.Light(48, 0.84f);
            if (day)
            {
                float low = 1f - Mathf.Clamp01(elev * 2.5f);      // golden hour near sunrise/sunset
                sun.color = Color.Lerp(noon, warm, low);
                sun.intensity = Mathf.Lerp(0.35f, 2.0f, Mathf.Clamp01(elev * 1.6f));
            }
            else
            {
                sun.color = moon;
                sun.intensity = 0.4f;
            }

            Color skyDay = EvoPalette.Light(43, 0.82f), skyNight = EvoPalette.Light(45, 0.34f), skyDusk = EvoPalette.Light(62, 0.96f);
            float duskAmt = day ? (1f - Mathf.Clamp01(elev * 3f)) * 0.6f : 0f;
            Color skyCol = Color.Lerp(Color.Lerp(skyNight, skyDay, Mathf.Clamp01(light * 1.4f)), skyDusk, duskAmt);
            Color groundCol = Color.Lerp(EvoPalette.Light(1, 0.27f), EvoPalette.Light(4, 0.64f), Mathf.Clamp01(light * 1.4f));
            Shader.SetGlobalColor(SkyAmbient, skyCol * 0.75f);
            Shader.SetGlobalColor(GroundAmbient, groundCol * 0.6f);
            RenderSettings.ambientLight = skyCol * 0.5f;
            RenderSettings.fogColor = Color.Lerp(skyCol, Color.white, 0.12f) * (0.6f + 0.4f * light);

            if (sky != null)
            {
                sky.SetFloat("_Exposure", Mathf.Lerp(0.18f, 1.25f, Mathf.Clamp01(light * 1.3f)));
                sky.SetColor("_SkyTint", Color.Lerp(EvoPalette.Light(45, 1.19f), EvoPalette.Light(7, 0.82f), light));
                sky.SetColor("_GroundColor", RenderSettings.fogColor);   // below the horizon blends into the fog
            }

            dof.active = depthOfField;
            if (depthOfField) dof.focusDistance.Override(Mathf.Max(1f, focusDistance));
        }

        void ApplyPlanet(float tick, Vector3 focusPoint, float focusDistance, EvoPlanet planet, Vector3 camPos)
        {
            var sunDir = planet.SunDir(tick);
            var up = focusPoint.sqrMagnitude > 1e-6f ? focusPoint.normalized : Vector3.up;
            skySpin = 2f * Mathf.PI * tick / planet.day;
            if (fullSun)
            {
                // a high sun over where we look, a little toward the camera so faces are lit
                var toCam = Vector3.ProjectOnPlane(camPos - focusPoint, up);
                var side = toCam.sqrMagnitude > 1e-6f ? toCam.normalized : Vector3.ProjectOnPlane(Vector3.forward, up).normalized;
                sunDir = (up * 0.85f + side * 0.35f + Vector3.Cross(up, side) * 0.3f).normalized;
                if (forceNight) sunDir = -sunDir;
            }
            float elev = Vector3.Dot(up, sunDir);                 // the sun's height in the sky where we look (-1..1)
            float light = Mathf.Max(0f, elev);
            sun.transform.rotation = Quaternion.LookRotation(-sunDir);
            Color warm = EvoPalette.Light(62, 0.95f) * planet.sunTint, noon = EvoPalette.Light(63, 1.13f) * planet.sunTint;   // the star's light through this air (white: the Sun through Earth's)
            float low = 1f - Mathf.Clamp01(elev * 2.5f);
            sun.color = Color.Lerp(noon, warm, low);
            sun.intensity = 1.9f;                                 // the sun always shines; the night side faces away from it
            float altitude = camPos.magnitude - planet.R;
            // a thick atmosphere: the sky only gives way to space well above the cloud deck
            float space = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(planet.R * 0.3f, planet.R * 2.2f, altitude));

            // nights: a blue night sky and a moon opposite the sun; dark (2026-12-08: about 60% darker than before), so
            // night reads as night and the glowing fruit, luminous trees, fireflies and aurora carry it
            float nb = Mathf.Max(0f, nightBrightness);
            Color skyDay = EvoPalette.Light(43, 0.82f) * planet.skyTint, skyNight = EvoPalette.Light(45, 0.27f) * nb, skyDusk = EvoPalette.Light(62, 0.96f) * planet.sunTint;
            bool day = elev > -0.05f;
            moon.transform.rotation = Quaternion.LookRotation(sunDir);
            moon.intensity = fullSun && !forceNight ? 0f : 0.2f * nb;
            float night = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, -0.12f, elev));
            float duskAmt = day ? (1f - Mathf.Clamp01(elev * 3f)) * 0.6f : 0f;
            Color skyCol = Color.Lerp(Color.Lerp(skyNight, skyDay, Mathf.Clamp01(light * 1.4f)), skyDusk, duskAmt);
            Color spaceAmb = EvoPalette.Light(44, 0.63f);
            skyCol = Color.Lerp(skyCol, spaceAmb, space);
            Color groundCol = Color.Lerp(EvoPalette.Light(1, 0.21f) * nb, EvoPalette.Light(4, 0.64f), Mathf.Clamp01(light * 1.4f) * (1f - space));
            starVisibility = fullSun && !forceNight ? space : Mathf.Max(night, space);
            Shader.SetGlobalColor(SkyAmbient, skyCol * 0.75f);
            Shader.SetGlobalColor(GroundAmbient, groundCol * 0.6f);
            RenderSettings.ambientLight = skyCol * 0.5f;
            RenderSettings.fog = space < 0.95f;
            RenderSettings.fogStartDistance = Mathf.Lerp(90f, 600f, space);
            RenderSettings.fogEndDistance = Mathf.Lerp(380f, 2000f, space);
            RenderSettings.fogColor = Color.Lerp(skyCol, Color.white, 0.12f) * (0.6f + 0.4f * light) * (1f - space);
            if (sky != null)
            {
                sky.SetFloat("_Exposure", Mathf.Lerp(Mathf.Lerp(0.07f, 1.25f, Mathf.Clamp01(light * 1.3f)), 0.02f, space));
                sky.SetColor("_SkyTint", Color.Lerp(Color.Lerp(EvoPalette.Light(40, 1.01f), EvoPalette.Light(41, 1.08f) * planet.skyTint, light), Color.black, space));   // a teal alien sky
                sky.SetColor("_GroundColor", Color.Lerp(RenderSettings.fogColor, Color.black, space));
            }
            dof.active = depthOfField;
            if (depthOfField) dof.focusDistance.Override(Mathf.Max(1f, focusDistance));
        }
    }
}
