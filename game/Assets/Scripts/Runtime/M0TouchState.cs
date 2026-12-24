// M0 触屏输入状态。
//
// 由 M0TouchSteerPad / M0TouchHoldButton（UGUI 控件）写入，M0Input 在读取键鼠的
// 同一帧把这里的值合并进去，RiderController 不需要知道输入来自键盘还是触屏。
//
// 本类刻意不依赖 UnityEngine，死区、合并规则都是纯 C#，方便按数值核对。
// 对应需求：手机 / 平板操作映射（左半屏水平摇杆转向、右下油门 / 刹车键）。
public static class M0TouchState
{
    /// <summary>油门，0..1（按住右下油门键时为 1）。</summary>
    public static float Throttle;

    /// <summary>刹车，0..1。</summary>
    public static float Brake;

    /// <summary>转向，-1 左满舵 .. +1 右满舵，由左半屏水平摇杆给出。</summary>
    public static float Steer;

    /// <summary>触屏控件是否已在当前场景创建。M0Hud 据此隐藏键盘操作提示。</summary>
    public static bool ControlsVisible;

    /// <summary>触控「店铺/交互」按钮排队的单次点击请求（由 M0Input.InteractPressed 消费）。</summary>
    public static bool InteractQueued;

    public static void RequestInteract()
    {
        InteractQueued = true;
    }

    public static bool ConsumeInteract()
    {
        bool v = InteractQueued;
        InteractQueued = false;
        return v;
    }

    /// <summary>控件被禁用 / 场景卸载时归零，避免“手指已离开但油门卡住”。</summary>
    public static void ResetInput()
    {
        Throttle = 0f;
        Brake = 0f;
        Steer = 0f;
        InteractQueued = false;
    }

    /// <summary>
    /// 油门 / 刹车是非负模拟量：键鼠是 0/1，触屏是 0..1，取较大者。
    /// 混合输入（例如平板接了键盘）同时存在时不会互相覆盖。
    /// </summary>
    public static float MergeNonNegative(float keyboard, float touch)
    {
        return keyboard >= touch ? keyboard : touch;
    }

    /// <summary>
    /// 转向是带符号量：取绝对值更大的一路，避免键盘与触屏给出反向值时相互抵消。
    /// </summary>
    public static float MergeSteer(float keyboard, float touch)
    {
        return System.Math.Abs(touch) > System.Math.Abs(keyboard) ? touch : keyboard;
    }

    /// <summary>
    /// 左半屏水平摇杆的水平位移（像素）映射为 -1..1 转向。
    /// deadzone 内回正；越过死区后把剩余行程重映射到 0..1，避免死区边缘出现跳变。
    /// </summary>
    /// <param name="deltaX">相对按下点的水平位移。</param>
    /// <param name="radius">推到满舵所需的水平行程（像素）。</param>
    /// <param name="deadzone">归一化死区比例，默认 0.12。</param>
    public static float HorizontalSteer(float deltaX, float radius, float deadzone = 0.12f)
    {
        if (radius <= 0.0001f) return 0f;

        float raw = deltaX / radius;
        if (raw > 1f) raw = 1f;
        else if (raw < -1f) raw = -1f;

        float abs = System.Math.Abs(raw);
        if (abs <= deadzone) return 0f;

        float mapped = (abs - deadzone) / (1f - deadzone);
        return raw < 0f ? -mapped : mapped;
    }
}

/// <summary>右下按住型按钮的种类。</summary>
public enum M0TouchHoldKind
{
    Throttle,
    Brake
}
