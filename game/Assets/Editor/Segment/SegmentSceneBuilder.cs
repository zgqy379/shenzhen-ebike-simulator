using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.Config;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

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

        /// <summary>生成结果场景的落点（工程内 Assets 下，Unity 才能识别为场景资产）。</summary>
        public const string SceneAssetPath = "Assets/Scenes/M1_Segment.unity";

        /// <summary>逐物体清单（供与 M0 做逐项比对）。</summary>
        public const string ObjectsDumpRelative = "Logs/segment-objects.json";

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

        /// <summary>
        /// 批处理入口：生成后写摘要并退出。
        /// 可用命令行参数覆盖输入输出（便于 CI dry-run 复用同一入口）：
        ///   -segment=&lt;相对 game/&gt;   默认 Config/Route/m0_equivalent.segment.json
        ///   -scene=&lt;Assets 下路径&gt;    默认 Assets/Scenes/M1_Segment.unity
        /// </summary>
        public static void BuildFromBatch()
        {
            int exitCode = 0;
            try
            {
                string segment = EnvOrArg("SZDQ_SEGMENT", "-segment=", DefaultSegmentRelative);
                string scene = EnvOrArg("SZDQ_SCENE", "-scene=", SceneAssetPath);
                Debug.Log("[M1] 段文件=" + segment + " | 场景=" + scene);
                foreach (string a in Environment.GetCommandLineArgs())
                {
                    Debug.Log("[M1][arg] " + a);
                }
                Build(segment, scene);
            }
            catch (Exception e)
            {
                Debug.LogError("[M1] 路段生成异常：" + e);
                exitCode = 1;
            }

            Debug.Log("[M1] 批处理结束，退出码 " + exitCode);
            if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        }

        /// <summary>取命令行参数值（-engin 风格），缺省回退。</summary>
        private static string ArgValue(string prefix, string fallback)
        {
            foreach (string a in Environment.GetCommandLineArgs())
            {
                if (a.StartsWith(prefix, StringComparison.Ordinal))
                {
                    string v = a.Substring(prefix.Length).Trim();
                    if (v.Length > 0) return v;
                }
            }
            return fallback;
        }

        /// <summary>环境变量优先，其次命令行参数，最后默认。</summary>
        private static string EnvOrArg(string envName, string argPrefix, string fallback)
        {
            string ev = Environment.GetEnvironmentVariable(envName);
            if (!string.IsNullOrEmpty(ev)) return ev.Trim();
            return ArgValue(argPrefix, fallback);
        }

        /// <summary>生成默认样例路段并存成场景（菜单入口沿用）。</summary>
        public static GameObject BuildDefault()
        {
            return Build(DefaultSegmentRelative, SceneAssetPath);
        }

        /// <summary>按指定段描述生成场景。segmentRelative 相对工程根 game/；sceneAssetPath 为 Assets 下的场景资产路径。</summary>
        public static GameObject Build(string segmentRelative, string sceneAssetPath)
        {
            string gameDir = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string segmentPath = Path.Combine(gameDir, segmentRelative.Replace('/', Path.DirectorySeparatorChar));
            string schemaPath = Path.Combine(gameDir, DefaultSchemaRelative.Replace('/', Path.DirectorySeparatorChar));

            List<string> errors;
            RouteSpec spec = RouteSpec.Load(segmentPath, schemaPath, out errors);
            if (spec == null)
            {
                throw new Exception("路段描述校验失败：" + string.Join("；", errors.ToArray()));
            }

            RoutePlan plan = RoutePlanBuilder.Build(spec);

            // 在独立的新场景里生成，避免污染打开着的场景。
            UnityEngine.SceneManagement.Scene scene =
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            GameObject root = new GameObject("M1_Segment_" + spec.Id);
            List<string> dump = new List<string>();
            try
            {
                Apply(plan, root.transform, dump);
                EditorSceneManager.MarkSceneDirty(scene);
                bool saved = EditorSceneManager.SaveScene(scene, sceneAssetPath);
                if (!saved) throw new Exception("场景保存失败：" + sceneAssetPath);
                AssetDatabase.Refresh();

                WriteReport(spec, plan, gameDir);
                WriteObjectsDump(gameDir, dump, plan);
                Debug.Log(string.Format("[M1] 路段场景已生成：{0}（物体 {1} 个 + 探针 {2} 个）",
                    sceneAssetPath, plan.Objects.Count, plan.Probes.Count));
            }
            catch (Exception)
            {
                UnityEngine.Object.DestroyImmediate(root);
                throw;
            }
            return root;
        }

        /// <summary>把几何计划实例化成 GameObject（按材质分组建子节点）。</summary>
        private static void Apply(RoutePlan plan, Transform root, List<string> dump)
        {
            Dictionary<string, Transform> groups = new Dictionary<string, Transform>();
            Dictionary<string, Material> materials = new Dictionary<string, Material>();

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

                Material mat;
                if (!materials.TryGetValue(o.Group, out mat))
                {
                    mat = LoadMaterial(o.Group);
                    materials.Add(o.Group, mat);
                }
                if (mat != null) go.GetComponent<MeshRenderer>().sharedMaterial = mat;

                dump.Add(DumpLine(o.Name, o.Group, go.transform));
            }

            // 反射探针：没有网格的空物体。
            for (int i = 0; i < plan.Probes.Count; i++)
            {
                RouteProbe p = plan.Probes[i];
                GameObject pgo = new GameObject(p.Name);
                pgo.transform.SetParent(root, false);
                pgo.transform.localPosition = new Vector3(p.X, p.Y, p.Z);

                ReflectionProbe probe = pgo.AddComponent<ReflectionProbe>();
                probe.mode = ReflectionProbeMode.Realtime;
                probe.refreshMode = ReflectionProbeRefreshMode.OnAwake;
                probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
                probe.resolution = 128;
                probe.hdr = true;
                probe.boxProjection = true;
                probe.importance = 1;
                probe.intensity = 1f;
                probe.blendDistance = 6f;
                probe.size = new Vector3(p.SX, p.SY, p.SZ);
                probe.center = Vector3.zero;
                probe.clearFlags = ReflectionProbeClearFlags.SolidColor;
                probe.backgroundColor = new Color(0.115f, 0.110f, 0.135f);
                probe.cullingMask = ~0;

                dump.Add(DumpProbeLine(p.Name, pgo.transform, p.SX, p.SY, p.SZ));
            }
        }

        private static void StripCollider(GameObject go)
        {
            Collider c = go.GetComponent<Collider>();
            if (c != null) UnityEngine.Object.DestroyImmediate(c);
        }

        /// <summary>按材质组取 M0 的既有材质；取不到就留默认材质（几何比对不受影响）。</summary>
        private static Material LoadMaterial(string group)
        {
            string name;
            switch (group)
            {
                case RoutePlanBuilder.GroupRoad: name = "M0_RoadWet"; break;
                case RoutePlanBuilder.GroupSidewalk: name = "M0_Sidewalk"; break;
                case RoutePlanBuilder.GroupMarkingWhite: name = "M0_MarkingWhite"; break;
                case RoutePlanBuilder.GroupMarkingYellow: name = "M0_MarkingYellow"; break;
                case RoutePlanBuilder.GroupMetal: name = "M0_GuardrailMetal"; break;
                case RoutePlanBuilder.GroupPole: name = "M0_LampPole"; break;
                case RoutePlanBuilder.GroupLampHead: name = "M0_LampHead"; break;
                case RoutePlanBuilder.GroupBuildingA: name = "M0_BuildingA"; break;
                case RoutePlanBuilder.GroupBuildingB: name = "M0_BuildingB"; break;
                case RoutePlanBuilder.GroupBuildingC: name = "M0_BuildingC"; break;
                default: return null;
            }
            return AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M0/" + name + ".mat");
        }

        // ------------------------------------------------------------------
        // 逐物体清单（供与 M0 做逐项比对）
        // ------------------------------------------------------------------

        /// <summary>物体清单的一行：名字、组、世界坐标、缩放、旋转。</summary>
        public static string DumpLine(string name, string group, Transform t)
        {
            Vector3 p = t.position;
            Vector3 s = t.localScale;
            Vector3 r = t.localEulerAngles;
            return string.Format(CultureInfo.InvariantCulture,
                "    {{\"name\": \"{0}\", \"group\": \"{1}\", \"pos\": [{2}, {3}, {4}], \"scale\": [{5}, {6}, {7}], \"rot\": [{8}, {9}, {10}]}}",
                name, group, F(p.x), F(p.y), F(p.z), F(s.x), F(s.y), F(s.z), F(r.x), F(r.y), F(r.z));
        }

        /// <summary>探针的一行：名字、组、世界坐标、探针盒尺寸。</summary>
        public static string DumpProbeLine(string name, Transform t, float sx, float sy, float sz)
        {
            Vector3 p = t.position;
            return string.Format(CultureInfo.InvariantCulture,
                "    {{\"name\": \"{0}\", \"group\": \"Probes\", \"pos\": [{1}, {2}, {3}], \"scale\": [{4}, {5}, {6}], \"rot\": [0, 0, 0]}}",
                name, F(p.x), F(p.y), F(p.z), F(sx), F(sy), F(sz));
        }

        /// <summary>浮点转 JSON 文本（定点小数，避免平台差异带来的尾数抖动）。</summary>
        public static string F(float v)
        {
            return v.ToString("0.####", CultureInfo.InvariantCulture);
        }

        /// <summary>写逐物体清单到 Logs/segment-objects.json。</summary>
        private static void WriteObjectsDump(string gameDir, List<string> lines, RoutePlan plan)
        {
            try
            {
                string dir = Path.Combine(gameDir, "Logs");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("{");
                sb.AppendLine("  \"source\": \"segment\",");
                sb.AppendLine("  \"segmentId\": \"" + plan.Objects.Count + " 个网格物体 + " + plan.Probes.Count + " 个探针\",");
                sb.AppendLine("  \"objects\": [");
                for (int i = 0; i < lines.Count; i++)
                {
                    sb.AppendLine(lines[i] + (i < lines.Count - 1 ? "," : ""));
                }
                sb.AppendLine("  ]");
                sb.AppendLine("}");

                File.WriteAllText(Path.Combine(gameDir, ObjectsDumpRelative.Replace('/', Path.DirectorySeparatorChar)),
                    sb.ToString(), new UTF8Encoding(false));
                Debug.Log("[M1] 逐物体清单已写入 " + ObjectsDumpRelative);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[M1] 写逐物体清单失败（不影响生成）：" + e.Message);
            }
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
                sb.AppendLine("  \"probes\": " + plan.Probes.Count + ",");
                sb.AppendLine("  \"roadLengthM\": " + spec.LengthM.ToString("0.###") + ",");
                sb.AppendLine("  \"motorLaneWidthM\": " + spec.MotorLaneWidthM.ToString("0.###") + ",");
                sb.AppendLine("  \"nonMotorLaneWidthM\": " + spec.NonMotorLaneWidthM.ToString("0.###") + ",");
                sb.AppendLine("  \"intersectionZ\": " + spec.IntersectionZ.ToString("0.###") + ",");
                sb.AppendLine("  \"lampCount\": " + spec.LampCount + ",");
                sb.AppendLine("  \"buildingCount\": " + spec.BuildingCount + ",");
                sb.AppendLine("  \"probeCount\": " + spec.ProbeCount + ",");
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
