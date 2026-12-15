// M0 技术 Demo 编辑器 Play 核验（批处理模式，不开窗口）：
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod M0PlayVerify.Run -logFile <log>
//
// 目的：真实进入 Play，从活的运行对象读 M0 交通池 / AI / HUD 状态：
//   - 池容量与活跃数（修复前 HUD 显示「AI 0 / 池 0」）
//   - 初始摆放的 AI 是否真的在前进（修复前 _speedMs = 0 永远不动）
//   - HUD 的 traffic 引用是否接上
// 结果写 game/Logs/m0-play-verify.json。只读运行时对象，不改场景、不改 Build Settings。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.Config;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class M0PlayVerify
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string KeyActive = "M0PlayVerify.Active";
    private const string KeyStage = "M0PlayVerify.Stage";
    private const string KeyStartTicks = "M0PlayVerify.StartTicks";
    private const string KeyOk = "M0PlayVerify.Ok";
    private const string Marker = "[M0PlayVerify]";
    private const double TimeoutSeconds = 240.0;
    private const float ObserveSeconds = 2.5f;

    private static float _playStartTime = -1f;
    private static bool _baselineCaptured;
    private static readonly Dictionary<int, float> BaselineZ = new Dictionary<int, float>();
    private static readonly List<AICruiser> BaselineCruisers = new List<AICruiser>();

    static M0PlayVerify()
    {
        EditorApplication.update -= OnUpdate;
        EditorApplication.update += OnUpdate;
        Debug.Log(Marker + " InitializeOnLoad: update callback registered");
    }

    /// <summary>批处理入口。</summary>
    public static void Run()
    {
        Debug.Log(Marker + " Run() begin; batchMode=" + Application.isBatchMode
                  + "; unityVersion=" + Application.unityVersion);

        SessionState.SetBool(KeyActive, true);
        SessionState.SetBool(KeyOk, false);
        SessionState.SetString(KeyStage, "open-scene");
        SessionState.SetString(KeyStartTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));

        try
        {
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log(Marker + " scene opened: name=" + scene.name + " path=" + scene.path
                      + " rootCount=" + scene.rootCount);
        }
        catch (Exception e)
        {
            Debug.LogError(Marker + " scene open FAILED: " + e.Message);
            Finish(false, "scene-open-failed: " + e.Message);
            return;
        }

        SessionState.SetString(KeyStage, "request-play");
        EditorApplication.isPlaying = true;
        Debug.Log(Marker + " EditorApplication.isPlaying = true (real Play requested)");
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
            Debug.LogError(Marker + " TIMEOUT after " + elapsed.ToString("F1", CultureInfo.InvariantCulture)
                           + "s at stage=" + stage);
            Finish(false, "timeout at stage " + stage);
            return;
        }

        if (stage == "open-scene" || stage == "request-play" || stage == "waiting-play")
        {
            if (Application.isPlaying)
            {
                Debug.Log(Marker + " PLAY ENTERED: Application.isPlaying=true, Time.frameCount="
                          + Time.frameCount + ", scene=" + SceneManager.GetActiveScene().name);
                SessionState.SetString(KeyStage, "observing");
                _playStartTime = -1f;
                _baselineCaptured = false;
                BaselineZ.Clear();
                BaselineCruisers.Clear();
            }
            return;
        }

        if (stage == "observing")
        {
            if (!Application.isPlaying) return;
            if (!_baselineCaptured)
            {
                _baselineCaptured = true;
                _playStartTime = Time.time;
                AICruiser[] all = UnityEngine.Object.FindObjectsOfType<AICruiser>(true);
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] == null) continue;
                    BaselineCruisers.Add(all[i]);
                    BaselineZ[all[i].GetInstanceID()] = all[i].transform.position.z;
                }
                Debug.Log(Marker + " baseline captured: cruisers=" + BaselineCruisers.Count
                          + " at t=" + _playStartTime.ToString("F2", CultureInfo.InvariantCulture));
                return;
            }

            float t = Time.time - _playStartTime;
            if (t < ObserveSeconds) return;

            bool ok = VerifyAndWriteEvidence(t);
            SessionState.SetBool(KeyOk, ok);
            SessionState.SetString(KeyStage, "stopping-play");
            EditorApplication.isPlaying = false;
            Debug.Log(Marker + " play stop requested; verifyOk=" + ok);
            return;
        }

        if (stage == "stopping-play")
        {
            if (Application.isPlaying) return;
            Debug.Log(Marker + " PLAY EXITED: Application.isPlaying=false");
            Finish(SessionState.GetBool(KeyOk, false), null);
        }
    }

    private static bool VerifyAndWriteEvidence(float observedSeconds)
    {
        string logsDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
        if (!Directory.Exists(logsDir)) Directory.CreateDirectory(logsDir);

        M0TrafficPool pool = UnityEngine.Object.FindObjectOfType<M0TrafficPool>();
        M0Hud hud = UnityEngine.Object.FindObjectOfType<M0Hud>();

        int capacity = pool != null ? pool.Capacity : 0;
        int active = pool != null ? pool.ActiveCount : 0;
        int allCount = pool != null && pool.All != null ? pool.All.Count : 0;

        int cruiserCount = BaselineCruisers.Count;
        int moved = 0;
        float sumSpeed = 0f;
        float sumDeltaZ = 0f;
        int speedSamples = 0;
        for (int i = 0; i < BaselineCruisers.Count; i++)
        {
            AICruiser c = BaselineCruisers[i];
            if (c == null) continue;
            float z0;
            if (!BaselineZ.TryGetValue(c.GetInstanceID(), out z0)) continue;
            float dz = c.transform.position.z - z0;
            sumDeltaZ += dz;
            if (dz > 0.5f) moved++;
            if (c.gameObject.activeInHierarchy)
            {
                sumSpeed += c.SpeedKmh;
                speedSamples++;
            }
        }
        float avgSpeed = speedSamples > 0 ? sumSpeed / speedSamples : 0f;

        bool hudWired = hud != null && hud.traffic == pool && pool != null;
        string hudAiLine = hudWired ? string.Format("AI  {0} / 池 {1}", pool.ActiveCount, pool.Capacity) : "AI  -";

        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("M0PlayVerify（编辑器 Play 模式运行时核验）"));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("batchMode", JsonValue.Bool(Application.isBatchMode));
        root.Set("scene", JsonValue.String(SceneManager.GetActiveScene().name));
        root.Set("observedSeconds", JsonValue.Number(observedSeconds));
        root.Set("poolFound", JsonValue.Bool(pool != null));
        root.Set("poolCapacity", JsonValue.Number(capacity));
        root.Set("poolActiveCount", JsonValue.Number(active));
        root.Set("poolAllCount", JsonValue.Number(allCount));
        root.Set("cruiserCount", JsonValue.Number(cruiserCount));
        root.Set("cruisersMoved", JsonValue.Number(moved));
        root.Set("avgSpeedKmh", JsonValue.Number(avgSpeed));
        root.Set("avgDeltaZ", JsonValue.Number(cruiserCount > 0 ? sumDeltaZ / cruiserCount : 0f));
        root.Set("hudFound", JsonValue.Bool(hud != null));
        root.Set("hudTrafficWired", JsonValue.Bool(hudWired));
        root.Set("hudAiLine", JsonValue.String(hudAiLine));

        JsonValue checks = JsonValue.NewObject();
        checks.Set("enteredRealPlay", JsonValue.Bool(Application.isPlaying));
        checks.Set("poolFound", JsonValue.Bool(pool != null));
        checks.Set("poolCapacity14", JsonValue.Bool(capacity == 14));
        checks.Set("poolActive10", JsonValue.Bool(active == 10));
        checks.Set("cruisersMoving", JsonValue.Bool(cruiserCount >= 10 && moved >= 9));
        checks.Set("hudTrafficWired", JsonValue.Bool(hudWired));
        root.Set("checks", checks);

        bool pass = Application.isPlaying && pool != null && capacity == 14 && active == 10
                    && cruiserCount >= 10 && moved >= 9 && hudWired;
        root.Set("pass", JsonValue.Bool(pass));

        string resultPath = Path.Combine(logsDir, "m0-play-verify.json");
        File.WriteAllText(resultPath, root.ToJson(), new UTF8Encoding(false));
        Debug.Log(Marker + " result written: " + resultPath + "; pass=" + pass
                  + "; capacity=" + capacity + "; active=" + active
                  + "; cruisers=" + cruiserCount + "; moved=" + moved
                  + "; avgSpeed=" + avgSpeed.ToString("F1", CultureInfo.InvariantCulture)
                  + "; hudWired=" + hudWired + "; hudLine=" + hudAiLine);
        return pass;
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
