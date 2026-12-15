// 装配点编辑器 Play dry-run（批处理模式，不开窗口）：
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod WiringDryRun.Run -logFile <log>
//
// 目的：真实进入 Play，让 GameBootstrapAutoWire 的
//   [RuntimeInitializeOnLoadMethod(AfterSceneLoad)] 自然触发，
//   再从活的运行对象读状态，产出可核对的运行时证据。
//
// 设计要点：
//   1. 场景用 Assets/Scenes/M1_Segment.unity —— 它不在 LegacyScenes 跳过名单里，
//      且是纯几何场景，不会被 M0 老逻辑污染；不改 Build Settings、不改场景 YAML。
//   2. 工程 Enter Play Mode Options 关闭（完全域重载），Run() 里的静态状态会被清掉。
//      因此流程状态放 SessionState（跨域重载存活），回调用 [InitializeOnLoad] 重挂。
//   3. 本脚本只读运行时对象、只写 Logs 下的证据，不覆盖 GameBootstrapAutoWire
//      自己写的 m1-wiring-runtime.json；dry-run 自己的核验结果单独落
//      m1-wiring-dryrun-result.json，便于区分「装配层证据」与「Play 核验证据」。
//   4. 只在 Application.isBatchMode 下退出编辑器，交互模式下不会误杀窗口。
using System;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.Config;
using SZDQ.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class WiringDryRun
{
    private const string ScenePath = "Assets/Scenes/M1_Segment.unity";
    private const string KeyActive = "WiringDryRun.Active";
    private const string KeyStage = "WiringDryRun.Stage";
    private const string KeyStartTicks = "WiringDryRun.StartTicks";
    private const string KeyOk = "WiringDryRun.Ok";
    private const string Marker = "[WiringDryRun]";
    private const double TimeoutSeconds = 240.0;
    private const int StableFrames = 20;

    private static int _framesInPlay;

    static WiringDryRun()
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

    /// <summary>编辑器每次 update 都走；靠 SessionState 跨 Play 域重载续命。</summary>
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
            // Application.isPlaying 只在真 Play 时为 true；用它作为「已进入 Play」的判据。
            if (Application.isPlaying)
            {
                Debug.Log(Marker + " PLAY ENTERED: Application.isPlaying=true, Time.frameCount="
                          + Time.frameCount + ", scene=" + SceneManager.GetActiveScene().name);
                SessionState.SetString(KeyStage, "verifying");
                _framesInPlay = 0;
            }
            return;
        }

        if (stage == "verifying")
        {
            if (!Application.isPlaying) return;
            _framesInPlay++;
            if (_framesInPlay < StableFrames) return;

            bool ok = VerifyAndWriteEvidence();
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

    /// <summary>从活的运行对象读状态并写核验证据；返回是否全部通过。</summary>
    private static bool VerifyAndWriteEvidence()
    {
        string logsDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
        if (!Directory.Exists(logsDir)) Directory.CreateDirectory(logsDir);

        GameObject go = GameObject.Find("[GameBootstrap-AutoWire]");
        GameBootstrap boot = UnityEngine.Object.FindObjectOfType<GameBootstrap>();
        Debug.Log(Marker + " live object: gameObject=" + (go != null ? go.name : "null")
                  + ", bootstrap=" + (boot == null ? "null" : boot.GetType().Name));

        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("WiringDryRun（编辑器 Play 模式运行时核验）"));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("batchMode", JsonValue.Bool(Application.isBatchMode));
        root.Set("applicationIsPlaying", JsonValue.Bool(Application.isPlaying));
        root.Set("editorIsPlaying", JsonValue.Bool(EditorApplication.isPlaying));
        root.Set("scene", JsonValue.String(SceneManager.GetActiveScene().name));
        root.Set("framesAfterPlayEnter", JsonValue.Number(_framesInPlay));
        root.Set("runtimeObjectFound", JsonValue.Bool(go != null && boot != null));
        root.Set("state", JsonValue.String(boot == null ? "NoBootstrap" : boot.State.ToString()));
        root.Set("configFolder", JsonValue.String(boot == null ? "" : boot.configFolder));
        root.Set("configSubFolder", JsonValue.String(boot == null ? "" : boot.configSubFolder));

        JsonValue classes = JsonValue.NewArray();
        JsonValue names = JsonValue.NewArray();
        if (boot != null)
        {
            for (int i = 0; i < boot.Modules.Count; i++)
            {
                classes.Add(JsonValue.String(boot.Modules[i].GetType().Name));
                names.Add(JsonValue.String(boot.Modules[i].ModuleName));
            }
        }
        root.Set("moduleClasses", classes); // 类型名，对应任务书 M0GameModule / EventDirectorModule
        root.Set("moduleNames", names);     // IGameModule.ModuleName 自报名，装配层证据用的就是这个

        ConfigCatalog catalog = boot == null ? null : boot.Config;
        int documents = catalog == null ? 0 : catalog.Documents.Count;
        int entries = catalog == null ? 0 : catalog.Entries.Count;
        int errors = catalog == null ? 0 : catalog.Errors.Count;
        root.Set("configDocuments", JsonValue.Number(documents));
        root.Set("configEntries", JsonValue.Number(entries));
        root.Set("configErrors", JsonValue.Number(errors));

        // 装配层自己写的证据：只读、不覆盖，保留原样作为第一手运行时证明。
        string evidencePath = Path.Combine(logsDir, "m1-wiring-runtime.json");
        bool evidenceExists = File.Exists(evidencePath);
        root.Set("runtimeEvidenceExists", JsonValue.Bool(evidenceExists));
        JsonValue evidence = JsonValue.Null();
        if (evidenceExists)
        {
            try
            {
                evidence = Json.Parse(File.ReadAllText(evidencePath));
                Debug.Log(Marker + " runtime evidence read: " + evidence.ToJson());
            }
            catch (Exception e)
            {
                Debug.LogWarning(Marker + " runtime evidence parse failed: " + e.Message);
            }
        }
        root.Set("runtimeEvidence", evidence);

        bool playOk = Application.isPlaying && EditorApplication.isPlaying;
        bool objectOk = go != null && boot != null;
        bool classesOk = EqualsAt(classes, 0, "M0GameModule") && EqualsAt(classes, 1, "EventDirectorModule") && classes.Count == 2;
        bool namesOk = EqualsAt(names, 0, "M0Game") && EqualsAt(names, 1, "Events") && names.Count == 2;
        bool stateOk = boot != null && boot.State != GameState.Failed && boot.State == GameState.Running;
        bool folderOk = boot != null && boot.configFolder == "Config" && string.IsNullOrEmpty(boot.configSubFolder);
        bool configOk = documents > 0 && entries > 0 && errors == 0;
        bool evidenceOk = evidenceExists && evidence["state"] != null
                          && evidence.StringOr("configSubFolder", "?") == ""
                          && evidence.NumberOr("configErrors", -1) == 0;

        JsonValue checks = JsonValue.NewObject();
        checks.Set("enteredRealPlay", JsonValue.Bool(playOk));
        checks.Set("runtimeObjectFound", JsonValue.Bool(objectOk));
        checks.Set("moduleClassOrder", JsonValue.Bool(classesOk));
        checks.Set("moduleNameOrder", JsonValue.Bool(namesOk));
        checks.Set("stateRunning", JsonValue.Bool(stateOk));
        checks.Set("realConfigFolder", JsonValue.Bool(folderOk));
        checks.Set("configLoadedWithoutErrors", JsonValue.Bool(configOk));
        checks.Set("assemblyEvidenceValid", JsonValue.Bool(evidenceOk));
        root.Set("checks", checks);

        bool all = playOk && objectOk && classesOk && namesOk && stateOk && folderOk && configOk && evidenceOk;
        root.Set("pass", JsonValue.Bool(all));

        string resultPath = Path.Combine(logsDir, "m1-wiring-dryrun-result.json");
        File.WriteAllText(resultPath, root.ToJson(), new UTF8Encoding(false));
        Debug.Log(Marker + " result written to " + resultPath + "; pass=" + all
                  + "; state=" + root.StringOr("state", "?")
                  + "; moduleClasses=" + classes.ToJson()
                  + "; moduleNames=" + names.ToJson()
                  + "; configDocuments=" + documents + ", configEntries=" + entries + ", configErrors=" + errors);
        return all;
    }

    private static bool EqualsAt(JsonValue array, int index, string expected)
    {
        JsonValue v = array[index];
        return v != null && v.Kind == JsonKind.String && string.Equals(v.StringValue, expected, StringComparison.Ordinal);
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
