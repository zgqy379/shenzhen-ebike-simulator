// 高细节电鸡 + 骑手 资产装配管线（编辑器，批处理可用）：
//   读取 game/Tools/Art/generate_art_assets.py 生成的 OBJ，建立 10 个 URP/Lit 材质，
//   按骨骼装配成 Assets/Models/EbikeDetail/EB_电鸡精细.prefab（含 M0ScooterAnimator 骨骼引用）。
// 批处理入口：Tuanjie.exe -batchmode -quit -projectPath <game> -executeMethod EbikeDetailPipeline.Build
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class EbikeDetailPipeline
{
    private const string ModelDir = "Assets/Models/EbikeDetail";
    private const string MatDir = "Assets/Materials/EbikeDetail";
    private const string PrefabPath = ModelDir + "/EB_电鸡精细.prefab";
    private const string Marker = "[EBIKE-DETAIL]";

    private const float AxleY = 0.238f;
    private const float FrontZ = 0.600f;
    private const float RearZ = -0.600f;
    private const float SteerY = 0.720f;
    private const float SteerZ = 0.500f;
    private const float RiderPivotY = 0.940f;
    private const float RiderPivotZ = -0.150f;
    private const float HeadPivotY = 1.460f;
    private const float HeadPivotZ = -0.050f;

    private struct MatSpec
    {
        public string Key;
        public string Name;
        public Color Base;
        public float Metallic;
        public float Smoothness;
        public Color? Emission;
        public float EmissionIntensity;
        public MatSpec(string key, string name, Color bas, float metallic, float smoothness, Color? emission = null, float emissionIntensity = 1f)
        {
            Key = key; Name = name; Base = bas; Metallic = metallic; Smoothness = smoothness;
            Emission = emission; EmissionIntensity = emissionIntensity;
        }
    }

    private static readonly MatSpec[] MatSpecs =
    {
        new MatSpec("Body", "EBDetail_Body", new Color(0.30f, 0.32f, 0.34f), 0.35f, 0.58f),
        new MatSpec("Dark", "EBDetail_Dark", new Color(0.025f, 0.026f, 0.028f), 0.05f, 0.30f),
        new MatSpec("Metal", "EBDetail_Metal", new Color(0.52f, 0.54f, 0.57f), 0.85f, 0.66f),
        new MatSpec("Tire", "EBDetail_Tire", new Color(0.016f, 0.016f, 0.018f), 0.00f, 0.16f),
        new MatSpec("LightFront", "EBDetail_LightFront", new Color(0.85f, 0.82f, 0.72f), 0.0f, 0.55f, new Color(1.00f, 0.92f, 0.74f), 3.2f),
        new MatSpec("LightRear", "EBDetail_LightRear", new Color(0.16f, 0.01f, 0.01f), 0.0f, 0.45f, new Color(1.00f, 0.10f, 0.06f), 3.8f),
        new MatSpec("Shirt", "EBDetail_Shirt", new Color(0.76f, 0.77f, 0.78f), 0.0f, 0.32f),
        new MatSpec("Pants", "EBDetail_Pants", new Color(0.085f, 0.10f, 0.135f), 0.0f, 0.28f),
        new MatSpec("Skin", "EBDetail_Skin", new Color(0.64f, 0.46f, 0.35f), 0.0f, 0.34f),
        new MatSpec("Helmet", "EBDetail_Helmet", new Color(0.70f, 0.72f, 0.75f), 0.06f, 0.62f),
        // 2026-12-17 外卖保温箱：Stable Fast 3D 图生 3D（1024 BaseColor + Normal），非程序化。
        new MatSpec("DeliveryBox", "EBDetail_DeliveryBox", new Color(0.62f, 0.62f, 0.63f), 0.0f, 0.22f),
    };

    private static readonly Dictionary<string, string> PartMaterial = new Dictionary<string, string>
    {
        { "EB_Body", "Body" },
        { "EB_Seat", "Dark" },
        { "EB_Dark", "Dark" },
        { "EB_Metal", "Metal" },
        { "EB_LightRear", "LightRear" },
        { "EB_Steer_Metal", "Metal" },
        { "EB_Steer_Dark", "Dark" },
        { "EB_Steer_Body", "Body" },
        { "EB_Steer_Light", "LightFront" },
        { "EB_Tire_F", "Tire" },
        { "EB_Rim_F", "Metal" },
        { "EB_Tire_R", "Tire" },
        { "EB_Rim_R", "Metal" },
        { "Rider_Shirt", "Shirt" },
        { "Rider_Pants", "Pants" },
        { "Rider_Dark", "Dark" },
        { "Rider_HelmetTrim", "Dark" },
        { "Rider_Skin", "Skin" },
        { "Rider_Helmet", "Helmet" },
        { "Delivery_Box", "DeliveryBox" },
    };

    private static string GameRoot { get { return Path.GetDirectoryName(Application.dataPath).Replace("\\", "/"); } }
    private static string ReportPath { get { return GameRoot + "/Logs/ebike-detail-build.json"; } }

    public static void Build()
    {
        try
        {
            Debug.Log(Marker + " begin; batch=" + Application.isBatchMode);
            EnsureFolder(MatDir);
            AssetDatabase.Refresh();

            // 1) 导入 OBJ
            var meshes = new Dictionary<string, Mesh>();
            string[] objs = Directory.GetFiles(Path.Combine(Application.dataPath, "Models/EbikeDetail"), "*.obj");
            foreach (string raw in objs)
            {
                string assetPath = "Assets/Models/EbikeDetail/" + Path.GetFileName(raw);
                ModelImporter imp = AssetImporter.GetAtPath(assetPath) as ModelImporter;
                if (imp != null)
                {
                    bool dirty = false;
                    if (Mathf.Abs(imp.globalScale - 1f) > 0.001f) { imp.globalScale = 1f; dirty = true; }
                    if (imp.importNormals != ModelImporterNormals.Import) { imp.importNormals = ModelImporterNormals.Import; dirty = true; }
                    if (imp.importTangents != ModelImporterTangents.CalculateMikk) { imp.importTangents = ModelImporterTangents.CalculateMikk; dirty = true; }
                    if (imp.materialImportMode != ModelImporterMaterialImportMode.ImportStandard) { imp.materialImportMode = ModelImporterMaterialImportMode.ImportStandard; dirty = true; }
                    if (imp.meshCompression != ModelImporterMeshCompression.Off) { imp.meshCompression = ModelImporterMeshCompression.Off; dirty = true; }
                    if (!imp.isReadable) { imp.isReadable = true; dirty = true; }
                    if (dirty) imp.SaveAndReimport();
                }
                Mesh mesh = null;
                UnityEngine.Object[] all = AssetDatabase.LoadAllAssetsAtPath(assetPath);
                for (int i = 0; i < all.Length; i++) { Mesh m = all[i] as Mesh; if (m != null) { mesh = m; break; } }
                if (mesh == null) { Debug.LogError(Marker + " 无法读取网格: " + assetPath); continue; }
                string key = Path.GetFileNameWithoutExtension(assetPath);
                meshes[key] = mesh;
            }
            Debug.Log(Marker + " OBJ meshes=" + meshes.Count);

            // 2) 材质
            const string DeliveryBoxBaseTex = "Assets/Textures/EbikeDetail/DeliveryBox_BaseColor.png";
            const string DeliveryBoxNormalTex = "Assets/Textures/EbikeDetail/DeliveryBox_Normal.png";
            TextureImporter nti = AssetImporter.GetAtPath(DeliveryBoxNormalTex) as TextureImporter;
            if (nti != null && nti.textureType != TextureImporterType.NormalMap)
            {
                nti.textureType = TextureImporterType.NormalMap;
                nti.SaveAndReimport();
            }
            TextureImporter bti = AssetImporter.GetAtPath(DeliveryBoxBaseTex) as TextureImporter;
            if (bti != null)
            {
                bool dirty = false;
                if (!bti.sRGBTexture) { bti.sRGBTexture = true; dirty = true; }
                if (bti.maxTextureSize > 1024) { bti.maxTextureSize = 1024; dirty = true; }
                if (dirty) bti.SaveAndReimport();
            }
            var mats = new Dictionary<string, Material>();
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            foreach (MatSpec spec in MatSpecs)
            {
                string path = MatDir + "/" + spec.Name + ".mat";
                Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null)
                {
                    m = new Material(sh);
                    m.name = spec.Name;
                    AssetDatabase.CreateAsset(m, path);
                    FixMetaGuid(path);
                }
                m.shader = sh;
                m.SetColor("_BaseColor", spec.Base);
                m.SetColor("_Color", spec.Base);
                m.SetFloat("_Metallic", spec.Metallic);
                m.SetFloat("_Smoothness", spec.Smoothness);
                if (spec.Key == "DeliveryBox")
                {
                    Texture2D baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>(DeliveryBoxBaseTex);
                    Texture2D nrmTex = AssetDatabase.LoadAssetAtPath<Texture2D>(DeliveryBoxNormalTex);
                    if (baseTex != null) { m.SetTexture("_BaseMap", baseTex); m.SetTexture("_MainTex", baseTex); }
                    if (nrmTex != null)
                    {
                        m.SetTexture("_BumpMap", nrmTex);
                        m.EnableKeyword("_NORMALMAP");
                        m.SetFloat("_BumpScale", 0.8f);
                    }
                    m.SetFloat("_Smoothness", 0.22f);
                    m.SetFloat("_Metallic", 0f);
                }
                if (spec.Emission.HasValue)
                {
                    m.EnableKeyword("_EMISSION");
                    m.SetColor("_EmissionColor", spec.Emission.Value * spec.EmissionIntensity);
                    m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                }
                else
                {
                    m.DisableKeyword("_EMISSION");
                    m.SetColor("_EmissionColor", Color.black);
                }
                EditorUtility.SetDirty(m);
                mats[spec.Key] = m;
            }
            AssetDatabase.SaveAssets();

            // 3) 骨骼 + 网格装配
            var root = new GameObject("EB_电鸡精细");
            var bodyBone = NewBone("Bone_Body", root.transform, Vector3.zero);
            var riderBone = NewBone("Bone_Rider", bodyBone, new Vector3(0f, RiderPivotY, RiderPivotZ));
            var headBone = NewBone("Bone_Head", riderBone, new Vector3(0f, HeadPivotY - RiderPivotY, HeadPivotZ - RiderPivotZ));
            var steerBone = NewBone("Bone_Steer", root.transform, new Vector3(0f, SteerY, SteerZ));
            var wheelF = NewBone("Bone_Wheel_F", steerBone, new Vector3(0f, AxleY - SteerY, FrontZ - SteerZ));
            var wheelR = NewBone("Bone_Wheel_R", root.transform, new Vector3(0f, AxleY, RearZ));
            var deliveryBone = NewBone("Delivery_Box", bodyBone, Vector3.zero);

            // 车身组：合并同骨同材质（Seat + Dark -> 一个 MeshRenderer）
            AddMeshObj(bodyBone, "EB_Body", meshes, mats, "Body", null);
            Mesh bodyDark = CombineMeshes("EB_Body_Dark", new[] { "EB_Seat", "EB_Dark" }, meshes);
            AddMeshObj(bodyBone, "EB_Body_Dark", null, mats, "Dark", bodyDark);
            AddMeshObj(bodyBone, "EB_Metal", meshes, mats, "Metal", null);
            AddMeshObj(bodyBone, "Tail", meshes, mats, "LightRear", null, "EB_LightRear");
            AddMeshObj(deliveryBone, "Delivery_Box", meshes, mats, "DeliveryBox", null, "Delivery_Box_SF3D");
            deliveryBone.gameObject.SetActive(false);

            // 骑手（挂骨盆骨，骨有偏移：子件反向抵消到世界坐标）
            Vector3 riderCancel = new Vector3(0f, RiderPivotY, RiderPivotZ);
            AddMeshObj(riderBone, "Rider_Shirt", meshes, mats, "Shirt", null, "Rider_Shirt", riderCancel);
            AddMeshObj(riderBone, "Rider_Pants", meshes, mats, "Pants", null, "Rider_Pants", riderCancel);
            Mesh riderDark = CombineMeshes("Rider_Dark_Merged", new[] { "Rider_Dark", "Rider_HelmetTrim" }, meshes);
            AddMeshObj(riderBone, "Rider_Dark_Merged", null, mats, "Dark", riderDark, null, riderCancel);

            // 头（挂颈部骨）：皮肤 / 头盔
            Vector3 headCancel = new Vector3(0f, HeadPivotY, HeadPivotZ);
            AddMeshObj(headBone, "Rider_Skin", meshes, mats, "Skin", null, "Rider_Skin", headCancel);
            AddMeshObj(headBone, "Rider_Helmet", meshes, mats, "Helmet", null, "Rider_Helmet", headCancel);

            // 转向组（挂转向骨，骨有偏移所以子件反向抵消）
            Vector3 steerCancel = new Vector3(0f, SteerY, SteerZ);
            AddMeshObj(steerBone, "EB_Steer_Metal", meshes, mats, "Metal", null, "EB_Steer_Metal", steerCancel);
            AddMeshObj(steerBone, "EB_Steer_Dark", meshes, mats, "Dark", null, "EB_Steer_Dark", steerCancel);
            AddMeshObj(steerBone, "EB_Steer_Body", meshes, mats, "Body", null, "EB_Steer_Body", steerCancel);
            AddMeshObj(steerBone, "EB_Steer_Light", meshes, mats, "LightFront", null, "EB_Steer_Light", steerCancel);

            // 车轮
            Vector3 axleF = new Vector3(0f, AxleY, FrontZ);
            Vector3 axleR = new Vector3(0f, AxleY, RearZ);
            AddMeshObj(wheelF, "EB_Tire_F", meshes, mats, "Tire", null, "EB_Tire_F", axleF);
            AddMeshObj(wheelF, "EB_Rim_F", meshes, mats, "Metal", null, "EB_Rim_F", axleF);
            AddMeshObj(wheelR, "EB_Tire_R", meshes, mats, "Tire", null, "EB_Tire_R", axleR);
            AddMeshObj(wheelR, "EB_Rim_R", meshes, mats, "Metal", null, "EB_Rim_R", axleR);

            var anim = root.AddComponent<M0ScooterAnimator>();
            anim.bodyBone = bodyBone;
            anim.steerBone = steerBone;
            anim.wheelFront = wheelF;
            anim.wheelRear = wheelR;
            anim.riderBone = riderBone;
            anim.headBone = headBone;

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            UnityEngine.Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log(Marker + " prefab saved=" + (prefab != null));

            // 4) 门禁校验
            var checks = new Dictionary<string, bool>();
            var stats = new Dictionary<string, object>();
            var loaded = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            M0ScooterAnimator pa = loaded != null ? loaded.GetComponent<M0ScooterAnimator>() : null;
            Renderer[] rends = loaded != null ? loaded.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
            MeshFilter[] filters = loaded != null ? loaded.GetComponentsInChildren<MeshFilter>(true) : new MeshFilter[0];
            int tri = 0;
            foreach (MeshFilter mf in filters)
            {
                if (mf.sharedMesh != null) tri += mf.sharedMesh.triangles.Length / 3;
            }
            Transform tailT = loaded != null ? M0ScooterAnimator.FindDeep(loaded.transform, "Tail") : null;
            Transform headT = loaded != null ? M0ScooterAnimator.FindDeep(loaded.transform, "EB_Steer_Light") : null;
            MeshFilter tailMf = tailT != null ? tailT.GetComponent<MeshFilter>() : null;
            MeshFilter headMf = headT != null ? headT.GetComponent<MeshFilter>() : null;
            bool forwardOk = tailMf != null && headMf != null && tailMf.sharedMesh != null && headMf.sharedMesh != null
                             && headMf.sharedMesh.bounds.center.z > tailMf.sharedMesh.bounds.center.z + 0.8f;
            checks["prefabExists"] = loaded != null;
            checks["animatorBound"] = pa != null && pa.bodyBone != null && pa.steerBone != null && pa.wheelFront != null && pa.wheelRear != null && pa.riderBone != null && pa.headBone != null;
            checks["rendererBudget"] = rends.Length >= 14 && rends.Length <= 20;
            checks["triangleBudget"] = tri >= 20000 && tri <= 45000; // 2026-12-17 外卖箱图生3D（7568v/13690tri）并入：实测约 34.4k
            checks["forwardPlusZ"] = forwardOk;
            checks["materialsApplied"] = rends.Length > 0 && AllMaterials(rends);
            checks["meshesReadable"] = true;
            foreach (MeshFilter mf in filters) { if (mf.sharedMesh != null && !mf.sharedMesh.isReadable) checks["meshesReadable"] = false; }
            bool pass = true;
            foreach (var kv in checks) { if (!kv.Value) pass = false; }

            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"generatedBy\": \"EbikeDetailPipeline（编辑器批量装配）\",\n");
            sb.Append("  \"prefab\": \"" + PrefabPath + "\",\n");
            sb.Append("  \"prefabBytes\": ").Append(new FileInfo(PrefabPath).Length).Append(",\n");
            sb.Append("  \"forward\": \"+Z（M0 行驶方向）\",\n");
            sb.Append("  \"bones\": [\"Bone_Body\", \"Bone_Rider\", \"Bone_Head\", \"Bone_Steer\", \"Bone_Wheel_F\", \"Bone_Wheel_R\", \"Delivery_Box\"],\n");
            sb.Append("  \"renderers\": ").Append(rends.Length).Append(",\n");
            sb.Append("  \"triangles\": ").Append(tri).Append(",\n");
            sb.Append("  \"materials\": [");
            for (int i = 0; i < MatSpecs.Length; i++) { if (i > 0) sb.Append(", "); sb.Append("\"" + MatSpecs[i].Name + "\""); }
            sb.Append("],\n");
            sb.Append("  \"checks\": {\n");
            int ci = 0;
            foreach (var kv in checks) { sb.Append("    \"" + kv.Key + "\": " + (kv.Value ? "true" : "false")); sb.Append(++ci < checks.Count ? ",\n" : "\n"); }
            sb.Append("  },\n");
            sb.Append("  \"pass\": ").Append(pass ? "true" : "false").Append("\n}\n");
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, sb.ToString(), new UTF8Encoding(false));
            Debug.Log(Marker + " done. pass=" + pass + " renderers=" + rends.Length + " tri=" + tri + " report=" + ReportPath);
            if (!pass && Application.isBatchMode) EditorApplication.Exit(3);
        }
        catch (Exception e)
        {
            Debug.LogError(Marker + " FAILED: " + e);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            throw;
        }
    }

    private static bool AllMaterials(Renderer[] rends)
    {
        foreach (Renderer r in rends)
        {
            if (r.sharedMaterial == null) return false;
            if (r.sharedMaterial.name.StartsWith("Default-", StringComparison.Ordinal)) return false;
        }
        return true;
    }

    private static Transform NewBone(string name, Transform parent, Vector3 localPos)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        return go.transform;
    }

    private static Mesh CombineMeshes(string assetName, string[] partNames, Dictionary<string, Mesh> meshes)
    {
        var combines = new List<CombineInstance>();
        foreach (string p in partNames)
        {
            Mesh m;
            if (!meshes.TryGetValue(p, out m) || m == null) continue;
            combines.Add(new CombineInstance { mesh = m, transform = Matrix4x4.identity, subMeshIndex = 0 });
        }
        var mesh = new Mesh();
        mesh.name = assetName;
        mesh.indexFormat = IndexFormat.UInt32;
        mesh.CombineMeshes(combines.ToArray(), true, false);
        mesh.RecalculateBounds();
        string path = ModelDir + "/" + assetName + ".asset";
        AssetDatabase.CreateAsset(mesh, path);
        FixMetaGuid(path);
        return AssetDatabase.LoadAssetAtPath<Mesh>(path);
    }

    private static GameObject AddMeshObj(Transform parent, string goName, Dictionary<string, Mesh> meshes,
        Dictionary<string, Material> mats, string matKey, Mesh overrideMesh, string partOverride = null, Vector3 cancelOffset = default(Vector3))
    {
        Mesh mesh = overrideMesh;
        if (mesh == null)
        {
            string part = partOverride ?? goName;
            if (!meshes.TryGetValue(part, out mesh) || mesh == null)
            {
                Debug.LogError(Marker + " 缺少部件网格: " + part);
                return null;
            }
        }
        var go = new GameObject(goName);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = -cancelOffset;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mats[matKey];
        mr.shadowCastingMode = ShadowCastingMode.On;
        mr.receiveShadows = true;
        return go;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace("\\", "/");
        if (string.IsNullOrEmpty(parent)) return;
        if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    private static void FixMetaGuid(string assetPath)
    {
        string guid = AssetDatabase.AssetPathToGUID(assetPath);
        if (string.IsNullOrEmpty(guid) || guid.Length != 32) return;
        string metaPath = assetPath + ".meta";
        if (!File.Exists(metaPath)) return;
        string text = File.ReadAllText(metaPath);
        string updated = System.Text.RegularExpressions.Regex.Replace(
            text, @"^guid: .+$", "guid: " + guid, System.Text.RegularExpressions.RegexOptions.Multiline);
        if (updated == text) return;
        File.WriteAllText(metaPath, updated, new UTF8Encoding(false));
        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
    }
}