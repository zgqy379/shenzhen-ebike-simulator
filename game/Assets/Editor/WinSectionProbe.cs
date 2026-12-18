using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.Config;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// P2 五段章节与规则 · 自动跑测探针（编辑器 Play 模式，批处理入口 WinSectionProbe.Run）。
///
/// 取证内容（对应路线文档 P2 验收门槛）：
///   1. 数据源：ConfigBundle 里的 Rules/sections.json 能被 SectionDirector 加载，五段 id/限速/推行/收窄与 Web sim.js 对齐；
///   2. 传送逐段：把骑手传送到 S1..S5 每段中段，断言当前段 id、段限速、注入到 RiderController 的规则字段；
///   3. 限速实测：S1 全油门 3 s 收敛 10 km/h；S2 全油门 6 s 收敛 25 km/h；S3 限速 25；S5 全油门 3 s 收敛 10 km/h；
///   4. S4 推行：全油门 0.5/1.0/1.5 s 车速 1.62/3.24/4.86 km/h（= 0.9 m/s² 自动推行，不是 1.234 m/s² 油门加速 → 电门无效）、
///      2.6 s 收敛 6 km/h、电量零变化（不耗电）、驱动负载 0（电机不工作）、刹车 0.8 s 停住、松刹不给油 1.1 s 又自动走到 ~3.5 km/h；
///   5. S5 收窄：朝右/朝左全油门 2.2 s 车被钳在 [3.6, 5.2] 且碰边限速 ≤ 5.6 km/h；S5 内传送到 x=7.0 立刻拉回 5.2；S3 内 x=7.0 不钳（对照）；
///   6. 自动跑测：从起点 z=4 全油门自动骑到终点 z≥199，依次经过 S1→S2→S3→S4→S5，
///      各段最高车速不超段限速、进 S4 时 25 km/h 超速 1.8 s 内回落到 ≤6.1 km/h、S4 全程电量不变而 S2/S3 有耗电。
///
/// 结果写到 验收/Windows/P2-五段章节与规则-20261218/win-section-probe.json（可用 SZDQ_SECTION_PROBE_DIR 覆盖），
/// 并逐条打印 "[WinSection] PASS/FAIL 键 | 细节"。全部通过退出码 0，否则 1。
/// </summary>
[InitializeOnLoad]
public static class WinSectionProbe
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string Marker = "[WinSection]";
    private const int WarmupFrames = 25;
    private const int FlowTimeoutSeconds = 330;

    private const string StageKey = "SZDQ_WinSectionProbe.stage";
    private const string StageStartKey = "SZDQ_WinSectionProbe.stageStart";
    private const string DoneKey = "SZDQ_WinSectionProbe.done";

    private static string Stage
    {
        get { return SessionState.GetString(StageKey, "idle"); }
        set { SessionState.SetString(StageKey, value); }
    }

    private static double StageStart
    {
        get { return SessionState.GetFloat(StageStartKey, 0f); }
        set { SessionState.SetFloat(StageStartKey, (float)value); }
    }

    private static bool _subscribed;

    // ---- 测试对象 ----
    private static RiderController _rider;
    private static SectionDirector _director;

    // ---- 迷你协程驱动：yield return null 等一帧，yield return float 等若干秒（Time.time 计时） ----
    private static IEnumerator _flow;
    private static bool _waiting;
    private static float _waitUntil;
    private static int _lastFlowFrame = -1;
    private static int _flowStartFrame;

    // ---- 结果 ----
    private static readonly List<string> _checkOrder = new List<string>();
    private static readonly Dictionary<string, bool> _checkMap = new Dictionary<string, bool>();
    private static readonly Dictionary<string, string> _checkDetails = new Dictionary<string, string>();
    private static readonly List<SectionObs> _obs = new List<SectionObs>();
    private static readonly List<Transition> _routeTransitions = new List<Transition>();
    private static string _loadStatus = string.Empty;
    private static string _worldKey = string.Empty;
    private static float _routeScale = 0f;
    private static float _routeLengthM = 0f;
    private static string _sectionsJoined = string.Empty;

    // 单段实测读数
    private static float _s1Speed, _s2Speed, _s3Speed, _s5Speed, _s5X;
    private static float _s4v05, _s4v10, _s4v15, _s4v26, _s4Bat0, _s4Bat1, _s4EndZ, _s4Throttle, _s4DriveLoad, _s4StartSpeed;
    private static float _s4BrakeSpeed, _s4CoastSpeed;
    private static float _s5RightX, _s5RightSpeed, _s5LeftX, _s5LeftSpeed, _s5EntryX, _s3ControlX;
    private static bool _s3ControlClamp;

    // 自动跑测读数
    private static bool _routeTracking;
    private static bool _routeCompleted;
    private static float _routeStartTime, _routeDuration, _routeEndZ, _routeOdoM;
    private static float _routeS4EntryTime = -1f, _routeS4EntrySpeed, _routeS4SettledSpeed = -1f;
    private static readonly float[] _routeMaxSpeed = new float[5];
    private static readonly float[] _routeEnterBat = new float[5];
    private static readonly float[] _routeExitBat = new float[5];

    private static string OutDir
    {
        get
        {
            string env = Environment.GetEnvironmentVariable("SZDQ_SECTION_PROBE_DIR");
            if (!string.IsNullOrEmpty(env)) return env;
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "Windows", "P2-五段章节与规则-20261218"));
        }
    }

    private static string OutJsonPath
    {
        get { return Path.Combine(OutDir, "win-section-probe.json"); }
    }

    private sealed class SectionObs
    {
        public string id = string.Empty;
        public string name = string.Empty;
        public float startM, endM, limitKmh;
        public bool push, narrow;
        public float worldZStart, worldZEnd;
        public float obsWorldZ, obsRouteM, obsSpeedKmh;
        public string obsId = string.Empty;
        public float obsLimitKmh, obsEffectiveLimitKmh;
        public bool obsPush, obsNarrow;
        public float riderSectionLimitKmh, riderLateralMinX, riderLateralMaxX;
        public bool riderPushMode, riderSuppressDrain, riderLateralClamp;
    }

    private sealed class Transition
    {
        public string prev = string.Empty;
        public string id = string.Empty;
        public float atSec, z, routeM, speedKmh, batteryPercent;
    }

    static WinSectionProbe()
    {
        EditorApplication.update += OnUpdate;
    }

    // ================= 入口 =================

    public static void Run()
    {
        Stage = "open-scene";
        StageStart = EditorApplication.timeSinceStartup;
        SessionState.SetBool(DoneKey, false);
        ResetResults();
        if (_subscribed) { EditorApplication.update -= OnUpdate; EditorApplication.update += OnUpdate; _subscribed = false; }
        Debug.Log(Marker + " 开始：重建 ConfigBundle → 打开 M0Demo → 进 Play 自动跑测");
        try
        {
            bool ok = ConfigBundleBuilder.Build();
            Debug.Log(Marker + " ConfigBundle 重建=" + ok + "（含 Rules/sections.json）");
        }
        catch (Exception ex)
        {
            Debug.LogWarning(Marker + " ConfigBundle 重建异常：" + ex.Message);
        }
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
    }

    private static void ResetResults()
    {
        _checkOrder.Clear();
        _checkMap.Clear();
        _checkDetails.Clear();
        _obs.Clear();
        _routeTransitions.Clear();
        _flow = null;
        _waiting = false;
        _lastFlowFrame = -1;
        _routeTracking = false;
        _routeCompleted = false;
        _routeDuration = 0f;
        _routeEndZ = 0f;
        _routeS4EntryTime = -1f;
        _routeS4EntrySpeed = 0f;
        _routeS4SettledSpeed = -1f;
        for (int i = 0; i < 5; i++)
        {
            _routeMaxSpeed[i] = 0f;
            _routeEnterBat[i] = float.NaN;
            _routeExitBat[i] = float.NaN;
        }
        _rider = null;
        _director = null;
    }

    private static void OnUpdate()
    {
        string stage = Stage;
        if (stage == "idle" || stage == "done") return;
        double elapsed = EditorApplication.timeSinceStartup - StageStart;
        if (elapsed > FlowTimeoutSeconds && stage != "stopping")
        {
            WriteResult(false, "阶段 " + stage + " 超时（>" + FlowTimeoutSeconds + " s）");
            return;
        }

        switch (stage)
        {
            case "open-scene":
            {
                if (elapsed < 0.6) return;
                Debug.Log(Marker + " 场景就绪，请求进入 Play");
                Stage = "request-play";
                StageStart = EditorApplication.timeSinceStartup;
                EditorApplication.isPlaying = true;
                return;
            }
            case "request-play":
            case "preparing":
            {
                if (!Application.isPlaying) return;
                if (stage == "request-play")
                {
                    Stage = "preparing";
                    StageStart = EditorApplication.timeSinceStartup;
                    SessionState.SetInt("SZDQ_WinSectionProbe.flowFrames", 0);
                    return;
                }
                int frames = SessionState.GetInt("SZDQ_WinSectionProbe.flowFrames", 0) + 1;
                SessionState.SetInt("SZDQ_WinSectionProbe.flowFrames", frames);
                if (frames == 1) Debug.Log(Marker + " 已进入 Play，等待预热");
                if (frames < WarmupFrames) return;
                if (!Prepare()) return;
                Stage = "flow";
                StageStart = EditorApplication.timeSinceStartup;
                return;
            }
            case "flow":
            {
                if (!Application.isPlaying) return;
                if (_flow == null) return;
                if (Time.frameCount == _lastFlowFrame) return;
                _lastFlowFrame = Time.frameCount;
                if (_waiting && Time.time < _waitUntil) return;
                _waiting = false;
                bool moved;
                try
                {
                    moved = _flow.MoveNext();
                }
                catch (Exception ex)
                {
                    Debug.LogError(Marker + " 流程异常：" + ex);
                    WriteResult(false, "流程异常：" + ex.Message);
                    return;
                }
                if (!moved)
                {
                    FinishFlow();
                    return;
                }
                object cur = _flow.Current;
                if (cur is float)
                {
                    _waiting = true;
                    _waitUntil = Time.time + (float)cur;
                }
                return;
            }
            case "stopping":
            {
                if (Application.isPlaying && elapsed < 5.0) return;
                if (Application.isPlaying) EditorApplication.isPlaying = false;
                WriteResult(AllPassed(), null);
                return;
            }
        }
    }

    private static bool Prepare()
    {
        _rider = UnityEngine.Object.FindObjectOfType<RiderController>();
        if (_rider == null)
        {
            WriteResult(false, "场景里找不到 RiderController");
            return false;
        }

        // 隔离：章节跑测期间拆掉 M0 事件闭环切片与事件面板（R01 会弹选择面板干扰自动跑测）。
        M0EventRideBridge bridge = UnityEngine.Object.FindObjectOfType<M0EventRideBridge>();
        if (bridge != null) UnityEngine.Object.Destroy(bridge.gameObject);
        M0EventOverlay overlay = UnityEngine.Object.FindObjectOfType<M0EventOverlay>();
        if (overlay != null) UnityEngine.Object.Destroy(overlay.gameObject);

        _director = SectionDirector.Ensure(_rider);
        _director.SectionChanged -= OnSectionChanged;
        _director.SectionChanged += OnSectionChanged;

        Debug.Log(Marker + " 探针就绪：section=" + _director.LastStatus + " rider=" + _rider.name);
        _flow = RunFlow();
        _waiting = false;
        _lastFlowFrame = -1;
        _flowStartFrame = Time.frameCount;
        return true;
    }

    // ================= 流程 =================

    private static IEnumerator RunFlow()
    {
        // ---------- 0. 加载与数据对齐 ----------
        _loadStatus = _director.LastStatus;
        _worldKey = _director.WorldKey;
        _routeScale = _director.RouteScale;
        _routeLengthM = 800f;
        SectionDocument doc;
        string status;
        if (SectionCatalog.TryLoadDocument(out doc, out status)) _routeLengthM = doc.RouteLengthM;

        StringBuilder ids = new StringBuilder();
        StringBuilder table = new StringBuilder();
        for (int i = 0; i < _director.Sections.Count; i++)
        {
            SectionDef s = _director.Sections[i];
            if (i > 0) ids.Append(',');
            ids.Append(s.Id);
            if (i > 0) table.Append('|');
            table.Append(s.Id).Append(':').Append(s.StartM.ToString("0", CultureInfo.InvariantCulture)).Append('-')
                 .Append(s.EndM.ToString("0", CultureInfo.InvariantCulture)).Append('@')
                 .Append(s.LimitKmh.ToString("0", CultureInfo.InvariantCulture))
                 .Append(s.Push ? ",push" : string.Empty).Append(s.Narrow ? ",narrow" : string.Empty);
            SectionObs o = new SectionObs();
            o.id = s.Id;
            o.name = s.Name;
            o.startM = s.StartM;
            o.endM = s.EndM;
            o.limitKmh = s.LimitKmh;
            o.push = s.Push;
            o.narrow = s.Narrow;
            o.worldZStart = 0.4f + s.StartM / Mathf.Max(0.0001f, _director.RouteScale);
            o.worldZEnd = 0.4f + s.EndM / Mathf.Max(0.0001f, _director.RouteScale);
            _obs.Add(o);
        }
        _sectionsJoined = ids.ToString();

        Check("loadedActive", _director.Active && _director.SectionCount == 5, "Active=" + _director.Active + " count=" + _director.SectionCount + " status=" + _loadStatus);
        Check("sectionListMatches", _sectionsJoined == "S1,S2,S3,S4,S5", "ids=" + _sectionsJoined);
        Check("routeTableMatchesWeb", table.ToString() == "S1:0-102@10|S2:102-262@25|S3:262-562@25|S4:562-702@6,push|S5:702-800@10,narrow",
            "table=" + table);
        bool worldOk = _worldKey == "m0demo" && Mathf.Abs(_routeLengthM - 800f) < 0.01f && _routeScale > 4.0f && _routeScale < 4.03f;
        Check("worldBinding", worldOk, "world=" + _worldKey + " routeLengthM=" + _routeLengthM.ToString("0", CultureInfo.InvariantCulture)
            + " routeScale=" + _routeScale.ToString("0.000", CultureInfo.InvariantCulture)
            + " pushAccel=" + _director.PushAutoAccelMps2.ToString("0.00", CultureInfo.InvariantCulture)
            + " pushDecel=" + _director.PushOverLimitDecelMps2.ToString("0.00", CultureInfo.InvariantCulture));

        // ---------- 1. 传送逐段：段 id / 限速 / 规则注入 ----------
        yield return TeleportTo(4.4f, 2.0f, 0f, 0.25f);   // S1：z 0.4–25.8
        RecordObs(0);
        Check("s1SectionAndLimit", _director.CurrentId == "S1" && Mathf.Abs(_director.LimitKmh - 10f) < 0.01f && !_director.Pushing && !_director.Narrowed && Mathf.Abs(_director.EffectiveLimitKmh - 10f) < 0.01f,
            ObsLine(_obs[0]));
        Check("s1RuleInjected", Mathf.Abs(_rider.sectionLimitKmh - 10f) < 0.01f && !_rider.PushMode && !_rider.suppressBatteryDrain && !_rider.lateralClampEnabled && Mathf.Abs(_rider.EffectiveMaxSpeedKmh - 10f) < 0.01f,
            RiderLine());

        // S1 全油门 3 s → 10 km/h
        _rider.SetAutoDrive(true, 1f, 0f, 0f);
        yield return 1.0f;
        yield return 1.0f;
        yield return 1.0f;
        _s1Speed = _rider.SpeedKmh;
        float s1Z = _rider.transform.position.z;
        Check("s1SpeedCap10", _s1Speed >= 9.5f && _s1Speed <= 10.15f && _director.CurrentId == "S1",
            "speedKmh=" + F(_s1Speed) + " z=" + F(s1Z) + " section=" + _director.CurrentId + " (期望 9.5–10.15，仍 S1)");

        yield return TeleportTo(4.4f, 27.0f, 0f, 0.25f);  // S2：z 25.8–65.6
        RecordObs(1);
        Check("s2SectionAndLimit", _director.CurrentId == "S2" && Mathf.Abs(_director.LimitKmh - 25f) < 0.01f && !_director.Pushing && Mathf.Abs(_director.EffectiveLimitKmh - 25f) < 0.01f,
            ObsLine(_obs[1]));
        _rider.SetAutoDrive(true, 1f, 0f, 0f);
        yield return 1.0f;
        yield return 1.0f;
        yield return 1.0f;
        yield return 1.0f;
        yield return 1.0f;
        yield return 1.0f;
        _s2Speed = _rider.SpeedKmh;
        float s2Z = _rider.transform.position.z;
        Check("s2SpeedCap25", _s2Speed >= 24.3f && _s2Speed <= 25.15f && _director.CurrentId == "S2",
            "speedKmh=" + F(_s2Speed) + " z=" + F(s2Z) + " section=" + _director.CurrentId + " (期望 24.3–25.15，仍 S2)");

        yield return TeleportTo(4.4f, 67.0f, 0f, 0.25f);  // S3：z 65.6–140.3
        RecordObs(2);
        Check("s3SectionAndLimit", _director.CurrentId == "S3" && Mathf.Abs(_director.LimitKmh - 25f) < 0.01f && !_director.Pushing && !_director.Narrowed && Mathf.Abs(_director.EffectiveLimitKmh - 25f) < 0.01f,
            ObsLine(_obs[2]));
        _rider.SetAutoDrive(true, 1f, 0f, 0f);
        yield return 1.5f;
        _s3Speed = _rider.SpeedKmh;
        Check("s3SpeedCap25", _s3Speed >= 5f && _s3Speed <= 25.15f && _director.CurrentId == "S3",
            "speedKmh=" + F(_s3Speed) + " after=1.5s section=" + _director.CurrentId + " (期望 5–25.15)");

        // ---------- 2. S4 推行 ----------
        yield return TeleportTo(4.4f, 141.0f, 0f, 0.25f); // S4：z 140.3–175.2
        RecordObs(3);
        Check("s4SectionAndLimit", _director.CurrentId == "S4" && Mathf.Abs(_director.LimitKmh - 6f) < 0.01f && _director.Pushing && !_director.Narrowed && Mathf.Abs(_director.EffectiveLimitKmh - 6f) < 0.01f,
            ObsLine(_obs[3]));
        Check("s4RuleInjected", _rider.PushMode && _rider.suppressBatteryDrain && !_rider.lateralClampEnabled && Mathf.Abs(_rider.sectionLimitKmh - 6f) < 0.01f && Mathf.Abs(_rider.EffectiveMaxSpeedKmh - 6f) < 0.01f,
            RiderLine());

        _s4Bat0 = _rider.BatteryPercent;
        // 推行段「不给油也会自动往前走」：先刹停把起点钉在 0，否则传送等待的 0.25 s 里已经自动加速过。
        _rider.SetAutoDrive(true, 0f, 1f, 0f);
        yield return 0.4f;
        _s4StartSpeed = _rider.SpeedKmh;
        float t4 = Time.time;
        _rider.SetAutoDrive(true, 1f, 0f, 0f); // 全油门：推行段应完全无效
        bool g05 = false, g10 = false, g15 = false, g26 = false;
        while (Time.time - t4 < 2.8f)
        {
            float el = Time.time - t4;
            if (!g05 && el >= 0.5f) { g05 = true; _s4v05 = _rider.SpeedKmh; }
            if (!g10 && el >= 1.0f) { g10 = true; _s4v10 = _rider.SpeedKmh; }
            if (!g15 && el >= 1.5f) { g15 = true; _s4v15 = _rider.SpeedKmh; }
            if (!g26 && el >= 2.6f) { g26 = true; _s4v26 = _rider.SpeedKmh; }
            yield return null;
        }
        _s4Bat1 = _rider.BatteryPercent;
        _s4EndZ = _rider.transform.position.z;
        _s4Throttle = _rider.Throttle01;
        _s4DriveLoad = _rider.DriveLoad01;
        Check("s4ThrottleIgnoredAccel",
            _s4StartSpeed < 0.05f && _s4v05 >= 1.25f && _s4v05 <= 2.0f && _s4v10 >= 2.9f && _s4v10 <= 3.65f && _s4v15 >= 4.5f && _s4v15 <= 5.3f,
            "刹停起点=" + F(_s4StartSpeed) + " km/h；全油门推行 0.5/1.0/1.5 s 车速=" + F(_s4v05) + "/" + F(_s4v10) + "/" + F(_s4v15)
            + " km/h（0.9 m/s² 预期 1.62/3.24/4.86；若吃油门会是 2.22/4.44/6.00）");
        Check("s4AutoPushTo6", _s4v26 >= 5.6f && _s4v26 <= 6.15f && _director.CurrentId == "S4",
            "2.6 s 车速=" + F(_s4v26) + " km/h section=" + _director.CurrentId + " z=" + F(_s4EndZ));
        Check("s4NoBatteryDrain", Mathf.Abs(_s4Bat1 - _s4Bat0) < 1e-6f && Mathf.Abs(_s4EndZ - 141.0f) > 1.5f,
            "battery " + F(_s4Bat0) + " → " + F(_s4Bat1) + " (Δ=" + F(_s4Bat1 - _s4Bat0) + ") 已行驶 " + F(_s4EndZ - 141.0f) + " m");
        Check("s4MotorIdle", _s4DriveLoad == 0f && _s4Throttle >= 0.99f,
            "throttleInput=" + F(_s4Throttle) + " driveLoad=" + F(_s4DriveLoad) + " (期望 输入 1 / 负载 0)");

        // 刹车可停
        _rider.SetAutoDrive(true, 0f, 1f, 0f);
        yield return 0.8f;
        _s4BrakeSpeed = _rider.SpeedKmh;
        Check("s4BrakeStops", _s4BrakeSpeed < 0.3f && _director.CurrentId == "S4", "满刹 0.8 s 后车速=" + F(_s4BrakeSpeed) + " km/h section=" + _director.CurrentId);

        // 松刹且不给油：自动推行重新起步
        _rider.SetAutoDrive(true, 0f, 0f, 0f);
        yield return 1.1f;
        _s4CoastSpeed = _rider.SpeedKmh;
        Check("s4AutoPushFromRest", _s4CoastSpeed >= 2.5f && _s4CoastSpeed <= 4.2f && _director.CurrentId == "S4",
            "松刹不给油 1.1 s 车速=" + F(_s4CoastSpeed) + " km/h（0.9 m/s² 预期 3.56） section=" + _director.CurrentId);

        // ---------- 3. S5 收窄 ----------
        yield return TeleportTo(4.4f, 177.0f, 0f, 0.25f); // S5：z 175.2–199.6
        RecordObs(4);
        Check("s5SectionAndLimit", _director.CurrentId == "S5" && Mathf.Abs(_director.LimitKmh - 10f) < 0.01f && !_director.Pushing && _director.Narrowed && Mathf.Abs(_director.EffectiveLimitKmh - 10f) < 0.01f,
            ObsLine(_obs[4]));
        Check("s5RuleInjected", _rider.lateralClampEnabled && Mathf.Abs(_rider.lateralMinX - 3.6f) < 0.01f && Mathf.Abs(_rider.lateralMaxX - 5.2f) < 0.01f && Mathf.Abs(_rider.sectionLimitKmh - 10f) < 0.01f && !_rider.PushMode,
            RiderLine());

        // S5 直线全油门 3 s：限速 10，不碰边
        _rider.SetAutoDrive(true, 1f, 0f, 0f);
        yield return 1.0f;
        yield return 1.0f;
        yield return 1.0f;
        _s5Speed = _rider.SpeedKmh;
        _s5X = _rider.transform.position.x;
        Check("s5SpeedCap10", _s5Speed >= 9.5f && _s5Speed <= 10.15f && Mathf.Abs(_s5X - 4.4f) < 0.05f && _director.CurrentId == "S5",
            "speedKmh=" + F(_s5Speed) + " x=" + F(_s5X) + " section=" + _director.CurrentId + " (期望 9.5–10.15 且 x≈4.4)");

        // S5 右边界：车头朝 +X，全油门 2.2 s
        yield return TeleportTo(4.4f, 188.0f, 90f, 0.25f);
        _rider.SetAutoDrive(true, 1f, 0f, 0f);
        yield return 2.2f;
        _s5RightX = _rider.transform.position.x;
        _s5RightSpeed = _rider.SpeedKmh;
        Check("s5ClampRightEdge", _s5RightX >= 5.18f && _s5RightX <= 5.23f && _s5RightSpeed <= 5.6f && _s5RightSpeed >= 4.8f && _director.CurrentId == "S5",
            "朝右全油门 2.2 s: x=" + F(_s5RightX) + " (钳在 5.2，采样含插值 ±3 cm) speedKmh=" + F(_s5RightSpeed) + " (碰边限速 5.4) section=" + _director.CurrentId);

        // S5 左边界：车头朝 -X，全油门 2.2 s
        yield return TeleportTo(4.4f, 190.0f, -90f, 0.25f);
        _rider.SetAutoDrive(true, 1f, 0f, 0f);
        yield return 2.2f;
        _s5LeftX = _rider.transform.position.x;
        _s5LeftSpeed = _rider.SpeedKmh;
        Check("s5ClampLeftEdge", _s5LeftX >= 3.57f && _s5LeftX <= 3.62f && _s5LeftSpeed <= 5.6f && _s5LeftSpeed >= 4.8f && _director.CurrentId == "S5",
            "朝左全油门 2.2 s: x=" + F(_s5LeftX) + " (钳在 3.6，采样含插值 ±3 cm) speedKmh=" + F(_s5LeftSpeed) + " (碰边限速 5.4) section=" + _director.CurrentId);

        // S5 进段即钳：传送进 S5 的 x=7.0（人行道）
        yield return TeleportTo(7.0f, 180.0f, 0f, 0.25f);
        _s5EntryX = _rider.transform.position.x;
        Check("s5EntryClamp", _director.CurrentId == "S5" && _s5EntryX >= 5.18f && _s5EntryX <= 5.22f,
            "S5 内传送到 x=7.0，0.25 s 后 x=" + F(_s5EntryX) + " section=" + _director.CurrentId);

        // 对照：S3 内 x=7.0 不钳制
        yield return TeleportTo(7.0f, 100.0f, 0f, 0.25f);
        _s3ControlX = _rider.transform.position.x;
        _s3ControlClamp = _rider.lateralClampEnabled;
        Check("s5ControlNotClampedInS3", _director.CurrentId == "S3" && !_s3ControlClamp && Mathf.Abs(_s3ControlX - 7.0f) < 0.02f,
            "S3 内传送到 x=7.0: section=" + _director.CurrentId + " lateralClampEnabled=" + _s3ControlClamp + " x=" + F(_s3ControlX));

        // ---------- 4. 自动跑测：起点 z=4 全油门骑到终点 ----------
        yield return TeleportTo(4.4f, 4.0f, 0f, 0.4f);
        _rider.ResetTrip();
        _routeTransitions.Clear();
        for (int i = 0; i < 5; i++) { _routeMaxSpeed[i] = 0f; _routeEnterBat[i] = float.NaN; _routeExitBat[i] = float.NaN; }
        _routeS4EntryTime = -1f;
        _routeS4EntrySpeed = 0f;
        _routeS4SettledSpeed = -1f;
        _routeOdoM = 0f;
        _routeEnterBat[0] = _rider.BatteryPercent;
        Debug.Log(Marker + " 自动跑测开始：section=" + _director.CurrentId + " z=" + F(_rider.transform.position.z) + " battery=" + F(_rider.BatteryPercent));
        _routeStartTime = Time.time;
        _routeTracking = true;
        _rider.SetAutoDrive(true, 1f, 0f, 0f);

        while (Time.time - _routeStartTime < 110f)
        {
            if (_director.CurrentId == "S5" && _rider.transform.position.z >= 199.0f)
            {
                _routeCompleted = true;
                break;
            }
            int idx = IndexOf(_director.CurrentId);
            float sp = _rider.SpeedKmh;
            if (idx >= 0 && sp > _routeMaxSpeed[idx]) _routeMaxSpeed[idx] = sp;
            if (idx == 3 && _routeS4EntryTime > 0f && _routeS4SettledSpeed < 0f && Time.time - _routeS4EntryTime >= 1.8f)
            {
                _routeS4SettledSpeed = sp;
            }
            yield return null;
        }
        _routeDuration = Time.time - _routeStartTime;
        _routeEndZ = _rider.transform.position.z;
        _routeOdoM = _rider.DistanceMeters;
        _routeTracking = false;
        _rider.SetAutoDrive(false, 0f, 1f, 0f);
        Debug.Log(Marker + " 自动跑测结束：completed=" + _routeCompleted + " 用时=" + F(_routeDuration) + " s z=" + F(_routeEndZ)
            + " 序列=" + SequenceString() + " 最高车速=" + MaxSpeedString());

        StringBuilder seq = new StringBuilder("S1");
        for (int i = 0; i < _routeTransitions.Count; i++) seq.Append('>').Append(_routeTransitions[i].id);
        Check("routeCompleted", _routeCompleted, "到达 z=" + F(_routeEndZ) + " 用时 " + F(_routeDuration) + " s（上限 110 s）");
        Check("routeSequenceAllFive", seq.ToString() == "S1>S2>S3>S4>S5", "序列=" + seq);

        float m1 = _routeMaxSpeed[0], m2 = _routeMaxSpeed[1], m3 = _routeMaxSpeed[2], m4 = _routeMaxSpeed[3], m5 = _routeMaxSpeed[4];
        bool limitsOk = m1 > 8.0f && m1 <= 10.15f && m2 >= 20.0f && m2 <= 25.15f && m3 >= 20.0f && m3 <= 25.15f && m5 >= 8.0f && m5 <= 10.15f;
        Check("routeLimitsRespected", limitsOk,
            "各段最高车速 S1=" + F(m1) + " S2=" + F(m2) + " S3=" + F(m3) + " S4=" + F(m4) + " S5=" + F(m5) + " km/h（期望 S1≤10.15, S2/S3≤25.15, S5≤10.15）");

        bool decayOk = _routeS4EntrySpeed >= 20f && _routeS4SettledSpeed >= 5.2f && _routeS4SettledSpeed <= 6.1f;
        Check("routeS4OverspeedDecay", decayOk,
            "进 S4 瞬间=" + F(_routeS4EntrySpeed) + " km/h，1.8 s 后=" + F(_routeS4SettledSpeed) + " km/h（期望 进段≥20 → 回落 5.2–6.1）");

        float s4Delta = _routeExitBat[3] - _routeEnterBat[3];
        float s2Delta = _routeExitBat[1] - _routeEnterBat[1];
        float s3Delta = _routeExitBat[2] - _routeEnterBat[2];
        bool batOk = !float.IsNaN(_routeExitBat[3]) && Mathf.Abs(s4Delta) < 1e-6f && s2Delta < -0.01f && s3Delta < -0.01f;
        Check("routeS4NoBatteryDrain", batOk,
            "S4 电量 Δ=" + F(s4Delta) + "（期望 0）；对照 S2 Δ=" + F(s2Delta) + "、S3 Δ=" + F(s3Delta) + "（期望 < 0）");

        // 里程口径（2026-12-18 修）：DistanceMeters 改为按刚体真实位移累计（旧口径用内部车速积分，
        // 被 AI 车流顶住原地空转时会虚增几十米，并让 M0 终点结算提前误触发）。
        float travelM = _routeEndZ - 4.0f;
        Check("routeOdometerRealDisplacement", Mathf.Abs(_routeOdoM - travelM) <= 3.0f,
            "DistanceMeters=" + F(_routeOdoM) + " m，起点 z=4 → 终点 z=" + F(_routeEndZ) + " 位移 " + F(travelM) + " m（容差 ±3 m）");

        yield return 0.2f;
        Stage = "stopping";
        StageStart = EditorApplication.timeSinceStartup;
        EditorApplication.isPlaying = false;
    }

    private static float TeleportTo(float x, float z, float yawDeg, float settle)
    {
        _rider.SetAutoDrive(false, 0f, 0f, 0f);
        _rider.Teleport(new Vector3(x, 0f, z), Quaternion.Euler(0f, yawDeg, 0f));
        return settle;
    }

    private static void RecordObs(int index)
    {
        SectionObs o = _obs[index];
        o.obsId = _director.CurrentId;
        o.obsLimitKmh = _director.LimitKmh;
        o.obsEffectiveLimitKmh = _director.EffectiveLimitKmh;
        o.obsPush = _director.Pushing;
        o.obsNarrow = _director.Narrowed;
        o.obsWorldZ = _rider.transform.position.z;
        o.obsRouteM = _director.RouteDistanceM;
        o.obsSpeedKmh = _rider.SpeedKmh;
        o.riderSectionLimitKmh = _rider.sectionLimitKmh;
        o.riderPushMode = _rider.PushMode;
        o.riderSuppressDrain = _rider.suppressBatteryDrain;
        o.riderLateralClamp = _rider.lateralClampEnabled;
        o.riderLateralMinX = _rider.lateralMinX;
        o.riderLateralMaxX = _rider.lateralMaxX;
    }

    private static string ObsLine(SectionObs o)
    {
        return "expected " + o.id + " limit=" + F(o.limitKmh) + " push=" + o.push + " narrow=" + o.narrow
            + " | observed " + o.obsId + " limit=" + F(o.obsLimitKmh) + " effective=" + F(o.obsEffectiveLimitKmh)
            + " push=" + o.obsPush + " narrow=" + o.obsNarrow
            + " z=" + F(o.obsWorldZ) + " routeM=" + F(o.obsRouteM);
    }

    private static string RiderLine()
    {
        return "rider: sectionLimitKmh=" + F(_rider.sectionLimitKmh) + " effectiveMax=" + F(_rider.EffectiveMaxSpeedKmh)
            + " pushMode=" + _rider.PushMode + " suppressBatteryDrain=" + _rider.suppressBatteryDrain
            + " lateralClamp=" + _rider.lateralClampEnabled + " [" + F(_rider.lateralMinX) + ", " + F(_rider.lateralMaxX) + "]";
    }

    private static int IndexOf(string id)
    {
        if (_director == null) return -1;
        for (int i = 0; i < _director.Sections.Count; i++)
        {
            if (_director.Sections[i].Id == id) return i;
        }
        return -1;
    }

    private static string SequenceString()
    {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < _routeTransitions.Count; i++)
        {
            if (i > 0) sb.Append('>');
            sb.Append(_routeTransitions[i].id);
        }
        return sb.ToString();
    }

    private static string MaxSpeedString()
    {
        return "S1=" + F(_routeMaxSpeed[0]) + " S2=" + F(_routeMaxSpeed[1]) + " S3=" + F(_routeMaxSpeed[2])
            + " S4=" + F(_routeMaxSpeed[3]) + " S5=" + F(_routeMaxSpeed[4]);
    }

    private static void OnSectionChanged(SectionDef prev, SectionDef next, float entrySpeedKmh)
    {
        if (!_routeTracking || _rider == null) return;
        Transition t = new Transition();
        t.prev = prev != null ? prev.Id : string.Empty;
        t.id = next != null ? next.Id : string.Empty;
        t.atSec = Time.time - _routeStartTime;
        t.z = _rider.transform.position.z;
        t.routeM = _director != null ? _director.RouteDistanceM : 0f;
        t.speedKmh = entrySpeedKmh;
        t.batteryPercent = _rider.BatteryPercent;
        _routeTransitions.Add(t);
        int pi = IndexOf(t.prev);
        int ni = IndexOf(t.id);
        if (pi >= 0) _routeExitBat[pi] = t.batteryPercent;
        if (ni >= 0) _routeEnterBat[ni] = t.batteryPercent;
        if (t.id == "S4")
        {
            _routeS4EntryTime = Time.time;
            _routeS4EntrySpeed = entrySpeedKmh;
            _routeS4SettledSpeed = -1f;
        }
        Debug.Log(Marker + " 切段 " + t.prev + "→" + t.id + " @" + F(t.atSec) + " s z=" + F(t.z) + " routeM=" + F(t.routeM)
            + " speedKmh=" + F(t.speedKmh) + " battery=" + F(t.batteryPercent));
    }

    // ================= 检查与收尾 =================

    private static void Check(string key, bool ok, string detail)
    {
        if (!_checkMap.ContainsKey(key)) _checkOrder.Add(key);
        _checkMap[key] = ok;
        _checkDetails[key] = detail;
        Debug.Log(Marker + " " + (ok ? "PASS" : "FAIL") + " " + key + " | " + detail);
    }

    private static bool AllPassed()
    {
        if (_checkOrder.Count == 0) return false;
        for (int i = 0; i < _checkOrder.Count; i++)
        {
            if (!_checkMap[_checkOrder[i]]) return false;
        }
        return true;
    }

    private static string F(float v)
    {
        return v.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static void FinishFlow()
    {
        Stage = "stopping";
        StageStart = EditorApplication.timeSinceStartup;
        bool ok = AllPassed() && _checkOrder.Count > 0;
        WriteResult(ok, null);
    }

    private static void WriteResult(bool pass, string error)
    {
        if (SessionState.GetBool(DoneKey, false)) return;
        SessionState.SetBool(DoneKey, true);

        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("WinSectionProbe（编辑器 Play 自动跑测：M0Demo 200 m 路段经 worlds.m0demo 映射 800 m 路线）"));
        root.Set("generatedAt", JsonValue.String(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("scene", JsonValue.String(ScenePath));
        root.Set("sourceOfTruth", JsonValue.String("game/Assets/Config/Rules/sections.json（数值抄自 web/play/src/sim.js SECTIONS / ROUTE / step）"));
        root.Set("loadStatus", JsonValue.String(_loadStatus ?? string.Empty));
        root.Set("world", JsonValue.String(_worldKey ?? string.Empty));
        root.Set("routeScale", JsonValue.Number(_routeScale));
        root.Set("pass", JsonValue.Bool(pass));
        if (!string.IsNullOrEmpty(error)) root.Set("error", JsonValue.String(error));

        JsonValue checks = JsonValue.NewObject();
        JsonValue details = JsonValue.NewObject();
        for (int i = 0; i < _checkOrder.Count; i++)
        {
            string key = _checkOrder[i];
            checks.Set(key, JsonValue.Bool(_checkMap[key]));
            details.Set(key, JsonValue.String(_checkDetails[key] ?? string.Empty));
        }
        root.Set("checks", checks);
        root.Set("checkDetails", details);

        JsonValue secArr = JsonValue.NewArray();
        for (int i = 0; i < _obs.Count; i++)
        {
            SectionObs o = _obs[i];
            JsonValue s = JsonValue.NewObject();
            s.Set("id", JsonValue.String(o.id));
            s.Set("name", JsonValue.String(o.name));
            s.Set("startM", JsonValue.Number(o.startM));
            s.Set("endM", JsonValue.Number(o.endM));
            s.Set("limitKmh", JsonValue.Number(o.limitKmh));
            s.Set("push", JsonValue.Bool(o.push));
            s.Set("narrow", JsonValue.Bool(o.narrow));
            s.Set("worldZStart", JsonValue.Number(o.worldZStart));
            s.Set("worldZEnd", JsonValue.Number(o.worldZEnd));
            s.Set("observedId", JsonValue.String(o.obsId));
            s.Set("observedLimitKmh", JsonValue.Number(o.obsLimitKmh));
            s.Set("observedEffectiveLimitKmh", JsonValue.Number(o.obsEffectiveLimitKmh));
            s.Set("observedPush", JsonValue.Bool(o.obsPush));
            s.Set("observedNarrow", JsonValue.Bool(o.obsNarrow));
            s.Set("observedWorldZ", JsonValue.Number(o.obsWorldZ));
            s.Set("observedRouteM", JsonValue.Number(o.obsRouteM));
            s.Set("riderSectionLimitKmh", JsonValue.Number(o.riderSectionLimitKmh));
            s.Set("riderPushMode", JsonValue.Bool(o.riderPushMode));
            s.Set("riderSuppressBatteryDrain", JsonValue.Bool(o.riderSuppressDrain));
            s.Set("riderLateralClampEnabled", JsonValue.Bool(o.riderLateralClamp));
            s.Set("riderLateralMinX", JsonValue.Number(o.riderLateralMinX));
            s.Set("riderLateralMaxX", JsonValue.Number(o.riderLateralMaxX));
            secArr.Add(s);
        }
        root.Set("sections", secArr);

        JsonValue m = JsonValue.NewObject();
        m.Set("s1SpeedKmh", JsonValue.Number(_s1Speed));
        m.Set("s2SpeedKmh", JsonValue.Number(_s2Speed));
        m.Set("s3SpeedKmh", JsonValue.Number(_s3Speed));
        m.Set("s5SpeedKmh", JsonValue.Number(_s5Speed));
        m.Set("s5StraightX", JsonValue.Number(_s5X));
        m.Set("s4PushV05Kmh", JsonValue.Number(_s4v05));
        m.Set("s4PushStartSpeedKmh", JsonValue.Number(_s4StartSpeed));
        m.Set("s4PushV10Kmh", JsonValue.Number(_s4v10));
        m.Set("s4PushV15Kmh", JsonValue.Number(_s4v15));
        m.Set("s4PushV26Kmh", JsonValue.Number(_s4v26));
        m.Set("s4BatteryBefore", JsonValue.Number(_s4Bat0));
        m.Set("s4BatteryAfter", JsonValue.Number(_s4Bat1));
        m.Set("s4BatteryDelta", JsonValue.Number(_s4Bat1 - _s4Bat0));
        m.Set("s4TravelM", JsonValue.Number(_s4EndZ - 141.0f));
        m.Set("s4ThrottleInput", JsonValue.Number(_s4Throttle));
        m.Set("s4DriveLoad", JsonValue.Number(_s4DriveLoad));
        m.Set("s4BrakeSpeedKmh", JsonValue.Number(_s4BrakeSpeed));
        m.Set("s4CoastSpeedKmh", JsonValue.Number(_s4CoastSpeed));
        m.Set("s5ClampRightX", JsonValue.Number(_s5RightX));
        m.Set("s5ClampRightSpeedKmh", JsonValue.Number(_s5RightSpeed));
        m.Set("s5ClampLeftX", JsonValue.Number(_s5LeftX));
        m.Set("s5ClampLeftSpeedKmh", JsonValue.Number(_s5LeftSpeed));
        m.Set("s5EntryClampX", JsonValue.Number(_s5EntryX));
        m.Set("s3ControlX", JsonValue.Number(_s3ControlX));
        m.Set("s3ControlClampEnabled", JsonValue.Bool(_s3ControlClamp));
        root.Set("measurements", m);

        JsonValue run = JsonValue.NewObject();
        run.Set("completed", JsonValue.Bool(_routeCompleted));
        run.Set("durationSeconds", JsonValue.Number(_routeDuration));
        run.Set("endZ", JsonValue.Number(_routeEndZ));
        run.Set("odometerM", JsonValue.Number(_routeOdoM));
        run.Set("travelM", JsonValue.Number(_routeEndZ - 4.0f));
        run.Set("s4EntrySpeedKmh", JsonValue.Number(_routeS4EntrySpeed));
        run.Set("s4SettledSpeedKmh", JsonValue.Number(_routeS4SettledSpeed));
        JsonValue maxSpeed = JsonValue.NewObject();
        JsonValue enterBat = JsonValue.NewObject();
        JsonValue exitBat = JsonValue.NewObject();
        for (int i = 0; i < _obs.Count && i < 5; i++)
        {
            maxSpeed.Set(_obs[i].id, JsonValue.Number(_routeMaxSpeed[i]));
            if (!float.IsNaN(_routeEnterBat[i])) enterBat.Set(_obs[i].id, JsonValue.Number(_routeEnterBat[i]));
            if (!float.IsNaN(_routeExitBat[i])) exitBat.Set(_obs[i].id, JsonValue.Number(_routeExitBat[i]));
        }
        run.Set("maxSpeedKmhBySection", maxSpeed);
        run.Set("batteryEnterBySection", enterBat);
        run.Set("batteryExitBySection", exitBat);
        JsonValue trans = JsonValue.NewArray();
        for (int i = 0; i < _routeTransitions.Count; i++)
        {
            Transition t = _routeTransitions[i];
            JsonValue tj = JsonValue.NewObject();
            tj.Set("prev", JsonValue.String(t.prev));
            tj.Set("id", JsonValue.String(t.id));
            tj.Set("atSeconds", JsonValue.Number(t.atSec));
            tj.Set("worldZ", JsonValue.Number(t.z));
            tj.Set("routeM", JsonValue.Number(t.routeM));
            tj.Set("entrySpeedKmh", JsonValue.Number(t.speedKmh));
            tj.Set("batteryPercent", JsonValue.Number(t.batteryPercent));
            trans.Add(tj);
        }
        run.Set("transitions", trans);
        root.Set("routeRun", run);

        try
        {
            Directory.CreateDirectory(OutDir);
            File.WriteAllText(OutJsonPath, root.ToJson(), new UTF8Encoding(false));
            Debug.Log(Marker + " 结果已写入 " + OutJsonPath + " pass=" + pass);
        }
        catch (Exception ex)
        {
            Debug.LogError(Marker + " 结果写入失败：" + ex.Message);
            pass = false;
        }

        Stage = "done";
        SessionState.SetString(StageKey, "done");
        Debug.Log(Marker + " 结束：pass=" + pass + " checks=" + _checkOrder.Count + " failed=" + CountFailed());
        EditorApplication.Exit(pass ? 0 : 1);
    }

    private static int CountFailed()
    {
        int n = 0;
        for (int i = 0; i < _checkOrder.Count; i++)
        {
            if (!_checkMap[_checkOrder[i]]) n++;
        }
        return n;
    }
}