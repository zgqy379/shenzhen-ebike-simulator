// M0 玻璃耗时「解限帧」复测 v2（2026-12-16，M0-CLOSE-01 任务 A）。
// v1 发现：60fps 锁来自 Application.targetFrameRate=60（vSync 本来就是 0）；解限到 -1 后
// 帧时间落到 2–4ms。但 90 帧长段之间 AI 车流/渲染态漂移（0.4–1.6ms）压过了开/关差值。
// v2 改成紧密配对：12 对 (off-5帧稳定+20帧测量 / on4-5帧稳定+20帧测量) 交替，
// 每对间隔约 50 帧，场景变化极小；用配对差的 t 统计量判「是否可分辨」，不把噪声当结论。
// 入口（批处理）：
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod GlassPerfProbeUnlocked.RunUnlocked -logFile <log>
// 入口（GUI，非批处理；不能 EditorApplication.Exit，落 done 哨兵后由外部收尾）：
//   Tuanjie.exe -projectPath <game> -executeMethod GlassPerfProbeUnlocked.RunUnlocked -logFile <log>
// 产物：验收/M0/玻璃实测-20261216/glass-perf-unlocked.json（不覆盖 glass-perf-probe.json）
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.Config;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class GlassPerfProbeUnlocked
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string RendererPath = "Assets/Settings/UniversalRenderer.asset";
    private const string Marker = "[GlassUnlock]";
    private const double TimeoutSeconds = 420.0;
    private const int WarmupFrames = 30;
    private const int PairSettleFrames = 5;
    private const int PairMeasureFrames = 20;
    private const int RefMeasureFrames = 45;
    private const int PairedBlocks = 40;
    private const int RtWidth = 2560;
    private const int RtHeight = 1440;

    private const string KeyActive = "GlassUnlock.Active";
    private const string KeyStage = "GlassUnlock.Stage";
    private const string KeyStartTicks = "GlassUnlock.StartTicks";
    private const string KeyOk = "GlassUnlock.Ok";

    private struct Segment
    {
        public string label;
        public int ds;
        public bool on;
        public int pair;      // >0 表示参与配对；0 表示分辨率参考段
        public int settle;
        public int measure;
    }

    private static readonly Segment[] Segments = BuildSegments();

    private static Segment[] BuildSegments()
    {
        List<Segment> list = new List<Segment>();
        for (int i = 1; i <= PairedBlocks; i++)
        {
            list.Add(new Segment { label = "off-" + i, ds = 4, on = false, pair = i, settle = PairSettleFrames, measure = PairMeasureFrames });
            list.Add(new Segment { label = "on4-" + i, ds = 4, on = true, pair = i, settle = PairSettleFrames, measure = PairMeasureFrames });
        }
        list.Add(new Segment { label = "on2-ref", ds = 2, on = true, pair = 0, settle = PairSettleFrames, measure = RefMeasureFrames });
        list.Add(new Segment { label = "on8-ref", ds = 8, on = true, pair = 0, settle = PairSettleFrames, measure = RefMeasureFrames });
        return list.ToArray();
    }

    private static int _frame;
    private static int _segIndex;
    private static int _segPhase; // 0=settle, 1=measure
    private static int _segFrames;
    private static int _lastFrameCount = -1;
    private static float _lastFrameTime;
    private static RenderTexture _rt;
    private static readonly List<float> FrameMs = new List<float>(128);
    private static readonly List<JsonValue> SegmentResults = new List<JsonValue>();
    private static string _screenInfo = "";
    private static string _graphicsInfo = "";

    private static string OutDir
    {
        get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "M0", "玻璃实测-20261216")); }
    }

    static GlassPerfProbeUnlocked()
    {
        EditorApplication.update -= OnUpdate;
        EditorApplication.update += OnUpdate;
        Debug.Log(Marker + " InitializeOnLoad: update callback registered");
    }

    public static void RunUnlocked()
    {
        Debug.Log(Marker + " RunUnlocked v2 begin; batchMode=" + Application.isBatchMode
                  + "; graphics=" + SystemInfo.graphicsDeviceType + "; unity=" + Application.unityVersion);
        SessionState.SetBool(KeyActive, true);
        SessionState.SetBool(KeyOk, false);
        SessionState.SetString(KeyStage, "open-scene");
        SessionState.SetString(KeyStartTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));

        try { Directory.CreateDirectory(OutDir); }
        catch (Exception e) { Debug.LogWarning(Marker + " mkdir skipped: " + e.Message); }

        if (!AddFeature())
        {
            Debug.LogError(Marker + " AddFeature failed");
            Finish(false, "add-feature-failed");
            return;
        }

        try
        {
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log(Marker + " scene opened: " + scene.name);
        }
        catch (Exception e)
        {
            Debug.LogError(Marker + " scene open FAILED: " + e.Message);
            RemoveFeature();
            Finish(false, "scene-open-failed: " + e.Message);
            return;
        }

        SessionState.SetString(KeyStage, "request-play");
        EditorApplication.isPlaying = true;
        Debug.Log(Marker + " EditorApplication.isPlaying = true");
    }

    private static void OnUpdate()
    {
        if (!SessionState.GetBool(KeyActive, false)) return;
        string stage = SessionState.GetString(KeyStage, "");
        if (stage == "done") return;

        long ticks;
        double elapsed = 0.0;
        if (long.TryParse(SessionState.GetString(KeyStartTicks, ""), NumberStyles.Integer,
                          CultureInfo.InvariantCulture, out ticks) && ticks > 0)
            elapsed = (DateTime.UtcNow.Ticks - ticks) / (double)TimeSpan.TicksPerSecond;
        if (elapsed > TimeoutSeconds)
        {
            Debug.LogError(Marker + " TIMEOUT stage=" + stage);
            Finish(false, "timeout at stage " + stage);
            return;
        }

        if (stage == "open-scene" || stage == "request-play" || stage == "waiting-play")
        {
            if (Application.isPlaying)
            {
                Debug.Log(Marker + " PLAY ENTERED frame=" + Time.frameCount + "; scene=" + SceneManager.GetActiveScene().name);
                SessionState.SetString(KeyStage, "preparing");
                _frame = 0;
            }
            return;
        }

        if (stage == "stopping-play")
        {
            if (Application.isPlaying)
            {
                long stopTicks;
                double waited = 0.0;
                if (long.TryParse(SessionState.GetString("GlassUnlock.StopTicks", ""), NumberStyles.Integer,
                                  CultureInfo.InvariantCulture, out stopTicks) && stopTicks > 0)
                    waited = (DateTime.UtcNow.Ticks - stopTicks) / (double)TimeSpan.TicksPerSecond;
                if (waited < 6.0) return;
            }
            RemoveFeature();
            Finish(SessionState.GetBool(KeyOk, false), null);
            return;
        }

        if (!Application.isPlaying) return;

        if (stage == "preparing")
        {
            _frame++;
            if (_frame < WarmupFrames) return;

            _vSyncBefore = QualitySettings.vSyncCount;
            _targetFpsBefore = Application.targetFrameRate;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Debug.Log(Marker + " UNLOCK: vSync " + _vSyncBefore + "->0; targetFrameRate " + _targetFpsBefore + "->-1");

            Camera cam = Camera.main;
            if (cam != null)
            {
                _rt = new RenderTexture(RtWidth, RtHeight, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                _rt.name = "GlassUnlockRT";
                _rt.antiAliasing = 1;
                cam.targetTexture = _rt;
            }
            _screenInfo = RtWidth + "x" + RtHeight + " (RT, vSync=0, targetFPS=-1)";
            _graphicsInfo = SystemInfo.graphicsDeviceType + " / " + SystemInfo.graphicsDeviceName;
            SegmentResults.Clear();
            _segIndex = 0;
            StartSegment(0);
            SessionState.SetString(KeyStage, "measuring");
            return;
        }

        if (stage == "measuring")
        {
            if (Time.frameCount == _lastFrameCount) return;
            _lastFrameCount = Time.frameCount;
            float now = Time.realtimeSinceStartup;
            // 修复 v1：每渲染帧都有合法 delta（_lastFrameTime 在 StartSegment 与每帧末尾都更新）。
            float frameMs = (now - _lastFrameTime) * 1000f;
            _lastFrameTime = now;

            Segment seg = Segments[_segIndex];
            _segFrames++;
            if (_segPhase == 0)
            {
                if (_segFrames < seg.settle) return;
                GlassBlurFeature.ResetStats();
                FrameMs.Clear();
                _segFrames = 0;
                _segPhase = 1;
                return;
            }

            FrameMs.Add(frameMs);
            if (FrameMs.Count < seg.measure) return;

            RecordSegment(seg);
            _segIndex++;
            if (_segIndex < Segments.Length)
            {
                StartSegment(_segIndex);
                return;
            }

            bool ok = WriteJson();
            SessionState.SetBool(KeyOk, ok);
            FinishSession();
            SessionState.SetString("GlassUnlock.StopTicks", DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
            SessionState.SetString(KeyStage, "stopping-play");
            EditorApplication.isPlaying = false;
            Debug.Log(Marker + " all segments done; jsonOk=" + ok + "; stop play requested");
        }
    }

    private static int _vSyncBefore = -99;
    private static int _targetFpsBefore = -99;

    private static void FinishSession()
    {
        GlassBlurFeature.RuntimeEnabled = true;
        GlassBlurFeature.RuntimeDownsample = 0;
        Camera cam = Camera.main;
        if (cam != null) cam.targetTexture = null;
        if (_rt != null)
        {
            _rt.Release();
            UnityEngine.Object.DestroyImmediate(_rt);
            _rt = null;
        }
        if (_vSyncBefore != -99)
        {
            QualitySettings.vSyncCount = _vSyncBefore;
            Application.targetFrameRate = _targetFpsBefore;
            Debug.Log(Marker + " RESTORE vSync=" + _vSyncBefore + "; targetFPS=" + _targetFpsBefore);
        }
    }

    private static void StartSegment(int index)
    {
        Segment seg = Segments[index];
        GlassBlurFeature.RuntimeEnabled = seg.on;
        GlassBlurFeature.RuntimeDownsample = seg.ds;
        GlassBlurFeature.ResetStats();
        FrameMs.Clear();
        _segPhase = 0;
        _segFrames = 0;
        _lastFrameCount = Time.frameCount;
        _lastFrameTime = Time.realtimeSinceStartup;
        Debug.Log(Marker + " segment start: " + seg.label + " (on=" + seg.on + ", ds=" + seg.ds + ", pair=" + seg.pair + ")");
    }

    private static void RecordSegment(Segment seg)
    {
        JsonValue raw = JsonValue.NewArray();
        double sum = 0.0, sumSq = 0.0;
        float min = float.MaxValue, max = float.MinValue;
        for (int i = 0; i < FrameMs.Count; i++)
        {
            float v = FrameMs[i];
            raw.Add(JsonValue.Number(v));
            sum += v; sumSq += (double)v * v;
            if (v < min) min = v;
            if (v > max) max = v;
        }
        int n = FrameMs.Count;
        double mean = n > 0 ? sum / n : 0.0;
        double sd = n > 1 ? Math.Sqrt(Math.Max(0.0, sumSq / n - mean * mean)) : 0.0;

        List<float> sorted = new List<float>(FrameMs);
        sorted.Sort();
        Func<float, float> q = p => sorted.Count == 0 ? 0f
            : sorted[Mathf.Clamp(Mathf.CeilToInt(p * sorted.Count) - 1, 0, sorted.Count - 1)];

        int execFrames = GlassBlurFeature.ExecutedFrames;
        double blurAvg = execFrames > 0 ? GlassBlurFeature.TotalMs / execFrames : 0.0;
        int drawCalls = -1;
        try { drawCalls = UnityStats.drawCalls; } catch { drawCalls = -1; }

        JsonValue s = JsonValue.NewObject();
        s.Set("label", JsonValue.String(seg.label));
        s.Set("blurOn", JsonValue.Bool(seg.on));
        s.Set("downsample", JsonValue.Number(seg.ds));
        s.Set("pair", JsonValue.Number(seg.pair));
        s.Set("frames", JsonValue.Number(n));
        s.Set("meanMs", JsonValue.Number(mean));
        s.Set("medianMs", JsonValue.Number(q(0.5f)));
        s.Set("p95Ms", JsonValue.Number(q(0.95f)));
        s.Set("p99Ms", JsonValue.Number(q(0.99f)));
        s.Set("minMs", JsonValue.Number(min == float.MaxValue ? 0 : min));
        s.Set("maxMs", JsonValue.Number(max == float.MinValue ? 0 : max));
        s.Set("stdDevMs", JsonValue.Number(sd));
        s.Set("frameMsRaw", raw);
        s.Set("blurExecutedFrames", JsonValue.Number(execFrames));
        s.Set("blurAvgMs", JsonValue.Number(blurAvg));
        s.Set("blurMaxMs", JsonValue.Number(GlassBlurFeature.MaxMs));
        s.Set("blurWidth", JsonValue.Number(GlassBlurFeature.LastWidth));
        s.Set("blurHeight", JsonValue.Number(GlassBlurFeature.LastHeight));
        s.Set("drawCalls", JsonValue.Number(drawCalls));
        SegmentResults.Add(s);
        Debug.Log(Marker + " segment done: " + seg.label + "; mean=" + mean.ToString("F3", CultureInfo.InvariantCulture)
                  + "ms; median=" + q(0.5f).ToString("F3", CultureInfo.InvariantCulture)
                  + "; p95=" + q(0.95f).ToString("F3", CultureInfo.InvariantCulture)
                  + "; sd=" + sd.ToString("F3", CultureInfo.InvariantCulture)
                  + "; exec=" + execFrames + "; dc=" + drawCalls);
    }

    private static double Num(JsonValue o, string k) { return o != null ? o.NumberOr(k, 0.0) : 0.0; }
    private static bool Bool(JsonValue o, string k)
    {
        JsonValue v = o != null ? o[k] : null;
        return v != null && v.Kind == JsonKind.Bool && v.BoolValue;
    }
    private static JsonValue ByLabel(string label)
    {
        for (int i = 0; i < SegmentResults.Count; i++)
            if (SegmentResults[i].StringOr("label", "") == label) return SegmentResults[i];
        return null;
    }

    private static double Mean(List<double> a)
    {
        if (a.Count == 0) return 0.0;
        double t = 0.0; for (int i = 0; i < a.Count; i++) t += a[i];
        return t / a.Count;
    }
    private static double Sd(List<double> a)
    {
        if (a.Count < 2) return 0.0;
        double m = Mean(a), t = 0.0;
        for (int i = 0; i < a.Count; i++) { double d = a[i] - m; t += d * d; }
        return Math.Sqrt(t / (a.Count - 1));
    }

    private static bool WriteJson()
    {
        JsonValue segments = JsonValue.NewArray();
        for (int i = 0; i < SegmentResults.Count; i++) segments.Add(SegmentResults[i]);

        // 配对差：同一 pair 编号的 on4-X 均值 - off-X 均值。
        List<double> deltas = new List<double>();
        List<double> offMeans = new List<double>(), on4Means = new List<double>();
        List<double> offP95 = new List<double>(), on4P95 = new List<double>();
        JsonValue pairDetail = JsonValue.NewArray();
        double allMedianMax = 0.0;
        for (int p = 1; p <= PairedBlocks; p++)
        {
            JsonValue off = ByLabel("off-" + p);
            JsonValue on = ByLabel("on4-" + p);
            if (off == null || on == null) continue;
            double om = Num(off, "meanMs"), nm = Num(on, "meanMs");
            double d = nm - om;
            deltas.Add(d); offMeans.Add(om); on4Means.Add(nm);
            offP95.Add(Num(off, "p95Ms")); on4P95.Add(Num(on, "p95Ms"));
            JsonValue pd = JsonValue.NewObject();
            pd.Set("pair", JsonValue.Number(p));
            pd.Set("offMeanMs", JsonValue.Number(om));
            pd.Set("on4MeanMs", JsonValue.Number(nm));
            pd.Set("deltaMs", JsonValue.Number(d));
            pairDetail.Add(pd);
            Debug.Log(Marker + " pair " + p + ": off=" + om.ToString("F3", CultureInfo.InvariantCulture)
                      + " on=" + nm.ToString("F3", CultureInfo.InvariantCulture)
                      + " delta=" + d.ToString("F3", CultureInfo.InvariantCulture));
        }
        for (int i = 0; i < SegmentResults.Count; i++)
        {
            double med = Num(SegmentResults[i], "medianMs");
            if (med > allMedianMax) allMedianMax = med;
        }

        double meanDelta = Mean(deltas);
        double sdDelta = Sd(deltas);
        double stderr = deltas.Count > 0 ? sdDelta / Math.Sqrt(deltas.Count) : 0.0;
        double tStat = stderr > 0.0 ? meanDelta / stderr : 0.0;
        // 解限帧证据：中位数远低于 60fps 的 16.1ms。
        bool unlocked = allMedianMax > 0.0 && allMedianMax < 15.5;
        // 可分辨判据：配对 t 统计量绝对值 > 3（≈99.7% 单尾），且样本对数 >= 8。
        bool separated = deltas.Count >= 8 && Math.Abs(tStat) > 3.0;
        bool valid = unlocked && separated && HasBlurExecuted() && SegmentResults.Count == Segments.Length;

        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("GlassPerfProbeUnlocked v2（M0-CLOSE-01 任务 A，解限帧紧密配对 on/off 帧时间对照）"));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("graphics", JsonValue.String(_graphicsInfo));
        root.Set("screen", JsonValue.String(_screenInfo));
        root.Set("method", JsonValue.String(
            "Application.targetFrameRate 由 60 解限为 -1（vSync 本机本就是 0）；Camera.main 挂 2560x1440 RT 放大 GPU 写回成本；" +
            "GlassBlurFeature(BeforeRenderingTransparents) 的 RuntimeEnabled/RuntimeDownsample 切换；" +
            "按 Time.frameCount 变化采样 Time.realtimeSinceStartup 差值作为真实渲染帧间隔；" +
            "40 对 (off-5帧稳定+20帧测量 / on4-5帧稳定+20帧测量) 紧密交替（每对约 50 帧），用配对差抵消 AI 车流/温漂；" +
            "末尾 on2-ref/on8-ref 为分辨率参考段；每段保留 frameMsRaw 原始序列。"));
        root.Set("caveat", JsonValue.String(
            "编辑器 Play（D3D11/AMD 核显）帧时间含编辑器开销，不是真机 GPU 耗时，也不替代中端基准机（需求 13.2）。" +
            "本证据只回答『解限帧后开/关模糊的帧时间是否可分辨』；若 valid=false 表示当前口径下差异未超噪声，" +
            "不得据此声称 GPU 成本为零或达标；是否保留 HUD 实时模糊仍按 UI 规范退回条款由真机数据决定。"));
        root.Set("settingsBefore", JsonValue.String("vSync=" + _vSyncBefore + "; targetFrameRate=" + _targetFpsBefore));
        root.Set("settingsDuring", JsonValue.String("vSync=0; targetFrameRate=-1"));
        root.Set("warmupFrames", JsonValue.Number(WarmupFrames));
        root.Set("settleFramesPerPairedBlock", JsonValue.Number(PairSettleFrames));
        root.Set("measureFramesPerPairedBlock", JsonValue.Number(PairMeasureFrames));
        root.Set("pairedBlocks", JsonValue.Number(PairedBlocks));

        JsonValue cmp = JsonValue.NewObject();
        cmp.Set("offSegments", JsonValue.Number(offMeans.Count));
        cmp.Set("on4Segments", JsonValue.Number(on4Means.Count));
        cmp.Set("offMeanMs", JsonValue.Number(Mean(offMeans)));
        cmp.Set("on4MeanMs", JsonValue.Number(Mean(on4Means)));
        cmp.Set("deltaOnMinusOffMs", JsonValue.Number(meanDelta));
        cmp.Set("pairedDeltaSdMs", JsonValue.Number(sdDelta));
        cmp.Set("pairedDeltaStdErrMs", JsonValue.Number(stderr));
        cmp.Set("pairedTStat", JsonValue.Number(tStat));
        cmp.Set("offP95MeanMs", JsonValue.Number(Mean(offP95)));
        cmp.Set("on4P95MeanMs", JsonValue.Number(Mean(on4P95)));
        cmp.Set("noiseCriterion", JsonValue.String("|pairedTStat| > 3 且配对数 >= 8"));
        cmp.Set("unlockedConfirmed", JsonValue.Bool(unlocked));
        cmp.Set("unlockEvidence", JsonValue.String("所有段 medianMs 均应 < 15.5ms；最大段中位数=" + allMedianMax.ToString("F3", CultureInfo.InvariantCulture) + "ms"));
        cmp.Set("separated", JsonValue.Bool(separated));
        cmp.Set("pairDetail", pairDetail);
        root.Set("comparison", cmp);

        JsonValue checks = JsonValue.NewObject();
        checks.Set("blurExecuted", JsonValue.Bool(HasBlurExecuted()));
        checks.Set("allSegmentsMeasured", JsonValue.Bool(SegmentResults.Count == Segments.Length));
        checks.Set("valid", JsonValue.Bool(valid));
        root.Set("checks", checks);
        string verdictText = valid ? "valid"
            : !unlocked ? "invalid-still-frame-capped"
            : "invalid-delta-within-noise";
        root.Set("verdict", JsonValue.String(verdictText));
        root.Set("pass", JsonValue.Bool(valid));
        root.Set("segments", segments);

        string jsonPath = Path.Combine(OutDir, "glass-perf-unlocked.json");
        File.WriteAllText(jsonPath, root.ToJson(), new UTF8Encoding(false));
        Debug.Log(Marker + " json written: " + jsonPath + "; t=" + tStat.ToString("F3", CultureInfo.InvariantCulture)
                  + "; delta=" + meanDelta.ToString("F3", CultureInfo.InvariantCulture)
                  + "ms; sd=" + sdDelta.ToString("F3", CultureInfo.InvariantCulture) + "ms");
        return valid;
    }

    private static bool HasBlurExecuted()
    {
        for (int i = 0; i < SegmentResults.Count; i++)
            if (Bool(SegmentResults[i], "blurOn") && Num(SegmentResults[i], "blurExecutedFrames") > 0) return true;
        return false;
    }

    private static bool AddFeature()
    {
        UniversalRendererData data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
        if (data == null) { Debug.LogError(Marker + " renderer asset not found"); return false; }
        Shader shader = Shader.Find("Hidden/GlassBlur");
        if (shader == null) { Debug.LogError(Marker + " shader Hidden/GlassBlur not found"); return false; }

        SerializedObject so = new SerializedObject(data);
        SerializedProperty features = so.FindProperty("m_RendererFeatures");
        SerializedProperty map = so.FindProperty("m_RendererFeatureMap");
        if (features == null || map == null) { Debug.LogError(Marker + " renderer props not found"); return false; }
        RemoveFeature();

        GlassBlurFeature feat = ScriptableObject.CreateInstance<GlassBlurFeature>();
        feat.name = "GlassBlurFeature";
        feat.settings.blurShader = shader;
        feat.settings.enableBlur = true;
        feat.settings.downsample = 4;
        AssetDatabase.AddObjectToAsset(feat, data);
        features.arraySize = 1;
        features.GetArrayElementAtIndex(0).objectReferenceValue = feat;
        string g; long localId;
        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feat, out g, out localId);
        map.arraySize = 1;
        map.GetArrayElementAtIndex(0).longValue = localId;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(data);
        AssetDatabase.SaveAssets();
        Debug.Log(Marker + " feature added; localId=" + localId);
        return true;
    }

    private static void RemoveFeature()
    {
        try
        {
            UniversalRendererData data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (data == null) return;
            SerializedObject so = new SerializedObject(data);
            SerializedProperty features = so.FindProperty("m_RendererFeatures");
            SerializedProperty map = so.FindProperty("m_RendererFeatureMap");
            if (features != null) features.arraySize = 0;
            if (map != null) map.arraySize = 0;
            so.ApplyModifiedPropertiesWithoutUndo();
            UnityEngine.Object[] subs = AssetDatabase.LoadAllAssetsAtPath(RendererPath);
            for (int i = 0; i < subs.Length; i++)
                if (subs[i] is GlassBlurFeature) AssetDatabase.RemoveObjectFromAsset(subs[i]);
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
        }
        catch (Exception e) { Debug.LogError(Marker + " RemoveFeature failed: " + e); }
    }

    private static void Finish(bool ok, string reason)
    {
        SessionState.SetBool(KeyActive, false);
        SessionState.SetString(KeyStage, "done");
        int exitCode = ok ? 0 : 2;
        Debug.Log(Marker + " FINISH exitCode=" + exitCode + "; reason=" + (reason ?? "none"));
        try
        {
            string sentinel = Path.Combine(OutDir, "glass-perf-unlocked.done");
            File.WriteAllText(sentinel, (ok ? "OK" : "FAIL") + "|" + (reason ?? "none"), new UTF8Encoding(false));
        }
        catch (Exception e) { Debug.LogWarning(Marker + " sentinel write failed: " + e.Message); }
        if (Application.isBatchMode)
            EditorApplication.delayCall += delegate { EditorApplication.Exit(exitCode); };
    }
}
