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

            return new RouteSpec(root);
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
