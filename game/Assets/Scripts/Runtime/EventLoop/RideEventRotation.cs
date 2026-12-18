using System;
using System.Globalization;
using UnityEngine;

/// <summary>
/// P3 · 事件池轮换（opt-in：-p3-event-rotation）。
///
/// 骑行中按「当前路段（SectionDirector）× 当前气候（ClimateDirector 季节/时段/天气）」从 58 条事件库的该段事件池里
/// 定时取下一个事件，并按 Web pickAutoEvent 的三段口径（context → relaxed → cycle）打日志：
///   [EventLib] pick #n id=T05 name=… section=S2 pool=S2 path=context ctx=season=…,time=…,condition=… scanned=3 next=9.4s
///
/// 边界（如实）：
///   - 本组件只做「事件池调度 + 日志取证」，不改 M0 闭环的 R01 定点事件（M0EventRideBridge 仍独占 EventDirector）；
///   - 选中事件在 3D 场景里的横幅/选项/后果落地留给 P4/P9，本轮不做假呈现；
///   - 不开启 -p3-event-rotation 时完全不挂载，不影响既有 M0 闭环、探针与门禁。
/// </summary>
[DefaultExecutionOrder(120)]
public sealed class RideEventRotation : MonoBehaviour
{
    public const string EnableFlag = "-p3-event-rotation";
    public const string FirstDelayFlag = "-p3-event-first-delay";

    public static RideEventRotation Instance { get; private set; }

    public bool Active { get; private set; }
    public string LastStatus { get; private set; } = "not-loaded";
    public RideEventScheduler Scheduler { get; private set; }
    public int Picks { get; private set; }

    private float _timer;
    private float _elapsed;
    private float _lastInterval;
    private string _ctxSource = "default";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (!HasFlag(EnableFlag)) return;
        if (FindObjectOfType<RideEventRotation>() != null) return;
        Ensure();
    }

    /// <summary>显式安装并初始化（探针 / 运行时用）。</summary>
    public static RideEventRotation Ensure()
    {
        RideEventRotation r = Instance != null ? Instance : FindObjectOfType<RideEventRotation>();
        if (r == null)
        {
            GameObject go = new GameObject("Ride_EventRotation");
            r = go.AddComponent<RideEventRotation>();
        }
        r.Init();
        return r;
    }

    private void Awake()
    {
        if (Instance == null) Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Init()
    {
        Active = false;
        Picks = 0;
        _elapsed = 0f;

        EventLibrary lib;
        string status;
        if (!EventLibrary.TryLoadDocument(out lib, out status))
        {
            LastStatus = status;
            Debug.LogWarning("[EventLib] 事件库未就绪：" + status);
            return;
        }

        Scheduler = new RideEventScheduler(lib);
        Active = true;
        _timer = ReadFirstDelay();
        _lastInterval = _timer;
        LastStatus = status;
        Debug.Log("[EventLib] loaded(" + status + ")");
        Debug.Log("[EventLib] rotation on: events=" + lib.Count + " firstPickIn=" + _timer.ToString("F1", CultureInfo.InvariantCulture) + "s");
    }

    private void Update()
    {
        if (!Active || Scheduler == null) return;
        float dt = Time.deltaTime;
        _elapsed += dt;
        _timer -= dt;
        if (_timer > 0f) return;
        Pick();
    }

    private void Pick()
    {
        string section = "S3";
        SectionDirector sd = SectionDirector.Instance;
        if (sd != null && sd.Active && !string.IsNullOrEmpty(sd.CurrentId)) section = sd.CurrentId;

        string season = "summer";
        string time = "day";
        string condition = "clear";
        _ctxSource = "default";
        ClimateDirector cd = ClimateDirector.Instance;
        if (cd != null && cd.Applied)
        {
            season = ClimateCatalog.SeasonIds[(int)cd.Season];
            time = ClimateCatalog.TimeIds[(int)cd.TimeSlot];
            condition = ClimateCatalog.WeatherIds[(int)cd.Weather];
            _ctxSource = "runtime";
        }

        EventPickResult pick = Scheduler.PickNext(section, season, time, condition);
        if (pick == null)
        {
            _timer = 8f;
            _lastInterval = _timer;
            Debug.LogWarning("[EventLib] pick 失败：事件池为空");
            return;
        }

        Picks++;
        _lastInterval = Scheduler.RollIntervalSeconds(section);
        _timer = _lastInterval;

        Debug.Log(string.Format(
            CultureInfo.InvariantCulture,
            "[EventLib] pick #{0} id={1} name={2} section={3} pool={4} path={5} ctx={6} ctxSource={7} scanned={8} t={9:F1}s next={10:F1}s",
            Picks, pick.Id, pick.Name, section, pick.PoolKey, pick.Path, pick.Context, _ctxSource, pick.Scanned, _elapsed, _lastInterval));
    }

    private static float ReadFirstDelay()
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args != null)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == FirstDelayFlag)
                {
                    float v;
                    if (float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 0f) return v;
                }
            }
        }
        return 1.5f;
    }

    private static bool HasFlag(string flag)
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args == null) return false;
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}