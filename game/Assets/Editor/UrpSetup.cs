using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// 一次性工程配置：创建 3D URP 管线资产并挂到 Graphics / Quality 设置。
// 渲染管线资产的创建走 URP 自己的菜单代码（CreateRendererAsset 为 internal，用反射调用）。
public static class UrpSetup
{
    [MenuItem("Tools/设置 URP 管线")]
    public static void Setup()
    {
        const string dir = "Assets/Settings";
        const string path = dir + "/UniversalRP.asset";
        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

        // URP 14.0.6 没有 UniversalRenderPipelineAsset.RendererType 嵌套枚举（CS0426），
        // 改为直接实例化 UniversalRendererData 再交给 Create 组装。
        const string rendererPath = dir + "/UniversalRenderer.asset";
        var rendererData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
        if (rendererData == null)
        {
            rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            if (rendererData == null) throw new Exception("创建 UniversalRendererData 失败");
            AssetDatabase.CreateAsset(rendererData, rendererPath);
        }

        var mCreate = typeof(UniversalRenderPipelineAsset).GetMethod(
            "Create",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            new[] { typeof(ScriptableRendererData) },
            null);
        if (mCreate == null) throw new Exception("UniversalRenderPipelineAsset.Create(ScriptableRendererData) 不存在");
        var asset = mCreate.Invoke(null, new object[] { rendererData }) as UniversalRenderPipelineAsset;
        if (asset == null) throw new Exception("创建 UniversalRenderPipelineAsset 失败");
        AssetDatabase.CreateAsset(asset, path);
        AssetDatabase.SaveAssets();

        GraphicsSettings.defaultRenderPipeline = asset;
        int prev = QualitySettings.GetQualityLevel();
        for (int i = 0; i < QualitySettings.names.Length; i++)
        {
            QualitySettings.SetQualityLevel(i, false);
            QualitySettings.renderPipeline = asset;
        }
        QualitySettings.SetQualityLevel(prev, false);

        // URP 14 的全局设置资产（Ensure 为 internal）。
        var gsType = Type.GetType("UnityEngine.Rendering.Universal.UniversalRenderPipelineGlobalSettings, Unity.RenderPipelines.Universal.Runtime");
        if (gsType != null)
        {
            var ensure = gsType.GetMethod("Ensure", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (ensure != null) ensure.Invoke(null, new object[] { "", true });
            else Debug.LogWarning("[URP] UniversalRenderPipelineGlobalSettings.Ensure 不存在");
        }
        else Debug.LogWarning("[URP] 全局设置类型未找到");

        AssetDatabase.SaveAssets();
        Debug.Log("[URP] 管线资产 " + path + " 已创建并挂到 Graphics 与 " + QualitySettings.names.Length + " 个质量档");
    }
}
