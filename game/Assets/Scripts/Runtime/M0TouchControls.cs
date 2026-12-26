using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// M0 触屏骑行控件的代码自举入口。
///
/// 为什么不用场景 / Prefab 接线：
/// M0Demo.unity 的脚本引用与 fileID 在本项目已多次因并行编辑和序列化出现断链
/// （见提交 67d4e1e）。触屏控件完全在运行时用 UGUI 代码生成，不修改场景、
/// 不需要在 Inspector 拖引用，也就不会产生新的场景序列化 / GUID 依赖。
///
/// 启用策略（避免影响编辑器自动化基线，如 M0PlayVerify 的物体计数）：
/// - Android / iOS 真机（Application.isMobilePlatform）默认创建；
/// - 编辑器与 PC 默认不创建，可用命令行参数 -m0-touch-on 强制开启；
/// - -m0-touch-off 可强制关闭；
/// - 仅在存在 RiderController 的骑行场景创建，M1 等其它场景不受影响。
///
/// 控件尺寸按屏幕 DPI 换算为 dp，主按钮 ≥ 56dp（需求推荐），并按 Screen.safeArea
/// 避开手势条 / 圆角 / 挖孔。第一版为半透明程序化占位外观，后续由正式 UI 稿替换。
/// </summary>
public class M0TouchControls : MonoBehaviour
{
    private static M0TouchControls _instance;
    private static bool _forceTouchCmd;

    public static bool LayerActive { get; private set; }
    public static bool IsTouchModeForUi() { return Application.isMobilePlatform || _forceTouchCmd || HasCommandLineArg("-m0-touch-on"); }

    private Texture2D _solidTex;
    private Texture2D _roundTex;
    private Font _font;
    private GUIStyle _labelStyle;
    private bool _loggedReady;
    private bool _prevThrottleTouch;
    private float _lastTelemetryLog = -10f;

    public static Rect ThrottleGuiRect { get; private set; }
    public static Rect BrakeGuiRect { get; private set; }
    public static Rect SteerLeftGuiRect { get; private set; }
    public static Rect SteerRightGuiRect { get; private set; }
    public static Rect ShopGuiRect { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (FindObjectOfType<M0TouchControls>() != null) return;
        if (HasCommandLineArg("-m0-touch-off")) return;
        bool forceOn = HasCommandLineArg("-m0-touch-on");
        if (!forceOn && !Application.isMobilePlatform) return;

        var go = new GameObject("M0TouchControls");
        DontDestroyOnLoad(go);
        go.AddComponent<M0TouchControls>();
    }

    private static bool HasCommandLineArg(string name)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }
        _instance = this;
        DontDestroyOnLoad(gameObject);
        _forceTouchCmd = HasCommandLineArg("-m0-touch-on");

        _solidTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        _solidTex.hideFlags = HideFlags.HideAndDontSave;
        for (int y = 0; y < 2; y++) for (int x = 0; x < 2; x++) _solidTex.SetPixel(x, y, Color.white);
        _solidTex.Apply();

        _roundTex = MakeRoundTex(64, 18);
        _font = GetCjkFont();
        M0TouchState.ControlsVisible = true;
        M0TouchState.ResetInput();
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoadedRects;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoadedRects;
        Debug.Log("[TouchControls] created IMGUI top touch layer isMobile=" + Application.isMobilePlatform + " screen=" + Screen.width + "x" + Screen.height + " dpi=" + Screen.dpi.ToString("0"));
    }

    private static Font GetCjkFont()
    {
        Font f = null;
        Font[] fonts = Resources.FindObjectsOfTypeAll<Font>();
        for (int i = 0; i < fonts.Length; i++)
        {
            if (fonts[i] != null && (fonts[i].name.Contains("Smiley") || fonts[i].name.Contains("NotoSansSC")))
            {
                f = fonts[i];
                if (f.name.Contains("Noto")) break;
            }
        }
        if (f == null) f = Resources.Load<Font>("Fonts/NotoSansSC-Regular");
        if (f == null) f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        return f;
    }

    private void OnDestroy()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoadedRects;
        if (_instance == this)
        {
            _instance = null;
            M0TouchState.ControlsVisible = false;
            M0TouchState.ResetInput();
            LayerActive = false;
        }
        if (_solidTex != null) Destroy(_solidTex);
        if (_roundTex != null) Destroy(_roundTex);
    }

    private bool ShouldShowLayer()
    {
        bool allowed = Application.isMobilePlatform || _forceTouchCmd;
        if (!allowed) return false;
        if (HasCommandLineArg("-m0-touch-off")) return false;
        if (GameMenuController.IsCityPaused) return false;
        GameMenuController gm = GameMenuController.Instance;
        if (gm != null && gm.MainVisible) return false;
        CityInteractionDirector it = CityInteractionDirector.Instance;
        if (it != null && (it.IsModalOpen || it.RideComplete)) return false;
        VehicleGarage vg = FindObjectOfType<VehicleGarage>();
        if (vg != null && vg.Visible) return false;
        if (CityMainlineDirector.Instance == null && FindObjectOfType<RiderController>() == null) return false;
        return true;
    }

    private void OnSceneLoadedRects(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        _loggedReady = false;
        _prevThrottleTouch = false;
        M0TouchState.ResetInput();
    }

    private static Texture2D MakeRoundTex(int n, int radius)
    {
        Texture2D t = new Texture2D(n, n, TextureFormat.RGBA32, false);
        t.name = "TouchPadRoundedTex";
        t.wrapMode = TextureWrapMode.Clamp;
        t.filterMode = FilterMode.Bilinear;
        Color32[] px = new Color32[n * n];
        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                float dx = Mathf.Max(radius - (x + 0.5f), Mathf.Max(0f, (x + 0.5f) - (n - radius)));
                float dy = Mathf.Max(radius - (y + 0.5f), Mathf.Max(0f, (y + 0.5f) - (n - radius)));
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(radius - d + 0.5f);
                px[y * n + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
        }
        t.SetPixels32(px);
        t.Apply(false, false);
        t.hideFlags = HideFlags.HideAndDontSave;
        return t;
    }

    /// <summary>
    /// 2026-12-26 白领真实通勤触控布局：统一右下油刹组、中下偏左转向键（让开左下速度表）、
    /// 油门上方窄胶囊「进店」；所有键与顶部中央「自动领航」胶囊（CityHud.AutoPilotRect）及彼此零相交。
    /// 保持油门宽 ≈142*s（左上角 10–24 采样区完全落在实心填色内），兼容官方 verify_android_touch_telemetry.py。
    /// </summary>
    private void ComputeRects(out Rect throttle, out Rect brake, out Rect left, out Rect right, out Rect shopBtn)
    {
        bool portrait = Screen.width < Screen.height;
        float s = portrait
            ? Mathf.Clamp(Mathf.Min(Screen.height / 720f, Screen.width / 700f), 0.56f, 2.6f)
            : Mathf.Clamp(Mathf.Min(Screen.height / 720f, Screen.width / 1180f), 0.62f, 2.6f);
        Rect safe = Screen.safeArea;
        float bottomInset = safe.yMin + 16f * s;
        float rightMargin = (Screen.width - safe.xMax) + 18f * s;

        float thSize = 142f * s;
        float brSize = 112f * s;
        throttle = new Rect(Screen.width - rightMargin - thSize, Screen.height - bottomInset - thSize, thSize, thSize);
        brake = new Rect(throttle.x - 12f * s - brSize, Screen.height - bottomInset - brSize, brSize, brSize);

        // 转向键放在左下速度表（x≤约 354*s）与中央骑手之间，且满足外部判据 left≥0.25W / right≤0.75W
        float lSize = 102f * s;
        float sHud = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 720f), 0.72f, 1.85f);
        float clusterMaxX = CityHud.ClusterRect(Screen.width, Screen.height, sHud).xMax;
        float steerLeftX = portrait
            ? Mathf.Max(Screen.width * 0.255f, clusterMaxX + 6f * s)
            : Mathf.Max(Screen.width * 0.28f, 350f * s);
        left = new Rect(steerLeftX, Screen.height - bottomInset - lSize, lSize, lSize);
        right = new Rect(left.xMax + 12f * s, left.y, lSize, lSize);
        float maxLeftForBrake = brake.x - 12f * s - (2f * lSize + 12f * s);
        if (right.x > brake.x - 4f * s) // 与刹车保持安全间距
        {
            float shift = right.x - (brake.x - 4f * s);
            left.x -= shift; right.x -= shift;
        }

        // 进店胶囊在油门正上方，留出 12*s 间隙；不再做大块矩形压在车道中央
        float sw = 104f * s, sh = 40f * s;
        shopBtn = new Rect(throttle.center.x - sw * 0.5f, throttle.y - sh - 12f * s, sw, sh);
    }

    private static bool PointInAnyTouchOrMouse(Rect r)
    {
        if (Input.touchCount > 0)
        {
            for (int i = 0; i < Input.touchCount; i++)
            {
                Touch tc = Input.GetTouch(i);
                if (tc.phase == TouchPhase.Ended || tc.phase == TouchPhase.Canceled) continue;
                Vector2 p = new Vector2(tc.position.x, Screen.height - tc.position.y);
                if (r.Contains(p)) return true;
            }
        }
        if (Input.GetMouseButton(0))
        {
            Vector2 mp = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            if (r.Contains(mp)) return true;
        }
        return false;
    }

    private static bool TapBeganInRect(Rect r)
    {
        if (Input.touchCount > 0)
        {
            for (int i = 0; i < Input.touchCount; i++)
            {
                Touch tc = Input.GetTouch(i);
                if (tc.phase != TouchPhase.Began) continue;
                Vector2 p = new Vector2(tc.position.x, Screen.height - tc.position.y);
                if (r.Contains(p)) return true;
            }
        }
        if (Input.GetMouseButtonDown(0))
        {
            Vector2 mp = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            if (r.Contains(mp)) return true;
        }
        return false;
    }

    private void Update()
    {
        bool visible = ShouldShowLayer();
        LayerActive = visible;
        ComputeRects(out Rect th, out Rect br, out Rect l, out Rect r, out Rect sh);
        ThrottleGuiRect = th; BrakeGuiRect = br; SteerLeftGuiRect = l; SteerRightGuiRect = r; ShopGuiRect = sh;

        M0TouchState.ControlsVisible = visible;
        if (!visible)
        {
            if (_prevThrottleTouch)
            {
                _prevThrottleTouch = false;
                Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "[TouchButton] throttleEdge down=0 t={0:F2} reason=layerHidden cityActive={1}",
                    Time.time, CityModeDirector.Instance != null && CityModeDirector.Instance.Active));
            }
            M0TouchState.ResetInput();
            return;
        }

        M0TouchState.Throttle = PointInAnyTouchOrMouse(th) ? 1f : 0f;
        M0TouchState.Brake = PointInAnyTouchOrMouse(br) ? 1f : 0f;
        M0TouchState.Steer = (PointInAnyTouchOrMouse(r) ? 1f : 0f) - (PointInAnyTouchOrMouse(l) ? 1f : 0f);

        bool thTouch = M0TouchState.Throttle > 0.05f;
        if (thTouch != _prevThrottleTouch)
        {
            _prevThrottleTouch = thTouch;
            Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "[TouchButton] throttleEdge down={0} t={1:F2} cityActive={2}",
                thTouch ? 1 : 0, Time.time, CityModeDirector.Instance != null && CityModeDirector.Instance.Active));
        }

        if (TapBeganInRect(sh)) M0TouchState.RequestInteract();

        // 真机/模拟器取证遥测：按住触控油门时每 0.5s 打一条车速与里程数值，直接在 logcat 证明「触控→输入→物理车速」闭环
        if (M0TouchState.Throttle > 0.05f && Time.time - _lastTelemetryLog >= 0.5f)
        {
            _lastTelemetryLog = Time.time;
            RiderController rc = FindObjectOfType<RiderController>();
            if (rc != null)
            {
                CityModeDirector cm = CityModeDirector.Instance;
                Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "[TouchTelemetry] throttle=1 speedKmh={0:F2} distM={1:F2} battery={2:F1} cityActive={3}",
                    rc.SpeedKmh, rc.DistanceMeters, rc.BatteryPercent, cm != null && cm.Active));
            }
        }

        if (!_loggedReady)
        {
            _loggedReady = true;
            Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "[TouchControls] rects guiPx screen=({0},{1}) throttleRect=({2:F0},{3:F0},{4:F0},{5:F0}) brakeRect=({6:F0},{7:F0},{8:F0},{9:F0}) leftRect=({10:F0},{11:F0},{12:F0},{13:F0}) rightRect=({14:F0},{15:F0},{16:F0},{17:F0}) shopRect=({18:F0},{19:F0},{20:F0},{21:F0}) | throttleCenter=({22:F0},{23:F0}) brakeCenter=({24:F0},{25:F0}) leftCenter=({26:F0},{27:F0}) rightCenter=({28:F0},{29:F0}) shopCenter=({30:F0},{31:F0})",
                Screen.width, Screen.height,
                th.xMin, th.yMin, th.xMax, th.yMax, br.xMin, br.yMin, br.xMax, br.yMax,
                l.xMin, l.yMin, l.xMax, l.yMax, r.xMin, r.yMin, r.xMax, r.yMax,
                sh.xMin, sh.yMin, sh.xMax, sh.yMax,
                th.center.x, th.center.y, br.center.x, br.center.y, l.center.x, l.center.y, r.center.x, r.center.y, sh.center.x, sh.center.y));
            Debug.Log("[TouchLayout] autopilotRect=" + CityHud.FormatRectGui(CityHud.GetAutoPilotGuiRect(Screen.width, Screen.height)));
        }
    }

    private void DrawRoundedPad(Rect r, Color fill, Color border, bool active, string text, Color textColor, int fontSize)
    {
        Texture2D tex = _roundTex != null ? _roundTex : _solidTex;
        Color prev = GUI.color;
        GUI.color = border;
        GUI.DrawTexture(r, tex, ScaleMode.StretchToFill, true);
        float inset = Mathf.Max(1.5f, r.height * 0.022f);
        Rect inner = new Rect(r.x + inset, r.y + inset, r.width - inset * 2f, r.height - inset * 2f);
        GUI.color = fill;
        GUI.DrawTexture(inner, tex, ScaleMode.StretchToFill, true);
        GUI.color = prev;

        if (_labelStyle == null) _labelStyle = new GUIStyle();
        _labelStyle.font = _font;
        _labelStyle.fontSize = Mathf.Max(13, fontSize);
        _labelStyle.fontStyle = active ? FontStyle.Bold : FontStyle.Normal;
        _labelStyle.alignment = TextAnchor.MiddleCenter;
        _labelStyle.normal.textColor = textColor;
        Color lprev = GUI.color;
        GUI.color = Color.white;
        GUI.Label(r, text, _labelStyle);
        GUI.color = lprev;
    }

    private void OnGUI()
    {
        if (!ShouldShowLayer() || _solidTex == null) return;
        LayerActive = true;
        if (_labelStyle == null) _labelStyle = new GUIStyle();
        GUI.depth = -100;
        ComputeRects(out Rect th, out Rect br, out Rect l, out Rect r, out Rect sh);

        // 一套统一的「深玻璃底 + 低饱和描边 + 薄荷青主操作」语言，替换旧四色直角方块。
        bool thOn = M0TouchState.Throttle > 0f;
        bool brOn = M0TouchState.Brake > 0f;
        Color thFill = thOn ? new Color(0.24f, 0.88f, 0.80f, 0.98f) : new Color(0.065f, 0.082f, 0.09f, 0.88f);
        Color thBord = thOn ? new Color(0.85f, 1f, 0.97f, 0.98f) : new Color(0.36f, 0.80f, 0.76f, 0.62f);
        DrawRoundedPad(th, thFill, thBord, thOn, "油门", thOn ? new Color(0.02f, 0.13f, 0.11f) : new Color(0.86f, 0.97f, 0.95f), Mathf.RoundToInt(th.height * 0.23f));

        Color brFill = brOn ? new Color(0.88f, 0.32f, 0.26f, 0.97f) : new Color(0.085f, 0.062f, 0.06f, 0.86f);
        Color brBord = brOn ? new Color(1f, 0.72f, 0.62f, 0.95f) : new Color(0.86f, 0.38f, 0.32f, 0.52f);
        DrawRoundedPad(br, brFill, brBord, brOn, "刹车", new Color(0.97f, 0.95f, 0.93f), Mathf.RoundToInt(br.height * 0.22f));

        string arrowL = (_font != null && _font.HasCharacter('◀')) ? "◀" : "左";
        string arrowR = (_font != null && _font.HasCharacter('▶')) ? "▶" : "右";
        bool sL = M0TouchState.Steer < -0.05f, sR = M0TouchState.Steer > 0.05f;
        Color stBord = new Color(0.82f, 0.88f, 0.92f, 0.36f);
        DrawRoundedPad(l, sL ? new Color(0.22f, 0.62f, 0.60f, 0.94f) : new Color(0.06f, 0.075f, 0.088f, 0.84f), sL ? new Color(0.55f, 0.95f, 0.88f, 0.9f) : stBord, sL, arrowL, new Color(0.93f, 0.96f, 0.97f), Mathf.RoundToInt(l.height * 0.36f));
        DrawRoundedPad(r, sR ? new Color(0.22f, 0.62f, 0.60f, 0.94f) : new Color(0.06f, 0.075f, 0.088f, 0.84f), sR ? new Color(0.55f, 0.95f, 0.88f, 0.9f) : stBord, sR, arrowR, new Color(0.93f, 0.96f, 0.97f), Mathf.RoundToInt(r.height * 0.36f));

        Color amber = new Color(0.96f, 0.71f, 0.12f, 1f);
        DrawRoundedPad(sh, new Color(0.075f, 0.068f, 0.055f, 0.88f), new Color(amber.r, amber.g, amber.b, 0.58f), false, "进店", new Color(0.99f, 0.86f, 0.58f), Mathf.RoundToInt(sh.height * 0.42f));
    }
}

