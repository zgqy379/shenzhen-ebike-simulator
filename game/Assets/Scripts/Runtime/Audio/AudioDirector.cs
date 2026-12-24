using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

/// <summary>
/// P5 五层音频（Windows 端对齐 Web web/play/src/audio.js）：
///   五条总线：music 0.82 / amb 0.90 / veh 0.92 / sfx 0.95 / ui 0.90，主增益 0.85（全局静音走 M0Sfx 的 M 键 AudioListener.volume）。
///   配乐 4 轨（musicMain/musicTension/musicRhythm/musicRelease）按路段/阶段/事件紧张度/暂停/拍照权重做 0.35 s 指数平滑；
///   环境 11 路（bedCity … ambVillage）按路段 + 雨量遮挡（S4 骑楼 0.62 / S1 楼宇 0.78）+ 暂停/拍照压低做 0.45 s 指数平滑；
///   一次性层：事件 cue 表（43 个事件 id → 48 项清单里的 clip，含 gain/delay/pan/bus）、UI 4 音、载具边沿 3 音（加速/刹车/转向）、
///   喇叭（H 键，0.22 s 冷却）、碰撞/摔倒、outcome/sting；
///   雷声：雨量 >0.55 时 12 s 首冷却后 16–38 s 随机播 thunder1/2（0.42 增益，声像 ±0.6），闪电瞬间 ThunderStrike()（0.45 增益，最小间隔 2.5 s，amb 总线，P5.1 听感返工）。
///   P5.1：AudioMasterGuard 挂在 AudioListener（主总线前馈压缩限幅），诊断见 MasterGuard* 属性。
/// 素材：Resources/Audio/Play/&lt;file&gt;（48 项 Ogg Vorbis，由 tools/export_win_audio.py 从 web/play/audio/*.ogg(Opus) 原样转码），
///       清单 Config/Audio/play_audio_manifest.json（随 ConfigBundle 进包）。
/// 连续电机声继续由 MotorSound.cs 物理合成负责（P0 已验证）；清单里的 motor_ride.ogg 作废层素材随包加载但不参与混音，见规划文档边界说明。
/// 自动安装：打包版默认开启（-p5-audio-off 关闭）；编辑器只在带 -p5-audio 时安装，避免影响既有探针。
/// 安装时接管旧 AmbientSoundscape（停用并销毁），不叠加两套常驻环境声。
/// 与 Web 差异（如实记录）：Web Audio 的合成混响发送（music .15/sfx .11/ui .14/veh .04）与压缩器在 Unity 无原生等价物，本包不做；
///   环境雨噪合成层（rainNoise）由 ambHeavyRain.ogg 承担；事件结束后 activeEventId 由 5 s 持有窗口自动释放（Windows 事件 UI 无独立关闭回调）。
/// </summary>
[DefaultExecutionOrder(-44)]
public sealed class AudioDirector : MonoBehaviour
{
    public const string OptOutFlag = "-p5-audio-off";
    public const string ProbeFlag = "-p5-audio";
    public const float MasterLevel = 0.85f;
    public const float MusicBusLevel = 0.82f;
    public const float AmbBusLevel = 0.90f;
    public const float VehBusLevel = 0.92f;
    public const float SfxBusLevel = 0.95f;
    public const float UiBusLevel = 0.90f;
    public const float LayerGainScale = 0.92f;
    public const float MusicSmoothTau = 0.35f;
    public const float AmbSmoothTau = 0.45f;
    public const float ChainSmoothTau = 0.12f;
    public const float EventHoldSeconds = 5.0f;
    public const float ThunderInitialCooldown = 12.0f;
    public const float RainThunderThreshold = 0.55f;
    public const uint RngSeed = 0x51ee7c0du;
    public const int SfxPoolSize = 16;

    public static readonly string[] LayerKeys = { "musicMain", "musicTension", "musicRhythm", "musicRelease" };
    public static readonly string[] LayerNames = { "main", "tension", "rhythm", "release" };
    public static readonly string[] AmbKeys =
    {
        "bedCity", "bedTraffic", "bedAc", "ambMainRoad", "ambNightStreet", "ambHeavyRain",
        "ambBridge", "ambConstruction", "ambOffice", "ambMarket", "ambVillage"
    };

    public static bool Enabled = true;
    public static bool AutoInstallSuppressed = false;
    public static AudioDirector Instance { get; private set; }

    public sealed class Cue
    {
        public string Name;
        public float Gain;
        public float Delay;
        public float Pan;
        public string Bus;
    }

    private struct PendingShot
    {
        public string Name;
        public float Gain;
        public float Rate;
        public float Pan;
        public string Bus;
        public float At;
    }

    private static readonly Dictionary<string, Cue[]> CueTable = BuildCueTable();
    private static readonly Dictionary<string, string> VisualSfx = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        { "rain", "evW01RainSurge" }, { "splash", "evA05Splash" }, { "golden", "evF01Sunset" },
        { "lights", "evF02LightsShow" }, { "police", "evR02Stop" }, { "drone", "evR01Drone" }
    };

    // ---------------- 对外状态（探针 / 验收 / HUD 可读） ----------------
    public bool externalStateAutoSync = true;

    public string InstalledStatus { get; private set; } = "not-installed";
    public string ManifestSource { get; private set; } = "none";
    public int ClipCount { get; private set; }
    public int MissingClipCount { get; private set; }
    public int ErrorCount { get; private set; }
    public string SectionId { get { return _section; } }
    public string Phase { get { return _phase; } }
    public bool Paused { get { return _paused; } }
    public bool PhotoMode { get { return _photo; } }
    public string ActiveEventId { get { return _activeEventId; } }
    public float RainAmount { get { return _rainAmount; } }
    public float Tension { get { return _tension; } }
    public bool MusicOn { get { return _musicOn; } }
    public int SfxCount { get; private set; }
    public string LastSfx { get; private set; } = string.Empty;
    public int CueCount { get; private set; }
    public string LastCueId { get; private set; } = string.Empty;
    public string LastCueSfx { get; private set; } = string.Empty;
    public int ThunderCount { get; private set; }
    public int StrikeCount { get; private set; }
    public string LastThunderName { get; private set; } = string.Empty;
    public float LastThunderPan { get; private set; }
    public int DuckLogCount { get; private set; }
    public string LastDuckLog { get; private set; } = string.Empty;
    public int SectionLogCount { get; private set; }
    public string LastSectionLog { get; private set; } = string.Empty;
    public float[] TargetMusicWeights { get; private set; } = new float[4];
    public float[] TargetAmbienceWeights { get; private set; } = new float[11];
    public float LastCueTag { get; private set; }

    // ---------------- 内部 ----------------
    private AudioPlayManifest _manifest;
    private readonly Dictionary<string, AudioClip> _clipsByKey = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
    private readonly List<AudioClip> _clips = new List<AudioClip>();
    private AudioSource[] _musicSources = new AudioSource[4];
    private AudioSource[] _ambSources = new AudioSource[11];
    private AudioSource _chainSource;
    private readonly List<AudioSource> _pool = new List<AudioSource>();
    private readonly List<PendingShot> _pending = new List<PendingShot>();
    private int _poolCursor;

    private uint _rng;
    private string _section = "S1";
    private string _phase = "playing";
    private bool _paused;
    private bool _photo;
    private string _activeEventId;
    private float _activeEventHoldUntil = -1f;
    private float _rainAmount;
    private float _tension;
    private bool _musicOn = true;
    private float _lastCueAt = -999f;
    private string[] _lastCueSfx = new string[0];
    private float _hornCooldownAt;
    private float _accelCooldownAt;
    private float _brakeCooldownAt;
    private float _turnCooldownAt;
    private float _prevThrottle;
    private float _prevBrake;
    private float _prevSteer;
    private float _thunderCooldown = ThunderInitialCooldown;
    private float _lastThunderStrikeUnscaled = -999f;
    private bool _loggedMasterGuardProcessing;
    private bool _loggedMasterGuardActive;
    public const float ThunderTickGain = 0.42f;
    public const float ThunderStrikeGain = 0.45f;
    public const float ThunderStrikeMinInterval = 2.5f;
    private int _lastFlashes = -1;
    private float _nextBridgeLookupAt;
    private float[] _musicSmoothed = new float[4];
    private float[] _ambSmoothed = new float[11];
    private float _chainSmoothed;
    private RiderController _rider;
    private M0EventRideBridge _bridge;
    private bool _started;

    public static bool HasCommandLineArg(string arg)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], arg, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>五条可调用户总线 ID（顺序固定，供调音 UI 与探针遍历）。</summary>
    public static readonly string[] BusIds = { "music", "amb", "veh", "sfx", "ui" };
    private const string BusGainPrefPrefix = "szdq_busgain_";
    private static readonly Dictionary<string, float> _userBusGains = new Dictionary<string, float>(StringComparer.Ordinal);
    private static bool _busGainsLoaded;

    private static void EnsureBusGainsLoaded()
    {
        if (_busGainsLoaded) return;
        _busGainsLoaded = true;
        for (int i = 0; i < BusIds.Length; i++)
        {
            string b = BusIds[i];
            float v = PlayerPrefs.GetFloat(BusGainPrefPrefix + b, 1f);
            _userBusGains[b] = Mathf.Clamp01(v);
        }
    }

    /// <summary>用户在调音面板为该总线设置的线性倍率（0..1，默认 1，PlayerPrefs 持久化）。</summary>
    public static float GetBusUserGain(string bus)
    {
        EnsureBusGainsLoaded();
        if (string.IsNullOrEmpty(bus)) bus = "sfx";
        float g;
        if (_userBusGains.TryGetValue(bus, out g)) return g;
        return 1f;
    }

    /// <summary>设置用户总线倍率（0..1）并落盘 PlayerPrefs；循环音乐/环境/电机源与后续一次性音效立即按新倍率发声。</summary>
    public static void SetBusUserGain(string bus, float gain01)
    {
        EnsureBusGainsLoaded();
        if (string.IsNullOrEmpty(bus)) bus = "sfx";
        float clamped = Mathf.Clamp(Mathf.Round(gain01 * 100f) / 100f, 0f, 1f);
        _userBusGains[bus] = clamped;
        PlayerPrefs.SetFloat(BusGainPrefPrefix + bus, clamped);
        PlayerPrefs.Save();
        Debug.Log("[Audio] busGain bus=" + bus + " userGain=" + F(clamped, "0.00") + " effectiveBusLevel=" + F(BaseBusLevel(bus) * clamped, "0.000"));
    }

    public static void ResetBusUserGains()
    {
        for (int i = 0; i < BusIds.Length; i++) SetBusUserGain(BusIds[i], 1f);
    }

    public static string BusLabel(string bus)
    {
        switch (bus)
        {
            case "music": return "背景音乐";
            case "amb": return "环境天气";
            case "veh": return "电机载具";
            case "ui": return "界面提示";
            default: return "事件音效";
        }
    }

    public static string BusDescription(string bus)
    {
        switch (bus)
        {
            case "music": return "情绪配乐与主题氛围层";
            case "amb": return "雨声、雷声、街道与车流环境层";
            case "veh": return "电机链条、加速与制动机械声";
            case "ui": return "菜单点击、确认与快门提示音";
            default: return "碰撞、扫码、事件与提醒音效";
        }
    }

    /// <summary>总线最终混音倍率 = 设计基准总线电平 × 用户调音倍率（所有循环源与一次性音效统一经此取值，不重复相乘）。</summary>
    public static float BusLevel(string bus)
    {
        switch (bus)
        {
            case "music": return MusicBusLevel * GetBusUserGain("music");
            case "amb": return AmbBusLevel * GetBusUserGain("amb");
            case "veh": return VehBusLevel * GetBusUserGain("veh");
            case "ui": return UiBusLevel * GetBusUserGain("ui");
            case "sfx": return SfxBusLevel * GetBusUserGain("sfx");
            default: return SfxBusLevel * GetBusUserGain("sfx");
        }
    }

    private static float BaseBusLevel(string bus)
    {
        switch (bus)
        {
            case "music": return MusicBusLevel;
            case "amb": return AmbBusLevel;
            case "veh": return VehBusLevel;
            case "ui": return UiBusLevel;
            case "sfx": return SfxBusLevel;
            default: return SfxBusLevel;
        }
    }

    /// <summary>当前电机循环 AudioSource 实际反推的有效总线增益（扣除速度与平滑器影响，便于包内探针验证正在响的循环真的变了）。</summary>
    public float ChainSmoothedValue { get { return _chainSmoothed; } }
    public float ChainLoopRawVolume { get { return _chainSource != null ? _chainSource.volume : -1f; } }

    public float ChainLoopGainBaseNow
    {
        get { return (_chainSource != null && _chainSmoothed > 0.001f) ? _chainSource.volume / (MasterLevel * _chainSmoothed) : -1f; }
    }

    /// <summary>调音台「试听」：按所选总线播放对应代表音色，播放音量走标准 ProcessPending 的 MasterLevel × BusLevel(bus) 公式。</summary>
    public bool PlayBusPreviewCue(string bus)
    {
        string clipKey;
        switch (bus)
        {
            case "music": clipKey = "music_main_loop"; break;
            case "amb": clipKey = "amb_heavy_rain"; break;
            case "veh": clipKey = "veh_accel"; break;
            case "ui": clipKey = "ui_confirm"; break;
            default: clipKey = "ev_payment_success"; break;
        }
        return PlaySfx(clipKey, 0.85f, 1f, 0f, 0f, bus, false);
    }

    /// <summary>事件 id → 音效条目（43 条，逐项照抄 web/play/src/audio.js EVENT_CUES）。</summary>
    public static IReadOnlyDictionary<string, Cue[]> EventCues { get { return CueTable; } }
    public static IReadOnlyDictionary<string, string> VisualCues { get { return VisualSfx; } }

    public static bool TryGetCue(string eventId, out Cue[] list)
    {
        list = null;
        return !string.IsNullOrEmpty(eventId) && CueTable.TryGetValue(eventId, out list);
    }

    private static Cue C(string name, float gain = 0.7f, float delay = 0f, float pan = 0f, string bus = "sfx")
    {
        Cue cue = new Cue();
        cue.Name = name;
        cue.Gain = gain;
        cue.Delay = delay;
        cue.Pan = pan;
        cue.Bus = bus;
        return cue;
    }

    private static Dictionary<string, Cue[]> BuildCueTable()
    {
        Dictionary<string, Cue[]> t = new Dictionary<string, Cue[]>(StringComparer.Ordinal);
        t["T01"] = new[] { C("evT01RiderPass", 0.72f, 0f, 0.25f) };
        t["T02"] = new[] { C("evT02GroupStart", 0.70f) };
        t["T03"] = new[] { C("evT03Headon", 0.78f, 0f, 0.1f) };
        t["T04"] = new[] { C("evT04ParkedBlock", 0.66f) };
        t["T05"] = new[] { C("evT01RiderPass", 0.50f) };
        t["T06"] = new[] { C("evT04ParkedBlock", 0.52f) };
        t["T07"] = new[] { C("evT04ParkedBlock", 0.52f) };
        t["T08"] = new[] { C("evT04ParkedBlock", 0.55f) };
        t["T09"] = new[] { C("evT01RiderPass", 0.46f, 0f, -0.25f) };
        t["T10"] = new[] { C("evT01RiderPass", 0.60f, 0f, 0.22f) };
        t["R01"] = new[] { C("evR01Drone", 0.68f), C("evMegaphone", 0.50f, 0.55f, -0.1f) };
        t["R02"] = new[] { C("evR02Stop", 0.72f) };
        t["R03"] = new[] { C("evR06Fine", 0.58f) };
        t["R04"] = new[] { C("evR05WrongLane", 0.68f) };
        t["R05"] = new[] { C("evR05WrongLane", 0.68f) };
        t["R06"] = new[] { C("evR05WrongLane", 0.60f) };
        t["R07"] = new[] { C("evR02Stop", 0.50f) };
        t["R08"] = new[] { C("uiConfirm", 0.55f, 0f, 0f, "ui") };
        t["W01"] = new[] { C("evW01RainSurge", 0.76f) };
        t["W02"] = new[] { C("evA05Splash", 0.65f) };
        t["W03"] = new[] { C("evW01RainSurge", 0.50f) };
        t["W06"] = new[] { C("thunder1", 0.62f) };
        t["P01"] = new[] { C("uiClick", 0.48f, 0f, 0f, "ui") };
        t["P02"] = new[] { C("uiConfirm", 0.52f, 0f, 0f, "ui") };
        t["P03"] = new[] { C("uiClick", 0.45f, 0f, 0f, "ui") };
        t["P04"] = new[] { C("uiConfirm", 0.52f, 0f, 0f, "ui") };
        t["P05"] = new[] { C("evBatterySwap", 0.62f) };
        t["P06"] = new[] { C("uiClick", 0.48f, 0f, 0f, "ui") };
        t["P07"] = new[] { C("uiClick", 0.52f, 0f, 0f, "ui") };
        t["P08"] = new[] { C("uiClick", 0.45f, 0f, 0f, "ui") };
        t["P09"] = new[] { C("uiBack", 0.52f, 0f, 0f, "ui") };
        t["P10"] = new[] { C("uiClick", 0.45f, 0f, 0f, "ui") };
        t["A01"] = new[] { C("evGuardrail", 0.62f) };
        t["A02"] = new[] { C("evLostNavigation", 0.60f) };
        t["A03"] = new[] { C("uiBack", 0.52f, 0f, 0f, "ui") };
        t["A04"] = new[] { C("evCollision", 0.65f) };
        t["A06"] = new[] { C("evGuardrail", 0.50f) };
        t["F01"] = new[] { C("evF01Sunset", 0.72f) };
        t["F02"] = new[] { C("evF02LightsShow", 0.72f) };
        t["F03"] = new[] { C("evF01Sunset", 0.60f) };
        t["F04"] = new[] { C("uiClick", 0.48f, 0f, 0f, "ui") };
        t["F05"] = new[] { C("uiConfirm", 0.52f, 0f, 0f, "ui") };
        t["F06"] = new[] { C("evF01Sunset", 0.65f) };
        return t;
    }

    // ---------------- 规则纯函数（与 Web 同口径，供运行时与探针共用） ----------------

    private static float R3(float v, float max)
    {
        float c = Mathf.Clamp(v, 0f, max);
        return (float)Math.Round(c, 3, MidpointRounding.AwayFromZero);
    }

    public static float ReleaseMoodOf(string phase, string section)
    {
        if (phase == "result") return 1f;
        if (phase == "menu") return 0f;
        if (section == "S5") return 0.7f;
        if (section == "S4") return 0.15f;
        return 0f;
    }

    /// <summary>顺序：main / tension / rhythm / release。</summary>
    public static float[] MusicWeights(string phase, string section, bool paused, bool photo, string activeEventId, float tension, float[] buffer = null)
    {
        float duck = paused ? 0.28f : (photo ? 0.5f : 1f);
        float main = 0.68f, tensionW = 0.05f, rhythm = 0.16f, release = 0.04f;
        if (phase == "menu")
        {
            main = 0.56f; tensionW = 0f; rhythm = 0f; release = 0.12f;
        }
        else if (phase == "result")
        {
            main = 0.22f; tensionW = 0f; rhythm = 0f; release = 0.85f;
        }
        else
        {
            switch (section)
            {
                case "S1": main = 0.72f; tensionW = 0.03f; rhythm = 0.10f; release = 0.04f; break;
                case "S2": main = 0.72f; tensionW = 0.06f; rhythm = 0.22f; release = 0.02f; break;
                case "S3": main = 0.68f; tensionW = 0.10f; rhythm = 0.34f; release = 0.02f; break;
                case "S4": main = 0.58f; tensionW = 0.04f; rhythm = 0.55f; release = 0.08f; break;
                case "S5": main = 0.50f; tensionW = 0.03f; rhythm = 0.09f; release = 0.58f; break;
                default: break;
            }
        }
        float tensionBoost = Mathf.Max(tension, !string.IsNullOrEmpty(activeEventId) ? 0.58f : 0f);
        if (tensionBoost > 0.06f && phase == "playing")
        {
            tensionW = Mathf.Max(tensionW, tensionBoost);
            main *= 0.86f;
            rhythm *= 0.85f;
        }
        float rm = ReleaseMoodOf(phase, section);
        if (rm > 0f) release = Mathf.Max(release, rm * 0.78f);
        if (section == "S5" && phase == "playing")
        {
            main = 0.50f; rhythm = 0.09f; tensionW = 0.03f; release = Mathf.Max(release, 0.60f);
        }
        if (phase == "result")
        {
            main = 0.22f; rhythm = 0f; tensionW = 0f; release = 0.85f;
        }
        float[] w = buffer ?? new float[4];
        w[0] = R3(main * duck, 1.2f);
        w[1] = R3(tensionW * duck, 1.2f);
        w[2] = R3(rhythm * duck, 1.2f);
        w[3] = R3(release * duck, 1.2f);
        return w;
    }

    /// <summary>顺序同 AmbKeys：bedCity, bedTraffic, bedAc, ambMainRoad, ambNightStreet, ambHeavyRain, ambBridge, ambConstruction, ambOffice, ambMarket, ambVillage。</summary>
    public static float[] AmbienceWeights(string phase, string section, bool paused, bool photo, float rainAmount, float[] buffer = null)
    {
        float[] w = buffer ?? new float[11];
        if (buffer != null)
        {
            for (int i = 0; i < w.Length; i++) w[i] = 0f; // 复用缓冲：先清零，避免残留上一帧权重
        }
        float rain = Mathf.Clamp(rainAmount, 0f, 1f);
        if (phase == "menu" || phase == "result")
        {
            w[0] = 0.48f; w[1] = 0.20f; w[2] = 0.10f; w[4] = 0.55f; w[3] = 0.25f; w[8] = 0.10f;
        }
        else
        {
            switch (section)
            {
                case "S1":
                    w[0] = 0.46f; w[1] = 0.20f; w[2] = 0.42f; w[8] = 0.72f; w[4] = 0.22f; w[3] = 0.16f;
                    break;
                case "S2":
                    w[0] = 0.46f; w[1] = 0.34f; w[2] = 0.10f; w[3] = 0.70f; w[4] = 0.36f; w[7] = 0.20f; w[8] = 0.12f;
                    break;
                case "S3":
                    w[0] = 0.48f; w[1] = 0.36f; w[2] = 0.05f; w[3] = 0.62f; w[6] = 0.50f; w[7] = 0.32f; w[4] = 0.34f;
                    break;
                case "S4":
                    w[0] = 0.44f; w[1] = 0.18f; w[2] = 0.12f; w[9] = 1.0f; w[4] = 0.30f; w[7] = 0.10f;
                    break;
                case "S5":
                    w[0] = 0.44f; w[1] = 0.16f; w[2] = 0.52f; w[10] = 0.95f; w[4] = 0.22f; w[7] = 0.08f;
                    break;
                default:
                    w[0] = 0.44f; w[4] = 0.35f;
                    break;
            }
        }
        if (rain > 0.02f)
        {
            float rainW = 0.95f * Mathf.Pow(rain, 1.1f);
            if (section == "S4" && phase == "playing") rainW *= 0.62f;
            if (section == "S1" && phase == "playing") rainW *= 0.78f;
            w[5] = rainW;
            w[4] = Mathf.Max(w[4], 0.16f * rain);
            w[1] *= (1f - 0.35f * rain);
            w[3] *= (1f - 0.22f * rain);
        }
        float duck = paused ? 0.30f : (photo ? 0.55f : 1f);
        for (int i = 0; i < w.Length; i++) w[i] = R3(w[i] * duck, 10f);
        return w;
    }

    // ---------------- 自动安装 / 接管旧环境声 ----------------

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (!Enabled || AutoInstallSuppressed) return;
        if (HasCommandLineArg(OptOutFlag)) return;
        if (Application.isEditor && !HasCommandLineArg(ProbeFlag)) return;
        if (FindObjectOfType<RiderController>() == null) return;
        Ensure();
    }

    public static AudioDirector Ensure()
    {
        AudioDirector existing = Instance != null ? Instance : FindObjectOfType<AudioDirector>();
        if (existing != null) return existing;
        // 接管：停掉旧的三层环境声（bed/env/music wav），避免两套常驻音叠加。
        AmbientSoundscape.Enabled = false;
        AmbientSoundscape.AutoInstallSuppressed = true;
        if (AmbientSoundscape.Instance != null) Destroy(AmbientSoundscape.Instance.gameObject);
        GameObject go = new GameObject("[AudioDirector]");
        DontDestroyOnLoad(go);
        AudioDirector director = go.AddComponent<AudioDirector>();
        Debug.Log("[Audio] takeover ambient (old AmbientSoundscape suppressed)");
        return director;
    }

    private void Awake()
    {
        Instance = this;
        AmbientSoundscape.Enabled = false;
        AmbientSoundscape.AutoInstallSuppressed = true;
        Initialize();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private float Rnd()
    {
        _rng = unchecked(_rng + 0x6D2B79F5u);
        uint a = _rng;
        uint t = unchecked((a ^ (a >> 15)) * (1u | a));
        t = unchecked((t + unchecked((t ^ (t >> 7)) * (61u | t))) ^ t);
        return (float)((t ^ (t >> 14)) / 4294967296.0);
    }

    private static string F(float v, string fmt)
    {
        return v.ToString(fmt, CultureInfo.InvariantCulture);
    }

    private void Initialize()
    {
        _rng = RngSeed;
        AudioPlayManifest manifest;
        string status;
        if (!AudioPlayManifest.TryLoad(out manifest, out status))
        {
            ErrorCount++;
            InstalledStatus = "manifest-failed:" + status;
            Debug.LogError("[Audio] " + InstalledStatus);
            return;
        }
        _manifest = manifest;
        ManifestSource = manifest.Source;
        ClipCount = 0;
        MissingClipCount = 0;
        for (int i = 0; i < manifest.Entries.Count; i++)
        {
            AudioPlayEntry e = manifest.Entries[i];
            AudioClip clip = Resources.Load<AudioClip>("Audio/Play/" + e.ClipName);
            _clipsByKey[e.Key] = clip;
            if (!_clipsByKey.ContainsKey(e.ClipName)) _clipsByKey[e.ClipName] = clip;
            if (clip != null)
            {
                _clips.Add(clip);
                ClipCount++;
            }
            else
            {
                MissingClipCount++;
                ErrorCount++;
                Debug.LogWarning("[Audio] 素材缺失：" + e.Key + " → Audio/Play/" + e.ClipName);
            }
        }

        double startAt = AudioSettings.dspTime + 0.15;
        for (int i = 0; i < LayerKeys.Length; i++)
        {
            AudioClip clip;
            _clipsByKey.TryGetValue(LayerKeys[i], out clip);
            AudioSource s = CreateLoop("Audio_Music_" + LayerNames[i], clip, 64);
            _musicSources[i] = s;
            if (s != null) s.PlayScheduled(startAt);
        }
        for (int i = 0; i < AmbKeys.Length; i++)
        {
            // 环境层起始偏移：每个 key 固定抽一次 [0, 时长-0.1)（与 Web mulberry32(0x51ee7c0d) 同序）
            float roll = Rnd();
            AudioClip clip;
            _clipsByKey.TryGetValue(AmbKeys[i], out clip);
            AudioSource s = CreateLoop("Audio_Amb_" + AmbKeys[i], clip, 96);
            _ambSources[i] = s;
            if (s != null)
            {
                float maxOff = Mathf.Max(0.01f, clip.length - 0.1f);
                float offset = Mathf.Clamp(roll * maxOff, 0f, Mathf.Max(0f, clip.length - 0.05f));
                s.time = offset;
                s.PlayScheduled(startAt);
            }
        }
        AudioClip chainClip;
        _clipsByKey.TryGetValue("vehChain", out chainClip);
        _chainSource = CreateLoop("Audio_Veh_chain", chainClip, 128);

        // P5.1 主总线保护（等价 Web DynamicsCompressor + 真峰值保护），挂在 AudioListener 上接管最终混音
        AudioMasterGuard guard = AudioMasterGuard.EnsureAttached();
        Debug.Log("[Audio] masterGuard(attached=" + (guard != null) + ", listener=" + (guard != null ? guard.name : "-")
            + ", thresholdDb=" + F(AudioMasterGuard.ThresholdDb, "F1") + ", ratio=" + F(AudioMasterGuard.Ratio, "F1")
            + ", ceilingDb=" + F(AudioMasterGuard.CeilingDb, "F1") + ")");

        for (int i = 0; i < SfxPoolSize; i++)
        {
            GameObject go = new GameObject("Audio_SfxPool_" + i);
            go.transform.SetParent(transform, false);
            AudioSource s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.loop = false;
            s.spatialBlend = 0f;
            s.volume = 1f;
            s.priority = 128;
            s.dopplerLevel = 0f;
            _pool.Add(s);
        }

        _started = true;
        InstalledStatus = string.Format(CultureInfo.InvariantCulture,
            "installed(clips={0}, missing={1}, music=4, ambience=11, event=23, ui=4, vehicle=6, source={2}, master={3}, phase={4}, section={5})",
            ClipCount, MissingClipCount, ManifestSource, F(MasterLevel, "F2"), _phase, _section);
        Debug.Log("[Audio] " + InstalledStatus);
        RecomputeTargets();
        LogSectionNow();
    }

    private AudioSource CreateLoop(string name, AudioClip clip, int priority)
    {
        if (clip == null) return null;
        GameObject go = new GameObject(name);
        go.transform.SetParent(transform, false);
        AudioSource s = go.AddComponent<AudioSource>();
        s.playOnAwake = false;
        s.loop = true;
        s.spatialBlend = 0f;
        s.volume = 0f;
        s.priority = priority;
        s.dopplerLevel = 0f;
        s.clip = clip;
        return s;
    }

    // ---------------- 诊断读取（探针用） ----------------
    public AudioClip GetClip(string key)
    {
        AudioClip clip;
        return _clipsByKey.TryGetValue(key, out clip) ? clip : null;
    }

    public AudioSource MusicSource(int index)
    {
        return index >= 0 && index < _musicSources.Length ? _musicSources[index] : null;
    }

    public AudioSource AmbienceSource(string key)
    {
        int idx = Array.IndexOf(AmbKeys, key);
        return idx >= 0 ? _ambSources[idx] : null;
    }

    public int MusicPlayingCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < _musicSources.Length; i++) if (_musicSources[i] != null && _musicSources[i].isPlaying) n++;
            return n;
        }
    }

    public int AmbiencePlayingCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < _ambSources.Length; i++) if (_ambSources[i] != null && _ambSources[i].isPlaying) n++;
            return n;
        }
    }

    public bool MasterGuardAttached { get { return AudioMasterGuard.Instance != null; } }
    public bool MasterGuardProcessing { get { AudioMasterGuard g = AudioMasterGuard.Instance; return g != null && g.IsProcessing; } }
    public int MasterGuardProcessedFrames { get { AudioMasterGuard g = AudioMasterGuard.Instance; return g != null ? g.ProcessedFrames : 0; } }
    public float MasterGuardPeakReductionDb { get { AudioMasterGuard g = AudioMasterGuard.Instance; return g != null ? g.PeakReductionDb : 0f; } }
    public float MasterGuardCurrentReductionDb { get { AudioMasterGuard g = AudioMasterGuard.Instance; return g != null ? g.CurrentReductionDb : 0f; } }
    public int PoolCount { get { return _pool.Count; } }
    public int PendingShotCount { get { return _pending.Count; } }
    public uint RngState { get { return _rng; } }

    // ---------------- 状态切换（对齐 Web setter） ----------------

    public void SetSection(string id)
    {
        if (string.IsNullOrEmpty(id) || _section == id) return;
        _section = id;
        RecomputeTargets();
        LogSectionNow();
    }

    private void LogSectionNow()
    {
        float[] mw = TargetMusicWeights;
        SectionLogCount++;
        LastSectionLog = string.Format(CultureInfo.InvariantCulture,
            "section(id={0}, phase={1}, event={2}, tension={3}, music=[main={4},tension={5},rhythm={6},release={7}], ambSum={8}, duck={9})",
            _section, _phase, string.IsNullOrEmpty(_activeEventId) ? "-" : _activeEventId, F(_tension, "F3"),
            F(mw[0], "F3"), F(mw[1], "F3"), F(mw[2], "F3"), F(mw[3], "F3"),
            F(Sum(TargetAmbienceWeights), "F2"), F(CurrentDuck(), "F2"));
        Debug.Log("[Audio] " + LastSectionLog);
    }

    public void SetPhase(string p)
    {
        if (string.IsNullOrEmpty(p) || _phase == p) return;
        _phase = p;
        RecomputeTargets();
        Debug.Log("[Audio] phase(id=" + _phase + ", section=" + _section + ", music=["
            + F(TargetMusicWeights[0], "F3") + "," + F(TargetMusicWeights[1], "F3") + "," + F(TargetMusicWeights[2], "F3") + "," + F(TargetMusicWeights[3], "F3") + "])");
    }

    public void SetPaused(bool b)
    {
        if (_paused == b) return;
        _paused = b;
        RecomputeTargets();
        LogDuck(b ? "paused" : "resumed", b, _photo);
    }

    public void SetPhotoMode(bool b)
    {
        if (_photo == b) return;
        _photo = b;
        RecomputeTargets();
        LogDuck(b ? "photo" : "photo-exit", _paused, b);
    }

    private void LogDuck(string reason, bool paused, bool photo)
    {
        float[] mw = TargetMusicWeights;
        DuckLogCount++;
        LastDuckLog = string.Format(CultureInfo.InvariantCulture,
            "duck(reason={0}, paused={1}, photo={2}, music=[main={3},tension={4},rhythm={5},release={6}], ambSum={7})",
            reason, paused, photo, F(mw[0], "F3"), F(mw[1], "F3"), F(mw[2], "F3"), F(mw[3], "F3"), F(Sum(TargetAmbienceWeights), "F2"));
        Debug.Log("[Audio] " + LastDuckLog);
    }

    private float CurrentDuck()
    {
        return _paused ? 0.28f : (_photo ? 0.5f : 1f);
    }

    private static float Sum(float[] a)
    {
        float s = 0f;
        for (int i = 0; i < a.Length; i++) s += a[i];
        return s;
    }

    public void SetActiveEvent(string id)
    {
        id = string.IsNullOrEmpty(id) ? null : id;
        if (_activeEventId == id) return;
        _activeEventId = id;
        if (id != null) _tension = Mathf.Max(_tension, 0.55f);
        _activeEventHoldUntil = -1f;
        RecomputeTargets();
    }

    public void SetRain(float amount)
    {
        float v = float.IsNaN(amount) ? 0f : Mathf.Clamp(amount, 0f, 1f);
        _rainAmount = v;
        RecomputeTargets();
    }

    public void SetMusic(bool on)
    {
        if (_musicOn == on) return;
        _musicOn = on;
        Debug.Log("[Audio] music(on=" + _musicOn + ")");
    }

    private void RecomputeTargets()
    {
        // 复用目标数组：原来每帧 new float[4]/new float[11] 两次小分配
        MusicWeights(_phase, _section, _paused, _photo, _activeEventId, _tension, TargetMusicWeights);
        AmbienceWeights(_phase, _section, _paused, _photo, _rainAmount, TargetAmbienceWeights);
    }

    // ---------------- 混音目标：外部场景同步 ----------------

    private void SyncFromScene(float now)
    {
        if (!externalStateAutoSync) return;

        SectionDirector sd = SectionDirector.Instance;
        if (sd != null && sd.Active && !string.IsNullOrEmpty(sd.CurrentId) && sd.CurrentId != _section)
        {
            SetSection(sd.CurrentId);
        }

        if (_bridge == null && now >= _nextBridgeLookupAt)
        {
            _bridge = FindObjectOfType<M0EventRideBridge>();
            _nextBridgeLookupAt = now + 1f; // 无 bridge 的场景不再每帧全场景查找
        }
        if (_bridge != null)
        {
            string want = (_bridge.RunFinished || _bridge.SummaryVisible) ? "result" : "playing";
            if (_phase != want) SetPhase(want);
        }

        ClimateDirector cd = ClimateDirector.Instance;
        if (cd != null && cd.Applied)
        {
            float rain = ClimateCatalog.WeatherRain[(int)cd.Weather];
            if (Mathf.Abs(rain - _rainAmount) > 0.0005f) _rainAmount = Mathf.Clamp01(rain);
            if (_lastFlashes < 0) _lastFlashes = cd.Flashes;
            else if (cd.Flashes != _lastFlashes)
            {
                int delta = cd.Flashes - _lastFlashes;
                _lastFlashes = cd.Flashes;
                if (delta > 0) ThunderStrike();
            }
        }
    }

    // ---------------- 每帧更新 ----------------

    private void Update()
    {
        if (!_started) return;
        float dt = Time.unscaledDeltaTime;
        float now = Time.unscaledTime;

        SyncFromScene(now);

        if (!_loggedMasterGuardProcessing && MasterGuardProcessing)
        {
            _loggedMasterGuardProcessing = true;
            Debug.Log("[Audio] masterGuardProcessing(frames=" + MasterGuardProcessedFrames + ", sampleRate=" + AudioSettings.outputSampleRate
                + ", peakReductionDb=" + F(MasterGuardPeakReductionDb, "F2") + ")");
        }
        if (!_loggedMasterGuardActive && MasterGuardProcessing && MasterGuardPeakReductionDb > 0.05f)
        {
            _loggedMasterGuardActive = true;
            Debug.Log("[Audio] masterGuardActive(frames=" + MasterGuardProcessedFrames + ", peakReductionDb=" + F(MasterGuardPeakReductionDb, "F2")
                + ", currentReductionDb=" + F(MasterGuardCurrentReductionDb, "F2") + ")");
        }

        if (!string.IsNullOrEmpty(_activeEventId) && _activeEventHoldUntil > 0f && now >= _activeEventHoldUntil)
        {
            _activeEventId = null;
            _activeEventHoldUntil = -1f;
        }
        if (!string.IsNullOrEmpty(_activeEventId)) _tension = Mathf.Max(_tension, 0.55f);
        else _tension = Mathf.Max(0f, _tension - dt * 0.22f);

        RecomputeTargets();
        float[] mw = TargetMusicWeights;
        float[] aw = TargetAmbienceWeights;

        float km = 1f - Mathf.Exp(-dt / MusicSmoothTau);
        float ka = 1f - Mathf.Exp(-dt / AmbSmoothTau);
        for (int i = 0; i < 4; i++)
        {
            _musicSmoothed[i] = Mathf.Lerp(_musicSmoothed[i], mw[i], km);
            if (_musicSources[i] != null)
            {
                float bus = _musicOn ? BusLevel("music") : 0f;
                _musicSources[i].volume = MasterLevel * bus * _musicSmoothed[i] * LayerGainScale;
            }
        }
        for (int i = 0; i < 11; i++)
        {
            _ambSmoothed[i] = Mathf.Lerp(_ambSmoothed[i], aw[i], ka);
            if (_ambSources[i] != null) _ambSources[i].volume = MasterLevel * BusLevel("amb") * _ambSmoothed[i];
        }

        UpdateChainAndVehicle(now, dt);
        TickThunder(dt);
        ProcessPending(now);
    }

    private void UpdateChainAndVehicle(float now, float dt)
    {
        if (_rider == null) _rider = FindObjectOfType<RiderController>();
        float chainTarget = 0f;
        if (_rider != null)
        {
            float kmh = Mathf.Max(0f, _rider.SpeedKmh);
            bool moving = kmh > 0.2f;
            bool active = _phase == "playing" && !_paused && !_photo;
            bool pushMove = moving && _rider.PushMode && active;
            bool riding = moving && active && !_rider.PushMode;
            if (pushMove) chainTarget = 0.11f * Mathf.Clamp(kmh / 6f, 0f, 1f);
            else if (riding) chainTarget = 0.028f * Mathf.Clamp(kmh / 25f, 0f, 1f);

            float thr = Mathf.Clamp(_rider.Throttle01, 0f, 1f);
            float brk = Mathf.Clamp(_rider.Brake01, 0f, 1f);
            float str = Mathf.Clamp(_rider.autoDrive ? _rider.autoSteer : M0Input.Steer, -1f, 1f);
            if (active && thr > 0.5f && _prevThrottle <= 0.5f && kmh < 7f && now >= _accelCooldownAt)
            {
                _accelCooldownAt = now + 2.0f;
                PlaySfx("vehAccel", 0.62f, 0.95f, 0f, 0f, "veh", false);
            }
            if (active && brk > 0.4f && _prevBrake <= 0.2f && kmh > 3f && now >= _brakeCooldownAt)
            {
                _brakeCooldownAt = now + 1.2f;
                float rate = Mathf.Clamp(1.15f - kmh / 60f, 0.85f, 1.15f);
                PlaySfx("vehBrake", 0.66f, rate, 0f, 0f, "veh", false);
            }
            if (active && Mathf.Abs(str) > 0.6f && Mathf.Abs(_prevSteer) <= 0.35f && kmh > 4f && now >= _turnCooldownAt)
            {
                _turnCooldownAt = now + 2.4f;
                PlaySfx("vehTurn", 0.4f, 1f, str > 0f ? -0.35f : 0.35f, 0f, "veh", false);
            }
            _prevThrottle = thr;
            _prevBrake = brk;
            _prevSteer = str;

            if (_phase == "playing" && !_paused && !_photo && M0Input.HornPressed) Horn();
        }
        _chainSmoothed = Mathf.Lerp(_chainSmoothed, chainTarget, 1f - Mathf.Exp(-dt / ChainSmoothTau));
        if (_chainSource != null) _chainSource.volume = MasterLevel * BusLevel("veh") * _chainSmoothed;
    }

    private void TickThunder(float dt)
    {
        if (_rainAmount > RainThunderThreshold && _phase != "paused" && _phase != "result" && !_paused)
        {
            _thunderCooldown -= Mathf.Min(1f, dt);
            if (_thunderCooldown <= 0f)
            {
                _thunderCooldown = 16f + Rnd() * 22f;
                string name = Rnd() < 0.5f ? "thunder1" : "thunder2";
                float pan = (Rnd() * 2f - 1f) * 0.6f;
                if (PlaySfx(name, ThunderTickGain, 1f, pan, 0f, "sfx", false))
                {
                    ThunderCount++;
                    LastThunderName = name;
                    LastThunderPan = pan;
                    Debug.Log("[Audio] thunder(name=" + name + ", pan=" + F(pan, "F2") + ", rain=" + F(_rainAmount, "F2")
                        + ", next=" + F(_thunderCooldown, "F1") + "s, count=" + ThunderCount + ")");
                }
            }
        }
    }

    /// <summary>探针用：把雷声冷却拨到指定秒数（0 = 下一帧触发）。</summary>
    public void PrimeThunderCooldown(float seconds)
    {
        _thunderCooldown = seconds;
        _lastThunderStrikeUnscaled = -999f;
    }

    public bool ThunderStrike()
    {
        // P5.1：闪电 strike 最小间隔 2.5 s，避免暴雨 64 s 内 12 连击；被节流的 strike 不消耗 RNG，
        // 探针单次调用与 Web 同序（rolls[14],[15] 仍对应本次 name/pan）。
        if (Time.unscaledTime - _lastThunderStrikeUnscaled < ThunderStrikeMinInterval) return false;
        _lastThunderStrikeUnscaled = Time.unscaledTime;
        string name = Rnd() < 0.5f ? "thunder1" : "thunder2";
        float pan = (Rnd() * 2f - 1f) * 0.55f;
        bool ok = PlaySfx(name, ThunderStrikeGain, 1f, pan, 0f, "amb", false);
        if (ok)
        {
            StrikeCount++;
            LastThunderName = name;
            LastThunderPan = pan;
            Debug.Log("[Audio] strike(name=" + name + ", pan=" + F(pan, "F2") + ", strikeCount=" + StrikeCount + ")");
        }
        return ok;
    }

    // ---------------- 一次性音效 ----------------

    public bool PlaySfx(string name, float gain, float rate, float pan, float delay, string bus, bool record)
    {
        if (string.IsNullOrEmpty(name)) return false;
        AudioClip clip;
        if (!_clipsByKey.TryGetValue(name, out clip) || clip == null)
        {
            ErrorCount++;
            return false;
        }
        if (record)
        {
            SfxCount++;
            LastSfx = name;
        }
        PendingShot shot = new PendingShot();
        shot.Name = name;
        shot.Gain = gain;
        shot.Rate = Mathf.Clamp(rate, 0.25f, 4f);
        shot.Pan = Mathf.Clamp(pan, -1f, 1f);
        shot.Bus = string.IsNullOrEmpty(bus) ? "sfx" : bus;
        shot.At = Time.unscaledTime + 0.004f + Mathf.Max(0f, delay);
        _pending.Add(shot);
        return true;
    }

    private void ProcessPending(float now)
    {
        if (_pending.Count == 0) return;
        for (int i = 0; i < _pending.Count; i++)
        {
            PendingShot shot = _pending[i];
            if (now < shot.At) continue;
            AudioClip clip;
            if (_clipsByKey.TryGetValue(shot.Name, out clip) && clip != null && _pool.Count > 0)
            {
                AudioSource s = _pool[_poolCursor % _pool.Count];
                _poolCursor++;
                s.volume = Mathf.Clamp01(MasterLevel * BusLevel(shot.Bus) * shot.Gain);
                s.pitch = shot.Rate;
                s.panStereo = shot.Pan;
                s.PlayOneShot(clip);
            }
            _pending.RemoveAt(i);
            i--;
        }
    }

    public bool UiClick() { return PlaySfx("uiClick", 0.65f, 1f, 0f, 0f, "ui", true); }
    public bool UiConfirm() { return PlaySfx("uiConfirm", 0.85f, 1f, 0f, 0f, "ui", true); }
    public bool UiBack() { return PlaySfx("uiBack", 0.8f, 1f, 0f, 0f, "ui", true); }
    public bool PhotoShutter() { return PlaySfx("photoShutter", 0.9f, 1f, 0f, 0f, "ui", true); }

    public bool Payment()
    {
        if (PlaySfx("evPayment", 0.8f, 1f, 0f, 0f, "sfx", true)) return true;
        return PlaySfx("uiConfirm", 0.85f, 1f, 0f, 0f, "ui", true);
    }

    public bool Splash() { return PlaySfx("evA05Splash", 0.68f, 1f, 0f, 0f, "sfx", true); }
    public bool Drone() { return PlaySfx("evR01Drone", 0.65f, 1f, 0f, 0f, "sfx", true); }

    public bool Horn()
    {
        float now = Time.unscaledTime;
        if (now < _hornCooldownAt) return false;
        _hornCooldownAt = now + 0.22f;
        return PlaySfx("vehHorn", 0.85f, 1f, 0.05f, 0f, "sfx", true);
    }

    public bool PlayCrash(float gain)
    {
        _tension = Mathf.Max(_tension, 0.8f);
        bool a = PlaySfx("evCollision", gain, 1f, 0f, 0f, "sfx", true);
        bool b = PlaySfx("evFall", gain * 0.72f, 1f, 0f, 0.14f, "sfx", true);
        return a || b;
    }

    public void PlayCrash() { PlayCrash(0.85f); }

    public void Sting(string kind)
    {
        if (kind == "good") { UiConfirm(); return; }
        if (kind == "bad") { UiBack(); return; }
        if (kind == "warn") { PlaySfx("uiBack", 0.55f, 1f, 0f, 0f, "ui", true); return; }
        UiClick();
    }

    /// <summary>事件呈现（M0Sfx.PlayEvent 转发入口）：查 EVENT_CUES 播条目，0.5 s 内同 id 去重；同时置 activeEvent 并持有 5 s。</summary>
    public bool PlayEventCue(string eventId)
    {
        Cue[] list;
        if (!TryGetCue(eventId, out list) || list == null || list.Length == 0) return false;
        float now = Time.unscaledTime;
        if (LastCueId == eventId && now - _lastCueAt < 0.5f) return true;
        List<string> names = new List<string>();
        for (int i = 0; i < list.Length; i++)
        {
            Cue item = list[i];
            if (PlaySfx(item.Name, item.Gain, 1f, item.Pan, item.Delay, item.Bus, true)) names.Add(item.Name);
        }
        LastCueId = eventId;
        _lastCueAt = now;
        _lastCueSfx = names.ToArray();
        LastCueSfx = string.Join("+", _lastCueSfx);
        CueCount++;
        _activeEventId = eventId;
        _activeEventHoldUntil = now + EventHoldSeconds;
        _tension = Mathf.Max(_tension, 0.55f);
        RecomputeTargets();
        Debug.Log("[Audio] cue(id=" + eventId + ", items=" + names.Count + ", names=" + LastCueSfx + ", sfxCount=" + SfxCount + ")");
        return names.Count > 0;
    }

    /// <summary>事件结算反馈（对齐 Web outcome）：visual 与 3.5 s 内同事件 cue 重复则跳过；否则按 kind 回落 UI 音。</summary>
    public string Outcome(string kind, string visual, string eventId)
    {
        float now = Time.unscaledTime;
        bool cueRecent = !string.IsNullOrEmpty(eventId) && LastCueId == eventId && now - _lastCueAt < 3.5f;
        if (string.IsNullOrEmpty(kind)) kind = "info";
        if (!string.IsNullOrEmpty(visual))
        {
            string target = visual == "crash" ? "evCollision" : (VisualSfx.ContainsKey(visual) ? VisualSfx[visual] : null);
            if (target != null && cueRecent && Array.IndexOf(_lastCueSfx, target) >= 0) return "cue-duplicate";
            float g = visual == "crash" ? 0.85f : (cueRecent ? 0.55f : 0.78f);
            bool played;
            if (visual == "crash") played = PlayCrash(g);
            else if (target != null) played = PlaySfx(target, g, 1f, 0f, 0f, "sfx", true);
            else played = false;
            if (played) return visual == "crash" ? "evCollision" : target;
            if (kind == "good") UiConfirm(); else if (kind == "bad") UiBack(); else UiClick();
            return "fallback-ui";
        }
        if (kind == "good") { UiConfirm(); return "uiConfirm"; }
        if (kind == "bad") { UiBack(); return "uiBack"; }
        if (kind == "warn") { PlaySfx("uiBack", 0.55f, 1f, 0f, 0f, "ui", true); return "uiBack"; }
        UiClick();
        return "uiClick";
    }
}