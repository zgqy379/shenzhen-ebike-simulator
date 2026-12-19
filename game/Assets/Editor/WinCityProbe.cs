// P8 真实地图开放街区探针（Windows 同步 Web city.html / city-route.json）：
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod WinCityProbe.Run -logFile <log>
//   （需要图形设备：不要加 -nographics / -quit；探针通过环境变量 SZDQ_CITY_PROBE=1 触发城市模式）
//
// 验证内容：
//   A 数据：Resources/City/city_route.json 路线 7,773.7 m / 368 建筑 / 547 道路 / 76 绿地 / 17 水系，
//     来源 OSM ODbL + OSRM BSD-2，起点与终点名非空；
//   B 场景生成：CityModeDirector 激活、世界网格合并（建筑 ≤6 网格）、树 ≥500、路灯 ≥250、路牌/地标 ≥17/9、
//     候车亭 ≥6、矮护栏 ≥1000 段、2 m 非机动车道与 8.9 m 走廊参数；旧 M0 世界/车流/行人/事件/Sections 停用；
//   C 起点与 HUD：起点 s=40 m 且位于非机动车道内（4.05–6.05 m），HUD 行含车公庙/白石洲、7.8 km、路名与剩余里程；
//   D 路线可骑通：自动巡航沿路线骑完全程 7,773.7 m（倍速 6x），无离廊样本（|lateral|≤8.9 m）、不卡死；
//   E 帧预算：骑行中位 fps / draw calls / triangles 记录并与 11.6 电影档预算（60fps 目标 / ≤600 dc / ≤2.5M tri）对照；
//   F 截图：开局车公庙、沿途深南大道、终点白石洲 + 到达后截图，输出 JSON + 4 图。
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
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class WinCityProbe
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string Marker = "[WinCity]";
    private const double TimeoutSeconds = 600.0;
    private const int Width = 1600;
    private const int Height = 900;
    private const int WarmupFrames = 25;

    private const string KeyActive = "WinCityProbe.Active";
    private const string KeyStage = "WinCityProbe.Stage";
    private const string KeyStartTicks = "WinCityProbe.StartTicks";
    private const string KeyOk = "WinCityProbe.Ok";
    private const string KeyStopTicks = "WinCityProbe.StopTicks";

    private static string _stage = "preparing";
    private static string _fail = "";
    private static int _frame;
    private static int _stepFrame;
    private static float _prepStart;
    private static float _stageStart;
    private static Camera _cam;
    private static RenderTexture _rt;
    private static GraphicsQualityDirector _dir;
    private static CityModeDirector _city;
    private static RiderController _rider;
    private static bool _existsOk = true;

    private static float _shotLumaStart, _shotLumaMid, _shotLumaEnd, _shotLumaFinish;
    private static bool _shotStartOk, _shotMidOk, _shotEndOk, _shotFinishOk;

    private static float _rideWallStart;
    private static float _rideWallSeconds;
    private static float _rideTimeoutSeconds = 360f;
    private static bool _rideTimedOut;
    private static readonly List<float> _perfFps = new List<float>();
    private static readonly List<float> _perfDc = new List<float>();
    private static readonly List<float> _perfTri = new List<float>();
    private static int _perfFrames;
    private static float _perfSampleWall;
    private static int _perfLastFrame = -1;
    private static float _perfWindowStartWall;
    private static float _shotStageWall;
    private static float _perfNextSampleWall;
    private static int _geoRenderers;
    private static int _geoTriangles;
    private static int _lastLogSecond = -1;

    // facts
    private static float _dataDistance, _dataTotal;
    private static int _dataPoints, _dataBuildings, _dataRoads, _dataGreens, _dataWaters, _dataSegments;
    private static string _dataRouteName = "", _dataStartName = "", _dataEndName = "";
    private static string _sourcesJoined = "";
    private static bool _sourcesOk;

    private static int _worldMeshes, _buildingMeshes, _worldBuildings, _worldRoads, _worldGreens, _worldWaters;
    private static int _worldTrees, _worldLamps, _worldSigns, _worldLandmarks, _worldShelters, _worldGuardrails;
    private static int _worldBuildingMeshCount;
    private static float _worldTriangles, _worldRouteVerts;
    private static bool _buildingMeshesOk;
    private static bool _countsOk;
    private static bool _guardrailOk;
    private static bool _corridorConstsOk;

    private static int _hiddenRoots;
    private static bool _legacyStaticHidden, _legacyArtHidden, _legacyTrafficHidden, _legacyAiHidden;
    private static bool _sectionOff, _bridgeOff, _pedestriansOff;
    private static bool _legacyHiddenOk;

    private static bool _cityActive;
    private static bool _startLateralOk;
    private static float _startS, _startLateral, _startSpeed;
    private static float _riderMaxSpeed;

    private static bool _landmarksOk;
    private static Vector3 _startLandmarkPos, _endLandmarkPos;
    private static float _startLandmarkToRoute, _endLandmarkToRoute;
    private static int _stampCount, _roadSignCount;
    private static bool _metroStartRenderer, _metroEndRenderer, _metroStartText, _metroEndText;

    private static string _hudProgressLine = "", _hudRouteLine = "", _hudInitialRoad = "";
    private static bool _hudOk;

    private static bool _autoFinished, _autoOffRouteOk, _autoLateralOk, _autoStartEndOk;
    private static float _finalS, _finalLateral, _autoWallSec, _autoGameSec, _autoMaxLat, _autoMeanAbsLat, _autoSignedMeanLat;
    private static int _autoOffRouteSamples, _autoRouteSamples, _autoBikeLaneSamples;
    private static float _autoMinS, _autoMaxS;

    private static float _medFps, _medDc, _medTri, _peakDc, _peakTri;
    private static int _perfSamples;
    private static bool _perfOk;
    private static bool _shotsOk;
    private static string _gpuName = "", _gpuApi = "";
    private static int _gpuVramMb;
    private static float _finalRealtime;

    private static string OutDir
    {
        get
        {
            string overrideDir = Environment.GetEnvironmentVariable("SZDQ_CITY_PROBE_DIR");
            if (!string.IsNullOrEmpty(overrideDir)) return Path.GetFullPath(overrideDir);
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "Windows", "P8.1-城市视觉返工-20261219"));
        }
    }

    static WinCityProbe()
    {
        EditorApplication.update -= OnUpdate;
        EditorApplication.update += OnUpdate;
    }

    public static void Run()
    {
        Debug.Log(Marker + " Run() begin; batchMode=" + Application.isBatchMode + "; graphics=" + SystemInfo.graphicsDeviceType
            + "; gpu=" + SystemInfo.graphicsDeviceName + "; vramMB=" + SystemInfo.graphicsMemorySize + "; unity=" + Application.unityVersion);
        Environment.SetEnvironmentVariable(CityModeDirector.ProbeEnv, "1");
        Environment.SetEnvironmentVariable(CityModeDirector.AutoEnv, null);
        Environment.SetEnvironmentVariable(CityModeDirector.TimescaleEnv, null);
        Environment.SetEnvironmentVariable(CityModeDirector.ShotsEnv, null);
        SessionState.SetBool(KeyActive, true);
        SessionState.SetBool(KeyOk, false);
        SessionState.SetString(KeyStage, "request-play");
        SessionState.SetString(KeyStartTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
        try
        {
            Directory.CreateDirectory(OutDir);
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log(Marker + " scene opened: " + scene.name);
        }
        catch (Exception e)
        {
            Finish(false, "scene-open-failed: " + e.Message);
            return;
        }
        EditorApplication.isPlaying = true;
    }

    private static void OnUpdate()
    {
        if (!SessionState.GetBool(KeyActive, false)) return;
        long ticks;
        double elapsed = 0.0;
        if (long.TryParse(SessionState.GetString(KeyStartTicks, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks) && ticks > 0)
            elapsed = (DateTime.UtcNow.Ticks - ticks) / (double)TimeSpan.TicksPerSecond;
        if (elapsed > TimeoutSeconds) { Finish(false, "timeout at stage " + _stage); return; }

        string stage = SessionState.GetString(KeyStage, "");
        if (stage == "request-play")
        {
            if (Application.isPlaying)
            {
                SessionState.SetString(KeyStage, "play");
                _stage = "preparing";
                _frame = 0;
                _prepStart = Time.time;
            }
            return;
        }
        if (stage == "stopping-play")
        {
            long stopTicks;
            double stopElapsed = 0.0;
            if (long.TryParse(SessionState.GetString(KeyStopTicks, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out stopTicks) && stopTicks > 0)
                stopElapsed = (DateTime.UtcNow.Ticks - stopTicks) / (double)TimeSpan.TicksPerSecond;
            if (EditorApplication.isPlaying && stopElapsed < 5.0) return;
            Finish(SessionState.GetBool(KeyOk, false), null);
            return;
        }
        if (stage != "play") return;
        if (!Application.isPlaying) return;

        switch (_stage)
        {
            case "preparing":
                _frame++;
                if (_frame < WarmupFrames) return;
                if (Time.time - _prepStart < 1.2f) return;
                if (!Setup()) { Finish(false, _fail); return; }
                EnterStage("shot_start");
                return;

            case "shot_start":
                if (_stepFrame == 0) { _city.ResetRiderToStart(); _city.ApplyAtmosphere(); SnapChase(); _shotStageWall = Time.realtimeSinceStartup; }
                _stepFrame++;
                if (_stepFrame < 28 || Time.realtimeSinceStartup - _shotStageWall < 0.35f) return;
                SnapChase();
                _shotLumaStart = SaveShot("01-开局-车公庙.png", out _shotStartOk);
                CaptureStaticFacts();
                EnterStage("shot_mid");
                return;

            case "shot_mid":
                if (_stepFrame == 0) { _city.TeleportToS(3000f); _city.ApplyAtmosphere(); SnapChase(); _shotStageWall = Time.realtimeSinceStartup; }
                _stepFrame++;
                if (_stepFrame < 8 || Time.realtimeSinceStartup - _shotStageWall < 0.45f) return;
                SnapChase();
                _shotLumaMid = SaveShot("02-沿途-深南大道.png", out _shotMidOk);
                EnterStage("shot_end");
                return;

            case "shot_end":
                if (_stepFrame == 0) { _city.TeleportToS(_city.Data.Total - 475f); _city.ApplyAtmosphere(); SnapChase(); _shotStageWall = Time.realtimeSinceStartup; }
                _stepFrame++;
                if (_stepFrame < 8 || Time.realtimeSinceStartup - _shotStageWall < 0.45f) return;
                SnapChase();
                _shotLumaEnd = SaveShot("03-终点-白石洲.png", out _shotEndOk);
                if (Environment.GetEnvironmentVariable("SZDQ_CITY_QUICK_SHOTS") == "1")
                {
                    EnterStage("shot_finish_preview");
                    return;
                }
                EnterStage("ride_prepare");
                return;

            case "shot_finish_preview":
                if (_stepFrame == 0) { _city.TeleportToS(_city.Data.Total - 3.5f); _city.ApplyAtmosphere(); SnapChase(); _shotStageWall = Time.realtimeSinceStartup; }
                _stepFrame++;
                if (_stepFrame < 8 || Time.realtimeSinceStartup - _shotStageWall < 0.45f) return;
                SnapChase();
                SaveShot("04-到达-白石洲.png", out _);
                Finish(false, "quick shots only");
                return;

            case "ride_prepare":
                if (_stepFrame == 0)
                {
                    Time.timeScale = 1f;
                    _city.ResetRiderToStart();
                }
                _stepFrame++;
                if (_stepFrame < 12) return;
                _city.ResetRouteStats();
                _perfFps.Clear(); _perfDc.Clear(); _perfTri.Clear();
                _perfFrames = 0; _perfSamples = 0; _perfLastFrame = -1;
                _perfWindowStartWall = Time.realtimeSinceStartup;
                _perfNextSampleWall = _perfWindowStartWall + 3f;
                CaptureGeometryFacts();
                _rideTimedOut = false;
                _autoFinished = false;
                _rideWallStart = Time.realtimeSinceStartup;
                Time.timeScale = 6f;
                _city.SetAutoPilot(true);
                Debug.Log(Marker + " auto ride begin; total=" + F(_city.Data.Total) + " startS=" + F(_city.RouteS) + " timescale=6");
                EnterStage("ride");
                return;

            case "ride":
                SamplePerf();
                if (_city.FinishedReached)
                {
                    Time.timeScale = 1f;
                    _autoFinished = true;
                    _rideWallSeconds = Time.realtimeSinceStartup - _rideWallStart;
                    EnterStage("ride_done");
                    return;
                }
                if (Time.realtimeSinceStartup - _rideWallStart > _rideTimeoutSeconds)
                {
                    Time.timeScale = 1f;
                    _rideTimedOut = true;
                    _rideWallSeconds = Time.realtimeSinceStartup - _rideWallStart;
                    CaptureRideFacts();
                    Debug.LogWarning(Marker + " auto ride TIMEOUT s=" + F(_finalS) + " lat=" + F(_finalLateral) + " wall=" + F(_rideWallSeconds));
                    Finish(false, "auto-ride-timeout s=" + F(_finalS));
                    return;
                }
                int sec = Mathf.FloorToInt(Time.realtimeSinceStartup - _rideWallStart);
                if (sec / 30 != _lastLogSecond)
                {
                    _lastLogSecond = sec / 30;
                    Debug.Log(Marker + " riding wall=" + sec + "s s=" + F(_city.RouteS) + " rem=" + F(_city.RemainingMeters)
                        + " road=" + _city.CurrentRoadName + " lat=" + F(_city.SignedMeanLateral) + " off=" + _city.OffRouteSamples
                        + " speed=" + F(_rider != null ? _rider.SpeedKmh : 0f));
                }
                return;

            case "ride_done":
                if (_stepFrame == 0) { CaptureRideFacts(); }
                _stepFrame++;
                if (_stepFrame < 12) return;
                _shotLumaFinish = SaveShot("04-到达-白石洲.png", out _shotFinishOk);
                WriteJsonAndFinish();
                return;

            case "stopping-play":
                return;
        }
    }

    private static bool Setup()
    {
        _cam = Camera.main;
        if (_cam == null) { _fail = "no-camera"; return false; }
        _city = CityModeDirector.Instance;
        if (_city == null) { _fail = "no-city-director"; return false; }
        _cityActive = _city.Active;
        _rider = UnityEngine.Object.FindObjectOfType<RiderController>();
        if (_rider == null) { _fail = "no-rider"; return false; }
        if (!_city.Active) { _fail = "city-not-active"; return false; }

        _gpuName = SystemInfo.graphicsDeviceName;
        _gpuApi = SystemInfo.graphicsDeviceType.ToString();
        _gpuVramMb = SystemInfo.graphicsMemorySize;

        _rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        _rt.name = "WinCityRT";
        _rt.antiAliasing = 1;
        _cam.targetTexture = _rt;
        _cam.clearFlags = CameraClearFlags.Skybox;
        _cam.fieldOfView = 62f;
        _cam.farClipPlane = 900f;

        CinematicLook.Ensure();
        ClimateDirector.Ensure(ClimateSeason.Summer, ClimateTimeSlot.Golden, ClimateWeather.Clear);
        _dir = GraphicsQualityDirector.Ensure(GraphicsQualityDirector.QualityTier.Cinema);
        _dir.RestorePinnedAfterTest(GraphicsQualityDirector.QualityTier.Cinema);
        _city.ApplyAtmosphere();

        // HUD 在 RT 外，但这里核对 HUD 文本接口与字体资源；OnGUI 是否显示由 M0Hud 自身状态决定。
        M0Hud hud = UnityEngine.Object.FindObjectOfType<M0Hud>();
        if (hud == null) { _fail = "no-hud"; return false; }
        Debug.Log(Marker + " setup ok gpu=" + _gpuName + " cityMeshes=" + _city.World.meshes + " buildingMeshes=" + _city.World.buildingMeshes
            + " routeTotal=" + F(_city.Data.Total));
        return true;
    }

    private static void CaptureStaticFacts()
    {
        CityRouteData d = _city.Data;
        CityModeDirector.CityWorldStats w = _city.World;
        _dataDistance = d.DataDistance;
        _dataTotal = d.Total;
        _dataPoints = d.Points.Count;
        _dataSegments = d.RoadNames.Count;
        _dataRouteName = d.RouteName;
        _dataStartName = d.StartName;
        _dataEndName = d.EndName;
        TextAsset ta = Resources.Load<TextAsset>("City/city_route");
        if (ta != null)
        {
            CityModeDirector.CityRouteJson j = JsonUtility.FromJson<CityModeDirector.CityRouteJson>(ta.text);
            _dataBuildings = j.buildings != null ? j.buildings.Length : 0;
            _dataRoads = j.roads != null ? j.roads.Length : 0;
            _dataGreens = j.greens != null ? j.greens.Length : 0;
            _dataWaters = j.waters != null ? j.waters.Length : 0;
        }
        string sj = string.Join(" | ", d.Sources ?? new string[0]);
        _sourcesJoined = sj;
        _sourcesOk = sj.Contains("OpenStreetMap") && sj.Contains("ODbL") && sj.Contains("OSRM");

        _worldMeshes = w.meshes;
        _buildingMeshes = w.buildingMeshes;
        _worldBuildingMeshCount = w.buildingMeshes;
        _worldBuildings = w.buildings;
        _worldRoads = w.roads;
        _worldGreens = w.greens;
        _worldWaters = w.waters;
        _worldTrees = w.trees;
        _worldLamps = w.lamps;
        _worldSigns = w.signs;
        _worldLandmarks = w.landmarks;
        _worldShelters = w.shelters;
        _worldGuardrails = w.guardrailSegments;
        _worldTriangles = w.totalTriangles;
        _worldRouteVerts = w.routeVerts;

        _buildingMeshesOk = _worldBuildingMeshCount >= 1 && _worldBuildingMeshCount <= 6;
        _countsOk = Mathf.Abs(_dataTotal - 7773.7f) < 1f
            && _dataBuildings == 368 && _dataRoads == 547 && _dataGreens == 76 && _dataWaters == 17
            && _worldBuildings == 368 && _worldRoads == 547 && _worldGreens == 76 && _worldWaters == 17
            && _worldTrees >= 500 && _worldLamps >= 250 && _worldSigns >= 17 && _worldLandmarks >= 9 && _worldShelters >= 6;
        _guardrailOk = _worldGuardrails >= 1000 && Mathf.Abs(w.bikeLaneWidthM - 2.0f) < 0.01f && Mathf.Abs(w.corridorHalfWidthM - 8.9f) < 0.01f;
        _corridorConstsOk = Mathf.Abs(CityModeDirector.BikeLaneCenterLateral - 5.05f) < 0.01f
            && Mathf.Abs(CityModeDirector.GuardrailLateral - 4.02f) < 0.01f;

        // legacy hidden
        Scene scene = SceneManager.GetActiveScene();
        GameObject[] roots = scene.GetRootGameObjects();
        _legacyStaticHidden = true; _legacyArtHidden = true; _legacyTrafficHidden = true; _legacyAiHidden = true;
        for (int i = 0; i < roots.Length; i++)
        {
            GameObject r = roots[i];
            if (r == null) continue;
            if (r.name == "M0_StaticGeometry") _legacyStaticHidden = !r.activeSelf;
            if (r.name == "M0_ArtWorld") _legacyArtHidden = !r.activeSelf;
            if (r.name == "M0_TrafficPool") _legacyTrafficHidden = !r.activeSelf;
            if (r.name.StartsWith("AI_Cruiser_") && r.activeSelf) _legacyAiHidden = false;
        }
        _sectionOff = UnityEngine.Object.FindObjectOfType<SectionDirector>() == null;
        _bridgeOff = UnityEngine.Object.FindObjectOfType<M0EventRideBridge>() == null;
        _pedestriansOff = UnityEngine.Object.FindObjectOfType<M0Pedestrians>() == null;
        _legacyHiddenOk = _legacyStaticHidden && _legacyArtHidden && _legacyTrafficHidden && _legacyAiHidden && _sectionOff && _bridgeOff && _pedestriansOff;

        // start pose
        Vector3 rp = _rider.transform.position;
        CityQuery q = d.Query(rp.x, rp.z);
        _startS = q.s;
        _startLateral = q.lateral;
        _startSpeed = _rider.SpeedKmh;
        _riderMaxSpeed = _rider.maxSpeedKmh;
        _startLateralOk = Mathf.Abs(_startS - 40f) < 1.5f && _startLateral >= 4.05f && _startLateral <= 6.05f
            && Mathf.Abs(Mathf.DeltaAngle(_rider.transform.eulerAngles.y, d.Sample(40f).headingDeg)) < 3f
            && !_rider.clampToBounds && !_rider.lateralClampEnabled && _rider.sectionLimitKmh <= 0.001f;

        _hudProgressLine = _city.HudProgressLine();
        _hudRouteLine = _city.HudRouteLine();
        _hudInitialRoad = _city.CurrentRoadName;
        _hudOk = !string.IsNullOrEmpty(_hudProgressLine)
            && _hudProgressLine.Contains("车公庙") && _hudProgressLine.Contains("白石洲")
            && _hudProgressLine.Contains("7.8 km") && _hudProgressLine.Contains("进度")
            && _hudRouteLine.Contains("路名") && _hudRouteLine.Contains(_hudInitialRoad)
            && _hudRouteLine.Contains("剩余") && _hudRouteLine.Contains("7.7 km")
            && !string.IsNullOrEmpty(_hudInitialRoad) && !_hudInitialRoad.Contains("无名");

        // landmarks
        Transform wr = w.root != null ? w.root.transform : null;
        _metroStartRenderer = _metroEndRenderer = _metroStartText = _metroEndText = false;
        _stampCount = 0; _roadSignCount = 0;
        _startLandmarkPos = Vector3.zero; _endLandmarkPos = Vector3.zero;
        if (wr != null)
        {
            for (int i = 0; i < wr.childCount; i++)
            {
                Transform c = wr.GetChild(i);
                string n = c.name;
                if (n == "Landmark_Metro_Start")
                {
                    _startLandmarkPos = c.position;
                    _metroStartRenderer = c.GetComponent<MeshRenderer>() != null;
                    _metroStartText = c.Find("Text") != null;
                }
                else if (n == "Landmark_Metro_End")
                {
                    _endLandmarkPos = c.position;
                    _metroEndRenderer = c.GetComponent<MeshRenderer>() != null;
                    _metroEndText = c.Find("Text") != null;
                }
                else if (n.StartsWith("Landmark_Stamp")) _stampCount++;
                else if (n.StartsWith("RoadSign_")) _roadSignCount++;
            }
        }
        Vector2 sp = d.Sample(0f).pos;
        Vector2 ep = d.Sample(d.Total).pos;
        _startLandmarkToRoute = Vector2.Distance(new Vector2(_startLandmarkPos.x, _startLandmarkPos.z), sp);
        _endLandmarkToRoute = Vector2.Distance(new Vector2(_endLandmarkPos.x, _endLandmarkPos.z), ep);
        _landmarksOk = _metroStartRenderer && _metroEndRenderer && _metroStartText && _metroEndText
            && _stampCount >= 7 && _worldSigns >= 17
            && _startLandmarkToRoute > 5f && _startLandmarkToRoute < 25f
            && _endLandmarkToRoute > 5f && _endLandmarkToRoute < 25f;

        Debug.Log(Marker + " static facts: total=" + F(_dataTotal) + " counts=" + _worldBuildings + "/" + _worldRoads + "/" + _worldGreens + "/" + _worldWaters
            + " trees=" + _worldTrees + " lamps=" + _worldLamps + " signs=" + _worldSigns + " landmarks=" + _worldLandmarks
            + " guardrails=" + _worldGuardrails + " bMeshes=" + _worldBuildingMeshCount + " startS=" + F(_startS) + " startLat=" + F(_startLateral)
            + " hudOk=" + _hudOk + " legacyOk=" + _legacyHiddenOk + " landmarksOk=" + _landmarksOk);
    }

    private static void SnapChase()
    {
        ChaseCamera cc = UnityEngine.Object.FindObjectOfType<ChaseCamera>();
        if (cc != null) cc.SnapToTarget();
    }

    private static void CaptureGeometryFacts()
    {
        long tris = 0;
        int rend = 0;
        MeshFilter[] mfs = UnityEngine.Object.FindObjectsOfType<MeshFilter>();
        for (int i = 0; i < mfs.Length; i++)
        {
            MeshFilter mf = mfs[i];
            if (mf == null || mf.sharedMesh == null) continue;
            Renderer r = mf.GetComponent<Renderer>();
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            rend++;
            tris += mf.sharedMesh.triangles.Length / 3;
        }
        SkinnedMeshRenderer[] smrs = UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>();
        for (int i = 0; i < smrs.Length; i++)
        {
            SkinnedMeshRenderer smr = smrs[i];
            if (smr == null || smr.sharedMesh == null || !smr.enabled || !smr.gameObject.activeInHierarchy) continue;
            rend++;
            tris += smr.sharedMesh.triangles.Length / 3;
        }
        _geoRenderers = rend;
        _geoTriangles = tris > int.MaxValue ? int.MaxValue : (int)tris;
        Debug.Log(Marker + " geometry facts: renderers=" + _geoRenderers + " triangles=" + _geoTriangles);
    }

    private static void SamplePerf()
    {
        // 编辑器 EditorApplication.update 每秒调用上千次，不能直接按调用次数计帧；
        // 以 Time.frameCount 去重，按真实墙钟 3 s 窗口统计 FPS。
        if (Time.frameCount == _perfLastFrame) return;
        _perfLastFrame = Time.frameCount;
        if (_perfWindowStartWall <= 0f)
        {
            _perfWindowStartWall = Time.realtimeSinceStartup;
            _perfNextSampleWall = _perfWindowStartWall + 3f;
        }
        _perfFrames++;
        float nowWall = Time.realtimeSinceStartup;
        if (nowWall < _perfNextSampleWall) return;
        float elapsed = Mathf.Max(0.01f, nowWall - _perfWindowStartWall);
        _perfFps.Add(_perfFrames / elapsed);
        M1PerfSample s = M1PerfStats.Latest;
        if (s.drawCalls > 0) _perfDc.Add(s.drawCalls);
        if (s.triangles > 0) _perfTri.Add(s.triangles);
        _perfSamples = _perfFps.Count;
        _perfFrames = 0;
        _perfWindowStartWall = nowWall;
        _perfNextSampleWall = nowWall + 3f;
    }

    private static void CaptureRideFacts()
    {
        _finalS = _city.RouteS;
        _autoWallSec = _city.AutoWallSeconds > 0f ? _city.AutoWallSeconds : (Time.realtimeSinceStartup - _rideWallStart);
        _autoGameSec = _city.AutoGameSeconds;
        _autoMaxLat = _city.MaxAbsLateral;
        _autoMeanAbsLat = _city.MeanAbsLateral;
        _autoSignedMeanLat = _city.SignedMeanLateral;
        _autoOffRouteSamples = _city.OffRouteSamples;
        _autoRouteSamples = _city.RouteSamples;
        _autoBikeLaneSamples = _city.BikeLaneSamples;
        _autoMinS = _city.MinRouteSDuringAuto;
        _autoMaxS = _city.MaxRouteSDuringAuto;
        Vector3 rp = _rider != null ? _rider.transform.position : Vector3.zero;
        CityQuery q = _city.Data.Query(rp.x, rp.z, _city.RouteS);
        _finalLateral = q.lateral;

        _autoOffRouteOk = _autoOffRouteSamples == 0 && _autoMaxLat <= 8.9f;
        _autoLateralOk = _autoMeanAbsLat <= 8.0f && _autoBikeLaneSamples > (_autoRouteSamples * 0.55f);
        _autoStartEndOk = _autoMinS <= 41f && _autoMaxS >= _city.Data.Total - 5f && _finalS >= _city.Data.Total - 5f;
    }

    private static float Median(List<float> values)
    {
        if (values == null || values.Count == 0) return -1f;
        List<float> copy = new List<float>(values);
        copy.Sort();
        int n = copy.Count;
        return n % 2 == 1 ? copy[n / 2] : (copy[n / 2 - 1] + copy[n / 2]) * 0.5f;
    }

    private static float SaveShot(string fileName, out bool ok)
    {
        ok = false;
        try
        {
            RenderTexture.active = _rt;
            Texture2D tex = new Texture2D(_rt.width, _rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, _rt.width, _rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            byte[] png = tex.EncodeToPNG();
            Color32[] cols = tex.GetPixels32();
            double sum = 0;
            for (int i = 0; i < cols.Length; i++)
                sum += (cols[i].r * 54 + cols[i].g * 183 + cols[i].b * 19) >> 8;
            UnityEngine.Object.Destroy(tex);
            string path = Path.Combine(OutDir, fileName);
            File.WriteAllBytes(path, png);
            bool exists = File.Exists(path) && png.Length > 15000;
            float luma = (float)(sum / Math.Max(1, cols.Length) / 255.0);
            ok = exists && luma > 0.02f;
            if (!ok) _existsOk = false;
            Debug.Log(Marker + " shot " + fileName + " bytes=" + png.Length + " luma=" + F(luma) + " ok=" + ok);
            return luma;
        }
        catch (Exception e)
        {
            _existsOk = false;
            Debug.LogWarning(Marker + " shot failed " + fileName + ": " + e.Message);
            return -1f;
        }
    }

    private static void WriteJsonAndFinish()
    {
        _shotsOk = _existsOk && _shotStartOk && _shotMidOk && _shotEndOk && _shotFinishOk;
        _medFps = Median(_perfFps);
        _medDc = Median(_perfDc);
        _medTri = Median(_perfTri);
        _peakDc = _perfDc.Count > 0 ? 0f : -1f; _peakTri = _perfTri.Count > 0 ? 0f : -1f;
        for (int i = 0; i < _perfDc.Count; i++) if (_perfDc[i] > _peakDc) _peakDc = _perfDc[i];
        for (int i = 0; i < _perfTri.Count; i++) if (_perfTri[i] > _peakTri) _peakTri = _perfTri[i];
        // 编辑器 batchmode 下 ProfilerRecorder 的 Render 计数常为 0（构建包内 M1PerfStats 有真实值），
        // 探针对帧预算只做「帧率 + 活动几何代理（renderer 数 / 三角形）」检查，真实包内 dc/tri 由 P8 包内实跑门禁复核。
        bool runtimeCountersOk = _perfDc.Count == 0 || (_medDc > 0f && _medDc <= 600f && _medTri > 0f && _medTri <= 2500000f);
        _perfOk = _perfSamples >= 8 && _medFps >= 20f && runtimeCountersOk
            && _geoRenderers > 0 && _geoRenderers <= 600 && _geoTriangles > 0 && _geoTriangles <= 2500000;

        bool dataOk = Mathf.Abs(_dataTotal - 7773.7f) < 1f && _dataBuildings == 368 && _dataRoads == 547 && _dataGreens == 76 && _dataWaters == 17
            && _sourcesOk && _dataPoints == 57 && _dataSegments == 10 && !string.IsNullOrEmpty(_dataStartName) && !string.IsNullOrEmpty(_dataEndName);
        bool worldOk = _cityActive && _worldMeshes >= 12 && _buildingMeshesOk && _countsOk && _guardrailOk && _corridorConstsOk;
        bool routeOk = _autoFinished && _autoStartEndOk && _autoOffRouteOk && _autoLateralOk;
        bool pass = dataOk && worldOk && _legacyHiddenOk && _startLateralOk && _hudOk && _landmarksOk && routeOk && _perfOk && _shotsOk;

        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("WinCityProbe"));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("graphicsDevice", JsonValue.String(_gpuName));
        root.Set("graphicsApi", JsonValue.String(_gpuApi));
        root.Set("graphicsMemoryMB", JsonValue.Number(_gpuVramMb));
        root.Set("resolution", JsonValue.String(Width + "x" + Height));
        root.Set("probeRealtimeSeconds", JsonValue.Number(Math.Round((double)_finalRealtime, 1)));

        JsonValue data = JsonValue.NewObject();
        data.Set("routeName", JsonValue.String(_dataRouteName));
        data.Set("startName", JsonValue.String(_dataStartName));
        data.Set("endName", JsonValue.String(_dataEndName));
        data.Set("routeDistance", JsonValue.Number(Math.Round((double)_dataDistance, 1)));
        data.Set("routeTotal", JsonValue.Number(Math.Round((double)_dataTotal, 1)));
        data.Set("points", JsonValue.Number(_dataPoints));
        data.Set("segments", JsonValue.Number(_dataSegments));
        data.Set("buildings", JsonValue.Number(_dataBuildings));
        data.Set("roads", JsonValue.Number(_dataRoads));
        data.Set("greens", JsonValue.Number(_dataGreens));
        data.Set("waters", JsonValue.Number(_dataWaters));
        data.Set("sources", JsonValue.String(_sourcesJoined));
        data.Set("ok", JsonValue.Bool(dataOk));
        root.Set("data", data);

        JsonValue world = JsonValue.NewObject();
        world.Set("active", JsonValue.Bool(_cityActive));
        world.Set("meshes", JsonValue.Number(_worldMeshes));
        world.Set("buildingMeshes", JsonValue.Number(_worldBuildingMeshCount));
        world.Set("buildings", JsonValue.Number(_worldBuildings));
        world.Set("roads", JsonValue.Number(_worldRoads));
        world.Set("greens", JsonValue.Number(_worldGreens));
        world.Set("waters", JsonValue.Number(_worldWaters));
        world.Set("trees", JsonValue.Number(_worldTrees));
        world.Set("lamps", JsonValue.Number(_worldLamps));
        world.Set("signs", JsonValue.Number(_worldSigns));
        world.Set("landmarks", JsonValue.Number(_worldLandmarks));
        world.Set("shelters", JsonValue.Number(_worldShelters));
        world.Set("guardrailSegments", JsonValue.Number(_worldGuardrails));
        world.Set("routeVerts", JsonValue.Number(_worldRouteVerts));
        world.Set("worldTriangles", JsonValue.Number(_worldTriangles));
        world.Set("bikeLaneWidthM", JsonValue.Number(Math.Round((double)_city.World.bikeLaneWidthM, 2)));
        world.Set("corridorHalfWidthM", JsonValue.Number(Math.Round((double)_city.World.corridorHalfWidthM, 2)));
        world.Set("landmarkStartToRouteM", JsonValue.Number(Math.Round((double)_startLandmarkToRoute, 2)));
        world.Set("landmarkEndToRouteM", JsonValue.Number(Math.Round((double)_endLandmarkToRoute, 2)));
        world.Set("stampCount", JsonValue.Number(_stampCount));
        world.Set("roadSignCount", JsonValue.Number(_roadSignCount));
        world.Set("ok", JsonValue.Bool(worldOk && _landmarksOk));
        root.Set("world", world);

        JsonValue legacy = JsonValue.NewObject();
        legacy.Set("staticGeometryHidden", JsonValue.Bool(_legacyStaticHidden));
        legacy.Set("artWorldHidden", JsonValue.Bool(_legacyArtHidden));
        legacy.Set("trafficPoolHidden", JsonValue.Bool(_legacyTrafficHidden));
        legacy.Set("aiCruisersHidden", JsonValue.Bool(_legacyAiHidden));
        legacy.Set("sectionDirectorOff", JsonValue.Bool(_sectionOff));
        legacy.Set("eventBridgeOff", JsonValue.Bool(_bridgeOff));
        legacy.Set("pedestriansOff", JsonValue.Bool(_pedestriansOff));
        legacy.Set("ok", JsonValue.Bool(_legacyHiddenOk));
        root.Set("legacyIsolation", legacy);

        JsonValue startInfo = JsonValue.NewObject();
        startInfo.Set("s", JsonValue.Number(Math.Round((double)_startS, 2)));
        startInfo.Set("lateral", JsonValue.Number(Math.Round((double)_startLateral, 2)));
        startInfo.Set("speedKmh", JsonValue.Number(Math.Round((double)_startSpeed, 2)));
        startInfo.Set("maxSpeedKmh", JsonValue.Number(Math.Round((double)_riderMaxSpeed, 2)));
        startInfo.Set("lateralInBikeLane", JsonValue.Bool(_startLateralOk));
        startInfo.Set("hudProgressLine", JsonValue.String(_hudProgressLine));
        startInfo.Set("hudRouteLine", JsonValue.String(_hudRouteLine));
        startInfo.Set("hudInitialRoad", JsonValue.String(_hudInitialRoad));
        startInfo.Set("hudOk", JsonValue.Bool(_hudOk));
        root.Set("start", startInfo);

        JsonValue ride = JsonValue.NewObject();
        ride.Set("finished", JsonValue.Bool(_autoFinished));
        ride.Set("timedOut", JsonValue.Bool(_rideTimedOut));
        ride.Set("waypointsCompleted", JsonValue.Bool(_autoStartEndOk));
        ride.Set("finalS", JsonValue.Number(Math.Round((double)_finalS, 2)));
        ride.Set("routeTotal", JsonValue.Number(Math.Round((double)_dataTotal, 2)));
        ride.Set("finalLateral", JsonValue.Number(Math.Round((double)_finalLateral, 2)));
        ride.Set("wallSeconds", JsonValue.Number(Math.Round((double)_autoWallSec, 1)));
        ride.Set("gameSeconds", JsonValue.Number(Math.Round((double)_autoGameSec, 1)));
        ride.Set("maxAbsLateral", JsonValue.Number(Math.Round((double)_autoMaxLat, 2)));
        ride.Set("meanAbsLateral", JsonValue.Number(Math.Round((double)_autoMeanAbsLat, 2)));
        ride.Set("signedMeanLateral", JsonValue.Number(Math.Round((double)_autoSignedMeanLat, 2)));
        ride.Set("offRouteSamples", JsonValue.Number(_autoOffRouteSamples));
        ride.Set("routeSamples", JsonValue.Number(_autoRouteSamples));
        ride.Set("bikeLaneSamples", JsonValue.Number(_autoBikeLaneSamples));
        ride.Set("bikeLaneRatio", JsonValue.Number(_autoRouteSamples > 0 ? Math.Round((double)_autoBikeLaneSamples / _autoRouteSamples, 3) : 0));
        ride.Set("minS", JsonValue.Number(Math.Round((double)_autoMinS, 2)));
        ride.Set("maxS", JsonValue.Number(Math.Round((double)_autoMaxS, 2)));
        ride.Set("offRouteOk", JsonValue.Bool(_autoOffRouteOk));
        ride.Set("lateralOk", JsonValue.Bool(_autoLateralOk));
        ride.Set("ok", JsonValue.Bool(routeOk));
        root.Set("autoRide", ride);

        JsonValue perf = JsonValue.NewObject();
        perf.Set("samples", JsonValue.Number(_perfSamples));
        perf.Set("medianFps", JsonValue.Number(Math.Round((double)_medFps, 2)));
        perf.Set("medianDrawCalls", JsonValue.Number(Math.Round((double)_medDc, 1)));
        perf.Set("peakDrawCalls", JsonValue.Number(Math.Round((double)_peakDc, 1)));
        perf.Set("medianTriangles", JsonValue.Number(Math.Round((double)_medTri, 1)));
        perf.Set("peakTriangles", JsonValue.Number(Math.Round((double)_peakTri, 1)));
        perf.Set("budgetDrawCalls", JsonValue.Number(600));
        perf.Set("budgetTriangles", JsonValue.Number(2500000));
        perf.Set("geometryRenderers", JsonValue.Number(_geoRenderers));
        perf.Set("geometryTriangles", JsonValue.Number(_geoTriangles));
        perf.Set("runtimeDcSource", JsonValue.String("编辑器 batchmode 下 ProfilerRecorder 计数可能为 0，真实 dc/tri 见 P8 包内 M1-PERF 日志"));
        perf.Set("minFps", JsonValue.Number(20));
        perf.Set("withinBudget", JsonValue.Bool(_perfOk));
        perf.Set("note", JsonValue.String("本机核显指示性实测；预算按需求 11.6 电影档，真机验收另测"));
        root.Set("performance", perf);

        JsonValue shots = JsonValue.NewObject();
        shots.Set("startLuma", JsonValue.Number(Math.Round((double)_shotLumaStart, 4)));
        shots.Set("midLuma", JsonValue.Number(Math.Round((double)_shotLumaMid, 4)));
        shots.Set("endLuma", JsonValue.Number(Math.Round((double)_shotLumaEnd, 4)));
        shots.Set("finishLuma", JsonValue.Number(Math.Round((double)_shotLumaFinish, 4)));
        shots.Set("files", JsonValue.String("01-开局-车公庙.png,02-沿途-深南大道.png,03-终点-白石洲.png,04-到达-白石洲.png"));
        shots.Set("ok", JsonValue.Bool(_shotsOk));
        root.Set("screenshots", shots);

        JsonValue checks = JsonValue.NewObject();
        checks.Set("routeDataIntegrity", JsonValue.Bool(dataOk));
        checks.Set("cityWorldGenerated", JsonValue.Bool(worldOk));
        checks.Set("buildingMeshesMerged", JsonValue.Bool(_buildingMeshesOk));
        checks.Set("landmarksAndSigns", JsonValue.Bool(_landmarksOk));
        checks.Set("legacyWorldIsolated", JsonValue.Bool(_legacyHiddenOk));
        checks.Set("startPoseInBikeLane", JsonValue.Bool(_startLateralOk));
        checks.Set("hudRoadAndRemaining", JsonValue.Bool(_hudOk));
        checks.Set("routeRideableFullLength", JsonValue.Bool(routeOk));
        checks.Set("autoRideStayedInCorridor", JsonValue.Bool(_autoOffRouteOk));
        checks.Set("autoRideLaneAdherence", JsonValue.Bool(_autoLateralOk));
        checks.Set("frameBudget", JsonValue.Bool(_perfOk));
        checks.Set("screenshotsExist", JsonValue.Bool(_shotsOk));
        root.Set("checks", checks);
        root.Set("pass", JsonValue.Bool(pass));

        _finalRealtime = Time.realtimeSinceStartup;
        root.Set("probeRealtimeSeconds", JsonValue.Number(Math.Round((double)_finalRealtime, 1)));
        string jsonPath = Path.Combine(OutDir, "win-city-probe.json");
        File.WriteAllText(jsonPath, root.ToJson(), new UTF8Encoding(false));
        Debug.Log(Marker + " json written: " + jsonPath + "; pass=" + pass + " checks data=" + dataOk + " world=" + worldOk + " legacy=" + _legacyHiddenOk
            + " start=" + _startLateralOk + " hud=" + _hudOk + " landmarks=" + _landmarksOk + " ride=" + routeOk + " perf=" + _perfOk
            + " shots=" + _shotsOk);
        _finalRealtime = Time.realtimeSinceStartup;
        SessionState.SetBool(KeyOk, pass);
        SessionState.SetString(KeyStopTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
        SessionState.SetString(KeyStage, "stopping-play");
        EditorApplication.isPlaying = false;
    }

    private static void EnterStage(string stage)
    {
        _stage = stage;
        _stepFrame = 0;
        _stageStart = Time.time;
    }

    private static string F(float v) { return v.ToString("0.####", CultureInfo.InvariantCulture); }

    private static void Finish(bool ok, string reason)
    {
        SessionState.SetBool(KeyActive, false);
        SessionState.SetString(KeyStage, "done");
        int exitCode = ok ? 0 : 2;
        Debug.Log(Marker + " FINISH exitCode=" + exitCode + "; reason=" + (reason ?? "none"));
        if (Application.isBatchMode)
            EditorApplication.delayCall += delegate { EditorApplication.Exit(exitCode); };
    }
}