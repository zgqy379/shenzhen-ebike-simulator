using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SZDQ.Tests.Shared;

namespace SZDQ.EventsSelfCheck
{
    /// <summary>
    /// M1 Phase 6 事件框架离线自检入口。
    ///
    /// 用法：
    ///   dotnet run --project game/Tools/events-selftest/EventsSelfCheck.csproj
    ///   dotnet run --project game/Tools/events-selftest/EventsSelfCheck.csproj -- --game &lt;game 目录&gt; --verbose
    ///
    /// 退出码 0 = 框架断言全部通过；1 = 有失败项；2 = 找不到工程目录。
    /// 上游配置诊断（ConfigLoader 报的 schema/引用问题）不计入退出码，但会打印并写进证据。
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            string gameDir = ResolveGameDir(args);
            if (gameDir == null)
            {
                Console.Error.WriteLine("[事件自检] 找不到 game 目录（应含 Assets/Scripts 与 Assets/Config）。用 --game <路径> 指定。");
                return 2;
            }

            Console.WriteLine("[事件自检] game 目录：" + gameDir);
            CheckReport report = EventFrameworkChecks.RunAll(gameDir);
            Console.WriteLine("[事件自检] 配置来源：" + EventFrameworkChecks.ConfigSource);

            if (report.Failures.Count > 0)
            {
                Console.WriteLine("[事件自检] 失败 " + report.Failures.Count + " 项：");
                for (int i = 0; i < report.Failures.Count; i++)
                {
                    Console.WriteLine("  - " + report.Failures[i]);
                }
            }

            Console.WriteLine("[事件自检] 通过 " + report.PassedCount + " 项，失败 " + report.Failures.Count + " 项。");

            List<string> diagnostics = EventFrameworkChecks.LastConfigDiagnostics;
            Console.WriteLine("[事件自检] 上游配置诊断 " + diagnostics.Count + " 条（数据侧待收敛，不计入框架失败）：");
            for (int i = 0; i < diagnostics.Count && i < 10; i++) Console.WriteLine("  ! " + diagnostics[i]);
            if (diagnostics.Count > 10) Console.WriteLine("  ! …其余 " + (diagnostics.Count - 10) + " 条见证据文件");

            if (HasFlag(args, "--verbose"))
            {
                Console.WriteLine("[事件自检] 通过明细：");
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

        /// <summary>把用例结果落成 m1-events.json（Logs 是本地产物，不入库）。</summary>
        private static void WriteEvidence(string gameDir, CheckReport report)
        {
            try
            {
                string dir = Path.Combine(gameDir, "Logs");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                List<EventCaseRecord> cases = EventFrameworkChecks.LastCases;
                Dictionary<string, List<EventCaseRecord>> byEvent = new Dictionary<string, List<EventCaseRecord>>(StringComparer.Ordinal);
                List<EventCaseRecord> framework = new List<EventCaseRecord>();
                for (int i = 0; i < cases.Count; i++)
                {
                    EventCaseRecord c = cases[i];
                    if (Array.IndexOf(EventFrameworkChecks.ExpectedEvents, c.EventId) < 0)
                    {
                        framework.Add(c);
                        continue;
                    }
                    List<EventCaseRecord> list;
                    if (!byEvent.TryGetValue(c.EventId, out list))
                    {
                        list = new List<EventCaseRecord>();
                        byEvent[c.EventId] = list;
                    }
                    list.Add(c);
                }

                StringBuilder sb = new StringBuilder();
                sb.Append("{\n");
                sb.Append("  \"schemaVersion\": 1,\n");
                sb.Append("  \"generatedBy\": \"M1 Phase 6 事件框架 · 离线自检（dotnet，无编辑器）\",\n");
                sb.Append("  \"seed\": ").Append(EventFrameworkChecks.SeedUsed).Append(",\n");
                sb.Append("  \"configSource\": ").Append(Quote(EventFrameworkChecks.ConfigSource)).Append(",\n");
                sb.Append("  \"summary\": { \"checks\": ").Append(cases.Count)
                  .Append(", \"passed\": ").Append(report.PassedCount)
                  .Append(", \"failed\": ").Append(report.Failures.Count)
                  .Append(", \"upstreamConfigDiagnostics\": ").Append(EventFrameworkChecks.LastConfigDiagnostics.Count)
                  .Append(" },\n");

                sb.Append("  \"frameworkChecks\": [\n");
                for (int i = 0; i < framework.Count; i++)
                {
                    AppendCheck(sb, framework[i], "    ");
                    if (i < framework.Count - 1) sb.Append(",");
                    sb.Append("\n");
                }
                sb.Append("  ],\n");

                sb.Append("  \"events\": [\n");
                for (int i = 0; i < EventFrameworkChecks.ExpectedEvents.Length; i++)
                {
                    string id = EventFrameworkChecks.ExpectedEvents[i];
                    List<EventCaseRecord> list;
                    if (!byEvent.TryGetValue(id, out list)) list = new List<EventCaseRecord>();
                    string caseId;
                    if (!EventFrameworkChecks.AutomationCases.TryGetValue(id, out caseId)) caseId = "case_" + id.ToLowerInvariant();

                    int failed = 0;
                    for (int c = 0; c < list.Count; c++) if (!list[c].Passed) failed++;

                    sb.Append("    {\n");
                    sb.Append("      \"id\": ").Append(Quote(id)).Append(",\n");
                    sb.Append("      \"automationCaseId\": ").Append(Quote(caseId)).Append(",\n");
                    sb.Append("      \"result\": ").Append(failed == 0 && list.Count > 0 ? "\"pass\"" : "\"fail\"").Append(",\n");
                    sb.Append("      \"checks\": [\n");
                    for (int c = 0; c < list.Count; c++)
                    {
                        AppendCheck(sb, list[c], "        ");
                        if (c < list.Count - 1) sb.Append(",");
                        sb.Append("\n");
                    }
                    sb.Append("      ]\n");
                    sb.Append("    }");
                    if (i < EventFrameworkChecks.ExpectedEvents.Length - 1) sb.Append(",");
                    sb.Append("\n");
                }
                sb.Append("  ],\n");

                sb.Append("  \"upstreamConfigDiagnostics\": [\n");
                List<string> diagnostics = EventFrameworkChecks.LastConfigDiagnostics;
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

                File.WriteAllText(Path.Combine(dir, "m1-events.json"), sb.ToString(), new UTF8Encoding(false));
                Console.WriteLine("[事件自检] 证据写入 " + Path.Combine(dir, "m1-events.json"));
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("[事件自检] 写证据失败（不影响结果）：" + e.Message);
            }
        }

        private static void AppendCheck(StringBuilder sb, EventCaseRecord r, string indent)
        {
            sb.Append(indent).Append("{ \"name\": ").Append(Quote(r.Assertion))
              .Append(", \"result\": ").Append(r.Passed ? "\"pass\"" : "\"fail\"");
            if (!string.IsNullOrEmpty(r.Message))
                sb.Append(", \"message\": ").Append(Quote(r.Message));
            sb.Append(" }");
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