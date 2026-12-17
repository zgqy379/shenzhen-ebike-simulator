// M0 环境声层探针：批处理 Play 模式（不带 -nographics），验证引擎内底噪 / 环境 / 配乐三层真实起播。
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod M0AmbientProbe.Run -logFile <log>
//
// 验证项：AmbientSoundscape 自动安装并 Started；三层（bed/env/music）AudioSource 存在、clip 已加载、
//         长度正确、loop=true、spatialBlend=0、淡入完成后音量=目标值、isPlaying=true、time 在推进；
//         M 键静音（M0Sfx.ToggleMute）能把 AudioListener.volume 切到 0 再恢复 1。
// 产物：验收/M0/环境声层-20261217/ambient-probe.json（+ 报告由人工/文档补充）
using System;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.Config;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class M0AmbientProbe
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string Marker = "[AmbientProbe]";
    private const double TimeoutSeconds = 180.0;
    private const int WarmupFrames = 30;
    private const double SettleSeconds = 3.2; // 淡入 2.0 s + 余量

    private const string KeyActive = "M0AmbientProbe.Active";
    private const string KeyStage = "M0AmbientProbe.Stage";
    private const string KeyStartTicks = "M0AmbientProbe.StartTicks";
    private const string KeyOk = "M0AmbientProbe.Ok";
    private const string KeyStopTicks = "M0AmbientProbe.StopTicks";

    private static int _frame;
    private static double _playEnterTicks;

    // 输出电平采样（AudioListener.GetOutputData 拿混音输出，验证"真的出声"且静音归零）
    private static readonly float[] _meter = new float[1024];
    private static double _meterSumSq;
    private static float _meterPeak;
    private static long _meterSamples;
    private static double _mutedSumSq;
    private static float _mutedPeak;
    private static long _mutedSamples;
    private static int _muteFrame;
    private static double _muteEnterTicks;

    private static string OutDir
    {
        get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "M0", "环境声层-20261217")); }
    }

    static M0AmbientProbe()
    {
        EditorApplication.update -= OnUpdate;
        EditorApplication.update += OnUpdate;
    }

    public static void Run()
    {
        Debug.Log(Marker + " Run() begin; batchMode=" + Application.isBatchMode
                  + "; sampleRate=" + AudioSettings.outputSampleRate
                  + "; driver=" + AudioSettings.driverCapabilities);
        SessionState.SetBool(KeyActive, true);
        SessionState.SetBool(KeyOk, false);
        SessionState.SetString(KeyStage, "open-scene");
        SessionState.SetString(KeyStartTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));

        try
        {
            Directory.CreateDirectory(OutDir);
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log(Marker + " scene opened: " + scene.name);
        }
        catch (Exception e)
        {
            Debug.LogError(Marker + " scene open FAILED: " + e.Message);
            Finish(false, "scene-open-failed: " + e.Message);
            return;
        }

        SessionState.SetString(KeyStage, "request-play");
        EditorApplication.isPlaying = true;
        Debug.Log(Marker + " EditorApplication.isPlaying = true");
    }

    private static void OnUpdate()
    {
        if (!SessionState.GetBool(KeyActive, false)) return;
        string stage = SessionState.GetString(KeyStage, "");
        if (stage == "done") return;

        long ticks;
        double elapsed = 0.0;
        if (long.TryParse(SessionState.GetString(KeyStartTicks, ""), NumberStyles.Integer,
                          CultureInfo.InvariantCulture, out ticks) && ticks > 0)
        {
            elapsed = (DateTime.UtcNow.Ticks - ticks) / (double)TimeSpan.TicksPerSecond;
        }
        if (elapsed > TimeoutSeconds)
        {
            Debug.LogError(Marker + " TIMEOUT at stage=" + stage);
            Finish(false, "timeout at stage " + stage);
            return;
        }

        if (stage == "open-scene" || stage == "request-play" || stage == "waiting-play")
        {
            if (Application.isPlaying)
            {
                Debug.Log(Marker + " PLAY ENTERED: frame=" + Time.frameCount + "; scene=" + SceneManager.GetActiveScene().name);
                SessionState.SetString(KeyStage, "settling");
                _frame = 0;
                _playEnterTicks = DateTime.UtcNow.Ticks;
            }
            return;
        }

        if (stage == "stopping-play")
        {
            bool stillPlaying = EditorApplication.isPlaying;
            long stopTicks;
            double stopElapsed = 0.0;
            if (long.TryParse(SessionState.GetString(KeyStopTicks, ""), NumberStyles.Integer,
                              CultureInfo.InvariantCulture, out stopTicks) && stopTicks > 0)
            {
                stopElapsed = (DateTime.UtcNow.Ticks - stopTicks) / (double)TimeSpan.TicksPerSecond;
            }
            if (stillPlaying && stopElapsed < 6.0) return;
            Debug.Log(Marker + " PLAY EXITED (isPlaying=" + stillPlaying + ", waited="
                      + stopElapsed.ToString("F1", CultureInfo.InvariantCulture) + "s)");
            Finish(SessionState.GetBool(KeyOk, false), null);
            return;
        }

        if (!Application.isPlaying) return;

        if (stage == "settling")
        {
            _frame++;
            SampleOutput(false);
            double sincePlay = _playEnterTicks > 0 ? (DateTime.UtcNow.Ticks - _playEnterTicks) / (double)TimeSpan.TicksPerSecond : 0.0;
            if (_frame < WarmupFrames || sincePlay < SettleSeconds) return;

            // 进入静音段：切 M 键静音后继续采样，验证实际输出归零
            M0Sfx.ToggleMute();
            _muteFrame = 0;
            _muteEnterTicks = DateTime.UtcNow.Ticks;
            SessionState.SetString(KeyStage, "measuring-muted");
            Debug.Log(Marker + " normal output sampled: rmsDb=" + RmsDb(_meterSumSq, _meterSamples).ToString("F1", CultureInfo.InvariantCulture)
                      + " peakDb=" + PeakDb(_meterPeak).ToString("F1", CultureInfo.InvariantCulture)
                      + " samples=" + _meterSamples + "; muted, sampling...");
            return;
        }

        if (stage == "measuring-muted")
        {
            // 按墙钟等 DSP 缓冲刷新：静音后先跳过 0.2 s 过渡缓冲，再采样 0.4 s
            double sinceMute = _muteEnterTicks > 0 ? (DateTime.UtcNow.Ticks - _muteEnterTicks) / (double)TimeSpan.TicksPerSecond : 0.0;
            if (sinceMute >= 0.2) SampleOutput(true);
            _muteFrame++;
            if (sinceMute < 0.6) return;
            M0Sfx.ToggleMute(); // 恢复非静音，Evaluate 里还会再做一次切换断言
            bool ok = Evaluate();
            SessionState.SetBool(KeyOk, ok);
            SessionState.SetString(KeyStage, "stopping-play");
            SessionState.SetString(KeyStopTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
            EditorApplication.isPlaying = false;
            Debug.Log(Marker + " evaluated; pass=" + ok + "; stop play requested");
            return;
        }
    }

    private static void SampleOutput(bool muted)
    {
        AudioListener.GetOutputData(_meter, 0);
        for (int i = 0; i < _meter.Length; i++)
        {
            float v = _meter[i];
            float a = v < 0f ? -v : v;
            if (muted)
            {
                _mutedSumSq += (double)v * v;
                if (a > _mutedPeak) _mutedPeak = a;
                _mutedSamples++;
            }
            else
            {
                _meterSumSq += (double)v * v;
                if (a > _meterPeak) _meterPeak = a;
                _meterSamples++;
            }
        }
    }

    private static double RmsDb(double sumSq, long count)
    {
        if (count <= 0 || sumSq <= 0.0) return -120.0;
        return 10.0 * Math.Log10(sumSq / count);
    }

    private static double PeakDb(double peak)
    {
        if (peak <= 0.0) return -120.0;
        return 20.0 * Math.Log10(peak);
    }

    private static bool Evaluate()
    {
        AmbientSoundscape ambient = AmbientSoundscape.Instance != null ? AmbientSoundscape.Instance : UnityEngine.Object.FindObjectOfType<AmbientSoundscape>();
        bool installed = ambient != null;
        bool started = ambient != null && ambient.Started;
        int layerCount = ambient != null ? ambient.LayerCount : 0;
        int presentCount = ambient != null ? ambient.PresentCount : 0;
        int playingCount = ambient != null ? ambient.PlayingCount : 0;
        float fade = ambient != null ? ambient.FadeProgress : 0f;

        JsonValue layersJson = JsonValue.NewArray();
        bool clipsOk = true, sourcesOk = true, loopsOk = true, spatialOk = true, lengthsOk = true;
        bool playingOk = true, volumesOk = true, timesOk = true;
        string[] expectedIds = { "bed", "env", "music" };
        double[] minLen = { 29.5, 29.5, 31.5 };
        double[] maxLen = { 30.5, 30.5, 32.5 };
        float[] expectVol = { 1.0f, 1.0f, 1.0f };

        for (int i = 0; i < layerCount && i < 3; i++)
        {
            AmbientSoundscape.Layer l = ambient.GetLayer(i);
            bool idOk = l != null && l.id == expectedIds[i];
            bool clipOk = l != null && l.clip != null;
            bool srcOk = l != null && l.source != null;
            bool loopOk = srcOk && l.source.loop && l.source.spatialBlend == 0f;
            bool lenOk = clipOk && l.clip.length >= minLen[i] && l.clip.length <= maxLen[i];
            bool playOk = srcOk && l.source.isPlaying;
            bool volOk = srcOk && Math.Abs(l.source.volume - expectVol[i]) <= 0.05f;
            bool timeOk = srcOk && l.source.time > 0.2f;
            clipsOk &= clipOk && idOk;
            sourcesOk &= srcOk;
            loopsOk &= loopOk;
            lengthsOk &= lenOk;
            playingOk &= playOk;
            volumesOk &= volOk;
            timesOk &= timeOk;

            JsonValue o = JsonValue.NewObject();
            o.Set("id", JsonValue.String(l != null ? l.id : "null"));
            o.Set("clip", JsonValue.String(l != null && l.clip != null ? l.clip.name : "null"));
            o.Set("clipLength", JsonValue.Number(l != null && l.clip != null ? Math.Round(l.clip.length, 2) : 0));
            o.Set("channels", JsonValue.Number(l != null && l.clip != null ? l.clip.channels : 0));
            o.Set("frequency", JsonValue.Number(l != null && l.clip != null ? l.clip.frequency : 0));
            o.Set("isPlaying", JsonValue.Bool(playOk));
            o.Set("loop", JsonValue.Bool(srcOk && l.source.loop));
            o.Set("spatialBlend", JsonValue.Number(srcOk ? Math.Round(l.source.spatialBlend, 2) : -1));
            o.Set("volume", JsonValue.Number(srcOk ? Math.Round(l.source.volume, 3) : 0));
            o.Set("time", JsonValue.Number(srcOk ? Math.Round(l.source.time, 2) : 0));
            o.Set("targetLufs", JsonValue.Number(l != null ? l.targetLufs : 0));
            layersJson.Add(o);
        }

        // M 键静音（M0Sfx.ToggleMute → AudioListener.volume）
        float beforeMute = AudioListener.volume;
        M0Sfx.ToggleMute();
        bool mutedOk = Math.Abs(AudioListener.volume) < 0.0001f && M0Sfx.Muted;
        M0Sfx.ToggleMute();
        bool unmutedOk = Math.Abs(AudioListener.volume - 1f) < 0.0001f && !M0Sfx.Muted;
        bool muteOk = beforeMute > 0.99f && mutedOk && unmutedOk;

        bool layerCountOk = layerCount == 3;

        // 输出电平：非静音段混音 RMS 应在合理区间且不削波；静音段输出应归零
        double normalRmsDb = RmsDb(_meterSumSq, _meterSamples);
        double normalPeakDb = PeakDb(_meterPeak);
        double mutedRmsDb = RmsDb(_mutedSumSq, _mutedSamples);
        double mutedPeakDb = PeakDb(_mutedPeak);
        bool outputAudible = _meterSamples > 0 && normalRmsDb > -45.0 && normalRmsDb < -3.0;
        bool outputNoClip = _meterPeak > 0.001f && _meterPeak < 0.999f;
        bool mutedSilent = _mutedSamples > 0 && (mutedRmsDb <= -70.0 || mutedRmsDb < normalRmsDb - 25.0);

        bool pass = installed && started && layerCountOk && presentCount == 3 && playingCount == 3
                    && clipsOk && sourcesOk && loopsOk && spatialOk && lengthsOk && playingOk && volumesOk && timesOk
                    && fade >= 0.999f && muteOk && outputAudible && outputNoClip && mutedSilent;

        JsonValue meterJson = JsonValue.NewObject();
        meterJson.Set("normalRmsDbfs", JsonValue.Number(Math.Round(normalRmsDb, 2)));
        meterJson.Set("normalPeakDbfs", JsonValue.Number(Math.Round(normalPeakDb, 2)));
        meterJson.Set("mutedRmsDbfs", JsonValue.Number(Math.Round(mutedRmsDb, 2)));
        meterJson.Set("mutedPeakDbfs", JsonValue.Number(Math.Round(mutedPeakDb, 2)));
        meterJson.Set("normalSamples", JsonValue.Number(_meterSamples));
        meterJson.Set("mutedSamples", JsonValue.Number(_mutedSamples));

        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("M0AmbientProbe（编辑器 Play 模式，批处理；输出电平来自 AudioListener.GetOutputData）"));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("scene", JsonValue.String(ScenePath));
        root.Set("sampleRate", JsonValue.Number(AudioSettings.outputSampleRate));
        root.Set("driverCapabilities", JsonValue.String(AudioSettings.driverCapabilities.ToString()));
        root.Set("status", JsonValue.String(ambient != null ? ambient.LastStatus : "null"));
        root.Set("layers", layersJson);
        root.Set("fadeProgress", JsonValue.Number(Math.Round(fade, 3)));
        root.Set("playingCount", JsonValue.Number(playingCount));
        root.Set("muteToggle", JsonValue.Bool(muteOk));
        root.Set("outputMeter", meterJson);

        JsonValue checks = JsonValue.NewObject();
        checks.Set("installed", JsonValue.Bool(installed));
        checks.Set("started", JsonValue.Bool(started));
        checks.Set("layerCount3", JsonValue.Bool(layerCountOk));
        checks.Set("present3", JsonValue.Bool(presentCount == 3));
        checks.Set("clipsOk", JsonValue.Bool(clipsOk));
        checks.Set("sourcesOk", JsonValue.Bool(sourcesOk));
        checks.Set("loopAnd2dOk", JsonValue.Bool(loopsOk && spatialOk));
        checks.Set("lengthsOk", JsonValue.Bool(lengthsOk));
        checks.Set("allPlaying", JsonValue.Bool(playingOk && playingCount == 3));
        checks.Set("volumesAtTarget", JsonValue.Bool(volumesOk));
        checks.Set("timeAdvancing", JsonValue.Bool(timesOk));
        checks.Set("fadeComplete", JsonValue.Bool(fade >= 0.999f));
        checks.Set("muteToggleOk", JsonValue.Bool(muteOk));
        checks.Set("outputAudible", JsonValue.Bool(outputAudible));
        checks.Set("outputNoClip", JsonValue.Bool(outputNoClip));
        checks.Set("mutedOutputSilent", JsonValue.Bool(mutedSilent));
        root.Set("checks", checks);
        root.Set("pass", JsonValue.Bool(pass));

        string jsonPath = Path.Combine(OutDir, "ambient-probe.json");
        File.WriteAllText(jsonPath, root.ToJson(), new UTF8Encoding(false));
        Debug.Log(Marker + " json written: " + jsonPath + "; pass=" + pass);
        if (ambient != null) Debug.Log(Marker + " layers: " + ambient.DescribeLayers());
        return pass;
    }

    private static void Finish(bool ok, string reason)
    {
        SessionState.SetBool(KeyActive, false);
        SessionState.SetString(KeyStage, "done");
        int exitCode = ok ? 0 : 2;
        Debug.Log(Marker + " FINISH exitCode=" + exitCode + "; reason=" + (reason ?? "none"));
        if (Application.isBatchMode)
        {
            EditorApplication.delayCall += delegate { EditorApplication.Exit(exitCode); };
        }
    }
}
