using System;
using System.Collections.Generic;
using SZDQ.Config;
using SZDQ.Events;

namespace SZDQ.Tests.Shared
{
    /// <summary>
    /// 事件呈现自检（M1 Phase 6 后半）：事件 → HUD 横幅 / 字幕 / 音效 / 触感 / 可用应对。
    /// 数据来自 `UI/event_prompts.json`、`UI/subtitles.json`、`UI/hud.ride.json` 与事件本体（需求 5.6、10.1）。
    /// 结果与事件断言共用 <see cref="EventFrameworkChecks.LastCases"/>，一并写进 m1-events.json。
    /// </summary>
    public static class EventPresentationChecks
    {
        public static void Run(CheckReport report, ConfigCatalog config, EventCatalog catalog,
            List<EventCaseRecord> cases)
        {
            List<string> errors;
            EventCueResolver resolver = EventCueResolver.Build(config, out errors);
            Check(report, cases, "presentation", "resolver_errors", errors.Count == 0, Join(errors));
            Check(report, cases, "presentation", "queue_max_2", resolver.MaxOnScreen == 2, "同屏上限 " + resolver.MaxOnScreen);
            Check(report, cases, "presentation", "subtitle_anchor", resolver.SubtitleAnchor == "bottom-center",
                "字幕位置 " + resolver.SubtitleAnchor);
            Check(report, cases, "presentation", "subtitle_max_lines", resolver.SubtitleMaxLines == 2,
                "字幕行数 " + resolver.SubtitleMaxLines);
            Check(report, cases, "presentation", "voice_can_disable", resolver.VoiceCanDisable,
                "语音不可单独关闭（违反硬门槛）");
            Check(report, cases, "presentation", "toast_2_8", Math.Abs(resolver.ToastSeconds - 2.8) < 1e-6,
                "微应对 Toast " + resolver.ToastSeconds + " s");

            Dictionary<string, BannerLevel> expected = new Dictionary<string, BannerLevel>(StringComparer.Ordinal);
            expected["T01"] = BannerLevel.Info;
            expected["T02"] = BannerLevel.Warn;
            expected["T03"] = BannerLevel.Danger;
            expected["T04"] = BannerLevel.Warn;
            expected["R01"] = BannerLevel.Danger;
            expected["R02"] = BannerLevel.Danger;
            expected["R05"] = BannerLevel.Warn;
            expected["R06"] = BannerLevel.Danger;
            expected["W01"] = BannerLevel.Info;
            expected["A05"] = BannerLevel.Info;
            expected["F01"] = BannerLevel.Story;
            expected["F02"] = BannerLevel.Story;

            for (int i = 0; i < EventFrameworkChecks.ExpectedEvents.Length; i++)
            {
                EventDefinition def = catalog.Get(EventFrameworkChecks.ExpectedEvents[i]);
                if (def == null) continue;
                EventCue cue = resolver.Resolve(def, HudTier.Large);
                Check(report, cases, "presentation", def.Id + "_cue", cue != null, "呈现为空");
                if (cue == null) continue;

                Check(report, cases, "presentation", def.Id + "_level", cue.Level == expected[def.Id],
                    "级别 " + cue.Level + "，期望 " + expected[def.Id]);
                Check(report, cases, "presentation", def.Id + "_subtitle", !string.IsNullOrEmpty(cue.Subtitle),
                    "缺字幕（需求 10.1 硬门槛）");
                Check(report, cases, "presentation", def.Id + "_audio", !string.IsNullOrEmpty(cue.AudioId)
                    && !string.IsNullOrEmpty(cue.AudioPath) && cue.AudioPath.IndexOf("04_事件", StringComparison.Ordinal) >= 0,
                    "音频 id/path 不完整：" + cue.AudioId + " / " + cue.AudioPath);
                Check(report, cases, "presentation", def.Id + "_choices", cue.Choices.Count == def.Choices.Count,
                    "选项 " + cue.Choices.Count + "，期望 " + def.Choices.Count);
                Check(report, cases, "presentation", def.Id + "_micros",
                    cue.MicroActions.Count == def.MicroResponses.Count,
                    "微应对 " + cue.MicroActions.Count + "，期望 " + def.MicroResponses.Count);

                bool shouldPersist = cue.Level == BannerLevel.Danger;
                Check(report, cases, "presentation", def.Id + "_persistent", cue.Persistent == shouldPersist,
                    "常驻 " + cue.Persistent + "，期望 " + shouldPersist);
                Check(report, cases, "presentation", def.Id + "_duration", cue.DurationSeconds > 0,
                    "时长 " + cue.DurationSeconds);
                Check(report, cases, "presentation", def.Id + "_role",
                    cue.AccessibilityRole == (shouldPersist ? "assertive" : "status"),
                    "无障碍角色 " + cue.AccessibilityRole);
            }

            EventCue small = resolver.Resolve(catalog.Get("T01"), HudTier.Small);
            EventCue medium = resolver.Resolve(catalog.Get("T01"), HudTier.Medium);
            EventCue large = resolver.Resolve(catalog.Get("T01"), HudTier.Large);
            Check(report, cases, "presentation", "font_small_14", small.SubtitleFontDp == 14, "小屏字号 " + small.SubtitleFontDp);
            Check(report, cases, "presentation", "font_medium_16", medium.SubtitleFontDp == 16, "中屏字号 " + medium.SubtitleFontDp);
            Check(report, cases, "presentation", "font_large_18", large.SubtitleFontDp == 18, "大屏字号 " + large.SubtitleFontDp);

            List<string> smallHud = resolver.HudElementsFor(HudTier.Small);
            List<string> mediumHud = resolver.HudElementsFor(HudTier.Medium);
            List<string> largeHud = resolver.HudElementsFor(HudTier.Large);
            Check(report, cases, "presentation", "hud_small_keeps_speed", smallHud.Contains("GaugeSpeed"),
                "小屏缺速度表：" + Join(smallHud));
            Check(report, cases, "presentation", "hud_small_leq_large", smallHud.Count <= largeHud.Count,
                "小屏元素 " + smallHud.Count + " > 大屏 " + largeHud.Count);
            Check(report, cases, "presentation", "hud_medium_leq_large", mediumHud.Count <= largeHud.Count,
                "中屏元素 " + mediumHud.Count + " > 大屏 " + largeHud.Count);
            Check(report, cases, "presentation", "hud_large_covers_all", largeHud.Count > smallHud.Count,
                "大屏没有更多元素：小 " + smallHud.Count + " / 大 " + largeHud.Count);

            EventCueQueue queue = new EventCueQueue(resolver.MaxOnScreen);
            EventCue info1 = resolver.Resolve(catalog.Get("T01"), HudTier.Large);
            EventCue info2 = resolver.Resolve(catalog.Get("W01"), HudTier.Large);
            EventCue info3 = resolver.Resolve(catalog.Get("A05"), HudTier.Large);
            EventCue danger = resolver.Resolve(catalog.Get("R01"), HudTier.Large);
            EventCue dropped;
            queue.Push(info1, out dropped);
            queue.Push(info2, out dropped);
            Check(report, cases, "presentation", "queue_two_on_screen", queue.Active.Count == 2,
                "同屏 " + queue.Active.Count);
            bool thirdAccepted = queue.Push(info3, out dropped);
            Check(report, cases, "presentation", "queue_overflow_drops_one",
                thirdAccepted && dropped != null && queue.Active.Count == 2,
                "溢出处理异常：accepted=" + thirdAccepted + " dropped=" + (dropped == null ? "null" : dropped.EventId));
            bool dangerAccepted = queue.Push(danger, out dropped);
            Check(report, cases, "presentation", "queue_danger_preempts",
                dangerAccepted && dropped != null && dropped.Level != BannerLevel.Danger
                && queue.Active.Count == 2 && Contains(queue.Active, "R01"),
                "danger 未挤掉普通事件");
            bool infoRejected = queue.Push(resolver.Resolve(catalog.Get("F01"), HudTier.Large), out dropped);
            Check(report, cases, "presentation", "queue_danger_holds", !infoRejected && Contains(queue.Active, "R01"),
                "danger 常驻时仍接收了普通事件");
        }

        private static bool Contains(IReadOnlyList<EventCue> cues, string eventId)
        {
            for (int i = 0; i < cues.Count; i++) if (cues[i].EventId == eventId) return true;
            return false;
        }

        private static string Join(IReadOnlyList<string> items)
        {
            if (items == null || items.Count == 0) return string.Empty;
            string[] array = new string[items.Count];
            for (int i = 0; i < items.Count; i++) array[i] = items[i];
            return string.Join("；", array);
        }

        private static void Check(CheckReport report, List<EventCaseRecord> cases,
            string scope, string assertion, bool passed, string message)
        {
            EventCaseRecord record = new EventCaseRecord();
            record.EventId = scope;
            record.Assertion = assertion;
            record.Passed = passed;
            record.Message = message;
            cases.Add(record);

            if (passed) report.Pass(scope + "/" + assertion);
            else report.Fail(scope + "/" + assertion, message ?? string.Empty);
        }
    }
}