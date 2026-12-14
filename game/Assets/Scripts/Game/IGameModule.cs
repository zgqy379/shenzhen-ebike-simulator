using System.Collections.Generic;

namespace SZDQ.Game
{
    /// <summary>游戏启动流程的状态。</summary>
    public enum GameState
    {
        /// <summary>还没开始。</summary>
        NotStarted,
        /// <summary>正在读配置。</summary>
        LoadingConfig,
        /// <summary>正在装配模块。</summary>
        Initializing,
        /// <summary>正常运行中。</summary>
        Running,
        /// <summary>启动失败（配置或模块初始化出错），已回退到可运行状态。</summary>
        Failed
    }

    /// <summary>
    /// 一个游戏模块的最小契约。
    ///
    /// 六模块（Game / Agents / World / Input / UI / Platform）都实现这个接口，
    /// 由 <see cref="GameBootstrap"/> 统一装配与驱动。
    ///
    /// 约定：
    ///   1. <see cref="Initialize"/> 返回 false 表示本模块初始化失败，
    ///      **不要抛异常**——把原因写进 <see cref="GameContext.Report"/>，
    ///      由上层决定是继续跑还是降级；
    ///   2. <see cref="Tick"/> 每帧调用；模块自己决定是否需要帧更新
    ///      （例如 Input / UI 可以只在有变化时更新）；
    ///   3. <see cref="Shutdown"/> 必须能在任意状态下被调用（幂等）。
    /// </summary>
    public interface IGameModule
    {
        /// <summary>模块名（写进日志与问题清单用）。</summary>
        string ModuleName { get; }

        /// <summary>装配点：初始化本模块。</summary>
        bool Initialize(GameContext context);

        /// <summary>每帧驱动。</summary>
        void Tick(float deltaTime);

        /// <summary>收尾（幂等）。</summary>
        void Shutdown();
    }
}
