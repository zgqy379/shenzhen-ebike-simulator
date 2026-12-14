using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SZDQ.Config;
using SZDQ.Events;

namespace SZDQ.TriggerRulePatch
{
    /// <summary>
    /// 为 12 个事件生成机器可读的 `trigger.rule` 补丁（**不改数据会话的配置文件**）。
    ///
    /// 背景：`Config/Events/*.json` 的 `trigger.conditions` 是散文，事件框架暂用
    /// `M1TriggerTable` 兜底。本工具把内置映射导出成配置能直接吃的 `trigger.rule` 对象，
    /// 写到 `game/Tools/trigger-rule-patch/out/Events/`，由数据会话评审后复制回 `Config/Events/`。
    ///
    /// 用法：
    ///   dotnet run --project game/Tools/trigger-rule-patch/TriggerRulePatch.csproj
    ///   dotnet run --project game/Tools/trigger-rule-patch/TriggerRulePatch.csproj -- --game <game 目录>
    ///
    /// 退出码 0 = 12 个补丁全部能被 EventDefinition 解析为「配置来源」；1 = 有失败；2 = 找不到目录。
    /// </summary>
    public static class Program
    {
        private static readonly string[] Expected = { "T01", "T02", "T03", "T04", "R01", "R02", "R05", "R06", "W01", "A05", "F01", "F02" };

        public static int Main(string[] args)
        {
            string gameDir = ResolveGameDir(args);
            if (gameDir == null)
            {
                Console.Error.WriteLine("[trigger.rule 补丁] 找不到 game 目录。用 --game <路径> 指定。");
                return 2;
            }

            string configRoot = ResolveConfigRoot(gameDir);
            if (configRoot == null)
            {
                Console.Error.WriteLine("[trigger.rule 补丁] 找不到 Config/Events（真实配置或 fixtures）。");
                return 2;
            }
            Console.WriteLine("[trigger.rule 补丁] game：" + gameDir);
            Console.WriteLine("[trigger.rule 补丁] 配置：" + configRoot);

            string outDir = Path.Combine(gameDir, "Tools", "trigger-rule-patch", "out", "Events");
            if (!Directory.Exists(outDir)) Directory.CreateDirectory(outDir);

            List<string> reportItems = new List<string>();
            bool ok = true;
            int patched = 0;

            for (int i = 0; i < Expected.Length; i++)
            {
                string id = Expected[i];
                string sourcePath = Path.Combine(configRoot, "Events", id + ".json");
                if (!File.Exists(sourcePath))
                {
                    Console.WriteLine("  - " + id + "：缺文件 " + sourcePath);
                    ok = false;
                    continue;
                }

                JsonValue root;
                string error;
                if (!Json.TryParse(File.ReadAllText(sourcePath), out root, out error) || root == null)
                {
                    Console.WriteLine("  - " + id + "：解析失败 " + error);
                    ok = false;
                    continue;
                }

                EventTriggerRule rule = M1TriggerTable.Get(id);
                if (rule == null)
                {
                    Console.WriteLine("  - " + id + "：内置表没有映射");
                    ok = false;
                    continue;
                }

                JsonValue trigger = root["trigger"];
                if (trigger == null || trigger.Kind != JsonKind.Object)
                {
                    trigger = JsonValue.NewObject();
                    root.Set("trigger", trigger);
                }
                trigger.Set("rule", Serialize(rule));

                string patchedText = Pretty(root, 0);
                string targetPath = Path.Combine(outDir, id + ".json");
                File.WriteAllText(targetPath, patchedText + "\n", new UTF8Encoding(false));

                // 回读补丁，按事件定义解析，确认来源是配置而不是内置兜底。
                JsonValue reread;
                string rereadError;
                bool parseOk = Json.TryParse(patchedText, out reread, out rereadError) && reread != null;
                bool configDriven = false;
                string kind = rule.Kind.ToString();
                if (parseOk)
                {
                    ConfigDocument doc = new ConfigDocument();
                    doc.Id = id;
                    doc.Root = reread;
                    List<string> parseErrors;
                    TriggerRuleRef source;
                    EventDefinition def = EventDefinition.Parse(doc, out parseErrors, out source);
                    configDriven = def != null && def.Trigger != null && source == TriggerRuleRef.Config;
                    if (!configDriven && parseErrors.Count > 0)
                    {
                        Console.WriteLine("  - " + id + "：补丁解析失败 " + string.Join("；", parseErrors.ToArray()));
                    }
                }
                else
                {
                    Console.WriteLine("  - " + id + "：补丁回读失败 " + rereadError);
                }

                if (configDriven) patched++;
                else ok = false;

                reportItems.Add("    { \"id\": " + Quote(id) + ", \"kind\": " + Quote(kind)
                    + ", \"signals\": " + SignalList(rule) + ", \"configDriven\": "
                    + (configDriven ? "true" : "false") + ", \"file\": " + Quote("out/Events/" + id + ".json") + " }");
                Console.WriteLine("  + " + id + "：" + kind + "，配置来源 " + (configDriven ? "是" : "否"));
            }

            string report = "{\n"
                + "  \"schemaVersion\": 1,\n"
                + "  \"generatedBy\": \"M1 事件框架 · trigger.rule 补丁生成（2026-12-14）\",\n"
                + "  \"note\": \"补丁文件不是运行时配置：评审通过后复制到 game/Assets/Config/Events/ 对应文件，再跑事件自检。\",\n"
                + "  \"sourceConfig\": " + Quote(configRoot) + ",\n"
                + "  \"summary\": { \"expected\": " + Expected.Length + ", \"patched\": " + patched
                + ", \"allConfigDriven\": " + (patched == Expected.Length ? "true" : "false") + " },\n"
                + "  \"events\": [\n" + string.Join(",\n", reportItems.ToArray()) + "\n  ]\n}\n";
            File.WriteAllText(Path.Combine(gameDir, "Tools", "trigger-rule-patch", "out", "patch-report.json"),
                report, new UTF8Encoding(false));

            Console.WriteLine("[trigger.rule 补丁] 已生成 " + patched + " / " + Expected.Length + " 个；报告：Tools/trigger-rule-patch/out/patch-report.json");
            return ok && patched == Expected.Length ? 0 : 1;
        }

        private static JsonValue Serialize(EventTriggerRule rule)
        {
            JsonValue node = JsonValue.NewObject();
            node.Set("kind", JsonValue.String(KindName(rule.Kind)));
            if (rule.Segments != null && rule.Segments.Length > 0)
            {
                JsonValue segments = JsonValue.NewArray();
                for (int i = 0; i < rule.Segments.Length; i++) segments.Add(JsonValue.String(rule.Segments[i]));
                node.Set("segments", segments);
            }
            if (!float.IsNegativeInfinity(rule.MinDistanceM) && !float.IsPositiveInfinity(rule.MaxDistanceM))
            {
                JsonValue distance = JsonValue.NewArray();
                distance.Add(JsonValue.Number(rule.MinDistanceM));
                distance.Add(JsonValue.Number(rule.MaxDistanceM));
                node.Set("distanceM", distance);
            }
            if (rule.Kind == TriggerKind.Signal && rule.Signals != null && rule.Signals.Length > 0)
            {
                JsonValue signals = JsonValue.NewArray();
                for (int i = 0; i < rule.Signals.Length; i++) signals.Add(JsonValue.String(SignalName(rule.Signals[i])));
                node.Set("signals", signals);
            }
            if (rule.Kind == TriggerKind.TimeWindow)
            {
                JsonValue window = JsonValue.NewObject();
                window.Set("fromMinutes", JsonValue.Number(rule.FromMinutes));
                window.Set("toMinutes", JsonValue.Number(rule.ToMinutes));
                node.Set("timeWindow", window);
            }
            if (rule.RequireWeather) node.Set("weather", JsonValue.String(WeatherName(rule.Weather)));
            if (rule.Kind == TriggerKind.Violation)
            {
                node.Set("minViolationSeconds", JsonValue.Number(rule.MinViolationSeconds));
                node.Set("requireAnyViolation", JsonValue.Bool(rule.RequireAnyViolation));
            }
            if (rule.RequireStoppedAtLine) node.Set("requireStoppedAtLine", JsonValue.Bool(true));
            if (rule.MinQueueAhead > 0) node.Set("minQueueAhead", JsonValue.Number(rule.MinQueueAhead));
            if (rule.ForbidDangerActive) node.Set("forbidDangerActive", JsonValue.Bool(true));
            if (rule.Kind == TriggerKind.Random) node.Set("randomChancePerSecond", JsonValue.Number(rule.RandomChancePerSecond));
            return node;
        }

        private static string KindName(TriggerKind kind)
        {
            if (kind == TriggerKind.Signal) return "signal";
            if (kind == TriggerKind.TimeWindow) return "timeWindow";
            if (kind == TriggerKind.Violation) return "violation";
            return "random";
        }

        private static string SignalName(EventSignalKind kind)
        {
            switch (kind)
            {
                case EventSignalKind.RiderPass: return "riderPass";
                case EventSignalKind.JunctionGreen: return "junctionGreen";
                case EventSignalKind.HeadOn: return "headOn";
                case EventSignalKind.ParkedBlock: return "parkedBlock";
                case EventSignalKind.PoliceStop: return "policeStop";
                case EventSignalKind.WrongLane: return "wrongLane";
                case EventSignalKind.ReverseFined: return "reverseFined";
                case EventSignalKind.RainSurge: return "rainSurge";
                case EventSignalKind.PuddleSplash: return "puddleSplash";
            }
            return "unknown";
        }

        private static string WeatherName(WeatherKind kind)
        {
            if (kind == WeatherKind.LightRain) return "light_rain";
            if (kind == WeatherKind.HeavyRain) return "heavy_rain";
            return "clear";
        }

        private static string SignalList(EventTriggerRule rule)
        {
            if (rule.Signals == null || rule.Signals.Length == 0) return "[]";
            JsonValue array = JsonValue.NewArray();
            for (int i = 0; i < rule.Signals.Length; i++) array.Add(JsonValue.String(SignalName(rule.Signals[i])));
            return array.ToJson();
        }

        /// <summary>两空格缩进的 JSON 输出（补丁要给人评审，不用压缩格式）。</summary>
        private static string Pretty(JsonValue node, int indent)
        {
            string pad = new string(' ', indent);
            string childPad = new string(' ', indent + 2);
            if (node == null) return "null";
            if (node.Kind == JsonKind.Object)
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("{\n");
                for (int i = 0; i < node.Members.Count; i++)
                {
                    KeyValuePair<string, JsonValue> member = node.Members[i];
                    sb.Append(childPad).Append(Quote(member.Key)).Append(": ").Append(Pretty(member.Value, indent + 2));
                    if (i < node.Members.Count - 1) sb.Append(",");
                    sb.Append("\n");
                }
                sb.Append(pad).Append("}");
                return sb.ToString();
            }
            if (node.Kind == JsonKind.Array)
            {
                if (node.Count == 0) return "[]";
                StringBuilder sb = new StringBuilder();
                sb.Append("[\n");
                for (int i = 0; i < node.Count; i++)
                {
                    sb.Append(childPad).Append(Pretty(node[i], indent + 2));
                    if (i < node.Count - 1) sb.Append(",");
                    sb.Append("\n");
                }
                sb.Append(pad).Append("]");
                return sb.ToString();
            }
            return node.ToJson();
        }

        private static string Quote(string value)
        {
            if (value == null) return "null";
            JsonValue node = JsonValue.String(value);
            return node.ToJson();
        }

        private static string ResolveConfigRoot(string gameDir)
        {
            string real = Path.Combine(gameDir, "Assets", "Config");
            if (Directory.Exists(Path.Combine(real, "Events"))) return real;
            string shared = Path.Combine(gameDir, "Tools", "events-selftest", "fixtures", "Config");
            if (Directory.Exists(Path.Combine(shared, "Events"))) return shared;
            return null;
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