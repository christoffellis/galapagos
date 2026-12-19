using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PlanetForge
{
    /// <summary>Draws the simulation (impostor spheres + additive glow), owns the sky, lighting globals and the
    /// post-processing volume (bloom, ACES, grading, vignette, chromatic aberration, grain).</summary>
    public sealed class ForgeView : IDisposable
    {
        readonly Material particleMat, glowMat, skyMat, surfaceMat;
        readonly CommandBuffer cmd = new CommandBuffer { name = "Forge Surface" };
        RenderTexture depthRT;
        readonly RenderTexture[] rtD = new RenderTexture[3], rtC = new RenderTexture[3], rtE = new RenderTexture[3], rtA = new RenderTexture[3];
        int rtW, rtH;
        GameObject volumeGo;
        VolumeProfile profile;
        Bloom bloom; ColorAdjustments grade; Vignette vignette; ChromaticAberration aberration; FilmGrain grain;

        public Vector3 sunDir = new Vector3(0.82f, 0.22f, 0.53f).normalized;   // towards the sun
        public Color sunColor = new Color(1f, 0.94f, 0.84f) * 2.7f;
        public Color ambient = new Color(0.045f, 0.052f, 0.078f);
        public Color rim = new Color(0.20f, 0.38f, 0.85f) * 0.45f;
        public float streak = 0.045f;

        static readonly int idParticles = Shader.PropertyToID("_ForgeParticles"), idDerivs = Shader.PropertyToID("_ForgeDerivs"),
            idVol = Shader.PropertyToID("_ForgeVol"), idVolOrigin = Shader.PropertyToID("_ForgeVolOrigin"), idVolSize = Shader.PropertyToID("_ForgeVolSize"),
            idSunDir = Shader.PropertyToID("_ForgeSunDir"), idSunColor = Shader.PropertyToID("_ForgeSunColor"), idAmbient = Shader.PropertyToID("_ForgeAmbient"),
            idRim = Shader.PropertyToID("_ForgeRim"), idRadiusScale = Shader.PropertyToID("_ForgeRadiusScale"), idViewMode = Shader.PropertyToID("_ForgeViewMode"),
            idEmission = Shader.PropertyToID("_ForgeEmission"), idSmoothN = Shader.PropertyToID("_ForgeSmoothN"), idShadowK = Shader.PropertyToID("_ForgeShadowK"),
            idGlow = Shader.PropertyToID("_ForgeGlow"), idStreak = Shader.PropertyToID("_ForgeStreak");

        public ForgeView(Shader particle, Shader glow, Shader sky, Shader surface)
        {
            if (surface != null) surfaceMat = new Material(surface) { name = "ForgeSurface", hideFlags = HideFlags.DontSave };
            particleMat = new Material(particle) { name = "ForgeParticle", hideFlags = HideFlags.DontSave };
            glowMat = new Material(glow) { name = "ForgeGlow", hideFlags = HideFlags.DontSave };
            skyMat = new Material(sky) { name = "ForgeSky", hideFlags = HideFlags.DontSave };
        }

        public void SetupScene(Camera cam)
        {
            RenderSettings.skybox = skyMat;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = ambient;
            RenderSettings.fog = false;

            cam.clearFlags = CameraClearFlags.Skybox;
            cam.allowHDR = true;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 6000f;
            cam.fieldOfView = 50f;
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            data.antialiasingQuality = AntialiasingQuality.High;
            data.volumeLayerMask = 1;   // Default
            data.renderShadows = false;

            volumeGo = new GameObject("Forge Post") { hideFlags = HideFlags.DontSave };
            var vol = volumeGo.AddComponent<Volume>();
            vol.isGlobal = true; vol.priority = 50;
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.hideFlags = HideFlags.DontSave;
            bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(1.6f); bloom.intensity.Override(1.3f); bloom.scatter.Override(0.68f);   // only hot/emissive matter blooms, lit rock stays crisp
            bloom.highQualityFiltering.Override(true); bloom.tint.Override(new Color(1f, 0.93f, 0.88f));
            var tone = profile.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.ACES);
            grade = profile.Add<ColorAdjustments>(true);
            grade.postExposure.Override(0.15f); grade.contrast.Override(14f); grade.saturation.Override(10f);
            vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.34f); vignette.smoothness.Override(0.45f);
            aberration = profile.Add<ChromaticAberration>(true);
            aberration.intensity.Override(0.12f);
            grain = profile.Add<FilmGrain>(true);
            grain.type.Override(FilmGrainLookup.Thin1); grain.intensity.Override(0.18f); grain.response.Override(0.8f);
            var smh = profile.Add<ShadowsMidtonesHighlights>(true);
            smh.shadows.Override(new Vector4(0.92f, 0.96f, 1.08f, 0f));      // cool shadows
            smh.highlights.Override(new Vector4(1.06f, 1.0f, 0.94f, 0f));    // warm highlights
            vol.sharedProfile = profile;
        }

        public void Render(ForgeSim sim, ForgeSettings s, Camera cam = null, float refDepth = 100f)
        {
            Shader.SetGlobalVector(idSunDir, sunDir.normalized);
            Shader.SetGlobalVector(idSunColor, (Vector4)sunColor);
            Shader.SetGlobalVector(idAmbient, (Vector4)ambient);
            Shader.SetGlobalVector(idRim, (Vector4)rim);
            Shader.SetGlobalFloat(idRadiusScale, s.renderScale);
            Shader.SetGlobalFloat(idViewMode, s.viewMode);
            Shader.SetGlobalFloat(idEmission, s.emission);
            Shader.SetGlobalFloat(idSmoothN, s.smoothNormals);
            Shader.SetGlobalFloat(idShadowK, s.shadows);
            Shader.SetGlobalFloat(idGlow, s.glow);
            Shader.SetGlobalFloat(idStreak, streak);

            if (bloom != null)
            {
                bloom.intensity.value = s.bloom;
                grade.postExposure.value = s.exposure;
            }
            if (!sim.ready) return;

            Shader.SetGlobalBuffer(idParticles, sim.particles);
            Shader.SetGlobalBuffer(idDerivs, sim.derivs);
            Shader.SetGlobalBuffer("_ForgeAnchors", sim.anchors);
            Shader.SetGlobalTexture(idVol, sim.volume);
            Shader.SetGlobalVector(idVolOrigin, sim.domainOrigin);
            Shader.SetGlobalFloat(idVolSize, sim.domainSize);
            Shader.SetGlobalFloat("_ForgeVolRes", ForgeSim.VolRes);

            var bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
            if (s.mergedSurface && surfaceMat != null && cam != null)
            {
                Surface(sim, s, cam, refDepth);
                var rs = new RenderParams(surfaceMat) { worldBounds = bounds, camera = cam, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
                Graphics.RenderPrimitives(rs, MeshTopology.Triangles, 3, 1);
            }
            else
            {
                var rp = new RenderParams(particleMat) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
                Graphics.RenderPrimitives(rp, MeshTopology.Triangles, 6, sim.count);
            }
            if (s.viewMode == 0 || s.viewMode == 1)
            {
                var rg = new RenderParams(glowMat) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
                Graphics.RenderPrimitives(rg, MeshTopology.Triangles, 6, sim.count);
            }
        }

        static readonly int idD = Shader.PropertyToID("_PfD"), idC = Shader.PropertyToID("_PfC"), idE = Shader.PropertyToID("_PfE"), idA = Shader.PropertyToID("_PfA");

        RenderTexture MakeRT(RenderTextureFormat f, string name) =>
            new RenderTexture(rtW, rtH, 0, f) { name = name, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };

        void EnsureTargets(int w, int h)
        {
            if (w == rtW && h == rtH && depthRT != null) return;
            ReleaseTargets();
            rtW = w; rtH = h;
            depthRT = new RenderTexture(w, h, 32, RenderTextureFormat.Depth) { name = "ForgeSplatDepth", hideFlags = HideFlags.DontSave };
            for (int k = 0; k < 3; k++)
            {
                rtD[k] = MakeRT(RenderTextureFormat.ARGBFloat, "ForgeD" + k);
                rtC[k] = MakeRT(RenderTextureFormat.ARGBHalf, "ForgeC" + k);
                rtE[k] = MakeRT(RenderTextureFormat.ARGBHalf, "ForgeE" + k);
                rtA[k] = MakeRT(RenderTextureFormat.ARGBFloat, "ForgeA" + k);
            }
        }

        void ReleaseTargets()
        {
            Kill(depthRT); depthRT = null;
            for (int k = 0; k < 3; k++) { Kill(rtD[k]); Kill(rtC[k]); Kill(rtE[k]); Kill(rtA[k]); rtD[k] = rtC[k] = rtE[k] = rtA[k] = null; }
        }

        /// <summary>Splat the particles as spheres offscreen and smooth them into one surface (ForgeSurface.shader
        /// passes 0-2). The composite pass, drawn by URP in the opaque queue, shades the result.</summary>
        void Surface(ForgeSim sim, ForgeSettings s, Camera cam, float refDepth)
        {
            EnsureTargets(Mathf.Max(16, cam.pixelWidth / 2), Mathf.Max(16, cam.pixelHeight / 2));   // half resolution: the result is smooth anyway
            var view = cam.worldToCameraMatrix;
            var proj = GL.GetGPUProjectionMatrix(cam.projectionMatrix, true);
            var vp = proj * view;
            var m = surfaceMat;
            m.SetMatrix("_PfVP", vp);
            m.SetMatrix("_PfInvVP", vp.inverse);
            m.SetVector("_PfCamPos", cam.transform.position);
            m.SetVector("_PfCamUp", cam.transform.up);
            m.SetVector("_PfCamFwd", cam.transform.forward);
            m.SetVector("_PfSize", new Vector4(rtW, rtH, 1f / rtW, 1f / rtH));
            m.SetFloat("_PfProjScale", rtH / (2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad)));
            m.SetFloat("_PfRefDepth", Mathf.Max(1f, refDepth));
            m.SetFloat("_PfBlurWorld", sim.particleRadius * s.surfaceSmoothing);
            m.SetFloat("_PfRangeSigma", sim.particleRadius * 2.5f);
            m.SetFloat("_PfVolNormal", 0.6f);
            m.SetFloat("_PfDetailFreq", 1f / (5f * sim.particleRadius));
            m.SetFloat("_PfBump", s.surfaceDetail);

            cmd.Clear();
            cmd.SetRenderTarget(new RenderTargetIdentifier[] { rtD[0], rtC[0], rtE[0], rtA[0] }, depthRT);
            cmd.ClearRenderTarget(true, true, Color.clear);
            cmd.DrawProcedural(Matrix4x4.identity, m, 0, MeshTopology.Triangles, 6, sim.count);
            for (int pass = 1; pass <= 2; pass++)
            {
                cmd.SetGlobalTexture(idD, rtD[pass - 1]); cmd.SetGlobalTexture(idC, rtC[pass - 1]); cmd.SetGlobalTexture(idE, rtE[pass - 1]); cmd.SetGlobalTexture(idA, rtA[pass - 1]);
                cmd.SetRenderTarget(new RenderTargetIdentifier[] { rtD[pass], rtC[pass], rtE[pass], rtA[pass] }, depthRT);
                cmd.DrawProcedural(Matrix4x4.identity, m, pass, MeshTopology.Triangles, 3, 1);
            }
            cmd.SetGlobalTexture(idD, rtD[2]); cmd.SetGlobalTexture(idC, rtC[2]); cmd.SetGlobalTexture(idE, rtE[2]); cmd.SetGlobalTexture(idA, rtA[2]);
            Graphics.ExecuteCommandBuffer(cmd);
        }

        public void Dispose()
        {
            ReleaseTargets();
            cmd.Release();
            Kill(particleMat); Kill(glowMat); Kill(skyMat); Kill(surfaceMat); Kill(profile); Kill(volumeGo);
        }

        internal static void Kill(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }
    }
}
