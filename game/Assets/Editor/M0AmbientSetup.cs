// 引擎环境声层（底噪 / 环境 / 配乐）资产导入器：批处理入口，幂等可复跑。
//   Tuanjie.exe -batchmode -nographics -projectPath <game> -executeMethod M0AmbientSetup.BuildAll -logFile <log>
//
// 做三件事：
//   1) 从 音频/M1五层 复制 3 条已按分层目标响度归一的循环素材到 Assets/Resources/Audio/Ambient：
//        bed_city_low_30s.wav       底噪  -33 LUFS
//        amb_main_road_day_30s.wav  环境  -26 LUFS（S3 主干道白天/黄昏）
//        music_main_loop_32s.wav    配乐  -21 LUFS（M1 基础层）
//   2) 设导入参数：CompressedInMemory + Vorbis 0.7（循环 2D 常驻，兼顾包体与内存；WebGL 也可用）。
//   3) 把新资产的 Base64 meta guid 修成 32 位 hex，并写报告 game/Logs/m0-ambient-setup.json。
using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class M0AmbientSetup
{
    private const string Marker = "[AmbientSetup]";
    private const string ResDir = "Assets/Resources/Audio/Ambient";
    private static readonly string[,] Clips =
    {
        { "bed_city_low_30s.wav", "01_底噪/bed_city_low_30s.wav" },
        { "amb_main_road_day_30s.wav", "02_环境/amb_main_road_day_30s.wav" },
        { "music_main_loop_32s.wav", "05_配乐/music_main_loop_32s.wav" }
    };

    static M0AmbientSetup()
    {
        // 仅为触发编译；批处理入口由 -executeMethod 调用。
    }

    public static void BuildAll()
    {
        try
        {
            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string srcRoot = Path.Combine(repoRoot, "音频", "M1五层");
            EnsureFolder("Assets/Resources");
            EnsureFolder("Assets/Resources/Audio");
            EnsureFolder(ResDir);

            int copied = 0;
            for (int i = 0; i < Clips.GetLength(0); i++)
            {
                string src = Path.Combine(srcRoot, Clips[i, 1].Replace('/', Path.DirectorySeparatorChar));
                string dst = Path.Combine(Application.dataPath, "Resources", "Audio", "Ambient", Clips[i, 0]);
                if (!File.Exists(src))
                {
                    Debug.LogError(Marker + " 源素材缺失：" + src);
                    continue;
                }
                if (!File.Exists(dst) || new FileInfo(dst).Length != new FileInfo(src).Length)
                {
                    File.Copy(src, dst, true);
                    copied++;
                }
            }
            AssetDatabase.Refresh();

            int configured = 0;
            int present = 0;
            StringBuilder detail = new StringBuilder();
            for (int i = 0; i < Clips.GetLength(0); i++)
            {
                string assetPath = ResDir + "/" + Clips[i, 0];
                AudioImporter imp = AssetImporter.GetAtPath(assetPath) as AudioImporter;
                if (imp != null)
                {
                    AudioImporterSampleSettings s = imp.defaultSampleSettings;
                    s.loadType = AudioClipLoadType.CompressedInMemory;
                    s.compressionFormat = AudioCompressionFormat.Vorbis;
                    s.quality = 0.7f;
                    s.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
                    imp.defaultSampleSettings = s;
                    imp.loadInBackground = false;
                    imp.forceToMono = false;
                    imp.SaveAndReimport();
                    configured++;
                }
                AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
                if (clip != null) present++;
                if (detail.Length > 0) detail.Append(",");
                detail.Append("\n    {\"file\": \"").Append(Clips[i, 0]).Append("\", \"exists\": ")
                      .Append(clip != null ? "true" : "false")
                      .Append(", \"lengthSeconds\": ").Append(clip != null ? clip.length.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) : "0")
                      .Append(", \"channels\": ").Append(clip != null ? clip.channels : 0)
                      .Append(", \"frequency\": ").Append(clip != null ? clip.frequency : 0)
                      .Append(", \"loadType\": \"CompressedInMemory\", \"compression\": \"Vorbis\", \"quality\": 0.7}");
            }

            int fixedGuids = 0;
            if (FixMetaGuid(ResDir)) fixedGuids++;
            for (int i = 0; i < Clips.GetLength(0); i++)
            {
                if (FixMetaGuid(ResDir + "/" + Clips[i, 0])) fixedGuids++;
            }

            bool pass = present == Clips.GetLength(0) && configured == Clips.GetLength(0);
            string report = "{\n"
                + "  \"generatedBy\": \"M0AmbientSetup\",\n"
                + "  \"copiedFiles\": " + copied + ",\n"
                + "  \"configuredImporters\": " + configured + ",\n"
                + "  \"clipsPresent\": " + present + ",\n"
                + "  \"fixedMetaGuids\": " + fixedGuids + ",\n"
                + "  \"clips\": [" + detail + "\n  ],\n"
                + "  \"pass\": " + (pass ? "true" : "false") + "\n"
                + "}\n";
            string logDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
            Directory.CreateDirectory(logDir);
            string reportPath = Path.Combine(logDir, "m0-ambient-setup.json");
            File.WriteAllText(reportPath, report, new UTF8Encoding(false));
            Debug.Log(Marker + " done: pass=" + pass + "; copied=" + copied + "; configured=" + configured
                      + "; present=" + present + "; fixedMetaGuids=" + fixedGuids + "; report=" + reportPath);
            Finish(pass ? 0 : 2);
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

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(parent)) return;
        parent = parent.Replace("\\", "/");
        if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    /// <summary>团结 2022.3 导入新资产偶尔把 .meta guid 写成 44 字符 Base64；这里改回 AssetDatabase 的 32 位 hex。</summary>
    private static bool FixMetaGuid(string assetPath)
    {
        string guid = AssetDatabase.AssetPathToGUID(assetPath);
        if (string.IsNullOrEmpty(guid) || guid.Length != 32) return false;
        string metaPath = assetPath + ".meta";
        if (!File.Exists(metaPath)) return false;
        string text = File.ReadAllText(metaPath);
        string updated = Regex.Replace(text, @"^guid: .+$", "guid: " + guid, RegexOptions.Multiline);
        if (updated == text) return false;
        File.WriteAllText(metaPath, updated, new UTF8Encoding(false));
        return true;
    }
}
