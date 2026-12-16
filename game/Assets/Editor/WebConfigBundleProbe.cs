using System;
using System.IO;
using System.Text;
using SZDQ.Config;
using SZDQ.Game;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 编辑器内验证 WebGL 配置链：Resources/ConfigBundle.json → ConfigCatalog（真实集 + Sample 集）。
/// 批处理入口：-executeMethod WebConfigBundleProbe.Run
/// </summary>
public static class WebConfigBundleProbe
{
    private const string Marker = "[WebConfigProbe]";

    public static void Run()
    {
        bool ok = false;
        try
        {
            ConfigCatalog real = GameBootstrap.LoadConfigFromBundle(null);
            ConfigCatalog sample = GameBootstrap.LoadConfigFromBundle("Sample");
            ok = real.Documents.Count > 0 && real.Entries.Count > 0 && real.Errors.Count == 0
                 && sample.Documents.Count > 0 && sample.Entries.Count > 0 && sample.Errors.Count == 0;

            string logsDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
            if (!Directory.Exists(logsDir)) Directory.CreateDirectory(logsDir);
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"generatedBy\": \"WebConfigBundleProbe（编辑器 Resources.Load 验证）\",");
            sb.AppendLine("  \"real\": { \"documents\": " + real.Documents.Count + ", \"entries\": " + real.Entries.Count +
                          ", \"errors\": " + real.Errors.Count + " },");
            sb.AppendLine("  \"sample\": { \"documents\": " + sample.Documents.Count + ", \"entries\": " + sample.Entries.Count +
                          ", \"errors\": " + sample.Errors.Count + " },");
            sb.AppendLine("  \"pass\": " + (ok ? "true" : "false"));
            sb.AppendLine("}");
            string path = Path.Combine(logsDir, "web-config-bundle-probe.json");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            Debug.Log(Marker + " result=" + path + "; pass=" + ok
                      + "; real=" + real.Documents.Count + "/" + real.Entries.Count + "/err" + real.Errors.Count
                      + "; sample=" + sample.Documents.Count + "/" + sample.Entries.Count + "/err" + sample.Errors.Count);
        }
        catch (Exception e)
        {
            Debug.LogError(Marker + " failed: " + e);
        }
        if (Application.isBatchMode)
        {
            EditorApplication.delayCall += delegate { EditorApplication.Exit(ok ? 0 : 2); };
        }
    }
}
