using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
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
            return report.Ok ? 0 : 1;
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

                File.WriteAllText(Path.Combine(dir, "m1-phase1-selfcheck.json"), sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("[自检] 写证据文件失败（不影响结果）：" + e.Message);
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
