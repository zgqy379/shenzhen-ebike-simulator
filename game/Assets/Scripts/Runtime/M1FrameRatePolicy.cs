using System;
using UnityEngine;

/// <summary>
/// M1 真机性能包的帧率引导（开发期测量探针）。
///
/// 为什么单独存在：
///   2026-12-15 在 OPPO Pad 3 Pro（Android 16，面板支持 30–144Hz）上实测，
///   未显式设置 targetFrameRate 时系统显示模式停在 50Hz，Unity 帧节奏按
///   40ms（每两个 vblank 呈现一次）节拍运行，M1PerfStats 稳定报 25.0fps；
///   此时 draw call 仅约 150–200、三角形约 3 万，GPU 远未饱和，强制
///   min/peak_refresh_rate=144 也无法把面板拉出 50Hz。属于帧节奏/目标帧率
///   配置造成的测量假象，而不是 GPU/CPU 性能瓶颈。
///
/// 本类只在 Development Build（或显式传参）下设置目标帧率并关闭 vSync 分频，
/// 让 FramePacing 主动请求可整除的显示模式，得到能用于验收对比的真实帧率基线。
///
/// 正式策略：需求 11.6 的高/中/低目标帧率与 M1 自动降档应由统一的质量管理模块
/// 负责；届时删除本探针或改为读取分档配置，不要把这里的默认 60 当成正式画质档位。
///
/// 命令行参数（编辑器 / Android intent 透传）：
///   -m1-fps-off        完全不干预，保留引擎默认行为；
///   -m1-target-fps=N  显式指定目标帧率（N&gt;0），优先级高于开发包默认值。
/// </summary>
public static class M1FrameRatePolicy
{
    /// <summary>关闭帧率引导的开关。</summary>
    public const string DisableFlag = "-m1-fps-off";

    /// <summary>内联目标帧率参数前缀，例如 <c>-m1-target-fps=60</c>。</summary>
    public const string TargetFpsPrefix = "-m1-target-fps=";

    /// <summary>开发包默认目标帧率：对齐验收标准里高档目标 60fps（需求 11.6）。</summary>
    public const int DefaultDevelopmentTargetFps = 60;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Apply()
    {
        if (HasExactFlag(DisableFlag))
        {
            Debug.Log("[M1-FPS] 检测到 " + DisableFlag + "，跳过帧率引导");
            return;
        }

        bool hasOverride = TryGetTargetFpsOverride(out int target);
        if (!hasOverride)
        {
            // 非开发包且没有显式指定时不干预，避免影响未来正式发布包；
            // 正式分档/降档落地前，发布包维持引擎默认行为。
            if (!Debug.isDebugBuild) return;
            target = DefaultDevelopmentTargetFps;
        }

        if (target <= 0)
        {
            Debug.LogWarning("[M1-FPS] 目标帧率非法（" + target + "），不修改设置");
            return;
        }

        // 移动平台由 Application.targetFrameRate 主导帧节奏；
        // vSyncCount 设 0，避免在 50Hz 这类面板上被二次分频到 25fps。
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = target;

        Debug.Log(string.Format(
            "[M1-FPS] targetFrameRate={0} vSyncCount={1} debugBuild={2} override={3}",
            Application.targetFrameRate,
            QualitySettings.vSyncCount,
            Debug.isDebugBuild,
            hasOverride));
    }

    private static bool TryGetTargetFpsOverride(out int fps)
    {
        fps = 0;
        string[] args = Environment.GetCommandLineArgs();
        if (args == null) return false;

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (string.IsNullOrEmpty(a)) continue;

            if (a.StartsWith(TargetFpsPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string raw = a.Substring(TargetFpsPrefix.Length);
                if (int.TryParse(raw, out int parsed))
                {
                    fps = parsed;
                    return true;
                }
            }

            // 兼容空格分隔形式：-m1-target-fps 60。
            if (string.Equals(a, "-m1-target-fps", StringComparison.OrdinalIgnoreCase)
                && i + 1 < args.Length
                && int.TryParse(args[i + 1], out int next))
            {
                fps = next;
                return true;
            }
        }

        return false;
    }

    private static bool HasExactFlag(string flag)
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
