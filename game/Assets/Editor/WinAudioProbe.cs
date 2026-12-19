// P5 五层音频探针（Windows 端对齐 Web web/play/src/audio.js）：
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod WinAudioProbe.Run -logFile <log>
//   （探针自己 Exit，不要加 -quit）
//
// 验证内容：
//   1 清单与素材：48 项 clip 全部加载、分层 4/11/23/4/6、时长/声道/采样率与 play_audio_manifest.json 对齐、来源 ConfigBundle；
//   2 常驻循环：4 轨配乐同步起播、11 路环境错峰起播（mulberry32(0x51ee7c0d) 起始偏移）；
//   3 权重矩阵 12 态：S1–S5 配乐/环境、暂停 duck 0.28/0.30、拍照 0.5/0.55、菜单/结算、雨量 S3/S4（骑楼 0.62）、事件紧张度；
//     同时断言 TargetWeights（规则）与实际 AudioSource.volume（0.85×总线×权重[×0.92]）两层；
//   4 雷声：雨 >0.55 冷却触发（0.5 增益，pan±0.6）与闪电 ThunderStrike（0.6 增益，amb 总线，pan±0.55）及 RNG 序列；
//   5 事件 cue/UI/载具/喇叭/碰撞/outcome 一次性层计数、0.5 s 去重、延迟播放、3.5 s outcome 去重。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.Config;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class WinAudioProbe
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string Marker = "[WinAudioProbe]";
    private const double TimeoutSeconds = 300.0;
    private const int WarmupFrames = 40;
    private const float SettleSeconds = 2.0f;
    private const float WeightTol = 0.0015f;
    private const float MusicVolTol = 0.012f;
    private const float AmbVolTol = 0.015f;

    private const string KeyActive = "WinAudioProbe.Active";
    private const string KeyStage = "WinAudioProbe.Stage";
    private const string KeyStartTicks = "WinAudioProbe.StartTicks";
    private const string KeyOk = "WinAudioProbe.Ok";
    private const string KeyStopTicks = "WinAudioProbe.StopTicks";

    // 权重矩阵 12 态（期望值按 web/play/src/audio.js 公式独立手算）
    private static readonly string[] CaseName =
    {
        "S1-clear-play", "S2-clear-play", "S3-clear-play", "S4-clear-play", "S5-clear-play",
        "S3-paused", "S2-photo", "menu", "result", "S3-rain0.9", "S4-rain0.9", "S3-activeEvent-R01"
    };
    private static readonly string[] CaseSection =
    {
        "S1", "S2", "S3", "S4", "S5", "S3", "S2", "S1", "S1", "S3", "S4", "S3"
    };
    private static readonly string[] CasePhase =
    {
        "playing", "playing", "playing", "playing", "playing", "playing", "playing", "menu", "result", "playing", "playing", "playing"
    };
    private static readonly bool[] CasePaused = { false, false, false, false, false, true, false, false, false, false, false, false };
    private static readonly bool[] CasePhoto = { false, false, false, false, false, false, true, false, false, false, false, false };
    private static readonly string[] CaseEvent =
    {
        null, null, null, null, null, null, null, null, null, null, null, "R01"
    };
    private static readonly float[] CaseRain = { 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0.9f, 0.9f, 0f };
    private const int RainS3Case = 9;
    private const int RainS4Case = 10;

    private static readonly float[][] CaseMusicExp =
    {
        new[] { 0.72f, 0.03f, 0.10f, 0.04f },
        new[] { 0.72f, 0.06f, 0.22f, 0.02f },
        new[] { 0.68f, 0.10f, 0.34f, 0.02f },
        new[] { 0.58f, 0.04f, 0.55f, 0.117f },
        new[] { 0.50f, 0.03f, 0.09f, 0.60f },
        new[] { 0.190f, 0.028f, 0.095f, 0.006f },
        new[] { 0.36f, 0.03f, 0.11f, 0.01f },
        new[] { 0.56f, 0f, 0f, 0.12f },
        new[] { 0.22f, 0f, 0f, 0.85f },
        new[] { 0.68f, 0.10f, 0.34f, 0.02f },
        new[] { 0.58f, 0.04f, 0.55f, 0.117f },
        new[] { 0.585f, 0.58f, 0.289f, 0.02f }
    };
    private static readonly float[][] CaseAmbExp =
    {
        // 顺序：bedCity, bedTraffic, bedAc, ambMainRoad, ambNightStreet, ambHeavyRain, ambBridge, ambConstruction, ambOffice, ambMarket, ambVillage
        new[] { 0.46f, 0.20f, 0.42f, 0.16f, 0.22f, 0f, 0f, 0f, 0.72f, 0f, 0f },
        new[] { 0.46f, 0.34f, 0.10f, 0.70f, 0.36f, 0f, 0f, 0.20f, 0.12f, 0f, 0f },
        new[] { 0.48f, 0.36f, 0.05f, 0.62f, 0.34f, 0f, 0.50f, 0.32f, 0f, 0f, 0f },
        new[] { 0.44f, 0.18f, 0.12f, 0f, 0.30f, 0f, 0f, 0.10f, 0f, 1.0f, 0f },
        new[] { 0.44f, 0.16f, 0.52f, 0f, 0.22f, 0f, 0f, 0.08f, 0f, 0f, 0.95f },
        new[] { 0.144f, 0.108f, 0.015f, 0.186f, 0.102f, 0f, 0.15f, 0.096f, 0f, 0f, 0f },
        new[] { 0.253f, 0.187f, 0.055f, 0.385f, 0.198f, 0f, 0f, 0.11f, 0.066f, 0f, 0f },
        new[] { 0.48f, 0.20f, 0.10f, 0.25f, 0.55f, 0f, 0f, 0f, 0.10f, 0f, 0f },
        new[] { 0.48f, 0.20f, 0.10f, 0.25f, 0.55f, 0f, 0f, 0f, 0.10f, 0f, 0f },
        new[] { 0.48f, 0.247f, 0.05f, 0.497f, 0.34f, 0.846f, 0.50f, 0.32f, 0f, 0f, 0f },
        new[] { 0.44f, 0.123f, 0.12f, 0f, 0.30f, 0.525f, 0f, 0.10f, 0f, 1.0f, 0f },
        new[] { 0.48f, 0.36f, 0.05f, 0.62f, 0.34f, 0f, 0.50f, 0.32f, 0f, 0f, 0f }
    };

    private static int _frame;
    private static int _caseIndex;
    private static int _sub;
    private static float _subAt;
    private static bool _thunderPrimed;
    private static AudioDirector _director;
    private static AudioPlayManifest _manifest;
    private static readonly List<string> _duckLogs = new List<string>();
    private static readonly List<CaseRecord> _cases = new List<CaseRecord>();
    private static readonly Dictionary<string, bool> _checks = new Dictionary<string, bool>();
    private static readonly Dictionary<string, string> _notes = new Dictionary<string, string>();

    private sealed class CaseRecord
    {
        public string name;
        public string section;
        public string phase;
        public bool paused;
        public bool photo;
        public string activeEvent;
        public float rain;
        public float[] expMusic;
        public float[] targetMusic;
        public float[] measuredMusic;
        public float[] expAmb;
        public float[] targetAmb;
        public float[] measuredAmb;
        public bool targetOk;
        public bool measuredOk;
        public bool ok;
    }

    private static string OutDir
    {
        get
        {
            string overrideDir = Environment.GetEnvironmentVariable("SZDQ_P5_OUT");
            if (!string.IsNullOrEmpty(overrideDir)) return Path.GetFullPath(overrideDir);
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "Windows", "P5-五层音频-20261218"));
        }
    }

    static WinAudioProbe()
    {
        EditorApplication.update -= OnUpdate;
        EditorApplication.update += OnUpdate;
    }

    public static void Run()
    {
        Debug.Log(Marker + " Run() begin; batchMode=" + Application.isBatchMode + "; unity=" + Application.unityVersion);
        SessionState.SetBool(KeyActive, true);
        SessionState.SetBool(KeyOk, false);
        SessionState.SetString(KeyStage, "open-scene");
        SessionState.SetString(KeyStartTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
        try
        {
            Directory.CreateDirectory(OutDir);
            ConfigBundleBuilder.Build();
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log(Marker + " scene opened: " + scene.name);
        }
        catch (Exception e)
        {
            Finish(false, "scene-open-failed: " + e.Message);
            return;
        }
        SessionState.SetString(KeyStage, "request-play");
        EditorApplication.isPlaying = true;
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
            elapsed = (DateTime.UtcNow.Ticks - ticks) / (double)TimeSpan.TicksPerSecond;
        if (elapsed > TimeoutSeconds) { Finish(false, "timeout at stage " + stage + " case=" + _caseIndex); return; }

        if (stage == "open-scene" || stage == "request-play" || stage == "waiting-play")
        {
            if (Application.isPlaying)
            {
                SessionState.SetString(KeyStage, "preparing");
                _frame = 0;
            }
            return;
        }

        if (stage == "stopping-play")
        {
            long stopTicks;
            double stopElapsed = 0.0;
            if (long.TryParse(SessionState.GetString(KeyStopTicks, ""), NumberStyles.Integer,
                              CultureInfo.InvariantCulture, out stopTicks) && stopTicks > 0)
                stopElapsed = (DateTime.UtcNow.Ticks - stopTicks) / (double)TimeSpan.TicksPerSecond;
            if (EditorApplication.isPlaying && stopElapsed < 5.0) return;
            Finish(SessionState.GetBool(KeyOk, false), null);
            return;
        }

        if (!Application.isPlaying) return;

        if (stage == "preparing")
        {
            _frame++;
            if (_frame < WarmupFrames) return;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            AmbientSoundscape.Enabled = false;
            AmbientSoundscape.AutoInstallSuppressed = true;
            if (AmbientSoundscape.Instance != null) UnityEngine.Object.Destroy(AmbientSoundscape.Instance.gameObject);
            _director = AudioDirector.Ensure();
            _director.externalStateAutoSync = false;
            _director.SetRain(0f);
            _director.SetPaused(false);
            _director.SetPhotoMode(false);
            _director.SetActiveEvent(null);
            AudioPlayManifest manifest;
            string status;
            if (AudioPlayManifest.TryLoad(out manifest, out status)) _manifest = manifest;
            else _notes["manifestStatus"] = status;
            _caseIndex = 0; _sub = 0; _thunderPrimed = false;
            SessionState.SetString(KeyStage, "cases");
            Debug.Log(Marker + " prepared; director=" + _director.InstalledStatus + "; manifest=" + (_manifest != null ? _manifest.Status : "null"));
            return;
        }

        if (stage == "cases")
        {
            if (_caseIndex >= CaseName.Length)
            {
                _sub = 0;
                BeginApiReset();
                SessionState.SetString(KeyStage, "api");
                _subAt = Time.unscaledTime;
                return;
            }
            if (_sub == 0)
            {
                BeginCase(_caseIndex);
                _sub = 1;
                _subAt = Time.unscaledTime;
                return;
            }
            if (_sub == 1)
            {
                if (Time.unscaledTime - _subAt < SettleSeconds) return;
                if (_caseIndex == RainS3Case)
                {
                    _director.PrimeThunderCooldown(0f);
                    _thunderPrimed = true;
                    _sub = 2;
                    _subAt = Time.unscaledTime;
                    return;
                }
                RecordCase(_caseIndex);
                _caseIndex++;
                _sub = 0;
                return;
            }
            if (_sub == 2)
            {
                if (Time.unscaledTime - _subAt < 0.25f) return;
                RecordCase(RainS3Case);
                _thunderPrimed = true;
                _caseIndex++;
                _sub = 0;
                return;
            }
            return;
        }

        if (stage == "api")
        {
            if (_sub == 0)
            {
                if (Time.unscaledTime - _subAt < 0.4f) return;
                RunApiSyncPart();
                _sub = 1;
                _subAt = Time.unscaledTime;
                return;
            }
            if (_sub == 1)
            {
                if (Time.unscaledTime - _subAt < 1.0f) return;
                RunApiAfterDelayPart();
                bool ok = ComputeChecks();
                SessionState.SetBool(KeyOk, ok);
                bool wrote = WriteJson();
                if (!wrote) SessionState.SetBool(KeyOk, false);
                SessionState.SetString(KeyStage, "stopping-play");
                SessionState.SetString(KeyStopTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
                EditorApplication.isPlaying = false;
                return;
            }
        }
    }

    // ---------------- 权重矩阵 ----------------

    private static void BeginCase(int i)
    {
        _director.SetPaused(false);
        _director.SetPhotoMode(false);
        _director.SetActiveEvent(null);
        _director.SetRain(0f);
        _director.SetPhase(CasePhase[i]);
        _director.SetSection(CaseSection[i]);
        if (CasePaused[i])
        {
            _director.SetPaused(true);
            _duckLogs.Add(_director.LastDuckLog);
        }
        if (CasePhoto[i])
        {
            _director.SetPhotoMode(true);
            _duckLogs.Add(_director.LastDuckLog);
        }
        if (!string.IsNullOrEmpty(CaseEvent[i])) _director.SetActiveEvent(CaseEvent[i]);
        _director.SetRain(CaseRain[i]);
        // 状态切换后把平滑器留自然收敛（2 s ≈ 5.7×tau_music / 4.4×tau_amb）
    }

    private static void RecordCase(int i)
    {
        CaseRecord r = new CaseRecord();
        r.name = CaseName[i];
        r.section = CaseSection[i];
        r.phase = CasePhase[i];
        r.paused = CasePaused[i];
        r.photo = CasePhoto[i];
        r.activeEvent = CaseEvent[i];
        r.rain = CaseRain[i];
        r.expMusic = (float[])CaseMusicExp[i].Clone();
        r.expAmb = (float[])CaseAmbExp[i].Clone();
        r.targetMusic = (float[])_director.TargetMusicWeights.Clone();
        r.targetAmb = (float[])_director.TargetAmbienceWeights.Clone();
        r.measuredMusic = new float[4];
        for (int k = 0; k < 4; k++)
        {
            AudioSource s = _director.MusicSource(k);
            r.measuredMusic[k] = s != null ? s.volume : -1f;
        }
        r.measuredAmb = new float[11];
        for (int k = 0; k < 11; k++)
        {
            AudioSource s = _director.AmbienceSource(AudioDirector.AmbKeys[k]);
            r.measuredAmb[k] = s != null ? s.volume : -1f;
        }
        bool tOk = true, mOk = true;
        for (int k = 0; k < 4; k++)
        {
            if (Mathf.Abs(r.targetMusic[k] - r.expMusic[k]) > WeightTol) tOk = false;
            float want = AudioDirector.MasterLevel * AudioDirector.MusicBusLevel * r.expMusic[k] * AudioDirector.LayerGainScale;
            if (Mathf.Abs(r.measuredMusic[k] - want) > MusicVolTol) mOk = false;
        }
        for (int k = 0; k < 11; k++)
        {
            if (Mathf.Abs(r.targetAmb[k] - r.expAmb[k]) > WeightTol) tOk = false;
            float want = AudioDirector.MasterLevel * AudioDirector.AmbBusLevel * r.expAmb[k];
            if (Mathf.Abs(r.measuredAmb[k] - want) > AmbVolTol) mOk = false;
        }
        r.targetOk = tOk;
        r.measuredOk = mOk;
        r.ok = tOk && mOk;
        _cases.Add(r);
        Debug.Log(Marker + " case " + i + " " + r.name + " targetOk=" + tOk + " measuredOk=" + mOk
            + " tMusic=[" + F3(r.targetMusic) + "] mMajor=" + F3(r.measuredMusic)
            + " tAmb=" + F3(r.targetAmb) + " mAmb=" + F3(r.measuredAmb));
        if (i == RainS3Case)
        {
            float[] rolls = RefRolls(AudioDirector.RngSeed, 16);
            string expName = rolls[12] < 0.5f ? "thunder1" : "thunder2";
            float expPan = (rolls[13] * 2f - 1f) * 0.6f;
            _checks["thunderTick"] = _director.ThunderCount == 1 && _director.LastThunderName == expName
                                     && Mathf.Abs(_director.LastThunderPan - expPan) < 0.003f;
            _notes["thunderTick"] = "count=" + _director.ThunderCount + " name=" + _director.LastThunderName + "/" + expName
                                    + " pan=" + F3(_director.LastThunderPan) + "/" + F3(expPan);
        }
        if (i == RainS4Case)
        {
            float[] rolls = RefRolls(AudioDirector.RngSeed, 16);
            string expName = rolls[14] < 0.5f ? "thunder1" : "thunder2";
            float expPan = (rolls[15] * 2f - 1f) * 0.55f;
            bool ok = _director.ThunderStrike();
            _checks["thunderStrike"] = ok && _director.StrikeCount == 1 && _director.LastThunderName == expName
                                       && Mathf.Abs(_director.LastThunderPan - expPan) < 0.003f;
            _notes["thunderStrike"] = "ok=" + ok + " count=" + _director.StrikeCount + " name=" + _director.LastThunderName + "/" + expName
                                      + " pan=" + F3(_director.LastThunderPan) + "/" + F3(expPan);
        }
    }

    private static float[] RefRolls(uint seed, int n)
    {
        uint a = seed;
        float[] r = new float[n];
        for (int i = 0; i < n; i++)
        {
            a = unchecked(a + 0x6D2B79F5u);
            uint t = unchecked((a ^ (a >> 15)) * (1u | a));
            t = unchecked((t + unchecked((t ^ (t >> 7)) * (61u | t))) ^ t);
            r[i] = (float)((t ^ (t >> 14)) / 4294967296.0);
        }
        return r;
    }

    // ---------------- 一次性层 API ----------------

    private static int _sfxBase, _cueBase, _hornCount, _apiChecksFailed;
    private static readonly List<string> _apiTrace = new List<string>();

    private static void BeginApiReset()
    {
        _director.SetPaused(false);
        _director.SetPhotoMode(false);
        _director.SetActiveEvent(null);
        _director.SetRain(0f);
        _director.SetPhase("playing");
        _director.SetSection("S1");
        _duckLogs.Add(_director.LastDuckLog);
    }

    private static void RunApiSyncPart()
    {
        _sfxBase = _director.SfxCount;
        _cueBase = _director.CueCount;
        bool ok;

        ok = _director.PlayEventCue("R01");
        _apiTrace.Add("R01:" + ok + ":" + (_director.SfxCount - _sfxBase) + ":" + (_director.CueCount - _cueBase) + ":" + _director.LastCueSfx + ":pending=" + _director.PendingShotCount);
        _checks["cueR01"] = ok && _director.SfxCount - _sfxBase == 2 && _director.CueCount - _cueBase == 1
                            && _director.LastCueId == "R01" && _director.LastCueSfx == "evR01Drone+evMegaphone"
                            && _director.PendingShotCount == 2;

        int cueBefore = _director.CueCount;
        int sfxBefore = _director.SfxCount;
        _director.PlayEventCue("R01");
        _checks["cueDedupe"] = _director.CueCount == cueBefore && _director.SfxCount == sfxBefore;

        // UI 4 音 + splash/drone/payment
        int b = _director.SfxCount;
        _director.UiClick(); _director.UiConfirm(); _director.UiBack(); _director.PhotoShutter();
        bool uiOk = _director.SfxCount - b == 4;
        b = _director.SfxCount;
        _director.Payment(); _director.Splash(); _director.Drone();
        bool miscOk = _director.SfxCount - b == 3;

        // 喇叭 0.22 s 冷却
        b = _director.SfxCount;
        bool h1 = _director.Horn();
        bool h2 = _director.Horn();
        _hornCount = _director.SfxCount - b;
        bool hornOk = h1 && !h2 && _hornCount == 1;

        // sting warn / crash
        b = _director.SfxCount;
        _director.Sting("warn");
        bool stingOk = _director.SfxCount - b == 1;
        b = _director.SfxCount;
        _director.PlayCrash(0.85f);
        bool crashOk = _director.SfxCount - b == 2 && _director.Tension >= 0.799f;
        _checks["uiVehicleApi"] = uiOk && miscOk && hornOk && stingOk && crashOk;
        _notes["uiVehicleApi"] = "ui=" + uiOk + " misc=" + miscOk + " horn=" + hornOk + " sting=" + stingOk + " crash=" + crashOk;
    }

    private static void RunApiAfterDelayPart()
    {
        _checks["cuePendingDrained"] = _director.PendingShotCount == 0;
        // R01 在 3.5 s 窗口内 → outcome 对同 visual 去重
        string dup = _director.Outcome("info", "drone", "R01");
        string fresh = _director.Outcome("info", "rain", "R01");
        string noVisualGood = _director.Outcome("good", null, null);
        string noVisualBad = _director.Outcome("bad", null, null);
        string noVisualInfo = _director.Outcome(null, null, null);
        _apiTrace.Add("outcome dup=" + dup + " fresh=" + fresh + " good=" + noVisualGood + " bad=" + noVisualBad + " info=" + noVisualInfo);
        _checks["outcomeRules"] = dup == "cue-duplicate" && fresh == "evW01RainSurge" && noVisualGood == "uiConfirm"
                                  && noVisualBad == "uiBack" && noVisualInfo == "uiClick";

        // T05 单条 cue
        int sB = _director.SfxCount, cB = _director.CueCount;
        bool t05 = _director.PlayEventCue("T05");
        _checks["cueT05"] = t05 && _director.SfxCount - sB == 1 && _director.CueCount - cB == 1 && _director.LastCueId == "T05";
    }

    // ---------------- 静态/资源检查 ----------------

    private static void ComputeStaticChecks()
    {
        _checks["clips48"] = _director != null && _director.ClipCount == 48 && _director.MissingClipCount == 0 && _director.ErrorCount == 0;
        bool layersOk = false;
        if (_manifest != null)
        {
            int m, a, e, u, v;
            _manifest.LayerCounts.TryGetValue("music", out m);
            _manifest.LayerCounts.TryGetValue("ambience", out a);
            _manifest.LayerCounts.TryGetValue("event", out e);
            _manifest.LayerCounts.TryGetValue("ui", out u);
            _manifest.LayerCounts.TryGetValue("vehicle", out v);
            layersOk = _manifest.Entries.Count == 48 && m == 4 && a == 11 && e == 23 && u == 4 && v == 6;
        }
        _checks["layerCounts"] = layersOk;
        _checks["manifestSourceBundle"] = _director != null && _director.ManifestSource == "bundle";
        bool durOk = _manifest != null && _manifest.Entries.Count == 48;
        bool fmtOk = durOk;
        float maxDurDiff = 0f;
        int fmtBad = 0;
        if (_manifest != null)
        {
            for (int i = 0; i < _manifest.Entries.Count; i++)
            {
                AudioPlayEntry en = _manifest.Entries[i];
                AudioClip clip = _director.GetClip(en.Key);
                if (clip == null) { durOk = false; fmtOk = false; continue; }
                float diff = Mathf.Abs(clip.length - en.DurationS);
                if (diff > maxDurDiff) maxDurDiff = diff;
                if (diff > Mathf.Max(0.15f, en.DurationS * 0.03f)) durOk = false;
                if (clip.frequency != en.SampleRate || clip.channels != en.Channels) { fmtOk = false; fmtBad++; }
            }
        }
        _checks["clipDurationsMatch"] = durOk;
        _checks["clipFormatMatch"] = fmtOk;
        _notes["clipFormat"] = "fmtBad=" + fmtBad + " maxDurDiff=" + F3(maxDurDiff);
    }

    private static bool ComputeChecks()
    {
        ComputeStaticChecks();
        _checks["loopsPlaying"] = _director.MusicPlayingCount == 4 && _director.AmbiencePlayingCount == 11 && _director.PoolCount == 16;
        float mMin = float.MaxValue, mMax = float.MinValue;
        float aMin = float.MaxValue, aMax = float.MinValue;
        for (int i = 0; i < 4; i++)
        {
            AudioSource s = _director.MusicSource(i);
            if (s == null) { mMin = 0; mMax = 99; break; }
            mMin = Mathf.Min(mMin, s.time);
            mMax = Mathf.Max(mMax, s.time);
        }
        for (int i = 0; i < 11; i++)
        {
            AudioSource s = _director.AmbienceSource(AudioDirector.AmbKeys[i]);
            if (s == null) { aMin = 0; aMax = 0; break; }
            aMin = Mathf.Min(aMin, s.time);
            aMax = Mathf.Max(aMax, s.time);
        }
        _checks["musicSync"] = (mMax - mMin) < 0.15f;
        _checks["ambienceOffsetSpread"] = (aMax - aMin) >= 3.0f;
        _notes["loopTimes"] = "musicSpread=" + F3(mMax - mMin) + " ambSpread=" + F3(aMax - aMin)
                              + " musicPlaying=" + _director.MusicPlayingCount + " ambPlaying=" + _director.AmbiencePlayingCount
                              + " pool=" + _director.PoolCount;

        bool allTarget = _cases.Count == CaseName.Length;
        bool allMeasured = _cases.Count == CaseName.Length;
        for (int i = 0; i < _cases.Count; i++)
        {
            if (!_cases[i].targetOk) allTarget = false;
            if (!_cases[i].measuredOk) allMeasured = false;
        }
        _checks["targetWeightsAllStates"] = allTarget;
        _checks["measuredVolumesAllStates"] = allMeasured;
        _checks["casesCount12"] = _cases.Count == CaseName.Length;

        bool duckLogOk = _director.DuckLogCount == 4 && _duckLogs.Count >= 2;
        bool sawPaused = false, sawPhoto = false;
        for (int i = 0; i < _duckLogs.Count; i++)
        {
            if (_duckLogs[i].IndexOf("paused=True", StringComparison.Ordinal) >= 0) sawPaused = true;
            if (_duckLogs[i].IndexOf("photo=True", StringComparison.Ordinal) >= 0) sawPhoto = true;
        }
        _checks["duckLogs"] = duckLogOk && sawPaused && sawPhoto && !string.IsNullOrEmpty(_director.LastDuckLog);

        int cueEntries = AudioDirector.EventCues.Count;
        bool allCuesLoaded = true;
        foreach (KeyValuePair<string, AudioDirector.Cue[]> kv in AudioDirector.EventCues)
        {
            for (int i = 0; i < kv.Value.Length; i++)
            {
                if (_director.GetClip(kv.Value[i].Name) == null) allCuesLoaded = false;
            }
        }
        bool visualOk = AudioDirector.VisualCues.Count == 6;
        foreach (KeyValuePair<string, string> kv in AudioDirector.VisualCues)
        {
            if (_director.GetClip(kv.Value) == null) visualOk = false;
        }
        AudioDirector.Cue[] r01;
        AudioDirector.TryGetCue("R01", out r01);
        bool r01Shape = r01 != null && r01.Length == 2 && r01[1].Delay > 0.5f && r01[1].Bus == "sfx";
        _checks["cueTable"] = cueEntries == 43 && allCuesLoaded && visualOk && r01Shape;

        // P5.1 听感返工：主总线保护（AudioListener 上 AudioMasterGuard）安装、处理帧数与传递函数
        float redSilent = AudioMasterGuard.ComputeReductionDb(0.25f);
        float redAt0 = AudioMasterGuard.ComputeReductionDb(1.0f);
        float redLoud = AudioMasterGuard.ComputeReductionDb(10.0f);
        bool guardAttached = _director != null && _director.MasterGuardAttached;
        bool guardProcessing = _director != null && _director.MasterGuardProcessing;
        bool guardMath = Mathf.Abs(redSilent) < 0.001f && Mathf.Abs(redAt0 - 3.6f) < 0.02f && Mathf.Abs(redLoud - 21.0f) < 0.05f
            && Mathf.Abs(AudioMasterGuard.ThresholdDb - (-6.0f)) < 0.001f
            && Mathf.Abs(AudioMasterGuard.Ratio - 2.5f) < 0.001f
            && Mathf.Abs(AudioMasterGuard.CeilingDb - (-1.0f)) < 0.001f;
        _checks["masterGuard"] = guardAttached && guardMath;
        _notes["masterGuard"] = "attached=" + guardAttached + " processing=" + guardProcessing
            + " frames=" + (_director != null ? _director.MasterGuardProcessedFrames : 0)
            + " peakRedDb=" + F3(_director != null ? _director.MasterGuardPeakReductionDb : 0f)
            + " red(0.25/1.0/10.0)=" + F3(redSilent) + "/" + F3(redAt0) + "/" + F3(redLoud)
            + " thunderGains=" + F3(AudioDirector.ThunderTickGain) + "/" + F3(AudioDirector.ThunderStrikeGain)
            + " minInterval=" + F3(AudioDirector.ThunderStrikeMinInterval);

        if (!_checks.ContainsKey("cueR01")) _checks["cueR01"] = false;
        if (!_checks.ContainsKey("cueDedupe")) _checks["cueDedupe"] = false;
        if (!_checks.ContainsKey("uiVehicleApi")) _checks["uiVehicleApi"] = false;
        if (!_checks.ContainsKey("cuePendingDrained")) _checks["cuePendingDrained"] = false;
        if (!_checks.ContainsKey("outcomeRules")) _checks["outcomeRules"] = false;
        if (!_checks.ContainsKey("cueT05")) _checks["cueT05"] = false;
        if (!_checks.ContainsKey("thunderTick")) _checks["thunderTick"] = false;
        if (!_checks.ContainsKey("thunderStrike")) _checks["thunderStrike"] = false;
        if (!_checks.ContainsKey("cueR01")) _checks["cueR01"] = false;
        if (_notes.ContainsKey("apiTrace"))
        {
            // 已在 RunApiAfterDelayPart 追加，重新写入
        }
        _notes["apiTrace"] = string.Join(" | ", _apiTrace.ToArray());
        bool all = _checks.Count > 0;
        foreach (KeyValuePair<string, bool> kv in _checks) if (!kv.Value) all = false;
        return all;
    }

    // ---------------- JSON ----------------

    private static string F3(float v)
    {
        return v.ToString("F3", CultureInfo.InvariantCulture);
    }
    private static string F3(float[] a)
    {
        string[] parts = new string[a.Length];
        for (int i = 0; i < a.Length; i++) parts[i] = F3(a[i]);
        return string.Join(",", parts);
    }

    private static JsonValue Arr(float[] a)
    {
        JsonValue arr = JsonValue.NewArray();
        for (int i = 0; i < a.Length; i++) arr.Add(JsonValue.Number(double.Parse(F3(a[i]), CultureInfo.InvariantCulture)));
        return arr;
    }

    private static bool WriteJson()
    {
        string jsonPath = Path.Combine(OutDir, "win-audio-probe.json");
        JsonValue root = JsonValue.NewObject();
        root.Set("marker", JsonValue.String(Marker));
        bool pass = true;
        foreach (KeyValuePair<string, bool> kv in _checks) if (!kv.Value) pass = false;
        root.Set("pass", JsonValue.Bool(pass));
        JsonValue checks = JsonValue.NewObject();
        List<string> keys = new List<string>(_checks.Keys);
        keys.Sort(StringComparer.Ordinal);
        for (int i = 0; i < keys.Count; i++) checks.Set(keys[i], JsonValue.Bool(_checks[keys[i]]));
        root.Set("checks", checks);

        JsonValue summary = JsonValue.NewObject();
        summary.Set("installed", JsonValue.String(_director != null ? _director.InstalledStatus : "null"));
        summary.Set("manifestSource", JsonValue.String(_director != null ? _director.ManifestSource : "null"));
        summary.Set("manifestStatus", JsonValue.String(_manifest != null ? _manifest.Status : "null"));
        summary.Set("clips", JsonValue.Number(_director != null ? _director.ClipCount : 0));
        summary.Set("missing", JsonValue.Number(_director != null ? _director.MissingClipCount : 0));
        summary.Set("cueTableSize", JsonValue.Number(AudioDirector.EventCues.Count));
        summary.Set("musicPlaying", JsonValue.Number(_director != null ? _director.MusicPlayingCount : 0));
        summary.Set("ambiencePlaying", JsonValue.Number(_director != null ? _director.AmbiencePlayingCount : 0));
        summary.Set("thunderCount", JsonValue.Number(_director != null ? _director.ThunderCount : 0));
        summary.Set("strikeCount", JsonValue.Number(_director != null ? _director.StrikeCount : 0));
        summary.Set("duckLogCount", JsonValue.Number(_director != null ? _director.DuckLogCount : 0));
        summary.Set("sectionLogCount", JsonValue.Number(_director != null ? _director.SectionLogCount : 0));
        summary.Set("sfxCount", JsonValue.Number(_director != null ? _director.SfxCount : 0));
        summary.Set("masterGuardAttached", JsonValue.Bool(_director != null && _director.MasterGuardAttached));
        summary.Set("masterGuardProcessing", JsonValue.Bool(_director != null && _director.MasterGuardProcessing));
        summary.Set("masterGuardProcessedFrames", JsonValue.Number(_director != null ? _director.MasterGuardProcessedFrames : 0));
        summary.Set("masterGuardPeakReductionDb", JsonValue.Number(double.Parse(F3(_director != null ? _director.MasterGuardPeakReductionDb : 0f), CultureInfo.InvariantCulture)));
        summary.Set("thunderTickGain", JsonValue.Number(double.Parse(F3(AudioDirector.ThunderTickGain), CultureInfo.InvariantCulture)));
        summary.Set("thunderStrikeGain", JsonValue.Number(double.Parse(F3(AudioDirector.ThunderStrikeGain), CultureInfo.InvariantCulture)));
        summary.Set("thunderStrikeMinInterval", JsonValue.Number(double.Parse(F3(AudioDirector.ThunderStrikeMinInterval), CultureInfo.InvariantCulture)));
        root.Set("summary", summary);

        JsonValue notes = JsonValue.NewObject();
        foreach (KeyValuePair<string, string> kv in _notes) notes.Set(kv.Key, JsonValue.String(kv.Value));
        root.Set("notes", notes);

        JsonValue duckArr = JsonValue.NewArray();
        for (int i = 0; i < _duckLogs.Count; i++) duckArr.Add(JsonValue.String(_duckLogs[i]));
        root.Set("duckLogs", duckArr);

        JsonValue cases = JsonValue.NewArray();
        for (int i = 0; i < _cases.Count; i++)
        {
            CaseRecord r = _cases[i];
            JsonValue o = JsonValue.NewObject();
            o.Set("name", JsonValue.String(r.name));
            o.Set("section", JsonValue.String(r.section));
            o.Set("phase", JsonValue.String(r.phase));
            o.Set("paused", JsonValue.Bool(r.paused));
            o.Set("photo", JsonValue.Bool(r.photo));
            o.Set("activeEvent", r.activeEvent == null ? JsonValue.Null() : JsonValue.String(r.activeEvent));
            o.Set("rain", JsonValue.Number(double.Parse(F3(r.rain), CultureInfo.InvariantCulture)));
            o.Set("expectedMusic", Arr(r.expMusic));
            o.Set("targetMusic", Arr(r.targetMusic));
            o.Set("measuredMusic", Arr(r.measuredMusic));
            o.Set("expectedAmb", Arr(r.expAmb));
            o.Set("targetAmb", Arr(r.targetAmb));
            o.Set("measuredAmb", Arr(r.measuredAmb));
            o.Set("targetOk", JsonValue.Bool(r.targetOk));
            o.Set("measuredOk", JsonValue.Bool(r.measuredOk));
            o.Set("ok", JsonValue.Bool(r.ok));
            cases.Add(o);
        }
        root.Set("cases", cases);

        File.WriteAllText(jsonPath, root.ToJson(), new UTF8Encoding(false));
        Debug.Log(Marker + " json written → " + jsonPath + " pass=" + pass);
        return true;
    }

    // ---------------- 结束 ----------------

    private static void Finish(bool ok, string error)
    {
        if (!string.IsNullOrEmpty(error)) Debug.LogError(Marker + " FINISH FAIL: " + error);
        else Debug.Log(Marker + " FINISH ok=" + ok);
        SessionState.SetBool(KeyActive, false);
        SessionState.SetString(KeyStage, "done");
        EditorApplication.delayCall += delegate { EditorApplication.Exit(ok ? 0 : 1); };
    }
}