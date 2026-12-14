using System;
using System.Collections.Generic;
using SZDQ.Config;

namespace SZDQ.Rider
{
    /// <summary>
    /// 手感参数集（需求 5.3）：锚点、推导值、待实测假设值全部从 <c>Tuning/handfeel.json</c> 读，
    /// 验收阈值取同文件的 <c>acceptanceThresholds</c>（来源：验收标准.md 2.5）。
    /// </summary>
    public sealed class HandfeelProfile
    {
        public double MaxSpeedKmh = 25;
        public double AccelTime0to20s = 4.5;
        public double BrakeDistance20DryM = 3.2;
        public double MinTurnRadiusM = 1.8;
        public double MaxLeanDeg = 18;
        public double ScrapeStunSeconds = 0.6;
        public double BatteryPer100mPercent = 1;

        public double AccelMps2;
        public double BrakeDecelDryMps2;
        public double TurnRadiusGainPerSpeed = 0.45;
        public double WheelRadiusM = 0.31;
        public double CoastDragMps2 = 0.3;

        public double AccelTolerancePercent = 15;
        public double BrakeTolerancePercent = 15;
        public double TurnTolerancePercent = 10;
        public double LeanToleranceAbsolute = 2;
        public double RainMultiplierLight = 1.2;
        public double RainMultiplierHeavy = 1.4;
        public double RainToleranceAbsolute = 0.1;

        /// <summary>数据侧不一致项（不阻断加载，进上游诊断）。</summary>
        public readonly List<string> Warnings = new List<string>();

        public static HandfeelProfile Load(ConfigCatalog config, out List<string> errors)
        {
            errors = new List<string>();
            HandfeelProfile profile = new HandfeelProfile();
            if (config == null)
            {
                errors.Add("配置为空");
                return profile;
            }

            ConfigDocument doc = Find(config, "handfeel");
            if (doc == null)
            {
                errors.Add("Tuning：缺 handfeel.json");
                return profile;
            }

            JsonValue items = doc.Root["items"];
            for (int i = 0; i < (items == null ? 0 : items.Count); i++)
            {
                JsonValue item = items[i];
                string key = item.StringOr("key", null);
                double value = item.NumberOr("value", 0);
                switch (key)
                {
                    case "maxSpeedKmh": profile.MaxSpeedKmh = value; break;
                    case "accelTime0to20s": profile.AccelTime0to20s = value; break;
                    case "brakeDistance20DryM": profile.BrakeDistance20DryM = value; break;
                    case "minTurnRadiusM": profile.MinTurnRadiusM = value; break;
                    case "maxLeanDeg": profile.MaxLeanDeg = value; break;
                    case "scrapeStunSeconds": profile.ScrapeStunSeconds = value; break;
                    case "batteryPer100mPercent": profile.BatteryPer100mPercent = value; break;
                }
            }

            JsonValue derived = doc.Root["derived"];
            for (int i = 0; i < (derived == null ? 0 : derived.Count); i++)
            {
                JsonValue item = derived[i];
                string key = item.StringOr("key", null);
                double value = item.NumberOr("value", 0);
                if (key == "accelMps2") profile.AccelMps2 = value;
                else if (key == "brakeDecelMps2Dry") profile.BrakeDecelDryMps2 = value;
            }

            JsonValue assumptions = doc.Root["assumptions"];
            for (int i = 0; i < (assumptions == null ? 0 : assumptions.Count); i++)
            {
                JsonValue item = assumptions[i];
                string key = item.StringOr("key", null);
                double value = item.NumberOr("value", 0);
                if (key == "turnRadiusGainPerSpeed") profile.TurnRadiusGainPerSpeed = value;
                else if (key == "wheelRadiusM") profile.WheelRadiusM = value;
                else if (key == "coastDragDecelMps2") profile.CoastDragMps2 = value;
            }

            JsonValue thresholds = doc.Root["acceptanceThresholds"];
            if (thresholds != null)
            {
                JsonValue accel = thresholds["accelTime0to20s"];
                if (accel != null) profile.AccelTolerancePercent = accel.NumberOr("tolerancePercent", profile.AccelTolerancePercent);
                JsonValue brake = thresholds["brakeDistance20DryM"];
                if (brake != null) profile.BrakeTolerancePercent = brake.NumberOr("tolerancePercent", profile.BrakeTolerancePercent);
                JsonValue turn = thresholds["minTurnRadiusM"];
                if (turn != null) profile.TurnTolerancePercent = turn.NumberOr("tolerancePercent", profile.TurnTolerancePercent);
                JsonValue lean = thresholds["maxLeanDeg"];
                if (lean != null) profile.LeanToleranceAbsolute = lean.NumberOr("toleranceAbsolute", profile.LeanToleranceAbsolute);
                JsonValue rain = thresholds["rainBrakeMultiplier"];
                if (rain != null)
                {
                    profile.RainToleranceAbsolute = rain.NumberOr("toleranceAbsolute", profile.RainToleranceAbsolute);
                    JsonValue values = rain["values"];
                    if (values != null && values.Kind == JsonKind.Array && values.Count >= 2)
                    {
                        profile.RainMultiplierLight = values[0].NumberValue;
                        profile.RainMultiplierHeavy = values[1].NumberValue;
                    }
                }
            }

            // 推导值缺失时按公式补（与 handfeel.json 的 formula 一致）。
            if (profile.AccelMps2 <= 0)
            {
                profile.AccelMps2 = (20 / 3.6) / Math.Max(0.1, profile.AccelTime0to20s);
                errors.Add("handfeel：缺 accelMps2，按公式推导");
            }
            double v20 = 20 / 3.6;
            double impliedBrakeDecel = v20 * v20 / (2 * Math.Max(0.1, profile.BrakeDistance20DryM));
            if (profile.BrakeDecelDryMps2 <= 0)
            {
                profile.BrakeDecelDryMps2 = impliedBrakeDecel;
                errors.Add("handfeel：缺 brakeDecelMps2Dry，按公式推导");
            }
            else if (Math.Abs(profile.BrakeDecelDryMps2 - impliedBrakeDecel) / impliedBrakeDecel > 0.15)
            {
                // 需求文档是唯一需求来源：derived 与锚点冲突时按锚点反推。
                profile.Warnings.Add("handfeel：derived.brakeDecelMps2Dry="
                    + Math.Round(profile.BrakeDecelDryMps2, 3) + " 与锚点 " + profile.BrakeDistance20DryM
                    + " m 不一致（应为 " + Math.Round(impliedBrakeDecel, 3) + "），已按锚点反推");
                profile.BrakeDecelDryMps2 = impliedBrakeDecel;
            }
            return profile;
        }

        private static ConfigDocument Find(ConfigCatalog config, string id)
        {
            IReadOnlyList<ConfigDocument> docs = config.Documents;
            for (int i = 0; i < docs.Count; i++)
            {
                if (docs[i].Id == id) return docs[i];
            }
            return null;
        }
    }

    /// <summary>
    /// 电鸡纵向/横向手感模型（需求 5.3）：纯 C#、固定步长，可离线测量。
    /// 引擎侧只负责把输入与位姿映射进来，不在那里另写一套物理。
    /// </summary>
    public sealed class RiderDynamics
    {
        private readonly HandfeelProfile _profile;
        public const double Gravity = 9.81;

        public double SpeedMps;
        public double DistanceM;
        public double BatteryPercent = 100;
        public double LeanDeg;
        public double StunRemainingSeconds;

        public RiderDynamics(HandfeelProfile profile)
        {
            _profile = profile ?? new HandfeelProfile();
        }

        public HandfeelProfile Profile { get { return _profile; } }

        /// <summary>目标转弯半径：低速取最小值，随速度线性放大（turnRadiusGainPerSpeed 为待实测假设值）。</summary>
        public double TurnRadiusAt(double speedMps)
        {
            double lowSpeed = 5 / 3.6;
            if (speedMps <= lowSpeed) return _profile.MinTurnRadiusM;
            return _profile.MinTurnRadiusM + _profile.TurnRadiusGainPerSpeed * (speedMps - lowSpeed);
        }

        /// <summary>满舵过弯倾角：atan(v²/(r·g))，上限 18°。</summary>
        public double LeanFor(double speedMps)
        {
            double radius = TurnRadiusAt(speedMps);
            if (radius <= 0.01) return _profile.MaxLeanDeg;
            double angle = Math.Atan(speedMps * speedMps / (radius * Gravity)) * 180 / Math.PI;
            return Math.Min(_profile.MaxLeanDeg, angle);
        }

        /// <summary>
        /// 一步推进。throttle/steer 为 0–1；brake 为 0–1；weatherBrakeMultiplier 为刹车距离倍率（晴 1.0 / 小雨 1.2 / 暴雨 1.4）。
        /// </summary>
        public void Step(double dt, double throttle, double brake, double steer, double weatherBrakeMultiplier)
        {
            if (dt <= 0) return;
            double maxSpeedMps = _profile.MaxSpeedKmh / 3.6;

            if (StunRemainingSeconds > 0)
            {
                StunRemainingSeconds = Math.Max(0, StunRemainingSeconds - dt);
                throttle = 0;
                brake = 0;
            }

            if (brake > 0.01)
            {
                double decel = _profile.BrakeDecelDryMps2 / Math.Max(0.1, weatherBrakeMultiplier) * brake;
                SpeedMps = Math.Max(0, SpeedMps - decel * dt);
            }
            else if (throttle > 0.01)
            {
                SpeedMps += _profile.AccelMps2 * throttle * dt;
                if (SpeedMps > maxSpeedMps) SpeedMps = maxSpeedMps; // 25 km/h 硬上限
            }
            else
            {
                SpeedMps = Math.Max(0, SpeedMps - _profile.CoastDragMps2 * dt);
            }

            DistanceM += SpeedMps * dt;
            // 电量锚点是 20 km/h 下 1%/100 m；按里程线性消耗。
            BatteryPercent = Math.Max(0, BatteryPercent - _profile.BatteryPer100mPercent * (SpeedMps * dt) / 100.0);

            LeanDeg = steer > 0.01 ? LeanFor(SpeedMps) : 0;
        }

        /// <summary>轻微剐蹭：硬直 0.6 s，期间油门与刹车无效。</summary>
        public void ApplyScrape()
        {
            StunRemainingSeconds = _profile.ScrapeStunSeconds;
        }
    }

    /// <summary>脚本化手感测量（m1-handfeel.json 的来源）。全部用固定步长，结果可复现。</summary>
    public static class HandfeelMeasure
    {
        public sealed class Result
        {
            public double AccelTime0to20s;
            public double BrakeDistance20DryM;
            public double BrakeDistance20LightRainM;
            public double BrakeDistance20HeavyRainM;
            public double TurnRadiusLowSpeedM;
            public double TurnRadiusAt20KmhM;
            public double MaxLeanDeg;
            public double TopSpeedKmhAfter120s;
            public double BatteryPer100mAt20Kmh;
            public double ScrapeStunSeconds;
        }

        public const double Dt = 1.0 / 120;

        public static Result Run(HandfeelProfile profile)
        {
            Result r = new Result();

            // 0 → 20 km/h
            RiderDynamics accel = new RiderDynamics(profile);
            double t = 0;
            while (accel.SpeedMps * 3.6 < 20 && t < 60)
            {
                accel.Step(Dt, 1, 0, 0, 1.0);
                t += Dt;
            }
            r.AccelTime0to20s = t;

            r.BrakeDistance20DryM = BrakeDistance(profile, 1.0);
            r.BrakeDistance20LightRainM = BrakeDistance(profile, profile.RainMultiplierLight);
            r.BrakeDistance20HeavyRainM = BrakeDistance(profile, profile.RainMultiplierHeavy);

            r.TurnRadiusLowSpeedM = new RiderDynamics(profile).TurnRadiusAt(5 / 3.6);
            r.TurnRadiusAt20KmhM = new RiderDynamics(profile).TurnRadiusAt(20 / 3.6);
            r.MaxLeanDeg = new RiderDynamics(profile).LeanFor(20 / 3.6);

            // 最高速：满油门 120 s，任何时刻不得超 25 km/h
            RiderDynamics top = new RiderDynamics(profile);
            double peak = 0;
            for (int i = 0; i < (int)(120 / Dt); i++)
            {
                top.Step(Dt, 1, 0, 0, 1.0);
                if (top.SpeedMps * 3.6 > peak) peak = top.SpeedMps * 3.6;
            }
            r.TopSpeedKmhAfter120s = peak;

            // 电量：20 km/h 匀速跑 100 m 的消耗
            RiderDynamics battery = new RiderDynamics(profile);
            double batterySpeed = 20 / 3.6;
            battery.SpeedMps = batterySpeed;
            double batteryStart = battery.BatteryPercent;
            while (battery.DistanceM < 100)
            {
                battery.Step(Dt, 0, 0, 0, 1.0);
                battery.SpeedMps = batterySpeed; // 锚点是「20 km/h 下」，测量固定匀速
            }
            r.BatteryPer100mAt20Kmh = batteryStart - battery.BatteryPercent;

            RiderDynamics scrape = new RiderDynamics(profile);
            scrape.ApplyScrape();
            r.ScrapeStunSeconds = scrape.StunRemainingSeconds;
            return r;
        }

        private static double BrakeDistance(HandfeelProfile profile, double weatherMultiplier)
        {
            RiderDynamics rider = new RiderDynamics(profile);
            rider.SpeedMps = 20 / 3.6;
            double start = rider.DistanceM;
            while (rider.SpeedMps > 0)
            {
                rider.Step(Dt, 0, 1, 0, weatherMultiplier);
            }
            return rider.DistanceM - start;
        }
    }
}