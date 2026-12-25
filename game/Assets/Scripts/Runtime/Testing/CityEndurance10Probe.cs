using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// r9 City 同进程连续 10 局整局耐久探针（仅在显式传 -city-endurance10=&lt;dir&gt; 时激活）：
///   - 每局通过生产 GameMenuController.RestartCity() 重开 City（与玩家点「再来一局」完全同源），开启自动领航跑完整 7.77km；
///   - 外部建议命令行附带：-city -cityauto -citytest-timescale=6（官方 P8/P8.1 同款倍速与自动领航开关，本探针不改 Time.timeScale）；
///   - 判据：10 局全部到达终点（FinishedReached / RideComplete / RouteS>=Total-4）、无单局卡死（180s 墙钟进度无推进即判卡死）、
///     无单局超时（900s 墙钟上限）；外部 Python 独立核对进程退出码、player.log 无 Exception/Error/Assert、FINISH 日志次数与 SHA256；
///   - 跨局场景重载次数 sceneReloadCount 如实记录（预注册对 City 10 局要求「无崩溃、无卡死超时、无异常日志、10 局均到终点」，与 M0 同场景不重建区分）。
/// </summary>
public sealed class CityEndurance10Probe : MonoBehaviour
{
    private string _dir;
    private string _evidencePath;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        string dir = null;
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] != null && args[i].StartsWith("-city-endurance10=", StringComparison.Ordinal))
                dir = args[i].Substring("-city-endurance10=".Length);
        }
        if (string.IsNullOrEmpty(dir)) return;
        GameObject go = new GameObject("[CityEndurance10Probe]");
        DontDestroyOnLoad(go);
        CityEndurance10Probe p = go.AddComponent<CityEndurance10Probe>();
        p._dir = Path.GetFullPath(dir);
        Directory.CreateDirectory(p._dir);
        p._evidencePath = Path.Combine(p._dir, "city-endurance10-evidence.json");
    }

    private static string Q(string s)
    {
        return "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    private void SaveEvidence(int completed, bool pass, bool stoppedEarly, string failReason, List<string> roundRows, int sceneReloads, float totalWallSec)
    {
        string json = "{\n  \"pass\": " + (pass ? "true" : "false")
            + ",\n  \"targetRounds\": 10"
            + ",\n  \"completedRounds\": " + completed
            + ",\n  \"stoppedEarly\": " + (stoppedEarly ? "true" : "false")
            + ",\n  \"failReason\": " + Q(failReason)
            + ",\n  \"sceneReloadCountBetweenRounds\": " + sceneReloads
            + ",\n  \"restartApiUsed\": \"GameMenuController.RestartCity() (production entry)\""
            + ",\n  \"totalWallSec\": " + totalWallSec.ToString("0.00", CultureInfo.InvariantCulture)
            + ",\n  \"updatedAt\": " + Q(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))
            + ",\n  \"rounds\": [\n    " + string.Join(",\n    ", roundRows.ToArray()) + "\n  ]\n}\n";
        string tmp = _evidencePath + ".tmp";
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        File.Copy(tmp, _evidencePath, true);
        File.Delete(tmp);
    }

    private IEnumerator Start()
    {
        Application.runInBackground = true;
        float tStart = Time.realtimeSinceStartup;
        float baseTimeScale = Time.timeScale;
        string[] launchArgs = Environment.GetCommandLineArgs();
        for (int ai = 0; ai < launchArgs.Length; ai++)
        {
            if (launchArgs[ai] != null && launchArgs[ai].StartsWith("-citytest-timescale=", StringComparison.Ordinal))
            {
                float parsedTs;
                if (float.TryParse(launchArgs[ai].Substring("-citytest-timescale=".Length), NumberStyles.Float, CultureInfo.InvariantCulture, out parsedTs) && parsedTs > 0f)
                    baseTimeScale = Mathf.Max(baseTimeScale, parsedTs);
            }
        }
        List<string> rows = new List<string>();
        int reloads = 0;
        bool pass = true;
        string failReason = "";

        for (int round = 1; round <= 10; round++)
        {
            // 确保当前处于 City 模式并初始化完成
            float enterDeadline = Time.realtimeSinceStartup + 120f;
            while (Time.realtimeSinceStartup < enterDeadline)
            {
                CityModeDirector cm0 = CityModeDirector.Instance;
                CityInteractionDirector it0 = CityInteractionDirector.Instance;
                if (cm0 != null && cm0.Active && it0 != null && it0.Initialized) break;
                yield return new WaitForSecondsRealtime(0.5f);
            }
            CityModeDirector cm = CityModeDirector.Instance;
            CityInteractionDirector it = CityInteractionDirector.Instance;
            if (cm == null || !cm.Active || it == null || !it.Initialized)
            {
                pass = false; failReason = "city_not_ready_round_" + round;
                SaveEvidence(round - 1, false, true, failReason, rows, reloads, Time.realtimeSinceStartup - tStart);
                Application.Quit(2);
                yield break;
            }

            // 每局确保自动领航开启、界面全关（生产 RestartCity 后可能保留 PlayerPrefs 状态）
            it.CancelShop();
            it.SetJournal(false);
            it.SetPhotoMode(false);
            cm.SetAutoPilot(true);
            Time.timeScale = baseTimeScale;

            float rWall0 = Time.realtimeSinceStartup;
            float rGame0 = Time.time;
            float maxS = cm.RouteS;
            float lastProgressAt = Time.realtimeSinceStartup;
            bool finished = false, stalled = false, timedOut = false;
            string finishLineSeen = "";

            while (Time.realtimeSinceStartup - rWall0 < 900f)
            {
                float s = cm.RouteS;
                if (s > maxS + 1.0f)
                {
                    maxS = s;
                    lastProgressAt = Time.realtimeSinceStartup;
                }
                bool fin = cm.FinishedReached || it.RideComplete || (cm.Data != null && cm.RouteS >= cm.Data.Total - 4f);
                if (fin)
                {
                    finished = true;
                    finishLineSeen = string.Format(CultureInfo.InvariantCulture, "routeS={0:F1} finishedReached={1} rideComplete={2}", cm.RouteS, cm.FinishedReached, it.RideComplete);
                    break;
                }
                if (Time.realtimeSinceStartup - lastProgressAt > 180f)
                {
                    stalled = true;
                    break;
                }
                yield return new WaitForSecondsRealtime(0.5f);
            }
            if (!finished && !stalled) timedOut = true;
            float durWall = Time.realtimeSinceStartup - rWall0;
            float durGame = Time.time - rGame0;

            rows.Add("{ \"round\": " + round
                + ", \"reachedFinish\": " + (finished ? "true" : "false")
                + ", \"stalled\": " + (stalled ? "true" : "false")
                + ", \"timedOut\": " + (timedOut ? "true" : "false")
                + ", \"endRouteS\": " + maxS.ToString("0.00", CultureInfo.InvariantCulture)
                + ", \"durationWallSec\": " + durWall.ToString("0.00", CultureInfo.InvariantCulture)
                + ", \"gameTimeSec\": " + durGame.ToString("0.00", CultureInfo.InvariantCulture)
                + ", \"wallet\": " + it.Wallet + ", \"mood\": " + it.Mood
                + ", \"note\": " + Q(finishLineSeen) + " }");

            Debug.Log("[CityEndurance10] ROUND_DONE #" + round + " finish=" + finished + " stalled=" + stalled + " timeout=" + timedOut
                + " wallSec=" + durWall.ToString("F1", CultureInfo.InvariantCulture) + " maxS=" + maxS.ToString("F1", CultureInfo.InvariantCulture));

            if (!finished)
            {
                pass = false;
                failReason = stalled ? ("stalled_round_" + round) : ("timeout_round_" + round);
                SaveEvidence(round - (finished ? 0 : 1), false, true, failReason, rows, reloads, Time.realtimeSinceStartup - tStart);
                yield return new WaitForSecondsRealtime(1.0f);
                Application.Quit(stalled ? 5 : 6);
                yield break;
            }

            SaveEvidence(round, false, false, "in_progress", rows, reloads, Time.realtimeSinceStartup - tStart);

            // 模拟玩家在结算页停留片刻后点「再来一局」
            yield return new WaitForSecondsRealtime(3.0f);
            if (round < 10)
            {
                GameMenuController.RestartCity();
                reloads++;
                Time.timeScale = baseTimeScale;
                yield return new WaitForSecondsRealtime(2.5f);
                // 等待旧场景卸载与新场景 City 就绪
                float rw = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - rw < 90f)
                {
                    CityModeDirector cmN = CityModeDirector.Instance;
                    CityInteractionDirector itN = CityInteractionDirector.Instance;
                    if (cmN != null && cmN.Active && itN != null && itN.Initialized && !itN.RideComplete) break;
                    yield return new WaitForSecondsRealtime(0.5f);
                }
                Time.timeScale = baseTimeScale;
            }
        }

        SaveEvidence(10, pass, false, failReason, rows, reloads, Time.realtimeSinceStartup - tStart);
        Debug.Log("[CityEndurance10] ALL_DONE completedRounds=10 pass=" + pass);
        yield return new WaitForSecondsRealtime(1.0f);
        Application.Quit(pass ? 0 : 7);
    }
}
