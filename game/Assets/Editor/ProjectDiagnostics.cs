using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// 只读诊断：打印实际生效的渲染管线、质量档引用、鸿蒙构建目标枚举。
public static class ProjectDiagnostics
{
    [MenuItem("Tools/诊断工程")]
    public static void Run()
    {
        Debug.Log("[DIAG] engine=" + Application.unityVersion);
        var rp = GraphicsSettings.defaultRenderPipeline;
        Debug.Log("[DIAG] GraphicsSettings.defaultRenderPipeline = " + (rp ? rp.name + " (" + rp.GetType().Name + ")" : "null"));
        Debug.Log("[DIAG] quality levels=" + QualitySettings.names.Length + " current=" + QualitySettings.GetQualityLevel()
            + " currentRP=" + (QualitySettings.renderPipeline ? QualitySettings.renderPipeline.name : "null"));
        var urpGuids = AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset");
        foreach (var g in urpGuids)
            Debug.Log("[DIAG] URP asset found: " + AssetDatabase.GUIDToAssetPath(g));
        var rendererGuids = AssetDatabase.FindAssets("t:ScriptableRendererData");
        foreach (var g in rendererGuids)
            Debug.Log("[DIAG] renderer data found: " + AssetDatabase.GUIDToAssetPath(g) + " guid=" + g);
        foreach (BuildTarget t in Enum.GetValues(typeof(BuildTarget)))
        {
            var n = t.ToString();
            if (n.IndexOf("Harmony", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Open", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Embedded", StringComparison.OrdinalIgnoreCase) >= 0)
                Debug.Log("[DIAG] build target " + n + " = " + (int)t);
        }
        Debug.Log("[DIAG] 完成");
    }
}
