using System;
using System.Collections.Generic;

namespace SZDQ.Input.Core
{
    /// <summary>需求 5.1 的 9 个动作（+暂停，供菜单用）。</summary>
    public enum GameAction
    {
        Steer = 0,
        Throttle = 1,
        Brake = 2,
        Horn = 3,
        LookBack = 4,
        CameraToggle = 5,
        Interact = 6,
        Phone = 7,
        Photo = 8,
        Pause = 9
    }

    public enum InputDeviceKind
    {
        None = 0,
        Touch = 1,
        KeyboardMouse = 2,
        Gamepad = 3
    }

    /// <summary>本帧按下的动作位（用位掩码，避免每帧分配）。</summary>
    [Flags]
    public enum GameActionMask : uint
    {
        None = 0,
        Horn = 1u << 3,
        LookBack = 1u << 4,
        CameraToggle = 1u << 5,
        Interact = 1u << 6,
        Phone = 1u << 7,
        Photo = 1u << 8,
        Pause = 1u << 9
    }

    /// <summary>设备采样：轴 + 按下/按住的动作。</summary>
    public struct InputSample
    {
        public float Steer;
        public float Throttle;
        public float Brake;
        public GameActionMask Pressed;
        public GameActionMask Held;
        /// <summary>
        /// 本帧是否有**新输入事件**（按下、轴变化、触摸移动）。
        /// 按住不放不产生事件，所以不会每帧抢走「最近一次设备」。
        /// </summary>
        public bool HasActivity;

        public static InputSample Idle()
        {
            return new InputSample();
        }
    }

    /// <summary>输入设备抽象：触屏、键鼠、手柄都实现这个接口；玩法层只认 <see cref="InputFrame"/>。</summary>
    public interface IInputDevice
    {
        InputDeviceKind Kind { get; }
        InputSample Sample(double deltaSeconds);
    }

    /// <summary>经辅助处理后的输入帧（玩法与镜头只读这个）。</summary>
    public struct InputFrame
    {
        public float Steer;
        public float Throttle;
        public float Brake;
        public InputDeviceKind Device;
        public GameActionMask Pressed;
        public GameActionMask Held;
        public bool CruiseActive;
        public bool SteerAssisted;
    }

    public enum SteerSensitivity
    {
        Low = 0,
        Medium = 1,
        High = 2
    }

    /// <summary>
    /// 辅助选项（需求 5.1 / 5.5）：自动巡航、自动回正、转向灵敏度三档、重力感应（默认关闭）。
    /// 数值是 M1 标定假设值（配置只给「三档」不给倍率），集中在 <see cref="Default"/>，引擎实测后回写。
    /// </summary>
    public sealed class InputAssistSettings
    {
        public bool AutoCruise;
        public double CruiseTargetSpeedKmh = 18;
        public bool AutoCenter = true;
        public double AutoCenterRatePerSec = 2.5;
        public SteerSensitivity Sensitivity = SteerSensitivity.Medium;
        public bool TiltSteeringEnabled; // 默认关闭（需求 5.1 / 5.5）
        public float TiltDeadzone = 0.1f;

        public double SensitivityMultiplier
        {
            get
            {
                if (Sensitivity == SteerSensitivity.Low) return 0.7;
                if (Sensitivity == SteerSensitivity.High) return 1.3;
                return 1.0;
            }
        }
    }

    /// <summary>
    /// 输入管线：多设备 → 最近活动设备 → 死区/灵敏度/自动回正/自动巡航 → 输出帧。
    ///
    /// 规则来源：
    ///   - 设备切换以最近一次输入为准（需求 5.5），UI 交叉淡入 200 ms；
    ///   - 转向灵敏度三档、自动回正、自动巡航、重力感应默认关闭（需求 5.1 / 5.5）；
    ///   - 刹车永远优先：刹车时油门清零、巡航不维持。
    ///
    /// 纯 C#、无 UnityEngine，可离线单测。
    /// </summary>
    public sealed class InputPipeline
    {
        private readonly List<IInputDevice> _devices = new List<IInputDevice>();
        private readonly InputAssistSettings _settings;
        private readonly double _uiSwitchMs;

        private float _lastSteer;

        public InputFrame Frame { get; private set; }
        public InputDeviceKind ActiveDevice { get; private set; }
        public double SecondsSinceDeviceSwitch { get; private set; }

        /// <param name="uiSwitchMs">设备切换反映到 UI 的时间（需求 5.5 = 200 ms，来自 UI/input_hints.json）。</param>
        public InputPipeline(IEnumerable<IInputDevice> devices, InputAssistSettings settings, double uiSwitchMs = 200)
        {
            if (devices != null)
            {
                foreach (IInputDevice device in devices)
                {
                    if (device != null) _devices.Add(device);
                }
            }
            _settings = settings ?? new InputAssistSettings();
            _uiSwitchMs = uiSwitchMs > 0 ? uiSwitchMs : 200;
        }

        public InputAssistSettings Settings { get { return _settings; } }

        /// <summary>UI 交叉淡入剩余时间（毫秒）；0 表示已经反映到界面。</summary>
        public double UiSwitchRemainingMs
        {
            get
            {
                double remaining = _uiSwitchMs - SecondsSinceDeviceSwitch * 1000.0;
                return remaining > 0 ? remaining : 0;
            }
        }

        public void Tick(double deltaSeconds, double speedKmh)
        {
            if (deltaSeconds < 0) deltaSeconds = 0;
            SecondsSinceDeviceSwitch += deltaSeconds;

            InputSample sample = InputSample.Idle();
            InputSample best = InputSample.Idle();
            InputDeviceKind bestKind = ActiveDevice;
            bool hasActivity = false;

            for (int i = 0; i < _devices.Count; i++)
            {
                InputDeviceKind kind = _devices[i].Kind;
                InputSample candidate = _devices[i].Sample(deltaSeconds);
                if (candidate.HasActivity)
                {
                    hasActivity = true;
                    best = candidate;
                    bestKind = kind;
                    break; // 设备按优先级排列（触屏/手柄在键鼠之前由调用方决定）；活动即采用
                }
                if (kind == ActiveDevice) sample = candidate;
            }

            if (hasActivity)
            {
                if (bestKind != ActiveDevice && ActiveDevice != InputDeviceKind.None)
                {
                    SecondsSinceDeviceSwitch = 0; // 设备切换，UI 200 ms 内反映
                }
                ActiveDevice = bestKind;
                sample = best;
            }
            else if (ActiveDevice == InputDeviceKind.None && _devices.Count > 0)
            {
                ActiveDevice = _devices[0].Kind;
                sample = _devices[0].Sample(deltaSeconds);
            }

            InputFrame frame = new InputFrame();
            frame.Device = ActiveDevice;
            frame.Pressed = sample.Pressed;
            frame.Held = sample.Held;
            frame.Brake = Clamp01(sample.Brake);

            // 1) 死区（重力感应/摇杆）：默认 0.1，仅当启用重力感应时对转向生效。
            float steer = sample.Steer;
            if (_settings.TiltSteeringEnabled && Math.Abs(steer) < _settings.TiltDeadzone) steer = 0;

            // 2) 灵敏度三档
            steer *= (float)_settings.SensitivityMultiplier;

            // 3) 自动回正：松开转向后按速率回到 0（不回正时保留上一次的值）
            if (_settings.AutoCenter && Math.Abs(steer) < 0.01f)
            {
                float rate = (float)(_settings.AutoCenterRatePerSec * deltaSeconds);
                if (Math.Abs(_lastSteer) <= rate) _lastSteer = 0;
                else _lastSteer += _lastSteer > 0 ? -rate : rate;
                steer = _lastSteer;
                frame.SteerAssisted = true;
            }
            else
            {
                _lastSteer = steer;
            }
            frame.Steer = Clamp(steer, -1f, 1f);

            // 4) 油门与自动巡航：刹车优先；巡航只在没刹车、没手动油门时维持目标速度。
            float throttle = Clamp01(sample.Throttle);
            if (frame.Brake > 0.01f)
            {
                throttle = 0;
                frame.CruiseActive = false;
            }
            else if (_settings.AutoCruise && throttle < 0.01f)
            {
                double error = _settings.CruiseTargetSpeedKmh - speedKmh;
                throttle = Clamp01((float)(error / 4.0));
                frame.CruiseActive = true;
            }
            frame.Throttle = throttle;

            Frame = frame;
        }

        private static float Clamp01(float value)
        {
            if (value < 0) return 0;
            if (value > 1) return 1;
            return value;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}