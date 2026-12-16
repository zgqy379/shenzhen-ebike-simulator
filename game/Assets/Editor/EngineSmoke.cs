// 引擎内一次性体检入口（批处理模式调用，不开窗口）：
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod EngineSmoke.Run -logFile <log>
//
// 只读检查：渲染管线状态、关键资产可否加载、.meta 覆盖率、场景/预制体清单。
// 结果写 game/Logs/engine-smoke.json，便于离线比对与验收引用。
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class EngineSmoke
{
    public static void Run()
    {
        var sb = new StringBuilder();
        sb.AppendLine("{");
        sb.AppendLine("  \"unityVersion\": \"" + Application.unityVersion + "\",");
        sb.AppendLine("  \"appPath\": \"" + (Application.dataPath ?? "").Replace("\\", "/") + "\",");

        var rp = GraphicsSettings.defaultRenderPipeline;
        sb.AppendLine("  \"isURP\": " + (rp != null ? "true" : "false") + ",");
        sb.AppendLine("  \"renderPipelineAsset\": \"" + (rp != null ? AssetDatabase.GetAssetPath(rp) : "") + "\",");

        string[] keys =
        {
            "Assets/Scenes/M0Demo.unity",
            "Assets/Scenes/M1_Segment.unity",
            "Assets/Scenes/S3MainRoad.unity",
            "Assets/Models/Ebike/EB_主角电鸡.prefab"
        };
        sb.AppendLine("  \"assets\": {");
        for (int i = 0; i < keys.Length; i++)
        {
            var obj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(keys[i]);
            sb.AppendLine("    \"" + keys[i] + "\": " + (obj != null ? "true" : "false") +
                          (i == keys.Length - 1 ? "" : ","));
        }
        sb.AppendLine("  },");

        int total = 0, withMeta = 0, missing = 0;
        foreach (var guid in AssetDatabase.FindAssets("", new[] { "Assets" }))
        {
            var p = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(p) || p.EndsWith(".meta")) continue;
            total++;
            if (File.Exists(p + ".meta")) withMeta++;
            else missing++;
        }
        sb.AppendLine("  \"assetCount\": " + total + ",");
        sb.AppendLine("  \"missingMeta\": " + missing + ",");

        var scenes = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" });
        sb.AppendLine("  \"sceneCount\": " + scenes.Length);
        sb.AppendLine("}");
        var dir = Path.Combine(Application.dataPath, "..", "Logs");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "engine-smoke.json"), sb.ToString(), new UTF8Encoding(false));
        Debug.Log("[EngineSmoke] written to " + Path.Combine(dir, "engine-smoke.json"));
        // 交互式编辑器下 Exit 会直接杀掉编辑器实例，只在批处理模式退出。
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }
}
