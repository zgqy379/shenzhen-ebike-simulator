using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SZDQ.Config;
using UnityEditor;
using UnityEngine;

namespace SZDQ.EditorTools
{
    /// <summary>
    /// 按 JSON 路段描述生成 Unity 场景片段（M1 Phase 1 的「JSON 驱动生成器」）。
    ///
    /// 与 M0SceneBuilder 的关系：
    ///   M0SceneBuilder = 硬编码常量 → 场景（现状，本轮不改它）；
    ///   本脚本 = JSON 描述 → 几何计划 → 场景（新增路线）。
    ///
    /// 几何公式全部在 SZDQ.Config 的 RoutePlanBuilder 里（纯 C#，可离线跑自检），
    /// 本脚本只做「把计划里的每个物体实例化成 GameObject」这一层映射，
    /// 所以等价性可以在不启动编辑器的情况下用命令行自检验证。
    ///
    /// 批处理用法（在 game/ 下执行）：
    ///   Tuanjie.exe -batchmode -nographics -quit -projectPath &lt;game 路径&gt; \
    ///     -executeMethod SZDQ.EditorTools.SegmentSceneBuilder.BuildFromBatch -logFile &lt;日志&gt;
    /// </summary>
    public static class SegmentSceneBuilder
    {
        /// <summary>默认样例路段（相对工程根 game/）。</summary>
        public const string DefaultSegmentRelative = "Config/Route/m0_equivalent.segment.json";

        /// <summary>默认 schema（相对工程根 game/）。</summary>
        public const string DefaultSchemaRelative = "Config/Schema/route-segment.schema.json";

        [MenuItem("Tools/M1/按 JSON 生成路段（M0 等价样例）", false, 21)]
        public static void BuildFromMenu()
        {
            try
            {
                GameObject root = BuildDefault();
                Selection.activeGameObject = root;
                Debug.Log("[M1] 路段已生成：" + root.name);
            }
            catch (Exception e)
            {
                Debug.LogError("[M1] 路段生成失败：" + e);
                EditorUtility.DisplayDialog("路段生成失败", e.Message, "好");
            }
        }

        /// <summary>批处理入口：生成后写摘要并退出。</summary>
        public static void BuildFromBatch()
        {
            int exitCode = 0;
            try
            {
                BuildDefault();
            }
            catch (Exception e)
            {
                Debug.LogError("[M1] 路段生成异常：" + e);
                exitCode = 1;
            }

            Debug.Log("[M1] 批处理结束，退出码 " + exitCode);
            EditorApplication.Exit(exitCode);
        }

        /// <summary>生成默认样例路段。</summary>
        public static GameObject BuildDefault()
        {
            string gameDir = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string segmentPath = Path.Combine(gameDir, DefaultSegmentRelative.Replace('/', Path.DirectorySeparatorChar));
            string schemaPath = Path.Combine(gameDir, DefaultSchemaRelative.Replace('/', Path.DirectorySeparatorChar));

            List<string> errors;
            RouteSpec spec = RouteSpec.Load(segmentPath, schemaPath, out errors);
            if (spec == null)
            {
                throw new Exception("路段描述校验失败：" + string.Join("；", errors.ToArray()));
            }

            RoutePlan plan = RoutePlanBuilder.Build(spec);

            GameObject root = new GameObject("M1_Segment_" + spec.Id);
            try
            {
                Apply(plan, root.transform);
                WriteReport(spec, plan, gameDir);
            }
            catch (Exception)
            {
                UnityEngine.Object.DestroyImmediate(root);
                throw;
            }
            return root;
        }

        /// <summary>把几何计划实例化成 GameObject（按材质分组建子节点）。</summary>
        private static void Apply(RoutePlan plan, Transform root)
        {
            Dictionary<string, Transform> groups = new Dictionary<string, Transform>();

            for (int i = 0; i < plan.Objects.Count; i++)
            {
                RouteObject o = plan.Objects[i];

                Transform group;
                if (!groups.TryGetValue(o.Group, out group))
                {
                    GameObject groupGo = new GameObject(o.Group);
                    groupGo.transform.SetParent(root, false);
                    group = groupGo.transform;
                    groups.Add(o.Group, group);
                }

                GameObject go;
                if (o.Shape == RouteShape.Cylinder)
                {
                    go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                }
                else
                {
                    go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                }
                go.name = o.Name;
                StripCollider(go);
                go.transform.SetParent(group, false);
                go.transform.localPosition = new Vector3(o.X, o.Y, o.Z);
                go.transform.localScale = new Vector3(o.SX, o.SY, o.SZ);
            }
        }

        private static void StripCollider(GameObject go)
        {
            Collider c = go.GetComponent<Collider>();
            if (c != null) UnityEngine.Object.DestroyImmediate(c);
        }

        /// <summary>写构建摘要（与 M0 的 m0-scene-build.json 同格式，便于 diff）。</summary>
        private static void WriteReport(RouteSpec spec, RoutePlan plan, string gameDir)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("{");
                sb.AppendLine("  \"generatedAtUtc\": \"" + DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ") + "\",");
                sb.AppendLine("  \"segmentId\": \"" + spec.Id + "\",");
                sb.AppendLine("  \"schemaVersion\": " + spec.SchemaVersion + ",");
                sb.AppendLine("  \"objects\": " + plan.Objects.Count + ",");
                sb.AppendLine("  \"roadLengthM\": " + spec.LengthM.ToString("0.###") + ",");
                sb.AppendLine("  \"motorLaneWidthM\": " + spec.MotorLaneWidthM.ToString("0.###") + ",");
                sb.AppendLine("  \"nonMotorLaneWidthM\": " + spec.NonMotorLaneWidthM.ToString("0.###") + ",");
                sb.AppendLine("  \"intersectionZ\": " + spec.IntersectionZ.ToString("0.###") + ",");
                sb.AppendLine("  \"lampCount\": " + spec.LampCount + ",");
                sb.AppendLine("}");

                string dir = Path.Combine(gameDir, "Logs");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "m1-scene-build.json"), sb.ToString(), new UTF8Encoding(false));
                Debug.Log("[M1] 构建摘要已写入 " + Path.Combine(dir, "m1-scene-build.json"));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[M1] 写构建摘要失败（不影响生成）：" + e.Message);
            }
        }
    }
}
