using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// r8 W4 微应对包内真实 UI 输入取证桥（仅显式传 -w4-ui-probe=&lt;dir&gt; 时启动，正常玩家零影响）。
/// 职责严格限定为：进入 City → 通过生产 TriggerEvent 触发带微应对的非模态事件横幅 →
/// 实时写出按钮精确屏幕像素中心与当前微应对状态 → 按外部指令文件截图或切换下一个微应对事件。
/// 本桥【绝不调用 OfferMicroResponse】，所有 used=true 与反馈文字变化必须由外部真实键盘/鼠标输入触发。
/// </summary>
public sealed class W4UiProbeBridge : MonoBehaviour
{
    private string _dir;
    private string _statePath;
    private string _cmdPath;
    private string _logPath;
    private string _lastCmd = "";
    private bool _manualOpenMode;
    private string _requestedEventId = "";
    private bool _openingCmd;
    private string _activeSpecificId = "";
    private readonly List<string> _eventsLog = new List<string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        string dir = null;
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] != null && args[i].StartsWith("-w4-ui-probe=", StringComparison.Ordinal))
                dir = args[i].Substring("-w4-ui-probe=".Length);
        }
        if (string.IsNullOrEmpty(dir)) return;
        GameObject go = new GameObject("[W4UiProbeBridge]");
        DontDestroyOnLoad(go);
        W4UiProbeBridge b = go.AddComponent<W4UiProbeBridge>();
        b._dir = Path.GetFullPath(dir);
        b._statePath = Path.Combine(b._dir, "w4-ui-state.json");
        b._cmdPath = Path.Combine(b._dir, "w4-ui-command.txt");
        b._logPath = Path.Combine(b._dir, "w4-ui-shots.json");
        Directory.CreateDirectory(b._dir);
    }

    private static string Q(string s)
    {
        if (s == null) return "\"\"";
        return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "") + "\"";
    }

    private static string F(float v)
    {
        return v.ToString("0.0", CultureInfo.InvariantCulture);
    }

    private void Log(string msg)
    {
        Debug.Log("[W4UiProbe] " + msg);
    }

    private IEnumerator Start()
    {
        Application.runInBackground = true;
        foreach (VehicleGarage vg in FindObjectsOfType<VehicleGarage>(true))
        {
            if (vg == null) continue;
            vg.HideGarage();
            vg.SetUiLocked(false);
        }
        Time.timeScale = 1f;
        Log("BEGIN enter City dir=" + _dir);
        // 与 GameMenuController.StartCity() 完全同源的生产进入路径（LaunchOverride=1 + 重载当前场景）。
        CityModeDirector.LaunchOverride = 1;
        Time.timeScale = 1f;
        M0Input.InputLocked = false;
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);

        float t0 = Time.realtimeSinceStartup;
        while (Time.realtimeSinceStartup - t0 < 120f)
        {
            CityModeDirector city = CityModeDirector.Instance;
            CityInteractionDirector it = CityInteractionDirector.Instance;
            if (city != null && city.Active && it != null && it.Initialized) break;
            yield return new WaitForSecondsRealtime(0.25f);
        }
        yield return new WaitForSecondsRealtime(1.2f);
        CityModeDirector cm = CityModeDirector.Instance;
        CityMainlineDirector ml = cm != null && cm.Mainline != null ? cm.Mainline : CityMainlineDirector.Instance;
        float w1 = Time.realtimeSinceStartup;
        while ((ml == null || !ml.ConfigLoaded || ml.Session == null) && Time.realtimeSinceStartup - w1 < 90f)
        {
            ml = cm != null && cm.Mainline != null ? cm.Mainline : CityMainlineDirector.Instance;
            yield return new WaitForSecondsRealtime(0.25f);
        }
        if (ml == null || ml.Session == null || !ml.ConfigLoaded)
        {
            Log("FAIL mainline not ready");
            WriteState(false, "mainline-not-ready", "none");
            Application.Quit(2);
            yield break;
        }

        string[] candidates = { "T01", "W01", "F01", "F02", "R06" };
        int candIdx = 0;
        bool opened = false;
        string activeId = "";
        yield return OpenNextMicroEvent(ml, candidates, 0, delegate(bool ok, string id, int nextIdx) {
            opened = ok;
            activeId = id;
            candIdx = nextIdx;
        });
        if (!opened)
        {
            Log("FAIL could not open non-modal micro response banner");
            WriteState(false, "open-micro-failed", "none");
            Application.Quit(3);
            yield break;
        }

        Time.timeScale = 1f;
        M0Input.InputLocked = false;
        Log("MICRO BANNER READY event=" + activeId + " mc=" + ml.Session.ActiveMicroResponseCount);
        WriteState(true, "ready", activeId);
        float lastWrite = 0f;
        int nudgeGuard = 0;
        while (true)
        {
            if (Time.realtimeSinceStartup - lastWrite >= 0.2f)
            {
                lastWrite = Time.realtimeSinceStartup;
                string phase = (ml.Session.AutoBannerOpen && ml.Session.ActiveMicroResponseCount >= 2) ? "ready" : "waiting-banner";
                WriteState(phase == "ready", phase, ml.Session.ActiveEventId);
            }

            // 防止非模态横幅自然超期关闭导致取证中断：若横幅关闭且当前没有在处理指令，自动重新触发当前事件。
            // r9：外部显式发送 open <eventId> 后进入手动模式，不再由桥自动重触发或代关旧弹窗，保证外部键鼠干净控制。
            if (!_manualOpenMode && !ml.Session.AutoBannerOpen)
            {
                nudgeGuard++;
                if (nudgeGuard % 15 == 1)
                {
                    if (ml.Session.ChoiceModalOpen) ml.ChooseActiveOption(0);
                    ml.TriggerEvent(activeId);
                }
            }

            if (File.Exists(_cmdPath))
            {
                string cmd = "";
                try { cmd = File.ReadAllText(_cmdPath, Encoding.UTF8).Trim(); } catch { }
                if (!string.IsNullOrEmpty(cmd) && cmd != _lastCmd)
                {
                    _lastCmd = cmd;
                    string[] parts = cmd.Split(' ');
                    if (parts[0] == "shot" && parts.Length >= 2)
                    {
                        string name = parts[1];
                        yield return new WaitForSecondsRealtime(0.25f);
                        string p = Path.Combine(_dir, name);
                        ScreenCapture.CaptureScreenshot(p);
                        bool usedAny = false;
                        string usedCsv = "";
                        for (int i = 0; i < ml.Session.ActiveMicroResponseCount && i < 3; i++)
                        {
                            bool u = ml.Session.IsMicroResponseUsed(i);
                            if (u) usedAny = true;
                            usedCsv += (i == 0 ? "" : ",") + (u ? "1" : "0");
                        }
                        string fb = ml.Session.CurrentBannerMicroFeedback ?? "";
                        _eventsLog.Add("{\"file\":" + Q(name) + ",\"eventId\":" + Q(ml.Session.ActiveEventId)
                            + ",\"usedCsv\":" + Q(usedCsv) + ",\"feedback\":" + Q(fb) + ",\"utc\":\"" + DateTime.UtcNow.ToString("o") + "\"}");
                        File.WriteAllText(_logPath, "{\n  \"shots\": [\n    " + string.Join(",\n    ", _eventsLog.ToArray()) + "\n  ]\n}\n", new UTF8Encoding(false));
                        Log("SHOT " + name + " used=" + usedCsv + " fb=" + fb);
                        yield return new WaitForSecondsRealtime(0.65f);
                    }
                    else if (parts[0] == "open" && parts.Length >= 2)
                    {
                        string targetId = parts[1].Trim();
                        _manualOpenMode = true;
                        _requestedEventId = targetId;
                        if (!_openingCmd)
                            StartCoroutine(OpenSpecificClean(ml, targetId));
                    }
                    else if (parts[0] == "next")
                    {
                        int nextC = (candIdx + 1) % candidates.Length;
                        // 若当前横幅还在，先切到另一个候选事件测试多事件覆盖
                        yield return OpenNextMicroEvent(ml, candidates, nextC, delegate(bool ok, string id, int ni) {
                            if (ok) { activeId = id; candIdx = ni; }
                        });
                        Log("NEXT -> " + activeId);
                    }
                    else if (parts[0] == "quit")
                    {
                        Log("QUIT requested");
                        WriteState(true, "quit", activeId);
                        yield return new WaitForSecondsRealtime(0.4f);
                        Application.Quit(0);
                        yield break;
                    }
                    try { if (File.Exists(_cmdPath)) File.Delete(_cmdPath); } catch { }
                }
            }
            yield return null;
        }
    }

    private IEnumerator OpenNextMicroEvent(CityMainlineDirector ml, string[] candidates, int startIdx, Action<bool, string, int> done)
    {
        // 最多完整尝试两轮候选，找到非模态且 ActiveMicroResponseCount>=2 的横幅。
        for (int round = 0; round < 2; round++)
        {
            for (int k = 0; k < candidates.Length; k++)
            {
                int idx = (startIdx + k) % candidates.Length;
                string id = candidates[idx];
                if (ml.Session.ChoiceModalOpen) ml.ChooseActiveOption(0);
                // 等旧非模态横幅自然关闭（最多 14s），避免同屏新横幅覆盖旧横幅状态。
                float wt = 0f;
                while (ml.Session.AutoBannerOpen && wt < 14f)
                {
                    yield return new WaitForSecondsRealtime(0.3f);
                    wt += 0.3f;
                }
                bool trig = ml.TriggerEvent(id);
                yield return new WaitForSecondsRealtime(0.9f);
                if (ml.Session.ChoiceModalOpen)
                {
                    // 若该事件在当前配置下为模态选择，则关掉它继续找纯微应对非模态事件
                    ml.ChooseActiveOption(0);
                    yield return new WaitForSecondsRealtime(0.4f);
                }
                if (trig && ml.Session.AutoBannerOpen && ml.Session.ActiveMicroResponseCount >= 2)
                {
                    done(true, ml.Session.ActiveEventId, idx);
                    yield break;
                }
            }
        }
        done(false, "", startIdx);
    }

    private IEnumerator OpenSpecificClean(CityMainlineDirector ml, string targetId)
    {
        _openingCmd = true;
        // 绝不调用 ChooseActiveOption / OfferMicroResponse：只等待旧横幅/弹窗自然消失（最多 12s），或由外部真实输入关闭。
        float wt = 0f;
        while ((ml.Session.AutoBannerOpen || ml.Session.ChoiceModalOpen) && wt < 12f)
        {
            WriteState(true, "waiting-clean", ml.Session.ActiveEventId);
            yield return new WaitForSecondsRealtime(0.2f);
            wt += 0.2f;
        }
        if (ml.Session.AutoBannerOpen || ml.Session.ChoiceModalOpen)
        {
            Log("OPEN-SPECIFIC FAIL still busy target=" + targetId);
            WriteState(false, "busy-timeout", ml.Session.ActiveEventId);
            _openingCmd = false;
            yield break;
        }
        bool trig = ml.TriggerEvent(targetId);
        _activeSpecificId = targetId;
        Log("OPEN-SPECIFIC requested=" + targetId + " trig=" + trig);
        float t0 = Time.realtimeSinceStartup;
        while (Time.realtimeSinceStartup - t0 < 0.35f)
        {
            yield return null;
        }
        WriteState(trig, "opened-specific", ml.Session.ActiveEventId);
        _openingCmd = false;
    }

    private void WriteState(bool ok, string phase, string eventId)
    {
        CityMainlineDirector ml = CityMainlineDirector.Instance;
        CityModeDirector cm = CityModeDirector.Instance;
        if (ml == null && cm != null) ml = cm.Mainline;
        bool used0 = false, used1 = false, used2 = false;
        int mc = 0;
        string fb = "";
        bool bannerOpen = false;
        if (ml != null && ml.Session != null)
        {
            mc = ml.Session.ActiveMicroResponseCount;
            bannerOpen = ml.Session.AutoBannerOpen;
            if (mc > 0) used0 = ml.Session.IsMicroResponseUsed(0);
            if (mc > 1) used1 = ml.Session.IsMicroResponseUsed(1);
            if (mc > 2) used2 = ml.Session.IsMicroResponseUsed(2);
            fb = ml.Session.CurrentBannerMicroFeedback ?? "";
        }
        Vector2 c0 = CityHud.LastMicroButtonCenters[0];
        Vector2 c1 = CityHud.LastMicroButtonCenters[1];
        Vector2 c2 = CityHud.LastMicroButtonCenters[2];
        string s = "{\n"
            + "  \"ok\": " + (ok ? "true" : "false") + ",\n"
            + "  \"phase\": " + Q(phase) + ",\n"
            + "  \"screenW\": " + Screen.width + ", \"screenH\": " + Screen.height + ",\n"
            + "  \"eventId\": " + Q(eventId) + ",\n"
            + "  \"autoBannerOpen\": " + (bannerOpen ? "true" : "false") + ",\n"
            + "  \"microCount\": " + mc + ",\n"
            + "  \"buttonCount\": " + CityHud.LastMicroButtonCount + ",\n"
            + "  \"used\": [" + (used0 ? "true" : "false") + "," + (used1 ? "true" : "false") + "," + (used2 ? "true" : "false") + "],\n"
            + "  \"feedback\": " + Q(fb) + ",\n"
            + "  \"btnCenters\": [[" + F(c0.x) + "," + F(c0.y) + "],[" + F(c1.x) + "," + F(c1.y) + "],[" + F(c2.x) + "," + F(c2.y) + "]]\n"
            + "}\n";
        if (ml != null && ml.Session != null)
        {
            string cJson = "  \"choiceModalOpen\": " + (ml.Session.ChoiceModalOpen ? "true" : "false")
                + ",\n  \"choiceCount\": " + ml.Session.ActiveChoiceCount
                + ",\n  \"choicesLeftSec\": " + F(ml.Session.ChoicesLeftSec)
                + ",\n  \"choiceButtonCount\": " + CityHud.LastChoiceButtonCount
                + ",\n  \"choiceBtnCenters\": [[" + F(CityHud.LastChoiceButtonCenters[0].x) + "," + F(CityHud.LastChoiceButtonCenters[0].y) + "], ["
                + F(CityHud.LastChoiceButtonCenters[1].x) + "," + F(CityHud.LastChoiceButtonCenters[1].y) + "], ["
                + F(CityHud.LastChoiceButtonCenters[2].x) + "," + F(CityHud.LastChoiceButtonCenters[2].y) + "]]\n}\n";
            int closeIdx = s.LastIndexOf('}');
            if (closeIdx >= 0) s = s.Substring(0, closeIdx) + cJson;
        }
        try
        {
            string tmp = _statePath + ".tmp";
            File.WriteAllText(tmp, s, new UTF8Encoding(false));
            File.Copy(tmp, _statePath, true);
            File.Delete(tmp);
        }
        catch { }
    }
}
