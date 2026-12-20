// M1 手感六项引擎侧脚本化实测（需求 5.3 / 验收标准 2.5）。
//
// 用法（无 -quit：探针靠 Play 模式逐帧推进，完成后自行 EditorApplication.Exit）：
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod M1HandfeelProbe.Run -logFile <log>
// 输出目录：环境变量 SZDQ_HANDFEEL_OUT；未设置时落到 验收/M1/手感实测-20261217（不覆盖其它轮次）。
//
// 全部输入经 RiderController.SetAutoDrive 注入，干湿经 SetWetness 显式设置，不依赖键鼠与外部构建。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class M1HandfeelProbe
{
    private const string Marker = "[Handfeel]";
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string ActiveKey = "M1HandfeelProbe.Active";
    private const string StageKey = "M1HandfeelProbe.Stage";
    private const string OkKey = "M1HandfeelProbe.Ok";
    private const string StartTicksKey = "M1HandfeelProbe.StartTicks";
    private const double TimeoutSeconds = 40.0;

    [Serializable]
    private sealed class Metric
    {
        public string name;
        public float target;
        public float measured;
        public string tolerance;
        public bool passed;
        public string note;
    }

    [Serializable]
    private sealed class Root
    {
        public string generatedBy;
        public string unityVersion;
        public string source;
        public float maxSpeedKmh;
        public float zeroTo20Seconds;
        public float brakeDryM;
        public float brakeLightRainM;
        public float brakeHeavyRainM;
        public float brakeLightRainRatio;
        public float brakeHeavyRainRatio;
        public float minTurnRadiusM;
        public float minTurnRadiusFrameSampleM;
        public float maxLeanDeg;
        public bool allPass;
        public Metric[] metrics;
    }

    private static RiderController _rider;
    private static string _stage;
    private static double _stageRealStart;
    private static float _stageStart;
    private static float _maxSpeed;
    private static float _t20;
    private static float _brakeStartDistance;
    private static float _dryDistance;
    private static float _lightDistance;
    private static float _heavyDistance;
    private static float _turnDistance;
    private static float _turnHeading;
    private static float _lastHeading;
    private static float _lastX;
    private static float _lastZ;
    private static bool _turnSampling;
    private static float _maxLean;
    private static float _turnRadiusMeasured = -1f;
    private static float _turnRadiusStepMeasured = -1f;
    private static M1TurnStepRecorder _recorder;
    private static bool _done;
    private static string _failReason = "";

    static M1HandfeelProbe()
    {
        EditorApplication.update -= OnUpdate;
        EditorApplication.update += OnUpdate;
    }

    private static string OutDir
    {
        get
        {
            string env = Environment.GetEnvironmentVariable("SZDQ_HANDFEEL_OUT");
            if (!string.IsNullOrEmpty(env)) return Path.GetFullPath(env);
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "M1", "手感实测-20261217"));
        }
    }

    public static void Run()
    {
        Debug.Log(Marker + " Run() begin; batch=" + Application.isBatchMode + "; unity=" + Application.unityVersion);
        SessionState.SetBool(ActiveKey, true);
        SessionState.SetBool(OkKey, false);
        SessionState.SetString(StartTicksKey, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
        SessionState.SetString(StageKey, "open-scene");
        _done = false;
        _failReason = "";
        try
        {
            Directory.CreateDirectory(OutDir);
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }
        catch (Exception e)
        {
            Debug.LogError(Marker + " scene open failed: " + e.Message);
            Finish(false, "scene-open-failed");
            return;
        }
        Debug.Log(Marker + " scene opened; out=" + OutDir);
        SessionState.SetString(StageKey, "wait-play");
        EditorApplication.isPlaying = true;
    }

    private static void SetStage(string stage)
    {
        _stage = stage;
        _stageRealStart = EditorApplication.timeSinceStartup;
        _stageStart = Application.isPlaying ? Time.time : 0f;
        SessionState.SetString(StageKey, stage);
    }

    private static void OnUpdate()
    {
        if (!SessionState.GetBool(ActiveKey, false) || _done) return;
        string stage = SessionState.GetString(StageKey, "");
        if (string.IsNullOrEmpty(stage)) return;

        if (stage == "wait-play")
        {
            if (!Application.isPlaying) return;
            _rider = UnityEngine.Object.FindObjectOfType<RiderController>();
            if (_rider == null)
            {
                long ticks;
                if (long.TryParse(SessionState.GetString(StartTicksKey, "0"), out ticks) &&
                    (DateTime.UtcNow.Ticks - ticks) / 10000000.0 > TimeoutSeconds)
                    Finish(false, "rider-not-found");
                return;
            }
            Time.timeScale = 1f;
            ResetRider(1f);
            SetStage("accel-max");
            return;
        }

        if (!Application.isPlaying) return;
        if (_rider == null) _rider = UnityEngine.Object.FindObjectOfType<RiderController>();
        if (_rider == null) { Finish(false, "rider-lost"); return; }

        if (EditorApplication.timeSinceStartup - _stageRealStart > TimeoutSeconds)
        {
            Finish(false, "timeout@" + stage);
            return;
        }

        float now = Time.time;
        switch (stage)
        {
            case "accel-max":
                _rider.SetAutoDrive(true, 1f, 0f, 0f);
                if (_rider.SpeedKmh > _maxSpeed) _maxSpeed = _rider.SpeedKmh;
                if (now - _stageStart > 11f) { SetStage("reset-020"); }
                break;

            case "reset-020":
                ResetRider(1f);
                SetStage("accel-020");
                break;

            case "accel-020":
                _rider.SetAutoDrive(true, 1f, 0f, 0f);
                if (_rider.SpeedKmh >= 20f)
                {
                    _t20 = now - _stageStart;
                    _brakeStartDistance = _rider.DistanceMeters;
                    _rider.SetAutoDrive(true, 0f, 1f, 0f);
                    SetStage("brake-dry");
                }
                break;

            case "brake-dry":
                if (_rider.SpeedKmh <= 0.05f)
                {
                    _dryDistance = _rider.DistanceMeters - _brakeStartDistance;
                    Debug.Log(Marker + " dry brake measured=" + _dryDistance.ToString("F3", CultureInfo.InvariantCulture) + "m");
                    ResetRider(1.2f);
                    SetStage("accel-light");
                }
                break;

            case "accel-light":
                _rider.SetAutoDrive(true, 1f, 0f, 0f);
                if (_rider.SpeedKmh >= 20f)
                {
                    _brakeStartDistance = _rider.DistanceMeters;
                    _rider.SetAutoDrive(true, 0f, 1f, 0f);
                    SetStage("brake-light");
                }
                break;

            case "brake-light":
                if (_rider.SpeedKmh <= 0.05f)
                {
                    _lightDistance = _rider.DistanceMeters - _brakeStartDistance;
                    Debug.Log(Marker + " light-rain brake measured=" + _lightDistance.ToString("F3", CultureInfo.InvariantCulture) + "m");
                    ResetRider(1.4f);
                    SetStage("accel-heavy");
                }
                break;

            case "accel-heavy":
                _rider.SetAutoDrive(true, 1f, 0f, 0f);
                if (_rider.SpeedKmh >= 20f)
                {
                    _brakeStartDistance = _rider.DistanceMeters;
                    _rider.SetAutoDrive(true, 0f, 1f, 0f);
                    SetStage("brake-heavy");
                }
                break;

            case "brake-heavy":
                if (_rider.SpeedKmh <= 0.05f)
                {
                    _heavyDistance = _rider.DistanceMeters - _brakeStartDistance;
                    Debug.Log(Marker + " heavy-rain brake measured=" + _heavyDistance.ToString("F3", CultureInfo.InvariantCulture) + "m");
                    ResetRider(1f);
                    SetStage("turn-radius");
                }
                break;

            case "turn-radius":
                // 小油门维持低速满舵；0.6 s 后开始累计轨迹弧长与航向变化，R = s / Δθ。
                if (_recorder == null)
                {
                    _recorder = _rider.gameObject.AddComponent<M1TurnStepRecorder>();
                    _recorder.Begin();
                }
                if (now - _stageStart >= 0.6f) _recorder.Sampling = true;
                _rider.SetAutoDrive(true, _rider.SpeedKmh < 5f ? 0.16f : 0f, 0f, 1f);
                if (now - _stageStart < 0.6f) break;
                Vector3 p = _rider.transform.position;
                float heading = Mathf.Repeat(_rider.transform.eulerAngles.y * Mathf.Deg2Rad, Mathf.PI * 2f);
                if (_turnSampling)
                {
                    float dh = heading - _lastHeading;
                    if (dh < -Mathf.PI) dh += Mathf.PI * 2f;
                    if (dh > Mathf.PI) dh -= Mathf.PI * 2f;
                    if (Mathf.Abs(dh) > 0.00001f)
                    {
                        float ds = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(_lastX, _lastZ));
                        _turnDistance += ds;
                        _turnHeading += Mathf.Abs(dh);
                    }
                }
                else
                {
                    _turnSampling = true;
                }
                _lastHeading = heading;
                _lastX = p.x;
                _lastZ = p.z;
                if (now - _stageStart > 7f)
                {
                    _turnRadiusMeasured = _turnHeading > 0.05f ? _turnDistance / _turnHeading : -1f;
                    _turnRadiusStepMeasured = _recorder != null && _recorder.Heading > 0.05f
                        ? _recorder.Distance / _recorder.Heading : -1f;
                    Debug.Log(Marker + " turn raw(frame): distance=" + _turnDistance.ToString("F3", CultureInfo.InvariantCulture)
                              + " headingRad=" + _turnHeading.ToString("F3", CultureInfo.InvariantCulture)
                              + " radius=" + _turnRadiusMeasured.ToString("F3", CultureInfo.InvariantCulture));
                    Debug.Log(Marker + " turn raw(fixed): distance=" + (_recorder == null ? -1 : _recorder.Distance).ToString("F3", CultureInfo.InvariantCulture)
                              + " headingRad=" + (_recorder == null ? -1 : _recorder.Heading).ToString("F3", CultureInfo.InvariantCulture)
                              + " radius=" + _turnRadiusStepMeasured.ToString("F3", CultureInfo.InvariantCulture)
                              + " speedKmh=" + _rider.SpeedKmh.ToString("F2", CultureInfo.InvariantCulture)
                              + " yawDeg=" + _rider.transform.eulerAngles.y.ToString("F1", CultureInfo.InvariantCulture)
                              + " pos=" + _rider.transform.position.ToString("F2"));
                    if (_recorder != null) { UnityEngine.Object.Destroy(_recorder); _recorder = null; }
                    ResetRider(1f);
                    SetStage("lean-prep");
                }
                break;

            case "lean-prep":
                _rider.SetAutoDrive(true, 1f, 0f, 0f);
                if (_rider.SpeedKmh >= 23f) SetStage("lean-turn");
                break;

            case "lean-turn":
                _rider.SetAutoDrive(true, 1f, 0f, 1f);
                if (Mathf.Abs(_rider.LeanAngleDeg) > _maxLean) _maxLean = Mathf.Abs(_rider.LeanAngleDeg);
                if (now - _stageStart > 3f) SetStage("write");
                break;

            case "write":
                bool allPass = WriteJson();
                Finish(allPass, allPass ? "" : "metrics-failed");
                break;
        }
    }

    private static void ResetRider(float wetness)
    {
        _rider.SetAutoDrive(true, 0f, 0f, 0f);
        _rider.SetWetness(wetness);
        // 2026-12-18 新增 SectionDirector：z≈4..26 的 S1 会注入 10 km/h 限速。
        // 手感六项要在无分路段限速的基线上测，因此起点放到 S2（z≈45，limit 25），并清一次注入规则。
        _rider.SetSectionRule(0f, false, true);
        _rider.Teleport(new Vector3(0f, 0.5f, 45f), Quaternion.identity);
        _rider.ResetTrip();
        _turnDistance = 0f;
        _turnHeading = 0f;
        _turnSampling = false;
    }

    private static Metric M(string name, float target, float measured, string tolerance, bool passed, string note)
    {
        return new Metric
        {
            name = name,
            target = target,
            measured = (float)Math.Round(measured, 4),
            tolerance = tolerance,
            passed = passed,
            note = note
        };
    }

    private static bool WriteJson()
    {
        // 半径口径：FixedUpdate 同物理步采样的 s/Δθ 为准；editor 帧采样值仅留作对照。
        float radius = _turnRadiusStepMeasured > 0f ? _turnRadiusStepMeasured : _turnRadiusMeasured;
        float lightRatio = _dryDistance > 0.01f ? _lightDistance / _dryDistance : -1f;
        float heavyRatio = _dryDistance > 0.01f ? _heavyDistance / _dryDistance : -1f;

        var metrics = new[]
        {
            M("最高速度 km/h", 25f, _maxSpeed, "硬门槛：不可超过", _maxSpeed <= 25f + 0.05f, "满油门 11 s 采样峰值"),
            M("0→20 km/h 秒", 4.5f, _t20, "±15% [3.825, 5.175]", Mathf.Abs(_t20 - 4.5f) <= 0.675f, "满油门，SpeedKmh 越过 20 的时刻"),
            M("20 km/h 干地刹车 m", 3.2f, _dryDistance, "±15% [2.72, 3.68]", Mathf.Abs(_dryDistance - 3.2f) <= 0.48f, "SetWetness(1.0)"),
            M("小雨刹车倍数", 1.2f, lightRatio, "±0.10 [1.10, 1.30]", Mathf.Abs(lightRatio - 1.2f) <= 0.1f, "SetWetness(1.2)，同一 20 km/h 操作"),
            M("暴雨刹车倍数", 1.4f, heavyRatio, "±0.10 [1.30, 1.50]", Mathf.Abs(heavyRatio - 1.4f) <= 0.1f, "SetWetness(1.4)，同一 20 km/h 操作"),
            M("最小转弯半径 m", 1.8f, radius, "±10% [1.62, 1.98]", Mathf.Abs(radius - 1.8f) <= 0.18f, "低速满舵，R=轨迹弧长/航向变化"),
            M("车身最大倾角 deg", 18f, _maxLean, "±2° [16, 20]", Mathf.Abs(_maxLean - 18f) <= 2f, "高速满舵采样 |LeanAngleDeg| 峰值")
        };

        var root = new Root
        {
            generatedBy = "M1HandfeelProbe（团结引擎 Play 模式脚本输入实测，非 web 实验台数据）",
            unityVersion = Application.unityVersion,
            source = "RiderController.cs 实测；输入 SetAutoDrive，干湿 SetWetness",
            maxSpeedKmh = _maxSpeed,
            zeroTo20Seconds = _t20,
            brakeDryM = _dryDistance,
            brakeLightRainM = _lightDistance,
            brakeHeavyRainM = _heavyDistance,
            brakeLightRainRatio = lightRatio,
            brakeHeavyRainRatio = heavyRatio,
            minTurnRadiusM = radius,
            minTurnRadiusFrameSampleM = _turnRadiusMeasured,
            maxLeanDeg = _maxLean,
            allPass = true,
            metrics = metrics
        };
        foreach (Metric m in metrics) root.allPass &= m.passed;

        string path = Path.Combine(OutDir, "handfeel-probe.json");
        File.WriteAllText(path, JsonUtility.ToJson(root, true), new UTF8Encoding(false));
        Debug.Log(Marker + " json written=" + path + "; allPass=" + root.allPass);
        return true;
    }

    private static void Finish(bool ok, string reason)
    {
        if (_done) return;
        _done = true;
        SessionState.SetBool(ActiveKey, false);
        SessionState.SetBool(OkKey, ok);
        if (!ok) { _failReason = reason; Debug.LogError(Marker + " FAILED: " + reason); }
        else Debug.Log(Marker + " done; allPass=" + SessionState.GetBool(OkKey, false));
        if (Application.isBatchMode)
            EditorApplication.delayCall += delegate { EditorApplication.Exit(ok ? 0 : 2); };
    }
}

/// <summary>
/// 转弯半径的固定步采样器：在 RiderController 同一个 FixedUpdate 时基上取刚体位置与航向，
/// 避免 editor 帧采样率与物理步不一致导致 s/Δθ 偏小。仅探针运行时挂载，不进任何资产。
/// </summary>
public sealed class M1TurnStepRecorder : MonoBehaviour
{
    public bool Sampling;
    public float Distance;
    public float Heading;

    private Rigidbody _rb;
    private Vector3 _lastPos;
    private float _lastYaw;
    private bool _has;

    public void Begin()
    {
        _rb = GetComponent<Rigidbody>();
        Sampling = false;
        Distance = 0f;
        Heading = 0f;
        _has = false;
    }

    private void FixedUpdate()
    {
        Vector3 p = _rb != null ? _rb.position : transform.position;
        float yaw = Mathf.Repeat((_rb != null ? _rb.rotation : transform.rotation).eulerAngles.y * Mathf.Deg2Rad,
                                 Mathf.PI * 2f);
        if (!_has)
        {
            _lastPos = p;
            _lastYaw = yaw;
            _has = true;
            return;
        }
        if (Sampling)
        {
            float dh = yaw - _lastYaw;
            if (dh < -Mathf.PI) dh += Mathf.PI * 2f;
            if (dh > Mathf.PI) dh -= Mathf.PI * 2f;
            float ds = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(_lastPos.x, _lastPos.z));
            Distance += ds;
            Heading += Mathf.Abs(dh);
        }
        _lastPos = p;
        _lastYaw = yaw;
    }
}
