using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// 气候状态（同步 Web 成品线 climate.js 的口径）：四季 × 五时段 × 七种天气。
/// 数值来源：web/play/src/climate.js 的 SEASONS / TIMES / CONDITIONS / applyCondition / applySeason。
/// Windows 端只映射到现有 URP 光照与雾、湿路叠加层与骑手湿滑系数；
/// 天空材质混合 / 路缘反光 / 窗灯强度等 Web 着色器项不在 v1 范围（记入对齐清单后续批次）。
/// </summary>
public enum ClimateSeason { Spring, Summer, Autumn, Winter }
public enum ClimateTimeSlot { Day, Golden, Blue, Night, Late }
public enum ClimateWeather { Clear, Cloudy, LightRain, Storm, Thunder, Typhoon, Humid }

public static class ClimateCatalog
{
    public static readonly string[] SeasonIds = { "spring", "summer", "autumn", "winter" };
    public static readonly string[] SeasonLabels = { "春", "夏", "秋", "冬" };
    public static readonly string[] SeasonDescs = { "回南天 · 木棉与簕杜鹃", "午后雷阵雨 · 凤凰木", "通透晴空 · 落羽杉与簕杜鹃", "湿冷海风 · 冬夜打边炉" };
    /// <summary>Web applySeason 的 foliageTint（树冠乘色）。</summary>
    public static readonly string[] SeasonFoliageTintHex = { "#e6ffd9", "#d9ffe0", "#ffe2a6", "#cfdce0" };

    public static readonly string[] TimeIds = { "day", "golden", "blue", "night", "late" };
    public static readonly string[] TimeLabels = { "白天", "黄昏", "蓝调", "入夜", "深夜" };
    /// <summary>Web 时钟锚点：15:30 / 17:20 / 18:05 / 19:30 / 22:30。</summary>
    public static readonly float[] TimeClockHours = { 15.5f, 17f + 20f / 60f, 18f + 5f / 60f, 19.5f, 22.5f };
    /// <summary>Windows TimeOfDayProfile 最近的五个关键帧（16:00 / 17:30 / 18:30 / 19:30 / 21:00 深夜）。</summary>
    public static readonly float[] TimeWinHours = { 16f, 17.5f, 18.5f, 19.5f, 21f };

    public static readonly string[] WeatherIds = { "clear", "cloudy", "light-rain", "storm", "thunder", "typhoon", "humid" };
    public static readonly string[] WeatherLabels = { "晴", "阴", "小雨", "暴雨", "雷暴", "台风前", "回南天" };
    /// <summary>CONDITIONS：rain / brakeMul / lightning / wind（原值照搬）。</summary>
    public static readonly float[] WeatherRain = { 0f, 0f, 0.28f, 0.88f, 0.82f, 0.38f, 0.03f };
    public static readonly float[] WeatherBrakeMul = { 1.0f, 1.05f, 1.2f, 1.4f, 1.4f, 1.25f, 1.15f };
    public static readonly bool[] WeatherLightning = { false, false, false, true, true, false, false };
    public static readonly float[] WeatherWind = { 0.08f, 0.12f, 0.12f, 0.24f, 0.28f, 0.62f, 0.05f };
    /// <summary>路面湿滑 0–1（Web applyCondition 的 wetness：阴 ≥0.2、小雨 ≥0.74、暴雨/雷暴 1.0、台风前 ≥0.6、回南天 0.9；晴见 Director 按昼夜取 0.03/0.07）。</summary>
    public static readonly float[] WeatherWetness = { 0.03f, 0.2f, 0.74f, 1.0f, 1.0f, 0.6f, 0.9f };
    /// <summary>对 Windows 主光强度的折算系数：由 Web applyCondition 的 sun.intensity 相对量折算（晴 1.0、阴 ×0.28、小雨 ×0.38/×0.6、暴雨与雷暴压到 ≤3.2/9.4、台风 ×0.4、回南天 ×0.45）。v1 待标定。</summary>
    public static readonly float[] WeatherSunMul = { 1.0f, 0.28f, 0.42f, 0.34f, 0.30f, 0.4f, 0.45f };
    /// <summary>雾密度倍数：由 Web applyCondition 的 fog.density 相对量折算（晴 1、阴 ×1.35+、小雨 ×1.45+、暴雨/雷暴 ×2.5~3.5、台风 ×1.35+、回南天 ×1.8+）。v1 待标定。</summary>
    public static readonly float[] WeatherFogMul = { 1.0f, 1.6f, 2.2f, 3.0f, 3.6f, 2.2f, 3.0f };
    public static readonly string[] WeatherFogHex = { "#9aa7b5", "#9aa7b5", "#5f7184", "#6f8090", "#6f8090", "#7f8f9c", "#a6b3b8" };
    public static readonly float[] WeatherFogMix = { 0f, 0.65f, 0.65f, 0.85f, 0.85f, 0.55f, 0.78f };
    /// <summary>环境光强度倍数（天气压暗环境层；晴 1.0）。v1.1 按探针 meanLum 标定：阴~56、小雨~52、暴雨/雷暴~41、台风前~49、回南天~57。</summary>
    public static readonly float[] WeatherAmbientMul = { 1.0f, 0.93f, 0.90f, 0.78f, 0.77f, 0.85f, 0.88f };
    /// <summary>ColorAdjustments 增量（叠加在当段 TimeOfDay Volume 的 ColorAdjustments 之上；晴全 0 不改原观感）。v1.1 待标定。</summary>
    public static readonly float[] WeatherPostExposureDelta = { 0f, -0.11f, -0.15f, -0.32f, -0.34f, -0.22f, -0.22f };
    public static readonly float[] WeatherContrastDelta = { 0f, -3f, 0f, 2f, 2f, 0f, -4f };
    public static readonly float[] WeatherSaturationDelta = { 0f, -8f, -10f, -14f, -14f, -12f, -18f };
    public static readonly string[] WeatherFilterHex = { "#ffffff", "#e6ecf2", "#dfe7ee", "#d5dde6", "#d5dde6", "#d8e0e8", "#e2e7e8" };

    public static int SeasonIndex(string id) { return Array.IndexOf(SeasonIds, id); }
    public static int TimeIndex(string id) { return Array.IndexOf(TimeIds, id); }
    public static int WeatherIndex(string id) { return Array.IndexOf(WeatherIds, id); }

    public static Color Hex(string hex)
    {
        Color c;
        ColorUtility.TryParseHtmlString(hex, out c);
        return c;
    }

    public static Color SeasonTint(ClimateSeason s) { return Hex(SeasonFoliageTintHex[(int)s]); }

    public static float WetnessFor(ClimateTimeSlot t, ClimateWeather w)
    {
        if (w == ClimateWeather.Clear) return t == ClimateTimeSlot.Day ? 0.03f : 0.07f;
        return WeatherWetness[(int)w];
    }
}

/// <summary>
/// 气候驱动器（P1 · Windows 同步 Web：四季 × 五时段 × 七天气）。
/// 与 TimeOfDayDriver 的关系：时段仍由 TimeOfDayDriver（五关键帧）驱动；
/// 本驱动器在时段结果之上叠加天气修正（主光强度/色温、雾密度/雾色、闪电）、季节树冠染色、
/// 骑手湿滑系数（RiderController.SetWetness）与湿路叠加层湿度（WetRoadLook.SetWetness）。
///
/// 启用方式（opt-in，默认不改变既有 M0 自动跑测口径）：
///   - 启动参数 -climate=season,time,weather（如 -climate=summer,day,storm），大小写不敏感；
///   - 或代码显式 ClimateDirector.Ensure(...)（探针用）。
/// v1 只接入 URP 现有可调项，Web 侧的雨幕粒子 / 体积光 / 窗灯与路缘反光改写留后续批次。
/// </summary>
[DefaultExecutionOrder(200)]
public sealed class ClimateDirector : MonoBehaviour
{
    public const string ArgPrefix = "-climate";

    public static ClimateDirector Instance { get; private set; }

    public ClimateSeason Season { get; private set; }
    public ClimateTimeSlot TimeSlot { get; private set; }
    public ClimateWeather Weather { get; private set; }
    public bool Applied { get; private set; }
    public string LastStatus { get; private set; } = "not-applied";
    public string Label
    {
        get
        {
            return ClimateCatalog.SeasonLabels[(int)Season] + " · " + ClimateCatalog.TimeLabels[(int)TimeSlot]
                   + " · " + ClimateCatalog.WeatherLabels[(int)Weather];
        }
    }

    public float BaseSunIntensity { get; private set; }
    public float BaseFogDensity { get; private set; }
    public float EffectiveSunIntensity { get; private set; }
    public float EffectiveFogDensity { get; private set; }
    public float Wetness { get; private set; }
    public float BrakeMul { get; private set; }
    public bool Lightning { get; private set; }
    public bool FlashActive { get { return _flashLeft > 0f; } }
    public int Flashes { get; private set; }
    public Color FoliageColor { get; private set; }
    public int FoliageMaterials { get; private set; }
    public float RainRate { get; private set; }
    public int RainParticleCount { get { return _rain != null ? _rain.particleCount : 0; } }
    public bool RainActive { get { return _rain != null && _rain.isPlaying && RainRate > 0.001f; } }
    public bool WeatherVolumeActive { get { return _weatherVol != null && _colorAdj != null; } }
    public float EffectivePostExposure { get; private set; }
    /// <summary>闪电衰减包络时长（秒）：0.14s 保证单帧可捕捉峰值又不过度驻留。</summary>
    public const float FlashEnvelopeSec = 0.14f;
    /// <summary>当前实际后处理补曝光值（含闪电屏闪叠加，供包内探针核对峰值补光收敛幅度）。</summary>
    public float CurrentPostExposure { get { return _colorAdj != null ? _colorAdj.postExposure.value : 0f; } }
    /// <summary>P4 闪电屏闪：当前帧补曝光强度 0..1（对应 FlashEnvelopeSec 衰减包络）。</summary>
    public float FlashBoost { get; private set; }
    /// <summary>P4 闪电补光：当前帧 M0_FlashFill 强度（0.85 × 包络，收敛 W-ART-09 过曝）。</summary>
    public float FlashFillIntensity { get; private set; }
    /// <summary>自上次 Apply 以来观察到的最大补曝光包络（探针断言屏闪确实发生过）。</summary>
    public float FlashBoostPeak { get; private set; }
    /// <summary>自上次 Apply 以来观察到的最大补光强度。</summary>
    public float FlashFillPeak { get; private set; }

    private Light _flashFill;
    private TimeOfDayDriver _tod;
    private Light _sun;
    private Color _baseSunColor;
    private Color _baseFogColor;
    private float _baseAmbientIntensity = 1f;
    private Volume _weatherVol;
    private VolumeProfile _weatherProfile;
    private ColorAdjustments _colorAdj;
    private ColorAdjustments _smoothOvAdj; // smooth 档画质覆盖 Volume 的 ColorAdjustments（仅同步闪电屏闪补曝光，不覆盖气候基准）
    private Volume _todVolFrom;
    private Volume _todVolTo;
    private ParticleSystem _rain;
    private Camera _camCache;
    private ParticleSystemRenderer _rainRenderer;
    private float _flashTimer;
    private float _flashLeft;
    private int _flashCount;
    private System.Random _rng;
    private readonly List<Material> _foliageClones = new List<Material>();
    private readonly List<Color> _foliageBaseColors = new List<Color>();

    // ---------------- 自动安装（opt-in） ----------------

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        string v = FindArgValue(ArgPrefix);
        if (string.IsNullOrEmpty(v)) return;
        string[] parts = v.Split(',');
        if (parts.Length != 3)
        {
            Debug.LogWarning("[Climate] 参数格式应为 -climate=season,time,weather（如 -climate=summer,day,storm）");
            return;
        }
        int si = ClimateCatalog.SeasonIndex(parts[0].Trim().ToLowerInvariant());
        int ti = ClimateCatalog.TimeIndex(parts[1].Trim().ToLowerInvariant());
        int wi = ClimateCatalog.WeatherIndex(parts[2].Trim().ToLowerInvariant());
        if (si < 0 || ti < 0 || wi < 0)
        {
            Debug.LogWarning("[Climate] 无法识别参数：" + v + "（season=spring|summer|autumn|winter, time=day|golden|blue|night|late, weather=clear|cloudy|light-rain|storm|thunder|typhoon|humid）");
            return;
        }
        Ensure((ClimateSeason)si, (ClimateTimeSlot)ti, (ClimateWeather)wi);
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (Instance == null) return;
        Instance.Apply(Instance.Season, Instance.TimeSlot, Instance.Weather);
    }

    private static string FindArgValue(string prefix)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith(prefix + "=", StringComparison.OrdinalIgnoreCase))
                return args[i].Substring(prefix.Length + 1);
        }
        return null;
    }

    /// <summary>显式安装（探针 / 运行时集成用）。</summary>
    public static ClimateDirector Ensure(ClimateSeason season, ClimateTimeSlot time, ClimateWeather weather)
    {
        ClimateDirector d = Instance != null ? Instance : FindObjectOfType<ClimateDirector>();
        if (d == null)
        {
            GameObject go = new GameObject("M0_ClimateDirector");
            d = go.AddComponent<ClimateDirector>();
        }
        d.Apply(season, time, weather);
        return d;
    }

    private void Awake() { Instance = this; }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ---------------- 应用 ----------------

    public void Apply(ClimateSeason season, ClimateTimeSlot time, ClimateWeather weather)
    {
        Season = season;
        TimeSlot = time;
        Weather = weather;

        _tod = TimeOfDayDriver.Ensure(ClimateCatalog.TimeWinHours[(int)time], false);
        if (_tod == null || !_tod.Applied)
        {
            Applied = false;
            LastStatus = "tod-not-applied";
            Debug.LogWarning("[Climate] TimeOfDayDriver 未就绪，气候未应用");
            return;
        }

        _sun = FindSun();
        BaseSunIntensity = _sun != null ? _sun.intensity : 0f;
        _baseSunColor = _sun != null ? _sun.color : Color.white;
        BaseFogDensity = RenderSettings.fogDensity;
        _baseFogColor = RenderSettings.fogColor;
        _baseAmbientIntensity = RenderSettings.ambientIntensity;

        Wetness = ClimateCatalog.WetnessFor(time, weather);
        BrakeMul = ClimateCatalog.WeatherBrakeMul[(int)weather];
        Lightning = ClimateCatalog.WeatherLightning[(int)weather];

        // 手感：骑手湿滑系数（1.0 / 1.05 / 1.2 / 1.4 …，对应制动距离与横向抓地）
        RiderController[] riders = FindObjectsOfType<RiderController>(true);
        for (int i = 0; i < riders.Length; i++) riders[i].SetWetness(BrakeMul);

        // 湿路叠加层湿度（若当前流程安装了 WetRoadLook）
        if (WetRoadLook.Instance != null) WetRoadLook.Instance.SetWetness(Wetness);

        // 季节：树冠染色（只克隆 M0Art_Foliage* 两种材质，不改资产）
        ApplySeasonTint(season);

        // v1.1：天气调色 Volume（叠加在时段 ColorAdjustments 之上）与雨幕粒子
        EnsureWeatherVolume();
        EnsureRain();
        EnsureFlashFill();

        _rng = new System.Random(20261218);
        _flashLeft = 0f;
        _flashCount = 0;
        _flashTimer = Lightning ? 0.12f : 0f;
        FlashBoost = 0f; FlashFillIntensity = 0f; FlashBoostPeak = 0f; FlashFillPeak = 0f;
        if (_flashFill != null) { _flashFill.enabled = false; _flashFill.intensity = 0f; }

        Applied = true;
        LastStatus = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "applied(season={0}, time={1}, weather={2}, hour={3:F2}, wetness={4:F2}, brakeMul={5:F2}, lightning={6}, label={7})",
            ClimateCatalog.SeasonIds[(int)season], ClimateCatalog.TimeIds[(int)time], ClimateCatalog.WeatherIds[(int)weather],
            _tod.Hour, Wetness, BrakeMul, Lightning, Label);
        Debug.Log("[Climate] " + LastStatus);
        ApplyWeather();

        // P4 气候特效（季节粒子 + 彩虹）：随气候一起安装/切换；不带 -climate 时不会走到这里
        ClimateFxDirector fx = ClimateFxDirector.Ensure();
        if (fx != null) fx.Apply(season, time, weather);
    }

    private static Light FindSun()
    {
        Light[] lights = FindObjectsOfType<Light>(true);
        Light brightest = null;
        for (int i = 0; i < lights.Length; i++)
        {
            Light l = lights[i];
            if (l == null || l.type != LightType.Directional) continue;
            if (l.gameObject.name.IndexOf("Sun", StringComparison.OrdinalIgnoreCase) >= 0) return l;
            if (brightest == null || l.intensity > brightest.intensity) brightest = l;
        }
        return brightest;
    }

    private void ApplySeasonTint(ClimateSeason season)
    {
        Color tint = ClimateCatalog.SeasonTint(season);
        if (_foliageClones.Count == 0)
        {
            MeshRenderer[] all = FindObjectsOfType<MeshRenderer>(true);
            Dictionary<Material, Material> map = new Dictionary<Material, Material>();
            for (int i = 0; i < all.Length; i++)
            {
                Material[] mats = all[i].sharedMaterials;
                bool changed = false;
                for (int j = 0; j < mats.Length; j++)
                {
                    Material m = mats[j];
                    if (m == null) continue;
                    if (m.name.IndexOf("M0Art_Foliage", StringComparison.Ordinal) < 0) continue;
                    Material clone;
                    if (!map.TryGetValue(m, out clone))
                    {
                        clone = new Material(m);
                        clone.name = m.name + "_Season";
                        clone.enableInstancing = GpuInstancingPolicy.Enabled;
                        map[m] = clone;
                        _foliageClones.Add(clone);
                        _foliageBaseColors.Add(m.color);
                    }
                    mats[j] = clone;
                    changed = true;
                }
                if (changed) all[i].sharedMaterials = mats;
            }
        }
        for (int i = 0; i < _foliageClones.Count; i++)
        {
            Color c = _foliageBaseColors[i] * tint;
            c.a = 1f;
            _foliageClones[i].color = c;
            FoliageColor = c;
        }
        FoliageMaterials = _foliageClones.Count;
    }

    private void LateUpdate()
    {
        if (!Applied) return;
        float dt = Time.deltaTime;
        if (Lightning)
        {
            _flashTimer -= dt;
            if (_flashTimer <= 0f)
            {
                TriggerLightningFlash();
            }
        }
        if (_flashLeft > 0f)
        {
            _flashLeft -= dt;
            if (_flashLeft < 0f) _flashLeft = 0f;
        }
        if (_rain != null)
        {
            if (_camCache == null) _camCache = Camera.main;
            if (_camCache != null) _rain.transform.position = _camCache.transform.position;
        }
        ApplyWeather();
        if (Environment.GetEnvironmentVariable("SZDQ_AMBIENT_FIX") == "1")
        {
            // 诊断 A/B 开关（默认关闭）：高程三向渐变环境光 + 补光强制逐像素，验证阴面/下表面近零 SH 或逐物体灯槽挤出假设
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.48f, 0.50f, 0.56f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.40f, 0.39f, 0.42f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.26f, 0.25f, 0.27f, 1f);
            GameObject flGo = GameObject.Find("City_FillLight");
            Light flL = flGo != null ? flGo.GetComponent<Light>() : null;
            if (flL != null) flL.renderMode = LightRenderMode.ForcePixel;
        }
    }

    private void ApplyWeather()
    {
        int wi = (int)Weather;
        float sunMul = ClimateCatalog.WeatherSunMul[wi];
        if (_sun != null)
        {
            float intensity = BaseSunIntensity * sunMul;
            Color c = _baseSunColor;
            if (Weather == ClimateWeather.Cloudy) c = Color.Lerp(_baseSunColor, ClimateCatalog.Hex("#dfe7f0"), 0.6f);
            else if (Weather == ClimateWeather.LightRain) c = Color.Lerp(_baseSunColor, ClimateCatalog.Hex("#cfd9e6"), 0.65f);
            else if (Weather == ClimateWeather.Storm || Weather == ClimateWeather.Thunder) c = Color.Lerp(_baseSunColor, ClimateCatalog.Hex("#d0dae6"), 0.8f);
            else if (Weather == ClimateWeather.Typhoon) c = Color.Lerp(_baseSunColor, ClimateCatalog.Hex("#bcc8d6"), 0.5f);
            else if (Weather == ClimateWeather.Humid) c = Color.Lerp(_baseSunColor, ClimateCatalog.Hex("#d9e2e6"), 0.6f);

            float flashSunEnv = _flashLeft > 0f ? Mathf.Clamp01(_flashLeft / FlashEnvelopeSec) : 0f;
            if (flashSunEnv > 0f)
            {
                // 闪电（W-ART-09 收敛）：主光随包络平滑抬升并部分压向冷白，不再硬跳 4.0 常驻整段
                intensity = intensity + 1.45f * flashSunEnv;
                c = Color.Lerp(c, new Color(0.86f, 0.91f, 1.0f), Mathf.Clamp01(0.85f * flashSunEnv));
            }
            _sun.intensity = intensity;
            _sun.color = c;
            EffectiveSunIntensity = intensity;
        }

        RenderSettings.fogDensity = BaseFogDensity * ClimateCatalog.WeatherFogMul[wi];
        RenderSettings.fogColor = Color.Lerp(_baseFogColor, ClimateCatalog.Hex(ClimateCatalog.WeatherFogHex[wi]), ClimateCatalog.WeatherFogMix[wi]);
        EffectiveFogDensity = RenderSettings.fogDensity;

        // 环境光压暗（时段驱动把 ambientIntensity 写在 RenderSettings 上，这里按天气乘倍数）
        RenderSettings.ambientIntensity = _baseAmbientIntensity * ClimateCatalog.WeatherAmbientMul[wi];

        // 闪电屏闪包络（P4/W-ART-09）：0.14 s 内由 1 平滑衰减到 0；补曝光 + 补光都在包络内
        float flashEnv = _flashLeft > 0f ? Mathf.Clamp01(_flashLeft / FlashEnvelopeSec) : 0f;
        FlashBoost = flashEnv;
        if (flashEnv > FlashBoostPeak) FlashBoostPeak = flashEnv;
        if (_flashFill != null)
        {
            float fi = 0.85f * flashEnv;
            FlashFillIntensity = fi;
            if (fi > FlashFillPeak) FlashFillPeak = fi;
            _flashFill.enabled = flashEnv > 0.001f;
            _flashFill.intensity = fi;
        }

        // 天气调色：叠加在当段 TimeOfDay Volume 的 ColorAdjustments 之上（晴的增量全 0，不改变原观感）
        if (_colorAdj != null)
        {
            float basePe, baseCt, baseSa;
            Color baseFilter;
            ReadTodColorBase(out basePe, out baseCt, out baseSa, out baseFilter);
            float pe = basePe + ClimateCatalog.WeatherPostExposureDelta[wi];
            _colorAdj.postExposure.value = pe + flashEnv * 0.35f; // W-ART-09 收敛：闪电补曝光峰值 +0.35 EV（原 +1.3 EV 叠加三光源导致整屏泛白）
            // smooth 档画质覆盖 Volume（priority=100）写死 postExposure=-0.10 曾把闪电补曝光完全盖死，屏幕实测亮度比跌到 0.985；
            // 这里让 smooth 覆盖在保留自身 -0.10 曝光补偿基准的前提下跟随闪电包络同步补曝光，保证真实屏幕亮度同步提升。
            if (_smoothOvAdj == null || !_smoothOvAdj.active)
            {
                GameObject ovGo = GameObject.Find("M0_QualityPostOverride");
                Volume ovVol = ovGo != null ? ovGo.GetComponent<Volume>() : null;
                _smoothOvAdj = (ovVol != null && ovVol.sharedProfile != null && ovVol.sharedProfile.TryGet(out ColorAdjustments oca)) ? oca : null;
            }
            if (_smoothOvAdj != null)
                _smoothOvAdj.postExposure.Override(-0.10f + flashEnv * 0.30f);
            _colorAdj.contrast.value = Mathf.Clamp(baseCt + ClimateCatalog.WeatherContrastDelta[wi], -100f, 100f);
            _colorAdj.saturation.value = Mathf.Clamp(baseSa + ClimateCatalog.WeatherSaturationDelta[wi], -100f, 100f);
            Color f = baseFilter * ClimateCatalog.Hex(ClimateCatalog.WeatherFilterHex[wi]);
            f.a = 1f;
            _colorAdj.colorFilter.value = f;
            EffectivePostExposure = pe;
        }

        // 雨幕粒子：雨量 0 则停（回南天 0.03 只是凝结水汽，不落雨条；小雨及以上才发射）
        RainRate = ClimateCatalog.WeatherRain[wi];
        float rainEmit = RainRate >= 0.1f ? RainRate : 0f;
        if (_rain != null)
        {
            var em = _rain.emission;
            em.rateOverTime = rainEmit * 3200f;
            if (rainEmit > 0f) { if (!_rain.isPlaying) _rain.Play(); }
            // 无雨天气：立即清空残留雨滴（StopEmittingAndClear），否则上一场天气的雨条会继续飘落约 0.9s，
            // 探针在切换锚点后 34 帧内截图会把残雨拍进"回南天"等无雨画面。
            else if (_rain.isPlaying || _rain.particleCount > 0)
                _rain.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        Flashes = _flashCount;
    }

    private void EnsureWeatherVolume()
    {
        if (_weatherVol != null) return;
        GameObject go = new GameObject("M0_ClimateVolume");
        _weatherVol = go.AddComponent<Volume>();
        _weatherVol.isGlobal = true;
        _weatherVol.priority = 22f; // 高于时段驱动的 20/21，叠加在其 ColorAdjustments 之上
        _weatherProfile = ScriptableObject.CreateInstance<VolumeProfile>();
        _weatherProfile.name = "M0_ClimateVolumeProfile";
        _weatherVol.sharedProfile = _weatherProfile;
        _colorAdj = _weatherProfile.Add<ColorAdjustments>(true);
    }

    private void ReadTodColorBase(out float postExposure, out float contrast, out float saturation, out Color filter)
    {
        postExposure = 0f; contrast = 0f; saturation = 0f; filter = Color.white;
        if (_todVolFrom == null)
        {
            GameObject g = GameObject.Find("M0_TimeOfDayVol_From");
            if (g != null) _todVolFrom = g.GetComponent<Volume>();
        }
        if (_todVolTo == null)
        {
            GameObject g = GameObject.Find("M0_TimeOfDayVol_To");
            if (g != null) _todVolTo = g.GetComponent<Volume>();
        }
        float wSum = 0f, pe = 0f, ct = 0f, sa = 0f, r = 0f, gg = 0f, b = 0f;
        AccumulateTodColor(_todVolFrom, ref wSum, ref pe, ref ct, ref sa, ref r, ref gg, ref b);
        AccumulateTodColor(_todVolTo, ref wSum, ref pe, ref ct, ref sa, ref r, ref gg, ref b);
        if (wSum > 0.0001f)
        {
            postExposure = pe / wSum; contrast = ct / wSum; saturation = sa / wSum;
            filter = new Color(r / wSum, gg / wSum, b / wSum, 1f);
        }
    }

    private static void AccumulateTodColor(Volume v, ref float wSum, ref float pe, ref float ct, ref float sa, ref float r, ref float g, ref float b)
    {
        if (v == null || v.sharedProfile == null) return;
        float w = v.weight;
        if (w <= 0.0001f) return;
        ColorAdjustments ca;
        if (!v.sharedProfile.TryGet(out ca)) return;
        pe += ca.postExposure.value * w;
        ct += ca.contrast.value * w;
        sa += ca.saturation.value * w;
        Color f = ca.colorFilter.value;
        r += f.r * w; g += f.g * w; b += f.b * w;
        wSum += w;
    }

    private void EnsureRain()
    {
        if (_rain != null) return;
        GameObject go = new GameObject("M0_ClimateRain");
        go.transform.SetParent(transform, false);
        _rain = go.AddComponent<ParticleSystem>();
        var main = _rain.main;
        main.loop = true;
        main.playOnAwake = false;
        main.startLifetime = 0.9f;
        main.startSpeed = 18f;
        main.startSize = 0.02f; // 宽（Stretch 模式：宽=startSize，长≈startSize*lengthScale=0.48m）
        main.maxParticles = 4000;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startColor = new Color(0.80f, 0.86f, 0.94f, 0.34f);
        main.gravityModifier = 0.02f;
        var em = _rain.emission;
        em.enabled = true;
        em.rateOverTime = 0f;
        var shape = _rain.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        // 注意：shape.rotation=(90,0,0) 把局部 Y 映射到世界 Z、局部 Z 映射到世界 -Y（粒子朝下落）。
        // 所以"水平薄板"要用局部 (X=24, Y=24, Z=0.5)：世界 X=24、Z=24、Y 厚 0.5（v1.1 首版写成 (18,0.1,18) 成了垂直于 Z 的薄幕，全落在相机所在的 z 平面上看不见）。
        shape.scale = new Vector3(24f, 24f, 0.5f);
        shape.position = new Vector3(0f, 9f, 0f);
        shape.rotation = new Vector3(90f, 0f, 0f);
        _rainRenderer = go.GetComponent<ParticleSystemRenderer>();
        _rainRenderer.renderMode = ParticleSystemRenderMode.Stretch;
        _rainRenderer.lengthScale = 24f;
        _rainRenderer.velocityScale = 0.02f;
        Shader sh = Shader.Find("Sprites/Default");
        if (sh != null) _rainRenderer.sharedMaterial = new Material(sh);
        _rainRenderer.shadowCastingMode = ShadowCastingMode.Off;
        _rainRenderer.receiveShadows = false;
        _rain.Stop();
        Debug.Log("[Climate] rain system ready; shader=" + (sh != null ? sh.name : "null"));
    }

    /// <summary>P4 闪电补光：一盏无阴影的方向光，只在闪电气（0.10 s 包络）内启用，强度 2.4×包络。</summary>
    /// <summary>立即触发一次闪电闪白包络（天气自动闪电与显式调用共用同一出口）。</summary>
    public void TriggerLightningFlash()
    {
        if (_tod == null || !Applied)
        {
            Apply(Season, TimeSlot, ClimateWeather.Thunder);
            if (!Applied) return;
        }
        if (!Lightning)
        {
            Apply(Season, TimeSlot, ClimateWeather.Thunder);
            if (!Applied) return;
        }
        if (_rng == null) _rng = new System.Random(20261218);
        _flashLeft = FlashEnvelopeSec;
        _flashCount++;
        _flashTimer = 4.0f + (float)_rng.NextDouble() * 5.0f;
        ApplyWeather();
    }

    /// <summary>重排下一次自动闪电倒计时并清空当前闪白（运行时排程与确定性取证基线均可调用）。</summary>
    public void ScheduleNextLightning(float delaySeconds)
    {
        _flashLeft = 0f;
        _flashTimer = Mathf.Max(0.2f, delaySeconds);
        if (_rng == null) _rng = new System.Random(20261218);
        ApplyWeather();
    }

    private void EnsureFlashFill()
    {
        if (_flashFill != null) return;
        GameObject go = new GameObject("M0_FlashFill");
        go.transform.SetParent(transform, false);
        go.transform.rotation = Quaternion.Euler(52f, -28f, 0f);
        _flashFill = go.AddComponent<Light>();
        _flashFill.type = LightType.Directional;
        _flashFill.color = new Color(0.84f, 0.90f, 1.0f);
        _flashFill.intensity = 0f;
        _flashFill.shadows = LightShadows.None;
        _flashFill.enabled = false;
    }
}