using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 2026-12-23 接手修复专用 Editor 批处理入口：
///   - RebuildBundleOnly：仅重建 ConfigBundle.json；
///   - BuildBundleAndEventProbe：重建 ConfigBundle 后实跑 WinEventProbe（写出新鲜 win-event-probe.json）；
///   - BuildWindowsFreshWithScene：先重建 M0 场景再调 BuildScript.BuildWindowsW3（输出目录由 SZDQ_WIN_BUILD_DIR 指定）。
/// </summary>
public static class Takeover60BuildRunner
{
    public static void RebuildBundleOnly()
    {
        bool ok = ConfigBundleBuilder.Build();
        AssetDatabase.SaveAssets();
        Debug.Log("[TakeoverBuild] ConfigBundle rebuilt=" + ok);
        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
    }

    public static void BuildBundleAndEventProbe()
    {
        if (!ConfigBundleBuilder.Build())
        {
            Debug.LogError("[TakeoverBuild] ConfigBundle 生成失败，未跑事件探针");
            if (Application.isBatchMode) EditorApplication.Exit(2);
            return;
        }
        AssetDatabase.SaveAssets();
        string outDir = Environment.GetEnvironmentVariable("SZDQ_EVENT_PROBE_DIR");
        if (string.IsNullOrEmpty(outDir))
            outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "Windows", "P3-事件库与结局-20261218"));
        Environment.SetEnvironmentVariable("SZDQ_EVENT_PROBE_DIR", outDir);
        Debug.Log("[TakeoverBuild] Running WinEventProbe with ConfigBundle fresh, outDir=" + outDir);
        WinEventProbe.Run();
    }

    public static void BuildWindowsFreshWithScene()
    {
        string dir = Environment.GetEnvironmentVariable("SZDQ_WIN_BUILD_DIR");
        if (string.IsNullOrEmpty(dir)) throw new Exception("BuildWindowsFreshWithScene 需要环境变量 SZDQ_WIN_BUILD_DIR");
        if (!M0SceneBuilder.Build(false))
            throw new Exception("[TakeoverBuild] M0 场景重建失败，终止 Windows 构建");
        BuildScript.BuildWindowsW3();
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }
    public static void CompileCheckOnly()
    {
        UnityEngine.Debug.Log("[CompileCheck] COMPILE_OK");
    }

    public static void InstallGlesLutSafeGrading()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        // 1) 确保 GlesLutSafeGradingFeature.cs.meta 为 hex32（与 AssetDatabase 内存 guid 一致），供子资产 m_Script 引用稳定。
        MetaGuidHealer.Run();

        string[] guids = AssetDatabase.FindAssets("t:ScriptableRendererData");
        var addedPaths = new System.Collections.Generic.List<string>();
        int attached = 0, skipped = 0;
        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var rd = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(path);
            if (rd == null) continue;

            GlesLutSafeGradingFeature existing = null;
            foreach (var f in rd.rendererFeatures)
            {
                if (f != null && f.GetType() == typeof(GlesLutSafeGradingFeature)) { existing = f as GlesLutSafeGradingFeature; break; }
            }
            if (existing != null)
            {
                // 已挂接：确保序列化字段为生产默认值并写回资产
                existing.enableOnOpenGLES3 = true;
                existing.useCpuLut = true;
                EditorUtility.SetDirty(existing);
                EditorUtility.SetDirty(rd);
                skipped++;
                addedPaths.Add(path + " updatedExisting(defaults)");
                continue;
            }

            var feat = ScriptableObject.CreateInstance<GlesLutSafeGradingFeature>();
            feat.enableOnOpenGLES3 = true;
            feat.useCpuLut = true;
            feat.name = "GlesLutSafeGradingFeature";
            AssetDatabase.AddObjectToAsset(feat, rd);

            var fso = new SerializedObject(feat);
            var actProp = fso.FindProperty("m_Active");
            if (actProp != null) { actProp.boolValue = true; fso.ApplyModifiedPropertiesWithoutUndo(); }

            var rso = new SerializedObject(rd);
            var listProp = rso.FindProperty("m_RendererFeatures");
            listProp.InsertArrayElementAtIndex(listProp.arraySize);
            listProp.GetArrayElementAtIndex(listProp.arraySize - 1).objectReferenceValue = feat;
            rso.ApplyModifiedPropertiesWithoutUndo();

            // URP UpdateMap 私有方法在 Editor（非 IL2CPP）可用，写入准确 localId 列表
            var mapMethod = typeof(ScriptableRendererData).GetMethod("UpdateMap",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (mapMethod != null) mapMethod.Invoke(rd, null);

            // 兜底：确保 m_RendererFeatureMap 是长度匹配的 long 列表（修复外部手改 YAML 造成的非法 hex 字符串）
            rso.Update();
            var mapProp = rso.FindProperty("m_RendererFeatureMap");
            if (mapProp != null && mapProp.isArray && mapProp.arraySize != listProp.arraySize)
            {
                mapProp.arraySize = listProp.arraySize;
            }
            rso.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(rd);
            EditorUtility.SetDirty(feat);
            addedPaths.Add(path + " features=" + listProp.arraySize);
            attached++;
        }

        AssetDatabase.SaveAssets();
        Debug.Log($"[InstallGlesLutSafe] attached={attached} skipped={skipped} totalRendererDataAssets={guids.Length}");
        foreach (string p in addedPaths) Debug.Log("[InstallGlesLutSafe] " + p);

        // 再次回写一次 hex32 meta（若 SaveAssets 过程中有新资产 meta 更新）
        MetaGuidHealer.Run();
        AssetDatabase.SaveAssets();
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }

    public static void UninstallGlesLutFromPackages()
    {
        // 仅清理误挂到 Packages/ 下内置包默认 RendererData 的本特性，绝不触碰 Assets/ 下任何渲染器。
        int removed = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:ScriptableRendererData"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path) || !path.StartsWith("Packages/", StringComparison.Ordinal)) continue;
            var rd = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(path);
            if (rd == null) continue;
            var toRemove = new System.Collections.Generic.List<ScriptableRendererFeature>();
            foreach (var f in rd.rendererFeatures)
                if (f != null && f.GetType() == typeof(GlesLutSafeGradingFeature)) toRemove.Add(f);
            foreach (var f in toRemove)
            {
                var rso = new SerializedObject(rd);
                var listProp = rso.FindProperty("m_RendererFeatures");
                for (int i = listProp.arraySize - 1; i >= 0; i--)
                    if (listProp.GetArrayElementAtIndex(i).objectReferenceValue == f) listProp.DeleteArrayElementAtIndex(i);
                rso.ApplyModifiedPropertiesWithoutUndo();
                UnityEngine.Object.DestroyImmediate(f, true);
                removed++;
            }
            if (toRemove.Count > 0)
            {
                EditorUtility.SetDirty(rd);
                AssetDatabase.SaveAssets();
            }
        }
        Debug.Log("[UninstallGlesLutFromPackages] removed=" + removed);
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }
}
