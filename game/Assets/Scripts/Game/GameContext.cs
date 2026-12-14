using System;
using System.Collections.Generic;
using SZDQ.Config;

namespace SZDQ.Game
{
    /// <summary>
    /// 模块之间的装配上下文：把配置、服务与问题清单串起来。
    ///
    /// 设计要点：
    ///   1. **依赖倒置**：模块之间不直接 new 对方，而是通过这里的服务注册表取，
    ///      例如 UI 想拿性能数据、Game 想把快照喂给 UI，都走注册表；
    ///   2. **问题清单**：任何模块发现「配置不对 / 资源缺失」都往这里报一条，
    ///      由 Game 统一呈现（写日志 + HUD 提示），而不是各自抛异常；
    ///   3. **只读配置**：<see cref="Config"/> 暴露的是只读视图，上层不能改配置。
    /// </summary>
    public sealed class GameContext
    {
        private readonly Dictionary<Type, object> _services = new Dictionary<Type, object>();
        private readonly List<string> _issues = new List<string>();

        public GameContext(ConfigCatalog config)
        {
            Config = config ?? new ConfigCatalog();
        }

        /// <summary>配置（只读）。</summary>
        public ConfigCatalog Config { get; private set; }

        /// <summary>运行期问题清单（可能为空）。</summary>
        public IReadOnlyList<string> Issues
        {
            get { return _issues; }
        }

        /// <summary>报告一个问题（带模块名前缀）。</summary>
        public void Report(string moduleName, string issue)
        {
            string prefix = string.IsNullOrEmpty(moduleName) ? string.Empty : moduleName + "：";
            _issues.Add(prefix + issue);
        }

        /// <summary>注册一个服务（同类型重复注册时后者覆盖前者，并记一条问题）。</summary>
        public void Register<T>(T service) where T : class
        {
            if (service == null) return;
            if (_services.ContainsKey(typeof(T)))
            {
                Report("Game", "服务 " + typeof(T).Name + " 重复注册，后者覆盖前者");
            }
            _services[typeof(T)] = service;
        }

        /// <summary>取一个服务；没有注册返回 null（不抛异常）。</summary>
        public T Get<T>() where T : class
        {
            object obj;
            return _services.TryGetValue(typeof(T), out obj) ? obj as T : null;
        }

        /// <summary>取一个服务；没有注册时用工厂现场造一个并注册。</summary>
        public T GetOrCreate<T>(Func<T> factory) where T : class
        {
            T existing = Get<T>();
            if (existing != null) return existing;
            T created = factory();
            if (created != null) Register(created);
            return created;
        }
    }
}
