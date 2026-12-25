using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SZDQ.Config;
using SZDQ.Events;
using SZDQ.Game;
using UnityEngine;

/// <summary>
/// M0 五分钟可玩闭环切片（PR-1 + PR-3）：骑行 → 定点触发 R01 → 玩家二选一 → 后果反馈 → 终点结算 → 再来一次。
///
/// 方案：规划/M0-五分钟可玩闭环方案-骑行事件结算.md（PR-1 / PR-2 / PR-3）。
/// 边界：
///   - 只在存在 <see cref="RiderController"/> 的骑行场景自举，不改 M0Demo.unity 与 prefab；
///   - 不修改事件核心；R01 仍由既有 Violation 规则与配置判定（2 s 走机动车道）；
///   - 切片期间 EventDirectorModule 只装载 R01（EventIdFilter），其余 11 个事件留给 M1——
///     否则随机事件/其它信号事件会抢占事件槽与 8–12 s 冷却，R01 的 2 s 违规判定被饿死
///     （2026-12-16 编辑器 Play dry-run 实测：12 事件全开时骑行 250 m 未触发 R01）；
///   - 配置走 Resources/ConfigBundle（forceConfigBundle=true）：WebGL 与 Windows 构建里都没有松散 Config 目录，
///     编辑器 Play 也走同一条链，保证「离线自检/编辑器/Windows/WebGL」看到的是同一份配置；
///   - 结算与事件证据：桌面端写 game/Logs/m0-loop-rounds.json；事件日志仍由 EventDirectorModule 写 m1-events.json。
///
/// 操作：
///   - 事件出现时点界面按钮，或按数字键 1/2…；
///   - 结算卡出现后点「再来一次」，或按 R / Enter。
///
/// 命令行：
///   -m0-event-off        关断本闭环探针；
///   -m0-event-autochoice 开发用：呈现后 1 秒自动选第一个分支（默认关闭）；自动跑测见 M0LoopAutoDriver。
/// </summary>
public sealed class M0EventRideBridge : MonoBehaviour
{
    public const string OptOutFlag = "-m0-event-off";
    public const string AutoChoiceFlag = "-m0-event-autochoice";
    public const string SliceEventId = "R01";

    /// <summary>定点触发区间：骑到 80–120 m 时模拟「进入机动车道」的违章态（方案建议 z≈100 m）。</summary>
    private const float TriggerZoneStartM = 80f;
    private const float TriggerZoneEndM = 120f;

    /// <summary>违规态最长累积时间；超过仍未被事件消费就复位，避免无限挂违章。</summary>
    private const float MaxViolationSeconds = 6f;

    /// <summary>终点判定：真实里程到 194.5 m（起点 z=4 → 约 z=198.5 m），或已顶到 199.6 m 的围挡且停住。</summary>
    /// <remarks>
    /// 2026-12-18 P2 打包实跑修正：旧值 198 m 是内部车速积分口径下凑出来的；RiderController 改成按真实位移记里程后，
    /// 起点到尽头围挡满打满算只有 195.6 m，198 m 永远到不了。按真实几何改 194.5 m，兜底仍是「到围挡前 1 m 且停住」。
    /// </remarks>
    private const float FinishDistanceM = 194.5f;
    private const float FinishPositionZ = 199.3f;

    private RiderController _rider;
    private GameBootstrap _boot;
    private EventDirectorModule _events;
    private M0EventOverlay _overlay;
    private EventCueResolver _resolver;

    private Vector3 _startPos;
    private Quaternion _startRot;

    private bool _violationArmed;
    private float _violationSeconds;
    private bool _presented;
    private bool _autoChoice;
    private float _presentedAt;

    private int _runIndex;
    private float _runTime;
    private float _topSpeedKmh;
    private float _finishDistanceM;
    private bool _finished;
    private EventOutcome _lastOutcome;
    private string _lastBranchLabel;
    private readonly List<RoundRecord> _rounds = new List<RoundRecord>();

    /// <summary>结算卡是否可见（测试/证据用）。</summary>
    public bool SummaryVisible { get { return _overlay != null && _overlay.SummaryVisible; } }

    /// <summary>是否有等待玩家选择的事件横幅（自动化跑测截图时机用）。</summary>
    public bool ChoiceActive
    {
        get
        {
            return _events != null && _events.Director != null
                && _events.Director.Active != null
                && _events.Director.Active.Phase == EventPhase.AwaitingChoice;
        }
    }

    /// <summary>当前轮次序号（从 1 起；「再来一次」后 +1）。</summary>
    public int RunIndex { get { return _runIndex; } }

    /// <summary>本轮是否已结算。</summary>
    public bool RunFinished { get { return _finished; } }

    private sealed class RoundRecord
    {
        public int Round;
        public float DurationSeconds;
        public float DistanceM;
        public float TopSpeedKmh;
        public int WalletDeltaYuan;
        public int StatusDelta;
        public string EventId;
        public string BranchId;
        public string BranchLabel;
        public string OutcomeText;
        public bool IsTimeout;
        public string Chronicle;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (HasCommandLineFlag(OptOutFlag)) return;
        if (CityModeDirector.IsCityRequested) return;
        if (FindObjectOfType<M0EventRideBridge>() != null) return;

        RiderController rider = FindObjectOfType<RiderController>();
        if (rider == null) return;

        GameObject go = new GameObject("[M0EventRideBridge]");
        go.AddComponent<M0EventRideBridge>();
        Debug.Log("[M0Loop] 骑行场景检测到 RiderController，已挂载事件闭环切片（PR-1~PR-3）");
    }

    private void Start()
    {
        _rider = FindObjectOfType<RiderController>();
        if (_rider == null)
        {
            enabled = false;
            return;
        }

        _autoChoice = HasCommandLineFlag(AutoChoiceFlag);
        _startPos = _rider.transform.position;
        _startRot = _rider.transform.rotation;

        if (!CreateDirector())
        {
            enabled = false;
            return;
        }

        List<string> resolverErrors;
        _resolver = EventCueResolver.Build(_boot.Config, out resolverErrors);
        for (int i = 0; i < resolverErrors.Count; i++) Debug.LogWarning("[M0Loop] 呈现配置：" + resolverErrors[i]);

        _overlay = M0EventOverlay.Create(_events, _resolver);
        _overlay.RestartClicked += OnRestartClicked;
        _runIndex = 1;

        Debug.Log("[M0Loop] 事件闭环切片就绪：第 1 轮开始，骑手 " + _rider.name
            + "，定点触发区间 " + TriggerZoneStartM.ToString("F0") + "–" + TriggerZoneEndM.ToString("F0") + " m"
            + "，终点 " + FinishDistanceM.ToString("F1") + " m（真实里程，约世界 z=198.5）");
    }

    private void OnDestroy()
    {
        UnhookDirector();
        if (_overlay != null) _overlay.RestartClicked -= OnRestartClicked;
    }

    private bool CreateDirector()
    {
        GameObject go = new GameObject("[GameBootstrap-M0Loop]");
        go.SetActive(false); // 先配字段与模块，再激活触发 Awake
        _boot = go.AddComponent<GameBootstrap>();
        _boot.configFolder = "Config";
        _boot.configSubFolder = "";
        _boot.forceConfigBundle = true; // WebGL 与 Windows 构建里没有松散 Config 目录，统一走 Resources/ConfigBundle
        _boot.logIssues = true;

        EventDirectorModule module = new EventDirectorModule();
        module.EventIdFilter = new[] { SliceEventId }; // 切片只启用 R01；完整 12 事件留给 M1
        _boot.AddModule(module);
        go.SetActive(true);

        _events = module;
        if (_events.Director == null)
        {
            Debug.LogWarning("[M0Loop] 没有可用的 EventDirectorModule（配置加载失败？），事件闭环关闭");
            return false;
        }

        _events.Director.Presented += OnPresented;
        _events.Director.Resolved += OnResolved;

        ConfigCatalog config = _boot.Config;
        Debug.Log("[M0Loop] GameBootstrap 状态 " + _boot.State
            + "，配置文档 " + (config == null ? 0 : config.Documents.Count)
            + " / 条目 " + (config == null ? 0 : config.Entries.Count)
            + " / 错误 " + (config == null ? 0 : config.Errors.Count)
            + "，事件目录 " + (_events.Catalog == null ? 0 : _events.Catalog.All.Count)
            + " 个（过滤器 " + SliceEventId + "）");
        return true;
    }

    private void UnhookDirector()
    {
        if (_events != null && _events.Director != null)
        {
            _events.Director.Presented -= OnPresented;
            _events.Director.Resolved -= OnResolved;
        }
    }

    private void OnRestartClicked()
    {
        RestartRun();
    }

    /// <summary>「再来一次」：重建事件模块、复位骑手、清零轮内统计。也可由测试脚本直接调用。</summary>
    public void RestartRun()
    {
        if (_rider == null) return;

        UnhookDirector();
        if (_boot != null) Destroy(_boot.gameObject);
        _boot = null;
        _events = null;

        _rider.Teleport(_startPos, _startRot);
        _rider.ResetTrip();

        // r9：重开一轮同步复位 AI 车流池到初始快照（不切换场景、不替换 Bridge 实例，sameSceneAndBridgeInstance 保持不变）。
        M0TrafficPool trafficPool = FindObjectOfType<M0TrafficPool>();
        if (trafficPool != null) trafficPool.ResetToInitial();

        _runIndex++;
        _violationArmed = false;
        _violationSeconds = 0f;
        _presented = false;
        _presentedAt = 0f;
        _finished = false;
        _runTime = 0f;
        _topSpeedKmh = 0f;
        _finishDistanceM = 0f;
        _lastOutcome = null;
        _lastBranchLabel = null;

        if (!CreateDirector())
        {
            enabled = false;
            return;
        }
        if (_overlay != null)
        {
            _overlay.Bind(_events, _resolver);
            _overlay.ResetForNewRun();
        }

        Debug.Log("[M0Loop] 第 " + _runIndex + " 轮开始：骑手已复位（里程清零、电量回满），事件模块已重建");
    }

    private void Update()
    {
        if (_events == null || _rider == null) return;
        float dt = Time.deltaTime;

        if (!_finished)
        {
            _runTime += dt;
            if (_rider.SpeedKmh > _topSpeedKmh) _topSpeedKmh = _rider.SpeedKmh;
        }

        EventDirectorCore director = _events.Director;
        if (director == null) return;

        // 键盘：事件等待选择时 1..9 对应按钮；结算后 R / Enter 再来一次。
        if (!_finished && director.Active != null && director.Active.Phase == EventPhase.AwaitingChoice)
        {
            EventDefinition activeDef = director.Active.Def;
            for (int i = 0; i < activeDef.Choices.Count && i < 9; i++)
            {
                if (DigitDown(i + 1))
                {
                    Debug.Log("[M0Loop] 键盘 " + (i + 1) + " → 选择 " + activeDef.Choices[i].Id + " " + activeDef.Choices[i].Label);
                    _events.OfferChoice(activeDef.Choices[i].Id);
                    break;
                }
            }
        }
        else if (_finished && RestartKeyDown())
        {
            RestartRun();
            return;
        }

        // 定点违章：进入 80–120 m 且当前没有活动事件时，累积违章秒数，触发 R01（Violation 规则）。
        if (!_finished && !_presented && director.Active == null)
        {
            if (!_violationArmed
                && _rider.DistanceMeters >= TriggerZoneStartM
                && _rider.DistanceMeters <= TriggerZoneEndM)
            {
                _violationArmed = true;
            }

            if (_violationArmed)
            {
                _violationSeconds += dt;
                if (_violationSeconds > MaxViolationSeconds)
                {
                    _violationArmed = false;
                    _violationSeconds = 0f;
                    Debug.LogWarning("[M0Loop] 违规态累积超时仍无事件，已复位");
                }
            }
        }

        RideState state = new RideState
        {
            OnRide = true,
            Segment = "S3", // M0 只有一段直路；本探针按方案以 S3 规则集验证闭环
            DistanceM = _rider.DistanceMeters,
            ClockMinutes = 19 * 60, // M0Demo 是夜景
            Weather = WeatherKind.Clear,
            Reversing = false,
            OnMotorLane = _violationArmed,
            StoppedAtLine = false,
            QueueAhead = 0,
            ViolationSeconds = _violationSeconds,
            DangerActive = false,
            SpeedKmh = _rider.SpeedKmh
        };
        _events.SetRideState(state);

        if (_autoChoice && director.Active != null
            && director.Active.Phase == EventPhase.AwaitingChoice
            && Time.time - _presentedAt > 1f
            && _overlay != null && _overlay.AutoSelectFirst())
        {
            Debug.Log("[M0Loop] 开发自动选择第一个分支（与界面按钮同一路径）");
        }

        // 终点结算：事件必须已处理完（Active == null），再判 198 m 或顶到围挡停住。
        if (!_finished && director.Active == null)
        {
            bool atEnd = _rider.DistanceMeters >= FinishDistanceM
                || (_rider.transform.position.z >= FinishPositionZ && _rider.SpeedKmh < 0.5f);
            if (atEnd) FinishRun();
        }
    }

    private void FinishRun()
    {
        _finished = true;
        _finishDistanceM = _rider.DistanceMeters;
        EventDirectorCore d = _events.Director;

        string body = BuildSummaryBody(d);
        if (_overlay != null) _overlay.ShowSummary(body, "再来一次（R）");

        Debug.Log("[M0Loop] 本轮结算 轮=" + _runIndex
            + " 用时=" + _runTime.ToString("F1") + "s"
            + " 里程=" + _finishDistanceM.ToString("F0") + "m"
            + " 最高速=" + _topSpeedKmh.ToString("F1") + "km/h"
            + " 钱包=" + d.TotalWalletDeltaYuan
            + " 状态=" + d.TotalStatusDelta
            + " 分支=" + (_lastOutcome == null ? "无事件" : _lastOutcome.EventId + "/" + _lastOutcome.BranchId + "(" + _lastBranchLabel + ")")
            + " 超时=" + (_lastOutcome != null && _lastOutcome.IsTimeout));

        _rounds.Add(BuildRoundRecord(d));
        WriteLoopEvidence();
    }

    private RoundRecord BuildRoundRecord(EventDirectorCore d)
    {
        RoundRecord r = new RoundRecord();
        r.Round = _runIndex;
        r.DurationSeconds = _runTime;
        r.DistanceM = _finishDistanceM;
        r.TopSpeedKmh = _topSpeedKmh;
        r.WalletDeltaYuan = d.TotalWalletDeltaYuan;
        r.StatusDelta = d.TotalStatusDelta;
        if (_lastOutcome != null)
        {
            r.EventId = _lastOutcome.EventId;
            r.BranchId = _lastOutcome.BranchId;
            r.BranchLabel = _lastBranchLabel;
            r.OutcomeText = _lastOutcome.Text;
            r.IsTimeout = _lastOutcome.IsTimeout;
            r.Chronicle = _lastOutcome.ChronicleUnlock;
        }
        return r;
    }

    private string BuildSummaryBody(EventDirectorCore d)
    {
        StringBuilder sb = new StringBuilder();
        sb.Append("用时    ").Append(_runTime.ToString("F1")).Append(" s\n");
        sb.Append("里程    ").Append(Mathf.RoundToInt(_finishDistanceM)).Append(" m\n");
        sb.Append("最高速  ").Append(_topSpeedKmh.ToString("F1")).Append(" km/h\n");
        sb.Append("钱包    ").Append(FormatDelta(d.TotalWalletDeltaYuan, " 元")).Append('\n');
        sb.Append("状态    ").Append(FormatDelta(d.TotalStatusDelta, "")).Append('\n');
        if (_lastOutcome != null)
        {
            EventDefinition def = _events.Catalog == null ? null : _events.Catalog.Get(_lastOutcome.EventId);
            string eventName = def != null ? def.Id + " " + def.Name : _lastOutcome.EventId;
            sb.Append("事件    ").Append(eventName).Append('\n');
            sb.Append("分支    ").Append(_lastBranchLabel).Append('\n');
            string chronicle = "无";
            if (d.UnlockedChronicle != null && d.UnlockedChronicle.Count > 0)
            {
                List<string> names = new List<string>(d.UnlockedChronicle);
                chronicle = string.Join("、", names.ToArray());
            }
            sb.Append("见闻录  ").Append(chronicle);
        }
        else
        {
            sb.Append("事件    未触发\n");
            sb.Append("分支    —\n");
            sb.Append("见闻录  无");
        }
        return sb.ToString();
    }

    private static string FormatDelta(int value, string unit)
    {
        if (value == 0) return "0" + unit;
        return (value > 0 ? "+" + value : value.ToString()) + unit;
    }

    private void OnPresented(EventDefinition def)
    {
        _presentedAt = Time.time;
        if (def.Id == SliceEventId)
        {
            _presented = true;
            _violationArmed = false;
            _violationSeconds = 0f;
        }
        Debug.Log("[M0Loop] 事件呈现 " + def.Id + " " + def.Name + "，阶段 "
            + (_events.Director.Active == null ? "?" : _events.Director.Active.Phase.ToString())
            + "，选择数 " + def.Choices.Count);
    }

    private void OnResolved(EventOutcome outcome)
    {
        _lastOutcome = outcome;
        _lastBranchLabel = ResolveBranchLabel(outcome);
        Debug.Log("[M0Loop] 事件结算 " + outcome.EventId + " 分支 " + outcome.BranchId + "（" + _lastBranchLabel + "）"
            + "，钱包 " + outcome.WalletDeltaYuan + "，状态 " + outcome.StatusDelta + "，超时 " + outcome.IsTimeout);
    }

    private string ResolveBranchLabel(EventOutcome outcome)
    {
        if (outcome.IsTimeout) return "超时未处理";
        EventDefinition def = _events != null && _events.Catalog != null ? _events.Catalog.Get(outcome.EventId) : null;
        if (def != null)
        {
            for (int i = 0; i < def.Choices.Count; i++)
            {
                if (def.Choices[i].Id == outcome.BranchId) return def.Choices[i].Label;
            }
        }
        return outcome.BranchId ?? string.Empty;
    }

    private void WriteLoopEvidence()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        return; // WebGL 无本地文件系统；证据走浏览器 console 的 [M0Loop] 日志
#else
        try
        {
            string logsDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
            if (!Directory.Exists(logsDir)) Directory.CreateDirectory(logsDir);

            JsonValue root = JsonValue.NewObject();
            root.Set("generatedBy", JsonValue.String("M0EventRideBridge（M0 五分钟闭环切片 PR-1~PR-3）"));
            root.Set("sliceEventId", JsonValue.String(SliceEventId));

            JsonValue rounds = JsonValue.NewArray();
            for (int i = 0; i < _rounds.Count; i++)
            {
                RoundRecord r = _rounds[i];
                JsonValue o = JsonValue.NewObject();
                o.Set("round", JsonValue.Number(r.Round));
                o.Set("durationSeconds", JsonValue.Number(Math.Round(r.DurationSeconds, 2)));
                o.Set("distanceM", JsonValue.Number(Math.Round(r.DistanceM, 1)));
                o.Set("topSpeedKmh", JsonValue.Number(Math.Round(r.TopSpeedKmh, 1)));
                o.Set("walletDeltaYuan", JsonValue.Number(r.WalletDeltaYuan));
                o.Set("statusDelta", JsonValue.Number(r.StatusDelta));
                o.Set("eventId", JsonValue.String(r.EventId ?? string.Empty));
                o.Set("branchId", JsonValue.String(r.BranchId ?? string.Empty));
                o.Set("branchLabel", JsonValue.String(r.BranchLabel ?? string.Empty));
                o.Set("outcomeText", JsonValue.String(r.OutcomeText ?? string.Empty));
                o.Set("isTimeout", JsonValue.Bool(r.IsTimeout));
                o.Set("chronicleUnlock", JsonValue.String(r.Chronicle ?? string.Empty));
                rounds.Add(o);
            }
            root.Set("rounds", rounds);

            string path = Path.Combine(logsDir, "m0-loop-rounds.json");
            File.WriteAllText(path, root.ToJson(), new UTF8Encoding(false));
            Debug.Log("[M0Loop] 闭环证据写入 " + path + "（" + _rounds.Count + " 轮）");
        }
        catch (Exception e)
        {
            Debug.LogWarning("[M0Loop] 写闭环证据失败（不影响玩法）：" + e.Message);
        }
#endif
    }

    private static bool DigitDown(int number)
    {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
        UnityEngine.InputSystem.Keyboard kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb == null) return false;
        switch (number)
        {
            case 1: return kb.digit1Key.wasPressedThisFrame;
            case 2: return kb.digit2Key.wasPressedThisFrame;
            case 3: return kb.digit3Key.wasPressedThisFrame;
            case 4: return kb.digit4Key.wasPressedThisFrame;
            case 5: return kb.digit5Key.wasPressedThisFrame;
            default: return false;
        }
#else
        int alpha = (int)KeyCode.Alpha1 + number - 1;
        int pad = (int)KeyCode.Keypad1 + number - 1;
        return Input.GetKeyDown((KeyCode)alpha) || Input.GetKeyDown((KeyCode)pad);
#endif
    }

    private static bool RestartKeyDown()
    {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
        UnityEngine.InputSystem.Keyboard kb = UnityEngine.InputSystem.Keyboard.current;
        return kb != null && (kb.rKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame);
#else
        return Input.GetKeyDown(KeyCode.R) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
#endif
    }

    private static bool HasCommandLineFlag(string flag)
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