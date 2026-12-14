using System;
using UnityEngine;

namespace SZDQ.Input
{
    /// <summary>
    /// 键盘输入源（默认实现）。
    ///
    /// 键位约定沿用 M0（HUD 底部提示写的就是这套）：
    ///   W 加速 / S 或空格 刹车 / A D 转向 / F1 切换 HUD。
    ///
    /// 这里的按键表刻意做成**可替换的**：换手柄或触屏时换实现即可，
    /// 玩法层只认 <see cref="IInputSource"/>。
    /// </summary>
    public sealed class KeyboardInputSource : IInputSource
    {
        private readonly string _accelerateKey;
        private readonly string _brakeKey;
        private readonly string _leftKey;
        private readonly string _rightKey;
        private readonly string _toggleHudKey;

        public KeyboardInputSource(
            string accelerateKey = "W",
            string brakeKey = "S",
            string leftKey = "A",
            string rightKey = "D",
            string toggleHudKey = "F1")
        {
            _accelerateKey = accelerateKey;
            _brakeKey = brakeKey;
            _leftKey = leftKey;
            _rightKey = rightKey;
            _toggleHudKey = toggleHudKey;
        }

        public float GetAxis(string axisName)
        {
            if (string.IsNullOrEmpty(axisName)) return 0f;
            if (axisName == "Horizontal") return GetMove().x;
            if (axisName == "Vertical") return GetMove().y;
            return 0f;
        }

        public Vector2 GetMove()
        {
            float steer = 0f;
            if (IsDownKey(_leftKey)) steer -= 1f;
            if (IsDownKey(_rightKey)) steer += 1f;

            float throttle = 0f;
            if (IsDownKey(_accelerateKey)) throttle = 1f;

            return new Vector2(steer, throttle);
        }

        public bool WasPressed(InputAction action)
        {
            string key = KeyOf(action);
            if (string.IsNullOrEmpty(key)) return false;
            return KeyDown(key);
        }

        public bool IsDown(InputAction action)
        {
            string key = KeyOf(action);
            if (string.IsNullOrEmpty(key)) return false;
            return IsDownKey(key);
        }

        /// <summary>刹车键有两个（S 与 空格），所以这里单独处理。</summary>
        public bool IsBrakeDown()
        {
            return IsDownKey(_brakeKey) || IsDownKey("Space");
        }

        private string KeyOf(InputAction action)
        {
            switch (action)
            {
                case InputAction.Accelerate: return _accelerateKey;
                case InputAction.Brake: return _brakeKey;
                case InputAction.SteerLeft: return _leftKey;
                case InputAction.SteerRight: return _rightKey;
                case InputAction.ToggleHud: return _toggleHudKey;
                default: return null;
            }
        }

        private static bool IsDownKey(string key)
        {
            KeyCode code = ParseKey(key);
            return code != KeyCode.None && UnityEngine.Input.GetKey(code);
        }

        private static bool KeyDown(string key)
        {
            KeyCode code = ParseKey(key);
            return code != KeyCode.None && UnityEngine.Input.GetKeyDown(code);
        }

        /// <summary>键名 → KeyCode（认不出来返回 None，不抛异常）。</summary>
        public static KeyCode ParseKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return KeyCode.None;
            try
            {
                return (KeyCode)Enum.Parse(typeof(KeyCode), key, true);
            }
            catch (Exception)
            {
                return KeyCode.None;
            }
        }
    }
}
