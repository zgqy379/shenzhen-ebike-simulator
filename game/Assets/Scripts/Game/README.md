# SZDQ.Game —— 总控与流程

**职责**：启动流程、模块装配、跨模块的服务容器。**不含玩法逻辑。**

## 入口类型

| 类型 | 说明 |
| --- | --- |
| `IGameModule` | 模块契约：`Initialize(GameContext)` / `Tick(dt)` / `Shutdown()`。六个模块的实现都满足它。 |
| `GameContext` | 装配上下文：持配置（只读）、服务注册表（`Register<T>` / `Get<T>`）、问题清单（`Report`）。 |
| `GameBootstrap` | 启动流程：读配置 → 建上下文 → 初始化模块 → Running → 每帧 Tick → 退出时 Shutdown。挂在场景空物体上即可。 |
| `StandardAssembly` | 标准装配：把输入、世界、界面路由、平台能力装进上下文。 |

## 依赖

```
SZDQ.Game → SZDQ.Config, SZDQ.Input, SZDQ.Platform, SZDQ.UI, SZDQ.World
```

上层 → 下层单向，无环。`SZDQ.Core` / `SZDQ.Config` 保持 `noEngineReferences`，本程序集可用 UnityEngine。

## 用法

```csharp
var bootstrap = gameObject.AddComponent<GameBootstrap>();
bootstrap.AddModule(new M0GameModule());   // M0GameModule 在 Assembly-CSharp 胶水层
```

`GameBootstrap` **不硬编码**具体模块，只依赖 `IGameModule` 接口；
模块之间也**不互相 new**，一律通过 `GameContext` 的服务注册表取（依赖倒置）。

## 当前边界

- `Agents` 模块本轮未被总控装配：AI 车流仍由 M0 的对象池负责，
  等行为树配置到位后再把 Agents 接进来。
- `IHudPresenter` 没有默认实现：M0 的 HUD 是 `M0Hud`（OnGUI 直绘），本轮不改它，
  新写叠加层会与它重复显示；呈现方式等 UI 框架定稿后再实现。
