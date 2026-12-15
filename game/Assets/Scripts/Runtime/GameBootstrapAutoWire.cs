using System;
using System.IO;
using System.Text;
using SZDQ.Config;
using SZDQ.Events;
using SZDQ.Game;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// GameBootstrap 的运行时装配胶水层（位于 Assembly-CSharp，不进任何 asmdef）。
///
/// 为什么需要它：
///   <c>GameBootstrap</c> 只定义流程与 <see cref="GameBootstrap.AddModule"/> 装配点，
///   它自己不注册任何模块；而它的 guid 在任何场景里都不存在，六模块因此从未真正跑起来。
///   本类用 <see cref="RuntimeInitializeOnLoadMethodAttribute"/> 在场景加载完成后
///   自动建物体、建 bootstrap、注册模块，全程不碰场景 YAML。
///
/// 为什么放在 Assembly-CSharp：
///   SZDQ.Game 不能引用 SZDQ.Events（后者已经引用 Game，反向引用会成环），
///   也引用不到 M0GameModule（M0 胶水也在 Assembly-CSharp）。
///   只有顶层胶水层能同时看到 Game / Events / M0 三方，这正是它的职责。
///
/// 装配顺序（固定）：
///   1. <see cref="M0GameModule"/>：StandardAssembly 先把输入/世界/UI/平台服务装进 context，
///      并接上 HUD 快照源；
///   2. <see cref="EventDirectorModule"/>：从 context.Config 读真实事件配置并建 director。
///   字段与模块必须在 Awake 之前就绪，所以物体先 SetActive(false)，
///   配置完再 SetActive(true) 触发 Awake。
///
/// 防 M0 双跑：
///   遗留演示场景（M0Demo / AssetChainDemo）直接跳过，仍由 M0 老逻辑独占；
///   命令行加 <see cref="OptOutFlag"/> 可整体关断，便于回归老行为。
/// </summary>
public static class GameBootstrapAutoWire
{
    /// <summary>命令行关断开关：加了就完全不装配（M0 老逻辑独占）。</summary>
    public const string OptOutFlag = "-m1-wiring-off";

    /// <summary>遗留演示场景：这些场景继续跑 M0 老逻辑，绝不装配六模块。</summary>
    public static readonly string[] LegacyScenes = { "M0Demo", "AssetChainDemo" };

    /// <summary>配置根目录（相对 Assets）。</summary>
    public const string ConfigFolder = "Config";

    /// <summary>配置子目录：留空 = 真实配置集 Assets/Config/{Events,Rules,Tuning,AI,UI}。</summary>
    public const string ConfigSubFolder = "";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (HasCommandLineFlag(OptOutFlag))
        {
            Debug.Log("[WIR] 检测到 " + OptOutFlag + "，跳过六模块自动装配");
            return;
        }

        string sceneName = SceneManager.GetActiveScene().name;
        if (IsLegacyScene(sceneName))
        {
            Debug.Log("[WIR] 场景 " + sceneName + " 属遗留演示场景，保留 M0 老逻辑，跳过装配");
            return;
        }

        // 场景若已经手挂了 GameBootstrap，不重复装配，避免两个实例双跑。
        if (UnityEngine.Object.FindObjectOfType<GameBootstrap>() != null)
        {
            Debug.LogWarning("[WIR] 场景已有 GameBootstrap，跳过自动装配（避免双跑）");
            return;
        }

        GameObject go = new GameObject("[GameBootstrap-AutoWire]");
        go.SetActive(false); // 关键：延迟 Awake，让下面的字段与模块先就位

        GameBootstrap boot = go.AddComponent<GameBootstrap>();
        boot.configFolder = ConfigFolder;
        boot.configSubFolder = ConfigSubFolder; // 真实配置集，不读 Sample
        boot.logIssues = true;

        // 顺序固定：标准服务 → 事件框架。
        boot.AddModule(new M0GameModule());
        boot.AddModule(new EventDirectorModule());

        UnityEngine.Object.DontDestroyOnLoad(go);
        go.SetActive(true); // 此刻 Awake 才执行：已读到真实配置 + 两个已注册模块

        WriteRuntimeEvidence(sceneName, boot);
    }

    private static bool IsLegacyScene(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName)) return false;
        for (int i = 0; i < LegacyScenes.Length; i++)
        {
            if (string.Equals(sceneName, LegacyScenes[i], StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static bool HasCommandLineFlag(string flag)
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args == null) return false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == flag) return true;
        }
        return false;
    }

    /// <summary>
    /// 运行时证据：写到 game/Logs/m1-wiring-runtime.json（本地不入库）。
    /// 只在编辑器 / 实机跑起来后才会生成；离线自检不依赖它。
    /// </summary>
    private static void WriteRuntimeEvidence(string sceneName, GameBootstrap boot)
    {
        try
        {
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            JsonValue root = JsonValue.NewObject();
            root.Set("generatedBy", JsonValue.String("GameBootstrapAutoWire（运行时装配证据）"));
            root.Set("scene", JsonValue.String(sceneName ?? string.Empty));
            root.Set("configFolder", JsonValue.String(ConfigFolder));
            root.Set("configSubFolder", JsonValue.String(ConfigSubFolder));
            root.Set("state", JsonValue.String(boot.State.ToString()));

            JsonValue order = JsonValue.NewArray();
            for (int i = 0; i < boot.Modules.Count; i++) order.Add(JsonValue.String(boot.Modules[i].ModuleName));
            root.Set("moduleOrder", order);

            ConfigCatalog catalog = boot.Config;
            root.Set("configDocuments", JsonValue.Number(catalog == null ? 0 : catalog.Documents.Count));
            root.Set("configEntries", JsonValue.Number(catalog == null ? 0 : catalog.Entries.Count));
            root.Set("configErrors", JsonValue.Number(catalog == null ? 0 : catalog.Errors.Count));

            File.WriteAllText(Path.Combine(dir, "m1-wiring-runtime.json"), root.ToJson(), new UTF8Encoding(false));
        }
        catch (Exception e)
        {
            Debug.LogWarning("[WIR] 写运行时证据失败（不影响装配）：" + e.Message);
        }
    }
}
