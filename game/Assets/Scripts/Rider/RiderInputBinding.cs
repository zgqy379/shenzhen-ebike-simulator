using System;
using SZDQ.Input.Core;

namespace SZDQ.Rider
{
    /// <summary>天气 → 刹车距离倍率（需求 4.3：小雨 ×1.2、暴雨 ×1.4）。</summary>
    public enum RiderWeather
    {
        Clear = 0,
        LightRain = 1,
        HeavyRain = 2
    }

    /// <summary>
    /// 输入帧 → 手感模型（需求 5.1 输入抽象 / 5.3 手感）：
    ///   - 油门/刹车/转向直接进 <see cref="RiderDynamics"/>；
    ///   - **过弯自动减速**：横向加速度上限由最大倾角推出（tan 18° × g），
    ///     目标速度上限 = sqrt(a_lat × 转弯半径)；超过时按比例自动补刹车；
    ///   - 倾角按转向量缩放（满舵才到 18°）；
    ///   - 剐蹭硬直由 <see cref="RiderDynamics"/> 内部处理（油门/刹车无效）。
    ///
    /// 纯 C#，可离线验证；Unity 侧只负责把位姿接到 Transform。
    /// </summary>
    public sealed class RiderInputBinding
    {
        public const double Gravity = 9.81;

        private readonly RiderDynamics _dynamics;

        public RiderInputBinding(RiderDynamics dynamics)
        {
            _dynamics = dynamics ?? throw new ArgumentNullException("dynamics");
        }

        public RiderDynamics Dynamics { get { return _dynamics; } }

        /// <summary>自动补的刹车量（0–1）；0 表示没触发过弯减速。</summary>
        public double AutoBrakeAmount { get; private set; }
        public bool AutoBrakeActive { get { return AutoBrakeAmount > 0.01; } }

        /// <summary>当前转向下的过弯速度上限（km/h）；未转向时等于最高速度。</summary>
        public double CorneringLimitKmh { get; private set; }

        /// <summary>实际显示倾角（按 |转向| 缩放，满舵封顶 18°）。</summary>
        public double DisplayLeanDeg { get; private set; }

        /// <summary>天气刹车倍率（用于 HUD/调试）。</summary>
        public double WeatherBrakeMultiplier { get; private set; } = 1.0;

        public void Tick(double deltaSeconds, InputFrame frame, RiderWeather weather)
        {
            if (deltaSeconds < 0) deltaSeconds = 0;

            WeatherBrakeMultiplier = MultiplierOf(weather);
            double speed = _dynamics.SpeedMps;
            double steer = frame.Steer;
            if (steer < -1) steer = -1;
            if (steer > 1) steer = 1;

            double maxSpeed = _dynamics.Profile.MaxSpeedKmh;
            AutoBrakeAmount = 0;
            CorneringLimitKmh = maxSpeed;

            if (Math.Abs(steer) > 0.05 && speed > 0.1)
            {
                double radius = _dynamics.TurnRadiusAt(speed);
                double latMax = Math.Tan(_dynamics.Profile.MaxLeanDeg * Math.PI / 180.0) * Gravity;
                double limitMps = Math.Sqrt(latMax * radius);
                CorneringLimitKmh = Math.Min(maxSpeed, limitMps * 3.6);

                if (speed > limitMps)
                {
                    // 超得越多补得越狠；上限 1.0，交给底层按干湿倍率减速。
                    double excess = (speed - limitMps) / Math.Max(0.1, limitMps);
                    AutoBrakeAmount = excess * 2.0;
                    if (AutoBrakeAmount > 1) AutoBrakeAmount = 1;
                }
            }

            double brake = frame.Brake;
            if (AutoBrakeAmount > brake) brake = AutoBrakeAmount;
            double throttle = AutoBrakeAmount > 0.01 ? 0 : frame.Throttle;

            _dynamics.Step(deltaSeconds, throttle, brake, Math.Abs(steer), WeatherBrakeMultiplier);

            double lean = _dynamics.LeanFor(_dynamics.SpeedMps) * Math.Abs(steer);
            DisplayLeanDeg = lean > _dynamics.Profile.MaxLeanDeg ? _dynamics.Profile.MaxLeanDeg : lean;
        }

        private double MultiplierOf(RiderWeather weather)
        {
            if (weather == RiderWeather.LightRain) return _dynamics.Profile.RainMultiplierLight;
            if (weather == RiderWeather.HeavyRain) return _dynamics.Profile.RainMultiplierHeavy;
            return 1.0;
        }
    }
}