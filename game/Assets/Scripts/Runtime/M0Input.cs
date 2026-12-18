using UnityEngine;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem;
#endif

/// <summary>
/// M0 输入抽象（需求 5.1：键鼠与触控同等重要；工程基线要求最终切到新 Input System）。
///
/// 为什么单独抽一层：
/// 工程当前 Player Settings 的 activeInputHandler 是 0（只用旧 Input Manager），
/// 而 M0 基线要求切新 Input System。两种配置下写死的输入代码会有一边编译不过或运行时抛异常。
/// 这里用条件编译把差异挡在一层里，M0 期间无论开关怎么切都不用改玩法脚本。
///
/// 只覆盖 M0 Demo 实际用到的四个量：油门、刹车、转向、鼠标视角。
/// 触屏控件（M0TouchControls）写入 M0TouchState，在本类的 getter 里与键鼠合并，
/// 因此 RiderController / ChaseCamera 等玩法脚本仍只读本类。
/// M0 的输入目的是"能操控、参数可调"，不做设备热切换与重映射（M1 再说）。
/// </summary>
public static class M0Input
{
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
    // ---------- 新 Input System 独占模式 ----------
    private static Keyboard Kb
    {
        get { return Keyboard.current; }
    }

    private static Mouse Ms
    {
        get { return Mouse.current; }
    }

    /// <summary>油门：W / 上方向键，或触屏右下油门键（模拟量）。</summary>
    public static float Throttle
    {
        get
        {
            Keyboard kb = Kb;
            float keyboard = (kb != null && (kb.wKey.isPressed || kb.upArrowKey.isPressed)) ? 1f : 0f;
            return M0TouchState.MergeNonNegative(keyboard, M0TouchState.Throttle);
        }
    }

    /// <summary>刹车：S / 下方向键 / 空格，或触屏刹车键。</summary>
    public static float Brake
    {
        get
        {
            Keyboard kb = Kb;
            float keyboard = (kb != null &&
                (kb.sKey.isPressed || kb.downArrowKey.isPressed || kb.spaceKey.isPressed)) ? 1f : 0f;
            return M0TouchState.MergeNonNegative(keyboard, M0TouchState.Brake);
        }
    }

    /// <summary>转向：A/D 或左右方向键，或左半屏水平摇杆，-1 左满舵、+1 右满舵。</summary>
    public static float Steer
    {
        get
        {
            Keyboard kb = Kb;
            float keyboard = 0f;
            if (kb != null)
            {
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) keyboard -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) keyboard += 1f;
            }
            return M0TouchState.MergeSteer(keyboard, M0TouchState.Steer);
        }
    }

    /// <summary>鼠标右键按住时旋转视角。</summary>
    public static bool LookHeld
    {
        get
        {
            Mouse m = Ms;
            return m != null && m.rightButton.isPressed;
        }
    }

    /// <summary>
    /// 每帧鼠标位移。新系统给的是像素增量，旧系统给的是已乘过 sensitivity 的轴值，
    /// 这里统一压到接近同一量级（×0.05），避免切换输入系统后镜头灵敏度突变。
    /// </summary>
    public static Vector2 LookDelta
    {
        get
        {
            Mouse m = Ms;
            if (m == null) return Vector2.zero;
            return m.delta.ReadValue() * 0.05f;
        }
    }
#else
    // ---------- 旧 Input Manager 模式（工程当前配置） ----------
    // 直接读按键而不用 GetAxis，避免依赖 InputManager.asset 里是否配了对应的轴名。
    public static float Throttle
    {
        get
        {
            float keyboard = (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) ? 1f : 0f;
            return M0TouchState.MergeNonNegative(keyboard, M0TouchState.Throttle);
        }
    }

    public static float Brake
    {
        get
        {
            float keyboard = (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) || Input.GetKey(KeyCode.Space))
                ? 1f
                : 0f;
            return M0TouchState.MergeNonNegative(keyboard, M0TouchState.Brake);
        }
    }

    public static float Steer
    {
        get
        {
            float keyboard = 0f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) keyboard -= 1f;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) keyboard += 1f;
            return M0TouchState.MergeSteer(keyboard, M0TouchState.Steer);
        }
    }

    public static bool LookHeld
    {
        get { return Input.GetMouseButton(1); }
    }

    public static Vector2 LookDelta
    {
        get { return new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y")); }
    }
#endif

    /// <summary>是否有任何转向输入，供 HUD 与手感日志判断"脚本输入"与"人工输入"。</summary>
    public static bool AnyDriveInput
    {
        get { return Throttle > 0f || Brake > 0f || Steer != 0f; }
    }

    /// <summary>HUD 显示开关（F1）。同样走条件编译，避免切输入系统后 HUD 抛异常。</summary>
    public static bool HudTogglePressed
    {
        get
        {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            Keyboard kb = Keyboard.current;
            return kb != null && kb.f1Key.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.F1);
#endif
        }
    }

    /// <summary>喇叭（H 键，P5 音频层用）：按下当帧为 true。</summary>
    public static bool HornPressed
    {
        get
        {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            Keyboard kb = Keyboard.current;
            return kb != null && kb.hKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.H);
#endif
        }
    }

    /// <summary>全局静音开关（M）：语音/事件音/电机声一起静音，需求 10.4 可关闭。</summary>
    public static bool MuteTogglePressed
    {
        get
        {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            Keyboard kb = Keyboard.current;
            return kb != null && kb.mKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.M);
#endif
        }
    }
}
