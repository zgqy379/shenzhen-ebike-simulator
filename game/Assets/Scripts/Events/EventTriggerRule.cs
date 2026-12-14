using System;
using SZDQ.Config;

namespace SZDQ.Events
{
    /// <summary>触发判定种类。</summary>
    public enum TriggerKind
    {
        /// <summary>由玩法信号触发（骑手掠过、红灯转绿…），信号必须被消费一次。</summary>
        Signal = 0,
        /// <summary>由游戏时钟窗口触发（晚霞 17:30–18:30、19:00 后亮灯）。</summary>
        TimeWindow = 1,
        /// <summary>由违规状态触发（走机动车道 / 逆行持续超过阈值）。</summary>
        Violation = 2,
        /// <summary>随机触发（突降暴雨），按每秒概率评估。</summary>
        Random = 3
    }

    /// <summary>
    /// 机器可读的触发规则。
    ///
    /// 数据侧现状：Events/*.json 的 `trigger.conditions` 是散文，没有机器可读字段。
    /// 本类优先读可选的 `trigger.rule` 对象（结构见 README）；
    /// 缺失时回落到 <see cref="M1TriggerTable"/> 的内置适配表，并把「配置缺 trigger.rule」
    /// 作为已知缺口记录，不改数据会话的 JSON（见 经验沉淀/2026-12-14-M1事件框架.md）。
    /// </summary>
    public sealed class EventTriggerRule
    {
        public TriggerKind Kind;
        public EventSignalKind[] Signals = new EventSignalKind[0];
        public string[] Segments = new string[0];
        public float MinDistanceM = float.NegativeInfinity;
        public float MaxDistanceM = float.PositiveInfinity;
        public double FromMinutes;
        public double ToMinutes = 1440.0;
        public WeatherKind Weather;
        public bool RequireWeather;
        public float MinViolationSeconds;
        public bool RequireAnyViolation;
        public bool RequireStoppedAtLine;
        public int MinQueueAhead;
        public bool ForbidDangerActive;
        public double RandomChancePerSecond = 0.1;

        /// <summary>路段是否匹配。</summary>
        public bool SegmentMatches(RideState s)
        {
            if (Segments == null || Segments.Length == 0) return true;
            for (int i = 0; i < Segments.Length; i++)
            {
                if (!string.IsNullOrEmpty(s.Segment) && Segments[i] == s.Segment) return true;
            }
            return false;
        }

        /// <summary>信号是否属于本规则。</summary>
        public bool SignalMatches(EventSignalKind kind)
        {
            if (Signals == null) return false;
            for (int i = 0; i < Signals.Length; i++)
            {
                if (Signals[i] == kind) return true;
            }
            return false;
        }

        /// <summary>
        /// 只检查「快照即可判定」的部分；信号规则还要额外消费一个信号。
        /// 返回 false 时调用方不应消费信号。
        /// </summary>
        public bool StateMatches(RideState s)
        {
            if (Kind != TriggerKind.Signal && Kind != TriggerKind.TimeWindow
                && Kind != TriggerKind.Violation && Kind != TriggerKind.Random)
            {
                return false;
            }
            if (!SegmentMatches(s)) return false;
            if (s.DistanceM < MinDistanceM || s.DistanceM > MaxDistanceM) return false;
            if (ForbidDangerActive && s.DangerActive) return false;
            if (RequireStoppedAtLine && !s.StoppedAtLine) return false;
            if (MinQueueAhead > 0 && s.QueueAhead < MinQueueAhead) return false;

            switch (Kind)
            {
                case TriggerKind.TimeWindow:
                    if (s.ClockMinutes < FromMinutes || s.ClockMinutes > ToMinutes) return false;
                    if (RequireWeather && s.Weather != Weather) return false;
                    return true;

                case TriggerKind.Violation:
                    if (s.ViolationSeconds < MinViolationSeconds) return false;
                    if (RequireAnyViolation && !s.OnMotorLane && !s.Reversing) return false;
                    return true;

                case TriggerKind.Random:
                    if (RequireWeather && s.Weather != Weather) return false;
                    return true;

                case TriggerKind.Signal:
                    if (RequireWeather && s.Weather != Weather) return false;
                    return true;
            }
            return false;
        }

        /// <summary>从可选的 trigger.rule 对象解析；结构不合法返回 null 并给出原因。</summary>
        public static EventTriggerRule FromJson(JsonValue rule, out string error)
        {
            error = null;
            if (rule == null || rule.Kind != JsonKind.Object)
            {
                error = "trigger.rule 不存在或不是对象";
                return null;
            }

            EventTriggerRule r = new EventTriggerRule();
            string kind = rule.StringOr("kind", null);
            if (kind == "signal") r.Kind = TriggerKind.Signal;
            else if (kind == "timeWindow") r.Kind = TriggerKind.TimeWindow;
            else if (kind == "violation") r.Kind = TriggerKind.Violation;
            else if (kind == "random") r.Kind = TriggerKind.Random;
            else
            {
                error = "trigger.rule.kind 不识别：" + (kind ?? "(空)");
                return null;
            }

            JsonValue segs = rule["segments"];
            if (segs != null && segs.Kind == JsonKind.Array)
            {
                r.Segments = new string[segs.Count];
                for (int i = 0; i < segs.Count; i++) r.Segments[i] = segs[i].StringValue;
            }

            JsonValue signals = rule["signals"];
            if (signals != null && signals.Kind == JsonKind.Array)
            {
                r.Signals = new EventSignalKind[signals.Count];
                for (int i = 0; i < signals.Count; i++)
                {
                    EventSignalKind parsed;
                    if (!TryParseSignal(signals[i].StringValue, out parsed))
                    {
                        error = "trigger.rule.signals 不识别：" + signals[i].StringValue;
                        return null;
                    }
                    r.Signals[i] = parsed;
                }
            }

            JsonValue dist = rule["distanceM"];
            if (dist != null && dist.Kind == JsonKind.Array && dist.Count == 2)
            {
                r.MinDistanceM = (float)dist[0].NumberValue;
                r.MaxDistanceM = (float)dist[1].NumberValue;
            }

            JsonValue window = rule["timeWindow"];
            if (window != null && window.Kind == JsonKind.Object)
            {
                r.FromMinutes = window.NumberOr("fromMinutes", 0.0);
                r.ToMinutes = window.NumberOr("toMinutes", 1440.0);
            }

            string weather = rule.StringOr("weather", null);
            if (!string.IsNullOrEmpty(weather))
            {
                if (weather == "clear") r.Weather = WeatherKind.Clear;
                else if (weather == "light_rain") r.Weather = WeatherKind.LightRain;
                else if (weather == "heavy_rain") r.Weather = WeatherKind.HeavyRain;
                else
                {
                    error = "trigger.rule.weather 不识别：" + weather;
                    return null;
                }
                r.RequireWeather = true;
            }

            r.MinViolationSeconds = (float)rule.NumberOr("minViolationSeconds", 0.0);
            r.RequireAnyViolation = rule["requireAnyViolation"] != null
                && rule["requireAnyViolation"].Kind == JsonKind.Bool
                && rule["requireAnyViolation"].BoolValue;
            r.RequireStoppedAtLine = rule["requireStoppedAtLine"] != null
                && rule["requireStoppedAtLine"].Kind == JsonKind.Bool
                && rule["requireStoppedAtLine"].BoolValue;
            r.MinQueueAhead = (int)rule.NumberOr("minQueueAhead", 0.0);
            r.ForbidDangerActive = rule["forbidDangerActive"] != null
                && rule["forbidDangerActive"].Kind == JsonKind.Bool
                && rule["forbidDangerActive"].BoolValue;
            r.RandomChancePerSecond = rule.NumberOr("randomChancePerSecond", 0.1);

            if (r.Kind == TriggerKind.Signal && r.Signals.Length == 0 && string.IsNullOrEmpty(error))
            {
                // 不直接失败：允许配置只写 state 条件 + 由内置表补信号；
                // 但纯 signal 规则没有信号就永远触发不了，按错误处理。
                error = "trigger.rule.kind=signal 但没写 signals";
                return null;
            }
            return r;
        }

        public static bool TryParseSignal(string name, out EventSignalKind kind)
        {
            kind = EventSignalKind.RiderPass;
            if (name == "riderPass") { kind = EventSignalKind.RiderPass; return true; }
            if (name == "junctionGreen") { kind = EventSignalKind.JunctionGreen; return true; }
            if (name == "headOn") { kind = EventSignalKind.HeadOn; return true; }
            if (name == "parkedBlock") { kind = EventSignalKind.ParkedBlock; return true; }
            if (name == "policeStop") { kind = EventSignalKind.PoliceStop; return true; }
            if (name == "wrongLane") { kind = EventSignalKind.WrongLane; return true; }
            if (name == "reverseFined") { kind = EventSignalKind.ReverseFined; return true; }
            if (name == "rainSurge") { kind = EventSignalKind.RainSurge; return true; }
            if (name == "puddleSplash") { kind = EventSignalKind.PuddleSplash; return true; }
            return false;
        }
    }

    /// <summary>
    /// M1 事件的内置触发适配表。
    ///
    /// 来源：Events/*.json 的 trigger.by / trigger.conditions 散文，逐条对照映射；
    /// 距离窗口取自 trigger.by 里写明的子段（路口 300–420 m、桥下 620–800 m、
    /// 三分离直行 0–300 m、跨线桥 420–620 m）。这是**临时桥接**：
    /// 数据侧补 trigger.rule 后，<see cref="EventTriggerRule.FromJson"/> 优先，本表只兜底。
    /// </summary>
    public static class M1TriggerTable
    {
        private static readonly string[] S3 = { "S3" };

        public static EventTriggerRule Get(string id)
        {
            switch (id)
            {
                case "T01":
                    return Signal(EventSignalKind.RiderPass, float.NegativeInfinity, float.PositiveInfinity);
                case "T02":
                    return new EventTriggerRule
                    {
                        Kind = TriggerKind.Signal,
                        Signals = new[] { EventSignalKind.JunctionGreen },
                        Segments = S3,
                        MinDistanceM = 300f,
                        MaxDistanceM = 420f,
                        RequireStoppedAtLine = true,
                        MinQueueAhead = 6
                    };
                case "T03":
                    return Signal(EventSignalKind.HeadOn, float.NegativeInfinity, float.PositiveInfinity);
                case "T04":
                    return Signal(EventSignalKind.ParkedBlock, 620f, 800f);
                case "R01":
                    return new EventTriggerRule
                    {
                        Kind = TriggerKind.Violation,
                        Segments = S3,
                        MinViolationSeconds = 2.0f,
                        RequireAnyViolation = true
                    };
                case "R02":
                    return Signal(EventSignalKind.PoliceStop, float.NegativeInfinity, float.PositiveInfinity);
                case "R05":
                    return Signal(EventSignalKind.WrongLane, 0f, 300f);
                case "R06":
                    return Signal(EventSignalKind.ReverseFined, float.NegativeInfinity, float.PositiveInfinity);
                case "W01":
                    return new EventTriggerRule
                    {
                        Kind = TriggerKind.Random,
                        Segments = S3,
                        ForbidDangerActive = true,
                        RandomChancePerSecond = 0.1
                    };
                case "A05":
                    return new EventTriggerRule
                    {
                        Kind = TriggerKind.Signal,
                        Signals = new[] { EventSignalKind.PuddleSplash },
                        Segments = S3,
                        Weather = WeatherKind.HeavyRain,
                        RequireWeather = true
                    };
                case "F01":
                    return new EventTriggerRule
                    {
                        Kind = TriggerKind.TimeWindow,
                        Segments = S3,
                        MinDistanceM = 420f,
                        MaxDistanceM = 620f,
                        FromMinutes = 17 * 60 + 30,
                        ToMinutes = 18 * 60 + 30,
                        Weather = WeatherKind.Clear,
                        RequireWeather = true
                    };
                case "F02":
                    return new EventTriggerRule
                    {
                        Kind = TriggerKind.TimeWindow,
                        Segments = S3,
                        MinDistanceM = 420f,
                        MaxDistanceM = 620f,
                        FromMinutes = 19 * 60,
                        ToMinutes = 24 * 60
                    };
            }
            return null;
        }

        private static EventTriggerRule Signal(EventSignalKind kind, float min, float max)
        {
            return new EventTriggerRule
            {
                Kind = TriggerKind.Signal,
                Signals = new[] { kind },
                Segments = S3,
                MinDistanceM = min,
                MaxDistanceM = max
            };
        }
    }
}