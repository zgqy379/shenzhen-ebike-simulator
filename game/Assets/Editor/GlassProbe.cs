using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// M0 玻璃可行性探针：只读诊断当前 URP 版本与可用 API，不改动工程设置。
// 用途：在动手写 Renderer Feature 之前，先确认团结引擎 1.11.3（URP 14.0.6）里
// 哪些官方接口真实存在、签名是什么，避免照搬 Unity 文档写法踩版本差异。
public static class GlassProbe
{
    [MenuItem("Build/玻璃探针：环境诊断")]
    public static void RunDiagnostics()
    {
        try
        {
            Debug.Log($"[GLASS] unity={Application.unityVersion}");

            var urp = GraphicsSettings.defaultRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            Debug.Log($"[GLASS] defaultRP={(GraphicsSettings.defaultRenderPipeline == null ? "null" : GraphicsSettings.defaultRenderPipeline.GetType().FullName)}");
            Debug.Log($"[GLASS] isURP={urp != null}");
            if (urp != null)
            {
                Debug.Log($"[GLASS] urpAsm={urp.GetType().Assembly.GetName().Name} ver={urp.GetType().Assembly.GetName().Version}");
                ScriptableRendererData[] data = null;
                var prop = typeof(UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset)
                    .GetProperty("rendererDataList", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (prop != null) data = prop.GetValue(urp) as ScriptableRendererData[];
                if (data == null)
                {
                    var f = typeof(UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset)
                        .GetField("m_RendererDataList", BindingFlags.NonPublic | BindingFlags.Instance);
                    if (f != null) data = f.GetValue(urp) as ScriptableRendererData[];
                }
                Debug.Log($"[GLASS] renderers={(data == null ? -1 : data.Length)}");
                if (data != null)
                    foreach (var d in data)
                        Debug.Log($"[GLASS]   renderer={(d == null ? "null" : d.GetType().Name)}");
            }

            Probe("UnityEngine.Rendering.Universal.ScriptableRendererFeature");
            Probe("UnityEngine.Rendering.Universal.ScriptableRendererData");
            Probe("UnityEngine.Rendering.Universal.ScriptableRenderPass");
            Probe("UnityEngine.Rendering.ScriptableRenderPassInput"); // URP 12+ 枚举
            Probe("UnityEngine.Rendering.Universal.Blitter");
            Probe("UnityEngine.Rendering.RTHandle");
            Probe("UnityEngine.Rendering.RenderingUtils");

            var blit = Probe("UnityEngine.Rendering.Universal.Blitter");
            if (blit != null)
                foreach (var m in blit.GetMethods(BindingFlags.Public | BindingFlags.Static)
                             .Where(m => m.Name.IndexOf("Blit", StringComparison.Ordinal) >= 0))
                    Debug.Log($"[GLASS]   Blitter.{m.Name}({string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name))})");

            var rtu = Probe("UnityEngine.Rendering.RenderingUtils");
            if (rtu != null)
                foreach (var m in rtu.GetMethods(BindingFlags.Public | BindingFlags.Static)
                             .Where(m => m.Name.IndexOf("ReAllocate", StringComparison.Ordinal) >= 0))
                    Debug.Log($"[GLASS]   RenderingUtils.{m.Name}({string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name))})");

            Debug.Log("[GLASS] diagnostics done");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            // 只记日志，不 Exit：探针可能在交互式编辑器里跑，Exit 会直接杀掉编辑器实例。
            Debug.LogError("[GLASS] diagnostics failed: " + e);
        }
    }

    static Type Probe(string full)
    {
        Type t = null;
        try { t = Type.GetType(full); }
        catch { }
        if (t == null)
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { t = a.GetType(full); } catch { }
                if (t != null) break;
            }
        }
        Debug.Log($"[GLASS] type {(t == null ? "MISSING" : "OK")} : {full}");
        return t;
    }
}
