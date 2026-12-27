using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.RenderGraphModule;

namespace EvolutionReplay
{
    /// <summary>The den studio's look: the paused world turned to white paper, shading kept (light faces near white, shade a
    /// cool pale grey, the distance and sky a white haze), except an island round your animal: a column `keep` wide and
    /// `keepHeight` tall above its feet stays in colour, so it stands on its own patch of real ground. The paper spreads
    /// out from the animal as a wave (wave = its radius in metres) so going in and out is a wipe through the world.
    /// Editing the village (EvoReplayDirector.Town) keeps your tribe's land in colour instead (`land`): the circles the
    /// territory line is drawn from (EvoTerritory.hlsl, _EvoTerr), at any height over them; its marks are drawn over the paper.
    /// A full-screen pass on the main camera, from the depth buffer (each pixel's world position), injected into URP each
    /// frame like EvoTiltShift.</summary>
    public sealed class EvoPaper : System.IDisposable
    {
        public bool enabled;
        public Vector3 centre;          // the animal's feet (world)
        public Vector3 up = Vector3.up;
        public float keep = 1.2f, keepHeight = 2f, wave = 0f, amount = 1f;

        public bool land;               // your tribe's land stays in colour, not a column
        public EvoToolOverlay marks;    // drawn over the paper, in their own colours (null: none)

        public bool Available => mat != null;
        readonly Camera cam;
        readonly Material mat;
        readonly Pass pass;
        static readonly int CentreId = Shader.PropertyToID("_PaperCentre"), UpId = Shader.PropertyToID("_PaperUp"),
                            KeepId = Shader.PropertyToID("_PaperKeep"), LandId = Shader.PropertyToID("_PaperLand"), WaveId = Shader.PropertyToID("_PaperWave");

        sealed class PassData { public TextureHandle src; public Material mat; public EvoToolOverlay marks; }

        sealed class Pass : ScriptableRenderPass
        {
            public Material mat; public EvoToolOverlay marks;

            public Pass()
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
                requiresIntermediateTexture = true;
                ConfigureInput(ScriptableRenderPassInput.Depth);
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var res = frameData.Get<UniversalResourceData>();
                if (res.isActiveTargetBackBuffer || mat == null) return;
                TextureHandle src = res.activeColorTexture;
                var desc = renderGraph.GetTextureDesc(src);
                desc.name = "_EvoPaper"; desc.clearBuffer = false;
                TextureHandle dst = renderGraph.CreateTexture(desc);
                using (var b = renderGraph.AddRasterRenderPass<PassData>("Evo Paper", out var pd))
                {
                    pd.src = src; pd.mat = mat; pd.marks = marks;
                    b.UseTexture(src);
                    if (res.cameraDepthTexture.IsValid()) b.UseTexture(res.cameraDepthTexture);
                    b.SetRenderAttachment(dst, 0);
                    if (marks != null) b.SetRenderAttachmentDepth(res.activeDepthTexture, AccessFlags.Read);
                    b.SetRenderFunc((PassData d, RasterGraphContext ctx) => { Blitter.BlitTexture(ctx.cmd, d.src, new Vector4(1, 1, 0, 0), d.mat, 0); d.marks?.DrawTo(ctx.cmd); });
                }
                res.cameraColor = dst;
            }
        }

        public EvoPaper(Shader shader, Camera cam)
        {
            this.cam = cam;
            if (shader == null || !shader.isSupported) return;
            mat = CoreUtils.CreateEngineMaterial(shader);
            pass = new Pass { mat = mat };
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        }

        void OnBeginCamera(ScriptableRenderContext ctx, Camera c)
        {
            if (!enabled || mat == null || c != cam) return;
            mat.SetVector(CentreId, centre);
            mat.SetVector(UpId, up.normalized);
            mat.SetVector(KeepId, new Vector4(keep, keepHeight, amount, 0));
            mat.SetFloat(WaveId, wave); mat.SetFloat(LandId, land ? 1f : 0f);
            pass.marks = land ? marks : null;
            c.GetUniversalAdditionalCameraData()?.scriptableRenderer?.EnqueuePass(pass);
        }

        public void Dispose()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            CoreUtils.Destroy(mat);
        }
    }
}
