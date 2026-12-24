// 2026-12-23 GLES3 内部调色 LUT 安全生成生产修复（Doubao-Takeover60Fix）
//
// 根因与实测证据链（验收/Android/GLES3白屏分层诊断-Pass4-20261223、Pass5、Pass6 及生产包两轮实测）：
// 1. Pass 4 S1：只关相机后处理即恢复完整真 3D，证明 3D 场景/材质/光照在 GLES3 正常，故障在 URP 后处理 LUT 链。
// 2. Pass 6 Q0/Q3：URP 自带 ColorGradingLutPass 生成的 _InternalGradingLut（1024x32 R16G16B16A16_SFloat）原图读回为
//    约 92.3% 白 + 梳齿状纯黑条/黑块（未初始化/损坏显存），UberPost 采样后 3D 全白。
// 3. Pass 6 Q2：向同一张 _InternalGradingLut 用 cmd.Blit 写入 CPU 精确生成的标准 LogC->Linear->NeutralTonemap LUT，
//    在 post=True 后处理全开下屏幕立即恢复干净自然真 3D（全帧 luma≈117、whiteFrac≈0.0015），Q3 复原原 LUT 立刻复纯白（严格 A-B-A）。
// 4. 生产候选 Pass 7（GPU LutBuilderHdr 自建材质 + _BlitTexture=whiteTexture 无反馈重画）实机结果：
//    pass 确实执行（logcat [GlesLutSafe] totalTargetWrites=98），但 6 个视口补丁仍 meanLuma=255、std=0 纯白。
//    结合 Pass 5 LDR LutBuilder 也出色带崩坏，说明 URP LutBuilder GPU shader 链路在该 GLES3/SwiftShader 环境本身输出坏值，
//    不只是 source==destination 反馈绑定问题；而 CPU 精确 LUT + cmd.Blit 路线在 Q2 已被实机与人眼目检证明稳定正确。
//
// 生产设计：
// - 纯自包含默认生效：不读任何外部 .flag 文件、不依赖任何环境变量/命令行参数、不使用私有字段反射（IL2CPP 裁剪下不可靠）。
// - 默认在 OpenGLES3 且相机开启后处理（postProcessEnabled）的 Base Camera 上启用（Windows D3D11 等其他平台零改动）。
// - 在 URP ColorGradingLutPass（RenderPassEvent.BeforeRenderingPrePasses）之后（+1）把有效 CPU LUT 写入 _InternalGradingLut，
//   缓存 Texture2D（每管线/分辨率只生成一次），每帧 GPU 开销仅为一次 1024x32 极小 blit。
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public sealed class GlesLutSafeGradingFeature : ScriptableRendererFeature
{
    [SerializeField] public bool enableOnOpenGLES3 = true;
    [SerializeField] public bool useCpuLut = true;

    private GlesLutSafeGradingPass _pass;

    public override void Create()
    {
        _pass = new GlesLutSafeGradingPass
        {
            // URP ColorGradingLutPass 在 BeforeRenderingPrePasses 执行；严格 +1 确保必定在它之后覆盖内部 LUT
            renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingPrePasses + 1)
        };
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (_pass == null) Create();
        _pass.EnableOnOpenGLES3 = enableOnOpenGLES3;
        _pass.UseCpuLut = useCpuLut;
        if (!_pass.EnableOnOpenGLES3) return;
        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.OpenGLES3) return;
        if (renderer == null || renderingData.cameraData.camera == null) return;
        if (renderingData.cameraData.isPreviewCamera || renderingData.cameraData.renderType != CameraRenderType.Base) return;
        if (!renderingData.cameraData.postProcessEnabled) return;
        renderer.EnqueuePass(_pass);
    }

    protected override void Dispose(bool disposing)
    {
        if (_pass != null) _pass.ReleaseResources();
        base.Dispose(disposing);
    }
}

internal sealed class GlesLutSafeGradingPass : ScriptableRenderPass
{
    public bool EnableOnOpenGLES3 = true;
    public bool UseCpuLut = true;

    private Texture2D _cpuLutHdr;
    private Texture2D _cpuLutLdr;
    private RenderTexture[] _lutTargets = new RenderTexture[0];
    private float _lastTargetRefresh = -10f;
    private long _totalDraws = 0;
    private float _lastHeartbeatLog = -10f;

    public void ReleaseResources()
    {
        if (_cpuLutHdr != null) { CoreUtils.Destroy(_cpuLutHdr); _cpuLutHdr = null; }
        if (_cpuLutLdr != null) { CoreUtils.Destroy(_cpuLutLdr); _cpuLutLdr = null; }
    }

    public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
    {
        if (!EnableOnOpenGLES3 || !UseCpuLut) return;
        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.OpenGLES3) return;
        if (renderingData.cameraData.isPreviewCamera || renderingData.cameraData.renderType != CameraRenderType.Base) return;
        if (!renderingData.cameraData.postProcessEnabled) return;

        bool hdrGrading = renderingData.postProcessingData.gradingMode == ColorGradingMode.HighDynamicRange;
        int lutSize = renderingData.postProcessingData.lutSize;
        if (lutSize < 16 || lutSize > 64) lutSize = 32;

        RefreshLutTargetsIfNeeded(lutSize);
        if (_lutTargets.Length == 0) return;

        Texture2D cpuTex = GetOrBuildCpuLut(hdrGrading, lutSize);
        CommandBuffer cmd = CommandBufferPool.Get("SZDQ_GlesLutSafeGrading");
        int written = 0;
        for (int i = 0; i < _lutTargets.Length; i++)
        {
            RenderTexture rt = _lutTargets[i];
            if (rt == null || !rt.IsCreated()) continue;
            if (rt.height != lutSize || rt.width != lutSize * lutSize) continue;

            CoreUtils.SetRenderTarget(cmd, (RenderTargetIdentifier)rt, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store, ClearFlag.None, Color.clear);
            cmd.SetViewport(new Rect(0f, 0f, rt.width, rt.height));
            cmd.Blit(cpuTex, rt);
            written++;
        }

        context.ExecuteCommandBuffer(cmd);
        cmd.Clear();
        CommandBufferPool.Release(cmd);

        if (written > 0)
        {
            _totalDraws += written;
            if (Time.realtimeSinceStartup - _lastHeartbeatLog >= 10f || _totalDraws == written)
            {
                _lastHeartbeatLog = Time.realtimeSinceStartup;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "[GlesLutSafe] production cpuLut active drawnTargets={0} totalTargetWrites={1} size={2}x{3} post=True hdr={4} pipe={5}",
                    written, _totalDraws, lutSize * lutSize, lutSize, hdrGrading,
                    GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.name : "none"));
            }
        }
    }

    private void RefreshLutTargetsIfNeeded(int lutSize)
    {
        if (Time.realtimeSinceStartup - _lastTargetRefresh < 0.5f)
        {
            for (int i = 0; i < _lutTargets.Length; i++)
            {
                if (_lutTargets[i] != null && _lutTargets[i].IsCreated()) return;
            }
        }
        _lastTargetRefresh = Time.realtimeSinceStartup;

        RenderTexture[] all = Resources.FindObjectsOfTypeAll<RenderTexture>();
        var list = new List<RenderTexture>(4);
        for (int i = 0; i < all.Length; i++)
        {
            RenderTexture rt = all[i];
            if (rt == null || !rt.IsCreated()) continue;
            if (rt.name.IndexOf("InternalGradingLut", StringComparison.Ordinal) < 0) continue;
            if (rt.height != lutSize || rt.width != lutSize * lutSize) continue;
            if (!list.Contains(rt)) list.Add(rt);
        }
        _lutTargets = list.ToArray();
    }

    private static float LogCToLinear1(float x)
    {
        return (Mathf.Pow(10f, (x - 0.385537f) / 0.2471896f) - 0.052272f) / 5.555556f;
    }

    private static float NeutralCurve1(float x, float a, float b, float c, float d, float e, float f)
    {
        return ((x * (a * x + c * b) + d * e) / (x * (a * x + b) + d * f)) - e / f;
    }

    private static Vector3 NeutralTonemapV(Vector3 x)
    {
        const float a = 0.2f, b = 0.29f, c = 0.24f, d = 0.272f, e = 0.02f, f = 0.3f, whiteLevel = 5.3f, whiteClip = 1f;
        x = new Vector3(Mathf.Max(0f, x.x), Mathf.Max(0f, x.y), Mathf.Max(0f, x.z));
        x.x = Mathf.Min(x.x, 435.18712f); x.y = Mathf.Min(x.y, 435.18712f); x.z = Mathf.Min(x.z, 435.18712f);
        float ws = 1f / NeutralCurve1(whiteLevel, a, b, c, d, e, f);
        x = new Vector3(NeutralCurve1(x.x * ws, a, b, c, d, e, f), NeutralCurve1(x.y * ws, a, b, c, d, e, f), NeutralCurve1(x.z * ws, a, b, c, d, e, f)) * (ws / whiteClip);
        return x;
    }

    private Texture2D GetOrBuildCpuLut(bool hdr, int lutSize)
    {
        Texture2D cached = hdr ? _cpuLutHdr : _cpuLutLdr;
        if (cached != null && cached.width == lutSize * lutSize) return cached;

        int H = lutSize;
        int W = H * H;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false, true)
        {
            name = hdr ? "SZDQ_ProdCpuLutHdr" : "SZDQ_ProdCpuLutLdr",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        var cols = new Color32[W * H];
        for (int py = 0; py < H; py++)
        {
            float g0 = py / (float)(H - 1);
            for (int px = 0; px < W; px++)
            {
                int slice = px / H;
                float r0 = (px % H) / (float)(H - 1);
                float b0 = slice / (float)(H - 1);
                Vector3 outLin = hdr
                    ? NeutralTonemapV(new Vector3(LogCToLinear1(r0), LogCToLinear1(g0), LogCToLinear1(b0)))
                    : new Vector3(r0, g0, b0);
                byte rr = (byte)Mathf.Clamp(Mathf.RoundToInt(outLin.x * 255f), 0, 255);
                byte gg = (byte)Mathf.Clamp(Mathf.RoundToInt(outLin.y * 255f), 0, 255);
                byte bb = (byte)Mathf.Clamp(Mathf.RoundToInt(outLin.z * 255f), 0, 255);
                cols[py * W + px] = new Color32(rr, gg, bb, 255);
            }
        }
        tex.SetPixels32(cols);
        tex.Apply(false, false);
        if (hdr) _cpuLutHdr = tex; else _cpuLutLdr = tex;
        return tex;
    }
}
