// 资产 .meta guid 修复器（P0-2）：把 game/Assets 下所有非 32 位 hex 的 .meta guid（团结 2022.3 偶发写入的 56 位 Base64）
// 回写为 AssetDatabase 内存中的 32 位 hex guid，使磁盘 meta 与场景/预制体/材质引用一致；并统计悬空 guid 引用。
//   Tuanjie.exe -batchmode -nographics -quit -projectPath <game> -executeMethod MetaGuidHealer.Run -logFile <log>
// 只改 .meta 文本，不 ImportAsset、不 Refresh（避免编辑器又把 guid 写回 Base64）。
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class MetaGuidHealer
{
    private const string Marker = "[MetaHeal]";
    private static readonly Regex GuidLine = new Regex(@"^guid: (.+)$", RegexOptions.Multiline);
    private static readonly Regex HexGuidRef = new Regex(@"guid: ([0-9a-f]{32})");
    private static readonly Regex Hex32 = new Regex("^[0-9a-f]{32}$");

    public static void Run()
    {
        int scanned = 0, fixedCount = 0, skipped = 0;
        List<string> fixedList = new List<string>();
        List<string> skippedList = new List<string>();
        try
        {
            string dataRoot = Application.dataPath.Replace('\\', '/').TrimEnd('/');
            string[] metas = Directory.GetFiles(Application.dataPath, "*.meta", SearchOption.AllDirectories);
            Array.Sort(metas, StringComparer.Ordinal);
            for (int i = 0; i < metas.Length; i++)
            {
                string metaPath = metas[i].Replace('\\', '/');
                scanned++;
                string text;
                try { text = File.ReadAllText(metaPath); }
                catch (Exception e) { skipped++; skippedList.Add(metaPath + " read-failed: " + e.Message); continue; }

                Match m = GuidLine.Match(text);
                if (!m.Success) { skipped++; skippedList.Add(metaPath + " no-guid-line"); continue; }
                string g = m.Groups[1].Value.Trim();
                if (g.Length == 32 && Hex32.IsMatch(g)) continue; // 已是 hex32

                // Assets/xxx.meta -> Assets/xxx
                string assetFull = metaPath.Substring(0, metaPath.Length - 5);
                string assetPath = "Assets/" + assetFull.Substring(dataRoot.Length + 1);
                string hex = AssetDatabase.AssetPathToGUID(assetPath);
                if (string.IsNullOrEmpty(hex) || hex.Length != 32 || !Hex32.IsMatch(hex))
                {
                    skipped++;
                    skippedList.Add(assetPath + " AssetPathToGUID='" + (hex ?? "null") + "'");
                    continue;
                }
                string updated = GuidLine.Replace(text, "guid: " + hex, 1);
                if (updated == text) { skipped++; skippedList.Add(assetPath + " unchanged"); continue; }
                File.WriteAllText(metaPath, updated, new UTF8Encoding(false));
                fixedCount++;
                if (fixedList.Count < 300) fixedList.Add(assetPath + " : " + g.Substring(0, Math.Min(12, g.Length)) + "… -> " + hex);
            }

            // 悬空引用统计：game/Assets 下 YAML/JSON 中的 hex guid 引用，既不在 game/Assets 的 .meta 里，也不在 PackageCache 里
            HashSet<string> known = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < metas.Length; i++)
            {
                try
                {
                    string t = File.ReadAllText(metas[i]);
                    Match m = GuidLine.Match(t);
                    if (m.Success) known.Add(m.Groups[1].Value.Trim());
                }
                catch (Exception) { }
            }
            string pkgCache = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library", "PackageCache"));
            bool hasPackageCache = Directory.Exists(pkgCache);
            if (hasPackageCache)
            {
                string[] pkgMetas = Directory.GetFiles(pkgCache, "*.meta", SearchOption.AllDirectories);
                for (int i = 0; i < pkgMetas.Length; i++)
                {
                    try
                    {
                        string t = File.ReadAllText(pkgMetas[i]);
                        Match m = GuidLine.Match(t);
                        if (m.Success) known.Add(m.Groups[1].Value.Trim());
                    }
                    catch (Exception) { }
                }
            }

            string[] scanExts = { "*.unity", "*.prefab", "*.mat", "*.asset", "*.json" };
            Dictionary<string, int> missingByFile = new Dictionary<string, int>(StringComparer.Ordinal);
            int missingTotal = 0;
            HashSet<string> missingGuids = new HashSet<string>(StringComparer.Ordinal);
            foreach (string ext in scanExts)
            {
                string[] files = Directory.GetFiles(Application.dataPath, ext, SearchOption.AllDirectories);
                for (int i = 0; i < files.Length; i++)
                {
                    string fp = files[i].Replace('\\', '/');
                    string text;
                    try { text = File.ReadAllText(fp); }
                    catch (Exception) { continue; }
                    int c = 0;
                    foreach (Match mm in HexGuidRef.Matches(text))
                    {
                        string g = mm.Groups[1].Value;
                        if (g.StartsWith("00000000", StringComparison.Ordinal)) continue;
                        if (known.Contains(g)) continue;
                        c++;
                        missingGuids.Add(g);
                    }
                    if (c > 0)
                    {
                        string rel = "Assets/" + fp.Substring(dataRoot.Length + 1);
                        missingByFile[rel] = c;
                        missingTotal += c;
                    }
                }
            }

            bool pass = fixedCount > 0 || skipped == 0;
            // 只要还有非 hex meta 未修成功就判失败；悬空引用如实写报告（可能是包缓存缺失时的正常现象）
            bool formatOk = true;
            for (int i = 0; i < metas.Length; i++)
            {
                try
                {
                    string t = File.ReadAllText(metas[i]);
                    Match m = GuidLine.Match(t);
                    if (m.Success)
                    {
                        string g = m.Groups[1].Value.Trim();
                        if (!(g.Length == 32 && Hex32.IsMatch(g))) { formatOk = false; break; }
                    }
                }
                catch (Exception) { }
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"generatedBy\": \"MetaGuidHealer\",\n");
            sb.Append("  \"unityVersion\": \"").Append(Application.unityVersion).Append("\",\n");
            sb.Append("  \"metasScanned\": ").Append(scanned).Append(",\n");
            sb.Append("  \"fixedCount\": ").Append(fixedCount).Append(",\n");
            sb.Append("  \"skippedCount\": ").Append(skipped).Append(",\n");
            sb.Append("  \"allHexAfterFix\": ").Append(formatOk ? "true" : "false").Append(",\n");
            sb.Append("  \"packageCachePresent\": ").Append(hasPackageCache ? "true" : "false").Append(",\n");
            sb.Append("  \"danglingRefCount\": ").Append(missingTotal).Append(",\n");
            sb.Append("  \"danglingGuidCount\": ").Append(missingGuids.Count).Append(",\n");
            sb.Append("  \"danglingByFile\": {");
            bool first = true;
            foreach (KeyValuePair<string, int> kv in missingByFile)
            {
                if (!first) sb.Append(",");
                first = false;
                sb.Append("\n    \"").Append(kv.Key.Replace("\\", "\\\\")).Append("\": ").Append(kv.Value);
            }
            sb.Append("\n  },\n");
            sb.Append("  \"fixedSample\": [");
            for (int i = 0; i < fixedList.Count && i < 12; i++)
            {
                if (i > 0) sb.Append(",");
                sb.Append("\n    \"").Append(fixedList[i].Replace("\\", "\\\\")).Append("\"");
            }
            sb.Append("\n  ],\n");
            sb.Append("  \"skippedSample\": [");
            for (int i = 0; i < skippedList.Count && i < 12; i++)
            {
                if (i > 0) sb.Append(",");
                sb.Append("\n    \"").Append(skippedList[i].Replace("\\", "\\\\")).Append("\"");
            }
            sb.Append("\n  ],\n");
            sb.Append("  \"pass\": ").Append(formatOk ? "true" : "false").Append("\n");
            sb.Append("}\n");

            string logDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
            Directory.CreateDirectory(logDir);
            string reportPath = Path.Combine(logDir, "meta-guid-heal.json");
            File.WriteAllText(reportPath, sb.ToString(), new UTF8Encoding(false));

            Debug.Log(Marker + " done: scanned=" + scanned + "; fixed=" + fixedCount + "; skipped=" + skipped
                      + "; allHexAfterFix=" + formatOk + "; danglingRefs=" + missingTotal + " (" + missingGuids.Count + " guids); report=" + reportPath);
            Finish(formatOk ? 0 : 2);
        }
        catch (Exception e)
        {
            Debug.LogError(Marker + " FAILED: " + e);
            Finish(2);
        }
    }

    private static void Finish(int code)
    {
        if (Application.isBatchMode)
        {
            EditorApplication.delayCall += delegate { EditorApplication.Exit(code); };
        }
    }
}
