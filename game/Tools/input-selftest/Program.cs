using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SZDQ.Tests.Shared;

namespace SZDQ.InputSelfCheck
{
    /// <summary>
    /// M1 输入抽象与触屏辅助自检入口（纯 C#，不开编辑器）。
    ///
    /// 用法：dotnet run --project game/Tools/input-selftest/InputSelfCheck.csproj
    /// 退出码 0 = 全过；1 = 有失败项；2 = 找不到目录。
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            string gameDir = ResolveGameDir(args);
            if (gameDir == null)
            {
                Console.Error.WriteLine("[输入自检] 找不到 game 目录。用 --game <路径> 指定。");
                return 2;
            }

            Console.WriteLine("[输入自检] game 目录：" + gameDir);
            CheckReport report = InputChecks.RunAll(gameDir);
            Console.WriteLine("[输入自检] 配置来源：" + InputChecks.ConfigSource);

            if (report.Failures.Count > 0)
            {
                Console.WriteLine("[输入自检] 失败 " + report.Failures.Count + " 项：");
                for (int i = 0; i < report.Failures.Count; i++) Console.WriteLine("  - " + report.Failures[i]);
            }
            Console.WriteLine("[输入自检] 通过 " + report.PassedCount + " 项，失败 " + report.Failures.Count
                + " 项；冲突 " + InputChecks.LastConflicts.Count + " 条。");

            WriteEvidence(gameDir, report);
            return report.Ok ? 0 : 1;
        }

        private static void WriteEvidence(string gameDir, CheckReport report)
        {
            try
            {
                string dir = Path.Combine(gameDir, "Logs");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                StringBuilder sb = new StringBuilder();
                sb.Append("{\n");
                sb.Append("  \"schemaVersion\": 1,\n");
                sb.Append("  \"generatedBy\": \"M1 输入抽象与触屏辅助自检（dotnet，无编辑器）\",\n");
                sb.Append("  \"configSource\": ").Append(Quote(InputChecks.ConfigSource)).Append(",\n");
                sb.Append("  \"summary\": { \"checks\": ").Append(InputChecks.LastCases.Count)
                  .Append(", \"passed\": ").Append(report.PassedCount)
                  .Append(", \"failed\": ").Append(report.Failures.Count)
                  .Append(", \"conflicts\": ").Append(InputChecks.LastConflicts.Count).Append(" },\n");

                sb.Append("  \"checks\": [\n");
                List<InputCaseRecord> cases = InputChecks.LastCases;
                for (int i = 0; i < cases.Count; i++)
                {
                    InputCaseRecord c = cases[i];
                    sb.Append("    { \"name\": ").Append(Quote(c.Assertion))
                      .Append(", \"result\": ").Append(c.Passed ? "\"pass\"" : "\"fail\"");
                    if (!string.IsNullOrEmpty(c.Message)) sb.Append(", \"message\": ").Append(Quote(c.Message));
                    sb.Append(" }");
                    if (i < cases.Count - 1) sb.Append(",");
                    sb.Append("\n");
                }
                sb.Append("  ],\n");
                sb.Append("  \"conflicts\": ").Append(StringList(InputChecks.LastConflicts)).Append(",\n");
                sb.Append("  \"upstreamConfigDiagnostics\": ").Append(StringList(InputChecks.LastConfigDiagnostics)).Append(",\n");
                sb.Append("  \"failures\": ").Append(StringList(report.Failures)).Append("\n");
                sb.Append("}\n");

                File.WriteAllText(Path.Combine(dir, "m1-input.json"), sb.ToString(), new UTF8Encoding(false));
                Console.WriteLine("[输入自检] 证据写入 " + Path.Combine(dir, "m1-input.json"));
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("[输入自检] 写证据失败（不影响结果）：" + e.Message);
            }
        }

        private static string StringList(IReadOnlyList<string> items)
        {
            if (items == null || items.Count == 0) return "[]";
            StringBuilder sb = new StringBuilder();
            sb.Append("[\n");
            for (int i = 0; i < items.Count; i++)
            {
                sb.Append("    ").Append(Quote(items[i]));
                if (i < items.Count - 1) sb.Append(",");
                sb.Append("\n");
            }
            sb.Append("  ]");
            return sb.ToString();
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