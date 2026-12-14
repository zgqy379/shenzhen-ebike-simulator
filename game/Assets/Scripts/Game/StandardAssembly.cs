using SZDQ.Config;
using SZDQ.Input;
using SZDQ.Platform;
using SZDQ.UI;
using SZDQ.World;
using UnityEngine;

namespace SZDQ.Game
{
    /// <summary>
    /// 标准装配：把各模块的**服务**装进 <see cref="GameContext"/>。
    ///
    /// 为什么放在 Game：
    ///   总控的职责就是「知道有哪些模块、各自提供什么服务」，所以它引用各模块程序集，
    ///   由各模块自己提供服务实现（依赖倒置：上层依赖接口，接口住在提供方）。
    ///
    /// 为什么不是「Game 直接 new 一切」：
    ///   各模块之间不互相 new，一律通过 GameContext 的服务注册表取，
    ///   这样单测可以替换任意一个服务。
    ///
    /// 本轮装配的服务：
    ///   输入 → IInputSource（键盘源）
    ///   世界 → IWorldSegmentProvider（路段加载）
    ///   界面 → HudPresenterRouter（呈现路由）
    ///   平台 → IStorageBackend / IVibration / IPlatformInfo
    /// Agents 模块本轮**不装配**：AI 车流仍由 M0 的对象池负责，
    /// 等行为树配置到位后再把 Agents 接进总控（见 README）。
    /// </summary>
    public static class StandardAssembly
    {
        /// <summary>把标准服务装进上下文；返回是否有服务没装上。</summary>
        public static bool Assemble(GameContext context)
        {
            if (context == null) return false;

            // 输入
            context.Register<IInputSource>(new KeyboardInputSource());

            // 世界：路段加载（路径由调用方给，这里只提供服务）
            context.Register<IWorldSegmentProvider>(new RouteSegmentLoader());

            // 界面（呈现器等 UI 框架定稿后再接，这里只把路由装好；
            // 显示项开关由 UI 配置的 elements[] 推导）
            context.Register<HudPresenterRouter>(new HudPresenterRouter(HudOptions.FromCatalog(context.Config)));

            // 平台
            context.Register<IStorageBackend>(new FileStorageBackend(Application.persistentDataPath));
            context.Register<IVibration>(new UnityVibration());
            context.Register<IPlatformInfo>(new UnityPlatformInfo());

            return true;
        }
    }
}
