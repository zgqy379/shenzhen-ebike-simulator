# SZDQ.Agents —— Agent 与行为树

**职责**：有行为的主体（AI 车流、主角、行人）的统一抽象 + 行为树结构。**本轮只立结构，不定行为。**

## 入口类型

| 类型 | 说明 |
| --- | --- |
| `Agent` | Agent 基类：`Id` / `Enabled` / `X` / `HeadingDeg` / `SpeedKmh` / `TypeConfig`（注入的 AI 配置条目）+ `Tick(dt)` / `Reset()`。 |
| `AgentRegistry` | 登记表：注册、批量 Tick、复位、清空。 |
| `BehaviorNode` | 行为树节点基类：`Tick(agent, dt)` 返回 `NodeStatus`（Success / Failure / Running）。 |
| `SequenceNode` | 顺序节点：依次执行子节点，任一失败即失败。属结构件，可被 JSON 直接装配。 |
| `BehaviorNodeRegistry` | **节点注册入口**：按名字登记节点工厂（`"Wait"` → 工厂），配置 JSON 里写名字即可装配。 |

## 依赖

```
SZDQ.Agents → SZDQ.Config
```

`Agent` 是纯 C#（不继承 MonoBehaviour），**可以脱离引擎单测**；
位置与朝向用数值表达，由具体实现（未来的 AICruiser 适配器）负责映射到引擎。

## 为什么用「名字 + 工厂」而不是反射

反射在 IL2CPP 下要额外保留类型，而且拼错名字要到运行时才炸；
注册表可以在装配时立刻报「未注册的类型」。

## 当前边界

- 没有具体节点（等待 / 转向 / 跟车…）：等行为配置 JSON 到位后再补，本轮不写空壳节点。
- M0 的 AI 车流（`AICruiser` + `M0TrafficPool`）仍在 Assembly-CSharp，
  **本轮不改**（那条线上有他人未提交改动，且行为改动风险大）。
