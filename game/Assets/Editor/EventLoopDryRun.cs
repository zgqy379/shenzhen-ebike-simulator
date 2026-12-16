// 事件闭环 PR-1 的编辑器 Play dry-run（批处理模式）：
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod EventLoopDryRun.Run -logFile <log>
//
// 目的：在 M0Demo 场景真实进入 Play，让 M0EventRideBridge 自举并驱动骑手前进，
//       等到 R01 被事件核心呈现（Active.Def.Id == "R01"），把活对象状态写成证据。
//
// 设计：
//   - 用 SessionState 跨 Play 域重载续流程（工程 Enter Play Mode Options 关闭）；
//   - 骑手用 RiderController.SetAutoDrive(true, 1, 0, 0) 自动驾驶到 100 m 定点；
//   - 只读运行时对象、只写 Logs 证据，不改场景 YAML、不改 Build Settings；
//   - 只在 batchmode 下退出编辑器。
using System;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.Config;
using SZDQ.Events;
using SZDQ.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class EventLoopDryRun
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string KeyActive = "EventLoopDryRun.Active";
    private const string KeyStage = "EventLoopDryRun.Stage";
    private const string KeyStartTicks = "EventLoopDryRun.StartTicks";
    private const string KeyOk = "EventLoopDryRun.Ok";
    private const string Marker = "[EventLoopDryRun]";
    private const double TimeoutSeconds = 240.0;

    private static bool _success;
    private static bool _evidenceWritten;
    private static bool _sawR01;
    private static float _sawR01At;
    private static bool _autoSelected;
    private static bool _resolved;
    private static int _choiceUiCount = -1;
    private static bool _panelVisibleAtPresent;
    private static string _branchId = "";
    private static int _walletDelta;
    private static int _statusDelta;
    private static string _failReason;

    static EventLoopDryRun()
    {
        EditorApplication.update -= OnUpdate;
        EditorApplication.update += OnUpdate;
        Debug.Log(Marker + " InitializeOnLoad: update callback registered");
    }

    /// <summary>批处理入口。</summary>
    public static void Run()
    {
        Debug.Log(Marker + " Run() begin; batchMode=" + Application.isBatchMode);
        SessionState.SetBool(KeyActive, true);
        SessionState.SetBool(KeyOk, false);
        SessionState.SetString(KeyStage, "open-scene");
        SessionState.SetString(KeyStartTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));

        try
        {
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log(Marker + " scene opened: " + scene.name + " rootCount=" + scene.rootCount);
        }
        catch (Exception e)
        {
            Debug.LogError(Marker + " scene open FAILED: " + e.Message);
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
            Debug.LogError(Marker + " TIMEOUT at stage=" + stage + "; lastFail=" + _failReason);
            SessionState.SetBool(KeyOk, _success);
            SessionState.SetString(KeyStage, "stopping-play");
            if (Application.isPlaying) EditorApplication.isPlaying = false;
            return;
        }

        if (stage == "open-scene" || stage == "request-play" || stage == "waiting-play")
        {
            if (Application.isPlaying)
            {
                Debug.Log(Marker + " PLAY ENTERED: frameCount=" + Time.frameCount
                          + ", scene=" + SceneManager.GetActiveScene().name);
                SessionState.SetString(KeyStage, "riding");
            }
            return;
        }

        if (stage == "riding")
        {
            if (!Application.isPlaying) return;
            RideStep();
            if (_success || _evidenceWritten)
            {
                SessionState.SetBool(KeyOk, _success);
                SessionState.SetString(KeyStage, "stopping-play");
                if (Application.isPlaying) EditorApplication.isPlaying = false;
            }
            return;
        }

        if (stage == "stopping-play")
        {
            if (Application.isPlaying) return;
            Debug.Log(Marker + " PLAY EXITED");
            Finish(SessionState.GetBool(KeyOk, false), _failReason);
        }
    }

    /// <summary>Play 中每帧推进：自动骑行 + 检查 R01 呈现、界面按钮与结算。</summary>
    private static void RideStep()
    {
        RiderController rider = UnityEngine.Object.FindObjectOfType<RiderController>();
        if (rider == null)
        {
            _failReason = "no RiderController";
            return;
        }
        rider.SetAutoDrive(true, 1f, 0f, 0f);

        GameBootstrap boot = UnityEngine.Object.FindObjectOfType<GameBootstrap>();
        if (boot == null)
        {
            _failReason = "no GameBootstrap";
            return;
        }

        EventDirectorModule events = null;
        for (int i = 0; i < boot.Modules.Count; i++)
        {
            events = boot.Modules[i] as EventDirectorModule;
            if (events != null) break;
        }
        if (events == null || events.Director == null)
        {
            _failReason = "no EventDirectorModule";
            return;
        }

        EventDirectorCore director = events.Director;
        M0EventOverlay overlay = UnityEngine.Object.FindObjectOfType<M0EventOverlay>();

        if (!_sawR01 && director.Active != null && director.Active.Def.Id == "R01"
            && director.Active.Phase == EventPhase.AwaitingChoice)
        {
            _sawR01 = true;
            _sawR01At = Time.realtimeSinceStartup;
            _choiceUiCount = overlay == null ? -1 : overlay.ChoiceButtonCount;
            _panelVisibleAtPresent = overlay != null && overlay.PanelVisible;
            Debug.Log(Marker + " R01 awaiting choice; uiButtons=" + _choiceUiCount
                      + "; panelVisible=" + _panelVisibleAtPresent);
        }

        if (_sawR01 && !_autoSelected && overlay != null
            && Time.realtimeSinceStartup - _sawR01At > 1f)
        {
            // 走界面同一路径点第一个分支（R01-C1 靠边接受检查）。
            _autoSelected = overlay.AutoSelectFirst();
            Debug.Log(Marker + " auto-select first choice: " + _autoSelected);
        }

        if (_sawR01 && !_resolved && director.Active == null && director.LastOutcome != null)
        {
            _resolved = true;
            _branchId = director.LastOutcome.BranchId;
            _walletDelta = director.LastOutcome.WalletDeltaYuan;
            _statusDelta = director.LastOutcome.StatusDelta;
            _success = _choiceUiCount >= 2 && _panelVisibleAtPresent && _walletDelta == -50;
            _failReason = _success ? null
                : "resolved but checks failed (buttons=" + _choiceUiCount + ", panel=" + _panelVisibleAtPresent
                  + ", wallet=" + _walletDelta + ")";
            WriteEvidence(boot, events, rider);
        }
        else if (!_sawR01 && rider.DistanceMeters > 250f && director.Active == null)
        {
            _failReason = "passed 250 m without R01 (distance=" + rider.DistanceMeters.ToString("F1") + ")";
            if (!_evidenceWritten) WriteEvidence(boot, events, rider);
        }
    }

    private static void WriteEvidence(GameBootstrap boot, EventDirectorModule events, RiderController rider)
    {
        _evidenceWritten = true;
        try
        {
            string logsDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
            if (!Directory.Exists(logsDir)) Directory.CreateDirectory(logsDir);

            EventDirectorCore director = events.Director;
            JsonValue root = JsonValue.NewObject();
            root.Set("generatedBy", JsonValue.String("EventLoopDryRun（M0 事件闭环 PR-1 的编辑器 Play 核验）"));
            root.Set("unityVersion", JsonValue.String(Application.unityVersion));
            root.Set("batchMode", JsonValue.Bool(Application.isBatchMode));
            root.Set("applicationIsPlaying", JsonValue.Bool(Application.isPlaying));
            root.Set("scene", JsonValue.String(SceneManager.GetActiveScene().name));
            root.Set("riderDistanceM", JsonValue.Number(rider.DistanceMeters));
            root.Set("riderSpeedKmh", JsonValue.Number(rider.SpeedKmh));
            root.Set("bridgeObjectFound", JsonValue.Bool(GameObject.Find("[M0EventRideBridge]") != null));
            root.Set("bootstrapState", JsonValue.String(boot.State.ToString()));

            JsonValue modules = JsonValue.NewArray();
            for (int i = 0; i < boot.Modules.Count; i++) modules.Add(JsonValue.String(boot.Modules[i].ModuleName));
            root.Set("moduleOrder", modules);

            M0EventOverlay overlay = UnityEngine.Object.FindObjectOfType<M0EventOverlay>();
            root.Set("activeEventId", JsonValue.String(director.Active == null ? "" : director.Active.Def.Id));
            root.Set("activePhase", JsonValue.String(director.Active == null ? "" : director.Active.Phase.ToString()));
            root.Set("logEntries", JsonValue.Number(director.Log.Count));
            root.Set("walletDeltaYuan", JsonValue.Number(director.TotalWalletDeltaYuan));
            root.Set("statusDelta", JsonValue.Number(director.TotalStatusDelta));
            root.Set("overlayFound", JsonValue.Bool(overlay != null));
            root.Set("choiceButtonCount", JsonValue.Number(_choiceUiCount));
            root.Set("panelVisibleAtPresent", JsonValue.Bool(_panelVisibleAtPresent));
            root.Set("resolvedBranchId", JsonValue.String(_branchId));
            root.Set("resolvedWalletDeltaYuan", JsonValue.Number(_walletDelta));
            root.Set("resolvedStatusDelta", JsonValue.Number(_statusDelta));

            JsonValue checks = JsonValue.NewObject();
            checks.Set("enteredRealPlay", JsonValue.Bool(Application.isPlaying));
            checks.Set("bridgeObjectFound", JsonValue.Bool(GameObject.Find("[M0EventRideBridge]") != null));
            checks.Set("eventsModuleInBootstrap", JsonValue.Bool(true));
            checks.Set("r01Presented", JsonValue.Bool(_sawR01));
            checks.Set("choiceUiVisible", JsonValue.Bool(_panelVisibleAtPresent));
            checks.Set("choiceButtonsAtLeast2", JsonValue.Bool(_choiceUiCount >= 2));
            checks.Set("outcomeResolved", JsonValue.Bool(_resolved));
            // R01 第一个分支（靠边接受检查）按 Rules/penalties.json 的 P-R01 为 -50 元；配置改了这里要同步。
            checks.Set("walletDeltaMatchesPenaltyConfig", JsonValue.Bool(_walletDelta == -50));
            root.Set("checks", checks);

            bool all = Application.isPlaying && _sawR01 && _panelVisibleAtPresent
                       && _choiceUiCount >= 2 && _resolved && _walletDelta == -50;
            root.Set("pass", JsonValue.Bool(all));

            string path = Path.Combine(logsDir, "m0-eventloop-dryrun.json");
            File.WriteAllText(path, root.ToJson(), new UTF8Encoding(false));
            Debug.Log(Marker + " evidence written: " + path + "; pass=" + all
                      + "; event=" + root.StringOr("activeEventId", "?")
                      + "; phase=" + root.StringOr("activePhase", "?")
                      + "; distance=" + rider.DistanceMeters.ToString("F1"));
        }
        catch (Exception e)
        {
            Debug.LogWarning(Marker + " write evidence failed: " + e.Message);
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
