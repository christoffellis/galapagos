using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;

namespace EvolutionReplay
{
    /// <summary>Sun rays and a little haze on the planet (a trial): shafts of light between the trees, from the sun's own
    /// shadow map (EvoSunRays.shader). Injected into URP each frame like EvoTiltShift, before bloom.</summary>
    public sealed class EvoSunRays : System.IDisposable
    {
        public bool enabled = true;
        public float strength = 1f;          // 0 none, 1 as tuned
        public float haze = 0f;              // a cool haze in the shade as well (0: only the beams)
        public float height = 14f;           // how high it reaches off the ground (m)
        public float reach = 70f;            // how far along the view (m; shadows end at 100)

        readonly Camera cam;
        readonly Material mat;
        readonly Pass pass;
        static readonly int AirId = Shader.PropertyToID("_RayAir"), SunId = Shader.PropertyToID("_RaySun"), StepId = Shader.PropertyToID("_RayStep"),
                            SkyId = Shader.PropertyToID("_RaySky"), SkyAmbientId = Shader.PropertyToID("_EvoSkyAmbient");

        sealed class PassData { public TextureHandle src; public Material mat; public int index; public Vector2 step; }

        sealed class Pass : ScriptableRenderPass
        {
            public Material mat;

            public Pass()
            {
                renderPassEvent = RenderPassEvent.AfterRenderingTransparents;
                requiresIntermediateTexture = true;
                ConfigureInput(ScriptableRenderPassInput.Depth);
            }

            public override void RecordRenderGraph(RenderGraph rg, ContextContainer frameData)
            {
                var res = frameData.Get<UniversalResourceData>();
                if (res.isActiveTargetBackBuffer || mat == null || !res.cameraDepthTexture.IsValid() || !res.mainShadowsTexture.IsValid()) return;
                var d = rg.GetTextureDesc(res.activeColorTexture);
                d.width = Mathf.Max(1, d.width / 2); d.height = Mathf.Max(1, d.height / 2);
                d.format = UnityEngine.Experimental.Rendering.GraphicsFormat.R16G16B16A16_SFloat;
                d.msaaSamples = MSAASamples.None; d.clearBuffer = false; d.filterMode = FilterMode.Point; d.wrapMode = TextureWrapMode.Clamp;
                d.name = "_EvoRaysA"; var a = rg.CreateTexture(d);
                d.name = "_EvoRaysB"; var b = rg.CreateTexture(d);
                Add("Evo Sun Rays March", TextureHandle.nullHandle, a, 0, default);
                Add("Evo Sun Rays Blur", a, b, 1, new Vector2(1f / d.width, 0f));
                Add("Evo Sun Rays Blur", b, a, 1, new Vector2(0f, 1f / d.height));
                Add("Evo Sun Rays", a, res.activeColorTexture, 2, default);

                void Add(string name, TextureHandle src, TextureHandle dst, int index, Vector2 step)
                {
                    using var pb = rg.AddRasterRenderPass<PassData>(name, out var pd);
                    pd.src = src; pd.mat = mat; pd.index = index; pd.step = step;
                    if (src.IsValid()) pb.UseTexture(src);
                    else pb.UseTexture(res.mainShadowsTexture);
                    if (index != 1) pb.UseTexture(res.cameraDepthTexture);
                    pb.SetRenderAttachment(dst, 0);
                    pb.AllowGlobalStateModification(true);           // (the blur's step differs from pass to pass)
                    pb.SetRenderFunc((PassData p, RasterGraphContext ctx) =>
                    {
                        ctx.cmd.SetGlobalVector(StepId, p.step);
                        if (p.index == 0) Blitter.BlitTexture(ctx.cmd, new Vector4(1, 1, 0, 0), p.mat, 0);
                        else Blitter.BlitTexture(ctx.cmd, p.src, new Vector4(1, 1, 0, 0), p.mat, p.index);
                    });
                }
            }
        }

        public EvoSunRays(Camera cam)
        {
            this.cam = cam;
            var shader = Resources.Load<Shader>("EvoSunRays");
            if (shader == null || !shader.isSupported) { enabled = false; return; }
            mat = CoreUtils.CreateEngineMaterial(shader);
            pass = new Pass { mat = mat };
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        }

        void OnBeginCamera(ScriptableRenderContext ctx, Camera c)
        {
            var sun = RenderSettings.sun;
            if (!enabled || strength <= 0f || mat == null || c != cam || sun == null || Shader.GetGlobalFloat("_EvoPlanetR") <= 0f) return;
            mat.SetVector(AirId, new Vector4(strength, height, reach, haze));
            mat.SetVector(SkyId, Shader.GetGlobalVector(SkyAmbientId));
            var s = -sun.transform.forward;
            mat.SetVector(SunId, new Vector4(s.x, s.y, s.z, 0.75f));
            c.GetUniversalAdditionalCameraData()?.scriptableRenderer?.EnqueuePass(pass);
        }

        public void Dispose()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            if (mat != null) CoreUtils.Destroy(mat);
        }
    }
}
