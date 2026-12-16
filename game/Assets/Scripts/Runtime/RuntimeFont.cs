using UnityEngine;

/// <summary>
/// 运行时 UI 字体统一入口。WebGL 没有系统字体回退，必须随包携带 CJK 字体，
/// 否则 uGUI / OnGUI 里所有中文都会变成空白（2026-12-16 浏览器实测发现）。
/// 字体为 Noto Sans SC Regular 的子集（OFL 1.1），放在 Resources/Fonts/ 下，按项目当前用字生成。
/// </summary>
public static class RuntimeFont
{
    public const string ResourcePath = "Fonts/NotoSansSC-Regular";

    private static Font _cached;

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
}