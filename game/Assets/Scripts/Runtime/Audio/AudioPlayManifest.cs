using System;
using System.Collections.Generic;
using System.IO;
using SZDQ.Config;
using UnityEngine;

/// <summary>
/// Web 成品线 48 项音频清单（web/play/audio/manifest.json 原样复制到 Config/Audio/play_audio_manifest.json）。
/// 读取顺序与 EventLibrary 一致：Resources/ConfigBundle（key=Audio/play_audio_manifest.json）→ 编辑器下回退磁盘。
/// 清单字段沿用 Web：file / layer / loop / note / duration_s / lufs_i / peak_dbfs / channels / sample_rate。
/// </summary>
public sealed class AudioPlayEntry
{
    public string Key;
    public string File;
    public string Layer;
    public bool Loop;
    public float DurationS;
    public string Note;
    public double LufsI;
    public double PeakDbfs;
    public int Channels;
    public int SampleRate;

    public string ClipName
    {
        get { return Path.GetFileNameWithoutExtension(File ?? string.Empty); }
    }
}

public sealed class AudioPlayManifest
{
    public const string BundleKey = "Audio/play_audio_manifest.json";
    public const string DiskRelative = "Config/Audio/play_audio_manifest.json";

    public readonly List<AudioPlayEntry> Entries = new List<AudioPlayEntry>();
    public readonly Dictionary<string, AudioPlayEntry> ByKey = new Dictionary<string, AudioPlayEntry>(StringComparer.Ordinal);
    public readonly Dictionary<string, int> LayerCounts = new Dictionary<string, int>(StringComparer.Ordinal);
    public string Source = "none";
    public string Status = "not-loaded";

    public static bool TryLoad(out AudioPlayManifest manifest, out string status)
    {
        manifest = null;
        string text = null;
        string source = "none";

        TextAsset ta = Resources.Load<TextAsset>("ConfigBundle");
        if (ta != null)
        {
            Dictionary<string, string> texts;
            string bundleError;
            if (ConfigBundle.TryParse(ta.text, out texts, out bundleError))
            {
                string found;
                if (texts.TryGetValue(BundleKey, out found) && !string.IsNullOrEmpty(found))
                {
                    text = found;
                    source = "bundle";
                }
            }
            else
            {
                Debug.LogWarning("[Audio] ConfigBundle 解析失败：" + bundleError);
            }
        }

        // 编辑器下 bundle 还是旧版本（未含 play_audio_manifest.json）时回退磁盘，与 EventLibrary 同款约定。
        if (text == null && Application.isEditor)
        {
            string path = Path.Combine(Application.dataPath, DiskRelative);
            if (File.Exists(path))
            {
                text = File.ReadAllText(path);
                source = "file";
            }
        }

        if (string.IsNullOrEmpty(text))
        {
            status = "missing:" + BundleKey;
            return false;
        }

        AudioPlayManifest parsed = new AudioPlayManifest();
        string error;
        if (!TryParse(text, parsed, out error))
        {
            status = "parse-failed:" + error;
            return false;
        }
        parsed.Source = source;
        parsed.Status = "loaded(entries=" + parsed.Entries.Count + ", source=" + source + ")";
        manifest = parsed;
        status = parsed.Status;
        return true;
    }

    public static bool TryParse(string json, AudioPlayManifest target, out string error)
    {
        error = null;
        JsonValue root;
        string parseError;
        if (!Json.TryParse(json, out root, out parseError) || root == null || root.Kind != JsonKind.Object)
        {
            error = parseError ?? "根节点不是对象";
            return false;
        }
        JsonValue files = root["files"];
        if (files == null || files.Kind != JsonKind.Object)
        {
            error = "缺少 files 对象";
            return false;
        }
        target.Entries.Clear();
        target.ByKey.Clear();
        target.LayerCounts.Clear();
        for (int i = 0; i < files.Members.Count; i++)
        {
            KeyValuePair<string, JsonValue> kv = files.Members[i];
            JsonValue v = kv.Value;
            if (v == null || v.Kind != JsonKind.Object) continue;
            AudioPlayEntry entry = new AudioPlayEntry();
            entry.Key = kv.Key;
            entry.File = v.StringOr("file", string.Empty);
            entry.Layer = v.StringOr("layer", string.Empty);
            entry.Loop = v["loop"] != null && v["loop"].Kind == JsonKind.Bool && v["loop"].BoolValue;
            entry.DurationS = (float)v.NumberOr("duration_s", 0.0);
            entry.Note = v.StringOr("note", string.Empty);
            entry.LufsI = v.NumberOr("lufs_i", 0.0);
            entry.PeakDbfs = v.NumberOr("peak_dbfs", 0.0);
            entry.Channels = (int)Math.Round(v.NumberOr("channels", 2.0));
            entry.SampleRate = (int)Math.Round(v.NumberOr("sample_rate", 48000.0));
            target.Entries.Add(entry);
            target.ByKey[entry.Key] = entry;
            int count;
            target.LayerCounts.TryGetValue(entry.Layer, out count);
            target.LayerCounts[entry.Layer] = count + 1;
        }
        return true;
    }
}