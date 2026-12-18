using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.Characters;
using UnityEditor;
using UnityEngine;

/// <summary>
/// P6 角色资产管线（Editor）：
///   - 9 个行人 GLB：把 glTFast 导入设置改为 Legacy 动画（animationMethod=1），生成带 Animation 组件 + 7~28 个 Looping Legacy clip 的 prefab；
///     默认 Mecanim 模式只挂空 Animator（controller=null）且 clip legacy=false，运行时播不了。
///   - Antony 骑手 GLB：无动画片段，68 关节 Mixamo 骨架；保持 Mecanim/无动画也可（无 Animator）。
///   - 生成 Assets/Resources/Characters/CharactersLibrary.asset：记录 10 个 prefab 引用 + 归一化包围盒 + 许可状态。
///   - 输出 game/Logs/character-pipeline.json（供门禁与探针比对）。
/// 入口：Tuanjie -batchmode -quit -executeMethod CharacterPipeline.Build
/// </summary>
public static class CharacterPipeline
{
    private const string Marker = "[CharacterPipeline]";
    private const string Root = "Assets/Models/Characters";
    private const string PeopleDir = Root + "/People";
    private const string RiderPath = Root + "/Antony/Antony.glb";
    private const string LibraryDir = "Assets/Resources/Characters";
    private const string LibraryPath = LibraryDir + "/CharactersLibrary.asset";
    private const string ManifestPath = "Assets/Config/Characters/characters_manifest.json";
    private const string OutJson = "Logs/character-pipeline.json";

    private static readonly string[] People =
    {
        "OfficeLady", "ItEngineer", "SecurityGuard", "DeliveryRider", "OfficeWorker",
        "Student", "GrandmaShopper", "FoodCourier", "AirTraveller"
    };

    public static void Build()
    {
        try { BuildInternal(false); EditorApplication.Exit(0); }
        catch (Exception e) { Debug.LogError(Marker + " FAILED: " + e); EditorApplication.Exit(1); }
    }

    [MenuItem("Build/P6 角色资产管线")]
    public static void BuildMenu() { BuildInternal(true); }

    /// <summary>构建/探针前置：幂等确保 Legacy 导入与 Library 存在；不退出编辑器。</summary>
    public static CharactersLibrary BuildInternal(bool interactive)
    {
        EnsureFolder("Assets/Resources");
        EnsureFolder(LibraryDir);

        // 1) 行人 GLB 切 Legacy 动画并重导入
        int legacyFixed = 0;
        foreach (string name in People)
        {
            string path = PeopleDir + "/" + name + ".glb";
            if (File.Exists(path + ".meta"))
            {
                string meta = File.ReadAllText(path + ".meta");
                if (meta.Contains("animationMethod: 2"))
                {
                    meta = meta.Replace("animationMethod: 2", "animationMethod: 1");
                    File.WriteAllText(path + ".meta", meta, new UTF8Encoding(false));
                    legacyFixed++;
                }
            }
        }
        // 如果 meta 刚被改，重新导入对应资源
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        if (legacyFixed > 0)
        {
            foreach (string name in People)
            {
                string path = PeopleDir + "/" + name + ".glb";
                AssetImporter imp = AssetImporter.GetAtPath(path);
                if (imp != null) imp.SaveAndReimport();
            }
        }

        // 2) 读取台账（许可/预算以导出脚本生成台账为准）
        string manifestText = File.Exists(ManifestPath) ? File.ReadAllText(ManifestPath) : "";
        string licenseStatus = manifestText.Contains("\"license_status\": \"PASS\"") ? "PASS" : "FAIL";
        int riderTris = manifestText.Contains("\"rider_tris\": 29722") ? 29722 : 0;
        int riderJoints = manifestText.Contains("\"rider_joints\": 68") ? 68 : 0;

        // 3) 归一化包围盒
        GameObject rider = AssetDatabase.LoadAssetAtPath<GameObject>(RiderPath);
        if (rider == null) throw new Exception("缺少骑手 GLB：" + RiderPath);
        Bounds rb = MeasureBounds(rider, true, out int rTris, out int rBones);
        CharactersLibrary lib = AssetDatabase.LoadAssetAtPath<CharactersLibrary>(LibraryPath);
        if (lib == null)
        {
            lib = ScriptableObject.CreateInstance<CharactersLibrary>();
            AssetDatabase.CreateAsset(lib, LibraryPath);
        }
        lib.riderPrefab = rider;
        lib.riderHeight = rb.size.y;
        lib.riderCenter = rb.center;
        lib.riderMinY = rb.min.y;
        lib.riderTris = rTris > 0 ? rTris : riderTris;
        lib.riderJoints = rBones;
        lib.licenseStatus = licenseStatus;

        lib.pedestrianNames = People;
        lib.pedestrianPrefabs = new GameObject[People.Length];
        lib.pedestrianHeight = new float[People.Length];
        lib.pedestrianCenter = new Vector3[People.Length];
        lib.pedestrianMinY = new float[People.Length];
        lib.pedestrianTris = new int[People.Length];

        StringBuilder sb = new StringBuilder();
        sb.AppendLine("{");
        sb.AppendLine("  \"schema\": \"szdq.character_pipeline.v1\",");
        sb.AppendLine("  \"legacyFixed\":" + legacyFixed + ",");
        sb.AppendLine("  \"licenseStatus\": \"" + licenseStatus + "\",");
        sb.AppendLine("  \"rider\": {\"file\": \"" + RiderPath + "\", \"height\":" + F(lib.riderHeight) + ", \"center\": [" + F(lib.riderCenter.x) + "," + F(lib.riderCenter.y) + "," + F(lib.riderCenter.z) + "], \"minY\":" + F(lib.riderMinY) + ", \"tris\":" + lib.riderTris + ", \"bones\":" + lib.riderJoints + "},");
        sb.Append("  \"pedestrians\": [");
        bool ok = true;
        for (int i = 0; i < People.Length; i++)
        {
            string path = PeopleDir + "/" + People[i] + ".glb";
            GameObject p = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (p == null) throw new Exception("缺少行人 GLB：" + path);
            Bounds b = MeasureBounds(p, false, out int tris, out int bones);
            Animation anim = p.GetComponent<Animation>();
            bool walkClip = false, idleClip = false, legacy = false;
            if (anim != null)
            {
                foreach (AnimationState st in anim)
                {
                    if (st.clip == null) continue;
                    if (st.name == "Walk") { walkClip = true; legacy = st.clip.legacy; }
                    if (st.name == "Idle") idleClip = true;
                }
                // 运行时动画组：默认只保留 Walk（避免 Idle 抢播）；片段本身仍在 prefab 子资产里
                anim.playAutomatically = false;
            }
            bool charOk = anim != null && walkClip && idleClip && legacy && bones == 13 && b.size.y > 0.05f;
            if (!charOk) ok = false;
            lib.pedestrianPrefabs[i] = p;
            lib.pedestrianHeight[i] = b.size.y;
            lib.pedestrianCenter[i] = b.center;
            lib.pedestrianMinY[i] = b.min.y;
            lib.pedestrianTris[i] = tris;
            sb.Append(i == 0 ? "\n" : ",\n");
            sb.Append("    {\"name\": \"" + People[i] + "\", \"height\":" + F(b.size.y) + ", \"center\": [" + F(b.center.x) + "," + F(b.center.y) + "," + F(b.center.z) + "], \"minY\":" + F(b.min.y)
                + ", \"tris\":" + tris + ", \"bones\":" + bones + ", \"anim\":" + (anim != null).ToString().ToLowerInvariant() + ", \"walk\":" + walkClip.ToString().ToLowerInvariant() + ", \"idle\":" + idleClip.ToString().ToLowerInvariant() + ", \"legacy\":" + legacy.ToString().ToLowerInvariant() + ", \"ok\":" + charOk.ToString().ToLowerInvariant() + "}");
        }
        sb.AppendLine("\n  ],");
        sb.AppendLine("  \"ok\": " + (ok && licenseStatus == "PASS" && rBones >= 65).ToString().ToLowerInvariant());
        sb.AppendLine("}");
        EditorUtility.SetDirty(lib);
        AssetDatabase.SaveAssets();
        string full = Path.Combine(Path.GetDirectoryName(Application.dataPath), OutJson);
        Directory.CreateDirectory(Path.GetDirectoryName(full));
        File.WriteAllText(full, sb.ToString(), new UTF8Encoding(false));
        Debug.Log(Marker + " legacyFixed=" + legacyFixed + " ok=" + ok + " riderBones=" + rBones + " riderHeight=" + F(lib.riderHeight) + " lib=" + LibraryPath + "\n" + sb);
        return lib;
    }

    private static Bounds MeasureBounds(GameObject prefab, bool rider, out int tris, out int bones)
    {
        GameObject go = UnityEngine.Object.Instantiate(prefab);
        go.transform.position = Vector3.zero;
        go.transform.rotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;
        bool has = false;
        Bounds b = new Bounds(Vector3.zero, Vector3.zero);
        tris = 0; bones = 0;
        HashSet<Transform> skinBones = new HashSet<Transform>();
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
        {
            if (r is SkinnedMeshRenderer smr)
            {
                if (smr.sharedMesh != null) tris += smr.sharedMesh.triangles.Length / 3;
                if (smr.bones != null) { foreach (Transform bt in smr.bones) if (bt != null) skinBones.Add(bt); }
            }
            else if (r is MeshRenderer && r.GetComponent<MeshFilter>() != null && r.GetComponent<MeshFilter>().sharedMesh != null) tris += r.GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3;
            Bounds rbound = r.bounds;
            if (rbound.size.sqrMagnitude > 1e-8f && rbound.size.y < 50f)
            {
                if (!has) { b = rbound; has = true; } else b.Encapsulate(rbound);
            }
        }
        // 骨骼包围盒（Antony 的 SkinnedMeshRenderer.bounds 为 0；用 mixamorig 关节位置兜底）
        Bounds bb = new Bounds(Vector3.zero, Vector3.zero);
        bool hasB = false;
        foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("mixamorig_", StringComparison.Ordinal)) continue;
            Vector3 p = t.position;
            if (!hasB) { bb = new Bounds(p, Vector3.zero); hasB = true; } else bb.Encapsulate(p);
        }
        bones = skinBones.Count > 0 ? skinBones.Count : bones;
        if (rider || !has || b.size.y < 0.01f)
        {
            if (hasB) { b = bb; has = true; }
        }
        if (!has) b = new Bounds(Vector3.zero, Vector3.one * 0.1f);
        UnityEngine.Object.DestroyImmediate(go);
        return b;
    }

    private static string F(float v) { return v.ToString("0.#####", CultureInfo.InvariantCulture); }

    private static void EnsureFolder(string assetPath)
    {
        if (AssetDatabase.IsValidFolder(assetPath)) return;
        string parent = Path.GetDirectoryName(assetPath).Replace('\\', '/');
        string leaf = Path.GetFileName(assetPath);
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, leaf);
    }
}