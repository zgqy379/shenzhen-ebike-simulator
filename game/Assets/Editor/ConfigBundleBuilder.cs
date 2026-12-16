using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SZDQ.Config;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 把 Assets/Config 下所有 JSON 打进 Resources/ConfigBundle.json。
/// WebGL 无同步文件 IO 与目录列举，GameBootstrap 在 WebGL 下从该 bundle 读配置。
/// 每次 WebGL 构建前自动重建；也可手动菜单执行。
/// </summary>
public static class ConfigBundleBuilder
{
    public const string BundlePath = "Assets/Resources/ConfigBundle.json";

    [MenuItem("Build/生成 WebGL 配置 bundle")]
    public static void BuildFromMenu()
    {
        bool ok = Build();
        Debug.Log("[ConfigBundle] 生成结果：" + (ok ? "成功" : "失败") + " → " + BundlePath);
    }

    public static bool Build()
    {
        try
        {
            string configRoot = Path.Combine(Application.dataPath, "Config");
            if (!Directory.Exists(configRoot))
            {
                Debug.LogError("[ConfigBundle] 找不到配置目录：" + configRoot);
                return false;
            }

            Dictionary<string, string> texts = new Dictionary<string, string>(StringComparer.Ordinal);
            string[] files = Directory.GetFiles(configRoot, "*.json", SearchOption.AllDirectories);
            for (int i = 0; i < files.Length; i++)
            {
                string full = files[i].Replace('\\', '/');
                string root = configRoot.Replace('\\', '/').TrimEnd('/');
                if (!full.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase)) continue;
                string key = full.Substring(root.Length + 1);
                texts[key] = File.ReadAllText(files[i]);
            }

            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
            {
                AssetDatabase.CreateFolder("Assets", "Resources");
            }

            string outPath = Path.Combine(Application.dataPath, "Resources", "ConfigBundle.json");
            string json = ConfigBundle.BuildJson(texts);
            File.WriteAllText(outPath, json.Replace("\r\n", "\n").Replace("\r", "\n"), new UTF8Encoding(false));
            AssetDatabase.ImportAsset(BundlePath, ImportAssetOptions.ForceUpdate);
            Debug.Log("[ConfigBundle] 写入 " + texts.Count + " 个配置 JSON → " + BundlePath);
            return true;
        }
        catch (Exception e)
        {
            Debug.LogError("[ConfigBundle] 生成失败：" + e);
            return false;
        }
    }
}
