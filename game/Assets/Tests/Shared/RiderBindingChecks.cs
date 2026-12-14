using System;
using System.Collections.Generic;
using System.IO;
using SZDQ.Config;
using SZDQ.Input.Core;
using SZDQ.Rider;

namespace SZDQ.Tests.Shared
{
    public sealed class BindingCaseRecord
    {
        public string Assertion;
        public bool Passed;
        public string Message;
    }

    /// <summary>
    /// 输入帧 → 手感模型接线自检（需求 5.1 / 5.3）：
    /// 油门加速、刹车距离、雨天倍率、过弯自动减速、倾角缩放、剐蹭硬直、满油峰值。
    /// </summary>
    public static class RiderBindingChecks
    {
        public static List<BindingCaseRecord> LastCases = new List<BindingCaseRecord>();
        public static List<string> LastConfigDiagnostics = new List<string>();
        public static string ConfigSource = string.Empty;

        private const double Dt = 1.0 / 120;

        public static CheckReport RunAll(string gameDir)
        {
            CheckReport report = new CheckReport();
            LastCases = new List<BindingCaseRecord>();

            string configRoot = ResolveConfigRoot(gameDir);
            ConfigSource = configRoot ?? string.Empty;
            if (configRoot == null)
            {
                Check(report, "config_found", false, "找不到 Config");
                return report;
            }
            Check(report, "config_found", true, configRoot);

            ConfigCatalog config = ConfigLoader.Load(configRoot);
            LastConfigDiagnostics = new List<string>(config.Errors);
            List<string> errors;
            HandfeelProfile profile = HandfeelProfile.Load(config, out errors);
            for (int i = 0; i < profile.Warnings.Count; i++) LastConfigDiagnostics.Add(profile.Warnings[i]);
            Check(report, "profile_loaded", errors.Count == 0, Join(errors));

            // 1) 油门：4.5 s 到 20 km/h，且不超过 25
            RiderInputBinding full = NewBinding(profile);
            InputFrame throttle = Frame(0, 1, 0);
            double t = 0;
            double peak = 0;
            while (t < 6)
            {
                full.Tick(Dt, throttle, RiderWeather.Clear);
                t += Dt;
                peak = Math.Max(peak, full.Dynamics.SpeedMps * 3.6);
                if (full.Dynamics.SpeedMps * 3.6 >= 20 && t > 4.4) break;
            }
            Check(report, "throttle_to_20", Math.Abs(full.Dynamics.SpeedMps * 3.6 - 20) <= 1.0,
                "4.5 s 附近速度 " + Math.Round(full.Dynamics.SpeedMps * 3.6, 2));
            Check(report, "throttle_peak_cap", peak <= 25 + 1e-6, "峰值 " + Math.Round(peak, 2));

            // 2) 刹车距离：20 km/h 干地 ≈3.2 m
            RiderInputBinding brakeRun = NewBinding(profile);
            brakeRun.Dynamics.SpeedMps = 20 / 3.6;
            InputFrame brake = Frame(0, 0, 1);
            double start = brakeRun.Dynamics.DistanceM;
            while (brakeRun.Dynamics.SpeedMps > 0)
            {
                brakeRun.Tick(Dt, brake, RiderWeather.Clear);
            }
            double dryDistance = brakeRun.Dynamics.DistanceM - start;
            Check(report, "brake_dry", Math.Abs(dryDistance - 3.2) <= 3.2 * 0.15,
                "干地刹车 " + Math.Round(dryDistance, 3) + " m");

            // 3) 雨天倍率
            RiderInputBinding wetRun = NewBinding(profile);
            wetRun.Dynamics.SpeedMps = 20 / 3.6;
            double startWet = wetRun.Dynamics.DistanceM;
            while (wetRun.Dynamics.SpeedMps > 0)
            {
                wetRun.Tick(Dt, brake, RiderWeather.HeavyRain);
            }
            double wetDistance = wetRun.Dynamics.DistanceM - startWet;
            Check(report, "brake_heavy_ratio",
                Math.Abs(wetDistance / Math.Max(1e-6, dryDistance) - profile.RainMultiplierHeavy) <= 0.1,
                "暴雨倍率 " + Math.Round(wetDistance / Math.Max(1e-6, dryDistance), 3));

            // 4) 过弯自动减速：20 km/h 满舵，速度降到过弯上限附近
            RiderInputBinding turn = NewBinding(profile);
            turn.Dynamics.SpeedMps = 20 / 3.6;
            InputFrame fullSteer = Frame(1, 0, 0);
            for (int i = 0; i < 60; i++) turn.Tick(Dt, fullSteer, RiderWeather.Clear); // 0.5 s
            Check(report, "corner_auto_brake", turn.AutoBrakeActive, "未触发过弯自动减速");
            Check(report, "corner_limit_computed", turn.CorneringLimitKmh < 20 && turn.CorneringLimitKmh > 0,
                "过弯上限 " + Math.Round(turn.CorneringLimitKmh, 2));
            for (int i = 0; i < 360; i++) turn.Tick(Dt, fullSteer, RiderWeather.Clear); // 再 3 s
            Check(report, "corner_speed_reduced", turn.Dynamics.SpeedMps * 3.6 <= turn.CorneringLimitKmh + 1.0,
                "速度 " + Math.Round(turn.Dynamics.SpeedMps * 3.6, 2) + " > 上限 " + Math.Round(turn.CorneringLimitKmh, 2));

            // 5) 低速满舵不触发自动刹车（半径 1.8 m，上限约 8.6 km/h）
            RiderInputBinding slowTurn = NewBinding(profile);
            slowTurn.Dynamics.SpeedMps = 5 / 3.6;
            slowTurn.Tick(Dt, fullSteer, RiderWeather.Clear);
            Check(report, "corner_low_speed_no_brake", !slowTurn.AutoBrakeActive,
                "5 km/h 满舵被自动刹车 " + slowTurn.AutoBrakeAmount);

            // 6) 倾角按转向缩放：20 km/h 满舵单帧≈18°，半舵明显更小
            //    注：上面 turn 已被自动减速到过弯上限，倾角会跟着掉，取样必须在 20 km/h 单帧。
            RiderInputBinding leanFull = NewBinding(profile);
            leanFull.Dynamics.SpeedMps = 20 / 3.6;
            leanFull.Tick(Dt, fullSteer, RiderWeather.Clear);
            Check(report, "lean_full",
                Math.Abs(leanFull.DisplayLeanDeg - profile.MaxLeanDeg) <= profile.LeanToleranceAbsolute + 0.5,
                "满舵倾角 " + Math.Round(leanFull.DisplayLeanDeg, 2));
            RiderInputBinding half = NewBinding(profile);
            half.Dynamics.SpeedMps = 20 / 3.6;
            half.Tick(Dt, Frame(0.5f, 0, 0), RiderWeather.Clear);
            Check(report, "lean_half_smaller", half.DisplayLeanDeg < leanFull.DisplayLeanDeg - 0.5,
                "半舵 " + Math.Round(half.DisplayLeanDeg, 2) + " 未小于满舵 " + Math.Round(leanFull.DisplayLeanDeg, 2));
            Check(report, "lean_half_positive", half.DisplayLeanDeg > 0, "半舵倾角为 0");

            // 7) 剐蹭硬直：0.6 s 内油门无效
            RiderInputBinding scrape = NewBinding(profile);
            scrape.Dynamics.ApplyScrape();
            double before = scrape.Dynamics.SpeedMps;
            for (int i = 0; i < 6; i++) scrape.Tick(Dt, throttle, RiderWeather.Clear); // 0.05 s
            Check(report, "stun_blocks_throttle", scrape.Dynamics.SpeedMps <= before + 1e-6,
                "硬直期间速度增加：" + before + " → " + scrape.Dynamics.SpeedMps);
            for (int i = 0; i < 900; i++) scrape.Tick(Dt, throttle, RiderWeather.Clear); // 再 7.5 s
            Check(report, "stun_released", scrape.Dynamics.SpeedMps > 0.5, "硬直结束后未恢复加速");

            // 8) 可复现
            RiderInputBinding a = NewBinding(profile);
            a.Dynamics.SpeedMps = 20 / 3.6;
            for (int i = 0; i < 120; i++) a.Tick(Dt, fullSteer, RiderWeather.Clear);
            RiderInputBinding b = NewBinding(profile);
            b.Dynamics.SpeedMps = 20 / 3.6;
            for (int i = 0; i < 120; i++) b.Tick(Dt, fullSteer, RiderWeather.Clear);
            Check(report, "deterministic",
                Math.Abs(a.Dynamics.SpeedMps - b.Dynamics.SpeedMps) < 1e-9
                && Math.Abs(a.DisplayLeanDeg - b.DisplayLeanDeg) < 1e-9, "两次结果不一致");

            return report;
        }

        private static RiderInputBinding NewBinding(HandfeelProfile profile)
        {
            return new RiderInputBinding(new RiderDynamics(profile));
        }

        private static InputFrame Frame(float steer, float throttle, float brake)
        {
            InputFrame frame = new InputFrame();
            frame.Steer = steer;
            frame.Throttle = throttle;
            frame.Brake = brake;
            frame.Device = InputDeviceKind.Touch;
            return frame;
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
            BindingCaseRecord record = new BindingCaseRecord();
            record.Assertion = assertion;
            record.Passed = passed;
            record.Message = message;
            LastCases.Add(record);

            if (passed) report.Pass(assertion);
            else report.Fail(assertion, message ?? string.Empty);
        }
    }
}