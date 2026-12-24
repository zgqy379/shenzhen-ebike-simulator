using System;
using System.Collections.Generic;
using SZDQ.Platform;
using Unity.Profiling;
using UnityEngine;

/// <summary>一次性能采样结果。</summary>
public struct M1PerfSample
{
    /// <summary>采样窗口内的平均帧率（帧数 / 窗口秒数）。</summary>
    public float fps;
    /// <summary>平均帧时（毫秒）。</summary>
    public float frameMs;
    /// <summary>最后一帧的 draw call 数；取不到时为 -1。</summary>
    public int drawCalls;
    /// <summary>最后一帧的三角形数；取不到时为 -1。</summary>
    public int triangles;
}

/// <summary>
/// 引擎侧性能统计（draw call / 三角形 / FPS / 帧时间分布 → logcat）。
///
/// 为什么单独一个组件：
///   1. 验收要的 draw call 与三角形数，Android 侧 dumpsys 取不到
///      （见 经验沉淀/2026-12-14-性能采样与验收包自动化.md §7.6），只能引擎侧自己打点；
///   2. M0Hud 正被另一条分支（feat/android-x86-arm64）改，重复实现会撞车，
///      所以这里做成独立组件，HUD 或别的调用方按需订阅 <see cref="Sampled"/> 事件即可。
///
/// 用法：
///   - 不用改场景：运行时会自动挂一个隐藏物体并开始采样（可用启动参数 -m1perf-off 关掉）；
///   - 手动挂：把本组件加到任意 GameObject 上并取消勾选 autoStart。
///
/// 取数方式：
///   - draw call / 三角形：ProfilerRecorder 读 ProfilerCategory.Render 的
///     "Draw Calls Count" / "Triangles Count" 计数器（编辑器与 Development Build 可用）；
///   - FPS：本组件自己按帧计数在采样窗口内求平均，不依赖 Unity 的 fps 统计；
///   - 帧时间分布：逐帧记录 unscaledDeltaTime，窗口末输出 P99 与 1% 低帧，
///     每 60s（20 个 3s 窗口）再输出一条 <c>[M1-PERF60]</c> 汇总，对齐验收标准 4.2。
/// </summary>
public class M1PerfStats : MonoBehaviour, IPerformanceSource
{
    /// <summary>采样间隔（秒）。</summary>
    public float intervalSeconds = 3f;

    /// <summary>是否把每条采样打进日志（logcat / Editor Console）。</summary>
    public bool logToConsole = true;

    /// <summary>运行时自动创建采样器（不依赖场景里手动挂组件）。</summary>
    public bool autoStart = true;

    /// <summary>每次采样后触发，供 HUD 等调用方订阅。</summary>
    public static event Action<M1PerfSample> Sampled;

    /// <summary>最近一次采样结果。</summary>
    public static M1PerfSample Latest { get; private set; }

    /// <summary>每多少个采样窗口输出一条 60s 汇总（3s × 20 = 60s）。</summary>
    private const int WindowsPerSummary = 20;

    private ProfilerRecorder _drawCalls;
    private ProfilerRecorder _triangles;
    private bool _recorderOk;
    private int _frames;
    private float _windowStart;
    private bool _running;

    private readonly List<float> _windowFrameMs = new List<float>(512);
    private readonly List<float> _sessionFrameMs = new List<float>(4096);
    private float _sessionStart;
    private int _sessionFrames;
    private int _windowCount;
    private int _sessionDcMax = -1;
    private int _sessionTriMax = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (HasCommandLineFlag("-m1perf-off")) return;
        if (FindObjectOfType<M1PerfStats>() != null) return;

        GameObject go = new GameObject("[M1PerfStats]");
        DontDestroyOnLoad(go);
        go.AddComponent<M1PerfStats>();
    }

    private static bool HasCommandLineFlag(string flag)
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args == null) return false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == flag) return true;
        }
        return false;
    }

    private void Awake()
    {
        if (!autoStart) return;
        StartSampling();
    }

    private void OnDestroy()
    {
        PerformanceHub.Unregister(this);
        if (_recorderOk)
        {
            _drawCalls.Dispose();
            _triangles.Dispose();
            _recorderOk = false;
        }
    }

    /// <summary>
    /// 平台性能采样接口的实现：把本组件的采样结果按平台无关的形式交出去。
    /// 上层（HUD、采样脚本）只认 <see cref="IPerformanceSource"/>，
    /// 换掉这个组件（换自研采样、换厂商 SDK）时上层不用改。
    /// </summary>
    public bool TryGetSnapshot(out PerformanceSnapshot snapshot)
    {
        snapshot = new PerformanceSnapshot();
        if (!_running) return false;
        snapshot.Fps = Latest.fps;
        snapshot.FrameMs = Latest.frameMs;
        snapshot.DrawCalls = Latest.drawCalls;
        snapshot.Triangles = Latest.triangles;
        return true;
    }

    /// <summary>开始采样（幂等）。</summary>
    public void StartSampling()
    {
        if (_running) return;
        _running = true;

        try
        {
            _drawCalls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            _triangles = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
            _recorderOk = _drawCalls.Valid && _triangles.Valid;
        }
        catch (Exception e)
        {
            _recorderOk = false;
            Debug.LogWarning("[M1-PERF] ProfilerRecorder 不可用，draw call/三角形将记为 -1：" + e.Message);
        }

        _frames = 0;
        _windowStart = Time.unscaledTime;
        _windowFrameMs.Clear();
        _sessionFrameMs.Clear();
        _sessionStart = _windowStart;
        _sessionFrames = 0;
        _windowCount = 0;
        _sessionDcMax = -1;
        _sessionTriMax = -1;

        // 注册到平台性能注册表：上层从这里取数据，不直接依赖本组件。
        PerformanceHub.Register(this);
    }

    /// <summary>停止采样。</summary>
    public void StopSampling()
    {
        _running = false;
    }

    private void Update()
    {
        if (!_running) return;

        float now = Time.unscaledTime;
        float frameMs = Mathf.Max(0f, Time.unscaledDeltaTime * 1000f);
        // 与 GraphicsQualityDirector W-PERF-05 首帧/加载卡顿口径（>0.5s）同源：场景构建、管线切换或资源上传造成的单次加载卡顿
        // 不计入相邻 3s 稳态滚动窗（否则 1.6s 卡顿会让整窗均帧跌到 3fps，掩盖真实稳态帧率），而是从卡顿结束后重开 3s 窗口；
        // 卡顿帧仍计入会话 60s 汇总（maxMs/P99/1%low 均保留该最差帧，绝不隐藏加载卡顿）。
        if (frameMs > 500f)
        {
            _sessionFrameMs.Add(frameMs);
            _sessionFrames++;
            _frames = 0;
            _windowStart = now;
            _windowFrameMs.Clear();
            return;
        }
        _frames++;
        _windowFrameMs.Add(frameMs);
        _sessionFrameMs.Add(frameMs);
        _sessionFrames++;

        float elapsed = now - _windowStart;
        if (elapsed < intervalSeconds) return;

        int dc = _recorderOk ? (int)_drawCalls.LastValue : -1;
        int tri = _recorderOk ? (int)_triangles.LastValue : -1;

        M1PerfSample sample = new M1PerfSample();
        sample.fps = elapsed > 0f ? _frames / elapsed : 0f;
        sample.frameMs = sample.fps > 0f ? 1000f / sample.fps : 0f;
        sample.drawCalls = dc;
        sample.triangles = tri;

        float winP99 = PercentileMs(_windowFrameMs, 0.99f);
        float winLow1 = LowOnePercentFps(_windowFrameMs);
        float winMax = MaxMs(_windowFrameMs);

        Latest = sample;

        if (dc > _sessionDcMax) _sessionDcMax = dc;
        if (tri > _sessionTriMax) _sessionTriMax = tri;
        _windowCount++;

        if (logToConsole)
        {
            Debug.Log(string.Format(
                "[M1-PERF] fps={0:F1} frameMs={1:F2} drawCalls={2} triangles={3} p99Ms={4:F2} low1Fps={5:F1} maxMs={6:F1}",
                sample.fps, sample.frameMs, dc, tri, winP99, winLow1, winMax));
        }

        Action<M1PerfSample> handler = Sampled;
        if (handler != null) handler(sample);

        _frames = 0;
        _windowStart = now;
        _windowFrameMs.Clear();

        // 验收标准 4.2：每 60s 输出一条跨窗口聚合（平均/P99/1%low/最低帧/drawcall 与三角形峰值）。
        if (_windowCount >= WindowsPerSummary)
        {
            EmitSessionSummary(now);
        }
    }

    private void EmitSessionSummary(float now)
    {
        float seconds = now - _sessionStart;
        float avgFps = seconds > 0f ? _sessionFrames / seconds : 0f;
        float p99 = PercentileMs(_sessionFrameMs, 0.99f);
        float low1 = LowOnePercentFps(_sessionFrameMs);
        float maxMs = MaxMs(_sessionFrameMs);

        if (logToConsole)
        {
            Debug.Log(string.Format(
                "[M1-PERF60] seconds={0:F1} frames={1} avgFps={2:F1} p99Ms={3:F2} low1Fps={4:F1} maxMs={5:F1} minFpsFromMaxFrame={6:F1} dcMax={7} triMax={8}",
                seconds, _sessionFrames, avgFps, p99, low1, maxMs,
                maxMs > 0f ? 1000f / maxMs : 0f, _sessionDcMax, _sessionTriMax));
        }

        _sessionFrameMs.Clear();
        _sessionFrames = 0;
        _sessionStart = now;
        _windowCount = 0;
        _sessionDcMax = -1;
        _sessionTriMax = -1;
    }

    /// <summary>升序第 p 百分位帧时（毫秒）。p=0.99 即验收 4.2 的帧时间 P99。</summary>
    private static float PercentileMs(List<float> frameMs, float p)
    {
        int n = frameMs.Count;
        if (n == 0) return 0f;

        var sorted = new List<float>(frameMs);
        sorted.Sort();
        int idx = Mathf.Clamp(Mathf.CeilToInt(p * n) - 1, 0, n - 1);
        return sorted[idx];
    }

    /// <summary>
    /// 1% 低帧（fps 口径）：取帧时最大的 1% 帧（最差帧）的平均帧时，再换算成 fps。
    /// 至少取 1 帧；样本不足 100 帧时即取最大帧，结果偏保守。
    /// </summary>
    private static float LowOnePercentFps(List<float> frameMs)
    {
        int n = frameMs.Count;
        if (n == 0) return 0f;

        var sorted = new List<float>(frameMs);
        sorted.Sort();

        int worst = Mathf.Max(1, Mathf.CeilToInt(n * 0.01f));
        double sum = 0d;
        for (int i = n - worst; i < n; i++)
        {
            sum += sorted[i];
        }

        float avgWorstMs = (float)(sum / worst);
        return avgWorstMs > 0f ? 1000f / avgWorstMs : 0f;
    }

    private static float MaxMs(List<float> frameMs)
    {
        float max = 0f;
        for (int i = 0; i < frameMs.Count; i++)
        {
            if (frameMs[i] > max) max = frameMs[i];
        }
        return max;
    }
}
