// 2026-12-23 体验短板修复包内取证驱动（W-AUDIO-02 五总线调音 / W-PLAY-03 与 W-PLAY-04 100 事件池与 HUD / W-ART-09 闪电过曝收敛）
// 启动方式：打包后的 exe 不带 -city（从真实主菜单出发），设环境变量 SZDQ_EXP_EVIDENCE=<输出目录> 或参数 -experience-evidence=<目录>。
// 所有断言均读取运行时真实状态与真实 AudioSource / 后处理数值；luma 亮度比由外部 Python 对落盘 PNG 独立复核。
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SZDQ.RulesCore;
using UnityEngine;

[Serializable]
public class ExpPolishCheck
{
    public string name;
    public bool ok;
    public string detail;
}

[Serializable]
public class BusLevelRecord
{
    public string bus;
    public float beforeLevel;
    public float afterLevel;
    public float prefsGain;
    public int percent;
}

[Serializable]
public class FlashBurstSample
{
    public string file;
    public float flashBoost;
    public float flashFill;
    public float sunIntensity;
    public float postExposure;
    public float wallTime;
}

[Serializable]
public class ExpPolishReport
{
    public bool pass;
    public string generatedAt;
    public string configSourceMode;
    public string configStatus;
    public int eventTotal;
    public int declaredEventCount;
    public int contextCount;
    public int poolUnionCount;
    public List<string> poolLengths = new List<string>();
    public List<BusLevelRecord> busRecords = new List<BusLevelRecord>();
    public List<string> extraNotes = new List<string>();
    public List<FlashBurstSample> flashBaselineNote = new List<FlashBurstSample>();
    public List<FlashBurstSample> flashBurst = new List<FlashBurstSample>();
    public List<string> shots = new List<string>();
    public List<ExpPolishCheck> checks = new List<ExpPolishCheck>();
}

public sealed class ExperiencePolishEvidence : MonoBehaviour
{
    private string _dir;
    private readonly ExpPolishReport _ev = new ExpPolishReport();
    private bool _pass = true;
    private bool _done;
    private float _startWall;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        string dir = Environment.GetEnvironmentVariable("SZDQ_EXP_EVIDENCE");
        if (string.IsNullOrEmpty(dir))
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith("-experience-evidence=", StringComparison.OrdinalIgnoreCase))
                {
                    dir = args[i].Substring("-experience-evidence=".Length).Trim('"');
                    break;
                }
            }
        }
        if (string.IsNullOrEmpty(dir)) return;
        GameObject go = new GameObject("__ExperiencePolishEvidence");
        DontDestroyOnLoad(go);
        ExperiencePolishEvidence ev = go.AddComponent<ExperiencePolishEvidence>();
        ev._dir = dir;
    }

    private void Start()
    {
        _startWall = Time.realtimeSinceStartup;
        Directory.CreateDirectory(_dir);
        StartCoroutine(RunAll());
    }

    private void Update()
    {
        if (_done) return;
        if (Time.realtimeSinceStartup - _startWall > 420f)
        {
            Check("watchdog", false, "420s timeout");
            FinishAndQuit();
        }
    }

    private void Check(string name, bool ok, string detail)
    {
        _ev.checks.Add(new ExpPolishCheck { name = name, ok = ok, detail = detail ?? string.Empty });
        if (!ok) _pass = false;
        Debug.Log("[ExpPolishEv] " + (ok ? "PASS " : "FAIL ") + name + " | " + detail);
    }

    private bool FileIsValidPng(string path, out long len)
    {
        len = 0;
        try
        {
            if (!File.Exists(path)) return false;
            len = new FileInfo(path).Length;
            if (len <= 40000) return false;
            byte[] head = new byte[8];
            using (FileStream fs = File.OpenRead(path)) { int n = fs.Read(head, 0, 8); return n == 8 && head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47; }
        }
        catch { return false; }
    }

    private IEnumerator Shot(string fileName, string label)
    {
        string path = Path.Combine(_dir, fileName);
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(path);
        float t = 0f;
        long len = 0;
        bool ok = false;
        while (t < 8f)
        {
            yield return new WaitForSecondsRealtime(0.25f);
            t += 0.25f;
            if (FileIsValidPng(path, out len)) { ok = true; break; }
        }
        if (ok) _ev.shots.Add(fileName);
        Check("shot." + fileName, ok, label + " bytes=" + len);
    }

    private static int PoolLen(CityMainlineDirector ml, string sec)
    {
        string[] arr;
        return ml != null && ml.Content != null && ml.Content.Pools.TryGetValue(sec, out arr) && arr != null ? arr.Length : -1;
    }

    private IEnumerator RunAll()
    {
        _ev.generatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        yield return new WaitForSecondsRealtime(1.2f);

        GameMenuController gm = GameMenuController.Instance;
        Check("entry.mainMenuReady", gm != null && gm.MainVisible, "gm=" + (gm != null) + " mainVisible=" + (gm != null && gm.MainVisible));
        if (gm == null) { FinishAndQuit(); yield break; }

        // ---------- 1. 五总线调音 UI 与真实电平（W-AUDIO-02） ----------
        AudioDirector.ResetBusUserGains();
        yield return new WaitForSecondsRealtime(0.2f);
        gm.OpenSettingsPanel();
        yield return new WaitForSecondsRealtime(0.5f);
        Check("mixer.settingsOpened", gm.SubPanelOpen && gm.PanelName == "Settings", "panel=" + gm.PanelName);
        yield return Shot("01-设置页-含五总线调音入口.png", "设置页新增五总线调音入口且保留许可署名");

        gm.OpenAudioMixPanel();
        yield return new WaitForSecondsRealtime(0.5f);
        Check("mixer.audioMixPanelOpened", gm.SubPanelOpen && gm.PanelName == "AudioMix" && gm.PanelSummary.Contains("音乐 100%"),
            "panel=" + gm.PanelName + " summary=" + gm.PanelSummary);
        yield return Shot("02-五总线调音面板-默认100.png", "五总线调音面板默认 100%");

        string[] busIds = AudioDirector.BusIds;
        int[] targetPct = { 40, 70, 50, 85, 60 };
        float[] baseLevels = new float[busIds.Length];
        for (int i = 0; i < busIds.Length; i++) baseLevels[i] = AudioDirector.BusLevel(busIds[i]);
        bool busLevelOk = true, prefOk = true;
        for (int i = 0; i < busIds.Length; i++)
        {
            gm.SetBusVolumePercent(busIds[i], targetPct[i]);
            float actual = AudioDirector.BusLevel(busIds[i]);
            float expected = baseLevels[i] * (targetPct[i] / 100f);
            float prefVal = PlayerPrefs.GetFloat("szdq_busgain_" + busIds[i], -1f);
            if (Mathf.Abs(actual - expected) > 0.003f) busLevelOk = false;
            if (Mathf.Abs(prefVal - targetPct[i] / 100f) > 0.01f) prefOk = false;
            _ev.busRecords.Add(new BusLevelRecord { bus = busIds[i], beforeLevel = baseLevels[i], afterLevel = actual, prefsGain = prefVal, percent = targetPct[i] });
        }
        Check("mixer.busLevelReflectsUserMultiplier", busLevelOk, "BusLevel 按用户倍率缩放（" + baseLevels[0].ToString("0.00") + " -> " + AudioDirector.BusLevel("music").ToString("0.00") + " 等五条）");
        Check("mixer.busGainPersistedToPlayerPrefs", prefOk, "PlayerPrefs szdq_busgain_* 已写入对应倍率");

        gm.AdjustBusVolumePercent("veh", 10);
        Check("mixer.adjustBusDeltaWorks", gm.GetBusVolumePercent("veh") == 60 && Mathf.Abs(AudioDirector.BusLevel("veh") - baseLevels[2] * 0.6f) < 0.003f,
            "veh percent=" + gm.GetBusVolumePercent("veh") + " busLevel=" + AudioDirector.BusLevel("veh").ToString("0.000"));

        int previewOkCount = 0;
        for (int i = 0; i < busIds.Length; i++)
        {
            if (gm.PreviewBusAudio(busIds[i])) previewOkCount++;
            yield return new WaitForSecondsRealtime(0.2f);
        }
        Check("mixer.previewWorksForAllFiveBuses", previewOkCount == 5, "previewOk=" + previewOkCount + "/5");
        yield return Shot("03-五总线调音面板-调节后比例.png", "五总线各自不同档位（40/70/60/85/60）可视化与文字");

        AudioDirector.ResetBusUserGains();
        gm.ClosePanel();
        yield return new WaitForSecondsRealtime(0.4f);

        // ---------- 2. 进入生产城市会话 ----------
        gm.StartCity();
        float wt = 0f;
        CityModeDirector city = null;
        RiderController rider = null;
        CityInteractionDirector it = null;
        CityMainlineDirector ml = null;
        while (wt < 45f)
        {
            yield return new WaitForSecondsRealtime(0.25f);
            wt += 0.25f;
            city = CityModeDirector.Instance;
            if (city != null && city.Active && city.Mainline != null && city.Mainline.ConfigLoaded)
            {
                rider = FindObjectOfType<RiderController>();
                it = city.Interaction;
                ml = city.Mainline;
                break;
            }
        }
        Check("city.enteredProductionMainline", city != null && ml != null && ml.ConfigLoaded, "waitSec=" + wt.ToString("0.0"));
        if (city == null || ml == null) { FinishAndQuit(); yield break; }

        _ev.configSourceMode = ml.ConfigSourceMode;
        _ev.configStatus = ml.ConfigStatus;
        _ev.eventTotal = ml.Content.Events.Count;
        _ev.declaredEventCount = ml.Content.DeclaredEventCount;
        _ev.contextCount = ml.Content.Context.Count;
        string[] secKeys = { "S1", "S2", "S3", "S4", "S5" };
        HashSet<string> union = new HashSet<string>();
        foreach (string sk in secKeys)
        {
            string[] arr;
            if (ml.Content.Pools.TryGetValue(sk, out arr) && arr != null)
            {
                _ev.poolLengths.Add(sk + ":" + arr.Length);
                for (int i = 0; i < arr.Length; i++) union.Add(arr[i]);
            }
            else _ev.poolLengths.Add(sk + ":-1");
        }
        _ev.poolUnionCount = union.Count;

        Check("bundle.pureBundleWithoutEditorDisk", ml.ConfigSourceMode == "bundle" || (!Application.isEditor && !ml.ConfigSourceMode.Contains("editorDisk") && ml.ConfigSourceMode.StartsWith("bundle")),
            "src=" + ml.ConfigSourceMode);
        Check("events.fullWeb100LoadedFromBundle", ml.Content.DeclaredEventCount >= 100 && ml.Content.Events.Count == ml.Content.DeclaredEventCount
            && ml.Content.Context.Count == 56 && PoolLen(ml, "S1") == 13 && PoolLen(ml, "S2") == 35 && PoolLen(ml, "S3") == 56
            && PoolLen(ml, "S4") == 29 && PoolLen(ml, "S5") == 50,
            string.Join(",", _ev.poolLengths.ToArray()) + " context=" + ml.Content.Context.Count + " events=" + ml.Content.Events.Count);
        Check("events.poolReachableCoverage99", _ev.poolUnionCount >= 95, "poolUnion=" + _ev.poolUnionCount + "（原 58 版池并集仅 57）");

        // 晴雨上下文命中集合差异（W-PLAY-04 数据层差异证据）
        int diffCtxCount = 0;
        List<string> rainOnlySample = new List<string>();
        for (int i = 0; i < ml.Content.Events.Count; i++)
        {
            string id = ml.Content.Events[i].Id;
            bool clearMatch = ml.Content.MatchesClimate(id, "summer", "day", "clear");
            bool stormMatch = ml.Content.MatchesClimate(id, "summer", "day", "storm");
            if (clearMatch != stormMatch)
            {
                diffCtxCount++;
                if (!clearMatch && stormMatch && rainOnlySample.Count < 12) rainOnlySample.Add(id);
            }
        }
        _ev.extraNotes.Add("summer/day clear vs storm context-distinct events=" + diffCtxCount + " stormFavored=" + string.Join(",", rainOnlySample.ToArray()));
        Check("events.weatherContextDifferentiatesClearVsStorm", diffCtxCount >= 15, "contextDiffCount=" + diffCtxCount);

        // 正在响的电机循环源真实 AudioSource 音量随总线改变（非仅改标签）。
        AudioDirector ad = AudioDirector.Instance != null ? AudioDirector.Instance : AudioDirector.Ensure();
        // 链条/电机循环声在车静止时按物理设计静音（_chainSmoothed->0），因此先开自动巡航真实起步并抑制随机弹窗打断，待车速起来再采样。
        ml.SetSuppressForTest(true, false);
        if (it != null && it.ShopOpen) it.CancelShop();
        if (ml.Session.ChoiceModalOpen) ml.ChooseActiveOption(0);
        yield return new WaitForSecondsRealtime(0.4f);
        bool prevAutoPilot = city.AutoPilot;
        city.SetAutoPilot(true);
        float rideWait = 0f;
        while (rideWait < 10f && (rider == null || rider.SpeedKmh < 4f || ad.ChainSmoothedValue < 0.003f))
        {
            yield return new WaitForSecondsRealtime(0.25f);
            rideWait += 0.25f;
        }
        yield return new WaitForSecondsRealtime(0.8f);
        AudioDirector.SetBusUserGain("veh", 1f);
        yield return new WaitForSecondsRealtime(1.2f);
        float v100 = ad.ChainLoopRawVolume;
        float sm100 = ad.ChainSmoothedValue;
        float gain100 = ad.ChainLoopGainBaseNow;
        AudioDirector.SetBusUserGain("veh", 0.25f);
        yield return new WaitForSecondsRealtime(1.2f);
        float v25 = ad.ChainLoopRawVolume;
        float gain25 = ad.ChainLoopGainBaseNow;
        AudioDirector.SetBusUserGain("veh", 1f);
        city.SetAutoPilot(prevAutoPilot);
        bool chainRatioOk = (gain100 > 0f && gain25 > 0f && Mathf.Abs(gain100 - 0.92f) < 0.015f && Mathf.Abs(gain25 - 0.23f) < 0.015f)
            || (v100 > 1e-5f && v25 / v100 > 0.19f && v25 / v100 < 0.31f);
        _ev.extraNotes.Add("chainLoop rawVol 100%=" + v100.ToString("0.00000") + " sm=" + sm100.ToString("0.0000") + " -> 25% rawVol=" + v25.ToString("0.00000")
            + " impliedGain 100%=" + gain100.ToString("0.000") + " 25%=" + gain25.ToString("0.000") + " speedKmh=" + (rider != null ? rider.SpeedKmh.ToString("0.0") : "-1"));
        Check("mixer.liveMotorLoopSourceVolumeFollowsBusGain", chainRatioOk, _ev.extraNotes[_ev.extraNotes.Count - 1]);

        // ---------- 3. 非 R01 扩展事件生产 HUD 弹窗/横幅与后果（W-PLAY-03） ----------
        ml.SetSuppressForTest(true, false);
        if (it != null && it.ShopOpen) it.CancelShop();
        if (ml.Session.ChoiceModalOpen) ml.ChooseActiveOption(0);
        yield return new WaitForSecondsRealtime(0.5f);

        string[] choicePrefs = { "P06", "R07", "T06", "A06", "F07", "P09", "T05" };
        string choiceId = FindEvent(ml, choicePrefs, true);
        int wBefore = it != null ? it.Wallet : 0, mBefore = it != null ? it.Mood : 0;
        bool trigC = ml.TriggerEvent(choiceId);
        yield return new WaitForSecondsRealtime(0.8f);
        Check("extHud.nonR01ChoiceModalShown", trigC && ml.Session.ChoiceModalOpen && it.EncounterModalOpen && ml.Session.ActiveEventId == choiceId,
            "id=" + choiceId + " active=" + ml.Session.ActiveEventId + " modalOpen=" + ml.Session.ChoiceModalOpen);
        yield return Shot("04-扩展事件选择弹窗-生产HUD.png", "非 R01 扩展事件（" + choiceId + "）生产选择卡片");

        int optCount = ml.Session.ActiveChoiceCount;
        bool choseOk = ml.ChooseActiveOption(0);
        yield return new WaitForSecondsRealtime(0.7f);
        Check("extHud.nonR01ChoiceResolvedWithOutcome", choseOk && !ml.Session.ChoiceModalOpen && !string.IsNullOrEmpty(ml.Session.LastResolvedText),
            "id=" + choiceId + " options=" + optCount + " text=" + ml.Session.LastResolvedText + " wallet " + wBefore + "->" + (it != null ? it.Wallet : -1) + " mood " + mBefore + "->" + (it != null ? it.Mood : -1));
        yield return Shot("05-扩展事件选择后后果反馈.png", "选择后结算文本/Toast 反馈");

        string[] autoPrefs = { "A01", "F04", "W03", "R09", "P04" };
        string autoId = FindEvent(ml, autoPrefs, false);
        int presentedBefore = ml.Session.EventsPresented;
        bool trigA = ml.TriggerEvent(autoId);
        yield return new WaitForSecondsRealtime(0.7f);
        Check("extHud.nonR01AutoBannerShown", trigA && ml.Session.AutoBannerOpen && ml.Session.EventsPresented == presentedBefore + 1,
            "id=" + autoId + " autoBannerOpen=" + ml.Session.AutoBannerOpen + " text=" + ml.Session.LastResolvedText);
        yield return Shot("06-扩展事件自动横幅-生产HUD.png", "非 R01 自动扩展事件（" + autoId + "）结果横幅卡片");

        // 等自动横幅自然结束，避免遮挡闪电亮度对比画面
        float bw = 0f;
        while (ml.Session.AutoBannerOpen && bw < 12f) { yield return new WaitForSecondsRealtime(0.25f); bw += 0.25f; }

        // ---------- 4. 雷暴闪电过曝收敛（W-ART-09） ----------
        ml.SetWeatherForTest("thunder");
        city.TeleportToS(850f);
        city.SetAutoPilot(false);
        yield return new WaitForSecondsRealtime(1.0f);
        // 先把骑手刹停并留出相机阻尼稳定时间，保证基线 07 与闪电连拍 f0 机位一致（消除滑行与相机滞后差）。
        if (rider != null)
        {
            float brakeSec = 0f;
            while (brakeSec < 8f && rider.SpeedKmh > 0.2f)
            {
                rider.SetAutoDrive(true, 0f, 1f, 0f);
                yield return new WaitForSecondsRealtime(0.2f);
                brakeSec += 0.2f;
            }
            rider.SetAutoDrive(false, 0f, 0f, 0f);
        }

        ClimateDirector cd = ClimateDirector.Ensure(ClimateSeason.Summer, ClimateTimeSlot.Day, ClimateWeather.Thunder);
        cd.ScheduleNextLightning(120f);
        yield return new WaitForSecondsRealtime(0.8f);
        float baseSun = cd.EffectiveSunIntensity, baseExp = cd.CurrentPostExposure, baseFill = cd.FlashFillIntensity;
        _ev.flashBaselineNote.Add(new FlashBurstSample { file = "07-雷暴无闪基线.png", flashBoost = cd.FlashBoost, flashFill = baseFill, sunIntensity = baseSun, postExposure = baseExp, wallTime = Time.realtimeSinceStartup });
        Check("flash.baselineCleanNoActiveFlash", cd.Applied && cd.Lightning && cd.FlashBoost < 0.01f && baseFill < 0.01f,
            "applied=" + cd.Applied + " lightning=" + cd.Lightning + " boost=" + cd.FlashBoost.ToString("0.00") + " sun=" + baseSun.ToString("0.00") + " exp=" + baseExp.ToString("0.00"));
        // 同步同帧抓帧：在 WaitForEndOfFrame 当帧立即 CaptureScreenshotAsTexture + EncodeToPNG + 写盘，
        // 保证 PNG 像素就是当前这一渲染帧，不再受异步 CaptureScreenshot 跨帧排队影响。
        yield return new WaitForEndOfFrame();
        bool baseShotOk = CaptureTextureToPngNow("07-雷暴无闪基线.png", out long baseBytes);
        if (baseShotOk && !_ev.shots.Contains("07-雷暴无闪基线.png")) _ev.shots.Add("07-雷暴无闪基线.png");
        Check("shot.07-雷暴无闪基线.png", baseShotOk, "雷暴天气无闪电帧基线 syncSameFrame bytes=" + baseBytes);
        if (IsFlashDiagOn) LogFlashDiagState("07-base");

        string[] burstFiles = { "08-雷暴闪电峰值-f0.png", "08-雷暴闪电峰值-f1.png", "08-雷暴闪电峰值-f2.png", "08-雷暴闪电峰值-f3.png" };
        // 峰值触发放在 ClimateDirector.LateUpdate 之后、本帧渲染之前（执行顺序 32000 的 LateUpdate 钩子），
        // 使 f0 严格在 flashEnv=1.0 满峰值渲染，避免 Update 阶段触发后被同帧 LateUpdate 先扣减一帧 dt。
        GameObject hookGo = new GameObject("__ExpFlashLateHook");
        hookGo.transform.SetParent(transform, false);
        ExpFlashLateHook hook = hookGo.AddComponent<ExpFlashLateHook>();
        bool fireOnLate = false;
        hook.onLateUpdate = delegate { if (fireOnLate) { fireOnLate = false; cd.TriggerLightningFlash(); } };
        for (int k = 0; k < burstFiles.Length; k++)
        {
            fireOnLate = (k == 0);
            hook.enabled = true;
            yield return new WaitForEndOfFrame();
            hook.enabled = false;
            float b = cd.FlashBoost, ff = cd.FlashFillIntensity, s = cd.EffectiveSunIntensity, p = cd.CurrentPostExposure;
            long lnNow;
            bool okNow = CaptureTextureToPngNow(burstFiles[k], out lnNow);
            _ev.flashBurst.Add(new FlashBurstSample
            {
                file = burstFiles[k],
                flashBoost = b,
                flashFill = ff,
                sunIntensity = s,
                postExposure = p,
                wallTime = Time.realtimeSinceStartup
            });
            Debug.Log("[ExpPolishEv] flash sync frame " + k + " file=" + burstFiles[k] + " boost=" + b.ToString("0.000") + " postExp=" + p.ToString("0.000") + " ok=" + okNow + " bytes=" + lnNow);
            if (IsFlashDiagOn) LogFlashDiagState("burst-" + k);
        }
        Destroy(hookGo);
        yield return new WaitForSecondsRealtime(2.0f);
        if (IsFlashDiagOn) yield return RunFlashRaycastDiag("07-雷暴无闪基线.png", burstFiles);

        float peakBoost = 0f, peakFill = 0f, peakExp = baseExp, peakSun = 0f;
        int validPng = 0;
        for (int k = 0; k < _ev.flashBurst.Count; k++)
        {
            FlashBurstSample s = _ev.flashBurst[k];
            if (s.flashBoost > peakBoost) peakBoost = s.flashBoost;
            if (s.flashFill > peakFill) peakFill = s.flashFill;
            if (s.postExposure > peakExp) peakExp = s.postExposure;
            if (s.sunIntensity > peakSun) peakSun = s.sunIntensity;
            long ln; if (FileIsValidPng(Path.Combine(_dir, s.file), out ln)) { validPng++; _ev.shots.Add(s.file); }
        }
        Check("flash.burstScreenshotsWritten", validPng == 4, "validPng=" + validPng + "/4");
        Check("flash.envelopeStillClearlyVisible", peakBoost > 0.5f && peakFill > 0.35f, "peakBoost=" + peakBoost.ToString("0.000") + " peakFill=" + peakFill.ToString("0.000"));
        float expDelta = peakExp - baseExp;
        Check("flash.exposureBoostBoundedNotOverexposed", expDelta >= 0.12f && expDelta <= 0.55f && peakSun > baseSun,
            "baseExp=" + baseExp.ToString("0.00") + " peakExp=" + peakExp.ToString("0.00") + " delta=" + expDelta.ToString("0.000")
            + " baseSun=" + baseSun.ToString("0.00") + " peakSun=" + peakSun.ToString("0.00") + " peakFill=" + peakFill.ToString("0.000"));

        ml.SetSuppressForTest(false, true);
        FinishAndQuit();
    }

    private static string FindEvent(CityMainlineDirector ml, string[] prefs, bool wantChoice)
    {
        for (int i = 0; i < prefs.Length; i++)
        {
            SessionEventDef ev;
            if (ml.Content.ById.TryGetValue(prefs[i], out ev) && ev != null && !ev.IsM1 && ev.HasChoices == wantChoice && ev.Id != "R01")
                return ev.Id;
        }
        for (int i = 0; i < ml.Content.Events.Count; i++)
        {
            SessionEventDef ev = ml.Content.Events[i];
            if (!ev.IsM1 && ev.HasChoices == wantChoice && ev.Id != "R01" && ev.Id != "F01" && ev.Id != "A04") return ev.Id;
        }
        return "P02";
    }

    private void FinishAndQuit()
    {
        if (_done) return;
        _done = true;
        Time.timeScale = 1f;
        AudioDirector.ResetBusUserGains();
        _ev.pass = _pass && _ev.checks.Count > 0;
        string json = JsonUtility.ToJson(_ev, true).Replace("\r\n", "\n").Replace("\r", "\n");
        File.WriteAllText(Path.Combine(_dir, "experience-polish-evidence.json"), json + "\n", new UTF8Encoding(false));
        Debug.Log("[ExpPolishEv] DONE pass=" + _ev.pass + " checks=" + _ev.checks.Count + " shots=" + _ev.shots.Count);
        Application.Quit(_ev.pass ? 0 : 1);
    }

    // 调用前提：当前协程已处于 WaitForEndOfFrame 恢复点（渲染刚完成）。
    // 同步把当前帧 RenderTarget 读回并编码写入磁盘，返回时文件已完整落盘，不跨任何后续渲染帧。
    private bool CaptureTextureToPngNow(string fileName, out long bytesWritten)
    {
        bytesWritten = 0;
        string path = Path.Combine(_dir, fileName);
        try
        {
            Texture2D tex = ScreenCapture.CaptureScreenshotAsTexture();
            byte[] png = tex.EncodeToPNG();
            Destroy(tex);
            if (png != null && png.Length > 0)
                File.WriteAllBytes(path, png);
            long ln;
            bool ok = FileIsValidPng(path, out ln);
            bytesWritten = ln;
            return ok;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[ExpPolishEv] CaptureTextureToPngNow failed for " + fileName + ": " + e.Message);
            return false;
        }
    }

    private static bool IsFlashDiagOn { get { return Environment.GetEnvironmentVariable("SZDQ_FLASH_DIAG") == "1"; } }

    private static float PixelLuma(Color c) { return 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b; }

    private void LogFlashDiagState(string tag)
    {
        Camera cam = Camera.main;
        StringBuilder sb = new StringBuilder(1024);
        sb.Append("[FlashDiag] tag=").Append(tag);
        sb.Append(" pipe=").Append(QualitySettings.renderPipeline != null ? QualitySettings.renderPipeline.name : "null");
        sb.Append(" shQ=").Append(QualitySettings.shadows).Append(" shD=").Append(QualitySettings.shadowDistance.ToString("0.0"));
        sb.Append(" ambMode=").Append(RenderSettings.ambientMode).Append(" ambI=").Append(RenderSettings.ambientIntensity.ToString("0.00"));
        Color sh0 = RenderSettings.ambientLight;
        Color shSky = RenderSettings.ambientSkyColor;
        sb.Append(" ambLight=(").Append(sh0.r.ToString("0.000")).Append(",").Append(sh0.g.ToString("0.000")).Append(",").Append(sh0.b.ToString("0.000")).Append(")");
        sb.Append(" ambSky=(").Append(shSky.r.ToString("0.000")).Append(",").Append(shSky.g.ToString("0.000")).Append(",").Append(shSky.b.ToString("0.000")).Append(")");
        sb.Append(" skybox=").Append(RenderSettings.skybox != null ? RenderSettings.skybox.shader.name : "none");
        Light[] ls = FindObjectsOfType<Light>();
        for (int i = 0; i < ls.Length; i++)
        {
            Light l = ls[i];
            if (l.type == LightType.Directional && l.gameObject.activeInHierarchy && l.enabled)
                sb.Append(" dir[").Append(l.name).Append(" I=").Append(l.intensity.ToString("0.00")).Append(" RM=").Append(l.renderMode).Append(" sh=").Append(l.shadows).Append("]");
        }
        if (cam != null)
            sb.Append(" camPos=").Append(cam.transform.position.ToString("F4")).Append(" camEuler=").Append(cam.transform.eulerAngles.ToString("F4")).Append(" near=").Append(cam.nearClipPlane.ToString("0.000")).Append(" fov=").Append(cam.fieldOfView.ToString("0.00"));
        RiderController rc = FindObjectOfType<RiderController>();
        if (rc != null)
            sb.Append(" riderPos=").Append(rc.transform.position.ToString("F4")).Append(" yaw=").Append(rc.transform.eulerAngles.y.ToString("F3")).Append(" spd=").Append(rc.SpeedKmh.ToString("0.00")).Append(" auto=").Append(rc.autoDrive).Append(" thr=").Append(rc.Throttle01.ToString("0.00")).Append(" brk=").Append(rc.Brake01.ToString("0.00"));
        Debug.Log(sb.ToString());
    }

    private IEnumerator RunFlashRaycastDiag(string baseFile, string[] burstFiles)
    {
        Camera cam = Camera.main;
        if (cam == null) yield break;

        string[] allFiles = new string[burstFiles.Length + 1];
        allFiles[0] = baseFile;
        for (int i = 0; i < burstFiles.Length; i++) allFiles[i + 1] = burstFiles[i];
        Texture2D[] texs = new Texture2D[allFiles.Length];
        for (int i = 0; i < allFiles.Length; i++)
        {
            texs[i] = new Texture2D(2, 2, TextureFormat.RGB24, false);
            string fp = Path.Combine(_dir, allFiles[i]);
            if (File.Exists(fp)) texs[i].LoadImage(File.ReadAllBytes(fp), false);
        }

        int w = texs[0].width, h = texs[0].height;
        for (int i = 0; i < texs.Length; i++)
        {
            int darkCnt = 0;
            for (int y = 130; y < Mathf.Min(h, 650); y += 2)
                for (int x = 320; x < Mathf.Min(w, 960); x += 2)
                    if (PixelLuma(texs[i].GetPixel(x, y)) * 255f < 30f) darkCnt++;
            Debug.Log("[FlashRay] img=" + allFiles[i] + " size=" + w + "x" + h + " darkPx(<30 in 320..960,130..650)=" + darkCnt);
        }

        List<Vector2Int> pts = new List<Vector2Int>();
        Vector2Int[] fixedPts = { new Vector2Int(530, 450), new Vector2Int(880, 540), new Vector2Int(560, 500), new Vector2Int(820, 560), new Vector2Int(500, 580), new Vector2Int(900, 600) };
        for (int i = 0; i < fixedPts.Length; i++) pts.Add(fixedPts[i]);
        for (int k = 1; k < texs.Length; k++)
        {
            int addedForFrame = 0;
            for (int y = 360; y < Mathf.Min(h, 640) && addedForFrame < 6; y += 12)
            {
                for (int x = 360; x < Mathf.Min(w, 930) && addedForFrame < 6; x += 12)
                {
                    float lb = PixelLuma(texs[0].GetPixel(x, y)) * 255f;
                    float lk = PixelLuma(texs[k].GetPixel(x, y)) * 255f;
                    if (lb > 110f && lk < 40f)
                    {
                        bool farFromExisting = true;
                        for (int pi = 0; pi < pts.Count; pi++)
                            if (Mathf.Abs(pts[pi].x - x) < 36f && Mathf.Abs(pts[pi].y - y) < 24f) { farFromExisting = false; break; }
                        if (farFromExisting) { pts.Add(new Vector2Int(x, y)); addedForFrame++; }
                    }
                }
            }
        }

        List<MeshCollider> addedCols = new List<MeshCollider>();
        MeshRenderer[] mrs = FindObjectsOfType<MeshRenderer>();
        int casters = 0;
        for (int i = 0; i < mrs.Length; i++)
        {
            MeshRenderer mr = mrs[i];
            if (!mr.enabled || !mr.gameObject.activeInHierarchy || mr.GetComponent<Collider>() != null) continue;
            MeshFilter mf = mr.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            MeshCollider mc = mr.gameObject.AddComponent<MeshCollider>();
            mc.sharedMesh = mf.sharedMesh;
            addedCols.Add(mc);
            casters++;
        }
        Debug.Log("[FlashRay] temp MeshColliders added=" + casters + " pts=" + pts.Count);
        yield return null;

        Dictionary<Mesh, Vector3[]> meshVertsCache = new Dictionary<Mesh, Vector3[]>();
        Dictionary<Mesh, int[]> meshTrisCache = new Dictionary<Mesh, int[]>();
        for (int pi = 0; pi < pts.Count; pi++)
        {
            int px = pts[pi].x, py = pts[pi].y;
            StringBuilder lumSb = new StringBuilder();
            for (int ti = 0; ti < texs.Length; ti++)
            {
                int cx = Mathf.Clamp(px, 0, texs[ti].width - 1);
                int cy = Mathf.Clamp(texs[ti].height - 1 - py, 0, texs[ti].height - 1);
                lumSb.Append((PixelLuma(texs[ti].GetPixel(cx, cy)) * 255f).ToString("0")).Append(ti + 1 < texs.Length ? "," : "");
            }
            Ray ray = cam.ScreenPointToRay(new Vector3(px, Screen.height - 1 - py, 0f));
            RaycastHit[] hits = Physics.RaycastAll(ray, 300f, ~0, QueryTriggerInteraction.Collide);
            Array.Sort(hits, delegate (RaycastHit a, RaycastHit b) { return a.distance.CompareTo(b.distance); });
            StringBuilder sb = new StringBuilder(1800);
            sb.Append("[FlashRay] px=(").Append(px).Append(",").Append(py).Append(") L=").Append(lumSb).Append(" hitCnt=").Append(hits.Length);
            int maxH = Mathf.Min(5, hits.Length);
            for (int hi = 0; hi < maxH; hi++)
            {
                RaycastHit hh = hits[hi];
                GameObject go = hh.transform.gameObject;
                MeshFilter mf = hh.transform.GetComponent<MeshFilter>();
                Mesh mesh = mf != null ? mf.sharedMesh : null;
                string matName = hh.collider != null && hh.collider is MeshCollider && ((MeshCollider)hh.collider).sharedMaterial != null
                    ? ((MeshCollider)hh.collider).sharedMaterial.name
                    : (hh.transform.GetComponent<Renderer>() != null && hh.transform.GetComponent<Renderer>().sharedMaterial != null ? hh.transform.GetComponent<Renderer>().sharedMaterial.name : "?");
                sb.Append("\n   #").Append(hi).Append(" go=").Append(go.name).Append(" parent=").Append(hh.transform.parent != null ? hh.transform.parent.name : "-")
                    .Append(" d=").Append(hh.distance.ToString("0.000")).Append(" pt=").Append(hh.point.ToString("F3"))
                    .Append(" layer=").Append(go.layer).Append(" mat=").Append(matName);
                if (mesh != null && mesh.subMeshCount == 1)
                {
                    int tri = hh.triangleIndex;
                    int baseTri = tri * 3;
                    Vector3[] vs;
                    if (!meshVertsCache.TryGetValue(mesh, out vs)) { vs = mesh.vertices; meshVertsCache[mesh] = vs; }
                    int[] tris;
                    if (!meshTrisCache.TryGetValue(mesh, out tris)) { tris = mesh.triangles; meshTrisCache[mesh] = tris; }
                    sb.Append(" tri=").Append(tri);
                    if (tri >= 0 && baseTri + 2 < tris.Length)
                    {
                        int i0 = tris[baseTri], i1 = tris[baseTri + 1], i2 = tris[baseTri + 2];
                        if (i0 >= 0 && i0 < vs.Length && i1 >= 0 && i1 < vs.Length && i2 >= 0 && i2 < vs.Length)
                        {
                            Vector3 a = hh.transform.TransformPoint(vs[i0]);
                            Vector3 b = hh.transform.TransformPoint(vs[i1]);
                            Vector3 c = hh.transform.TransformPoint(vs[i2]);
                            Vector3 gn = Vector3.Cross(b - a, c - a).normalized;
                            sb.Append(" geoN=").Append(gn.ToString("F3"));
                            if (mesh.normals != null && mesh.normals.Length == vs.Length)
                                sb.Append(" norm0=").Append(mesh.normals[i0].ToString("F3"));
                        }
                    }
                }
            }
            Debug.Log(sb.ToString());
        }

        for (int i = 0; i < addedCols.Count; i++) if (addedCols[i] != null) Destroy(addedCols[i]);
        for (int i = 0; i < texs.Length; i++) if (texs[i] != null) Destroy(texs[i]);
        Debug.Log("[FlashRay] cleanup done");
    }
}

[DefaultExecutionOrder(32000)]
public sealed class ExpFlashLateHook : MonoBehaviour
{
    public System.Action onLateUpdate;

    private void LateUpdate()
    {
        if (onLateUpdate != null) onLateUpdate();
    }
}
