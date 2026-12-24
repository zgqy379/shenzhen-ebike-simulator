// P9 界面与交互补齐探针（Windows）：
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod WinP9Probe.Run -logFile <log>
//   需要图形设备（不要 -nographics / -quit）；探针通过环境变量 SZDQ_P9_PROBE=1 触发城市模式。
//
// 验证内容（全部通过 API/状态与 RT 截图核对，IMGUI 成图由包内 SZDQ_CITY_P9_TOUR=1 实跑另取）：
//   A 字体与 HUD：得意黑 + Barlow 资源就位、CityHud 自检（1280x720 / 1024x700 / 1600x900 布局不重叠不出界）；
//   B 3D 仪表与街景生命：第一人称仪表位置/贴图/刷新、10 名骨骼行人 Walk 循环、终点广场非空；
//   C 机位：V 循环 chase→first→far→chase、第一人称隐藏车壳且仪表投影在视口内、C 两个电影镜头自动回追尾；
//   D 店铺：7 家摊位与菜单数据、近店提示、进店/取消、按序购买 6 家（钱包/心态/耗时/见闻/存档）、余额不足与只看看；
//   E 拍照：冻结、环绕/缩放、快门计数与入见闻录、退出恢复追尾；
//   F 见闻录/存档码：SZDQ1 格式与校验、自导入不重复、非法码拒绝、外来码合并（见闻/结局/用时/次数）、写盘；
//   G 收工：到终点结算「体面的一天」、统计与最佳记录、收工后进店/拍照被拦、重复结算不累加；
//   H 输出 JSON + 7 张探针 RT 截图（无 HUD，仅核对 3D 仪表/机位/摊位/结局构图）。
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
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class WinP9Probe
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string Marker = "[WinP9]";
    private const double TimeoutSeconds = 420.0;
    private const int Width = 1600;
    private const int Height = 900;
    private const int WarmupFrames = 25;

    private const string KeyActive = "WinP9Probe.Active";
    private const string KeyStage = "WinP9Probe.Stage";
    private const string KeyStartTicks = "WinP9Probe.StartTicks";
    private const string KeyOk = "WinP9Probe.Ok";
    private const string KeyStopTicks = "WinP9Probe.StopTicks";

    private static string _stage = "preparing";
    private static string _fail = "";
    private static int _frame;
    private static int _stepFrame;
    private static int _stageStartFrame;
    private static int _subStartFrame;
    private static float _subWall;
    private static float _prepStart;
    private static float _stageWallStart;
    private static Camera _cam;
    private static RenderTexture _rt;
    private static CityModeDirector _city;
    private static RiderController _rider;
    private static CityInteractionDirector _it;
    private static ChaseCamera _chase;
    private static CityHud _hud;
    private static GraphicsQualityDirector _dir;

    // facts: setup
    private static bool _hudOk, _fontsOk, _dashOk, _streetOk, _shopsDataOk, _stallOk, _layoutOk;
    private static string _hudDetail = "", _dashDetail = "", _streetDetail = "";
    private static string _displayFont = "", _digitsFont = "";
    private static float _dashFwd, _dashUp, _dashVpX, _dashVpY, _dashVpZ;
    private static int _dashUpdates, _dashTexW, _dashTexH;
    private static string _dashLastText = "";
    private static int _pedCount, _skeletalCount, _walkCount, _propCount, _stallCount;
    private static string _streetStatus = "";
    private static string _shopNamesJoined = "", _shopSidesJoined = "";
    private static int _shopGoodsTotal;

    // facts: camera
    private static bool _viewCycleOk, _firstPersonOk, _cinematicOk, _cineReturnOk;
    private static string _viewTrace = "";
    private static string _cineTrace = "";
    private static float _firstDashVpX, _firstDashVpY, _firstDashVpZ;

    // facts: shops
    private static int _shopIdx, _shopSub;
    private static readonly StringBuilder _shopLog = new StringBuilder();
    private static int _expWallet = 50, _expMood = 74, _expPurchased, _expMinutes, _expVisited;
    private static bool _promptOk, _shopOpenCancelOk, _shopBuyOk, _shopNoMoneyOk, _shopLeaveOk, _shopVisitedBlockOk, _shopIgnoreVisitedOk;
    private static int _finalWallet = 50, _finalMood = 74, _finalPurchased, _finalMinutes, _finalVisited, _finalChronicle;
    private static string _noMoneyReason = "", _leaveReason = "";

    // facts: photo
    private static bool _photoEnterOk, _photoMoveOk, _photoCaptureOk, _photoExitOk, _photoFileOk;
    private static string _photoPath = "", _photoErr = "";
    private static float _photoDist0, _photoDist1, _photoAz0, _photoAz1, _photoEl0, _photoEl1;
    private static long _photoBytes;
    private static int _photoCount = -1, _chronicleAfterPhoto = -1;

    // facts: journal / save
    private static bool _journalOpenOk, _journalCloseOk, _codeFormatOk, _codePayloadOk, _codeSelfImportOk, _codeClipboardOk;
    private static bool _codeBadRejectOk, _codeForeignMergeOk, _codeDupOk, _codeUiBadOk, _codeDiskOk;
    private static string _codePrefix = "", _codeErr = "", _importErr1 = "", _importErr2 = "";
    private static int _codeLen, _codeChronicle, _codeForeignCount, _codeRuns, _codeTs;
    private static string _codeEnding = "", _codeTime = "", _payloadJson = "";

    // facts: finish
    private static bool _finishReached, _finishEndingOk, _finishRunsOk, _finishTimeOk, _finishChronicleOk;
    private static bool _finishBlockShopOk, _finishBlockPhotoOk, _finishJournalOk, _finishIdempotentOk;
    private static string _finishEnding = "", _finishSummary = "", _finishClock = "";
    private static int _finishRuns, _finishChronicle, _afterFinishRuns, _finishTimeSec;
    private static float _finishClockSec;

    private static int _shotOk, _shotTotal;
    private static bool _rtDirReady;

    private static string OutDir
    {
        get
        {
            string o = Environment.GetEnvironmentVariable("SZDQ_P9_PROBE_DIR");
            if (!string.IsNullOrEmpty(o)) return Path.GetFullPath(o);
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "Windows", "P9-界面与交互补齐-20261219"));
        }
    }

    private static string RtDir { get { return Path.Combine(OutDir, "探针RT"); } }

    static WinP9Probe()
    {
        EditorApplication.update -= OnUpdate;
        EditorApplication.update += OnUpdate;
    }

    public static void Run()
    {
        Debug.Log(Marker + " Run() begin; batchMode=" + Application.isBatchMode + "; graphics=" + SystemInfo.graphicsDeviceType
            + "; gpu=" + SystemInfo.graphicsDeviceName + "; unity=" + Application.unityVersion);
        Environment.SetEnvironmentVariable("SZDQ_P9_PROBE", "1");
        Environment.SetEnvironmentVariable(CityModeDirector.ProbeEnv, "1");
        Environment.SetEnvironmentVariable(CityModeDirector.AutoEnv, null);
        Environment.SetEnvironmentVariable(CityModeDirector.TimescaleEnv, null);
        Environment.SetEnvironmentVariable(CityModeDirector.ShotsEnv, null);
        Environment.SetEnvironmentVariable(CityInteractionDirector.TourEnv, null);
        SessionState.SetBool(KeyActive, true);
        SessionState.SetBool(KeyOk, false);
        SessionState.SetString(KeyStage, "request-play");
        SessionState.SetString(KeyStartTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
        try
        {
            Directory.CreateDirectory(OutDir);
            Directory.CreateDirectory(RtDir);
            _rtDirReady = true;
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
        if (stage != "play" || !Application.isPlaying) return;

        switch (_stage)
        {
            case "preparing":
                _frame++;
                if (_frame < WarmupFrames) return;
                if (Time.time - _prepStart < 1.2f) return;
                if (!Setup()) { Finish(false, _fail); return; }
                EnterStage("check_setup");
                return;

            case "check_setup":
                _stepFrame++;
                if (Time.frameCount - _stageStartFrame < 4 || Time.realtimeSinceStartup - _stageWallStart < 0.25f) return;
                CaptureSetupFacts();
                EnterStage("camera_chase");
                return;

            case "camera_chase":
                if (_stepFrame == 0)
                {
                    if (_chase == null) { Finish(false, "no-chase-camera"); return; }
                    _chase.SetCameraMode(ChaseCamera.ModeChase, 0f);
                    _chase.SnapToTarget();
                    _city.ResetRiderToStart();
                    _rider.FreezeMotion();
                    _chase.SnapToTarget();
                    _stageWallStart = Time.realtimeSinceStartup;
                }
                _stepFrame++;
                if (Time.frameCount - _stageStartFrame < 5 || Time.realtimeSinceStartup - _stageWallStart < 0.25f) return;
                _chase.SnapToTarget();
                SaveShot("p9-rt-01-追尾.png");
                // V: chase -> first
                string a = _chase.CycleView();
                _chase.SnapToTarget();
                _viewTrace = _chase.ViewMode + ":" + a;
                EnterStage("camera_first");
                return;

            case "camera_first":
                if (_stepFrame == 0) _chase.SnapToTarget();
                _stepFrame++;
                if (Time.frameCount - _stageStartFrame < 4 || Time.realtimeSinceStartup - _stageWallStart < 0.12f) return;
                _chase.SnapToTarget();
                bool hidden = _rider.visualRoot != null && !_rider.visualRoot.gameObject.activeSelf;
                CityDashboard dash = _it.Dashboard;
                if (dash != null)
                {
                    Vector3 vp = _cam.WorldToViewportPoint(dash.WorldCenter);
                    _firstDashVpX = vp.x; _firstDashVpY = vp.y; _firstDashVpZ = vp.z;
                }
                _firstPersonOk = _chase.ViewMode == ChaseCamera.ModeFirst && hidden && dash != null && dash.RendererVisible
                    && _firstDashVpZ > 0.05f && _firstDashVpX > 0.15f && _firstDashVpX < 0.85f && _firstDashVpY > -0.05f && _firstDashVpY < 0.8f;
                SaveShot("p9-rt-02-第一人称-3D仪表.png");
                // V: first -> far
                _chase.CycleView();
                _chase.SnapToTarget();
                _viewTrace += "->" + _chase.ViewMode;
                EnterStage("camera_far");
                return;

            case "camera_far":
                _stepFrame++;
                if (Time.frameCount - _stageStartFrame < 3 || Time.realtimeSinceStartup - _stageWallStart < 0.08f) return;
                string farMode = _chase.ViewMode;
                bool riderShown = _rider.visualRoot == null || _rider.visualRoot.gameObject.activeSelf;
                _chase.CycleView();
                _chase.SnapToTarget();
                _viewTrace += "->" + _chase.ViewMode + "(far=" + farMode + ",riderShown=" + riderShown + ")";
                _viewCycleOk = _viewTrace.StartsWith("first:first") && farMode == ChaseCamera.ModeFar && riderShown
                    && _chase.ViewMode == ChaseCamera.ModeChase && _firstPersonOk;
                EnterStage("camera_cine");
                return;

            case "camera_cine":
                if (_stepFrame == 0)
                {
                    _chase.SetCameraMode(ChaseCamera.ModeChase, 0f);
                    _chase.SnapToTarget();
                    bool ok1 = _chase.NextCinematic();
                    _chase.SnapToTarget();
                    _cineTrace = _chase.ViewMode;
                    if (!ok1) _cineTrace += "!next1";
                }
                _stepFrame++;
                if (Time.frameCount - _stageStartFrame < 4 || Time.realtimeSinceStartup - _stageWallStart < 0.12f) return;
                _chase.SnapToTarget();
                bool sideOk = _chase.ViewMode == ChaseCamera.ModeCineSide && _chase.IsCinematic;
                _cinematicOk = sideOk;
                SaveShot("p9-rt-03-电影镜头-侧移.png");
                _chase.NextCinematic();
                _chase.SnapToTarget();
                _cineTrace += "->" + _chase.ViewMode;
                EnterStage("camera_cine_front");
                return;

            case "camera_cine_front":
                _stepFrame++;
                if (Time.frameCount - _stageStartFrame < 4 || Time.realtimeSinceStartup - _stageWallStart < 0.12f) return;
                _chase.SnapToTarget();
                bool frontOk = _chase.ViewMode == ChaseCamera.ModeCineFront && _chase.IsCinematic;
                SaveShot("p9-rt-04-电影镜头-迎面.png");
                _chase.SetCameraMode(ChaseCamera.ModeCineSide, 0.16f);
                _chase.SnapToTarget();
                _stageWallStart = Time.realtimeSinceStartup;
                _cinematicOk = _cinematicOk && frontOk;
                EnterStage("camera_cine_return");
                return;

            case "camera_cine_return":
                _stepFrame++;
                if (Time.realtimeSinceStartup - _stageWallStart < 0.75f) return;
                _chase.SnapToTarget();
                _cineTrace += "->auto:" + _chase.ViewMode;
                _cineReturnOk = _chase.ViewMode == ChaseCamera.ModeChase && !_chase.IsCinematic;
                EnterStage("shop_start");
                return;

            case "shop_start":
                if (_stepFrame == 0)
                {
                    _it.ResetForTest(Path.Combine(Path.GetTempPath(), "szdq_p9_probe_best.json"));
                    _expWallet = 50; _expMood = 74; _expPurchased = 0; _expMinutes = 0; _expVisited = 0;
                    _shopIdx = 0; _shopSub = 0;
                    _shopBuyOk = true;
                    _shopLog.Length = 0;
                    EnterStage("shop_loop");
                    return;
                }
                return;

            case "shop_loop":
                if (_shopIdx >= 7)
                {
                    _finalWallet = _it.Wallet; _finalMood = _it.Mood; _finalPurchased = _it.Purchased;
                    _finalMinutes = _it.PurchasedMinutes; _finalVisited = _it.VisitedCount; _finalChronicle = _it.ChronicleCount;
                    EnterStage("photo_start");
                    return;
                }
                if (_shopSub == 0)
                {
                    if (_stepFrame == 0)
                    {
                        ShopDef s = _it.Shops[_shopIdx];
                        _city.TeleportToS(s.S - 15f);
                        _rider.FreezeMotion();
                        _chase.SetCameraMode(ChaseCamera.ModeChase, 0f);
                        _chase.SnapToTarget();
                        _subStartFrame = Time.frameCount;
                        _subWall = Time.realtimeSinceStartup;
                    }
                    _stepFrame++;
                    if (Time.frameCount - _subStartFrame < 4 || Time.realtimeSinceStartup - _subWall < 0.12f) return;
                    ShopDef shop = _it.Shops[_shopIdx];
                    if (_it.PromptShop != shop)
                    {
                        _promptOk = false;
                        _shopLog.Append("[" + shop.id + " prompt=" + (_it.PromptShop != null ? _it.PromptShop.id : "null")
                            + " speed=" + F(_rider.SpeedKmh) + " s=" + F(_city.RouteS) + " shopS=" + F(shop.S)
                            + " modal=" + _it.IsModalOpen + " complete=" + _it.RideComplete + "] ");
                    }
                    else if (_shopIdx == 0) _promptOk = true;
                    if (_shopIdx == 0)
                    {
                        _chase.SnapToTarget();
                        SaveShot("p9-rt-05-店铺外摆.png");
                    }
                    bool opened = _it.OpenNearbyShop();
                    bool openState = opened && _it.ShopOpen && _it.ActiveShop == shop && M0Input.InputLocked;
                    if (_shopIdx == 0)
                    {
                        // 开菜单时再按 E 不应重复打开；Esc 取消后恢复输入并可重新进店
                        bool reopenWhileOpen = _it.OpenNearbyShop();
                        _it.CancelShop();
                        bool cancelled = !_it.ShopOpen && _it.ActiveShop == null && !M0Input.InputLocked;
                        bool openedAgain = _it.OpenNearbyShop();
                        _shopOpenCancelOk = openState && !reopenWhileOpen && cancelled && openedAgain && _it.ShopOpen;
                    }
                    else if (!openState) _shopLog.Append("[" + shop.id + " open failed] ");

                    ShopDef cur = _it.Shops[_shopIdx];
                    if (_shopIdx < 6)
                    {
                        ShopGoods g = cur.goods[0];
                        int walletBefore = _it.Wallet, moodBefore = _it.Mood, minBefore = _it.PurchasedMinutes, chrShopBefore = _it.ChronicleCount;
                        ShopChoiceResult r = _it.ChooseShop(0);
                        bool ok = r.Ok && r.Bought && r.Id == cur.id && r.Item == g.item && r.Cost == g.cost && r.StatusGain == g.status && r.ClockGain == g.clock
                            && !_it.ShopOpen && _it.ActiveShop == null && !M0Input.InputLocked
                            && _it.Wallet == walletBefore - g.cost && _it.Mood == Mathf.Min(100, moodBefore + g.status)
                            && _it.PurchasedMinutes == minBefore + g.clock && _it.ChronicleCount == chrShopBefore + 1 && _it.IsVisited(cur.id);
                        if (!ok) _shopBuyOk = false;
                        _expWallet -= g.cost;
                        _expMood = Mathf.Min(100, _expMood + g.status);
                        _expPurchased++;
                        _expMinutes += g.clock;
                        _expVisited++;
                        _shopLog.Append("[" + cur.id + " buy=" + r.Ok + " " + r.Reason + " w=" + _it.Wallet + " m=" + _it.Mood + "] ");
                        if (_shopIdx == 0)
                        {
                            // 已访问店铺不再触发默认提示；ignoreVisited 仍能找到
                            _shopIgnoreVisitedOk = _it.FindNearbyShop(true) == cur && _it.FindNearbyShop(false) == null;
                        }
                    }
                    else
                    {
                        int walletBefore = _it.Wallet, visBefore = _it.VisitedCount;
                        ShopChoiceResult r1 = _it.ChooseShop(0);
                        _noMoneyReason = r1.Reason;
                        _shopNoMoneyOk = !r1.Ok && !r1.Bought && r1.Reason == "no-money" && _it.Wallet == walletBefore && _it.VisitedCount == visBefore && !_it.ShopOpen;
                        bool reopened = _it.OpenShopById("bbq");
                        ShopChoiceResult r2 = reopened ? _it.ChooseShop(99) : new ShopChoiceResult { Reason = "reopen-fail" };
                        _leaveReason = r2.Reason;
                        _shopLeaveOk = reopened && r2.Ok && !r2.Bought && r2.Reason == "leave" && !_it.ShopOpen && _it.Wallet == walletBefore && _it.VisitedCount == visBefore;
                        _shopVisitedBlockOk = !_it.OpenShopById("sugar");
                        _shopLog.Append("[bbq noMoney=" + r1.Reason + " leave=" + r2.Reason + " visitedBlock=" + _shopVisitedBlockOk + "] ");
                    }
                    _shopSub = 1; _stepFrame = 0;
                    _subStartFrame = Time.frameCount;
                    _subWall = Time.realtimeSinceStartup;
                    return;
                }
                else
                {
                    _stepFrame++;
                    if (Time.frameCount - _subStartFrame < 2 || Time.realtimeSinceStartup - _subWall < 0.06f) return;
                    _shopIdx++; _shopSub = 0; _stepFrame = 0;
                    return;
                }

            case "photo_start":
                if (_stepFrame == 0)
                {
                    _city.TeleportToS(3000f);
                    _rider.FreezeMotion();
                    _chase.SetCameraMode(ChaseCamera.ModeChase, 0f);
                    _chase.SnapToTarget();
                }
                _stepFrame++;
                if (Time.frameCount - _stageStartFrame < 4 || Time.realtimeSinceStartup - _stageWallStart < 0.12f) return;
                _chase.SnapToTarget();
                _photoCount = _it.PhotoCount;
                _chronicleAfterPhoto = _it.ChronicleCount;
                bool enter = _it.SetPhotoMode(true);
                _photoEnterOk = enter && _it.PhotoMode && M0Input.InputLocked && _chase != null && !_chase.enabled;
                _photoDist0 = _it.PhotoDist; _photoAz0 = _it.PhotoAz; _photoEl0 = _it.PhotoEl;
                EnterStage("photo_orbit");
                return;

            case "photo_orbit":
                _stepFrame++;
                if (Time.frameCount - _stageStartFrame < 4 || Time.realtimeSinceStartup - _stageWallStart < 0.12f) return;
                float distToRider = Vector3.Distance(_cam.transform.position, _rider.transform.position + Vector3.up * 1.12f);
                _it.OrbitPhoto(34f, 12f);
                _it.ZoomPhoto(-0.8f);
                _waitFrames(3);
                EnterStage("photo_orbit2");
                return;

            case "photo_orbit2":
                _stepFrame++;
                if (Time.frameCount - _stageStartFrame < 4 || Time.realtimeSinceStartup - _stageWallStart < 0.12f) return;
                _photoDist1 = _it.PhotoDist; _photoAz1 = _it.PhotoAz; _photoEl1 = _it.PhotoEl;
                _photoMoveOk = _it.PhotoMode && Mathf.Abs(_photoDist1 - (_photoDist0 - 0.8f)) < 0.02f
                    && Mathf.Abs(_photoAz1 - _photoAz0) > 0.05f && Mathf.Abs(_photoEl1 - _photoEl0) > 0.01f;
                SaveShot("p9-rt-06-拍照模式.png");
                int chrPhotoBefore = _it.ChronicleCount;
                string p = _it.CapturePhoto();
                _photoPath = p ?? "";
                _photoCount = _it.PhotoCount;
                _chronicleAfterPhoto = _it.ChronicleCount;
                _photoCaptureOk = !string.IsNullOrEmpty(p) && p.EndsWith("szdq-city-photo-01.png", StringComparison.Ordinal)
                    && _it.PhotoCount == 1 && _it.IsCapturingPhoto && _it.ChronicleCount == chrPhotoBefore + 1;
                _stageWallStart = Time.realtimeSinceStartup;
                EnterStage("photo_wait");
                return;

            case "photo_wait":
                _stepFrame++;
                if (Time.realtimeSinceStartup - _stageWallStart < 0.55f) return;
                _photoErr = _it.LastPhotoError ?? "";
                try
                {
                    if (File.Exists(_photoPath)) { _photoBytes = new FileInfo(_photoPath).Length; _photoFileOk = _photoBytes > 1000; }
                }
                catch { _photoFileOk = false; }
                bool exit = _it.SetPhotoMode(false);
                _photoExitOk = exit && !_it.PhotoMode && !M0Input.InputLocked && _chase.enabled && _chase.ViewMode == ChaseCamera.ModeChase
                    && (_rider.visualRoot == null || _rider.visualRoot.gameObject.activeSelf);
                _chase.SnapToTarget();
                EnterStage("journal_start");
                return;

            case "journal_start":
                _stepFrame++;
                if (Time.frameCount - _stageStartFrame < 3 || Time.realtimeSinceStartup - _stageWallStart < 0.08f) return;
                _it.SetJournal(true);
                _journalOpenOk = _it.JournalOpen && M0Input.InputLocked;
                EnterStage("journal_check");
                return;

            case "journal_check":
                _stepFrame++;
                if (Time.frameCount - _stageStartFrame < 2 || Time.realtimeSinceStartup - _stageWallStart < 0.05f) return;
                string code = _it.ExportSaveCode() ?? "";
                _codeLen = code.Length;
                _codePrefix = code.Length >= 6 ? code.Substring(0, 6) : code;
                _codeChronicle = _it.ChronicleCount;
                _payloadJson = _it.LastPayloadJson ?? "";
                bool fmt = code.StartsWith("SZDQ1-", StringComparison.Ordinal) && code.Length <= 4096;
                int dot = code.LastIndexOf('.');
                bool checksumOk = dot > 6 && dot < code.Length - 1 && CityInteractionDirector.Checksum(code.Substring(6, dot - 6)) == code.Substring(dot + 1);
                _codeFormatOk = fmt && checksumOk;
                P9SavePayload pl = null;
                try { pl = JsonUtility.FromJson<P9SavePayload>(_payloadJson); } catch { }
                _codePayloadOk = pl != null && pl.v == 1 && pl.c != null && pl.c.Length == _codeChronicle && _codeChronicle == 7;
                // 自导入：不应重复添加条目
                string err1;
                bool self = _it.ImportSaveCode(code, out err1);
                _codeSelfImportOk = self && _it.ChronicleCount == _codeChronicle;
                _codeErr = err1 ?? "";
                // 剪贴板复制
                GUIUtility.systemCopyBuffer = "";
                _it.CopySaveCodeToClipboard();
                _codeClipboardOk = GUIUtility.systemCopyBuffer == code && _it.LastToast.Contains("存档码已复制");

                // 非法码：前缀错 / 校验错 / 过长 / 空
                string errA, errB, errC, errD;
                bool badA = _it.ImportSaveCode(code.Replace("SZDQ1-", "XZDQ1-"), out errA);
                char last = code[code.Length - 1];
                string tampered = code.Substring(0, code.Length - 1) + (last == '0' ? '1' : '0');
                bool badB = _it.ImportSaveCode(tampered, out errB);
                bool badC = _it.ImportSaveCode(new string('A', 4100), out errC);
                bool badD = _it.ImportSaveCode("", out errD);
                _importErr1 = errA; _importErr2 = errB;
                _codeBadRejectOk = !badA && !badB && !badC && !badD && !string.IsNullOrEmpty(errA) && !string.IsNullOrEmpty(errB)
                    && !string.IsNullOrEmpty(errC) && !string.IsNullOrEmpty(errD) && _it.ChronicleCount == _codeChronicle;
                // 外来码合并（见闻 +1、最佳结局、用时、次数）
                P9SavePayload foreign = new P9SavePayload
                {
                    v = 1,
                    c = new[] { "在「测试小店」买了测试月饼（¥1）" },
                    e = "体面的一天",
                    t = "19:05",
                    ts = 1148,
                    r = 3,
                };
                string fjson = JsonUtility.ToJson(foreign);
                string fbody = CityInteractionDirector.Base64UrlEncode(Encoding.UTF8.GetBytes(fjson));
                string fcode = "SZDQ1-" + fbody + "." + CityInteractionDirector.Checksum(fbody);
                string err2;
                bool fm = _it.ImportSaveCode(fcode, out err2);
                _codeForeignCount = _it.ChronicleCount;
                bool dup = _it.ImportSaveCode(fcode, out err2);
                _codeDupOk = dup && _it.ChronicleCount == _codeForeignCount;
                _it.ExportSaveCode();
                P9SavePayload merged = null;
                try { merged = JsonUtility.FromJson<P9SavePayload>(_it.LastPayloadJson); } catch { }
                _codeRuns = merged != null ? merged.r : -1;
                _codeTs = merged != null ? merged.ts : -1;
                _codeEnding = merged != null ? (merged.e ?? "") : "";
                _codeTime = merged != null ? (merged.t ?? "") : "";
                _codeForeignMergeOk = fm && _codeForeignCount == _codeChronicle + 1 && _codeRuns == 3 && _codeTs == 1148
                    && _codeEnding == "体面的一天" && _codeTime == "19:05" && _codeDupOk;
                bool uiBad = _it.ImportSaveCodeFromUi("SZDQ1-bad");
                _codeUiBadOk = !uiBad && !string.IsNullOrEmpty(_it.LastImportMessage);
                try
                {
                    _codeDiskOk = !string.IsNullOrEmpty(_it.SavePath) && File.Exists(_it.SavePath)
                        && File.ReadAllText(_it.SavePath, Encoding.UTF8).Contains("测试月饼");
                }
                catch { _codeDiskOk = false; }
                _it.SetJournal(false);
                _journalCloseOk = !_it.JournalOpen && !M0Input.InputLocked;
                EnterStage("finish_go");
                return;

            case "finish_go":
                if (_stepFrame == 0)
                {
                    _city.TeleportToS(_city.Data.Total - 4f);
                    _rider.FreezeMotion();
                    _chase.SetCameraMode(ChaseCamera.ModeChase, 0f);
                    _chase.SnapToTarget();
                    _subStartFrame = Time.frameCount;
                    _subWall = Time.realtimeSinceStartup;
                }
                _stepFrame++;
                if (Time.frameCount - _subStartFrame < 5 || Time.realtimeSinceStartup - _subWall < 0.15f) return;
                CaptureFinishFacts();
                _chase.SnapToTarget();
                SaveShot("p9-rt-07-收工-到达.png");
                EnterStage("finish_extra");
                return;

            case "finish_extra":
                _stepFrame++;
                if (Time.frameCount - _stageStartFrame < 3 || Time.realtimeSinceStartup - _stageWallStart < 0.1f) return;
                CaptureFinishExtraFacts();
                WriteJsonAndFinish();
                return;
        }
    }

    private static void _waitFrames(int n) { _stepFrame = n; }

    private static bool Setup()
    {
        _cam = Camera.main;
        if (_cam == null) { _fail = "no-camera"; return false; }
        _city = CityModeDirector.Instance;
        if (_city == null) { _fail = "no-city-director"; return false; }
        if (!_city.Active) { _fail = "city-not-active"; return false; }
        _rider = UnityEngine.Object.FindObjectOfType<RiderController>();
        if (_rider == null) { _fail = "no-rider"; return false; }
        _it = CityInteractionDirector.Instance;
        if (_it == null || !_it.Initialized) { _fail = "no-interaction-director"; return false; }
        _chase = UnityEngine.Object.FindObjectOfType<ChaseCamera>();
        if (_chase == null) { _fail = "no-chase-camera"; return false; }
        _hud = UnityEngine.Object.FindObjectOfType<CityHud>();
        if (_hud == null) { _fail = "no-city-hud"; return false; }

        _rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        _rt.name = "WinP9RT";
        _rt.antiAliasing = 1;
        _cam.targetTexture = _rt;
        _cam.clearFlags = CameraClearFlags.Skybox;
        _cam.farClipPlane = 900f;

        CinematicLook.Ensure();
        ClimateDirector.Ensure(ClimateSeason.Summer, ClimateTimeSlot.Golden, ClimateWeather.Clear);
        _dir = GraphicsQualityDirector.Ensure(GraphicsQualityDirector.QualityTier.Cinema);
        _dir.RestorePinnedAfterTest(GraphicsQualityDirector.QualityTier.Cinema);
        _city.ApplyAtmosphere();
        _it.ResetForTest(Path.Combine(Path.GetTempPath(), "szdq_p9_probe_best.json"));
        Debug.Log(Marker + " setup ok gpu=" + SystemInfo.graphicsDeviceName + " shops=" + _it.Shops.Length + " save=" + _it.SavePath);
        return true;
    }

    private static void CaptureSetupFacts()
    {
        // A 字体 + HUD
        Font display = RuntimeFont.GetDisplay();
        Font digits = RuntimeFont.GetDigits();
        _displayFont = display != null ? display.name : "null";
        _digitsFont = digits != null ? digits.name : "null";
        _fontsOk = display != null && digits != null
            && (_displayFont.IndexOf("Smiley", StringComparison.OrdinalIgnoreCase) >= 0 || _displayFont.IndexOf("得意", StringComparison.OrdinalIgnoreCase) >= 0)
            && _digitsFont.IndexOf("Barlow", StringComparison.OrdinalIgnoreCase) >= 0;
        string d1, d2, d3, d0;
        bool l1 = CityHud.ValidateLayout(1280, 720, out d1);
        bool l2 = CityHud.ValidateLayout(1024, 700, out d2);
        bool l3 = CityHud.ValidateLayout(1600, 900, out d3);
        bool self = _hud.SelfCheck(out d0);
        _layoutOk = l1 && l2 && l3;
        _hudOk = self && _fontsOk;
        _hudDetail = d0 + " | 1024x700: " + d2;

        // B 仪表
        CityDashboard dash = _it.Dashboard;
        _dashOk = dash != null && dash.RendererVisible && dash.PlaneTransform != null && dash.HousingTransform != null
            && dash.Texture != null && dash.Texture.width == CityDashboard.TexWidth && dash.Texture.height == CityDashboard.TexHeight
            && dash.Updates > 0 && !string.IsNullOrEmpty(dash.LastText) && dash.LastText.Contains("km/h") && dash.LastText.Contains("%");
        if (dash != null)
        {
            Vector3 lp = _rider.transform.InverseTransformPoint(dash.WorldCenter);
            _dashFwd = lp.z; _dashUp = lp.y;
            _dashUpdates = dash.Updates; _dashLastText = dash.LastText ?? "";
            _dashTexW = dash.Texture != null ? dash.Texture.width : 0;
            _dashTexH = dash.Texture != null ? dash.Texture.height : 0;
            Vector3 vp = _cam.WorldToViewportPoint(dash.WorldCenter);
            _dashVpX = vp.x; _dashVpY = vp.y; _dashVpZ = vp.z;
            _dashOk = _dashOk && _dashFwd > 0.35f && _dashFwd < 0.75f && _dashUp > 1.0f && _dashUp < 1.4f;
        }
        _dashDetail = "fwd=" + F(_dashFwd) + " up=" + F(_dashUp) + " tex=" + _dashTexW + "x" + _dashTexH
            + " updates=" + _dashUpdates + " last=" + _dashLastText;

        // B 街景生命
        CityStreetLife life = _it.StreetLife;
        if (life != null)
        {
            _pedCount = life.PedestrianCount; _skeletalCount = life.SkeletalCount; _walkCount = life.WalkAnimCount;
            _propCount = life.PropCount; _streetStatus = life.LastStatus ?? "";
        }
        _streetOk = life != null && _pedCount >= 8 && _skeletalCount >= 8 && _walkCount >= 8 && _propCount >= 10;
        _streetDetail = "peds=" + _pedCount + " skeletal=" + _skeletalCount + " walk=" + _walkCount + " props=" + _propCount + " status=" + _streetStatus;

        // D 店铺数据
        _stallCount = _it.StallCount;
        _stallOk = _stallCount == 7;
        _shopsDataOk = _it.Shops != null && _it.Shops.Length == 7 && _stallCount == 7;
        List<string> names = new List<string>();
        List<string> sides = new List<string>();
        List<string> expectNames = new List<string> { "老街糖水铺", "手打柠檬茶", "潮汕牛肉丸", "隆江猪脚饭", "肠粉王", "24H 便利店", "不夜城烧烤" };
        _shopGoodsTotal = 0;
        if (_it.Shops != null)
        {
            for (int i = 0; i < _it.Shops.Length; i++)
            {
                ShopDef s = _it.Shops[i];
                names.Add(s.name);
                sides.Add(s.side);
                _shopGoodsTotal += s.goods != null ? s.goods.Length : 0;
                if (s.name != expectNames[i] || s.goods == null || s.goods.Length == 0) _shopsDataOk = false;
            }
            _shopsDataOk = _shopsDataOk && _shopGoodsTotal == 16;
            ShopDef sugar = _it.Shops[0];
            _shopsDataOk = _shopsDataOk && sugar.id == "sugar" && sugar.side == "L" && sugar.goods[0].item == "芝麻糊"
                && sugar.goods[0].cost == 5 && sugar.goods[0].status == 6 && sugar.goods[0].clock == 4;
            ShopDef bbq = _it.Shops[6];
            _shopsDataOk = _shopsDataOk && bbq.id == "bbq" && bbq.side == "L" && bbq.goods[2].item == "冰可乐"
                && bbq.goods[2].cost == 4 && bbq.goods[2].status == 4 && bbq.goods[2].clock == 2;
        }
        _shopNamesJoined = string.Join("/", names.ToArray());
        _shopSidesJoined = string.Join("", sides.ToArray());
        Debug.Log(Marker + " setup facts: hud=" + _hudOk + " fonts=" + _displayFont + "+" + _digitsFont + " dash=" + _dashOk
            + " street=" + _streetOk + " shops=" + _shopsDataOk + " stalls=" + _stallCount + " detail=" + _hudDetail);
    }

    private static void CaptureFinishFacts()
    {
        _finishReached = _it.RideComplete;
        _finishEnding = _it.FinishEndingTitle ?? "";
        _finishSummary = _it.FinishSummary ?? "";
        _finishClockSec = _it.ClockSec;
        _finishClock = CityInteractionDirector.FormatClock(_it.ClockSec);
        _finishChronicle = _it.ChronicleCount;
        // 2026-12-22：结算改为真实 Rules/endings.json 七结局判定；P9 买 6 家店耽误分钟+进度钟点常超 19:30，
        // 此处严格核对 MarkFinished 输出与规则引擎预期完全一致（不再硬编码三结局时期的「体面」），并禁止幽灵标题。
        string expSub;
        RiderController pr = UnityEngine.Object.FindObjectOfType<RiderController>();
        var expDef = CityMainlineDirector.EvaluateEndingFor(_it, pr, out expSub);
        string expTitle = expDef != null ? expDef.Title : "";
        _finishEndingOk = _finishReached && expDef != null && _finishEnding == expTitle && _finishEnding != "普通的一天"
            && _finishSummary.Contains("心态") && _finishSummary.Contains("花费") && _finishSummary.Contains("照片");
        _it.ExportSaveCode();
        P9SavePayload p = null;
        try { p = JsonUtility.FromJson<P9SavePayload>(_it.LastPayloadJson); } catch { }
        _finishRuns = p != null ? p.r : -1;
        _finishTimeSec = p != null ? p.ts : -1;
        _finishRunsOk = _finishRuns == 4; // 导入 r=3 + 本次收工 1
        _finishTimeOk = _finishTimeSec == 1148; // 最佳用时取小：115 秒… 导入 1148 小于本次 19:47 的 71220 秒
        _finishChronicleOk = _finishChronicle == 9; // 6 次购买 + 首张照片 + 外来码 1 条 + 收工 1 条
        Debug.Log(Marker + " finish facts: reached=" + _finishReached + " ending=" + _finishEnding + " clock=" + _finishClock
            + " summary=" + _finishSummary + " runs=" + _finishRuns + " ts=" + _finishTimeSec + " chron=" + _finishChronicle);
    }

    private static void CaptureFinishExtraFacts()
    {
        int runsBefore = _finishRuns;
        _finishBlockShopOk = !_it.OpenShopById("bbq");
        _finishBlockPhotoOk = !_it.SetPhotoMode(true);
        _it.SetJournal(true);
        bool jOpen = _it.JournalOpen;
        _it.SetJournal(false);
        _finishJournalOk = jOpen && !_it.JournalOpen && !M0Input.InputLocked;
        _it.MarkFinished();
        _it.ExportSaveCode();
        P9SavePayload p = null;
        try { p = JsonUtility.FromJson<P9SavePayload>(_it.LastPayloadJson); } catch { }
        _afterFinishRuns = p != null ? p.r : -1;
        _finishIdempotentOk = _afterFinishRuns == runsBefore && _it.RideComplete && _it.ChronicleCount == _finishChronicle;
    }

    private static string F(float v) { return v.ToString("0.####", CultureInfo.InvariantCulture); }

    private static void SaveShot(string fileName)
    {
        _shotTotal++;
        try
        {
            RenderTexture.active = _rt;
            Texture2D tex = new Texture2D(_rt.width, _rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, _rt.width, _rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            byte[] png = tex.EncodeToPNG();
            UnityEngine.Object.Destroy(tex);
            string path = Path.Combine(RtDir, fileName);
            File.WriteAllBytes(path, png);
            bool ok = File.Exists(path) && png.Length > 15000;
            if (ok) _shotOk++;
            Debug.Log(Marker + " rt shot " + fileName + " bytes=" + png.Length + " ok=" + ok);
        }
        catch (Exception e)
        {
            Debug.LogWarning(Marker + " rt shot failed " + fileName + ": " + e.Message);
        }
    }

    private static void WriteJsonAndFinish()
    {
        bool setupOk = _hudOk && _fontsOk && _layoutOk && _dashOk && _streetOk && _shopsDataOk && _stallOk;
        bool cameraOk = _viewCycleOk && _firstPersonOk && _cinematicOk && _cineReturnOk;
        bool shopsOk = _promptOk && _shopOpenCancelOk && _shopBuyOk && _shopNoMoneyOk && _shopLeaveOk && _shopVisitedBlockOk && _shopIgnoreVisitedOk
            && _finalWallet == 2 && _finalMood == 100 && _finalPurchased == 6 && _finalMinutes == 32 && _finalVisited == 6 && _finalChronicle == 6;
        bool photoOk = _photoEnterOk && _photoMoveOk && _photoCaptureOk && _photoExitOk;
        bool journalOk = _journalOpenOk && _journalCloseOk && _codeFormatOk && _codePayloadOk && _codeSelfImportOk && _codeClipboardOk
            && _codeBadRejectOk && _codeForeignMergeOk && _codeDupOk && _codeUiBadOk && _codeDiskOk;
        bool finishOk = _finishReached && _finishEndingOk && _finishRunsOk && _finishTimeOk && _finishChronicleOk
            && _finishBlockShopOk && _finishBlockPhotoOk && _finishJournalOk && _finishIdempotentOk;
        bool shotsOk = Directory.Exists(RtDir) && _shotOk == 7 && _shotTotal == 7;
        bool pass = setupOk && cameraOk && shopsOk && photoOk && journalOk && finishOk && shotsOk;

        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("WinP9Probe"));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("graphicsDevice", JsonValue.String(SystemInfo.graphicsDeviceName));
        root.Set("graphicsApi", JsonValue.String(SystemInfo.graphicsDeviceType.ToString()));
        root.Set("resolution", JsonValue.String(Width + "x" + Height));
        root.Set("probeRealtimeSeconds", JsonValue.Number(Math.Round((double)Time.realtimeSinceStartup, 1)));

        JsonValue hudJ = JsonValue.NewObject();
        hudJ.Set("displayFont", JsonValue.String(_displayFont));
        hudJ.Set("digitsFont", JsonValue.String(_digitsFont));
        hudJ.Set("fontsOk", JsonValue.Bool(_fontsOk));
        hudJ.Set("layoutsOk", JsonValue.Bool(_layoutOk));
        hudJ.Set("selfCheckOk", JsonValue.Bool(_hudOk));
        hudJ.Set("detail", JsonValue.String(_hudDetail));
        hudJ.Set("ok", JsonValue.Bool(_hudOk));
        root.Set("hud", hudJ);

        JsonValue dashJ = JsonValue.NewObject();
        dashJ.Set("detail", JsonValue.String(_dashDetail));
        dashJ.Set("forwardLocal", JsonValue.Number(Math.Round((double)_dashFwd, 3)));
        dashJ.Set("upLocal", JsonValue.Number(Math.Round((double)_dashUp, 3)));
        dashJ.Set("viewportChaseX", JsonValue.Number(Math.Round((double)_dashVpX, 3)));
        dashJ.Set("viewportChaseY", JsonValue.Number(Math.Round((double)_dashVpY, 3)));
        dashJ.Set("viewportChaseZ", JsonValue.Number(Math.Round((double)_dashVpZ, 3)));
        dashJ.Set("viewportFirstX", JsonValue.Number(Math.Round((double)_firstDashVpX, 3)));
        dashJ.Set("viewportFirstY", JsonValue.Number(Math.Round((double)_firstDashVpY, 3)));
        dashJ.Set("viewportFirstZ", JsonValue.Number(Math.Round((double)_firstDashVpZ, 3)));
        dashJ.Set("ok", JsonValue.Bool(_dashOk));
        root.Set("dashboard", dashJ);

        JsonValue streetJ = JsonValue.NewObject();
        streetJ.Set("pedestrians", JsonValue.Number(_pedCount));
        streetJ.Set("skeletal", JsonValue.Number(_skeletalCount));
        streetJ.Set("walkAnims", JsonValue.Number(_walkCount));
        streetJ.Set("props", JsonValue.Number(_propCount));
        streetJ.Set("status", JsonValue.String(_streetStatus));
        streetJ.Set("ok", JsonValue.Bool(_streetOk));
        root.Set("streetLife", streetJ);

        JsonValue camJ = JsonValue.NewObject();
        camJ.Set("viewCycleTrace", JsonValue.String(_viewTrace));
        camJ.Set("cinematicTrace", JsonValue.String(_cineTrace));
        camJ.Set("viewCycleOk", JsonValue.Bool(_viewCycleOk));
        camJ.Set("firstPersonOk", JsonValue.Bool(_firstPersonOk));
        camJ.Set("cinematicOk", JsonValue.Bool(_cinematicOk));
        camJ.Set("cinematicAutoReturnOk", JsonValue.Bool(_cineReturnOk));
        camJ.Set("ok", JsonValue.Bool(cameraOk));
        root.Set("camera", camJ);

        JsonValue shopsJ = JsonValue.NewObject();
        shopsJ.Set("names", JsonValue.String(_shopNamesJoined));
        shopsJ.Set("sides", JsonValue.String(_shopSidesJoined));
        shopsJ.Set("stalls", JsonValue.Number(_stallCount));
        shopsJ.Set("goodsTotal", JsonValue.Number(_shopGoodsTotal));
        shopsJ.Set("shopDataOk", JsonValue.Bool(_shopsDataOk));
        shopsJ.Set("promptOk", JsonValue.Bool(_promptOk));
        shopsJ.Set("openCancelOk", JsonValue.Bool(_shopOpenCancelOk));
        shopsJ.Set("buyOk", JsonValue.Bool(_shopBuyOk));
        shopsJ.Set("noMoneyOk", JsonValue.Bool(_shopNoMoneyOk));
        shopsJ.Set("noMoneyReason", JsonValue.String(_noMoneyReason));
        shopsJ.Set("leaveOk", JsonValue.Bool(_shopLeaveOk));
        shopsJ.Set("leaveReason", JsonValue.String(_leaveReason));
        shopsJ.Set("visitedBlockOk", JsonValue.Bool(_shopVisitedBlockOk));
        shopsJ.Set("ignoreVisitedOk", JsonValue.Bool(_shopIgnoreVisitedOk));
        shopsJ.Set("wallet", JsonValue.Number(_finalWallet));
        shopsJ.Set("mood", JsonValue.Number(_finalMood));
        shopsJ.Set("purchased", JsonValue.Number(_finalPurchased));
        shopsJ.Set("purchasedMinutes", JsonValue.Number(_finalMinutes));
        shopsJ.Set("visited", JsonValue.Number(_finalVisited));
        shopsJ.Set("chronicle", JsonValue.Number(_finalChronicle));
        shopsJ.Set("log", JsonValue.String(_shopLog.ToString()));
        shopsJ.Set("ok", JsonValue.Bool(shopsOk));
        root.Set("shops", shopsJ);

        JsonValue photoJ = JsonValue.NewObject();
        photoJ.Set("enterOk", JsonValue.Bool(_photoEnterOk));
        photoJ.Set("orbitZoomOk", JsonValue.Bool(_photoMoveOk));
        photoJ.Set("captureOk", JsonValue.Bool(_photoCaptureOk));
        photoJ.Set("exitOk", JsonValue.Bool(_photoExitOk));
        photoJ.Set("photoCount", JsonValue.Number(_photoCount));
        photoJ.Set("path", JsonValue.String(_photoPath));
        photoJ.Set("fileExistsInEditor", JsonValue.Bool(_photoFileOk));
        photoJ.Set("fileBytes", JsonValue.Number(_photoBytes));
        photoJ.Set("lastError", JsonValue.String(_photoErr));
        photoJ.Set("distBefore", JsonValue.Number(Math.Round((double)_photoDist0, 3)));
        photoJ.Set("distAfter", JsonValue.Number(Math.Round((double)_photoDist1, 3)));
        photoJ.Set("azBefore", JsonValue.Number(Math.Round((double)_photoAz0, 3)));
        photoJ.Set("azAfter", JsonValue.Number(Math.Round((double)_photoAz1, 3)));
        photoJ.Set("elBefore", JsonValue.Number(Math.Round((double)_photoEl0, 3)));
        photoJ.Set("elAfter", JsonValue.Number(Math.Round((double)_photoEl1, 3)));
        photoJ.Set("note", JsonValue.String("编辑器 batchmode 下 ScreenCapture 可能不落盘；快门/计数/见闻在探针验证，实际 PNG 落盘由包内实跑取证"));
        photoJ.Set("ok", JsonValue.Bool(photoOk));
        root.Set("photo", photoJ);

        JsonValue jJ = JsonValue.NewObject();
        jJ.Set("openOk", JsonValue.Bool(_journalOpenOk));
        jJ.Set("closeOk", JsonValue.Bool(_journalCloseOk));
        jJ.Set("codeLength", JsonValue.Number(_codeLen));
        jJ.Set("codePrefix", JsonValue.String(_codePrefix));
        jJ.Set("codeFormatOk", JsonValue.Bool(_codeFormatOk));
        jJ.Set("payloadJson", JsonValue.String(_payloadJson));
        jJ.Set("payloadOk", JsonValue.Bool(_codePayloadOk));
        jJ.Set("selfImportOk", JsonValue.Bool(_codeSelfImportOk));
        jJ.Set("clipboardOk", JsonValue.Bool(_codeClipboardOk));
        jJ.Set("badRejectOk", JsonValue.Bool(_codeBadRejectOk));
        jJ.Set("err1", JsonValue.String(_importErr1));
        jJ.Set("err2", JsonValue.String(_importErr2));
        jJ.Set("foreignMergeOk", JsonValue.Bool(_codeForeignMergeOk));
        jJ.Set("dupOk", JsonValue.Bool(_codeDupOk));
        jJ.Set("uiBadOk", JsonValue.Bool(_codeUiBadOk));
        jJ.Set("diskOk", JsonValue.Bool(_codeDiskOk));
        jJ.Set("mergedRuns", JsonValue.Number(_codeRuns));
        jJ.Set("mergedTimeSec", JsonValue.Number(_codeTs));
        jJ.Set("mergedEnding", JsonValue.String(_codeEnding));
        jJ.Set("mergedTime", JsonValue.String(_codeTime));
        jJ.Set("chronicleAfterForeign", JsonValue.Number(_codeForeignCount));
        jJ.Set("ok", JsonValue.Bool(journalOk));
        root.Set("journalSave", jJ);

        JsonValue finJ = JsonValue.NewObject();
        finJ.Set("reached", JsonValue.Bool(_finishReached));
        finJ.Set("ending", JsonValue.String(_finishEnding));
        finJ.Set("summary", JsonValue.String(_finishSummary));
        finJ.Set("clock", JsonValue.String(_finishClock));
        finJ.Set("clockSec", JsonValue.Number(Math.Round((double)_finishClockSec, 1)));
        finJ.Set("runs", JsonValue.Number(_finishRuns));
        finJ.Set("bestTimeSec", JsonValue.Number(_finishTimeSec));
        finJ.Set("chronicle", JsonValue.Number(_finishChronicle));
        finJ.Set("endingOk", JsonValue.Bool(_finishEndingOk));
        finJ.Set("runsOk", JsonValue.Bool(_finishRunsOk));
        finJ.Set("bestTimeOk", JsonValue.Bool(_finishTimeOk));
        finJ.Set("chronicleOk", JsonValue.Bool(_finishChronicleOk));
        finJ.Set("blockShopOk", JsonValue.Bool(_finishBlockShopOk));
        finJ.Set("blockPhotoOk", JsonValue.Bool(_finishBlockPhotoOk));
        finJ.Set("journalAfterFinishOk", JsonValue.Bool(_finishJournalOk));
        finJ.Set("idempotentOk", JsonValue.Bool(_finishIdempotentOk));
        finJ.Set("runsAfterRepeat", JsonValue.Number(_afterFinishRuns));
        finJ.Set("ok", JsonValue.Bool(finishOk));
        root.Set("finish", finJ);

        JsonValue shotsJ = JsonValue.NewObject();
        shotsJ.Set("rtShotsWritten", JsonValue.Number(_shotOk));
        shotsJ.Set("rtShotsExpected", JsonValue.Number(_shotTotal));
        shotsJ.Set("dir", JsonValue.String(RtDir));
        shotsJ.Set("files", JsonValue.String("p9-rt-01-追尾.png,p9-rt-02-第一人称-3D仪表.png,p9-rt-03-电影镜头-侧移.png,p9-rt-04-电影镜头-迎面.png,p9-rt-05-店铺外摆.png,p9-rt-06-拍照模式.png,p9-rt-07-收工-到达.png"));
        shotsJ.Set("note", JsonValue.String("探针 RT 图不含 IMGUI HUD；8 张正式 HUD 图由包内 SZDQ_CITY_P9_TOUR=1 实跑输出"));
        shotsJ.Set("ok", JsonValue.Bool(shotsOk));
        root.Set("rtShots", shotsJ);

        JsonValue checks = JsonValue.NewObject();
        checks.Set("hudAndFonts", JsonValue.Bool(_hudOk && _layoutOk));
        checks.Set("dashboard3D", JsonValue.Bool(_dashOk));
        checks.Set("streetLife", JsonValue.Bool(_streetOk));
        checks.Set("shopDataAndStalls", JsonValue.Bool(_shopsDataOk && _stallOk));
        checks.Set("cameraViewsAndCinematics", JsonValue.Bool(cameraOk));
        checks.Set("shopInteractionFlow", JsonValue.Bool(shopsOk));
        checks.Set("photoMode", JsonValue.Bool(photoOk));
        checks.Set("journalAndSaveCode", JsonValue.Bool(journalOk));
        checks.Set("finishSettlement", JsonValue.Bool(finishOk));
        checks.Set("rtScreenshots", JsonValue.Bool(shotsOk));
        root.Set("checks", checks);
        root.Set("pass", JsonValue.Bool(pass));

        string jsonPath = Path.Combine(OutDir, "win-p9-probe.json");
        File.WriteAllText(jsonPath, root.ToJson(), new UTF8Encoding(false));
        Debug.Log(Marker + " json written: " + jsonPath + "; pass=" + pass
            + " setup=" + setupOk + " camera=" + cameraOk + " shops=" + shopsOk + " photo=" + photoOk + " journal=" + journalOk + " finish=" + finishOk + " shots=" + shotsOk);
        SessionState.SetBool(KeyOk, pass);
        SessionState.SetString(KeyStopTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
        SessionState.SetString(KeyStage, "stopping-play");
        EditorApplication.isPlaying = false;
    }

    private static void EnterStage(string stage)
    {
        _stage = stage;
        _stepFrame = 0;
        _stageWallStart = Time.realtimeSinceStartup;
        _stageStartFrame = Time.frameCount;
    }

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