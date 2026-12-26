#if UNITY_ANDROID
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using UnityEditor;
using UnityEditor.Android;
using UnityEngine;

/// <summary>
/// 2026-12-26 折叠/展开满屏自适应清单后处理（官方 IPostGenerateGradleAndroidProject 钩子）：
/// 背景：实测打出的 APK 里 <activity android:resizeableActivity="false" android:maxAspectRatio="...">
/// 且 Tuanjie 自定义元数据 <meta-data android:name="tuanjie.allow-resizable-window" android:value="false" />，
/// 导致 Android 12L+ 在折叠/长宽比切换时把游戏缩成中央小窗并弹「Tap to restart this app for a better view」。
/// 仅改 PlayerSettings YAML 或文本键名不生效（ProjectSettings 不在 AssetDatabase.LoadAllAssetsAtPath 中）。
/// 本钩子在 Unity/Tuanjie 生成 Gradle 工程之后、Gradle 打包 APK 之前，直接修改生成的 AndroidManifest.xml：
///  1) activity 与 application 的 android:resizeableActivity = true；
///  2) 移除 activity 上硬编码的 android:maxAspectRatio；
///  3) tuanjie.allow-resizable-window = true，android.max_aspect = 2.4（兼容更大屏比不触发缩放）；
///  4) configChanges 合并补齐 screenLayout / smallestScreenSize / uiMode / density，保证尺寸变化走原生视图重排而非重启。
/// </summary>
public sealed class AndroidResizableManifestPostProcess : IPostGenerateGradleAndroidProject
{
    public int callbackOrder { get { return 9999; } }

    private const string AndroidNs = "http://schemas.android.com/apk/res/android";

    public void OnPostGenerateGradleAndroidProject(string path)
    {
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
        {
            Debug.LogWarning("[AndroidResizable] Gradle project path missing: " + path);
            return;
        }

        string[] manifests = Directory.GetFiles(path, "AndroidManifest.xml", SearchOption.AllDirectories)
            .Where(p => File.ReadAllText(p, Encoding.UTF8).Contains("UnityPlayerActivity"))
            .ToArray();
        if (manifests.Length == 0)
            manifests = Directory.GetFiles(path, "AndroidManifest.xml", SearchOption.AllDirectories);

        int patchedCount = 0;
        foreach (string file in manifests)
        {
            if (PatchManifestFile(file)) patchedCount++;
        }
        Debug.Log("[AndroidResizable] patched AndroidManifest.xml count=" + patchedCount + " root=" + path);
    }

    private static bool PatchManifestFile(string file)
    {
        XmlDocument doc = new XmlDocument();
        doc.PreserveWhitespace = false;
        doc.Load(file);
        XmlNamespaceManager nsm = new XmlNamespaceManager(doc.NameTable);
        nsm.AddNamespace("android", AndroidNs);

        bool changed = false;
        XmlNode app = doc.SelectSingleNode("/manifest/application", nsm);
        if (app != null)
        {
            XmlElement appEl = app as XmlElement;
            if (appEl != null)
            {
                appEl.SetAttribute("resizeableActivity", AndroidNs, "true");
                changed = true;
            }
            foreach (XmlNode child in app.SelectNodes("meta-data", nsm))
            {
                XmlElement m = child as XmlElement;
                if (m == null) continue;
                string name = m.GetAttribute("name", AndroidNs);
                if (name == "tuanjie.allow-resizable-window")
                {
                    m.SetAttribute("value", AndroidNs, "true");
                    m.RemoveAttribute("resource", AndroidNs);
                    changed = true;
                }
                else if (name == "android.max_aspect")
                {
                    m.SetAttribute("value", AndroidNs, "2.4");
                    m.RemoveAttribute("resource", AndroidNs);
                    changed = true;
                }
            }
        }

        XmlNodeList activities = doc.SelectNodes("/manifest/application/activity", nsm);
        foreach (XmlNode an in activities)
        {
            XmlElement act = an as XmlElement;
            if (act == null) continue;
            string actName = act.GetAttribute("name", AndroidNs);
            // 主游戏 Activity 与 Unity 别名 Activity 都放开缩放；非 launcher 的辅助 Activity 若显式存在也一并设置
            if (string.IsNullOrEmpty(actName)) continue;
            act.SetAttribute("resizeableActivity", AndroidNs, "true");
            act.RemoveAttribute("maxAspectRatio", AndroidNs);

            string cc = act.GetAttribute("configChanges", AndroidNs) ?? "";
            HashSet<string> flags = new HashSet<string>(
                cc.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()),
                StringComparer.OrdinalIgnoreCase);
            foreach (string add in new[] { "orientation", "screenSize", "screenLayout", "smallestScreenSize", "keyboardHidden", "keyboard", "uiMode", "density" })
                flags.Add(add);
            string merged = string.Join("|", flags.ToArray());
            act.SetAttribute("configChanges", AndroidNs, merged);
            changed = true;
        }

        if (!changed) return false;
        XmlWriterSettings ws = new XmlWriterSettings();
        ws.Indent = true;
        ws.Encoding = new UTF8Encoding(false);
        ws.NewLineChars = "\n";
        using (XmlWriter w = XmlWriter.Create(file, ws))
        {
            doc.Save(w);
        }
        return true;
    }
}

#endif
