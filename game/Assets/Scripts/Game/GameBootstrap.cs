using System;
using System.Collections.Generic;
using System.IO;
using SZDQ.Config;
using UnityEngine;

namespace SZDQ.Game
{
    /// <summary>
    /// 启动流程与模块装配点。
    ///
    /// 流程：读配置 → 建上下文 → 初始化各模块 → 进入 Running → 每帧驱动 → 退出时收尾。
    ///
    /// 关于「谁把模块装进来」：
    ///   本组件**不硬编码**具体模块（Game → 具体的 World/Agents 实现会形成倒挂依赖），
    ///   而是由外部（场景里的胶水组件，或将来的 Assembly-CSharp 层）调用
    ///   <see cref="AddModule"/> 注册；本组件只负责流程与生命周期。
    ///   这样 Game 只依赖各模块的**接口**，依赖方向仍然是上层 → 下层。
    ///
    /// 挂在场景里一个空物体上即可启动；不挂也能跑（此时只有配置，没有模块）。
    /// </summary>
    [DisallowMultipleComponent]
    public class GameBootstrap : MonoBehaviour
    {
        [Header("配置")]
        [Tooltip("相对 Assets 的配置目录（默认 Assets/Config）")]
        public string configFolder = "Config";

        [Tooltip("配置子目录。留空 = 真实配置集 Assets/Config/{Events,Rules,Tuning,AI,UI}（默认）；填 Sample 才加载样例集")]
        public string configSubFolder = "";

        [Tooltip("调试：强制走 WebGL 的 Resources/ConfigBundle 路径（编辑器里也能验证 WebGL 配置链）")]
        public bool forceConfigBundle = false;

        [Header("调试")]
        [Tooltip("启动时把问题清单打进 Console")]
        public bool logIssues = true;

        private readonly List<IGameModule> _modules = new List<IGameModule>();
        private bool _running;

        /// <summary>当前启动状态。</summary>
        public GameState State { get; private set; }

        /// <summary>装配上下文（含配置与问题清单）。</summary>
        public GameContext Context { get; private set; }

        /// <summary>配置（只读）。</summary>
        public ConfigCatalog Config
        {
            get { return Context == null ? null : Context.Config; }
        }

        /// <summary>状态变化事件（给 HUD 或测试订阅）。</summary>
        public event Action<GameState> StateChanged;

        /// <summary>注册一个模块（装配点）。重复注册同一个实例会被忽略。</summary>
        public void AddModule(IGameModule module)
        {
            if (module == null) return;
            if (_modules.Contains(module)) return;
            _modules.Add(module);
        }

        /// <summary>已注册的模块（只读）。</summary>
        public IReadOnlyList<IGameModule> Modules
        {
            get { return _modules; }
        }

        protected virtual void Awake()
        {
            SetState(GameState.LoadingConfig);

            string sub = string.IsNullOrEmpty(configSubFolder) ? null : configSubFolder;
            ConfigCatalog catalog;
#if UNITY_WEBGL && !UNITY_EDITOR
            catalog = LoadConfigFromBundle(sub);
#else
            if (forceConfigBundle) catalog = LoadConfigFromBundle(sub);
            else
            {
                string dir = Path.Combine(Application.dataPath, configFolder);
                catalog = ConfigLoader.Load(dir, sub);
            }
#endif
            CompleteInitialization(catalog);
        }

        public static ConfigCatalog LoadConfigFromBundle(string sub)
        {
            ConfigCatalog catalog = new ConfigCatalog();
            TextAsset asset = Resources.Load<TextAsset>("ConfigBundle");
            if (asset == null)
            {
                catalog.AddError("Config：找不到 Resources/ConfigBundle（WebGL 必须先生成配置 bundle）");
                return catalog;
            }

            Dictionary<string, string> texts;
            string error;
            if (!ConfigBundle.TryParse(asset.text, out texts, out error))
            {
                catalog.AddError("Config bundle 解析失败：" + (error ?? "未知错误"));
                return catalog;
            }
            return ConfigLoader.LoadFromTexts(texts, sub);
        }

        private void CompleteInitialization(ConfigCatalog catalog)
        {
            Context = new GameContext(catalog);
            for (int i = 0; i < catalog.Errors.Count; i++)
            {
                Context.Report("Config", catalog.Errors[i]);
            }

            SetState(GameState.Initializing);
            bool ok = InitializeModules();
            _running = true;
            SetState(ok ? GameState.Running : GameState.Failed);

            if (logIssues && Context.Issues.Count > 0)
            {
                for (int i = 0; i < Context.Issues.Count; i++)
                {
                    Debug.LogWarning("[Game] " + Context.Issues[i]);
                }
            }
        }

        private bool InitializeModules()
        {
            bool ok = true;
            for (int i = 0; i < _modules.Count; i++)
            {
                IGameModule module = _modules[i];
                try
                {
                    if (!module.Initialize(Context))
                    {
                        Context.Report(module.ModuleName, "初始化失败，已跳过该模块");
                        ok = false;
                    }
                }
                catch (Exception e)
                {
                    // 模块自己抛异常也不让整局崩：记一条问题，继续跑下一个模块。
                    Context.Report(module.ModuleName, "初始化抛异常：" + e.Message);
                    ok = false;
                }
            }
            return ok;
        }

        private void Update()
        {
            if (!_running) return;
            for (int i = 0; i < _modules.Count; i++)
            {
                try
                {
                    _modules[i].Tick(Time.deltaTime);
                }
                catch (Exception e)
                {
                    Context.Report(_modules[i].ModuleName, "Tick 抛异常：" + e.Message);
                }
            }
        }

        private void OnDestroy()
        {
            _running = false;
            for (int i = _modules.Count - 1; i >= 0; i--)
            {
                try
                {
                    _modules[i].Shutdown();
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Game] 模块 " + _modules[i].ModuleName + " 收尾抛异常：" + e.Message);
                }
            }
        }

        private void SetState(GameState state)
        {
            State = state;
            Action<GameState> handler = StateChanged;
            if (handler != null) handler(state);
        }
    }
}
