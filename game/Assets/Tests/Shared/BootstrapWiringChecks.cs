using System;
using System.Collections.Generic;
using System.IO;
using SZDQ.Config;

namespace SZDQ.Tests.Shared
{
    /// <summary>
    /// GameBootstrap 装配点的离线断言：不开团结编辑器、不读场景以外的引擎资源。
    ///
    /// 分两类证据，名字里都带 WIR/ 前缀便于单独摘取：
    ///   1. **源码契约（静态）**：胶水脚本、GameBootstrap 与各模块的源码文本。
    ///      Unity 侧代码不能被 selfcheck 编译（依赖 UnityEngine），所以这里校验的是
    ///      「胶水确实按约定接线」这一可机读事实，而不是运行时行为；
    ///   2. **真实数据（可执行）**：走 ConfigLoader.Load(root, null) 真读五类配置，
    ///      证明装配点指向的是真实配置集而非 Sample。
    ///
    /// 运行时顺序、Awake 时序等只能在编辑器里验证，本类不做伪断言。
    /// </summary>
    public static class BootstrapWiringChecks
    {
        public const string GlueRelative = "Assets/Scripts/Runtime/GameBootstrapAutoWire.cs";
        public const string BootstrapRelative = "Assets/Scripts/Game/GameBootstrap.cs";
        public const string M0ModuleRelative = "Assets/Scripts/Runtime/M0GameModule.cs";
        public const string EventModuleRelative = "Assets/Scripts/Events/Unity/EventDirectorModule.cs";

        private const string BootstrapGuid = "9983b3d049d49b3780c2bf4058da9d00";

        private static readonly string[] SceneFiles =
        {
            "Assets/Scenes/M0Demo.unity",
            "Assets/Scenes/M1_Segment.unity",
            "Assets/Scenes/AssetChainDemo.unity"
        };

        public static void RunAll(string gameDir, CheckReport r)
        {
            string gluePath = Combine(gameDir, GlueRelative);
            string bootPath = Combine(gameDir, BootstrapRelative);

            if (!r.Expect("WIR/胶水脚本存在", File.Exists(gluePath), gluePath)) return;
            string glue = File.ReadAllText(gluePath);

            // ---------- 装配点本身 ----------
            r.Expect("WIR/装配点为 AfterSceneLoad 运行时回调",
                glue.Contains("[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]"),
                "胶水脚本缺 RuntimeInitializeOnLoadMethod(AfterSceneLoad)");

            bool selfBuild = glue.Contains("new GameObject(") && glue.Contains("AddComponent<GameBootstrap>()");
            bool noSceneWrite = !glue.Contains("EditorSceneManager") && !glue.Contains("SaveScene") &&
                                !glue.Contains("SceneAsset");
            r.Expect("WIR/不手改场景 YAML（脚本自建物体并 AddComponent）", selfBuild && noSceneWrite,
                "selfBuild=" + selfBuild + "，noSceneWrite=" + noSceneWrite);

            r.Expect("WIR/先禁用物体再配置字段（Awake 时序）",
                glue.Contains("go.SetActive(false)") && glue.IndexOf("go.SetActive(false)") < glue.IndexOf("go.SetActive(true)"),
                "未找到 SetActive(false) → 配置 → SetActive(true) 的顺序");

            r.Expect("WIR/幂等：场景已有 GameBootstrap 时跳过",
                glue.Contains("FindObjectOfType<GameBootstrap>()"),
                "缺 FindObjectOfType<GameBootstrap>() 去重");

            // ---------- 真实配置集（非 Sample） ----------
            r.Expect("WIR/胶水显式切真实配置集 configSubFolder 为空",
                glue.Contains("public const string ConfigSubFolder = \"\";") &&
                glue.Contains("boot.configSubFolder = ConfigSubFolder;"),
                "胶水未把空子目录赋给 boot.configSubFolder");
            r.Expect("WIR/胶水未指向 Sample 配置集",
                !ContainsAssignment(glue, "configSubFolder", "Sample") &&
                !ContainsAssignment(glue, "ConfigSubFolder", "Sample"),
                "胶水中仍有 configSubFolder = \"Sample\"");

            if (!r.Expect("WIR/GameBootstrap.cs 存在", File.Exists(bootPath), bootPath)) return;
            string bootSrc = File.ReadAllText(bootPath);
            r.Expect("WIR/GameBootstrap 默认配置子目录已切空",
                ContainsAssignment(bootSrc, "configSubFolder", ""),
                "默认值仍是 Sample 或缺失");
            r.Expect("WIR/GameBootstrap 保留 AddModule 装配点",
                bootSrc.Contains("public void AddModule(IGameModule module)"),
                "AddModule 签名被改动");

            string configRoot = Path.Combine(gameDir, "Assets", "Config");
            ConfigCatalog real = ConfigLoader.Load(configRoot, null);
            r.Expect("WIR/真实配置集可加载（文档>0、条目>0、错误=0）",
                real.Documents.Count > 0 && real.Entries.Count > 0 && real.Errors.Count == 0,
                string.Format("docs={0} entries={1} errors={2}", real.Documents.Count, real.Entries.Count, real.Errors.Count));

            // ---------- 装配顺序 ----------
            int iM0 = glue.IndexOf("new M0GameModule()", StringComparison.Ordinal);
            int iEv = glue.IndexOf("new EventDirectorModule()", StringComparison.Ordinal);
            r.Expect("WIR/装配顺序 M0Game → Events", iM0 >= 0 && iEv > iM0,
                string.Format("M0Game 位置 {0}，Events 位置 {1}", iM0, iEv));
            r.Expect("WIR/两个模块各 AddModule 一次",
                Count(glue, "AddModule(new M0GameModule())") == 1 &&
                Count(glue, "AddModule(new EventDirectorModule())") == 1,
                "注册次数不为 1，或注册语句与顺序断言不同源");

            CheckModuleSource(gameDir, r, M0ModuleRelative, "M0GameModule", ": SZDQ.Game.IGameModule");
            CheckModuleSource(gameDir, r, EventModuleRelative, "EventDirectorModule", ": IGameModule");

            // ---------- M0 防污染 ----------
            r.Expect("WIR/M0 防污染：遗留场景跳过名单",
                glue.Contains("LegacyScenes") && glue.Contains("\"M0Demo\"") && glue.Contains("\"AssetChainDemo\"") &&
                glue.Contains("IsLegacyScene(sceneName)"),
                "缺 M0Demo / AssetChainDemo 跳过判断");
            r.Expect("WIR/M0 防污染：命令行关断开关",
                glue.Contains("public const string OptOutFlag = \"-m1-wiring-off\";") &&
                glue.Contains("HasCommandLineFlag(OptOutFlag)"),
                "缺 -m1-wiring-off 关断开关");

            int polluted = 0;
            List<string> pollutedNames = new List<string>();
            for (int i = 0; i < SceneFiles.Length; i++)
            {
                string p = Combine(gameDir, SceneFiles[i]);
                if (!File.Exists(p)) continue;
                if (File.ReadAllText(p).IndexOf(BootstrapGuid, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    polluted++;
                    pollutedNames.Add(SceneFiles[i]);
                }
            }
            r.Expect("WIR/三个场景 YAML 均未挂 GameBootstrap", polluted == 0,
                "被污染场景：" + string.Join("、", pollutedNames.ToArray()));

            // ---------- 新增文件的元信息 ----------
            string metaPath = gluePath + ".meta";
            if (r.Expect("WIR/胶水 .meta 存在", File.Exists(metaPath), metaPath))
            {
                string meta = File.ReadAllText(metaPath);
                string guid = ExtractGuid(meta);
                r.Expect("WIR/新增 .meta guid 为 32 位小写 hex", IsHex32(guid), "实际 guid=" + (guid ?? "<缺失>"));
            }

            string checkSelf = Combine(gameDir, "Assets/Tests/Shared/BootstrapWiringChecks.cs");
            string checkMeta = checkSelf + ".meta";
            bool lfGlue = IsLfOnly(gluePath) && IsLfOnly(metaPath);
            bool lfBoot = IsLfOnly(bootPath);
            bool lfCheck = !File.Exists(checkSelf) || (IsLfOnly(checkSelf) && (!File.Exists(checkMeta) || IsLfOnly(checkMeta)));
            r.Expect("WIR/本轮新增与改动源文件均为 LF（无 CR 字节）", lfGlue && lfBoot && lfCheck,
                string.Format("glue={0} bootstrap={1} checks={2}", lfGlue, lfBoot, lfCheck));
        }

        private static void CheckModuleSource(string gameDir, CheckReport r, string relative, string className, string baseToken)
        {
            string path = Combine(gameDir, relative);
            if (!r.Expect("WIR/模块实现存在 " + className, File.Exists(path), path)) return;
            string src = File.ReadAllText(path);
            r.Expect("WIR/模块实现 IGameModule " + className,
                src.Contains("class " + className) && src.Contains(baseToken),
                "未找到 " + className + " 的 " + baseToken + " 声明");
        }

        private static string Combine(string gameDir, string relative)
        {
            return Path.Combine(gameDir, relative.Replace('/', Path.DirectorySeparatorChar));
        }

        /// <summary>是否出现形如 name = "value" 的赋值（忽略空白）。</summary>
        private static bool ContainsAssignment(string src, string name, string value)
        {
            string token = name + " = \"" + value + "\"";
            return src.IndexOf(token, StringComparison.Ordinal) >= 0;
        }

        private static int Count(string src, string token)
        {
            int n = 0, from = 0;
            while (true)
            {
                int at = src.IndexOf(token, from, StringComparison.Ordinal);
                if (at < 0) return n;
                n++;
                from = at + token.Length;
            }
        }

        private static string ExtractGuid(string meta)
        {
            string[] lines = meta.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim().Replace("\r", "");
                if (line.StartsWith("guid:", StringComparison.Ordinal))
                {
                    return line.Substring("guid:".Length).Trim();
                }
            }
            return null;
        }

        private static bool IsHex32(string guid)
        {
            if (guid == null || guid.Length != 32) return false;
            for (int i = 0; i < guid.Length; i++)
            {
                char c = guid[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            }
            return true;
        }

        private static bool IsLfOnly(string path)
        {
            byte[] raw = File.ReadAllBytes(path);
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i] == (byte)'\r') return false;
            }
            return true;
        }
    }
}
