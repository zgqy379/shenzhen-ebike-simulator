using System;
using System.Collections.Generic;
using System.IO;
using SZDQ.Config;
using SZDQ.World;

namespace SZDQ.Tests.Shared
{
    /// <summary>
    /// S3 800 m 主干道段描述的离线断言。
    ///
    /// 只验证「描述能被现有纯 C# 链路吃下 + 口径正确 + 计划规模合理」，
    /// 不验证引擎场景（那段需要团结编辑器，本轮明确不跑）。
    /// 断言与数据分离：路由段路径来自 <see cref="RouteSegmentLoader"/> 的同源常量，
    /// 不在这里复制第二份默认路径魔数。
    /// </summary>
    public static class S3SegmentChecks
    {
        public const string SegmentRelative = "Config/Route/s3_main_road.segment.json";
        private const string SchemaRelative = "Config/Schema/route-segment.schema.json";

        private static readonly string[] ExpectedSegmentIds =
        {
            "straight_three_separation", "signal_intersection", "overpass", "exit"
        };

        private static readonly double[] ExpectedSegmentLengths = { 300.0, 120.0, 200.0, 180.0 };

        public static void RunAll(string gameDir, CheckReport r)
        {
            string segmentPath = Path.Combine(gameDir, SegmentRelative.Replace('/', Path.DirectorySeparatorChar));
            string schemaPath = Path.Combine(gameDir, SchemaRelative.Replace('/', Path.DirectorySeparatorChar));

            if (!r.Expect("S3/段描述文件存在", File.Exists(segmentPath), segmentPath) ||
                !r.Expect("S3/schema 文件存在", File.Exists(schemaPath), schemaPath))
            {
                return;
            }

            // ---------- 经由 loader 加载（与编辑器/运行时同一入口）----------
            RouteSegmentLoader loader = new RouteSegmentLoader();
            RoutePlan loaderPlan;
            string loaderError;
            if (!r.Expect("S3/RouteSegmentLoader.LoadPlan 成功",
                    loader.LoadPlan(segmentPath, schemaPath, out loaderPlan, out loaderError),
                    loaderError ?? "未知错误"))
            {
                return;
            }

            List<string> errors;
            RouteSpec spec = RouteSpec.Load(segmentPath, schemaPath, out errors);
            if (!r.Expect("S3/RouteSpec.Load 按 schema 通过", spec != null,
                    errors.Count == 0 ? "载入失败" : string.Join("；", errors.ToArray())))
            {
                return;
            }

            RoutePlan plan = RoutePlanBuilder.Build(spec);
            r.Expect("S3/RoutePlanBuilder.Build 产出物体", plan != null && plan.Objects.Count > 0,
                "plan=null 或物体数 0");

            // ---------- 长度与断面 ----------
            r.ExpectEq("S3/全长 800 m", spec.LengthM, 800.0);
            r.ExpectEq("S3/非机动车道净宽 1.9 m", spec.NonMotorLaneWidthM, 1.9);

            JsonValue profile = spec.Root["roadProfile"];
            if (!r.Expect("S3/roadProfile 存在", profile != null && profile.Kind == JsonKind.Object,
                    "缺少 roadProfile 对象"))
            {
                return;
            }

            r.ExpectEq("S3/半幅 17.2 m", profile.NumberOr("halfWidthM", 0), 17.2);
            r.ExpectEq("S3/单向三车道", profile.NumberOr("lanesPerDirection", 0), 3);
            r.ExpectEq("S3/车道宽 3.5 m", profile.NumberOr("laneWidthM", 0), 3.5);
            r.ExpectEq("S3/中央分隔带 2.0 m", profile.NumberOr("medianWidthM", 0), 2.0);
            r.ExpectEq("S3/硬隔离 0.6 m", profile.NumberOr("separatorWidthM", 0), 0.6);
            r.ExpectEq("S3/非机动车道断面净宽 1.9 m", profile.NumberOr("bikeLaneWidthM", 0), 1.9);
            r.ExpectEq("S3/路缘 0.2 m", profile.NumberOr("curbWidthM", 0), 0.2);
            r.ExpectEq("S3/人行道 3.0 m", profile.NumberOr("sidewalkWidthM", 0), 3.0);

            JsonValue offsets = profile["offsetsX"];
            if (r.Expect("S3/横断面偏移表存在", offsets != null && offsets.Kind == JsonKind.Object,
                    "缺少 roadProfile.offsetsX"))
            {
                ExpectOffset(r, "S3/机动车道偏移 [1.0,11.5]", offsets, "carriageway", 1.0, 11.5);
                ExpectOffset(r, "S3/非机动车道偏移 [12.1,14.0]", offsets, "bikeLane", 12.1, 14.0);
                ExpectOffset(r, "S3/人行道偏移 [14.2,17.2]", offsets, "sidewalk", 14.2, 17.2);
            }

            // ---------- 四子段 ----------
            JsonValue subs = spec.Root["subSegments"];
            if (!r.Expect("S3/子段表存在", subs != null && subs.Kind == JsonKind.Array && subs.Items.Count == 4,
                    "subSegments 缺失或不是 4 段"))
            {
                return;
            }

            double sum = 0.0;
            double cursor = 0.0;
            bool layoutOk = true;
            for (int i = 0; i < ExpectedSegmentLengths.Length; i++)
            {
                JsonValue sub = subs.Items[i];
                string id = sub.StringOr("id", string.Empty);
                double startM = sub.NumberOr("startM", -1.0);
                double lengthM = sub.NumberOr("lengthM", -1.0);

                bool oneOk = id == ExpectedSegmentIds[i] &&
                             Math.Abs(startM - cursor) < 1e-4 &&
                             Math.Abs(lengthM - ExpectedSegmentLengths[i]) < 1e-4;
                r.Expect("S3/子段 " + i + " " + ExpectedSegmentIds[i] + " " + ExpectedSegmentLengths[i] + " m",
                    oneOk, "id=" + id + " start=" + startM + " length=" + lengthM);
                if (!oneOk) layoutOk = false;
                cursor += lengthM;
            }
            sum = cursor;
            r.Expect("S3/四子段顺序与起点连续", layoutOk, "子段 id/起点/长度与 300/120/200/180 不一致");
            r.ExpectEq("S3/四子段合计 800 m", sum, 800.0);
            r.ExpectEq("S3/子段合计等于全长", sum, spec.LengthM);

            JsonValue features = spec.Root["sceneFeatures"];
            if (r.Expect("S3/sceneFeatures 存在", features != null && features.Kind == JsonKind.Object,
                    "缺少 sceneFeatures 对象"))
            {
                r.ExpectEq("S3/信号路口 1 处", features.NumberOr("intersectionCount", 0), 1);
                r.ExpectEq("S3/跨线桥 1 座", features.NumberOr("overpassCount", 0), 1);
                r.Expect("S3/桥下净空 5.4 m",
                    Math.Abs(features.NumberOr("overpassClearanceM", 0) - 5.4) < 1e-4,
                    "overpassClearanceM=" + features.NumberOr("overpassClearanceM", 0));
                r.ExpectEq("S3/违停占用点 3 处", features.NumberOr("illegalParkingSpots", 0), 3);
            }

            double crossingZ = spec.IntersectionZ;
            r.Expect("S3/路口中心落在信号子段 300–420 m 内",
                crossingZ >= 300.0 && crossingZ <= 420.0, "crossingZ=" + crossingZ);

            // ---------- 几何计划规模 ----------
            RouteObject motorLane = plan.Find("MotorLane");
            r.Expect("S3/机动车道网格覆盖全段",
                motorLane != null && Math.Abs(motorLane.SZ - 800.0) < 1e-3,
                motorLane == null ? "找不到 MotorLane" : "SZ=" + motorLane.SZ);

            int objectCount = plan.Objects.Count;
            r.Expect("S3/物件数在 200–900 的合理区间", objectCount >= 200 && objectCount <= 900,
                "objectCount=" + objectCount);
            r.ExpectEq("S3/反射探针数 12", plan.Probes.Count, 12);
            r.ExpectEq("S3/探针数与描述一致", plan.Probes.Count, spec.ProbeCount);

            double probeSpan = 0.0;
            for (int i = 0; i < plan.Probes.Count; i++) probeSpan += plan.Probes[i].SZ;
            r.Expect("S3/探针盒覆盖全段 800 m", Math.Abs(probeSpan - 800.0) < 1e-2,
                "probeSpan=" + probeSpan);

            // ---------- schema / 生产契约的反向用例 ----------
            CheckContractGuards(r, segmentPath, schemaPath);

            // ---------- 不破坏既有默认路径 ----------
            RoutePlan defaultPlan;
            string defaultError;
            r.Expect("S3/M0 默认路段仍可加载（未改默认路径）",
                loader.LoadDefaultPlan(gameDir, out defaultPlan, out defaultError),
                defaultError ?? "未知错误");
        }

        /// <summary>
        /// 负向用例：schema 拦不住的跨字段口径必须由生产加载路径拦住；
        /// 同时确认 m0_equivalent 的 200 m / 1.8 m 不被 S3 契约误伤。
        /// </summary>
        private static void CheckContractGuards(CheckReport r, string segmentPath, string schemaPath)
        {
            JsonValue schema = Json.Parse(File.ReadAllText(schemaPath));
            string s3Text = File.ReadAllText(segmentPath);
            List<string> contractErrors;

            JsonValue badWidth = Json.Parse(s3Text);
            badWidth["roadProfile"].Set("bikeLaneWidthM", JsonValue.Number(2.0));
            r.Expect("S3/schema 拒绝非 1.9 m 净宽", JsonSchema.Validate(badWidth, schema).Count > 0,
                "bikeLaneWidthM=2.0 竟通过 schema");

            JsonValue badCount = Json.Parse(s3Text);
            JsonValue extra = JsonValue.NewObject();
            extra.Set("id", JsonValue.String("extra"));
            extra.Set("kind", JsonValue.String("straight"));
            extra.Set("startM", JsonValue.Number(800));
            extra.Set("lengthM", JsonValue.Number(10));
            badCount["subSegments"].Add(extra);
            r.Expect("S3/schema 拒绝 5 个子段", JsonSchema.Validate(badCount, schema).Count > 0,
                "subSegments=5 竟通过 schema");

            JsonValue badLength = Json.Parse(s3Text);
            badLength["road"].Set("lengthM", JsonValue.Number(799));
            r.Expect("S3/生产契约拒绝非 800 m 全长",
                !RouteSpec.ValidateSegmentContract(badLength, out contractErrors),
                contractErrors.Count == 0 ? "799 m 竟通过生产契约" : "");

            JsonValue badBike = Json.Parse(s3Text);
            badBike["road"].Set("nonMotorLaneWidthM", JsonValue.Number(1.8));
            r.Expect("S3/生产契约拒绝非 1.9 m 净宽",
                !RouteSpec.ValidateSegmentContract(badBike, out contractErrors),
                contractErrors.Count == 0 ? "1.8 m 竟通过生产契约" : "");

            JsonValue badStart = Json.Parse(s3Text);
            badStart["subSegments"].Items[2].Set("startM", JsonValue.Number(421));
            r.Expect("S3/生产契约拒绝子段起点不连续",
                !RouteSpec.ValidateSegmentContract(badStart, out contractErrors),
                contractErrors.Count == 0 ? "起点 421 竟通过生产契约" : "");

            JsonValue badSegmentLength = Json.Parse(s3Text);
            badSegmentLength["subSegments"].Items[0].Set("lengthM", JsonValue.Number(290));
            r.Expect("S3/生产契约拒绝错误子段长度",
                !RouteSpec.ValidateSegmentContract(badSegmentLength, out contractErrors),
                contractErrors.Count == 0 ? "290 m 竟通过生产契约" : "");

            JsonValue good = Json.Parse(s3Text);
            r.Expect("S3/生产契约接受合法 S3 段", RouteSpec.ValidateSegmentContract(good, out contractErrors),
                string.Join("；", contractErrors.ToArray()));

            string m0Path = Path.Combine(Path.GetDirectoryName(segmentPath), "m0_equivalent.segment.json");
            JsonValue m0 = Json.Parse(File.ReadAllText(m0Path));
            r.Expect("S3/生产契约不误伤 m0（200 m / 1.8 m）",
                RouteSpec.ValidateSegmentContract(m0, out contractErrors),
                string.Join("；", contractErrors.ToArray()));
        }

        private static void ExpectOffset(CheckReport r, string name, JsonValue offsets, string key,
            double expectedMin, double expectedMax)
        {
            JsonValue pair = offsets[key];
            bool ok = pair != null && pair.Kind == JsonKind.Array && pair.Items.Count == 2 &&
                      Math.Abs(pair.Items[0].NumberValue - expectedMin) < 1e-4 &&
                      Math.Abs(pair.Items[1].NumberValue - expectedMax) < 1e-4;
            r.Expect(name, ok, ok ? "" : "实际偏移与 " + expectedMin + "/" + expectedMax + " 不符");
        }
    }
}
