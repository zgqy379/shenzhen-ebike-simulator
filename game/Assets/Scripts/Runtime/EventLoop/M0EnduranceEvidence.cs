using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// M0Demo 单进程连续 N 局耐久证据采集器（默认目标 10 局）。
/// 仅在显式传入 -m0-endurance-rounds=N 时自举，正常玩家运行零影响。
/// 依赖生产同款重启入口 M0EventRideBridge.RestartRun()（即结算卡「再来一次」按钮的公共方法），
/// 本类绝不调用 RestartRun 之外的跳关、瞬移、关碰撞或改分接口；重开节奏交给生产 -m0-event-autorestart-loop。
/// </summary>
public sealed class M0EnduranceEvidence : MonoBehaviour
{
    [Serializable]
    public sealed class RoundRecord
    {
        public int roundNo;
        public int runIndex;
        public float durationWallSec;
        public float durationGameSec;
        public float odometerAtSummaryM;
        public float maxSpeedKmh;
        public float maxStallSec;
        public string sectionsCsv = "";
        public bool sectionOrderOk;
        public bool runIndexSequential;
        public bool distanceInFinishBand;
        public bool durationInBand;
        public bool speedCapOk;
        public bool stallWithinBound;
    }

    [Serializable]
    public sealed class EvidenceReport
    {
        public string schema = "szdq-m0-endurance-v1";
        public bool pass;
        public string failReason = "";
        public int targetRounds;
        public int completedRounds;
        public int firstRunIndex;
        public int lastRunIndex;
        public string sceneNameAtStart = "";
        public int sceneBuildIndexAtStart;
        public string sceneNameAtEnd = "";
        public int sceneBuildIndexAtEnd;
        public int sceneReloadCountAfterStart;
        public bool sameSceneAndBridgeInstance;
        public float totalWallSec;
        public float totalGameSec;
        public int exceptionCount;
        public int errorCount;
        public int assertCount;
        public List<string> errorSamples = new List<string>();
        public List<string> screenshots = new List<string>();
        public List<RoundRecord> rounds = new List<RoundRecord>();
        public string unityVersion = "";
        public string deviceModel = "";
        public string graphicsDevice = "";
        public string generatedAtLocal = "";
    }

    private string _outDir = "";
    private int _targetRounds = 10;
    private float _roundTimeoutWallSec = 240f;
    private int _cycles = 1;
    private int _exportedCycle = 0;
    private bool _cycle1SnapshotRunning = false;
    private M0EventRideBridge _bridge;
    private RiderController _rider;
    private SectionDirector _sec;
    private EvidenceReport _rep;
    private bool _started;
    private bool _done;
    private float _bootWall;
    private float _totalStartWall;
    private float _totalStartGame;
    private int _activeBridgeRunIndex = -1;
    private float _roundStartWall;
    private float _roundStartGame;
    private float _roundMaxSpeed;
    private float _maxStallInRound;
    private float _stallAccum;
    private float _lastStallSampleZ;
    private float _lastStallSampleAt;
    private bool _prevSummary;
    private readonly List<string> _curSections = new List<string>();
    private M0EventRideBridge _initialBridgeRef;
    private int _sceneReloadCount;
    private readonly HashSet<string> _pendingShots = new HashSet<string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        int rounds = ReadIntArg("-m0-endurance-rounds=", 0);
        if (rounds < 2) return;
        string outDir = ReadStrArg("-m0-endurance-out=", "");
        if (string.IsNullOrEmpty(outDir))
            outDir = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "m0-endurance");
        float timeoutSec = ReadFloatArg("-m0-endurance-round-timeout=", 240f);
        var go = new GameObject("__M0EnduranceEvidence");
        DontDestroyOnLoad(go);
        var comp = go.AddComponent<M0EnduranceEvidence>();
        comp._outDir = outDir;
        comp._targetRounds = rounds;
        comp._roundTimeoutWallSec = Mathf.Max(60f, timeoutSec);
        comp._cycles = Mathf.Max(1, ReadIntArg("-m0-endurance-cycles=", 1));
        if (rounds % comp._cycles != 0) comp._cycles = 1;
    }

    private static string ReadStrArg(string prefix, string defVal)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
            if (args[i] != null && args[i].StartsWith(prefix, StringComparison.Ordinal))
                return args[i].Substring(prefix.Length);
        return defVal;
    }

    private static int ReadIntArg(string prefix, int defVal)
    {
        string s = ReadStrArg(prefix, "");
        int v;
        return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : defVal;
    }

    private static float ReadFloatArg(string prefix, float defVal)
    {
        string s = ReadStrArg(prefix, "");
        float v;
        return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : defVal;
    }

    private void Start()
    {
        Directory.CreateDirectory(_outDir);
        Application.logMessageReceived += OnLogMessage;
        _rep = new EvidenceReport
        {
            targetRounds = _targetRounds,
            unityVersion = Application.unityVersion,
            deviceModel = SystemInfo.deviceModel,
            graphicsDevice = SystemInfo.graphicsDeviceName
        };
        _bootWall = Time.realtimeSinceStartup;
        StartCoroutine(BootWait());
    }

    private void OnDestroy()
    {
        Application.logMessageReceived -= OnLogMessage;
    }

    private void OnLogMessage(string condition, string stackTrace, LogType type)
    {
        if (_rep == null) return;
        if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
        {
            if (type == LogType.Exception) _rep.exceptionCount++;
            else if (type == LogType.Error) _rep.errorCount++;
            else _rep.assertCount++;
            if (_rep.errorSamples.Count < 40)
            {
                string s = "[" + type + "] " + (condition ?? "") + " | " + (stackTrace ?? "");
                if (s.Length > 700) s = s.Substring(0, 700);
                _rep.errorSamples.Add(s);
            }
        }
    }

    private IEnumerator BootWait()
    {
        float w = 0f;
        while (w < 60f && (_bridge == null || _rider == null))
        {
            if (_bridge == null) _bridge = FindObjectOfType<M0EventRideBridge>();
            if (_rider == null) _rider = FindObjectOfType<RiderController>();
            yield return new WaitForSecondsRealtime(0.5f);
            w += 0.5f;
        }
        if (_bridge == null || _rider == null)
        {
            FailAndQuit("bootstrap_missing_bridge_or_rider");
            yield break;
        }
        _sec = FindObjectOfType<SectionDirector>();
        _initialBridgeRef = _bridge;
        _rep.sceneNameAtStart = SceneManager.GetActiveScene().name;
        _rep.sceneBuildIndexAtStart = SceneManager.GetActiveScene().buildIndex;
        SceneManager.sceneLoaded += OnSceneLoaded;
        _totalStartWall = Time.realtimeSinceStartup;
        _totalStartGame = Time.time;
        BeginRoundTracking(true);
        _started = true;
        Debug.Log("[M0Endurance] START targetRounds=" + _targetRounds + " firstRunIndex=" + _rep.firstRunIndex
            + " outDir=" + _outDir + " mode=production-RestartRun-no-scene-reload");
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (_started) _sceneReloadCount++;
    }

    private void BeginRoundTracking(bool initial)
    {
        _activeBridgeRunIndex = _bridge.RunIndex;
        if (initial) _rep.firstRunIndex = _bridge.RunIndex;
        _roundStartWall = Time.realtimeSinceStartup;
        _roundStartGame = Time.time;
        _roundMaxSpeed = 0f;
        _maxStallInRound = 0f;
        _stallAccum = 0f;
        _lastStallSampleZ = _rider != null ? _rider.transform.position.z : 0f;
        _lastStallSampleAt = Time.realtimeSinceStartup;
        _curSections.Clear();
        string cid = CurrentSectionId();
        if (cid == "S1") _curSections.Add(cid);
    }

    private string CurrentSectionId()
    {
        if (_sec == null) _sec = FindObjectOfType<SectionDirector>();
        return _sec != null ? _sec.CurrentId : "";
    }

    private void Update()
    {
        if (!_started || _done || _bridge == null || _rider == null) return;

        // 场景/桥接实例未被销毁重建（证明全程单场景单实例、靠 RestartRun 连续推进）
        Scene curScene = SceneManager.GetActiveScene();
        if (curScene.buildIndex != _rep.sceneBuildIndexAtStart || !ReferenceEquals(_bridge, _initialBridgeRef))
        {
            FailAndQuit("scene_reloaded_or_bridge_instance_replaced");
            return;
        }

        float wallNow = Time.realtimeSinceStartup;

        // 每 1s 采样一次纵向位置用于卡死时长统计
        float sampleDt = wallNow - _lastStallSampleAt;
        if (sampleDt >= 1f)
        {
            float z = _rider.transform.position.z;
            if (Mathf.Abs(z - _lastStallSampleZ) < 0.15f) _stallAccum += sampleDt;
            else _stallAccum = 0f;
            if (_stallAccum > _maxStallInRound) _maxStallInRound = _stallAccum;
            _lastStallSampleZ = z;
            _lastStallSampleAt = wallNow;
        }

        bool summary = _bridge.SummaryVisible;
        if (!summary)
        {
            string cid = CurrentSectionId();
            if (!string.IsNullOrEmpty(cid))
            {
                // 新一轮重启传送回起点后首次见到 S1 时重置本轮段序列，避免跨轮拼接。
                if (_bridge.RunIndex != _activeBridgeRunIndex)
                {
                    BeginRoundTracking(false);
                    // SectionDirector 在重建后的首帧 CurrentId 可能仍是上一轮 S5，等见到真正的 S1 再开始记录序列
                    _curSections.Clear();
                    if (cid == "S1") _curSections.Add(cid);
                }
                else if (_curSections.Count == 0)
                {
                    if (cid == "S1") _curSections.Add(cid);
                }
                else if (_curSections[_curSections.Count - 1] != cid)
                {
                    _curSections.Add(cid);
                }
            }
            if (_rider.SpeedKmh > _roundMaxSpeed) _roundMaxSpeed = _rider.SpeedKmh;

            float roundElapsed = wallNow - _roundStartWall;
            if (roundElapsed > _roundTimeoutWallSec)
            {
                FailAndQuit("round_" + (_rep.rounds.Count + 1) + "_wall_timeout_" + roundElapsed.ToString("0.0")
                    + "_z=" + _rider.transform.position.z.ToString("0.00", CultureInfo.InvariantCulture)
                    + "_sec=" + CurrentSectionId());
                return;
            }
        }
        else if (!_prevSummary)
        {
            RecordRoundSummary(wallNow);
            if (_done) return;
            if (_cycles > 1 && !_cycle1SnapshotRunning && _exportedCycle == 0 && _rep.rounds.Count >= (_targetRounds / _cycles))
            {
                _cycle1SnapshotRunning = true;
                StartCoroutine(ExportCycleSlice(1));
            }
            if (_rep.rounds.Count >= _targetRounds)
            {
                _done = true;
                StartCoroutine(FinishAfterShot(true, ""));
                return;
            }
        }
        _prevSummary = summary;
    }

    private static bool IsStrictS1ToS5(List<string> seq)
    {
        if (seq == null || seq.Count < 5 || seq[0] != "S1" || seq[seq.Count - 1] != "S5") return false;
        // 检查 S1<S2<S3<S4<S5 严格次序出现
        string[] want = { "S1", "S2", "S3", "S4", "S5" };
        int idx = 0;
        for (int i = 0; i < seq.Count && idx < want.Length; i++)
            if (seq[i] == want[idx]) idx++;
        return idx == want.Length;
    }

    private void RecordRoundSummary(float wallNow)
    {
        var rec = new RoundRecord
        {
            roundNo = _rep.rounds.Count + 1,
            runIndex = _bridge.RunIndex,
            durationWallSec = (float)Math.Round(wallNow - _roundStartWall, 2),
            durationGameSec = (float)Math.Round(Time.time - _roundStartGame, 2),
            odometerAtSummaryM = (float)Math.Round(_rider.DistanceMeters, 2),
            maxSpeedKmh = (float)Math.Round(_roundMaxSpeed, 2),
            maxStallSec = (float)Math.Round(_maxStallInRound, 2),
            sectionsCsv = string.Join("->", _curSections.ToArray())
        };
        rec.sectionOrderOk = IsStrictS1ToS5(_curSections);
        rec.runIndexSequential = rec.runIndex == _rep.firstRunIndex + (rec.roundNo - 1);
        rec.distanceInFinishBand = rec.odometerAtSummaryM >= 194.0f && rec.odometerAtSummaryM <= 260.0f;
        rec.durationInBand = rec.durationWallSec >= 10f && rec.durationWallSec < _roundTimeoutWallSec;
        rec.speedCapOk = rec.maxSpeedKmh <= 25.1f;
        rec.stallWithinBound = rec.maxStallSec <= 20f;
        _rep.rounds.Add(rec);
        _rep.completedRounds = _rep.rounds.Count;
        _rep.lastRunIndex = rec.runIndex;
        Debug.Log("[M0Endurance] ROUND_OK #" + rec.roundNo + " runIndex=" + rec.runIndex
            + " durWall=" + rec.durationWallSec.ToString("0.00", CultureInfo.InvariantCulture) + "s"
            + " dist=" + rec.odometerAtSummaryM.ToString("0.0", CultureInfo.InvariantCulture) + "m"
            + " maxKmh=" + rec.maxSpeedKmh.ToString("0.0", CultureInfo.InvariantCulture)
            + " maxStall=" + rec.maxStallSec.ToString("0.0", CultureInfo.InvariantCulture)
            + " sections=" + rec.sectionsCsv + " orderOk=" + rec.sectionOrderOk);

        // 第 1、5 及最后一轮在结算卡弹出后同步抓帧截图（下一轮 2.4s 后才重开，足够落盘）
        if (rec.roundNo == 1 || rec.roundNo == 5 || rec.roundNo == _targetRounds)
        {
            string shotName = string.Format(CultureInfo.InvariantCulture, "m0-endurance-round{0:00}-summary.png", rec.roundNo);
            _pendingShots.Add(shotName);
            StartCoroutine(CaptureSummaryShot(rec.roundNo));
        }

        WriteProgressSnapshot();
    }

    private IEnumerator CaptureSummaryShot(int roundNo)
    {
        string fileName = string.Format(CultureInfo.InvariantCulture, "m0-endurance-round{0:00}-summary.png", roundNo);
        yield return new WaitForSecondsRealtime(0.4f);
        yield return new WaitForEndOfFrame();
        bool ok = CapturePngSync(fileName);
        if (ok && !_rep.screenshots.Contains(fileName)) _rep.screenshots.Add(fileName);
        _pendingShots.Remove(fileName);
    }

    private bool CapturePngSync(string fileName)
    {
        try
        {
            Texture2D tex = ScreenCapture.CaptureScreenshotAsTexture();
            byte[] png = tex.EncodeToPNG();
            Destroy(tex);
            if (png == null || png.Length < 40000) return false;
            File.WriteAllBytes(Path.Combine(_outDir, fileName), png);
            return true;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[M0Endurance] capture failed " + fileName + ": " + e.Message);
            return false;
        }
    }

    private IEnumerator ExportCycleSlice(int cycleIdx)
    {
        int size = _targetRounds / _cycles;
        int startIdx = (cycleIdx - 1) * size;
        int endIdx = Mathf.Min(startIdx + size, _rep.rounds.Count);
        if (endIdx - startIdx != size) { _cycle1SnapshotRunning = false; yield break; }
        // 最多等 2.6s 让该段末尾结算截图（如第 10/20 局）落盘
        float wEnd = Time.realtimeSinceStartup + 2.6f;
        while (_pendingShots.Count > 0 && Time.realtimeSinceStartup < wEnd)
            yield return new WaitForSecondsRealtime(0.1f);

        string subDir = Path.Combine(_outDir, string.Format(CultureInfo.InvariantCulture, "cycle{0}-{1}", cycleIdx, size));
        Directory.CreateDirectory(subDir);
        var sub = new EvidenceReport
        {
            targetRounds = size,
            completedRounds = size,
            firstRunIndex = _rep.rounds[startIdx].runIndex,
            lastRunIndex = _rep.rounds[endIdx - 1].runIndex,
            sceneNameAtStart = _rep.sceneNameAtStart,
            sceneBuildIndexAtStart = _rep.sceneBuildIndexAtStart,
            sceneNameAtEnd = SceneManager.GetActiveScene().name,
            sceneBuildIndexAtEnd = SceneManager.GetActiveScene().buildIndex,
            sceneReloadCountAfterStart = _sceneReloadCount,
            sameSceneAndBridgeInstance = (_sceneReloadCount == 0 && SceneManager.GetActiveScene().buildIndex == _rep.sceneBuildIndexAtStart && ReferenceEquals(_bridge, _initialBridgeRef)),
            totalWallSec = (float)Math.Round(Time.realtimeSinceStartup - _totalStartWall, 2),
            totalGameSec = (float)Math.Round(Time.time - _totalStartGame, 2),
            exceptionCount = _rep.exceptionCount,
            errorCount = _rep.errorCount,
            assertCount = _rep.assertCount,
            errorSamples = new List<string>(_rep.errorSamples),
            unityVersion = _rep.unityVersion,
            deviceModel = _rep.deviceModel,
            graphicsDevice = _rep.graphicsDevice,
            generatedAtLocal = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            failReason = "",
        };
        bool rowsOk = true;
        for (int i = startIdx; i < endIdx; i++)
        {
            RoundRecord srcR = _rep.rounds[i];
            if (!(srcR.sectionOrderOk && srcR.distanceInFinishBand && srcR.durationInBand && srcR.speedCapOk && srcR.stallWithinBound)) rowsOk = false;
            sub.rounds.Add(new RoundRecord
            {
                roundNo = i - startIdx + 1,
                runIndex = srcR.runIndex,
                durationWallSec = srcR.durationWallSec,
                durationGameSec = srcR.durationGameSec,
                odometerAtSummaryM = srcR.odometerAtSummaryM,
                maxSpeedKmh = srcR.maxSpeedKmh,
                maxStallSec = srcR.maxStallSec,
                sectionsCsv = srcR.sectionsCsv,
                sectionOrderOk = srcR.sectionOrderOk,
                runIndexSequential = (srcR.runIndex == sub.firstRunIndex + (i - startIdx)),
                distanceInFinishBand = srcR.distanceInFinishBand,
                durationInBand = srcR.durationInBand,
                speedCapOk = srcR.speedCapOk,
                stallWithinBound = srcR.stallWithinBound,
            });
        }
        foreach (string fn in _rep.screenshots)
        {
            // 归入落在本段 runIndex 时间范围内的截图：第 1/5/10 张或末局截图
            string srcPng = Path.Combine(_outDir, fn);
            if (File.Exists(srcPng) && new FileInfo(srcPng).Length > 40000)
            {
                File.Copy(srcPng, Path.Combine(subDir, fn), true);
                sub.screenshots.Add(fn);
            }
        }
        sub.pass = rowsOk && sub.sameSceneAndBridgeInstance && sub.exceptionCount == 0 && sub.errorCount == 0 && sub.assertCount == 0 && sub.screenshots.Count >= 1;
        string js = JsonUtility.ToJson(sub, true).Replace("\r\n", "\n").Replace("\r", "\n");
        File.WriteAllText(Path.Combine(subDir, "m0-endurance-evidence.json"), js + "\n", new UTF8Encoding(false));
        string prodLedger = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs", "m0-loop-rounds.json"));
        if (File.Exists(prodLedger))
            File.Copy(prodLedger, Path.Combine(subDir, "m0-loop-rounds.json"), true);
        _exportedCycle = Mathf.Max(_exportedCycle, cycleIdx);
        if (cycleIdx == 1) _cycle1SnapshotRunning = false;
        Debug.Log("[M0Endurance] CYCLE_EXPORTED idx=" + cycleIdx + " pass=" + sub.pass + " runIndexRange=" + sub.firstRunIndex + ".." + sub.lastRunIndex + " dir=" + subDir);
    }

    private void WriteProgressSnapshot()
    {
        _rep.sceneNameAtEnd = SceneManager.GetActiveScene().name;
        _rep.sceneBuildIndexAtEnd = SceneManager.GetActiveScene().buildIndex;
        _rep.sceneReloadCountAfterStart = _sceneReloadCount;
        string json = JsonUtility.ToJson(_rep, true).Replace("\r\n", "\n").Replace("\r", "\n");
        File.WriteAllText(Path.Combine(_outDir, "m0-endurance-progress.json"), json + "\n", new UTF8Encoding(false));
    }

    private IEnumerator FinishAfterShot(bool allRoundsDone, string failReason)
    {
        float waitUntil = Time.realtimeSinceStartup + 3.5f;
        while (_pendingShots.Count > 0 && Time.realtimeSinceStartup < waitUntil)
            yield return new WaitForSecondsRealtime(0.2f);
        yield return new WaitForSecondsRealtime(0.5f);
        if (_cycles > 1 && _exportedCycle < _cycles)
        {
            // 确保第 1 段已导出完成（并行协程若仍在等待截图则等它收尾）
            float guardT = Time.realtimeSinceStartup + 6f;
            while (_cycle1SnapshotRunning && Time.realtimeSinceStartup < guardT)
                yield return new WaitForSecondsRealtime(0.2f);
            if (_exportedCycle == 0)
                yield return ExportCycleSlice(1);
            if (allRoundsDone)
                yield return ExportCycleSlice(_cycles);
        }
        _rep.sceneNameAtEnd = SceneManager.GetActiveScene().name;
        _rep.sceneBuildIndexAtEnd = SceneManager.GetActiveScene().buildIndex;
        _rep.sceneReloadCountAfterStart = _sceneReloadCount;
        _rep.sameSceneAndBridgeInstance = _rep.sceneBuildIndexAtEnd == _rep.sceneBuildIndexAtStart && _sceneReloadCount == 0 && ReferenceEquals(_bridge, _initialBridgeRef);
        _rep.totalWallSec = (float)Math.Round(Time.realtimeSinceStartup - _totalStartWall, 2);
        _rep.totalGameSec = (float)Math.Round(Time.time - _totalStartGame, 2);
        _rep.failReason = failReason;

        bool roundsPass = _rep.rounds.Count == _targetRounds;
        foreach (RoundRecord r in _rep.rounds)
            if (!(r.sectionOrderOk && r.runIndexSequential && r.distanceInFinishBand && r.durationInBand && r.speedCapOk && r.stallWithinBound))
                roundsPass = false;

        _rep.pass = allRoundsDone && roundsPass
            && _rep.sameSceneAndBridgeInstance
            && _rep.exceptionCount == 0 && _rep.errorCount == 0 && _rep.assertCount == 0
            && _rep.screenshots.Count >= 1;

        string json = JsonUtility.ToJson(_rep, true).Replace("\r\n", "\n").Replace("\r", "\n");
        File.WriteAllText(Path.Combine(_outDir, "m0-endurance-evidence.json"), json + "\n", new UTF8Encoding(false));
        Debug.Log("[M0Endurance] DONE pass=" + _rep.pass + " rounds=" + _rep.rounds.Count + "/" + _targetRounds
            + " wallSec=" + _rep.totalWallSec + " exc=" + _rep.exceptionCount + " err=" + _rep.errorCount + " reason=" + _rep.failReason);

        Application.Quit(_rep.pass ? 0 : 2);
        yield return new WaitForSecondsRealtime(6f);
        System.Diagnostics.Process.GetCurrentProcess().Kill();
    }

    private void FailAndQuit(string reason)
    {
        if (_done) return;
        _done = true;
        StartCoroutine(FinishAfterShot(false, reason));
    }
}
