using System;
using System.Collections.Generic;
using System.IO;
using SZDQ.Config;
using SZDQ.Rider;

namespace SZDQ.Tests.Shared
{
    /// <summary>一条手感测量结果。</summary>
    public sealed class HandfeelCaseRecord
    {
        public string Assertion;
        public bool Passed;
        public string Message;
    }

    /// <summary>
    /// M1 Phase 4 手感脚本化测量（需求 5.3、验收标准 2.5）：
    /// 用固定步长模型跑加速、干/湿刹车、转弯半径、倾角、峰值速度、电量与剐蹭硬直，
    /// 与 `Tuning/handfeel.json` 的锚点及容差逐项比对。纯 C#，与 EditMode 单测共用。
    /// </summary>
    public static class RiderHandfeelChecks
    {
        public static List<HandfeelCaseRecord> LastCases = new List<HandfeelCaseRecord>();
        public static List<string> LastConfigDiagnostics = new List<string>();
        public static string ConfigSource = string.Empty;
        public static HandfeelMeasure.Result LastResult;

        public static CheckReport RunAll(string gameDir)
        {
            CheckReport report = new CheckReport();
            LastCases = new List<HandfeelCaseRecord>();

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

            List<string> errors;
            HandfeelProfile profile = HandfeelProfile.Load(config, out errors);
            Check(report, "profile_loaded", errors.Count == 0, Join(errors));
            for (int i = 0; i < profile.Warnings.Count; i++) LastConfigDiagnostics.Add(profile.Warnings[i]);

            // 锚点与需求 5.3 逐项一致（独立期望值，反查配置与模型）
            Check(report, "anchor_maxSpeed", profile.MaxSpeedKmh == 25, "最高速度 " + profile.MaxSpeedKmh);
            Check(report, "anchor_accel", Math.Abs(profile.AccelTime0to20s - 4.5) < 1e-9, "加速 " + profile.AccelTime0to20s);
            Check(report, "anchor_brake", Math.Abs(profile.BrakeDistance20DryM - 3.2) < 1e-9, "刹车 " + profile.BrakeDistance20DryM);
            Check(report, "anchor_radius", Math.Abs(profile.MinTurnRadiusM - 1.8) < 1e-9, "半径 " + profile.MinTurnRadiusM);
            Check(report, "anchor_lean", Math.Abs(profile.MaxLeanDeg - 18) < 1e-9, "倾角 " + profile.MaxLeanDeg);
            Check(report, "anchor_stun", Math.Abs(profile.ScrapeStunSeconds - 0.6) < 1e-9, "硬直 " + profile.ScrapeStunSeconds);
            Check(report, "anchor_battery", Math.Abs(profile.BatteryPer100mPercent - 1) < 1e-9, "电量 " + profile.BatteryPer100mPercent);

            HandfeelMeasure.Result r = HandfeelMeasure.Run(profile);
            LastResult = r;

            Within(report, "accel_0to20", r.AccelTime0to20s, profile.AccelTime0to20s,
                profile.AccelTolerancePercent, "s");
            Within(report, "brake_dry_20", r.BrakeDistance20DryM, profile.BrakeDistance20DryM,
                profile.BrakeTolerancePercent, "m");
            Within(report, "turn_radius_low", r.TurnRadiusLowSpeedM, profile.MinTurnRadiusM,
                profile.TurnTolerancePercent, "m");
            Check(report, "turn_radius_grows", r.TurnRadiusAt20KmhM > r.TurnRadiusLowSpeedM,
                "20 km/h 半径 " + Math.Round(r.TurnRadiusAt20KmhM, 2) + " 未大于低速 " + Math.Round(r.TurnRadiusLowSpeedM, 2));
            Check(report, "lean_max", Math.Abs(r.MaxLeanDeg - profile.MaxLeanDeg) <= profile.LeanToleranceAbsolute,
                "倾角 " + Math.Round(r.MaxLeanDeg, 2) + "°，期望 " + profile.MaxLeanDeg + "±" + profile.LeanToleranceAbsolute);
            Check(report, "top_speed_cap", r.TopSpeedKmhAfter120s <= profile.MaxSpeedKmh + 1e-6,
                "120 s 峰值 " + Math.Round(r.TopSpeedKmhAfter120s, 3) + " km/h > " + profile.MaxSpeedKmh);
            Check(report, "battery_per_100m", Math.Abs(r.BatteryPer100mAt20Kmh - profile.BatteryPer100mPercent) <= 0.1,
                "100 m 消耗 " + Math.Round(r.BatteryPer100mAt20Kmh, 3) + "%，期望 " + profile.BatteryPer100mPercent);
            Check(report, "scrape_stun", Math.Abs(r.ScrapeStunSeconds - profile.ScrapeStunSeconds) < 1e-9,
                "硬直 " + r.ScrapeStunSeconds + " s");

            // 雨天倍率：实测距离比 = 目标倍率（±0.1）
            double lightRatio = r.BrakeDistance20LightRainM / Math.Max(1e-6, r.BrakeDistance20DryM);
            double heavyRatio = r.BrakeDistance20HeavyRainM / Math.Max(1e-6, r.BrakeDistance20DryM);
            Check(report, "rain_light_multiplier",
                Math.Abs(lightRatio - profile.RainMultiplierLight) <= profile.RainToleranceAbsolute,
                "小雨倍率 " + Math.Round(lightRatio, 3) + "，期望 " + profile.RainMultiplierLight);
            Check(report, "rain_heavy_multiplier",
                Math.Abs(heavyRatio - profile.RainMultiplierHeavy) <= profile.RainToleranceAbsolute,
                "暴雨倍率 " + Math.Round(heavyRatio, 3) + "，期望 " + profile.RainMultiplierHeavy);
            Check(report, "rain_order", heavyRatio > lightRatio, "暴雨刹车距离未大于小雨");

            // 可复现：同参数跑两次结果一致
            HandfeelMeasure.Result again = HandfeelMeasure.Run(profile);
            bool same = Math.Abs(again.AccelTime0to20s - r.AccelTime0to20s) < 1e-9
                && Math.Abs(again.BrakeDistance20DryM - r.BrakeDistance20DryM) < 1e-9
                && Math.Abs(again.TopSpeedKmhAfter120s - r.TopSpeedKmhAfter120s) < 1e-9;
            Check(report, "deterministic", same, "两次测量结果不一致");

            return report;
        }

        private static void Within(CheckReport report, string name, double measured, double expected,
            double tolerancePercent, string unit)
        {
            double allowed = Math.Abs(expected) * tolerancePercent / 100.0;
            bool ok = Math.Abs(measured - expected) <= allowed;
            Check(report, name, ok, "实测 " + Math.Round(measured, 3) + unit + "，期望 "
                + expected + "±" + Math.Round(allowed, 3) + unit + "（" + tolerancePercent + "%）");
        }

        private static string ResolveConfigRoot(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir)) return null;
            string real = Path.Combine(gameDir, "Assets", "Config");
            if (File.Exists(Path.Combine(real, "Tuning", "handfeel.json"))) return real;
            string shared = Path.Combine(gameDir, "Tools", "events-selftest", "fixtures", "Config");
            if (File.Exists(Path.Combine(shared, "Tuning", "handfeel.json"))) return shared;
            return null;
        }

        private static string Join(List<string> items)
        {
            if (items == null || items.Count == 0) return string.Empty;
            string[] array = new string[items.Count];
            for (int i = 0; i < items.Count; i++) array[i] = items[i];
            return string.Join("；", array);
        }

        private static void Check(CheckReport report, string assertion, bool passed, string message)
        {
            HandfeelCaseRecord record = new HandfeelCaseRecord();
            record.Assertion = assertion;
            record.Passed = passed;
            record.Message = message;
            LastCases.Add(record);

            if (passed) report.Pass(assertion);
            else report.Fail(assertion, message ?? string.Empty);
        }
    }
}