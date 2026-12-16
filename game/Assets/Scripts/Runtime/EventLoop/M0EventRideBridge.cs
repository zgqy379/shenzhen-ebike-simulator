using System;
using System.Collections.Generic;
using SZDQ.Events;
using SZDQ.Game;
using UnityEngine;

/// <summary>
/// M0 可玩闭环探针 PR-1：把 M0 骑行状态喂给事件系统，并在定点制造一次 R01 违规触发。
///
/// 方案：规划/M0-五分钟可玩闭环方案-骑行事件结算.md（PR-1）。
/// 边界：
///   - 只在存在 <see cref="RiderController"/> 的骑行场景自举，不改 M0Demo.unity 与 prefab；
///   - 不修改事件核心，不硬编码事件 id 到核心；R01 仍由既有 Violation 规则与配置判定；
///   - 无 UI：本阶段只证明「触发 → awaiting_choice」链路（PR-2 才做选择界面）。
///
/// 命令行：
///   -m0-event-off        关断本闭环探针；
///   -m0-event-autochoice 开发用：呈现后 1 秒自动选第一个分支（默认关闭）。
/// </summary>
public sealed class M0EventRideBridge : MonoBehaviour
{
    public const string OptOutFlag = "-m0-event-off";
    public const string AutoChoiceFlag = "-m0-event-autochoice";

    /// <summary>定点触发距离（方案建议 80–120 m，取中值）。</summary>
    private const float TriggerDistanceM = 100f;

    /// <summary>违规态最长累积时间；超过仍未被事件消费就复位，避免无限挂违章。</summary>
    private const float MaxViolationSeconds = 6f;

    private RiderController _rider;
    private GameBootstrap _boot;
    private EventDirectorModule _events;
    private M0EventOverlay _overlay;
    private bool _violationArmed;
    private float _violationSeconds;
    private bool _presented;
    private bool _autoChoice;
    private float _presentedAt;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (HasCommandLineFlag(OptOutFlag)) return;
        if (FindObjectOfType<M0EventRideBridge>() != null) return;

        RiderController rider = FindObjectOfType<RiderController>();
        if (rider == null) return;

        GameObject go = new GameObject("[M0EventRideBridge]");
        go.AddComponent<M0EventRideBridge>();
        Debug.Log("[M0Loop] 骑行场景检测到 RiderController，已挂载事件闭环探针");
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

        _boot = FindObjectOfType<GameBootstrap>();
        bool created = false;
        if (_boot == null)
        {
            GameObject go = new GameObject("[GameBootstrap-M0Loop]");
            go.SetActive(false); // 先配字段与模块，再激活触发 Awake
            _boot = go.AddComponent<GameBootstrap>();
            _boot.configFolder = "Config";
            _boot.configSubFolder = "";
            _boot.logIssues = true;
            _boot.AddModule(new EventDirectorModule());
            go.SetActive(true);
            created = true;
        }

        _events = FindEventsModule(_boot);
        if (_events == null || _events.Director == null)
        {
            Debug.LogWarning("[M0Loop] 没有可用的 EventDirectorModule，事件闭环关闭");
            enabled = false;
            return;
        }

        _events.Director.Presented += OnPresented;
        _events.Director.Resolved += OnResolved;

        List<string> cueErrors;
        EventCueResolver resolver = EventCueResolver.Build(_boot.Config, out cueErrors);
        for (int i = 0; i < cueErrors.Count; i++) Debug.LogWarning("[M0Loop] 呈现配置：" + cueErrors[i]);
        _overlay = M0EventOverlay.Create(_events, resolver);

        Debug.Log("[M0Loop] 事件闭环就绪：" + (created ? "新建" : "复用") + " GameBootstrap，骑手 "
            + _rider.name + "，定点 " + TriggerDistanceM.ToString("F0") + " m");
    }

    private void OnDestroy()
    {
        if (_events != null && _events.Director != null)
        {
            _events.Director.Presented -= OnPresented;
            _events.Director.Resolved -= OnResolved;
        }
    }

    private void Update()
    {
        if (_events == null || _rider == null) return;

        if (!_presented && _rider.DistanceMeters >= TriggerDistanceM)
        {
            _violationArmed = true;
        }

        if (_violationArmed)
        {
            _violationSeconds += Time.deltaTime;
            if (_violationSeconds > MaxViolationSeconds)
            {
                _violationArmed = false;
                _violationSeconds = 0f;
                Debug.LogWarning("[M0Loop] 违规态累积超时仍无事件，已复位");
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

        if (_autoChoice && _events.Director.Active != null
            && _events.Director.Active.Phase == EventPhase.AwaitingChoice
            && Time.time - _presentedAt > 1f)
        {
            if (_overlay != null && _overlay.AutoSelectFirst())
            {
                Debug.Log("[M0Loop] 开发自动选择第一个分支（与界面按钮同一路径）");
            }
        }
    }

    private void OnPresented(EventDefinition def)
    {
        _presentedAt = Time.time;
        if (def.Id == "R01")
        {
            _presented = true;
            _violationArmed = false;
            _violationSeconds = 0f;
        }
        Debug.Log("[M0Loop] 事件呈现 " + def.Id + " " + def.Name + "，阶段 "
            + (_events.Director.Active == null ? "?" : _events.Director.Active.Phase.ToString()));
    }

    private void OnResolved(EventOutcome outcome)
    {
        Debug.Log("[M0Loop] 事件结算 " + outcome.EventId + " 分支 " + outcome.BranchId
            + "，钱包 " + outcome.WalletDeltaYuan + "，状态 " + outcome.StatusDelta
            + "，超时 " + outcome.IsTimeout);
    }

    private static EventDirectorModule FindEventsModule(GameBootstrap boot)
    {
        if (boot == null || boot.Modules == null) return null;
        for (int i = 0; i < boot.Modules.Count; i++)
        {
            EventDirectorModule events = boot.Modules[i] as EventDirectorModule;
            if (events != null) return events;
        }
        return null;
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
