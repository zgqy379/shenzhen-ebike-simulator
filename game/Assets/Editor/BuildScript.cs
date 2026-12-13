using System;
using System.IO;
using System.Linq;
using System.Reflection;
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

    const string AppId = "com.szdq.shenzhenebike";

    static BuildTargetGroup ResolveGroup(string name)
    {
        foreach (BuildTargetGroup g in Enum.GetValues(typeof(BuildTargetGroup)))
            if (string.Equals(g.ToString(), name, StringComparison.OrdinalIgnoreCase)) return g;
        return BuildTargetGroup.Unknown;
    }

    static void ConfigurePlayer(BuildTarget target)
    {
        PlayerSettings.companyName = "SZDQ Studio";
        PlayerSettings.productName = "深圳电鸡模拟器";
        PlayerSettings.bundleVersion = "0.1.0";
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
        var groups = new System.Collections.Generic.List<BuildTargetGroup> { BuildTargetGroup.Android, BuildTargetGroup.Standalone };
        var oh = ResolveGroup("OpenHarmony");
        if (oh != BuildTargetGroup.Unknown) groups.Add(oh);
        foreach (var g in groups)
        {
            try { PlayerSettings.SetApplicationIdentifier(g, AppId); }
            catch (Exception e) { Debug.LogWarning($"[BUILD] 设置 {g} 包名失败：{e.Message}"); }
        }
        if (target == BuildTarget.Android) EditorUserBuildSettings.buildAppBundle = false;
        Debug.Log($"[BUILD] Player 设置：{PlayerSettings.companyName} / {PlayerSettings.productName} / {AppId}");
    }

    static void Build(string label, BuildTarget target, string outPath)
    {
        ConfigurePlayer(target);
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

    // 编辑器 Android 模块自带的 SDK / NDK / JDK。路径从编辑器安装目录推导，不写死本机路径。
    [MenuItem("Build/配置 Android 工具链路径")]
    public static void ConfigureAndroidTools()
    {
        var data = EditorApplication.applicationContentsPath; // Windows 上为 …/Editor/Data
        var ap = Path.Combine(data, "PlaybackEngines", "AndroidPlayer");
        var sdk = Path.Combine(ap, "SDK");
        if (!Directory.Exists(sdk))
        {
            Debug.LogWarning($"[BUILD] 编辑器未内置 Android 模块（{ap} 不存在），跳过工具链覆盖，沿用环境变量 ANDROID_SDK_ROOT / ANDROID_NDK_ROOT / JAVA_HOME 或平台默认工具链。");
            return;
        }
        var ndkRoot = Path.Combine(ap, "NDK");
        var ndk = Directory.Exists(ndkRoot) && Directory.GetDirectories(ndkRoot, "android-ndk-*").Length > 0
            ? Directory.GetDirectories(ndkRoot, "android-ndk-*")[0] : ndkRoot;
        var jdk = Path.Combine(ap, "OpenJDK");
        EditorPrefs.SetString("AndroidSdkRoot", sdk);
        // 2022.3 的 Android 扩展读的是带 NDK 版本的键名（从 UnityEditor.Android.Extensions.dll 里核实）。
        EditorPrefs.SetString("AndroidNdkRootR23B", ndk);
        EditorPrefs.SetString("JdkPath", jdk);
        Debug.Log($"[BUILD] Android 工具链：SDK={sdk} NDK={ndk} JDK={jdk}");
        // EditorPrefs 不一定被扩展立即读取；直接设置它缓存的设置类属性。
        var t = Type.GetType("UnityEditor.Android.AndroidExternalToolsSettings, UnityEditor.Android.Extensions");
        if (t == null) { Debug.LogWarning("[BUILD] AndroidExternalToolsSettings 类型未找到"); return; }
        foreach (var pair in new[] { new[] { "sdkRootPath", sdk }, new[] { "ndkRootPath", ndk }, new[] { "jdkRootPath", jdk } })
        {
            var prop = t.GetProperty(pair[0], BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (prop == null) { Debug.LogWarning("[BUILD] 属性不存在：" + pair[0]); continue; }
            Debug.Log($"[BUILD] {pair[0]} 原值：{prop.GetValue(null)}");
            prop.SetValue(null, pair[1]);
            Debug.Log($"[BUILD] {pair[0]} 新值：{prop.GetValue(null)}");
        }
    }

    [MenuItem("Build/Android")]
    public static void BuildAndroid()
    {
        ConfigureAndroidTools();
        Build("Android", ResolveTarget("Android"), Path.Combine(BuildRoot, "Android", "ShenzhenEbikeSim.apk"));
    }

    // CI 入口：不覆盖工具链路径，直接用云构建 / runner 提供的 SDK、NDK、JDK。
    public static void BuildAndroidCI()
        => Build("Android-CI", ResolveTarget("Android"), Path.Combine(BuildRoot, "Android", "ShenzhenEbikeSim.apk"));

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
