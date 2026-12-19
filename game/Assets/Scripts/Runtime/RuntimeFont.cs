using UnityEngine;

/// <summary>
/// 运行时 UI 字体统一入口。WebGL 没有系统字体回退，必须随包携带 CJK 字体，
/// 否则 uGUI / OnGUI 里所有中文都会变成空白（2026-12-16 浏览器实测发现）。
/// 字体为 Noto Sans SC Regular 的子集（OFL 1.1），放在 Resources/Fonts/ 下，按项目当前用字生成。
///
/// P9 起补两套正式显示字体（2026-12-19，用户拍板：简体版显示字体维持得意黑，数字单独用 Barlow）：
///   - GetDisplay()：得意黑 Smiley Sans（OFL 1.1）；
///   - GetDigits()：Barlow SemiBold（OFL 1.1）。
/// 旧调用方继续走 Get()（Noto Sans SC 子集），不破坏 M0 HUD / TextMesh / 历史探针。
/// </summary>
public static class RuntimeFont
{
    public const string ResourcePath = "Fonts/NotoSansSC-Regular";
    public const string DisplayResourcePath = "Fonts/SmileySans-Oblique";
    public const string DigitsResourcePath = "Fonts/Barlow-SemiBold";

    private static Font _cached;
    private static Font _display;
    private static Font _digits;

    public static Font Get()
    {
        if (_cached != null) return _cached;

        // 1) 随包 CJK 字体（Windows / WebGL / 移动端一致，WebGL 唯一可用来源）。
        _cached = Resources.Load<Font>(ResourcePath);

        // 2) 编辑器或未打包字体时退回系统 CJK 字体。
        if (_cached == null)
        {
            _cached = Font.CreateDynamicFontFromOSFont(
                new[] { "Microsoft YaHei", "Noto Sans CJK SC", "Noto Sans SC", "Droid Sans Fallback", "PingFang SC", "Arial" }, 16);
        }

        // 3) 最后退回引擎内置字体（西文可见，中文在 WebGL 下会缺字）。
        if (_cached == null) _cached = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (_cached == null) _cached = Resources.GetBuiltinResource<Font>("Arial.ttf");
        return _cached;
    }

    /// <summary>P9 正式显示字体：得意黑（简体版整包口径）。取不到时回退旧字体。</summary>
    public static Font GetDisplay()
    {
        if (_display != null) return _display;
        _display = Resources.Load<Font>(DisplayResourcePath);
        if (_display == null) _display = Get();
        return _display;
    }

    /// <summary>P9 仪表数字字体：Barlow SemiBold。取不到时回退旧字体。</summary>
    public static Font GetDigits()
    {
        if (_digits != null) return _digits;
        _digits = Resources.Load<Font>(DigitsResourcePath);
        if (_digits == null) _digits = Get();
        return _digits;
    }
}