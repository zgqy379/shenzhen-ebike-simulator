using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SZDQ.Tests.Shared;

namespace SZDQ.AgentsSelfCheck
{
    /// <summary>
    /// M1 Phase 5 Agent 框架离线自检入口（不开编辑器、无许可）。
    ///
    /// 用法：
    ///   dotnet run --project game/Tools/agents-selftest/AgentsSelfCheck.csproj
    ///   dotnet run --project game/Tools/agents-selftest/AgentsSelfCheck.csproj -- --game &lt;game 目录&gt; --verbose
    ///
    /// 退出码 0 = 断言全过；1 = 有失败项；2 = 找不到工程目录。
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            string gameDir = ResolveGameDir(args);
            if (gameDir == null)
            {
                Console.Error.WriteLine("[Agent 自检] 找不到 game 目录（应含 Assets/Scripts 与 Assets/Config）。用 --game <路径> 指定。");
                return 2;
            }

            Console.WriteLine("[Agent 自检] game 目录：" + gameDir);
            CheckReport report = AgentFrameworkChecks.RunAll(gameDir);
            Console.WriteLine("[Agent 自检] 配置来源：" + AgentFrameworkChecks.ConfigSource);

            if (report.Failures.Count > 0)
            {
                Console.WriteLine("[Agent 自检] 失败 " + report.Failures.Count + " 项：");
                for (int i = 0; i < report.Failures.Count; i++) Console.WriteLine("  - " + report.Failures[i]);
            }

            List<string> diagnostics = AgentFrameworkChecks.LastConfigDiagnostics;
            Console.WriteLine("[Agent 自检] 通过 " + report.PassedCount + " 项，失败 " + report.Failures.Count + " 项。");
            Console.WriteLine("[Agent 自检] 上游配置诊断 " + diagnostics.Count + " 条（数据侧待收敛，不计入框架失败）。");

            if (HasFlag(args, "--verbose"))
            {
                Console.WriteLine("[Agent 自检] 通过明细：");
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

                List<AgentCaseRecord> cases = AgentFrameworkChecks.LastCases;
                Dictionary<string, List<AgentCaseRecord>> byScope = new Dictionary<string, List<AgentCaseRecord>>(StringComparer.Ordinal);
                List<string> order = new List<string>();
                for (int i = 0; i < cases.Count; i++)
                {
                    AgentCaseRecord c = cases[i];
                    List<AgentCaseRecord> list;
                    if (!byScope.TryGetValue(c.Scope, out list))
                    {
                        list = new List<AgentCaseRecord>();
                        byScope[c.Scope] = list;
                        order.Add(c.Scope);
                    }
                    list.Add(c);
                }

                StringBuilder sb = new StringBuilder();
                sb.Append("{\n");
                sb.Append("  \"schemaVersion\": 1,\n");
                sb.Append("  \"generatedBy\": \"M1 Phase 5 Agent 框架 · 离线自检（dotnet，无编辑器）\",\n");
                sb.Append("  \"seed\": ").Append(AgentFrameworkChecks.SeedUsed).Append(",\n");
                sb.Append("  \"configSource\": ").Append(Quote(AgentFrameworkChecks.ConfigSource)).Append(",\n");
                sb.Append("  \"summary\": { \"checks\": ").Append(cases.Count)
                  .Append(", \"passed\": ").Append(report.PassedCount)
                  .Append(", \"failed\": ").Append(report.Failures.Count)
                  .Append(", \"upstreamConfigDiagnostics\": ").Append(AgentFrameworkChecks.LastConfigDiagnostics.Count)
                  .Append(" },\n");

                sb.Append("  \"checks\": [\n");
                for (int i = 0; i < order.Count; i++)
                {
                    string scope = order[i];
                    List<AgentCaseRecord> list = byScope[scope];
                    int failed = 0;
                    for (int c = 0; c < list.Count; c++) if (!list[c].Passed) failed++;
                    sb.Append("    { \"scope\": ").Append(Quote(scope)).Append(", \"result\": ")
                      .Append(failed == 0 ? "\"pass\"" : "\"fail\"").Append(", \"cases\": [\n");
                    for (int c = 0; c < list.Count; c++)
                    {
                        AgentCaseRecord r = list[c];
                        sb.Append("      { \"name\": ").Append(Quote(r.Assertion))
                          .Append(", \"result\": ").Append(r.Passed ? "\"pass\"" : "\"fail\"");
                        if (!string.IsNullOrEmpty(r.Message)) sb.Append(", \"message\": ").Append(Quote(r.Message));
                        sb.Append(" }");
                        if (c < list.Count - 1) sb.Append(",");
                        sb.Append("\n");
                    }
                    sb.Append("    ] }");
                    if (i < order.Count - 1) sb.Append(",");
                    sb.Append("\n");
                }
                sb.Append("  ],\n");

                sb.Append("  \"stats\": ").Append(string.IsNullOrEmpty(AgentFrameworkChecks.StatsJson)
                    ? "null" : AgentFrameworkChecks.StatsJson).Append(",\n");

                sb.Append("  \"upstreamConfigDiagnostics\": [\n");
                List<string> diagnostics = AgentFrameworkChecks.LastConfigDiagnostics;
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

                File.WriteAllText(Path.Combine(dir, "m1-agents.json"), sb.ToString(), new UTF8Encoding(false));
                Console.WriteLine("[Agent 自检] 证据写入 " + Path.Combine(dir, "m1-agents.json"));
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("[Agent 自检] 写证据失败（不影响结果）：" + e.Message);
            }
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