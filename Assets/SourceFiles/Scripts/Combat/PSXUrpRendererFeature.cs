using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

/// Unity 6 URP Render Graph ScriptableRendererFeature implementing PSXShaderKit's post-process pass
/// (PS1 4x4 Bayer dithering, color depth quantization, pixelation, scanlines) cleanly after URP post-processing.
public sealed class PSXUrpRendererFeature : ScriptableRendererFeature
{
    [SerializeField]
    private Shader psxPostProcessShader;

    private Material psxMaterial;
    private PSXRenderPass pass;

    public override void Create()
    {
        if (psxPostProcessShader == null)
            psxPostProcessShader = Shader.Find("TestArena/URP PSX PostProcess");

        if (psxPostProcessShader != null && psxPostProcessShader.isSupported && psxMaterial == null)
            psxMaterial = CoreUtils.CreateEngineMaterial(psxPostProcessShader);

        pass = new PSXRenderPass
        {
            renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing,
            requiresIntermediateTexture = true
        };
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (renderingData.cameraData.cameraType != CameraType.Game &&
            renderingData.cameraData.cameraType != CameraType.SceneView)
            return;

        var stack = VolumeManager.instance.stack;
        if (stack == null) return;
        var vol = stack.GetComponent<PSXPostProcessVolume>();
        if (vol == null || !vol.IsActive()) return;

        if (psxMaterial == null)
        {
            if (psxPostProcessShader == null)
                psxPostProcessShader = Shader.Find("TestArena/URP PSX PostProcess");
            if (psxPostProcessShader != null && psxPostProcessShader.isSupported)
                psxMaterial = CoreUtils.CreateEngineMaterial(psxPostProcessShader);
        }
        if (psxMaterial == null) return;

        pass.Setup(psxMaterial, vol);
        renderer.EnqueuePass(pass);
    }

    protected override void Dispose(bool disposing)
    {
        CoreUtils.Destroy(psxMaterial);
        psxMaterial = null;
    }

    sealed class PSXRenderPass : ScriptableRenderPass
    {
        static readonly int IntensityId = Shader.PropertyToID("_Intensity");
        static readonly int ColorResId = Shader.PropertyToID("_ColorResolution");
        static readonly int DitherResId = Shader.PropertyToID("_DitherResolution");
        static readonly int DitherScaleId = Shader.PropertyToID("_DitheringScale");
        static readonly int PixelationId = Shader.PropertyToID("_Pixelation");
        static readonly int ScanlineId = Shader.PropertyToID("_ScanlineStrength");

        Material material;
        float intensity;
        float colorDepth;
        float ditherDepth;
        float ditherScale;
        float pixelation;
        float scanlineStrength;

        public void Setup(Material mat, PSXPostProcessVolume vol)
        {
            material = mat;
            intensity = vol.intensity.value;
            colorDepth = vol.colorDepth.value;
            ditherDepth = vol.ditherDepth.value;
            ditherScale = vol.ditherScale.value;
            pixelation = vol.pixelation.value;
            scanlineStrength = vol.scanlineStrength.value;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (material == null || intensity <= 0.001f) return;

            var resourceData = frameData.Get<UniversalResourceData>();
            if (resourceData == null || resourceData.isActiveTargetBackBuffer) return;

            TextureHandle source = resourceData.activeColorTexture;
            if (!source.IsValid()) return;

            material.SetFloat(IntensityId, intensity);
            material.SetVector(ColorResId, new Vector4(colorDepth, colorDepth, colorDepth, 0f));
            material.SetVector(DitherResId, new Vector4(ditherDepth, ditherDepth, ditherDepth, 0f));
            material.SetFloat(DitherScaleId, ditherScale);
            material.SetFloat(PixelationId, pixelation);
            material.SetFloat(ScanlineId, scanlineStrength);

            TextureDesc desc = source.GetDescriptor(renderGraph);
            desc.depthBufferBits = DepthBits.None;
            desc.msaaSamples = MSAASamples.None;
            desc.name = "PSXPostProcessColor";
            TextureHandle dest = renderGraph.CreateTexture(desc);

            var blitParams = new RenderGraphUtils.BlitMaterialParameters(source, dest, material, 0);
            renderGraph.AddBlitPass(blitParams, "PSX Shader Kit PostProcess");
            resourceData.cameraColor = dest;
        }
    }
}
