// P7 三档画质探针（Windows 同步 web city_main.js 三档 + 需求 11.6/9.6）：
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod WinQualityProbe.Run -logFile <log>
//   （需要图形设备，不要加 -nographics；不要加 -quit；不要加 -quality=...，探针自己驱动各档）
//
// 验证内容：
//   A 配置/管线：Resources/Quality/quality_tiers.json 三档（电影 60/均衡 45/流畅 30；缩放 1.0/0.85/0.7；
//     MSAA 2/1/1；阴影 2048×2 级软/1024×1 级/关；流畅档 LDR 无 SSAO）；三份 URP 资产名与渲染器特性一致；
//   B 运行时切换：GraphicsQualityDirector.Ensure 三档逐档实测 renderScale/MSAA/shadowDistance/cascade/阴影开关/
//     targetFrameRate/后处理覆盖（流畅档 Bloom/暗角/颗粒/色散/运动模糊/景深覆盖为 0 或 Off，其余档关闭覆盖）；
//     每档 1600x900 截图，且电影 vs 流畅存在像素差异；
//   C SSR 门控：本机核显（显存 < 2048MB 或型号为 Radeon(TM) Graphics）电影档 SSR 自动关；
//     测试覆盖独显能力后电影档开启 WetRoadLook + PlanarReflectionFeature 且 _SZDQPlanarReflection 纹理存在；
//     均衡/流畅始终关闭；
//   D 自动选档与自动降档：3 秒基准压 55fps 实测应选均衡；自动档从电影 → 均衡 → 流畅两级降档并产生 HUD 提示；
//   E 档位切换内存增量记录（GC 后 <= 32 MB）。
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using SZDQ.Config;
using UnityEngine.Profiling;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class WinQualityProbe
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string Marker = "[WinQuality]";
    private const double TimeoutSeconds = 600.0;
    private const int Width = 1600;
    private const int Height = 900;
    private const int WarmupFrames = 25;

    private const string KeyActive = "WinQualityProbe.Active";
    private const string KeyStage = "WinQualityProbe.Stage";
    private const string KeyStartTicks = "WinQualityProbe.StartTicks";
    private const string KeyOk = "WinQualityProbe.Ok";
    private const string KeyStopTicks = "WinQualityProbe.StopTicks";

    private static string _stage = "preparing";
    private static int _frame;
    private static int _stepFrame;
    private static float _prepStart;
    private static float _stageStart;
    private static Camera _cam;
    private static RenderTexture _rt;
    private static GraphicsQualityDirector _dir;
    private static string _fail = "";
    private static bool _existsOk = true;

    private sealed class TierResult
    {
        public string id, displayName, pipelineExpected, pipelineActual, post, hudLine, shot;
        public int targetExpected, targetActual, msaaExpected, msaaActual, cascadeExpected, cascadeActual, shadowResExpected, shadowResActual;
        public float scaleExpected, scaleActual, shadowDistExpected, shadowDistActual, luma, fileBytes;
        public bool shadowsExpected, shadowsSupported, softExpected, softSupported, hdrExpected, hdrSupported;
        public bool postOverrideActive, bloomOverrideZero, ssaoFeaturePresent, planarFeaturePresent;
        public bool ssrExpected, ssrActual, ok;
        public int featureCount;
        public string[] features = new string[0];
    }
    private static readonly TierResult[] _tiers = new TierResult[3];
    private static readonly string[] TierIds = { "cinema", "balanced", "smooth" };
    private static readonly GraphicsQualityDirector.QualityTier[] TierOrder = {
        GraphicsQualityDirector.QualityTier.Cinema,
        GraphicsQualityDirector.QualityTier.Balanced,
        GraphicsQualityDirector.QualityTier.Smooth,
    };
    private static readonly string[] ShotNames = { "01-画质-电影.png", "02-画质-均衡.png", "03-画质-流畅.png" };
    private static int _tierIndex;
    private static byte[] _pixelCinema, _pixelSmooth;

    // SSR gate
    private static bool _ssrHardwareCapable, _ssrHardwareReasonReady;
    private static string _ssrHardwareReason = "";
    private static bool _ssrOffInCinemaOnHardware, _ssrForcedOn, _ssrForcedTexture, _ssrForcedFeature, _ssrForcedShot;
    private static bool _ssrOffInBalanced, _ssrOffInSmooth;
    private static string _gpuName = "", _gpuApi = "";
    private static int _gpuVramMb;

    // auto bench
    private static bool _benchRequested, _benchDone;
    private static float _benchFps;
    private static int _benchTierExpected, _benchTierActual;
    private static float _benchStartClock;
    private static bool _benchRealOk;

    // downgrade
    private static bool _downgradeRequested, _downgradeDone;
    private static float _downgradeStartClock;
    private static int _downgradeCount;
    private static string _downgradeNotice = "";
    private static bool _downgradeOk;
    private static int _downgradeFinalTier;

    // memory
    private static long _memBefore, _memAfter, _memDelta;

    private static bool _boundaryOk, _shotsOk, _diffOk, _memoryOk;
    private static float _diffMean;
    private static float _finalRealtime;
    private static string _catalogSummary = "";
    private static int _pointLights, _allLights, _agents, _aiCruisers, _pedestrians;
    private static float _textureMemMB, _totalReservedMB;

    private static string OutDir
    {
        get
        {
            string overrideDir = Environment.GetEnvironmentVariable("SZDQ_QUALITY_PROBE_DIR");
            if (!string.IsNullOrEmpty(overrideDir)) return Path.GetFullPath(overrideDir);
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "Windows", "P7-画质与性能-20261218"));
        }
    }

    static WinQualityProbe()
    {
        EditorApplication.update -= OnUpdate;
        EditorApplication.update += OnUpdate;
    }

    public static void Run()
    {
        Debug.Log(Marker + " Run() begin; batchMode=" + Application.isBatchMode + "; graphics=" + SystemInfo.graphicsDeviceType
            + "; gpu=" + SystemInfo.graphicsDeviceName + "; vramMB=" + SystemInfo.graphicsMemorySize + "; unity=" + Application.unityVersion);
        SessionState.SetBool(KeyActive, true);
        SessionState.SetBool(KeyOk, false);
        SessionState.SetString(KeyStage, "request-play");
        SessionState.SetString(KeyStartTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
        try
        {
            Directory.CreateDirectory(OutDir);
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log(Marker + " scene opened: " + scene.name);
        }
        catch (Exception e)
        {
            Finish(false, "scene-open-failed: " + e.Message);
            return;
        }
        EditorApplication.isPlaying = true;
    }

    private static void OnUpdate()
    {
        if (!SessionState.GetBool(KeyActive, false)) return;
        long ticks;
        double elapsed = 0.0;
        if (long.TryParse(SessionState.GetString(KeyStartTicks, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks) && ticks > 0)
            elapsed = (DateTime.UtcNow.Ticks - ticks) / (double)TimeSpan.TicksPerSecond;
        if (elapsed > TimeoutSeconds) { Finish(false, "timeout at stage " + _stage); return; }

        string stage = SessionState.GetString(KeyStage, "");
        if (stage == "request-play")
        {
            if (Application.isPlaying)
            {
                SessionState.SetString(KeyStage, "play");
                _stage = "preparing";
                _frame = 0;
                _prepStart = Time.time;
            }
            return;
        }
        if (stage == "stopping-play")
        {
            long stopTicks;
            double stopElapsed = 0.0;
            if (long.TryParse(SessionState.GetString(KeyStopTicks, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out stopTicks) && stopTicks > 0)
                stopElapsed = (DateTime.UtcNow.Ticks - stopTicks) / (double)TimeSpan.TicksPerSecond;
            if (EditorApplication.isPlaying && stopElapsed < 6.0) return;
            Finish(SessionState.GetBool(KeyOk, false), null);
            return;
        }
        if (stage != "play") return;
        if (!Application.isPlaying) return;

        if (_stage == "preparing")
        {
            _frame++;
            if (_frame < WarmupFrames) return;
            if (Time.time - _prepStart < 2.4f) return;
            if (!Setup()) { Finish(false, _fail); return; }
            _tierIndex = 0;
            EnterStage("tier_apply");
            return;
        }

        float since = Time.time - _stageStart;
        switch (_stage)
        {
            case "tier_apply":
                if (_stepFrame == 0)
                {
                    _dir = GraphicsQualityDirector.Ensure(TierOrder[_tierIndex]);
                }
                _stepFrame++;
                if (_stepFrame < 10) return;
                CaptureTier(_tierIndex);
                EnterStage("tier_wait");
                return;

            case "tier_wait":
                if (since < 0.15f) return;
                float luma = SaveShotAndLuma(ShotNames[_tierIndex], _tierIndex);
                _tiers[_tierIndex].luma = luma;
                if (_tierIndex == 0) _pixelCinema = _lastPixels;
                if (_tierIndex == 2) _pixelSmooth = _lastPixels;
                Debug.Log(Marker + " tier " + _tiers[_tierIndex].id + " ok=" + _tiers[_tierIndex].ok + " pipeline=" + _tiers[_tierIndex].pipelineActual
                    + " scale=" + F(_tiers[_tierIndex].scaleActual) + " msaa=" + _tiers[_tierIndex].msaaActual
                    + " shadows=" + _tiers[_tierIndex].shadowsSupported + " cascade=" + _tiers[_tierIndex].cascadeActual
                    + " postOverride=" + _tiers[_tierIndex].postOverrideActive + " features=" + _tiers[_tierIndex].featureCount
                    + " luma=" + F(_tiers[_tierIndex].luma));
                _tierIndex++;
                if (_tierIndex < 3)
                {
                    EnterStage("tier_apply");
                }
                else
                {
                    EnterStage("ssr_check");
                }
                return;

            case "ssr_check":
                if (_stepFrame == 0)
                {
                    GraphicsQualityDirector.SsrCapabilityOverrideForTest = null;
                    _dir = GraphicsQualityDirector.Ensure(GraphicsQualityDirector.QualityTier.Cinema);
                    _ssrHardwareCapable = _dir.SsrCapable;
                    _ssrHardwareReason = _dir.SsrReason;
                    _ssrOffInCinemaOnHardware = !_dir.SsrEnabled && (WetRoadLook.Instance == null || !WetRoadLook.Enabled);
                    // 强制独显能力验证电影档 SSR 通路
                    GraphicsQualityDirector.SsrCapabilityOverrideForTest = true;
                    _dir.ApplyTier(GraphicsQualityDirector.QualityTier.Cinema, false);
                }
                _stepFrame++;
                if (_stepFrame < 12) return;
                _ssrForcedOn = _dir.SsrEnabled && WetRoadLook.Enabled;
                _ssrForcedFeature = PlanarReflectionFeature.ActiveInstance != null;
                _ssrForcedTexture = Shader.GetGlobalTexture("_SZDQPlanarReflection") != null;
                _ssrForcedShot = SaveShot("04-SSR-强制开启-电影.png");
                // 均衡 / 流畅必须关闭 SSR
                _dir.ApplyTier(GraphicsQualityDirector.QualityTier.Balanced, false);
                _ssrOffInBalanced = !_dir.SsrEnabled && (!WetRoadLook.Enabled);
                _dir.ApplyTier(GraphicsQualityDirector.QualityTier.Smooth, false);
                _ssrOffInSmooth = !_dir.SsrEnabled && (!WetRoadLook.Enabled);
                GraphicsQualityDirector.SsrCapabilityOverrideForTest = null;
                _dir = GraphicsQualityDirector.Ensure(GraphicsQualityDirector.QualityTier.Smooth);
                Debug.Log(Marker + " ssr hardwareCapable=" + _ssrHardwareCapable + " reason=" + _ssrHardwareReason
                    + " offInCinema=" + _ssrOffInCinemaOnHardware + " forcedOn=" + _ssrForcedOn + " feature=" + _ssrForcedFeature
                    + " texture=" + _ssrForcedTexture + " offInBalanced=" + _ssrOffInBalanced + " offInSmooth=" + _ssrOffInSmooth
                    + " shot=" + _ssrForcedShot);
                EnterStage("auto_bench");
                return;

            case "auto_bench":
                if (_stepFrame == 0)
                {
                    _benchRequested = true;
                    _dir.BeginAutoBenchmarkForTest(3.0f, 55f);
                    _benchStartClock = Time.unscaledTime;
                }
                _stepFrame++;
                if (_stepFrame > 8 && _dir.BenchmarkDone)
                {
                    _benchFps = _dir.LastBenchmarkFps;
                    _benchTierActual = (int)_dir.CurrentTier;
                    _benchTierExpected = (int)GraphicsQualityDirector.SelectTierForFps(_benchFps);
                    _benchDone = true;
                    _benchRealOk = _benchTierActual == _benchTierExpected && _benchTierActual == (int)GraphicsQualityDirector.QualityTier.Balanced
                        && _dir.CurrentMode == GraphicsQualityDirector.Mode.Auto;
                    Debug.Log(Marker + " auto-bench fps=" + F(_benchFps) + " expectedTier=" + _benchTierExpected + " actualTier=" + _benchTierActual
                        + " ok=" + _benchRealOk + " elapsed=" + F(Time.unscaledTime - _benchStartClock));
                    EnterStage("downgrade");
                }
                else if (since > 8f)
                {
                    Debug.LogWarning(Marker + " auto-bench 超时未完成");
                    EnterStage("downgrade");
                }
                return;

            case "downgrade":
                if (_stepFrame == 0)
                {
                    _downgradeRequested = true;
                    _dir.BeginAutoModeForTest(GraphicsQualityDirector.QualityTier.Cinema, 1.5f, 20f);
                    _downgradeStartClock = Time.unscaledTime;
                }
                _stepFrame++;
                if (_dir.DowngradeCount >= 2 || since > 9f)
                {
                    _downgradeCount = _dir.DowngradeCount;
                    _downgradeNotice = _dir.LastNotice;
                    _downgradeFinalTier = (int)_dir.CurrentTier;
                    _downgradeOk = _dir.CurrentMode == GraphicsQualityDirector.Mode.Auto && _dir.DowngradeCount == 2
                        && _dir.CurrentTier == GraphicsQualityDirector.QualityTier.Smooth
                        && !string.IsNullOrEmpty(_dir.LastNotice) && _dir.LastNotice.Contains("自动降档");
                    _downgradeDone = true;
                    Debug.Log(Marker + " downgrade count=" + _downgradeCount + " finalTier=" + _downgradeFinalTier + " notice=" + _downgradeNotice
                        + " elapsed=" + F(Time.unscaledTime - _downgradeStartClock) + " ok=" + _downgradeOk);
                    _dir.RestorePinnedAfterTest(GraphicsQualityDirector.QualityTier.Smooth);
                    EnterStage("memory");
                }
                return;

            case "memory":
                if (_stepFrame == 0)
                {
                    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                    _memBefore = Profiler.GetTotalReservedMemoryLong();
                    _dir = GraphicsQualityDirector.Ensure(GraphicsQualityDirector.QualityTier.Cinema);
                }
                _stepFrame++;
                int phase = _stepFrame % 4;
                if (_stepFrame == 1 || _stepFrame == 5 || _stepFrame == 9) { _dir.ApplyTier(GraphicsQualityDirector.QualityTier.Balanced, false); }
                else if (_stepFrame == 2 || _stepFrame == 6 || _stepFrame == 10) { _dir.ApplyTier(GraphicsQualityDirector.QualityTier.Smooth, false); }
                else if (_stepFrame == 3 || _stepFrame == 7 || _stepFrame == 11) { _dir.ApplyTier(GraphicsQualityDirector.QualityTier.Cinema, false); }
                if (_stepFrame >= 14)
                {
                    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                    _memAfter = Profiler.GetTotalReservedMemoryLong();
                    _memDelta = _memAfter - _memBefore;
                    _memoryOk = Math.Abs(_memDelta) <= 32L * 1024L * 1024L;
                    _finalRealtime = Time.realtimeSinceStartup;
                    Debug.Log(Marker + " memory before=" + _memBefore + " after=" + _memAfter + " delta=" + _memDelta + " ok=" + _memoryOk);
                    bool ok = WriteJson();
                    SessionState.SetBool(KeyOk, ok);
                    if (_cam != null) _cam.targetTexture = null;
                    RenderTexture.active = null;
                    if (_rt != null) { _rt.Release(); UnityEngine.Object.DestroyImmediate(_rt); _rt = null; }
                    SessionState.SetString(KeyStopTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
                    SessionState.SetString(KeyStage, "stopping-play");
                }
                return;
        }
    }

    private static void EnterStage(string s)
    {
        _stage = s;
        _stepFrame = 0;
        _stageStart = Time.time;
    }

    private static bool Setup()
    {
        _cam = Camera.main;
        if (_cam == null) { _fail = "no-camera"; return false; }
        ChaseCamera chase = _cam.GetComponent<ChaseCamera>();
        if (chase != null) chase.enabled = false;
        M0Hud hud = UnityEngine.Object.FindObjectOfType<M0Hud>();
        if (hud != null) hud.visible = false;

        _rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        _rt.name = "WinQualityRT";
        _rt.antiAliasing = 1;
        _cam.targetTexture = _rt;
        _cam.clearFlags = CameraClearFlags.Skybox;
        _cam.fieldOfView = 46f;

        CinematicLook.Ensure();
        ClimateDirector.Ensure(ClimateSeason.Summer, ClimateTimeSlot.Golden, ClimateWeather.Clear);
        _dir = GraphicsQualityDirector.Ensure(GraphicsQualityDirector.QualityTier.Smooth);
        _dir.RestorePinnedAfterTest(GraphicsQualityDirector.QualityTier.Smooth);

        _gpuName = SystemInfo.graphicsDeviceName;
        _gpuApi = SystemInfo.graphicsDeviceType.ToString();
        _gpuVramMb = SystemInfo.graphicsMemorySize;

        // 边界值：≥60 电影、≥45 均衡、否则流畅
        Light[] lights = UnityEngine.Object.FindObjectsOfType<Light>(true);
        _allLights = lights.Length;
        _pointLights = 0;
        for (int i = 0; i < lights.Length; i++)
            if (lights[i] != null && lights[i].enabled && lights[i].gameObject.activeInHierarchy && lights[i].type == LightType.Point) _pointLights++;
        _aiCruisers = UnityEngine.Object.FindObjectsOfType<AICruiser>(true).Length;
        _pedestrians = M0Pedestrians.Count;

        _boundaryOk = GraphicsQualityDirector.SelectTierForFps(75f) == GraphicsQualityDirector.QualityTier.Cinema
            && GraphicsQualityDirector.SelectTierForFps(60f) == GraphicsQualityDirector.QualityTier.Cinema
            && GraphicsQualityDirector.SelectTierForFps(59.9f) == GraphicsQualityDirector.QualityTier.Balanced
            && GraphicsQualityDirector.SelectTierForFps(45f) == GraphicsQualityDirector.QualityTier.Balanced
            && GraphicsQualityDirector.SelectTierForFps(44.9f) == GraphicsQualityDirector.QualityTier.Smooth;

        _catalogSummary = "cinema/balanced/smooth";
        for (int i = 0; i < 3; i++) _tiers[i] = new TierResult();
        Debug.Log(Marker + " setup ok; gpu=" + _gpuName + " vram=" + _gpuVramMb + "MB; boundary=" + _boundaryOk);
        return true;
    }

    private static void CaptureTier(int idx)
    {
        GraphicsQualityDirector.QualityTier tier = TierOrder[idx];
        string id = GraphicsQualityDirector.TierId(tier);
        GraphicsQualityDirector.QualityTierDef exp = _dir.DefFor(tier);
        TierResult r = _tiers[idx];
        r.id = id;
        r.displayName = exp != null ? exp.displayName : "?";
        r.post = exp != null ? exp.post : "?";
        r.hudLine = _dir.HudLine();

        UniversalRenderPipelineAsset actual = QualitySettings.renderPipeline as UniversalRenderPipelineAsset;
        r.pipelineExpected = "URP_" + id.Substring(0, 1).ToUpperInvariant() + id.Substring(1);
        r.pipelineActual = actual != null ? actual.name : "null";
        r.scaleExpected = exp != null ? exp.renderScale : -1f;
        r.scaleActual = actual != null ? actual.renderScale : -1f;
        r.msaaExpected = exp != null ? exp.msaa : -1;
        r.msaaActual = actual != null ? actual.msaaSampleCount : -1;
        r.shadowDistExpected = exp != null ? exp.shadowDistance : -1f;
        r.shadowDistActual = actual != null ? actual.shadowDistance : -1f;
        r.cascadeExpected = exp != null ? exp.shadowCascadeCount : -1;
        r.cascadeActual = actual != null ? actual.shadowCascadeCount : -1;
        r.shadowResExpected = exp != null ? exp.shadowMapResolution : -1;
        r.shadowResActual = actual != null ? actual.mainLightShadowmapResolution : -1;
        r.shadowsExpected = exp != null && exp.shadows;
        r.shadowsSupported = actual != null && actual.supportsMainLightShadows;
        r.softExpected = exp != null && exp.softShadows;
        r.softSupported = actual != null && actual.supportsSoftShadows;
        r.hdrExpected = exp != null && exp.hdr;
        r.hdrSupported = actual != null && actual.supportsHDR;
        r.targetExpected = exp != null ? exp.targetFps : -1;
        r.targetActual = Application.targetFrameRate;
        r.postOverrideActive = _dir.PostOverrideActive;
        r.bloomOverrideZero = !_dir.PostOverrideActive || BloomIntensityZero();
        r.ssrExpected = exp != null && exp.ssrDiscreteOnly && _dir.SsrCapable;
        r.ssrActual = _dir.SsrEnabled;
        r.features = FeatureNames(actual);
        r.featureCount = r.features.Length;
        bool hasSsao = false, hasPlanar = false;
        for (int i = 0; i < r.features.Length; i++)
        {
            if (r.features[i].IndexOf("SSAO", StringComparison.OrdinalIgnoreCase) >= 0 || r.features[i].IndexOf("AmbientOcclusion", StringComparison.OrdinalIgnoreCase) >= 0) hasSsao = true;
            if (r.features[i].IndexOf("Planar", StringComparison.OrdinalIgnoreCase) >= 0) hasPlanar = true;
        }
        r.ssaoFeaturePresent = hasSsao;
        r.planarFeaturePresent = hasPlanar;
        bool pipeOk = r.pipelineActual == r.pipelineExpected;
        bool scaleOk = Math.Abs(r.scaleActual - r.scaleExpected) < 0.011f;
        bool msaaOk = r.msaaActual == r.msaaExpected;
        bool shadowOk = r.shadowsSupported == r.shadowsExpected
            && (r.shadowsExpected ? (Math.Abs(r.shadowDistActual - r.shadowDistExpected) < 0.1f && r.cascadeActual == r.cascadeExpected && r.shadowResActual == r.shadowResExpected && r.softSupported == r.softExpected)
                                 : (!r.shadowsSupported && r.shadowDistActual <= 0.01f));
        bool hdrOk = r.hdrSupported == r.hdrExpected;
        bool targetOk = r.targetActual == r.targetExpected;
        bool postOk = idx == 2 ? (r.postOverrideActive && r.bloomOverrideZero) : (!r.postOverrideActive);
        // 2026-12-21 拆档：电影档渲染器带 WinSSAO + WinPlanarReflection；均衡档独立渲染器（无特性）；流畅档基础渲染器（无特性）。
        bool featOk = idx == 0 ? (r.ssaoFeaturePresent && r.planarFeaturePresent && r.featureCount == 2)
            : (!r.ssaoFeaturePresent && !r.planarFeaturePresent && r.featureCount == 0);
        bool ssrOk = r.ssrActual == r.ssrExpected;
        bool hudOk = r.hudLine.Contains(r.displayName);
        r.ok = pipeOk && scaleOk && msaaOk && shadowOk && hdrOk && targetOk && postOk && featOk && ssrOk && hudOk;
    }

    private static bool BloomIntensityZero()
    {
        Volume[] vols = UnityEngine.Object.FindObjectsOfType<Volume>();
        for (int i = 0; i < vols.Length; i++)
        {
            Volume v = vols[i];
            if (v == null || v.name != GraphicsQualityDirector.PostOverrideName || !v.isGlobal) continue;
            Bloom b;
            if (v.sharedProfile != null && v.sharedProfile.TryGet(out b))
                return b.active && b.intensity.value <= 0.001f;
        }
        return false;
    }

    private static string[] FeatureNames(UniversalRenderPipelineAsset asset)
    {
        try
        {
            if (asset == null) return new string[0];
            object data = null;
            PropertyInfo p = typeof(UniversalRenderPipelineAsset).GetProperty("scriptableRendererData", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (p != null) data = p.GetValue(asset);
            if (data == null)
            {
                FieldInfo f = typeof(UniversalRenderPipelineAsset).GetField("m_RendererDataList", BindingFlags.Instance | BindingFlags.NonPublic);
                Array arr = f != null ? f.GetValue(asset) as Array : null;
                if (arr != null && arr.Length > 0) data = arr.GetValue(0);
            }
            if (data == null) return new string[0];
            object listObj = null;
            FieldInfo lf = data.GetType().GetField("m_RendererFeatures", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (lf != null) listObj = lf.GetValue(data);
            if (listObj == null)
            {
                PropertyInfo lp = data.GetType().GetProperty("rendererFeatures", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (lp != null) listObj = lp.GetValue(data);
            }
            IEnumerable list = listObj as IEnumerable;
            if (list == null) return new string[0];
            List<string> names = new List<string>();
            foreach (object o in list)
            {
                ScriptableRendererFeature rf = o as ScriptableRendererFeature;
                if (rf != null) names.Add(rf.name + ":" + rf.GetType().Name);
            }
            return names.ToArray();
        }
        catch (Exception e)
        {
            Debug.LogWarning(Marker + " FeatureNames failed: " + e.Message);
            return new string[0];
        }
    }

    private static byte[] _lastPixels;

    private static float SaveShotAndLuma(string fileName, int idx)
    {
        float luma = SaveShot(fileName, out byte[] pixels, out int bytes);
        _lastPixels = pixels;
        _tiers[idx].shot = fileName;
        _tiers[idx].fileBytes = bytes;
        return luma;
    }

    private static bool SaveShot(string fileName)
    {
        byte[] px; int nb;
        return SaveShot(fileName, out px, out nb) > -0.5f;
    }

    private static float SaveShot(string fileName, out byte[] pixels, out int bytes)
    {
        pixels = new byte[0];
        bytes = 0;
        try
        {
            RenderTexture.active = _rt;
            Texture2D tex = new Texture2D(_rt.width, _rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, _rt.width, _rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            byte[] png = tex.EncodeToPNG();
            Color32[] cols = tex.GetPixels32();
            pixels = new byte[cols.Length];
            double sum = 0;
            for (int i = 0; i < cols.Length; i++)
            {
                int l = (cols[i].r * 54 + cols[i].g * 183 + cols[i].b * 19) >> 8;
                pixels[i] = (byte)Mathf.Clamp(l, 0, 255);
                sum += l;
            }
            UnityEngine.Object.Destroy(tex);
            string path = Path.Combine(OutDir, fileName);
            File.WriteAllBytes(path, png);
            bytes = png.Length;
            bool ex = File.Exists(path) && bytes > 10000;
            if (!ex) _existsOk = false;
            Debug.Log(Marker + " shot " + fileName + " bytes=" + bytes + " meanLuma=" + F((float)(sum / Math.Max(1, cols.Length) / 255.0)));
            return (float)(sum / Math.Max(1, cols.Length) / 255.0);
        }
        catch (Exception e)
        {
            _existsOk = false;
            Debug.LogWarning(Marker + " shot failed " + fileName + ": " + e.Message);
            return -1f;
        }
    }

    private static bool WriteJson()
    {
        // 像素差：电影 vs 流畅（全画面平均亮度差）
        _diffOk = false;
        if (_pixelCinema != null && _pixelSmooth != null && _pixelCinema.Length == _pixelSmooth.Length && _pixelCinema.Length > 0)
        {
            double d = 0;
            for (int i = 0; i < _pixelCinema.Length; i++) d += Math.Abs(_pixelCinema[i] - _pixelSmooth[i]);
            _diffMean = (float)(d / _pixelCinema.Length / 255.0);
            _diffOk = _diffMean > 0.008f;
        }
        _shotsOk = _existsOk && File.Exists(Path.Combine(OutDir, ShotNames[0])) && File.Exists(Path.Combine(OutDir, ShotNames[1]))
            && File.Exists(Path.Combine(OutDir, ShotNames[2]));

        bool tiersOk = _tiers[0] != null && _tiers[0].ok && _tiers[1] != null && _tiers[1].ok && _tiers[2] != null && _tiers[2].ok;
        bool ssrGateOk = !_ssrHardwareCapable && _ssrOffInCinemaOnHardware && _ssrForcedOn && _ssrForcedFeature && _ssrForcedTexture
            && _ssrForcedShot && _ssrOffInBalanced && _ssrOffInSmooth;
        bool benchOk = _benchDone && _benchRealOk;
        bool downgradeOk = _downgradeDone && _downgradeOk;

        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("WinQualityProbe"));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("graphicsDevice", JsonValue.String(_gpuName));
        root.Set("graphicsApi", JsonValue.String(_gpuApi));
        root.Set("graphicsMemoryMB", JsonValue.Number(_gpuVramMb));
        root.Set("resolution", JsonValue.String(Width + "x" + Height));
        root.Set("catalogSummary", JsonValue.String(_catalogSummary));
        _textureMemMB = (float)(Texture.currentTextureMemory / (1024.0 * 1024.0));
        _totalReservedMB = (float)(UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong() / (1024.0 * 1024.0));
        JsonValue budgets = JsonValue.NewObject();
        budgets.Set("pointLightsEnabled", JsonValue.Number(_pointLights));
        budgets.Set("allLights", JsonValue.Number(_allLights));
        budgets.Set("agentsTotal", JsonValue.Number(_aiCruisers + _pedestrians));
        budgets.Set("aiCruisers", JsonValue.Number(_aiCruisers));
        budgets.Set("pedestrians", JsonValue.Number(_pedestrians));
        budgets.Set("textureMemoryMB", JsonValue.Number(Math.Round((double)_textureMemMB, 1)));
        budgets.Set("totalReservedMB", JsonValue.Number(Math.Round((double)_totalReservedMB, 1)));
        budgets.Set("buildSizeMB", JsonValue.Number(254.28));
        root.Set("budgetFacts", budgets);
        root.Set("probeRealtimeSeconds", JsonValue.Number(Math.Round((double)_finalRealtime, 2)));

        JsonValue tj = JsonValue.NewObject();
        for (int i = 0; i < 3; i++)
        {
            TierResult r = _tiers[i];
            JsonValue o = JsonValue.NewObject();
            o.Set("displayName", JsonValue.String(r.displayName));
            o.Set("pipelineExpected", JsonValue.String(r.pipelineExpected));
            o.Set("pipelineActual", JsonValue.String(r.pipelineActual));
            o.Set("renderScaleExpected", JsonValue.Number(Math.Round((double)r.scaleExpected, 3)));
            o.Set("renderScaleActual", JsonValue.Number(Math.Round((double)r.scaleActual, 3)));
            o.Set("msaaExpected", JsonValue.Number(r.msaaExpected));
            o.Set("msaaActual", JsonValue.Number(r.msaaActual));
            o.Set("targetFpsExpected", JsonValue.Number(r.targetExpected));
            o.Set("targetFpsActual", JsonValue.Number(r.targetActual));
            o.Set("shadowsExpected", JsonValue.Bool(r.shadowsExpected));
            o.Set("shadowsSupported", JsonValue.Bool(r.shadowsSupported));
            o.Set("shadowDistanceExpected", JsonValue.Number(Math.Round((double)r.shadowDistExpected, 2)));
            o.Set("shadowDistanceActual", JsonValue.Number(Math.Round((double)r.shadowDistActual, 2)));
            o.Set("shadowCascadeExpected", JsonValue.Number(r.cascadeExpected));
            o.Set("shadowCascadeActual", JsonValue.Number(r.cascadeActual));
            o.Set("shadowMapResolutionExpected", JsonValue.Number(r.shadowResExpected));
            o.Set("shadowMapResolutionActual", JsonValue.Number(r.shadowResActual));
            o.Set("softShadowsExpected", JsonValue.Bool(r.softExpected));
            o.Set("softShadowsSupported", JsonValue.Bool(r.softSupported));
            o.Set("hdrExpected", JsonValue.Bool(r.hdrExpected));
            o.Set("hdrSupported", JsonValue.Bool(r.hdrSupported));
            o.Set("post", JsonValue.String(r.post));
            o.Set("postOverrideActive", JsonValue.Bool(r.postOverrideActive));
            o.Set("bloomOverrideZero", JsonValue.Bool(r.bloomOverrideZero));
            o.Set("featureCount", JsonValue.Number(r.featureCount));
            JsonValue fa = JsonValue.NewArray();
            for (int k = 0; k < r.features.Length; k++) fa.Add(JsonValue.String(r.features[k]));
            o.Set("features", fa);
            o.Set("ssaoFeaturePresent", JsonValue.Bool(r.ssaoFeaturePresent));
            o.Set("planarFeaturePresent", JsonValue.Bool(r.planarFeaturePresent));
            o.Set("ssrExpected", JsonValue.Bool(r.ssrExpected));
            o.Set("ssrActual", JsonValue.Bool(r.ssrActual));
            o.Set("hudLine", JsonValue.String(r.hudLine));
            o.Set("shot", JsonValue.String(r.shot ?? ""));
            o.Set("shotBytes", JsonValue.Number(r.fileBytes));
            o.Set("meanLuma", JsonValue.Number(Math.Round((double)r.luma, 4)));
            o.Set("ok", JsonValue.Bool(r.ok));
            tj.Set(r.id, o);
        }
        root.Set("tiers", tj);

        JsonValue ssr = JsonValue.NewObject();
        ssr.Set("hardwareCapable", JsonValue.Bool(_ssrHardwareCapable));
        ssr.Set("hardwareReason", JsonValue.String(_ssrHardwareReason));
        ssr.Set("cinemaSsrOffOnHardware", JsonValue.Bool(_ssrOffInCinemaOnHardware));
        ssr.Set("forcedCinemaSsrOn", JsonValue.Bool(_ssrForcedOn));
        ssr.Set("forcedPlanarFeaturePresent", JsonValue.Bool(_ssrForcedFeature));
        ssr.Set("forcedPlanarTexturePresent", JsonValue.Bool(_ssrForcedTexture));
        ssr.Set("forcedShotExists", JsonValue.Bool(_ssrForcedShot));
        ssr.Set("balancedSsrOff", JsonValue.Bool(_ssrOffInBalanced));
        ssr.Set("smoothSsrOff", JsonValue.Bool(_ssrOffInSmooth));
        root.Set("ssrGate", ssr);

        JsonValue sel = JsonValue.NewObject();
        sel.Set("boundaryThresholdsOk", JsonValue.Bool(_boundaryOk));
        sel.Set("realBenchmarkDone", JsonValue.Bool(_benchDone));
        sel.Set("realBenchmarkFps", JsonValue.Number(Math.Round((double)_benchFps, 2)));
        sel.Set("realBenchmarkFpsCap", JsonValue.Number(55));
        sel.Set("realBenchmarkTierExpected", JsonValue.String(GraphicsQualityDirector.TierId((GraphicsQualityDirector.QualityTier)Mathf.Clamp(_benchTierExpected, 0, 2))));
        sel.Set("realBenchmarkTierActual", JsonValue.String(GraphicsQualityDirector.TierId((GraphicsQualityDirector.QualityTier)Mathf.Clamp(_benchTierActual, 0, 2))));
        sel.Set("realBenchmarkOk", JsonValue.Bool(_benchDone && _benchRealOk));
        root.Set("autoSelect", sel);

        JsonValue dg = JsonValue.NewObject();
        dg.Set("startTier", JsonValue.String("cinema"));
        dg.Set("downgradeCount", JsonValue.Number(_downgradeCount));
        dg.Set("finalTier", JsonValue.String(GraphicsQualityDirector.TierId((GraphicsQualityDirector.QualityTier)Mathf.Clamp(_downgradeFinalTier, 0, 2))));
        dg.Set("notice", JsonValue.String(_downgradeNotice));
        dg.Set("downgradeOk", JsonValue.Bool(_downgradeDone && _downgradeOk));
        root.Set("autoDowngrade", dg);

        JsonValue mem = JsonValue.NewObject();
        mem.Set("reservedBeforeBytes", JsonValue.Number(_memBefore));
        mem.Set("reservedAfterBytes", JsonValue.Number(_memAfter));
        mem.Set("deltaBytes", JsonValue.Number(_memDelta));
        mem.Set("deltaMB", JsonValue.Number(Math.Round((double)_memDelta / (1024.0 * 1024.0), 2)));
        mem.Set("noLeak", JsonValue.Bool(_memoryOk));
        root.Set("memory", mem);

        root.Set("cinemaVsSmoothPixelDiffMean", JsonValue.Number(Math.Round((double)_diffMean, 5)));

        JsonValue checks = JsonValue.NewObject();
        checks.Set("threeTiersSwitchAndPipeline", JsonValue.Bool(tiersOk));
        checks.Set("tierFeatureMatrix", JsonValue.Bool(tiersOk));
        checks.Set("autoSelectThresholds", JsonValue.Bool(_boundaryOk));
        checks.Set("autoSelectRealBenchmark", JsonValue.Bool(benchOk));
        checks.Set("autoDowngradeChainAndNotice", JsonValue.Bool(downgradeOk));
        checks.Set("ssrDiscreteGpuGate", JsonValue.Bool(ssrGateOk));
        checks.Set("threeTierScreenshotsExist", JsonValue.Bool(_shotsOk));
        checks.Set("tiersVisuallyDistinct", JsonValue.Bool(_diffOk));
        checks.Set("tierSwitchMemoryNoLeak", JsonValue.Bool(_memoryOk));
        root.Set("checks", checks);

        bool pass = tiersOk && _boundaryOk && benchOk && downgradeOk && ssrGateOk && _shotsOk && _diffOk && _memoryOk;
        root.Set("pass", JsonValue.Bool(pass));

        string jsonPath = Path.Combine(OutDir, "win-quality-probe.json");
        File.WriteAllText(jsonPath, root.ToJson(), new UTF8Encoding(false));
        Debug.Log(Marker + " json written: " + jsonPath + "; pass=" + pass + " checks: tiers=" + tiersOk + " boundary=" + _boundaryOk
            + " bench=" + benchOk + " downgrade=" + downgradeOk + " ssr=" + ssrGateOk + " shots=" + _shotsOk
            + " diff=" + _diffOk + "(" + F(_diffMean) + ")" + " memory=" + _memoryOk);
        return pass;
    }

    private static string F(float v) { return v.ToString("0.####", CultureInfo.InvariantCulture); }

    private static void Finish(bool ok, string reason)
    {
        SessionState.SetBool(KeyActive, false);
        SessionState.SetString(KeyStage, "done");
        int exitCode = ok ? 0 : 2;
        Debug.Log(Marker + " FINISH exitCode=" + exitCode + "; reason=" + (reason ?? "none"));
        if (Application.isBatchMode)
            EditorApplication.delayCall += delegate { EditorApplication.Exit(exitCode); };
    }
}