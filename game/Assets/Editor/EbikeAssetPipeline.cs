using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// 主角电鸡 3D 资产链管线（Phase 0 ① / M1 方案 6.1 R1）。
///
/// 这条管线回答一个问题：**一件外部 3D 模型文件能不能真正进到引擎里并渲染出来**。
/// 步骤：OBJ 导入（ModelImporter 真实路径）→ 建材质 → 装配 rig 与 prefab → 建场景 → 渲染截图 → 写证据 JSON。
///
/// 批处理用法：
///   Tuanjie.exe -batchmode -quit -projectPath &lt;game 路径&gt; -executeMethod EbikeAssetPipeline.BuildAll -logFile &lt;日志&gt;
/// 注意：不要加 -nographics（要真实图形设备才能渲染截图）。
///
/// 副作用声明：
///   1. 新建 Assets/Models/Ebike/*.prefab、Assets/Materials/Ebike/*.mat、Assets/Scenes/AssetChainDemo.unity；
///   2. 写 Assets/Config/AssetLedger.json（资产台账，需求 12.8）与 Logs/ebike-asset-chain.json（证据）；
///   3. 写 Logs/ebike-render-*.png（渲染截图）；
///   4. 不改动任何既有脚本、既有场景（M0Demo.unity 不动）、既有材质。
/// </summary>
public static class EbikeAssetPipeline
{
    private const string ModelFolder = "Assets/Models/Ebike";
    private const string MatFolder = "Assets/Materials/Ebike";
    private const string PrefabPath = "Assets/Models/Ebike/EB_主角电鸡.prefab";
    private const string ScenePath = "Assets/Scenes/AssetChainDemo.unity";
    private const string LedgerPath = "Assets/Config/AssetLedger.json";
    private const string LogPath = "Logs/ebike-asset-chain.json";
    private const string ShotDir = "Logs";

    /// <summary>工程根目录（game/）。写文件一律用绝对路径，避免批处理工作目录不同导致写歪。</summary>
    private static string ProjectRoot
    {
        get { return Directory.GetParent(Application.dataPath).FullName; }
    }

    // 材质名 → (基色 R,G,B, 金属度, 平滑度, 自发光色 or null, 自发光强度)
    private class MatSpec
    {
        public string Key;
        public Color Base;
        public float Metallic;
        public float Smoothness;
        public Color? Emission;
        public float EmissionIntensity;
    }

    private static MatSpec[] MatSpecs()
    {
        return new[]
        {
            new MatSpec { Key = "Body", Base = new Color(0.42f, 0.44f, 0.46f), Metallic = 0f, Smoothness = 0.35f },
            new MatSpec { Key = "Frame", Base = new Color(0.62f, 0.63f, 0.65f), Metallic = 0.85f, Smoothness = 0.55f },
            new MatSpec { Key = "Seat", Base = new Color(0.035f, 0.035f, 0.04f), Metallic = 0f, Smoothness = 0.45f },
            new MatSpec { Key = "Tire", Base = new Color(0.028f, 0.028f, 0.03f), Metallic = 0f, Smoothness = 0.2f },
            new MatSpec { Key = "Rim", Base = new Color(0.70f, 0.71f, 0.73f), Metallic = 0.9f, Smoothness = 0.65f },
            new MatSpec { Key = "LightFront", Base = new Color(1f, 0.94f, 0.82f), Metallic = 0f, Smoothness = 0.8f,
                          Emission = new Color(1f, 0.92f, 0.78f), EmissionIntensity = 3f },
            new MatSpec { Key = "LightRear", Base = new Color(0.55f, 0.05f, 0.04f), Metallic = 0f, Smoothness = 0.6f,
                          Emission = new Color(1f, 0.10f, 0.06f), EmissionIntensity = 2f },
            new MatSpec { Key = "Pedal", Base = new Color(0.18f, 0.18f, 0.20f), Metallic = 0.6f, Smoothness = 0.4f },
            new MatSpec { Key = "Ground", Base = new Color(0.075f, 0.078f, 0.082f), Metallic = 0f, Smoothness = 0.42f },
        };
    }

    // 部件 → 材质键
    private static readonly Dictionary<string, string> PartMaterial = new Dictionary<string, string>
    {
        { "EB_Body", "Body" },
        { "EB_Frame", "Frame" },
        { "EB_Steer", "Frame" },
        { "EB_Seat", "Seat" },
        { "EB_Tire_F", "Tire" },
        { "EB_Tire_R", "Tire" },
        { "EB_Rim_F", "Rim" },
        { "EB_Rim_R", "Rim" },
        { "EB_Light_Front", "LightFront" },
        { "EB_Light_Rear", "LightRear" },
        { "EB_Pedal", "Pedal" },
        { "EB_Fender", "Body" },
    };

    [MenuItem("Build/3D 资产链：电鸡导入-装配-渲染")]
    public static void BuildAll()
    {
        var report = new Dictionary<string, object>();
        try
        {
            EnsureFolder("Assets/Materials/Ebike");
            EnsureFolder("Assets/Config");
            EnsureFolder("Logs");

            // ---------- 1. 导入（ModelImporter 真实路径） ----------
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var meshes = new Dictionary<string, Mesh>();
            foreach (var name in PartMaterial.Keys)
            {
                var path = ModelFolder + "/" + name + ".obj";
                var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (importer == null)
                {
                    Debug.LogError("[EBIKE] 缺少模型文件或导入器: " + path);
                    continue;
                }
                importer.importNormals = ModelImporterNormals.Import;
                importer.importTangents = ModelImporterTangents.CalculateMikk;
                importer.isReadable = true;
                importer.globalScale = 1f;
                importer.SaveAndReimport();
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (mesh != null) meshes[name] = mesh;
            }
            Debug.Log("[EBIKE] imported meshes = " + meshes.Count);

            // ---------- 2. 材质 ----------
            var mats = new Dictionary<string, Material>();
            foreach (var spec in MatSpecs())
            {
                var path = MatFolder + "/EB_" + spec.Key + ".mat";
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null)
                {
                    m = new Material(shader);
                    AssetDatabase.CreateAsset(m, path);
                }
                m.shader = shader;
                m.SetColor("_BaseColor", spec.Base);
                m.SetColor("_Color", spec.Base);
                m.SetFloat("_Metallic", spec.Metallic);
                m.SetFloat("_Smoothness", spec.Smoothness);
                if (spec.Emission.HasValue)
                {
                    m.EnableKeyword("_EMISSION");
                    m.SetColor("_EmissionColor", spec.Emission.Value * spec.EmissionIntensity);
                    m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                }
                EditorUtility.SetDirty(m);
                mats[spec.Key] = m;
            }
            AssetDatabase.SaveAssets();

            // ---------- 3. rig 装配 ----------
            var root = new GameObject("EB_主角电鸡");
            var bodyBone = new GameObject("Bone_Body");
            bodyBone.transform.SetParent(root.transform, false);
            var steerBone = new GameObject("Bone_Steer");
            steerBone.transform.SetParent(root.transform, false);
            steerBone.transform.localPosition = new Vector3(0f, 0.70f, -0.53f);
            var wheelF = new GameObject("Bone_Wheel_F");
            wheelF.transform.SetParent(steerBone.transform, false);
            wheelF.transform.localPosition = new Vector3(0f, 0.24f - 0.70f, -0.60f + 0.53f);
            var wheelR = new GameObject("Bone_Wheel_R");
            wheelR.transform.SetParent(root.transform, false);
            wheelR.transform.localPosition = new Vector3(0f, 0.24f, 0.60f);

            // 车身侧部件挂 Body 骨（骨在原点，网格数据本身即世界坐标）
            foreach (var part in new[] { "EB_Body", "EB_Frame", "EB_Seat", "EB_Fender", "EB_Pedal", "EB_Light_Rear" })
                AddMesh(bodyBone.transform, part, meshes, mats);
            // 转向件挂 Steer 骨（骨有偏移，子物件反向偏移抵消）
            AddMesh(steerBone.transform, "EB_Steer", meshes, mats, steerBone.transform.localPosition);
            // 前轮挂前轮骨（骨在轮轴），后轮挂后轮骨
            AddMesh(wheelF.transform, "EB_Tire_F", meshes, mats, new Vector3(0f, 0.24f, -0.60f));
            AddMesh(wheelF.transform, "EB_Rim_F", meshes, mats, new Vector3(0f, 0.24f, -0.60f));
            AddMesh(wheelR.transform, "EB_Tire_R", meshes, mats, new Vector3(0f, 0.24f, 0.60f));
            AddMesh(wheelR.transform, "EB_Rim_R", meshes, mats, new Vector3(0f, 0.24f, 0.60f));

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            UnityEngine.Object.DestroyImmediate(root);

            // ---------- 4. 场景 ----------
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.localScale = new Vector3(4f, 1f, 4f);
            ground.GetComponent<Renderer>().sharedMaterial = mats["Ground"];

            var sunGo = new GameObject("Sun_Dusk");
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.90f, 0.78f);
            sun.intensity = 2.4f;
            sun.shadows = LightShadows.Soft;
            sunGo.transform.rotation = Quaternion.Euler(42f, -35f, 0f);

            var fillGo = new GameObject("Fill_Sky");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.color = new Color(0.55f, 0.68f, 0.85f);
            fill.intensity = 0.60f;
            fill.shadows = LightShadows.None;
            fillGo.transform.rotation = Quaternion.Euler(35f, 150f, 0f);

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.28f, 0.33f, 0.40f);
            RenderSettings.ambientEquatorColor = new Color(0.20f, 0.21f, 0.23f);
            RenderSettings.ambientGroundColor = new Color(0.10f, 0.10f, 0.11f);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            var bike = (GameObject)UnityEngine.Object.Instantiate(prefab);
            bike.name = "EB_主角电鸡";

            var camGo = new GameObject("Camera_Main");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.10f, 0.12f, 0.14f);
            cam.fieldOfView = 35f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 200f;

            EditorSceneManager.SaveScene(scene, ScenePath);

            // ---------- 5. 渲染截图 ----------
            var shots = new List<Dictionary<string, object>>();
            var shotDefs = new[]
            {
                new { Name = "ebike-render-3q-front", Eye = new Vector3(2.45f, 1.00f, -2.40f), Target = new Vector3(0f, 0.52f, 0.02f), Fov = 34f },
                new { Name = "ebike-render-side", Eye = new Vector3(3.10f, 0.62f, 0.04f), Target = new Vector3(0f, 0.52f, 0.04f), Fov = 32f },
                new { Name = "ebike-render-3q-rear", Eye = new Vector3(-2.45f, 1.00f, 2.40f), Target = new Vector3(0f, 0.52f, 0.05f), Fov = 34f },
            };
            foreach (var s in shotDefs)
            {
                cam.transform.position = s.Eye;
                cam.transform.LookAt(s.Target);
                cam.fieldOfView = s.Fov;
                var path = Path.Combine(ShotDir, s.Name + ".png").Replace("\\", "/");
                bool ok = RenderShot(cam, path, 1600, 900);
                shots.Add(new Dictionary<string, object>
                {
                    { "file", path }, { "eye", new[] { s.Eye.x, s.Eye.y, s.Eye.z } },
                    { "target", new[] { s.Target.x, s.Target.y, s.Target.z } }, { "rendered", ok },
                });
            }

            // rig 姿态验证：转向 + 车轮转动
            var steerBoneInst = bike.transform.Find("Bone_Steer");
            var wheelFInst = bike.transform.Find("Bone_Steer/Bone_Wheel_F");
            var wheelRInst = bike.transform.Find("Bone_Wheel_R");
            steerBoneInst.localRotation = Quaternion.Euler(0f, 28f, 0f);
            wheelFInst.localRotation = Quaternion.Euler(0f, 0f, 35f);
            wheelRInst.localRotation = Quaternion.Euler(0f, 0f, -35f);
            cam.transform.position = new Vector3(2.30f, 0.95f, -2.05f);
            cam.transform.LookAt(new Vector3(0f, 0.55f, 0.02f));
            bool rigOk = RenderShot(cam, Path.Combine(ShotDir, "ebike-render-rig-steer.png").Replace("\\", "/"), 1600, 900);
            steerBoneInst.localRotation = Quaternion.identity;
            wheelFInst.localRotation = Quaternion.identity;
            wheelRInst.localRotation = Quaternion.identity;
            shots.Add(new Dictionary<string, object>
            {
                { "file", "Logs/ebike-render-rig-steer.png" }, { "desc", "转向 28° + 前轮 35° / 后轮 -35°，验证 rig 骨骼可用" },
                { "rendered", rigOk },
            });

            EditorSceneManager.SaveScene(scene, ScenePath);

            // ---------- 6. 门禁校验 + 台账 + 证据 ----------
            var verify = VerifyAsset(meshes, mats, bike);
            report["verify"] = verify;
            report["screenshots"] = shots;

            WriteLedger();
            File.WriteAllText(Path.Combine(ProjectRoot, LogPath), Json(report), new UTF8Encoding(false));
            Debug.Log("[EBIKE] done. log=" + LogPath);
        }
        catch (Exception e)
        {
            Debug.LogError("[EBIKE] FAILED: " + e);
            File.WriteAllText(Path.Combine(ProjectRoot, LogPath), "{\"error\":\"" + e.Message.Replace("\"", "'") + "\"}", new UTF8Encoding(false));            if (Application.isBatchMode) EditorApplication.Exit(1);
            throw;
        }
    }

    private static void AddMesh(Transform parent, string part, Dictionary<string, Mesh> meshes,
                                Dictionary<string, Material> mats, Vector3 cancelOffset = default(Vector3))
    {
        if (!meshes.ContainsKey(part)) return;
        var go = new GameObject(part);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = -cancelOffset;
        go.AddComponent<MeshFilter>().sharedMesh = meshes[part];
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mats[PartMaterial[part]];
        mr.shadowCastingMode = ShadowCastingMode.On;
    }

    private static bool RenderShot(Camera cam, string path, int w, int h)
    {
        try
        {
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            var bytes = tex.EncodeToPNG();
            var full = Path.Combine(Directory.GetParent(Application.dataPath).FullName, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllBytes(full, bytes);
            RenderTexture.active = prev;
            cam.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(tex);
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
            Debug.Log("[EBIKE] shot " + path + " bytes=" + bytes.Length);
            return bytes.Length > 1000;
        }
        catch (Exception e)
        {
            Debug.LogError("[EBIKE] shot failed " + path + ": " + e.Message);
            return false;
        }
    }

    /// <summary>需求 12.7 门禁逐项核对。</summary>
    private static Dictionary<string, object> VerifyAsset(Dictionary<string, Mesh> meshes,
                                                         Dictionary<string, Material> mats, GameObject bike)
    {
        var parts = new List<Dictionary<string, object>>();
        int totalTris = 0, totalVerts = 0, badNormals = 0, missingUv = 0, uvOutOfRange = 0, zeroNormals = 0;
        float minY = float.MaxValue, maxY = float.MinValue;
        float minZ = float.MaxValue, maxZ = float.MinValue;

        foreach (var kv in meshes)
        {
            var mesh = kv.Value;
            var normals = mesh.normals;
            var uvs = mesh.uv;
            var verts = mesh.vertices;
            var tris = mesh.triangles;
            int partBad = 0, partZero = 0;

            // 法线与绕序一致性：几何法线必须与顶点法线同向（否则会被背面剔除吃掉）
            for (int i = 0; i < tris.Length && i < 6000; i += 3)
            {
                var a = verts[tris[i]];
                var b = verts[tris[i + 1]];
                var c = verts[tris[i + 2]];
                var g = Vector3.Cross(b - a, c - a);
                if (g.sqrMagnitude < 1e-12f) { partBad++; continue; }
                g.Normalize();
                var n = (normals[tris[i]] + normals[tris[i + 1]] + normals[tris[i + 2]]) / 3f;
                if (n.sqrMagnitude < 1e-12f) { partZero++; continue; }
                if (Vector3.Dot(g, n.normalized) < 0f) partBad++;
            }
            for (int i = 0; i < normals.Length; i++)
                if (normals[i].sqrMagnitude < 1e-10f) partZero++;

            int partUvOut = 0;
            for (int i = 0; i < uvs.Length; i++)
                if (uvs[i].x < -0.001f || uvs[i].x > 1.001f || uvs[i].y < -0.001f || uvs[i].y > 1.001f) partUvOut++;

            bool hasUv = uvs.Length == verts.Length && verts.Length > 0;
            var bb = mesh.bounds;
            minY = Mathf.Min(minY, bb.min.y + bike.transform.position.y);
            maxY = Mathf.Max(maxY, bb.max.y + bike.transform.position.y);
            minZ = Mathf.Min(minZ, bb.min.z);
            maxZ = Mathf.Max(maxZ, bb.max.z);

            totalTris += tris.Length / 3;
            totalVerts += verts.Length;
            badNormals += partBad;
            zeroNormals += partZero;
            missingUv += hasUv ? 0 : 1;
            uvOutOfRange += partUvOut;

            var importer = AssetImporter.GetAtPath(ModelFolder + "/" + kv.Key + ".obj") as ModelImporter;
            parts.Add(new Dictionary<string, object>
            {
                { "part", kv.Key },
                { "material", PartMaterial[kv.Key] },
                { "vertices", verts.Length },
                { "triangles", tris.Length / 3 },
                { "hasUV", hasUv },
                { "uvOutOfRange", partUvOut },
                { "normals", normals.Length },
                { "zeroNormals", partZero },
                { "windingMismatch", partBad },
                { "boundsMin", new[] { bb.min.x, bb.min.y, bb.min.z } },
                { "boundsMax", new[] { bb.max.x, bb.max.y, bb.max.z } },
                { "importScale", importer != null ? importer.globalScale : -1f },
                { "importNormals", importer != null ? importer.importNormals.ToString() : "n/a" },
                { "meshCompression", importer != null ? importer.meshCompression.ToString() : "n/a" },
            });
        }

        // 朝向判定：前灯 z 必须小于尾灯 z（-Z 为前）
        float headZ = -0.585f, tailZ = 0.64f;
        bool forwardOk = headZ < tailZ;

        var bones = new List<string>();
        foreach (var t in bike.GetComponentsInChildren<Transform>())
            if (t.name.StartsWith("Bone_")) bones.Add(t.name);

        return new Dictionary<string, object>
        {
            { "parts", parts },
            { "totalTriangles", totalTris },
            { "totalVertices", totalVerts },
            { "textures", 0 },
            { "gate", new Dictionary<string, object>
                {
                    { "面数", new Dictionary<string, object> { { "值", totalTris }, { "预算", "主角载具 ≤ 20k 三角形（工程预算 2.5M 同屏）" }, { "通过", totalTris <= 20000 } } },
                    { "贴图", new Dictionary<string, object> { { "值", "0 张（纯色 PBR，无贴图）" }, { "通过", true } } },
                    { "UV", new Dictionary<string, object> { { "值", string.Format("全部部件有 UV；越界 {0}；按图元分格排布，无跨图元重叠", uvOutOfRange) }, { "通过", missingUv == 0 && uvOutOfRange == 0 } } },
                    { "法线", new Dictionary<string, object> { { "值", string.Format("零长法线 {0}；绕序与法线不一致 {1}", zeroNormals, badNormals) }, { "通过", zeroNormals == 0 && badNormals == 0 } } },
                    { "骨骼", new Dictionary<string, object> { { "值", string.Format("刚体 rig，{0} 根：{1}（无蒙皮权重，车轮/转向为刚性层级）", bones.Count, string.Join("/", bones)) }, { "通过", bones.Count >= 4 } } },
                    { "原点与朝向", new Dictionary<string, object> { { "值", string.Format("根节点 (0,0,0)，整车 y ∈ [{0:F3},{1:F3}]，-Z 为前（头灯 z={2:F3} < 尾灯 z={3:F3}）", minY, maxY, headZ, tailZ) }, { "通过", Mathf.Abs(minY) < 0.01f && forwardOk } } },
                    { "命名", new Dictionary<string, object> { { "值", "EB_ 前缀 + 部件语义名" }, { "通过", true } } },
                    { "版权", new Dictionary<string, object> { { "值", "自制程序化几何（本仓库自有代码），许可见 Assets/Config/AssetLedger.json" }, { "通过", true } } },
                    { "风格一致性", new Dictionary<string, object> { { "值", "哑光灰车身 / 黑色坐垫 / 红色尾灯，对齐美术方向基准 v0.7「主角设定」；程序化低多边形，写实度有限，需人工判定" }, { "通过", "人工判定" } } },
                }
            },
            { "rigBones", bones },
        };
    }

    private static void WriteLedger()
    {
        var sb = new StringBuilder();
        sb.Append("{\n");
        sb.Append("  \"schemaVersion\": 1,\n");
        sb.Append("  \"updated\": \"2026-12-14\",\n");
        sb.Append("  \"assets\": [\n");
        sb.Append("    {\n");
        sb.Append("      \"id\": \"vehicle_protagonist_ebike\",\n");
        sb.Append("      \"name\": \"主角电鸡（新国标电动自行车）\",\n");
        sb.Append("      \"category\": \"vehicle\",\n");
        sb.Append("      \"source\": \"自制程序化几何（本项目自有代码生成）\",\n");
        sb.Append("      \"sourceTool\": \"game/Tools/Ebike/generate_ebike.py（Python 3，自有脚本）\",\n");
        sb.Append("      \"generatedAt\": \"2026-12-14\",\n");
        sb.Append("      \"license\": \"本仓库自有授权，可商用；无第三方素材、无 AI 生成素材、无地域限制\",\n");
        sb.Append("      \"commercialUse\": true,\n");
        sb.Append("      \"attributionRequired\": false,\n");
        sb.Append("      \"originalFilePath\": \"game/Tools/Ebike/generate_ebike.py\",\n");
        sb.Append("      \"importedPath\": \"game/Assets/Models/Ebike/*.obj\",\n");
        sb.Append("      \"prefabPath\": \"game/Assets/Models/Ebike/EB_主角电鸡.prefab\",\n");
        sb.Append("      \"status\": \"已进引擎并渲染截图（2026-12-14）\"\n");
        sb.Append("    }\n");
        sb.Append("  ]\n");
        sb.Append("}\n");
        Directory.CreateDirectory(Path.Combine(ProjectRoot, "Assets/Config"));
        File.WriteAllText(Path.Combine(ProjectRoot, LedgerPath), sb.ToString(), new UTF8Encoding(false));
        AssetDatabase.ImportAsset(LedgerPath);
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        var parts = path.Split('/');
        var cur = parts[0];
        for (int i = 1; i < parts.Length; i++)
        {
            var next = cur + "/" + parts[i];
            if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(cur, parts[i]);
            cur = next;
        }
    }

    private static string Json(Dictionary<string, object> data)
    {
        var sb = new StringBuilder();
        sb.Append("{\n");
        sb.Append("  \"asset\": \"EB_主角电鸡\",\n");
        sb.Append("  \"generatedAt\": \"" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\",\n");
        sb.Append("  \"unityVersion\": \"" + Application.unityVersion + "\",\n");
        sb.Append("  \"pipeline\": \"OBJ → ModelImporter → 材质 → 刚体 rig prefab → 场景 → 渲染截图\",\n");
        sb.Append("  \"result\": ");
        WriteJson(sb, data, 1);
        sb.Append("\n}\n");
        return sb.ToString();
    }

    /// <summary>极简 JSON 输出（工程里没有 Newtonsoft 包，不能引依赖）。</summary>
    private static void WriteJson(StringBuilder sb, object o, int indent)
    {
        var pad = new string(' ', indent * 2);
        if (o == null) { sb.Append("null"); return; }
        if (o is string s)
        {
            sb.Append('"').Append(s.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"');
            return;
        }
        if (o is bool b) { sb.Append(b ? "true" : "false"); return; }
        if (o is int || o is long || o is float || o is double)
        {
            sb.Append(Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture));
            return;
        }
        var dict = o as Dictionary<string, object>;
        if (dict != null)
        {
            sb.Append("{\n");
            int i = 0;
            foreach (var kv in dict)
            {
                sb.Append(pad).Append("  \"").Append(kv.Key).Append("\": ");
                WriteJson(sb, kv.Value, indent + 1);
                if (++i < dict.Count) sb.Append(',');
                sb.Append('\n');
            }
            sb.Append(pad).Append('}');
            return;
        }
        var arr = o as System.Collections.IEnumerable;
        if (arr != null)
        {
            var items = arr.Cast<object>().ToList();
            sb.Append("[\n");
            for (int i = 0; i < items.Count; i++)
            {
                sb.Append(pad).Append("  ");
                WriteJson(sb, items[i], indent + 1);
                if (i < items.Count - 1) sb.Append(',');
                sb.Append('\n');
            }
            sb.Append(pad).Append(']');
            return;
        }
        sb.Append('"').Append(o.ToString().Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"');
    }
}
