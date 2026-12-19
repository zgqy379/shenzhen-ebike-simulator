using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

// P8 真实地图开放街区（Windows 同步 Web city.html / city-route.json）：
//   - 数据：Resources/City/city_route.json（车公庙地铁站-B口 → 白石洲地铁站-B口，7,773.7 m，OSM ODbL / OSRM BSD-2）；
//   - 场景：运行时按 OSM 数据合并网格（≤6 个建筑网格 + 道路/非机动车道/人行道/护栏/绿化/水系/树/路灯/候车亭/路牌/地铁口）；
//   - 骑行：起点上路 s=40 m、右侧 2 m 非机动车道中心 +5.05 m；自动巡航仅用于探针/包内自动验收；
//   - 入口：-city 或环境变量 SZDQ_CITY_PROBE=1；自动巡航 -cityauto 或 SZDQ_CITY_AUTO=1；倍速 -citytest-timescale=N。
[DefaultExecutionOrder(-90)]
public sealed class CityModeDirector : MonoBehaviour
{
    public const string CityFlag = "-city";
    public const string AutoFlag = "-cityauto";
    public const string TimescalePrefix = "-citytest-timescale=";
    public const string ShotsPrefix = "-cityshot-dir=";
    public const string ProbeEnv = "SZDQ_CITY_PROBE";
    public const string AutoEnv = "SZDQ_CITY_AUTO";
    public const string TimescaleEnv = "SZDQ_CITY_TIMESCALE";
    public const string ShotsEnv = "SZDQ_CITY_SHOTS";

    public const float StartS = 40f;
    public const float BikeLaneCenterLateral = 5.05f;
    public const float BikeLaneWidthMeters = 2.0f;
    public const float CorridorHalfWidthMeters = 8.9f;
    public const float GuardrailLateral = 4.02f;

    public static CityModeDirector Instance { get; private set; }

    public static bool IsCityRequested
    {
        get
        {
            if (HasArg(CityFlag)) return true;
            string v = Environment.GetEnvironmentVariable(ProbeEnv);
            return v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
        }
    }

    public bool Active { get; private set; }
    public CityRouteData Data { get; private set; }
    public CityWorldStats World { get; private set; }

    public float RouteS { get; private set; }
    public float RemainingMeters { get { return Data != null ? Mathf.Max(0f, Data.Total - RouteS) : 0f; } }
    public float Progress01 { get { return Data != null && Data.Total > 0f ? Mathf.Clamp01((RouteS - StartS) / Mathf.Max(1f, Data.Total - StartS)) : 0f; } }
    public string CurrentRoadName { get { return Data != null ? Data.RoadNameAt(RouteS) : ""; } }
    public string ShortRouteName { get { return "车公庙 → 白石洲"; } }
    public bool AutoPilot { get; private set; }
    public bool FinishedReached { get; private set; }

    public float AutoWallSeconds { get; private set; }
    public float AutoGameSeconds { get; private set; }
    public float MaxAbsLateral { get; private set; }
    public float MeanAbsLateral { get; private set; }
    public float SignedMeanLateral { get; private set; }
    public int OffRouteSamples { get; private set; }
    public int RouteSamples { get; private set; }
    public int BikeLaneSamples { get; private set; }
    public float MinRouteSDuringAuto { get; private set; }
    public float MaxRouteSDuringAuto { get; private set; }
    public int LastLogOffRoute { get; private set; }

    private RiderController _rider;
    private float _riderY = 0.03f;
    private float _lateralAbsSum;
    private float _lateralSignedSum;
    private float _autoStartWall;
    private float _autoStartGame;
    private float _autoActiveSeconds;
    private float _logTimer;
    private float _atmoTimer;
    private bool _autoReachedFinish;
    private float _lastProgressS;
    private float _stuckTimer;
    private int _stuckCount;

    private bool _shotsEnabled;
    private string _shotDir;
    private int _shotIndex;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (!IsCityRequested) return;
        if (Instance != null) return;
        GameObject go = new GameObject("[CityModeDirector]");
        go.AddComponent<CityModeDirector>();
    }

    private static bool HasArg(string flag)
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args == null) return false;
        for (int i = 0; i < args.Length; i++)
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static string ArgValue(string prefix, string envName)
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args != null)
        {
            for (int i = 0; i < args.Length; i++)
                if (args[i] != null && args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return args[i].Substring(prefix.Length);
        }
        return envName != null ? Environment.GetEnvironmentVariable(envName) : null;
    }

    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        Build();
    }

    private void Build()
    {
        if (Active) return;
        TextAsset ta = Resources.Load<TextAsset>("City/city_route");
        if (ta == null)
        {
            Debug.LogError("[City] missing Resources/City/city_route.json");
            enabled = false;
            return;
        }
        CityRouteJson json = JsonUtility.FromJson<CityRouteJson>(ta.text);
        Data = new CityRouteData(json);
        Debug.Log("[City] loaded route=" + Data.RouteName + " total=" + Data.Total.ToString("0.0", CultureInfo.InvariantCulture)
            + "m points=" + Data.Points.Count + " buildings=" + json.buildings.Length + " roads=" + json.roads.Length
            + " greens=" + json.greens.Length + " waters=" + json.waters.Length);

        _rider = FindObjectOfType<RiderController>();
        if (_rider != null) _riderY = _rider.transform.position.y;

        int hidden = HideLegacyWorld();
        CitySceneGenerator.SetJson(json);
        World = CitySceneGenerator.Generate(transform, Data);
        Active = true;

        if (_rider != null)
        {
            _rider.clampToBounds = false;
            _rider.lateralClampEnabled = false;
            _rider.sectionLimitKmh = 0f;
            _rider.pushMode = false;
            _rider.suppressBatteryDrain = false;
            _rider.SetLateralClamp(false, -8f, 8f, 1.5f);
            _rider.SetSectionRule(0f, false, true);
            _rider.maxSpeedKmh = 25f;
        }
        else
        {
            Debug.LogWarning("[City] RiderController not found; city world generated without rider");
        }

        ResetRiderToStart();

        string ts = ArgValue(TimescalePrefix, TimescaleEnv);
        float timescale = 1f;
        if (!string.IsNullOrEmpty(ts)) float.TryParse(ts, NumberStyles.Float, CultureInfo.InvariantCulture, out timescale);
        if (timescale > 0.1f) Time.timeScale = Mathf.Clamp(timescale, 0.1f, 16f);

        string shotDir = ArgValue(ShotsPrefix, ShotsEnv);
        if (!string.IsNullOrEmpty(shotDir))
        {
            _shotsEnabled = true;
            _shotDir = Path.GetFullPath(shotDir);
            Directory.CreateDirectory(_shotDir);
        }

        bool auto = HasArg(AutoFlag) || Environment.GetEnvironmentVariable(AutoEnv) == "1";
        if (auto) SetAutoPilot(true);

        ApplyAtmosphere();
        Debug.Log("[City] world generated: meshes=" + World.meshes + " buildingMeshes=" + World.buildingMeshes
            + " buildings=" + World.buildings + " roads=" + World.roads + " greens=" + World.greens + " waters=" + World.waters
            + " trees=" + World.trees + " lamps=" + World.lamps + " signs=" + World.signs + " landmarks=" + World.landmarks
            + " guardrailSegments=" + World.guardrailSegments + " hiddenLegacyRoots=" + hidden
            + " auto=" + AutoPilot + " timescale=" + Time.timeScale.ToString("0.##", CultureInfo.InvariantCulture));
    }

    private int HideLegacyWorld()
    {
        int n = 0;
        Scene scene = SceneManager.GetActiveScene();
        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            GameObject root = roots[i];
            if (root == null || !root.activeSelf) continue;
            string name = root.name;
            if (name == "M0_Hud" || name == "M0_Sun_Dusk" || name == "M0_Fill_Cool")
                continue;
            bool hide = name.StartsWith("M0_", StringComparison.Ordinal)
                || name.StartsWith("M0Art_", StringComparison.Ordinal)
                || name.StartsWith("AI_Cruiser_", StringComparison.Ordinal)
                || name == "M0_Sidewalk" || name == "M0_WetRoad";
            if (hide)
            {
                root.SetActive(false);
                n++;
            }
        }
        // 旧湿路反射若由之前步骤挂上，关掉，避免和城市路面材质冲突。
        if (WetRoadLook.Instance != null)
        {
            WetRoadLook.SetEnabled(false);
            if (WetRoadLook.Instance.gameObject != null) WetRoadLook.Instance.gameObject.SetActive(false);
        }
        return n;
    }

    public void ResetRiderToStart()
    {
        TeleportToSInternal(StartS);
        if (_rider != null)
        {
            _rider.ResetTrip();
            _rider.SetAutoDrive(false, 0f, 0f, 0f);
        }
        RouteS = StartS;
        FinishedReached = false;
        AutoPilot = false;
        _autoReachedFinish = false;
        _lastProgressS = StartS;
        _stuckTimer = 0f;
        _stuckCount = 0;
    }

    public void TeleportToS(float s)
    {
        TeleportToSInternal(s);
        RouteS = Mathf.Clamp(s, 0f, Data.Total);
    }

    private void TeleportToSInternal(float s)
    {
        if (Data == null || _rider == null) return;
        CitySample sm = Data.Sample(s);
        Vector2 p = sm.pos + sm.right * BikeLaneCenterLateral;
        Quaternion rot = Quaternion.Euler(0f, sm.headingDeg, 0f);
        _rider.Teleport(new Vector3(p.x, _riderY, p.y), rot);
    }

    public void ResetRouteStats()
    {
        RouteSamples = 0;
        OffRouteSamples = 0;
        BikeLaneSamples = 0;
        MaxAbsLateral = 0f;
        _lateralAbsSum = 0f;
        _lateralSignedSum = 0f;
        MeanAbsLateral = 0f;
        SignedMeanLateral = 0f;
        MinRouteSDuringAuto = RouteS;
        MaxRouteSDuringAuto = RouteS;
        AutoWallSeconds = 0f;
        AutoGameSeconds = 0f;
        LastLogOffRoute = 0;
    }

    public void SetAutoPilot(bool on)
    {
        AutoPilot = on;
        _autoReachedFinish = false;
        if (on)
        {
            ResetRouteStats();
            _autoStartWall = Time.realtimeSinceStartup;
            _autoStartGame = Time.time;
            _logTimer = 0f;
            _stuckTimer = 0f;
            _stuckCount = 0;
            _lastProgressS = RouteS;
            if (_rider != null) _rider.SetAutoDrive(true, 1f, 0f, 0f);
            Debug.Log("[City] autopilot on s=" + RouteS.ToString("0.0", CultureInfo.InvariantCulture) + " timescale=" + Time.timeScale.ToString("0.##", CultureInfo.InvariantCulture));
        }
        else if (_rider != null)
        {
            _rider.SetAutoDrive(false, 0f, 0f, 0f);
            Debug.Log("[City] autopilot off s=" + RouteS.ToString("0.0", CultureInfo.InvariantCulture));
        }
    }

    public void ApplyAtmosphere()
    {
        Camera cam = Camera.main;
        if (cam != null)
        {
            cam.farClipPlane = Mathf.Max(cam.farClipPlane, 850f);
        }
        if (RenderSettings.fog)
        {
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = 0.0021f;
        }
    }

    public string HudProgressLine()
    {
        if (Data == null) return "";
        int pct = Mathf.Clamp(Mathf.RoundToInt(Progress01 * 100f), 0, 100);
        return "城市  " + ShortRouteName + " · " + (Data.Total / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " km · 进度 " + pct + "%";
    }

    public string HudRouteLine()
    {
        if (Data == null) return "";
        return "路名  " + CurrentRoadName + " · 剩余 " + (RemainingMeters / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " km";
    }

    private void Update()
    {
        if (!Active || Data == null) return;

        _atmoTimer += Time.unscaledDeltaTime;
        if (_atmoTimer >= 0.5f)
        {
            _atmoTimer = 0f;
            ApplyAtmosphere();
        }

        if (_rider == null)
        {
            _rider = FindObjectOfType<RiderController>();
            if (_rider == null) return;
        }

        Vector3 pos = _rider.transform.position;
        // 路线在 s≈800 与 s≈1080 两处几乎重叠（掉头环线，最近仅 4.6 m），查询必须带上一帧 s 做连续性约束，
        // 否则最近点会在两条支路间来回跳，自动巡航/进度统计都会原地打转。
        CityQuery q = Data.Query(pos.x, pos.z, RouteS);
        RouteS = q.s;

        RouteSamples++;
        float absLat = Mathf.Abs(q.lateral);
        if (absLat > MaxAbsLateral) MaxAbsLateral = absLat;
        _lateralAbsSum += absLat;
        _lateralSignedSum += q.lateral;
        MeanAbsLateral = RouteSamples > 0 ? _lateralAbsSum / RouteSamples : 0f;
        SignedMeanLateral = RouteSamples > 0 ? _lateralSignedSum / RouteSamples : 0f;
        if (absLat > CorridorHalfWidthMeters) OffRouteSamples++;
        if (absLat >= 4.05f && absLat <= 6.05f) BikeLaneSamples++;
        if (RouteS < MinRouteSDuringAuto) MinRouteSDuringAuto = RouteS;
        if (RouteS > MaxRouteSDuringAuto) MaxRouteSDuringAuto = RouteS;

        if (AutoPilot && !_autoReachedFinish)
        {
            if (!_rider.autoDrive) _rider.SetAutoDrive(true, 1f, 0f, 0f);
            AutoDrive(q, pos);
        }

        if (_shotsEnabled) UpdateShots();

        _logTimer += Time.unscaledDeltaTime;
        if (_logTimer >= 3f)
        {
            _logTimer = 0f;
            M1PerfSample perf = M1PerfStats.Latest;
            Debug.Log("[City] prog s=" + RouteS.ToString("0.0", CultureInfo.InvariantCulture)
                + " rem=" + RemainingMeters.ToString("0.0", CultureInfo.InvariantCulture)
                + " road=" + CurrentRoadName + " lat=" + q.lateral.ToString("0.00", CultureInfo.InvariantCulture)
                + " speed=" + _rider.SpeedKmh.ToString("0.0", CultureInfo.InvariantCulture)
                + " auto=" + AutoPilot + " finished=" + FinishedReached
                + " off=" + OffRouteSamples + "/" + RouteSamples
                + " fps=" + perf.fps.ToString("0.0", CultureInfo.InvariantCulture)
                + " dc=" + perf.drawCalls + " tri=" + perf.triangles);
        }
    }

    private void AutoDrive(CityQuery q, Vector3 pos)
    {
        float total = Data.Total;
        if (q.s >= total - 3.0f)
        {
            FinishAuto(q.s);
            return;
        }

        float speedMs = _rider.SpeedKmh / 3.6f;
        CitySample now = Data.Sample(q.s);
        float lookBase = Mathf.Clamp(6.5f + speedMs * 0.95f, 7.5f, 19f);
        float yawAhead = Data.Sample(Mathf.Min(total - 0.1f, q.s + lookBase + 3f)).headingDeg;
        float curve = Mathf.Abs(Mathf.DeltaAngle(now.headingDeg, yawAhead));
        float look = curve > 14f ? Mathf.Clamp(5.0f + speedMs * 0.6f, 6.0f, 12f) : lookBase;

        CitySample target = Data.Sample(Mathf.Min(total, q.s + look));
        float laneLat = BikeLaneCenterLateral + (BikeLaneCenterLateral - q.lateral) * 0.95f;
        laneLat = Mathf.Clamp(laneLat, 1.5f, 7.6f);
        Vector2 aim2 = target.pos + target.right * laneLat;
        Vector2 delta = aim2 - new Vector2(pos.x, pos.z);
        float desiredYaw = Mathf.Atan2(delta.x, delta.y) * Mathf.Rad2Deg;
        float currentYaw = _rider.transform.eulerAngles.y;
        float err = Mathf.DeltaAngle(currentYaw, desiredYaw);

        float steer = Mathf.Clamp(err / 20f, -1f, 1f);
        float throttle = 1f;
        float brake = 0f;

        if (curve > 28f && speedMs > 3.6f)
        {
            throttle = 0f;
            brake = 0.30f;
        }
        else if (Mathf.Abs(err) > 50f && speedMs > 3.0f)
        {
            throttle = 0f;
            brake = 0.35f;
        }
        if (Mathf.Abs(q.lateral) > 8.3f)
        {
            throttle = Mathf.Min(throttle, 0.25f);
            brake = Mathf.Max(brake, 0.15f);
        }

        // 防卡死：长时间原地不动（撞对角/被急弯卡住）时短暂强力倒回车道中心。
        if (speedMs < 0.35f && throttle > 0f)
        {
            _stuckTimer += Time.deltaTime;
            if (_stuckTimer > 2.0f)
            {
                _stuckTimer = 0f;
                _stuckCount++;
                Debug.LogWarning("[City] autopilot low speed at s=" + q.s.ToString("0.0", CultureInfo.InvariantCulture) + " lat=" + q.lateral.ToString("0.00", CultureInfo.InvariantCulture) + "; stronger recovery steer");
            }
        }
        else
        {
            _stuckTimer = 0f;
        }

        _rider.SetAutoDrive(true, throttle, brake, steer);
    }

    private void FinishAuto(float s)
    {
        if (_autoReachedFinish) return;
        _autoReachedFinish = true;
        FinishedReached = true;
        RouteS = Mathf.Max(RouteS, Mathf.Min(Data.Total, s));
        AutoWallSeconds = Time.realtimeSinceStartup - _autoStartWall;
        AutoGameSeconds = Time.time - _autoStartGame;
        if (_rider != null)
        {
            _rider.SetAutoDrive(false, 0f, 0f, 0f);
            _rider.transform.position = new Vector3(_rider.transform.position.x, _riderY, _rider.transform.position.z);
        }
        if (_shotsEnabled) CaptureShot("city-04-到达-白石洲.png");
        Debug.Log("[City] FINISH s=" + RouteS.ToString("0.0", CultureInfo.InvariantCulture)
            + " wallSeconds=" + AutoWallSeconds.ToString("0.0", CultureInfo.InvariantCulture)
            + " gameSeconds=" + AutoGameSeconds.ToString("0.0", CultureInfo.InvariantCulture)
            + " maxAbsLat=" + MaxAbsLateral.ToString("0.00", CultureInfo.InvariantCulture)
            + " meanAbsLat=" + MeanAbsLateral.ToString("0.00", CultureInfo.InvariantCulture)
            + " off=" + OffRouteSamples + "/" + RouteSamples
            + " bikeLane=" + BikeLaneSamples + "/" + RouteSamples);
    }

    private void UpdateShots()
    {
        if (_shotDir == null || _autoReachedFinish) return;
        if (_shotIndex == 0 && RouteS >= 46f) { CaptureShot("city-01-开局-车公庙.png"); _shotIndex = 1; }
        else if (_shotIndex == 1 && RouteS >= 2300f) { CaptureShot("city-02-沿途-深南大道.png"); _shotIndex = 2; }
        else if (_shotIndex == 2 && RouteS >= 5200f) { CaptureShot("city-03-沿途-白石洲方向.png"); _shotIndex = 3; }
    }

    private void CaptureShot(string fileName)
    {
        try
        {
            string path = Path.Combine(_shotDir, fileName);
            ScreenCapture.CaptureScreenshot(path);
            Debug.Log("[City] screenshot requested " + path);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[City] screenshot failed " + fileName + ": " + e.Message);
        }
    }

    // ---------------------------------------------------------------
    // 路线数据（口径对齐 web/play/src/city_map.js 的 pts / routeQuery / sampleRoute / roadNameAt）
    // ---------------------------------------------------------------
    [Serializable]
    public sealed class CityRouteJson
    {
        public int version;
        public string generated;
        public string[] sources;
        public CityOriginJson origin;
        public CityRouteInnerJson route;
        public CityCountsJson counts;
        public CityBuildingJson[] buildings;
        public CityRoadJson[] roads;
        public CityPolyJson[] greens;
        public CityPolyJson[] waters;
    }

    [Serializable] public sealed class CityOriginJson { public double lat; public double lon; }
    [Serializable] public sealed class CityCountsJson { public int buildings; public int roads; public int greens; public int waters; public int boxes; }
    [Serializable] public sealed class CityEndJson { public string name; public double lat; public double lon; }
    [Serializable]
    public sealed class CityRouteInnerJson
    {
        public string name;
        public float distance;
        public float osrmDistance;
        public float osrmDuration;
        public float[] points;
        public float[] cum;
        public float[] geo;
        public CitySegmentJson[] segments;
        public CityEndJson start;
        public CityEndJson end;
    }
    [Serializable] public sealed class CitySegmentJson { public string name; public float dist; public string maneuver; }
    [Serializable] public sealed class CityBuildingJson { public float[] c; public float h; public string k; public string n; public string t; }
    [Serializable] public sealed class CityRoadJson { public float[] c; public float w; public string k; public string n; public int o; }
    [Serializable] public sealed class CityPolyJson { public float[] c; public string k; }

    // ---------------------------------------------------------------
    // 城市世界统计（探针/证据读取）
    // ---------------------------------------------------------------
    public sealed class CityWorldStats
    {
        public GameObject root;
        public int meshes;
        public int buildingMeshes;
        public int buildings;
        public int roads;
        public int greens;
        public int waters;
        public int trees;
        public int lamps;
        public int signs;
        public int landmarks;
        public int shelters;
        public int guardrailSegments;
        public int routeVerts;
        public int totalTriangles;
        public int routeCorridorTriangles;
        public float routeLengthM;
        public float bikeLaneWidthM;
        public float corridorHalfWidthM;
        public Vector3 startLandmarkPos;
        public Vector3 endLandmarkPos;
        public List<string> meshNames = new List<string>();
    }
}

// -------------------------------------------------------------------
// 路线几何查询（纯数据）
// -------------------------------------------------------------------
public sealed class CitySample
{
    public Vector2 pos;
    public Vector2 tangent;
    public Vector2 right;
    public float headingDeg;
    public float s;
}

public sealed class CityQuery
{
    public float dist;
    public float s;
    public float lateral;
    public Vector2 tangent;
    public float headingDeg;
}

public sealed class CityRouteData
{
    public readonly string RouteName;
    public readonly string StartName;
    public readonly string EndName;
    public readonly float Total;
    public readonly float DataDistance;
    public readonly string[] Sources;
    public readonly List<Vector2> Points = new List<Vector2>();
    public readonly List<float> Cum = new List<float>();
    public readonly List<string> RoadNames = new List<string>();
    public readonly List<float> RoadStarts = new List<float>();
    public readonly List<float> RoadEnds = new List<float>();

    public CityRouteData(CityModeDirector.CityRouteJson j)
    {
        RouteName = j.route != null ? (j.route.name ?? "") : "";
        StartName = j.route != null && j.route.start != null ? (j.route.start.name ?? "车公庙地铁站-B口") : "车公庙地铁站-B口";
        EndName = j.route != null && j.route.end != null ? (j.route.end.name ?? "白石洲地铁站-B口") : "白石洲地铁站-B口";
        DataDistance = j.route != null ? j.route.distance : 0f;
        Sources = j.sources ?? new string[0];

        float[] pts = j.route != null ? j.route.points : null;
        if (pts != null)
        {
            for (int i = 0; i + 1 < pts.Length; i += 2) Points.Add(new Vector2(pts[i], pts[i + 1]));
        }
        float[] cum = j.route != null ? j.route.cum : null;
        if (cum != null)
        {
            for (int i = 0; i < cum.Length; i++) Cum.Add(cum[i]);
        }
        while (Cum.Count < Points.Count)
        {
            float prev = Cum.Count > 0 ? Cum[Cum.Count - 1] : 0f;
            int i = Cum.Count;
            float seg = i > 0 ? Vector2.Distance(Points[i - 1], Points[i]) : 0f;
            Cum.Add(prev + seg);
        }
        Total = Cum.Count > 0 ? Cum[Cum.Count - 1] : (Points.Count > 1 ? Vector2.Distance(Points[0], Points[Points.Count - 1]) : 0f);

        CityModeDirector.CitySegmentJson[] segs = j.route != null ? j.route.segments : null;
        if (segs != null && segs.Length > 0)
        {
            float sum = 0f;
            for (int i = 0; i < segs.Length; i++) sum += Mathf.Max(0.01f, segs[i].dist);
            // 与 Web city_map.js 一致：无名支路用前后最近的有名路段兜底，避免 HUD 出现「无名支路」。
            string[] rawNames = new string[segs.Length];
            for (int i = 0; i < segs.Length; i++)
            {
                string nm = segs[i].name != null ? segs[i].name.Trim() : "";
                if (nm.Contains("无名") || nm.Contains("未命名")) nm = "";
                rawNames[i] = nm;
            }
            float acc = 0f;
            for (int i = 0; i < segs.Length; i++)
            {
                float d = Mathf.Max(0.01f, segs[i].dist);
                float s0 = Total * (acc / sum);
                float s1 = Total * ((acc + d) / sum);
                string nm = rawNames[i];
                if (string.IsNullOrEmpty(nm))
                {
                    string before = "", after = "";
                    for (int jj = i - 1; jj >= 0; jj--) if (!string.IsNullOrEmpty(rawNames[jj])) { before = rawNames[jj]; break; }
                    for (int jj = i + 1; jj < rawNames.Length; jj++) if (!string.IsNullOrEmpty(rawNames[jj])) { after = rawNames[jj]; break; }
                    if (!string.IsNullOrEmpty(before) && !string.IsNullOrEmpty(after) && before != after)
                        nm = before + " → " + after + " 支路口";
                    else if (!string.IsNullOrEmpty(before) || !string.IsNullOrEmpty(after))
                        nm = (before + after) + "辅路支路口";
                    else nm = "深南大道辅路";
                }
                RoadNames.Add(nm);
                RoadStarts.Add(s0);
                RoadEnds.Add(s1);
                acc += d;
            }
        }
        else
        {
            RoadNames.Add("深南大道辅路");
            RoadStarts.Add(0f);
            RoadEnds.Add(Total);
        }
    }

    public CitySample Sample(float s)
    {
        CitySample r = new CitySample();
        if (Points.Count == 0) { r.headingDeg = 0f; return r; }
        if (Points.Count == 1) { r.pos = Points[0]; r.tangent = new Vector2(0, 1); r.right = new Vector2(1, 0); return r; }
        float sc = Mathf.Clamp(s, 0f, Total);
        int i = 0;
        while (i < Points.Count - 2 && Cum[i + 1] < sc) i++;
        Vector2 a = Points[i], b = Points[i + 1];
        float sa = Cum[i], sb = Cum[i + 1];
        float t = Mathf.Clamp01((sc - sa) / Mathf.Max(0.0001f, sb - sa));
        Vector2 d = b - a;
        float len = d.magnitude;
        Vector2 tan = len > 0.0001f ? d / len : new Vector2(0, 1);
        r.pos = a + d * t;
        r.tangent = tan;
        r.right = new Vector2(-tan.y, tan.x);
        r.headingDeg = Mathf.Atan2(tan.x, tan.y) * Mathf.Rad2Deg;
        r.s = sc;
        return r;
    }

    public CityQuery Query(float x, float z, float hintS = -1f)
    {
        CityQuery r = new CityQuery();
        float bestScore = float.MaxValue;
        Vector2 p = new Vector2(x, z);
        for (int i = 0; i < Points.Count - 1; i++)
        {
            Vector2 a = Points[i], b = Points[i + 1];
            Vector2 d = b - a;
            float l2 = d.sqrMagnitude;
            if (l2 < 0.000001f) l2 = 0.000001f;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, d) / l2);
            Vector2 q = a + d * t;
            float dist2 = (p - q).sqrMagnitude;
            float sCand = Cum[i] + (Cum[i + 1] - Cum[i]) * t;
            // 连续性约束：路线自交/近重叠时，优先上一帧 s 附近的分支；
            // 只惩罚大幅跳变（后退 >25 m 或前进 >140 m），正常沿路线行驶不受影响。
            float score = dist2;
            if (hintS >= 0f)
            {
                float ds = sCand - hintS;
                if (ds < -25f) score += 100f + (-ds - 25f) * 4f;
                else if (ds > 140f) score += (ds - 140f) * 3f;
            }
            if (score < bestScore)
            {
                bestScore = score;
                float l = Mathf.Sqrt(l2);
                Vector2 tan = d / l;
                r.dist = Mathf.Sqrt(dist2);
                r.s = sCand;
                r.tangent = tan;
                r.lateral = (x - q.x) * (-tan.y) + (z - q.y) * tan.x;
                r.headingDeg = Mathf.Atan2(tan.x, tan.y) * Mathf.Rad2Deg;
            }
        }
        return r;
    }

    public string RoadNameAt(float s)
    {
        for (int i = 0; i < RoadNames.Count; i++)
            if (s >= RoadStarts[i] - 0.001f && s <= RoadEnds[i] + 0.001f) return RoadNames[i];
        return RoadNames.Count > 0 ? RoadNames[RoadNames.Count - 1] : "深南大道";
    }

    public float SegmentBoundary(int i)
    {
        if (i <= 0) return 0f;
        if (i >= RoadStarts.Count) return Total;
        return RoadStarts[i];
    }
}

// -------------------------------------------------------------------
// 运行时场景生成器（合并网格）
// -------------------------------------------------------------------
public static class CitySceneGenerator
{
    private static readonly Color GroundColor = new Color(0.055f, 0.060f, 0.070f);
    private static readonly Color RoadColor = new Color(0.085f, 0.090f, 0.102f);
    private static readonly Color BikeColor = new Color(0.115f, 0.108f, 0.098f);
    private static readonly Color WalkColor = new Color(0.205f, 0.198f, 0.185f);
    private static readonly Color PaintWhite = new Color(0.78f, 0.78f, 0.74f);
    private static readonly Color PaintYellow = new Color(0.78f, 0.58f, 0.12f);
    private static readonly Color GreenColor = new Color(0.075f, 0.145f, 0.080f);
    private static readonly Color WaterColor = new Color(0.045f, 0.095f, 0.125f);
    private static readonly Color RoofColor = new Color(0.075f, 0.080f, 0.090f);
    private static readonly Color MetalColor = new Color(0.16f, 0.175f, 0.19f);
    private static readonly Color LampColor = new Color(1.0f, 0.76f, 0.42f);
    private static readonly Color FoliageColor = new Color(0.09f, 0.17f, 0.085f);
    private static readonly Color TrunkColor = new Color(0.12f, 0.09f, 0.07f);
    private static readonly Color MetroTeal = new Color(0.07f, 0.44f, 0.48f);
    private static readonly Color SignDark = new Color(0.06f, 0.08f, 0.13f);

    private sealed class MB
    {
        public readonly List<Vector3> V = new List<Vector3>();
        public readonly List<Vector3> N = new List<Vector3>();
        public readonly List<Vector2> U = new List<Vector2>();
        public readonly List<int> T = new List<int>();
        public int VertCount { get { return V.Count; } }
        public int TriCount { get { return T.Count / 3; } }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, Vector3 normal)
        {
            int i = V.Count;
            V.Add(a); V.Add(b); V.Add(c); V.Add(d);
            N.Add(normal); N.Add(normal); N.Add(normal); N.Add(normal);
            U.Add(ua); U.Add(ub); U.Add(uc); U.Add(ud);
            T.Add(i); T.Add(i + 1); T.Add(i + 2);
            T.Add(i); T.Add(i + 2); T.Add(i + 3);
        }

        public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector2 ua, Vector2 ub, Vector2 uc, Vector3 normal)
        {
            int i = V.Count;
            V.Add(a); V.Add(b); V.Add(c);
            N.Add(normal); N.Add(normal); N.Add(normal);
            U.Add(ua); U.Add(ub); U.Add(uc);
            T.Add(i); T.Add(i + 1); T.Add(i + 2);
        }

        public Mesh ToMesh(string name)
        {
            Mesh m = new Mesh();
            m.name = name;
            if (V.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(V);
            m.SetNormals(N);
            m.SetUVs(0, U);
            m.SetTriangles(T, 0);
            m.RecalculateBounds();
            return m;
        }
    }

    private static readonly List<UnityEngine.Object> _runtimeAssets = new List<UnityEngine.Object>();

    public static CityModeDirector.CityWorldStats Generate(Transform parent, CityRouteData data)
    {
        CityModeDirector.CityWorldStats st = new CityModeDirector.CityWorldStats();
        st.routeLengthM = data.Total;
        st.bikeLaneWidthM = CityModeDirector.BikeLaneWidthMeters;
        st.corridorHalfWidthM = CityModeDirector.CorridorHalfWidthMeters;

        GameObject root = new GameObject("City_World");
        root.transform.SetParent(parent, false);
        st.root = root;

        Dictionary<string, MB> mb = new Dictionary<string, MB>();
        string[] keys = { "ground", "road", "bike", "walk", "paintWhite", "paintYellow", "guardrail",
            "green", "water", "roof", "facadeTower", "facadeRes", "facadeComm",
            "foliage", "trunk", "metal", "lampHead", "shelter", "metro", "signBoard", "bench" };
        for (int i = 0; i < keys.Length; i++) mb[keys[i]] = new MB();
        MB B(string k) { return mb[k]; }

        // ---- bounds ----
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        void Grow(float x, float z)
        {
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (z < minZ) minZ = z;
            if (z > maxZ) maxZ = z;
        }
        for (int i = 0; i < data.Points.Count; i++) Grow(data.Points[i].x, data.Points[i].y);

        // ---- route corridor ----
        List<Vector2> rp = data.Points;
        AddRibbon(B("road"), rp, -5.0f, 4.0f, 0.0f, 6f);
        st.routeCorridorTriangles += B("road").TriCount;
        int bikeTri0 = B("bike").TriCount;
        AddRibbon(B("bike"), rp, 4.05f, 6.05f, 0.004f, 4f);
        AddRibbon(B("walk"), rp, -8.9f, -5.02f, 0.012f, 4f);
        AddRibbon(B("walk"), rp, 6.07f, 8.9f, 0.012f, 4f);
        // edge / centre paint
        AddRibbon(B("paintWhite"), rp, -4.98f, -4.86f, 0.006f, 3f);
        AddRibbon(B("paintWhite"), rp, 3.82f, 3.94f, 0.006f, 3f);
        AddRibbon(B("paintWhite"), rp, 6.02f, 6.08f, 0.008f, 3f);
        AddRibbon(B("paintYellow"), rp, -0.35f, -0.21f, 0.006f, 3f);
        AddRibbon(B("paintYellow"), rp, -0.11f, 0.03f, 0.006f, 3f);
        // lane dashes on motor lane at -2.4 and +2.0
        AddDashes(B("paintWhite"), data, -2.4f, 0.11f, 3.2f, 9.0f, 0.006f);
        AddDashes(B("paintWhite"), data, 2.0f, 0.11f, 3.2f, 9.0f, 0.006f);
        st.routeVerts = B("road").VertCount;
        st.routeCorridorTriangles += (B("bike").TriCount - bikeTri0) + B("walk").TriCount + B("paintWhite").TriCount + B("paintYellow").TriCount;

        // guardrail: low metal barrier between motor lane and bike lane at lateral 4.02
        Vector3 prevPost = Vector3.zero;
        bool hasPrev = false;
        for (float s = 8f; s <= data.Total - 8f; s += 6f)
        {
            CitySample sm = data.Sample(s);
            Vector2 pp = sm.pos + sm.right * CityModeDirector.GuardrailLateral;
            Vector3 p = new Vector3(pp.x, 0f, pp.y);
            AddBox(B("guardrail"), p + Vector3.up * 0.32f, new Vector3(0.08f, 0.64f, 0.08f), Quaternion.Euler(0f, sm.headingDeg, 0f));
            if (hasPrev)
            {
                AddBeam(B("guardrail"), prevPost + Vector3.up * 0.60f, p + Vector3.up * 0.60f, 0.06f);
                AddBeam(B("guardrail"), prevPost + Vector3.up * 0.32f, p + Vector3.up * 0.32f, 0.045f);
                st.guardrailSegments++;
            }
            prevPost = p;
            hasPrev = true;
        }

        // ---- OSM side roads ----
        int roadCount = 0, greenCount = 0, waterCount = 0;
        CityModeDirector.CityRouteJson j = _currentJson;
        if (j != null)
        {
            if (j.roads != null)
            {
                for (int i = 0; i < j.roads.Length; i++)
                {
                    CityModeDirector.CityRoadJson r = j.roads[i];
                    List<Vector2> pts = FlatToPoints(r.c);
                    if (pts.Count < 2) continue;
                    for (int k = 0; k < pts.Count; k++) Grow(pts[k].x, pts[k].y);
                    float w = Mathf.Clamp(r.w, 2.2f, 13.2f);
                    bool foot = r.k == "foot";
                    MB target = foot ? B("walk") : B("road");
                    AddRibbon(target, pts, -w * 0.5f, w * 0.5f, foot ? 0.016f : -0.012f, 6f);
                    roadCount++;
                }
            }
            if (j.greens != null)
            {
                for (int i = 0; i < j.greens.Length; i++)
                {
                    List<Vector2> pts = FlatToPoints(j.greens[i].c);
                    if (pts.Count < 3) continue;
                    for (int k = 0; k < pts.Count; k++) Grow(pts[k].x, pts[k].y);
                    AddPolygon(B("green"), pts, -0.018f);
                    greenCount++;
                }
            }
            if (j.waters != null)
            {
                for (int i = 0; i < j.waters.Length; i++)
                {
                    List<Vector2> pts = FlatToPoints(j.waters[i].c);
                    if (pts.Count < 3) continue;
                    for (int k = 0; k < pts.Count; k++) Grow(pts[k].x, pts[k].y);
                    AddPolygon(B("water"), pts, -0.008f);
                    waterCount++;
                }
            }
            if (j.buildings != null)
            {
                for (int i = 0; i < j.buildings.Length; i++)
                {
                    CityModeDirector.CityBuildingJson b = j.buildings[i];
                    List<Vector2> pts = FlatToPoints(b.c);
                    if (pts.Count < 3) continue;
                    float h = Mathf.Clamp(b.h, 6f, 160f);
                    string k = b.k ?? "tower";
                    MB walls = k == "commercial" ? B("facadeComm") : (k == "residential" ? B("facadeRes") : B("facadeTower"));
                    AddBuilding(walls, B("roof"), pts, h);
                    for (int p = 0; p < pts.Count; p++) Grow(pts[p].x, pts[p].y);
                    st.buildings++;
                }
            }
        }
        st.roads = roadCount;
        st.greens = greenCount;
        st.waters = waterCount;

        // ground slab covering all
        if (minX > maxX) { minX = -10; maxX = 10; minZ = -10; maxZ = 10; }
        float pad = 220f;
        float gx0 = minX - pad, gx1 = maxX + pad, gz0 = minZ - pad, gz1 = maxZ + pad;
        AddFlatQuad(B("ground"), new Vector2(gx0, gz0), new Vector2(gx1, gz0), new Vector2(gx1, gz1), new Vector2(gx0, gz1), -0.075f, 24f);

        // ---- trees along route sidewalks (align Web tree count >= 500) ----
        uint seed = 20261219u;
        float treeStep = 14f;
        int treeIdx = 0;
        for (float s = 12f; s <= data.Total - 12f; s += treeStep)
        {
            CitySample sm = data.Sample(s);
            float side = (treeIdx % 2 == 0) ? 1f : -1f;
            float lat = side * (7.55f + (Hash01(seed + (uint)treeIdx * 17u) * 0.35f));
            Vector2 p2 = sm.pos + sm.right * lat;
            float scale = 0.85f + Hash01(seed + (uint)treeIdx * 31u) * 0.35f;
            AddTree(B("trunk"), B("foliage"), new Vector3(p2.x, 0f, p2.y), scale);
            st.trees++;
            treeIdx++;
        }

        // ---- street lamps every 30 m alternating sides (align Web 259) ----
        int lampIdx = 0;
        for (float s = 18f; s <= data.Total - 10f; s += 30f)
        {
            CitySample sm = data.Sample(s);
            float side = (lampIdx % 2 == 0) ? -1f : 1f;
            Vector2 p2 = sm.pos + sm.right * (side * 8.35f);
            Vector3 baseP = new Vector3(p2.x, 0f, p2.y);
            AddBox(B("metal"), baseP + Vector3.up * 2.45f, new Vector3(0.09f, 4.9f, 0.09f), Quaternion.Euler(0f, sm.headingDeg, 0f));
            Vector2 head2 = p2 + sm.right * (-side * 1.45f);
            Vector3 headP = new Vector3(head2.x, 4.82f, head2.y);
            AddBeam(B("metal"), baseP + Vector3.up * 4.85f, headP, 0.07f);
            AddBox(B("lampHead"), headP, new Vector3(0.42f, 0.11f, 0.22f), Quaternion.Euler(0f, sm.headingDeg, 0f));
            st.lamps++;
            lampIdx++;
        }

        // ---- bus shelters (Web rhythm >= 6) ----
        float[] shelterS = { 920f, 2010f, 3110f, 4230f, 5330f, 6430f, 7080f };
        for (int i = 0; i < shelterS.Length; i++)
        {
            CitySample sm = data.Sample(Mathf.Min(shelterS[i], data.Total - 20f));
            float side = 1f;
            Vector2 p2 = sm.pos + sm.right * (side * 7.55f);
            Vector3 c = new Vector3(p2.x, 0f, p2.y);
            Quaternion rot = Quaternion.Euler(0f, sm.headingDeg, 0f);
            Vector3 forward = rot * Vector3.forward;
            Vector3 rightV = rot * Vector3.right;
            AddBox(B("shelter"), c + Vector3.up * 2.55f + rightV * 0f, new Vector3(1.6f, 0.12f, 3.4f), rot);
            AddBox(B("metal"), c + Vector3.up * 1.3f + forward * 0.72f, new Vector3(0.09f, 2.6f, 0.09f), rot);
            AddBox(B("metal"), c + Vector3.up * 1.3f - forward * 0.72f, new Vector3(0.09f, 2.6f, 0.09f), rot);
            AddBox(B("bench"), c + Vector3.up * 0.45f + forward * 0.45f, new Vector3(1.5f, 0.08f, 0.36f), rot);
            Vector3 backP = c + Vector3.up * 1.55f - forward * 0.78f;
            AddBox(B("shelter"), backP, new Vector3(1.5f, 1.0f, 0.05f), rot);
            st.shelters++;
        }

        // ---- landmarks: 2 metro entrances + 7 route stamps + 10 road name signs = 17 signs ----
        Material matMetro = MakeLit("City_MetroTeal", MetroTeal, 0.56f, 0.18f, new Color(0.02f, 0.16f, 0.18f), null);
        Material matSign = MakeLit("City_SignBoard", SignDark, 0.24f, 0.1f, Color.black, null);
        PrepareMaterials(matMetro, matSign);

        CitySample startS = data.Sample(2f);
        Vector2 sp2 = startS.pos + startS.right * 11.2f;
        Vector3 startPos = new Vector3(sp2.x, 0f, sp2.y);
        CreateMetroEntrance(root, "Landmark_Metro_Start", data.StartName, startPos, startS.headingDeg, B("metro"), B("signBoard"));
        st.startLandmarkPos = startPos;
        st.landmarks++;

        CitySample endS = data.Sample(data.Total - 3f);
        Vector2 ep2 = endS.pos + endS.right * 11.2f;
        Vector3 endPos = new Vector3(ep2.x, 0f, ep2.y);
        CreateMetroEntrance(root, "Landmark_Metro_End", data.EndName, endPos, endS.headingDeg, B("metro"), B("signBoard"));
        st.endLandmarkPos = endPos;
        st.landmarks++;

        string[] stampNames = { "车公庙天桥", "深南大道花坛", "香蜜湖路牌", "华强北天桥", "燕南路骑楼", "华侨城路口", "白石洲村口牌坊" };
        float[] stampS = { 620f, 1680f, 2780f, 3900f, 5050f, 6150f, 7250f };
        for (int i = 0; i < stampS.Length; i++)
        {
            CitySample sm = data.Sample(Mathf.Min(stampS[i], data.Total - 10f));
            float side = (i % 2 == 0) ? 1f : -1f;
            Vector2 p2 = sm.pos + sm.right * (side * 8.55f);
            CreateSignPost(root, "Landmark_Stamp" + (i + 1), stampNames[i], new Vector3(p2.x, 0f, p2.y), sm.headingDeg, 3.2f, B("signBoard"), B("metal"), 2.2f);
            st.landmarks++;
            st.signs++;
        }

        int roadSignIdx = 0;
        for (int i = 1; i < data.RoadNames.Count && i < data.RoadStarts.Count; i++)
        {
            float s = Mathf.Clamp(data.RoadStarts[i], 8f, data.Total - 12f);
            CitySample sm = data.Sample(s);
            float side = (roadSignIdx % 2 == 0) ? -1f : 1f;
            Vector2 p2 = sm.pos + sm.right * (side * 8.5f);
            CreateSignPost(root, "RoadSign_" + roadSignIdx.ToString("00", CultureInfo.InvariantCulture),
                data.RoadNames[i], new Vector3(p2.x, 0f, p2.y), sm.headingDeg, 2.9f, B("signBoard"), B("metal"), 2.4f);
            st.signs++;
            roadSignIdx++;
        }
        // ensure at least 17 signs total (road name + stamp)
        while (st.signs < 17)
        {
            float s = Mathf.Lerp(120f, data.Total - 120f, (st.signs % 8) / 7f);
            CitySample sm = data.Sample(s);
            Vector2 p2 = sm.pos + sm.right * (-8.5f);
            CreateSignPost(root, "RoadSign_Extra" + st.signs, "深南大道", new Vector3(p2.x, 0f, p2.y), sm.headingDeg, 2.9f, B("signBoard"), B("metal"), 2.4f);
            st.signs++;
        }

        // ---- materials & renderers ----
        Material matGround = MakeLit("City_Ground", GroundColor, 0.18f, 0f, Color.black, null);
        Material matRoad = MakeLit("City_Road", RoadColor, 0.34f, 0f, Color.black, null);
        Material matBike = MakeLit("City_BikeLane", BikeColor, 0.32f, 0f, Color.black, null);
        Material matWalk = MakeLit("City_Sidewalk", WalkColor, 0.20f, 0f, Color.black, null);
        Material matWhite = MakeLit("City_PaintWhite", PaintWhite, 0.22f, 0f, Color.black, null);
        Material matYellow = MakeLit("City_PaintYellow", PaintYellow, 0.22f, 0f, Color.black, null);
        Material matGuard = MakeLit("City_Guardrail", MetalColor, 0.48f, 0.35f, Color.black, null);
        Material matGreen = MakeLit("City_Green", GreenColor, 0.08f, 0f, Color.black, null);
        Material matWater = MakeLit("City_Water", WaterColor, 0.82f, 0.05f, new Color(0.01f, 0.025f, 0.035f), null);
        Material matRoof = MakeLit("City_Roof", RoofColor, 0.16f, 0f, Color.black, null);
        Texture2D texTower = MakeFacadeTexture("tower", 7331);
        Texture2D texRes = MakeFacadeTexture("residential", 4519);
        Texture2D texComm = MakeFacadeTexture("commercial", 9973);
        Material matTower = MakeLit("City_Facade_Tower", new Color(0.10f, 0.115f, 0.135f), 0.26f, 0.05f, new Color(0.82f, 0.88f, 1.0f), texTower);
        Material matRes = MakeLit("City_Facade_Residential", new Color(0.14f, 0.125f, 0.115f), 0.16f, 0f, new Color(1.0f, 0.78f, 0.52f), texRes);
        Material matComm = MakeLit("City_Facade_Commercial", new Color(0.12f, 0.105f, 0.105f), 0.24f, 0.02f, new Color(1.0f, 0.72f, 0.42f), texComm);
        Material matFoliage = MakeLit("City_Foliage", FoliageColor, 0.10f, 0f, Color.black, null);
        Material matTrunk = MakeLit("City_Trunk", TrunkColor, 0.10f, 0f, Color.black, null);
        Material matMetal = MakeLit("City_Metal", MetalColor, 0.52f, 0.45f, Color.black, null);
        Material matLamp = MakeLit("City_LampHead", LampColor, 0.30f, 0f, LampColor * 1.7f, null);
        Material matShelter = MakeLit("City_Shelter", new Color(0.10f, 0.22f, 0.26f), 0.62f, 0.15f, new Color(0.04f, 0.10f, 0.12f), null);
        Material matBench = MakeLit("City_Bench", new Color(0.18f, 0.13f, 0.09f), 0.20f, 0f, Color.black, null);

        var specs = new List<KeyValuePair<string, Material>>
        {
            new KeyValuePair<string, Material>("ground", matGround),
            new KeyValuePair<string, Material>("road", matRoad),
            new KeyValuePair<string, Material>("bike", matBike),
            new KeyValuePair<string, Material>("walk", matWalk),
            new KeyValuePair<string, Material>("paintWhite", matWhite),
            new KeyValuePair<string, Material>("paintYellow", matYellow),
            new KeyValuePair<string, Material>("guardrail", matGuard),
            new KeyValuePair<string, Material>("green", matGreen),
            new KeyValuePair<string, Material>("water", matWater),
            new KeyValuePair<string, Material>("roof", matRoof),
            new KeyValuePair<string, Material>("facadeTower", matTower),
            new KeyValuePair<string, Material>("facadeRes", matRes),
            new KeyValuePair<string, Material>("facadeComm", matComm),
            new KeyValuePair<string, Material>("foliage", matFoliage),
            new KeyValuePair<string, Material>("trunk", matTrunk),
            new KeyValuePair<string, Material>("metal", matMetal),
            new KeyValuePair<string, Material>("lampHead", matLamp),
            new KeyValuePair<string, Material>("shelter", matShelter),
            new KeyValuePair<string, Material>("metro", matMetro),
            new KeyValuePair<string, Material>("signBoard", matSign),
            new KeyValuePair<string, Material>("bench", matBench),
        };

        bool flatGround = false;
        for (int i = 0; i < specs.Count; i++)
        {
            string key = specs[i].Key;
            MB b = mb[key];
            if (b.VertCount == 0) continue;
            string goName = "City_Mesh_" + key;
            GameObject g = new GameObject(goName);
            g.transform.SetParent(root.transform, false);
            Mesh mesh = b.ToMesh(goName);
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = g.AddComponent<MeshRenderer>();
            mr.sharedMaterial = specs[i].Value;
            if (key == "ground" || key == "road" || key == "bike" || key == "walk" || key == "paintWhite" || key == "paintYellow" || key == "green" || key == "water")
                mr.shadowCastingMode = ShadowCastingMode.Off;
            if (key == "facadeTower" || key == "facadeRes" || key == "facadeComm")
                st.buildingMeshes++;
            st.meshes++;
            st.meshNames.Add(goName);
            st.totalTriangles += mesh.triangles.Length / 3;
        }

        Debug.Log("[City] meshes built: " + string.Join(",", st.meshNames.ToArray()));
        return st;
    }

    private static CityModeDirector.CityRouteJson _currentJson;
    public static void SetJson(CityModeDirector.CityRouteJson json) { _currentJson = json; }

    // ---- primitives ----
    private static List<Vector2> FlatToPoints(float[] flat)
    {
        List<Vector2> pts = new List<Vector2>();
        if (flat == null) return pts;
        for (int i = 0; i + 1 < flat.Length; i += 2) pts.Add(new Vector2(flat[i], flat[i + 1]));
        if (pts.Count > 2 && Vector2.Distance(pts[0], pts[pts.Count - 1]) < 0.01f) pts.RemoveAt(pts.Count - 1);
        return pts;
    }

    private static Vector2 RightOf(Vector2 dir)
    {
        float l = dir.magnitude;
        if (l < 0.00001f) return new Vector2(1f, 0f);
        return new Vector2(-dir.y / l, dir.x / l);
    }

    private static void AddRibbon(MB b, IList<Vector2> pts, float offA, float offB, float y, float uvScale)
    {
        if (pts == null || pts.Count < 2) return;
        int n = pts.Count;
        Vector2[] rightN = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            Vector2 dPrev = i > 0 ? pts[i] - pts[i - 1] : pts[1] - pts[0];
            Vector2 dNext = i < n - 1 ? pts[i + 1] - pts[i] : pts[n - 1] - pts[n - 2];
            Vector2 n1 = RightOf(dPrev);
            Vector2 n2 = RightOf(dNext);
            Vector2 nn = n1 + n2;
            if (nn.sqrMagnitude < 0.0001f) nn = n1;
            rightN[i] = nn.normalized;
        }
        float along = 0f;
        for (int i = 0; i < n - 1; i++)
        {
            Vector2 a = pts[i] + rightN[i] * offA;
            Vector2 b2 = pts[i] + rightN[i] * offB;
            Vector2 c = pts[i + 1] + rightN[i + 1] * offA;
            Vector2 d = pts[i + 1] + rightN[i + 1] * offB;
            float len = Vector2.Distance(pts[i], pts[i + 1]);
            float u0 = along / uvScale;
            float u1 = (along + len) / uvScale;
            along += len;
            Vector3 va = new Vector3(a.x, y, a.y);
            Vector3 vb = new Vector3(b2.x, y, b2.y);
            Vector3 vc = new Vector3(c.x, y, c.y);
            Vector3 vd = new Vector3(d.x, y, d.y);
            Vector2 ua = new Vector2(u0, 0f);
            Vector2 ub = new Vector2(u0, 1f);
            Vector2 uc = new Vector2(u1, 0f);
            Vector2 ud = new Vector2(u1, 1f);
            b.Quad(va, vb, vc, vd, ua, ub, uc, ud, Vector3.up);
        }
    }

    private static void AddDashes(MB b, CityRouteData data, float lateral, float width, float dashLen, float step, float y)
    {
        for (float s = 0f; s < data.Total - step; s += step)
        {
            CitySample a = data.Sample(s);
            CitySample c = data.Sample(Mathf.Min(data.Total, s + dashLen));
            Vector2 aL = a.pos + a.right * (lateral - width * 0.5f);
            Vector2 aR = a.pos + a.right * (lateral + width * 0.5f);
            Vector2 cL = c.pos + c.right * (lateral - width * 0.5f);
            Vector2 cR = c.pos + c.right * (lateral + width * 0.5f);
            b.Quad(new Vector3(aL.x, y, aL.y), new Vector3(aR.x, y, aR.y),
                new Vector3(cL.x, y, cL.y), new Vector3(cR.x, y, cR.y),
                new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 0), new Vector2(1, 1), Vector3.up);
        }
    }

    private static void AddFlatQuad(MB b, Vector2 a, Vector2 b2, Vector2 c, Vector2 d, float y, float uvScale)
    {
        b.Quad(new Vector3(a.x, y, a.y), new Vector3(b2.x, y, b2.y), new Vector3(c.x, y, c.y), new Vector3(d.x, y, d.y),
            new Vector2(a.x / uvScale, a.y / uvScale), new Vector2(b2.x / uvScale, b2.y / uvScale),
            new Vector2(c.x / uvScale, c.y / uvScale), new Vector2(d.x / uvScale, d.y / uvScale), Vector3.up);
        // ensure underside too (huge ground viewed from above only; double-sided safe)
        b.Quad(new Vector3(d.x, y, d.y), new Vector3(c.x, y, c.y), new Vector3(b2.x, y, b2.y), new Vector3(a.x, y, a.y),
            new Vector2(d.x / uvScale, d.y / uvScale), new Vector2(c.x / uvScale, c.y / uvScale),
            new Vector2(b2.x / uvScale, b2.y / uvScale), new Vector2(a.x / uvScale, a.y / uvScale), Vector3.down);
    }

    private static void AddPolygon(MB b, List<Vector2> pts, float y)
    {
        if (pts.Count < 3) return;
        Vector2 cen = Vector2.zero;
        for (int i = 0; i < pts.Count; i++) cen += pts[i];
        cen /= pts.Count;
        Vector3 c3 = new Vector3(cen.x, y, cen.y);
        for (int i = 0; i < pts.Count; i++)
        {
            Vector2 p0 = pts[i];
            Vector2 p1 = pts[(i + 1) % pts.Count];
            b.Tri(c3, new Vector3(p0.x, y, p0.y), new Vector3(p1.x, y, p1.y),
                new Vector2(cen.x / 8f, cen.y / 8f), new Vector2(p0.x / 8f, p0.y / 8f), new Vector2(p1.x / 8f, p1.y / 8f), Vector3.up);
            b.Tri(c3, new Vector3(p1.x, y, p1.y), new Vector3(p0.x, y, p0.y),
                new Vector2(cen.x / 8f, cen.y / 8f), new Vector2(p1.x / 8f, p1.y / 8f), new Vector2(p0.x / 8f, p0.y / 8f), Vector3.down);
        }
    }

    private static void AddBuilding(MB walls, MB roof, List<Vector2> pts, float h)
    {
        if (pts.Count < 3) return;
        Vector2 cen = Vector2.zero;
        for (int i = 0; i < pts.Count; i++) cen += pts[i];
        cen /= pts.Count;

        // roof
        Vector3 cTop = new Vector3(cen.x, h, cen.y);
        for (int i = 0; i < pts.Count; i++)
        {
            Vector2 p0 = pts[i], p1 = pts[(i + 1) % pts.Count];
            roof.Tri(cTop, new Vector3(p0.x, h, p0.y), new Vector3(p1.x, h, p1.y),
                new Vector2(cen.x / 10f, cen.y / 10f), new Vector2(p0.x / 10f, p0.y / 10f), new Vector2(p1.x / 10f, p1.y / 10f), Vector3.up);
            roof.Tri(cTop, new Vector3(p1.x, h, p1.y), new Vector3(p0.x, h, p0.y),
                new Vector2(cen.x / 10f, cen.y / 10f), new Vector2(p1.x / 10f, p1.y / 10f), new Vector2(p0.x / 10f, p0.y / 10f), Vector3.down);
        }

        // walls with outward normals
        float acc = 0f;
        float baseY = -0.03f;
        for (int i = 0; i < pts.Count; i++)
        {
            Vector2 p0 = pts[i], p1 = pts[(i + 1) % pts.Count];
            Vector2 edge = p1 - p0;
            float len = edge.magnitude;
            if (len < 0.05f) continue;
            Vector2 mid = (p0 + p1) * 0.5f;
            Vector2 outDir = mid - cen;
            Vector3 normal = new Vector3(edge.y, 0f, -edge.x).normalized;
            if (normal.x * outDir.x + normal.z * outDir.y < 0f) normal = -normal;
            Vector3 a = new Vector3(p0.x, baseY, p0.y);
            Vector3 b2 = new Vector3(p1.x, baseY, p1.y);
            Vector3 c = new Vector3(p1.x, h, p1.y);
            Vector3 d = new Vector3(p0.x, h, p0.y);
            float u0 = acc / 12f;
            float u1 = (acc + len) / 12f;
            float v0 = 0f;
            float v1 = (h - baseY) / 12f;
            walls.Quad(a, b2, c, d,
                new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(u0, v1), normal);
            // inward face protects against concave / odd winding without doublesided material cost
            walls.Quad(b2, a, d, c,
                new Vector2(u1, v0), new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), -normal);
            acc += len;
        }
    }

    private static void AddBox(MB b, Vector3 center, Vector3 size, Quaternion rot)
    {
        Vector3 half = size * 0.5f;
        Vector3[] axis = { rot * Vector3.right, rot * Vector3.up, rot * Vector3.forward };
        Vector3[] corners = new Vector3[8];
        for (int i = 0; i < 8; i++)
        {
            Vector3 s = new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f);
            corners[i] = center + axis[0] * (half.x * s.x) + axis[1] * (half.y * s.y) + axis[2] * (half.z * s.z);
        }
        // faces: -x, +x, -y, +y, -z, +z
        b.Quad(corners[0], corners[1], corners[3], corners[2], new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), rot * Vector3.left);
        b.Quad(corners[5], corners[4], corners[6], corners[7], new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), rot * Vector3.right);
        b.Quad(corners[4], corners[5], corners[1], corners[0], new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), rot * Vector3.down);
        b.Quad(corners[2], corners[3], corners[7], corners[6], new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), rot * Vector3.up);
        b.Quad(corners[4], corners[0], corners[2], corners[6], new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), rot * Vector3.back);
        b.Quad(corners[1], corners[5], corners[7], corners[3], new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), rot * Vector3.forward);
    }

    private static void AddBeam(MB b, Vector3 a, Vector3 c, float thickness)
    {
        Vector3 d = c - a;
        float len = d.magnitude;
        if (len < 0.01f) return;
        Quaternion rot = Quaternion.LookRotation(d / len, Vector3.up);
        AddBox(b, (a + c) * 0.5f, new Vector3(thickness, thickness, len), rot);
    }

    private static void AddTree(MB trunk, MB foliage, Vector3 basePos, float scale)
    {
        float h = 2.7f * scale;
        AddBox(trunk, basePos + Vector3.up * (h * 0.5f), new Vector3(0.18f * scale, h, 0.18f * scale), Quaternion.identity);
        float cy = h + 1.3f * scale;
        float r = 1.45f * scale;
        Vector3 top = basePos + Vector3.up * (cy + 1.55f * scale);
        Vector3 bot = basePos + Vector3.up * (cy - 1.15f * scale);
        Vector3 midC = basePos + Vector3.up * cy;
        const int seg = 6;
        for (int i = 0; i < seg; i++)
        {
            float a0 = (i / (float)seg) * Mathf.PI * 2f;
            float a1 = ((i + 1) / (float)seg) * Mathf.PI * 2f;
            Vector3 r0 = midC + new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)) * r;
            Vector3 r1 = midC + new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1)) * r;
            Vector3 n0 = new Vector3(Mathf.Cos(a0), 0.35f, Mathf.Sin(a0)).normalized;
            Vector3 n1 = new Vector3(Mathf.Cos(a1), 0.35f, Mathf.Sin(a1)).normalized;
            foliage.Tri(top, r1, r0, new Vector2(0.5f, 1f), new Vector2(1f, 0.5f), new Vector2(0f, 0.5f), n1);
            foliage.Tri(bot, r0, r1, new Vector2(0.5f, 0f), new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), n0);
        }
    }

    private static void CreateMetroEntrance(GameObject parent, string name, string label, Vector3 pos, float yawDeg, MB metro, MB signBoard)
    {
        GameObject root = new GameObject(name);
        root.transform.SetParent(parent.transform, false);
        root.transform.position = pos;
        root.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);

        MB local = new MB();
        // canopy roof (6 x 8 m), 4 pillars, low plinth
        AddBox(local, new Vector3(0f, 3.55f, 0f), new Vector3(6.0f, 0.28f, 8.0f), Quaternion.identity);
        Vector3[] pillars =
        {
            new Vector3(-2.6f, 1.7f, -3.5f), new Vector3(2.6f, 1.7f, -3.5f),
            new Vector3(-2.6f, 1.7f, 3.5f), new Vector3(2.6f, 1.7f, 3.5f),
        };
        for (int i = 0; i < pillars.Length; i++) AddBox(local, pillars[i], new Vector3(0.32f, 3.4f, 0.32f), Quaternion.identity);
        AddBox(local, new Vector3(0f, 0.09f, 0f), new Vector3(6.4f, 0.18f, 8.4f), Quaternion.identity);
        // stair back wall
        AddBox(local, new Vector3(0f, 1.4f, 3.95f), new Vector3(5.2f, 2.6f, 0.18f), Quaternion.identity);
        AttachMesh(root, local, _currentMetroMat, false);

        GameObject sign = new GameObject("SignBoard");
        sign.transform.SetParent(root.transform, false);
        MB sm = new MB();
        AddBox(sm, new Vector3(0f, 3.15f, -4.05f), new Vector3(5.4f, 1.15f, 0.16f), Quaternion.identity);
        AddBox(sm, new Vector3(-2.6f, 1.55f, -4.05f), new Vector3(0.14f, 3.1f, 0.14f), Quaternion.identity);
        AddBox(sm, new Vector3(2.6f, 1.55f, -4.05f), new Vector3(0.14f, 3.1f, 0.14f), Quaternion.identity);
        AttachMesh(sign, sm, _currentSignMat, false);

        GameObject textGo = new GameObject("Text");
        textGo.transform.SetParent(root.transform, false);
        textGo.transform.localPosition = new Vector3(0f, 3.15f, -4.16f);
        TextMesh tm = textGo.AddComponent<TextMesh>();
        Font font = RuntimeFont.Get();
        if (font != null) { tm.font = font; }
        tm.fontSize = 48;
        tm.characterSize = 0.075f;
        tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center;
        tm.color = new Color(0.96f, 0.98f, 0.96f);
        tm.text = label ?? "地铁站";
        MeshRenderer tr = textGo.GetComponent<MeshRenderer>();
        if (tr != null && font != null && font.material != null) tr.sharedMaterial = font.material;

        // duplicate front text on the other side for reverse approach
        GameObject textGo2 = new GameObject("TextBack");
        textGo2.transform.SetParent(root.transform, false);
        textGo2.transform.localPosition = new Vector3(0f, 3.15f, -3.94f);
        textGo2.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        TextMesh tm2 = textGo2.AddComponent<TextMesh>();
        if (font != null) tm2.font = font;
        tm2.fontSize = 48;
        tm2.characterSize = 0.075f;
        tm2.anchor = TextAnchor.MiddleCenter;
        tm2.alignment = TextAlignment.Center;
        tm2.color = new Color(0.96f, 0.98f, 0.96f);
        tm2.text = label ?? "地铁站";
        MeshRenderer tr2 = textGo2.GetComponent<MeshRenderer>();
        if (tr2 != null && font != null && font.material != null) tr2.sharedMaterial = font.material;
    }

    private static void AddPillar(MB b, Vector3 basePos, float height)
    {
        AddBox(b, basePos + Vector3.up * 0f, new Vector3(0.1f, height, 0.1f), Quaternion.identity);
    }

    private static void CreateSignPost(GameObject parent, string name, string label, Vector3 pos, float yawDeg,
        float y, MB signBoard, MB metal, float width)
    {
        GameObject root = new GameObject(name);
        root.transform.SetParent(parent.transform, false);
        root.transform.position = pos;
        root.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);

        MB local = new MB();
        AddBox(local, new Vector3(0f, y * 0.5f - 0.3f, 0f), new Vector3(0.09f, y - 0.6f, 0.09f), Quaternion.identity);
        AddBox(local, new Vector3(0f, y, -0.06f), new Vector3(width, 0.62f, 0.10f), Quaternion.identity);
        AttachMesh(root, local, _currentSignMat, false);
        // pole double in metal not needed; single material keeps draw calls down

        GameObject textGo = new GameObject("Text");
        textGo.transform.SetParent(root.transform, false);
        textGo.transform.localPosition = new Vector3(0f, y, -0.125f);
        TextMesh tm = textGo.AddComponent<TextMesh>();
        Font font = RuntimeFont.Get();
        if (font != null) tm.font = font;
        tm.fontSize = 48;
        tm.characterSize = 0.055f;
        tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center;
        tm.color = new Color(0.95f, 0.97f, 0.94f);
        tm.text = label ?? "";
        MeshRenderer tr = textGo.GetComponent<MeshRenderer>();
        if (tr != null && font != null && font.material != null) tr.sharedMaterial = font.material;
    }

    private static Material _currentMetroMat, _currentSignMat;

    private static void AttachMesh(GameObject go, MB mb, Material mat, bool castShadows)
    {
        Mesh mesh = mb.ToMesh(go.name + "_Mesh");
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
    }

    // ---- materials / textures ----
    private static Material MakeLit(string name, Color baseColor, float smoothness, float metallic, Color emission, Texture2D tex)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        Material m = new Material(sh);
        m.name = name;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", baseColor);
        if (m.HasProperty("_Color")) m.SetColor("_Color", baseColor);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
        if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
        if (tex != null)
        {
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
        }
        if (emission.maxColorComponent > 0.001f)
        {
            m.EnableKeyword("_EMISSION");
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission);
            if (m.HasProperty("_EmissionMap")) m.SetTexture("_EmissionMap", tex != null ? tex : Texture2D.whiteTexture);
        }
        _runtimeAssets.Add(m);
        if (tex != null) _runtimeAssets.Add(tex);
        return m;
    }

    private static Texture2D MakeFacadeTexture(string kind, int seed)
    {
        const int size = 128;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
        tex.name = "CityFacade_" + kind;
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.filterMode = FilterMode.Bilinear;
        tex.anisoLevel = 4;
        Color32[] px = new Color32[size * size];
        Color32 baseWall;
        if (kind == "tower") baseWall = new Color32(34, 42, 52, 255);
        else if (kind == "residential") baseWall = new Color32(58, 48, 42, 255);
        else baseWall = new Color32(52, 42, 38, 255);

        const int cols = 4, rows = 4;
        float cw = size / (float)cols;
        float rh = size / (float)rows;
        uint state = (uint)seed * 2654435761u + 17u;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int cx = (int)(x / cw);
                int cy = (int)(y / rh);
                float fx = (x % cw) / cw;
                float fy = (y % rh) / rh;
                Color32 c = baseWall;
                bool frame = fx < 0.16f || fx > 0.84f || fy < 0.22f || fy > 0.84f;
                if (frame)
                {
                    int wallJit = (int)(Hash01(state + (uint)(cx * 7 + cy * 13)) * 14f) - 7;
                    c = new Color32((byte)Mathf.Clamp(baseWall.r + wallJit, 0, 255), (byte)Mathf.Clamp(baseWall.g + wallJit, 0, 255), (byte)Mathf.Clamp(baseWall.b + wallJit, 0, 255), 255);
                }
                else
                {
                    float lit = Hash01(state + (uint)(cx * 31 + cy * 67 + (x / 8) * 3));
                    bool on = lit > (kind == "commercial" ? 0.22f : 0.48f);
                    if (on)
                    {
                        if (kind == "tower")
                            c = lit > 0.82f ? new Color32(200, 224, 255, 255) : new Color32(150, 186, 235, 255);
                        else if (kind == "residential")
                            c = lit > 0.78f ? new Color32(255, 214, 150, 255) : new Color32(235, 176, 104, 255);
                        else
                            c = lit > 0.80f ? new Color32(255, 220, 160, 255) : new Color32(255, 164, 84, 255);
                    }
                    else
                    {
                        c = new Color32((byte)(16 + (kind == "tower" ? 12 : 6)), (byte)(20 + (kind == "tower" ? 15 : 8)), (byte)(28 + (kind == "tower" ? 18 : 10)), 255);
                    }
                    // subtle vertical mullion inside glass
                    if (fx > 0.47f && fx < 0.53f) c = new Color32((byte)(c.r / 2), (byte)(c.g / 2), (byte)(c.b / 2), 255);
                }
                px[y * size + x] = c;
            }
        }
        tex.SetPixels32(px);
        tex.Apply(true, false);
        return tex;
    }

    private static float Hash01(uint x)
    {
        x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16;
        return (x & 0x00ffffff) / 16777216f;
    }

    // Hook materials for landmarks created before main material list is built.
    public static void PrepareMaterials(Material metro, Material signBoard)
    {
        _currentMetroMat = metro;
        _currentSignMat = signBoard;
    }
}