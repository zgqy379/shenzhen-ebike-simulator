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
    /// <summary>P9：店铺菜单 / 见闻录 / 拍照模式打开时冻结驾驶输入（Interaction 每帧写入）。</summary>
    public static bool InputLocked;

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
            if (InputLocked) return 0f;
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
            if (InputLocked) return 0f;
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
            if (InputLocked) return 0f;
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
            if (InputLocked) return false;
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
            if (InputLocked) return Vector2.zero;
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
            if (InputLocked) return 0f;
            float keyboard = (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) ? 1f : 0f;
            return M0TouchState.MergeNonNegative(keyboard, M0TouchState.Throttle);
        }
    }

    public static float Brake
    {
        get
        {
            if (InputLocked) return 0f;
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
            if (InputLocked) return 0f;
            float keyboard = 0f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) keyboard -= 1f;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) keyboard += 1f;
            return M0TouchState.MergeSteer(keyboard, M0TouchState.Steer);
        }
    }

    public static bool LookHeld
    {
        get { return !InputLocked && Input.GetMouseButton(1); }
    }

    public static Vector2 LookDelta
    {
        get { return InputLocked ? Vector2.zero : new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y")); }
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

    // ---------- P9 城市交互与镜头按键（同样双输入系统兼容） ----------

    public static bool InteractPressed
    {
        get
        {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            Keyboard kb = Keyboard.current;
            return (kb != null && kb.eKey.wasPressedThisFrame) || M0TouchState.ConsumeInteract();
#else
            return Input.GetKeyDown(KeyCode.E) || M0TouchState.ConsumeInteract();
#endif
        }
    }

    public static bool PhotoTogglePressed
    {
        get
        {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            Keyboard kb = Keyboard.current;
            return kb != null && kb.pKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.P);
#endif
        }
    }

    public static bool ViewCyclePressed
    {
        get
        {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            Keyboard kb = Keyboard.current;
            return kb != null && kb.vKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.V);
#endif
        }
    }

    public static bool CinematicPressed
    {
        get
        {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            Keyboard kb = Keyboard.current;
            return kb != null && kb.cKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.C);
#endif
        }
    }

    public static bool JournalPressed
    {
        get
        {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            Keyboard kb = Keyboard.current;
            return kb != null && (kb.tabKey.wasPressedThisFrame || kb.jKey.wasPressedThisFrame);
#else
            return Input.GetKeyDown(KeyCode.Tab) || Input.GetKeyDown(KeyCode.J);
#endif
        }
    }

    public static bool ConfirmPressed
    {
        get
        {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            Keyboard kb = Keyboard.current;
            return kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame);
#else
            return Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
#endif
        }
    }

    public static bool CancelPressed
    {
        get
        {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            Keyboard kb = Keyboard.current;
            return kb != null && kb.escapeKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Escape);
#endif
        }
    }

    /// <summary>数字键 1–4，店铺菜单选项与事件分支选择用。</summary>
    public static bool NumberPressed(int n)
    {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
        Keyboard kb = Keyboard.current;
        if (kb == null) return false;
        switch (n)
        {
            case 1: return kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame;
            case 2: return kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame;
            case 3: return kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame;
            case 4: return kb.digit4Key.wasPressedThisFrame || kb.numpad4Key.wasPressedThisFrame;
            default: return false;
        }
#else
        switch (n)
        {
            case 1: return Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1);
            case 2: return Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2);
            case 3: return Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3);
            case 4: return Input.GetKeyDown(KeyCode.Alpha4) || Input.GetKeyDown(KeyCode.Keypad4);
            default: return false;
        }
#endif
    }

    /// <summary>换电快捷键 B（店内换电柜），不受 InputLocked 影响以便在店铺弹层中使用。</summary>
    public static bool BatterySwapPressed
    {
        get
        {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            return Keyboard.current != null && Keyboard.current.bKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.B);
#endif
        }
    }

    /// <summary>拍照模式环绕：A/左 为 -1，D/右 为 +1；不受 InputLocked 影响。</summary>
    public static float RawPhotoOrbit
    {
        get
        {
            float v = 0f;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) v -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) v += 1f;
            }
#else
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) v -= 1f;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) v += 1f;
#endif
            return v;
        }
    }

    /// <summary>拍照模式缩放：W/上 拉近 +1，S/下 拉远 -1；不受 InputLocked 影响。</summary>
    public static float RawPhotoZoom
    {
        get
        {
            float v = 0f;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) v += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) v -= 1f;
            }
#else
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) v += 1f;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) v -= 1f;
#endif
            return v;
        }
    }

    /// <summary>拍照模式左键拖动（鼠标位移，不受 InputLocked 影响）。</summary>
    public static bool RawMouseDrag(out Vector2 delta)
    {
        delta = Vector2.zero;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
        Mouse m = Mouse.current;
        if (m == null || !m.leftButton.isPressed) return false;
        delta = m.delta.ReadValue() * 0.05f;
        return true;
#else
        if (!Input.GetMouseButton(0)) return false;
        delta = new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"));
        return true;
#endif
    }
}
