using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// 时段连续推进驱动器（W1）：按 TimeOfDayProfile 五关键帧插值驱动
/// 天空盒 / 主光 / 雾 / 环境光 / 后期 Volume（双 Volume 权重交叉淡化）。
///
/// 与 CinematicLook 的关系：CinematicLook 负责材质/窗灯/探针等静态画质层（priority 10 Volume），
/// 本驱动器只接管随时段变化的量（priority 20/21 Volume 覆盖调色），不重复改材质。
///
/// 启用方式（W1 保守策略，默认不改变既有 M0 观感与自动跑测口径）：
///   - 启动参数 -timeofday[=小时]（如 -timeofday=18.5），可加 -timeofday-play 自动推进；
///   - 或代码显式 TimeOfDayDriver.Ensure()（探针用）。
/// 关闭：-timeofday-off 或 Revert()。
/// </summary>
[DefaultExecutionOrder(-30)] // 在 CinematicLook(-40) 之后安装
public sealed class TimeOfDayDriver : MonoBehaviour
{
    public const string ProfileResourcePath = "LookDev/WinTimeOfDay";

    public static TimeOfDayDriver Instance { get; private set; }

    public float Hour { get; private set; } = 17.5f;
    public bool Playing { get; private set; }
    public bool Applied { get; private set; }
    public string LastStatus { get; private set; } = "not-applied";
    public TimeOfDayProfile Profile { get; private set; }

    private Volume _volFrom;
    private Volume _volTo;
    private Light _sun;
    private bool _backedUp;
    private Material _oldSkybox;
    private AmbientMode _oldAmbientMode;
    private Color _oldAmbientLight;
    private float _oldAmbientIntensity;
    private float _oldReflectionIntensity;
    private bool _oldFog;
    private FogMode _oldFogMode;
    private float _oldFogDensity;
    private Color _oldFogColor;
    private Quaternion _oldSunRotation;
    private Color _oldSunColor;
    private float _oldSunIntensity;
    private float _lastAppliedHour = float.NaN;

    // ---------------- 自动安装（opt-in） ----------------

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (CinematicLook.HasCommandLineArg("-timeofday-off")) return;
        string hourArg = FindArgValue("-timeofday");
        if (hourArg == null && !CinematicLook.HasCommandLineArg("-timeofday")) return;
        float hour;
        float start = float.TryParse(hourArg, System.Globalization.NumberStyles.Float,
                                     System.Globalization.CultureInfo.InvariantCulture, out hour) ? hour : 17.5f;
        bool play = CinematicLook.HasCommandLineArg("-timeofday-play");
        Ensure(start, play);
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (Instance == null) return;
        Instance.Reapply();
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
    public static TimeOfDayDriver Ensure(float startHour = 17.5f, bool play = false)
    {
        TimeOfDayDriver d = Instance != null ? Instance : FindObjectOfType<TimeOfDayDriver>();
        if (d == null)
        {
            GameObject go = new GameObject("M0_TimeOfDayDriver");
            d = go.AddComponent<TimeOfDayDriver>();
        }
        d.Hour = startHour;
        d.Playing = play;
        if (!d.Applied) d.Apply();
        else d.Reapply();
        return d;
    }

    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ---------------- 应用 ----------------

    public bool Apply()
    {
        if (Applied) return true;
        if (Profile == null) Profile = Resources.Load<TimeOfDayProfile>(ProfileResourcePath);
        if (Profile == null || Profile.keyframes == null || Profile.keyframes.Count < 2)
        {
            LastStatus = "profile-missing";
            Debug.LogWarning("[TimeOfDay] 找不到时段配置 Resources/" + ProfileResourcePath);
            return false;
        }

        Backup();

        GameObject fromGo = new GameObject("M0_TimeOfDayVol_From");
        _volFrom = fromGo.AddComponent<Volume>();
        _volFrom.isGlobal = true;
        _volFrom.priority = 20f;

        GameObject toGo = new GameObject("M0_TimeOfDayVol_To");
        _volTo = toGo.AddComponent<Volume>();
        _volTo.isGlobal = true;
        _volTo.priority = 21f;

        Applied = true;
        Reapply();
        LastStatus = string.Format("applied(keyframes={0}, hour={1:F2})", Profile.keyframes.Count, Hour);
        Debug.Log("[TimeOfDay] " + LastStatus);
        return true;
    }

    private void Backup()
    {
        if (_backedUp) return;
        _backedUp = true;
        _oldSkybox = RenderSettings.skybox;
        _oldAmbientMode = RenderSettings.ambientMode;
        _oldAmbientLight = RenderSettings.ambientLight;
        _oldAmbientIntensity = RenderSettings.ambientIntensity;
        _oldReflectionIntensity = RenderSettings.reflectionIntensity;
        _oldFog = RenderSettings.fog;
        _oldFogMode = RenderSettings.fogMode;
        _oldFogDensity = RenderSettings.fogDensity;
        _oldFogColor = RenderSettings.fogColor;

        Light[] lights = FindObjectsOfType<Light>(true);
        Light brightest = null;
        for (int i = 0; i < lights.Length; i++)
        {
            Light l = lights[i];
            if (l == null || l.type != LightType.Directional) continue;
            if (l.gameObject.name.IndexOf("Sun", StringComparison.OrdinalIgnoreCase) >= 0) { _sun = l; break; }
            if (brightest == null || l.intensity > brightest.intensity) brightest = l;
        }
        if (_sun == null) _sun = brightest;
        if (_sun != null)
        {
            _oldSunRotation = _sun.transform.rotation;
            _oldSunColor = _sun.color;
            _oldSunIntensity = _sun.intensity;
        }
    }

    /// <summary>按当前 Hour 重算并应用（播放时每帧调用）。</summary>
    public void Reapply()
    {
        if (!Applied || Profile == null) return;
        TimeOfDayProfile.Keyframe from, to;
        float u;
        Profile.Sample(Hour, out from, out to, out u);
        if (from == null || to == null) return;

        // 天空盒不可插值：过半切到下一帧（观感特性，引擎侧待按太阳高度角标定切换点）
        Material sky = u < 0.5f ? from.skybox : to.skybox;
        if (sky != null && RenderSettings.skybox != sky)
        {
            RenderSettings.skybox = sky;
            DynamicGI.UpdateEnvironment();
        }

        if (_volFrom != null && from.volume != null)
        {
            if (_volFrom.sharedProfile != from.volume) _volFrom.sharedProfile = from.volume;
            _volFrom.weight = 1f - u;
        }
        if (_volTo != null && to.volume != null)
        {
            if (_volTo.sharedProfile != to.volume) _volTo.sharedProfile = to.volume;
            _volTo.weight = u;
        }

        if (_sun != null)
        {
            _sun.transform.rotation = Quaternion.Slerp(Quaternion.Euler(from.sunEuler), Quaternion.Euler(to.sunEuler), u);
            _sun.color = Color.Lerp(from.sunColor, to.sunColor, u);
            _sun.intensity = Mathf.Lerp(from.sunIntensity, to.sunIntensity, u);
        }

        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = Color.Lerp(from.fogColor, to.fogColor, u);
        RenderSettings.fogDensity = Mathf.Lerp(from.fogDensity, to.fogDensity, u);
        // 环境光模式离散切换（同天空盒），颜色/强度插值
        RenderSettings.ambientMode = u < 0.5f ? (AmbientMode)from.ambientMode : (AmbientMode)to.ambientMode;
        if (RenderSettings.ambientMode == AmbientMode.Flat)
            RenderSettings.ambientLight = Color.Lerp(from.ambientColor, to.ambientColor, u);
        RenderSettings.ambientIntensity = Mathf.Lerp(from.ambientIntensity, to.ambientIntensity, u);
        RenderSettings.reflectionIntensity = Mathf.Lerp(from.reflectionIntensity, to.reflectionIntensity, u);
        _lastAppliedHour = Hour;
    }

    public void Revert()
    {
        if (_volFrom != null) Destroy(_volFrom.gameObject);
        if (_volTo != null) Destroy(_volTo.gameObject);
        _volFrom = null; _volTo = null;
        if (_backedUp)
        {
            RenderSettings.skybox = _oldSkybox;
            RenderSettings.ambientMode = _oldAmbientMode;
            RenderSettings.ambientLight = _oldAmbientLight;
            RenderSettings.ambientIntensity = _oldAmbientIntensity;
            RenderSettings.reflectionIntensity = _oldReflectionIntensity;
            RenderSettings.fog = _oldFog;
            RenderSettings.fogMode = _oldFogMode;
            RenderSettings.fogDensity = _oldFogDensity;
            RenderSettings.fogColor = _oldFogColor;
            if (_sun != null)
            {
                _sun.transform.rotation = _oldSunRotation;
                _sun.color = _oldSunColor;
                _sun.intensity = _oldSunIntensity;
            }
            DynamicGI.UpdateEnvironment();
            _backedUp = false;
        }
        Applied = false;
        LastStatus = "reverted";
    }

    // ---------------- 时间控制 ----------------

    public float SetTime(float hour)
    {
        Hour = Mathf.Clamp(hour, Profile != null ? Profile.startHour : 16f, Profile != null ? Profile.endHour : 21f);
        Reapply();
        return Hour;
    }

    public void Play() { Playing = true; }
    public void Pause() { Playing = false; }

    private void Update()
    {
        if (!Applied || !Playing || Profile == null) return;
        float next = Hour + Time.deltaTime * (Profile.gameMinutesPerRealSecond / 60f);
        if (next >= Profile.endHour) { next = Profile.endHour; Playing = false; }
        Hour = next;
        Reapply();
    }
}