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

        public int LampCount { get { return (int)Num(Lamps, "count"); } }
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

        public int BuildingCount { get { return (int)Num(Buildings, "count"); } }
        public int Seed { get { return (int)Num(Buildings, "seed"); } }

        private JsonValue Probes { get { return Root["reflectionProbes"]; } }

        public int ProbeCount { get { return (int)Num(Probes, "count"); } }
        public float ProbeX { get { return Num(Probes, "x"); } }
        public float ProbeY { get { return Num(Probes, "y"); } }

        private static float Num(JsonValue parent, string key)
        {
            if (parent == null) return 0f;
            return (float)parent.NumberOr(key, 0.0);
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
