using System;
using System.Collections.Generic;
using UnityEngine;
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

    private TimeOfDayDriver _tod;
    private Light _sun;
    private Color _baseSunColor;
    private Color _baseFogColor;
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

        _rng = new System.Random(20261218);
        _flashLeft = 0f;
        _flashCount = 0;
        _flashTimer = Lightning ? 0.12f : 0f;

        Applied = true;
        LastStatus = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "applied(season={0}, time={1}, weather={2}, hour={3:F2}, wetness={4:F2}, brakeMul={5:F2}, lightning={6}, label={7})",
            ClimateCatalog.SeasonIds[(int)season], ClimateCatalog.TimeIds[(int)time], ClimateCatalog.WeatherIds[(int)weather],
            _tod.Hour, Wetness, BrakeMul, Lightning, Label);
        Debug.Log("[Climate] " + LastStatus);
        ApplyWeather();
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
                        clone.enableInstancing = true;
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
        if (Lightning)
        {
            float dt = Time.deltaTime;
            _flashTimer -= dt;
            if (_flashTimer <= 0f)
            {
                _flashLeft = 0.10f;
                _flashCount++;
                _flashTimer = 4.0f + (float)_rng.NextDouble() * 5.0f;
            }
            if (_flashLeft > 0f) _flashLeft -= dt;
        }
        ApplyWeather();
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

            if (_flashLeft > 0f)
            {
                // 闪电：短促提亮主光并压向冷白
                intensity = Mathf.Max(intensity, 2.4f) + 1.6f;
                c = new Color(0.86f, 0.91f, 1.0f);
            }
            _sun.intensity = intensity;
            _sun.color = c;
            EffectiveSunIntensity = intensity;
        }

        RenderSettings.fogDensity = BaseFogDensity * ClimateCatalog.WeatherFogMul[wi];
        RenderSettings.fogColor = Color.Lerp(_baseFogColor, ClimateCatalog.Hex(ClimateCatalog.WeatherFogHex[wi]), ClimateCatalog.WeatherFogMix[wi]);
        EffectiveFogDensity = RenderSettings.fogDensity;
        Flashes = _flashCount;
    }
}