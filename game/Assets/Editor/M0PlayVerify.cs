// M0 技术 Demo 编辑器 Play 核验（批处理模式，不开窗口）：
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod M0PlayVerify.Run -logFile <log>
//
// 目的：真实进入 Play，从活的运行对象读 M0 交通池 / AI / HUD / 路段边界状态：
//   - 池容量与活跃数（修复前 HUD 显示「AI 0 / 池 0」）
//   - 初始摆放的 AI 是否真的在前进（修复前 _speedMs = 0 永远不动）
//   - HUD 的 traffic 引用是否接上
//   - 200m 路段边界：向前 / 向后 / 侧向撞边界后是否停在边界内（修复前开出尽头是虚空）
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
    private const float BoundsProbeSeconds = 1.6f;

    private static float _playStartTime = -1f;
    private static bool _baselineCaptured;
    private static readonly Dictionary<int, float> BaselineZ = new Dictionary<int, float>();
    private static readonly List<AICruiser> BaselineCruisers = new List<AICruiser>();

    // 边界探针记录
    private static float _boundsStageStart;
    private static bool _roadBoundsFound;
    private static bool _riderClampEnabled;
    private static float _boundsMaxZ;
    private static float _boundsFwdZ;
    private static float _boundsFwdSpeed;
    private static float _boundsBackZ;
    private static float _boundsSideX;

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

            BeginBoundsForward();
            return;
        }

        if (stage == "bounds-forward")
        {
            if (!Application.isPlaying) return;
            if (Time.time - _boundsStageStart < BoundsProbeSeconds) return;

            RiderController rider = UnityEngine.Object.FindObjectOfType<RiderController>();
            _boundsFwdZ = rider != null ? rider.transform.position.z : -1f;
            _boundsFwdSpeed = rider != null ? rider.SpeedKmh : -1f;
            Debug.Log(Marker + " bounds-forward: z=" + _boundsFwdZ.ToString("F3", CultureInfo.InvariantCulture)
                      + " speed=" + _boundsFwdSpeed.ToString("F2", CultureInfo.InvariantCulture));
            BeginBoundsBack();
            return;
        }

        if (stage == "bounds-back")
        {
            if (!Application.isPlaying) return;
            if (Time.time - _boundsStageStart < BoundsProbeSeconds) return;

            RiderController rider = UnityEngine.Object.FindObjectOfType<RiderController>();
            _boundsBackZ = rider != null ? rider.transform.position.z : -1f;
            Debug.Log(Marker + " bounds-back: z=" + _boundsBackZ.ToString("F3", CultureInfo.InvariantCulture));
            BeginBoundsSide();
            return;
        }

        if (stage == "bounds-side")
        {
            if (!Application.isPlaying) return;
            if (Time.time - _boundsStageStart < BoundsProbeSeconds) return;

            RiderController rider = UnityEngine.Object.FindObjectOfType<RiderController>();
            _boundsSideX = rider != null ? rider.transform.position.x : -1f;
            Debug.Log(Marker + " bounds-side: x=" + _boundsSideX.ToString("F3", CultureInfo.InvariantCulture));

            bool ok = WriteEvidence();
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

    // ---------------- 边界探针 ----------------

    private static void BeginBoundsForward()
    {
        RiderController rider = UnityEngine.Object.FindObjectOfType<RiderController>();
        if (rider != null)
        {
            _roadBoundsFound = GameObject.Find("M0_RoadBounds") != null
                               && GameObject.Find("M0_RoadBoundsMark") != null;
            _riderClampEnabled = rider.clampToBounds;
            _boundsMaxZ = rider.boundsMaxXZ.y;
            // 从 z=198.6 朝 +z 给满油门 1.6s：距边界 1.0m，必然撞到并被钳住。
            rider.Teleport(new Vector3(4.4f, 0f, 198.6f), Quaternion.identity);
            rider.SetAutoDrive(true, 1f, 0f, 0f);
        }
        _boundsStageStart = Time.time;
        SessionState.SetString(KeyStage, "bounds-forward");
        Debug.Log(Marker + " bounds-forward start; clamp=" + _riderClampEnabled + "; roadBounds=" + _roadBoundsFound
                  + "; maxZ=" + _boundsMaxZ.ToString("F2", CultureInfo.InvariantCulture));
    }

    private static void BeginBoundsBack()
    {
        RiderController rider = UnityEngine.Object.FindObjectOfType<RiderController>();
        if (rider != null)
        {
            // 从 z=1.2 朝 -z（转身 180°）给满油门：距起点边界 0.8m。
            rider.Teleport(new Vector3(4.4f, 0f, 1.2f), Quaternion.Euler(0f, 180f, 0f));
            rider.SetAutoDrive(true, 1f, 0f, 0f);
        }
        _boundsStageStart = Time.time;
        SessionState.SetString(KeyStage, "bounds-back");
    }

    private static void BeginBoundsSide()
    {
        RiderController rider = UnityEngine.Object.FindObjectOfType<RiderController>();
        if (rider != null)
        {
            // 从 x=7.6 朝 +x（右转 90°）给满油门：距右边界 0.4m。
            rider.Teleport(new Vector3(7.6f, 0f, 60f), Quaternion.Euler(0f, 90f, 0f));
            rider.SetAutoDrive(true, 1f, 0f, 0f);
        }
        _boundsStageStart = Time.time;
        SessionState.SetString(KeyStage, "bounds-side");
    }

    // ---------------- 写证据 ----------------

    private static bool WriteEvidence()
    {
        string logsDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
        if (!Directory.Exists(logsDir)) Directory.CreateDirectory(logsDir);

        M0TrafficPool pool = UnityEngine.Object.FindObjectOfType<M0TrafficPool>();
        M0Hud hud = UnityEngine.Object.FindObjectOfType<M0Hud>();
        RiderController rider = UnityEngine.Object.FindObjectOfType<RiderController>();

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

        // 边界判定：向前的最终 z 不能超过边界（留 0.1m 物理步余量）且速度已降下来；
        // 向后不能低于 0.4；侧向不能超过 8.0。
        bool fwdHeld = _boundsFwdZ >= 199.0f && _boundsFwdZ <= _boundsMaxZ + 0.1f && _boundsFwdSpeed < 1.0f;
        bool backHeld = _boundsBackZ >= 0.3f && _boundsBackZ <= 0.9f;
        bool sideHeld = _boundsSideX >= 7.9f && _boundsSideX <= 8.1f;

        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("M0PlayVerify（编辑器 Play 模式运行时核验）"));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("batchMode", JsonValue.Bool(Application.isBatchMode));
        root.Set("scene", JsonValue.String(SceneManager.GetActiveScene().name));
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
        root.Set("riderFound", JsonValue.Bool(rider != null));
        root.Set("riderClampEnabled", JsonValue.Bool(_riderClampEnabled));
        root.Set("roadBoundsPresent", JsonValue.Bool(_roadBoundsFound));
        root.Set("boundsMaxZ", JsonValue.Number(_boundsMaxZ));
        root.Set("boundsForwardZ", JsonValue.Number(_boundsFwdZ));
        root.Set("boundsForwardSpeedKmh", JsonValue.Number(_boundsFwdSpeed));
        root.Set("boundsBackZ", JsonValue.Number(_boundsBackZ));
        root.Set("boundsSideX", JsonValue.Number(_boundsSideX));

        JsonValue checks = JsonValue.NewObject();
        checks.Set("enteredRealPlay", JsonValue.Bool(Application.isPlaying));
        checks.Set("poolFound", JsonValue.Bool(pool != null));
        checks.Set("poolCapacity14", JsonValue.Bool(capacity == 14));
        checks.Set("poolActive10", JsonValue.Bool(active == 10));
        checks.Set("cruisersMoving", JsonValue.Bool(cruiserCount >= 10 && moved >= 9));
        checks.Set("hudTrafficWired", JsonValue.Bool(hudWired));
        checks.Set("riderFound", JsonValue.Bool(rider != null));
        checks.Set("riderClampEnabled", JsonValue.Bool(_riderClampEnabled));
        checks.Set("roadBoundsPresent", JsonValue.Bool(_roadBoundsFound));
        checks.Set("boundsForwardHeld", JsonValue.Bool(fwdHeld));
        checks.Set("boundsBackHeld", JsonValue.Bool(backHeld));
        checks.Set("boundsSideHeld", JsonValue.Bool(sideHeld));
        root.Set("checks", checks);

        bool pass = Application.isPlaying && pool != null && capacity == 14 && active == 10
                    && cruiserCount >= 10 && moved >= 9 && hudWired
                    && rider != null && _riderClampEnabled && _roadBoundsFound
                    && fwdHeld && backHeld && sideHeld;
        root.Set("pass", JsonValue.Bool(pass));

        string resultPath = Path.Combine(logsDir, "m0-play-verify.json");
        File.WriteAllText(resultPath, root.ToJson(), new UTF8Encoding(false));
        Debug.Log(Marker + " result written: " + resultPath + "; pass=" + pass
                  + "; capacity=" + capacity + "; active=" + active
                  + "; cruisers=" + cruiserCount + "; moved=" + moved
                  + "; avgSpeed=" + avgSpeed.ToString("F1", CultureInfo.InvariantCulture)
                  + "; hudWired=" + hudWired + "; hudLine=" + hudAiLine
                  + "; bounds fwdZ=" + _boundsFwdZ.ToString("F2", CultureInfo.InvariantCulture)
                  + " fwdSpeed=" + _boundsFwdSpeed.ToString("F2", CultureInfo.InvariantCulture)
                  + " backZ=" + _boundsBackZ.ToString("F2", CultureInfo.InvariantCulture)
                  + " sideX=" + _boundsSideX.ToString("F2", CultureInfo.InvariantCulture));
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
