using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// M0 玻璃可行性探针 v2：精确判定 URP 自定义 Pass 所需 API。
// v1 只探测固定全名，容易把「换了命名空间」误判成「缺失」，所以这里按类型名模糊扫描全部程序集，
// 并反射 RTHandle / CommandBuffer.Blit / ScriptableRenderer 的真实签名。
public static class GlassProbe2
{
    [MenuItem("Build/玻璃探针：API 精查")]
    public static void Run()
    {
        try
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies()
                         .Where(a => a.GetName().Name.IndexOf("RenderPipeline", StringComparison.Ordinal) >= 0)
                         .OrderBy(a => a.GetName().Name))
                Debug.Log($"[G2] asm {a.GetName().Name} {a.GetName().Version}");

            string[] keys = { "Blitter", "RenderingUtils", "RenderPassInput", "RTHandles" };
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] ts;
                try { ts = a.GetTypes(); }
                catch { continue; }
                foreach (var t in ts)
                {
                    if (keys.Any(k => t.Name.IndexOf(k, StringComparison.Ordinal) >= 0))
                        Debug.Log($"[G2] type {t.FullName}");
                }
            }

            var rtHandle = typeof(RTHandle);
            foreach (var m in rtHandle.GetMethods(BindingFlags.Public | BindingFlags.Static))
                Debug.Log($"[G2] RTHandle.{m.Name}({string.Join(",", m.GetParameters().Select(p => p.ParameterType.Name))})");

            var cb = typeof(CommandBuffer);
            foreach (var m in cb.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == "Blit").Take(8))
                Debug.Log($"[G2] CommandBuffer.Blit({string.Join(",", m.GetParameters().Select(p => p.ParameterType.Name))})");

            var sr = typeof(UnityEngine.Rendering.Universal.ScriptableRenderer);
            foreach (var m in sr.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                         .Where(m => m.Name.IndexOf("pass", StringComparison.OrdinalIgnoreCase) >= 0))
                Debug.Log($"[G2] ScriptableRenderer.{m.Name}({string.Join(",", m.GetParameters().Select(p => p.ParameterType.Name))})");

            Debug.Log("[G2] done");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            Debug.LogError("[G2] failed: " + e);
            if (Application.isBatchMode) EditorApplication.Exit(1);
        }
    }
}
