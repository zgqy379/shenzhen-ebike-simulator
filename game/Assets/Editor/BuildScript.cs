using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

// M0 构建矩阵：Windows / Android / OpenHarmony。
// 平台目标名在运行时解析，避免不同引擎版本枚举名不同导致编译失败。
public static class BuildScript
{
    const string BuildRoot = "Build";

    static string[] EnabledScenes()
    {
        var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        if (scenes.Length > 0) return scenes;
        return AssetDatabase.FindAssets("t:Scene", new[] { "Assets" })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => p.StartsWith("Assets/"))
            .ToArray();
    }

    static BuildTarget ResolveTarget(params string[] names)
    {
        foreach (var name in names)
            foreach (BuildTarget t in Enum.GetValues(typeof(BuildTarget)))
                if (string.Equals(t.ToString(), name, StringComparison.OrdinalIgnoreCase)) return t;
        var known = string.Join(", ", Enum.GetNames(typeof(BuildTarget))
            .Where(n => n.IndexOf("Harmony", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Open", StringComparison.OrdinalIgnoreCase) >= 0));
        throw new Exception($"找不到构建目标 {string.Join(" / ", names)}。当前含 Harmony/Open 的目标：{known}");
    }

    [MenuItem("Build/诊断：打印构建目标")]
    public static void DumpTargets()
    {
        Debug.Log($"[BUILD] 引擎版本 {Application.unityVersion}");
        foreach (BuildTarget t in Enum.GetValues(typeof(BuildTarget)))
            Debug.Log($"[BUILD] target {t} = {(int)t}");
    }

    static void Build(string label, BuildTarget target, string outPath)
    {
        var scenes = EnabledScenes();
        if (scenes.Length == 0) throw new Exception("没有可构建的场景");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));
        Debug.Log($"[BUILD] {label} 开始：target={target} scenes={string.Join(", ", scenes)} out={outPath}");
        var opts = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = outPath,
            target = target,
            options = BuildOptions.None
        };
        var report = BuildPipeline.BuildPlayer(opts);
        var sum = report.summary;
        Debug.Log($"[BUILD] {label} 结束：result={sum.result} sizeMB={sum.totalSize / 1024.0 / 1024.0:F2} time={sum.totalTime} errors={sum.totalErrors} warnings={sum.totalWarnings}");
        if (sum.result != BuildResult.Succeeded) EditorApplication.Exit(1);
    }

    [MenuItem("Build/Windows")]
    public static void BuildWindows()
        => Build("Windows", ResolveTarget("StandaloneWindows64", "StandaloneWindows"), Path.Combine(BuildRoot, "Windows", "ShenzhenEbikeSim.exe"));

    [MenuItem("Build/Android")]
    public static void BuildAndroid()
        => Build("Android", ResolveTarget("Android"), Path.Combine(BuildRoot, "Android", "ShenzhenEbikeSim.apk"));

    [MenuItem("Build/OpenHarmony")]
    public static void BuildOpenHarmony()
        => Build("OpenHarmony", ResolveTarget("OpenHarmony", "HarmonyOS", "Harmony"), Path.Combine(BuildRoot, "OpenHarmony"));

    [MenuItem("Build/WebGL（M3 才用）")]
    public static void BuildWebGL()
        => Build("WebGL", ResolveTarget("WebGL"), Path.Combine(BuildRoot, "WebGL"));

    // 一次编辑器启动依次构建三端，减少重复启动与目标切换。
    [MenuItem("Build/全部（Windows + Android + OpenHarmony）")]
    public static void BuildAll()
    {
        BuildWindows();
        BuildAndroid();
        BuildOpenHarmony();
    }
}
