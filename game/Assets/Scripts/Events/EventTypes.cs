using System;
using System.Collections.Generic;
using SZDQ.Config;

namespace SZDQ.Events
{
    /// <summary>天气档位，口径与 Config/Rules/weather、Tuning/weather 一致。</summary>
    public enum WeatherKind
    {
        Clear = 0,
        LightRain = 1,
        HeavyRain = 2
    }

    /// <summary>
    /// 玩法侧发给事件系统的信号。信号只表示「这一刻发生了什么」，
    /// 是否构成事件由 <see cref="EventTriggerRule"/> 结合 <see cref="RideState"/> 判定。
    /// </summary>
    public enum EventSignalKind
    {
        RiderPass = 0,
        JunctionGreen = 1,
        HeadOn = 2,
        ParkedBlock = 3,
        PoliceStop = 4,
        WrongLane = 5,
        ReverseFined = 6,
        RainSurge = 7,
        PuddleSplash = 8
    }

    /// <summary>
    /// 触发判定所需的骑行快照。由玩法层每帧填，事件系统只读，不反向改玩法状态。
    /// </summary>
    public struct RideState
    {
        public bool OnRide;
        public string Segment;
        public float DistanceM;
        public double ClockMinutes;
        public WeatherKind Weather;
        public bool Reversing;
        public bool OnMotorLane;
        public bool StoppedAtLine;
        public int QueueAhead;
        public float ViolationSeconds;
        public bool DangerActive;
        public float SpeedKmh;
    }

    /// <summary>带时间戳的信号。信号有 2 s 有效期，过期未消费即丢弃。</summary>
    public struct EventSignal
    {
        public EventSignalKind Kind;
        public double AtSeconds;
    }

    /// <summary>事件状态机阶段。</summary>
    public enum EventPhase
    {
        None = 0,
        Presented = 1,
        AwaitingChoice = 2,
        Resolved = 3,
        TimedOut = 4
    }

    /// <summary>需求原文的玩家选择（照抄第 7 章）。分支后果由 Rules/penalties.json 给数值。</summary>
    public sealed class EventChoice
    {
        public string Id;
        public string Label;
        public string ConsequenceText;
    }

    /// <summary>
    /// M1 微应对（2026-12-14 用户拍板新增）：不改变事件走向，只改当次即时反馈与字幕独白。
    /// <see cref="AffectsOutcome"/> 必须为 false；为 true 时事件目录直接报错，不允许进运行时。
    /// </summary>
    public sealed class EventMicroResponse
    {
        public string Id;
        public string Action;
        public string Text;
        public string SubtitleMonologue;
        public string CameraFeedback;
        public string SfxFeedback;
        public bool AffectsOutcome;
    }

    /// <summary>需求原文的后果分支（只读展示；数值在 Tuning 与 Rules 里）。</summary>
    public sealed class EventConsequence
    {
        public string Id;
        public string Text;
        public string Origin;
    }

    /// <summary>一次事件结算的结果。钱包与状态为增量，由玩法层统一应用。</summary>
    public sealed class EventOutcome
    {
        public string EventId;
        public string BranchId;
        public string Text;
        public string ChronicleUnlock;
        public int WalletDeltaYuan;
        public int StatusDelta;
        public double TimeCostSeconds;
        public bool IsTimeout;
        public string MicroFeedback;

        public EventOutcome Clone()
        {
            return new EventOutcome
            {
                EventId = EventId,
                BranchId = BranchId,
                Text = Text,
                ChronicleUnlock = ChronicleUnlock,
                WalletDeltaYuan = WalletDeltaYuan,
                StatusDelta = StatusDelta,
                TimeCostSeconds = TimeCostSeconds,
                IsTimeout = IsTimeout,
                MicroFeedback = MicroFeedback
            };
        }
    }

    /// <summary>事件日志的一条记录；序列化为 m1-events.json 的 entries。</summary>
    public sealed class EventLogRecord
    {
        public double AtSeconds;
        public string EventId;
        public string Phase;
        public string Detail;

        public JsonValue ToJson()
        {
            JsonValue o = JsonValue.NewObject();
            o.Set("t", JsonValue.Number(Math.Round(AtSeconds, 2)));
            o.Set("event", JsonValue.String(EventId ?? string.Empty));
            o.Set("phase", JsonValue.String(Phase ?? string.Empty));
            o.Set("detail", JsonValue.String(Detail ?? string.Empty));
            return o;
        }
    }
}