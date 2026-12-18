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

    [MenuItem("Build/诊断路径")]
    public static void DumpPaths()
    {
        Debug.Log($"[BUILD-PATH] dataPath={Application.dataPath}");
        Debug.Log($"[BUILD-PATH] persistentDataPath={Application.persistentDataPath}");
        Debug.Log($"[BUILD-PATH] currentDirectory={Environment.CurrentDirectory}");
        Debug.Log($"[BUILD-PATH] fullDataPath={Path.GetFullPath(Application.dataPath)}");
        Debug.Log($"[BUILD-PATH] fullCurrentDirectory={Path.GetFullPath(Environment.CurrentDirectory)}");
    }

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
        // 这四个平台都要显式设置包名：缺哪个，构建后 ProjectSettings.expectedBundleIdentifier
        // 就会被团结写成模板占位符 com.SZDQ-Studio.-----（2026-12-16 WebGL/iOS 构建实测）。
        var web = ResolveGroup("WebGL");
        if (web != BuildTargetGroup.Unknown) groups.Add(web);
        var ios = ResolveGroup("iOS");
        if (ios != BuildTargetGroup.Unknown) groups.Add(ios);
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
        if (sum.result != BuildResult.Succeeded)
        {
            // 交互式编辑器下 Exit 会直接杀掉编辑器实例，只在批处理模式退出。
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else Debug.LogError("[BUILD] 构建失败（交互式编辑器不退出）。");
        }
    }

    [MenuItem("Build/Windows")]
    public static void BuildWindows()
        => Build("Windows", ResolveTarget("StandaloneWindows64", "StandaloneWindows"), Path.Combine(BuildRoot, "Windows", "ShenzhenEbikeSim.exe"));

    // W3 自检改进专用：输出到独立目录，避免覆盖并行会话的既有 Windows 产物。
    // 用法：-executeMethod BuildScript.BuildWindowsW3，环境变量 SZDQ_WIN_BUILD_DIR 指定输出目录。
    public static void BuildWindowsW3()
    {
        var dir = Environment.GetEnvironmentVariable("SZDQ_WIN_BUILD_DIR");
        if (string.IsNullOrEmpty(dir)) throw new Exception("BuildWindowsW3 需要环境变量 SZDQ_WIN_BUILD_DIR");
        // P2 起：打包前重建 Resources/ConfigBundle.json，保证新增配置（Rules/sections.json 等）进包，与 WebGL 构建同一口径。
        if (!ConfigBundleBuilder.Build()) throw new InvalidOperationException("Windows-W3 配置 bundle 生成失败，取消构建");
        Build("Windows-W3", ResolveTarget("StandaloneWindows64", "StandaloneWindows"), Path.Combine(dir, "ShenzhenEbikeSim.exe"));
    }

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

    // 多架构包：arm64-v8a（真机，上架必需）+ x86_64（模拟器原生）。
    // Unity 不允许 Mono 后端出 x86/x86_64，所以这里只读回校验工程设置，
    // 不在构建动作里改 PlayerSettings —— 那会把受版本管理的 ProjectSettings.asset 弄脏。
    [MenuItem("Build/Android 多架构（arm64-v8a + x86_64）")]
    public static void BuildAndroidMultiArch()
    {
        ConfigureAndroidTools();
        var backend = PlayerSettings.GetScriptingBackend(BuildTargetGroup.Android);
        var arch = PlayerSettings.Android.targetArchitectures;
        Debug.Log($"[BUILD] Android 后端={backend} 架构={arch}");
        if (backend != ScriptingImplementation.IL2CPP)
            throw new Exception("[BUILD] Android 需 IL2CPP 后端（Unity 不允许 Mono 出 x86_64）");
        if ((arch & AndroidArchitecture.ARM64) == 0 || (arch & AndroidArchitecture.X86_64) == 0)
            throw new Exception("[BUILD] 多架构包需同时包含 ARM64 与 X86_64");
        AssetDatabase.SaveAssets();
        Build("Android-MultiArch", ResolveTarget("Android"),
            Path.Combine(BuildRoot, "AndroidMultiArch", "ShenzhenEbikeSim-arm64-x86_64.apk"));
    }

    // 一次编辑器启动里「重建 M0 场景 + 构建 Android」：
    // 跨进程分两步做时，场景刚落盘、构建却读到上一轮的 Player 数据缓存，
    // 产物里的 level0 会与场景不匹配，运行时报
    // "level0 is corrupted! [Position out of bounds!]" 并 SIGTRAP（2026-12-14 实测）。
    [MenuItem("Build/Android（先重建 M0 场景再打包）")]
    public static void BuildAndroidWithScene()
    {
        if (!M0SceneBuilder.Build(false))
            throw new Exception("[BUILD] M0 场景重建失败，终止打包");
        BuildAndroidMultiArch();
    }

    // CI 入口：不覆盖工具链路径，直接用云构建 / runner 提供的 SDK、NDK、JDK。
    public static void BuildAndroidCI()
        => Build("Android-CI", ResolveTarget("Android"), Path.Combine(BuildRoot, "Android", "ShenzhenEbikeSim.apk"));

    // Unity 的 OpenHarmonySDKRoot 必须直接包含 ets / js / native / toolchains（它按组件目录检测），
    // 生成 local.properties 时却取该目录的父目录作为 sdk.dir；Hvigor 又要求组件位于
    // <sdk.dir>/<fullApiVersion>/ 下。因此本机目录布局必须是
    //   <OH_SDK_ROOT>\26.0.0\{ets,js,native,toolchains,previewer}
    // 此时 Unity 设置指向 26.0.0，local.properties 的 sdk.dir 是其上一级 SDK 根。
    // 可用环境变量 SZDQ_OH_SDK_ROOT 指定影子 SDK 根目录；未设置时复用编辑器里已配置的有效目录。
    [MenuItem("Build/配置 OpenHarmony SDK 目录")]
    public static void ConfigureOpenHarmonyTools()
    {
        const string asm = ", UnityEditor.OpenHarmony.Extensions";
        string versionDir = null;
        var sdkRoot = Environment.GetEnvironmentVariable("SZDQ_OH_SDK_ROOT");
        if (!string.IsNullOrEmpty(sdkRoot) && Directory.Exists(sdkRoot))
        {
            versionDir = Directory.GetDirectories(sdkRoot).FirstOrDefault(IsOpenHarmonyVersionDir);
        }
        if (versionDir == null)
        {
            var t = Type.GetType("UnityEditor.OpenHarmony.OpenHarmonySDKRoot" + asm);
            var inst = t?.GetMethod("GetInstance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                ?.Invoke(null, null);
            var custom = t?.GetProperty("CustomDirectory", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?.GetValue(inst) as string;
            if (IsOpenHarmonyVersionDir(custom)) versionDir = custom;
        }
        if (versionDir == null)
            throw new DirectoryNotFoundException("未找到 OpenHarmony 版本组件目录：应形如 <SDK根>/26.0.0，且直接包含 ets 与 toolchains。请设置 SZDQ_OH_SDK_ROOT。");
        ConfigureRoot("UnityEditor.OpenHarmony.OpenHarmonySDKRoot" + asm, versionDir);
        // Node.js：模块自带
        ConfigureRoot("UnityEditor.OpenHarmony.OpenHarmonyNodejsRoot" + asm,
            Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines", "OpenHarmonyPlayer", "Nodejs"));
        AssetDatabase.SaveAssets();
    }

    static bool IsOpenHarmonyVersionDir(string dir)
        => !string.IsNullOrEmpty(dir) && Directory.Exists(dir)
            && Directory.Exists(Path.Combine(dir, "toolchains"))
            && File.Exists(Path.Combine(dir, "ets", "oh-uni-package.json"));

    static void ConfigureRoot(string typeName, string dir)
    {
        var t = Type.GetType(typeName);
        if (t == null) { Debug.LogWarning("[BUILD] 类型未找到：" + typeName); return; }
        var inst = t.GetMethod("GetInstance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.Invoke(null, null);
        if (inst == null) { Debug.LogWarning("[BUILD] 实例未取得：" + typeName); return; }
        var useEmbedded = t.GetProperty("UseEmbedded", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        var custom = t.GetProperty("CustomDirectory", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Debug.Log($"[BUILD] {t.Name} 原值：UseEmbedded={useEmbedded?.GetValue(inst)} CustomDirectory={custom?.GetValue(inst)}");
        useEmbedded?.SetValue(inst, false);
        custom?.SetValue(inst, dir);
        var sync = t.GetMethod("SyncPreferences", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (sync != null) sync.Invoke(inst, null);
        Debug.Log($"[BUILD] {t.Name} 新值：UseEmbedded={useEmbedded?.GetValue(inst)} CustomDirectory={custom?.GetValue(inst)}");
    }

    // Burst 1.8.30-t3 的 OpenHarmony AOT 分支会把 platform=OpenHarmony 传给 bcl.exe，
    // 但后者只识别 Android 等平台。M0 没有 [BurstCompile] / IJob，故只关闭该平台的 AOT，
    // 不改 PackageCache，也不影响 Android / Windows。升级 Burst 后应先尝试移除此开关。
    static void DisableOpenHarmonyBurstAot()
    {
        var target = ResolveTarget("OpenHarmony", "HarmonyOS", "Harmony");
        var t = Type.GetType("Unity.Burst.Editor.BurstPlatformAotSettings, Unity.Burst.Editor");
        if (t == null) throw new Exception("找不到 BurstPlatformAotSettings，无法确认 OpenHarmony Burst 开关");
        var get = t.GetMethod("GetOrCreateSettings", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        var save = t.GetMethod("Save", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        var field = t.GetField("EnableBurstCompilation", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (get == null || save == null || field == null) throw new Exception("Burst AOT 设置 API 与预期不一致");
        var settings = get.Invoke(null, new object[] { target });
        if (settings == null) throw new Exception("未取得 OpenHarmony Burst AOT 设置");
        var before = field.GetValue(settings);
        field.SetValue(settings, false);
        save.Invoke(settings, new object[] { target });
        Debug.Log($"[BUILD] OpenHarmony Burst AOT：{before} -> False（M0 无 Burst 作业）");
    }

    // 1.11.3 的 HvigorwTools.zip 不含 version.txt，但 PrepareHvigorwTools 最后无条件复制它；
    // 且目标目录不存在时，复制不会自动创建父目录。这里在构建前准备同一套官方工具。
    static void PrepareOpenHarmonyHvigorTools()
    {
        var artifacts = Path.Combine("Library", "Bee", "artifacts", "OpenHarmony");
        var tools = Path.Combine(artifacts, "HvigorwTools");
        var versionDst = Path.Combine(tools, "version.txt");
        var marker = Path.Combine(tools, ".szdq-complete");
        var taskTree = Path.Combine(tools, "hvigor", "hvigor", "src", "base", "internal", "task", "build", "task-tree.js");
        if (!File.Exists(marker) || !File.Exists(taskTree))
        {
            var zip = Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines", "OpenHarmonyPlayer", "Tools", "HvigorwTools.zip");
            if (!File.Exists(zip)) throw new FileNotFoundException("缺少 OpenHarmony HvigorwTools.zip", zip);
            var extractTo = Path.Combine(artifacts, "hvigor-complete");
            Directory.CreateDirectory(extractTo);
            UnityEngine.Debug.Log($"[BUILD] 用 tar 完整解压 Hvigor 工具到 {extractTo}");
            // .NET ZipFile 在该包的长 node_modules 路径上会静默漏文件；bsdtar 实测 25,939 项无缺失。
            var tar = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "tar.exe",
                Arguments = $"-xf \"{zip}\" -C \"{Path.GetFullPath(extractTo)}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = false,
                RedirectStandardError = false
            });
            tar.WaitForExit();
            if (tar.ExitCode != 0) throw new Exception($"tar 解压 HvigorwTools 失败，退出码 {tar.ExitCode}");
            var extracted = Path.Combine(extractTo, "HvigorwTools");
            if (!File.Exists(Path.Combine(extracted, "hvigor", "hvigor", "src", "base", "internal", "task", "build", "task-tree.js")))
                throw new Exception("Hvigor 解压后仍缺少 task-tree.js");
            if (Directory.Exists(tools))
            {
                // 不删除旧目录：改名留证，再把完整副本放到引擎硬编码的 HvigorwTools 位置。
                var backup = Path.Combine(artifacts, "HvigorwTools-incomplete-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                Directory.Move(tools, backup);
                UnityEngine.Debug.Log($"[BUILD] 不完整 Hvigor 工具已保留到 {backup}");
            }
            Directory.Move(extracted, tools);
            File.WriteAllText(marker, "complete:25939");
        }
        var versionSrc = Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines", "OpenHarmonyPlayer", "Tools", "version.txt");
        Directory.CreateDirectory(tools);
        File.Copy(versionSrc, versionDst, true);
        UnityEngine.Debug.Log($"[BUILD] Hvigor 工具就绪：{tools}，version={File.ReadAllText(versionDst).Trim()}");
    }

    [MenuItem("Build/OpenHarmony")]
    public static void BuildOpenHarmony()
    {
        ConfigureOpenHarmonyTools();
        PrepareOpenHarmonyHvigorTools();
        DisableOpenHarmonyBurstAot();
        Build("OpenHarmony", ResolveTarget("OpenHarmony", "HarmonyOS", "Harmony"), Path.Combine(BuildRoot, "OpenHarmony"));
    }

    // WebGL 三项必备设置：必须是构建前显式设置的运行时值，不能只依赖 ProjectSettings.asset。
    // 主工程默认 stripEngineCode=1 会让 WebGL 启动抛 "RuntimeError: null function"（引擎代码被裁掉）；
    // 压缩必须 Brotli 且开解压兜底，服务器未配 Content-Encoding: br 时也能加载。
    // 写法取自可行性验证分支 feat/web-export-2026-12 的实测通过版（web-build-09.log）。
    static void ConfigureWebGLPlayer()
    {
        if (!ConfigBundleBuilder.Build())
        {
            throw new InvalidOperationException("WebGL 配置 bundle 生成失败，取消构建");
        }
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
        PlayerSettings.WebGL.decompressionFallback = true;
        PlayerSettings.WebGL.linkerTarget = WebGLLinkerTarget.Wasm;
        PlayerSettings.stripEngineCode = false;
        // 自定义模板：桌面画布按视口等比缩放，修默认 960px 固定宽在窄窗口横向溢出、裁掉 HUD 左缘。
        const string webTemplate = "PROJECT:SZDQ";
        PlayerSettings.WebGL.template = webTemplate;
        Debug.Log($"[BUILD] WebGL 设置：template={PlayerSettings.WebGL.template} stripEngineCode=false compression=Brotli({(int)WebGLCompressionFormat.Brotli}) " +
                  $"decompressionFallback=true linker=Wasm；枚举值 Gzip={(int)WebGLCompressionFormat.Gzip} Disabled={(int)WebGLCompressionFormat.Disabled}");
    }

    [MenuItem("Build/WebGL（M3 才用）")]
    public static void BuildWebGL()
    {
        ConfigureWebGLPlayer();
        Build("WebGL", ResolveTarget("WebGL"), Path.Combine(BuildRoot, "WebGL"));
    }

    // CI 入口（.github/workflows/ios.yml 调用 BuildScript.BuildIOSCI）：
    // iOS 只出未签名 Xcode 工程与 .app，产物落在 game/Build/iOS（对齐 workflow 的 BUILD_DIR）；
    // 不签名、不上架，签名与上架由人工或下游步骤处理。
    public static void BuildIOSCI()
    {
        Build("iOS-CI", ResolveTarget("iOS"), Path.Combine(BuildRoot, "iOS"));
    }

    // CI 入口（.github/workflows/webgl.yml 调用 BuildScript.BuildWeb）：
    // 与 BuildWebGL 等价，仅方法名对齐 CI 工作流的调用名；必须同样设置三项 WebGL 参数。
    public static void BuildWeb()
    {
        ConfigureWebGLPlayer();
        Build("WebGL", ResolveTarget("WebGL"), Path.Combine(BuildRoot, "WebGL"));
    }

    // 一次编辑器启动依次构建三端，减少重复启动与目标切换。
    [MenuItem("Build/全部（Windows + Android + OpenHarmony）")]
    public static void BuildAll()
    {
        BuildWindows();
        BuildAndroid();
        BuildOpenHarmony();
    }
}
