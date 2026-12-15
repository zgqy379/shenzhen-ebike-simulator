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
    private float _dpiScale = 2f;
    private float _marginPx;
    private float _gapPx;
    private float _throttleSizePx;
    private float _brakeSizePx;
    private float _steerRadiusPx;

    private RectTransform _leftArea;
    private RectTransform _throttleRect;
    private RectTransform _brakeRect;
    private Sprite _circleSprite;
    private Font _labelFont;

    private float _appliedRightInset = -1f;
    private float _appliedBottomInset = -1f;
    private float _appliedTopInset = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (FindObjectOfType<M0TouchControls>() != null) return;
        if (FindObjectOfType<RiderController>() == null) return; // 仅 M0 骑行场景

        if (HasCommandLineArg("-m0-touch-off")) return;

        bool forceOn = HasCommandLineArg("-m0-touch-on");
        if (!forceOn && !Application.isMobilePlatform) return;

        var go = new GameObject("M0TouchControls");
        go.AddComponent<M0TouchControls>();
    }

    private static bool HasCommandLineArg(string name)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private void Awake()
    {
        float dpi = Screen.dpi;
        if (dpi <= 0f) dpi = 320f; // 个别设备取不到 DPI 时按常见平板密度兜底
        _dpiScale = dpi / 160f;

        _marginPx = 24f * _dpiScale;
        _gapPx = 20f * _dpiScale;
        _throttleSizePx = 92f * _dpiScale;
        _brakeSizePx = 80f * _dpiScale;
        _steerRadiusPx = 56f * _dpiScale;

        _circleSprite = CreateCircleSprite();
        _labelFont = GetBuiltinFont();

        EnsureEventSystem();
        BuildCanvas();
        ApplySafeArea(force: true);

        M0TouchState.ControlsVisible = true;
        M0TouchState.ResetInput();
    }

    private void OnDestroy()
    {
        M0TouchState.ControlsVisible = false;
        M0TouchState.ResetInput();
    }

    private void Update()
    {
        // 旋转 / 折叠 / 安全区变化时 Screen.safeArea 会变，每帧轻量同步内边距。
        ApplySafeArea(force: false);
    }

    // ---------- 构建 ----------

    private void BuildCanvas()
    {
        var canvasGo = new GameObject("M0TouchCanvas", typeof(RectTransform));
        canvasGo.transform.SetParent(transform, false);

        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100; // 位于最上层接收触摸；M0Hud 是 IMGUI，只绘制不拦截。

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        scaler.scaleFactor = 1f;
        canvasGo.AddComponent<GraphicRaycaster>();

        RectTransform canvasRect = canvas.GetComponent<RectTransform>();
        canvasRect.anchorMin = Vector2.zero;
        canvasRect.anchorMax = Vector2.one;
        canvasRect.sizeDelta = Vector2.zero;

        // 左半屏转向热区（透明但可射线检测）。
        _leftArea = CreateUiObject("LeftSteerArea", canvasRect);
        Stretch(_leftArea);
        var leftImage = _leftArea.gameObject.AddComponent<Image>();
        // alpha 不能为 0：完全透明的 Graphic 仍可射线检测，但 0.001 更稳妥地避开裁剪优化。
        leftImage.color = new Color(1f, 1f, 1f, 0.001f);
        leftImage.raycastTarget = true;
        var steerPad = _leftArea.gameObject.AddComponent<M0TouchSteerPad>();

        // 动态摇杆的底座与 knob 挂在 Canvas 根，按下时按屏幕坐标定位。
        RectTransform steerBase = MakeCircle(
            "SteerBase", canvasRect, 132f * _dpiScale, new Color(1f, 1f, 1f, 0.16f), raycastTarget: false);
        RectTransform steerKnob = MakeCircle(
            "SteerKnob", steerBase, 60f * _dpiScale, new Color(1f, 1f, 1f, 0.34f), raycastTarget: false);
        steerKnob.anchoredPosition = Vector2.zero;
        steerPad.Configure(steerBase, steerKnob, _steerRadiusPx);

        // 右下刹车在油门左侧，两个都是按住型按钮。
        _brakeRect = MakeHoldButton(
            canvasRect, "BrakeButton", "刹车", _brakeSizePx,
            new Color(0.86f, 0.27f, 0.24f, 0.42f), M0TouchHoldKind.Brake);
        _throttleRect = MakeHoldButton(
            canvasRect, "ThrottleButton", "油门", _throttleSizePx,
            new Color(0.18f, 0.72f, 0.36f, 0.42f), M0TouchHoldKind.Throttle);
    }

    private RectTransform MakeHoldButton(
        RectTransform parent, string name, string label, float size, Color color, M0TouchHoldKind kind)
    {
        RectTransform rect = MakeCircle(name, parent, size, color, raycastTarget: true);

        RectTransform labelRect = CreateUiObject("Label", rect);
        Stretch(labelRect);
        var text = labelRect.gameObject.AddComponent<Text>();
        text.text = label;
        text.font = _labelFont;
        text.fontSize = Mathf.RoundToInt(size * 0.30f);
        text.alignment = TextAnchor.MiddleCenter;
        text.color = Color.white;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;

        var button = rect.gameObject.AddComponent<M0TouchHoldButton>();
        button.Configure(kind, color);
        return rect;
    }

    private RectTransform MakeCircle(
        string name, Transform parent, float size, Color color, bool raycastTarget)
    {
        RectTransform rect = CreateUiObject(name, parent);
        rect.sizeDelta = new Vector2(size, size);

        var image = rect.gameObject.AddComponent<Image>();
        image.sprite = _circleSprite;
        image.type = Image.Type.Simple;
        image.color = color;
        image.raycastTarget = raycastTarget;
        return rect;
    }

    private static RectTransform CreateUiObject(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        return rect;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.sizeDelta = Vector2.zero;
    }

    private void ApplySafeArea(bool force)
    {
        Rect safe = Screen.safeArea;
        float rightInset = (Screen.width - safe.xMax) + _marginPx;
        float bottomInset = safe.yMin + _marginPx;
        float topInset = Screen.height - safe.yMax;

        if (!force &&
            Mathf.Approximately(rightInset, _appliedRightInset) &&
            Mathf.Approximately(bottomInset, _appliedBottomInset) &&
            Mathf.Approximately(topInset, _appliedTopInset))
        {
            return;
        }

        _appliedRightInset = rightInset;
        _appliedBottomInset = bottomInset;
        _appliedTopInset = topInset;

        if (_throttleRect != null)
        {
            _throttleRect.anchorMin = new Vector2(1f, 0f);
            _throttleRect.anchorMax = new Vector2(1f, 0f);
            _throttleRect.pivot = new Vector2(1f, 0f);
            _throttleRect.anchoredPosition = new Vector2(-rightInset, bottomInset);
        }

        if (_brakeRect != null)
        {
            // 刹车放在油门左侧；尺寸不同，底部抬高半个直径差，让两个圆视觉中心对齐。
            float brakeCenterY = bottomInset + (_throttleSizePx - _brakeSizePx) * 0.5f;
            _brakeRect.anchorMin = new Vector2(1f, 0f);
            _brakeRect.anchorMax = new Vector2(1f, 0f);
            _brakeRect.pivot = new Vector2(1f, 0f);
            _brakeRect.anchoredPosition = new Vector2(
                -(rightInset + _throttleSizePx + _gapPx), brakeCenterY);
        }

        if (_leftArea != null)
        {
            _leftArea.offsetMin = new Vector2(0f, safe.yMin);
            _leftArea.offsetMax = new Vector2(0f, -topInset);
        }
    }

    private void EnsureEventSystem()
    {
        if (FindObjectOfType<EventSystem>() != null) return;

        var eventGo = new GameObject("EventSystem");
        eventGo.AddComponent<EventSystem>();
        // 工程当前 activeInputHandler=0（旧 Input Manager），StandaloneInputModule 可用；
        // 若以后切到新 Input System 独占，需要在这里换成 InputSystemUIInputModule（M1 输入统一时处理）。
        eventGo.AddComponent<StandaloneInputModule>();
    }

    private static Font GetBuiltinFont()
    {
        // Unity 2022 起内置字体改名为 LegacyRuntime.ttf，旧名 Arial.ttf 作为兜底。
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (font == null) font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        return font;
    }

    private static Sprite CreateCircleSprite()
    {
        const int size = 96;
        const float radius = size * 0.5f;

        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.wrapMode = TextureWrapMode.Clamp;
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) - radius;
                float dy = (y + 0.5f) - radius;
                float distance = Mathf.Sqrt(dx * dx + dy * dy);
                float coverage = Mathf.Clamp01(radius - distance + 0.5f); // 约 1px 抗锯齿边
                byte alpha = (byte)Mathf.RoundToInt(coverage * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, alpha);
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply();
        return Sprite.Create(
            texture,
            new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f),
            100f);
    }
}
