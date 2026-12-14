# SZDQ.Input —— 输入

**职责**：把设备输入翻译成「动作」，并通过事件总线通知玩法层。**玩法层不直接读设备。**

## 入口类型

| 类型 | 说明 |
| --- | --- |
| `IInputSource` | 输入源抽象：`GetAxis` / `GetMove` / `WasPressed` / `IsDown`。手柄、触屏、按键、录制回放都能接进来。 |
| `KeyboardInputSource` | 默认实现（键位沿用 M0：W 加速 / S 或空格 刹车 / A D 转向 / F1 切换 HUD）。键名解析失败返回 `KeyCode.None`，不抛异常。 |
| `InputRouter` | 路由：读输入源 → 更新状态 → 把「刚按下」的动作发布到 `EventBus<InputEvent>`。 |
| `InputAction` / `InputEvent` | 动作枚举与事件结构（struct，走 `in` 传参不装箱）。 |

## 依赖

```
SZDQ.Input → SZDQ.Core   （事件总线）
```

## 为什么抽象

1. 玩法逻辑可以脱离引擎单测（塞一个假输入源即可）；
2. 键位映射不写死在玩法代码里；
3. 换手柄 / 触屏只换实现，玩法层零改动。

## 当前边界

- 只有键盘实现：触屏（M1 必需）与手柄（验收项）还没接。
- 刹车键有 `S` 与空格两个，由 `KeyboardInputSource.IsBrakeDown()` 单独处理；
  换成别的设备时这个特例要下沉到各自实现里。
