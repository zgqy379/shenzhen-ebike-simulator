// M0 玻璃可行性实测（批处理 Play，需要图形设备，不要加 -nographics）：
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod GlassPerfProbe.Run -logFile <log>
//
// 测什么（验收标准 3.1 玻璃可行性 / M0-启动清单第 14 步）：
//   1. 团结引擎 1.11.3 能否用 URP Renderer Feature 做界面背景模糊（GlassBlurFeature + Hidden/GlassBlur）
//   2. 降分辨率档位 1/2、1/4、1/8 下，模糊 Pass 的 CPU 提交耗时与整帧时间
//   3. 开模糊 vs 关模糊（实体模式）的帧时间对照与 draw call 差
// 做法：临时把 GlassBlurFeature 挂到 Assets/Settings/UniversalRenderer.asset（先备份原文件），
//       进 M0Demo 的 Play 模式按段测 90 帧；测完把 feature 从 renderer 资产移除并恢复原状。
// 产物：验收/M0/玻璃实测-20261216/glass-perf-probe.json
// 口径提醒：编辑器 Play 的帧时间含编辑器开销，不等于真机 GPU 耗时；本记录只回答可行性与相对差值，
//           真机耗时待中端机实测（需求 13.2）。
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
public static class GlassPerfProbe
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string RendererPath = "Assets/Settings/UniversalRenderer.asset";
    private const string Marker = "[GlassPerf]";
    private const double TimeoutSeconds = 300.0;
    private const int WarmupFrames = 30;
    private const int SettleFrames = 8;
    private const int MeasureFrames = 30;

    private const string KeyActive = "GlassPerf.Active";
    private const string KeyStage = "GlassPerf.Stage";
    private const string KeyStartTicks = "GlassPerf.StartTicks";
    private const string KeyOk = "GlassPerf.Ok";

    private struct Segment
    {
        public string label;
        public int ds;
        public bool on;
    }

    private static readonly Segment[] Segments =
    {
        new Segment { label = "on-ds4", ds = 4, on = true },
        new Segment { label = "on-ds2", ds = 2, on = true },
        new Segment { label = "on-ds8", ds = 8, on = true },
        new Segment { label = "off", ds = 4, on = false },
    };

    private static int _frame;
    private static int _segIndex;
    private static int _segPhase; // 0 = settle, 1 = measure
    private static int _segFrames;
    private static int _lastFrameCount = -1;
    private static float _lastFrameTime;
    private static RenderTexture _rt;
    private static readonly List<float> FrameMs = new List<float>();
    private static JsonValue _segments;
    private static string _screenInfo = "";
    private static string _graphicsInfo = "";

    private static string OutDir
    {
        get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "M0", "玻璃实测-20261216")); }
    }

    static GlassPerfProbe()
    {
        EditorApplication.update -= OnUpdate;
        EditorApplication.update += OnUpdate;
        Debug.Log(Marker + " InitializeOnLoad: update callback registered");
    }

    /// <summary>批处理入口。</summary>
    public static void Run()
    {
        Debug.Log(Marker + " Run() begin; batchMode=" + Application.isBatchMode
                  + "; graphics=" + SystemInfo.graphicsDeviceType + "; unity=" + Application.unityVersion);
        SessionState.SetBool(KeyActive, true);
        SessionState.SetBool(KeyOk, false);
        SessionState.SetString(KeyStage, "open-scene");
        SessionState.SetString(KeyStartTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));

        try
        {
            Directory.CreateDirectory(OutDir);
            // 备份 renderer 资产（万一中途失败可从 .box-agent-scratch/backup-20261216/ 恢复）
            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string backupDir = Path.Combine(repoRoot, ".box-agent-scratch", "backup-20261216");
            Directory.CreateDirectory(backupDir);
            string backupPath = Path.Combine(backupDir, "UniversalRenderer.asset");
            if (!File.Exists(backupPath)) File.Copy(RendererPath, backupPath, false);
        }
        catch (Exception e)
        {
            Debug.LogWarning(Marker + " backup skipped: " + e.Message);
        }

        if (!AddFeature())
        {
            Debug.LogError(Marker + " AddFeature failed (shader missing or renderer asset missing)");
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
        {
            elapsed = (DateTime.UtcNow.Ticks - ticks) / (double)TimeSpan.TicksPerSecond;
        }
        if (elapsed > TimeoutSeconds)
        {
            Debug.LogError(Marker + " TIMEOUT at stage=" + stage);
            Finish(false, "timeout at stage " + stage);
            return;
        }

        if (stage == "open-scene" || stage == "request-play" || stage == "waiting-play")
        {
            if (Application.isPlaying)
            {
                Debug.Log(Marker + " PLAY ENTERED: frame=" + Time.frameCount
                          + "; scene=" + SceneManager.GetActiveScene().name);
                SessionState.SetString(KeyStage, "preparing");
                _frame = 0;
            }
            return;
        }

        if (stage == "stopping-play")
        {
            if (EditorApplication.isPlaying)
            {
                // 最多等 6 秒
                long stopTicks;
                double waited = 0.0;
                if (long.TryParse(SessionState.GetString("GlassPerf.StopTicks", ""), NumberStyles.Integer,
                                  CultureInfo.InvariantCulture, out stopTicks) && stopTicks > 0)
                {
                    waited = (DateTime.UtcNow.Ticks - stopTicks) / (double)TimeSpan.TicksPerSecond;
                }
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
            // 批处理没有 GameView，相机不给 targetTexture 不会被 URP 渲染（AddRenderPasses 不调用）；
            // 给相机挂 1600x900 RT，走与写实度探针相同的正常渲染循环。
            Camera cam = Camera.main;
            if (cam != null)
            {
                _rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                _rt.name = "GlassPerfRT";
                _rt.antiAliasing = 1;
                cam.targetTexture = _rt;
            }
            _screenInfo = (cam != null ? "1600x900 (RT)" : "no-camera");
            _graphicsInfo = SystemInfo.graphicsDeviceType + " / " + SystemInfo.graphicsDeviceName;
            _segments = JsonValue.NewArray();
            _segIndex = 0;
            StartSegment(0);
            SessionState.SetString(KeyStage, "measuring");
            return;
        }

        if (stage == "measuring")
        {
            // 批处理无窗口时 EditorApplication.update 频率远高于渲染帧；必须按 Time.frameCount 变化采样，
            // 否则 90 次 update 只对应 2 次渲染（2026-12-16 实测），帧时间与 blur 统计都对不上。
            if (Time.frameCount == _lastFrameCount) return;
            _lastFrameCount = Time.frameCount;
            float now = Time.realtimeSinceStartup;
            float frameMs = _segFrames > 0 ? (now - _lastFrameTime) * 1000f : 0f;
            _lastFrameTime = now;

            Segment seg = Segments[_segIndex];
            _segFrames++;
            if (_segPhase == 0)
            {
                if (_segFrames < SettleFrames) return;
                // 稳定后清零统计，只统计测量帧
                GlassBlurFeature.ResetStats();
                FrameMs.Clear();
                _segFrames = 0;
                _segPhase = 1;
                return;
            }

            FrameMs.Add(frameMs);
            if (_segFrames < MeasureFrames) return;

            RecordSegment(seg);
            _segIndex++;
            if (_segIndex < Segments.Length)
            {
                StartSegment(_segIndex);
                return;
            }

            bool ok = WriteJson();
            SessionState.SetBool(KeyOk, ok);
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
            SessionState.SetString("GlassPerf.StopTicks", DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
            SessionState.SetString(KeyStage, "stopping-play");
            EditorApplication.isPlaying = false;
            Debug.Log(Marker + " all segments done; jsonOk=" + ok + "; stop play requested");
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
        Debug.Log(Marker + " segment start: " + seg.label + " (on=" + seg.on + ", ds=" + seg.ds + ")");
    }

    private static void RecordSegment(Segment seg)
    {
        FrameMs.Sort();
        double sum = 0.0;
        for (int i = 0; i < FrameMs.Count; i++) sum += FrameMs[i];
        float avg = FrameMs.Count > 0 ? (float)(sum / FrameMs.Count) : 0f;
        float p95 = FrameMs.Count > 0 ? FrameMs[Mathf.Clamp((int)(FrameMs.Count * 0.95f), 0, FrameMs.Count - 1)] : 0f;

        int execFrames = GlassBlurFeature.ExecutedFrames;
        double blurAvg = execFrames > 0 ? GlassBlurFeature.TotalMs / execFrames : 0.0;
        double blurMax = GlassBlurFeature.MaxMs;
        int w = GlassBlurFeature.LastWidth;
        int h = GlassBlurFeature.LastHeight;

        int drawCalls = -1;
        try { drawCalls = UnityStats.drawCalls; } catch { drawCalls = -1; }

        JsonValue s = JsonValue.NewObject();
        s.Set("label", JsonValue.String(seg.label));
        s.Set("blurOn", JsonValue.Bool(seg.on));
        s.Set("downsample", JsonValue.Number(seg.ds));
        s.Set("frames", JsonValue.Number(FrameMs.Count));
        s.Set("avgFrameMs", JsonValue.Number(avg));
        s.Set("p95FrameMs", JsonValue.Number(p95));
        s.Set("blurExecutedFrames", JsonValue.Number(execFrames));
        s.Set("blurAvgMs", JsonValue.Number(blurAvg));
        s.Set("blurMaxMs", JsonValue.Number(blurMax));
        s.Set("blurWidth", JsonValue.Number(w));
        s.Set("blurHeight", JsonValue.Number(h));
        s.Set("drawCalls", JsonValue.Number(drawCalls));
        _segments.Add(s);
        Debug.Log(Marker + " segment done: " + seg.label + "; avgFrameMs=" + avg.ToString("F2", CultureInfo.InvariantCulture)
                  + "; p95=" + p95.ToString("F2", CultureInfo.InvariantCulture)
                  + "; execFrames=" + execFrames + "; blurAvgMs=" + blurAvg.ToString("F3", CultureInfo.InvariantCulture)
                  + "; blurMaxMs=" + blurMax.ToString("F3", CultureInfo.InvariantCulture)
                  + "; blurRT=" + w + "x" + h + "; drawCalls=" + drawCalls);
    }

    private static bool WriteJson()
    {
        bool blurExecuted = false;
        bool allHaveFrames = true;
        if (_segments != null)
        {
            for (int i = 0; i < _segments.Count; i++)
            {
                JsonValue s = _segments[i];
                JsonValue bv = s["blurOn"];
                bool on = bv != null && bv.Kind == JsonKind.Bool && bv.BoolValue;
                int exec = (int)s.NumberOr("blurExecutedFrames", 0);
                if (on && exec > 0) blurExecuted = true;
                if (s.NumberOr("frames", 0) <= 0) allHaveFrames = false;
            }
        }

        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("GlassPerfProbe（编辑器 Play 模式，URP Renderer Feature 背景模糊实测）"));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("graphics", JsonValue.String(_graphicsInfo));
        root.Set("screen", JsonValue.String(_screenInfo));
        root.Set("measureFramesPerSegment", JsonValue.Number(MeasureFrames));
        root.Set("method", JsonValue.String("GlassBlurFeature（BeforeRenderingTransparents，降采样 1/N + 水平/垂直 9-tap 高斯，Blit.hlsl + Blitter.BlitCameraTexture，回写相机颜色）；blurAvgMs 为 Execute 的 CPU 提交耗时（Stopwatch），帧时间差反映 GPU 侧成本"));
        root.Set("caveat", JsonValue.String("编辑器 Play 帧时间含编辑器开销，不是真机 GPU 耗时；真机耗时待中端机实测（需求 13.2）"));
        root.Set("segments", _segments);

        JsonValue checks = JsonValue.NewObject();
        checks.Set("blurExecuted", JsonValue.Bool(blurExecuted));
        checks.Set("allSegmentsMeasured", JsonValue.Bool(allHaveFrames));
        root.Set("checks", checks);

        bool pass = blurExecuted && allHaveFrames;
        root.Set("pass", JsonValue.Bool(pass));

        string jsonPath = Path.Combine(OutDir, "glass-perf-probe.json");
        File.WriteAllText(jsonPath, root.ToJson(), new UTF8Encoding(false));
        Debug.Log(Marker + " json written: " + jsonPath + "; pass=" + pass);
        return pass;
    }

    // ---------------- Renderer Feature 挂载/卸载 ----------------

    private static bool AddFeature()
    {
        UniversalRendererData data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
        if (data == null)
        {
            Debug.LogError(Marker + " renderer asset not found: " + RendererPath);
            return false;
        }
        Shader shader = Shader.Find("Hidden/GlassBlur");
        if (shader == null)
        {
            Debug.LogError(Marker + " shader Hidden/GlassBlur not found (compile error?)");
            return false;
        }

        SerializedObject so = new SerializedObject(data);
        SerializedProperty features = so.FindProperty("m_RendererFeatures");
        SerializedProperty map = so.FindProperty("m_RendererFeatureMap");
        if (features == null || map == null)
        {
            Debug.LogError(Marker + " m_RendererFeatures / m_RendererFeatureMap not found on " + RendererPath);
            return false;
        }

        // 清掉旧的 GlassBlurFeature 子资产，避免重复
        UnityEngine.Object[] subs = AssetDatabase.LoadAllAssetsAtPath(RendererPath);
        for (int i = 0; i < subs.Length; i++)
        {
            if (subs[i] is GlassBlurFeature) AssetDatabase.RemoveObjectFromAsset(subs[i]);
        }
        features.arraySize = 0;
        map.arraySize = 0;

        GlassBlurFeature feat = ScriptableObject.CreateInstance<GlassBlurFeature>();
        feat.name = "GlassBlurFeature";
        feat.settings.blurShader = shader;
        feat.settings.enableBlur = true;
        feat.settings.downsample = 4;
        AssetDatabase.AddObjectToAsset(feat, data);

        features.arraySize = 1;
        features.GetArrayElementAtIndex(0).objectReferenceValue = feat;
        string g;
        long localId;
        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feat, out g, out localId);
        map.arraySize = 1;
        map.GetArrayElementAtIndex(0).longValue = localId;

        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(data);
        AssetDatabase.SaveAssets();
        Debug.Log(Marker + " feature added to " + RendererPath + "; localId=" + localId + "; shader=" + shader.name);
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
            {
                if (subs[i] is GlassBlurFeature) AssetDatabase.RemoveObjectFromAsset(subs[i]);
            }
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
            Debug.Log(Marker + " feature removed from " + RendererPath + " (asset restored to empty feature list)");
        }
        catch (Exception e)
        {
            Debug.LogError(Marker + " RemoveFeature failed: " + e);
        }
    }

    private static void Finish(bool ok, string reason)
    {
        SessionState.SetBool(KeyActive, false);
        SessionState.SetString(KeyStage, "done");
        int exitCode = ok ? 0 : 2;
        Debug.Log(Marker + " FINISH exitCode=" + exitCode + "; reason=" + (reason ?? "none"));
        if (Application.isBatchMode)
        {
            EditorApplication.delayCall += delegate { EditorApplication.Exit(exitCode); };
        }
    }
}
