using System;
using System.Collections.Generic;
using System.IO;
using SZDQ.Config;
using SZDQ.Input.Core;

namespace SZDQ.Tests.Shared
{
    public sealed class InputCaseRecord
    {
        public string Assertion;
        public bool Passed;
        public string Message;
    }

    /// <summary>
    /// M1 输入抽象与触屏辅助离线自检（需求 5.1 / 5.5）：
    /// 9 动作 × 3 映射、200 ms 设备切换、灵敏度三档、自动回正、自动巡航、刹车优先、死区。
    /// </summary>
    public static class InputChecks
    {
        public static List<InputCaseRecord> LastCases = new List<InputCaseRecord>();
        public static List<string> LastConfigDiagnostics = new List<string>();
        public static string ConfigSource = string.Empty;
        public static List<string> LastConflicts = new List<string>();

        private sealed class FakeDevice : IInputDevice
        {
            public InputDeviceKind Kind { get; set; }
            public InputSample Next;
            public InputSample Sample(double deltaSeconds) { return Next; }
        }

        public static CheckReport RunAll(string gameDir)
        {
            CheckReport report = new CheckReport();
            LastCases = new List<InputCaseRecord>();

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

            InputSpec spec = InputSpec.Load(config);
            LastConflicts = new List<string>(spec.Conflicts);
            Check(report, "spec_errors", spec.Errors.Count == 0, Join(spec.Errors));
            Check(report, "spec_conflicts", spec.Conflicts.Count == 0, Join(spec.Conflicts));
            Check(report, "actions_9", spec.Actions.Count == 9, "动作数 " + spec.Actions.Count);
            for (int i = 0; i < InputSpec.RequiredActions.Length; i++)
            {
                Check(report, "action_" + i, spec.Action(InputSpec.RequiredActions[i]) != null,
                    "缺动作 " + InputSpec.RequiredActions[i]);
            }
            Check(report, "photo_no_gamepad", spec.Action("拍照") != null
                && !string.IsNullOrEmpty(spec.Action("拍照").Gamepad), "拍照手柄映射缺失（需求为「—」）");
            Check(report, "switch_200ms", Math.Abs(spec.ReflectInUiMs - 200) < 1e-9,
                "设备切换 " + spec.ReflectInUiMs + " ms");
            Check(report, "touch_targets", spec.TouchMinDp == 48 && spec.TouchRecommendedDp == 56,
                "触控目标 " + spec.TouchMinDp + "/" + spec.TouchRecommendedDp + " dp");
            Check(report, "assists_5", spec.AssistOptions.Count >= 5, "辅助项 " + spec.AssistOptions.Count);
            Check(report, "gamepad_support", spec.SupportedGamepads.Count >= 3 && spec.GamepadVibration,
                "手柄支持 " + spec.SupportedGamepads.Count + " 类，震动 " + spec.GamepadVibration);

            CheckDeviceSwitch(report, spec);
            CheckSensitivity(report);
            CheckAutoCenter(report);
            CheckDeadzone(report);
            CheckAutoCruise(report);
            CheckActions(report);
            return report;
        }

        private static FakeDevice Device(InputDeviceKind kind, float steer, float throttle, float brake, bool activity)
        {
            FakeDevice device = new FakeDevice();
            device.Kind = kind;
            InputSample sample = InputSample.Idle();
            sample.Steer = steer;
            sample.Throttle = throttle;
            sample.Brake = brake;
            sample.HasActivity = activity;
            device.Next = sample;
            return device;
        }

        private static void CheckDeviceSwitch(CheckReport report, InputSpec spec)
        {
            FakeDevice touch = Device(InputDeviceKind.Touch, 0.6f, 0.5f, 0, true);
            FakeDevice keyboard = Device(InputDeviceKind.KeyboardMouse, -0.4f, 1, 0, false);
            InputPipeline pipeline = new InputPipeline(new IInputDevice[] { touch, keyboard },
                new InputAssistSettings { AutoCenter = false }, spec.ReflectInUiMs);

            pipeline.Tick(0.016, 10);
            Check(report, "device_touch", pipeline.ActiveDevice == InputDeviceKind.Touch,
                "初始设备 " + pipeline.ActiveDevice);
            Check(report, "steer_touch", Math.Abs(pipeline.Frame.Steer - 0.6f) < 1e-4,
                "转向 " + pipeline.Frame.Steer);

            // 触屏仍按住但不产生新事件；键鼠刚有新输入 → 以最近一次输入为准
            touch.Next = Device(InputDeviceKind.Touch, 0.6f, 0.5f, 0, false).Next;
            keyboard.Next = Device(InputDeviceKind.KeyboardMouse, -0.4f, 1, 0, true).Next;
            pipeline.Tick(0.016, 10);
            Check(report, "device_switch", pipeline.ActiveDevice == InputDeviceKind.KeyboardMouse,
                "切换后设备 " + pipeline.ActiveDevice);
            Check(report, "switch_ui_pending", pipeline.UiSwitchRemainingMs > 190,
                "切换后 UI 剩余 " + Math.Round(pipeline.UiSwitchRemainingMs, 1) + " ms");
            Check(report, "steer_keyboard", Math.Abs(pipeline.Frame.Steer + 0.4f) < 1e-4,
                "键鼠转向 " + pipeline.Frame.Steer);

            pipeline.Tick(0.2, 10);
            Check(report, "switch_ui_done", pipeline.UiSwitchRemainingMs <= 1e-9,
                "200 ms 后仍有 " + Math.Round(pipeline.UiSwitchRemainingMs, 1) + " ms");
        }

        private static void CheckSensitivity(CheckReport report)
        {
            CheckSteer(report, SteerSensitivity.Low, 0.5f, 0.35f, "low");
            CheckSteer(report, SteerSensitivity.Medium, 0.5f, 0.5f, "medium");
            CheckSteer(report, SteerSensitivity.High, 0.5f, 0.65f, "high");
        }

        private static void CheckSteer(CheckReport report, SteerSensitivity level, float input, float expected, string name)
        {
            FakeDevice device = Device(InputDeviceKind.Touch, input, 0, 0, true);
            InputPipeline pipeline = new InputPipeline(new IInputDevice[] { device },
                new InputAssistSettings { AutoCenter = false, Sensitivity = level });
            pipeline.Tick(0.016, 10);
            Check(report, "sensitivity_" + name, Math.Abs(pipeline.Frame.Steer - expected) < 1e-4,
                "转向 " + Math.Round(pipeline.Frame.Steer, 3) + "，期望 " + expected);
        }

        private static void CheckAutoCenter(CheckReport report)
        {
            FakeDevice device = Device(InputDeviceKind.Touch, 0.8f, 0, 0, true);
            InputPipeline pipeline = new InputPipeline(new IInputDevice[] { device },
                new InputAssistSettings { AutoCenter = true, AutoCenterRatePerSec = 2.5 });
            pipeline.Tick(0.016, 10);
            Check(report, "center_initial", Math.Abs(pipeline.Frame.Steer - 0.8f) < 1e-4, "初始转向 " + pipeline.Frame.Steer);

            device.Next = Device(InputDeviceKind.Touch, 0, 0, 0, true).Next;
            double elapsed = 0;
            while (elapsed < 0.4 && pipeline.Frame.Steer != 0)
            {
                pipeline.Tick(0.016, 10);
                elapsed += 0.016;
            }
            Check(report, "center_returns_zero", pipeline.Frame.Steer == 0,
                "0.4 s 后转向仍未归零：" + Math.Round(pipeline.Frame.Steer, 3));
            Check(report, "center_ui_flag", pipeline.Frame.SteerAssisted, "未标记自动回正");
        }

        private static void CheckDeadzone(CheckReport report)
        {
            FakeDevice tilt = Device(InputDeviceKind.Touch, 0.05f, 0, 0, true);

            InputPipeline disabled = new InputPipeline(new IInputDevice[] { tilt },
                new InputAssistSettings { AutoCenter = false, TiltSteeringEnabled = false });
            disabled.Tick(0.016, 10);
            Check(report, "tilt_default_off", !disabled.Settings.TiltSteeringEnabled, "重力感应默认未关闭");
            Check(report, "deadzone_off_passthrough", Math.Abs(disabled.Frame.Steer - 0.05f) < 1e-4,
                "未启用重力感应时被死区吞掉：" + disabled.Frame.Steer);

            FakeDevice tilt2 = Device(InputDeviceKind.Touch, 0.05f, 0, 0, true);
            InputPipeline enabled = new InputPipeline(new IInputDevice[] { tilt2 },
                new InputAssistSettings { AutoCenter = false, TiltSteeringEnabled = true, TiltDeadzone = 0.1f });
            enabled.Tick(0.016, 10);
            Check(report, "deadzone_applied", enabled.Frame.Steer == 0, "死区未生效：" + enabled.Frame.Steer);
        }

        private static void CheckAutoCruise(CheckReport report)
        {
            FakeDevice device = Device(InputDeviceKind.Touch, 0, 0, 0, true);
            InputPipeline pipeline = new InputPipeline(new IInputDevice[] { device },
                new InputAssistSettings { AutoCruise = true, CruiseTargetSpeedKmh = 18, AutoCenter = false });

            pipeline.Tick(0.016, 15);
            Check(report, "cruise_throttle_up", pipeline.Frame.Throttle > 0.5f && pipeline.Frame.Throttle <= 1f,
                "15 km/h 时巡航油门 " + Math.Round(pipeline.Frame.Throttle, 2));
            Check(report, "cruise_active", pipeline.Frame.CruiseActive, "巡航未激活");

            pipeline.Tick(0.016, 18);
            Check(report, "cruise_at_target", pipeline.Frame.Throttle <= 0.01f,
                "到达目标速度仍加油 " + pipeline.Frame.Throttle);

            pipeline.Tick(0.016, 22);
            Check(report, "cruise_over_target", pipeline.Frame.Throttle <= 0.01f,
                "超速仍加油 " + pipeline.Frame.Throttle);

            device.Next = Device(InputDeviceKind.Touch, 0, 0, 0.6f, true).Next;
            pipeline.Tick(0.016, 15);
            Check(report, "cruise_brake_override", pipeline.Frame.Throttle <= 0.01f && !pipeline.Frame.CruiseActive,
                "刹车未压制巡航：油门 " + pipeline.Frame.Throttle + " 巡航 " + pipeline.Frame.CruiseActive);

            FakeDevice manual = Device(InputDeviceKind.Touch, 0, 0.9f, 0, true);
            InputPipeline cruise = new InputPipeline(new IInputDevice[] { manual },
                new InputAssistSettings { AutoCruise = true, CruiseTargetSpeedKmh = 25, AutoCenter = false });
            cruise.Tick(0.016, 5);
            Check(report, "cruise_manual_throttle", Math.Abs(cruise.Frame.Throttle - 0.9f) < 1e-4,
                "手动油门被覆盖：" + cruise.Frame.Throttle);
        }

        private static void CheckActions(CheckReport report)
        {
            FakeDevice device = Device(InputDeviceKind.Gamepad, 0, 0, 0, true);
            InputSample sample = device.Next;
            sample.Pressed = GameActionMask.Horn | GameActionMask.Photo;
            sample.Held = GameActionMask.Interact;
            device.Next = sample;

            InputPipeline pipeline = new InputPipeline(new IInputDevice[] { device }, new InputAssistSettings());
            pipeline.Tick(0.016, 10);
            Check(report, "action_pressed", (pipeline.Frame.Pressed & GameActionMask.Horn) != 0
                && (pipeline.Frame.Pressed & GameActionMask.Photo) != 0, "按下动作未透传");
            Check(report, "action_held", (pipeline.Frame.Held & GameActionMask.Interact) != 0, "按住动作未透传");
            Check(report, "device_gamepad", pipeline.ActiveDevice == InputDeviceKind.Gamepad,
                "手柄设备 " + pipeline.ActiveDevice);
        }

        private static string ResolveConfigRoot(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir)) return null;
            string real = Path.Combine(gameDir, "Assets", "Config");
            if (File.Exists(Path.Combine(real, "UI", "input_hints.json"))) return real;
            string shared = Path.Combine(gameDir, "Tools", "events-selftest", "fixtures", "Config");
            if (File.Exists(Path.Combine(shared, "UI", "input_hints.json"))) return shared;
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
            InputCaseRecord record = new InputCaseRecord();
            record.Assertion = assertion;
            record.Passed = passed;
            record.Message = message;
            LastCases.Add(record);

            if (passed) report.Pass(assertion);
            else report.Fail(assertion, message ?? string.Empty);
        }
    }
}