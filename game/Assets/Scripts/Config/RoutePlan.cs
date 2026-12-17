using System;
using System.Collections.Generic;
using SZDQ.Core;

namespace SZDQ.Config
{
    /// <summary>几何体形状。</summary>
    public enum RouteShape
    {
        Box,
        Cylinder
    }

    /// <summary>
    /// 反射探针：没有网格的空物体，只带一个 <c>ReflectionProbe</c> 组件。
    /// </summary>
    public sealed class RouteProbe
    {
        public string Name;
        public float X, Y, Z;
        public float SX, SY, SZ;

        public override string ToString()
        {
            return string.Format("{0} pos=({1:F3},{2:F3},{3:F3}) size=({4:F3},{5:F3},{6:F3})",
                Name, X, Y, Z, SX, SY, SZ);
        }
    }

    /// <summary>
    /// 路段几何计划里的一个物体。
    ///
    /// 字段与 Unity Transform 对齐：<see cref="X"/>/<see cref="Y"/>/<see cref="Z"/> 是 localPosition，
    /// <see cref="SX"/>/<see cref="SY"/>/<see cref="SZ"/> 是 localScale。
    /// 圆柱的 scale 沿用 Unity 原始圆柱（高 2、直径 1）的换算：scale.y = 高度的一半。
    /// </summary>
    public sealed class RouteObject
    {
        public string Name;
        public string Group;
        public RouteShape Shape;
        public float X, Y, Z;
        public float SX, SY, SZ;

        public override string ToString()
        {
            return string.Format("{0} [{1}] pos=({2:F3},{3:F3},{4:F3}) scale=({5:F3},{6:F3},{7:F3})",
                Name, Group, X, Y, Z, SX, SY, SZ);
        }
    }

    /// <summary>
    /// 路段几何计划：一组待实例化的物体（按材质分组）。
    ///
    /// 这一层是「JSON 描述 → 具体几何」的唯一实现，
    /// 数值全部来自 <see cref="RouteSpec"/>，自身不含任何魔数。
    /// </summary>
    public sealed class RoutePlan
    {
        private readonly List<RouteObject> _objects = new List<RouteObject>();
        private readonly List<RouteProbe> _probes = new List<RouteProbe>();

        public IReadOnlyList<RouteObject> Objects
        {
            get { return _objects; }
        }

        /// <summary>反射探针（无网格物体）。</summary>
        public IReadOnlyList<RouteProbe> Probes
        {
            get { return _probes; }
        }

        /// <summary>按名字取物体；取不到返回 null。</summary>
        public RouteObject Find(string name)
        {
            for (int i = 0; i < _objects.Count; i++)
            {
                if (_objects[i].Name == name) return _objects[i];
            }
            return null;
        }

        /// <summary>统计某材质组的物体数。</summary>
        public int CountOf(string group)
        {
            int n = 0;
            for (int i = 0; i < _objects.Count; i++)
            {
                if (_objects[i].Group == group) n++;
            }
            return n;
        }

        internal void Add(RouteObject o)
        {
            _objects.Add(o);
        }

        internal void AddProbe(RouteProbe p)
        {
            _probes.Add(p);
        }
    }

    /// <summary>
    /// 由路段描述生成几何计划。
    ///
    /// 公式与 M0 的硬编码生成器（game/Assets/Editor/M0SceneBuilder.cs）逐条对齐，
    /// 差别只有「常量来自 JSON 而不是 C#」。
    /// 覆盖范围：路面、路口路面、非机动车道、人行道、路缘、标线、护栏、路灯、建筑体块、反射探针。
    /// 不覆盖（仍由 M0 生成器负责）：主角电鸡、AI 车流、HUD。
    ///
    /// 建筑体块用 <see cref="LegacyRandom"/> 而不是 <see cref="System.Random"/>：
    /// 后者在 .NET 6 与 Unity Mono 上序列不同，会让「离线自检」与「引擎实跑」给出两套街景，
    /// 也和 M0 现有的街景对不上。LegacyRandom 复刻 Mono 的经典算法，序列逐位相同，街景不变。
    /// </summary>
    public static class RoutePlanBuilder
    {
        /// <summary>材质分组名（与 M0 的材质组一一对应）。</summary>
        public const string GroupRoad = "Road";
        public const string GroupSidewalk = "Sidewalk";
        public const string GroupMarkingWhite = "MarkingWhite";
        public const string GroupMarkingYellow = "MarkingYellow";
        public const string GroupMetal = "Metal";
        public const string GroupPole = "Pole";
        public const string GroupLampHead = "LampHead";
        public const string GroupBuildingA = "BuildingA";
        public const string GroupBuildingB = "BuildingB";
        public const string GroupBuildingC = "BuildingC";

        public static RoutePlan Build(RouteSpec spec)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));

            RoutePlan plan = new RoutePlan();
            BuildRoadSurface(plan, spec);
            BuildMarkings(plan, spec);
            BuildGuardrail(plan, spec);
            BuildLamps(plan, spec);
            BuildBuildings(plan, spec);
            BuildProbes(plan, spec);
            return plan;
        }

        // ------------------------------------------------------------------
        // 路面 / 人行道 / 路缘
        // ------------------------------------------------------------------

        private static void BuildRoadSurface(RoutePlan plan, RouteSpec spec)
        {
            float length = spec.LengthM;
            float half = spec.IntersectionWidthM * 0.5f;
            // 2026-12-17 修：两段长度以路口中心 IntersectionZ 为缺口中心（原来把缺口放在 z=0 两端，
            // 路口处反而不断开，与护栏/Lamps 的 IntersectionZ 口径不一致）。
            float segA = spec.IntersectionZ - half;
            float segB = length - spec.IntersectionZ - half;

            // 机动车道：整段铺过路口。
            Add(plan, GroupRoad, "MotorLane", RouteShape.Box,
                0f, spec.MotorLaneY, length * 0.5f,
                spec.MotorLaneWidthM, spec.RoadThicknessM, length);

            // 路口横向路面：沿 Z 宽 crossLength，沿 X 宽 intersectionWidth。
            Add(plan, GroupRoad, "Intersection", RouteShape.Box,
                0f, spec.IntersectionY, spec.IntersectionZ,
                spec.IntersectionCrossLengthM, spec.RoadThicknessM, spec.IntersectionWidthM);

            // 非机动车道被路口断开，分两段。
            AddSegmented(plan, GroupRoad, "NonMotorLane", spec.NonMotorLaneCenterX, spec.NonMotorLaneY,
                spec.NonMotorLaneWidthM, spec.RoadThicknessM, segA, segB, length);

            // 两侧人行道。
            AddSegmented(plan, GroupSidewalk, "SidewalkRight", spec.SidewalkCenterX, spec.SidewalkY,
                spec.SidewalkWidthM, spec.SidewalkThicknessM, segA, segB, length);
            AddSegmented(plan, GroupSidewalk, "SidewalkLeft", -spec.SidewalkCenterX, spec.SidewalkY,
                spec.SidewalkWidthM, spec.SidewalkThicknessM, segA, segB, length);

            // 路缘石：机动车道与非机动车道之间。
            AddSegmented(plan, GroupSidewalk, "Curb", spec.CurbX, spec.CurbY,
                spec.CurbThicknessM, spec.CurbHeightM, segA, segB, length);
            AddSegmented(plan, GroupSidewalk, "CurbLeft", -spec.CurbX, spec.CurbY,
                spec.CurbThicknessM, spec.CurbHeightM, segA, segB, length);
        }

        /// <summary>按路口把一条长条切成两段：A 从 0 到 segA，B 从 length-segB 到 length（缺口在路口）。</summary>
        private static void AddSegmented(RoutePlan plan, string group, string name, float x, float y,
            float sizeX, float sizeY, float segA, float segB, float length)
        {
            Add(plan, group, name + "_A", RouteShape.Box, x, y, segA * 0.5f, sizeX, sizeY, segA);
            Add(plan, group, name + "_B", RouteShape.Box, x, y, length - segB * 0.5f, sizeX, sizeY, segB);
        }

        // ------------------------------------------------------------------
        // 标线
        // ------------------------------------------------------------------

        private static void BuildMarkings(RoutePlan plan, RouteSpec spec)
        {
            float length = spec.LengthM;
            float half = spec.IntersectionWidthM * 0.5f;
            float segA = spec.IntersectionZ - half;
            float segB = length - spec.IntersectionZ - half;
            float y = spec.MarkingY;
            float thickness = spec.MarkingThicknessM;

            // 中心双黄实线，路口处断开。
            for (int side = 0; side < 2; side++)
            {
                float x = side == 0 ? -spec.CenterLineOffsetX : spec.CenterLineOffsetX;
                Add(plan, GroupMarkingYellow, "CenterYellow_" + side + "_A", RouteShape.Box,
                    x, y, segA * 0.5f, spec.CenterLineWidthM, thickness, segA);
                Add(plan, GroupMarkingYellow, "CenterYellow_" + side + "_B", RouteShape.Box,
                    x, y, length - segB * 0.5f, spec.CenterLineWidthM, thickness, segB);
            }

            // 非机动车道两条边线（白）。
            float laneHalf = spec.NonMotorLaneWidthM * 0.5f;
            for (int side = 0; side < 2; side++)
            {
                float x = spec.NonMotorLaneCenterX + (side == 0 ? -laneHalf : laneHalf);
                Add(plan, GroupMarkingWhite, "BikeLaneEdge_" + side + "_A", RouteShape.Box,
                    x, y, segA * 0.5f, spec.BikeEdgeWidthM, thickness, segA);
                Add(plan, GroupMarkingWhite, "BikeLaneEdge_" + side + "_B", RouteShape.Box,
                    x, y, length - segB * 0.5f, spec.BikeEdgeWidthM, thickness, segB);
            }

            // 路口停止线：紧贴路口南北两侧各一条（2026-12-17 修：原来以 z=0 为基准，落到起点/终点附近）。
            Add(plan, GroupMarkingWhite, "StopLine_A", RouteShape.Box,
                0f, y, spec.IntersectionZ - half - spec.StopLineOffsetM, spec.MotorLaneWidthM, thickness, spec.StopLineDepthM);
            Add(plan, GroupMarkingWhite, "StopLine_B", RouteShape.Box,
                0f, y, spec.IntersectionZ + half + spec.StopLineOffsetM, spec.MotorLaneWidthM, thickness, spec.StopLineDepthM);
        }

        // ------------------------------------------------------------------
        // 矮护栏
        // ------------------------------------------------------------------

        private static void BuildGuardrail(RoutePlan plan, RouteSpec spec)
        {
            float half = spec.IntersectionWidthM * 0.5f;
            float[] railHeights = spec.RailHeightsM;
            string[] railNames = { "Top", "Mid" };

            int idx = 0;
            for (int s = 0; s < 2; s++)
            {
                float start = s == 0 ? 0f : spec.IntersectionZ + half;
                float end = s == 0 ? spec.IntersectionZ - half : spec.LengthM;
                float len = end - start;
                if (len <= 0.5f) continue;
                float cz = start + len * 0.5f;

                // 两道横杆。
                for (int r = 0; r < railHeights.Length; r++)
                {
                    string railName = railNames[r < railNames.Length ? r : railNames.Length - 1];
                    Add(plan, GroupMetal, "Rail_" + railName + "_" + idx, RouteShape.Box,
                        spec.CurbX, railHeights[r], cz,
                        spec.RailThicknessM, spec.RailThicknessM, len);
                }

                // 立柱每 postSpacingM 一根。
                int posts = (int)Math.Floor(len / spec.PostSpacingM);
                for (int p = 0; p <= posts; p++)
                {
                    float z = start + p * spec.PostSpacingM;
                    if (z > end) break;
                    Add(plan, GroupMetal, "Post_" + idx + "_" + p, RouteShape.Box,
                        spec.CurbX, spec.PostY, z,
                        spec.PostThicknessM, spec.PostHeightM, spec.PostThicknessM);
                }
                idx++;
            }
        }

        // ------------------------------------------------------------------
        // 路灯
        // ------------------------------------------------------------------

        private static void BuildLamps(RoutePlan plan, RouteSpec spec)
        {
            int count = spec.LampCount;
            float spacing = spec.LengthM / (count + 1);
            for (int i = 0; i < count; i++)
            {
                float z = spacing * (i + 1);
                // 路口附近不放灯杆，避免灯杆插在路口里。
                if (Math.Abs(z - spec.IntersectionZ) < spec.IntersectionWidthM * 0.5f + spec.LampAvoidExtraM)
                    z += spec.LampAvoidOffsetM;

                // 灯杆：圆柱，Unity 原始圆柱高 2，scale.y 取高度的一半。
                Add(plan, GroupPole, "Pole_" + i, RouteShape.Cylinder,
                    spec.LampPoleX, spec.LampPoleY, z,
                    spec.LampPoleDiameterM, spec.LampPoleHeightM * 0.5f, spec.LampPoleDiameterM);

                // 灯臂伸向非机动车道上方。
                Add(plan, GroupPole, "Arm_" + i, RouteShape.Box,
                    spec.LampArmX, spec.LampArmY, z,
                    spec.LampArmLengthM, spec.LampArmThicknessM, spec.LampArmThicknessM);

                // 灯头：自发光。
                Add(plan, GroupLampHead, "Head_" + i, RouteShape.Box,
                    spec.LampHeadX, spec.LampHeadY, z,
                    spec.LampHeadSizeX, spec.LampHeadSizeY, spec.LampHeadSizeZ);
            }
        }

        // ------------------------------------------------------------------
        // 建筑体块（近景掠过参照物 + 反射内容）
        // ------------------------------------------------------------------

        /// <summary>
        /// 复刻 M0 的建筑摆放：沿 Z 每 <c>zStepM</c> 一排，每排左右各一栋，
        /// 尺寸由种子随机给出，M0 用的是 <c>System.Random(Seed)</c>。
        ///
        /// 调用顺序必须与 M0 完全一致（每次都取三个随机数再判断是否越界），
        /// 否则随机序列会错位、街景会变。
        /// </summary>
        private static void BuildBuildings(RoutePlan plan, RouteSpec spec)
        {
            int count = spec.BuildingCount;
            LegacyRandom rng = new LegacyRandom(spec.Seed);

            int placed = 0;
            float z = spec.BuildingZStartM;
            while (placed < count && z < spec.LengthM - spec.BuildingZEndMarginM)
            {
                for (int side = 0; side < 2 && placed < count; side++)
                {
                    float w = spec.BuildingWidthMinM + (float)rng.NextDouble() * spec.BuildingWidthRangeM;
                    float d = spec.BuildingDepthMinM + (float)rng.NextDouble() * spec.BuildingDepthRangeM;
                    float h = spec.BuildingHeightMinM + (float)rng.NextDouble() * spec.BuildingHeightRangeM;

                    // 左右两侧各自贴人行道外沿摆放。
                    float cx = side == 0 ? spec.BuildingEdgeX + w * 0.5f : -spec.BuildingEdgeX - w * 0.5f;
                    float cz = z + d * 0.5f;
                    if (cz > spec.LengthM - spec.BuildingCzEndMarginM) break;

                    string group = placed % 3 == 0 ? GroupBuildingA : (placed % 3 == 1 ? GroupBuildingB : GroupBuildingC);

                    Add(plan, group, "Building_" + placed, RouteShape.Box,
                        cx, h * 0.5f, cz, w, h, d);

                    // 楼顶挑檐，让天际线不是纯方块。
                    Add(plan, group, "Cornice_" + placed, RouteShape.Box,
                        cx, h + spec.BuildingCorniceYOffsetM, cz,
                        w + spec.BuildingCorniceExpandM, spec.BuildingCorniceHeightM, d + spec.BuildingCorniceExpandM);

                    placed++;
                }
                z += spec.BuildingZStepM;
            }
        }

        // ------------------------------------------------------------------
        // 反射探针（湿地面反射的来源）
        // ------------------------------------------------------------------

        private static void BuildProbes(RoutePlan plan, RouteSpec spec)
        {
            int count = spec.ProbeCount;
            if (count <= 0) return;

            float sizeZ = spec.LengthM / count;
            for (int i = 0; i < count; i++)
            {
                RouteProbe p = new RouteProbe();
                p.Name = "ReflectionProbe_" + i;
                p.X = spec.ProbeX;
                p.Y = spec.ProbeY;
                p.Z = sizeZ * (i + 0.5f);
                p.SX = spec.ProbeSizeX;
                p.SY = spec.ProbeSizeY;
                p.SZ = sizeZ;
                plan.AddProbe(p);
            }
        }

        private static void Add(RoutePlan plan, string group, string name, RouteShape shape,
            float x, float y, float z, float sx, float sy, float sz)
        {
            RouteObject o = new RouteObject();
            o.Name = name;
            o.Group = group;
            o.Shape = shape;
            o.X = x; o.Y = y; o.Z = z;
            o.SX = sx; o.SY = sy; o.SZ = sz;
            plan.Add(o);
        }
    }
}
