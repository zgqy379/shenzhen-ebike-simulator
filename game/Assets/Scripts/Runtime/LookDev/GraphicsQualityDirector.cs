using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using SZDQ.Config;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// P7 三档画质总管（电影 / 均衡 / 流畅）。
///
/// 数据源：Resources/Quality/quality_tiers.json（三档目标帧率、渲染缩放、MSAA、阴影、后处理、SSR 门控）。
/// 管线：Resources/Quality/URP_{Cinema,Balanced,Smooth}.asset（三份 URP 资产，运行时切 QualitySettings.renderPipeline）。
/// 行为：
///   1) 命令行 -quality=cinema|balanced|smooth 固定档；-quality=auto 或缺省（正常启动）在首 3 秒基准后自动选档；
///   2) 自动档下帧率持续低于目标 20% 达 autoDowngrade.sustainSeconds 秒时自动降一档并提示玩家；
///      固定档（玩家显式选择）只记录低帧警告、不擅自改档；
///   3) SSR（湿路平面反射）只在电影档 + 独显（显存 >= 2048 MB 且非核显型号）开启；
///      核显 / 均衡 / 流畅关闭并回退现有湿路高光。显式 -wet-road 是 W2 既有调试开关，继续保留；
///   4) 流畅档：基础 URP 渲染器（无 SSAO/平面反射）、0.7 渲染缩放、无实时阴影、LDR、Bloom/暗角/颗粒/色散/运动模糊/景深用高优先级 Volume 覆盖关闭，保留色调映射与调色；
///      均衡档：独立 UniversalRenderer_Balanced（无 SSAO / 平面反射特性，2026-12-21 拆档，W-PERF-04）、0.85 缩放、单级 1024 阴影、1x MSAA、Bloom 保留；
///      电影档：URP_Cinema（2 级软阴影 2048、2x MSAA、1.0 缩放、SSAO + 独显 SSR）。
///   5) AI 车流 LOD（NpcVisualLod）：电影档用高细节电鸡 prefab；均衡/流畅档用程序化低模代理（省去 14 辆 AI 的高模细节与骑手细件），流畅档贴花假阴影合并为单网格。
///
/// 测试钩子（只在显式参数或探针调用时生效，不影响正常启动）：
///   -qualitytest-fps=N   把实际帧率上限压到 N（测自动选档/降档），不改变档位记录；
///   -quality-off         完全关闭本总管。
/// </summary>
[DefaultExecutionOrder(-60)]
public sealed class GraphicsQualityDirector : MonoBehaviour
{
    public enum QualityTier { Smooth = 0, Balanced = 1, Cinema = 2 }
    public enum Mode { Pinned, Auto }

    public const string OffFlag = "-quality-off";
    public const string QualityPrefix = "-quality=";
    public const string TestFpsPrefix = "-qualitytest-fps=";
    public const string ConfigResourcePath = "Quality/quality_tiers";
    public const string PostOverrideName = "M0_QualityPostOverride";
    public const string Marker = "[Quality]";

    public static GraphicsQualityDirector Instance { get; private set; }

    /// <summary>探针/测试用 SSR 能力覆盖；null 表示按真实硬件判断。</summary>
    public static bool? SsrCapabilityOverrideForTest;

    // ---- 公共只读状态 ----
    public Mode CurrentMode { get; private set; } = Mode.Pinned;
    public QualityTier CurrentTier { get; private set; } = QualityTier.Cinema;
    public QualityTierDef CurrentDef { get; private set; }
    public bool SsrCapable { get; private set; }
    public string SsrReason { get; private set; } = "not-evaluated";
    public bool SsrEnabled { get; private set; }
    public bool PostOverrideActive { get { return _overrideGo != null && _overrideGo.activeSelf; } }
    public string LastNotice { get; private set; } = string.Empty;
    public float NoticeUntil { get; private set; }
    public int DowngradeCount { get; private set; }
    public float LastBenchmarkFps { get; private set; }
    public bool BenchmarkDone { get; private set; }
    public float FirstFrameRealtimeSeconds { get; private set; } = -1f;
    public bool Applied { get; private set; }
    public string LastStatus { get; private set; } = "not-applied";

    // ---- 内部 ----
    private readonly Dictionary<string, QualityTierDef> _defs = new Dictionary<string, QualityTierDef>(StringComparer.OrdinalIgnoreCase);
    private float _benchmarkSeconds = 3f;
    private float _belowRatio = 0.8f;
    private float _sustainSeconds = 8f;
    private float _minIntervalSeconds = 15f;
    private bool _phaseBench;
    private float _benchStart;
    private int _benchFrames;
    private int _frames;
    private float _windowStart;
    private float _lastDowngradeAt = -999f;
    private float _testFpsCap;
    private bool _firstFrameLogged;
    private bool _benchHitchLogged;
    private bool _overrideWarnedLowFps;

    private GameObject _overrideGo;
    private Volume _overrideVolume;
    private VolumeProfile _overrideProfile;
    private Bloom _ovBloom;
    private Vignette _ovVignette;
    private FilmGrain _ovFilmGrain;
    private ChromaticAberration _ovChromatic;
    private MotionBlur _ovMotionBlur;
    private DepthOfField _ovDof;
    private ColorAdjustments _ovColorAdjust;
    private QualityBlobShadowRig _blobRig;

    public sealed class QualityTierDef
    {
        public string id;
        public string displayName;
        public int targetFps;
        public float renderScale;
        public int msaa;
        public string pipeline;
        public string renderer;
        public string post;
        public bool bloom;
        public bool ssao;
        public bool ssrDiscreteOnly;
        public bool shadows;
        public float shadowDistance;
        public int shadowCascadeCount;
        public int shadowMapResolution;
        public bool softShadows;
        public bool hdr;
        public int maxAgents;
    }

    // ---------------- 静态安装 ----------------

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (HasArg(OffFlag)) return;

        bool hasQualityArg = TryParseQualityArg(out string requested);
        // 编辑器探针（P1–P6）不传 -quality：不自动安装，避免干扰既有探针与 A/B。
        if (Application.isEditor && !hasQualityArg) return;
        // 既有 W2/P6 包内显式 -wet-road 调试口径（没有 -quality）：保留原行为，不让自动选档改写。
        if (!hasQualityArg && HasArg(WetRoadLook.OnFlag) && !HasArg(WetRoadLook.OffFlag)) return;

        if (FindObjectOfType<GraphicsQualityDirector>() != null) return;
        GameObject go = new GameObject("[GraphicsQualityDirector]");
        DontDestroyOnLoad(go);
        GraphicsQualityDirector d = go.AddComponent<GraphicsQualityDirector>();
        d.InitFromArgs(requested);
    }

    /// <summary>探针/脚本显式创建并固定档位（幂等）。</summary>
    public static GraphicsQualityDirector Ensure(QualityTier tier)
    {
        GraphicsQualityDirector d = Instance != null ? Instance : FindObjectOfType<GraphicsQualityDirector>();
        if (d == null)
        {
            GameObject go = new GameObject("[GraphicsQualityDirector]");
            d = go.AddComponent<GraphicsQualityDirector>();
        }
        d.CurrentMode = Mode.Pinned;
        d._phaseBench = false;
        d._testFpsCap = 0f;
        d.ApplyTier(tier, true);
        return d;
    }

    public static bool IsAutoRequested()
    {
        string r;
        if (!TryParseQualityArg(out r)) return true;
        return string.IsNullOrEmpty(r) || string.Equals(r, "auto", StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryParseQualityArg(out string value)
    {
        value = null;
        string[] args = Environment.GetCommandLineArgs();
        if (args == null) return false;
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (string.IsNullOrEmpty(a)) continue;
            if (a.StartsWith(QualityPrefix, StringComparison.OrdinalIgnoreCase))
            {
                value = a.Substring(QualityPrefix.Length).Trim();
                return true;
            }
        }
        return false;
    }

    public static bool HasArg(string flag)
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args == null) return false;
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static float ReadTestFpsCap()
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args == null) return 0f;
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (string.IsNullOrEmpty(a)) continue;
            if (a.StartsWith(TestFpsPrefix, StringComparison.OrdinalIgnoreCase))
            {
                if (float.TryParse(a.Substring(TestFpsPrefix.Length), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && v > 0f)
                    return v;
            }
        }
        return 0f;
    }

    private void InitFromArgs(string requested)
    {
        LoadCatalog();
        SsrCapable = EvaluateSsrCapability(out string why);
        SsrReason = why;
        _testFpsCap = ReadTestFpsCap();

        if (!string.IsNullOrEmpty(requested) && !string.Equals(requested, "auto", StringComparison.OrdinalIgnoreCase))
        {
            QualityTier t;
            if (TryParseTier(requested, out t))
            {
                CurrentMode = Mode.Pinned;
                ApplyTier(t, true);
                return;
            }
            Debug.LogWarning(Marker + " 未知 -quality=" + requested + "，按 auto 处理（可选 cinema / balanced / smooth）");
        }

        CurrentMode = Mode.Auto;
        // 基准期：PC/编辑器先按电影档渲染（保持既有默认观感与桌面 probe 口径），3 秒后按实测帧率选档；
        // 移动端（GLES3 冷编译昂贵）基准期从均衡档起步，避免先编译电影档 2 级联/软阴影变体再降档二次冷编译导致首屏长时间卡死。
        QualityTier benchStart = Application.isMobilePlatform ? QualityTier.Balanced : QualityTier.Cinema;
        ApplyTier(benchStart, true);
        BeginBenchmark(_benchmarkSeconds, 0f);
    }

    // ---------------- 生命周期 ----------------

    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (_overrideProfile != null) Destroy(_overrideProfile);
    }

    private void OnEnable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (CurrentDef != null && Applied)
        {
            // 新场景加载后重新套用一次后处理覆盖卷与 SSR 状态（Volume/湿路实例可能已重建）。
            ApplyPostOverride(CurrentTier);
            ApplySsr(CurrentTier);
        }
    }

    private void Update()
    {
        if (!_firstFrameLogged)
        {
            _firstFrameLogged = true;
            FirstFrameRealtimeSeconds = Time.realtimeSinceStartup;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                Marker + " first-frame realtime={0:F2}s tier={1} mode={2}",
                FirstFrameRealtimeSeconds, CurrentDef != null ? CurrentDef.id : "?", CurrentMode == Mode.Auto ? "auto" : "pinned"));
        }

        if (!Applied) return;
        float now = Time.unscaledTime;

        if (_phaseBench)
        {
            // P8.1 / W-PERF-05：首帧加载卡顿（>0.5 s 的离群帧）不计入自动画质基准，重置 3 s 采样窗口。
            float dt = Time.unscaledDeltaTime;
            if (dt > 0.5f)
            {
                _benchStart = now;
                _benchFrames = 0;
                if (!_benchHitchLogged)
                {
                    _benchHitchLogged = true;
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        Marker + " auto-benchmark hitch frameMs={0:F0} skipped", dt * 1000f));
                }
                return;
            }
            _benchFrames++;
            float elapsed = now - _benchStart;
            if (elapsed >= _benchmarkSeconds && elapsed > 0f)
            {
                LastBenchmarkFps = _benchFrames / elapsed;
                _phaseBench = false;
                BenchmarkDone = true;
                QualityTier picked = SelectTierForFps(LastBenchmarkFps);
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    Marker + " auto-benchmark fps={0:F1} seconds={1:F2} frames={2} picked={3}",
                    LastBenchmarkFps, elapsed, _benchFrames, picked.ToString().ToLowerInvariant()));
                ApplyTier(picked, true);
                StartMonitorWindow();
            }
            return;
        }

        // 自动档：低帧持续监测与自动降档；固定档只记一次警告，不改档。
        _frames++;
        float win = now - _windowStart;
        if (win < _sustainSeconds) return;
        float fps = _frames / win;
        _frames = 0;
        _windowStart = now;

        if (CurrentMode != Mode.Auto || CurrentDef == null) return;
        float threshold = CurrentDef.targetFps * _belowRatio;
        if (fps >= threshold || CurrentTier == QualityTier.Smooth) return;
        if (now - _lastDowngradeAt < _minIntervalSeconds) return;

        string fromId = CurrentDef.id;
        QualityTier next = (QualityTier)Mathf.Max((int)QualityTier.Smooth, (int)CurrentTier - 1);
        if (next == CurrentTier) return;
        _lastDowngradeAt = now;
        DowngradeCount++;
        ApplyTier(next, false);
        string msg = string.Format(CultureInfo.InvariantCulture,
            "画质已自动降档：{0} → {1}（实测 {2:F1} fps 低于 {3} 目标 {4:F0} fps 的 {5:F0}%）",
            fromId, CurrentDef.id, fps, fromId, threshold / _belowRatio, _belowRatio * 100f);
        LastNotice = msg;
        NoticeUntil = now + 8f;
        Debug.Log(Marker + " auto-downgrade " + msg);
        StartMonitorWindow();
    }

    // ---------------- 配置加载 ----------------

    private void LoadCatalog()
    {
        _defs.Clear();
        TextAsset txt = Resources.Load<TextAsset>(ConfigResourcePath);
        if (txt == null)
        {
            Debug.LogError(Marker + " 找不到 Resources/" + ConfigResourcePath + ".json，使用内置三档");
            AddFallbackDefs();
            return;
        }
        try
        {
            JsonValue root = Json.Parse(txt.text);
            if (root["benchmarkSeconds"] != null) _benchmarkSeconds = (float)root["benchmarkSeconds"].NumberValue;
            JsonValue ad = root["autoDowngrade"];
            if (ad != null)
            {
                if (ad["belowTargetRatio"] != null) _belowRatio = (float)ad["belowTargetRatio"].NumberValue;
                if (ad["sustainSeconds"] != null) _sustainSeconds = (float)ad["sustainSeconds"].NumberValue;
                if (ad["minIntervalSeconds"] != null) _minIntervalSeconds = (float)ad["minIntervalSeconds"].NumberValue;
            }
            JsonValue tiers = root["tiers"];
            if (tiers != null)
            {
                for (int i = 0; i < tiers.Count; i++)
                {
                    JsonValue t = tiers.Items[i];
                    QualityTierDef d = new QualityTierDef();
                    d.id = Str(t, "id", "");
                    d.displayName = Str(t, "displayName", d.id);
                    d.targetFps = (int)Num(t, "targetFps", 30);
                    d.renderScale = (float)Num(t, "renderScale", 1f);
                    d.msaa = (int)Num(t, "msaa", 1);
                    d.pipeline = Str(t, "pipeline", "Quality/URP_Cinema");
                    d.renderer = Str(t, "renderer", "");
                    d.post = Str(t, "post", "");
                    d.bloom = Bool(t, "bloom", true);
                    d.ssao = Bool(t, "ssao", true);
                    d.ssrDiscreteOnly = string.Equals(Str(t, "ssr", ""), "discreteOnly", StringComparison.OrdinalIgnoreCase);
                    d.shadows = Bool(t, "shadows", true);
                    d.shadowDistance = (float)Num(t, "shadowDistance", 50f);
                    d.shadowCascadeCount = (int)Num(t, "shadowCascadeCount", 1);
                    d.shadowMapResolution = (int)Num(t, "shadowMapResolution", 1024);
                    d.softShadows = Bool(t, "softShadows", false);
                    d.hdr = Bool(t, "hdr", true);
                    d.maxAgents = (int)Num(t, "maxAgents", 150);
                    if (!string.IsNullOrEmpty(d.id)) _defs[d.id] = d;
                }
            }
        }
        catch (Exception e)
        {
            Debug.LogError(Marker + " 解析 quality_tiers.json 失败：" + e.Message);
            _defs.Clear();
        }
        if (_defs.Count == 0) AddFallbackDefs();
        Debug.Log(Marker + " catalog loaded tiers=" + _defs.Count + " benchmarkSeconds=" + _benchmarkSeconds.ToString("F1", CultureInfo.InvariantCulture)
            + " downgrade=" + _sustainSeconds.ToString("F1", CultureInfo.InvariantCulture) + "s/" + (_belowRatio * 100f).ToString("F0", CultureInfo.InvariantCulture) + "%");
    }

    private static string Str(JsonValue o, string k, string def)
    {
        JsonValue v = o[k];
        return v != null && v.Kind == JsonKind.String ? v.StringValue : def;
    }

    private static double Num(JsonValue o, string k, double def)
    {
        JsonValue v = o[k];
        return v != null && v.Kind == JsonKind.Number ? v.NumberValue : def;
    }

    private static bool Bool(JsonValue o, string k, bool def)
    {
        JsonValue v = o[k];
        return v != null && v.Kind == JsonKind.Bool ? v.BoolValue : def;
    }

    private void AddFallbackDefs()
    {
        _defs["cinema"] = new QualityTierDef { id = "cinema", displayName = "电影", targetFps = 60, renderScale = 1.0f, msaa = 2, pipeline = "Quality/URP_Cinema", renderer = "UniversalRenderer_Cinema", post = "full", bloom = true, ssao = true, ssrDiscreteOnly = true, shadows = true, shadowDistance = 50f, shadowCascadeCount = 2, shadowMapResolution = 2048, softShadows = true, hdr = true, maxAgents = 250 };
        _defs["balanced"] = new QualityTierDef { id = "balanced", displayName = "均衡", targetFps = 45, renderScale = 0.85f, msaa = 1, pipeline = "Quality/URP_Balanced", renderer = "UniversalRenderer_Balanced", post = "bloom+fog+grading", bloom = true, ssao = false, ssrDiscreteOnly = false, shadows = true, shadowDistance = 35f, shadowCascadeCount = 1, shadowMapResolution = 1024, softShadows = false, hdr = true, maxAgents = 150 };
        _defs["smooth"] = new QualityTierDef { id = "smooth", displayName = "流畅", targetFps = 30, renderScale = 0.7f, msaa = 1, pipeline = "Quality/URP_Smooth", renderer = "UniversalRenderer", post = "fog+grading", bloom = false, ssao = false, ssrDiscreteOnly = false, shadows = false, shadowDistance = 0f, shadowCascadeCount = 1, shadowMapResolution = 512, softShadows = false, hdr = false, maxAgents = 90 };
    }

    public static bool TryParseTier(string raw, out QualityTier tier)
    {
        tier = QualityTier.Cinema;
        if (string.IsNullOrEmpty(raw)) return false;
        switch (raw.Trim().ToLowerInvariant())
        {
            case "cinema": case "movie": case "high": tier = QualityTier.Cinema; return true;
            case "balanced": case "balance": case "mid": case "medium": tier = QualityTier.Balanced; return true;
            case "smooth": case "low": case "performance": tier = QualityTier.Smooth; return true;
            default: return false;
        }
    }

    public QualityTierDef DefFor(QualityTier tier)
    {
        string id = TierId(tier);
        QualityTierDef d;
        return _defs.TryGetValue(id, out d) ? d : null;
    }

    public static string TierId(QualityTier tier)
    {
        switch (tier)
        {
            case QualityTier.Cinema: return "cinema";
            case QualityTier.Balanced: return "balanced";
            default: return "smooth";
        }
    }

    /// <summary>按 3 秒基准帧率选档：≥60 电影，≥45 均衡，否则流畅（阈值取各档目标帧率）。</summary>
    public static QualityTier SelectTierForFps(float fps)
    {
        if (fps >= 60f) return QualityTier.Cinema;
        if (fps >= 45f) return QualityTier.Balanced;
        return QualityTier.Smooth;
    }

    // ---------------- SSR 能力 ----------------

    public static bool EvaluateSsrCapability(out string reason)
    {
        if (SsrCapabilityOverrideForTest.HasValue)
        {
            reason = "test-override(" + (SsrCapabilityOverrideForTest.Value ? "on" : "off") + ")";
            return SsrCapabilityOverrideForTest.Value;
        }
        int vramMb = SystemInfo.graphicsMemorySize;
        string gpu = SystemInfo.graphicsDeviceName ?? string.Empty;
        string lower = gpu.ToLowerInvariant();
        bool integrated = lower.Contains("uhd") || lower.Contains("iris") || lower.Contains("hd graphics")
            || lower.Contains("vega") || lower.Contains("radeon(tm) graphics") || lower.Contains("radeon graphics")
            || lower.Contains("intel") || lower.Contains("apple") || lower.Contains("adreno") || lower.Contains("mali")
            || lower.Contains("llvmpipe") || lower.Contains("swiftshader");
        bool enough = vramMb >= 2048;
        bool ok = enough && !integrated && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
        reason = string.Format(CultureInfo.InvariantCulture, "{0}(gpu={1},vramMB={2},integrated={3})",
            ok ? "discrete" : "unsupported", gpu, vramMb, integrated);
        return ok;
    }

    // ---------------- 档位套用 ----------------

    public static event System.Action<QualityTier> OnTierChanged;


    private static void TrySetCinemaSsaoAfterOpaque()
    {
        try
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var features = Resources.FindObjectsOfTypeAll<ScriptableRendererFeature>();
            foreach (var feat in features)
            {
                if (feat == null || feat.GetType().Name != "ScreenSpaceAmbientOcclusion") continue;
                var fSet = feat.GetType().GetField("m_Settings", flags);
                object setObj = fSet != null ? fSet.GetValue(feat) : null;
                if (setObj == null) continue;
                var fAfter = setObj.GetType().GetField("AfterOpaque", flags);
                if (fAfter == null) continue;
                if (!(bool)fAfter.GetValue(setObj))
                {
                    fAfter.SetValue(setObj, true);
                    Debug.Log("[Quality] cinema SSAO kept enabled with AfterOpaque=true (skip DepthNormals/DepthOnly prepass DC spike)");
                }
            }
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("[Quality] TrySetCinemaSsaoAfterOpaque skipped: " + ex.GetType().Name + " " + ex.Message);
        }
    }

    public void ApplyTier(QualityTier tier, bool report)
    {
        LoadCatalogIfNeeded();
        QualityTierDef def = DefFor(tier);
        if (def == null)
        {
            Debug.LogError(Marker + " 缺少档位定义：" + tier);
            return;
        }

        CurrentTier = tier;
        CurrentDef = def;
        SsrCapable = EvaluateSsrCapability(out string why);
        SsrReason = why;

        UniversalRenderPipelineAsset pipe = Resources.Load<UniversalRenderPipelineAsset>(def.pipeline);
        if (pipe == null)
        {
            Debug.LogError(Marker + " 找不到管线资产 Resources/" + def.pipeline);
        }
        else
        {
            QualitySettings.renderPipeline = pipe;
            // r9HD_Final8 DC 收口：电影档保留 2 级联 / 2048 阴影贴图 / 软阴影 / SSAO 开启（quality_tiers.json 与 URP_Cinema.asset 磁盘资产均不改），
            // 实时阴影距离运行时收敛至 26m；并将 SSAO 设置为 AfterOpaque（不透明后叠加），使其复用 opaque pass 深度缓冲，
            // 避免 PrePasses 阶段全场景 DepthNormals/DepthOnly 几何预通道双绘制（实测减少 ~160 draw calls / ~42 万预通道三角形，SSAO 效果本身保留）。
            pipe.shadowDistance = tier == QualityTier.Cinema ? 26f : def.shadowDistance;
            if (tier == QualityTier.Cinema) TrySetCinemaSsaoAfterOpaque();
        }

        QualitySettings.vSyncCount = 0;
        int target = _testFpsCap > 0f ? Mathf.Min(def.targetFps, Mathf.RoundToInt(_testFpsCap)) : def.targetFps;
        if (_testFpsCap > 0f && CurrentMode == Mode.Auto && _phaseBench)
            target = Mathf.RoundToInt(_testFpsCap);
        Application.targetFrameRate = target;

        QualitySettings.shadows = def.shadows ? UnityEngine.ShadowQuality.All : UnityEngine.ShadowQuality.Disable;
        QualitySettings.shadowDistance = tier == QualityTier.Cinema ? 26f : def.shadowDistance;
        QualitySettings.lodBias = tier == QualityTier.Smooth ? 1f : (tier == QualityTier.Cinema ? 1.25f : 1.5f); // r9e：电影档 LOD 阈值与均衡对齐（1.5），消除远景 LOD 冗余几何尖峰
        QualitySettings.anisotropicFiltering = tier == QualityTier.Cinema ? AnisotropicFiltering.ForceEnable : (tier == QualityTier.Balanced ? AnisotropicFiltering.Enable : AnisotropicFiltering.Disable);
        QualitySettings.antiAliasing = 0; // URP 资产 m_MSAA 才是真正生效的 MSAA

        ApplyPostOverride(tier);
        ApplySsr(tier);

        Applied = true;
        LastStatus = string.Format(CultureInfo.InvariantCulture,
            "tier={0} display={1} mode={2} target={3} renderScale={4:F2} msaa={5} shadows={6} post={7} ssr={8}({9}) pipeline={10}",
            def.id, def.displayName, CurrentMode == Mode.Auto ? "auto" : "pinned", def.targetFps, def.renderScale, def.msaa,
            def.shadows ? "on" : "off", def.post, SsrEnabled ? "on" : "off", SsrReason,
            QualitySettings.renderPipeline != null ? QualitySettings.renderPipeline.name : "null");
        if (report) Debug.Log(Marker + " apply " + LastStatus);
        if (OnTierChanged != null) OnTierChanged(tier);
    }

    private void ApplyPostOverride(QualityTier tier)
    {
        EnsurePostOverrideObjects();
        bool smooth = tier == QualityTier.Smooth;
        if (_overrideGo != null) _overrideGo.SetActive(smooth);
        if (_overrideVolume != null)
        {
            _overrideVolume.priority = 100f;
            _overrideVolume.weight = smooth ? 1f : 0f;
        }
        if (_ovColorAdjust != null) _ovColorAdjust.postExposure.Override(-0.10f);
        UpdateBlobShadows(smooth);
    }

    /// <summary>P7.1 设计收口：流畅档关闭实时阴影后用贴花假阴影给角色/车辆接地，不增加阴影视图。</summary>
    private void UpdateBlobShadows(bool smooth)
    {
        if (_blobRig == null)
        {
            GameObject go = new GameObject(QualityBlobShadowRig.NodeName);
            go.transform.SetParent(transform, false);
            _blobRig = go.AddComponent<QualityBlobShadowRig>();
        }
        if (_blobRig != null) _blobRig.SetVisible(smooth);
    }

    private void EnsurePostOverrideObjects()
    {
        if (_overrideGo != null) return;
        _overrideGo = new GameObject(PostOverrideName);
        _overrideGo.transform.SetParent(transform, false);
        _overrideVolume = _overrideGo.AddComponent<Volume>();
        _overrideVolume.isGlobal = true;
        _overrideVolume.priority = 100f;
        _overrideVolume.weight = 1f;
        _overrideProfile = ScriptableObject.CreateInstance<VolumeProfile>();
        _overrideProfile.name = "M0_QualityPostOverrideProfile";
        _overrideVolume.sharedProfile = _overrideProfile;

        _ovBloom = _overrideProfile.Add<Bloom>(true);
        _ovBloom.intensity.Override(0f);
        _ovBloom.threshold.Override(1f);
        _ovBloom.scatter.Override(0.5f);
        _ovBloom.active = true;

        _ovVignette = _overrideProfile.Add<Vignette>(true);
        _ovVignette.intensity.Override(0f);
        _ovVignette.active = true;

        _ovFilmGrain = _overrideProfile.Add<FilmGrain>(true);
        _ovFilmGrain.intensity.Override(0f);
        _ovFilmGrain.active = true;

        _ovChromatic = _overrideProfile.Add<ChromaticAberration>(true);
        _ovChromatic.intensity.Override(0f);
        _ovChromatic.active = true;

        _ovMotionBlur = _overrideProfile.Add<MotionBlur>(true);
        _ovMotionBlur.intensity.Override(0f);
        _ovMotionBlur.active = true;

        _ovDof = _overrideProfile.Add<DepthOfField>(true);
        _ovDof.mode.Override(DepthOfFieldMode.Off);
        _ovDof.active = true;

        // P7.1 设计收口：关闭 Bloom/SSAO/暗角后补偿流畅档曝光与对比，避免画面发灰过亮（D-P7-01 / W-ART-11）。
        _ovColorAdjust = _overrideProfile.Add<ColorAdjustments>(true);
        _ovColorAdjust.postExposure.Override(-0.10f);
        _ovColorAdjust.contrast.Override(10f);
        _ovColorAdjust.saturation.Override(-2f);
        _ovColorAdjust.colorFilter.Override(new Color(1f, 0.985f, 0.965f, 1f));
        _ovColorAdjust.active = true;
    }

    private void ApplySsr(QualityTier tier)
    {
        QualityTierDef def = CurrentDef;
        bool explicitWet = HasArg(WetRoadLook.OnFlag) && !HasArg(WetRoadLook.OffFlag);
        bool allow = def != null && def.ssrDiscreteOnly && (SsrCapable || explicitWet);
        if (allow)
        {
            float wetness = WetRoadLook.Instance != null ? WetRoadLook.Instance.Wetness : 0.62f;
            WetRoadLook.Ensure(wetness);
            WetRoadLook.SetEnabled(true);
            SsrEnabled = true;
            if (explicitWet && !SsrCapable)
                Debug.LogWarning(Marker + " SSR 由显式 -wet-road 调试开关强制开启（当前硬件 " + SsrReason + "；正常启动不会在核显开启）");
        }
        else
        {
            if (WetRoadLook.Instance != null) WetRoadLook.SetEnabled(false);
            SsrEnabled = false;
        }
    }

    // ---------------- 自动基准 / 自动降档测试接口 ----------------

    /// <summary>开始自动选档基准（正常由 InitFromArgs 以 3 秒调用；探针用 BeginAutoBenchmarkTest）。</summary>
    public void BeginBenchmark(float seconds, float fpsCapForTest)
    {
        _benchmarkSeconds = seconds > 0f ? seconds : 3f;
        _testFpsCap = fpsCapForTest > 0f ? fpsCapForTest : 0f;
        _phaseBench = true;
        BenchmarkDone = false;
        LastBenchmarkFps = 0f;
        _benchStart = Time.unscaledTime;
        _benchFrames = 0;
        _benchHitchLogged = false;
        if (_testFpsCap > 0f)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = Mathf.RoundToInt(_testFpsCap);
        }
        StartMonitorWindow();
    }

    /// <summary>探针：进入自动模式并立即应用指定起始档，随后按真实 sustainSeconds 监测降档。</summary>
    public void BeginAutoModeForTest(QualityTier startTier, float sustainOverrideSeconds, float fpsCapForTest)
    {
        LoadCatalogIfNeeded();
        CurrentMode = Mode.Auto;
        _phaseBench = false;
        BenchmarkDone = false;
        if (sustainOverrideSeconds > 0f) _sustainSeconds = sustainOverrideSeconds;
        _testFpsCap = fpsCapForTest > 0f ? fpsCapForTest : 0f;
        _minIntervalSeconds = 0f;
        DowngradeCount = 0;
        LastNotice = string.Empty;
        NoticeUntil = 0f;
        _lastDowngradeAt = -999f;
        ApplyTier(startTier, true);
        if (_testFpsCap > 0f)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = Mathf.RoundToInt(_testFpsCap);
        }
        StartMonitorWindow();
    }

    /// <summary>探针：不跑基准，直接以 cap 帧率启动一次真实 3 秒自动选档。</summary>
    public void BeginAutoBenchmarkForTest(float seconds, float fpsCapForTest)
    {
        LoadCatalogIfNeeded();
        CurrentMode = Mode.Auto;
        ApplyTier(QualityTier.Cinema, true);
        BeginBenchmark(seconds, fpsCapForTest);
        if (fpsCapForTest > 0f)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = Mathf.RoundToInt(fpsCapForTest);
        }
    }

    public void RestorePinnedAfterTest(QualityTier tier)
    {
        _testFpsCap = 0f;
        _phaseBench = false;
        _minIntervalSeconds = 15f;
        _sustainSeconds = 8f;
        CurrentMode = Mode.Pinned;
        ApplyTier(tier, true);
    }

    /// <summary>P10 设置页：切回自动选档并重新跑 3 秒基准。</summary>
    public void SetAutoMode()
    {
        _testFpsCap = 0f;
        CurrentMode = Mode.Auto;
        _minIntervalSeconds = 15f;
        _sustainSeconds = 8f;
        ApplyTier(QualityTier.Cinema, true);
        BeginBenchmark(_benchmarkSeconds, 0f);
        LastNotice = "画质：自动";
        NoticeUntil = Time.unscaledTime + 2.5f;
        Debug.Log(Marker + " user-auto tier=cinema benchmark=" + _benchmarkSeconds.ToString("F1", CultureInfo.InvariantCulture));
    }

    /// <summary>P10 设置页：显式固定某一档（不依赖命令行参数）。</summary>
    public void SetPinnedTier(QualityTier tier)
    {
        _testFpsCap = 0f;
        _phaseBench = false;
        CurrentMode = Mode.Pinned;
        ApplyTier(tier, true);
        LastNotice = "画质：" + (CurrentDef != null ? CurrentDef.displayName : TierId(tier));
        NoticeUntil = Time.unscaledTime + 2.5f;
        Debug.Log(Marker + " user-pinned tier=" + TierId(tier));
    }

    private void LoadCatalogIfNeeded()
    {
        if (_defs.Count == 0) LoadCatalog();
    }

    private void StartMonitorWindow()
    {
        _frames = 0;
        _windowStart = Time.unscaledTime;
    }

    // ---------------- HUD 文案 ----------------

    public string HudLine()
    {
        if (!Applied || CurrentDef == null) return "画质  -";
        string mode = CurrentMode == Mode.Auto ? "自动" : "固定";
        return string.Format(CultureInfo.InvariantCulture, "画质  {0} ({1} · 目标 {2} fps{3})",
            CurrentDef.displayName, mode, CurrentDef.targetFps, SsrEnabled ? " · SSR" : "");
    }

    public bool NoticeActive { get { return !string.IsNullOrEmpty(LastNotice) && Time.unscaledTime < NoticeUntil; } }
}

/// <summary>
/// 流畅档贴花假阴影：用一张径向渐隐透明 quad 给主角/行人/AI 车接地。
/// 仅在流畅档可见；不参与实时阴影贴图，开销为每目标 2 三角面。
/// </summary>
public sealed class QualityBlobShadowRig : MonoBehaviour
{
    public const string NodeName = "M0_QualityBlobShadows";

    private sealed class Entry
    {
        public Transform target;
        public float width;
        public float length;
    }

    private readonly List<Entry> _entries = new List<Entry>();
    private Material _mat;
    private Mesh _mesh;
    private MeshFilter _mf;
    private MeshRenderer _mr;
    private float _nextScan;
    private bool _visible;
    private bool _logged;
    private Vector3[] _verts;
    private Vector2[] _uvs;
    private int[] _tris;
    private int _capacity;

    public int ShadowCount { get { return _entries.Count; } }

    public void SetVisible(bool visible)
    {
        _visible = visible;
        if (gameObject.activeSelf != visible) gameObject.SetActive(visible);
        if (visible) EnsureAsset();
    }

    private void EnsureAsset()
    {
        if (_mat != null) return;
        Shader sh = Shader.Find("SZDQ/BlobShadow");
        if (sh == null)
        {
            Debug.LogWarning("[Quality] 找不到 SZDQ/BlobShadow shader，流畅档假阴影跳过");
            return;
        }
        _mat = new Material(sh);
        _mat.name = "M0_QualityBlobShadowMat";
        _mat.SetColor("_Color", new Color(0f, 0f, 0f, 0.52f));
        _mat.renderQueue = 3040;

        // 2026-12-21（W-PERF-04）：25 个独立 quad = 25 个 draw call；改为单网格合并，1 个 draw call。
        _mesh = new Mesh();
        _mesh.name = "M0_BlobShadowMergedMesh";
        _mesh.MarkDynamic();

        GameObject go = new GameObject("BlobShadowsMerged");
        go.transform.SetParent(transform, false);
        _mf = go.AddComponent<MeshFilter>();
        _mf.sharedMesh = _mesh;
        _mr = go.AddComponent<MeshRenderer>();
        _mr.sharedMaterial = _mat;
        _mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _mr.receiveShadows = false;
        _mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        _mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
    }

    private void LateUpdate()
    {
        if (!_visible) return;
        EnsureAsset();
        if (_mat == null || _mesh == null) return;
        if (Time.unscaledTime >= _nextScan || _entries.Count == 0)
        {
            _nextScan = Time.unscaledTime + 1.5f;
            Rebind();
        }
        int n = _entries.Count;
        if (n == 0) { if (_mesh.vertexCount > 0) _mesh.Clear(); return; }
        EnsureCapacity(n);
        float y = 0.035f;
        int w = 0;
        for (int i = 0; i < n; i++)
        {
            Entry e = _entries[i];
            if (e.target == null || !e.target.gameObject.activeInHierarchy) continue;
            Vector3 p = e.target.position;
            float yaw = e.target.eulerAngles.y * Mathf.Deg2Rad;
            float c = Mathf.Cos(yaw), s = Mathf.Sin(yaw);
            float hx = e.width * 0.5f, hz = e.length * 0.5f;
            // 四角局部 (-hx,-hz) (hx,-hz) (-hx,hz) (hx,hz)，绕 Y 旋转 yaw 后平移到目标位置
            _verts[w + 0] = new Vector3(p.x + (-hx * c + -hz * s), y, p.z + (hx * s + -hz * c));
            _verts[w + 1] = new Vector3(p.x + (hx * c + -hz * s), y, p.z + (-hx * s + -hz * c));
            _verts[w + 2] = new Vector3(p.x + (-hx * c + hz * s), y, p.z + (hx * s + hz * c));
            _verts[w + 3] = new Vector3(p.x + (hx * c + hz * s), y, p.z + (-hx * s + hz * c));
            _uvs[w + 0] = new Vector2(0f, 0f);
            _uvs[w + 1] = new Vector2(1f, 0f);
            _uvs[w + 2] = new Vector2(0f, 1f);
            _uvs[w + 3] = new Vector2(1f, 1f);
            _tris[w / 4 * 6 + 0] = w + 0;
            _tris[w / 4 * 6 + 1] = w + 2;
            _tris[w / 4 * 6 + 2] = w + 1;
            _tris[w / 4 * 6 + 3] = w + 2;
            _tris[w / 4 * 6 + 4] = w + 3;
            _tris[w / 4 * 6 + 5] = w + 1;
            w += 4;
        }
        int quads = w / 4;
        _mesh.Clear();
        if (quads > 0)
        {
            _mesh.SetVertices(_verts, 0, w);
            _mesh.SetUVs(0, _uvs, 0, w);
            _mesh.SetTriangles(_tris, 0, quads * 6, 0, false);
            _mesh.RecalculateBounds();
        }
        if (!_logged && quads > 0)
        {
            _logged = true;
            Debug.Log("[Quality] " + NodeName + " active targets=" + quads + " mergedDrawCalls=1");
        }
    }

    private void EnsureCapacity(int n)
    {
        if (_capacity >= n) return;
        _capacity = Mathf.Max(n, 8);
        _verts = new Vector3[_capacity * 4];
        _uvs = new Vector2[_capacity * 4];
        _tris = new int[_capacity * 6];
    }

    private void Rebind()
    {
        _entries.Clear();
        RiderController rider = FindObjectOfType<RiderController>();
        if (rider != null) AddTarget(rider.transform, 0.85f, 2.05f);
        AICruiser[] cars = FindObjectsOfType<AICruiser>();
        for (int i = 0; i < cars.Length; i++)
        {
            if (cars[i] != null && cars[i].gameObject.activeInHierarchy) AddTarget(cars[i].transform, 1.9f, 4.25f);
        }
        GameObject pedRoot = GameObject.Find("M0_Pedestrians_Root");
        if (pedRoot != null)
        {
            Transform t = pedRoot.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                Transform c = t.GetChild(i);
                if (c != null && c.name.StartsWith("Ped_")) AddTarget(c, 0.62f, 0.62f);
            }
        }
    }

    private void AddTarget(Transform target, float width, float length)
    {
        if (target == null) return;
        for (int i = 0; i < _entries.Count; i++)
            if (_entries[i].target == target) return;
        _entries.Add(new Entry { target = target, width = width, length = length });
    }

    private void OnDestroy()
    {
        if (_mesh != null) Destroy(_mesh);
        if (_mat != null) Destroy(_mat);
    }
}
