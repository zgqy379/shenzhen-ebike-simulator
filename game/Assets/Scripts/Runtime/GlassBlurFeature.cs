using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// M0 玻璃可行性实测用的最小 URP 背景模糊 Renderer Feature（2026-12-16）。
///
/// 机制（官方路径）：ScriptableRendererFeature + ScriptableRenderPass，
/// OnCameraSetup 里 ConfigureInput(ScriptableRenderPassInput.Color) 取到相机颜色，
/// 降采样到 1/N 后做水平 + 垂直 9-tap 高斯（Hidden/GlassBlur，Blit.hlsl 的 Vert/_BlitTexture），
/// 再写回相机颜色（全屏模糊）。HUD 的玻璃面板采样这张低分辨率模糊结果即可。
///
/// 仅用于 M0 耗时实测与可行性验证；正式 HUD 玻璃实现（面板采样、自适应着色）在 M1 重做。
/// 统计字段给 Editor/GlassPerfProbe 读：Execute 的 CPU 提交耗时 + 执行帧数 + 低分辨率尺寸。
/// </summary>
public class GlassBlurFeature : ScriptableRendererFeature
{
    [System.Serializable]
    public class Settings
    {
        public bool enableBlur = true;
        public Shader blurShader;
        [Range(1, 8)] public int downsample = 4;
    }

    public Settings settings = new Settings();

    // 探针运行时覆盖（0 / -1 表示用 settings）
    public static int RuntimeDownsample = 0;
    public static bool RuntimeEnabled = true;

    // 统计（供 GlassPerfProbe 读取，ResetStats 清零）
    public static int ExecutedFrames;
    public static double TotalMs;
    public static double LastMs;
    public static double MaxMs;
    public static int LastDownsample;
    public static int LastWidth;
    public static int LastHeight;

    private GlassBlurPass _pass;

    public static void ResetStats()
    {
        ExecutedFrames = 0;
        TotalMs = 0.0;
        LastMs = 0.0;
        MaxMs = 0.0;
        LastDownsample = 0;
        LastWidth = 0;
        LastHeight = 0;
    }

    public override void Create()
    {
        _pass = new GlassBlurPass();
        _pass.renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
        UnityEngine.Debug.Log("[GlassBlurFeature] Create: pass=" + (_pass != null) + "; shader="
                  + (settings != null && settings.blurShader != null ? settings.blurShader.name : "null"));
    }

    private static int _diagLogged;

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (_diagLogged < 4)
        {
            _diagLogged++;
            UnityEngine.Debug.Log("[GlassBlurFeature] AddRenderPasses: cameraType=" + renderingData.cameraData.cameraType
                      + "; RuntimeEnabled=" + RuntimeEnabled
                      + "; enableBlur=" + (settings != null && settings.enableBlur)
                      + "; shader=" + (settings != null && settings.blurShader != null ? settings.blurShader.name : "null")
                      + "; pass=" + (_pass != null));
        }
        if (!RuntimeEnabled || settings == null || !settings.enableBlur) return;
        if (renderingData.cameraData.cameraType != CameraType.Game) return;
        if (settings.blurShader == null || _pass == null) return;
        _pass.Setup(settings);
        renderer.EnqueuePass(_pass);
    }

    private class GlassBlurPass : ScriptableRenderPass
    {
        private Settings _settings;
        private Material _material;
        private RTHandle _tempA;
        private RTHandle _tempB;
        private const string TempName = "_GlassBlurTemp";

        public void Setup(Settings settings)
        {
            _settings = settings;
            if (_material == null && settings != null && settings.blurShader != null)
            {
                _material = CoreUtils.CreateEngineMaterial(settings.blurShader);
            }
        }

        public override void OnCameraSetup(CommandBuffer cmd, ref RenderingData renderingData)
        {
            // 官方要求：声明需要颜色纹理（URP 会准备 _CameraOpaqueTexture 链路）。
            ConfigureInput(ScriptableRenderPassInput.Color);
        }

        public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            if (_material == null || _settings == null) return;
            CameraData cameraData = renderingData.cameraData;
            ScriptableRenderer renderer = cameraData.renderer;
            if (renderer == null) return;
            RTHandle source = renderer.cameraColorTargetHandle;
            if (source == null) return;

            int ds = RuntimeDownsample > 0 ? RuntimeDownsample : Mathf.Max(1, _settings.downsample);
            int w = Mathf.Max(1, cameraData.camera.scaledPixelWidth / ds);
            int h = Mathf.Max(1, cameraData.camera.scaledPixelHeight / ds);

            RenderTextureDescriptor desc = cameraData.cameraTargetDescriptor;
            desc.width = w;
            desc.height = h;
            desc.depthBufferBits = 0;
            desc.msaaSamples = 1;
            RenderingUtils.ReAllocateIfNeeded(ref _tempA, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: TempName + "A");
            RenderingUtils.ReAllocateIfNeeded(ref _tempB, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: TempName + "B");

            CommandBuffer cmd = CommandBufferPool.Get("GlassBlur");
            Stopwatch sw = Stopwatch.StartNew();

            // 1) source -> tempA：降采样（bilinear）
            Blitter.BlitCameraTexture(cmd, source, _tempA, Vector4.one, 0f, true);

            // 2) tempA -> tempB：水平 9-tap 高斯（步长按低分辨率 texel 计）
            _material.SetVector("_BlurDir", new Vector4(1f / w, 0f, 0f, 0f));
            Blitter.BlitCameraTexture(cmd, _tempA, _tempB, _material, 0);

            // 3) tempB -> source：垂直 9-tap 高斯 + 放大回全分辨率
            _material.SetVector("_BlurDir", new Vector4(0f, 1f / h, 0f, 0f));
            Blitter.BlitCameraTexture(cmd, _tempB, source, _material, 0);

            sw.Stop();
            double ms = sw.Elapsed.TotalMilliseconds;
            ExecutedFrames++;
            TotalMs += ms;
            LastMs = ms;
            if (ms > MaxMs) MaxMs = ms;
            LastDownsample = ds;
            LastWidth = w;
            LastHeight = h;

            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }
    }
}
