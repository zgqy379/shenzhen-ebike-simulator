using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SZDQ.Config;
using SZDQ.RulesCore;
using UnityEngine;

/// <summary>
/// Windows 默认主线（主菜单「开始骑行」→ City 7.77 km）规则适配层（2026-12-22 P0 主线货不对板修复）。
///
/// 边界与职责：
///   - 纯规则计算全部在 SZDQ.RulesCore.CityMainlineSession（可在 dotnet/CI 脱离引擎测试）；
///   - 数值唯一持有者不变：钱包/心态/罚款/摔车/换电/时钟在 CityInteractionDirector，车速/电量在 RiderController；
///   - 本组件负责：读取 ConfigBundle（编辑器下用磁盘 Assets/Config 覆盖最新值）构造 Session、
///     把每条 OutcomeResult 一次性应用到数值持有者、接键盘 1–4 选择与弹窗输入锁、弯道横向走廊约束、
///     按 city_sections 注入分路段限速与推行、天气湿滑系数/雾效/雨粒、事件与结算音效、物理硬碰撞摔车回调。
///
/// 自动触发开关：
///   - 正常玩家（非批处理探针/巡览）默认 SuppressEncounterTriggers=false、AutoEventsEnabled=true；
///   - P9/P10/P11 既有探针与巡览、批处理编辑器探针默认 SuppressEncounterTriggers=true（不随机弹窗干扰确定性截图与计数），
///     需要测遭遇时调 TriggerEvent / SetSuppressForTest 显式开启。
/// </summary>
[DefaultExecutionOrder(135)]
public sealed class CityMainlineDirector : MonoBehaviour
{
    public static CityMainlineDirector Instance { get; private set; }

    public CityModeDirector City { get; private set; }
    public CityMainlineSession Session { get; private set; }
    public MainlineContent Content { get; private set; }
    public bool ConfigLoaded { get; private set; }
    public string ConfigStatus { get; private set; } = "not-init";
    public string ConfigSourceMode { get; private set; } = "unknown";
    public bool AutoEventsEnabled { get; set; } = true;
    public bool SuppressEncounterTriggers { get; private set; }
    public bool CorridorClampEnabled { get; set; } = true;
    public bool DynamicEntityCollisionEnabled { get; set; } = true;
    public int TrafficCollisions { get; private set; }
    public int PedestrianCollisions { get; private set; }
    private readonly List<Vector3> _vehBuf = new List<Vector3>(32);
    private readonly List<Vector3> _pedBuf = new List<Vector3>(40);
    private CityTrafficEnhancer _trafficEnhancer;
    private bool _trafficSearched;
    private float _lastDynHitAt = -10f;
    private float _dynamicGraceUntil = -10f; // 碰撞推出后的脱困宽限期（含硬直结束后的驶离时间），防止贴车连续互锁
    private readonly List<CityTrafficEnhancer.VehicleObbSnapshot> _vehObbBuf = new List<CityTrafficEnhancer.VehicleObbSnapshot>(32);

    /// <summary>仅 -cityauto / SZDQ_CITY_AUTO=1 生产自动巡航入口开启的主动选项应答（默认 false，绝不污染玩家手动/探针会话）。</summary>
    public bool AutoPilotChoiceAssist { get; set; }
    public int AutoPilotChoicesAnswered { get; private set; }
    private float _autoChoiceOpenSec;
    private bool _commuteProbeSearched;
    private CityFullCommuteEvidence _commuteProbe;

    private RiderController _rider;
    private CityInteractionDirector _it;
    private VehicleGarage _garage;
    private bool _garageSearched;
    private int _lastPresentedCount;
    private float _baseSunIntensity = -1f;
    private Light _sun;
    private ParticleSystem _rainPs;
    private ParticleSystemRenderer _rainRenderer;
    private Material _rainMat;
    private string _rainShaderName = "not-created";
    private static EndingRuleSetCore _cachedEndingsFallback;

    public int SwapCostYuan { get { return Content != null ? Content.Tuning.SwapCostYuan : 8; } }

    public string HudWeatherLabel
    {
        get
        {
            if (Session == null) return "晴 · 24°C";
            switch (Session.CurrentWeatherId)
            {
                case "cloudy": return "多云 · 25°C";
                case "light-rain": return "小雨 · 23°C";
                case "storm": return "暴雨 · 23°C";
                case "thunder": return "雷暴 · 24°C";
                case "typhoon": return "台风前 · 25°C";
                case "humid": return "回南天 · 24°C";
                default: return "晴 · 24°C";
            }
        }
    }

    private void Awake()
    {
        Instance = this;
    }

    public void Init(CityModeDirector city, RiderController rider, CityInteractionDirector interaction)
    {
        City = city;
        _rider = rider;
        _it = interaction;
        Instance = this;

        bool suppress = IsDefaultProbeSuppress();
        SuppressEncounterTriggers = suppress;
        AutoEventsEnabled = !suppress;

        try
        {
            float total = city != null && city.Data != null ? city.Data.Total : 7773.7f;
            Dictionary<string, string> texts = LoadRawConfigTexts(out string sourceMode);
            ConfigSourceMode = sourceMode;
            Content = MainlineContent.Load(texts, total);
            Session = new CityMainlineSession(Content, 20261222u);
            ConfigLoaded = true;
            ConfigStatus = Content.LoadStatus + " src=" + sourceMode;
        }
        catch (Exception e)
        {
            ConfigLoaded = false;
            ConfigStatus = "LOAD-FAILED: " + e.Message;
            Debug.LogError("[CityMainline] 配置加载失败：" + e);
        }

        if (_rider != null)
        {
            _rider.obstacleSlowdownEnabled = true;
            _rider.HardImpact -= OnHardImpact;
            _rider.HardImpact += OnHardImpact;
            if (!suppress && Content != null) _rider.SetBatteryPercent(Content.Tuning.BatteryStartPercent);
            _rider.SetEnvironmentWetness(1f);
        }

        ApplyZoneRuleToRider();
        if (_it != null) _it.SetEncounterModalOpen(false);

        _sun = RenderSettings.sun != null ? RenderSettings.sun : FindDirectionalSun();
        if (_sun != null && _baseSunIntensity < 0f) _baseSunIntensity = _sun.intensity;

        Debug.Log("[CityMainline] ready configLoaded=" + ConfigLoaded + " status=" + ConfigStatus
            + " autoEvents=" + AutoEventsEnabled + " suppressTriggers=" + SuppressEncounterTriggers
            + " battery=" + (_rider != null ? _rider.BatteryPercent.ToString("0", CultureInfo.InvariantCulture) : "n/a"));
    }

    public void SetSuppressForTest(bool suppressTriggers, bool autoEvents)
    {
        SuppressEncounterTriggers = suppressTriggers;
        AutoEventsEnabled = autoEvents;
    }

    public void SetWeatherForTest(string condition)
    {
        if (Session == null) return;
        Session.ForceSetWeatherForTest(condition);
        if (_rider != null) _rider.SetEnvironmentWetness(CurrentWetnessFactor());
        if (City != null) City.ApplyAtmosphere();
        Session.ClearWeatherDirty();
    }

    private static bool IsDefaultProbeSuppress()
    {
        if (Application.isBatchMode) return true;
        if (Environment.GetEnvironmentVariable(CityInteractionDirector.ProbeEnv) == "1") return true;
        if (CityInteractionDirector.IsP9TourActive) return true;
        if (Environment.GetEnvironmentVariable(GameMenuController.MenuProbeEnv) == "1") return true;
        if (Environment.GetEnvironmentVariable(GameMenuController.MenuTourEnv) == "1") return true;
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SZDQ_P11_EVIDENCE"))) return true;
        string[] args = Environment.GetCommandLineArgs();
        if (args != null)
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "-p11-evidence" || a == "-garage-evidence" || a == "-cityprobe" || a.StartsWith("-p10", StringComparison.Ordinal))
                    return true;
            }
        return false;
    }

    private void OnDestroy()
    {
        if (_rider != null) _rider.HardImpact -= OnHardImpact;
        if (_rainMat != null) Destroy(_rainMat);
        if (Instance == this) Instance = null;
    }

    public void ResetDynamicCollisionCooldownForTest() { _lastDynHitAt = -10f; _dynamicGraceUntil = -10f; }

    public bool TryGetFirstActiveVehiclePosition(out Vector3 pos)
    {
        pos = Vector3.zero;
        if (_trafficEnhancer == null) _trafficEnhancer = FindObjectOfType<CityTrafficEnhancer>();
        if (_trafficEnhancer == null) _trafficEnhancer = CityTrafficEnhancer.Instance;
        if (_trafficEnhancer == null) return false;
        _vehBuf.Clear();
        _trafficEnhancer.CollectActiveVehiclePositions(_vehBuf);
        if (_vehBuf.Count == 0) return false;
        pos = _vehBuf[0];
        return true;
    }

    private void OnHardImpact(float relSpeed, string otherName)
    {
        if (_it != null) _it.RecordPhysicalCrash(otherName + "@" + relSpeed.ToString("0.0", CultureInfo.InvariantCulture));
    }

    private void Update()
    {
        if (!ConfigLoaded || Session == null || _cityNull() || _rider == null || _it == null) return;

        bool paused = GameMenuController.IsCityPaused;
        bool mainMenu = GameMenuController.Instance != null && GameMenuController.Instance.MainVisible;

        if (!_garageSearched)
        {
            _garageSearched = true;
            _garage = FindObjectOfType<VehicleGarage>();
        }
        bool garageOpen = _garage != null && _garage.Visible;
        bool externalModal = paused || mainMenu || garageOpen || _it.ShopOpen || _it.JournalOpen || _it.PhotoMode;

        if (!paused && !mainMenu && !garageOpen && Session.ChoiceModalOpen)
        {
            int maxN = Mathf.Min(4, Session.ActiveChoiceCount);
            for (int i = 1; i <= maxN; i++)
            {
                if (M0Input.NumberPressed(i))
                {
                    ChooseActiveOption(i - 1);
                    break;
                }
            }
        }
        else if (!externalModal && !_it.IsModalOpen && !_it.RideComplete && !Session.ChoiceModalOpen && Session.AutoBannerOpen)
        {
            int maxMicro = Mathf.Min(3, Session.ActiveMicroResponseCount);
            for (int i = 1; i <= maxMicro; i++)
            {
                if (M0Input.NumberPressed(i))
                {
                    OfferMicroResponse(i - 1);
                    break;
                }
            }
        }

        SessionSnapshot snap = BuildSnapshot(externalModal);
        List<MainlineOutcomeResult> immediate = paused || mainMenu
            ? new List<MainlineOutcomeResult>()
            : Session.Tick(Mathf.Max(0f, Time.deltaTime), snap);

        PlayNewPresentationAudio();
        for (int i = 0; i < immediate.Count; i++) ApplyOutcomeAndAudio(immediate[i]);

        TickAutoPilotChoiceAssist(paused, mainMenu, externalModal);

        bool wantModal = Session.ChoiceModalOpen && !_it.RideComplete;
        if (_it.EncounterModalOpen != wantModal) _it.SetEncounterModalOpen(wantModal);

        _rider.walletDebtPush = _it.Wallet < 0;
        ApplyZoneRuleToRider();

        if (Session.WeatherDirty)
        {
            _rider.SetEnvironmentWetness(CurrentWetnessFactor());
            if (City != null) City.ApplyAtmosphere();
            Session.ClearWeatherDirty();
        }

        if (!paused && !mainMenu) CheckDynamicEntityCollisions();
    }

    // 可见车流 / 行人碰撞判定（修复旧 CityTrafficEnhancer「不参与碰撞与判定」的穿模生态）：
    // 机动车道在 lateral<=3.0，行人道在 lateral≈±8.2–8.8，循迹车走非机动车道中心 lateral≈5.05 正常不会撞；
    // 玩家主动骑进机动车道或冲上人行道撞车/撞人会被真实拦停、记摔车、扣心态。
    private void CheckDynamicEntityCollisions()
    {
        if (!DynamicEntityCollisionEnabled || _rider == null || _it == null || Session == null) return;
        if (_it.RideComplete || _it.EncounterModalOpen || _it.ShopOpen || _it.JournalOpen || _it.PhotoMode) return;
        // 碰撞推出宽限期（4.5s）覆盖 1.2s 物理摔车硬直与随后驶离窗口，杜绝贴车每 1.6s 连撞互锁；测试显式 Reset 会立即清除。
        if (Time.time < _dynamicGraceUntil || Time.time - _lastDynHitAt < 1.6f) return;

        Vector3 rp = _rider.transform.position;

        if (!_trafficSearched)
        {
            _trafficSearched = true;
            _trafficEnhancer = FindObjectOfType<CityTrafficEnhancer>();
        }
        if (_trafficEnhancer == null) _trafficEnhancer = CityTrafficEnhancer.Instance;

        if (_trafficEnhancer != null)
        {
            // 车辆有向包围盒（OBB）2D SAT 判定：替代旧版对所有车型统一 1.85m 圆半径——旧圆半径在 2.05m 车道中心距下把外车道面包车圆外扩到非机动车道中心，造成「在非机动车道正常巡航却被看不见的车撞飞」。
            _vehObbBuf.Clear();
            _trafficEnhancer.CollectActiveVehicleObbs(_vehObbBuf);
            Vector2 relP = new Vector2(rp.x, rp.z);
            for (int i = 0; i < _vehObbBuf.Count; i++)
            {
                CityTrafficEnhancer.VehicleObbSnapshot obb = _vehObbBuf[i];
                Vector2 cf = obb.forwardXZ;
                Vector2 cr = new Vector2(cf.y, -cf.x);
                Vector2 d = relP - new Vector2(obb.position.x, obb.position.z);
                float hw = obb.halfWidth + 0.20f;
                float hl = obb.halfLength + 0.50f;
                float u = Vector2.Dot(d, cr);
                float v = Vector2.Dot(d, cf);
                float overR = hw - Mathf.Abs(u);
                float overF = hl - Mathf.Abs(v);
                if (overR <= 0f || overF <= 0f) continue;

                _lastDynHitAt = Time.time;
                _dynamicGraceUntil = Time.time + 4.5f;
                TrafficCollisions++;
                Vector2 pushDir;
                float pushLen;
                if (overR <= overF)
                {
                    pushDir = u >= 0f ? cr : -cr;
                    pushLen = Mathf.Min(overR + 0.08f, 0.75f);
                }
                else
                {
                    pushDir = v >= 0f ? cf : -cf;
                    pushLen = Mathf.Min(overF + 0.08f, 0.75f);
                }
                _rider.PlaceAtPosition(new Vector3(rp.x + pushDir.x * pushLen, rp.y, rp.z + pushDir.y * pushLen));
                _rider.DampenSpeed(0.35f);
                _it.RecordPhysicalCrash("机动车碰撞");
                return;
            }
        }

        CityStreetLife life = _it.StreetLife;
        if (life != null && _rider.SpeedKmh > 1.5f)
        {
            _pedBuf.Clear();
            life.CollectPedestrianPositions(_pedBuf);
            for (int i = 0; i < _pedBuf.Count; i++)
            {
                Vector3 pp = _pedBuf[i];
                float dx = rp.x - pp.x, dz = rp.z - pp.z;
                if (dx * dx + dz * dz < 0.85f * 0.85f)
                {
                    _lastDynHitAt = Time.time;
                    _dynamicGraceUntil = Time.time + 3.0f;
                    PedestrianCollisions++;
                    _rider.FreezeMotion();
                    _it.RecordPhysicalCrash("行人碰撞");
                    return;
                }
            }
        }
    }

    private void LateUpdate()
    {
        if (!ConfigLoaded || Session == null || _rider == null || _cityNull() || _it == null || _it.RideComplete) return;
        EnforceCorridorBounds();

        if (_rainPs != null && Camera.main != null)
        {
            Vector3 fwd = Camera.main.transform.forward;
            fwd.y = 0f;
            fwd = fwd.sqrMagnitude > 0.001f ? fwd.normalized : Vector3.forward;
            _rainPs.transform.position = Camera.main.transform.position + fwd * 10f + Vector3.up * 11f;
        }
    }

    private bool _cityNull() { return City == null || !City.Active || City.Data == null; }

    private void ApplyZoneRuleToRider()
    {
        if (_rider == null || Session == null || Session.CurrentZone == null) return;
        ZoneDef z = Session.CurrentZone;
        // 不改 _rider.maxSpeedKmh（它是 VehicleGarage 车辆极速预设），只注入分路段限速/推行；
        // ComputeMaxSpeedMs 内部取 min(maxSpeedKmh, sectionLimitKmh) 并受 25 km/h 硬上限保护。
        _rider.SetSectionRule(z.LimitKmh, z.Push, !z.Push);
    }

    public void EnforceCorridorBounds()
    {
        if (!CorridorClampEnabled || Session == null || _rider == null || _cityNull()) return;
        if (GameMenuController.IsCityPaused || (_it != null && (_it.EncounterModalOpen || _it.ShopOpen || _it.JournalOpen || _it.PhotoMode || _it.RideComplete))) return;
        Vector3 pos = _rider.transform.position;
        CityQuery q = City.Data.Query(pos.x, pos.z, City.RouteS);
        Session.GetCorridorLateralBounds(out float minLat, out float maxLat);
        // 目标横向夹紧位置：只沿 sm.right 横向轴做每帧有界、纯横向的平滑纠正，绝不调 DampenSpeed 刹车（旧版每帧 PlaceAtPosition+DampenSpeed(0.75) 会把车钉死在弯心）。
        float clampedLat = Mathf.Clamp(q.lateral, minLat, maxLat);
        if (Mathf.Abs(clampedLat - q.lateral) <= 0.08f) return;

        CitySample sm = City.Data.Sample(q.s);
        Vector2 r2 = new Vector2(sm.right.x, sm.right.y);
        if (r2.sqrMagnitude < 0.0001f) return;
        r2.Normalize();
        float excess = clampedLat - q.lateral;
        // 单帧纠偏上限 0.12 m（典型 60fps 下每帧 ~0.03 m），位置跳变远小于探针单帧 3.6 m 与进度 dt 阈值。
        float stepLateral = Mathf.Clamp(excess * 0.35f, -0.12f, 0.12f);
        Vector3 next = pos + new Vector3(r2.x, 0f, r2.y) * stepLateral;
        _rider.PlaceAtPosition(next);
    }

    private void TickAutoPilotChoiceAssist(bool paused, bool mainMenu, bool externalModal)
    {
        if (!AutoPilotChoiceAssist)
        {
            _autoChoiceOpenSec = 0f;
            return;
        }
        if (!_commuteProbeSearched)
        {
            _commuteProbeSearched = true;
            _commuteProbe = FindObjectOfType<CityFullCommuteEvidence>();
        }
        if (_commuteProbe != null) return; // City 1x 整局探针自己负责按策略应答，绝不抢答

        if (paused || mainMenu || externalModal || _it == null || Session == null
            || _it.ShopOpen || _it.JournalOpen || _it.PhotoMode || _it.RideComplete)
        {
            _autoChoiceOpenSec = 0f;
            return;
        }

        if (!Session.ChoiceModalOpen)
        {
            _autoChoiceOpenSec = 0f;
            return;
        }

        _autoChoiceOpenSec += Mathf.Max(0f, Time.deltaTime);
        if (_autoChoiceOpenSec < 0.85f) return;

        SessionEventDef ev = Session.ActiveEvent;
        if (ev == null || ev.Choices == null || ev.Choices.Count == 0) { _autoChoiceOpenSec = 0f; return; }

        int pick = 0;
        if (Content.DefaultChoice.TryGetValue(ev.Id, out int dft) && dft >= 0 && dft < ev.Choices.Count) pick = dft;
        // 安全优先：优先无罚款、无额外消费的净收益分支；全扣钱分支挑损失最小者，避免钱包变负进入欠费推车。
        bool foundSafe = false;
        int bestGain = int.MinValue;
        for (int ci = 0; ci < ev.Choices.Count && ci < ev.Outcomes.Count; ci++)
        {
            OutcomeDef od = ev.Outcomes[ci];
            if (od != null && od.WalletDelta >= 0 && !od.IsFine && !od.Spend)
            {
                if (od.WalletDelta > bestGain) { bestGain = od.WalletDelta; pick = ci; foundSafe = true; }
            }
        }
        if (!foundSafe)
        {
            int minLoss = int.MaxValue;
            for (int ci = 0; ci < ev.Choices.Count && ci < ev.Outcomes.Count; ci++)
            {
                OutcomeDef od = ev.Outcomes[ci];
                if (od == null || od.IsFine || od.Spend) continue; // 连最小损失分支也不自动买商品/交罚款触发 Shopping
                int loss = od.WalletDelta < 0 ? -od.WalletDelta : 0;
                if (loss < minLoss) { minLoss = loss; pick = ci; foundSafe = true; }
            }
        }

        bool ok = ChooseActiveOption(pick);
        _autoChoiceOpenSec = 0f;
        if (ok)
        {
            AutoPilotChoicesAnswered++;
            Debug.Log("[CityMainline] auto-choice answered idx=" + pick + "/" + ev.Choices.Count + " ok=True event=" + ev.Id);
        }
    }

    public float ForwardDotRouteTangent()
    {
        if (_rider == null || _cityNull()) return 1f;
        CitySample sm = City.Data.Sample(City.RouteS);
        Vector3 fwd = _rider.transform.forward;
        float len = Mathf.Sqrt(sm.tangent.x * sm.tangent.x + sm.tangent.y * sm.tangent.y);
        if (len < 0.001f) return 1f;
        return (fwd.x * sm.tangent.x + fwd.z * sm.tangent.y) / len;
    }

    public SessionSnapshot BuildSnapshot(bool? externalModalOverride = null)
    {
        Vector3 pos = _rider != null ? _rider.transform.position : Vector3.zero;
        float lat = 5.05f;
        if (_cityNull()) { }
        else
        {
            CityQuery q = City.Data.Query(pos.x, pos.z, City != null ? City.RouteS : 0f);
            lat = q.lateral;
        }
        bool ext = externalModalOverride ?? (GameMenuController.IsCityPaused || _it.ShopOpen || _it.JournalOpen || _it.PhotoMode);
        return new SessionSnapshot
        {
            RouteS = City != null ? City.RouteS : 0f,
            Lateral = lat,
            SpeedKmh = _rider != null ? _rider.SpeedKmh : 0f,
            ForwardDotTangent = ForwardDotRouteTangent(),
            Wallet = _it != null ? _it.Wallet : 50,
            Mood = _it != null ? _it.Mood : 74,
            Battery = _rider != null ? _rider.BatteryPercent : 100f,
            ClockSec = _it != null ? _it.ClockSec : 18f * 3600f + 20f * 60f,
            Chronicle = _it != null ? _it.Chronicle : new List<string>(),
            ModalBlockedExternal = ext || SuppressEncounterTriggers,
            AutoEventsEnabled = AutoEventsEnabled
        };
    }

    public bool TriggerEvent(string eventId)
    {
        if (!ConfigLoaded || Session == null) return false;
        bool ok = Session.TriggerEventByIdWithOutcomes(eventId, "explicit-trigger", BuildSnapshot(true), out List<MainlineOutcomeResult> immediate);
        PlayNewPresentationAudio();
        for (int i = 0; i < immediate.Count; i++) ApplyOutcomeAndAudio(immediate[i]);
        if (_it != null) _it.SetEncounterModalOpen(Session.ChoiceModalOpen);
        if (Session.WeatherDirty)
        {
            if (_rider != null) _rider.SetEnvironmentWetness(CurrentWetnessFactor());
            if (City != null) City.ApplyAtmosphere();
            Session.ClearWeatherDirty();
        }
        return ok;
    }

    public bool ChooseActiveOption(int optionIndex)
    {
        if (!ConfigLoaded || Session == null || _it == null) return false;
        string evBefore = Session.ActiveEventId ?? "";
        bool ok = Session.ChooseActiveOption(optionIndex, BuildSnapshot(true), out MainlineOutcomeResult r, false);
        Debug.Log("[MainlineChoice] event=" + evBefore + " index=" + optionIndex + " ok=" + (ok ? "1" : "0") + " modalAfter=" + (Session.ChoiceModalOpen ? "1" : "0"));
        if (ok)
        {
            ApplyOutcomeAndAudio(r);
            _it.SetEncounterModalOpen(Session.ChoiceModalOpen);
        }
        return ok;
    }

    /// <summary>W4 / ES-003 微应对公共入口（键盘 1–3、CityHud 按钮、包内探针共用）。
    /// 非模态即时反馈：不打开选择弹窗、不改数值后果与横幅生命周期。</summary>
    public bool OfferMicroResponse(int microIndex)
    {
        if (!ConfigLoaded || Session == null || _it == null) return false;
        if (_it.IsModalOpen || _it.RideComplete || GameMenuController.IsCityPaused) return false;
        MicroResponseResult mr;
        bool ok = Session.OfferActiveMicroResponse(microIndex, out mr);
        if (!ok || mr == null) return false;

        string sfx = mr.SfxFeedback ?? string.Empty;
        bool wantHorn = mr.Action.Contains("鸣笛") || sfx.IndexOf("horn", StringComparison.OrdinalIgnoreCase) >= 0;
        AudioDirector ad = AudioDirector.Instance;
        if (ad != null)
        {
            if (wantHorn) ad.Horn();
            else ad.UiConfirm();
        }
        Debug.Log("[MicroResponse] event=" + mr.EventId + " id=" + mr.MicroId + " action=" + mr.Action
            + " monologue=\"" + mr.FeedbackText + "\" horn=" + wantHorn + " outcomeDelta=0");
        return true;
    }

    public int StepSimulationForTest(float seconds, float stepSec, bool autoAnswerChoices)
    {
        if (!ConfigLoaded || Session == null) return 0;
        float dt = stepSec > 0f && stepSec <= 0.5f ? stepSec : 0.1f;
        int steps = Mathf.Clamp(Mathf.RoundToInt(seconds / dt), 1, 40000);
        int resolvedCount = 0;
        bool prevSuppress = SuppressEncounterTriggers;
        // 快速步进测试：显式调用者需要观察自动调度触发，临时不屏蔽触发，但仍尊重外部模态与暂停
        SuppressEncounterTriggers = false;
        for (int i = 0; i < steps; i++)
        {
            if (_it != null && (_it.ShopOpen || _it.JournalOpen || _it.PhotoMode)) break;
            List<MainlineOutcomeResult> imm = Session.Tick(dt, BuildSnapshot(false));
            for (int j = 0; j < imm.Count; j++)
            {
                ApplyOutcomeAndAudio(imm[j]);
                resolvedCount++;
            }
            if (Session.ChoiceModalOpen && autoAnswerChoices)
            {
                MainlineOutcomeResult r;
                SessionSnapshot snap = BuildSnapshot(false);
                if (Session.ChooseActiveOption(SafestDefaultChoiceForCurrent(), snap, out r, false))
                {
                    ApplyOutcomeAndAudio(r);
                    resolvedCount++;
                }
                if (_it != null) _it.SetEncounterModalOpen(Session.ChoiceModalOpen);
            }
            else if (_it != null && _it.EncounterModalOpen && !Session.ChoiceModalOpen)
            {
                _it.SetEncounterModalOpen(false);
            }
            if (_it != null && _it.RideComplete) break;
        }
        SuppressEncounterTriggers = prevSuppress;
        if (Session.WeatherDirty)
        {
            if (_rider != null) _rider.SetEnvironmentWetness(CurrentWetnessFactor());
            if (City != null) City.ApplyAtmosphere();
            Session.ClearWeatherDirty();
        }
        return resolvedCount;
    }

    private int SafestDefaultChoiceForCurrent()
    {
        if (Session == null || Session.ActiveEvent == null) return 0;
        string id = Session.ActiveEvent.Id;
        int n = Session.ActiveChoiceCount;
        int dft = 0;
        if (Content != null && Content.DefaultChoice.TryGetValue(id, out int d) && d >= 0 && d < n) dft = d;
        int wallet = _it != null ? _it.Wallet : 50;
        if (wallet < 80 && Content != null && Content.ById.TryGetValue(id, out SessionEventDef ev) && ev != null)
        {
            for (int i = 0; i < ev.Outcomes.Count && i < n; i++)
            {
                OutcomeDef o = ev.Outcomes[i];
                if (o.WalletDelta >= 0 && !o.IsFine) return i;
            }
        }
        return Mathf.Clamp(dft, 0, Mathf.Max(0, n - 1));
    }

    private void ApplyOutcomeAndAudio(MainlineOutcomeResult r)
    {
        if (r == null || _it == null) return;
        _it.ApplyMainlineOutcome(r);
        AudioDirector ad = AudioDirector.Instance;
        if (ad != null)
        {
            ad.Outcome(r.Kind, r.Visual, r.EventId);
            if (r.CrashDelta > 0) ad.PlayCrash();
        }
    }

    private void PlayNewPresentationAudio()
    {
        if (Session == null || Session.EventsPresented == _lastPresentedCount) return;
        _lastPresentedCount = Session.EventsPresented;
        AudioDirector ad = AudioDirector.Instance;
        if (ad != null && !string.IsNullOrEmpty(Session.ActiveEventId)) ad.PlayEventCue(Session.ActiveEventId);
    }

    // ------------------------------------------------------------
    // 天气视觉（由 CityModeDirector.ApplyAtmosphere 末尾回调叠加，避免 0.5s 基线刷新冲掉雨效）
    // ------------------------------------------------------------

    private float CurrentWetnessFactor()
    {
        if (Session == null) return 1f;
        int idx = ClimateCatalog.WeatherIndex(Session.CurrentWeatherId);
        if (idx < 0 || idx >= ClimateCatalog.WeatherBrakeMul.Length) return 1f;
        return ClimateCatalog.WeatherBrakeMul[idx];
    }

    public void ApplyWeatherVisualState()
    {
        if (Session == null) return;
        string cond = Session.CurrentWeatherId ?? "clear";
        bool isClear = cond == "clear";
        bool heavy = cond == "storm" || cond == "thunder";
        if (!isClear)
        {
            // City 用 ExponentialSquared 雾：暴雨密度拉到 0.011 级才有近中景雨幕感，同时压暗晚霞天空曝光
            RenderSettings.fog = true;
            RenderSettings.fogDensity = heavy ? 0.0115f : 0.0042f;
            RenderSettings.fogColor = cond == "typhoon" ? new Color(0.30f, 0.33f, 0.31f, 1f) : (heavy ? new Color(0.25f, 0.29f, 0.34f, 1f) : new Color(0.32f, 0.37f, 0.43f, 1f));
            if (RenderSettings.skybox != null && RenderSettings.skybox.HasProperty("_Exposure"))
                RenderSettings.skybox.SetFloat("_Exposure", heavy ? 0.18f : 0.34f);
        }
        else if (RenderSettings.skybox != null && RenderSettings.skybox.HasProperty("_Exposure"))
        {
            RenderSettings.skybox.SetFloat("_Exposure", 0.82f); // City 基线曝光
        }

        if (_sun != null && _baseSunIntensity >= 0f)
            _sun.intensity = isClear ? _baseSunIntensity : _baseSunIntensity * (heavy ? 0.40f : 0.65f);

        UpdateRainParticles(cond, isClear);
    }

    private void EnsureRainSystem()
    {
        if (_rainPs != null) return;
        var go = new GameObject("City_RainParticles");
        go.transform.SetParent(transform, false);
        _rainPs = go.AddComponent<ParticleSystem>();
        var main = _rainPs.main;
        main.loop = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.78f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(20f);
        main.gravityModifier = new ParticleSystem.MinMaxCurve(0.35f);
        // VerticalBillboard 配合 3D 尺寸做 0.9cm × 25cm 细雨丝；生成盒在镜头前方上方，杜绝粒子贴脸放大成白布条
        main.startSize3D = true;
        main.startSizeX = new ParticleSystem.MinMaxCurve(0.009f);
        main.startSizeY = new ParticleSystem.MinMaxCurve(0.25f);
        main.startSizeZ = new ParticleSystem.MinMaxCurve(0.009f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.80f, 0.87f, 0.98f, 0.34f));
        main.maxParticles = 2600;
        main.playOnAwake = false;

        var emission = _rainPs.emission;
        emission.enabled = true;
        emission.rateOverTime = new ParticleSystem.MinMaxCurve(0f);

        var shape = _rainPs.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(22f, 1f, 22f);
        go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

        Shader sh = Shader.Find("Sprites/Default");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null) sh = Shader.Find("Particles/Standard Unlit");
        _rainShaderName = sh != null ? sh.name : "missing";
        _rainMat = new Material(sh != null ? sh : Shader.Find("Universal Render Pipeline/Unlit"));
        _rainMat.name = "CityRain_Streak_Mat";
        // Sprites/Default 会相乘 startColor.a 与 material.color.a：材质必须保持 alpha=1，否则有效 alpha 只有 0.2 看不见雨丝
        _rainMat.color = new Color(1f, 1f, 1f, 1f);

        _rainRenderer = go.GetComponent<ParticleSystemRenderer>();
        _rainRenderer.sharedMaterial = _rainMat;
        _rainRenderer.renderMode = ParticleSystemRenderMode.VerticalBillboard;
        _rainRenderer.lengthScale = 1f;
        _rainRenderer.velocityScale = 0f;
        _rainRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _rainRenderer.receiveShadows = false;
        _rainPs.Play();
    }

    private void UpdateRainParticles(string cond, bool isClear)
    {
        EnsureRainSystem();
        if (_rainPs == null) return;
        var emission = _rainPs.emission;
        if (isClear)
        {
            emission.rateOverTime = new ParticleSystem.MinMaxCurve(0f);
            return;
        }
        int idx = ClimateCatalog.WeatherIndex(cond);
        float rain = idx >= 0 && idx < ClimateCatalog.WeatherRain.Length ? ClimateCatalog.WeatherRain[idx] : 0.6f;
        emission.rateOverTime = new ParticleSystem.MinMaxCurve(Mathf.Max(600f, rain * 2600f));
    }

    public string RainDebugInfo()
    {
        return "ps=" + (_rainPs != null) + ",playing=" + (_rainPs != null && _rainPs.isPlaying)
            + ",count=" + (_rainPs != null ? _rainPs.particleCount : 0) + ",shader=" + _rainShaderName;
    }

    private static Light FindDirectionalSun()
    {
        Light[] lights = FindObjectsOfType<Light>();
        for (int i = 0; i < lights.Length; i++)
            if (lights[i].type == LightType.Directional && lights[i].gameObject.activeInHierarchy) return lights[i];
        return null;
    }

    public static EndingDefCore EvaluateEndingFor(CityInteractionDirector it, RiderController rider, out string subText)
    {
        subText = string.Empty;
        if (it == null) return null;
        if (Instance != null && Instance.ConfigLoaded && Instance.Session != null)
        {
            return Instance.Session.ComputeEnding(Instance.BuildSnapshot(true), it.Fines, it.Crashes, out subText);
        }

        // 无 Mainline 实例时的兜底：仍严格走同一 Rules/endings.json 7 结局表，绝不退回旧 3 结局硬编码
        if (_cachedEndingsFallback == null)
        {
            try
            {
                string json = null;
                TextAsset ta = Resources.Load<TextAsset>("ConfigBundle");
                if (ta != null && ConfigBundle.TryParse(ta.text, out Dictionary<string, string> dict, out string _) && dict != null)
                    dict.TryGetValue(EndingRuleSetCore.BundleKey, out json);
                if (json == null && Application.isEditor)
                {
                    string p = Path.Combine(Application.dataPath, "Config/Rules/endings.json");
                    if (File.Exists(p)) json = File.ReadAllText(p);
                }
                if (json != null) _cachedEndingsFallback = EndingRuleSetCore.Parse(json);
            }
            catch (Exception e) { Debug.LogWarning("[CityMainline] 兜底结局表读取失败：" + e.Message); }
        }

        var input = new EndingInputCore
        {
            Crashes = it.Crashes,
            Fines = it.Fines,
            Battery = rider != null ? Mathf.RoundToInt(rider.BatteryPercent) : 100,
            Wallet = it.Wallet,
            Status = it.Mood,
            ClockMinutes = Mathf.RoundToInt(it.ClockSec / 60f),
            Chronicle = it.Chronicle
        };
        return EndingEvaluatorCore.Evaluate(_cachedEndingsFallback, input, out subText);
    }

    public static Dictionary<string, string> LoadRawConfigTexts(out string sourceMode)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        bool fromBundle = false;
        TextAsset ta = Resources.Load<TextAsset>("ConfigBundle");
        if (ta != null && ConfigBundle.TryParse(ta.text, out Dictionary<string, string> parsed, out string _) && parsed != null)
        {
            foreach (var kv in parsed) texts[kv.Key] = kv.Value;
            fromBundle = true;
        }

        int diskOverrides = 0;
        string cfgDir = Path.Combine(Application.dataPath, "Config");
        // 编辑器下永远以 Assets/Config 磁盘最新 JSON 覆盖 bundle（防止改了 JSON 忘记打包 bundle 造成假结果）
        if (Application.isEditor && Directory.Exists(cfgDir))
        {
            string[] files = Directory.GetFiles(cfgDir, "*.json", SearchOption.AllDirectories);
            for (int i = 0; i < files.Length; i++)
            {
                string key = files[i].Substring(cfgDir.Length).TrimStart('\\', '/').Replace('\\', '/');
                texts[key] = File.ReadAllText(files[i]);
                diskOverrides++;
            }
        }
        sourceMode = fromBundle ? (diskOverrides > 0 ? ("bundle+editorDisk(" + diskOverrides + ")") : "bundle") : ("diskOnlyOrNonBundleKeys=" + texts.Count);
        return texts;
    }
}
