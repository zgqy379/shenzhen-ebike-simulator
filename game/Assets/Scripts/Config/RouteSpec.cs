using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace SZDQ.Config
{
    /// <summary>
    /// 路段描述（Config 层的数据模型）。
    ///
    /// 这一层只做「读 JSON + 按 schema 校验 + 取值」，不含任何几何逻辑；
    /// 几何在 <see cref="RoutePlanBuilder"/> 里，存档在 Save 模块里。
    ///
    /// 配置目录放在 <c>game/Config/</c>（不在 Assets 下），编辑器与测试按路径读；
    /// 运行时接入（拷进 StreamingAssets / 打包）留到 Phase 2+。
    /// </summary>
    public sealed class RouteSpec
    {
        /// <summary>按 S3 契约校验的段 id；其它段（如 m0_equivalent 的 200 m / 1.8 m）不受这些数字约束。</summary>
        public const string S3SegmentId = "s3_main_road";

        /// <summary>S3 四子段长度（m），顺序固定：直行 / 路口 / 跨线桥 / 出段。</summary>
        public static readonly double[] S3SegmentLengthsM = { 300.0, 120.0, 200.0, 180.0 };

        /// <summary>配置根 JSON。</summary>
        public JsonValue Root { get; private set; }

        public RouteSpec(JsonValue root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            Root = root;
        }

        /// <summary>
        /// 从磁盘读路段描述并按 schema 校验。
        /// </summary>
        /// <returns>校验通过返回 spec；失败返回 null，错误写进 <paramref name="errors"/>。</returns>
        public static RouteSpec Load(string segmentPath, string schemaPath, out List<string> errors)
        {
            errors = new List<string>();

            JsonValue schema;
            string schemaError;
            if (!Json.TryParse(File.ReadAllText(schemaPath), out schema, out schemaError))
            {
                errors.Add("schema 文件解析失败：" + schemaPath + "：" + schemaError);
                return null;
            }

            JsonValue root;
            string rootError;
            if (!Json.TryParse(File.ReadAllText(segmentPath), out root, out rootError))
            {
                errors.Add("路段文件解析失败：" + segmentPath + "：" + rootError);
                return null;
            }

            errors.AddRange(JsonSchema.Validate(root, schema));
            if (errors.Count > 0) return null;

            // schema 只覆盖单字段约束；S3 的总长/四段/连续性是跨字段契约，
            // 必须在这里（生产加载路径）拦住，不能只靠离线自检兜底。
            List<string> contractErrors;
            if (!ValidateSegmentContract(root, out contractErrors))
            {
                errors.AddRange(contractErrors);
                return null;
            }

            return new RouteSpec(root);
        }

        /// <summary>
        /// per-segment 契约校验：只对 <see cref="S3SegmentId"/> 生效。
        ///
        /// 自写的 draft-07 子集不支持跨字段约束（startM 连续性、子段总和），
        /// 也不支持按 id 分支的 if/then，所以这部分放在生产加载代码里。
        /// 数值只对本段生效，m0_equivalent 等其它段照旧通过。
        /// </summary>
        public static bool ValidateSegmentContract(JsonValue root, out List<string> errors)
        {
            errors = new List<string>();
            if (root == null)
            {
                errors.Add("契约校验：路段根节点为空");
                return false;
            }

            if (!string.Equals(root.StringOr("id", string.Empty), S3SegmentId, StringComparison.Ordinal))
                return true;

            JsonValue road = root["road"];
            double length = road == null ? 0.0 : road.NumberOr("lengthM", 0.0);
            if (Math.Abs(length - 800.0) > 1e-4)
                errors.Add("S3 契约：road.lengthM 必须为 800 m（实际 " + F(length) + "）");

            double nonMotorWidth = road == null ? 0.0 : road.NumberOr("nonMotorLaneWidthM", 0.0);
            if (Math.Abs(nonMotorWidth - 1.9) > 1e-4)
                errors.Add("S3 契约：road.nonMotorLaneWidthM 必须为 1.9 m（实际 " + F(nonMotorWidth) + "）");

            JsonValue profile = root["roadProfile"];
            if (profile == null || profile.Kind != JsonKind.Object)
            {
                errors.Add("S3 契约：缺少 roadProfile 对象");
            }
            else
            {
                double profileBikeWidth = profile.NumberOr("bikeLaneWidthM", 0.0);
                if (Math.Abs(profileBikeWidth - 1.9) > 1e-4)
                    errors.Add("S3 契约：roadProfile.bikeLaneWidthM 必须为 1.9 m（实际 " + F(profileBikeWidth) + "）");
            }

            JsonValue subs = root["subSegments"];
            if (subs == null || subs.Kind != JsonKind.Array || subs.Items.Count != S3SegmentLengthsM.Length)
            {
                errors.Add("S3 契约：subSegments 必须恰好 " + S3SegmentLengthsM.Length + " 段");
                return errors.Count == 0;
            }

            double cursor = 0.0;
            for (int i = 0; i < S3SegmentLengthsM.Length; i++)
            {
                JsonValue sub = subs.Items[i];
                if (sub == null || sub.Kind != JsonKind.Object)
                {
                    errors.Add("S3 契约：第 " + i + " 段不是对象");
                    continue;
                }

                double start = sub.NumberOr("startM", -1.0);
                double segmentLength = sub.NumberOr("lengthM", -1.0);
                if (Math.Abs(start - cursor) > 1e-4)
                    errors.Add("S3 契约：第 " + i + " 段 startM 应承接上一段末尾 " + F(cursor) + "（实际 " + F(start) + "）");
                if (Math.Abs(segmentLength - S3SegmentLengthsM[i]) > 1e-4)
                    errors.Add("S3 契约：第 " + i + " 段 lengthM 应为 " + F(S3SegmentLengthsM[i]) + "（实际 " + F(segmentLength) + "）");

                cursor += segmentLength;
            }

            if (Math.Abs(cursor - 800.0) > 1e-4)
                errors.Add("S3 契约：四子段合计必须为 800 m（实际 " + F(cursor) + "）");

            return errors.Count == 0;
        }

        private static string F(double value)
        {
            return value.ToString("0.####", CultureInfo.InvariantCulture);
        }

        // ---------------- 顶层 ----------------

        public int SchemaVersion { get { return (int)Root.NumberOr("schemaVersion", 0); } }
        public string Id { get { return Root.StringOr("id", string.Empty); } }
        public string Description { get { return Root.StringOr("description", string.Empty); } }

        // ---------------- 道路 ----------------

        private JsonValue Road { get { return Root["road"]; } }

        public float LengthM { get { return Num(Road, "lengthM"); } }
        public float MotorLaneWidthM { get { return Num(Road, "motorLaneWidthM"); } }
        public float NonMotorLaneCenterX { get { return Num(Road, "nonMotorLaneCenterX"); } }
        public float NonMotorLaneWidthM { get { return Num(Road, "nonMotorLaneWidthM"); } }
        public float CurbX { get { return Num(Road, "curbX"); } }
        public float SidewalkCenterX { get { return Num(Road, "sidewalkCenterX"); } }
        public float SidewalkWidthM { get { return Num(Road, "sidewalkWidthM"); } }

        public float RoadThicknessM { get { return Num(Road, "thicknessM"); } }
        public float MotorLaneY { get { return Num(Road, "motorLaneY"); } }
        public float IntersectionY { get { return Num(Road, "intersectionY"); } }
        public float NonMotorLaneY { get { return Num(Road, "nonMotorLaneY"); } }
        public float SidewalkY { get { return Num(Road, "sidewalkY"); } }
        public float SidewalkThicknessM { get { return Num(Road, "sidewalkThicknessM"); } }
        public float CurbY { get { return Num(Road, "curbY"); } }
        public float CurbHeightM { get { return Num(Road, "curbHeightM"); } }
        public float CurbThicknessM { get { return Num(Road, "curbThicknessM"); } }

        // ---------------- 路口 ----------------

        private JsonValue Intersection { get { return Root["intersection"]; } }

        public float IntersectionZ { get { return Num(Intersection, "centerZ"); } }
        public float IntersectionWidthM { get { return Num(Intersection, "widthM"); } }
        public float IntersectionCrossLengthM { get { return Num(Intersection, "crossLengthM"); } }

        // ---------------- 标线 ----------------

        private JsonValue Markings { get { return Root["markings"]; } }

        public float MarkingY { get { return Num(Markings, "y"); } }
        public float MarkingThicknessM { get { return Num(Markings, "thicknessM"); } }
        public float CenterLineOffsetX { get { return Num(Markings, "centerLineOffsetX"); } }
        public float CenterLineWidthM { get { return Num(Markings, "centerLineWidthM"); } }
        public float BikeEdgeWidthM { get { return Num(Markings, "bikeEdgeWidthM"); } }
        public float StopLineDepthM { get { return Num(Markings, "stopLineDepthM"); } }
        public float StopLineOffsetM { get { return Num(Markings, "stopLineOffsetM"); } }

        // ---------------- 护栏 ----------------

        private JsonValue Guardrail { get { return Root["guardrail"]; } }

        public float[] RailHeightsM
        {
            get
            {
                JsonValue arr = Guardrail == null ? null : Guardrail["railHeightsM"];
                List<float> list = new List<float>();
                if (arr != null && arr.Kind == JsonKind.Array)
                {
                    for (int i = 0; i < arr.Items.Count; i++) list.Add((float)arr.Items[i].NumberValue);
                }
                return list.ToArray();
            }
        }

        public float RailThicknessM { get { return Num(Guardrail, "railThicknessM"); } }
        public float PostSpacingM { get { return Num(Guardrail, "postSpacingM"); } }
        public float PostHeightM { get { return Num(Guardrail, "postHeightM"); } }
        public float PostThicknessM { get { return Num(Guardrail, "postThicknessM"); } }
        public float PostY { get { return Num(Guardrail, "postY"); } }

        // ---------------- 路灯 ----------------

        private JsonValue Lamps { get { return Root["lamps"]; } }

        public int LampCount { get { return (int)NumD(Lamps, "count"); } }
        public float LampAvoidExtraM { get { return Num(Lamps, "avoidIntersectionExtraM"); } }
        public float LampAvoidOffsetM { get { return Num(Lamps, "intersectionAvoidOffsetM"); } }
        public float LampPoleX { get { return Num(Lamps, "poleX"); } }
        public float LampPoleY { get { return Num(Lamps, "poleY"); } }
        public float LampPoleHeightM { get { return Num(Lamps, "poleHeightM"); } }
        public float LampPoleDiameterM { get { return Num(Lamps, "poleDiameterM"); } }
        public float LampArmX { get { return Num(Lamps, "armX"); } }
        public float LampArmY { get { return Num(Lamps, "armY"); } }
        public float LampArmLengthM { get { return Num(Lamps, "armLengthM"); } }
        public float LampArmThicknessM { get { return Num(Lamps, "armThicknessM"); } }
        public float LampHeadX { get { return Num(Lamps, "headX"); } }
        public float LampHeadY { get { return Num(Lamps, "headY"); } }
        public float LampHeadSizeX { get { return Num(Lamps, "headSizeX"); } }
        public float LampHeadSizeY { get { return Num(Lamps, "headSizeY"); } }
        public float LampHeadSizeZ { get { return Num(Lamps, "headSizeZ"); } }

        // ---------------- 建筑与探针 ----------------

        private JsonValue Buildings { get { return Root["buildings"]; } }

        public int BuildingCount { get { return (int)NumD(Buildings, "count"); } }

        /// <summary>
        /// 建筑随机种子。
        ///
        /// 这里必须走 double 通道，不能走 <see cref="Num"/> 的 float 通道：
        /// float 只有 24 位尾数，20261213 这种量级会被舍入成 20261212，
        /// 种子一变，街景就变了（这一条踩过：比对时 40 栋建筑全错位）。
        /// </summary>
        public int Seed { get { return (int)NumD(Buildings, "seed"); } }

        /// <summary>建筑贴人行道外沿的横向基准（体块中心 = 基准 ± 半宽）。</summary>
        public float BuildingEdgeX { get { return Num(Buildings, "edgeX"); } }
        public float BuildingWidthMinM { get { return Num(Buildings, "widthMinM"); } }
        public float BuildingWidthRangeM { get { return Num(Buildings, "widthRangeM"); } }
        public float BuildingDepthMinM { get { return Num(Buildings, "depthMinM"); } }
        public float BuildingDepthRangeM { get { return Num(Buildings, "depthRangeM"); } }
        public float BuildingHeightMinM { get { return Num(Buildings, "heightMinM"); } }
        public float BuildingHeightRangeM { get { return Num(Buildings, "heightRangeM"); } }
        /// <summary>第一排建筑的 Z 起点。</summary>
        public float BuildingZStartM { get { return Num(Buildings, "zStartM"); } }
        /// <summary>每排建筑沿 Z 的步进。</summary>
        public float BuildingZStepM { get { return Num(Buildings, "zStepM"); } }
        /// <summary>末排之前的 Z 余量（决定还要不要再摆一排）。</summary>
        public float BuildingZEndMarginM { get { return Num(Buildings, "zEndMarginM"); } }
        /// <summary>建筑中心 Z 的上界余量。</summary>
        public float BuildingCzEndMarginM { get { return Num(Buildings, "czEndMarginM"); } }
        /// <summary>楼顶挑檐相对体块的四周外扩。</summary>
        public float BuildingCorniceExpandM { get { return Num(Buildings, "corniceExpandM"); } }
        /// <summary>楼顶挑檐厚度。</summary>
        public float BuildingCorniceHeightM { get { return Num(Buildings, "corniceHeightM"); } }
        /// <summary>楼顶挑檐中心相对体块顶面的抬高。</summary>
        public float BuildingCorniceYOffsetM { get { return Num(Buildings, "corniceYOffsetM"); } }

        private JsonValue Probes { get { return Root["reflectionProbes"]; } }

        public int ProbeCount { get { return (int)NumD(Probes, "count"); } }
        public float ProbeX { get { return Num(Probes, "x"); } }
        public float ProbeY { get { return Num(Probes, "y"); } }
        /// <summary>探针盒的 X 尺寸。</summary>
        public float ProbeSizeX { get { return Num(Probes, "sizeX"); } }
        /// <summary>探针盒的 Y 尺寸。</summary>
        public float ProbeSizeY { get { return Num(Probes, "sizeY"); } }

        private static float Num(JsonValue parent, string key)
        {
            if (parent == null) return 0f;
            return (float)parent.NumberOr(key, 0.0);
        }

        /// <summary>走 double 通道取数：整数种子等不能经过 float（会丢精度）。</summary>
        private static double NumD(JsonValue parent, string key)
        {
            if (parent == null) return 0.0;
            return parent.NumberOr(key, 0.0);
        }

        /// <summary>把整份描述转成 JSON 文本（回写用）。</summary>
        public string ToJson()
        {
            return Root.ToJson();
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "RouteSpec({0}, schemaVersion={1})", Id, SchemaVersion);
        }
    }
}
