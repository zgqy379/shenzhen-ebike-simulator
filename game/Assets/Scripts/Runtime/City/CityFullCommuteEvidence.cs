using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.RulesCore;
using UnityEngine;

/// <summary>
/// City 7.77km 引擎内真实 3D 整局通勤证据采集器（生产主菜单「开始骑行」入口进入，生产自动巡航 + 正常选事件 + 真实店铺换电 + 自然收工结算）。
/// 仅当命令行显式传入 -city-commute-evidence=&lt;dir&gt; 时自举，正常玩家包与运行零影响。
/// 严禁调用 TeleportToS / MarkFinished / StepSimulationForTest / TriggerEvent / SetBatteryPercent / SetRunStatsForTest 等测试作弊接口。
/// 倍速仅通过 Time.timeScale 缩放墙钟（fixedDeltaTime 不变，所有物理步照常积分；每步 dt 不超过 Unity maximumDeltaTime）。
/// </summary>
public sealed class CityFullCommuteEvidence : MonoBehaviour
{
    [Serializable]
    public sealed class CheckItem
    {
        public string name;
        public bool ok;
        public string detail;
    }

    [Serializable]
    public sealed class SwapAttempt
    {
        public string shopId = "";
        public string shopName = "";
        public float shopS;
        public float routeS;
        public float batteryBefore;
        public float batteryAfter;
        public int walletAfter;
        public bool shopOpened;
        public bool swapSucceeded;
    }

    [Serializable]
    public sealed class ProgressPoint
    {
        public float wallSec;
        public float gameSec;
        public float routeS;
        public float remainingM;
        public float speedKmh;
        public float odometerM;
        public float battery;
        public int wallet;
        public int mood;
        public int crashes;
        public int fines;
        public float clockSec;
        public string zoneId = "";
        public int eventsPresented;
        public int eventsResolved;
        public int batterySwaps;
        public bool modalOpen;
    }

    [Serializable]
    public sealed class CommuteReport
    {
        public string schema = "szdq-city-full-commute-v1";
        public bool pass;
        public string failReason = "";
        public float timeScaleUsed;
        public float startRouteS;
        public float endRouteS;
        public float dataTotalM;
        public float physicalOdometerDeltaM;
        public float accumulatedFrameTravelM;
        public float maxSingleFrameJumpM;
        public float maxFrameDeltaTimeObserved;
        public float maxSpeedKmh;
        public float pushZoneMaxSpeedAfterSettleKmh;
        public float rideGameSeconds;
        public float rideGameMinutes;
        public float wallSeconds;
        public float hudClockStartMin;
        public float hudClockEndMin;
        public float hudClockElapsedMin;
        public bool withinDesign20To35GameMin;
        public int startWallet;
        public int endWallet;
        public int expectedWallet;
        public int resolvedLogCount;
        public long resolvedWalletDeltaSum;
        public int batterySwaps;
        public float batteryStart;
        public float batteryEnd;
        public int eventsPresented;
        public int eventsResolved;
        public int choicesAnsweredByDriver;
        public int timeouts;
        public bool suppressEncounterTriggersInitial;
        public bool autoEventsEnabledInitial;
        public string finishEndingId = "";
        public string finishEndingTitle = "";
        public string finishEndingSub = "";
        public string clockFormatted = "";
        public string zoneSequenceCsv = "";
        public List<string> zonesVisited = new List<string>();
        public List<CheckItem> checks = new List<CheckItem>();
        public List<SwapAttempt> swapAttempts = new List<SwapAttempt>();
        public List<string> choiceLog = new List<string>();
        public List<string> screenshots = new List<string>();
        public int exceptionCount;
        public int errorCount;
        public int assertCount;
        public List<string> errorSamples = new List<string>();
        public string graphicsDevice = "";
        public string generatedAtLocal = "";
    }

    private string _outDir = "";
    private float _timeScale = 3f;
    private float _maxWallSec = 1800f;
    private GameMenuController _gm;
    private CityModeDirector _city;
    private CityInteractionDirector _it;
    private CityMainlineDirector _ml;
    private RiderController _rider;
    private CommuteReport _rep;

    private bool _enteredCity;
    private bool _done;
    private float _startWall;
    private float _startGame;
    private int _startWallet;
    private float _startClockSec;
    private float _startOdometer;
    private float _startRouteS;
    private Vector3 _prevPos;
    private float _accumTravel;
    private bool _travelTracking;
    private float _modalOpenedAtGame = -1f;
    private string _modalEventId = "";
    private ShopDef _approachShop;
    private float _approachStartWall;
    private float _approachStartRouteS;
    private readonly HashSet<string> _skippedShops = new HashSet<string>();
    private int _swapSuccessCount;
    private bool _shopShotPending;
    private ShopDef _shopForShot;
    private float _shopBatteryBeforeShot;
    private float _lastProgressLogWall;
    private float _maxRouteSObserved;
    private float _lastRouteAdvanceWall;
    private bool _sawPushZone;
    private float _pushZoneElapsedGame;
    private float _pushMaxSpeedAfterSettle;
    private float _maxSpeedAll;
    private string _lastZoneId = "";
    private string _progressJsonlPath = "";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        string dir = ReadStrArg("-city-commute-evidence=", "");
        if (string.IsNullOrEmpty(dir)) return;
        float ts = ReadFloatArg("-city-commute-timescale=", 3f);
        float maxWall = ReadFloatArg("-city-commute-max-wall-sec=", 1800f);
        var go = new GameObject("__CityFullCommuteEvidence");
        DontDestroyOnLoad(go);
        var c = go.AddComponent<CityFullCommuteEvidence>();
        c._outDir = dir;
        c._timeScale = Mathf.Clamp(ts, 1f, 6f);
        c._maxWallSec = Mathf.Max(300f, maxWall);
    }

    private static string ReadStrArg(string prefix, string defVal)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
            if (args[i] != null && args[i].StartsWith(prefix, StringComparison.Ordinal))
                return args[i].Substring(prefix.Length);
        return defVal;
    }

    private static float ReadFloatArg(string prefix, float defVal)
    {
        string s = ReadStrArg(prefix, "");
        float v;
        return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : defVal;
    }

    private void Start()
    {
        Directory.CreateDirectory(_outDir);
        _progressJsonlPath = Path.Combine(_outDir, "city-commute-progress.jsonl");
        Application.logMessageReceived += OnLogMessage;
        _rep = new CommuteReport
        {
            timeScaleUsed = _timeScale,
            graphicsDevice = SystemInfo.graphicsDeviceName
        };
        StartCoroutine(BootAndEnterCity());
    }

    private void OnDestroy()
    {
        Application.logMessageReceived -= OnLogMessage;
        if (_done && Time.timeScale != 1f) Time.timeScale = 1f;
    }

    private void OnLogMessage(string condition, string stackTrace, LogType type)
    {
        if (_rep == null) return;
        if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
        {
            if (type == LogType.Exception) _rep.exceptionCount++;
            else if (type == LogType.Error) _rep.errorCount++;
            else _rep.assertCount++;
            if (_rep.errorSamples.Count < 40)
            {
                string s = "[" + type + "] " + (condition ?? "") + " | " + (stackTrace ?? "");
                if (s.Length > 700) s = s.Substring(0, 700);
                _rep.errorSamples.Add(s);
            }
        }
    }

    private IEnumerator BootAndEnterCity()
    {
        float w = 0f;
        while (w < 45f && (_gm == null || !_gm.MainVisible))
        {
            _gm = GameMenuController.Instance != null ? GameMenuController.Instance : FindObjectOfType<GameMenuController>();
            yield return new WaitForSecondsRealtime(0.25f);
            w += 0.25f;
        }
        if (_gm == null || !_gm.MainVisible)
        {
            FailAndQuit("main_menu_not_visible_before_start_city");
            yield break;
        }

        yield return new WaitForSecondsRealtime(1f);
        yield return new WaitForEndOfFrame();
        SaveShotSync("00-整局通勤前主菜单.png");

        // 走生产主菜单按钮同一个公共入口 StartCity()，不带 -city 参数、不调测试开关。
        _gm.StartCity();

        w = 0f;
        while (w < 90f)
        {
            _city = CityModeDirector.Instance;
            if (_city != null && _city.Active && _city.Mainline != null && _city.Mainline.ConfigLoaded
                && _city.Interaction != null && !_gm.MainVisible)
                break;
            yield return new WaitForSecondsRealtime(0.5f);
            w += 0.5f;
        }
        if (_city == null || !_city.Active || _city.Mainline == null || !_city.Mainline.ConfigLoaded)
        {
            FailAndQuit("city_not_ready_after_start_city");
            yield break;
        }

        _it = _city.Interaction;
        _ml = _city.Mainline;
        _rider = FindObjectOfType<RiderController>();
        if (_rider == null)
        {
            FailAndQuit("rider_not_found_in_city");
            yield break;
        }

        yield return new WaitForSecondsRealtime(1.5f);

        _startWallet = _it.Wallet;
        _startClockSec = _it.ClockSec;
        _startRouteS = _city.RouteS;
        _startOdometer = _rider.DistanceMeters;
        _prevPos = _rider.transform.position;
        _maxRouteSObserved = _startRouteS;
        _lastRouteAdvanceWall = Time.realtimeSinceStartup;
        _rep.startWallet = _startWallet;
        _rep.batteryStart = _rider.BatteryPercent;
        _rep.hudClockStartMin = _startClockSec / 60f;
        _rep.dataTotalM = _city.Data.Total;
        _rep.suppressEncounterTriggersInitial = _ml.SuppressEncounterTriggers;
        _rep.autoEventsEnabledInitial = _ml.AutoEventsEnabled;
        _rep.rideGameSeconds = 0f;
        _startGame = Time.time;
        _startWall = Time.realtimeSinceStartup;
        _lastProgressLogWall = _startWall;

        yield return new WaitForEndOfFrame();
        SaveShotSync("01-整局通勤起点HUD.png");

        Time.timeScale = _timeScale;
        _city.SetAutoPilot(true);
        _enteredCity = true;
        _travelTracking = true;
        Debug.Log("[CityCommute] ENTERED_CITY via gm.StartCity() startS=" + _startRouteS.ToString("0.0")
            + " total=" + _city.Data.Total.ToString("0.0") + " battery=" + _rider.BatteryPercent.ToString("0.0")
            + " wallet=" + _startWallet + " suppress=" + _ml.SuppressEncounterTriggers + " autoEvents=" + _ml.AutoEventsEnabled
            + " timeScale=" + _timeScale.ToString("0.0"));
    }

    private void Update()
    {
        if (!_enteredCity || _done || _city == null || _it == null || _ml == null || _rider == null) return;

        float dt = Time.deltaTime;
        Vector3 pos = _rider.transform.position;

        if (_travelTracking && _rep.rideGameSeconds >= 0f)
        {
            float stepDist = Vector3.Distance(pos, _prevPos);
            _accumTravel += stepDist;
            if (stepDist > _rep.maxSingleFrameJumpM) _rep.maxSingleFrameJumpM = stepDist;
            if (dt > _rep.maxFrameDeltaTimeObserved) _rep.maxFrameDeltaTimeObserved = dt;
        }
        _prevPos = pos;

        if (_it.RideComplete)
        {
            _done = true;
            _enteredCity = false;
            Time.timeScale = 1f;
            _city.SetAutoPilot(false);
            _rider.SetAutoDrive(false, 0f, 0f, 0f);
            StartCoroutine(FinalizeNaturalFinish());
            return;
        }

        // 保活墙钟倍速（游戏自身从不打开暂停菜单，因此 timeScale 不应为 0）
        if (!GameMenuController.IsCityPaused && Mathf.Abs(Time.timeScale - _timeScale) > 0.01f)
            Time.timeScale = _timeScale;

        _rep.rideGameSeconds += dt;
        _rep.wallSeconds = Time.realtimeSinceStartup - _startWall;
        float kmh = _rider.SpeedKmh;
        if (kmh > _maxSpeedAll) _maxSpeedAll = kmh;

        // 路段追踪（直接用 Session.CurrentZone.Id 记录本局真实进入过的区段顺序）
        ZoneDef zone = _ml.Session.CurrentZone;
        string zid = zone != null ? zone.Id : "";
        if (!string.IsNullOrEmpty(zid) && zid != _lastZoneId)
        {
            _lastZoneId = zid;
            _rep.zonesVisited.Add(zid);
            if (_rep.zoneSequenceCsv.Length > 0) _rep.zoneSequenceCsv += "->";
            _rep.zoneSequenceCsv += zid;
            Debug.Log("[CityCommute] ZONE " + zid + " name=" + (zone != null ? zone.Name : "") + " push=" + (zone != null && zone.Push)
                + " routeS=" + _city.RouteS.ToString("0.0") + " gameMin=" + (_rep.rideGameSeconds / 60f).ToString("0.00"));
        }
        if (zone != null && zone.Push)
        {
            _sawPushZone = true;
            _pushZoneElapsedGame += dt;
            // 进推行区给 3 秒游戏时间减速过渡，之后记录的真实车速必须维持推行限速附近
            if (_pushZoneElapsedGame > 3f && kmh > _pushMaxSpeedAfterSettle) _pushMaxSpeedAfterSettle = kmh;
        }
        else
        {
            _pushZoneElapsedGame = 0f;
        }

        // 1) 事件弹窗：像真实玩家一样给约 1.2s 游戏时间阅读，然后走键盘数字键同一公共入口 ChooseActiveOption
        if (_ml.Session.ChoiceModalOpen)
        {
            string eid = _ml.Session.ActiveEvent != null ? _ml.Session.ActiveEvent.Id : "";
            if (_modalOpenedAtGame < 0f || _modalEventId != eid)
            {
                _modalOpenedAtGame = Time.time;
                _modalEventId = eid;
            }
            else if (Time.time - _modalOpenedAtGame >= 1.2f)
            {
                AnswerCurrentChoice(eid);
            }
        }
        else
        {
            _modalOpenedAtGame = -1f;
            _modalEventId = "";
        }

        // 2) 若店铺弹窗已打开，先让 UI 自然渲染两帧再同步抓屏并关店恢复巡航（协程驱动）
        if (_it.ShopOpen && _shopShotPending)
        {
            // 由 CaptureShopThenClose 协程处理，不在此处重复开关
        }
        else if (!_it.ShopOpen)
        {
            // 3) 低电真实进店换电状态机（或正常巡航）
            TickApproachOrCruise(dt);
        }

        // 定期落进度日志 + 里程前进看门狗
        float wallNow = Time.realtimeSinceStartup;
        if (_city.RouteS > _maxRouteSObserved + 3f)
        {
            _maxRouteSObserved = _city.RouteS;
            _lastRouteAdvanceWall = wallNow;
        }
        if (wallNow - _lastProgressLogWall >= 8f)
        {
            _lastProgressLogWall = wallNow;
            WriteProgressPoint(wallNow);
            Debug.Log("[CityCommuteDiag] wall=" + _rep.wallSeconds.ToString("0") + " gameMin=" + (_rep.rideGameSeconds / 60f).ToString("0.00")
                + " s=" + _city.RouteS.ToString("0.0") + " rem=" + _city.RemainingMeters.ToString("0.0")
                + " kmh=" + kmh.ToString("0.0") + " odo=" + (_rider.DistanceMeters - _startOdometer).ToString("0")
                + " batt=" + _rider.BatteryPercent.ToString("0") + " wallet=" + _it.Wallet + " mood=" + _it.Mood
                + " crashes=" + _it.Crashes + " fines=" + _it.Fines + " zone=" + zid
                + " ev=" + _ml.Session.EventsPresented + "/" + _ml.Session.EventsResolved
                + " swaps=" + _it.BatterySwaps + " approach=" + (_approachShop != null ? _approachShop.id : "no"));
        }

        if (_rep.wallSeconds > _maxWallSec)
        {
            FailAndQuit("total_wall_timeout_" + _rep.wallSeconds.ToString("0") + "_routeS=" + _city.RouteS.ToString("0"));
            return;
        }
        if (wallNow - _lastRouteAdvanceWall > 240f)
        {
            FailAndQuit("route_progress_stall_wall_" + (wallNow - _lastRouteAdvanceWall).ToString("0")
                + "_routeS=" + _city.RouteS.ToString("0") + "_kmh=" + kmh.ToString("0.0")
                + "_lat=" + _city.Data.Query(pos.x, pos.z, _city.RouteS).lateral.ToString("0.00"));
        }
    }

    private void AnswerCurrentChoice(string eid)
    {
        SessionEventDef ev = _ml.Session.ActiveEvent;
        if (ev == null) { _modalOpenedAtGame = -1f; return; }
        int pick = 0;
        if (_ml.Content.DefaultChoice.TryGetValue(ev.Id, out int dft) && dft >= 0 && dft < ev.Choices.Count)
            pick = dft;
        // 玩家看到按钮上的后果提示后，优先避开罚款/额外消费，选净收益最高分支（与生产 SafestDefaultChoice 同源思想）
        bool foundSafe = false;
        int bestWalletDelta = int.MinValue;
        for (int ci = 0; ci < ev.Choices.Count && ci < ev.Outcomes.Count; ci++)
        {
            OutcomeDef od = ev.Outcomes[ci];
            if (od != null && od.WalletDelta >= 0 && !od.IsFine && !od.Spend && od.WalletDelta > bestWalletDelta)
            {
                foundSafe = true;
                bestWalletDelta = od.WalletDelta;
                pick = ci;
            }
        }
        if (!foundSafe && _it.Wallet < 80)
        {
            // 实在全是扣钱选项时，挑扣得最少的，避免钱包变负触发 debt-push 推车
            int minLoss = int.MaxValue;
            for (int ci = 0; ci < ev.Choices.Count && ci < ev.Outcomes.Count; ci++)
            {
                OutcomeDef od = ev.Outcomes[ci];
                if (od == null) continue;
                int loss = od.WalletDelta < 0 ? -od.WalletDelta : 0;
                if (loss < minLoss) { minLoss = loss; pick = ci; }
            }
        }
        int wBefore = _it.Wallet;
        bool ok = _ml.ChooseActiveOption(pick);
        _rep.choicesAnsweredByDriver++;
        string line = string.Format(CultureInfo.InvariantCulture,
            "{0}(s={1:0}) pick={2}/{3} ok={4} wallet {5}->{6} text={7}",
            eid, _city.RouteS, pick, ev.Choices.Count, ok, wBefore, _it.Wallet, _ml.Session.LastResolvedText);
        if (line.Length > 240) line = line.Substring(0, 240);
        _rep.choiceLog.Add(line);
        _modalOpenedAtGame = -1f;
        _modalEventId = "";
    }

    private void TickApproachOrCruise(float dtGame)
    {
        // 弹窗/摔车硬直期间不接管驾驶（生产代码会自动 FreezeMotion）
        if (_ml.Session.ChoiceModalOpen || _it.EncounterModalOpen || Time.time < 0f)
        {
            if (_approachShop != null) { _approachShop = null; _city.SetAutoPilot(true); }
            return;
        }

        // 找可达换电店：电量低于 29.5% 且钱包够换电时，提前 360m 开始减速靠近（开店提示要求 ≤14km/h 且距店 ≤16m）
        if (_approachShop == null)
        {
            float lookAhead = _rider.BatteryPercent < 22f ? 1200f : 280f;
            if (_rider.BatteryPercent < 29.5f && _it.Wallet >= _ml.SwapCostYuan)
            {
                ShopDef best = null;
                for (int i = 0; i < _it.Shops.Length; i++)
                {
                    ShopDef s = _it.Shops[i];
                    if (s == null || _skippedShops.Contains(s.id)) continue;
                    float ds = s.S - _city.RouteS;
                    if (ds < -5f || ds > lookAhead) continue;
                    if (best == null || s.S < best.S) best = s;
                }
                if (best != null)
                {
                    _approachShop = best;
                    _approachStartWall = Time.realtimeSinceStartup;
                    _approachStartRouteS = _city.RouteS;
                    _city.SetAutoPilot(false);
                    Debug.Log("[CityCommute] APPROACH_SHOP id=" + best.id + " name=" + best.name + " shopS=" + best.S.ToString("0.0")
                        + " routeS=" + _city.RouteS.ToString("0.0") + " battery=" + _rider.BatteryPercent.ToString("0.0") + " wallet=" + _it.Wallet);
                }
            }
        }

        if (_approachShop == null)
        {
            if (!_city.AutoPilot) _city.SetAutoPilot(true);
            return;
        }

        // 已在减速靠近目标店：保持非机动车道中心、速度 10~12.5 km/h 滑行至店旁
        float dsShop = _approachShop.S - _city.RouteS;
        float approachWall = Time.realtimeSinceStartup - _approachStartWall;

        if (dsShop < -22f || approachWall > 110f)
        {
            Debug.Log("[CityCommute] SHOP_APPROACH_SKIP id=" + _approachShop.id + " ds=" + dsShop.ToString("0.0")
                + " wall=" + approachWall.ToString("0") + " -> resume autopilot");
            _skippedShops.Add(_approachShop.id);
            _approachShop = null;
            _city.SetAutoPilot(true);
            return;
        }

        if (Mathf.Abs(dsShop) <= 15f && !_shopShotPending)
        {
            // 进入 |ds|<=15m 且限速 14km/h 的真实提示窗口后：先刹到慢速在窗口内驻留，瞬时弹窗消退即可重试 OpenNearbyShop
            if (_rider.SpeedKmh <= 13.5f && !_it.ShopOpen && !_ml.Session.ChoiceModalOpen && !_it.EncounterModalOpen)
            {
                _shopForShot = _approachShop;
                _shopBatteryBeforeShot = _rider.BatteryPercent;
                bool opened = _it.OpenNearbyShop();
                if (opened)
                {
                    _shopShotPending = true;
                    StartCoroutine(CaptureShopThenCloseAndSwap(_shopForShot, _shopBatteryBeforeShot));
                    return;
                }
            }
            CitySample smIn = _city.Data.Sample(Mathf.Clamp(_city.RouteS + 8f, 1f, _city.Data.Total - 2f));
            Vector3 tIn = new Vector3(smIn.pos.x + smIn.right.x * CityModeDirector.BikeLaneCenterLateral, _rider.transform.position.y, smIn.pos.y + smIn.right.y * CityModeDirector.BikeLaneCenterLateral);
            Vector3 dIn = tIn - _rider.transform.position; dIn.y = 0f;
            float stIn = 0f;
            if (dIn.sqrMagnitude > 0.0001f)
                stIn = Mathf.Clamp(Mathf.DeltaAngle(_rider.transform.eulerAngles.y, Mathf.Atan2(dIn.x, dIn.z) * Mathf.Rad2Deg) / 15f, -0.4f, 0.4f);
            float thIn = (_rider.SpeedKmh < 2.5f && dsShop > 3f) ? 0.22f : 0f;
            float brIn = _rider.SpeedKmh > 8f ? 0.55f : (_rider.SpeedKmh > 4f ? 0.25f : 0f);
            _rider.SetAutoDrive(true, thIn, brIn, stIn);
            return;
        }

        // 低速贴近循迹：公共输入接口 SetAutoDrive，转向非机动车道前方 8m 中心点
        CitySample sm = _city.Data.Sample(Mathf.Clamp(_city.RouteS + 8f, 1f, _city.Data.Total - 2f));
        Vector3 target = new Vector3(
            sm.pos.x + sm.right.x * CityModeDirector.BikeLaneCenterLateral, _rider.transform.position.y,
            sm.pos.y + sm.right.y * CityModeDirector.BikeLaneCenterLateral);
        Vector3 d = target - _rider.transform.position;
        d.y = 0f;
        if (d.sqrMagnitude > 0.0001f)
        {
            float desiredYaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float err = Mathf.DeltaAngle(_rider.transform.eulerAngles.y, desiredYaw);
            float steer = Mathf.Clamp(err / 15f, -0.55f, 0.55f);
            float throttle = _rider.SpeedKmh < 10f ? 0.45f : 0f;
            float brake = _rider.SpeedKmh > 12.5f ? 0.45f : 0f;
            if (dsShop < 3f && _rider.SpeedKmh > 8f) { throttle = 0f; brake = 0.6f; }
            _rider.SetAutoDrive(true, throttle, brake, steer);
        }
    }

    private IEnumerator CaptureShopThenCloseAndSwap(ShopDef shop, float batteryBefore)
    {
        // 保留店铺弹窗 2 帧用于真实 UI 截图（截图里能看到「换电柜换电」与扣费提示）
        yield return new WaitForEndOfFrame();
        yield return new WaitForEndOfFrame();
        SaveShotSync("03-低电路过真实店铺换电弹窗.png");

        bool swapped = false;
        if (_it.ShopOpen && _it.ActiveShop != null)
            swapped = _it.ChooseBatterySwap();
        if (_it.ShopOpen) _it.CancelShop();

        var rec = new SwapAttempt
        {
            shopId = shop != null ? shop.id : "",
            shopName = shop != null ? shop.name : "",
            shopS = shop != null ? shop.S : 0f,
            routeS = (float)Math.Round(_city.RouteS, 1),
            batteryBefore = (float)Math.Round(batteryBefore, 1),
            batteryAfter = (float)Math.Round(_rider.BatteryPercent, 1),
            walletAfter = _it.Wallet,
            shopOpened = true,
            swapSucceeded = swapped
        };
        _rep.swapAttempts.Add(rec);
        if (swapped) _swapSuccessCount++;
        _shopShotPending = false;
        _approachShop = null;
        _rider.SetAutoDrive(false, 0f, 0f, 0f);
        _city.SetAutoPilot(true);
        Debug.Log("[CityCommute] SWAP_RESULT shop=" + rec.shopId + " swapped=" + swapped
            + " batt " + rec.batteryBefore + "->" + rec.batteryAfter + " wallet=" + rec.walletAfter);
    }

    private bool IsOrderedSubsequence(List<string> observed, List<string> expected)
    {
        int idx = 0;
        for (int i = 0; i < observed.Count && idx < expected.Count; i++)
            if (observed[i] == expected[idx]) idx++;
        return idx == expected.Count;
    }

    private IEnumerator FinalizeNaturalFinish()
    {
        _city.SetAutoPilot(false);
        _rider.SetAutoDrive(false, 0f, 0f, 0f);
        yield return new WaitForSecondsRealtime(1.2f);
        yield return new WaitForEndOfFrame();
        SaveShotSync("04-整局到达白石洲自然收工结局卡.png");

        _rep.endRouteS = _city.RouteS;
        _rep.physicalOdometerDeltaM = (float)Math.Round(_rider.DistanceMeters - _startOdometer, 1);
        _rep.accumulatedFrameTravelM = (float)Math.Round(_accumTravel, 1);
        _rep.maxSpeedKmh = (float)Math.Round(_maxSpeedAll, 2);
        _rep.pushZoneMaxSpeedAfterSettleKmh = (float)Math.Round(_pushMaxSpeedAfterSettle, 2);
        _rep.rideGameMinutes = (float)Math.Round(_rep.rideGameSeconds / 60f, 2);
        _rep.hudClockEndMin = _it.ClockSec / 60f;
        _rep.hudClockElapsedMin = (float)Math.Round((_it.ClockSec - _startClockSec) / 60f, 2);
        _rep.withinDesign20To35GameMin = _rep.rideGameMinutes >= 20f && _rep.rideGameMinutes <= 35f;
        _rep.endWallet = _it.Wallet;
        _rep.batteryEnd = (float)Math.Round(_rider.BatteryPercent, 2);
        _rep.batterySwaps = _it.BatterySwaps;
        _rep.eventsPresented = _ml.Session.EventsPresented;
        _rep.eventsResolved = _ml.Session.EventsResolved;
        _rep.timeouts = _ml.Session.Timeouts;
        _rep.finishEndingId = _it.FinishEndingId ?? "";
        _rep.finishEndingTitle = _it.FinishEndingTitle ?? "";
        _rep.finishEndingSub = _it.FinishEndingSub ?? "";
        _rep.clockFormatted = CityInteractionDirector.FormatClock(_it.ClockSec);
        _rep.resolvedLogCount = _ml.Session.ResolvedLog.Count;
        long sumW = 0;
        for (int i = 0; i < _ml.Session.ResolvedLog.Count; i++)
            sumW += _ml.Session.ResolvedLog[i].WalletDelta;
        _rep.resolvedWalletDeltaSum = sumW;
        _rep.expectedWallet = _startWallet + (int)sumW - _it.BatterySwaps * _ml.SwapCostYuan;
        int purchasedGoodsCount = _it.Purchased;

        Check("naturalFinishAtRouteEnd",
            _it.RideComplete && (_city.FinishedReached || _city.RouteS >= _city.Data.Total - 8f) && !string.IsNullOrEmpty(_rep.finishEndingId),
            "RideComplete=" + _it.RideComplete + " FinishedReached=" + _city.FinishedReached + " endS=" + _city.RouteS.ToString("0.0") + "/" + _city.Data.Total.ToString("0.0") + " (driver never called MarkFinished)");
        Check("routeFullProgressAndPhysicalOdometer",
            _city.RouteS - _startRouteS >= (_city.Data.Total - _startRouteS) - 10f && _rep.physicalOdometerDeltaM >= 7000f,
            "routeDelta=" + (_city.RouteS - _startRouteS).ToString("0.0") + "m odometerDelta=" + _rep.physicalOdometerDeltaM.ToString("0.0") + "m accumFrameTravel=" + _rep.accumulatedFrameTravelM.ToString("0.0") + "m");
        float jumpLimit = Mathf.Max(3.6f, (_maxSpeedAll / 3.6f) * (_rep.maxFrameDeltaTimeObserved + 0.02f) + 1.2f);
        Check("noTeleportAnyFramePositionJump",
            _rep.maxSingleFrameJumpM <= jumpLimit,
            "maxSingleFrameJumpM=" + _rep.maxSingleFrameJumpM.ToString("0.000") + " <= limit=" + jumpLimit.ToString("0.000") + " maxDt=" + _rep.maxFrameDeltaTimeObserved.ToString("0.000") + "s");
        var expectedZones = new List<string>();
        for (int i = 0; i < _ml.Content.Zones.Count; i++) expectedZones.Add(_ml.Content.Zones[i].Id);
        Check("allZonesVisitedInOrder", IsOrderedSubsequence(_rep.zonesVisited, expectedZones),
            "observed=" + _rep.zoneSequenceCsv + " expected=" + string.Join("->", expectedZones.ToArray()));
        Check("hardSpeedCap25NeverExceeded", _maxSpeedAll <= 25.2f,
            "maxSpeedKmh=" + _rep.maxSpeedKmh.ToString("0.00") + " hardCap=25");
        Check("pushZoneVisitedAndSpeedLimited", _sawPushZone && _pushMaxSpeedAfterSettle <= 6.5f,
            "sawPushZone=" + _sawPushZone + " maxSpeedAfter3sSettleKmh=" + _rep.pushZoneMaxSpeedAfterSettleKmh.ToString("0.00") + " (C4 push limit 6 / walk target 4)");
        Check("encountersNaturalEnabledAndAnsweredNoTimeout",
            !_rep.suppressEncounterTriggersInitial && _rep.autoEventsEnabledInitial
            && _rep.eventsPresented >= 10 && _rep.timeouts == 0 && _rep.choicesAnsweredByDriver >= 3,
            "suppress=" + _rep.suppressEncounterTriggersInitial + " autoEvents=" + _rep.autoEventsEnabledInitial
            + " presented=" + _rep.eventsPresented + " resolved=" + _rep.eventsResolved
            + " answeredByDriver=" + _rep.choicesAnsweredByDriver + " timeouts=" + _rep.timeouts);
        Check("batterySwapLoopExercisedAtRealShop",
            _it.BatterySwaps >= 1 && _swapSuccessCount >= 1 && _it.BatterySwaps == _swapSuccessCount,
            "BatterySwaps=" + _it.BatterySwaps + " driverSwapSuccess=" + _swapSuccessCount + " attempts=" + _rep.swapAttempts.Count + " costPerSwap=" + _ml.SwapCostYuan);
        Check("moneyConservationExact",
            _it.Wallet == _rep.expectedWallet && _ml.Session.ResolvedLog.Count == _ml.Session.EventsResolved && purchasedGoodsCount == 0,
            "wallet=" + _it.Wallet + " expected(start+sumOutcomeDeltas-swaps*cost)=" + _rep.expectedWallet
            + " (start=" + _startWallet + " sumDelta=" + sumW + " swapCostTotal=" + (_it.BatterySwaps * _ml.SwapCostYuan)
            + ") resolvedLog=" + _ml.Session.ResolvedLog.Count + "/" + _ml.Session.EventsResolved);
        bool legalEnding = _rep.finishEndingId == "no-ride" || _rep.finishEndingId == "fines" || _rep.finishEndingId == "push-home"
            || _rep.finishEndingId == "rough" || _rep.finishEndingId == "midnight-snack" || _rep.finishEndingId == "decent" || _rep.finishEndingId == "ordinary";
        Check("endingResolvedByProductionRuleTable", legalEnding,
            "ending=" + _rep.finishEndingId + " title=" + _rep.finishEndingTitle + " clock=" + _rep.clockFormatted
            + " crashes=" + _it.Crashes + " fines=" + _it.Fines + " mood=" + _it.Mood + " battery=" + _rider.BatteryPercent.ToString("0.0"));
        Check("rideDurationSanityBand", _rep.rideGameMinutes >= 15f && _rep.rideGameMinutes <= 55f,
            "rideGameMin=" + _rep.rideGameMinutes.ToString("0.00") + " hudClockElapsedMin=" + _rep.hudClockElapsedMin.ToString("0.00")
            + " withinDesign20to35Min=" + _rep.withinDesign20To35GameMin + " wallSec=" + _rep.wallSeconds.ToString("0"));
        Check("noExceptionOrErrorLogs", _rep.exceptionCount == 0 && _rep.errorCount == 0 && _rep.assertCount == 0,
            "exceptions=" + _rep.exceptionCount + " errors=" + _rep.errorCount + " asserts=" + _rep.assertCount);
        Check("keyScreenshotsSaved", _rep.screenshots.Count >= 3,
            "screenshots=" + _rep.screenshots.Count + ": " + string.Join(", ", _rep.screenshots.ToArray()));

        bool all = true;
        for (int i = 0; i < _rep.checks.Count; i++) if (!_rep.checks[i].ok) { all = false; break; }
        _rep.pass = all;
        string json = JsonUtility.ToJson(_rep, true).Replace("\r\n", "\n").Replace("\r", "\n");
        File.WriteAllText(Path.Combine(_outDir, "city-full-commute-evidence.json"), json + "\n", new UTF8Encoding(false));
        Debug.Log("[CityCommute] DONE pass=" + _rep.pass + " checks=" + _rep.checks.Count + " ending=" + _rep.finishEndingId
            + " rideGameMin=" + _rep.rideGameMinutes + " hudClockMin=" + _rep.hudClockElapsedMin
            + " s=" + _city.RouteS.ToString("0.0") + " odoDelta=" + _rep.physicalOdometerDeltaM + " swaps=" + _it.BatterySwaps);

        Application.Quit(_rep.pass ? 0 : 2);
        yield return new WaitForSecondsRealtime(6f);
        System.Diagnostics.Process.GetCurrentProcess().Kill();
    }

    private void Check(string name, bool ok, string detail)
    {
        _rep.checks.Add(new CheckItem { name = name, ok = ok, detail = detail });
        Debug.Log("[CityCommuteCheck] " + (ok ? "PASS " : "FAIL ") + name + " :: " + detail);
    }

    private void WriteProgressPoint(float wallNow)
    {
        try
        {
            ZoneDef z = _ml.Session.CurrentZone;
            var p = new ProgressPoint
            {
                wallSec = (float)Math.Round(wallNow - _startWall, 1),
                gameSec = (float)Math.Round(_rep.rideGameSeconds, 1),
                routeS = (float)Math.Round(_city.RouteS, 1),
                remainingM = (float)Math.Round(_city.RemainingMeters, 1),
                speedKmh = (float)Math.Round(_rider.SpeedKmh, 1),
                odometerM = (float)Math.Round(_rider.DistanceMeters - _startOdometer, 1),
                battery = (float)Math.Round(_rider.BatteryPercent, 1),
                wallet = _it.Wallet,
                mood = _it.Mood,
                crashes = _it.Crashes,
                fines = _it.Fines,
                clockSec = (float)Math.Round(_it.ClockSec, 1),
                zoneId = z != null ? z.Id : "",
                eventsPresented = _ml.Session.EventsPresented,
                eventsResolved = _ml.Session.EventsResolved,
                batterySwaps = _it.BatterySwaps,
                modalOpen = _ml.Session.ChoiceModalOpen || _it.ShopOpen
            };
            File.AppendAllText(_progressJsonlPath, JsonUtility.ToJson(p) + "\n", new UTF8Encoding(false));
        }
        catch (Exception e)
        {
            Debug.LogWarning("[CityCommute] progress log append failed: " + e.Message);
        }
    }

    private void SaveShotSync(string fileName)
    {
        // 必须在 WaitForEndOfFrame 恢复点或其后未跨帧时调用
        try
        {
            Texture2D tex = ScreenCapture.CaptureScreenshotAsTexture();
            byte[] png = tex.EncodeToPNG();
            Destroy(tex);
            if (png != null && png.Length > 20000)
            {
                File.WriteAllBytes(Path.Combine(_outDir, fileName), png);
                if (!_rep.screenshots.Contains(fileName)) _rep.screenshots.Add(fileName);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[CityCommute] SaveShotSync failed " + fileName + ": " + e.Message);
        }
    }

    private void FailAndQuit(string reason)
    {
        if (_done) return;
        _done = true;
        Time.timeScale = 1f;
        StartCoroutine(FailReportAndQuit(reason));
    }

    private IEnumerator FailReportAndQuit(string reason)
    {
        yield return new WaitForEndOfFrame();
        SaveShotSync("99-整局通勤异常中断现场.png");
        _rep.pass = false;
        _rep.failReason = reason;
        string json = JsonUtility.ToJson(_rep, true).Replace("\r\n", "\n").Replace("\r", "\n");
        File.WriteAllText(Path.Combine(_outDir, "city-full-commute-evidence.json"), json + "\n", new UTF8Encoding(false));
        Debug.LogError("[CityCommute] FAILED reason=" + reason + " s=" + (_city != null ? _city.RouteS : -1f));
        Application.Quit(2);
        yield return new WaitForSecondsRealtime(5f);
        System.Diagnostics.Process.GetCurrentProcess().Kill();
    }
}
