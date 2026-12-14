# SZDQ.Agents —— Agent 与行为树

**职责**：有行为的主体（AI 车流、主角、行人）的统一抽象 + 数据驱动行为树运行时 + 调度/采集。

## 入口类型

| 类型 | 说明 |
| --- | --- |
| `Agent` | Agent 基类：`Id` / `Enabled` / `X` / `HeadingDeg` / `SpeedKmh` / `TypeConfig`（注入的 AI 配置条目）+ `Tick(dt)` / `Reset()`。 |
| `AgentRegistry` | 登记表：注册、批量 Tick、复位、清空。 |
| `BehaviorNode` | 行为树节点基类：`Tick(agent, dt)` 返回 `NodeStatus`（Success / Failure / Running）。 |
| `SequenceNode` | 顺序节点：依次执行子节点，任一失败即失败。属结构件，可被 JSON 直接装配。 |
| `BehaviorNodeRegistry` | **节点注册入口**：按名字登记节点工厂（`"Wait"` → 工厂），配置 JSON 里写名字即可装配。 |

## 文件

| 文件 | 内容 |
| --- | --- |
| `Agent.cs` | `Agent` 基类与 `AgentRegistry` |
| `BehaviorNode.cs` | 节点基类、`SequenceNode`、节点注册表 |
| `BtNodes.cs` | `Selector` / `Parallel` / `Inverter` / `Repeat` / `Cooldown` / `Condition` / `Action` / `Wait` 与 `BehaviorTree` |
| `BehaviorTreeLoader.cs` | 从 AI 配置的 `root` 子树装载行为树 |
| `Blackboard.cs` | 黑board（数量/布尔/文本）与比较运算 |
| `AgentModels.cs` | 四类 Agent 的档案解析、`DrivenAgent`、M1 动作集、工厂 |
| `AgentScheduler.cs` | 密度/时段/预算/分频调度、`AgentSignalKind` 信号、`BehaviorStats` 采集器 |

## 依赖

```
SZDQ.Agents → SZDQ.Config, SZDQ.Core
```

`Agent` 是纯 C#（不继承 MonoBehaviour），**可以脱离引擎单测**；
位置与朝向用数值表达，由具体实现（未来的 AICruiser 适配器）负责映射到引擎。

## 为什么用「名字 + 工厂」而不是反射

反射在 IL2CPP 下要额外保留类型，而且拼错名字要到运行时才炸；
注册表可以在装配时立刻报「未注册的类型」。

## 当前边界

- 行为树节点集已齐（10 类），四类 Agent 的关键分支由配置驱动；位置只做沿路一维推进，
  引擎侧三维映射与动画留给 Unity 适配层（本轮不写 MonoBehaviour）。
- 信号出口用 `AgentSignalKind`（`RiderPass` / `HeadOn` / `ParkedBlock`），不直接依赖 `SZDQ.Events`；
  由上层适配到事件框架（自检里已验证 → T01 / T03 / T04）。
- 骑手四参数中「餐箱状态、路线偏好、车辆类型」只落在黑board，行为树暂不消费（配置留位）。
- M0 的 AI 车流（`AICruiser` + `M0TrafficPool`）仍在 Assembly-CSharp，**本轮不改**。
- 自检：`dotnet run --project game/Tools/agents-selftest/AgentsSelfCheck.csproj`（82 项）。
