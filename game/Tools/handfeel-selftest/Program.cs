using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SZDQ.Rider;
using SZDQ.Tests.Shared;

namespace SZDQ.HandfeelSelfCheck
{
    /// <summary>
    /// M1 手感脚本化测量入口（纯 C#，不开编辑器）。
    ///
    /// 用法：
    ///   dotnet run --project game/Tools/handfeel-selftest/HandfeelSelfCheck.csproj
    ///   dotnet run --project game/Tools/handfeel-selftest/HandfeelSelfCheck.csproj -- --game &lt;game 目录&gt; --verbose
    ///
    /// 退出码 0 = 全部达标；1 = 有失败项；2 = 找不到工程目录。
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            string gameDir = ResolveGameDir(args);
            if (gameDir == null)
            {
                Console.Error.WriteLine("[手感自检] 找不到 game 目录（应含 Assets/Scripts 与 Assets/Config）。用 --game <路径> 指定。");
                return 2;
            }

            Console.WriteLine("[手感自检] game 目录：" + gameDir);
            CheckReport report = RiderHandfeelChecks.RunAll(gameDir);
            Console.WriteLine("[手感自检] 配置来源：" + RiderHandfeelChecks.ConfigSource);

            if (report.Failures.Count > 0)
            {
                Console.WriteLine("[手感自检] 失败 " + report.Failures.Count + " 项：");
                for (int i = 0; i < report.Failures.Count; i++) Console.WriteLine("  - " + report.Failures[i]);
            }

            HandfeelMeasure.Result r = RiderHandfeelChecks.LastResult;
            if (r != null)
            {
                Console.WriteLine("[手感自检] 测量：加速 0→20 " + Math.Round(r.AccelTime0to20s, 3)
                    + " s；干地刹车 " + Math.Round(r.BrakeDistance20DryM, 3)
                    + " m（小雨 " + Math.Round(r.BrakeDistance20LightRainM, 3)
                    + " / 暴雨 " + Math.Round(r.BrakeDistance20HeavyRainM, 3) + " m）；"
                    + "转弯半径 " + Math.Round(r.TurnRadiusLowSpeedM, 2)
                    + " / 20 km/h " + Math.Round(r.TurnRadiusAt20KmhM, 2)
                    + " m；倾角 " + Math.Round(r.MaxLeanDeg, 1)
                    + "°；峰值 " + Math.Round(r.TopSpeedKmhAfter120s, 2) + " km/h");
            }

            Console.WriteLine("[手感自检] 通过 " + report.PassedCount + " 项，失败 " + report.Failures.Count
                + " 项；上游配置诊断 " + RiderHandfeelChecks.LastConfigDiagnostics.Count + " 条。");

            if (HasFlag(args, "--verbose"))
            {
                for (int i = 0; i < report.Passed.Count; i++) Console.WriteLine("  + " + report.Passed[i]);
            }

            WriteEvidence(gameDir, report);
            return report.Ok ? 0 : 1;
        }

        private static bool HasFlag(string[] args, string flag)
        {
            for (int i = 0; i < args.Length; i++) if (args[i] == flag) return true;
            return false;
        }

        private static void WriteEvidence(string gameDir, CheckReport report)
        {
            try
            {
                string dir = Path.Combine(gameDir, "Logs");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                HandfeelMeasure.Result r = RiderHandfeelChecks.LastResult;
                StringBuilder sb = new StringBuilder();
                sb.Append("{\n");
                sb.Append("  \"schemaVersion\": 1,\n");
                sb.Append("  \"generatedBy\": \"M1 Phase 4 手感脚本化测量（dotnet，无编辑器）\",\n");
                sb.Append("  \"configSource\": ").Append(Quote(RiderHandfeelChecks.ConfigSource)).Append(",\n");
                sb.Append("  \"measured\": ").Append(r == null ? "null" : MeasuredJson(r)).Append(",\n");
                sb.Append("  \"summary\": { \"checks\": ").Append(RiderHandfeelChecks.LastCases.Count)
                  .Append(", \"passed\": ").Append(report.PassedCount)
                  .Append(", \"failed\": ").Append(report.Failures.Count).Append(" },\n");

                sb.Append("  \"checks\": [\n");
                List<HandfeelCaseRecord> cases = RiderHandfeelChecks.LastCases;
                for (int i = 0; i < cases.Count; i++)
                {
                    HandfeelCaseRecord c = cases[i];
                    sb.Append("    { \"name\": ").Append(Quote(c.Assertion))
                      .Append(", \"result\": ").Append(c.Passed ? "\"pass\"" : "\"fail\"");
                    if (!string.IsNullOrEmpty(c.Message)) sb.Append(", \"message\": ").Append(Quote(c.Message));
                    sb.Append(" }");
                    if (i < cases.Count - 1) sb.Append(",");
                    sb.Append("\n");
                }
                sb.Append("  ],\n");

                sb.Append("  \"upstreamConfigDiagnostics\": [\n");
                List<string> diagnostics = RiderHandfeelChecks.LastConfigDiagnostics;
                for (int i = 0; i < diagnostics.Count; i++)
                {
                    sb.Append("    ").Append(Quote(diagnostics[i]));
                    if (i < diagnostics.Count - 1) sb.Append(",");
                    sb.Append("\n");
                }
                sb.Append("  ],\n");

                sb.Append("  \"failures\": [\n");
                for (int i = 0; i < report.Failures.Count; i++)
                {
                    sb.Append("    ").Append(Quote(report.Failures[i]));
                    if (i < report.Failures.Count - 1) sb.Append(",");
                    sb.Append("\n");
                }
                sb.Append("  ]\n");
                sb.Append("}\n");

                File.WriteAllText(Path.Combine(dir, "m1-handfeel.json"), sb.ToString(), new UTF8Encoding(false));
                Console.WriteLine("[手感自检] 证据写入 " + Path.Combine(dir, "m1-handfeel.json"));
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("[手感自检] 写证据失败（不影响结果）：" + e.Message);
            }
        }

        private static string MeasuredJson(HandfeelMeasure.Result r)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("    \"accelTime0to20s\": ").Append(Num(r.AccelTime0to20s)).Append(",\n");
            sb.Append("    \"brakeDistance20DryM\": ").Append(Num(r.BrakeDistance20DryM)).Append(",\n");
            sb.Append("    \"brakeDistance20LightRainM\": ").Append(Num(r.BrakeDistance20LightRainM)).Append(",\n");
            sb.Append("    \"brakeDistance20HeavyRainM\": ").Append(Num(r.BrakeDistance20HeavyRainM)).Append(",\n");
            sb.Append("    \"turnRadiusLowSpeedM\": ").Append(Num(r.TurnRadiusLowSpeedM)).Append(",\n");
            sb.Append("    \"turnRadiusAt20KmhM\": ").Append(Num(r.TurnRadiusAt20KmhM)).Append(",\n");
            sb.Append("    \"maxLeanDeg\": ").Append(Num(r.MaxLeanDeg)).Append(",\n");
            sb.Append("    \"topSpeedKmhAfter120s\": ").Append(Num(r.TopSpeedKmhAfter120s)).Append(",\n");
            sb.Append("    \"batteryPer100mAt20Kmh\": ").Append(Num(r.BatteryPer100mAt20Kmh)).Append(",\n");
            sb.Append("    \"scrapeStunSeconds\": ").Append(Num(r.ScrapeStunSeconds)).Append("\n");
            sb.Append("  }");
            return sb.ToString();
        }

        private static string Num(double value)
        {
            return value.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string Quote(string value)
        {
            if (value == null) return "null";
            StringBuilder sb = new StringBuilder(value.Length + 8);
            sb.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(c); break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        private static string ResolveGameDir(string[] args)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "--game") return Path.GetFullPath(args[i + 1]);
            }
            DirectoryInfo dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Assets", "Scripts"))
                    && Directory.Exists(Path.Combine(dir.FullName, "Assets", "Config")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            return null;
        }
    }
}