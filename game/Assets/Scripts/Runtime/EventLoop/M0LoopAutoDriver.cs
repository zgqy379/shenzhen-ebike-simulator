using System;
using System.Collections;
using System.IO;
using UnityEngine;

/// <summary>
/// M0 五分钟闭环切片的自动化跑测驱动（仅命令行显式传 -m0-event-autodrive 时启用）。
/// 用途：不抢桌面焦点、不依赖键鼠注入，走 RiderController.SetAutoDrive 与 M0EventRideBridge 公共入口，
/// 自动跑完「起步 → R01 呈现 → 自动选第一分支 → 结算 → 再来一次」，并用 ScreenCapture 落盘游戏内截图。
/// 可选参数：-m0-event-autorestart（结算后自动点再来一次）、-m0-event-autoquit（跑完退出并写完成标记）。
/// 默认不启用，对正常玩法与构建零影响。
/// </summary>
public sealed class M0LoopAutoDriver : MonoBehaviour
{
    public const string DriveFlag = "-m0-event-autodrive";
    public const string RestartFlag = "-m0-event-autorestart";
    public const string QuitFlag = "-m0-event-autoquit";

    private M0EventRideBridge _bridge;
    private RiderController _rider;
    private string _logsDir;
    private float _startAt;
    private bool _driving;
    private bool _wasChoice;
    private bool _wasSummary;
    private bool _restarted;
    private float _resolvedAt = -1f;
    private float _summaryAt = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (!HasFlag(DriveFlag)) return;
        if (FindObjectOfType<M0LoopAutoDriver>() != null) return;
        if (FindObjectOfType<RiderController>() == null) return;
        GameObject go = new GameObject("[M0LoopAutoDriver]");
        DontDestroyOnLoad(go);
        go.AddComponent<M0LoopAutoDriver>();
    }

    private IEnumerator Start()
    {
        Application.runInBackground = true;
        _rider = FindObjectOfType<RiderController>();
        _bridge = FindObjectOfType<M0EventRideBridge>();
        _logsDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
        Directory.CreateDirectory(_logsDir);
        _startAt = Time.unscaledTime;
        Debug.Log("[M0LoopAuto] 自动跑测就绪：1 秒后起步，日志目录 " + _logsDir);

        yield return new WaitForSecondsRealtime(0.6f);
        Shot("m0-auto-01-idle");
        yield return new WaitForSecondsRealtime(0.5f);
        _driving = true;
    }

    private void Update()
    {
        if (_rider == null) _rider = FindObjectOfType<RiderController>();
        if (_rider != null && _driving) _rider.SetAutoDrive(true, 1f, 0f, 0f);
        if (_bridge == null)
        {
            _bridge = FindObjectOfType<M0EventRideBridge>();
            return;
        }

        bool choice = _bridge.ChoiceActive;
        if (choice && !_wasChoice)
        {
            StartCoroutine(DelayedShot("m0-auto-02-event", 0.35f));
        }
        else if (!choice && _wasChoice)
        {
            _resolvedAt = Time.unscaledTime;
        }
        _wasChoice = choice;

        if (_resolvedAt > 0f && Time.unscaledTime - _resolvedAt > 0.35f)
        {
            _resolvedAt = -1f;
            StartCoroutine(DelayedShot("m0-auto-03-consequence", 0.25f));
        }

        bool summary = _bridge.SummaryVisible;
        if (summary && !_wasSummary)
        {
            _summaryAt = Time.unscaledTime;
            StartCoroutine(DelayedShot("m0-auto-04-summary", 0.5f));
        }
        _wasSummary = summary;

        if (HasFlag(RestartFlag) && summary && !_restarted
            && _summaryAt > 0f && Time.unscaledTime - _summaryAt > 2.4f)
        {
            _restarted = true;
            _bridge.RestartRun();
            if (_rider != null) _rider.SetAutoDrive(true, 1f, 0f, 0f);
            Debug.Log("[M0LoopAuto] 已自动触发再来一次，等待第 2 轮");
            StartCoroutine(AfterRestart());
        }
    }

    private IEnumerator AfterRestart()
    {
        yield return new WaitForSecondsRealtime(1.3f);
        Shot("m0-auto-05-round2");
        yield return new WaitForSecondsRealtime(1.2f);
        try
        {
            File.WriteAllText(Path.Combine(_logsDir, "m0-auto-done.txt"),
                "runIndex=" + (_bridge == null ? 0 : _bridge.RunIndex) + "\n");
            Debug.Log("[M0LoopAuto] 自动跑测完成，runIndex=" + (_bridge == null ? 0 : _bridge.RunIndex));
        }
        catch (Exception e)
        {
            Debug.LogWarning("[M0LoopAuto] 写完成标记失败：" + e.Message);
        }
        if (HasFlag(QuitFlag))
        {
            yield return new WaitForSecondsRealtime(0.8f);
            Application.Quit();
        }
    }

    private IEnumerator DelayedShot(string name, float delay)
    {
        yield return new WaitForSecondsRealtime(delay);
        Shot(name);
    }

    private void Shot(string name)
    {
        string path = Path.Combine(_logsDir, name + ".png");
        ScreenCapture.CaptureScreenshot(path, 1);
        Debug.Log("[M0LoopAuto] 截图 " + path);
    }

    private static bool HasFlag(string flag)
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args == null) return false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == flag) return true;
        }
        return false;
    }
}