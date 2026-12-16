using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SZDQ.Config;
using SZDQ.Tests.Shared;

namespace SZDQ.SelfCheck
{
    /// <summary>
    /// 命令行自检入口（M1 Phase 1 数据底座）。
    ///
    /// 用法：
    ///   dotnet run --project game/Tools/selfcheck/SelfCheck.csproj
    ///   dotnet run --project game/Tools/selfcheck/SelfCheck.csproj -- --game &lt;game 目录&gt;
    ///
    /// 退出码 0 = 全过，1 = 有失败项。
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            string gameDir = ResolveGameDir(args);
            if (gameDir == null)
            {
                Console.Error.WriteLine("[自检] 找不到 game 目录（应含 Assets/Scripts 与 Config/Schema）。用 --game <路径> 指定。");
                return 2;
            }

            Console.WriteLine("[自检] game 目录：" + gameDir);
            CheckReport report = DataFoundationChecks.RunAll(gameDir);
            S3SegmentChecks.RunAll(gameDir, report);
            BootstrapWiringChecks.RunAll(gameDir, report);
            WebIOChecks.RunAll(gameDir, report);

            if (report.Failures.Count > 0)
            {
                Console.WriteLine("[自检] 失败 " + report.Failures.Count + " 项：");
                for (int i = 0; i < report.Failures.Count; i++)
                {
                    Console.WriteLine("  - " + report.Failures[i]);
                }
            }

            Console.WriteLine("[自检] 通过 " + report.PassedCount + " 项，失败 " + report.Failures.Count + " 项。");

            if (HasFlag(args, "--verbose"))
            {
                Console.WriteLine("[自检] 通过明细：");
                for (int i = 0; i < report.Passed.Count; i++) Console.WriteLine("  + " + report.Passed[i]);
            }

            WriteEvidence(gameDir, report);
            WriteS3Evidence(gameDir, report);
            WriteWiringEvidence(gameDir, report);

            if (HasFlag(args, "--config-diagnostics")) WriteConfigDiagnostics(gameDir);
            return report.Ok ? 0 : 1;
        }

        /// <summary>
        /// 启动配置接线的前置诊断：只读统计真实配置集与 Sample 集的错误数，不改代码、不做断言。
        /// 用于判断 GameBootstrap.configSubFolder 从 Sample 切空是否安全。
        /// </summary>
        private static void WriteConfigDiagnostics(string gameDir)
        {
            string configRoot = Path.Combine(gameDir, "Assets", "Config");
            ConfigCatalog real = ConfigLoader.Load(configRoot, null);
            ConfigCatalog sample = ConfigLoader.Load(configRoot, "Sample");

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"generatedAtUtc\": \"" + DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ") + "\",");
            sb.AppendLine("  \"configRoot\": \"Assets/Config\",");
            sb.AppendLine("  \"real\": { \"documents\": " + real.Documents.Count + ", \"entries\": " + real.Entries.Count +
                          ", \"errors\": " + real.Errors.Count + " },");
            sb.AppendLine("  \"sample\": { \"documents\": " + sample.Documents.Count + ", \"entries\": " + sample.Entries.Count +
                          ", \"errors\": " + sample.Errors.Count + " },");
            sb.Append("  \"realErrors\": [");
            for (int i = 0; i < real.Errors.Count; i++)
            {
                if (i > 0) sb.Append(",");
                sb.Append("\"" + real.Errors[i].Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"");
            }
            sb.AppendLine("]");
            sb.AppendLine("}");

            string dir = Path.Combine(gameDir, "Logs");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "m1-real-config-diagnostics.json"), sb.ToString().Replace("\r\n", "\n").Replace("\r", "\n"), new UTF8Encoding(false));
            Console.WriteLine("[自检] 启动配置诊断：真实集错误 " + real.Errors.Count + " 条 / Sample 集错误 " + sample.Errors.Count + " 条，已写 Logs/m1-real-config-diagnostics.json");
        }

        private static bool HasFlag(string[] args, string flag)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == flag) return true;
            }
            return false;
        }

        /// <summary>把自检结果落成一份证据 JSON（Logs 目录不入库，属本地产物）。</summary>
        private static void WriteEvidence(string gameDir, CheckReport report)
        {
            try
            {
                string dir = Path.Combine(gameDir, "Logs");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("{");
                sb.AppendLine("  \"generatedAtUtc\": \"" + DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ") + "\",");
                sb.AppendLine("  \"passed\": " + report.PassedCount + ",");
                sb.AppendLine("  \"failed\": " + report.Failures.Count + ",");
                sb.Append("  \"failures\": [");
                for (int i = 0; i < report.Failures.Count; i++)
                {
                    if (i > 0) sb.Append(",");
                    sb.Append("\"" + report.Failures[i].Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"");
                }
                sb.AppendLine("]");
                sb.AppendLine("}");

                File.WriteAllText(Path.Combine(dir, "m1-phase1-selfcheck.json"), sb.ToString().Replace("\r\n", "\n").Replace("\r", "\n"), new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("[自检] 写证据文件失败（不影响结果）：" + e.Message);
            }
        }

        /// <summary>S3 段描述专项证据（只摘 S3/ 前缀的断言，便于验收单独引用）。</summary>
        private static void WriteS3Evidence(string gameDir, CheckReport report)
        {
            try
            {
                string dir = Path.Combine(gameDir, "Logs");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                int passed = 0;
                List<string> failures = new List<string>();
                for (int i = 0; i < report.Passed.Count; i++)
                {
                    if (report.Passed[i].StartsWith("S3/", StringComparison.Ordinal)) passed++;
                }
                for (int i = 0; i < report.Failures.Count; i++)
                {
                    if (report.Failures[i].StartsWith("S3/", StringComparison.Ordinal)) failures.Add(report.Failures[i]);
                }

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("{");
                sb.AppendLine("  \"generatedAtUtc\": \"" + DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ") + "\",");
                sb.AppendLine("  \"scope\": \"S3 800m 段描述离线校验\",");
                sb.AppendLine("  \"segment\": \"Config/Route/s3_main_road.segment.json\",");
                sb.AppendLine("  \"schema\": \"Config/Schema/route-segment.schema.json\",");
                sb.AppendLine("  \"passed\": " + passed + ",");
                sb.AppendLine("  \"failed\": " + failures.Count + ",");
                sb.AppendLine("  \"totalPassed\": " + report.PassedCount + ",");
                sb.AppendLine("  \"totalFailed\": " + report.Failures.Count + ",");
                sb.Append("  \"failures\": [");
                for (int i = 0; i < failures.Count; i++)
                {
                    if (i > 0) sb.Append(",");
                    sb.Append("\"" + failures[i].Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"");
                }
                sb.AppendLine("]");
                sb.AppendLine("}");

                File.WriteAllText(Path.Combine(dir, "m1-s3-segment-selfcheck.json"), sb.ToString().Replace("\r\n", "\n").Replace("\r", "\n"), new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("[自检] 写 S3 证据文件失败（不影响结果）：" + e.Message);
            }
        }

        /// <summary>装配点专项证据（只摘 WIR/ 前缀的断言）。</summary>
        private static void WriteWiringEvidence(string gameDir, CheckReport report)
        {
            try
            {
                string dir = Path.Combine(gameDir, "Logs");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                int passed = 0;
                List<string> failures = new List<string>();
                for (int i = 0; i < report.Passed.Count; i++)
                {
                    if (report.Passed[i].StartsWith("WIR/", StringComparison.Ordinal)) passed++;
                }
                for (int i = 0; i < report.Failures.Count; i++)
                {
                    if (report.Failures[i].StartsWith("WIR/", StringComparison.Ordinal)) failures.Add(report.Failures[i]);
                }

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("{");
                sb.AppendLine("  \"generatedAtUtc\": \"" + DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ") + "\",");
                sb.AppendLine("  \"scope\": \"GameBootstrap 运行时装配点离线校验\",");
                sb.AppendLine("  \"glueScript\": \"Assets/Scripts/Runtime/GameBootstrapAutoWire.cs\",");
                sb.AppendLine("  \"configSource\": \"Assets/Config（真实集，configSubFolder 为空）\",");
                sb.AppendLine("  \"moduleOrder\": [\"M0Game\", \"Events\"],");
                sb.AppendLine("  \"passed\": " + passed + ",");
                sb.AppendLine("  \"failed\": " + failures.Count + ",");
                sb.AppendLine("  \"totalPassed\": " + report.PassedCount + ",");
                sb.AppendLine("  \"totalFailed\": " + report.Failures.Count + ",");
                sb.Append("  \"failures\": [");
                for (int i = 0; i < failures.Count; i++)
                {
                    if (i > 0) sb.Append(",");
                    sb.Append("\"" + failures[i].Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"");
                }
                sb.AppendLine("]");
                sb.AppendLine("}");

                File.WriteAllText(Path.Combine(dir, "m1-wiring-selfcheck.json"),
                    sb.ToString().Replace("\r\n", "\n").Replace("\r", "\n"), new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("[自检] 写装配点证据文件失败（不影响结果）：" + e.Message);
            }
        }

        /// <summary>定位 game 目录：优先 --game 参数，否则从程序目录往上找。</summary>
        private static string ResolveGameDir(string[] args)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "--game") return Path.GetFullPath(args[i + 1]);
            }

            DirectoryInfo dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Assets", "Scripts")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "Config", "Schema")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            return null;
        }
    }
}
