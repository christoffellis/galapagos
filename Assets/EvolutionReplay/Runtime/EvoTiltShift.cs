using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;

namespace EvolutionReplay
{
    /// <summary>Tilt-shift for the replay camera: everything above and below a horizontal band around the
    /// camera's target is blurred, so the world reads like a miniature diorama. Injected into URP each frame
    /// (no renderer asset changes needed), before the post-processing stack so bloom and grading apply on top.</summary>
    public sealed class EvoTiltShift : System.IDisposable
    {
        public bool enabled = true;
        public float focus = 0.45f;          // screen y of the sharp band (set from the camera target each frame)
        public float band = 0.1f;            // half-height of the sharp band
        public float falloff = 0.32f;
        public float maxBlur = 0.011f;       // fraction of screen height
        public float saturation = 1.12f;
        /// <summary>Blur a half-size copy (about a quarter of the cost) instead of every full-size pixel.</summary>
        public static bool halfRes = true;

        public bool Available => mat != null;
        readonly Camera cam;
        readonly Material mat;
        readonly Pass pass;
        static readonly int FocusId = Shader.PropertyToID("_Focus"), BandId = Shader.PropertyToID("_Band"),
                            FalloffId = Shader.PropertyToID("_Falloff"), BlurId = Shader.PropertyToID("_MaxBlur"),
                            SatId = Shader.PropertyToID("_Saturation"), BlurTexId = Shader.PropertyToID("_EvoTiltBlur");

        sealed class Pass : ScriptableRenderPass
        {
            public Material mat;

            public Pass()
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
                requiresIntermediateTexture = true;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var res = frameData.Get<UniversalResourceData>();
                if (res.isActiveTargetBackBuffer || mat == null) return;
                TextureHandle src = res.activeColorTexture;
                var desc = renderGraph.GetTextureDesc(src);
                desc.name = "_EvoTiltShift";
                desc.clearBuffer = false;
                TextureHandle dst = renderGraph.CreateTexture(desc);
                if (!halfRes)
                {
                    renderGraph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(src, dst, mat, 0), "Evo Tilt Shift");
                    res.cameraColor = dst;
                    return;
                }
                // the blur on a half-size copy (a quarter of the pixels, the same 40 taps), then sharp + blur at full size
                var hd = desc;
                hd.name = "_EvoTiltHalf"; hd.width = Mathf.Max(1, desc.width / 2); hd.height = Mathf.Max(1, desc.height / 2);
                hd.msaaSamples = MSAASamples.None; hd.depthBufferBits = DepthBits.None; hd.filterMode = FilterMode.Bilinear;
                hd.wrapMode = TextureWrapMode.Clamp;
                TextureHandle half = renderGraph.CreateTexture(hd);
                hd.name = "_EvoTiltBlur";
                TextureHandle blur = renderGraph.CreateTexture(hd);
                renderGraph.AddBlitPass(src, half, Vector2.one, Vector2.zero, passName: "Evo Tilt Shift Down");
                renderGraph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(half, blur, mat, 1), "Evo Tilt Shift Blur");
                using (var builder = renderGraph.AddRasterRenderPass<CompData>("Evo Tilt Shift Composite", out var data))
                {
                    data.src = src; data.blur = blur; data.mat = mat;
                    builder.UseTexture(src);
                    builder.UseTexture(blur);
                    builder.SetRenderAttachment(dst, 0);
                    builder.SetRenderFunc((CompData d, RasterGraphContext ctx) =>
                    {
                        d.mat.SetTexture(BlurTexId, d.blur);
                        Blitter.BlitTexture(ctx.cmd, d.src, new Vector4(1, 1, 0, 0), d.mat, 2);
                    });
                }
                res.cameraColor = dst;
            }

            sealed class CompData { public TextureHandle src, blur; public Material mat; }
        }

        public EvoTiltShift(Shader shader, Camera cam)
        {
            this.cam = cam;
            if (shader == null || !shader.isSupported) { enabled = false; return; }
            mat = CoreUtils.CreateEngineMaterial(shader);
            pass = new Pass { mat = mat };
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        }

        /// <summary>Put the sharp band on a world point (what the camera is looking at).</summary>
        public void FocusOn(Vector3 worldPoint)
        {
            if (cam == null) return;
            var vp = cam.WorldToViewportPoint(worldPoint);
            if (vp.z > 0) focus = Mathf.Clamp(vp.y, 0.15f, 0.85f);
        }

        void OnBeginCamera(ScriptableRenderContext ctx, Camera c)
        {
            if (!enabled || mat == null || c != cam) return;
            mat.SetFloat(FocusId, focus); mat.SetFloat(BandId, band); mat.SetFloat(FalloffId, falloff);
            mat.SetFloat(BlurId, maxBlur); mat.SetFloat(SatId, saturation);
            var data = c.GetUniversalAdditionalCameraData();
            data?.scriptableRenderer?.EnqueuePass(pass);
        }

        public void Dispose()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            if (mat != null) CoreUtils.Destroy(mat);
        }
    }
}
