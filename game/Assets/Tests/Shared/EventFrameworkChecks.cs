using System;
using System.Collections.Generic;
using System.IO;
using SZDQ.Config;
using SZDQ.Events;

namespace SZDQ.Tests.Shared
{
    /// <summary>一条事件自检用例结果（同时进 CheckReport 与 m1-events.json）。</summary>
    public sealed class EventCaseRecord
    {
        public string EventId;
        public string Assertion;
        public bool Passed;
        public string Message;
    }

    /// <summary>
    /// M1 Phase 6 事件框架离线自检（与 EditMode 单测共用，纯 C#、无 UnityEngine）。
    ///
    /// 覆盖（对应 规划/M1-内容型垂直切片-设计方案.md A5/A15/B4、ES-003/004/005/006）：
    ///   1. 12 个事件定义全部解析（id、应对数、触发规则、自动化用例 id）；
    ///   2. 每个事件：负向不触发、正向可触发；
    ///   3. 每个事件玩家应对数 ≥2（选择 + 微应对）；
    ///   4. 有选择的：每个选择都可选并结算到对应分支，罚款/状态与需求原文一致；
    ///      无选择的：每个微应对可触发，且结果（钱包/状态/见闻录）与不做微应对完全相同；
    ///   5. 结算后间隔落在 densityIntervalSeconds（8–12 s），冷却未过不重复触发；
    ///   6. 见闻录只解锁一次（T01、F02）。
    /// </summary>
    public static class EventFrameworkChecks
    {
        public static readonly string[] ExpectedEvents =
        {
            "T01", "T02", "T03", "T04", "R01", "R02", "R05", "R06", "W01", "A05", "F01", "F02"
        };

        public static List<EventCaseRecord> LastCases = new List<EventCaseRecord>();
        public static Dictionary<string, string> AutomationCases = new Dictionary<string, string>(StringComparer.Ordinal);
        public static string ConfigSource = string.Empty;
        public static List<string> LastConfigDiagnostics = new List<string>();
        public static int SeedUsed = 20261214;

        public static CheckReport RunAll(string gameDir, int seed = 20261214)
        {
            CheckReport report = new CheckReport();
            LastCases = new List<EventCaseRecord>();
            AutomationCases = new Dictionary<string, string>(StringComparer.Ordinal);
            SeedUsed = seed;

            string configRoot = ResolveConfigRoot(gameDir);
            ConfigSource = configRoot ?? string.Empty;
            if (configRoot == null)
            {
                Check(report, "config", "resolve", false, "找不到 Config/Events（真实配置或 fixtures 都没有）");
                return report;
            }

            Check(report, "config", "found", true, configRoot);

            ConfigCatalog config = ConfigLoader.Load(configRoot);
            // ConfigLoader 的诊断（schema origin 集合、items 缺 id、跨文件引用等）
            // 属于数据侧待收敛项，不作为事件框架的失败项；单独记录，证据里如实列出。
            LastConfigDiagnostics = new List<string>(config.Errors);

            EventCatalog catalog = EventCatalog.Build(config);
            for (int i = 0; i < catalog.Errors.Count; i++)
            {
                Check(report, "catalog", "parse", false, catalog.Errors[i]);
            }
            if (catalog.Errors.Count == 0) Check(report, "catalog", "parse", true, "12 个事件无解析错误");

            Check(report, "catalog", "count", catalog.All.Count == ExpectedEvents.Length,
                "事件数 " + catalog.All.Count + "，期望 " + ExpectedEvents.Length);
            for (int i = 0; i < ExpectedEvents.Length; i++)
            {
                Check(report, "catalog", "has_" + ExpectedEvents[i], catalog.Get(ExpectedEvents[i]) != null,
                    "缺事件 " + ExpectedEvents[i]);
            }

            HashSet<string> triggered = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ExpectedEvents.Length; i++)
            {
                EventDefinition def = catalog.Get(ExpectedEvents[i]);
                if (def == null) continue;
                AutomationCases[def.Id] = def.AcceptanceCaseId ?? ("case_" + def.Id.ToLowerInvariant());
                RunEvent(report, catalog, def, seed, triggered);
            }

            EventPresentationChecks.Run(report, config, catalog, LastCases);

            Check(report, "summary", "all_12_triggered", triggered.Count == ExpectedEvents.Length,
                "已触发 " + triggered.Count + " / " + ExpectedEvents.Length);

            return report;
        }

        private static string ResolveConfigRoot(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir)) return null;
            string real = Path.Combine(gameDir, "Assets", "Config");
            if (Directory.Exists(Path.Combine(real, "Events"))) return real;
            string fixtures = Path.Combine(gameDir, "Tools", "events-selftest", "fixtures", "Config");
            if (Directory.Exists(Path.Combine(fixtures, "Events"))) return fixtures;
            return null;
        }

        private static void RunEvent(CheckReport report, EventCatalog fullCatalog, EventDefinition def, int seed,
            HashSet<string> triggered)
        {
            string id = def.Id;
            // 单事件目录：避免其它事件（尤其随机暴雨）抢占，使断言可重复。
            EventCatalog catalog = fullCatalog.Subset(id);

            Check(report, id, "rule_present", def.Trigger != null, "没有可用触发规则");
            Check(report, id, "trigger_source", true,
                def.TriggerSource == TriggerRuleRef.Config ? "配置自带 trigger.rule" : "内置适配表兜底（数据侧待补 trigger.rule）");
            Check(report, id, "responses>=2", def.ResponseCount >= 2,
                "应对数 " + def.ResponseCount + "（选择 " + def.Choices.Count + "，微应对 " + def.MicroResponses.Count + "）");
            Check(report, id, "automation_case", !string.IsNullOrEmpty(def.AcceptanceCaseId),
                "缺 acceptance.automationCaseId");

            // ---- 负向：条件不满足时不触发 ----
            EventDirectorCore negative = new EventDirectorCore(catalog, seed);
            Simulate(negative, BuildState(def, false), 2.0, 0.1);
            Check(report, id, "negative_not_triggered", negative.Active == null && CountPhase(negative, "trigger") == 0,
                "条件不满足仍触发了：" + (negative.Active != null ? negative.Active.Def.Id : "日志有 trigger"));

            // ---- 正向：条件满足时触发 ----
            EventDirectorCore director = new EventDirectorCore(catalog, seed);
            bool fired = TriggerFresh(director, def);
            Check(report, id, "triggered", fired,
                "正向条件下 " + (def.Trigger != null && def.Trigger.Kind == TriggerKind.Random ? "300 s 内" : "3 s 内") + "未触发");
            if (!fired) return;
            triggered.Add(id);

            // ---- 选择分支 / 微应对 ----
            if (def.HasChoices)
            {
                CheckChoices(report, catalog, def, seed);
                CheckTimeout(report, catalog, def, seed);
            }
            else
            {
                CheckMicros(report, catalog, def, seed);
            }

            // ---- 冷却与密度 ----
            CheckCooldown(report, catalog, def, seed);

            // ---- 见闻录去重 ----
            if (!string.IsNullOrEmpty(def.ChronicleUnlock)) CheckChronicleOnce(report, catalog, def, seed);
        }

        private static void CheckChoices(CheckReport report, EventCatalog catalog, EventDefinition def, int seed)
        {
            for (int i = 0; i < def.Choices.Count; i++)
            {
                EventChoice choice = def.Choices[i];
                EventDirectorCore d = new EventDirectorCore(catalog, seed);
                if (!TriggerFresh(d, def))
                {
                    Check(report, def.Id, "choice_" + choice.Id + "_trigger", false, "未能触发");
                    continue;
                }
                bool accepted = d.OfferChoice(choice.Id);
                Check(report, def.Id, "choice_" + choice.Id + "_accepted", accepted, "选择被拒绝");
                if (!accepted) continue;

                EventOutcome outcome = d.LastOutcome;
                Check(report, def.Id, "choice_" + choice.Id + "_resolved", outcome != null, "没有结算结果");
                if (outcome == null) continue;
                Check(report, def.Id, "choice_" + choice.Id + "_branch", outcome.BranchId == choice.Id,
                    "分支 " + outcome.BranchId + "，期望 " + choice.Id);

                string message;
                bool expected = MatchExpectedOutcome(def.Id, choice.Label, outcome, out message);
                Check(report, def.Id, "choice_" + choice.Id + "_outcome", expected, message);
            }
        }

        /// <summary>有选择的事件超时未处理：按 M1 口径不产生罚款与状态变化。</summary>
        private static void CheckTimeout(CheckReport report, EventCatalog catalog, EventDefinition def, int seed)
        {
            EventDirectorCore d = new EventDirectorCore(catalog, seed);
            if (!TriggerFresh(d, def))
            {
                Check(report, def.Id, "timeout_trigger", false, "未能触发");
                return;
            }
            Simulate(d, BuildState(def, true), def.DurationSeconds + 0.2, 0.1);
            EventOutcome outcome = d.LastOutcome;
            Check(report, def.Id, "timeout_resolved", outcome != null && outcome.IsTimeout, "超时未结算");
            if (outcome == null) return;
            Check(report, def.Id, "timeout_no_penalty", outcome.WalletDeltaYuan == 0 && outcome.StatusDelta == 0,
                "超时仍有后果：钱包 " + outcome.WalletDeltaYuan + "，状态 " + outcome.StatusDelta);
        }

        private static void CheckMicros(CheckReport report, EventCatalog catalog, EventDefinition def, int seed)
        {
            EventOutcome baseline = RunMicroBaseline(catalog, def, seed);
            if (baseline == null)
            {
                Check(report, def.Id, "micro_baseline", false, "基线未结算");
                return;
            }

            for (int i = 0; i < def.MicroResponses.Count; i++)
            {
                EventMicroResponse micro = def.MicroResponses[i];
                EventDirectorCore d = new EventDirectorCore(catalog, seed);
                if (!TriggerFresh(d, def))
                {
                    Check(report, def.Id, "micro_" + micro.Id + "_trigger", false, "未能触发");
                    continue;
                }
                bool accepted = d.OfferMicro(micro.Id);
                Check(report, def.Id, "micro_" + micro.Id + "_accepted", accepted, "微应对被拒绝");
                if (!accepted) continue;

                Simulate(d, BuildState(def, true), def.DurationSeconds + 0.2, 0.1);
                EventOutcome outcome = d.LastOutcome;
                Check(report, def.Id, "micro_" + micro.Id + "_resolved", outcome != null, "没有结算结果");
                if (outcome == null) continue;

                bool same = outcome.WalletDeltaYuan == baseline.WalletDeltaYuan
                    && outcome.StatusDelta == baseline.StatusDelta
                    && outcome.ChronicleUnlock == baseline.ChronicleUnlock
                    && !outcome.IsTimeout;
                Check(report, def.Id, "micro_" + micro.Id + "_no_outcome_change", same,
                    "微应对改了结果：钱包 " + outcome.WalletDeltaYuan + "/" + baseline.WalletDeltaYuan
                    + "，状态 " + outcome.StatusDelta + "/" + baseline.StatusDelta
                    + "，见闻录 " + (outcome.ChronicleUnlock ?? "无") + "/" + (baseline.ChronicleUnlock ?? "无"));
                Check(report, def.Id, "micro_" + micro.Id + "_feedback", outcome.MicroFeedback != null
                    && outcome.MicroFeedback.IndexOf(micro.Id, StringComparison.Ordinal) >= 0, "微应对反馈未记录");
            }
        }

        private static EventOutcome RunMicroBaseline(EventCatalog catalog, EventDefinition def, int seed)
        {
            EventDirectorCore d = new EventDirectorCore(catalog, seed);
            if (!TriggerFresh(d, def)) return null;
            Simulate(d, BuildState(def, true), def.DurationSeconds + 0.2, 0.1);
            return d.LastOutcome;
        }

        private static void CheckCooldown(CheckReport report, EventCatalog catalog, EventDefinition def, int seed)
        {
            EventDirectorCore d = new EventDirectorCore(catalog, seed);
            if (!TriggerFresh(d, def)) return;
            d.OfferChoice(def.Choices.Count > 0 ? def.Choices[0].Id : null);
            if (def.Choices.Count == 0) Simulate(d, BuildState(def, true), def.DurationSeconds + 0.2, 0.1);
            if (d.LastOutcome == null) return;

            double gap = d.NextAllowedAt - d.Now;
            bool gapOk = gap >= def.DensityMinSeconds - 0.001 && gap <= def.DensityMaxSeconds + 0.001;
            Check(report, def.Id, "density_gap_8_12", gapOk,
                "结算后间隔 " + Math.Round(gap, 2) + " s，期望 " + def.DensityMinSeconds + "–" + def.DensityMaxSeconds + " s");

            PushSignals(d, SignalsFor(def));
            Simulate(d, BuildState(def, true), 1.0, 0.1);
            Check(report, def.Id, "cooldown_blocks_retrigger", d.Active == null,
                "冷却期内重复触发：" + (d.Active != null ? d.Active.Def.Id : "无"));

            if (def.Trigger != null && def.Trigger.Kind == TriggerKind.Random) return;

            double wait = d.CooldownRemainingSeconds(def.Id) + 0.4;
            Simulate(d, BuildState(def, true), wait, 0.1);
            PushSignals(d, SignalsFor(def));
            Simulate(d, BuildState(def, true), 2.0, 0.1);
            Check(report, def.Id, "retrigger_after_cooldown", d.Active != null, "冷却结束后未能再次触发");
        }

        private static void CheckChronicleOnce(CheckReport report, EventCatalog catalog, EventDefinition def, int seed)
        {
            EventDirectorCore d = new EventDirectorCore(catalog, seed);
            if (!TriggerFresh(d, def)) return;
            ResolveQuick(d, def);
            string first = d.LastOutcome == null ? null : d.LastOutcome.ChronicleUnlock;
            Check(report, def.Id, "chronicle_first_unlock", !string.IsNullOrEmpty(first),
                "首次未解锁：" + (first ?? "null"));

            double wait = d.CooldownRemainingSeconds(def.Id) + 0.4;
            Simulate(d, BuildState(def, true), wait, 0.1);
            PushSignals(d, SignalsFor(def));
            Simulate(d, BuildState(def, true), 2.0, 0.1);
            if (d.Active == null)
            {
                Check(report, def.Id, "chronicle_second_trigger", false, "冷却后未能二次触发");
                return;
            }
            ResolveQuick(d, def);
            string second = d.LastOutcome == null ? null : d.LastOutcome.ChronicleUnlock;
            Check(report, def.Id, "chronicle_unlock_once", second == null,
                "第二次仍解锁：" + (second ?? "null"));
        }

        private static void ResolveQuick(EventDirectorCore d, EventDefinition def)
        {
            if (def.Choices.Count > 0) d.OfferChoice(def.Choices[0].Id);
            else Simulate(d, BuildState(def, true), def.DurationSeconds + 0.2, 0.1);
        }

        /// <summary>罚款 / 状态期望值（独立照需求原文与 Rules 的呈现口径写死，用来反查实现）。</summary>
        private static bool MatchExpectedOutcome(string eventId, string choiceLabel, EventOutcome outcome, out string message)
        {
            message = string.Empty;
            switch (eventId)
            {
                case "R01":
                    if (choiceLabel == "靠边接受检查") return Expect(outcome, -50, 0, out message);
                    if (choiceLabel == "加速逃离") return Expect(outcome, -50, -15, out message);
                    break;
                case "R02":
                    if (choiceLabel == "配合") return Expect(outcome, -50, 0, out message);
                    if (choiceLabel == "解释") return Expect(outcome, -50, 0, out message);
                    if (choiceLabel == "争执") return Expect(outcome, -100, -20, out message);
                    break;
                case "A05":
                    // 鸣笛 / 忍 后果相同：状态 −10（需求 7.6）
                    return Expect(outcome, 0, -10, out message);
                case "R05":
                    return Expect(outcome, 0, 0, out message);
                case "T02":
                case "T03":
                case "T04":
                    // 需求未给数值（Tuning 为 null），M1 只记分支文本
                    return Expect(outcome, 0, 0, out message);
            }
            message = "没有为 " + eventId + "/" + choiceLabel + " 定义期望值";
            return false;
        }

        private static bool Expect(EventOutcome outcome, int wallet, int status, out string message)
        {
            message = "钱包 " + outcome.WalletDeltaYuan + "（期望 " + wallet + "），状态 "
                + outcome.StatusDelta + "（期望 " + status + "）";
            return outcome.WalletDeltaYuan == wallet && outcome.StatusDelta == status;
        }

        private static RideState BuildState(EventDefinition def, bool satisfy)
        {
            RideState s = new RideState();
            s.OnRide = true;
            s.Segment = "S3";
            s.DistanceM = 200f;
            s.ClockMinutes = 18 * 60;
            s.Weather = WeatherKind.Clear;
            s.SpeedKmh = 12f;

            switch (def.Id)
            {
                case "T01":
                    s.DistanceM = 200f;
                    break;
                case "T02":
                    s.DistanceM = 350f;
                    s.StoppedAtLine = satisfy;
                    s.QueueAhead = satisfy ? 8 : 0;
                    break;
                case "T03":
                    s.DistanceM = 200f;
                    break;
                case "T04":
                    s.DistanceM = satisfy ? 700f : 300f;
                    break;
                case "R01":
                    s.OnMotorLane = satisfy;
                    s.ViolationSeconds = satisfy ? 5f : 0f;
                    break;
                case "R02":
                    s.DistanceM = 100f;
                    break;
                case "R05":
                    s.DistanceM = 100f;
                    s.Reversing = satisfy;
                    break;
                case "R06":
                    s.Reversing = satisfy;
                    break;
                case "W01":
                    s.DistanceM = 100f;
                    s.DangerActive = !satisfy;
                    break;
                case "A05":
                    s.DistanceM = 200f;
                    s.Weather = satisfy ? WeatherKind.HeavyRain : WeatherKind.Clear;
                    break;
                case "F01":
                    s.DistanceM = 500f;
                    s.ClockMinutes = satisfy ? (17 * 60 + 45) : (16 * 60);
                    break;
                case "F02":
                    s.DistanceM = 500f;
                    s.ClockMinutes = satisfy ? (19 * 60 + 30) : (18 * 60);
                    break;
            }
            return s;
        }

        private static EventSignalKind[] SignalsFor(EventDefinition def)
        {
            switch (def.Id)
            {
                case "T01": return new[] { EventSignalKind.RiderPass };
                case "T02": return new[] { EventSignalKind.JunctionGreen };
                case "T03": return new[] { EventSignalKind.HeadOn };
                case "T04": return new[] { EventSignalKind.ParkedBlock };
                case "R02": return new[] { EventSignalKind.PoliceStop };
                case "R05": return new[] { EventSignalKind.WrongLane };
                case "R06": return new[] { EventSignalKind.ReverseFined };
                case "A05": return new[] { EventSignalKind.PuddleSplash };
                default: return new EventSignalKind[0];
            }
        }

        private static bool TriggerFresh(EventDirectorCore d, EventDefinition def)
        {
            PushSignals(d, SignalsFor(def));
            double budget = def.Trigger != null && def.Trigger.Kind == TriggerKind.Random ? 300.0 : 3.0;
            double t = 0;
            RideState state = BuildState(def, true);
            while (t < budget)
            {
                d.Update(0.1, state);
                t += 0.1;
                if (d.Active != null) return true;
                // 信号 2 s 过期：冷却为 0 时应立刻消费；仍在等待则补一次信号
                if (t > 1.9 && t < 2.0) PushSignals(d, SignalsFor(def));
            }
            return false;
        }

        private static void Simulate(EventDirectorCore d, RideState state, double seconds, double dt)
        {
            double t = 0;
            while (t < seconds)
            {
                d.Update(dt, state);
                t += dt;
            }
        }

        private static void PushSignals(EventDirectorCore d, EventSignalKind[] signals)
        {
            if (signals == null) return;
            for (int i = 0; i < signals.Length; i++) d.PushSignal(signals[i]);
        }

        private static int CountPhase(EventDirectorCore d, string phase)
        {
            int count = 0;
            for (int i = 0; i < d.Log.Count; i++)
            {
                if (d.Log[i].Phase == phase) count++;
            }
            return count;
        }

        private static void Check(CheckReport report, string eventId, string assertion, bool passed, string message)
        {
            EventCaseRecord record = new EventCaseRecord();
            record.EventId = eventId;
            record.Assertion = assertion;
            record.Passed = passed;
            record.Message = message;
            LastCases.Add(record);

            if (passed) report.Pass(eventId + "/" + assertion);
            else report.Fail(eventId + "/" + assertion, message ?? string.Empty);
        }
    }
}