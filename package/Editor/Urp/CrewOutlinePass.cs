using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Crew
{
    /// Draws the outlines in URP, in both the Scene and the Game view, after everything else so bloom
    /// and tonemapping leave them alone. Adds nothing to the project's renderers, and no pass at all
    /// while no agent is working on anything in view.
    [InitializeOnLoad]
    class OutlinePass : ScriptableRenderPass
    {
        static readonly OutlinePass pass = new OutlinePass();

        static OutlinePass()
        {
            if (Application.isBatchMode) return;
            Outline.Handled = () => GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset;
            RenderPipelineManager.beginCameraRendering += (_, cam) =>
            {
                if (!Outline.Wants(cam) || !(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)) return;
                cam.TryGetComponent<UniversalAdditionalCameraData>(out var data);
                // Only the last camera of a stack, or the line would be drawn over by the next one.
                if (data != null && data.renderType == CameraRenderType.Overlay) return;
                // Asking URP for its depth texture can cost another pass over the whole scene. Without
                // MSAA the depth it already drew can be read as it is.
                pass.ConfigureInput(urp.msaaSampleCount > 1 && cam.allowMSAA ? ScriptableRenderPassInput.Depth : ScriptableRenderPassInput.None);
                (data != null ? data.scriptableRenderer : urp.scriptableRenderer)?.EnqueuePass(pass);
            };
        }

        OutlinePass()
        {
            renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
            requiresIntermediateTexture = true;
        }

        class Data { public TextureHandle color, depth; public Camera cam; public int w, h; }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            var res = frame.Get<UniversalResourceData>();
            if (res.isActiveTargetBackBuffer) return;
            var size = graph.GetTextureDesc(res.activeColorTexture);
            using var builder = graph.AddUnsafePass<Data>("Crew outlines", out var d);
            d.cam = frame.Get<UniversalCameraData>().camera;
            d.color = res.activeColorTexture;
            d.depth = input == ScriptableRenderPassInput.Depth ? res.cameraDepthTexture : res.activeDepthTexture;
            d.w = size.width;
            d.h = size.height;
            builder.UseTexture(d.color, AccessFlags.ReadWrite);
            if (d.depth.IsValid()) builder.UseTexture(d.depth);
            builder.AllowPassCulling(false);
            builder.AllowGlobalStateModification(true);
            builder.SetRenderFunc((Data p, UnsafeGraphContext ctx) =>
                Outline.Draw(CommandBufferHelpers.GetNativeCommandBuffer(ctx.cmd), p.cam, p.color, p.depth.IsValid() ? p.depth : (RenderTargetIdentifier?)null, p.w, p.h));
        }
    }
}
