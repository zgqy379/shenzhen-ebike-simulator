using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// 只读校验：确认 URP 管线资产是否真的挂到 Graphics / Quality，并输出实际生效的管线类型。
public static class UrpVerify
{
    public static void Verify()
    {
        var g = GraphicsSettings.defaultRenderPipeline;
        var q = QualitySettings.renderPipeline;
        var cur = GraphicsSettings.currentRenderPipeline;

        Debug.Log("[VERIFY] graphics.defaultRenderPipeline = " + (g == null ? "null" : g.name + " (" + g.GetType().FullName + ")"));
        Debug.Log("[VERIFY] quality.renderPipeline          = " + (q == null ? "null" : q.name + " (" + q.GetType().FullName + ")"));
        Debug.Log("[VERIFY] graphics.currentRenderPipeline  = " + (cur == null ? "null" : cur.name + " (" + cur.GetType().FullName + ")"));
        Debug.Log("[VERIFY] isURP = " + (cur is UniversalRenderPipelineAsset));
        Debug.Log("[VERIFY] colorSpace = " + PlayerSettings.colorSpace);
        Debug.Log("[VERIFY] qualityLevels = " + QualitySettings.names.Length);
    }
}
