using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// 性能取数专用的 Android 出包入口（M1 Phase 1）。
///
/// 为什么单独一个文件：
///   game/Assets/Editor/BuildScript.cs 正被另一条分支（feat/android-x86-arm64）改，
///   在这边再动同一个文件容易撞车；这里另起一个文件，只做「出包给模拟器采性能数据」这一件事。
///
/// 与那套包的区别：
///   - 架构：ARM64（真机/上架）+ X86_64（模拟器原生）；Unity 不允许 Mono 后端出 x86_64，所以必须 IL2CPP；
///   - Development Build：ProfilerRecorder 的 "Draw Calls Count" / "Triangles Count"
///     在 Release 包里不一定可用，Development 包一定有；
///   - 场景重建与打包放在同一个编辑器进程里：跨进程重建场景再打包会踩到 Player 数据缓存导致的
///     level0 corrupted（见 经验沉淀/2026-12-14-模拟器验证.md §6.5）。
///
/// 用法（批处理）：
///   Tuanjie.exe -batchmode -nographics -quit -projectPath &lt;game&gt; \
///     -executeMethod M1PerfBuild.BuildAndroidPerf -logFile &lt;日志&gt;
/// </summary>
public static class M1PerfBuild
{
    private const string OutFile = "Build/AndroidMultiArch/ShenzhenEbikeSim-m1perf.apk";

    public static void BuildAndroidPerf()
    {
        int exitCode = 0;
        try
        {
            BuildScript.ConfigureAndroidTools();

            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64 | AndroidArchitecture.X86_64;
            Debug.Log("[M1-PERF] 目标架构：ARM64 + X86_64，后端 IL2CPP，Development Build");

            // 场景重建与打包必须同进程。
            if (!M0SceneBuilder.Build(false))
            {
                Debug.LogError("[M1-PERF] M0 场景重建失败，放弃打包。");
                if (Application.isBatchMode) EditorApplication.Exit(1);
                return;
            }

            string gameDir = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string outPath = Path.Combine(gameDir, OutFile.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));

            var opts = new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/M0Demo.unity" },
                locationPathName = outPath,
                target = BuildTarget.Android,
                options = BuildOptions.Development
            };

            Debug.Log("[M1-PERF] 开始打包：" + outPath);
            BuildReport report = BuildPipeline.BuildPlayer(opts);
            var sum = report.summary;
            Debug.Log(string.Format("[M1-PERF] 打包结束：result={0} sizeMB={1:F2} time={2} errors={3} warnings={4}",
                sum.result, sum.totalSize / 1024.0 / 1024.0, sum.totalTime, sum.totalErrors, sum.totalWarnings));
            if (sum.result != BuildResult.Succeeded) exitCode = 1;
        }
        catch (Exception e)
        {
            Debug.LogError("[M1-PERF] 出包异常：" + e);
            exitCode = 1;
        }

        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
    }
}
