using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using SZDQ.Config;
using SZDQ.Core;
using SZDQ.Save;

namespace SZDQ.Tests.Shared
{
    /// <summary>自检结果：一条条断言的通过/失败明细。</summary>
    public sealed class CheckReport
    {
        private readonly List<string> _failures = new List<string>();
        private readonly List<string> _passed = new List<string>();

        public int PassedCount { get { return _passed.Count; } }
        public IReadOnlyList<string> Failures { get { return _failures; } }
        public IReadOnlyList<string> Passed { get { return _passed; } }

        public bool Ok
        {
            get { return _failures.Count == 0; }
        }

        public void Pass(string name)
        {
            _passed.Add(name);
        }

        public void Fail(string name, string message)
        {
            _failures.Add(name + "：" + message);
        }

        /// <summary>断言为真。</summary>
        /// <summary>失败项拼成一段文本（给测试断言当消息用）。</summary>
        public string FailureText()
        {
            return string.Join("\n", _failures.ToArray());
        }

        /// <summary>是否跑过某条以 prefix 开头的断言。</summary>
        public bool HasPassed(string prefix)
        {
            for (int i = 0; i < _passed.Count; i++)
            {
                if (_passed[i].StartsWith(prefix)) return true;
            }
            return false;
        }

        public bool Expect(string name, bool condition, string message)
        {
            if (condition) Pass(name);
            else Fail(name, message);
            return condition;
        }

        /// <summary>断言两个浮点数在容差内相等。</summary>
        public bool ExpectEq(string name, double actual, double expected, double tolerance)
        {
            bool ok = Math.Abs(actual - expected) <= tolerance;
            if (ok) Pass(name);
            else Fail(name, string.Format(CultureInfo.InvariantCulture, "期望 {0}，实际 {1}", expected, actual));
            return ok;
        }

        public bool ExpectEq(string name, double actual, double expected)
        {
            return ExpectEq(name, actual, expected, 1e-4);
        }
    }

    /// <summary>
    /// M1 Phase 1 数据底座的自检逻辑。
    ///
    /// 这份代码不依赖 NUnit，也不依赖 UnityEngine：
    ///   - 命令行跑批（game/Tools/selfcheck）直接编它；
    ///   - EditMode 单测（game/Assets/Tests/EditMode）也调它。
    /// 一套断言两处用，避免「测试和自检各写一遍、口径漂移」。
    /// </summary>
    public static class DataFoundationChecks
    {
        /// <summary>M0 生成器里的常量名 → 样例 JSON 里的字段路径（等价性对照的桥）。</summary>
        private static readonly string[][] M0ConstantMap =
        {
            new[] { "RoadLengthM", "road.lengthM" },
            new[] { "MotorLaneWidthM", "road.motorLaneWidthM" },
            new[] { "NonMotorLaneCenterX", "road.nonMotorLaneCenterX" },
            new[] { "NonMotorLaneWidthM", "road.nonMotorLaneWidthM" },
            new[] { "CurbX", "road.curbX" },
            new[] { "SidewalkCenterX", "road.sidewalkCenterX" },
            new[] { "SidewalkWidthM", "road.sidewalkWidthM" },
            new[] { "IntersectionZ", "intersection.centerZ" },
            new[] { "IntersectionWidthM", "intersection.widthM" },
            new[] { "LampCount", "lamps.count" },
            new[] { "BuildingCount", "buildings.count" },
            new[] { "ProbeCount", "reflectionProbes.count" },
            new[] { "Seed", "buildings.seed" }
        };

        public static CheckReport RunAll(string gameDir)
        {
            CheckReport report = new CheckReport();
            CheckCore(report);
            CheckConfig(report, gameDir);
            CheckRouteEquivalence(report, gameDir);
            CheckBuildingsAndProbes(report, gameDir);
            CheckGameConfig(report, gameDir);
            CheckSave(report);
            return report;
        }

        // ==================================================================
        // Core：事件总线 / 固定步长 / 种子 RNG
        // ==================================================================

        private struct Ping
        {
            public int Value;
        }

        private static void CheckCore(CheckReport r)
        {
            // ---- 事件总线 ----
            int received = 0;
            int queued = 0;
            EventBus<Ping>.Handler handler = (in Ping e) => { received += e.Value; };
            EventBus<Ping>.Subscribe(handler);
            EventBus<Ping>.Subscribe(handler); // 重复订阅应被忽略

            r.Expect("Core/事件总线 重复订阅只算一个", EventBus<Ping>.HandlerCount == 1,
                "HandlerCount=" + EventBus<Ping>.HandlerCount);

            Ping p = new Ping { Value = 3 };
            EventBus<Ping>.Publish(p);
            r.Expect("Core/事件总线 同步派发", received == 3, "received=" + received);

            EventBus<Ping>.Enqueue(new Ping { Value = 1 });
            EventBus<Ping>.Enqueue(new Ping { Value = 2 });
            r.Expect("Core/事件总线 入队不立即派发", received == 3 && EventBus<Ping>.PendingCount == 2,
                "received=" + received + " pending=" + EventBus<Ping>.PendingCount);
            queued = EventBus<Ping>.Flush();
            r.Expect("Core/事件总线 队列出队", queued == 2 && received == 6, "queued=" + queued + " received=" + received);

            EventBus<Ping>.Unsubscribe(handler);
            EventBus<Ping>.Publish(p);
            r.Expect("Core/事件总线 退订后不再收到", received == 6, "received=" + received);

            // ---- 固定步长 ----
            FixedStepper stepper = new FixedStepper();
            long steps = 0;
            int step1 = stepper.Advance(1.0 / 60.0, s => steps = s);
            r.Expect("Core/固定步长 走一步", step1 == 1 && steps == 1, "step1=" + step1 + " steps=" + steps);

            int step0 = stepper.Advance(0.01, s => steps = s);
            r.ExpectEq("Core/固定步长 半步不触发", step0, 0);

            int stepMany = stepper.Advance(10.0, s => steps = s);
            r.Expect("Core/固定步长 卡顿有补步上限", stepMany == stepper.MaxSubSteps,
                "stepMany=" + stepMany + " max=" + stepper.MaxSubSteps);
            r.Expect("Core/固定步长 补步上限后清零余量", stepper.Accumulator == 0.0,
                "accumulator=" + stepper.Accumulator);

            stepper.Reset();
            r.Expect("Core/固定步长 重置", stepper.StepCount == 0 && stepper.Accumulator == 0.0,
                "stepCount=" + stepper.StepCount);

            // ---- 种子 RNG ----
            SeededRng a = new SeededRng(12345);
            SeededRng b = new SeededRng(12345);
            bool same = true;
            for (int i = 0; i < 32; i++)
            {
                if (a.NextUInt() != b.NextUInt()) same = false;
            }
            r.Expect("Core/种子RNG 同种子同序列", same, "两次序列不一致");

            SeededRng c = new SeededRng(12345);
            bool inRange = true;
            for (int i = 0; i < 64; i++)
            {
                float v = c.NextFloat();
                if (v < 0f || v >= 1f) inRange = false;
                int n = c.NextInt(3, 9);
                if (n < 3 || n >= 9) inRange = false;
            }
            r.Expect("Core/种子RNG 取值范围", inRange, "取值越界");
        }

        // ==================================================================
        // Config：JSON 读写 + Schema 校验
        // ==================================================================

        private static void CheckConfig(CheckReport r, string gameDir)
        {
            // ---- JSON 往返 ----
            JsonValue root = JsonValue.NewObject();
            root.Set("name", JsonValue.String("测试\"引号\"\n换行"));
            root.Set("num", JsonValue.Number(1.5));
            root.Set("flag", JsonValue.Bool(true));
            root.Set("nil", JsonValue.Null());
            JsonValue arr = JsonValue.NewArray();
            arr.Add(JsonValue.Number(1));
            arr.Add(JsonValue.String("two"));
            root.Set("arr", arr);

            string text = root.ToJson();
            JsonValue reparsed;
            string error;
            bool ok = Json.TryParse(text, out reparsed, out error);
            r.Expect("Config/JSON 往返解析", ok && reparsed != null, error ?? "解析失败");
            if (ok)
            {
                r.Expect("Config/JSON 字符串转义往返", reparsed.StringOr("name", "") == "测试\"引号\"\n换行",
                    "往返后字符串不一致");
                r.ExpectEq("Config/JSON 数字往返", reparsed.NumberOr("num", 0), 1.5);
                r.Expect("Config/JSON 数组长度", reparsed["arr"] != null && reparsed["arr"].Count == 2,
                    "数组长度不对");
            }

            JsonValue bad;
            string badError;
            r.Expect("Config/JSON 坏输入报错", !Json.TryParse("{ \"a\": }", out bad, out badError) && !string.IsNullOrEmpty(badError),
                "坏 JSON 竟然解析成功");

            // ---- Schema 校验 ----
            JsonValue schema = Json.Parse(File.ReadAllText(Path.Combine(gameDir, "Config", "Schema", "route-segment.schema.json")));
            JsonValue good = Json.Parse(File.ReadAllText(Path.Combine(gameDir, "Config", "Route", "m0_equivalent.segment.json")));
            List<string> errors = JsonSchema.Validate(good, schema);
            r.Expect("Config/Schema 样例路段通过校验", errors.Count == 0,
                errors.Count == 0 ? "" : string.Join("；", errors.ToArray()));

            // 缺必填字段
            JsonValue missing = JsonValue.NewObject();
            missing.Set("schemaVersion", JsonValue.Number(1));
            List<string> missingErrors = JsonSchema.Validate(missing, schema);
            r.Expect("Config/Schema 缺必填字段被拦", missingErrors.Count > 0, "缺字段竟然通过了");

            // 类型不对
            JsonValue wrongType = Json.Parse(File.ReadAllText(Path.Combine(gameDir, "Config", "Route", "m0_equivalent.segment.json")));
            wrongType.Set("road", JsonValue.String("不是对象"));
            List<string> typeErrors = JsonSchema.Validate(wrongType, schema);
            r.Expect("Config/Schema 类型不对被拦", typeErrors.Count > 0, "类型错了竟然通过了");

            // 多余字段
            JsonValue extra = Json.Parse(File.ReadAllText(Path.Combine(gameDir, "Config", "Route", "m0_equivalent.segment.json")));
            extra.Set("多余字段", JsonValue.Number(1));
            List<string> extraErrors = JsonSchema.Validate(extra, schema);
            r.Expect("Config/Schema 多余字段被拦", extraErrors.Count > 0, "多余字段竟然通过了");
        }

        // ==================================================================
        // Route：JSON 驱动生成 vs M0 硬编码
        // ==================================================================

        private static void CheckRouteEquivalence(CheckReport r, string gameDir)
        {
            string segmentPath = Path.Combine(gameDir, "Config", "Route", "m0_equivalent.segment.json");
            string schemaPath = Path.Combine(gameDir, "Config", "Schema", "route-segment.schema.json");

            List<string> errors;
            RouteSpec spec = RouteSpec.Load(segmentPath, schemaPath, out errors);
            if (!r.Expect("Route/样例路段按 schema 载入", spec != null,
                errors.Count == 0 ? "载入失败" : string.Join("；", errors.ToArray())))
            {
                return;
            }

            // ---- 参数层：M0 源码里的常量 == JSON 里的值 ----
            string builderPath = Path.Combine(gameDir, "Assets", "Editor", "M0SceneBuilder.cs");
            Dictionary<string, double> m0Constants = ExtractConstants(builderPath);
            r.Expect("Route/能从 M0 源码提取常量", m0Constants.Count > 0, "提取到 " + m0Constants.Count + " 个");

            for (int i = 0; i < M0ConstantMap.Length; i++)
            {
                string constName = M0ConstantMap[i][0];
                string jsonPath = M0ConstantMap[i][1];
                double m0Value;
                if (!m0Constants.TryGetValue(constName, out m0Value))
                {
                    r.Fail("Route/参数等价 " + constName, "M0 源码里没找到该常量");
                    continue;
                }
                JsonValue jsonValue = ResolvePath(spec.Root, jsonPath);
                if (jsonValue == null)
                {
                    r.Fail("Route/参数等价 " + constName, "JSON 里没有 " + jsonPath);
                    continue;
                }
                r.ExpectEq("Route/参数等价 " + constName + " → " + jsonPath, jsonValue.NumberValue, m0Value);
            }

            // ---- 几何层：由 JSON 生成的物体与 M0 的公式一致 ----
            RoutePlan plan = RoutePlanBuilder.Build(spec);

            r.ExpectEq("Route/几何 路面组物体数", plan.CountOf(RoutePlanBuilder.GroupRoad), 4);
            r.ExpectEq("Route/几何 人行道+路缘组物体数", plan.CountOf(RoutePlanBuilder.GroupSidewalk), 8);
            r.ExpectEq("Route/几何 白色标线物体数", plan.CountOf(RoutePlanBuilder.GroupMarkingWhite), 6);
            r.ExpectEq("Route/几何 黄色标线物体数", plan.CountOf(RoutePlanBuilder.GroupMarkingYellow), 4);
            r.ExpectEq("Route/几何 护栏物体数（4 根横杆 + 48 根立柱）", plan.CountOf(RoutePlanBuilder.GroupMetal), 52);
            r.ExpectEq("Route/几何 灯杆组物体数（8 杆 + 8 臂）", plan.CountOf(RoutePlanBuilder.GroupPole), 16);
            r.ExpectEq("Route/几何 灯头数", plan.CountOf(RoutePlanBuilder.GroupLampHead), 8);

            // 关键位置与尺寸（照 M0 的公式手算）
            RouteObject motorLane = plan.Find("MotorLane");
            r.Expect("Route/几何 机动车道存在", motorLane != null, "没找到 MotorLane");
            if (motorLane != null)
            {
                r.ExpectEq("Route/几何 机动车道中心 Z = 路段一半", motorLane.Z, 100.0);
                r.ExpectEq("Route/几何 机动车道宽度", motorLane.SX, 7.0);
                r.ExpectEq("Route/几何 机动车道长度", motorLane.SZ, 200.0);
                r.ExpectEq("Route/几何 机动车道厚度", motorLane.SY, 0.20);
                r.ExpectEq("Route/几何 机动车道下沉高度", motorLane.Y, -0.10);
            }

            RouteObject intersection = plan.Find("Intersection");
            if (r.Expect("Route/几何 路口路面存在", intersection != null, "没找到 Intersection") && intersection != null)
            {
                r.ExpectEq("Route/几何 路口中心 Z", intersection.Z, 100.0);
                r.ExpectEq("Route/几何 路口横向长度", intersection.SX, 60.0);
                r.ExpectEq("Route/几何 路口沿 Z 宽度", intersection.SZ, 12.0);
                r.ExpectEq("Route/几何 路口下沉高度", intersection.Y, -0.105);
            }

            // 断成两段：segLen = 200/2 - 12/2 = 94，A 段中心 47，B 段中心 153。
            RouteObject nonMotorA = plan.Find("NonMotorLane_A");
            RouteObject nonMotorB = plan.Find("NonMotorLane_B");
            if (nonMotorA != null && nonMotorB != null)
            {
                r.ExpectEq("Route/几何 非机动车道 A 段中心", nonMotorA.Z, 47.0);
                r.ExpectEq("Route/几何 非机动车道 B 段中心", nonMotorB.Z, 153.0);
                r.ExpectEq("Route/几何 非机动车道宽度", nonMotorA.SX, 1.8);
                r.ExpectEq("Route/几何 非机动车道中心 X", nonMotorA.X, 4.4);
                r.ExpectEq("Route/几何 非机动车道段长", nonMotorA.SZ, 94.0);
            }

            RouteObject curbA = plan.Find("Curb_A");
            if (curbA != null)
            {
                r.ExpectEq("Route/几何 路缘 X", curbA.X, 3.5);
                r.ExpectEq("Route/几何 路缘厚", curbA.SX, 0.16);
                r.ExpectEq("Route/几何 路缘高", curbA.SY, 0.34);
                r.ExpectEq("Route/几何 路缘段长", curbA.SZ, 94.0);
            }

            RouteObject curbLeft = plan.Find("CurbLeft_A");
            if (curbLeft != null) r.ExpectEq("Route/几何 左侧路缘 X", curbLeft.X, -3.5);

            RouteObject sidewalkRight = plan.Find("SidewalkRight_A");
            if (sidewalkRight != null)
            {
                r.ExpectEq("Route/几何 右侧人行道中心 X", sidewalkRight.X, 6.8);
                r.ExpectEq("Route/几何 右侧人行道宽", sidewalkRight.SX, 3.0);
                r.ExpectEq("Route/几何 右侧人行道高", sidewalkRight.SY, 0.30);
            }

            RouteObject yellow0 = plan.Find("CenterYellow_0_A");
            RouteObject yellow1 = plan.Find("CenterYellow_1_A");
            if (yellow0 != null && yellow1 != null)
            {
                r.ExpectEq("Route/几何 中心黄线左线 X", yellow0.X, -0.09);
                r.ExpectEq("Route/几何 中心黄线右线 X", yellow1.X, 0.09);
                r.ExpectEq("Route/几何 中心黄线宽", yellow0.SX, 0.12);
                r.ExpectEq("Route/几何 标线离地高度", yellow0.Y, 0.004);
                r.ExpectEq("Route/几何 中心黄线段长", yellow0.SZ, 94.0);
            }

            RouteObject bike0 = plan.Find("BikeLaneEdge_0_A");
            RouteObject bike1 = plan.Find("BikeLaneEdge_1_A");
            if (bike0 != null && bike1 != null)
            {
                r.ExpectEq("Route/几何 非机动车道左边线 X", bike0.X, 3.5);
                r.ExpectEq("Route/几何 非机动车道右边线 X", bike1.X, 5.3);
                r.ExpectEq("Route/几何 非机动车道边线宽", bike0.SX, 0.08);
            }

            RouteObject stopA = plan.Find("StopLine_A");
            RouteObject stopB = plan.Find("StopLine_B");
            if (stopA != null && stopB != null)
            {
                r.ExpectEq("Route/几何 停止线 A 位置", stopA.Z, 93.65);
                r.ExpectEq("Route/几何 停止线 B 位置", stopB.Z, 106.35);
                r.ExpectEq("Route/几何 停止线跨度", stopA.SX, 7.0);
                r.ExpectEq("Route/几何 停止线厚度", stopA.SZ, 0.45);
            }

            RouteObject railTop0 = plan.Find("Rail_Top_0");
            RouteObject railMid1 = plan.Find("Rail_Mid_1");
            if (railTop0 != null)
            {
                r.ExpectEq("Route/几何 上横杆高度", railTop0.Y, 0.62);
                r.ExpectEq("Route/几何 上横杆 X", railTop0.X, 3.5);
                r.ExpectEq("Route/几何 上横杆中心 Z", railTop0.Z, 47.0);
                r.ExpectEq("Route/几何 上横杆长度", railTop0.SZ, 94.0);
                r.ExpectEq("Route/几何 横杆截面", railTop0.SX, 0.05);
            }
            if (railMid1 != null)
            {
                r.ExpectEq("Route/几何 下横杆高度", railMid1.Y, 0.34);
                r.ExpectEq("Route/几何 下横杆中心 Z", railMid1.Z, 153.0);
            }

            RouteObject post0 = plan.Find("Post_0_0");
            RouteObject postLast0 = plan.Find("Post_0_23");
            RouteObject postFirst1 = plan.Find("Post_1_0");
            if (post0 != null)
            {
                r.ExpectEq("Route/几何 立柱起点 Z", post0.Z, 0.0);
                r.ExpectEq("Route/几何 立柱高度", post0.SY, 0.70);
                r.ExpectEq("Route/几何 立柱截面", post0.SX, 0.06);
                r.ExpectEq("Route/几何 立柱中心高度", post0.Y, 0.35);
            }
            if (postLast0 != null) r.ExpectEq("Route/几何 立柱间距 4m", postLast0.Z, 92.0);
            if (postFirst1 != null) r.ExpectEq("Route/几何 第二段立柱起点（路口后）", postFirst1.Z, 106.0);

            // 路灯：spacing = 200/(8+1) = 22.222m；路口避让条件 |z-100| < 8 不触发。
            RouteObject pole0 = plan.Find("Pole_0");
            RouteObject arm0 = plan.Find("Arm_0");
            RouteObject head0 = plan.Find("Head_0");
            if (pole0 != null)
            {
                r.ExpectEq("Route/几何 灯杆 X", pole0.X, 5.9);
                r.ExpectEq("Route/几何 灯杆中心 Y", pole0.Y, 4.0);
                r.ExpectEq("Route/几何 灯杆直径", pole0.SX, 0.16);
                r.ExpectEq("Route/几何 灯杆缩放 Y（高的一半）", pole0.SY, 4.0);
                r.ExpectEq("Route/几何 灯杆首杆 Z", pole0.Z, 200.0 / 9.0, 1e-3);
            }
            if (arm0 != null)
            {
                r.ExpectEq("Route/几何 灯臂 X", arm0.X, 5.45);
                r.ExpectEq("Route/几何 灯臂 Y", arm0.Y, 7.94);
                rExpectEq(r, "Route/几何 灯臂长", arm0.SX, 1.10);
            }
            if (head0 != null)
            {
                r.ExpectEq("Route/几何 灯头 X", head0.X, 4.95);
                r.ExpectEq("Route/几何 灯头 Y", head0.Y, 7.84);
                r.ExpectEq("Route/几何 灯头尺寸", head0.SX, 0.72);
            }
        }

        private static void rExpectEq(CheckReport r, string name, double actual, double expected)
        {
            r.ExpectEq(name, actual, expected);
        }

        // ==================================================================
        // Route：建筑体块与反射探针（JSON 化的新增覆盖）
        // ==================================================================

        private static void CheckBuildingsAndProbes(CheckReport r, string gameDir)
        {
            string segmentPath = Path.Combine(gameDir, "Config", "Route", "m0_equivalent.segment.json");
            string schemaPath = Path.Combine(gameDir, "Config", "Schema", "route-segment.schema.json");

            List<string> errors;
            RouteSpec spec = RouteSpec.Load(segmentPath, schemaPath, out errors);
            if (!r.Expect("Route/建筑与探针 路段按 schema 载入", spec != null,
                errors.Count == 0 ? "载入失败" : string.Join("；", errors.ToArray())))
            {
                return;
            }

            RoutePlan plan = RoutePlanBuilder.Build(spec);

            int buildingObjects = plan.CountOf(RoutePlanBuilder.GroupBuildingA)
                               + plan.CountOf(RoutePlanBuilder.GroupBuildingB)
                               + plan.CountOf(RoutePlanBuilder.GroupBuildingC);
            r.ExpectEq("Route/建筑 物体数（体块 + 挑檐）", buildingObjects, 40);
            r.ExpectEq("Route/建筑 A 组物体数", plan.CountOf(RoutePlanBuilder.GroupBuildingA), 14);
            r.ExpectEq("Route/建筑 B 组物体数", plan.CountOf(RoutePlanBuilder.GroupBuildingB), 14);
            r.ExpectEq("Route/建筑 C 组物体数", plan.CountOf(RoutePlanBuilder.GroupBuildingC), 12);

            // 材质轮换：placed % 3 → A / B / C，所以第 0 栋在 A 组、第 1 栋在 B 组、第 2 栋在 C 组。
            RouteObject b0 = plan.Find("Building_0");
            RouteObject c0 = plan.Find("Cornice_0");
            if (b0 != null && c0 != null)
            {
                r.Expect("Route/建筑 体块中心高度 = 高度一半", Math.Abs(b0.Y - b0.SY * 0.5) < 1e-4,
                    "centerY=" + b0.Y + " height=" + b0.SY);
                r.Expect("Route/建筑 体块贴人行道外沿", Math.Abs(Math.Abs(b0.X) - (8.8 + b0.SX * 0.5)) < 1e-4,
                    "X=" + b0.X + " 宽=" + b0.SX);
                r.Expect("Route/建筑 挑檐比体块外扩 0.5m", Math.Abs(c0.SX - (b0.SX + 0.5)) < 1e-4,
                    "corniceX=" + c0.SX + " bodyX=" + b0.SX);
                r.ExpectEq("Route/建筑 挑檐高 0.7m", c0.SY, 0.7);
                r.Expect("Route/建筑 挑檐抬高 0.35m", Math.Abs(c0.Y - (b0.SY + 0.35)) < 1e-4,
                    "corniceY=" + c0.Y + " bodyH=" + b0.SY);
                r.Expect("Route/建筑 体块与挑檐同 Z", Math.Abs(c0.Z - b0.Z) < 1e-4, "Z 不一致");
            }

            // 随机尺寸必须落在 M0 的取值区间里。
            bool inRange = true;
            for (int i = 0; i < spec.BuildingCount; i++)
            {
                RouteObject b = plan.Find("Building_" + i);
                if (b == null) { inRange = false; break; }
                if (b.SX < 7.0 || b.SX > 13.0) inRange = false;
                if (b.SZ < 10.0 || b.SZ > 17.0) inRange = false;
                if (b.SY < 12.0 || b.SY > 34.0) inRange = false;
            }
            r.Expect("Route/建筑 随机尺寸落在 M0 的取值区间", inRange, "有体块尺寸越界");

            // 反射探针：沿 Z 均分，盒尺寸 28 × 10 × 50。
            r.ExpectEq("Route/探针 数量", plan.Probes.Count, 4);
            if (plan.Probes.Count == 4)
            {
                r.ExpectEq("Route/探针 首探针 Z", plan.Probes[0].Z, 25.0);
                r.ExpectEq("Route/探针 末探针 Z", plan.Probes[3].Z, 175.0);
                r.ExpectEq("Route/探针 X", plan.Probes[0].X, 1.0);
                r.ExpectEq("Route/探针 Y", plan.Probes[0].Y, 3.2);
                r.ExpectEq("Route/探针 盒 X", plan.Probes[0].SX, 28.0);
                r.ExpectEq("Route/探针 盒 Y", plan.Probes[0].SY, 10.0);
                r.ExpectEq("Route/探针 盒 Z", plan.Probes[0].SZ, 50.0);
            }
        }

        // ==================================================================
        // Game：五类 JSON 配置的加载与容错
        // ==================================================================

        /// <summary>
        /// 配置加载的四个场景：合法 / 缺字段 / schema 版本不符 / 非法 JSON。
        /// 断言写在这里，命令行自检与 EditMode 单测共用同一套口径。
        /// </summary>
        public static void CheckGameConfig(CheckReport r, string gameDir)
        {
            CheckConfigValid(r);
            CheckConfigMissingField(r);
            CheckConfigSchemaVersionMismatch(r);
            CheckConfigInvalidJson(r);
            CheckConfigDanglingLink(r);
            CheckConfigSampleSet(r, gameDir);
        }

        /// <summary>合法配置：五类都能读到值，且没有错误。</summary>
        public static void CheckConfigValid(CheckReport r)
        {
            string dir = NewCategoryDir("szdq-cfg-valid");
            try
            {
                WriteFile(dir, "Events/F01.json",
                    "{\"schemaVersion\":1,\"id\":\"F01\",\"name\":\"样例事件\",\"sources\":[]}");
                WriteFile(dir, "Rules/speed_limits.json",
                    "{\"schemaVersion\":1,\"id\":\"speed_limits\",\"title\":\"限速规则\",\"items\":[{\"id\":\"SL-001\",\"limitKmh\":25,\"source\":\"样例\"}]}");
                WriteFile(dir, "Tuning/vehicle.json",
                    "{\"schemaVersion\":1,\"id\":\"vehicle\",\"title\":\"车辆参数\",\"items\":["
                    + "{\"key\":\"playerVehicleId\",\"label\":\"玩家默认车型\",\"value\":\"ebike_standard_400w\",\"origin\":\"requirement_anchor\"},"
                    + "{\"key\":\"standardEbikeMaxSpeedKmh\",\"label\":\"最高速度\",\"value\":25,\"unit\":\"km/h\",\"origin\":\"requirement_anchor\"}]}");
                WriteFile(dir, "AI/agent_params.json",
                    "{\"schemaVersion\":1,\"id\":\"agent_params\",\"title\":\"Agent 参数\",\"types\":[{\"id\":\"courier\",\"label\":\"外卖骑手\"}]}");
                WriteFile(dir, "UI/hud.ride.json",
                    "{\"schemaVersion\":1,\"id\":\"hud.ride\",\"title\":\"HUD\",\"elements\":[{\"id\":\"GaugeSpeed\"},{\"id\":\"BatteryArc\"}]}");

                ConfigCatalog catalog = ConfigLoader.Load(dir);
                r.Expect("Config/合法配置 无错误", !catalog.HasErrors, ErrorsText(catalog));
                r.ExpectEq("Config/合法配置 五类文档都载入", catalog.Documents.Count, 5);

                ConfigEntry entry;
                r.Expect("Config/合法配置 事件条目可取",
                    catalog.TryGetEntry(ConfigCategory.Events, "F01", out entry), "取不到 F01");
                r.Expect("Config/合法配置 规则条目可取",
                    catalog.TryGetEntry(ConfigCategory.Rules, "SL-001", out entry), "取不到 SL-001");
                r.Expect("Config/合法配置 Agent 类型可取",
                    catalog.TryGetEntry(ConfigCategory.AI, "courier", out entry), "取不到 courier");
                r.Expect("Config/合法配置 HUD 元素可取",
                    catalog.TryGetEntry(ConfigCategory.UI, "GaugeSpeed", out entry), "取不到 GaugeSpeed");

                double speed;
                r.Expect("Config/合法配置 数值条目可读",
                    catalog.TryGetNumber(ConfigCategory.Tuning, "standardEbikeMaxSpeedKmh", out speed) && speed == 25.0,
                    "读不到 25");
                string vehicleId;
                r.Expect("Config/合法配置 文本条目可读",
                    catalog.TryGetText(ConfigCategory.Tuning, "playerVehicleId", out vehicleId)
                    && vehicleId == "ebike_standard_400w",
                    "读不到 ebike_standard_400w");
            }
            finally
            {
                DeleteTempDir(dir);
            }
        }

        /// <summary>缺必填字段：记错 + 跳过坏条目/坏文件，其它文件照常加载。</summary>
        public static void CheckConfigMissingField(CheckReport r)
        {
            string dir = NewCategoryDir("szdq-cfg-missing");
            try
            {
                // Rules：一条正常条目 + 一条没有 id/key 的条目。
                WriteFile(dir, "Rules/speed_limits.json",
                    "{\"schemaVersion\":1,\"id\":\"speed_limits\",\"title\":\"限速规则\",\"items\":["
                    + "{\"id\":\"SL-001\",\"limitKmh\":25},"
                    + "{\"limitKmh\":15}]}");
                // Events：文件级缺 id（文档 id 是必填）。
                WriteFile(dir, "Events/F01.json",
                    "{\"schemaVersion\":1,\"name\":\"缺 id 的事件\"}");
                // Tuning：完好，用来验证「一处坏不拖累其它类别」。
                WriteFile(dir, "Tuning/vehicle.json",
                    "{\"schemaVersion\":1,\"id\":\"vehicle\",\"title\":\"车辆参数\",\"items\":["
                    + "{\"key\":\"standardEbikeMaxSpeedKmh\",\"value\":25}]}");

                ConfigCatalog catalog = ConfigLoader.Load(dir);
                r.Expect("Config/缺字段 有错误记录", catalog.HasErrors, "应记录错误");
                r.Expect("Config/缺字段 错误提到缺 id 或 key",
                    Contains(catalog.Errors, "缺 id 或 key"), ErrorsText(catalog));

                ConfigEntry entry;
                r.Expect("Config/缺字段 正常条目仍然载入",
                    catalog.TryGetEntry(ConfigCategory.Rules, "SL-001", out entry), "SL-001 丢了");
                r.ExpectEq("Config/缺字段 坏条目被跳过", catalog.EntriesOf(ConfigCategory.Rules).Count, 2);
                r.Expect("Config/缺字段 缺 id 的文件被跳过",
                    !catalog.TryGetEntry(ConfigCategory.Events, "F01", out entry), "缺 id 的文件不该被载入");

                double speed;
                r.Expect("Config/缺字段 其它类别不受影响",
                    catalog.TryGetNumber(ConfigCategory.Tuning, "standardEbikeMaxSpeedKmh", out speed) && speed == 25.0,
                    "Tuning 的值读不到");
            }
            finally
            {
                DeleteTempDir(dir);
            }
        }

        /// <summary>schema 版本不符：整个文件跳过并记错，其它文件照常。</summary>
        public static void CheckConfigSchemaVersionMismatch(CheckReport r)
        {
            string dir = NewCategoryDir("szdq-cfg-version");
            try
            {
                WriteFile(dir, "Rules/speed_limits.json",
                    "{\"schemaVersion\":99,\"id\":\"speed_limits\",\"items\":[{\"id\":\"SL-001\"}]}");
                WriteFile(dir, "Tuning/vehicle.json",
                    "{\"schemaVersion\":1,\"id\":\"vehicle\",\"items\":[{\"key\":\"standardEbikeMaxSpeedKmh\",\"value\":25}]}");

                ConfigCatalog catalog = ConfigLoader.Load(dir);
                r.Expect("Config/版本不符 有错误记录", catalog.HasErrors, "应记录错误");
                r.Expect("Config/版本不符 错误提到 schema 版本",
                    Contains(catalog.Errors, "schema 版本不符"), ErrorsText(catalog));
                r.ExpectEq("Config/版本不符 该文件被跳过", catalog.EntriesOf(ConfigCategory.Rules).Count, 0);

                double speed;
                r.Expect("Config/版本不符 其它类别不受影响",
                    catalog.TryGetNumber(ConfigCategory.Tuning, "standardEbikeMaxSpeedKmh", out speed) && speed == 25.0,
                    "Tuning 的值读不到");
            }
            finally
            {
                DeleteTempDir(dir);
            }
        }

        /// <summary>非法 JSON：记错 + 跳过该文件，不抛异常。</summary>
        public static void CheckConfigInvalidJson(CheckReport r)
        {
            string dir = NewCategoryDir("szdq-cfg-broken");
            try
            {
                WriteFile(dir, "Rules/speed_limits.json", "{ \"items\": ");
                WriteFile(dir, "Tuning/vehicle.json",
                    "{\"schemaVersion\":1,\"id\":\"vehicle\",\"items\":[{\"key\":\"standardEbikeMaxSpeedKmh\",\"value\":25}]}");

                ConfigCatalog catalog = null;
                bool threw = false;
                try
                {
                    catalog = ConfigLoader.Load(dir);
                }
                catch (Exception)
                {
                    threw = true;
                }
                r.Expect("Config/非法JSON 不抛异常", !threw, "加载器抛异常了");
                if (catalog == null) return;

                r.Expect("Config/非法JSON 有错误记录", catalog.HasErrors, "应记录错误");
                r.Expect("Config/非法JSON 错误提到解析失败",
                    Contains(catalog.Errors, "JSON 解析失败"), ErrorsText(catalog));
                r.ExpectEq("Config/非法JSON 该文件被跳过", catalog.EntriesOf(ConfigCategory.Rules).Count, 0);

                double speed;
                r.Expect("Config/非法JSON 其它类别不受影响",
                    catalog.TryGetNumber(ConfigCategory.Tuning, "standardEbikeMaxSpeedKmh", out speed) && speed == 25.0,
                    "Tuning 的值读不到");
            }
            finally
            {
                DeleteTempDir(dir);
            }
        }

        /// <summary>跨文件引用悬空：条目保留、标记未解析、记一条错。</summary>
        public static void CheckConfigDanglingLink(CheckReport r)
        {
            string dir = NewCategoryDir("szdq-cfg-link");
            try
            {
                WriteFile(dir, "Tuning/weather.json",
                    "{\"schemaVersion\":1,\"id\":\"weather\",\"items\":["
                    + "{\"key\":\"heavyRainBrakeDistanceMultiplier\",\"value\":1.4,\"linkedRule\":\"missing_rules.json#WT-003\"}]}");

                ConfigCatalog catalog = ConfigLoader.Load(dir);
                r.Expect("Config/悬空引用 有错误记录", catalog.HasErrors, "应记录错误");
                r.Expect("Config/悬空引用 错误提到跨文件引用",
                    Contains(catalog.Errors, "跨文件引用"), ErrorsText(catalog));

                ConfigEntry entry;
                bool found = catalog.TryGetEntry(ConfigCategory.Tuning, "heavyRainBrakeDistanceMultiplier", out entry);
                r.Expect("Config/悬空引用 条目仍然保留", found, "条目不该被丢掉");
                if (found)
                {
                    r.Expect("Config/悬空引用 标记为未解析", !entry.LinkedRefResolved, "LinkedRefResolved 应为 false");
                }
            }
            finally
            {
                DeleteTempDir(dir);
            }
        }

        /// <summary>工作树自带的样例配置集能完整加载（验证消费链路的真实入口）。</summary>
        public static void CheckConfigSampleSet(CheckReport r, string gameDir)
        {
            string configRoot = Path.Combine(gameDir, "Assets", "Config");
            string sampleRoot = Path.Combine(configRoot, "Sample");
            if (!Directory.Exists(sampleRoot))
            {
                r.Fail("Config/样例集 目录不存在", sampleRoot);
                return;
            }

            ConfigCatalog catalog = ConfigLoader.Load(configRoot, "Sample");
            r.Expect("Config/样例集 加载无错误", !catalog.HasErrors, ErrorsText(catalog));
            r.ExpectEq("Config/样例集 五类六份文档", catalog.Documents.Count, 6);

            ConfigEntry entry;
            r.Expect("Config/样例集 事件条目可取",
                catalog.TryGetEntry(ConfigCategory.Events, "SAMPLE-E01", out entry), "取不到 SAMPLE-E01");
            r.Expect("Config/样例集 规则条目可取",
                catalog.TryGetEntry(ConfigCategory.Rules, "SL-SAMPLE-001", out entry), "取不到 SL-SAMPLE-001");
            r.Expect("Config/样例集 Agent 类型可取",
                catalog.TryGetEntry(ConfigCategory.AI, "courier", out entry), "取不到 courier");
            r.Expect("Config/样例集 HUD 元素可取",
                catalog.TryGetEntry(ConfigCategory.UI, "GaugeSpeed", out entry), "取不到 GaugeSpeed");

            double speed;
            r.Expect("Config/样例集 数值条目可读",
                catalog.TryGetNumber(ConfigCategory.Tuning, "standardEbikeMaxSpeedKmh", out speed) && speed == 25.0,
                "读不到 25");

            // 样例集里的跨文件引用必须能解析（Tuning → Rules 的 WT-003）。
            bool linkFound = false;
            bool linkResolved = false;
            IReadOnlyList<ConfigEntry> entries = catalog.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].Id != "heavyRainBrakeDistanceMultiplier") continue;
                linkFound = true;
                linkResolved = entries[i].LinkedRefResolved;
            }
            r.Expect("Config/样例集 跨文件引用条目存在", linkFound, "没找到 heavyRainBrakeDistanceMultiplier");
            r.Expect("Config/样例集 跨文件引用能解析", linkResolved, "linkedRule 没有解析成功");
        }

        /// <summary>问题清单拼成一段文本。</summary>
        private static string ErrorsText(ConfigCatalog catalog)
        {
            if (catalog == null) return "";
            List<string> list = new List<string>(catalog.Errors);
            return string.Join("；", list.ToArray());
        }

        /// <summary>建一个带五个类别子目录的临时配置根目录。</summary>
        private static string NewCategoryDir(string prefix)
        {
            string root = Path.Combine(Path.GetTempPath(), prefix + "-" + Guid.NewGuid().ToString("N"));
            for (int i = 0; i < ConfigLoader.CategoryNames.Length; i++)
            {
                Directory.CreateDirectory(Path.Combine(root, ConfigLoader.CategoryNames[i]));
            }
            return root;
        }

        private static bool Contains(IReadOnlyList<string> list, string text)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && list[i].Contains(text)) return true;
            }
            return false;
        }

        private static void WriteFile(string dir, string name, string content)
        {
            File.WriteAllText(Path.Combine(dir, name), content);
        }

        private static void DeleteTempDir(string dir)
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch (Exception)
            {
                // 临时目录删不掉不影响结论。
            }
        }

        // ==================================================================
        // Save：写入 / 读取 / 迁移 / 校验失败
        // ==================================================================

        private static void CheckSave(CheckReport r)
        {
            string dir = Path.Combine(Path.GetTempPath(), "szdq-selfcheck-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "save.szdq");

            try
            {
                // ---- 写入 → 读取 ----
                JsonValue payload = JsonValue.NewObject();
                payload.Set("playerPos", JsonValue.Number(4.4));
                payload.Set("elapsedSeconds", JsonValue.Number(12.5));
                payload.Set("rngState", JsonValue.Number(987654321));

                string error;
                bool saved = SaveSystem.Save(path, payload, 1765600000L, out error);
                r.Expect("Save/写档成功", saved, error ?? "写档失败");
                r.Expect("Save/存档文件存在", File.Exists(path), "文件没生成");
                r.Expect("Save/没有残留临时文件", !File.Exists(path + ".tmp"), "临时文件没清掉");

                JsonValue loaded = SaveSystem.Load(path, out error);
                r.Expect("Save/读档成功", loaded != null, error ?? "读档失败");
                if (loaded != null)
                {
                    r.ExpectEq("Save/读回内容一致", loaded.NumberOr("elapsedSeconds", 0), 12.5);
                    r.ExpectEq("Save/读回 rngState 一致", loaded.NumberOr("rngState", 0), 987654321);
                }

                // ---- 校验失败：改一个字节（单独一份文件，别污染备份用例） ----
                string tamperedPath = Path.Combine(dir, "tampered.szdq");
                SaveSystem.Save(tamperedPath, payload, 1765600000L, out error);
                string raw = File.ReadAllText(tamperedPath);
                string tampered = raw.Replace("\"elapsedSeconds\":12.5", "\"elapsedSeconds\":12.6");
                if (tampered == raw) tampered = raw.Replace("12.5", "12.6");
                File.WriteAllText(tamperedPath, tampered);
                JsonValue broken = SaveSystem.Load(tamperedPath, out error);
                r.Expect("Save/内容被改后拒绝读出", broken == null, "竟然读出了被篡改的存档");
                r.Expect("Save/校验失败有提示", !string.IsNullOrEmpty(error), "没有错误信息");

                // ---- 覆盖保留上一份 → 主档坏了回退备份 ----
                SaveSystem.Save(path, payload, 1765600001L, out error);
                r.Expect("Save/覆盖后留有备份", File.Exists(path + ".bak"), "没有 .bak");
                File.WriteAllText(path, "{ 这不是合法 JSON");
                JsonValue recovered = SaveSystem.Load(path, out error);
                r.Expect("Save/主档损坏时回退备份", recovered != null, "没能从备份恢复：" + error);
                r.Expect("Save/回退时给出提示", !string.IsNullOrEmpty(error), "没有提示损坏");

                // ---- 版本迁移：v0 → v1 ----
                JsonValue v0Payload = JsonValue.NewObject();
                v0Payload.Set("playerPos", JsonValue.Number(4.4));
                v0Payload.Set("elapsedSeconds", JsonValue.Number(3.0));

                JsonValue envelope = JsonValue.NewObject();
                envelope.Set("magic", JsonValue.String(SaveSystem.Magic));
                envelope.Set("schemaVersion", JsonValue.Number(0));
                envelope.Set("savedAtUnix", JsonValue.Number(1765500000L));
                envelope.Set("payload", v0Payload);
                envelope.Set("checksum", JsonValue.String(SaveSystem.ComputeChecksum(v0Payload.ToJson())));

                string v0Path = Path.Combine(dir, "old.szdq");
                File.WriteAllText(v0Path, envelope.ToJson());

                JsonValue migrated = SaveSystem.Load(v0Path, out error);
                r.Expect("Save/旧版本存档能迁移读出", migrated != null, "迁移失败：" + error);
                if (migrated != null)
                {
                    r.Expect("Save/迁移后补上 rngState", migrated.Has("rngState"), "没补 rngState");
                    r.ExpectEq("Save/迁移保留原字段", migrated.NumberOr("elapsedSeconds", 0), 3.0);
                }

                // ---- 缺迁移函数时报错而不是乱读 ----
                JsonValue future = JsonValue.NewObject();
                future.Set("magic", JsonValue.String(SaveSystem.Magic));
                future.Set("schemaVersion", JsonValue.Number(999));
                future.Set("savedAtUnix", JsonValue.Number(1));
                future.Set("payload", JsonValue.NewObject());
                future.Set("checksum", JsonValue.String(SaveSystem.ComputeChecksum("{}")));
                string futurePath = Path.Combine(dir, "future.szdq");
                File.WriteAllText(futurePath, future.ToJson());
                JsonValue futureLoaded = SaveSystem.Load(futurePath, out error);
                r.Expect("Save/未来版本拒绝读出", futureLoaded == null, "竟然读出了未来版本");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        // ==================================================================
        // 工具
        // ==================================================================

        /// <summary>从 M0 生成器源码里抠出 private const 数值（等价性对照的「硬编码侧」）。</summary>
        private static Dictionary<string, double> ExtractConstants(string path)
        {
            Dictionary<string, double> result = new Dictionary<string, double>();
            if (!File.Exists(path)) return result;

            MatchCollection matches = Regex.Matches(File.ReadAllText(path),
                @"private\s+const\s+(?:float|int)\s+([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(-?[0-9]+(?:\.[0-9]+)?)f?\s*;");
            for (int i = 0; i < matches.Count; i++)
            {
                double v;
                if (double.TryParse(matches[i].Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                    result[matches[i].Groups[1].Value] = v;
            }
            return result;
        }

        /// <summary>按 "a.b.c" 取 JSON 里的值。</summary>
        private static JsonValue ResolvePath(JsonValue root, string path)
        {
            JsonValue current = root;
            string[] parts = path.Split('.');
            for (int i = 0; i < parts.Length; i++)
            {
                if (current == null) return null;
                current = current[parts[i]];
            }
            return current;
        }
    }
}
