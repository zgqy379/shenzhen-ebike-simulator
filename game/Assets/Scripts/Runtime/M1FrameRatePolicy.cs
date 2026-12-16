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
/// 让 FramePacing 主动请求可整除的显示模式，得到能用于验收对比的真实帧率基线；
/// 在 Android 真机上还会通过 WindowManager.LayoutParams.preferredDisplayModeId
/// 显式选择与目标帧率匹配（精确或整数倍）的显示模式，避免面板停在 50Hz。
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

    /// <summary>本次实际生效的目标帧率；0 表示未干预（如正式包且无显式参数）。</summary>
    private static int _appliedTarget;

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
        _appliedTarget = target;

        Debug.Log(string.Format(
            "[M1-FPS] targetFrameRate={0} vSyncCount={1} debugBuild={2} override={3}",
            Application.targetFrameRate,
            QualitySettings.vSyncCount,
            Debug.isDebugBuild,
            hasOverride));
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void ApplyAndroidDisplayMode()
    {
        // 等场景加载后 currentActivity/window 更稳定；未设置目标帧率（正式包默认）则不干预。
        if (_appliedTarget <= 0) return;
        RequestBestAndroidDisplayMode(_appliedTarget);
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

#if UNITY_ANDROID && !UNITY_EDITOR
    /// <summary>
    /// 通过 Android JNI 选择与目标帧率最匹配的物理显示模式并请求切换。
    /// 选择优先级：刷新率精确匹配 &gt; 目标帧率的整数倍模式（如 120Hz 对 60fps）&gt; 绝对差最小；
    /// 只在与当前物理分辨率一致的模式里选，避免误选到缩放/旋转模式。
    /// </summary>
    private static void RequestBestAndroidDisplayMode(int targetFps)
    {
        try
        {
            using (AndroidJavaClass unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (AndroidJavaObject activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            using (AndroidJavaObject window = activity.Call<AndroidJavaObject>("getWindow"))
            using (AndroidJavaObject display = window.Call<AndroidJavaObject>("getDisplay"))
            using (AndroidJavaObject currentMode = display.Call<AndroidJavaObject>("getMode"))
            {
                int physW = currentMode.Call<int>("getPhysicalWidth");
                int physH = currentMode.Call<int>("getPhysicalHeight");

                AndroidJavaObject[] modes = display.Call<AndroidJavaObject[]>("getSupportedModes");
                if (modes == null || modes.Length == 0)
                {
                    Debug.LogWarning("[M1-FPS] Display.getSupportedModes() 返回空，跳过显示模式请求");
                    return;
                }

                int bestId = -1;
                int bestW = 0;
                int bestH = 0;
                float bestRate = 0f;
                int bestRank = int.MaxValue;
                float bestScore = float.MaxValue;
                System.Text.StringBuilder desc = new System.Text.StringBuilder();

                for (int i = 0; i < modes.Length; i++)
                {
                    AndroidJavaObject m = modes[i];
                    try
                    {
                        int id = m.Call<int>("getModeId");
                        int w = m.Call<int>("getPhysicalWidth");
                        int h = m.Call<int>("getPhysicalHeight");
                        float rate = m.Call<float>("getRefreshRate");

                        desc.Append(id).Append(':')
                            .Append(w).Append('x').Append(h).Append('@')
                            .Append(rate.ToString("F1")).Append(' ');

                        if (w != physW || h != physH) continue;

                        float ratio = targetFps > 0 ? rate / targetFps : 0f;
                        bool exact = Math.Abs(rate - targetFps) < 0.6f;
                        bool integerMultiple = targetFps > 0
                            && rate >= targetFps - 0.5f
                            && Math.Abs(ratio - (float)Math.Round(ratio)) < 0.02f;

                        int rank;
                        float score;
                        if (exact)
                        {
                            rank = 0;
                            score = Math.Abs(rate - targetFps);
                        }
                        else if (integerMultiple)
                        {
                            // 同为整数倍时优先倍数更小的模式（60fps 下 120 优于 240），降低空转耗电。
                            rank = 1;
                            score = Math.Abs(rate - targetFps) + (float)Math.Round(ratio) * 0.01f;
                        }
                        else
                        {
                            rank = 2;
                            score = Math.Abs(rate - targetFps);
                        }

                        if (rank < bestRank || (rank == bestRank && score < bestScore))
                        {
                            bestRank = rank;
                            bestScore = score;
                            bestId = id;
                            bestW = w;
                            bestH = h;
                            bestRate = rate;
                        }
                    }
                    finally
                    {
                        m.Dispose();
                    }
                }

                if (bestId < 0)
                {
                    Debug.LogWarning("[M1-FPS] 未找到与当前物理分辨率匹配的显示模式：" + desc);
                    return;
                }

                using (AndroidJavaObject attrs = window.Call<AndroidJavaObject>("getAttributes"))
                {
                    // preferredDisplayModeId 为 API 23+ 公开字段；preferredRefreshRate 供部分 ROM 回退读取。
                    attrs.Set("preferredDisplayModeId", bestId);
                    attrs.Set("preferredRefreshRate", bestRate);
                    window.Call("setAttributes", attrs);
                }

                Debug.Log(string.Format(
                    "[M1-FPS] requested preferredDisplayModeId={0} ({1}x{2}@{3:F1}Hz) target={4}; supported=[{5}]",
                    bestId, bestW, bestH, bestRate, targetFps, desc.ToString().Trim()));
            }
        }
        catch (Exception e)
        {
            // 显示模式请求失败不应影响 targetFrameRate 主路径与游戏运行。
            Debug.LogWarning("[M1-FPS] 请求高刷显示模式失败（不影响 targetFrameRate）：" + e);
        }
    }
#else
    private static void RequestBestAndroidDisplayMode(int targetFps)
    {
        // 非 Android 真机（编辑器 / 其他平台）没有 Display.Mode JNI，空实现。
    }
#endif
}
