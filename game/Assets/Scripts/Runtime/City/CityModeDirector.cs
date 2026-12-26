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

    /// <summary>P10 菜单入口：0=按命令行/环境变量自动判断，1=强制进入城市模式，-1=强制停在主菜单（跨场景重载保持）。</summary>
    public static int LaunchOverride = 0;

    public static bool IsCityRequested
    {
        get
        {
            if (LaunchOverride > 0) return true;
            if (LaunchOverride < 0) return false;
            if (HasArg(CityFlag)) return true;
            string v = Environment.GetEnvironmentVariable(ProbeEnv);
            return v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
        }
    }

    public bool Active { get; private set; }
    public CityInteractionDirector Interaction { get; private set; }
    public CityMainlineDirector Mainline { get; private set; }
    public CityRouteData Data { get; private set; }
    public CityWorldStats World { get; private set; }
    public int StaticBoxColliders { get { return World != null ? World.staticBoxColliders : 0; } }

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
    private Light _fillLight;
    private Material _citySky;
    private float _lastProgressS;
    private float _stuckTimer;
    private int _stuckCount;

    private bool _shotsEnabled;
    private string _shotDir;
    private int _shotIndex;
    private int _diagShot;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        SceneManager.sceneLoaded += HandleSceneLoaded;
        EnsureCityForCurrentScene();
    }

    private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        EnsureCityForCurrentScene();
    }

    private static void EnsureCityForCurrentScene()
    {
        if (!IsCityRequested) return;
        if (Instance != null) return;
        if (FindObjectOfType<CityModeDirector>() != null) return;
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
        // 2026-12-19：自动验证/后台运行静音开关（-mute）——不打扰用户，不影响任何玩法逻辑
        if (HasArg("-mute")) AudioListener.volume = 0f;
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

        // P9 界面与交互补齐：正式 HUD、3D 仪表、店铺互动、拍照、见闻录/存档码、街景生命。
        GameObject interactionGo = new GameObject("[CityInteraction]");
        interactionGo.transform.SetParent(transform, false);
        Interaction = interactionGo.AddComponent<CityInteractionDirector>();
        Interaction.Init(this, _rider);

        // 2026-12-22 P0：默认 City 主线接入真实事件/分路段规则/7结局/防穿楼规则胶水
        GameObject mainlineGo = new GameObject("[CityMainlineDirector]");
        mainlineGo.transform.SetParent(transform, false);
        Mainline = mainlineGo.AddComponent<CityMainlineDirector>();
        Mainline.Init(this, _rider, Interaction);
        Mainline.AutoPilotChoiceAssist = HasArg(AutoFlag) || Environment.GetEnvironmentVariable(AutoEnv) == "1";
        if (Environment.GetEnvironmentVariable("SZDQ_CITY_CENSUS") == "1") _censusTimer = 6.0f;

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
        SyncLanePathCursor();
    }

    public void TeleportToS(float s)
    {
        TeleportToSInternal(s);
        RouteS = Mathf.Clamp(s, 0f, Data.Total);
        SyncLanePathCursor();
    }

    // 修复：AutoDrive 只在 _laneIdx-10..+40 局部窗口搜最近点，传送后若不同步 _laneIdx，
    // 循迹会朝传送前几千米外的旧航点打方向、斜穿车道（2026-12-22 主线实包 trace 实证）。
    private void SyncLanePathCursor()
    {
        Vector2[] path = EnsureLanePath();
        if (path == null || path.Length == 0 || _rider == null) return;
        Vector3 pos = _rider.transform.position;
        Vector2 here = new Vector2(pos.x, pos.z);
        float best = float.MaxValue;
        int bi = 0;
        for (int i = 0; i < path.Length; i++)
        {
            float dd = (path[i] - here).sqrMagnitude;
            if (dd < best) { best = dd; bi = i; }
        }
        _laneIdx = bi;
        _laneRefProg = _laneCum != null && bi < _laneCum.Length ? _laneCum[bi] : (float)bi;
        _noProgTimer = 0f;
        _recCooldown = 0f;
        _recMode = 0;
        _revTimer = 0f;
        _revDistBudget = 0f;
        _rider.SetAutoReverse(0f);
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
        _laneRefProg = -1f;
        _noProgTimer = 0f;
        _recCooldown = 0f;
        _recMode = 0;
        _revTimer = 0f;
        _revDistBudget = 0f;
        SyncLanePathCursor();
        if (on)
        {
            ResetRouteStats();
            _autoStartWall = Time.realtimeSinceStartup;
            _autoStartGame = Time.time;
            _logTimer = 0f;
            _stuckTimer = 0f;
            _stuckCount = 0;
            _lastProgressS = RouteS;
            if (_rider != null) { _rider.SetAutoDrive(true, 1f, 0f, 0f); _rider.SetAutoReverse(0f); }
            Debug.Log("[City] autopilot on s=" + RouteS.ToString("0.0", CultureInfo.InvariantCulture) + " timescale=" + Time.timeScale.ToString("0.##", CultureInfo.InvariantCulture));
        }
        else if (_rider != null)
        {
            _rider.SetAutoDrive(false, 0f, 0f, 0f);
            _rider.SetAutoReverse(0f);
            Debug.Log("[City] autopilot off s=" + RouteS.ToString("0.0", CultureInfo.InvariantCulture));
        }
    }

    public void ApplyAtmosphere()
    {
        if (_censusTimer > 0f && !_censusDone)
        {
            _censusTimer -= 0.5f;
            if (_censusTimer <= 0f) { _censusDone = true; RunCityRendererCensus(); }
        }
        Camera cam = Camera.main;
        if (cam != null)
        {
            cam.farClipPlane = Mathf.Max(cam.farClipPlane, 850f);
        }
        // P8.1：城市模式改用纯天空 HDRI（WinSky_Day = kloofendal puresky，无任何建筑/穹顶轮廓），
        // 运行时复制材质并染成黄昏暖调，避免 M0 照片天空盒与 WinSky_Dusk 的欧式穹顶进入画面。
        if (_citySky == null)
        {
            Material srcSky = Resources.Load<Material>("LookDev/WinSky_Day");
            if (srcSky != null)
            {
                _citySky = new Material(srcSky);
                _citySky.name = "CitySky_GoldenDusk";
                if (_citySky.HasProperty("_Tint")) _citySky.SetColor("_Tint", new Color(0.94f, 0.72f, 0.60f, 1f));
                if (_citySky.HasProperty("_Exposure")) _citySky.SetFloat("_Exposure", 0.82f);
                if (_citySky.HasProperty("_Rotation")) _citySky.SetFloat("_Rotation", 200f);
            }
        }
        if (_citySky != null)
        {
            RenderSettings.skybox = _citySky;
            if (Environment.GetEnvironmentVariable("SZDQ_AMBIENT_DGI") == "1") DynamicGI.UpdateEnvironment();
        }
        if (cam != null)
        {
            if (_citySky != null) cam.clearFlags = CameraClearFlags.Skybox;
            else
            {
                if (cam.clearFlags == CameraClearFlags.Skybox) cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.43f, 0.36f, 0.41f, 1f);
            }
        }
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogDensity = 0.00145f;
        RenderSettings.fogColor = new Color(0.56f, 0.47f, 0.47f, 1f);
        if (_fillLight == null)
        {
            GameObject lg = new GameObject("City_FillLight");
            lg.transform.SetParent(transform, false);
            _fillLight = lg.AddComponent<Light>();
            _fillLight.type = LightType.Directional;
            _fillLight.color = new Color(1.0f, 0.82f, 0.68f, 1f);
            _fillLight.intensity = 0.55f;
            _fillLight.shadows = LightShadows.None;
            lg.transform.rotation = Quaternion.Euler(34f, -28f, 0f);
        }
        if (Mainline != null) Mainline.ApplyWeatherVisualState();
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

    // 2026-12-19 录屏审查 X-02：非机动车道中心线（含路口圆弧）的离散折线，~1 m 一点；自动巡航在其上做纯追踪。
    // 关键：Sample(s) 在折点处 right 会瞬间跳 90°，直接取「中心线 + right·5.05」在折点会从 (5.05,0) 跳到 (0,-5.05)，
    // 两者之间连成一条斜穿路口的直线——这就是旧版斜切路口的根因，也是第一版修法在折点打转的原因。
    // 现在按中心线折线逐段偏移，并在每个折点以中心线顶点为圆心、半径 5.05 m 沿转向扫一段圆弧（与 AddRibbon 的圆弧接头同几何）。
    private static Vector2 LaneRight(Vector2 dir) { float l = dir.magnitude; if (l < 0.00001f) return new Vector2(1f, 0f); return new Vector2(-dir.y / l, dir.x / l); }
    private static Vector2 LaneRot(Vector2 v, float ang) { float c = Mathf.Cos(ang), s = Mathf.Sin(ang); return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c); }
    private Vector2[] _lanePath;
    private float[] _laneCum; // 车道折线逐点累计弧长（m）：发卡弯 Voronoi 区 routeS 会平台化，停滞判定必须用车道弧长进展
    private int _laneIdx;
    private float _laneRefProg = -1f;
    private float _noProgTimer;
    private float _recCooldown;
    private float _revTimer;
    private float _censusTimer = -1f;
    private bool _censusDone;
    private const float LanePathStep = 1.0f;
    // r7e (2026-12-24)：与离线多帧率闭环仿真逐行一致的非机动车道折线生成器。
    // 先按 Sample(s) 的 right 偏移 5.05m，做逐点交替投影（POCS）把 lateral 推到 >=4.95；
    // 再按 1.0m 弧长均匀重采样 + 先平滑后投影 + 纯投影精修，保证相邻间距均匀、无路口折叠跳步。
    private Vector2 ProjectLanePoint(float x, float y, float x0, float y0, float sk, float targetLat, float maxDisp, int innerIters, float stepCap)
    {
        for (int it = 0; it < innerIters; it++)
        {
            CityQuery cq = Data.Query(x, y, sk);
            float rlat = cq.lateral;
            if (rlat >= targetLat) break;
            float rhr = cq.headingDeg * Mathf.Deg2Rad;
            float nrx = -Mathf.Cos(rhr), nry = Mathf.Sin(rhr);
            float d = Mathf.Min(stepCap, targetLat - rlat);
            x += nrx * d;
            y += nry * d;
            float dx = x - x0, dy = y - y0;
            float dl = Mathf.Sqrt(dx * dx + dy * dy);
            if (dl > maxDisp)
            {
                x = x0 + dx * (maxDisp / dl);
                y = y0 + dy * (maxDisp / dl);
            }
        }
        return new Vector2(x, y);
    }

    private List<Vector2> ResampleLanePath(List<Vector2> src, float step)
    {
        int n0 = src.Count;
        float[] cl = new float[n0];
        cl[0] = 0f;
        for (int i = 1; i < n0; i++) cl[i] = cl[i - 1] + Vector2.Distance(src[i - 1], src[i]);
        float tot = cl[n0 - 1];
        int m = Mathf.Max(1, Mathf.RoundToInt(tot / step));
        List<Vector2> outp = new List<Vector2>(m + 1);
        int idx = 0;
        for (int j = 0; j <= m; j++)
        {
            float td = Mathf.Min(tot, j * (tot / m));
            while (idx + 1 < n0 - 1 && cl[idx + 1] < td) idx++;
            float segL = Mathf.Max(0.000001f, cl[idx + 1] - cl[idx]);
            float t = Mathf.Clamp01((td - cl[idx]) / segL);
            outp.Add(Vector2.LerpUnclamped(src[idx], src[idx + 1], t));
        }
        return outp;
    }

    private Vector2[] EnsureLanePath()
    {
        if (_lanePath != null) return _lanePath;
        float total = Data.Total;
        float step = 0.8f;
        int n = Mathf.CeilToInt(total / step);
        List<Vector2> lp = new List<Vector2>(n + 1);
        for (int k = 0; k <= n; k++)
        {
            float sk = Mathf.Min(total, k * step);
            CitySample cs = Data.Sample(sk);
            float x0 = cs.pos.x + cs.right.x * BikeLaneCenterLateral;
            float y0 = cs.pos.y + cs.right.y * BikeLaneCenterLateral;
            lp.Add(ProjectLanePoint(x0, y0, x0, y0, sk, 4.95f, 4.5f, 12, 2.5f));
        }
        for (int outer = 0; outer < 10; outer++)
        {
            lp = ResampleLanePath(lp, 1.0f);
            int nc = lp.Count;
            float[] nx = new float[nc], ny = new float[nc];
            for (int k = 0; k < nc; k++) { nx[k] = lp[k].x; ny[k] = lp[k].y; }
            for (int k = 1; k < nc - 1; k++)
            {
                nx[k] = lp[k].x + 0.25f * ((lp[k - 1].x + lp[k + 1].x) * 0.5f - lp[k].x);
                ny[k] = lp[k].y + 0.25f * ((lp[k - 1].y + lp[k + 1].y) * 0.5f - lp[k].y);
            }
            float skStep = total / (nc - 1);
            for (int k = 0; k < nc; k++)
            {
                float sk = Mathf.Min(total, k * skStep);
                Vector2 p = ProjectLanePoint(nx[k], ny[k], lp[k].x, lp[k].y, sk, 4.75f, 2.2f, 5, 0.9f);
                nx[k] = p.x; ny[k] = p.y;
            }
            lp = new List<Vector2>(nc);
            for (int k = 0; k < nc; k++) lp.Add(new Vector2(nx[k], ny[k]));
        }
        for (int pass = 0; pass < 3; pass++)
        {
            lp = ResampleLanePath(lp, 1.0f);
            int nc = lp.Count;
            float skStep = total / (nc - 1);
            List<Vector2> nl = new List<Vector2>(nc);
            for (int k = 0; k < nc; k++)
            {
                float sk = Mathf.Min(total, k * skStep);
                nl.Add(ProjectLanePoint(lp[k].x, lp[k].y, lp[k].x, lp[k].y, sk, 4.75f, 1.6f, 6, 0.8f));
            }
            lp = nl;
        }
        lp = ResampleLanePath(lp, 1.0f);
        {
            int nc = lp.Count;
            float skStep = total / (nc - 1);
            List<Vector2> fl = new List<Vector2>(nc);
            for (int k = 0; k < nc; k++)
            {
                float sk = Mathf.Min(total, k * skStep);
                fl.Add(ProjectLanePoint(lp[k].x, lp[k].y, lp[k].x, lp[k].y, sk, 4.35f, 0.8f, 4, 0.4f));
            }
            lp = fl;
        }
        _lanePath = lp.ToArray();
        _laneCum = new float[_lanePath.Length];
        float cumLen = 0f;
        for (int ci = 1; ci < _lanePath.Length; ci++)
        {
            cumLen += Vector2.Distance(_lanePath[ci - 1], _lanePath[ci]);
            _laneCum[ci] = cumLen;
        }
        _laneIdx = 0;
        return _lanePath;
    }
    private int _recMode;
    private float _revDistBudget;

    private static Vector2 LanePointAhead(Vector2[] path, int baseBi, float distAhead)
    {
        int n = path.Length;
        float acc = 0f;
        Vector2 prev = path[baseBi];
        Vector2 aim = path[Mathf.Min(n - 1, baseBi + 1)];
        for (int i = baseBi + 1; i < n; i++)
        {
            float sg = Vector2.Distance(prev, path[i]);
            if (acc + sg >= distAhead)
                return Vector2.Lerp(prev, path[i], Mathf.Clamp01((distAhead - acc) / Mathf.Max(0.0001f, sg)));
            acc += sg; prev = path[i]; aim = path[i];
        }
        return aim;
    }

    private bool IsExternalAutoFreeze(out bool modalOrPause)
    {
        modalOrPause = GameMenuController.IsCityPaused
            || (Interaction != null && (Interaction.EncounterModalOpen || Interaction.ShopOpen || Interaction.JournalOpen || Interaction.PhotoMode || Interaction.IsModalOpen || Interaction.RideComplete));
        if (modalOrPause) return true;
        // 跨层硬直/受伤停顿（Interaction 硬直或异常状态）在更后执行序 FreezeMotion 写入 _brake=1/_throttle=0：
        // 下一帧 AutoDrive 看到的仍是上帧冻结残留（非 AutoDrive 自己输出的刹车），识别后冻结期间不计停滞、不倒退。
        float spd = _rider != null ? _rider.SpeedKmh / 3.6f : 0f;
        bool looksFrozen = _rider != null && _rider.Brake01 > 0.99f && _rider.Throttle01 < 0.01f && spd < 0.05f
            && _recMode == 0 && _noProgTimer > 0.15f;
        return looksFrozen;
    }

    private void AutoDrive(CityQuery q, Vector3 pos)
    {
        float total = Data.Total;
        if (q.s >= total - 3.0f)
        {
            _rider.SetAutoReverse(0f);
            FinishAuto(q.s);
            return;
        }

        Vector2[] path = EnsureLanePath();
        int n = path.Length;
        Vector2 here = new Vector2(pos.x, pos.z);
        // 在上一帧最近点附近窗口找最近车道点，避免平行近邻支路间跳索引。
        int lo = Mathf.Max(0, _laneIdx - 16), hi = Mathf.Min(n - 1, _laneIdx + 45);
        float best = float.MaxValue; int bi = _laneIdx;
        for (int i = lo; i <= hi; i++)
        {
            float dd = (path[i] - here).sqrMagnitude;
            if (dd < best) { best = dd; bi = i; }
        }
        _laneIdx = bi;

        float progNow = (_laneCum != null && bi >= 0 && bi < _laneCum.Length) ? _laneCum[bi] : (float)bi;
        float speedMs = _rider.SpeedKmh / 3.6f;
        float look = Mathf.Clamp(2.2f + speedMs * 0.34f, 2.2f, 5.8f);
        Vector2 aim = LanePointAhead(path, bi, look);
        Vector2 delta = aim - here;
        float desiredYaw = Mathf.Atan2(delta.x, delta.y) * Mathf.Rad2Deg;
        float currentYaw = _rider.transform.eulerAngles.y;
        float err = Mathf.DeltaAngle(currentYaw, desiredYaw);

        Vector2 dseg = path[Mathf.Min(n - 1, bi + 1)] - path[Mathf.Max(0, bi - 1)];
        float dsegLen = dseg.magnitude;
        Vector2 nright = dsegLen > 0.000001f ? new Vector2(-dseg.y / dsegLen, dseg.x / dsegLen) : new Vector2(1f, 0f);
        float crossM = (here.x - path[bi].x) * nright.x + (here.y - path[bi].y) * nright.y;
        err += Mathf.Clamp(crossM * 30f, -30f, 30f);

        // r7e 闭环验证参数（alat=1.25, abr=1.2, cross_k=30, kap_min=0.04, vc_min=1.5, cruise_cap=6.4, lat_soft=7.6）：
        // 前瞻 48m 外接圆曲率限速 + 窄死区油门(>0.05)/刹车(<-0.08) 避免松油门滑行蠕行；L1/L2 进展阈值 1.2m 防推车自锁。
        const float aLatMax = 1.25f;
        const float aBrake = 1.2f;
        float vcap = _rider.ComputeMaxSpeedMs() * 0.95f;
        float vcr = Mathf.Min(6.4f, vcap);
        float va = vcr;
        float sh = _laneCum[bi];
        int kmax = Mathf.Min(n - 2, bi + 95);
        for (int j = bi + 1; j <= kmax; j++)
        {
            float da = _laneCum[j] - sh;
            if (da > 48f) break;
            int k0 = Mathf.Max(0, j - 3), k2 = Mathf.Min(n - 1, j + 3);
            Vector2 p0 = path[k0], p1 = path[j], p2 = path[k2];
            float abx = p1.x - p0.x, abz = p1.y - p0.y;
            float bcx = p2.x - p1.x, bcz = p2.y - p1.y;
            float la = Mathf.Sqrt(abx * abx + abz * abz);
            float lb = Mathf.Sqrt(bcx * bcx + bcz * bcz);
            float dcx = p2.x - p0.x, dcz = p2.y - p0.y;
            float lc = Mathf.Sqrt(dcx * dcx + dcz * dcz);
            if (la < 0.8f || lb < 0.8f || lc < 0.8f) continue;
            float kap = 2f * Mathf.Abs(abx * bcz - abz * bcx) / Mathf.Max(0.0001f, la * lb * lc);
            if (kap < 0.04f) continue;
            float vc = Mathf.Clamp(Mathf.Sqrt(aLatMax / kap), 1.5f, vcr);
            float vn = Mathf.Sqrt(vc * vc + 2f * aBrake * Mathf.Max(0f, da - 0.6f));
            if (vn < va) va = vn;
        }
        va = Mathf.Min(va, vcap);

        float steer = Mathf.Clamp(err / 11f, -1f, 1f);
        float dv = va - speedMs;
        float throttle = dv > 0.05f ? Mathf.Clamp01(0.16f + dv * 0.9f) : 0f;
        float brake = dv < -0.08f ? Mathf.Clamp01((-dv - 0.08f) * 1.05f) : 0f;
        if (Mathf.Abs(err) > 22f) throttle = Mathf.Min(throttle, 0.45f);
        if (Mathf.Abs(err) > 42f && speedMs > 3.0f) { throttle = 0f; brake = Mathf.Max(brake, 0.35f); }
        if (Mathf.Abs(q.lateral) > 7.6f)
        {
            throttle = Mathf.Min(throttle, 0.5f);
            brake = Mathf.Max(brake, 0.12f);
        }

        bool modalOrPause;
        bool frozenNow = IsExternalAutoFreeze(out modalOrPause);
        float dt = Time.deltaTime;
        if (_laneRefProg < 0f) _laneRefProg = progNow;
        if (progNow > _laneRefProg + 1.2f)
        {
            _laneRefProg = progNow;
            _noProgTimer = 0f;
        }
        else if (!frozenNow)
        {
            _noProgTimer += dt;
        }
        else
        {
            _noProgTimer = Mathf.Max(0f, _noProgTimer - dt * 0.5f);
        }

        _recCooldown = Mathf.Max(0f, _recCooldown - dt);
        float autoRev = 0f;

        if (_recMode == 2)
        {
            _revTimer -= dt;
            _revDistBudget -= 0.95f * dt;
            autoRev = 0.95f;
            steer = Mathf.Clamp(-err / 10f, -1f, 1f) * 0.7f;
            throttle = 0f;
            brake = 0f;
            if (frozenNow || _revTimer <= 0f || _revDistBudget <= 0f)
            {
                _recMode = 0;
                autoRev = 0f;
                _noProgTimer = 0f;
                _laneRefProg = progNow;
                _recCooldown = 4.0f;
            }
        }
        else if (_recMode == 1)
        {
            _revTimer -= dt;
            Vector2 aim2 = LanePointAhead(path, bi, 4.5f);
            Vector2 delta2 = aim2 - here;
            float err2 = Mathf.DeltaAngle(currentYaw, Mathf.Atan2(delta2.x, delta2.y) * Mathf.Rad2Deg) + Mathf.Clamp(crossM * 26f, -30f, 30f);
            steer = Mathf.Clamp(err2 / 10f, -1f, 1f);
            throttle = 0.75f;
            brake = speedMs < 3.0f ? 0f : 0.15f;
            if (frozenNow || progNow > _laneRefProg + 2.5f || _revTimer <= 0f)
            {
                _recMode = 0;
                _laneRefProg = progNow;
                _noProgTimer = 0f;
                _recCooldown = 3.0f;
            }
        }

        if (_recMode == 0 && _recCooldown <= 0f && !frozenNow)
        {
            if (_noProgTimer > 11.0f)
            {
                _recMode = 2;
                _revTimer = 0.85f;
                _revDistBudget = 1.0f;
                _stuckCount++;
                Debug.LogWarning("[City] autopilot recovery L2 short-reverse s=" + q.s.ToString("0.0", CultureInfo.InvariantCulture)
                    + " lat=" + q.lateral.ToString("0.00", CultureInfo.InvariantCulture)
                    + " laneProg=" + progNow.ToString("0.0", CultureInfo.InvariantCulture));
            }
            else if (_noProgTimer > 5.5f)
            {
                _recMode = 1;
                _revTimer = 2.5f;
                Debug.Log("[City] autopilot recovery L1 creep s=" + q.s.ToString("0.0", CultureInfo.InvariantCulture)
                    + " lat=" + q.lateral.ToString("0.00", CultureInfo.InvariantCulture));
            }
        }

        _rider.SetAutoDrive(true, throttle, brake, steer);
        _rider.SetAutoReverse(autoRev);
    }
    private void RunCityRendererCensus()
    {
        try
        {
            MeshRenderer[] mrs = FindObjectsOfType<MeshRenderer>();
            int activeCount = 0, shadowOn = 0, subMeshSum = 0;
            Dictionary<string, int[]> byKey = new Dictionary<string, int[]>(); // key -> [renderers, subMeshes]
            for (int i = 0; i < mrs.Length; i++)
            {
                MeshRenderer mr = mrs[i];
                if (mr == null || !mr.enabled || !mr.gameObject.activeInHierarchy) continue;
                activeCount++;
                if (mr.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off) shadowOn++;
                int sub = mr.sharedMaterials != null && mr.sharedMaterials.Length > 0 ? mr.sharedMaterials.Length : 1;
                subMeshSum += sub;
                string rootName = mr.transform.root != null ? mr.transform.root.name : "?";
                string pName = mr.transform.parent != null ? mr.transform.parent.name : "?";
                string matName = mr.sharedMaterial != null ? mr.sharedMaterial.name : "null";
                string key = rootName + "/" + pName + " mat=" + matName + " sh=" + (mr.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off ? 1 : 0);
                int[] v;
                if (!byKey.TryGetValue(key, out v)) { v = new int[2]; byKey[key] = v; }
                v[0]++; v[1] += sub;
            }
            List<KeyValuePair<string, int[]>> list = new List<KeyValuePair<string, int[]>>(byKey);
            list.Sort(delegate (KeyValuePair<string, int[]> a, KeyValuePair<string, int[]> b) { return b.Value[1].CompareTo(a.Value[1]); });
            Debug.Log("[CityCensus] activeMR=" + activeCount + " shadowOnMR=" + shadowOn + " subMeshSum=" + subMeshSum + " topBuckets=" + list.Count);
            int topN = Mathf.Min(25, list.Count);
            for (int i = 0; i < topN; i++)
                Debug.Log("[CityCensus] #" + i + " subMeshes=" + list[i].Value[1] + " renderers=" + list[i].Value[0] + " " + list[i].Key);
        }
        catch (Exception ce)
        {
            Debug.LogWarning("[CityCensus] failed: " + ce.Message);
        }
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
        if (CityInteractionDirector.IsP9TourActive) return; // P9 巡览自己截图，避免两套截图互相干扰
        // 2026-12-19 X-02 排查用：仅在带 -cityshot-dir= 时触发，抓两张路口过弯的诊断帧
        float[] diagS = { 192f, 206f, 212f, 218f, 452f, 466f, 474f, 482f, 492f };
        while (_diagShot < diagS.Length && RouteS >= diagS[_diagShot])
        {
            CaptureShot("diag-s" + ((int)diagS[_diagShot]).ToString("000") + ".png");
            _diagShot++;
        }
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
        public int staticBoxColliders;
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
    private static readonly Color GroundColor = new Color(0.26f, 0.25f, 0.235f);
    // 线性空间真实沥青反照率（旧 0.25/0.34 在线性光照下被晒成浅灰与粉橙跑道）
    private static readonly Color RoadColor = new Color(0.145f, 0.155f, 0.170f);
    private static readonly Color BikeColor = new Color(0.20f, 0.13f, 0.105f); // 深圳耐候红棕沥青，哑光、低饱和
    private static readonly Color WalkColor = new Color(0.325f, 0.305f, 0.280f);
    private static readonly Color CurbColor = new Color(0.55f, 0.53f, 0.49f);
    private static readonly Color PaintWhite = new Color(0.86f, 0.86f, 0.82f);
    private static readonly Color PaintYellow = new Color(0.86f, 0.66f, 0.18f);
    private static readonly Color GreenColor = new Color(0.20f, 0.34f, 0.18f);
    private static readonly Color WaterColor = new Color(0.13f, 0.22f, 0.28f);
    private static readonly Color RoofColor = new Color(0.22f, 0.23f, 0.25f);
    private static readonly Color MetalColor = new Color(0.36f, 0.38f, 0.42f);
    private static readonly Color LampColor = new Color(1.0f, 0.76f, 0.42f);
    private static readonly Color FoliageColor = new Color(0.16f, 0.31f, 0.13f);
    private static readonly Color TrunkColor = new Color(0.26f, 0.19f, 0.13f);
    private static readonly Color MetroSteel = new Color(0.25f, 0.29f, 0.34f);
    private static readonly Color GlassColor = new Color(0.20f, 0.32f, 0.36f);
    private static readonly Color PaifangRed = new Color(0.55f, 0.10f, 0.075f);
    private static readonly Color SignDark = new Color(0.10f, 0.12f, 0.16f);

    private sealed class StaticBoxSpec
    {
        public Vector3 Center;
        public Vector3 Size;
        public Quaternion Rot;
    }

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
        string[] keys = { "ground", "road", "bike", "walk", "curb", "paintWhite", "paintYellow", "guardrail",
            "green", "water", "roof", "facadeTower", "facadeRes", "facadeComm", "shopfront",
            "neonWarm", "neonCyan", "neonRed", "paifang", "glass",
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

        // 2026-12-22 P0：给沿街街墙与楼体生成静态 BoxCollider（纯物理对象无 MeshRenderer，0 draw call）。
        // 公式与 AddStreetBlock / AddBuilding 的视觉体块完全一致，不穿楼也不侵占非机动车道走廊。
        var staticBoxes = new List<StaticBoxSpec>();
        void AddWallColliderSpec(Vector3 frontCenter, Vector3 tanArg, Vector3 rightArg, int side, float width, float depth, float height)
        {
            Vector3 outward = (rightArg * side).normalized;
            Vector3 tangent = tanArg.normalized;
            Vector3 center = frontCenter + outward * (depth * 0.5f) + Vector3.up * (height * 0.5f);
            center.y = height * 0.5f;
            staticBoxes.Add(new StaticBoxSpec
            {
                Center = center,
                Size = new Vector3(depth, height, width),
                Rot = Quaternion.LookRotation(tangent, Vector3.up)
            });
        }

        // ---- route corridor ----
        List<Vector2> rp = data.Points;
        AddRibbon(B("road"), rp, -5.0f, 4.0f, 0.02f, 6f); // 2026-12-19 X-02（十轮）：路面从 0 抬到 0.02，压过内侧转角的人行道扇形楔（1.2 cm），否则灰砖会盖到路口内的车行道/非机动车道（低于车道 0.05 不受影响）
        st.routeCorridorTriangles += B("road").TriCount;
        int bikeTri0 = B("bike").TriCount;
        AddRibbon(B("bike"), rp, 4.05f, 6.05f, 0.05f, 4f); // 2026-12-19 X-02（七轮）：抬高到 0.05 —— 旧值 0.004 会让 y=0.016 的 OSM 人行道(foot)色块在路口转角盖住非机动车道圆弧，0.022 与 0.016 仅差 6 mm 仍 z-fighting
        // 街道断面：人行道/前场铺装加宽到 12.9 m，接住沿街底商建筑；路缘石抬高收边，杜绝路侧黑色空洞。
        AddRibbon(B("walk"), rp, -16.5f, -5.02f, 0.012f, 3f);
        AddRibbon(B("walk"), rp, 6.07f, 16.5f, 0.012f, 3f);
        AddRibbon(B("curb"), rp, -5.26f, -5.02f, 0.020f, 1f);
        AddRibbon(B("curb"), rp, 6.05f, 6.29f, 0.020f, 1f);
        // 终点铺装广场：盖住路线尽头外的 OSM 草地色块，给「到达白石洲」镜头一个收束的地面
        CitySample endPl = data.Sample(data.Total);
        Vector3 eT = new Vector3(endPl.tangent.x, 0f, endPl.tangent.y);
        Vector3 eR = new Vector3(endPl.right.x, 0f, endPl.right.y);
        Vector3 eP0 = new Vector3(endPl.pos.x, 0.030f, endPl.pos.y) + eT * 0.4f;
        B("walk").Quad(eP0 - eR * 25f, eP0 + eR * 25f, eP0 + eR * 25f + eT * 30f, eP0 - eR * 25f + eT * 30f,
            new Vector2(0f, 0f), new Vector2(16.7f, 0f), new Vector2(16.7f, 10f), new Vector2(0f, 10f), Vector3.up);
        // edge / centre paint
        AddRibbon(B("paintWhite"), rp, -4.98f, -4.86f, 0.052f, 3f);
        AddRibbon(B("paintWhite"), rp, 3.82f, 3.94f, 0.052f, 3f);
        AddRibbon(B("paintWhite"), rp, 6.02f, 6.08f, 0.054f, 3f);
        AddRibbon(B("paintYellow"), rp, -0.35f, -0.21f, 0.052f, 3f);
        AddRibbon(B("paintYellow"), rp, -0.11f, 0.03f, 0.052f, 3f);
        // lane dashes on motor lane at -2.4 and +2.0
        AddDashes(B("paintWhite"), data, -2.4f, 0.11f, 3.2f, 9.0f, 0.052f);
        AddDashes(B("paintWhite"), data, 2.0f, 0.11f, 3.2f, 9.0f, 0.052f);
        st.routeVerts = B("road").VertCount;
        st.routeCorridorTriangles += (B("bike").TriCount - bikeTri0) + B("walk").TriCount + B("paintWhite").TriCount + B("paintYellow").TriCount;

        // guardrail: low metal barrier between motor lane and bike lane at lateral 4.02
        Vector3 prevPost = Vector3.zero;
        bool hasPrev = false;
        for (float s = 8f; s <= data.Total - 8f; s += 6f)
        {
            // 2026-12-19 X-02（七轮）：折点处 Sample(s) 的法线瞬间转向，按旧法连出的护栏梁会斜着横切
            // 非机动车道转角圆弧（自动巡航镜头里栏杆直接穿过车头）。折点前后 8.5 m 留口不立护栏，
            // 并断开梁的连接，路口转角让给斑马/过街开口。
            float dVert = 999f;
            for (int vi = 1; vi + 1 < data.Points.Count; vi++)
            {
                float dv = Mathf.Abs(s - data.Cum[vi]);
                if (dv < dVert) dVert = dv;
            }
            if (dVert < 8.5f) { hasPrev = false; continue; }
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

        // ---- 2026-12-26 白领通勤断面层次（纯视觉合并进既有 bucket，0 新 DC、0 新碰撞体，不碰走廊与 s 里程） ----
        // 旧两侧人行道各宽 10.4m 像广场：在路缘外 6.40–7.30m 加矮绿带树池，8.2m 外点缀果皮箱/电箱/共享单车停放架，把宽广场切回真实街廓。
        {
            int segIdx = 0;
            for (float s = 22f; s < data.Total - 34f; s += 11f, segIdx++)
            {
                bool nearVert = false;
                for (int vi = 1; vi + 1 < data.Points.Count; vi++)
                    if (Mathf.Abs(s - data.Cum[vi]) < 10f) { nearVert = true; break; }
                if (nearVert || segIdx % 6 == 5) continue; // 转角留口、每隔一段留单位车辆出入口
                CitySample sm = data.Sample(s);
                Vector3 tan3 = new Vector3(sm.tangent.x, 0f, sm.tangent.y);
                if (tan3.sqrMagnitude < 1e-4f) tan3 = Vector3.forward;
                tan3.Normalize();
                Quaternion rot = Quaternion.LookRotation(tan3, Vector3.up);
                for (int side = 1; side >= -1; side -= 2)
                {
                    // 用 sm.right（路线自带右向）计算横向偏移，保持与 bike/walk 丝带同一侧向基准
                    float latIn = side > 0 ? 6.40f : -6.55f;
                    float latOut = side > 0 ? 7.28f : -7.40f;
                    Vector2 pA2 = sm.pos + sm.right * latIn;
                    Vector2 pB2 = sm.pos + sm.right * latOut;
                    Vector3 cIn = new Vector3(pA2.x, 0.085f, pA2.y);
                    Vector3 cOut = new Vector3(pB2.x, 0.085f, pB2.y);
                    Vector2 mid2 = sm.pos + sm.right * ((latIn + latOut) * 0.5f);
                    Vector3 cMid = new Vector3(mid2.x, 0.16f, mid2.y);
                    float widthOff = Mathf.Abs(latOut - latIn);
                    AddBox(B("curb"), cIn, new Vector3(0.09f, 0.17f, 8.6f), rot);
                    AddBox(B("curb"), cOut, new Vector3(0.09f, 0.17f, 8.6f), rot);
                    float hedgeH = 0.25f + 0.08f * Mathf.Abs(Mathf.Sin(s * 0.17f));
                    Vector3 fwdDir = rot * Vector3.forward;
                    // 两簇错落灌木拼块 + 树冠材质（比整条亮绿长方体更像街边绿篱，不突兀）
                    AddBox(B("foliage"), new Vector3(cMid.x, 0.04f + hedgeH * 0.5f, cMid.z) - fwdDir * 2.05f, new Vector3(widthOff - 0.20f, hedgeH, 4.1f), rot);
                    AddBox(B("foliage"), new Vector3(cMid.x, 0.04f + hedgeH * 0.42f, cMid.z) + fwdDir * 2.05f, new Vector3(widthOff - 0.28f, hedgeH * 0.84f, 4.0f), rot);
                }
            }
            int furnIdx = 0;
            for (float s = 34f; s < data.Total - 40f; s += 34f, furnIdx++)
            {
                bool nearVert = false;
                for (int vi = 1; vi + 1 < data.Points.Count; vi++)
                    if (Mathf.Abs(s - data.Cum[vi]) < 11f) { nearVert = true; break; }
                if (nearVert) continue;
                CitySample sm = data.Sample(s);
                Vector3 tan3 = new Vector3(sm.tangent.x, 0f, sm.tangent.y).normalized;
                Quaternion rot = Quaternion.LookRotation(tan3, Vector3.up);
                Vector2 p2 = sm.pos + sm.right * (8.45f + (furnIdx % 3) * 0.9f); // 离车道边 2m 开外，绝不蹭车
                Vector3 basePos = new Vector3(p2.x, 0f, p2.y);
                int kind = furnIdx % 3;
                if (kind == 0)
                {
                    // 分类果皮箱 + 烟灰缸盖
                    AddBox(B("metal"), basePos + Vector3.up * 0.40f, new Vector3(0.40f, 0.80f, 0.36f), rot);
                    AddBox(B("curb"), basePos + Vector3.up * 0.83f, new Vector3(0.42f, 0.06f, 0.38f), rot);
                }
                else if (kind == 1)
                {
                    // 路边电箱/通信柜
                    AddBox(B("metal"), basePos + Vector3.up * 0.62f, new Vector3(0.95f, 1.24f, 0.42f), rot);
                    AddBox(B("curb"), basePos + Vector3.up * 0.06f, new Vector3(1.08f, 0.12f, 0.54f), rot);
                }
                else
                {
                    // 共享单车停放架 3 个低位锁桩
                    for (int k = -1; k <= 1; k++)
                        AddBox(B("metal"), basePos + tan3 * (k * 0.72f) + Vector3.up * 0.34f, new Vector3(0.09f, 0.68f, 0.09f), rot);
                    AddBox(B("metal"), basePos + Vector3.up * 0.62f, new Vector3(0.06f, 0.06f, 1.68f), rot);
                }
            }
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
                    // 2026-12-19 X-02（八轮）：OSM 人行道(foot)色块在路口处会横盖在路线走廊上（y=0.016 的铺装砖把非机动车道转角圆弧压住、
                    // 深度冲突成锯齿）。凡是与路线走廊（±6.3 m）有重叠的 foot 条带一律跳过，走廊内的人行道/转角由路线自己的 walk 圆弧带负责。
                    if (foot)
                    {
                        bool overlap = false;
                        for (int k = 0; k + 1 < pts.Count && !overlap; k++)
                        {
                            Vector2 fa = pts[k], fb = pts[k + 1];
                            int sn = Mathf.Max(1, Mathf.CeilToInt((fb - fa).magnitude / 2f));
                            for (int t2 = 0; t2 <= sn && !overlap; t2++)
                            {
                                Vector2 fp = Vector2.Lerp(fa, fb, (float)t2 / sn);
                                for (int q2 = 0; q2 + 1 < data.Points.Count; q2++)
                                {
                                    Vector2 ra = data.Points[q2], rd = data.Points[q2 + 1] - ra;
                                    float rt = Mathf.Clamp01(Vector2.Dot(fp - ra, rd) / Mathf.Max(0.0001f, rd.sqrMagnitude));
                                    float ovr = 6.3f + w * 0.5f; if ((fp - (ra + rd * rt)).sqrMagnitude < ovr * ovr) { overlap = true; break; }
                                }
                            }
                        }
                        if (overlap) continue;
                    }
                    AddRibbon(target, pts, -w * 0.5f, w * 0.5f, foot ? 0.008f : -0.012f, 6f); // 2026-12-19 X-02（九轮）：foot 从 0.016 降到 0.008——旧值高于走廊人行道(0.012)与非机动车道，沿线 OSM 人行道条带会压进非机动车道成一截灰色砖带（转角最明显）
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
                int skippedIntrusive = 0;
                for (int i = 0; i < j.buildings.Length; i++)
                {
                    CityModeDirector.CityBuildingJson b = j.buildings[i];
                    List<Vector2> pts = FlatToPoints(b.c);
                    if (pts.Count < 3) continue;
                    float h = Mathf.Clamp(b.h, 6f, 160f);
                    string k = b.k ?? "tower";
                    // 少数 OSM 建筑贴到走廊/人行道内（最近边距 <12.2 m），直接画会变成贴着镜头的大黑墙并压住底商街墙，跳过绘制（仍计入 OSM 建筑统计）。
                    float minDist = float.MaxValue;
                    for (int p = 0; p < pts.Count; p++)
                    {
                        Vector2 q0 = pts[p];
                        Vector2 q1 = pts[(p + 1) % pts.Count];
                        CityQuery cqv = data.Query(q0.x, q0.y);
                        if (cqv.dist < minDist) minDist = cqv.dist;
                        CityQuery cqm = data.Query((q0.x + q1.x) * 0.5f, (q0.y + q1.y) * 0.5f);
                        if (cqm.dist < minDist) minDist = cqm.dist;
                    }
                    st.buildings++;
                    if (minDist < 16.5f)
                    {
                        skippedIntrusive++;
                        continue;
                    }
                    MB walls = k == "commercial" ? B("facadeComm") : (k == "residential" ? B("facadeRes") : B("facadeTower"));
                    AddBuilding(walls, B("roof"), pts, h);
                    // 楼体碰撞用多边形逐边薄墙，不用轴对齐外接框（斜楼/凹楼 bbox 会斜插进非机动车道，实包 240 采样曾抓到 5 个阻挡）
                    for (int e = 0; e < pts.Count; e++)
                    {
                        Vector2 p0 = pts[e];
                        Vector2 p1 = pts[(e + 1) % pts.Count];
                        Vector2 dv = p1 - p0;
                        float len = dv.magnitude;
                        if (len < 0.5f) continue;
                        Vector3 tanE = new Vector3(dv.x / len, 0f, dv.y / len);
                        staticBoxes.Add(new StaticBoxSpec
                        {
                            Center = new Vector3((p0.x + p1.x) * 0.5f, h * 0.5f, (p0.y + p1.y) * 0.5f),
                            Size = new Vector3(0.6f, h, len + 0.3f),
                            Rot = Quaternion.LookRotation(tanE, Vector3.up)
                        });
                    }
                    for (int p = 0; p < pts.Count; p++) Grow(pts[p].x, pts[p].y);
                }
                if (skippedIntrusive > 0) Debug.Log("[City] skipped intrusive OSM buildings near corridor: " + skippedIntrusive);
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

        // ---- 沿街底商街墙：OSM 建筑大多离路线 30–100 m，路侧留出黑空洞。
        // 这里沿路线两侧补齐连续的 2–6 层街墙 + 底层橱窗店招 + 竖向霓虹牌，形成深圳街道峡谷。
        int streetBlocks = 0;
        int shopfrontBays = 0;
        uint wallSeed = 20261219u;
        for (int sideIdx = 0; sideIdx < 2; sideIdx++)
        {
            int side = sideIdx == 0 ? -1 : 1;
            int blockIdx = 0;
            float sCursor = 14f;
            // 终点白石洲地铁口在 +right 一侧，该侧街墙提前 24 m 收口给地铁口让位；另一侧一直排到终点前 5 m，避免到达镜头看到空地
            float sWallEnd = side > 0 ? data.Total - 24f : data.Total - 5f;
            while (sCursor < sWallEnd)
            {
                uint h0 = wallSeed + (uint)(sideIdx * 7919 + blockIdx * 131);
                float hs = Hash01(h0);
                bool village = sCursor > data.Total - 950f;
                float width = village ? 7.0f + hs * 3.2f : 9.0f + hs * 5.2f;
                float sMid = sCursor + width * 0.5f;
                float gapPhase = Hash01(h0 + 77u);
                bool specialGap = Mathf.Abs(sMid - 620f) < 13f || Mathf.Abs(sMid - 7160f) < 22f;
                bool rawGap = (blockIdx % 8 == 4) || gapPhase < 0.06f;
                bool lowKiosk = rawGap && !specialGap;
                bool gap = specialGap;
                if (!gap)
                {
                    CitySample sm = data.Sample(sMid);
                    Vector3 tanV = new Vector3(sm.tangent.x, 0f, sm.tangent.y);
                    Vector3 rightV = new Vector3(sm.right.x, 0f, sm.right.y);
                    float h1 = Hash01(h0 + 211u);
                    float h2 = Hash01(h0 + 503u);
                    float h3 = Hash01(h0 + 887u);
                    float innerLat = lowKiosk ? 14.0f : (village ? 13.05f + h1 * 0.9f : 13.15f + h1 * 2.2f);
                    float depth = lowKiosk ? 4.8f : (village ? 8.0f + h2 * 2.6f : 9.0f + h2 * 5.0f);
                    float height;
                    if (lowKiosk) height = 4.35f;
                    else if (village) height = 11.0f + h2 * 10.5f;
                    else if (h3 > 0.86f) height = 21.0f + h2 * 13.0f;
                    else height = 7.6f + h3 * 10.5f;
                    Vector3 frontCenter = new Vector3(sm.pos.x, 0f, sm.pos.y) + rightV * (side * innerLat);
                    // 弯道内侧/掉头环线处跳过会压到路面的街墙块，避免建筑横在路中央
                    Vector3 fcL = frontCenter - tanV * (width * 0.5f);
                    Vector3 fcR = frontCenter + tanV * (width * 0.5f);
                    CityQuery cqC = data.Query(frontCenter.x, frontCenter.z);
                    bool bendClash = cqC.dist < innerLat - 2.2f
                        || data.Query(fcL.x, fcL.z).dist < 8.4f
                        || data.Query(fcR.x, fcR.z).dist < 8.4f;
                    if (bendClash) { sCursor += width + (village ? 0.20f : 0.35f); blockIdx++; continue; }
                    float pick = Hash01(h0 + 1201u);
                    MB walls = pick < 0.38f ? B("facadeTower") : (pick < 0.68f ? B("facadeComm") : B("facadeRes"));
                    if (village) walls = pick < 0.62f ? B("facadeRes") : B("facadeComm");
                    byte shopCol = (byte)((int)(Hash01(h0 + 1601u) * 4f) & 3);
                    MB neon = pick < 0.34f ? B("neonWarm") : (pick < 0.67f ? B("neonCyan") : B("neonRed"));
                    bool withNeon = !lowKiosk && h3 > 0.38f;
                    AddStreetBlock(walls, B("roof"), B("shopfront"), B("metal"), neon,
                        frontCenter, tanV, rightV, side, width, depth, height, shopCol, withNeon, h1, h2);
                    AddWallColliderSpec(frontCenter, tanV, rightV, side, width, depth, height);
                    streetBlocks++;
                    int bays = Mathf.Max(1, Mathf.RoundToInt(width / 4.3f));
                    shopfrontBays += bays;
                }
                sCursor += width + (village ? 0.20f : 0.35f);
                blockIdx++;
            }
        }
        // 终点村口收口街墙：横跨终点广场后方，给「到达白石洲」镜头一面亮着橱窗的城中村立面
        {
            CitySample capS = data.Sample(data.Total);
            Vector3 capT = new Vector3(capS.tangent.x, 0f, capS.tangent.y);
            Vector3 capR = new Vector3(capS.right.x, 0f, capS.right.y);
            Vector3 capO = new Vector3(capS.pos.x, 0f, capS.pos.y);
            float[] capLat = { -20.25f, -6.75f, 6.75f, 20.25f };
            float[] capH = { 13.5f, 17.5f, 14.5f, 19.0f };
            for (int i = 0; i < capLat.Length; i++)
            {
                Vector3 fc = capO + capT * 17.5f + capR * capLat[i];
                uint ch = wallSeed + (uint)(9100 + i * 37);
                MB cw = i % 2 == 0 ? B("facadeRes") : B("facadeComm");
                MB cn = i % 2 == 0 ? B("neonWarm") : B("neonCyan");
                AddStreetBlock(cw, B("roof"), B("shopfront"), B("metal"), cn,
                    fc, capR, capT, 1, 13.5f, 8.0f, capH[i], (byte)((i + 1) & 3), i % 2 == 0, Hash01(ch), Hash01(ch + 13u));
                AddWallColliderSpec(fc, capR, capT, 1, 13.5f, 8.0f, capH[i]);
                streetBlocks++;
                shopfrontBays += 3;
            }
        }
        Debug.Log("[City] street wall generated: blocks=" + streetBlocks + " shopfrontBays=" + shopfrontBays);

        // ---- trees along route sidewalks (align Web tree count >= 500) ----
        uint seed = 20261219u;
        // 2026-12-19 录屏审查 X-04：行道树避开路口——① 距路线折点（57 点折线的顶点＝路口转角）< 9 m 不种；
        // ② 落在 OSM 支路/横街车行道范围（半宽 + 1.2 m）内不种。旧版会在路口转角正中种一棵树、树冠盖住后方建筑。
        // 步长 14 → 12 m 补回避让掉的棵数，保持全线行道树 ≥ 500。
        float treeStep = 12f;
        List<Vector4> sideSegs = new List<Vector4>();
        List<float> sideHalf = new List<float>();
        {
            CityModeDirector.CityRouteJson tj = _currentJson;
            if (tj != null && tj.roads != null)
            {
                // 只把「与路线斜交/正交」的 OSM 路段当作横街（交叉角 > 30°）；与走廊并行的路段（主路自身、对向车道、
                // 并行的辅路）一律不参与避让——否则会把贴着并行车道那一侧的行道树全部砍掉（实测 645 → 153/371）。
                for (int i = 0; i < tj.roads.Length; i++)
                {
                    List<Vector2> sp = FlatToPoints(tj.roads[i].c);
                    if (sp.Count < 2) continue;
                    float hw = Mathf.Clamp(tj.roads[i].w, 2.2f, 13.2f) * 0.5f;
                    for (int k = 0; k + 1 < sp.Count; k++)
                    {
                        sideSegs.Add(new Vector4(sp[k].x, sp[k].y, sp[k + 1].x, sp[k + 1].y));
                        sideHalf.Add(hw);
                    }
                }
            }
        }
        int treeIdx = 0, treeSeg = 0, treesSkippedCorner = 0, treesSkippedRoad = 0;
        for (float s = 12f; s <= data.Total - 12f; s += treeStep)
        {
            while (treeSeg < data.Points.Count - 2 && data.Cum[treeSeg + 1] < s) treeSeg++;
            float dPrevV = s - data.Cum[treeSeg], dNextV = data.Cum[treeSeg + 1] - s;
            if (Mathf.Min(dPrevV, dNextV) < 9f) { treesSkippedCorner++; continue; }
            CitySample sm = data.Sample(s);
            float side = (treeIdx % 2 == 0) ? 1f : -1f;
            float lat = side * (7.55f + (Hash01(seed + (uint)treeIdx * 17u) * 0.35f));
            Vector2 p2 = sm.pos + sm.right * lat;
            bool onSideRoad = false;
            // 路线在树位处的切向（right=(rx,ry) → tan=(ry,-rx)）
            Vector2 rTan = new Vector2(sm.right.y, -sm.right.x);
            for (int k = 0; k < sideSegs.Count && !onSideRoad; k++)
            {
                Vector4 v = sideSegs[k];
                Vector2 sa = new Vector2(v.x, v.y), sd = new Vector2(v.z, v.w) - sa;
                float sl2 = Mathf.Max(0.0001f, sd.sqrMagnitude);
                // 只认横街：路段方向与路线切向的夹角 > 30°（|cross|/|d| > 0.5）才算；并行路段跳过
                if (Mathf.Abs(sd.x * rTan.y - sd.y * rTan.x) < 0.5f * Mathf.Sqrt(sl2)) continue;
                float st2 = Mathf.Clamp01(Vector2.Dot(p2 - sa, sd) / sl2);
                float need = sideHalf[k] + 0.15f;
                if ((p2 - (sa + sd * st2)).sqrMagnitude < need * need) onSideRoad = true;
            }
            if (onSideRoad) { treesSkippedRoad++; continue; }
            float scale = 0.85f + Hash01(seed + (uint)treeIdx * 31u) * 0.35f;
            AddTree(B("trunk"), B("foliage"), new Vector3(p2.x, 0f, p2.y), scale);
            st.trees++;
            treeIdx++;
        }
        Debug.Log("[City] route trees=" + st.trees + " skippedAtCorner=" + treesSkippedCorner + " skippedInSideRoad=" + treesSkippedRoad);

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

        // ---- landmarks: 2 metro entrances + near-start metro canopy + footbridge + paifang + 7 route stamps + road signs ----
        Material matMetro = MakeLit("City_MetroSteel", MetroSteel, 0.50f, 0.45f, Color.black, null);
        Material matGlass = MakeLit("City_MetroGlass", GlassColor, 0.86f, 0.15f, new Color(0.025f, 0.065f, 0.075f), null);
        Material matSign = MakeLit("City_SignBoard", SignDark, 0.24f, 0.1f, Color.black, null);
        PrepareMaterials(matMetro, matSign, matGlass);

        CitySample startS = data.Sample(2f);
        Vector2 sp2 = startS.pos + startS.right * 11.2f;
        Vector3 startPos = new Vector3(sp2.x, 0f, sp2.y);
        CreateMetroEntrance(root, "Landmark_Metro_Start", data.StartName, startPos, startS.headingDeg, B("metro"), B("signBoard"));
        st.startLandmarkPos = startPos;
        st.landmarks++;

        // 起点前方 70 m 再放一座可见地铁口雨棚，保证开局截图能认出「车公庙」不是普通街道
        CitySample nearS = data.Sample(74f);
        Vector2 np2 = nearS.pos + nearS.right * 11.1f;
        CreateMetroEntrance(root, "MetroEntrance_NearStart", "车公庙地铁站·B口", new Vector3(np2.x, 0f, np2.y), nearS.headingDeg, B("metro"), B("signBoard"));
        st.landmarks++;

        CitySample endS = data.Sample(data.Total);
        Vector2 ep2 = endS.pos + endS.right * 13.6f + endS.tangent * 8f;
        Vector3 endPos = new Vector3(ep2.x, 0f, ep2.y);
        CreateMetroEntrance(root, "Landmark_Metro_End", data.EndName, endPos, endS.headingDeg, B("metro"), B("signBoard"));
        st.endLandmarkPos = endPos;
        st.landmarks++;

        // 车公庙人行天桥（s=620）与白石洲村口牌坊（终点前约 420 m）
        AddFootbridge(B("metal"), B("walk"), B("guardrail"), data.Sample(620f));
        st.landmarks++;
        CitySample pfS = data.Sample(data.Total - 430f);
        AddPaifang(root, B("paifang"), B("roof"), B("neonWarm"), "白石洲村口", pfS);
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
        Texture2D texGround = MakePavementTexture("ground", 2111);
        Texture2D texWalk = MakePavementTexture("walk", 3779);
        Texture2D texShop = MakeShopfrontTexture();
        Material matGround = MakeLit("City_Ground", Color.white, 0.10f, 0f, Color.black, texGround);
        Texture2D texRoadGrain = MakeAsphaltGrainTexture("road", 5197);
        Texture2D texBikeGrain = MakeAsphaltGrainTexture("bike", 6823);
        Material matRoad = MakeLit("City_Road", RoadColor, 0.22f, 0f, Color.black, texRoadGrain);
        matRoad.mainTextureScale = new Vector2(2.4f, 1f);
        Material matBike = MakeLit("City_BikeLane", BikeColor, 0.18f, 0f, Color.black, texBikeGrain);
        matBike.mainTextureScale = new Vector2(1.2f, 1f);
        Material matWalk = MakeLit("City_Sidewalk", new Color(0.66f, 0.66f, 0.64f, 1f), 0.16f, 0f, Color.black, texWalk);
        Material matCurb = MakeLit("City_Curb", CurbColor, 0.18f, 0f, Color.black, null);
        Material matWhite = MakeLit("City_PaintWhite", PaintWhite, 0.22f, 0f, Color.black, null);
        Material matYellow = MakeLit("City_PaintYellow", PaintYellow, 0.22f, 0f, Color.black, null);
        Material matGuard = MakeLit("City_Guardrail", MetalColor, 0.48f, 0.35f, Color.black, null);
        Material matGreen = MakeLit("City_Green", GreenColor, 0.08f, 0f, Color.black, null);
        Material matWater = MakeLit("City_Water", WaterColor, 0.82f, 0.05f, new Color(0.01f, 0.025f, 0.035f), null);
        Material matRoof = MakeLit("City_Roof", RoofColor, 0.16f, 0f, Color.black, null);
        Texture2D texTower = MakeFacadeTexture("tower", 7331);
        Texture2D texRes = MakeFacadeTexture("residential", 4519);
        Texture2D texComm = MakeFacadeTexture("commercial", 9973);
        Material matTower = MakeLit("City_Facade_Tower", new Color(0.19f, 0.205f, 0.235f), 0.30f, 0.08f, new Color(0.62f, 0.70f, 0.85f), texTower);
        Material matRes = MakeLit("City_Facade_Residential", new Color(0.24f, 0.215f, 0.195f), 0.18f, 0f, new Color(0.88f, 0.66f, 0.42f), texRes);
        Material matComm = MakeLit("City_Facade_Commercial", new Color(0.23f, 0.20f, 0.19f), 0.26f, 0.03f, new Color(0.92f, 0.64f, 0.36f), texComm);
        Material matShopfront = MakeLit("City_Shopfront", Color.white, 0.30f, 0f, new Color(0.58f, 0.50f, 0.38f), texShop);
        Material matNeonWarm = MakeLit("City_NeonWarm", new Color(0.9f, 0.55f, 0.2f), 0.2f, 0f, new Color(2.2f, 1.3f, 0.45f), null);
        Material matNeonCyan = MakeLit("City_NeonCyan", new Color(0.15f, 0.65f, 0.75f), 0.2f, 0f, new Color(0.35f, 1.5f, 1.75f), null);
        Material matNeonRed = MakeLit("City_NeonRed", new Color(0.85f, 0.18f, 0.12f), 0.2f, 0f, new Color(2.1f, 0.45f, 0.28f), null);
        Material matPaifang = MakeLit("City_PaifangRed", PaifangRed, 0.30f, 0f, new Color(0.12f, 0.015f, 0.010f), null);
        Material matGlassM = matGlass;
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
            new KeyValuePair<string, Material>("curb", matCurb),
            new KeyValuePair<string, Material>("paintWhite", matWhite),
            new KeyValuePair<string, Material>("paintYellow", matYellow),
            new KeyValuePair<string, Material>("guardrail", matGuard),
            new KeyValuePair<string, Material>("green", matGreen),
            new KeyValuePair<string, Material>("water", matWater),
            new KeyValuePair<string, Material>("roof", matRoof),
            new KeyValuePair<string, Material>("facadeTower", matTower),
            new KeyValuePair<string, Material>("facadeRes", matRes),
            new KeyValuePair<string, Material>("facadeComm", matComm),
            new KeyValuePair<string, Material>("shopfront", matShopfront),
            new KeyValuePair<string, Material>("neonWarm", matNeonWarm),
            new KeyValuePair<string, Material>("neonCyan", matNeonCyan),
            new KeyValuePair<string, Material>("neonRed", matNeonRed),
            new KeyValuePair<string, Material>("paifang", matPaifang),
            new KeyValuePair<string, Material>("glass", matGlassM),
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
            if (key == "ground" || key == "road" || key == "bike" || key == "walk" || key == "curb"
                || key == "paintWhite" || key == "paintYellow" || key == "green" || key == "water"
                || key == "shopfront" || key.StartsWith("neon"))
                mr.shadowCastingMode = ShadowCastingMode.Off;
            if (key == "facadeTower" || key == "facadeRes" || key == "facadeComm")
                st.buildingMeshes++;
            st.meshes++;
            st.meshNames.Add(goName);
            st.totalTriangles += mesh.triangles.Length / 3;
        }

        // 静态碰撞根节点（不可见、无 Renderer、静态刚体环境，PhysX 直接参与碰撞）
        GameObject colRoot = new GameObject("City_Colliders");
        colRoot.transform.SetParent(root.transform, false);
        for (int i = 0; i < staticBoxes.Count; i++)
        {
            StaticBoxSpec s = staticBoxes[i];
            GameObject cgo = new GameObject("StaticBox_" + i);
            cgo.transform.SetParent(colRoot.transform, false);
            cgo.transform.SetPositionAndRotation(s.Center, s.Rot);
            BoxCollider bc = cgo.AddComponent<BoxCollider>();
            bc.isTrigger = false;
            bc.size = s.Size;
        }
        st.staticBoxColliders = staticBoxes.Count;
        Debug.Log("[City] static world colliders created: " + st.staticBoxColliders + " root=" + colRoot.name);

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

    private static Vector2 Rot2(Vector2 v, float ang)
    {
        float c = Mathf.Cos(ang), s = Mathf.Sin(ang);
        return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
    }

    private static Vector2 RightOfDir(Vector2 dir)
    {
        float l = dir.magnitude;
        return l > 0.00001f ? new Vector2(-dir.y / l, dir.x / l) : new Vector2(1f, 0f);
    }

    private static float Cross2(Vector2 a, Vector2 b) { return a.x * b.y - a.y * b.x; }

    private static void AddRibbon(MB b, IList<Vector2> pts, float offA, float offB, float y, float uvScale)
    {
        if (pts == null || pts.Count < 2) return;
        int n = pts.Count;
        // 2026-12-26 根因修复（实包射线 + 路线 JSON 8000 点重心坐标验证）：
        // 旧版用相邻段平均法线做 miter 偏移，在 OSM 57 点折线的急折角上平均法线与该段切线法线夹角达 135°，
        // 导致 98% 骑行车道点掉出丝带、直接露出底层灰砖地坪（骑手像骑在人行道上）。
        // 现每段严格用该段自身法线 nn = RightOf(seg)（与 CityRouteData.Sample(s).right 逐字相同），
        // 保证段内所有里程 s 的点 pts[i]+seg*t+nn*off 100% 落在本段四边形内；
        // 折角处用凸扇形四边形 (prevA, prevB, curB, curA) 补缝（四边叉积同号才发，防极端 U 形折翻自交）。
        Vector2 prevA = Vector2.zero, prevB = Vector2.zero;
        bool hasPrev = false;
        float along = 0f;
        for (int i = 0; i < n - 1; i++)
        {
            Vector2 p0 = pts[i], p1 = pts[i + 1];
            Vector2 seg = p1 - p0;
            float len = seg.magnitude;
            if (len < 0.0001f) continue;
            Vector2 nn = RightOfDir(seg);
            Vector2 a0 = p0 + nn * offA, b0 = p0 + nn * offB;
            Vector2 a1 = p1 + nn * offA, b1 = p1 + nn * offB;
            float u0 = along / uvScale, u1 = (along + len) / uvScale;
            // MB.Quad 内部三角为 (0,1,2)=(a0,b0,a1) 与 (0,2,3)=(a0,a1,b1)，正是本段法线铺砖两块三角形
            b.Quad(new Vector3(a0.x, y, a0.y), new Vector3(b0.x, y, b0.y),
                new Vector3(a1.x, y, a1.y), new Vector3(b1.x, y, b1.y),
                new Vector2(u0, 0f), new Vector2(u0, 1f), new Vector2(u1, 0f), new Vector2(u1, 1f), Vector3.up);
            if (hasPrev)
            {
                // 接缝凸四边形周界顺序 prevA -> prevB -> curB -> curA（四边形不发内部交叠蝴蝶形）
                Vector2 curB = b0, curA = a0;
                Vector2 q0 = prevA, q1 = prevB, q2 = curB, q3 = curA;
                float c0 = Cross2(q1 - q0, q2 - q1), c1 = Cross2(q2 - q1, q3 - q2);
                float c2 = Cross2(q3 - q2, q0 - q3), c3 = Cross2(q0 - q3, q1 - q0);
                bool convex = (c0 >= -1e-4f && c1 >= -1e-4f && c2 >= -1e-4f && c3 >= -1e-4f)
                    || (c0 <= 1e-4f && c1 <= 1e-4f && c2 <= 1e-4f && c3 <= 1e-4f);
                if (convex)
                {
                    b.Quad(new Vector3(q0.x, y, q0.y), new Vector3(q1.x, y, q1.y),
                        new Vector3(q2.x, y, q2.y), new Vector3(q3.x, y, q3.y),
                        new Vector2(u0, 0f), new Vector2(u0, 1f), new Vector2(u0, 1f), new Vector2(u0, 0f), Vector3.up);
                }
            }
            prevA = a1; prevB = b1; hasPrev = true;
            along += len;
        }
    }

    private static Texture2D MakeAsphaltGrainTexture(string kind, int seed)
    {
        const int size = 256;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
        tex.name = "CityAsphaltGrain_" + kind;
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.filterMode = FilterMode.Trilinear;
        tex.anisoLevel = 8;
        Color32[] px = new Color32[size * size];
        uint state = (uint)seed * 2246822519u + 19u;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float fine = Hash01(state + (uint)(x * 374761393 + y * 668265263));
                float coarse = Hash01(state + (uint)((x / 4) * 982451653 + (y / 4) * 4124567));
                float wear = Mathf.Sin(y * 0.049f) * 0.03f;
                int v = Mathf.Clamp(204 + Mathf.RoundToInt((fine - 0.5f) * 34f + (coarse - 0.5f) * 22f + wear * 100f), 150, 244);
                px[y * size + x] = new Color32((byte)v, (byte)v, (byte)Mathf.Clamp(v + 2, 0, 255), 255);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(true, true);
        return tex;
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
        // 2026-12-24 几何绕序与暗面修复：原 (a,b2,c,d) 顶点序 Cross 几何法线朝 -Y（背面）却标 up 法线，又在同一 y 叠 Vector3.down 面；
        // 在 _Cull=0 下朝上正常面与朝下暗面同深度 Z-fight，闪帧翻成纯黑面片。现只用正确朝上的绕序 (a,d,c,b2)，去掉共面下表面。
        b.Quad(new Vector3(a.x, y, a.y), new Vector3(d.x, y, d.y), new Vector3(c.x, y, c.y), new Vector3(b2.x, y, b2.y),
            new Vector2(a.x / uvScale, a.y / uvScale), new Vector2(d.x / uvScale, d.y / uvScale),
            new Vector2(c.x / uvScale, c.y / uvScale), new Vector2(b2.x / uvScale, b2.y / uvScale), Vector3.up);
    }

    private static void AddPolygon(MB b, List<Vector2> pts, float y)
    {
        if (pts.Count < 3) return;
        Vector2 cen = Vector2.zero;
        for (int i = 0; i < pts.Count; i++) cen += pts[i];
        cen /= pts.Count;
        float area2 = 0f;
        for (int i = 0; i < pts.Count; i++)
        {
            Vector2 q0 = pts[i], q1 = pts[(i + 1) % pts.Count];
            area2 += q0.x * q1.y - q1.x * q0.y;
        }
        Vector3 c3 = new Vector3(cen.x, y, cen.y);
        for (int i = 0; i < pts.Count; i++)
        {
            Vector2 p0 = pts[i];
            Vector2 p1 = pts[(i + 1) % pts.Count];
            // 保证三角形 Cross(v1-v0, v2-v0).y > 0（朝上正面），去掉同平面 Vector3.down 共面背面
            Vector2 pa = area2 > 0f ? p1 : p0;
            Vector2 pb = area2 > 0f ? p0 : p1;
            b.Tri(c3, new Vector3(pa.x, y, pa.y), new Vector3(pb.x, y, pb.y),
                new Vector2(cen.x / 8f, cen.y / 8f), new Vector2(pa.x / 8f, pa.y / 8f), new Vector2(pb.x / 8f, pb.y / 8f), Vector3.up);
        }
    }

    private static void AddBuilding(MB walls, MB roof, List<Vector2> pts, float h)
    {
        if (pts.Count < 3) return;
        Vector2 cen = Vector2.zero;
        for (int i = 0; i < pts.Count; i++) cen += pts[i];
        cen /= pts.Count;

        // roof：保证每个扇形三角形几何绕序法线为 +Y（从上方看为正面），去掉同高度叠放的 down 共面背面（消除屋顶共面暗面闪烁并省一半屋顶三角形）
        Vector3 cTop = new Vector3(cen.x, h, cen.y);
        float roofArea2 = 0f;
        for (int i = 0; i < pts.Count; i++)
        {
            Vector2 q0 = pts[i], q1 = pts[(i + 1) % pts.Count];
            roofArea2 += q0.x * q1.y - q1.x * q0.y;
        }
        for (int i = 0; i < pts.Count; i++)
        {
            Vector2 p0 = pts[i], p1 = pts[(i + 1) % pts.Count];
            Vector2 pa = roofArea2 > 0f ? p1 : p0;
            Vector2 pb = roofArea2 > 0f ? p0 : p1;
            roof.Tri(cTop, new Vector3(pa.x, h, pa.y), new Vector3(pb.x, h, pb.y),
                new Vector2(cen.x / 10f, cen.y / 10f), new Vector2(pa.x / 10f, pa.y / 10f), new Vector2(pb.x / 10f, pb.y / 10f), Vector3.up);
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

    private static void AddStreetBlock(MB walls, MB roof, MB shopfront, MB cornice, MB neon,
        Vector3 frontCenter, Vector3 tanV, Vector3 rightV, int side, float width, float depth, float height,
        byte shopCol, bool withNeon, float h1, float h2)
    {
        Vector3 outward = rightV * side;
        Vector3 backCenter = frontCenter + outward * depth;
        Vector3 fL = frontCenter - tanV * (width * 0.5f);
        Vector3 fR = frontCenter + tanV * (width * 0.5f);
        Vector3 bL = backCenter - tanV * (width * 0.5f);
        Vector3 bR = backCenter + tanV * (width * 0.5f);
        Vector3 nFront = -outward;
        AddStreetWall(walls, fL, fR, height, nFront, 0.13f, width);
        AddStreetWall(walls, bR, bL, height, outward, 3.3f, width);
        AddStreetWall(walls, fR, bR, height, tanV, 6.7f, depth);
        AddStreetWall(walls, bL, fL, height, -tanV, 9.9f, depth);

        Vector3 r0 = new Vector3(fL.x, height, fL.z);
        Vector3 r1 = new Vector3(fR.x, height, fR.z);
        Vector3 r2 = new Vector3(bR.x, height, bR.z);
        Vector3 r3 = new Vector3(bL.x, height, bL.z);
        roof.Quad(r0, r1, r2, r3, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f), Vector3.up);
        // 顶部女儿墙压边，避免薄纸片屋顶感
        Quaternion rot = Quaternion.LookRotation(tanV, Vector3.up);
        AddBox(cornice, new Vector3(frontCenter.x, height + 0.18f, frontCenter.z) - outward * 0.18f,
            new Vector3(0.42f, 0.36f, width + 0.1f), rot);

        // 底层连续店招 + 橱窗（每 4.3 m 开间，UV 从 4 列店招图集取一列）
        int bays = Mathf.Max(1, Mathf.RoundToInt(width / 4.3f));
        float y0 = 0.16f, y1 = 4.35f;
        for (int j = 0; j < bays; j++)
        {
            float t0 = j / (float)bays;
            float t1 = (j + 1) / (float)bays;
            Vector3 a = Vector3.Lerp(fL, fR, t0) - outward * 0.12f;
            Vector3 b = Vector3.Lerp(fL, fR, t1) - outward * 0.12f;
            float colU = ((shopCol + j) & 3) * 0.25f;
            Vector3 a0 = new Vector3(a.x, y0, a.z);
            Vector3 b0 = new Vector3(b.x, y0, b.z);
            Vector3 b1 = new Vector3(b.x, y1, b.z);
            Vector3 a1 = new Vector3(a.x, y1, a.z);
            shopfront.Quad(a0, b0, b1, a1,
                new Vector2(colU + 0.004f, 0.01f), new Vector2(colU + 0.246f, 0.01f),
                new Vector2(colU + 0.246f, 0.99f), new Vector2(colU + 0.004f, 0.99f), nFront);
        }

        // 店招下沿雨棚（深金属色）+ 上方檐口线脚
        Vector3 canopy = frontCenter - outward * 0.46f + Vector3.up * 4.48f;
        AddBox(cornice, canopy, new Vector3(1.05f, 0.14f, width - 0.25f), rot);
        AddBox(cornice, frontCenter - outward * 0.22f + Vector3.up * 3.30f, new Vector3(0.55f, 0.10f, width - 0.5f), rot);

        if (withNeon)
        {
            float signSide = h1 > 0.5f ? 1f : -1f;
            Vector3 sgnPos = frontCenter - outward * 0.62f + tanV * (signSide * width * 0.28f)
                + Vector3.up * (5.4f + h2 * 1.9f);
            AddBox(neon, sgnPos, new Vector3(0.16f, 2.2f + h2 * 1.3f, 0.62f), rot);
        }
    }

    private static void AddStreetWall(MB walls, Vector3 a2, Vector3 b2, float height, Vector3 normal, float uBase, float faceWidth)
    {
        Vector3 a = new Vector3(a2.x, -0.02f, a2.z);
        Vector3 b = new Vector3(b2.x, -0.02f, b2.z);
        Vector3 c = new Vector3(b2.x, height, b2.z);
        Vector3 d = new Vector3(a2.x, height, a2.z);
        float u0 = uBase;
        float u1 = uBase + faceWidth / 12f;
        float v0 = 0f;
        float v1 = height / 12f;
        walls.Quad(a, b, c, d,
            new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(u0, v1), normal);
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
        float h = 2.8f * scale;
        AddBox(trunk, basePos + Vector3.up * (h * 0.5f), new Vector3(0.18f * scale, h, 0.18f * scale), Quaternion.identity);
        float cy = h + 1.25f * scale;
        float r = 1.32f * scale;
        // 低模球状树冠（两团错位叶球），替代原来的双锥菱形，避免远看像黑色菱形路牌
        AddFoliageBlob(foliage, basePos + Vector3.up * cy, r, 1.05f);
        AddFoliageBlob(foliage, basePos + Vector3.up * (cy + 0.35f * scale) + new Vector3(0.75f * scale, 0f, 0.5f * scale), r * 0.70f, 1.0f);
    }

    private static void AddFoliageBlob(MB foliage, Vector3 c, float radius, float squashY)
    {
        const int seg = 8, rings = 4;
        for (int ring = 0; ring < rings; ring++)
        {
            float p0 = Mathf.PI * ring / rings;
            float p1 = Mathf.PI * (ring + 1) / rings;
            float y0 = Mathf.Cos(p0) * radius * squashY;
            float rad0 = Mathf.Sin(p0) * radius;
            float y1 = Mathf.Cos(p1) * radius * squashY;
            float rad1 = Mathf.Sin(p1) * radius;
            for (int s = 0; s < seg; s++)
            {
                float a0 = Mathf.PI * 2f * s / seg;
                float a1 = Mathf.PI * 2f * (s + 1) / seg;
                Vector3 n00 = new Vector3(Mathf.Cos(a0) * rad0, y0 / Mathf.Max(0.01f, squashY), Mathf.Sin(a0) * rad0);
                Vector3 n01 = new Vector3(Mathf.Cos(a1) * rad0, y0 / Mathf.Max(0.01f, squashY), Mathf.Sin(a1) * rad0);
                Vector3 n10 = new Vector3(Mathf.Cos(a0) * rad1, y1 / Mathf.Max(0.01f, squashY), Mathf.Sin(a0) * rad1);
                Vector3 n11 = new Vector3(Mathf.Cos(a1) * rad1, y1 / Mathf.Max(0.01f, squashY), Mathf.Sin(a1) * rad1);
                Vector3 v00 = c + new Vector3(Mathf.Cos(a0) * rad0, y0, Mathf.Sin(a0) * rad0);
                Vector3 v01 = c + new Vector3(Mathf.Cos(a1) * rad0, y0, Mathf.Sin(a1) * rad0);
                Vector3 v10 = c + new Vector3(Mathf.Cos(a0) * rad1, y1, Mathf.Sin(a0) * rad1);
                Vector3 v11 = c + new Vector3(Mathf.Cos(a1) * rad1, y1, Mathf.Sin(a1) * rad1);
                float u0 = s / (float)seg, u1 = (s + 1) / (float)seg;
                float v0 = 1f - ring / (float)rings, v1 = 1f - (ring + 1) / (float)rings;
                if (ring == 0)
                {
                    foliage.Tri(v00, v10, v11, new Vector2((u0 + u1) * 0.5f, v0), new Vector2(u0, v1), new Vector2(u1, v1), (n10 + n11).normalized);
                }
                else if (ring == rings - 1)
                {
                    foliage.Tri(v00, v10, v01, new Vector2(u0, v0), new Vector2((u0 + u1) * 0.5f, v1), new Vector2(u1, v0), (n00 + n01).normalized);
                }
                else
                {
                    foliage.Quad(v00, v10, v11, v01, new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v0), n00.normalized);
                }
            }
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
        // 屋面钢梁划分 + 只在顶部保留玻璃雨棚（去掉近景看像大平板的侧面整块玻璃）
        for (int i = 0; i < 4; i++) AddBox(local, new Vector3(0f, 3.40f, -2.7f + i * 1.8f), new Vector3(5.9f, 0.10f, 0.16f), Quaternion.identity);
        AddBox(local, new Vector3(-2.86f, 2.2f, 0.15f), new Vector3(0.09f, 0.10f, 5.4f), Quaternion.identity);
        AddBox(local, new Vector3(2.86f, 2.2f, 0.15f), new Vector3(0.09f, 0.10f, 5.4f), Quaternion.identity);
        AttachMesh(root, local, _currentMetroMat, false);

        // 玻璃雨棚顶板（钢架玻璃）
        if (_currentGlassMat != null)
        {
            MB glass = new MB();
            AddBox(glass, new Vector3(0f, 3.74f, 0f), new Vector3(5.55f, 0.07f, 7.45f), Quaternion.identity);
            GameObject glassGo = new GameObject("Glass");
            glassGo.transform.SetParent(root.transform, false);
            AttachMesh(glassGo, glass, _currentGlassMat, false);
        }

        GameObject sign = new GameObject("SignBoard");
        sign.transform.SetParent(root.transform, false);
        MB sm = new MB();
        AddBox(sm, new Vector3(0f, 3.15f, -4.05f), new Vector3(5.4f, 1.15f, 0.16f), Quaternion.identity);
        AddBox(sm, new Vector3(-2.6f, 1.55f, -4.05f), new Vector3(0.14f, 3.1f, 0.14f), Quaternion.identity);
        AddBox(sm, new Vector3(2.6f, 1.55f, -4.05f), new Vector3(0.14f, 3.1f, 0.14f), Quaternion.identity);
        AttachMesh(sign, sm, _currentSignMat, false);

        GameObject textGo = new GameObject("Text");
        textGo.transform.SetParent(root.transform, false);
        textGo.transform.localPosition = new Vector3(0f, 3.15f, -3.94f);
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

        // 反面文字与正面使用同一无深度遮挡字体材质，会叠影；城市模式只保留朝向来车方向的一面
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

    private static Material _currentMetroMat, _currentSignMat, _currentGlassMat;

    // 车公庙人行天桥：横跨路线的人行桥（s=620），桥面 22 m、净高 5.5 m、两侧栏杆 + 坡道
    private static void AddFootbridge(MB metal, MB walk, MB rail, CitySample sm)
    {
        Vector3 c = new Vector3(sm.pos.x, 0f, sm.pos.y);
        Quaternion rot = Quaternion.Euler(0f, sm.headingDeg, 0f);
        Vector3 fwd = rot * Vector3.forward;
        Vector3 rgt = rot * Vector3.right;
        AddBox(metal, c + Vector3.up * 5.62f, new Vector3(22.4f, 0.34f, 3.0f), rot);
        AddBox(walk, c + Vector3.up * 5.82f, new Vector3(21.8f, 0.06f, 2.45f), rot);
        AddBox(rail, c + Vector3.up * 6.48f + fwd * 1.42f, new Vector3(22.4f, 1.02f, 0.10f), rot);
        AddBox(rail, c + Vector3.up * 6.48f - fwd * 1.42f, new Vector3(22.4f, 1.02f, 0.10f), rot);
        for (int i = -1; i <= 1; i += 2)
        {
            AddBox(metal, c + rgt * (i * 9.9f) + Vector3.up * 2.8f, new Vector3(0.55f, 5.6f, 0.55f), rot);
            // 两侧坡道落到人行道，避免桥面悬空
            Vector3 top = c + rgt * (i * 11.1f) + Vector3.up * 5.5f - fwd * 0.4f;
            Vector3 bottom = c + rgt * (i * 11.1f) + Vector3.up * 0.18f + fwd * 7.2f;
            AddSlopedBox(metal, top, bottom, 1.9f, 0.24f);
            AddBeam(rail, top + fwd * 0.95f + Vector3.up * 0.95f, bottom + fwd * 0.95f + Vector3.up * 0.95f, 0.07f);
            AddBeam(rail, top - fwd * 0.95f + Vector3.up * 0.95f, bottom - fwd * 0.95f + Vector3.up * 0.95f, 0.07f);
        }
    }

    private static void AddSlopedBox(MB b, Vector3 a, Vector3 c, float width, float thickness)
    {
        Vector3 d = c - a;
        float len = d.magnitude;
        if (len < 0.05f) return;
        Vector3 mid = (a + c) * 0.5f;
        Quaternion q = Quaternion.LookRotation(d / len, Vector3.up);
        // 局部 Z 沿坡向；宽度沿局部 X；厚度沿局部 Y
        AddBox(b, mid, new Vector3(thickness, width, len), q);
    }

    // 白石洲村口牌坊：红柱 + 双层横梁 + 深色瓦顶 + 金色匾额（“白石洲村口”）
    private static void AddPaifang(GameObject parent, MB red, MB roof, MB gold, string label, CitySample sm)
    {
        Vector3 c = new Vector3(sm.pos.x, 0f, sm.pos.y);
        Quaternion rot = Quaternion.Euler(0f, sm.headingDeg, 0f);
        Vector3 fwd = rot * Vector3.forward;
        Vector3 rgt = rot * Vector3.right;
        for (int i = -1; i <= 1; i += 2)
        {
            Vector3 basePos = c + rgt * (i * 9.3f);
            AddBox(red, basePos + Vector3.up * 0.35f, new Vector3(1.25f, 0.7f, 1.25f), rot);
            AddBox(red, basePos + Vector3.up * 3.65f, new Vector3(0.86f, 7.3f, 0.86f), rot);
        }
        AddBox(red, c + Vector3.up * 6.85f, new Vector3(20.8f, 0.78f, 1.05f), rot);
        AddBox(red, c + Vector3.up * 8.15f, new Vector3(17.8f, 0.55f, 0.82f), rot);
        AddBox(roof, c + Vector3.up * 8.62f, new Vector3(18.6f, 0.34f, 1.65f), rot);
        AddBox(roof, c + Vector3.up * 7.35f, new Vector3(20.9f, 0.22f, 1.35f), rot);
        AddBox(gold, c + Vector3.up * 7.52f + fwd * 0.54f, new Vector3(4.4f, 1.15f, 0.10f), rot);
        AddBox(gold, c + Vector3.up * 7.52f - fwd * 0.54f, new Vector3(4.4f, 1.15f, 0.10f), rot);
        AddWorldText(parent, "PaifangTextF", label, c + Vector3.up * 7.52f + fwd * 0.62f, sm.headingDeg, 0.20f);
        AddWorldText(parent, "PaifangTextB", label, c + Vector3.up * 7.52f - fwd * 0.62f, sm.headingDeg + 180f, 0.20f);
    }

    private static void AddWorldText(GameObject parent, string name, string label, Vector3 pos, float yawDeg, float charSize)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent.transform, false);
        go.transform.position = pos;
        go.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
        TextMesh tm = go.AddComponent<TextMesh>();
        Font font = RuntimeFont.Get();
        if (font != null) tm.font = font;
        tm.fontSize = 64;
        tm.characterSize = charSize;
        tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center;
        tm.color = new Color(1.0f, 0.90f, 0.62f);
        tm.text = label ?? "";
        MeshRenderer tr = go.GetComponent<MeshRenderer>();
        if (tr != null)
        {
            if (font != null && font.material != null) tr.sharedMaterial = font.material;
            tr.shadowCastingMode = ShadowCastingMode.Off;
        }
    }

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

    private static Texture2D MakePavementTexture(string kind, int seed)
    {
        const int size = 256;
        const int tile = 64;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
        tex.name = "CityPavement_" + kind;
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.filterMode = FilterMode.Bilinear;
        tex.anisoLevel = 4;
        Color32[] px = new Color32[size * size];
        uint state = (uint)seed * 2654435761u + 97u;
        bool walk = kind == "walk";
        int br = walk ? 162 : 130;
        int bg = walk ? 153 : 122;
        int bb = walk ? 140 : 112;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int tx = x / tile;
                int ty = y / tile;
                float h = Hash01(state + (uint)(tx * 37 + ty * 71 + seed));
                int jitter = (int)(h * 18f) - 9;
                int n = (int)(Hash01(state + (uint)(x * 131 + y * 997)) * 16f) - 8;
                bool seam = (x % tile) < 2 || (y % tile) < 2;
                int v = (seam ? -18 : 0) + jitter + (n / 3);
                // 盲道/路缘附近的浅色斑驳与轻微湿润反光冷暖变化
                if (!walk && ((tx + ty) % 5 == 0)) v += 6;
                px[y * size + x] = new Color32(
                    (byte)Mathf.Clamp(br + v, 0, 255),
                    (byte)Mathf.Clamp(bg + v, 0, 255),
                    (byte)Mathf.Clamp(bb + v - (walk ? 0 : 4), 0, 255), 255);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(true, true);
        return tex;
    }

    // 4 列店招图集：每列 = 上层彩色招牌（抽象字块）+ 下层暖光橱窗/玻璃门/卷帘
    private static Texture2D MakeShopfrontTexture()
    {
        const int W = 512, H = 256, cols = 4;
        int bw = W / cols;
        Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true);
        tex.name = "CityShopfrontAtlas";
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        tex.anisoLevel = 4;
        Color32[] px = new Color32[W * H];
        Color32[] signs =
        {
            new Color32(176, 42, 34, 255), new Color32(30, 108, 104, 255),
            new Color32(208, 132, 36, 255), new Color32(34, 70, 136, 255),
        };
        uint state = 20261219u;
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                int col = Mathf.Min(cols - 1, x / bw);
                int lx = x - col * bw;
                Color32 c;
                if (y < 12)
                {
                    c = new Color32(42, 40, 38, 255);
                }
                else if (y < 168)
                {
                    // 橱窗：暖光/冷白玻璃交替，内部货架剪影，深色窗框与竖梃
                    bool cool = col == 1 || col == 3;
                    int baseR = cool ? 176 : 232;
                    int baseG = cool ? 205 : 196;
                    int baseB = cool ? 212 : 150;
                    bool frame = lx < 3 || lx > bw - 4 || (lx % 34) < 3 || y == 166 || y == 167 || y < 20;
                    if (frame)
                    {
                        c = new Color32(38, 35, 33, 255);
                    }
                    else
                    {
                        float h = Hash01(state + (uint)(col * 41 + (lx / 13) * 13 + (y / 17) * 57));
                        int dim = h > 0.74f ? -30 : (h > 0.46f ? -12 : 4);
                        // 上部灯光渐亮、下部柜台暗带
                        dim += Mathf.RoundToInt((y - 60f) / 100f * 14f);
                        if (y < 58 && (lx / 26) % 2 == 0) dim -= 16;
                        c = new Color32(
                            (byte)Mathf.Clamp(baseR + dim, 0, 255),
                            (byte)Mathf.Clamp(baseG + dim, 0, 255),
                            (byte)Mathf.Clamp(baseB + dim, 0, 255), 255);
                    }
                    // 玻璃门把手
                    if (col == 2 && lx >= 60 && lx <= 68 && y > 38 && y < 62) c = new Color32(210, 200, 175, 255);
                }
                else if (y < 194)
                {
                    c = new Color32(46, 42, 40, 255);
                }
                else
                {
                    Color32 bg = signs[col];
                    bool border = lx < 4 || lx > bw - 5 || y < 197 || y > H - 4;
                    if (border) c = new Color32((byte)(bg.r * 0.55f), (byte)(bg.g * 0.55f), (byte)(bg.b * 0.55f), 255);
                    else
                    {
                        c = bg;
                        // 抽象汉字招牌：每列 4 个 22×34 字格，用竖向/横向笔画块拟字
                        int cellW = 25;
                        int gx = (lx - 10) / cellW;
                        int gxp = (lx - 10) % cellW;
                        int gy = y - 204;
                        if (gx >= 0 && gx < 4 && gxp >= 2 && gxp < 21 && gy >= 2 && gy < 40)
                        {
                            uint gh = (uint)(col * 97 + gx * 53 + 7) * 2654435761u;
                            int pattern = (int)(Hash01(gh) * 4f) & 3;
                            bool vStroke = (pattern == 0 || pattern == 2) && gxp >= 9 && gxp < 12 && gy > 4 && gy < 34;
                            bool vStroke2 = pattern == 3 && ((gxp >= 5 && gxp < 8) || (gxp >= 14 && gxp < 17)) && gy > 5 && gy < 35;
                            bool hTop = gy >= 7 && gy < 10 && gxp > 3 && gxp < 19;
                            bool hMid = gy >= 17 && gy < 20 && gxp > 4 && gxp < 18 && pattern != 1;
                            bool hBot = gy >= 29 && gy < 32 && gxp > 3 && gxp < 19;
                            bool boxBits = pattern == 1 && ((gy >= 8 && gy < 11 && gxp > 5 && gxp < 17) || (gy >= 28 && gy < 31 && gxp > 5 && gxp < 17) || (gy > 8 && gy < 31 && (gxp == 6 || gxp == 15)));
                            bool stroke = vStroke || vStroke2 || hTop || hMid || hBot || boxBits;
                            if (stroke) c = new Color32(250, 242, 216, 255);
                        }
                    }
                }
                px[y * W + x] = c;
            }
        }
        tex.SetPixels32(px);
        tex.Apply(true, true);
        return tex;
    }

    private static Texture2D MakeFacadeTexture(string kind, int seed)
    {
        const int size = 256;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
        tex.name = "CityFacade_" + kind;
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.filterMode = FilterMode.Bilinear;
        tex.anisoLevel = 4;
        Color32[] px = new Color32[size * size];
        Color32 baseWall;
        if (kind == "tower") baseWall = new Color32(64, 78, 96, 255);
        else if (kind == "residential") baseWall = new Color32(100, 86, 76, 255);
        else baseWall = new Color32(92, 78, 72, 255);

        const int cols = 8, rows = 6;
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
                bool frame = fx < 0.22f || fx > 0.78f || fy < 0.24f || fy > 0.80f;
                if (frame)
                {
                    int wallJit = (int)(Hash01(state + (uint)(cx * 7 + cy * 13)) * 14f) - 7;
                    c = new Color32((byte)Mathf.Clamp(baseWall.r + wallJit, 0, 255), (byte)Mathf.Clamp(baseWall.g + wallJit, 0, 255), (byte)Mathf.Clamp(baseWall.b + wallJit, 0, 255), 255);
                }
                else
                {
                    float lit = Hash01(state + (uint)(cx * 31 + cy * 67 + (x / 8) * 3));
                    bool on = lit > (kind == "commercial" ? 0.42f : 0.66f);
                    if (on)
                    {
                        if (kind == "tower")
                            c = lit > 0.86f ? new Color32(188, 212, 240, 255) : new Color32(120, 154, 196, 255);
                        else if (kind == "residential")
                            c = lit > 0.84f ? new Color32(238, 196, 136, 255) : new Color32(196, 146, 90, 255);
                        else
                            c = lit > 0.84f ? new Color32(244, 202, 140, 255) : new Color32(214, 138, 72, 255);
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
    public static void PrepareMaterials(Material metro, Material signBoard, Material glass)
    {
        _currentMetroMat = metro;
        _currentSignMat = signBoard;
        _currentGlassMat = glass;
    }
}
