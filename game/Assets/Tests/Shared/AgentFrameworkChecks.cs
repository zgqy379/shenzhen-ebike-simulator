using System;
using System.Collections.Generic;
using System.IO;
using SZDQ.Agents;
using SZDQ.Config;
using SZDQ.Core;
using SZDQ.Events;

namespace SZDQ.Tests.Shared
{
    /// <summary>一条 Agent 自检用例结果。</summary>
    public sealed class AgentCaseRecord
    {
        public string Scope;
        public string Assertion;
        public bool Passed;
        public string Message;
    }

    /// <summary>
    /// M1 Phase 5 Agent 框架离线自检（纯 C#，与 EditMode 单测共用）。
    ///
    /// 覆盖（需求 8.1–8.5、13.3 验收·生态）：
    ///   1. 4 棵行为树可装载、节点类型合法、无解析错误；
    ///   2. 四类 Agent 的关键行为分支按配置选对动作（骑手 7 条 / 电动车 5 条 / 机动车 5 条 / 行人 5 条）；
    ///   3. 速度参数与需求锚点一致（骑手 25–45、电动车 15–25、机动车 30–60、行人 1.2–1.5 m/s）；
    ///   4. 调度器：S3 时段系数、同屏预算 250、分类型上限、分频 60/15/5、视野外回收；
    ///   5. 信号联动事件框架：骑手掠过 → T01、对向电动车 → T03、违停 → T04；
    ///   6. 行为采集器：序列、连续重复 ≤3、卡死 0、骑手违规可统计。
    /// </summary>
    public static class AgentFrameworkChecks
    {
        public static readonly string[] ExpectedTypes = { "courier", "ebike", "car", "pedestrian" };

        public static List<AgentCaseRecord> LastCases = new List<AgentCaseRecord>();
        public static List<string> LastConfigDiagnostics = new List<string>();
        public static string ConfigSource = string.Empty;
        public static string StatsJson = string.Empty;
        public static int SeedUsed = 20261214;

        private sealed class SignalRelay : IAgentSignalSink
        {
            public EventDirectorCore Director;
            public readonly List<AgentSignalKind> Seen = new List<AgentSignalKind>();

            public void Report(AgentSignalKind kind, string agentId, string detail)
            {
                Seen.Add(kind);
                if (Director == null) return;
                if (kind == AgentSignalKind.RiderPass) Director.PushSignal(EventSignalKind.RiderPass);
                else if (kind == AgentSignalKind.HeadOn) Director.PushSignal(EventSignalKind.HeadOn);
                else if (kind == AgentSignalKind.ParkedBlock) Director.PushSignal(EventSignalKind.ParkedBlock);
            }
        }

        public static CheckReport RunAll(string gameDir, int seed = 20261214)
        {
            CheckReport report = new CheckReport();
            LastCases = new List<AgentCaseRecord>();
            SeedUsed = seed;

            string configRoot = ResolveConfigRoot(gameDir);
            ConfigSource = configRoot ?? string.Empty;
            if (configRoot == null)
            {
                Check(report, "config", "resolve", false, "找不到 Config（真实配置或 fixtures 都没有）");
                return report;
            }
            Check(report, "config", "found", true, configRoot);

            ConfigCatalog config = ConfigLoader.Load(configRoot);
            LastConfigDiagnostics = new List<string>(config.Errors);
            EventCatalog events = EventCatalog.Build(config);

            AgentScheduler scheduler = new AgentScheduler(config, null, seed, "high");
            Check(report, "scheduler", "no_errors", scheduler.Errors.Count == 0, Join(scheduler.Errors));
            Check(report, "scheduler", "budget_250", scheduler.OnScreenBudget == 250, "预算 " + scheduler.OnScreenBudget);
            Check(report, "scheduler", "freq_60_15_5", scheduler.UpdateFrequencyNear == 60
                && scheduler.UpdateFrequencyFar == 15 && scheduler.UpdateFrequencyFarther == 5,
                "分频 " + scheduler.UpdateFrequencyNear + "/" + scheduler.UpdateFrequencyFar + "/" + scheduler.UpdateFrequencyFarther);

            for (int i = 0; i < ExpectedTypes.Length; i++)
            {
                string type = ExpectedTypes[i];
                AgentProfile profile = scheduler.ProfileOf(type);
                Check(report, type, "profile", profile != null, "缺 agent_params 类型");
                JsonValue root = scheduler.BtRootOf(type);
                Check(report, type, "bt_root", root != null, "缺行为树 root");
                if (root == null) continue;

                List<string> errors;
                BehaviorTreeLoader.Load(type, root, new M1AgentActions(), out errors);
                Check(report, type, "bt_parse", errors.Count == 0, Join(errors));
                Dictionary<string, int> nodes = new Dictionary<string, int>(StringComparer.Ordinal);
                CountNodes(root, nodes);
                Check(report, type, "bt_has_selector", nodes.ContainsKey("Selector"), "缺 Selector");
                Check(report, type, "bt_has_action", nodes.ContainsKey("Action"), "缺 Action");
                Check(report, type, "bt_has_condition", nodes.ContainsKey("Condition"), "缺 Condition");
                Check(report, type, "bt_size>=10", NodeTotal(nodes) >= 10, "节点数 " + NodeTotal(nodes));
            }

            CheckProfiles(report, scheduler);
            CheckBehaviors(report, scheduler, seed);
            CheckSchedulerRuntime(report, scheduler, seed);
            CheckSignalIntegration(report, config, events, seed);
            CheckStats(report, scheduler, seed);

            return report;
        }

        private static string ResolveConfigRoot(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir)) return null;
            string real = Path.Combine(gameDir, "Assets", "Config");
            if (Directory.Exists(Path.Combine(real, "AI"))) return real;
            string shared = Path.Combine(gameDir, "Tools", "events-selftest", "fixtures", "Config");
            if (Directory.Exists(Path.Combine(shared, "AI"))) return shared;
            string own = Path.Combine(gameDir, "Tools", "agents-selftest", "fixtures", "Config");
            if (Directory.Exists(Path.Combine(own, "AI"))) return own;
            return null;
        }

        private static void CountNodes(JsonValue node, Dictionary<string, int> counts)
        {
            if (node == null || node.Kind != JsonKind.Object) return;
            string type = node.StringOr("type", null);
            if (!string.IsNullOrEmpty(type))
            {
                int n;
                counts.TryGetValue(type, out n);
                counts[type] = n + 1;
            }
            JsonValue children = node["children"];
            for (int i = 0; i < (children == null ? 0 : children.Count); i++) CountNodes(children[i], counts);
        }

        private static int NodeTotal(Dictionary<string, int> counts)
        {
            int total = 0;
            foreach (KeyValuePair<string, int> pair in counts) total += pair.Value;
            return total;
        }

        private static void CheckProfiles(CheckReport report, AgentScheduler scheduler)
        {
            ExpectSpeed(report, scheduler, "courier", 25, 45);
            ExpectSpeed(report, scheduler, "ebike", 15, 25);
            ExpectSpeed(report, scheduler, "car", 30, 60);
            ExpectSpeed(report, scheduler, "pedestrian", 1.2 * 3.6, 1.5 * 3.6);

            Check(report, "courier", "cap_high_40", scheduler.OnScreenCapOf("courier") == 40,
                "上限 " + scheduler.OnScreenCapOf("courier"));
        }

        private static void ExpectSpeed(CheckReport report, AgentScheduler scheduler, string type, double min, double max)
        {
            AgentProfile profile = scheduler.ProfileOf(type);
            if (profile == null)
            {
                Check(report, type, "speed_anchor", false, "缺 profile");
                return;
            }
            bool ok = Math.Abs(profile.SpeedMin - min) < 0.01 && Math.Abs(profile.SpeedMax - max) < 0.01;
            Check(report, type, "speed_anchor", ok,
                "速度 " + profile.SpeedMin + "–" + profile.SpeedMax + "，期望 " + min + "–" + max);
        }

        private static void CheckBehaviors(CheckReport report, AgentScheduler scheduler, int seed)
        {
            // 骑手：7 条分支
            ExpectAction(report, scheduler, "courier", "default_cruise", null, "CruiseAlongSpline");
            ExpectAction(report, scheduler, "courier", "orderCountdown<8_cut", new Dictionary<string, BbValue>
            {
                { "orderCountdown", BbValue.Num(5) }
            }, "CutQueue");
            ExpectAction(report, scheduler, "courier", "red_queue", new Dictionary<string, BbValue>
            {
                { "signalState", BbValue.Str("red") }
            }, "QueueAtStopLine");
            ExpectAction(report, scheduler, "courier", "green_offset_sprint", new Dictionary<string, BbValue>
            {
                { "signalState", BbValue.Str("green") },
                { "startOffsetSeconds", BbValue.Num(0.5) }
            }, "SprintStart");
            ExpectAction(report, scheduler, "courier", "obstacle_follow", new Dictionary<string, BbValue>
            {
                { "obstacleAhead", BbValue.Num(1) }
            }, "FollowWithSafeDistance");
            ExpectAction(report, scheduler, "courier", "player_violating_honk", new Dictionary<string, BbValue>
            {
                { "playerViolating", BbValue.Flag(true) }
            }, "HonkAndEducate");
            ExpectAction(report, scheduler, "courier", "no_food_rest", new Dictionary<string, BbValue>
            {
                { "hasFood", BbValue.Flag(false) }
            }, "RestAndEat");

            // 电动车：5 条
            ExpectAction(report, scheduler, "ebike", "default_cruise", null, "CruiseAlongSpline");
            ExpectAction(report, scheduler, "ebike", "red_queue", new Dictionary<string, BbValue>
            {
                { "signalState", BbValue.Str("red") }
            }, "QueueAtStopLine");
            ExpectAction(report, scheduler, "ebike", "green_offset_sprint", new Dictionary<string, BbValue>
            {
                { "signalState", BbValue.Str("green") },
                { "startOffsetSeconds", BbValue.Num(0.5) }
            }, "SprintStart");
            ExpectAction(report, scheduler, "ebike", "overtake_space", new Dictionary<string, BbValue>
            {
                { "overtakeSpace", BbValue.Num(5) }
            }, "OvertakeWithLateralOffset");
            ExpectAction(report, scheduler, "ebike", "player_violating_honk", new Dictionary<string, BbValue>
            {
                { "playerViolating", BbValue.Flag(true) }
            }, "HonkAndEducate");

            // 机动车：5 条
            ExpectAction(report, scheduler, "car", "default_cruise", null, "CruiseAlongSpline");
            ExpectAction(report, scheduler, "car", "bus_stop", new Dictionary<string, BbValue>
            {
                { "isBus", BbValue.Flag(true) },
                { "busStopAhead", BbValue.Flag(true) }
            }, "PullIntoBusStop");
            ExpectAction(report, scheduler, "car", "parking_stop", new Dictionary<string, BbValue>
            {
                { "parkingTimer", BbValue.Num(20) }
            }, "StopAndMaybeOpenDoor");
            ExpectAction(report, scheduler, "car", "player_close_open_door", new Dictionary<string, BbValue>
            {
                { "playerLateralDistance", BbValue.Num(1.0) }
            }, "MaybeOpenDoor");
            ExpectAction(report, scheduler, "car", "player_violating_honk", new Dictionary<string, BbValue>
            {
                { "playerViolating", BbValue.Flag(true) }
            }, "HonkAndEducate");

            // 行人：5 条
            ExpectAction(report, scheduler, "pedestrian", "default_walk", null, "WalkOnSidewalk");
            ExpectAction(report, scheduler, "pedestrian", "umbrella", new Dictionary<string, BbValue>
            {
                { "umbrella", BbValue.Flag(true) }
            }, "WalkWithUmbrella");
            ExpectAction(report, scheduler, "pedestrian", "red_wait", new Dictionary<string, BbValue>
            {
                { "signalState", BbValue.Str("red") },
                { "crossChance", BbValue.Num(0.5) }
            }, "WaitAtCrosswalk");
            ExpectAction(report, scheduler, "pedestrian", "green_cross", new Dictionary<string, BbValue>
            {
                { "signalState", BbValue.Str("green") },
                { "crossChance", BbValue.Num(0.5) }
            }, "CrossStreet");
            ExpectAction(report, scheduler, "pedestrian", "ghost_warning", new Dictionary<string, BbValue>
            {
                { "ghostWarning", BbValue.Flag(true) }
            }, "PeekFromBetweenCars");

            // 移动：速度在锚点内、里程随 Tick 前进
            CheckMovement(report, scheduler, "courier", seed);
            CheckMovement(report, scheduler, "pedestrian", seed);
        }

        private static DrivenAgent NewAgent(AgentScheduler scheduler, string type, int seed)
        {
            AgentWorldState world = new AgentWorldState();
            world.PlayerX = 0;
            world.PlayerSpeedKmh = 12;
            world.PlayerLaneOffset = 0;
            world.SignalState = "green";
            JsonValue root = scheduler.BtRootOf(type);
            List<string> errors;
            DrivenAgent agent = M1AgentFactory.Create(scheduler.ProfileOf(type), root, new M1AgentActions(),
                new SeededRng(seed), world, out errors);
            // 默认让「巡航」分支成立，便于逐条覆盖其它分支
            agent.Board.SetNumber("startOffsetSeconds", 2.0);
            agent.Board.SetBool("hasFood", true);
            agent.Board.SetNumber("orderCountdown", 300);
            agent.Board.SetNumber("obstacleAhead", 0);
            agent.Board.SetBool("playerViolating", false);
            agent.Board.SetBool("isBus", false);
            agent.Board.SetBool("busStopAhead", false);
            agent.Board.SetNumber("parkingTimer", 0);
            agent.Board.SetNumber("playerLateralDistance", 99);
            agent.Board.SetBool("umbrella", false);
            agent.Board.SetNumber("crossChance", 0);
            agent.Board.SetBool("ghostWarning", false);
            agent.Board.SetNumber("overtakeSpace", 0);
            agent.Board.SetText("signalState", "green");
            agent.LaneOffset = type == "car" ? 3.5f : type == "pedestrian" ? 5.0f : 0f;
            agent.World = world;
            return agent;
        }

        private static void ExpectAction(CheckReport report, AgentScheduler scheduler, string type,
            string caseName, Dictionary<string, BbValue> overrides, string expected)
        {
            DrivenAgent agent = NewAgent(scheduler, type, 20261214);
            if (overrides != null)
            {
                foreach (KeyValuePair<string, BbValue> pair in overrides)
                {
                    agent.Board.Set(pair.Key, pair.Value);
                    if (pair.Key == "signalState" && pair.Value.Kind == BbKind.Text)
                        agent.World.SignalState = pair.Value.Text;
                    if (pair.Key == "playerViolating" && pair.Value.Kind == BbKind.Bool)
                        agent.World.PlayerViolating = pair.Value.Bool;
                    if (pair.Key == "obstacleAhead" && pair.Value.Kind == BbKind.Number)
                        agent.World.ObstacleAhead = pair.Value.Number > 0;
                    if (pair.Key == "playerLateralDistance" && pair.Value.Kind == BbKind.Number)
                        agent.LaneOffset = (float)pair.Value.Number;
                }
            }
            agent.Board.SetNumber("playerLateralDistance", Math.Abs(agent.LaneOffset - agent.World.PlayerLaneOffset));
            agent.Tick(0.1f);
            Check(report, type, caseName, agent.LastAction == expected,
                "动作 " + agent.LastAction + "，期望 " + expected);
        }

        private static void CheckMovement(CheckReport report, AgentScheduler scheduler, string type, int seed)
        {
            DrivenAgent agent = NewAgent(scheduler, type, seed);
            agent.X = 0;
            agent.Tick(1.0f);
            double expectedMin = type == "pedestrian" ? 1.2 * 3.6 : 0;
            double expectedMax = type == "pedestrian" ? 1.5 * 3.6
                : agent.CruiseMaxKmh;
            bool speedOk = agent.SpeedKmh >= expectedMin - 0.01 && agent.SpeedKmh <= expectedMax + 0.01;
            Check(report, type, "movement_speed", speedOk,
                "速度 " + Math.Round(agent.SpeedKmh, 2) + " 不在 " + Math.Round(expectedMin, 2) + "–" + Math.Round(expectedMax, 2));
            Check(report, type, "movement_advances", agent.X > 0.01f, "1 s 后里程未前进：" + agent.X);
        }

        private static void CheckSchedulerRuntime(CheckReport report, AgentScheduler scheduler, int seed)
        {
            AgentScheduler sim = new AgentScheduler(LoadCatalog(scheduler), null, seed, "high");
            AgentWorldState world = new AgentWorldState();
            world.PlayerX = 0;
            world.PlayerSpeedKmh = 12;
            world.PlayerLaneOffset = 0;
            world.SignalState = "green";
            sim.ClockMinutes = 18 * 60;

            Check(report, "scheduler", "time_factor_peak", Math.Abs(sim.TimeFactor() - 1.0) < 1e-9,
                "18:00 系数 " + sim.TimeFactor());
            sim.ClockMinutes = 22 * 60;
            Check(report, "scheduler", "time_factor_2200", Math.Abs(sim.TimeFactor() - 0.4) < 1e-9,
                "22:00 系数 " + sim.TimeFactor());
            sim.ClockMinutes = 18 * 60;

            for (int i = 0; i < 600; i++) sim.Update(0.1f, world);
            Check(report, "scheduler", "spawns", sim.TotalSpawned > 0, "60 s 没有生成 Agent");
            Check(report, "scheduler", "budget", sim.Agents.Count <= sim.OnScreenBudget,
                "同屏 " + sim.Agents.Count + " > 预算 " + sim.OnScreenBudget);
            for (int i = 0; i < ExpectedTypes.Length; i++)
            {
                string type = ExpectedTypes[i];
                int count = 0;
                for (int a = 0; a < sim.Agents.Count; a++) if (sim.Agents[a].TypeId == type) count++;
                Check(report, "scheduler", "cap_" + type, count <= sim.OnScreenCapOf(type),
                    type + " 同屏 " + count + " > 上限 " + sim.OnScreenCapOf(type));
            }
            Check(report, "scheduler", "ticks", sim.TickedThisFrame > 0, "没有任何 Agent 被 Tick");

            world.PlayerX = 2000;
            sim.Update(0.1f, world);
            Check(report, "scheduler", "recycle", sim.RecycleCount > 0, "视线外没有回收：" + sim.RecycleCount);
        }

        private static ConfigCatalog LoadCatalog(AgentScheduler scheduler)
        {
            // 复用调度器加载的同一份配置：从 ConfigSource 重新读（保持只读、互不影响）。
            return ConfigLoader.Load(SchedulerCatalogRoot(scheduler));
        }

        private static string SchedulerCatalogRoot(AgentScheduler scheduler)
        {
            return ConfigSource;
        }

        private static void CheckSignalIntegration(CheckReport report, ConfigCatalog config, EventCatalog events, int seed)
        {
            // 骑手掠过 → T01
            SignalRelay relay1 = new SignalRelay();
            EventDirectorCore d1 = new EventDirectorCore(events.Subset("T01"), seed);
            relay1.Director = d1;
            AgentScheduler s1 = new AgentScheduler(config, relay1, seed, "high");
            DrivenAgent runner = s1.SpawnNow("courier", -30f, 0f, 1);
            if (runner != null)
            {
                runner.Board.SetBool("hasFood", true);
                runner.Board.SetNumber("orderCountdown", 300);
                runner.Board.SetNumber("startOffsetSeconds", 2.0);
            }
            RideState ride1 = Ride("T01");
            for (int i = 0; i < 200; i++)
            {
                s1.Update(0.05f, World());
                d1.Update(0.05, ride1);
            }
            Check(report, "sig_T01", "rider_pass_reported", relay1.Seen.Contains(AgentSignalKind.RiderPass),
                "没有 RiderPass 信号（已见 " + Describe(relay1.Seen) + "；" + DescribeAgents(s1, "courier")
                + "；runner " + DescribeOne(runner) + "）");
            Check(report, "sig_T01", "event_triggered", CountEvent(d1, "T01") > 0, "T01 未触发");

            // 对向电动车 → T03
            SignalRelay relay3 = new SignalRelay();
            EventDirectorCore d3 = new EventDirectorCore(events.Subset("T03"), seed);
            relay3.Director = d3;
            AgentScheduler s3 = new AgentScheduler(config, relay3, seed, "high");
            DrivenAgent oncoming = s3.SpawnNow("ebike", 60f, 0f, -1);
            if (oncoming != null)
            {
                oncoming.Board.SetNumber("startOffsetSeconds", 0.5);
                oncoming.Board.SetText("signalState", "green");
            }
            RideState ride3 = Ride("T03");
            for (int i = 0; i < 200; i++)
            {
                s3.Update(0.05f, World());
                d3.Update(0.05, ride3);
            }
            Check(report, "sig_T03", "head_on_reported", relay3.Seen.Contains(AgentSignalKind.HeadOn),
                "没有 HeadOn 信号（已见 " + Describe(relay3.Seen) + "；" + DescribeAgents(s3, "ebike")
                + "；oncoming " + DescribeOne(oncoming) + "）");
            Check(report, "sig_T03", "event_triggered", CountEvent(d3, "T03") > 0, "T03 未触发");

            // 违停 → T04
            SignalRelay relay4 = new SignalRelay();
            EventDirectorCore d4 = new EventDirectorCore(events.Subset("T04"), seed);
            relay4.Director = d4;
            AgentScheduler s4 = new AgentScheduler(config, relay4, seed, "high");
            DrivenAgent parked = s4.SpawnNow("car", 60f, 3.5f, 1);
            if (parked != null)
            {
                parked.Board.SetNumber("parkingTimer", 20);
                parked.Board.SetBool("isBus", false);
            }
            RideState ride4 = Ride("T04");
            for (int i = 0; i < 40; i++)
            {
                s4.Update(0.05f, World());
                d4.Update(0.05, ride4);
            }
            Check(report, "sig_T04", "parked_reported", relay4.Seen.Contains(AgentSignalKind.ParkedBlock),
                "没有 ParkedBlock 信号（已见 " + Describe(relay4.Seen) + "）");
            Check(report, "sig_T04", "event_triggered", CountEvent(d4, "T04") > 0, "T04 未触发");
        }

        private static void CheckStats(CheckReport report, AgentScheduler scheduler, int seed)
        {
            AgentScheduler sim = new AgentScheduler(LoadCatalog(scheduler), null, seed, "high");
            AgentWorldState world = World();
            for (int i = 0; i < 600; i++) sim.Update(0.1f, world);

            BehaviorStats.TypeStats courier = sim.Stats.For("courier");
            Check(report, "stats", "sequence_recorded", courier.Sequence.Count > 0, "骑手动作序列为空");
            Check(report, "stats", "max_repeat<=3", courier.MaxConsecutiveRepeat <= 3,
                "最长连续重复 " + courier.MaxConsecutiveRepeat);
            Check(report, "stats", "stuck_zero", courier.StuckCount == 0, "卡死 " + courier.StuckCount);
            StatsJson = sim.Stats.ToJson().ToJson();
        }

        private static RideState Ride(string eventId)
        {
            RideState state = new RideState();
            state.OnRide = true;
            state.Segment = "S3";
            state.DistanceM = eventId == "T04" ? 700 : 200;
            state.ClockMinutes = 18 * 60;
            state.Weather = WeatherKind.Clear;
            state.SpeedKmh = 12;
            return state;
        }

        private static AgentWorldState World()
        {
            AgentWorldState world = new AgentWorldState();
            world.PlayerX = 0;
            world.PlayerSpeedKmh = 12;
            world.PlayerLaneOffset = 0;
            world.SignalState = "green";
            return world;
        }

        private static int CountEvent(EventDirectorCore director, string id)
        {
            int count = 0;
            for (int i = 0; i < director.Log.Count; i++)
            {
                if (director.Log[i].EventId == id && director.Log[i].Phase == "trigger") count++;
            }
            return count;
        }

        private static string DescribeAgents(AgentScheduler scheduler, string type)
        {
            int count = 0;
            float min = float.MaxValue;
            float max = float.MinValue;
            string actions = string.Empty;
            for (int i = 0; i < scheduler.Agents.Count; i++)
            {
                DrivenAgent a = scheduler.Agents[i];
                if (a.TypeId != type) continue;
                count++;
                if (a.X < min) min = a.X;
                if (a.X > max) max = a.X;
                if (actions.Length < 60) actions += a.LastAction + "/" + Math.Round(a.SpeedKmh, 1) + " ";
            }
            if (count == 0) return type + " 0 个";
            return type + " " + count + " 个，X " + Math.Round(min, 1) + ".." + Math.Round(max, 1) + "，动作 " + actions;
        }

        private static string DescribeOne(DrivenAgent a)
        {
            if (a == null) return "null";
            return "X=" + Math.Round(a.X, 1) + " prev=" + Math.Round(a.PreviousX, 1) + " dir=" + a.Direction
                + " speed=" + Math.Round(a.SpeedKmh, 1) + " action=" + a.LastAction
                + " reported=" + a.ReportedSignal + " acc=" + Math.Round(a.TickAccumulator, 2);
        }

        private static string Describe(List<AgentSignalKind> seen)
        {
            if (seen == null || seen.Count == 0) return "0 条";
            string[] array = new string[seen.Count];
            for (int i = 0; i < seen.Count; i++) array[i] = seen[i].ToString();
            return seen.Count + " 条：" + string.Join(",", array);
        }

        private static string Join(IReadOnlyList<string> items)
        {
            if (items == null || items.Count == 0) return string.Empty;
            string[] array = new string[items.Count];
            for (int i = 0; i < items.Count; i++) array[i] = items[i];
            return string.Join("；", array);
        }

        private static void Check(CheckReport report, string scope, string assertion, bool passed, string message)
        {
            AgentCaseRecord record = new AgentCaseRecord();
            record.Scope = scope;
            record.Assertion = assertion;
            record.Passed = passed;
            record.Message = message;
            LastCases.Add(record);

            if (passed) report.Pass(scope + "/" + assertion);
            else report.Fail(scope + "/" + assertion, message ?? string.Empty);
        }
    }
}