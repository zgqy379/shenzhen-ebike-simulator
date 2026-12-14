using UnityEngine;

namespace SZDQ.Input
{
    /// <summary>输入动作（把设备输入翻译成游戏语义）。</summary>
    public enum InputAction
    {
        None,
        /// <summary>加速。</summary>
        Accelerate,
        /// <summary>刹车。</summary>
        Brake,
        /// <summary>左转。</summary>
        SteerLeft,
        /// <summary>右转。</summary>
        SteerRight,
        /// <summary>切换 HUD。</summary>
        ToggleHud
    }

    /// <summary>输入事件：动作被按下/抬起时发布。</summary>
    public struct InputEvent
    {
        /// <summary>动作。</summary>
        public InputAction Action;
        /// <summary>是否是「刚按下」这一帧。</summary>
        public bool Pressed;

        public InputEvent(InputAction action, bool pressed)
        {
            Action = action;
            Pressed = pressed;
        }
    }

    /// <summary>
    /// 输入源抽象：上层只认这个接口，不认具体设备。
    ///
    /// 为什么要抽象：
    ///   1. 手柄、触屏、按键、录制回放都能接进来（M1 之后要上触屏与手柄）；
    ///   2. **单测可以塞一个假输入源**，不用开引擎就能验证玩法逻辑；
    ///   3. 键位映射不写死在玩法代码里。
    /// </summary>
    public interface IInputSource
    {
        /// <summary>取一个轴（-1 ~ 1）；没有这个轴返回 0。</summary>
        float GetAxis(string axisName);

        /// <summary>取移动输入：x = 转向（-1 左 / +1 右），y = 油门（0~1）。</summary>
        Vector2 GetMove();

        /// <summary>某个动作这一帧是否刚按下。</summary>
        bool WasPressed(InputAction action);

        /// <summary>某个动作当前是否按住。</summary>
        bool IsDown(InputAction action);
    }
}
