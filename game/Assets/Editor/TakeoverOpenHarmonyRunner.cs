using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 2026-12-24 接手补测：OpenHarmony 架构枚举探测与 x86_64 / arm64+x64 胖包构建入口。
/// 构建后恢复原始 OpenHarmonyTargetArchitectures 并落盘，确保 ProjectSettings.asset 与 Windows/Android 最终源码快照一致。
/// </summary>
public static class TakeoverOpenHarmonyRunner
{
    private static UnityEngine.Object LoadPlayerSettingsObject()
    {
        var all = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
        if (all == null || all.Length == 0) throw new Exception("无法加载 ProjectSettings.asset 对象");
        return all[0];
    }

    private static Type FindArchEnumType()
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] types;
            try { types = asm.GetTypes(); } catch { continue; }
            foreach (var t in types)
                if (t != null && t.IsEnum && t.Name == "OpenHarmonyArchitecture")
                    return t;
        }
        return null;
    }

    private static int GetArchProperty()
    {
        var so = new SerializedObject(LoadPlayerSettingsObject());
        var p = so.FindProperty("OpenHarmonyTargetArchitectures");
        return p != null ? p.intValue : -1;
    }

    private static bool SetArchProperty(int mask)
    {
        var so = new SerializedObject(LoadPlayerSettingsObject());
        var p = so.FindProperty("OpenHarmonyTargetArchitectures");
        if (p == null) return false;
        so.Update();
        p.intValue = mask;
        so.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssets();
        return GetArchProperty() == mask;
    }

    private static int ResolveArchFlag(string[] candidates)
    {
        Type t = FindArchEnumType();
        if (t == null) throw new Exception("找不到 OpenHarmonyArchitecture 枚举类型");
        foreach (string cand in candidates)
        {
            string[] names = Enum.GetNames(t);
            foreach (string n in names)
            {
                if (string.Equals(n, cand, StringComparison.OrdinalIgnoreCase)
                    || n.IndexOf(cand, StringComparison.OrdinalIgnoreCase) >= 0)
                    return Convert.ToInt32(Enum.Parse(t, n), System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        return 0;
    }

    public static void QueryOpenHarmonyEnv()
    {
        try
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            MetaGuidHealer.Run();
            Type t = FindArchEnumType();
            if (t != null)
            {
                foreach (var v in Enum.GetValues(t))
                    Debug.Log("[OHQuery] enum " + t.FullName + " " + v + " = " + Convert.ToInt64(v));
            }
            else Debug.LogWarning("[OHQuery] OpenHarmonyArchitecture enum NOT FOUND");

            Debug.Log("[OHQuery] OpenHarmonyTargetArchitectures current = " + GetArchProperty());
            BuildTargetGroup ohGroup = BuildTargetGroup.Unknown;
            foreach (BuildTargetGroup g in Enum.GetValues(typeof(BuildTargetGroup))) if (g.ToString() == "OpenHarmony") ohGroup = g;
            Debug.Log("[OHQuery] OpenHarmony BuildTargetGroup=" + ohGroup + " ScriptingBackend=" + PlayerSettings.GetScriptingBackend(ohGroup));
            foreach (var s in EditorBuildSettings.scenes)
                Debug.Log("[OHQuery] scene enabled=" + s.enabled + " path=" + s.path);
            EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            EditorApplication.Exit(2);
        }
    }

    public static void BuildOpenHarmonyForEmu()
    {
        int original = GetArchProperty();
        bool ok = false;
        string errorMsg = "";
        try
        {
            string mode = Environment.GetEnvironmentVariable("SZDQ_OH_ARCH_MODE");
            if (string.IsNullOrEmpty(mode)) mode = "x64";

            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SZDQ_OH_SDK_ROOT")))
            {
                string defaultSdk = "D:\\HarmonyOS\\Sdk";
                if (Directory.Exists(defaultSdk)) Environment.SetEnvironmentVariable("SZDQ_OH_SDK_ROOT", defaultSdk);
            }

            int x64 = ResolveArchFlag(new[] { "X64", "x86_64", "X86_64", "X86" });
            int arm64 = ResolveArchFlag(new[] { "ARM64" });
            if (x64 == 0) throw new Exception("未能从 OpenHarmonyArchitecture 解析出 X64 标志位");
            int mask = mode.Equals("fat", StringComparison.OrdinalIgnoreCase) ? (x64 | (arm64 != 0 ? arm64 : original)) : x64;
            Debug.Log("[OHBuild] arch mode=" + mode + " x64Flag=" + x64 + " arm64Flag=" + arm64 + " mask=" + original + " -> " + mask);

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            MetaGuidHealer.Run();
            if (!SetArchProperty(mask)) throw new Exception("设置 OpenHarmonyTargetArchitectures 失败");

            // 确保写入 ProjectSettings.asset 后再改回磁盘前已由 Build 进程读取（同时备份字节以防外部写盘失败）
            string psPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "ProjectSettings", "ProjectSettings.asset"));
            string psBackup = psPath + ".ohbuild.bak";
            File.Copy(psPath, psBackup, true);
            try
            {
                // 触发 ProjectSettings 立即写盘（Unity 在 BuildPlayer/Exit 前也会写）
                AssetDatabase.SaveAssets();
                if (!M0SceneBuilder.Build(false)) throw new Exception("M0SceneBuilder.Build 失败");
                BuildScript.BuildOpenHarmony();
                ok = true;
            }
            finally
            {
                // 恢复 ProjectSettings 中的 OpenHarmonyTargetArchitectures 原值，保持跨平台源码快照一致
                SetArchProperty(original);
                if (File.Exists(psBackup))
                {
                    // 若 BuildScript 内部改过其他 OpenHarmony 字段则仅回写 OpenHarmonyTargetArchitectures 行，保留合理配置
                    RestoreOnlyArchLine(psPath, psBackup);
                    File.Delete(psBackup);
                }
            }

            string outRoot = Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, "..")), "Build", "OpenHarmony");
            if (Directory.Exists(outRoot))
            {
                foreach (string f in Directory.GetFiles(outRoot, "*.*", SearchOption.AllDirectories))
                {
                    if (f.EndsWith(".app", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".hap", StringComparison.OrdinalIgnoreCase))
                    {
                        var fi = new FileInfo(f);
                        Debug.Log("[OHBuild] ARTIFACT " + fi.FullName + " bytes=" + fi.Length);
                    }
                }
            }
        }
        catch (Exception e)
        {
            ok = false;
            errorMsg = e.ToString();
            Debug.LogException(e);
            try { SetArchProperty(original); } catch { }
        }
        Debug.Log("[OHBuild] BuildOpenHarmonyForEmu result ok=" + ok + " restoredArch=" + GetArchProperty() + " err=" + errorMsg);
        EditorApplication.Exit(ok ? 0 : 2);
    }

    private static void RestoreOnlyArchLine(string targetPath, string backupPath)
    {
        try
        {
            string[] bakLines = File.ReadAllLines(backupPath);
            string bakLine = null;
            foreach (string l in bakLines) if (l.Contains("OpenHarmonyTargetArchitectures:")) { bakLine = l; break; }
            if (bakLine == null) return;
            var cur = File.ReadAllLines(targetPath);
            for (int i = 0; i < cur.Length; i++)
            {
                if (cur[i].Contains("OpenHarmonyTargetArchitectures:"))
                {
                    cur[i] = bakLine;
                    File.WriteAllLines(targetPath, cur, new System.Text.UTF8Encoding(false));
                    return;
                }
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[OHBuild] RestoreOnlyArchLine warning: " + e.Message);
        }
    }
}
