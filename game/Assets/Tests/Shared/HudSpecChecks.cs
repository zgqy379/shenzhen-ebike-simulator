using System;
using System.Collections.Generic;
using System.IO;
using SZDQ.Config;
using SZDQ.Events;
using SZDQ.UI;

namespace SZDQ.Tests.Shared
{
    public sealed class UiCaseRecord
    {
        public string Assertion;
        public bool Passed;
        public string Message;
    }

    /// <summary>
    /// M1 界面检查（需求 5.6 / 验收标准 2.1）：
    /// 结构校验、三档适配、跨文件一致性，以及「冲突必须被发现」的反向断言。
    /// </summary>
    public static class HudSpecChecks
    {
        public static List<UiCaseRecord> LastCases = new List<UiCaseRecord>();
        public static List<string> LastConfigDiagnostics = new List<string>();
        public static string ConfigSource = string.Empty;
        public static List<string> LastConflicts = new List<string>();
        public static List<string> LastPending = new List<string>();

        public static CheckReport RunAll(string gameDir)
        {
            CheckReport report = new CheckReport();
            LastCases = new List<UiCaseRecord>();

            string configRoot = ResolveConfigRoot(gameDir);
            ConfigSource = configRoot ?? string.Empty;
            if (configRoot == null)
            {
                Check(report, "config_found", false, "找不到 Config（真实配置或 fixtures）");
                return report;
            }
            Check(report, "config_found", true, configRoot);

            ConfigCatalog config = ConfigLoader.Load(configRoot);
            LastConfigDiagnostics = new List<string>(config.Errors);

            HudSpec spec = HudSpec.Load(config);
            LastConflicts = new List<string>(spec.Conflicts);
            LastPending = new List<string>(spec.Pending);
            Check(report, "spec_errors", spec.Errors.Count == 0, Join(spec.Errors));
            Check(report, "elements_11", spec.Elements.Count == 11, "元素数 " + spec.Elements.Count);

            for (int i = 0; i < spec.Elements.Count; i++)
            {
                HudElement element = spec.Elements[i];
                Check(report, "anchor_" + element.Id, !string.IsNullOrEmpty(element.Anchor), "缺锚点");
                Check(report, "source_" + element.Id, !string.IsNullOrEmpty(element.Source), "缺 source");
                Check(report, "tiers_" + element.Id, element.Tiers.Length > 0, "缺档位");
            }

            Check(report, "breakpoints_3", spec.Breakpoints.Count == 3, "断点数 " + spec.Breakpoints.Count);
            HudBreakpoint small = spec.Breakpoint("small");
            HudBreakpoint medium = spec.Breakpoint("medium");
            HudBreakpoint large = spec.Breakpoint("large");
            Check(report, "font_small_14", small != null && small.MinFontDp == 14, "小屏字号");
            Check(report, "font_medium_16", medium != null && medium.MinFontDp == 16, "中屏字号");
            Check(report, "font_large_18", large != null && large.MinFontDp == 18, "大屏字号");
            Check(report, "touch_all_ge48", small != null && medium != null && large != null
                && small.TouchTargetDp >= 48 && medium.TouchTargetDp >= 48 && large.TouchTargetDp >= 48,
                "触控目标低于 48 dp");

            int min, max;
            Check(report, "range_small", HudSpec.TryParseShortSide(small == null ? null : small.ShortSideDp, out min, out max)
                && min == 0 && max == 479, "小屏区间");
            Check(report, "range_medium", HudSpec.TryParseShortSide(medium == null ? null : medium.ShortSideDp, out min, out max)
                && min == 480 && max == 720, "中屏区间");
            Check(report, "range_large", HudSpec.TryParseShortSide(large == null ? null : large.ShortSideDp, out min, out max)
                && min == 721, "大屏区间");

            // 需求优先的可见性
            List<string> visibleSmall = spec.VisibleFor("small");
            Check(report, "visible_small_3", visibleSmall.Count == 3, "小屏可见 " + visibleSmall.Count + " 个");
            Check(report, "visible_small_set",
                visibleSmall.Contains("GaugeSpeed") && visibleSmall.Contains("BatteryArc")
                && visibleSmall.Contains("TimeChip"), "小屏集合 " + Join(visibleSmall));
            List<string> visibleMedium = spec.VisibleFor("medium");
            Check(report, "visible_medium_minimap", visibleMedium.Contains("Minimap"), "中屏缺小地图");
            Check(report, "visible_medium_banner", visibleMedium.Contains("EventBanner"), "中屏缺事件提示");
            List<string> visibleLarge = spec.VisibleFor("large");
            Check(report, "visible_large_all", visibleLarge.Count == spec.Elements.Count,
                "大屏可见 " + visibleLarge.Count + " / " + spec.Elements.Count);

            // 跨文件一致性（横幅 / Toast / 字体 / 材质）
            Check(report, "banner_maxOnScreen_2", spec.EventBannerMaxOnScreen == 2, "横幅同屏 " + spec.EventBannerMaxOnScreen);
            Check(report, "banner_duration_3_6", Math.Abs(spec.EventBannerNormalDurationSeconds - 3.6) < 1e-9,
                "横幅时长 " + spec.EventBannerNormalDurationSeconds);
            Check(report, "banner_danger_persistent", spec.EventBannerDangerPersistent, "danger 未标常驻");
            Check(report, "banner_levelbar_4", spec.EventBannerLevelBarWidthPx == 4, "级别色条 " + spec.EventBannerLevelBarWidthPx);
            Check(report, "toast_2_8", Math.Abs(spec.ToastDurationSeconds - 2.8) < 1e-9, "Toast " + spec.ToastDurationSeconds);
            Check(report, "toast_error_4_0", Math.Abs(spec.ToastErrorDurationSeconds - 4.0) < 1e-9,
                "错误 Toast " + spec.ToastErrorDurationSeconds);
            Check(report, "fonts_named", !string.IsNullOrEmpty(spec.DisplayFont) && !string.IsNullOrEmpty(spec.DigitFont),
                "字体未命名");

            List<string> errors;
            EventCueResolver resolver = EventCueResolver.Build(config, out errors);
            Check(report, "resolver_agrees", Math.Abs(resolver.MaxOnScreen - spec.EventBannerMaxOnScreen) < 1e-9
                && Math.Abs(resolver.ToastSeconds - spec.ToastDurationSeconds) < 1e-9,
                "横幅/Toast 与事件呈现解析不一致");
            EventCatalog events = EventCatalog.Build(config);
            EventDefinition t01 = events.Get("T01");
            if (t01 != null)
            {
                EventCue cue = resolver.Resolve(t01, HudTier.Small);
                Check(report, "event_small_hud_3", cue != null && cue.HudElementCount == 3,
                    "事件呈现小屏 HUD 元素 " + (cue == null ? -1 : cue.HudElementCount));
                EventCue big = resolver.Resolve(t01, HudTier.Large);
                Check(report, "event_large_hud_all", big != null && big.HudElementCount == spec.Elements.Count,
                    "事件呈现大屏 HUD 元素 " + (big == null ? -1 : big.HudElementCount));
                Check(report, "event_banner_duration_match", cue != null && Math.Abs(cue.DurationSeconds - 3.6) < 1e-9,
                    "事件横幅时长与 hud 配置不一致");
            }

            // 冲突必须被发现（不能静默）
            Check(report, "conflict_small_extra", Contains(spec.Conflicts, "小屏 HUD 配置含 EventBanner"),
                "未发现小屏多余元素冲突");
            Check(report, "conflict_bottom_center", Contains(spec.Conflicts, "锚点 bottom-center"),
                "未发现底部居中叠放冲突");
            Check(report, "conflict_top_right", Contains(spec.Conflicts, "锚点 top-right"),
                "未发现右上叠放冲突");
            Check(report, "conflicts_recorded", spec.Conflicts.Count >= 5, "冲突数 " + spec.Conflicts.Count);
            Check(report, "pending_photo_w7", Contains(spec.Pending, "PhotoEntry"), "PhotoEntry 待拍板未记录");

            return report;
        }

        private static bool Contains(IReadOnlyList<string> items, string fragment)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] != null && items[i].IndexOf(fragment, StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        private static string ResolveConfigRoot(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir)) return null;
            string real = Path.Combine(gameDir, "Assets", "Config");
            if (File.Exists(Path.Combine(real, "UI", "hud.ride.json"))) return real;
            string shared = Path.Combine(gameDir, "Tools", "events-selftest", "fixtures", "Config");
            if (File.Exists(Path.Combine(shared, "UI", "hud.ride.json"))) return shared;
            return null;
        }

        private static string Join(IReadOnlyList<string> items)
        {
            if (items == null || items.Count == 0) return string.Empty;
            string[] array = new string[items.Count];
            for (int i = 0; i < items.Count; i++) array[i] = items[i];
            return string.Join("；", array);
        }

        private static void Check(CheckReport report, string assertion, bool passed, string message)
        {
            UiCaseRecord record = new UiCaseRecord();
            record.Assertion = assertion;
            record.Passed = passed;
            record.Message = message;
            LastCases.Add(record);

            if (passed) report.Pass(assertion);
            else report.Fail(assertion, message ?? string.Empty);
        }
    }
}