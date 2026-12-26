using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

/// <summary>
/// P9 正式 HUD「收工 · 路牌与仪表」（Windows，OnGUI 玻璃拟态面板；字体：得意黑 + Barlow）：
///   - 左上路线卡（车公庙 → 白石洲、路名、进度/剩余）、顶部时钟天气、右上状态 chips；
///   - 左下速度环形仪表 + 电量/限速/里程（数字 Barlow）；右下键位提示；
///   - 底部街边店铺提示 / Toast / 电影镜头标；
///   - 店铺选择弹层（鼠标可点、数字键 1–4 可选）、拍照取景叠层（三分线 + 四角 + 快门计数）、
///       见闻录弹层（条目 / 统计 / SZDQ1 存档码复制与导入）、收工结算卡。
/// 纯 IMGUI 只在 CityModeDirector.Active 时由 CityHud 绘制；M0Hud 在城市模式自动让位。
/// </summary>
[DefaultExecutionOrder(176)]
public sealed class CityHud : MonoBehaviour
{
    // 语义色取自 UI设计/04-design-system.md 与 11-ride-hud-prototype-v0.1.html 深色主题
    private static readonly Color Ink = new Color(0.91f, 0.93f, 0.94f, 1f);       // #E8ECEF
    private static readonly Color Muted = new Color(0.60f, 0.64f, 0.68f, 1f);     // #9AA4AE
    private static readonly Color Teal = new Color(0.18f, 0.77f, 0.71f, 1f);      // #2EC4B6
    private static readonly Color TealDeep = new Color(0.02f, 0.14f, 0.12f, 1f);  // #06231F
    private static readonly Color Amber = new Color(1.00f, 0.69f, 0.13f, 1f);     // #FFB020
    private static readonly Color Good = new Color(0.37f, 0.83f, 0.55f, 1f);      // #5FD38D
    private static readonly Color Bad = new Color(1.00f, 0.35f, 0.35f, 1f);       // #FF5A5A
    private static readonly Color Warm = new Color(1.00f, 0.54f, 0.24f, 1f);      // #FF8A3D
    private static readonly Color GlassFill = new Color(0.055f, 0.067f, 0.078f, 0.92f);
    private static readonly Color GlassLine = new Color(1f, 1f, 1f, 0.16f);

    public bool FontsReady { get; private set; }
    public string FontsDetail { get; private set; } = "not-ready";
    public int PanelCount { get; private set; }

    public string SummaryText
    {
        get
        {
            CityInteractionDirector it = CityInteractionDirector.Instance;
            if (it == null) return "";
            return string.Join(" | ", new[]
            {
                "收工 · 路牌与仪表", "车公庙 → 白石洲", "km/h", "电量", "钱包", "心态", "见闻", "拍照", "手机", "存档码", "SZDQ1"
            });
        }
    }

    // 探针自检：不需要 OnGUI/GUI.skin 即可核对字体、布局与文案（批处理模式也可调用）。
    public bool SelfCheck(out string detail)
    {
        EnsureAssets();
        bool l1 = ValidateLayout(1280, 720, out string d1);
        bool l2 = ValidateLayout(1024, 700, out string d2);
        bool l3 = ValidateLayout(1600, 900, out string d3);
        string sum = SummaryText;
        bool sumOk = sum.Contains("收工") && sum.Contains("车公庙") && sum.Contains("白石洲") && sum.Contains("SZDQ1");
        detail = "fonts=" + FontsDetail + "; 1280x720=" + (l1 ? "ok" : "bad") + "; 1024x700=" + (l2 ? "ok" : "bad")
            + "; 1600x900=" + (l3 ? "ok" : "bad") + "; summaryOk=" + sumOk + "; " + d1;
        return FontsReady && l1 && l2 && l3 && sumOk;
    }

    private M0Hud _legacyHud;
    private float _scale;
    private bool _stylesReady;

    private Texture2D _whiteTex;
    private Texture2D _roundTex;
    private Texture2D _circleTex;
    private Font _displayFont;
    private Font _digitsFont;

    // 字体样式（按 scale 重建）
    private GUIStyle _overline, _title, _subtitle, _body, _bodyMuted, _small, _smallMuted;
    private GUIStyle _digitBig, _digitMid, _digitSmall, _digitTiny, _digitRight;
    private GUIStyle _chipLabel, _chipValue, _chipValueCjk;
    private GUIStyle _callout, _toast, _button, _buttonPrimary, _modalTitle, _optionTitle, _optionDesc;
    private GUIStyle _journalCode, _inputStyle, _centerBody, _centerTitle, _centerMuted, _centerAccent;
    private GUIStyle _wrapBody, _wrapSmall, _finishSubWrap;

    private bool _importOpen;
    private string _importText = "";
    private int _phoneTab = 2; // 0 导航 1 消息 2 见闻·存档

    public const int PhoneTabCount = 3;
    public int PhoneTab { get { return _phoneTab; } }

    public void SetPhoneTab(int tab)
    {
        int m = ((tab % PhoneTabCount) + PhoneTabCount) % PhoneTabCount;
        _phoneTab = m;
    }

    private void Start()
    {
        _legacyHud = FindObjectOfType<M0Hud>();
    }

    private void OnDestroy()
    {
        if (_whiteTex != null) Destroy(_whiteTex);
        if (_roundTex != null) Destroy(_roundTex);
        if (_circleTex != null) Destroy(_circleTex);
    }

    private void EnsureAssets()
    {
        if (_whiteTex == null)
        {
            _whiteTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            _whiteTex.SetPixel(0, 0, Color.white);
            _whiteTex.Apply();
            _whiteTex.hideFlags = HideFlags.HideAndDontSave;
        }
        if (_roundTex == null) _roundTex = MakeRoundTex(64, 20);
        if (_circleTex == null) _circleTex = MakeCircleTex(64);

        if (_displayFont == null) _displayFont = RuntimeFont.GetDisplay();
        if (_digitsFont == null) _digitsFont = RuntimeFont.GetDigits();
        bool dispOk = _displayFont != null && (_displayFont.name.IndexOf("Smiley", StringComparison.OrdinalIgnoreCase) >= 0
            || _displayFont.name.IndexOf("得意", StringComparison.OrdinalIgnoreCase) >= 0);
        bool digOk = _digitsFont != null && _digitsFont.name.IndexOf("Barlow", StringComparison.OrdinalIgnoreCase) >= 0;
        FontsReady = dispOk && digOk;
        FontsDetail = (_displayFont != null ? _displayFont.name : "null") + " + " + (_digitsFont != null ? _digitsFont.name : "null");
    }

    private static Texture2D MakeRoundTex(int size, float radius)
    {
        Texture2D t = new Texture2D(size, size, TextureFormat.RGBA32, false);
        t.name = "CityHudRound";
        t.filterMode = FilterMode.Bilinear;
        t.wrapMode = TextureWrapMode.Clamp;
        Color32[] px = new Color32[size * size];
        float half = size * 0.5f;
        float r = Mathf.Min(radius, half);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float cx = Mathf.Abs(x + 0.5f - half) - (half - r);
                float cy = Mathf.Abs(y + 0.5f - half) - (half - r);
                float ox = Mathf.Max(cx, 0f), oy = Mathf.Max(cy, 0f);
                float dist = Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(cx, cy), 0f) - r;
                float a = Mathf.Clamp01(0.5f - dist);
                px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
        }
        t.SetPixels32(px);
        t.Apply(false, false);
        t.hideFlags = HideFlags.HideAndDontSave;
        return t;
    }

    private static Texture2D MakeCircleTex(int size)
    {
        Texture2D t = new Texture2D(size, size, TextureFormat.RGBA32, false);
        t.name = "CityHudCircle";
        t.filterMode = FilterMode.Bilinear;
        t.wrapMode = TextureWrapMode.Clamp;
        Color32[] px = new Color32[size * size];
        float half = size * 0.5f;
        float r = half - 1f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x + 0.5f - half, dy = y + 0.5f - half;
                float a = Mathf.Clamp01(r - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
        }
        t.SetPixels32(px);
        t.Apply(false, false);
        t.hideFlags = HideFlags.HideAndDontSave;
        return t;
    }

    private static float ScaleFor(int w, int h)
    {
        float s = Mathf.Min(w / 1280f, h / 720f);
        return Mathf.Clamp(s, 0.72f, 1.85f);
    }

    // ------------------------------------------------------------
    // 布局（也供探针做纯数学自检）
    // ------------------------------------------------------------

    public static Rect RouteRect(float w, float h, float s) { return new Rect(18f * s, 18f * s, 348f * s, 104f * s); }
    public static Rect ClockRect(float w, float h, float s) { return new Rect(w * 0.5f - 132f * s, 18f * s, 264f * s, 38f * s); }
    public static Rect ChipsRect(float w, float h, float s) { return new Rect(w - 18f * s - 430f * s, 18f * s, 430f * s, 42f * s); }
    public static Rect ClusterRect(float w, float h, float s)
    {
        if (IsTouchLayoutForMath() && w < h) return new Rect(14f * s, h - 14f * s - 108f * s, 112f * s, 108f * s);
        return new Rect(18f * s, h - 18f * s - 156f * s, 336f * s, 156f * s);
    }
    public static Rect KeysRect(float w, float h, float s) { return new Rect(w - 18f * s - 266f * s, h - 18f * s - 76f * s, 266f * s, 76f * s); }
    public static Rect CalloutRect(float w, float h, float s)
    {
        if (IsTouchLayoutForMath())
        {
            float cwT = Mathf.Min(380f * s, w * 0.54f);
            return new Rect(w * 0.5f - cwT * 0.5f, 182f * s, cwT, 36f * s);
        }
        // PC 非触屏：放在车尾后轮下方的底部安全条，不横穿车体与轮胎
        return new Rect(w * 0.5f - 175f * s, h - 104f * s, 350f * s, 38f * s);
    }
    // 领航开关统一放顶部中央时钟正下方，远离右下油门/刹车与下方所有弹层按钮；窄竖屏放右侧空带。
    public static Rect AutoPilotRect(float w, float h, float s)
    {
        float topSafeY = Mathf.Max(RouteRect(w, h, s).yMax, ChipsRect(w, h, s).yMax) + 8f * s;
        return (w >= 760f * s) ? new Rect(w * 0.5f - 96f * s, 64f * s, 192f * s, 32f * s)
            : new Rect(w - 18f * s - 156f * s, topSafeY, 156f * s, 32f * s);
    }
    public static Rect GetAutoPilotGuiRect(int w, int h) { return AutoPilotRect(w, h, ScaleFor(w, h)); }
    public static string FormatRectGui(Rect r)
    {
        return "(" + Mathf.RoundToInt(r.xMin) + "," + Mathf.RoundToInt(r.yMin) + "," + Mathf.RoundToInt(r.xMax) + "," + Mathf.RoundToInt(r.yMax) + ")";
    }
    public static Rect LastShopPanelRect;
    public static float LastShopContentBottomY;
    public static Rect LastEventPanelRect;
    public static int LastEventExpectedCount;
    public static int LastEventOptionRowsDrawn;
    public static bool LastShopTouchMode;
    public static bool LastKeysCardDrawn;

    // 事件卡内行高与外框高度共用同一套公式：保证 1..4 个选项全部画出，绝不因 break 保护静默丢选项。
    public static float EventRowHeight(float w, float h, float s, int n)
    {
        float routeBottom = RouteRect(w, h, s).yMax;
        float clusterTop = ClusterRect(w, h, s).yMin;
        float availH = Mathf.Max(220f * s, (clusterTop - routeBottom) - 16f * s);
        float maxRowH = (availH / s - 142f - 10f * Mathf.Max(0, n - 1) - 60f) / Mathf.Max(1, n);
        return Mathf.Max(40f, Mathf.Min(62f, maxRowH));
    }

    public static Rect EventPanelRect(float w, float h, float s, int n)
    {
        float rowHBase = EventRowHeight(w, h, s, n);
        float routeBottom = RouteRect(w, h, s).yMax;
        float ph = (142f + n * rowHBase + 10f * Mathf.Max(0, n - 1) + 60f) * s;
        float pw = Mathf.Clamp(w * 0.33f, 260f * s, 396f * s);
        return new Rect(18f * s, routeBottom + 8f * s, Mathf.Min(pw, w - 36f * s), ph);
    }

    public static bool ValidateLayout(int w, int h, out string detail)
    {
        float s = ScaleFor(w, h);
        Rect[] rects =
        {
            RouteRect(w, h, s), ClockRect(w, h, s), ChipsRect(w, h, s),
            ClusterRect(w, h, s), KeysRect(w, h, s), CalloutRect(w, h, s)
        };
        string[] names = { "route", "clock", "chips", "cluster", "keys", "callout" };
        bool ok = true;
        List<string> parts = new List<string>();
        for (int i = 0; i < rects.Length; i++)
        {
            Rect r = rects[i];
            bool inside = r.xMin >= 0f && r.yMin >= 0f && r.xMax <= w + 0.01f && r.yMax <= h + 0.01f
                && r.width > 40f && r.height > 20f;
            if (!inside) ok = false;
            parts.Add(names[i] + "=" + F(r.x) + "," + F(r.y) + "," + F(r.width) + "," + F(r.height) + (inside ? "" : "!" ));
        }
        // 顶部三块互不重叠；领航开关与时钟/路线卡/状态胶囊互不重叠；底部仪表与键位互不重叠
        Rect ap = AutoPilotRect(w, h, s);
        if (RouteRect(w, h, s).Overlaps(ClockRect(w, h, s))) ok = false;
        if (ClockRect(w, h, s).Overlaps(ChipsRect(w, h, s))) ok = false;
        if (ap.Overlaps(RouteRect(w, h, s)) || ap.Overlaps(ClockRect(w, h, s)) || ap.Overlaps(ChipsRect(w, h, s))) ok = false;
        if (!IsTouchLayoutForMath() && ClusterRect(w, h, s).Overlaps(KeysRect(w, h, s))) ok = false;
        detail = "scale=" + F(s) + " " + string.Join(" ", parts.ToArray());
        return ok;
    }

    private static bool IsTouchLayoutForMath() { return M0TouchControls.IsTouchModeForUi(); }
    private GUIStyle _badgeDigit, _badgeCjk, _centerDigitTiny, _centerDigitBig;

    private void EnsureExtraCenterStyles()
    {
        if (_badgeDigit == null) { _badgeDigit = new GUIStyle(_digitSmall); _badgeDigit.alignment = TextAnchor.MiddleCenter; }
        if (_badgeCjk == null) { _badgeCjk = new GUIStyle(_small); _badgeCjk.alignment = TextAnchor.MiddleCenter; }
        if (_centerDigitTiny == null) { _centerDigitTiny = new GUIStyle(_digitTiny); _centerDigitTiny.alignment = TextAnchor.MiddleCenter; }
        if (_centerDigitBig == null) { _centerDigitBig = new GUIStyle(_digitBig); _centerDigitBig.alignment = TextAnchor.MiddleCenter; }
    }

    private static string F(float v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }

    // ------------------------------------------------------------
    // 样式
    // ------------------------------------------------------------

    private int S(float basePx)
    {
        return Mathf.Max(8, Mathf.RoundToInt(basePx * _scale));
    }

    private GUIStyle MakeStyle(Font f, float px, Color c, TextAnchor a, bool wrap = false)
    {
        GUIStyle st = new GUIStyle();
        st.font = f;
        st.fontSize = S(px);
        st.normal.textColor = c;
        st.alignment = a;
        st.wordWrap = wrap;
        st.richText = false;
        st.clipping = TextClipping.Clip;
        st.padding = new RectOffset(0, 0, 0, 0);
        st.margin = new RectOffset(0, 0, 0, 0);
        st.contentOffset = Vector2.zero;
        return st;
    }

    private void EnsureStyles()
    {
        EnsureAssets();
        float s = ScaleFor(Screen.width, Screen.height);
        if (_stylesReady && Mathf.Abs(s - _scale) < 0.001f) return;
        _scale = s;
        _stylesReady = true;

        Font d = _displayFont;
        Font n = _digitsFont;
        _overline = MakeStyle(d, 12f, Muted, TextAnchor.MiddleLeft);
        _title = MakeStyle(d, 26f, Ink, TextAnchor.MiddleLeft);
        _subtitle = MakeStyle(d, 15f, Ink, TextAnchor.MiddleLeft);
        _body = MakeStyle(d, 16f, Ink, TextAnchor.MiddleLeft);
        _bodyMuted = MakeStyle(d, 14f, Muted, TextAnchor.MiddleLeft);
        _small = MakeStyle(d, 13f, Ink, TextAnchor.MiddleLeft);
        _smallMuted = MakeStyle(d, 12f, Muted, TextAnchor.MiddleLeft);
        _digitBig = MakeStyle(n, 46f, Ink, TextAnchor.MiddleCenter);
        _digitMid = MakeStyle(n, 28f, Ink, TextAnchor.MiddleLeft);
        _digitSmall = MakeStyle(n, 16f, Ink, TextAnchor.MiddleLeft);
        _digitTiny = MakeStyle(n, 13f, Ink, TextAnchor.MiddleLeft);
        _digitRight = MakeStyle(n, 13f, Muted, TextAnchor.MiddleRight);
        _chipLabel = MakeStyle(d, 13f, Muted, TextAnchor.MiddleLeft);
        _chipValue = MakeStyle(n, 16f, Ink, TextAnchor.MiddleRight);
        _chipValueCjk = MakeStyle(d, 15f, Ink, TextAnchor.MiddleRight);
        _callout = MakeStyle(d, 18f, Ink, TextAnchor.MiddleCenter);
        _toast = MakeStyle(d, 15f, Ink, TextAnchor.MiddleCenter);
        _button = MakeStyle(d, 15f, Ink, TextAnchor.MiddleCenter);
        _buttonPrimary = MakeStyle(d, 15f, TealDeep, TextAnchor.MiddleCenter);
        _modalTitle = MakeStyle(d, 30f, Ink, TextAnchor.MiddleLeft);
        _optionTitle = MakeStyle(d, 20f, Ink, TextAnchor.MiddleLeft);
        _optionDesc = MakeStyle(d, 13f, Muted, TextAnchor.MiddleLeft);
        _journalCode = MakeStyle(n, 12f, new Color(0.74f, 0.90f, 0.92f, 1f), TextAnchor.UpperLeft, true);
        _centerAccent = MakeStyle(d, 18f, Amber, TextAnchor.MiddleCenter);
        _inputStyle = new GUIStyle(GUI.skin.textField);
        _inputStyle.font = n;
        _inputStyle.fontSize = S(13f);
        _inputStyle.normal.textColor = Ink;
        _inputStyle.focused.textColor = Ink;
        _inputStyle.hover.textColor = Ink;
        _inputStyle.alignment = TextAnchor.MiddleLeft;
        _inputStyle.padding = new RectOffset(S(10f), S(10f), S(6f), S(6f));
        _centerBody = MakeStyle(d, 16f, Ink, TextAnchor.MiddleCenter, true);
        _centerTitle = MakeStyle(d, 36f, Ink, TextAnchor.MiddleCenter);
        _centerMuted = MakeStyle(d, 14f, Muted, TextAnchor.MiddleCenter);
        _wrapBody = MakeStyle(d, 14f, Ink, TextAnchor.UpperLeft, true);
        _wrapSmall = MakeStyle(d, 12f, Muted, TextAnchor.UpperLeft, true);
        _finishSubWrap = MakeStyle(d, 12f, Muted, TextAnchor.MiddleCenter, true);
    }

    // ------------------------------------------------------------
    // 绘制原语
    // ------------------------------------------------------------

    private void DrawRounded(Rect r, Color fill, Color border, float radius)
    {
        if (border.a > 0.001f)
        {
            Draw9(r, border);
            float inset = Mathf.Max(1f, _scale);
            Rect inner = new Rect(r.x + inset, r.y + inset, Mathf.Max(1f, r.width - inset * 2f), Mathf.Max(1f, r.height - inset * 2f));
            Draw9(inner, fill);
        }
        else
        {
            Draw9(r, fill);
        }
    }

    private void Draw9(Rect r, Color col)
    {
        if (r.width <= 0f || r.height <= 0f || _roundTex == null) return;
        Color prev = GUI.color;
        GUI.color = col;
        const float m = 20f / 64f;
        float b = Mathf.Min(Mathf.Min(r.width, r.height) * 0.5f, Mathf.Min(r.height * 0.5f, 24f * _scale));
        b = Mathf.Min(b, 30f * _scale);
        float[] xs = { r.x, r.x + b, r.xMax - b, r.xMax };
        float[] ys = { r.y, r.y + b, r.yMax - b, r.yMax };
        float[] us = { 0f, m, 1f - m, 1f };
        // texture v=1 is top in Unity UV; GUI texture coords origin bottom-left? GUI.DrawTextureWithTexCoords uses bottom-left UV.
        // Our texture is symmetric, so slice mapping top/bottom is visually identical.
        for (int iy = 0; iy < 3; iy++)
        {
            float dy0 = ys[iy], dy1 = ys[iy + 1];
            float v0 = us[2 - iy], v1 = us[3 - iy];
            if (dy1 <= dy0) continue;
            for (int ix = 0; ix < 3; ix++)
            {
                float dx0 = xs[ix], dx1 = xs[ix + 1];
                if (dx1 <= dx0) continue;
                Rect dst = new Rect(dx0, dy0, dx1 - dx0, dy1 - dy0);
                Rect uv = new Rect(us[ix], v0, us[ix + 1] - us[ix], v1 - v0);
                GUI.DrawTextureWithTexCoords(dst, _roundTex, uv, true);
            }
        }
        GUI.color = prev;
    }

    private void DrawRect(Rect r, Color c)
    {
        Color prev = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, _whiteTex);
        GUI.color = prev;
    }

    private void DrawCircle(Vector2 center, float radius, Color c)
    {
        Color prev = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(new Rect(center.x - radius, center.y - radius, radius * 2f, radius * 2f), _circleTex);
        GUI.color = prev;
    }

    private void DrawArc(Vector2 center, float radius, float thickness, float startDeg, float sweepDeg, float frac, Color color)
    {
        int n = Mathf.Max(12, Mathf.RoundToInt(Mathf.Abs(sweepDeg) / 6f));
        float segLen = radius * Mathf.Deg2Rad * Mathf.Abs(sweepDeg) / n * 1.55f;
        int count = Mathf.Clamp(Mathf.RoundToInt(n * Mathf.Clamp01(frac)), 0, n);
        Color prev = GUI.color;
        GUI.color = color;
        for (int i = 0; i < count; i++)
        {
            float a = startDeg + sweepDeg * (i + 0.5f) / n;
            float rad = a * Mathf.Deg2Rad;
            Vector2 p = center + new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * radius;
            Matrix4x4 old = GUI.matrix;
            GUIUtility.RotateAroundPivot(a, p);
            GUI.DrawTexture(new Rect(p.x - thickness * 0.5f, p.y - segLen * 0.5f, thickness, segLen), _whiteTex);
            GUI.matrix = old;
        }
        GUI.color = prev;
    }

    private void Label(Rect r, string text, GUIStyle st)
    {
        if (text == null) return;
        GUI.Label(r, text, st);
    }

    private void LabelColored(Rect r, string text, GUIStyle st, Color c)
    {
        if (text == null) return;
        Color prev = st.normal.textColor;
        st.normal.textColor = c;
        GUI.Label(r, text, st);
        st.normal.textColor = prev;
    }

    // IMGUI 的 Label 不会自动截断：按目标字体实测宽度，超出就逐字裁剪并加省略号。
    private static string FitText(GUIStyle st, string text, float maxWidth)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (st.CalcSize(new GUIContent(text)).x <= maxWidth) return text;
        for (int n = text.Length - 1; n >= 1; n--)
        {
            string s = text.Substring(0, n) + "…";
            if (st.CalcSize(new GUIContent(s)).x <= maxWidth) return s;
        }
        return "…";
    }

    private bool Button(Rect r, string text, bool primary)
    {
        bool hover = r.Contains(Event.current.mousePosition);
        if (primary)
        {
            DrawRounded(r, hover ? new Color(0.26f, 0.86f, 0.80f, 1f) : Teal, new Color(1f, 1f, 1f, 0.18f), Mathf.Min(_scale * 10f, r.height * 0.5f));
        }
        else
        {
            DrawRounded(r, hover ? new Color(1f, 1f, 1f, 0.13f) : new Color(1f, 1f, 1f, 0.06f), GlassLine, Mathf.Min(_scale * 10f, r.height * 0.5f));
        }
        Label(r, text, primary ? _buttonPrimary : _button);
        bool prevEnabled = GUI.enabled;
        GUI.enabled = true;
        bool clicked = GUI.Button(r, GUIContent.none, GUIStyle.none);
        GUI.enabled = prevEnabled;
        return clicked;
    }

    private void DrawGlass(Rect r, float radius, float fillAlpha = -1f)
    {
        Color fill = fillAlpha > 0f ? new Color(GlassFill.r, GlassFill.g, GlassFill.b, fillAlpha) : GlassFill;
        DrawRounded(new Rect(r.x + 2f * _scale, r.y + 3f * _scale, r.width, r.height), new Color(0f, 0f, 0f, 0.26f), new Color(0f, 0f, 0f, 0f), radius);
        DrawRounded(r, fill, GlassLine, radius);
        // 顶部高光细线
        DrawRect(new Rect(r.x + radius, r.y + Mathf.Max(1f, _scale), r.width - radius * 2f, Mathf.Max(1f, _scale)), new Color(1f, 1f, 1f, 0.09f));
        PanelCount++;
    }

    private void DrawScrim(float alpha)
    {
        DrawRect(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0.02f, 0.025f, 0.03f, alpha));
    }

    // ------------------------------------------------------------
    // OnGUI
    // ------------------------------------------------------------

    /// <summary>最近一次绘制的微应对按钮屏幕像素中心（左上角原点），供包内 UI 输入取证脚本定位真实按钮。</summary>
    public static int LastMicroButtonCount;
    public static readonly Vector2[] LastMicroButtonCenters = new Vector2[3];
    public static bool LastMicroTouchMode;
    public static Rect MicroBannerRect(float w, float h, float s, bool touch)
    {
        if (touch)
        {
            float mw = w < h ? (w - 36f * s) : Mathf.Min(340f * s, w * 0.30f);
            float my = w < h ? 226f * s : 182f * s;
            return new Rect(18f * s, my, mw, 156f * s);
        }
        float pw0 = Mathf.Min(w - 80f * s, 680f * s);
        return new Rect(w * 0.5f - pw0 * 0.5f, (h - 260f * s) - 172f * s, pw0, 172f * s);
    }
    public static readonly Vector2[] LastChoiceButtonCenters = new Vector2[4];
    public static int LastChoiceButtonCount;

    private void OnGUI()
    {
        CityModeDirector city = CityModeDirector.Instance;
        CityInteractionDirector it = CityInteractionDirector.Instance;
        if (city == null || !city.Active || it == null || !it.Initialized) return;
        if (_legacyHud == null) _legacyHud = FindObjectOfType<M0Hud>();
        if (_legacyHud != null && !_legacyHud.visible) return;
        if (it.IsCapturingPhoto) return;

        EnsureStyles();
        EnsureExtraCenterStyles();
        float w = Screen.width, h = Screen.height, s = _scale;
        PanelCount = 0;

        if (it.PhotoMode)
        {
            DrawPhotoOverlay(it, w, h, s);
            return;
        }

        DrawFullHud(city, it, w, h, s);

        CityMainlineDirector ml = city.Mainline != null ? city.Mainline : CityMainlineDirector.Instance;
        if (it.EncounterModalOpen && ml != null && ml.Session != null && ml.Session.ChoiceModalOpen)
        {
            DrawEventModal(ml, w, h, s);
        }
        else if (it.ShopOpen && it.ActiveShop != null)
        {
            DrawShopModal(it, w, h, s);
        }
        else if (it.JournalOpen)
        {
            DrawPhoneModal(it, w, h, s);
        }
        else if (it.RideComplete)
        {
            DrawFinishCard(it, w, h, s);
        }
        else if (!it.IsModalOpen && ml != null && ml.Session != null && ml.Session.AutoBannerOpen)
        {
            DrawAutoBanner(ml, w, h, s);
        }

        if (!it.IsModalOpen && !it.RideComplete && !GameMenuController.IsCityPaused
            && !(it.CameraRig != null && it.CameraRig.IsCinematic))
        {
            DrawAutoPilotToggle(city, w, h, s);
        }
    }

    /// <summary>需求 5.1 辅助选项「自动巡航」玩家可点开关（避免挤占设置面板行距，放在右下角提示卡上方或窄屏右上）。</summary>
    private void DrawAutoPilotToggle(CityModeDirector city, float w, float h, float s)
    {
        Rect r = AutoPilotRect(w, h, s);
        bool on = city.AutoPilot;
        bool hover = r.Contains(Event.current.mousePosition);
        Color bg = on ? (hover ? new Color(0.24f, 0.90f, 0.82f, 1f) : Teal) : new Color(0.05f, 0.065f, 0.08f, 0.88f);
        DrawRounded(r, bg, on ? new Color(1f, 1f, 1f, 0.35f) : new Color(Teal.r, Teal.g, Teal.b, 0.55f), 10f * s);
        string label = on ? "自动领航中 · 点击接管" : "自动领航 · 点击开启";
        Label(r, label, on ? _buttonPrimary : _button);
        if (GUI.Button(r, GUIContent.none, GUIStyle.none))
        {
            bool next = !city.AutoPilot;
            city.SetAutoPilot(next);
            Debug.Log("[City] HUD AutoPilot toggle -> " + (next ? "ON" : "OFF"));
        }
    }

    private void DrawFullHud(CityModeDirector city, CityInteractionDirector it, float w, float h, float s)
    {
        RiderController rider = FindObjectOfType<RiderController>();
        float speed = rider != null ? rider.SpeedKmh : 0f;
        float battery = rider != null ? rider.BatteryPercent : 0f;
        float maxSpeed = rider != null ? Mathf.Max(1f, rider.EffectiveMaxSpeedKmh) : 25f;
        int progressPct = Mathf.Clamp(Mathf.RoundToInt(city.Progress01 * 100f), 0, 100);
        float remainKm = city.RemainingMeters / 1000f;
        string road = city.CurrentRoadName;
        if (string.IsNullOrEmpty(road)) road = "深南大道";

        // ---- 左上：路线卡 ----
        Rect route = RouteRect(w, h, s);
        // 路线卡背后常是亮色店招/地铁标识，单独提高到 0.98 避免世界文字透上来干扰读数。
        DrawGlass(route, 14f * s, 0.98f);
        float px = route.x + 18f * s;
        Label(new Rect(px, route.y + 9f * s, 250f * s, 18f * s), "收工 · 路牌与仪表", _overline);
        Label(new Rect(px, route.y + 25f * s, 250f * s, 34f * s), "车公庙 → 白石洲", _title);
        LabelColored(new Rect(route.xMax - 82f * s, route.y + 29f * s, 66f * s, 26f * s), progressPct + "%", _digitSmall, Teal);
        // 汉字“进度”放不下就由百分比表达；下一行给剩余里程
        Rect barBg = new Rect(px, route.y + 66f * s, route.width - 36f * s, 5f * s);
        DrawRounded(barBg, new Color(1f, 1f, 1f, 0.14f), new Color(0f, 0f, 0f, 0f), 2.5f * s);
        float fillW = Mathf.Max(2f * s, barBg.width * Mathf.Clamp01(city.Progress01));
        DrawRounded(new Rect(barBg.x, barBg.y, fillW, barBg.height), Teal, new Color(0f, 0f, 0f, 0f), 2.5f * s);
        float roadW = (route.xMax - 138f * s) - px;
        Label(new Rect(px, route.y + 78f * s, roadW, 20f * s), FitText(_subtitle, road, roadW), _subtitle);
        // 中文用得意黑、数字用 Barlow，避免 Barlow 缺 CJK 字形
        Label(new Rect(route.xMax - 134f * s, route.y + 78f * s, 36f * s, 20f * s), "剩余", _smallMuted);
        Label(new Rect(route.xMax - 96f * s, route.y + 78f * s, 78f * s, 20f * s),
            remainKm.ToString("0.0", CultureInfo.InvariantCulture) + " km", _digitRight);

        // ---- 顶部中央：时钟 + 天气 ----
        Rect clock = ClockRect(w, h, s);
        DrawRounded(clock, new Color(0.055f, 0.067f, 0.078f, 0.86f), GlassLine, clock.height * 0.5f);
        LabelColored(new Rect(clock.x + 52f * s, clock.y, 82f * s, clock.height), CityInteractionDirector.FormatClock(it.ClockSec), _digitSmall, Ink);
        Label(new Rect(clock.x + 134f * s, clock.y, 110f * s, clock.height), it.HudWeather, _smallMuted);

        // ---- 右上：状态 chips ----
        Rect chips = ChipsRect(w, h, s);
        DrawChips(it, chips, s);

        // ---- 左下：仪表簇 ----
        DrawCluster(it, rider, speed, battery, maxSpeed, w, h, s);

        // 推行 / 省电 / 欠费状态徽标（底部中央走廊区，不压左右仪表与键位卡）
        if (rider != null && (rider.IsWalkPushOnly || rider.IsBatteryEco))
        {
            string badge;
            bool tUi = IsTouchLayoutForMath();
            if (rider.walletDebtPush) badge = tUi ? "欠费推车 · 钱包 < 0（换电/避免罚款）" : "欠费推车 · 钱包 < 0（换电/避免罚款）";
            else if (rider.IsBatteryDepleted) badge = tUi ? "电量耗尽 · 只能推车去换电" : "电量耗尽 · 只能推车去换电（B/店内）";
            else if (rider.pushMode) badge = tUi ? "下车推行中 · 推行限速" : "下车推行中 · 按住 W 推车，松开即停";
            else badge = "省电模式 · 电量 <15% 限速 15 km/h";
            Rect b = new Rect(w * 0.5f - 165f * s, h - 186f * s, 330f * s, 30f * s);
            DrawRounded(b, new Color(0.09f, 0.07f, 0.03f, 0.90f), new Color(Amber.r, Amber.g, Amber.b, 0.65f), b.height * 0.5f);
            Label(new Rect(b.x + 10f * s, b.y, b.width - 20f * s, b.height), FitText(_small, badge, b.width - 20f * s), _small);
        }

        // ---- 右下：键位卡（移动端不画键盘键位卡，避免 IMGUI 覆盖触控油门/刹车按钮） ----
        LastKeysCardDrawn = false;
        if (!IsTouchLayoutForMath())
        {
            LastKeysCardDrawn = true;
            Rect keys = KeysRect(w, h, s);
            DrawGlass(keys, 12f * s);
            Label(new Rect(keys.x + 14f * s, keys.y + 10f * s, keys.width - 24f * s, 22f * s), "V 视角 · C 电影 · P 拍照", _smallMuted);
            Label(new Rect(keys.x + 14f * s, keys.y + 34f * s, keys.width - 24f * s, 22f * s), "E 店铺 · Tab 手机 · Esc 暂停", _smallMuted);
        }

        // ---- 电影镜头标 ----
        ChaseCamera cam = it.CameraRig;
        if (cam != null && cam.IsCinematic)
        {
            Rect c = new Rect(w * 0.5f - 92f * s, 104f * s, 184f * s, 30f * s);
            DrawRounded(c, new Color(0.08f, 0.07f, 0.05f, 0.72f), new Color(Amber.r, Amber.g, Amber.b, 0.65f), c.height * 0.5f);
            LabelColored(c, "电影镜头 · " + (cam.ViewMode == ChaseCamera.ModeCineFront ? "迎面" : "侧移"), _small, Amber);
        }

        // ---- 底部：店铺提示 / Toast（触屏模式移到上方安全区，避开右上进店键与下方转向/油刹） ----
        bool touchHud = IsTouchLayoutForMath();
        if (it.PromptShop != null && !it.IsModalOpen && !it.RideComplete)
        {
            Rect cr = CalloutRect(w, h, s);
            DrawRounded(new Rect(cr.x + 2f * s, cr.y + 3f * s, cr.width, cr.height), new Color(0f, 0f, 0f, 0.25f), new Color(0f, 0f, 0f, 0f), cr.height * 0.5f);
            DrawRounded(cr, new Color(0.075f, 0.075f, 0.065f, 0.84f), new Color(Amber.r, Amber.g, Amber.b, 0.6f), cr.height * 0.5f);
            DrawCircle(new Vector2(cr.x + 24f * s, cr.y + cr.height * 0.5f), 5f * s, Amber);
            Label(cr, it.CalloutText, _callout);
        }

        float age = Time.unscaledTime - it.LastToastAt;
        if (age >= 0f && age < 3.0f && !string.IsNullOrEmpty(it.LastToast) && !it.RideComplete && !it.IsModalOpen)
        {
            float alpha = Mathf.Min(1f, Mathf.Min(age / 0.14f, (3.0f - age) / 0.45f));
            Color dot = it.LastToastKind == 1 ? Good : (it.LastToastKind == 2 ? Amber : (it.LastToastKind == 3 ? Bad : Teal));
            Vector2 size = _toast.CalcSize(new GUIContent(it.LastToast));
            float tw = touchHud ? Mathf.Min(Mathf.Min(w * 0.40f, 460f * s), size.x + 50f * s) : Mathf.Min(w - 80f * s, size.x + 58f * s);
            float ty = touchHud ? 130f * s : h - 154f * s;
            Rect tr = new Rect(w * 0.5f - tw * 0.5f, ty, tw, 38f * s);
            Color prev = GUI.color;
            DrawRounded(tr, new Color(0.06f, 0.07f, 0.08f, 0.86f * alpha), new Color(1f, 1f, 1f, 0.16f * alpha), tr.height * 0.5f);
            DrawCircle(new Vector2(tr.x + 21f * s, tr.y + tr.height * 0.5f), 4.5f * s, new Color(dot.r, dot.g, dot.b, alpha));
            GUI.color = new Color(1f, 1f, 1f, alpha);
            Label(tr, it.LastToast, _toast);
            GUI.color = prev;
        }
    }

    private void DrawChips(CityInteractionDirector it, Rect chips, float s)
    {
        float[] widths = { 92f * s, 92f * s, 100f * s, 128f * s };
        float gap = 6f * s;
        float x = chips.x;
        string[] labels = { "钱包", "心态", "店铺", "镜头" };
        string[] values = { "¥" + it.Wallet, it.Mood.ToString(CultureInfo.InvariantCulture),
            it.VisitedCount + "/" + (it.Shops != null ? it.Shops.Length : 7), it.CameraRig != null ? it.CameraRig.CameraLabel : "追尾" };
        for (int i = 0; i < 4; i++)
        {
            Rect r = new Rect(x, chips.y, widths[i], 38f * s);
            DrawRounded(r, new Color(0.055f, 0.067f, 0.078f, 0.86f), GlassLine, 10f * s);
            Label(new Rect(r.x + 10f * s, r.y, 28f * s, r.height), labels[i], _chipLabel);
            if (i == 3)
                Label(new Rect(r.x + 40f * s, r.y, r.width - 46f * s, r.height), values[i], _chipValueCjk);
            else
                LabelColored(new Rect(r.x + 40f * s, r.y, r.width - 46f * s, r.height), values[i], _chipValue, i == 2 ? Teal : Ink);
            x += widths[i] + gap;
        }
    }

    private void DrawCluster(CityInteractionDirector it, RiderController rider, float speed, float battery, float maxSpeed, float w, float h, float s)
    {
        Rect cluster = ClusterRect(w, h, s);
        DrawGlass(cluster, 16f * s);
        if (cluster.width < 190f * s)
        {
            // 竖向触屏紧凑速度卡（窄宽 112*s），只保留大字速度、单位与小号电量，给左下转向键让位
            EnsureExtraCenterStyles();
            LabelColored(new Rect(cluster.x, cluster.y + 4f * s, cluster.width, 50f * s), Mathf.RoundToInt(speed).ToString(CultureInfo.InvariantCulture), _centerDigitBig, Ink);
            LabelColored(new Rect(cluster.x, cluster.y + 48f * s, cluster.width, 20f * s), "km/h", _centerDigitTiny, Muted);
            LabelColored(new Rect(cluster.x, cluster.yMax - 30f * s, cluster.width, 24f * s), Mathf.RoundToInt(battery) + "%", _centerDigitTiny, battery <= 20f ? Amber : Good);
            return;
        }
        Vector2 gc = new Vector2(cluster.x + 82f * s, cluster.y + 80f * s);
        float gr = 56f * s;
        // 表盘底盘
        DrawCircle(gc, gr + 7f * s, new Color(0f, 0f, 0f, 0.28f));
        DrawCircle(gc, gr + 4f * s, new Color(1f, 1f, 1f, 0.08f));
        DrawCircle(gc, gr - 5f * s, new Color(0.03f, 0.04f, 0.05f, 0.72f));
        DrawCircle(gc, gr - 15f * s, new Color(0.055f, 0.07f, 0.085f, 0.55f));
        float frac = Mathf.Clamp01(speed / maxSpeed);
        Color arcCol = speed > maxSpeed * 0.9f ? Amber : Teal;
        DrawArc(gc, gr - 2f * s, 7f * s, 135f, 270f, 1f, new Color(1f, 1f, 1f, 0.15f));
        if (frac > 0.001f) DrawArc(gc, gr - 2f * s, 7f * s, 135f, 270f, frac, arcCol);
        // 刻度小点
        int speedInt = Mathf.RoundToInt(speed);
        EnsureExtraCenterStyles();
        LabelColored(new Rect(gc.x - 58f * s, gc.y - 32f * s, 116f * s, 50f * s), speedInt.ToString(CultureInfo.InvariantCulture), _centerDigitBig, Ink);
        LabelColored(new Rect(gc.x - 38f * s, gc.y + 20f * s, 76f * s, 18f * s), "km/h", _centerDigitTiny, Muted);

        float cx = cluster.x + 164f * s;
        float cy = cluster.y + 16f * s;
        Label(new Rect(cx, cy, 90f * s, 20f * s), "电量", _bodyMuted);
        Color batCol = battery <= 20f ? Amber : Good;
        LabelColored(new Rect(cx - 2f * s, cy + 14f * s, 130f * s, 42f * s), Mathf.RoundToInt(battery) + "%", _digitMid, batCol);
        Rect batBg = new Rect(cx, cy + 64f * s, 150f * s, 8f * s);
        DrawRounded(batBg, new Color(1f, 1f, 1f, 0.13f), new Color(0f, 0f, 0f, 0f), 4f * s);
        DrawRounded(new Rect(batBg.x, batBg.y, Mathf.Max(2f * s, batBg.width * Mathf.Clamp01(battery / 100f)), batBg.height), batCol, new Color(0f, 0f, 0f, 0f), 4f * s);
        Label(new Rect(cx, cy + 80f * s, 170f * s, 22f * s), "限速 " + Mathf.RoundToInt(maxSpeed) + " km/h", _smallMuted);
        Label(new Rect(cx, cy + 102f * s, 40f * s, 22f * s), "里程", _smallMuted);
        string distKm = (rider != null ? (rider.DistanceMeters / 1000f).ToString("0.00", CultureInfo.InvariantCulture) : "0.00") + " km";
        Label(new Rect(cx + 36f * s, cy + 102f * s, 130f * s, 22f * s), distKm, _digitTiny);
    }

    // ------------------------------------------------------------
    // 店铺弹层
    // ------------------------------------------------------------

    private void DrawShopModal(CityInteractionDirector it, float w, float h, float s)
    {
        DrawScrim(0.56f);
        ShopDef shop = it.ActiveShop;
        int n = shop.goods != null ? shop.goods.Length : 0;
        bool touchShop = IsTouchLayoutForMath();
        LastShopTouchMode = touchShop;
        float pw = Mathf.Min(610f * s, w - 28f * s);
        float rowHBase = 62f;
        float phBase = 118f + (n + 2) * (rowHBase + 8f) + 52f;
        if (phBase * s > h - 24f * s) rowHBase = Mathf.Max(40f, (h / s - 24f - 118f - 52f) / (n + 2) - 8f);
        float rowH = rowHBase * s;
        // 修正旧版 rowH 已含 s 又在 ph 外层乘一次 s 导致底部空出近 1/4 面板的 bug
        float ph = (118f + (n + 2) * (rowHBase + 8f) + 52f) * s;
        Rect panel = new Rect(w * 0.5f - pw * 0.5f, h * 0.5f - ph * 0.5f, pw, ph);
        LastShopPanelRect = panel;
        DrawRounded(new Rect(panel.x + 4f * s, panel.y + 6f * s, panel.width, panel.height), new Color(0f, 0f, 0f, 0.35f), new Color(0, 0, 0, 0), 18f * s);
        DrawRounded(panel, new Color(0.065f, 0.078f, 0.09f, 0.96f), new Color(1f, 1f, 1f, 0.18f), 18f * s);
        DrawRect(new Rect(panel.x + 24f * s, panel.y + 22f * s, 4f * s, 58f * s), Amber);
        LabelColored(new Rect(panel.x + 40f * s, panel.y + 18f * s, pw - 80f * s, 20f * s), it.ShopSideLabel(shop), _smallMuted, Amber);
        Label(new Rect(panel.x + 40f * s, panel.y + 36f * s, pw - 80f * s, 42f * s), shop.name, _modalTitle);
        string sub = "下班路上停一停，花点小钱换心情。当前钱包 ¥" + it.Wallet + " · 心态 " + it.Mood;
        Label(new Rect(panel.x + 26f * s, panel.y + 86f * s, pw - 52f * s, 22f * s), sub, _bodyMuted);

        float y = panel.y + 118f * s;
        for (int i = 0; i < n; i++)
        {
            ShopGoods g = shop.goods[i];
            Rect row = new Rect(panel.x + 26f * s, y, pw - 52f * s, rowH);
            bool hover = row.Contains(Event.current.mousePosition);
            DrawRounded(row, hover ? new Color(1f, 1f, 1f, 0.10f) : new Color(1f, 1f, 1f, 0.045f), hover ? new Color(Teal.r, Teal.g, Teal.b, 0.55f) : new Color(1f, 1f, 1f, 0.10f), 12f * s);
            DrawCircle(new Vector2(row.x + 32f * s, row.y + row.height * 0.5f), 15f * s, new Color(Teal.r, Teal.g, Teal.b, 0.22f));
            LabelColored(new Rect(row.x + 16f * s, row.y + row.height * 0.5f - 14f * s, 32f * s, 28f * s), (i + 1).ToString(CultureInfo.InvariantCulture), _badgeDigit, Ink);
            LabelColored(new Rect(row.x + 60f * s, row.y + 10f * s, 100f * s, 18f * s), g.tier, _smallMuted, Amber);
            Label(new Rect(row.x + 60f * s, row.y + 26f * s, 240f * s, 30f * s), g.item, _optionTitle);
            Label(new Rect(row.x + 270f * s, row.y + 21f * s, 200f * s, 24f * s),
                "心态 +" + g.status + " · 耽误 " + g.clock + " 分钟", _optionDesc);
            LabelColored(new Rect(row.xMax - 96f * s, row.y, 78f * s, row.height), "¥" + g.cost, _digitSmall, it.Wallet >= g.cost ? Teal : Bad);
            if (GUI.Button(row, GUIContent.none, GUIStyle.none))
            {
                it.ChooseShop(i);
                return;
            }
            y += rowH + 8f * s;
        }
        // 换电柜（付费回满电量，需求 4.2）
        int swapCost = CityMainlineDirector.Instance != null ? CityMainlineDirector.Instance.SwapCostYuan : 8;
        Rect swap = new Rect(panel.x + 26f * s, y, pw - 52f * s, rowH);
        bool sh = swap.Contains(Event.current.mousePosition);
        DrawRounded(swap, sh ? new Color(1f, 1f, 1f, 0.10f) : new Color(0.18f, 0.77f, 0.71f, 0.07f), new Color(Teal.r, Teal.g, Teal.b, 0.35f), 12f * s);
        DrawCircle(new Vector2(swap.x + 32f * s, swap.y + swap.height * 0.5f), 15f * s, new Color(Teal.r, Teal.g, Teal.b, 0.20f));
        LabelColored(new Rect(swap.x + 16f * s, swap.y + swap.height * 0.5f - 14f * s, 32f * s, 28f * s), touchShop ? "电" : "B", touchShop ? _badgeCjk : _badgeDigit, Teal);
        Label(new Rect(swap.x + 60f * s, swap.y + 8f * s, 240f * s, 26f * s), "换电柜换电", _optionTitle);
        Label(new Rect(swap.x + 60f * s, swap.y + 33f * s, 360f * s, 20f * s), touchShop ? "电量回满 100% · 点击此行换电" : "电量回满 100% · 按 B 或点击此栏", _optionDesc);
        LabelColored(new Rect(swap.xMax - 96f * s, swap.y, 78f * s, swap.height), "¥" + swapCost, _digitSmall, it.Wallet >= swapCost ? Teal : Bad);
        if (GUI.Button(swap, GUIContent.none, GUIStyle.none)) { it.ChooseBatterySwap(); return; }
        y += rowH + 8f * s;

        // 只是看看
        Rect leave = new Rect(panel.x + 26f * s, y, pw - 52f * s, rowH);
        bool lh = leave.Contains(Event.current.mousePosition);
        DrawRounded(leave, lh ? new Color(1f, 1f, 1f, 0.09f) : new Color(1f, 1f, 1f, 0.03f), new Color(1f, 1f, 1f, 0.10f), 12f * s);
        DrawCircle(new Vector2(leave.x + 32f * s, leave.y + leave.height * 0.5f), 15f * s, new Color(1f, 1f, 1f, 0.13f));
        LabelColored(new Rect(leave.x + 16f * s, leave.y + leave.height * 0.5f - 14f * s, 32f * s, 28f * s), (n + 1).ToString(CultureInfo.InvariantCulture), _badgeDigit, Ink);
        Label(new Rect(leave.x + 60f * s, leave.y + 10f * s, 260f * s, 28f * s), "只是看看", _optionTitle);
        Label(new Rect(leave.x + 60f * s, leave.y + 34f * s, 360f * s, 20f * s), "不花钱，也不耽误时间", _optionDesc);
        bool leaveClick = GUI.Button(leave, GUIContent.none, GUIStyle.none);
        LastShopContentBottomY = leave.yMax;
        Label(new Rect(panel.x + 26f * s, leave.yMax + 8f * s, pw - 52f * s, 24f * s),
            touchShop ? "点选商品购买 · 点「只是看看」免费离店" : "数字键 1–" + (n + 1) + " 商品/看看 · B 换电 · Esc 离开", _smallMuted);
        if (leaveClick) { it.ChooseShop(n); return; }
    }

    // ------------------------------------------------------------
    // 拍照取景叠层
    // ------------------------------------------------------------

    private void DrawPhotoOverlay(CityInteractionDirector it, float w, float h, float s)
    {
        // 三分线
        Color line = new Color(1f, 1f, 1f, 0.24f);
        for (int i = 1; i <= 2; i++)
        {
            float x = w * i / 3f;
            DrawRect(new Rect(x - 0.5f * s, 0f, 1f * s, h), line);
            float y = h * i / 3f;
            DrawRect(new Rect(0f, y - 0.5f * s, w, 1f * s), line);
        }
        // 四角取景框
        float m = 34f * s, len = 46f * s, th = 3f * s;
        Color corner = new Color(1f, 1f, 1f, 0.86f);
        DrawRect(new Rect(m, m, len, th), corner);
        DrawRect(new Rect(m, m, th, len), corner);
        DrawRect(new Rect(w - m - len, m, len, th), corner);
        DrawRect(new Rect(w - m - th, m, th, len), corner);
        DrawRect(new Rect(m, h - m - th, len, th), corner);
        DrawRect(new Rect(m, h - m - len, th, len), corner);
        DrawRect(new Rect(w - m - len, h - m - th, len, th), corner);
        DrawRect(new Rect(w - m - th, h - m - len, th, len), corner);

        // 顶部状态
        Rect top = new Rect(w * 0.5f - 156f * s, 42f * s, 312f * s, 38f * s);
        DrawRounded(top, new Color(0.04f, 0.05f, 0.06f, 0.72f), new Color(1f, 1f, 1f, 0.2f), top.height * 0.5f);
        DrawCircle(new Vector2(top.x + 22f * s, top.y + top.height * 0.5f), 4.5f * s, Teal);
        Label(new Rect(top.x + 34f * s, top.y, 260f * s, top.height), "拍照模式 · 已拍 " + it.PhotoCount + " 张", _small);

        // 底部操作条
        Rect bot = new Rect(w * 0.5f - 280f * s, h - 78f * s, 560f * s, 42f * s);
        DrawRounded(bot, new Color(0.04f, 0.05f, 0.06f, 0.76f), new Color(1f, 1f, 1f, 0.18f), bot.height * 0.5f);
        Label(bot, "Enter 快门 · 鼠标拖动 / A D 环绕 · W S 缩放 · P 退出", _small);

        // 快门装饰圆
        Vector2 sc = new Vector2(w * 0.5f, h - 118f * s);
        DrawCircle(sc, 18f * s, new Color(1f, 1f, 1f, 0.24f));
        DrawCircle(sc, 13f * s, new Color(1f, 1f, 1f, 0.86f));

        // 快门白闪
        float age = Time.unscaledTime;
        if (age < it.PhotoFlashUntil)
        {
            float a = Mathf.Clamp01((it.PhotoFlashUntil - age) / 0.16f) * 0.6f;
            DrawRect(new Rect(0f, 0f, w, h), new Color(1f, 1f, 1f, a));
        }
    }

    // ------------------------------------------------------------
    // 见闻录 / 存档码弹层
    // ------------------------------------------------------------

    private void DrawJournalModal(CityInteractionDirector it, float w, float h, float s)
    {
        DrawScrim(0.70f);
        float pw = Mathf.Min(w - 48f * s, 880f * s);
        float ph = Mathf.Min(h - 48f * s, 590f * s);
        Rect panel = new Rect(w * 0.5f - pw * 0.5f, h * 0.5f - ph * 0.5f, pw, ph);
        DrawRounded(new Rect(panel.x + 4f * s, panel.y + 6f * s, panel.width, panel.height), new Color(0f, 0f, 0f, 0.35f), new Color(0, 0, 0, 0), 18f * s);
        DrawRounded(panel, new Color(0.065f, 0.078f, 0.09f, 0.97f), new Color(1f, 1f, 1f, 0.18f), 18f * s);

        LabelColored(new Rect(panel.x + 28f * s, panel.y + 20f * s, 300f * s, 20f * s), "见闻录 · JOURNAL", _smallMuted, Teal);
        Label(new Rect(panel.x + 28f * s, panel.y + 38f * s, pw - 56f * s, 42f * s), "收工路上的七家店", _modalTitle);
        Label(new Rect(panel.x + 28f * s, panel.y + 80f * s, pw - 56f * s, 22f * s), IsTouchLayoutForMath() ? "点「关闭」返回骑行 · 存档码可在不同设备间导入导出（SZDQ1）" : "按 Tab / Esc 关闭 · 存档码可在不同设备间导入导出（SZDQ1）", _bodyMuted);

        float colW = (pw - 84f * s) * 0.5f;
        float top = panel.y + 116f * s;
        float colH = panel.yMax - top - 26f * s;
        Rect left = new Rect(panel.x + 28f * s, top, colW, colH);
        Rect right = new Rect(panel.x + 28f * s + colW + 28f * s, top, colW, colH);
        DrawRounded(left, new Color(1f, 1f, 1f, 0.04f), new Color(1f, 1f, 1f, 0.09f), 12f * s);
        DrawRounded(right, new Color(1f, 1f, 1f, 0.04f), new Color(1f, 1f, 1f, 0.09f), 12f * s);

        // 左：统计卡 + 条目
        float lx = left.x + 16f * s, ly = left.y + 14f * s;
        float statW = (left.width - 44f * s) * 0.5f;
        DrawStat(lx, ly, statW, "里程", (_cityKm()) + " km", _digitMid);
        DrawStat(lx + statW + 12f * s, ly, statW, "店铺", it.VisitedCount + "/" + (it.Shops != null ? it.Shops.Length : 7), _digitMid);
        DrawStat(lx, ly + 50f * s, statW, "照片", it.PhotoCount.ToString(CultureInfo.InvariantCulture), _digitMid);
        DrawStat(lx + statW + 12f * s, ly + 50f * s, statW, "心态", it.Mood.ToString(CultureInfo.InvariantCulture), _digitMid);
        float listY = ly + 112f * s;
        LabelColored(new Rect(lx, listY, 220f * s, 20f * s), "深圳路书见闻 " + it.UnlockedUrbanLoreCount + "/" + it.UrbanLoreCatalogCount, _smallMuted, Teal);
        listY += 24f * s;
        IList<string> chron = it.Chronicle;
        if (chron.Count == 0)
        {
            Label(new Rect(lx, listY, left.width - 32f * s, 60f * s), "还没有见闻。\n骑近街边小店，按 E 停下来尝尝。", _bodyMuted);
        }
        else
        {
            int start = Mathf.Max(0, chron.Count - 9);
            for (int i = start; i < chron.Count; i++)
            {
                float rowY = listY + (i - start) * 27f * s;
                if (rowY > left.yMax - 26f * s) break;
                DrawCircle(new Vector2(lx + 5f * s, rowY + 11f * s), 3f * s, i == chron.Count - 1 ? Amber : Teal);
                Label(new Rect(lx + 16f * s, rowY, left.width - 32f * s, 24f * s), chron[i], _small);
            }
        }

        // 右：存档码
        float rx = right.x + 16f * s, ry = right.y + 14f * s;
        LabelColored(new Rect(rx, ry, colW - 32f * s, 22f * s), "存档码 SZDQ1", _smallMuted, Teal);
        ry += 26f * s;
        string code = it.ExportSaveCode();
        Rect codeRect = new Rect(rx, ry, right.width - 32f * s, 150f * s);
        DrawRounded(codeRect, new Color(0f, 0f, 0f, 0.32f), new Color(1f, 1f, 1f, 0.10f), 8f * s);
        Label(new Rect(codeRect.x + 10f * s, codeRect.y + 8f * s, codeRect.width - 20f * s, codeRect.height - 16f * s), code, _journalCode);
        ry += 162f * s;
        Label(new Rect(rx, ry, right.width - 32f * s, 40f * s), "复制这段码发给朋友，或粘贴导入合并见闻、最佳结局与用时。", _bodyMuted);
        ry += 48f * s;
        float bw = (right.width - 44f * s) * 0.5f;
        if (Button(new Rect(rx, ry, bw, 38f * s), "复制存档码", true))
        {
            it.CopySaveCodeToClipboard();
        }
        if (Button(new Rect(rx + bw + 12f * s, ry, bw, 38f * s), _importOpen ? "收起导入" : "导入存档码", false))
        {
            _importOpen = !_importOpen;
        }
        ry += 48f * s;
        if (_importOpen)
        {
            Rect inputRect = new Rect(rx, ry, right.width - 32f * s, 40f * s);
            DrawRounded(inputRect, new Color(0f, 0f, 0f, 0.35f), new Color(1f, 1f, 1f, 0.16f), 8f * s);
            _importText = GUI.TextField(new Rect(inputRect.x + 4f * s, inputRect.y + 2f * s, inputRect.width - 8f * s, inputRect.height - 4f * s), _importText, 4096, _inputStyle);
            ry += 48f * s;
            if (Button(new Rect(rx, ry, 150f * s, 36f * s), "确认导入", true))
            {
                if (it.ImportSaveCodeFromUi(_importText))
                {
                    _importText = "";
                    _importOpen = false;
                }
            }
            if (!string.IsNullOrEmpty(it.LastImportMessage))
                Label(new Rect(rx + 162f * s, ry, right.width - 194f * s, 36f * s), it.LastImportMessage, _smallMuted);
        }
        else if (!string.IsNullOrEmpty(it.LastImportMessage))
        {
            Label(new Rect(rx, ry, right.width - 32f * s, 24f * s), it.LastImportMessage, _smallMuted);
        }
        Label(new Rect(rx, right.yMax - 34f * s, right.width - 32f * s, 22f * s), "存档码只包含见闻、结局、最佳用时与次数，不含账号信息。", _smallMuted);
    }

    // ------------------------------------------------------------
    // P10 手机浮层（Tab / J）：导航 / 消息 / 见闻·存档（SZDQ1）
    // ------------------------------------------------------------

    private static readonly string[] PhoneTabs = { "导航", "消息", "见闻·存档" };

    private void DrawPhoneModal(CityInteractionDirector it, float w, float h, float s)
    {
        DrawScrim(0.72f);
        float pw = Mathf.Min(w - 40f * s, 470f * s);
        float ph = Mathf.Min(h - 34f * s, 640f * s);
        Rect phone = new Rect(w * 0.5f - pw * 0.5f, h * 0.5f - ph * 0.5f, pw, ph);
        DrawRounded(new Rect(phone.x + 4f * s, phone.y + 6f * s, pw, ph), new Color(0f, 0f, 0f, 0.38f), new Color(0, 0, 0, 0), 34f * s);
        DrawRounded(phone, new Color(0.03f, 0.038f, 0.046f, 0.985f), new Color(1f, 1f, 1f, 0.22f), 34f * s);
        Rect screen = new Rect(phone.x + 12f * s, phone.y + 12f * s, pw - 24f * s, ph - 24f * s);
        DrawRounded(screen, new Color(0.07f, 0.085f, 0.10f, 0.985f), new Color(1f, 1f, 1f, 0.08f), 25f * s);
        // 听筒刘海
        Rect notch = new Rect(phone.center.x - 46f * s, phone.y + 20f * s, 92f * s, 18f * s);
        DrawRounded(notch, new Color(0.008f, 0.010f, 0.013f, 0.96f), new Color(0, 0, 0, 0), 9f * s);

        // 状态栏
        float statusY = phone.y + 44f * s;
        LabelColored(new Rect(screen.x + 18f * s, statusY, 90f * s, 20f * s), CityInteractionDirector.FormatClock(it.ClockSec), _digitSmall, Ink);
        Label(new Rect(screen.xMax - 184f * s, statusY, 168f * s, 20f * s), "收工助手 · 5G", _centerMuted);

        // 三个 Tab
        float tabY = phone.y + 70f * s;
        float tabX = screen.x + 14f * s;
        float tabW = screen.width - 28f * s;
        float th = 34f * s;
        float gap = 6f * s;
        float tw = (tabW - gap * 2f) / 3f;
        int newTab = _phoneTab;
        for (int i = 0; i < PhoneTabCount; i++)
        {
            Rect tr = new Rect(tabX + i * (tw + gap), tabY, tw, th);
            if (Button(tr, PhoneTabs[i], i == _phoneTab)) newTab = i;
        }
        _phoneTab = newTab;
        DrawRect(new Rect(tabX, tabY + th + 5f * s, tabW, Mathf.Max(1f, s)), new Color(1f, 1f, 1f, 0.08f));

        Rect content = new Rect(tabX, tabY + th + 12f * s, tabW, screen.yMax - (tabY + th + 12f * s) - 12f * s);
        if (_phoneTab == 0) DrawPhoneNav(it, content, s);
        else if (_phoneTab == 1) DrawPhoneMessages(it, content, s);
        else DrawPhoneJournal(it, content, s);
    }

    private void DrawPhoneNav(CityInteractionDirector it, Rect c, float s)
    {
        CityModeDirector city = CityModeDirector.Instance;
        if (city == null || city.Data == null) return;
        float x = c.x, y = c.y, cw = c.width;
        float totalKm = city.Data.Total / 1000f;
        int pct = Mathf.Clamp(Mathf.RoundToInt(city.Progress01 * 100f), 0, 100);

        Rect hero = new Rect(x, y, cw, 168f * s);
        DrawRounded(hero, new Color(0.055f, 0.135f, 0.145f, 0.92f), new Color(Teal.r, Teal.g, Teal.b, 0.45f), 14f * s);
        LabelColored(new Rect(hero.x + 16f * s, hero.y + 12f * s, cw - 32f * s, 18f * s), "回家路线 · NAVIGATION", _smallMuted, Teal);
        Label(new Rect(hero.x + 16f * s, hero.y + 30f * s, cw - 100f * s, 38f * s), "车公庙 → 白石洲", _modalTitle);
        LabelColored(new Rect(hero.xMax - 86f * s, hero.y + 34f * s, 70f * s, 26f * s), pct + "%", _digitSmall, Teal);
        Label(new Rect(hero.x + 16f * s, hero.y + 68f * s, cw - 32f * s, 20f * s),
            totalKm.ToString("0.0", CultureInfo.InvariantCulture) + " km · 沿深南大道 · 非机动车道 2 m", _smallMuted);
        Rect barBg = new Rect(hero.x + 16f * s, hero.y + 94f * s, cw - 32f * s, 6f * s);
        DrawRounded(barBg, new Color(1f, 1f, 1f, 0.14f), new Color(0, 0, 0, 0), 3f * s);
        float fillW = Mathf.Max(3f * s, barBg.width * Mathf.Clamp01(city.Progress01));
        DrawRounded(new Rect(barBg.x, barBg.y, fillW, barBg.height), Teal, new Color(0, 0, 0, 0), 3f * s);
        string road = string.IsNullOrEmpty(city.CurrentRoadName) ? "深南大道" : city.CurrentRoadName;
        Label(new Rect(hero.x + 16f * s, hero.y + 112f * s, cw - 142f * s, 26f * s), FitText(_optionTitle, road, cw - 142f * s), _optionTitle);
        Label(new Rect(hero.xMax - 126f * s, hero.y + 114f * s, 110f * s, 22f * s),
            "剩余 " + (city.RemainingMeters / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " km", _digitRight);
        float etaSec = it.ClockSec + city.RemainingMeters / 4.5f;
        Label(new Rect(hero.x + 16f * s, hero.y + 140f * s, cw - 32f * s, 20f * s),
            "预计 " + CityInteractionDirector.FormatClock(etaSec) + " 到家 · 当前 " + CityInteractionDirector.FormatClock(it.ClockSec), _smallMuted);

        y += 178f * s;
        // 下一家店
        ShopDef next = null;
        if (it.Shops != null)
        {
            for (int i = 0; i < it.Shops.Length; i++)
            {
                ShopDef sDef = it.Shops[i];
                if (it.IsVisited(sDef.id)) continue;
                if (sDef.S + 10f < city.RouteS) continue;
                if (next == null || sDef.S < next.S) next = sDef;
            }
        }
        Rect nextRect = new Rect(x, y, cw, 74f * s);
        DrawRounded(nextRect, new Color(1f, 1f, 1f, 0.05f), new Color(1f, 1f, 1f, 0.10f), 12f * s);
        DrawCircle(new Vector2(nextRect.x + 20f * s, nextRect.y + 24f * s), 5f * s, next != null ? Amber : Teal);
        LabelColored(new Rect(nextRect.x + 34f * s, nextRect.y + 10f * s, cw - 48f * s, 18f * s), "下一家街边小店", _smallMuted, Amber);
        if (next != null)
        {
            float d = Mathf.Max(0f, next.S - city.RouteS);
            Label(new Rect(nextRect.x + 34f * s, nextRect.y + 28f * s, cw - 48f * s, 26f * s), next.name + " · " + (next.side == "L" ? "路左侧" : "路右侧"), _optionTitle);
            Label(new Rect(nextRect.x + 34f * s, nextRect.y + 52f * s, cw - 48f * s, 18f * s),
                (d >= 1000f ? (d / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " km" : Mathf.RoundToInt(d) + " m") + " 后到达 · 骑近后按 E 进店", _smallMuted);
        }
        else
        {
            Label(new Rect(nextRect.x + 34f * s, nextRect.y + 30f * s, cw - 48f * s, 26f * s), "七家店都看过了，专心回家", _optionTitle);
            Label(new Rect(nextRect.x + 34f * s, nextRect.y + 52f * s, cw - 48f * s, 18f * s), "前方白石洲地铁站-B口", _smallMuted);
        }

        y += 84f * s;
        float hw = (cw - 10f * s) * 0.5f;
        Rect w1 = new Rect(x, y, hw, 52f * s);
        Rect w2 = new Rect(x + hw + 10f * s, y, hw, 52f * s);
        DrawPhoneStat(w1, "天气", it.HudWeather, s);
        DrawPhoneStat(w2, "已探店铺", it.VisitedCount + "/" + (it.Shops != null ? it.Shops.Length : 7) + " · 照片 " + it.PhotoCount, s);

        y += 64f * s;
        LabelColored(new Rect(x, y, cw, 18f * s), "七家小店 · 沿途进度", _smallMuted, Teal);
        y += 24f * s;
        int totalShops = it.Shops != null ? it.Shops.Length : 7;
        float step = (cw - 16f * s) / Mathf.Max(1, totalShops - 1);
        DrawRect(new Rect(x + 8f * s, y + 10f * s, cw - 16f * s, Mathf.Max(1f, s)), new Color(1f, 1f, 1f, 0.10f));
        for (int i = 0; i < totalShops; i++)
        {
            ShopDef sd = it.Shops != null && i < it.Shops.Length ? it.Shops[i] : null;
            bool vis = sd != null && it.IsVisited(sd.id);
            bool isNext = next != null && sd != null && sd.id == next.id;
            Vector2 center = new Vector2(x + 8f * s + step * i, y + 10f * s);
            DrawCircle(center, isNext ? 7f * s : 5f * s, vis ? Teal : (isNext ? Amber : new Color(0.45f, 0.5f, 0.55f, 1f)));
            Label(new Rect(center.x - 18f * s, center.y + 10f * s, 36f * s, 18f * s), (i + 1).ToString(CultureInfo.InvariantCulture),
                isNext ? _centerAccent : _centerMuted);
        }
        Label(new Rect(x, c.yMax - 22f * s, cw, 20f * s), FitText(_smallMuted, "地图 © OpenStreetMap contributors · Tab 收起", cw), _smallMuted);
    }

    private void DrawPhoneMessages(CityInteractionDirector it, Rect c, float s)
    {
        float x = c.x, y = c.y, cw = c.width;
        LabelColored(new Rect(x, y, cw, 18f * s), "收工消息 · MESSAGES", _smallMuted, Teal);
        Label(new Rect(x, y + 20f * s, cw, 30f * s), "沿途来信", _optionTitle);
        y += 56f * s;

        List<string> heads = new List<string>();
        List<string> bodies = new List<string>();
        heads.Add("18:20 · 下班打卡");
        bodies.Add("从车公庙出发，沿深南大道骑回白石洲。");
        if (!string.IsNullOrEmpty(it.LastToast))
        {
            heads.Add("刚刚 · 行程");
            bodies.Add(it.LastToast);
        }
        IList<string> chron = it.Chronicle;
        int added = 0;
        for (int i = chron.Count - 1; i >= 0 && added < 3; i--)
        {
            heads.Add("见闻 · 收工路上");
            bodies.Add(chron[i]);
            added++;
        }
        if (chron.Count == 0 && string.IsNullOrEmpty(it.LastToast))
        {
            heads.Add("提示 · 收工助手");
            bodies.Add("路过街边小店时按 E 停一停，买点吃的再回家。");
        }
        float rowH = 62f * s;
        for (int i = 0; i < heads.Count && i < 5; i++)
        {
            Rect r = new Rect(x, y + i * (rowH + 7f * s), cw, rowH);
            if (r.yMax > c.yMax - 28f * s) break;
            bool latest = i == heads.Count - 1;
            DrawRounded(r, new Color(1f, 1f, 1f, latest ? 0.07f : 0.04f), new Color(1f, 1f, 1f, latest ? 0.14f : 0.08f), 11f * s);
            DrawCircle(new Vector2(r.x + 16f * s, r.y + 18f * s), 4f * s, latest ? Amber : Teal);
            LabelColored(new Rect(r.x + 28f * s, r.y + 8f * s, r.width - 44f * s, 18f * s), heads[i], _smallMuted, latest ? Amber : Teal);
            Label(new Rect(r.x + 28f * s, r.y + 28f * s, r.width - 44f * s, 26f * s), FitText(_small, bodies[i], r.width - 44f * s), _small);
        }
        Label(new Rect(x, c.yMax - 22f * s, cw, 20f * s), "消息随行程实时更新 · 见闻可同步到 SZDQ1 存档码", _smallMuted);
    }

    private void DrawPhoneJournal(CityInteractionDirector it, Rect c, float s)
    {
        float x = c.x, y = c.y, cw = c.width;
        LabelColored(new Rect(x, y, cw, 18f * s), "见闻录 · JOURNAL / SZDQ1", _smallMuted, Teal);
        int urbanLoreUnlocked = 0;
        if (it != null) urbanLoreUnlocked = it.UnlockedUrbanLoreCount;
        Label(new Rect(x, y + 18f * s, cw, 28f * s), "深圳路书见闻 " + urbanLoreUnlocked.ToString(CultureInfo.InvariantCulture) + "/18", _optionTitle);
        y += 50f * s;
        float sw = (cw - 18f * s) / 4f;
        DrawPhoneStat(new Rect(x, y, sw, 44f * s), "里程", (_cityKm()) + " km", s);
        DrawPhoneStat(new Rect(x + sw + 6f * s, y, sw, 44f * s), "店铺", it.VisitedCount + "/" + (it.Shops != null ? it.Shops.Length : 7), s);
        DrawPhoneStat(new Rect(x + (sw + 6f * s) * 2f, y, sw, 44f * s), "照片", it.PhotoCount.ToString(CultureInfo.InvariantCulture), s);
        DrawPhoneStat(new Rect(x + (sw + 6f * s) * 3f, y, sw, 44f * s), "心态", it.Mood.ToString(CultureInfo.InvariantCulture), s);
        y += 52f * s;

        LabelColored(new Rect(x, y, 230f * s, 18f * s), "最新路书词条（里程碑自动解锁）", _smallMuted, Teal);
        IList<string> chron = it.Chronicle;
        if (chron.Count > 0)
            Label(new Rect(x + cw - 120f * s, y, 120f * s, 18f * s), "共 " + chron.Count + " 条", _smallMuted);
        y += 20f * s;
        if (chron.Count == 0)
        {
            Label(new Rect(x, y, cw, 44f * s), "还没有见闻。骑近街边小店按 E 停下来尝尝。", _bodyMuted);
            y += 46f * s;
        }
        else
        {
            // 仅展示最新 2 条（比原 4 条少 2 行，净省 46s 高度补给下方存档码框，按钮绝不后移越界）
            int showN = Mathf.Min(2, chron.Count);
            int start = chron.Count - showN;
            for (int i = start; i < chron.Count; i++)
            {
                float rowY = y + (i - start) * 23f * s;
                DrawCircle(new Vector2(x + 5f * s, rowY + 11f * s), 3f * s, i == chron.Count - 1 ? Amber : Teal);
                Label(new Rect(x + 15f * s, rowY, cw - 20f * s, 22f * s), FitText(_small, chron[i], cw - 20f * s), _small);
            }
            y += showN * 23f * s + 6f * s;
        }

        LabelColored(new Rect(x, y, cw, 18f * s), "存档码 SZDQ1", _smallMuted, Teal);
        y += 20f * s;
        string code = it.ExportSaveCode();
        Rect codeRect = new Rect(x, y, cw, 148f * s);
        DrawRounded(codeRect, new Color(0f, 0f, 0f, 0.32f), new Color(1f, 1f, 1f, 0.10f), 8f * s);
        Label(new Rect(codeRect.x + 10f * s, codeRect.y + 7f * s, codeRect.width - 20f * s, codeRect.height - 12f * s), code, _journalCode);
        y += 154f * s;

        float bw = (cw - 10f * s) * 0.5f;
        if (Button(new Rect(x, y, bw, 34f * s), "复制存档码", true)) it.CopySaveCodeToClipboard();
        if (Button(new Rect(x + bw + 10f * s, y, bw, 34f * s), _importOpen ? "收起导入" : "导入存档码", false)) _importOpen = !_importOpen;
        y += 42f * s;
        if (_importOpen)
        {
            Rect inputRect = new Rect(x, y, cw - 118f * s, 34f * s);
            DrawRounded(inputRect, new Color(0f, 0f, 0f, 0.35f), new Color(1f, 1f, 1f, 0.16f), 8f * s);
            _importText = GUI.TextField(new Rect(inputRect.x + 4f * s, inputRect.y + 2f * s, inputRect.width - 8f * s, inputRect.height - 4f * s), _importText, 4096, _inputStyle);
            if (Button(new Rect(x + cw - 108f * s, y, 108f * s, 34f * s), "确认导入", true))
            {
                if (it.ImportSaveCodeFromUi(_importText))
                {
                    _importText = "";
                    _importOpen = false;
                }
            }
            y += 40f * s;
        }
        if (!string.IsNullOrEmpty(it.LastImportMessage))
        {
            Label(new Rect(x, y, cw, 20f * s), it.LastImportMessage, _smallMuted);
        }
        Label(new Rect(x, c.yMax - 20f * s, cw, 18f * s), "存档码只包含见闻、结局、最佳用时与次数，不含账号信息。", _smallMuted);
    }

    private void DrawPhoneStat(Rect r, string label, string value, float s)
    {
        DrawRounded(r, new Color(1f, 1f, 1f, 0.045f), new Color(1f, 1f, 1f, 0.09f), 9f * s);
        Label(new Rect(r.x + 9f * s, r.y + 5f * s, r.width - 14f * s, 16f * s), label, _smallMuted);
        Label(new Rect(r.x + 9f * s, r.y + 21f * s, r.width - 14f * s, 22f * s), FitText(_digitSmall, value, r.width - 14f * s), _digitSmall);
    }

    private string _cityKm()
    {
        CityModeDirector c = CityModeDirector.Instance;
        return c != null && c.Data != null ? (c.Data.Total / 1000f).ToString("0.0", CultureInfo.InvariantCulture) : "7.8";
    }

    private void DrawStat(float x, float y, float width, string label, string value, GUIStyle valueStyle)
    {
        Label(new Rect(x, y, width, 18f * _scale), label, _smallMuted);
        Label(new Rect(x, y + 16f * _scale, width, 34f * _scale), value, valueStyle);
    }

    // ------------------------------------------------------------
    // 收工结算卡
    // ------------------------------------------------------------

    private void DrawFinishCard(CityInteractionDirector it, float w, float h, float s)
    {
        DrawScrim(0.34f);
        float pw = 580f * s, ph = 410f * s;
        Rect panel = new Rect(w * 0.5f - pw * 0.5f, h * 0.5f - ph * 0.5f, pw, ph);
        DrawRounded(new Rect(panel.x + 4f * s, panel.y + 6f * s, panel.width, panel.height), new Color(0f, 0f, 0f, 0.35f), new Color(0, 0, 0, 0), 20f * s);
        DrawRounded(panel, new Color(0.06f, 0.072f, 0.085f, 0.95f), new Color(Amber.r, Amber.g, Amber.b, 0.35f), 20f * s);
        DrawRect(new Rect(panel.x + 26f * s, panel.y + 24f * s, 44f * s, 4f * s), Amber);
        LabelColored(new Rect(panel.x + 26f * s, panel.y + 36f * s, pw - 52f * s, 22f * s), "收工 · 路牌与仪表", _smallMuted, Amber);
        Label(new Rect(panel.x + 26f * s, panel.y + 56f * s, pw - 52f * s, 48f * s), "收工 · 到家了", _centerTitle);
        LabelColored(new Rect(panel.x, panel.y + 106f * s, pw, 24f * s),
            CityInteractionDirector.FormatClock(it.ClockSec) + " · 白石洲地铁站-B口", _centerMuted, Muted);
        if (!string.IsNullOrEmpty(it.FinishEndingTitle))
        {
            LabelColored(new Rect(panel.x, panel.y + 134f * s, pw, 28f * s), "结局 · " + it.FinishEndingTitle, _centerAccent, Amber);
        }
        Label(new Rect(panel.x + 24f * s, panel.y + 166f * s, pw - 48f * s, 26f * s), it.FinishSummary, _centerBody);
        Label(new Rect(panel.x + 24f * s, panel.y + 198f * s, pw - 48f * s, 22f * s),
            "罚款 " + it.Fines + " 次 · 摔车 " + it.Crashes + " 次 · 换电 " + it.BatterySwaps + " 次 · 店铺 " + it.Purchased, _centerMuted);
        Label(new Rect(panel.x + 28f * s, panel.y + 226f * s, pw - 56f * s, 62f * s), it.FinishEndingSub, _finishSubWrap);
        Label(new Rect(panel.x + 24f * s, panel.yMax - 96f * s, pw - 48f * s, 22f * s), "按 Tab 查看见闻录 · 地图 © OpenStreetMap contributors", _centerMuted);
        float bw = (pw - 64f * s) * 0.5f;
        if (Button(new Rect(panel.x + 26f * s, panel.yMax - 62f * s, bw, 40f * s), "再来一程", true))
        {
            GameMenuController.RestartCity();
        }
        if (Button(new Rect(panel.x + 26f * s + bw + 12f * s, panel.yMax - 62f * s, bw, 40f * s), "返回主菜单", false))
        {
            GameMenuController.ReturnToMainMenu();
        }
    }

    // ------------------------------------------------------------
    // 主线遭遇选择弹窗与非阻塞结果横幅（2026-12-22 P0 主线补齐）
    // ------------------------------------------------------------

    private void DrawEventModal(CityMainlineDirector ml, float w, float h, float s)
    {
        bool touchEv = IsTouchLayoutForMath();
        // 移出正前方骑行走廊与车手中心：左栏放在路线卡下方、速度表上方的空带，保证中央车头与前方制动区可见。
        DrawScrim(touchEv ? 0.30f : 0.20f);
        var se = ml.Session;
        int n = se.ActiveChoiceCount;
        float rowH = EventRowHeight(w, h, s, n) * s;
        float pw = Mathf.Clamp(w * 0.33f, 260f * s, 396f * s);
        Rect panel = EventPanelRect(w, h, s, n);
        LastEventPanelRect = panel;
        LastEventExpectedCount = Mathf.Min(4, n);
        LastEventOptionRowsDrawn = 0;
        DrawRounded(new Rect(panel.x + 4f * s, panel.y + 8f * s, panel.width, panel.height), new Color(0f, 0f, 0f, 0.4f), new Color(0, 0, 0, 0), 20f * s);
        DrawRounded(panel, new Color(0.05f, 0.065f, 0.08f, 0.98f), new Color(1f, 1f, 1f, 0.20f), 20f * s);

        Color accent = se.ActiveSourceTag.StartsWith("violation-", StringComparison.Ordinal) ? Bad
            : (se.ActiveEvent != null && se.ActiveEvent.Category == "rule" ? Amber : Teal);
        DrawRect(new Rect(panel.x + 28f * s, panel.y + 24f * s, 4f * s, 62f * s), accent);

        string sourceLabel = se.ActiveSourceTag.StartsWith("violation-", StringComparison.Ordinal) ? "交通执法"
            : (se.ActiveSourceTag == "zone-push-entry" ? "路段规则" : "沿途遭遇");
        string sub = se.ActiveCategoryLabel + " · " + sourceLabel;
        LabelColored(new Rect(panel.x + 44f * s, panel.y + 20f * s, pw - 88f * s, 20f * s), sub, _smallMuted, accent);
        Label(new Rect(panel.x + 44f * s, panel.y + 40f * s, pw - 88f * s, 42f * s), se.ActiveTitle, _modalTitle);
        Label(new Rect(panel.x + 28f * s, panel.y + 88f * s, pw - 56f * s, 46f * s), se.ActiveSubtitle, _wrapBody);

        float y = panel.y + 142f * s;
        LastChoiceButtonCount = Mathf.Min(4, n);
        for (int i = 0; i < n; i++)
        {
            Rect row = new Rect(panel.x + 28f * s, y, pw - 56f * s, rowH);
            if (i < LastChoiceButtonCenters.Length) LastChoiceButtonCenters[i] = row.center;
            if (row.yMax > panel.yMax - 48f * s) break;
            bool hover = row.Contains(Event.current.mousePosition);
            DrawRounded(row, hover ? new Color(1f, 1f, 1f, 0.11f) : new Color(1f, 1f, 1f, 0.05f),
                hover ? new Color(Teal.r, Teal.g, Teal.b, 0.55f) : new Color(1f, 1f, 1f, 0.12f), 12f * s);
            EnsureExtraCenterStyles();
            LastEventOptionRowsDrawn++;
            DrawCircle(new Vector2(row.x + 32f * s, row.y + row.height * 0.5f), 15f * s, new Color(0.10f, 0.12f, 0.14f, 0.95f));
            LabelColored(new Rect(row.x + 16f * s, row.y + row.height * 0.5f - 14f * s, 32f * s, 28f * s), (i + 1).ToString(CultureInfo.InvariantCulture), _badgeDigit, accent);
            Label(new Rect(row.x + 58f * s, row.y + 6f * s, row.width - 70f * s, 26f * s), FitText(_optionTitle, se.GetChoiceLabel(i), row.width - 70f * s), _optionTitle);
            LabelColored(new Rect(row.x + 58f * s, row.y + 33f * s, row.width - 70f * s, 22f * s), FitText(_optionDesc, se.GetChoiceConsequence(i), row.width - 70f * s), _optionDesc, new Color(0.80f, 0.83f, 0.85f, 1f));
            if (GUI.Button(row, GUIContent.none, GUIStyle.none))
            {
                ml.ChooseActiveOption(i);
                return;
            }
            y += rowH + 10f * s;
        }

        // 底部超时进度条 + 提示
        float frac = se.ChoiceDurationSec > 0f ? Mathf.Clamp01(se.ChoicesLeftSec / se.ChoiceDurationSec) : 0f;
        Rect tbg = new Rect(panel.x + 28f * s, panel.yMax - 40f * s, pw - 56f * s, 4f * s);
        DrawRect(tbg, new Color(1f, 1f, 1f, 0.12f));
        DrawRect(new Rect(tbg.x, tbg.y, tbg.width * frac, tbg.height), frac < 0.3f ? Bad : Teal);
        string hintPre = touchEv ? "点击选项作答" : ("按 1–" + Mathf.Min(4, n) + " 或点击选择");
        Label(new Rect(panel.x + 28f * s, panel.yMax - 32f * s, pw - 56f * s, 22f * s),
            FitText(_smallMuted, hintPre + " · 停车思考 · 超时走稳妥项（剩 " + Mathf.Max(0f, se.ChoicesLeftSec).ToString("0.0", CultureInfo.InvariantCulture) + "s）", pw - 56f * s), _smallMuted);
    }

    private void DrawAutoBanner(CityMainlineDirector ml, float w, float h, float s)
    {
        var se = ml.Session;
        int mc = se.ActiveMicroResponseCount;
        if (mc <= 0)
        {
            float pw0 = Mathf.Min(w - 80f * s, 600f * s);
            // 位于音频字幕条（约 h-232）上方，与底部 Callout（h-242）不重叠
            Rect r0 = new Rect(w * 0.5f - pw0 * 0.5f, h - 334f * s, pw0, 74f * s);
            DrawRounded(r0, new Color(0.05f, 0.065f, 0.08f, 0.93f), new Color(Amber.r, Amber.g, Amber.b, 0.42f), 10f * s);
            LabelColored(new Rect(r0.x + 14f * s, r0.y + 6f * s, r0.width - 28f * s, 20f * s), se.ActiveTitle + "（已生效）", _smallMuted, Amber);
            Label(new Rect(r0.x + 14f * s, r0.y + 27f * s, r0.width - 28f * s, r0.height - 32f * s), se.LastResolvedText, _wrapBody);
            return;
        }

        // W4 / ES-003 微应对横幅：PC 非触屏保持底部居中；触屏移至左栏安全区（与 Callout/领航/踏板/速度表零重叠，不压正前方车头）
        bool microTouch = IsTouchLayoutForMath();
        LastMicroTouchMode = microTouch;
        int shown = Mathf.Min(3, mc);
        Rect r = MicroBannerRect(w, h, s, microTouch);
        float pw = r.width;
        float bh = r.height;
        DrawRounded(r, new Color(0.05f, 0.065f, 0.08f, 0.94f), new Color(Amber.r, Amber.g, Amber.b, 0.46f), 10f * s);
        LabelColored(new Rect(r.x + 14f * s, r.y + 8f * s, r.width - 224f * s, 20f * s), se.ActiveTitle + "（已生效）", _smallMuted, Amber);
        LabelColored(new Rect(r.xMax - 212f * s, r.y + 8f * s, 198f * s, 20f * s), "微应对不改事件结果", _smallMuted, Teal);
        Label(new Rect(r.x + 14f * s, r.y + 30f * s, r.width - 28f * s, 26f * s), FitText(_body, se.LastResolvedText, r.width - 28f * s), _body);

        float gap = 8f * s;
        float bw = (r.width - 28f * s - gap * (shown - 1)) / shown;
        float by = r.y + 62f * s;
        LastMicroButtonCount = shown;
        for (int i = 0; i < shown; i++)
        {
            Rect btn = new Rect(r.x + 14f * s + i * (bw + gap), by, bw, 64f * s);
            LastMicroButtonCenters[i] = btn.center;
            bool used = se.IsMicroResponseUsed(i);
            bool hover = btn.Contains(Event.current.mousePosition);
            Color fill = used ? new Color(Teal.r, Teal.g, Teal.b, hover ? 0.26f : 0.16f)
                : (hover ? new Color(1f, 1f, 1f, 0.12f) : new Color(1f, 1f, 1f, 0.05f));
            DrawRounded(btn, fill, used ? new Color(Teal.r, Teal.g, Teal.b, 0.7f) : new Color(1f, 1f, 1f, 0.18f), 8f * s);
            string text = microTouch ? se.GetMicroResponseAction(i) : ((i + 1).ToString(CultureInfo.InvariantCulture) + " · " + se.GetMicroResponseAction(i));
            LabelColored(new Rect(btn.x + 6f * s, btn.y + 18f * s, btn.width - 12f * s, 28f * s),
                FitText(_button, text, btn.width - 12f * s), _button, used ? Teal : Ink);
            if (GUI.Button(btn, GUIContent.none, GUIStyle.none))
            {
                ml.OfferMicroResponse(i);
                break;
            }
        }

        bool hasFb = !string.IsNullOrEmpty(se.CurrentBannerMicroFeedback);
        string foot = hasFb
            ? ("回应：" + se.CurrentBannerMicroFeedback)
            : (microTouch ? "点击上方按钮微应对 · 只改即时反馈，不改数值与走向" : ("按 1–" + shown + " 或点击上方微应对 · 只改即时反馈，不改数值与走向"));
        LabelColored(new Rect(r.x + 14f * s, r.y + 132f * s, r.width - 28f * s, 28f * s), FitText(_smallMuted, foot, r.width - 28f * s),
            _smallMuted, hasFb ? Teal : Muted);
    }
}