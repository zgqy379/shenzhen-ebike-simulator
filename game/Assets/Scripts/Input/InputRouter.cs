using SZDQ.Core;
using UnityEngine;

namespace SZDQ.Input
{
    /// <summary>
    /// 输入路由：把输入源翻译成「动作」，并通过事件总线发布。
    ///
    /// 职责边界：
    ///   - 输入源（设备）负责「键按下了没有」；
    ///   - 本类负责「这算哪个动作」以及「通知别人」；
    ///   - 玩法层（主角 / AI）只订阅事件，不直接读设备。
    ///
    /// 这样换设备、换键位都不用动玩法代码，也让玩法逻辑可以脱离引擎单测。
    /// </summary>
    public sealed class InputRouter
    {
        private readonly IInputSource _source;

        public InputRouter(IInputSource source)
        {
            _source = source;
        }

        /// <summary>最近的移动输入（x 转向，y 油门）。</summary>
        public Vector2 Move { get; private set; }

        /// <summary>刹车是否按住（键盘源有两个刹车键，单独问）。</summary>
        public bool BrakeDown { get; private set; }

        /// <summary>读一次输入源，更新状态并发布动作事件。</summary>
        public void Tick()
        {
            if (_source == null) return;

            Move = _source.GetMove();
            KeyboardInputSource keyboard = _source as KeyboardInputSource;
            BrakeDown = keyboard != null ? keyboard.IsBrakeDown() : _source.IsDown(InputAction.Brake);

            PublishIfPressed(InputAction.Accelerate);
            PublishIfPressed(InputAction.Brake);
            PublishIfPressed(InputAction.SteerLeft);
            PublishIfPressed(InputAction.SteerRight);
            PublishIfPressed(InputAction.ToggleHud);
        }

        private void PublishIfPressed(InputAction action)
        {
            if (!_source.WasPressed(action)) return;
            InputEvent evt = new InputEvent(action, true);
            EventBus<InputEvent>.Publish(evt);
        }
    }
}
