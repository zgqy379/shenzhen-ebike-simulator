using System;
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
/// 引擎侧性能统计（draw call / 三角形 / FPS → logcat）。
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
///   - FPS：本组件自己按帧计数在采样窗口内求平均，不依赖 Unity 的 fps 统计。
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

    private ProfilerRecorder _drawCalls;
    private ProfilerRecorder _triangles;
    private bool _recorderOk;
    private int _frames;
    private float _windowStart;
    private bool _running;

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

        _frames++;
        float now = Time.unscaledTime;
        float elapsed = now - _windowStart;
        if (elapsed < intervalSeconds) return;

        M1PerfSample sample = new M1PerfSample();
        sample.fps = elapsed > 0f ? _frames / elapsed : 0f;
        sample.frameMs = sample.fps > 0f ? 1000f / sample.fps : 0f;
        sample.drawCalls = _recorderOk ? (int)_drawCalls.LastValue : -1;
        sample.triangles = _recorderOk ? (int)_triangles.LastValue : -1;

        Latest = sample;
        _frames = 0;
        _windowStart = now;

        if (logToConsole)
        {
            Debug.Log(string.Format("[M1-PERF] fps={0:F1} frameMs={1:F2} drawCalls={2} triangles={3}",
                sample.fps, sample.frameMs, sample.drawCalls, sample.triangles));
        }

        Action<M1PerfSample> handler = Sampled;
        if (handler != null) handler(sample);
    }
}
