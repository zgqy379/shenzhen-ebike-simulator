using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// 转向倾角平滑/回正与速度反馈 + UI 按键音效/事件提示音触发专项探针。
/// 仅在命令行显式传 -steer-audio-probe=&lt;dir&gt;（配 -m0）时自举，常规玩家运行零影响。
/// 复用 FeelMotorProbe 的场地隔离方式（关闭事件桥/自动司机、临时隐藏背景 AICruiser，测后恢复），
/// 在 M0Demo x=4.4 非机动车道中心 z=15 起的 100m 无障碍直道上以真实 RiderController.SetAutoDrive 行驶，
/// 用 S 形左右舵 + 回正段检验倾角响应斜率（不超过物理 MoveTowards 上限 36/0.25=144°/s 加裕度）、
/// 回正残余倾角、低速与高速倾角差异（速度反馈），并实测 AudioDirector 的 UiClick/UiConfirm/UiBack 与 R01 事件提示音。
/// </summary>
public sealed class SteerAudioFeedbackProbe : MonoBehaviour
{
    private string _dir;
    private static string F(double v, int n)
    {
        return v.ToString("F" + n.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        string path = null;
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] != null && args[i].StartsWith("-steer-audio-probe=", StringComparison.Ordinal))
                path = args[i].Substring("-steer-audio-probe=".Length);
        }
        if (string.IsNullOrEmpty(path)) return;
        GameObject go = new GameObject("SteerAudioFeedbackProbe");
        DontDestroyOnLoad(go);
        SteerAudioFeedbackProbe p = go.AddComponent<SteerAudioFeedbackProbe>();
        p._dir = path;
        Directory.CreateDirectory(path);
    }

    private IEnumerator Start()
    {
        Application.runInBackground = true;
        RiderController rider = null;
        float w0 = Time.realtimeSinceStartup;
        while (rider == null && Time.realtimeSinceStartup - w0 < 40f)
        {
            rider = FindObjectOfType<RiderController>();
            if (rider == null) yield return new WaitForSecondsRealtime(0.25f);
        }
        if (rider == null) { WriteResult(false, "no RiderController"); Application.Quit(2); yield break; }

        M0EventRideBridge bridge = FindObjectOfType<M0EventRideBridge>();
        if (bridge != null) bridge.enabled = false;
        M0LoopAutoDriver drv = FindObjectOfType<M0LoopAutoDriver>();
        if (drv != null) drv.enabled = false;
        CityModeDirector cm = FindObjectOfType<CityModeDirector>();
        if (cm != null) cm.SetAutoPilot(false);

        List<AICruiser> disabledAi = new List<AICruiser>();
        AICruiser[] ais = FindObjectsOfType<AICruiser>(true);
        for (int i = 0; i < ais.Length; i++)
            if (ais[i] != null && ais[i].gameObject.activeSelf) { ais[i].gameObject.SetActive(false); disabledAi.Add(ais[i]); }

        Time.timeScale = 1f;
        yield return new WaitForSecondsRealtime(1.0f);
        rider.Teleport(new Vector3(4.4f, rider.transform.position.y + 0.4f, 15f), Quaternion.identity);
        yield return new WaitForSecondsRealtime(0.6f);
        float baseY = rider.transform.position.y;

        List<float> lowSamples = new List<float>();
        List<float> highSamples = new List<float>();
        float[] boxLow = new float[5];
        float[] boxHigh = new float[5];

        // 速度反馈采用严格单变量同舵量(0.65)对比：低速 5km/h（v²=1.93 < R_min*aLatLimit=5.76，最小半径 1.8m 主导，轻移小倾角）
        // 高速 19km/h（v²/R 进入 3.2m/s² 抓地力主导区，同舵量下压弯倾角显著增大）；全程闭环定速巡航避免加速段冲过 8.64km/h 交界速度。
        yield return StartCoroutine(RunSteerCase(rider, baseY, 5.0f, "low", lowSamples, 0.95f, 0.95f, 0.85f, boxLow));
        float lowPeak = boxLow[0], lowRes = boxLow[1], lowRateMax = boxLow[2], lowEndZ = boxLow[3], lowAvgKmh = boxLow[4];
        yield return Shot("steer-feedback-01-lowspeed.png");
        yield return StartCoroutine(RunSteerCase(rider, baseY, 19.0f, "high", highSamples, 0.6f, 0.6f, 0.6f, boxHigh));
        float highPeak = boxHigh[0], highRes = boxHigh[1], highRateMax = boxHigh[2], highEndZ = boxHigh[3], highAvgKmh = boxHigh[4];
        yield return Shot("steer-feedback-02-highspeed.png");

        // 恢复物理速度后再测 UI 按键音与事件提示音（确保 AudioDirector 正常调度与播放）
        rider.SetAutoDrive(true, 0f, 1f, 0f);
        yield return new WaitForSecondsRealtime(0.5f);
        rider.SetAutoDrive(false, 0f, 0f, 0f);

        AudioDirector ad = AudioDirector.Ensure();
        bool wasMuted = M0Sfx.Muted;
        M0Sfx.SetMuted(false);
        AudioListener.volume = Mathf.Max(AudioListener.volume, 0.8f);
        yield return new WaitForSecondsRealtime(0.3f);

        int sfx0 = ad != null ? ad.SfxCount : 0;
        int cue0 = ad != null ? ad.CueCount : 0;
        bool c1 = ad != null && ad.UiClick();
        yield return new WaitForSecondsRealtime(0.22f);
        int playingDuringUi1 = CountPlayingSources();
        bool c2 = ad != null && ad.UiConfirm();
        yield return new WaitForSecondsRealtime(0.22f);
        int playingDuringUi2 = CountPlayingSources();
        bool c3 = ad != null && ad.UiBack();
        yield return new WaitForSecondsRealtime(0.22f);
        int playingDuringUi3 = CountPlayingSources();
        int uiSfxDelta = ad != null ? ad.SfxCount - sfx0 : 0;
        string lastUiSfx = ad != null ? ad.LastSfx : "";

        bool ev1 = ad != null && ad.PlayEventCue("R01");
        yield return new WaitForSecondsRealtime(0.3f);
        int playingDuringEvent = CountPlayingSources();
        int cueDelta = ad != null ? ad.CueCount - cue0 : 0;
        int eventSfxDelta = ad != null ? ad.SfxCount - (sfx0 + uiSfxDelta) : 0;
        string lastCueSfx = ad != null ? ad.LastCueSfx : "";
        yield return Shot("steer-feedback-03-ui-and-event-sfx.png");

        M0Sfx.SetMuted(wasMuted);
        for (int i = 0; i < disabledAi.Count; i++) if (disabledAi[i] != null) disabledAi[i].gameObject.SetActive(true);

        bool smoothOk = lowRateMax <= 146f && highRateMax <= 146f && lowSamples.Count >= 40 && highSamples.Count >= 40;
        bool returnOk = lowRes <= 3.5f && highRes <= 3.5f;
        bool peakOk = lowPeak >= 2.5f && lowPeak <= 18.1f && highPeak >= 3.5f && highPeak <= 18.1f;
        bool speedFbOk = highPeak > lowPeak + 1.5f;
        bool steerPass = smoothOk && returnOk && peakOk && speedFbOk;
        bool uiSfxOk = c1 && c2 && c3 && uiSfxDelta >= 3 && (playingDuringUi1 > 0 || playingDuringUi2 > 0 || playingDuringUi3 > 0);
        bool eventSfxOk = ev1 && cueDelta >= 1 && eventSfxDelta >= 1 && playingDuringEvent > 0;
        bool allPass = steerPass && uiSfxOk && eventSfxOk;

        string detail = "smoothRateMax=" + F(Mathf.Max(lowRateMax, highRateMax), 2) + "deg/s, residual=" + F(Mathf.Max(lowRes, highRes), 3)
            + "deg, lowPeak=" + F(lowPeak, 2) + "deg(avg=" + F(lowAvgKmh, 2) + "km/h), highPeak=" + F(highPeak, 2) + "deg(avg=" + F(highAvgKmh, 2) + "km/h), sameSteer=0.65, uiSfxDelta=" + uiSfxDelta
            + ", eventCueDelta=" + cueDelta + ", playingDuringEvent=" + playingDuringEvent;
        Debug.Log("[SteerAudioProbe] CHECK feel_steering_feedback pass=" + allPass + " " + detail);

        StringBuilder samplesJson = new StringBuilder();
        samplesJson.Append("{\"low\":[");
        for (int i = 0; i < lowSamples.Count; i++) samplesJson.Append(i == 0 ? "" : ",").Append(F(lowSamples[i], 3));
        samplesJson.Append("],\"high\":[");
        for (int i = 0; i < highSamples.Count; i++) samplesJson.Append(i == 0 ? "" : ",").Append(F(highSamples[i], 3));
        samplesJson.Append("]}");

        WriteResult(allPass,
            "{\n  \"pass\": " + (allPass ? "true" : "false") + ",\n"
            + "  \"checkKey\": \"feel_steering_feedback\",\n  \"detail\": \"" + detail + "\",\n"
            + "  \"lowSpeed\": { \"targetKmh\": 5, \"avgSpeedKmh\": " + F(lowAvgKmh, 3) + ", \"peakLeanDeg\": " + F(lowPeak, 3) + ", \"residualLeanDeg\": " + F(lowRes, 3) + ", \"maxRateDegPerSec\": " + F(lowRateMax, 3) + ", \"sampleCount\": " + lowSamples.Count + ", \"endZ\": " + F(lowEndZ, 2) + " },\n"
            + "  \"highSpeed\": { \"targetKmh\": 19, \"avgSpeedKmh\": " + F(highAvgKmh, 3) + ", \"peakLeanDeg\": " + F(highPeak, 3) + ", \"residualLeanDeg\": " + F(highRes, 3) + ", \"maxRateDegPerSec\": " + F(highRateMax, 3) + ", \"sampleCount\": " + highSamples.Count + ", \"endZ\": " + F(highEndZ, 2) + " },\n"
            + "  \"subChecks\": { \"leanSmooth\": " + (smoothOk ? "true" : "false") + ", \"leanReturn\": " + (returnOk ? "true" : "false") + ", \"leanRange\": " + (peakOk ? "true" : "false") + ", \"speedFeedback\": " + (speedFbOk ? "true" : "false") + ", \"uiSfx\": " + (uiSfxOk ? "true" : "false") + ", \"eventCueSfx\": " + (eventSfxOk ? "true" : "false") + " },\n"
            + "  \"audio\": { \"uiClickReturned\": " + (c1 ? "true" : "false") + ", \"uiConfirmReturned\": " + (c2 ? "true" : "false") + ", \"uiBackReturned\": " + (c3 ? "true" : "false") + ", \"uiSfxCountDelta\": " + uiSfxDelta + ", \"lastUiSfx\": \"" + lastUiSfx + "\", \"playingSourcesDuringUi\": [" + playingDuringUi1 + "," + playingDuringUi2 + "," + playingDuringUi3 + "], \"eventCueR01Returned\": " + (ev1 ? "true" : "false") + ", \"cueCountDelta\": " + cueDelta + ", \"eventSfxCountDelta\": " + eventSfxDelta + ", \"lastCueSfx\": \"" + lastCueSfx + "\", \"playingSourcesDuringEvent\": " + playingDuringEvent + " },\n"
            + "  \"leanSamplesDeg\": " + samplesJson.ToString() + "\n}\n");
        yield return new WaitForSecondsRealtime(0.4f);
        Application.Quit(allPass ? 0 : 2);
    }

    private IEnumerator RunSteerCase(RiderController rider, float baseY, float targetKmh, string label, List<float> sink,
        float steerHoldSec, float counterSteerSec, float neutralHoldSec, float[] box)
    {
        float peakLean = 0f, residualLean = 0f, maxRateDegPerSec = 0f, endZ = 0f;
        rider.Teleport(new Vector3(4.4f, baseY + 0.05f, 15f), Quaternion.identity);
        yield return new WaitForFixedUpdate();
        yield return new WaitForFixedUpdate();

        // 加速到目标速度
        float at0 = Time.realtimeSinceStartup;
        rider.SetAutoDrive(true, 1f, 0f, 0f);
        while (rider.SpeedKmh < targetKmh && Time.realtimeSinceStartup - at0 < 9f)
            yield return new WaitForFixedUpdate();

        // 先定速巡航 0.35s 让速度收敛到 targetKmh，避免起步残余加速度污染对比
        float settleT = 0f;
        while (settleT < 0.35f)
        {
            float e0 = targetKmh - rider.SpeedKmh;
            rider.SetAutoDrive(true, Mathf.Clamp(0.12f + e0 * 0.10f, 0f, 0.5f), Mathf.Clamp(-e0 * 0.16f, 0f, 0.5f), 0f);
            yield return new WaitForFixedUpdate();
            settleT += Mathf.Max(0.0005f, Time.deltaTime);
        }

        float prevLean = rider.LeanAngleDeg;
        float totalSec = steerHoldSec + counterSteerSec + neutralHoldSec;
        float elapsed = 0f;
        int step = 0;
        float sumKmh = 0f;
        int kmhSamples = 0;
        while (elapsed < totalSec)
        {
            float steer = elapsed < steerHoldSec ? 0.65f : (elapsed < steerHoldSec + counterSteerSec ? -0.65f : 0f);
            float err = targetKmh - rider.SpeedKmh;
            float thr = Mathf.Clamp(0.12f + err * 0.10f, 0f, 0.5f);
            float brk = Mathf.Clamp(-err * 0.16f, 0f, 0.5f);
            rider.SetAutoDrive(true, thr, brk, steer);
            yield return new WaitForFixedUpdate();
            float dt = Mathf.Max(0.0005f, Time.deltaTime);
            float lean = rider.LeanAngleDeg;
            float rate = Mathf.Abs(lean - prevLean) / dt;
            prevLean = lean;
            sumKmh += rider.SpeedKmh;
            kmhSamples++;
            if (rate > maxRateDegPerSec) maxRateDegPerSec = rate;
            if (Mathf.Abs(lean) > peakLean) peakLean = Mathf.Abs(lean);
            if (step % 2 == 0) sink.Add(lean);
            step++;
            elapsed += dt;
        }
        residualLean = Mathf.Abs(rider.LeanAngleDeg);
        endZ = rider.transform.position.z;
        rider.SetAutoDrive(false, 0f, 0f, 0f);
        box[0] = peakLean; box[1] = residualLean; box[2] = maxRateDegPerSec; box[3] = endZ;
        box[4] = kmhSamples > 0 ? sumKmh / kmhSamples : 0f;
        Debug.Log("[SteerAudioProbe] case=" + label + " targetKmh=" + F(targetKmh, 1) + " avgKmh=" + F(box[4], 3) + " peakLean=" + F(peakLean, 3) + " residual=" + F(residualLean, 3) + " maxRate=" + F(maxRateDegPerSec, 2) + " endZ=" + F(endZ, 1));
    }

    private static int CountPlayingSources()
    {
        AudioSource[] srcs = FindObjectsOfType<AudioSource>();
        int n = 0;
        for (int i = 0; i < srcs.Length; i++) if (srcs[i] != null && srcs[i].isPlaying) n++;
        return n;
    }

    private IEnumerator Shot(string name)
    {
        yield return new WaitForEndOfFrame();
        string full = Path.Combine(_dir, name);
        ScreenCapture.CaptureScreenshot(full);
        float t0 = Time.realtimeSinceStartup;
        while (Time.realtimeSinceStartup - t0 < 0.8f) yield return new WaitForSecondsRealtime(0.1f);
    }

    private void WriteResult(bool pass, string bodyJson)
    {
        File.WriteAllText(Path.Combine(_dir, "steer-feedback-audio.json"), bodyJson, new UTF8Encoding(false));
        Debug.Log("[SteerAudioProbe] wrote steer-feedback-audio.json pass=" + pass);
    }
}
