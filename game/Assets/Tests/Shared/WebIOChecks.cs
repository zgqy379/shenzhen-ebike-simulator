using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SZDQ.Config;
using SZDQ.Save;

namespace SZDQ.Tests.Shared
{
    /// <summary>
    /// WebGL 配置 bundle 与存档 IO 后端的离线断言。
    /// 不依赖 UnityEngine：这里只验纯 C# 核心，编辑器/WebGL 装载由运行时冒烟另证。
    /// </summary>
    public static class WebIOChecks
    {
        private const string BundleRelative = "Assets/Resources/ConfigBundle.json";

        public static void RunAll(string gameDir, CheckReport r)
        {
            string bundlePath = Path.Combine(gameDir, BundleRelative.Replace('/', Path.DirectorySeparatorChar));
            if (!r.Expect("WebIO/配置 bundle 存在", File.Exists(bundlePath), bundlePath)) return;

            string bundleText = File.ReadAllText(bundlePath);
            Dictionary<string, string> texts;
            string error;
            if (!r.Expect("WebIO/配置 bundle 可解析", ConfigBundle.TryParse(bundleText, out texts, out error),
                    error ?? "解析失败")) return;

            r.Expect("WebIO/bundle 至少 44 个配置", texts.Count >= 44, "实际 " + texts.Count);
            r.Expect("WebIO/bundle 含 Events/A05.json", texts.ContainsKey("Events/A05.json"), "缺事件配置");
            r.Expect("WebIO/bundle 含 Sample 集", texts.ContainsKey("Sample/Events/sample_event.json"), "缺样例配置");

            string configRoot = Path.Combine(gameDir, "Assets", "Config");
            ConfigCatalog fileReal = ConfigLoader.Load(configRoot, null);
            ConfigCatalog fileSample = ConfigLoader.Load(configRoot, "Sample");
            ConfigCatalog bundleReal = ConfigLoader.LoadFromTexts(texts, null);
            ConfigCatalog bundleSample = ConfigLoader.LoadFromTexts(texts, "Sample");

            r.ExpectEq("WebIO/bundle 真实集文档数与文件版一致", bundleReal.Documents.Count, fileReal.Documents.Count);
            r.ExpectEq("WebIO/bundle 真实集条目数与文件版一致", bundleReal.Entries.Count, fileReal.Entries.Count);
            r.ExpectEq("WebIO/bundle 真实集错误数与文件版一致", bundleReal.Errors.Count, fileReal.Errors.Count);
            r.ExpectEq("WebIO/bundle Sample 文档数与文件版一致", bundleSample.Documents.Count, fileSample.Documents.Count);
            r.ExpectEq("WebIO/bundle Sample 条目数与文件版一致", bundleSample.Entries.Count, fileSample.Entries.Count);
            r.ExpectEq("WebIO/bundle Sample 错误数与文件版一致", bundleSample.Errors.Count, fileSample.Errors.Count);

            // 构建包名漂移门禁：BuildScript 必须覆盖 WebGL/iOS，否则团结会把 expectedBundleIdentifier
            // 写成模板占位符（2026-12-16 实测）。
            string buildScript = File.ReadAllText(Path.Combine(gameDir, "Assets", "Editor", "BuildScript.cs"));
            r.Expect("WebIO/BuildScript 设置 WebGL 包名", buildScript.Contains("ResolveGroup(\"WebGL\")"), "缺 WebGL 组");
            r.Expect("WebIO/BuildScript 设置 iOS 包名", buildScript.Contains("ResolveGroup(\"iOS\")"), "缺 iOS 组");
            string projectSettings = File.ReadAllText(Path.Combine(gameDir, "ProjectSettings", "ProjectSettings.asset"));
            r.Expect("WebIO/ProjectSettings 无模板包名占位符", !projectSettings.Contains("com.SZDQ-Studio."),
                "expectedBundleIdentifier 被写成模板占位符");

            // 存档 IO 后端可替换：用内存后端跑一遍写/读/备份/校验和。
            MemorySaveIO io = new MemorySaveIO();
            SaveSystem.SetIO(io);
            try
            {
                JsonValue payload = JsonValue.NewObject();
                payload.Set("bridge", JsonValue.String("WebGL"));
                payload.Set("speed", JsonValue.Number(15.5));
                string saveError;
                bool saved = SaveSystem.Save("save/web.szdq", payload, 1765600000L, out saveError);
                r.Expect("WebIO/内存后端写档成功", saved, saveError ?? "写档失败");
                JsonValue loaded = SaveSystem.Load("save/web.szdq", out saveError);
                r.Expect("WebIO/内存后端读档成功", loaded != null, saveError ?? "读档失败");
                if (loaded != null)
                {
                    r.ExpectEq("WebIO/内存后端读回 speed", loaded.NumberOr("speed", 0), 15.5);
                    r.Expect("WebIO/内存后端读回 bridge", string.Equals(loaded.StringOr("bridge", ""), "WebGL", StringComparison.Ordinal),
                        loaded.StringOr("bridge", ""));
                }

                // 覆盖写应留 .bak；主档篡改时按设计回退备份，主备都坏才拒读。
                payload.Set("speed", JsonValue.Number(20.0));
                SaveSystem.Save("save/web.szdq", payload, 1765600001L, out saveError);
                r.Expect("WebIO/内存后端保留备份", io.Has("save/web.szdq.bak"), "未写 .bak");
                io.Write("save/web.szdq", io.Read("save/web.szdq").Replace("\"speed\":20", "\"speed\":21"));
                JsonValue recovered = SaveSystem.Load("save/web.szdq", out saveError);
                r.Expect("WebIO/内存后端主档损坏回退备份", recovered != null &&
                    Math.Abs(recovered.NumberOr("speed", 0) - 15.5) < 1e-4,
                    saveError ?? "未能从备份恢复");
                io.Write("save/web.szdq.bak", io.Read("save/web.szdq.bak").Replace("\"speed\":15.5", "\"speed\":16.5"));
                JsonValue bad = SaveSystem.Load("save/web.szdq", out saveError);
                r.Expect("WebIO/内存后端主备都坏时拒读", bad == null && !string.IsNullOrEmpty(saveError),
                    saveError ?? "没有错误说明");
            }
            finally
            {
                SaveSystem.SetIO(null);
            }
        }

        private sealed class MemorySaveIO : ISaveFileIO
        {
            private readonly Dictionary<string, string> _files = new Dictionary<string, string>(StringComparer.Ordinal);

            public bool Has(string path) { return _files.ContainsKey(path); }
            public string Read(string path) { return Has(path) ? _files[path] : null; }
            public void Write(string path, string text) { _files[path] = text; }

            public bool Exists(string path) { return Has(path); }
            public string ReadAllText(string path) { return Read(path); }
            public void Delete(string path) { _files.Remove(path); }

            public void WriteAtomic(string path, byte[] bytes)
            {
                if (Has(path)) _files[path + ".bak"] = _files[path];
                _files[path] = new UTF8Encoding(false).GetString(bytes);
            }
        }
    }
}
