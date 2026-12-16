using System;
using System.Collections.Generic;
using SZDQ.Events;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// M0 可玩闭环切片 PR-2/PR-3：事件 UGUI 呈现 + 结算卡。
///
/// 方案：规划/M0-五分钟可玩闭环方案-骑行事件结算.md（PR-2 / PR-3）。
/// 边界：
///   - 全部代码生成，不改 M0Demo.unity 与 prefab；
///   - 文案/层级/字号来自 <see cref="EventCueResolver"/>（Config/UI 数据），不在代码里写死事件文案；
///   - 选择按钮 ≥56dp，底部触控区留给油门/刹车，面板放在屏幕中下部；
///   - 结算卡：本轮用时/里程/最高速/钱包/状态/事件分支/见闻录 + 「再来一次」按钮。
/// </summary>
public sealed class M0EventOverlay : MonoBehaviour
{
    private const int SortingOrder = 110;

    /// <summary>结算卡出现后点「再来一次」时触发（由 M0EventRideBridge 订阅）。</summary>
    public event Action RestartClicked;

    private EventDirectorModule _events;
    private EventCueResolver _resolver;
    private Font _font;
    private float _dp;
    private RectTransform _safeRoot;
    private GameObject _panel;
    private Image _bannerBg;
    private Text _bannerText;
    private Text _subtitleText;
    private RectTransform _choiceColumn;
    private RectTransform _microColumn;
    private Text _toast;
    private GameObject _toastRoot;
    private float _toastUntil;
    private readonly List<GameObject> _spawned = new List<GameObject>();
    private readonly List<string> _choiceIds = new List<string>();
    private readonly List<RectTransform> _choiceRects = new List<RectTransform>();

    // 结算卡（PR-3）
    private GameObject _summaryRoot;
    private Text _summaryBody;
    private Text _summaryButtonLabel;

    /// <summary>当前选择按钮数量（测试/证据用）。</summary>
    public int ChoiceButtonCount { get; private set; }

    /// <summary>事件面板是否可见（测试/证据用）。</summary>
    public bool PanelVisible { get { return _panel != null && _panel.activeSelf; } }

    /// <summary>结算卡是否可见（测试/证据用）。</summary>
    public bool SummaryVisible { get { return _summaryRoot != null && _summaryRoot.activeSelf; } }

    /// <summary>结算卡正文（测试/证据用）。</summary>
    public string SummaryBodyText { get { return _summaryBody != null ? _summaryBody.text : string.Empty; } }

    public static M0EventOverlay Create(EventDirectorModule events, EventCueResolver resolver)
    {
        GameObject go = new GameObject("[M0EventOverlay]");
        M0EventOverlay overlay = go.AddComponent<M0EventOverlay>();
        overlay.Bind(events, resolver);
        return overlay;
    }

    private void Awake()
    {
        float dpi = Screen.dpi;
        if (dpi > 0f) _dp = dpi / 160f;
        else _dp = Screen.height / 720f;
        _dp = Mathf.Clamp(_dp, 1f, 2.4f); // 桌面 96dpi 不缩到 0.6（按钮会小到不可点）；平板按真实 DPI
        _font = GetFont();
        EnsureEventSystem();
        BuildCanvas();
        BuildPanel();
        BuildSummary();
    }

    public void Bind(EventDirectorModule events, EventCueResolver resolver)
    {
        Unsubscribe();
        _events = events;
        _resolver = resolver;
        if (_events != null && _events.Director != null)
        {
            _events.Director.Presented += OnPresented;
            _events.Director.Resolved += OnResolved;
        }
    }

    private void Unsubscribe()
    {
        if (_events != null && _events.Director != null)
        {
            _events.Director.Presented -= OnPresented;
            _events.Director.Resolved -= OnResolved;
        }
    }

    private void OnDestroy()
    {
        Unsubscribe();
    }

    private void Update()
    {
        if (_toastRoot != null && _toastRoot.activeSelf && Time.unscaledTime >= _toastUntil)
        {
            _toastRoot.SetActive(false);
        }
    }

    /// <summary>新一轮开始：收起事件面板、Toast 与结算卡。</summary>
    public void ResetForNewRun()
    {
        HidePanel();
        if (_toastRoot != null) _toastRoot.SetActive(false);
        HideSummary();
    }

    /// <summary>开发/测试用：点第一个选择（与按钮走同一条 OfferChoice 路径）。</summary>
    public bool AutoSelectFirst()
    {
        if (_events == null || _events.Director == null || _events.Director.Active == null) return false;
        EventDefinition def = _events.Director.Active.Def;
        if (def.Choices.Count == 0) return false;
        return _events.OfferChoice(def.Choices[0].Id);
    }

    private void OnPresented(EventDefinition def)
    {
        EventCue cue = _resolver != null ? _resolver.Resolve(def, HudTier.Large) : null;
        ShowEvent(def, cue);
    }

    private void OnResolved(EventOutcome outcome)
    {
        HidePanel();
        string text = string.IsNullOrEmpty(outcome.Text) ? "事件结束" : outcome.Text;
        if (outcome.WalletDeltaYuan != 0)
        {
            text += "　钱包 " + (outcome.WalletDeltaYuan > 0 ? "+" : "") + outcome.WalletDeltaYuan + " 元";
        }
        if (outcome.StatusDelta != 0)
        {
            text += "　状态 " + (outcome.StatusDelta > 0 ? "+" : "") + outcome.StatusDelta;
        }
        ShowToast(text);
    }

    private void ShowEvent(EventDefinition def, EventCue cue)
    {
        ClearSpawned();
        _panel.SetActive(true);

        BannerLevel level = cue != null ? cue.Level : BannerLevel.Info;
        _bannerBg.color = BannerColor(level);
        string title = cue != null && !string.IsNullOrEmpty(cue.Name) ? cue.Name : def.Name;
        _bannerText.text = "【" + LevelName(level) + "】" + title;

        string subtitle = cue != null && !string.IsNullOrEmpty(cue.Subtitle) ? cue.Subtitle : def.FeedbackSubtitle;
        _subtitleText.text = string.IsNullOrEmpty(subtitle) ? def.Name : subtitle;
        int fontDp = cue != null && cue.SubtitleFontDp > 0 ? cue.SubtitleFontDp : 18;
        _subtitleText.fontSize = Mathf.RoundToInt(fontDp * _dp);

        ChoiceButtonCount = 0;
        for (int i = 0; i < def.Choices.Count; i++)
        {
            EventChoice choice = def.Choices[i];
            string id = choice.Id;
            // 数字前缀 = 键盘快捷键提示（桌面键鼠与触控同等重要，需求 5.1）
            CreateActionButton(_choiceColumn, (i + 1) + "  " + choice.Label, 56f, 16f, delegate
            {
                if (_events != null) _events.OfferChoice(id);
            }, id);
            ChoiceButtonCount++;
        }

        for (int i = 0; i < def.MicroResponses.Count; i++)
        {
            EventMicroResponse micro = def.MicroResponses[i];
            string id = micro.Id;
            string feedback = micro.Text;
            CreateActionButton(_microColumn, micro.Action, 48f, 14f, delegate
            {
                if (_events != null && _events.OfferMicro(id)) ShowToast(feedback);
            }, micro.Id);
        }

        Canvas.ForceUpdateCanvases();
        for (int i = 0; i < _choiceRects.Count; i++)
        {
            RectTransform rect = _choiceRects[i];
            if (rect == null) continue;
            Vector3 center = rect.TransformPoint(rect.rect.center);
            Debug.Log("[M0Loop] 选择按钮 " + _choiceIds[i] + " 屏幕中心 (" + Mathf.RoundToInt(center.x) + ","
                + Mathf.RoundToInt(center.y) + ") 屏幕 " + Screen.width + "x" + Screen.height);
        }

        Debug.Log("[M0Loop] 事件界面已呈现 " + def.Id + "，选择按钮 " + ChoiceButtonCount
            + "，微应对 " + def.MicroResponses.Count);
    }

    private void HidePanel()
    {
        ClearSpawned();
        ChoiceButtonCount = 0;
        if (_panel != null) _panel.SetActive(false);
    }

    private void ClearSpawned()
    {
        for (int i = 0; i < _spawned.Count; i++)
        {
            if (_spawned[i] != null) Destroy(_spawned[i]);
        }
        _spawned.Clear();
        _choiceIds.Clear();
        _choiceRects.Clear();
    }

    private void ShowToast(string text)
    {
        if (_toast == null || _toastRoot == null) return;
        _toast.text = text;
        _toastRoot.SetActive(true);
        _toastUntil = Time.unscaledTime + 2.8f;
    }

    /// <summary>PR-3：显示本轮结算卡（body 为多行文本，buttonLabel 为再来一次按钮文案）。</summary>
    public void ShowSummary(string body, string buttonLabel)
    {
        if (_summaryRoot == null) return;
        if (_summaryBody != null) _summaryBody.text = body;
        if (_summaryButtonLabel != null) _summaryButtonLabel.text = buttonLabel;
        _summaryRoot.SetActive(true);
        Canvas.ForceUpdateCanvases();
        Debug.Log("[M0Loop] 结算卡已显示");
    }

    public void HideSummary()
    {
        if (_summaryRoot != null) _summaryRoot.SetActive(false);
    }

    // ---------- UGUI 构建 ----------

    private void BuildCanvas()
    {
        GameObject canvasGo = new GameObject("M0EventCanvas", typeof(RectTransform));
        canvasGo.transform.SetParent(transform, false);
        Canvas canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        canvasGo.AddComponent<GraphicRaycaster>();

        _safeRoot = CreateUiObject("SafeArea", canvas.transform);
        ApplySafeArea();

        // Toast：背景 Image 与文字必须分属两个物体（一个 GameObject 只能有一个 Graphic）。
        GameObject toastGo = new GameObject("Toast", typeof(RectTransform));
        RectTransform toastRect = (RectTransform)toastGo.transform;
        toastRect.SetParent(_safeRoot, false);
        toastRect.anchorMin = new Vector2(0.5f, 1f);
        toastRect.anchorMax = new Vector2(0.5f, 1f);
        toastRect.pivot = new Vector2(0.5f, 1f);
        toastRect.anchoredPosition = new Vector2(0f, -16f * _dp);
        toastRect.sizeDelta = new Vector2(560f * _dp, 48f * _dp);
        Image toastBg = toastGo.AddComponent<Image>();
        toastBg.color = new Color(0f, 0f, 0f, 0.72f);
        toastBg.raycastTarget = false;
        _toast = CreateText(toastRect, "ToastText", 16f, TextAnchor.MiddleCenter);
        Stretch(_toast.rectTransform, 8f * _dp, 4f * _dp);
        _toast.color = Color.white;
        toastGo.SetActive(false);
        _toastRoot = toastGo;
    }

    private void BuildPanel()
    {
        _panel = new GameObject("EventPanel", typeof(RectTransform));
        RectTransform panelRect = (RectTransform)_panel.transform;
        panelRect.SetParent(_safeRoot, false);
        panelRect.anchorMin = new Vector2(0.5f, 0.34f);
        panelRect.anchorMax = new Vector2(0.5f, 0.34f);
        panelRect.pivot = new Vector2(0.5f, 0f);
        float width = Mathf.Min(Screen.width - 48f * _dp, 720f * _dp);
        panelRect.sizeDelta = new Vector2(width, 0f);

        VerticalLayoutGroup layout = _panel.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset((int)(14f * _dp), (int)(14f * _dp), (int)(12f * _dp), (int)(12f * _dp));
        layout.spacing = 10f * _dp;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        ContentSizeFitter fitter = _panel.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        Image panelBg = _panel.AddComponent<Image>();
        panelBg.color = new Color(0.04f, 0.05f, 0.06f, 0.86f);

        // 横幅
        GameObject banner = new GameObject("Banner", typeof(RectTransform));
        RectTransform bannerRect = (RectTransform)banner.transform;
        bannerRect.SetParent(panelRect, false);
        LayoutElement bannerLayout = banner.AddComponent<LayoutElement>();
        bannerLayout.minHeight = 44f * _dp;
        bannerLayout.preferredHeight = 44f * _dp;
        _bannerBg = banner.AddComponent<Image>();
        _bannerText = CreateText(bannerRect, "BannerText", 17f, TextAnchor.MiddleLeft);
        Stretch(_bannerText.rectTransform, 12f * _dp, 4f * _dp);
        _bannerText.color = Color.white;

        // 字幕
        _subtitleText = CreateText(panelRect, "Subtitle", 18f, TextAnchor.MiddleCenter);
        LayoutElement subtitleLayout = _subtitleText.gameObject.AddComponent<LayoutElement>();
        subtitleLayout.minHeight = 50f * _dp;
        subtitleLayout.preferredHeight = 50f * _dp;
        _subtitleText.horizontalOverflow = HorizontalWrapMode.Wrap;
        _subtitleText.verticalOverflow = VerticalWrapMode.Truncate;

        // 选择按钮列
        _choiceColumn = CreateUiObject("Choices", panelRect);
        VerticalLayoutGroup choiceLayout = _choiceColumn.gameObject.AddComponent<VerticalLayoutGroup>();
        choiceLayout.spacing = 8f * _dp;
        choiceLayout.childForceExpandWidth = true;
        choiceLayout.childControlWidth = true;
        choiceLayout.childControlHeight = true;
        choiceLayout.childForceExpandHeight = false;
        ContentSizeFitter choiceFitter = _choiceColumn.gameObject.AddComponent<ContentSizeFitter>();
        choiceFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // 微应对按钮列（无微应对时不生成子物体，高度为 0）
        _microColumn = CreateUiObject("Micros", panelRect);
        VerticalLayoutGroup microLayout = _microColumn.gameObject.AddComponent<VerticalLayoutGroup>();
        microLayout.spacing = 6f * _dp;
        microLayout.childForceExpandWidth = true;
        microLayout.childControlWidth = true;
        microLayout.childControlHeight = true;
        microLayout.childForceExpandHeight = false;
        ContentSizeFitter microFitter = _microColumn.gameObject.AddComponent<ContentSizeFitter>();
        microFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        _panel.SetActive(false);
    }

    /// <summary>PR-3：结算卡（全屏半透明遮罩 + 居中卡片 + 再来一次按钮）。</summary>
    private void BuildSummary()
    {
        _summaryRoot = new GameObject("SummaryRoot", typeof(RectTransform));
        RectTransform rootRect = (RectTransform)_summaryRoot.transform;
        rootRect.SetParent(_safeRoot, false);
        Stretch(rootRect, 0f, 0f);
        Image dim = _summaryRoot.AddComponent<Image>();
        dim.color = new Color(0f, 0f, 0f, 0.55f);
        dim.raycastTarget = true;

        GameObject card = new GameObject("SummaryCard", typeof(RectTransform));
        RectTransform cardRect = (RectTransform)card.transform;
        cardRect.SetParent(rootRect, false);
        cardRect.anchorMin = new Vector2(0.5f, 0.5f);
        cardRect.anchorMax = new Vector2(0.5f, 0.5f);
        cardRect.pivot = new Vector2(0.5f, 0.5f);
        cardRect.sizeDelta = new Vector2(Mathf.Min(Screen.width - 64f * _dp, 640f * _dp), 0f);

        VerticalLayoutGroup layout = card.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset((int)(22f * _dp), (int)(22f * _dp), (int)(18f * _dp), (int)(18f * _dp));
        layout.spacing = 12f * _dp;
        layout.childForceExpandWidth = true;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandHeight = false;
        ContentSizeFitter fitter = card.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        Image cardBg = card.AddComponent<Image>();
        cardBg.color = new Color(0.06f, 0.07f, 0.09f, 0.96f);

        Text title = CreateText(cardRect, "SummaryTitle", 24f, TextAnchor.MiddleCenter);
        title.fontStyle = FontStyle.Bold;
        title.color = Color.white;
        title.text = "本轮结算";

        _summaryBody = CreateText(cardRect, "SummaryBody", 17f, TextAnchor.UpperLeft);
        _summaryBody.color = new Color(0.92f, 0.94f, 0.96f, 1f);
        _summaryBody.lineSpacing = 1.3f;
        _summaryBody.horizontalOverflow = HorizontalWrapMode.Wrap;
        _summaryBody.verticalOverflow = VerticalWrapMode.Overflow;
        LayoutElement bodyLayout = _summaryBody.gameObject.AddComponent<LayoutElement>();
        bodyLayout.minHeight = 230f * _dp;
        bodyLayout.preferredHeight = 230f * _dp;

        RectTransform labelRect;
        GameObject restart = CreateButton(cardRect, "RestartButton", "再来一次（R）", 56f, 17f, delegate
        {
            Action handler = RestartClicked;
            if (handler != null) handler();
        }, out labelRect);
        LayoutElement restartLayout = restart.GetComponent<LayoutElement>();
        restartLayout.minHeight = 56f * _dp;
        restartLayout.preferredHeight = 56f * _dp;
        _summaryButtonLabel = labelRect.GetComponent<Text>();

        _summaryRoot.SetActive(false);
    }

    private void CreateActionButton(RectTransform parent, string label, float heightDp, float fontDp, Action onClick, string id)
    {
        RectTransform labelRect;
        GameObject go = CreateButton(parent, "Action", label, heightDp, fontDp, onClick, out labelRect);
        _spawned.Add(go);
        _choiceIds.Add(id);
        _choiceRects.Add((RectTransform)go.transform);
    }

    private GameObject CreateButton(RectTransform parent, string name, string label, float heightDp, float fontDp, Action onClick, out RectTransform labelRect)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        RectTransform rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        LayoutElement layout = go.AddComponent<LayoutElement>();
        layout.minHeight = heightDp * _dp;
        layout.preferredHeight = heightDp * _dp;

        Image bg = go.AddComponent<Image>();
        bg.color = new Color(0.10f, 0.11f, 0.13f, 0.92f);

        Button button = go.AddComponent<Button>();
        button.targetGraphic = bg;
        button.onClick.AddListener(delegate
        {
            button.interactable = false;
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            onClick();
        });

        Text text = CreateText(rect, "Label", fontDp, TextAnchor.MiddleCenter);
        Stretch(text.rectTransform, 8f * _dp, 2f * _dp);
        text.text = label;
        text.color = Color.white;
        labelRect = text.rectTransform;
        return go;
    }

    private Text CreateText(RectTransform parent, string name, float fontDp, TextAnchor anchor)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        RectTransform rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        Text text = go.AddComponent<Text>();
        text.font = _font;
        text.fontSize = Mathf.RoundToInt(fontDp * _dp);
        text.alignment = anchor;
        text.raycastTarget = false;
        return text;
    }

    private static RectTransform CreateUiObject(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        RectTransform rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        return rect;
    }

    private static void Stretch(RectTransform rect, float horizontalPadding, float verticalPadding)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(horizontalPadding, verticalPadding);
        rect.offsetMax = new Vector2(-horizontalPadding, -verticalPadding);
    }

    private void ApplySafeArea()
    {
        Rect safe = Screen.safeArea;
        Vector2 min = safe.position;
        Vector2 max = safe.position + safe.size;
        min.x /= Screen.width;
        min.y /= Screen.height;
        max.x /= Screen.width;
        max.y /= Screen.height;
        _safeRoot.anchorMin = min;
        _safeRoot.anchorMax = max;
        _safeRoot.offsetMin = Vector2.zero;
        _safeRoot.offsetMax = Vector2.zero;
    }

    private void EnsureEventSystem()
    {
        if (FindObjectOfType<EventSystem>() != null) return;
        GameObject go = new GameObject("EventSystem");
        go.AddComponent<EventSystem>();
        go.AddComponent<StandaloneInputModule>();
    }

    private static Font GetFont()
    {
        // 事件文案是中文：优先系统 CJK 字体，取不到再退回引擎内置字体。
        Font font = Font.CreateDynamicFontFromOSFont(
            new[] { "Microsoft YaHei", "Noto Sans CJK SC", "Noto Sans SC", "Droid Sans Fallback", "PingFang SC", "Arial" }, 16);
        if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (font == null) font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        return font;
    }

    private static Color BannerColor(BannerLevel level)
    {
        switch (level)
        {
            case BannerLevel.Danger: return new Color(0.55f, 0.08f, 0.08f, 0.95f);
            case BannerLevel.Warn: return new Color(0.55f, 0.34f, 0.05f, 0.95f);
            case BannerLevel.Story: return new Color(0.22f, 0.14f, 0.40f, 0.95f);
            default: return new Color(0.08f, 0.20f, 0.36f, 0.95f);
        }
    }

    private static string LevelName(BannerLevel level)
    {
        switch (level)
        {
            case BannerLevel.Danger: return "危险";
            case BannerLevel.Warn: return "注意";
            case BannerLevel.Story: return "剧情";
            default: return "提示";
        }
    }
}