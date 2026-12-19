using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// P10 全界面入口补齐（Windows，OnGUI 玻璃拟态，得意黑 + Barlow）：
///   - 启动层：主菜单（开始骑行 / 角色与载具 / 见闻录与存档码 / 设置 / 退出游戏）；
///   - 菜单层：角色与载具选择（4 套下班装 + 5 款车漆，点击即实时预览并持久化）；
///   - 系统层：设置（自动/流畅/均衡/电影、静音、全屏/窗口）；
///   - 暂停层：城市模式 Esc 暂停（继续 / 角色与载具 / 设置 / 重新开始本程 / 返回主菜单）；
///   - 手机浮层由 CityHud 的 Tab 弹层承载（导航 / 消息 / 见闻·存档）。
/// 正常双击启动（无 -city / 探针参数）直接进入主菜单；-city 仍直达城市模式（保留 P8/P9 探针口径）。
/// 包内巡览：SZDQ_MENU_TOUR=1（菜单 4 图 → 开始骑行 → 城市暂停/设置/角色/手机 6 图，共 10 图）。
/// </summary>
[DefaultExecutionOrder(190)]
public sealed class GameMenuController : MonoBehaviour
{
    public const string MenuProbeEnv = "SZDQ_MENU_PROBE";
    public const string MenuTourEnv = "SZDQ_MENU_TOUR";
    public const string MenuFlag = "-menu";
    public const string QualityPrefKey = "szdq_menu_quality_v1";
    public const string MutedPrefKey = "szdq_menu_muted_v1";
    public const string FullscreenPrefKey = "szdq_menu_fullscreen_v1";
    public const string TourPrefix = "-cityshot-dir=";
    public const string TourShotsEnv = "SZDQ_CITY_SHOTS";

    private static readonly string[] QualityNames = { "自动", "流畅", "均衡", "电影" };
    private static readonly string[] QualityIds = { "auto", "smooth", "balanced", "cinema" };

    private static readonly Color Ink = new Color(0.91f, 0.93f, 0.94f, 1f);
    private static readonly Color Muted = new Color(0.60f, 0.64f, 0.68f, 1f);
    private static readonly Color Teal = new Color(0.18f, 0.77f, 0.71f, 1f);
    private static readonly Color TealDeep = new Color(0.02f, 0.14f, 0.12f, 1f);
    private static readonly Color Amber = new Color(1.00f, 0.69f, 0.13f, 1f);
    private static readonly Color Warm = new Color(1.00f, 0.54f, 0.24f, 1f);
    private static readonly Color Good = new Color(0.37f, 0.83f, 0.55f, 1f);
    private static readonly Color Bad = new Color(1.00f, 0.35f, 0.35f, 1f);

    private enum PanelKind { None, Loadout, Settings, Save }

    public static GameMenuController Instance { get; private set; }
    private static int _menuTourStage; // 0 无；1 菜单巡览中；2 等待城市巡览；3 已完成

    public bool MainVisible { get { return _mainOpen; } }
    public bool PauseOpen { get { return _pauseOpen; } }
    public bool SubPanelOpen { get { return _panel != PanelKind.None; } }
    public string PanelName { get { return _panel.ToString(); } }
    public static bool IsCityPaused { get { return Instance != null && Instance._pauseOpen; } }
    public bool Paused { get { return _pauseOpen; } }
    public float CurrentScale { get { return _scale; } }

    public string MenuItemsSummary
    {
        get { return string.Join(" | ", new[] { "开始骑行", "角色与载具", "见闻录与存档码", "设置", "退出游戏" }); }
    }

    public string PauseItemsSummary
    {
        get { return string.Join(" | ", new[] { "继续骑行", "角色与载具", "设置", "重新开始本程", "返回主菜单" }); }
    }

    public string PanelSummary
    {
        get
        {
            switch (_panel)
            {
                case PanelKind.Loadout:
                    return "角色与载具 | 骑手装扮 | 电鸡车漆 | " + RiderLoadout.GetOutfit(RiderLoadout.OutfitIndex).name
                        + " | " + RiderLoadout.GetPaint(RiderLoadout.PaintIndex).name;
                case PanelKind.Settings:
                    return "设置 | 画质 " + QualityNames[CurrentQualityChoice()] + " | 声音 " + (M0Sfx.Muted ? "静音" : "开启")
                        + " | 显示 " + (FullscreenDesired ? "全屏" : "窗口");
                case PanelKind.Save:
                    return "见闻录与存档码 | SZDQ1 | " + MenuSaveStore.SummaryLine(_saveData);
                default:
                    return "";
            }
        }
    }

    public P9BestFile SaveData { get { if (_saveData == null) _saveData = MenuSaveStore.Load(); return _saveData; } }
    public string SaveCodeText { get { return MenuSaveStore.BuildCode(SaveData); } }
    public string LastSaveMessage { get { return _saveMessage; } }

    public static P10Palette SnapshotForProbe()
    {
        P10Palette p = new P10Palette();
        p.hasInstance = Instance != null;
        p.mainVisible = Instance != null && Instance._mainOpen;
        p.pauseOpen = Instance != null && Instance._pauseOpen;
        p.panel = Instance != null ? Instance._panel.ToString() : "None";
        p.scale = Instance != null ? Instance._scale : 0f;
        return p;
    }

    private bool _mainOpen;
    private bool _pauseOpen;
    private bool _started;
    private bool _wasModalLastFrame;
    private PanelKind _panel = PanelKind.None;
    private bool _timeFrozen;
    private float _prevTimeScale = 1f;
    private float _scale = 1f;
    private bool _stylesReady;
    private float _styleScale = -1f;
    private Texture2D _whiteTex;
    private Texture2D _roundTex;
    private Texture2D _menuBg;
    private bool _menuBgTried;
    private Texture2D _menuGradTex;
    private Font _display;
    private Font _digits;

    private GUIStyle _title, _subtitle, _overline, _tagline, _body, _bodyMuted, _small, _smallMuted, _smallRight;
    private GUIStyle _itemTitle, _itemTitleOn, _itemDesc, _itemDescOn, _itemIndex, _itemIndexOn;
    private GUIStyle _panelTitle, _panelSub, _rowTitle, _rowDesc, _rowTag, _button, _buttonPrimary;
    private GUIStyle _codeStyle, _inputStyle, _statValue, _statLabel, _centerTitle, _centerMuted, _centerAccent, _noticeStyle;
    private GUIStyle _tabOn, _tabOff;

    private P9BestFile _saveData;
    private string _codeText = "";
    private string _importText = "";
    private bool _importOpen;
    private string _saveMessage = "";
    private string _notice = "";
    private float _noticeUntil;
    private string _tourDir = "";

    public struct P10Palette
    {
        public bool hasInstance;
        public bool mainVisible;
        public bool pauseOpen;
        public string panel;
        public float scale;
    }

    // ------------------------------------------------------------
    // 启动 / 挂载
    // ------------------------------------------------------------

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance != null) return;
        if (!ShouldAttach()) return;
        GameObject go = new GameObject("[GameMenuController]");
        go.AddComponent<GameMenuController>();
    }

    private static bool ForceRequested()
    {
        if (HasArg(MenuFlag)) return true;
        return Env(MenuProbeEnv) == "1" || Env(MenuTourEnv) == "1";
    }

    private static bool ShouldAttach()
    {
        bool force = ForceRequested();
        if (CityModeDirector.IsCityRequested)
            return force || !Application.isBatchMode || Env(MenuProbeEnv) == "1";
        if (force) return true;
        if (Application.isBatchMode) return false;
        if (AnySzdqProbeEnv()) return false;
        if (HasAutomationFlag()) return false;
        return true;
    }

    private void Awake()
    {
        Instance = this;
        DontDestroyOnLoad(gameObject);
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (Instance == this) Instance = null;
        if (_whiteTex != null) Destroy(_whiteTex);
        if (_roundTex != null) Destroy(_roundTex);
        if (_timeFrozen)
        {
            Time.timeScale = _prevTimeScale > 0.001f ? _prevTimeScale : 1f;
            M0Input.InputLocked = false;
            _timeFrozen = false;
        }
    }

    private void Start()
    {
        _started = true;
        bool city = CityModeDirector.IsCityRequested;
        if (!city)
        {
            _mainOpen = true;
            _pauseOpen = false;
            _panel = PanelKind.None;
            EnterMainMenuState();
            ApplySavedSettingsOnNormalLaunch();
            Debug.Log("[MenuP10] main menu ready items=" + MenuItemsSummary);
            if (Env(MenuTourEnv) == "1" && _menuTourStage == 0)
            {
                _menuTourStage = 1;
                StartCoroutine(MenuTourRoutine());
            }
        }
        else
        {
            _mainOpen = false;
            _pauseOpen = false;
            Debug.Log("[MenuP10] city pause layer ready");
            if (_menuTourStage == 2)
            {
                _menuTourStage = 3;
                StartCoroutine(CityTourRoutine());
            }
            else if (Env(MenuTourEnv) == "1" && _menuTourStage == 0)
            {
                _menuTourStage = 3;
                StartCoroutine(CityTourRoutine());
            }
        }
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (!_started) return;
        if (CityModeDirector.IsCityRequested)
        {
            _mainOpen = false;
            _pauseOpen = false;
            _panel = PanelKind.None;
            _timeFrozen = false;
            _notice = "";
            Time.timeScale = 1f;
            M0Input.InputLocked = false;
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            Debug.Log("[MenuP10] city layer reloaded");
            if (_menuTourStage == 2)
            {
                _menuTourStage = 3;
                StartCoroutine(CityTourRoutine());
            }
            else if (Env(MenuTourEnv) == "1" && _menuTourStage == 0)
            {
                _menuTourStage = 3;
                StartCoroutine(CityTourRoutine());
            }
        }
        else
        {
            _mainOpen = true;
            _pauseOpen = false;
            _panel = PanelKind.None;
            _timeFrozen = false;
            _notice = "";
            _saveData = null;
            _codeText = "";
            _saveMessage = "";
            _importOpen = false;
            _importText = "";
            Time.timeScale = 1f;
            M0Input.InputLocked = false;
            EnterMainMenuState();
            Debug.Log("[MenuP10] main menu reloaded items=" + MenuItemsSummary);
        }
    }

    private void EnterMainMenuState()
    {
        FreezeTime();
        M0Input.InputLocked = true;
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
        M0Hud legacy = FindObjectOfType<M0Hud>();
        if (legacy != null) legacy.enabled = false;
        // 并行会话的车载车库若存在，主菜单阶段先收起（不引用其类型，反射式调用无副作用）。
        try
        {
            MonoBehaviour[] all = FindObjectsOfType<MonoBehaviour>();
            for (int i = 0; i < all.Length; i++)
            {
                MonoBehaviour mb = all[i];
                if (mb != null && mb.GetType().Name == "VehicleGarage")
                {
                    System.Reflection.MethodInfo hide = mb.GetType().GetMethod("HideGarage");
                    if (hide != null) hide.Invoke(mb, null);
                    mb.enabled = false;
                }
            }
        }
        catch { /* ignore */ }
    }

    private void FreezeTime()
    {
        if (!_timeFrozen)
        {
            _prevTimeScale = Time.timeScale > 0.001f ? Time.timeScale : 1f;
            _timeFrozen = true;
        }
        Time.timeScale = 0f;
    }

    private void UnfreezeTime()
    {
        if (!_timeFrozen) return;
        Time.timeScale = _prevTimeScale > 0.001f ? _prevTimeScale : 1f;
        _timeFrozen = false;
    }

    private void ApplySavedSettingsOnNormalLaunch()
    {
        if (ForceRequested() || HasAutomationFlag()) return;
        if (!GraphicsQualityDirector.TryParseQualityArg(out _) && PlayerPrefs.HasKey(QualityPrefKey))
            ApplyQualityChoice(PlayerPrefs.GetInt(QualityPrefKey, 0), false);
        if (PlayerPrefs.HasKey(MutedPrefKey))
            M0Sfx.SetMuted(PlayerPrefs.GetInt(MutedPrefKey, 0) == 1);
        if (PlayerPrefs.HasKey(FullscreenPrefKey))
        {
            _fullscreenDesired = PlayerPrefs.GetInt(FullscreenPrefKey, 1) == 1;
            _fullscreenInit = true;
            Screen.fullScreen = _fullscreenDesired;
        }
    }

    // ------------------------------------------------------------
    // 对外 API（探针 / 巡览 / 收工卡）
    // ------------------------------------------------------------

    public void OpenLoadoutPanel()
    {
        _panel = PanelKind.Loadout;
        _importOpen = false;
        Debug.Log("[MenuP10] panel=Loadout outfit=" + RiderLoadout.OutfitIndex + " paint=" + RiderLoadout.PaintIndex);
    }

    public void OpenSettingsPanel()
    {
        _panel = PanelKind.Settings;
        Debug.Log("[MenuP10] panel=Settings quality=" + QualityNames[CurrentQualityChoice()] + " muted=" + M0Sfx.Muted);
    }

    public void OpenSavePanel()
    {
        _saveData = MenuSaveStore.Load();
        _codeText = MenuSaveStore.BuildCode(_saveData);
        _saveMessage = "";
        _importOpen = false;
        _panel = PanelKind.Save;
        Debug.Log("[MenuP10] panel=Save summary=" + MenuSaveStore.SummaryLine(_saveData));
    }

    public void ClosePanel()
    {
        _panel = PanelKind.None;
        _importOpen = false;
    }

    public void OpenPause()
    {
        CityModeDirector city = CityModeDirector.Instance;
        if (city == null || !city.Active || _pauseOpen) return;
        CityInteractionDirector it = CityInteractionDirector.Instance;
        if (it != null && (it.ShopOpen || it.JournalOpen || it.PhotoMode || it.RideComplete)) return;
        _pauseOpen = true;
        _panel = PanelKind.None;
        FreezeTime();
        M0Input.InputLocked = true;
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
        Debug.Log("[MenuP10] pause open s=" + (city.RouteS).ToString("0.0", CultureInfo.InvariantCulture));
    }

    public void ClosePause()
    {
        if (!_pauseOpen) return;
        _pauseOpen = false;
        _panel = PanelKind.None;
        UnfreezeTime();
        M0Input.InputLocked = false;
        Debug.Log("[MenuP10] pause close");
    }

    public void StartCity()
    {
        Debug.Log("[MenuP10] start city");
        CityModeDirector.LaunchOverride = 1;
        Time.timeScale = 1f;
        _timeFrozen = false;
        M0Input.InputLocked = false;
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    public static void RestartCity()
    {
        Debug.Log("[MenuP10] restart city");
        CityModeDirector.LaunchOverride = 1;
        Time.timeScale = 1f;
        M0Input.InputLocked = false;
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    public static void ReturnToMainMenu()
    {
        Debug.Log("[MenuP10] return to menu");
        CityModeDirector.LaunchOverride = -1;
        Time.timeScale = 1f;
        M0Input.InputLocked = false;
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    public void QuitGame()
    {
        Debug.Log("[MenuP10] quit requested");
        Application.Quit();
    }

    public void MenuSelect(int index)
    {
        switch (index)
        {
            case 0: StartCity(); break;
            case 1: OpenLoadoutPanel(); break;
            case 2: OpenSavePanel(); break;
            case 3: OpenSettingsPanel(); break;
            case 4: QuitGame(); break;
        }
    }

    public void PauseSelect(int index)
    {
        switch (index)
        {
            case 0: ClosePause(); break;
            case 1: OpenLoadoutPanel(); break;
            case 2: OpenSettingsPanel(); break;
            case 3: RestartCity(); break;
            case 4: ReturnToMainMenu(); break;
        }
    }

    // ---------------- 设置 ----------------

    public int CurrentQualityChoice()
    {
        GraphicsQualityDirector d = GraphicsQualityDirector.Instance;
        if (d == null) d = FindObjectOfType<GraphicsQualityDirector>();
        if (d == null) return 0;
        if (d.CurrentMode == GraphicsQualityDirector.Mode.Auto) return 0;
        return (int)d.CurrentTier + 1;
    }

    public void ApplyQualityChoice(int choice)
    {
        ApplyQualityChoice(choice, true);
    }

    private void ApplyQualityChoice(int choice, bool persist)
    {
        choice = Mathf.Clamp(choice, 0, 3);
        GraphicsQualityDirector d = GraphicsQualityDirector.Instance;
        if (d == null) d = FindObjectOfType<GraphicsQualityDirector>();
        if (choice == 0)
        {
            if (d == null) d = GraphicsQualityDirector.Ensure(GraphicsQualityDirector.QualityTier.Balanced);
            d.SetAutoMode();
        }
        else
        {
            GraphicsQualityDirector.QualityTier tier = (GraphicsQualityDirector.QualityTier)(choice - 1);
            if (d == null) d = GraphicsQualityDirector.Ensure(tier);
            else d.SetPinnedTier(tier);
        }
        if (persist)
        {
            PlayerPrefs.SetInt(QualityPrefKey, choice);
            PlayerPrefs.Save();
            ShowNotice("画质已切换到「" + QualityNames[choice] + "」");
            Debug.Log("[MenuP10] quality=" + QualityIds[choice]);
        }
    }

    public void ToggleMuteSetting()
    {
        M0Sfx.SetMuted(!M0Sfx.Muted);
        PlayerPrefs.SetInt(MutedPrefKey, M0Sfx.Muted ? 1 : 0);
        PlayerPrefs.Save();
        ShowNotice(M0Sfx.Muted ? "已静音（M 键同效）" : "声音已开启");
        Debug.Log("[MenuP10] muted=" + M0Sfx.Muted);
    }

    public bool FullscreenDesired
    {
        get
        {
            if (!_fullscreenInit)
            {
                _fullscreenDesired = Screen.fullScreen;
                _fullscreenInit = true;
            }
            return _fullscreenDesired;
        }
    }

    private bool _fullscreenDesired;
    private bool _fullscreenInit;

    public void ToggleFullscreenSetting()
    {
        bool want = !FullscreenDesired;
        _fullscreenDesired = want;
        _fullscreenInit = true;
        Screen.fullScreen = want;
        PlayerPrefs.SetInt(FullscreenPrefKey, want ? 1 : 0);
        PlayerPrefs.Save();
        ShowNotice(want ? "已切换到全屏" : "已切换到窗口");
        Debug.Log("[MenuP10] fullscreen=" + want + " screen=" + Screen.fullScreen);
    }

    public void CopySaveCode()
    {
        _codeText = MenuSaveStore.BuildCode(SaveData);
        GUIUtility.systemCopyBuffer = _codeText;
        _saveMessage = "存档码已复制";
        ShowNotice("存档码已复制");
    }

    public bool ImportSaveCode(string raw)
    {
        P9BestFile merged;
        string err;
        bool ok = MenuSaveStore.MergeCode(raw, SaveData, out merged, out err);
        if (ok)
        {
            _saveData = MenuSaveStore.Normalize(merged);
            MenuSaveStore.Persist(_saveData);
            _codeText = MenuSaveStore.BuildCode(_saveData);
            _saveMessage = "存档码已导入";
            ShowNotice("存档码已导入");
        }
        else
        {
            _saveMessage = err;
        }
        Debug.Log("[MenuP10] import ok=" + ok + " msg=" + _saveMessage);
        return ok;
    }

    public string ImportRawForUi { get { return _importText; } set { _importText = value ?? ""; } }
    public void ToggleImportOpen() { _importOpen = !_importOpen; }

    private void ShowNotice(string text)
    {
        _notice = text ?? "";
        _noticeUntil = Time.unscaledTime + 2.4f;
    }

    // ------------------------------------------------------------
    // Update
    // ------------------------------------------------------------

    private void Update()
    {
        if (_mainOpen)
        {
            if (_panel != PanelKind.None)
            {
                if (M0Input.CancelPressed) ClosePanel();
            }
            else if (!ForceRequested() || Env(MenuProbeEnv) == "1" || Env(MenuTourEnv) == "1")
            {
                for (int i = 0; i < 5; i++)
                {
                    if (M0Input.NumberPressed(i + 1)) { MenuSelect(i); break; }
                }
            }
            return;
        }

        CityModeDirector city = CityModeDirector.Instance;
        if (city == null || !city.Active) return;

        if (_pauseOpen)
        {
            if (_panel != PanelKind.None)
            {
                if (M0Input.CancelPressed) ClosePanel();
            }
            else if (M0Input.CancelPressed)
            {
                ClosePause();
            }
            else
            {
                for (int i = 0; i < 5; i++)
                {
                    if (M0Input.NumberPressed(i + 1)) { PauseSelect(i); break; }
                }
            }
            return;
        }

        CityInteractionDirector it = CityInteractionDirector.Instance;
        if (it == null || !it.Initialized) { _wasModalLastFrame = false; return; }
        if (it.IsModalOpen)
        {
            // 店铺/手机/拍照打开时 Esc 归 CityInteractionDirector 关闭，不能在同一帧又打开暂停。
            _wasModalLastFrame = true;
            return;
        }
        if (_wasModalLastFrame)
        {
            // 上一帧还在弹层里（本帧刚被 Esc 关闭）：吞掉这次 Esc。
            _wasModalLastFrame = false;
            return;
        }
        if (!it.RideComplete && M0Input.CancelPressed)
        {
            OpenPause();
        }
    }

    // ------------------------------------------------------------
    // 绘制
    // ------------------------------------------------------------

    private void OnGUI()
    {
        if (_mainOpen)
        {
            EnsureStyles();
            DrawMainMenu();
            if (_panel != PanelKind.None) DrawPanel();
            DrawNotice();
            return;
        }
        if (!_pauseOpen) return;
        EnsureStyles();
        DrawPause();
        if (_panel != PanelKind.None) DrawPanel();
        DrawNotice();
    }

    private void EnsureStyles()
    {
        if (_whiteTex == null)
        {
            _whiteTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            _whiteTex.SetPixel(0, 0, Color.white);
            _whiteTex.Apply();
            _whiteTex.hideFlags = HideFlags.HideAndDontSave;
        }
        if (_roundTex == null) _roundTex = MakeRoundTex(64, 20);
        if (_display == null) _display = RuntimeFont.GetDisplay();
        if (_digits == null) _digits = RuntimeFont.GetDigits();

        float sw = Screen.width, sh = Screen.height;
        float s = Mathf.Clamp(Mathf.Min(sw / 1280f, sh / 720f), 0.72f, 1.85f);
        _scale = s;
        if (_stylesReady && Mathf.Abs(_styleScale - s) < 0.001f) return;
        _styleScale = s;
        float d = s, n = s;
        _title = MakeStyle(_display, 66f * d, Ink, TextAnchor.MiddleLeft, true);
        _subtitle = MakeStyle(_digits, 15f * n, Muted, TextAnchor.MiddleLeft);
        _overline = MakeStyle(_display, 14f * d, Amber, TextAnchor.MiddleLeft);
        _tagline = MakeStyle(_display, 22f * d, Ink, TextAnchor.MiddleLeft, true);
        _body = MakeStyle(_display, 16f * d, Ink, TextAnchor.MiddleLeft, true);
        _bodyMuted = MakeStyle(_display, 14f * d, Muted, TextAnchor.MiddleLeft, true);
        _small = MakeStyle(_display, 13f * d, Ink, TextAnchor.MiddleLeft);
        _smallMuted = MakeStyle(_display, 12f * d, Muted, TextAnchor.MiddleLeft);
        _smallRight = MakeStyle(_digits, 12f * n, Muted, TextAnchor.MiddleRight);
        _itemTitle = MakeStyle(_display, 23f * d, Ink, TextAnchor.MiddleLeft, true);
        _itemTitleOn = MakeStyle(_display, 23f * d, TealDeep, TextAnchor.MiddleLeft, true);
        _itemDesc = MakeStyle(_display, 12f * d, Muted, TextAnchor.MiddleLeft);
        _itemDescOn = MakeStyle(_display, 12f * d, new Color(0.02f, 0.18f, 0.16f, 1f), TextAnchor.MiddleLeft);
        _itemIndex = MakeStyle(_digits, 13f * n, Muted, TextAnchor.MiddleRight);
        _itemIndexOn = MakeStyle(_digits, 13f * n, TealDeep, TextAnchor.MiddleRight);
        _panelTitle = MakeStyle(_display, 30f * d, Ink, TextAnchor.MiddleLeft, true);
        _panelSub = MakeStyle(_display, 13f * d, Muted, TextAnchor.MiddleLeft);
        _rowTitle = MakeStyle(_display, 18f * d, Ink, TextAnchor.MiddleLeft, true);
        _rowDesc = MakeStyle(_display, 12f * d, Muted, TextAnchor.MiddleLeft);
        _rowTag = MakeStyle(_display, 11f * d, Muted, TextAnchor.MiddleLeft);
        _button = MakeStyle(_display, 14f * d, Ink, TextAnchor.MiddleCenter, true);
        _buttonPrimary = MakeStyle(_display, 14f * d, TealDeep, TextAnchor.MiddleCenter, true);
        _codeStyle = MakeStyle(_digits, 11f * n, new Color(0.74f, 0.90f, 0.92f, 1f), TextAnchor.UpperLeft, false);
        _codeStyle.wordWrap = true;
        _statValue = MakeStyle(_digits, 20f * n, Ink, TextAnchor.MiddleLeft);
        _statLabel = MakeStyle(_display, 11f * d, Muted, TextAnchor.MiddleLeft);
        _centerTitle = MakeStyle(_display, 30f * d, Ink, TextAnchor.MiddleCenter, true);
        _centerMuted = MakeStyle(_display, 13f * d, Muted, TextAnchor.MiddleCenter);
        _centerAccent = MakeStyle(_display, 17f * d, Amber, TextAnchor.MiddleCenter, true);
        _noticeStyle = MakeStyle(_display, 14f * d, Ink, TextAnchor.MiddleCenter, true);
        _tabOn = MakeStyle(_display, 13f * d, TealDeep, TextAnchor.MiddleCenter, true);
        _tabOff = MakeStyle(_display, 13f * d, Ink, TextAnchor.MiddleCenter, true);
        _stylesReady = true;
    }

    private static GUIStyle MakeStyle(Font font, float size, Color color, TextAnchor align, bool bold = false)
    {
        GUIStyle st = new GUIStyle(GUI.skin != null ? GUI.skin.label : null);
        st.font = font != null ? font : GUI.skin.font;
        st.fontSize = Mathf.Max(9, Mathf.RoundToInt(size));
        st.normal.textColor = color;
        st.alignment = align;
        st.wordWrap = false;
        st.richText = false;
        st.clipping = TextClipping.Clip;
        return st;
    }

    private static string FitText(GUIStyle st, string text, float maxWidth)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (st.CalcSize(new GUIContent(text)).x <= maxWidth) return text;
        for (int n = text.Length - 1; n >= 1; n--)
        {
            string t = text.Substring(0, n) + "…";
            if (st.CalcSize(new GUIContent(t)).x <= maxWidth) return t;
        }
        return "…";
    }

    private static Texture2D MakeRoundTex(int size, float radius)
    {
        Texture2D t = new Texture2D(size, size, TextureFormat.RGBA32, false);
        t.name = "MenuRound";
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

    private void Draw9(Rect r, Color col)
    {
        if (r.width <= 0f || r.height <= 0f || _roundTex == null) return;
        Color prev = GUI.color;
        GUI.color = col;
        const float m = 20f / 64f;
        float b = Mathf.Min(Mathf.Min(r.width, r.height) * 0.5f, 24f * _scale);
        b = Mathf.Min(b, 30f * _scale);
        float[] xs = { r.x, r.x + b, r.xMax - b, r.xMax };
        float[] ys = { r.y, r.y + b, r.yMax - b, r.yMax };
        float[] us = { 0f, m, 1f - m, 1f };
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

    private void DrawRounded(Rect r, Color fill, Color border, float radius)
    {
        if (border.a > 0.001f)
        {
            Draw9(r, border);
            float inset = Mathf.Max(1f, _scale);
            Draw9(new Rect(r.x + inset, r.y + inset, Mathf.Max(1f, r.width - inset * 2f), Mathf.Max(1f, r.height - inset * 2f)), fill);
        }
        else
        {
            Draw9(r, fill);
        }
    }

    private void DrawRect(Rect r, Color c)
    {
        Color prev = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, _whiteTex);
        GUI.color = prev;
    }

    private void DrawScrim(float alpha)
    {
        DrawRect(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0.015f, 0.02f, 0.025f, alpha));
    }

    private void Label(Rect r, string text, GUIStyle st)
    {
        if (!string.IsNullOrEmpty(text)) GUI.Label(r, text, st);
    }

    private void LabelColored(Rect r, string text, GUIStyle st, Color c)
    {
        if (string.IsNullOrEmpty(text)) return;
        Color prev = st.normal.textColor;
        st.normal.textColor = c;
        GUI.Label(r, text, st);
        st.normal.textColor = prev;
    }

    private bool HitButton(Rect r)
    {
        bool prev = GUI.enabled;
        GUI.enabled = true;
        bool clicked = GUI.Button(r, GUIContent.none, GUIStyle.none);
        GUI.enabled = prev;
        return clicked;
    }

    private bool ActionButton(Rect r, string text, bool primary)
    {
        bool hover = r.Contains(Event.current.mousePosition);
        if (primary)
            DrawRounded(r, hover ? new Color(0.26f, 0.86f, 0.80f, 1f) : Teal, new Color(1f, 1f, 1f, 0.18f), Mathf.Min(10f * _scale, r.height * 0.5f));
        else
            DrawRounded(r, hover ? new Color(1f, 1f, 1f, 0.14f) : new Color(1f, 1f, 1f, 0.065f), new Color(1f, 1f, 1f, 0.16f), Mathf.Min(10f * _scale, r.height * 0.5f));
        Label(r, text, primary ? _buttonPrimary : _button);
        return HitButton(r);
    }

    private void DrawGlassPanel(Rect r, float radius)
    {
        DrawRounded(new Rect(r.x + 4f * _scale, r.y + 6f * _scale, r.width, r.height), new Color(0f, 0f, 0f, 0.35f), new Color(0, 0, 0, 0), radius);
        DrawRounded(r, new Color(0.065f, 0.078f, 0.09f, 0.97f), new Color(1f, 1f, 1f, 0.18f), radius);
    }

    // ------------------------------------------------------------
    // 主菜单
    // ------------------------------------------------------------

    private Texture2D MenuBackdrop()
    {
        if (_menuBgTried) return _menuBg;
        _menuBgTried = true;
        try { _menuBg = Resources.Load<Texture2D>("Menu/main_menu_bg"); }
        catch { _menuBg = null; }
        return _menuBg;
    }

    private Texture2D MenuLeftGradient()
    {
        if (_menuGradTex != null) return _menuGradTex;
        const int n = 256;
        Texture2D tex = new Texture2D(n, 1, TextureFormat.RGBA32, false);
        tex.name = "SZDQ_MenuLeftGradient";
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        tex.hideFlags = HideFlags.HideAndDontSave;
        Color[] cols = new Color[n];
        for (int i = 0; i < n; i++)
        {
            float t = (i + 0.5f) / n;
            float a = t < 0.58f ? 0.90f : Mathf.Lerp(0.90f, 0f, Mathf.InverseLerp(0.58f, 1f, t));
            cols[i] = new Color(0.022f, 0.03f, 0.036f, a);
        }
        tex.SetPixels(cols);
        tex.Apply(false, false);
        _menuGradTex = tex;
        return _menuGradTex;
    }

    private void DrawMainMenu()
    {
        float w = Screen.width, h = Screen.height, s = _scale;
        Texture2D bg = MenuBackdrop();
        if (bg != null)
        {
            // P11 / W-UI-05：主菜单改用美术方向概念主视觉（1920×1080，已裁掉原图底部白条），
            // 不再把 M0Demo 的 Q 版行人/蓝棚小卖部露在菜单后面；概念图仅作首屏主视觉，页脚有显式标注。
            DrawRect(new Rect(0f, 0f, w, h), new Color(0.018f, 0.024f, 0.03f, 1f));
            // 画面略放大并右移，让主视觉里的下班骑手落在左侧品牌区与右侧菜单之间
            float bw = w * 1.12f, bh = h * 1.12f;
            GUI.DrawTexture(new Rect(w * 0.08f, -h * 0.06f, bw, bh), bg, ScaleMode.ScaleAndCrop);
            DrawRect(new Rect(0f, 0f, w, h), new Color(0.012f, 0.018f, 0.024f, 0.14f));
            // 左侧品牌区：深色 → 透明的横向渐变（1D 贴图一次绘制，避免分带条纹），只压住标题与副标题区域
            float gx1 = w * 0.56f;
            GUI.DrawTexture(new Rect(0f, 0f, gx1, h), MenuLeftGradient(), ScaleMode.StretchToFill, true);
            // 左缘补一条纯色，避免主视觉右移后露出底色边界
            DrawRect(new Rect(0f, 0f, w * 0.08f + 2f, h), new Color(0.018f, 0.024f, 0.03f, 1f));
        }
        else
        {
            DrawScrim(0.62f);
            // 左侧品牌区深色渐变块（近似实色 + 细线分隔）
            Rect left = new Rect(0f, 0f, Mathf.Min(w * 0.56f, 760f * s), h);
            DrawRect(left, new Color(0.028f, 0.036f, 0.044f, 0.88f));
            DrawRect(new Rect(left.xMax - Mathf.Max(1f, s), 0f, Mathf.Max(1f, s), h), new Color(1f, 1f, 1f, 0.08f));
        }

        float lx = 68f * s;
        float top = Mathf.Max(58f * s, h * 0.11f);
        Label(new Rect(lx, top, 520f * s, 24f * s), "SHENZHEN · 18:20 · 下班路", _overline);
        Label(new Rect(lx, top + 26f * s, 640f * s, 86f * s), "深圳电鸡模拟器", _title);
        Label(new Rect(lx + 4f * s, top + 112f * s, 560f * s, 22f * s), "SHENZHEN E-BIKE SIMULATOR", _subtitle);
        DrawRect(new Rect(lx, top + 146f * s, 64f * s, 4f * s), Teal);
        Label(new Rect(lx, top + 168f * s, 560f * s, 34f * s), "从车公庙骑回白石洲，7.8 公里下班路。", _tagline);
        Label(new Rect(lx, top + 214f * s, 560f * s, 24f * s), "7 家街边小店 · 7 个结局 · 1 辆电鸡 · 0 元预算", _bodyMuted);

        // 左下角：存档摘要 + 操作提示
        P9BestFile save = SaveData;
        Label(new Rect(lx, h - 96f * s, 560f * s, 22f * s), "收工记录：" + MenuSaveStore.SummaryLine(save), _smallMuted);
        Label(new Rect(lx, h - 66f * s, 560f * s, 22f * s), "鼠标点击 或 数字键 1–5 选择 · Enter 确认 · Esc 返回", _smallMuted);
        Label(new Rect(lx, h - 40f * s, 560f * s, 20f * s), "深圳电鸡模拟器 · Windows 原型 · 键鼠操作 · 主视觉为概念图（非实机画面）", _smallMuted);

        // 右侧菜单面板
        float pw = 420f * s;
        float px = w - 48f * s - pw;
        float py = h * 0.5f - 290f * s;
        py = Mathf.Clamp(py, 32f * s, Mathf.Max(32f * s, h - 580f * s - 20f * s));
        Rect panel = new Rect(px, py, pw, 560f * s);
        DrawGlassPanel(panel, 18f * s);
        LabelColored(new Rect(panel.x + 24f * s, panel.y + 20f * s, 200f * s, 18f * s), "MAIN MENU", _smallMuted, Teal);
        Label(new Rect(panel.x + 24f * s, panel.y + 38f * s, pw - 48f * s, 30f * s), "今晚怎么回家？", _body);
        DrawRect(new Rect(panel.x + 24f * s, panel.y + 76f * s, pw - 48f * s, Mathf.Max(1f, s)), new Color(1f, 1f, 1f, 0.09f));

        float iy = panel.y + 92f * s;
        float ih = 78f * s;
        float gap = 8f * s;
        DrawMenuItem(new Rect(panel.x + 18f * s, iy, pw - 36f * s, ih), "01", "开始骑行", "车公庙 → 白石洲 · 7.8 km 下班路", true, () => StartCity());
        iy += ih + gap;
        DrawMenuItem(new Rect(panel.x + 18f * s, iy, pw - 36f * s, ih), "02", "角色与载具", "换一身下班装 · 挑一辆电鸡", false, OpenLoadoutPanel);
        iy += ih + gap;
        DrawMenuItem(new Rect(panel.x + 18f * s, iy, pw - 36f * s, ih), "03", "见闻录与存档码", "收工记录 / SZDQ1 导入导出", false, OpenSavePanel);
        iy += ih + gap;
        DrawMenuItem(new Rect(panel.x + 18f * s, iy, pw - 36f * s, ih), "04", "设置", "画质 / 声音 / 全屏", false, OpenSettingsPanel);
        iy += ih + gap;
        DrawMenuItem(new Rect(panel.x + 18f * s, iy, pw - 36f * s, ih), "05", "退出游戏", "结束今晚的收工路", false, QuitGame);
    }

    private void DrawMenuItem(Rect r, string index, string title, string desc, bool primary, Action onClick)
    {
        bool hover = r.Contains(Event.current.mousePosition);
        float s = _scale;
        if (primary)
        {
            DrawRounded(r, hover ? new Color(0.26f, 0.86f, 0.80f, 1f) : Teal, new Color(1f, 1f, 1f, 0.18f), 14f * s);
            Label(new Rect(r.x + 16f * s, r.y + 12f * s, r.width - 72f * s, 30f * s), title, _itemTitleOn);
            Label(new Rect(r.x + 16f * s, r.y + 44f * s, r.width - 72f * s, 20f * s), desc, _itemDescOn);
            LabelColored(new Rect(r.xMax - 58f * s, r.y + 18f * s, 34f * s, 22f * s), index, _itemIndexOn, TealDeep);
        }
        else
        {
            DrawRounded(r, hover ? new Color(1f, 1f, 1f, 0.13f) : new Color(1f, 1f, 1f, 0.055f), new Color(1f, 1f, 1f, 0.12f), 14f * s);
            Label(new Rect(r.x + 16f * s, r.y + 12f * s, r.width - 72f * s, 30f * s), title, _itemTitle);
            Label(new Rect(r.x + 16f * s, r.y + 44f * s, r.width - 72f * s, 20f * s), desc, _itemDesc);
            Label(new Rect(r.xMax - 58f * s, r.y + 18f * s, 34f * s, 22f * s), index, _itemIndex);
        }
        if (HitButton(r) && onClick != null) onClick();
    }

    // ------------------------------------------------------------
    // 暂停菜单
    // ------------------------------------------------------------

    private void DrawPause()
    {
        float w = Screen.width, h = Screen.height, s = _scale;
        DrawScrim(0.72f);
        float pw = 520f * s;
        float ph = 552f * s;
        Rect panel = new Rect(w * 0.5f - pw * 0.5f, h * 0.5f - ph * 0.5f, pw, ph);
        DrawGlassPanel(panel, 20f * s);
        LabelColored(new Rect(panel.x + 26f * s, panel.y + 20f * s, 240f * s, 20f * s), "PAUSED · 收工途中", _smallMuted, Amber);
        Label(new Rect(panel.x + 26f * s, panel.y + 40f * s, pw - 52f * s, 40f * s), "暂停一下，看看路", _panelTitle);

        CityModeDirector city = CityModeDirector.Instance;
        CityInteractionDirector it = CityInteractionDirector.Instance;
        float sy = panel.y + 90f * s;
        float sw = (pw - 52f * s - 18f * s) / 4f;
        if (city != null && it != null)
        {
            DrawStat(new Rect(panel.x + 26f * s, sy, sw, 42f * s), "进度", Mathf.RoundToInt(city.Progress01 * 100f) + "%");
            DrawStat(new Rect(panel.x + 26f * s + sw + 6f * s, sy, sw, 42f * s), "时间", CityInteractionDirector.FormatClock(it.ClockSec));
            DrawStat(new Rect(panel.x + 26f * s + (sw + 6f * s) * 2f, sy, sw, 42f * s), "钱包", "¥" + it.Wallet);
            DrawStat(new Rect(panel.x + 26f * s + (sw + 6f * s) * 3f, sy, sw, 42f * s), "店铺", it.VisitedCount + "/7");
            Label(new Rect(panel.x + 26f * s, sy + 46f * s, pw - 52f * s, 20f * s),
                "当前路段：" + (string.IsNullOrEmpty(city.CurrentRoadName) ? "深南大道" : city.CurrentRoadName) + " · 心态 " + it.Mood, _smallMuted);
        }

        float iy = panel.y + 166f * s;
        float ih = 58f * s;
        float gap = 8f * s;
        float bx = panel.x + 24f * s, bw = pw - 48f * s;
        DrawPauseItem(new Rect(bx, iy, bw, ih), "01", "继续骑行", "回到路上（Esc）", true, ClosePause);
        iy += ih + gap;
        DrawPauseItem(new Rect(bx, iy, bw, ih), "02", "角色与载具", "换装 / 换车漆（实时生效）", false, OpenLoadoutPanel);
        iy += ih + gap;
        DrawPauseItem(new Rect(bx, iy, bw, ih), "03", "设置", "画质 / 声音 / 全屏", false, OpenSettingsPanel);
        iy += ih + gap;
        DrawPauseItem(new Rect(bx, iy, bw, ih), "04", "重新开始本程", "回到车公庙，重新出发", false, RestartCity);
        iy += ih + gap;
        DrawPauseItem(new Rect(bx, iy, bw, ih), "05", "返回主菜单", "结束本程，回到首屏", false, ReturnToMainMenu);
    }

    private void DrawStat(Rect r, string label, string value)
    {
        DrawRounded(r, new Color(1f, 1f, 1f, 0.045f), new Color(1f, 1f, 1f, 0.09f), 9f * _scale);
        Label(new Rect(r.x + 10f * _scale, r.y + 4f * _scale, r.width - 16f * _scale, 16f * _scale), label, _statLabel);
        Label(new Rect(r.x + 10f * _scale, r.y + 18f * _scale, r.width - 16f * _scale, 24f * _scale), value, _statValue);
    }

    private void DrawPauseItem(Rect r, string index, string title, string desc, bool primary, Action onClick)
    {
        bool hover = r.Contains(Event.current.mousePosition);
        float s = _scale;
        if (primary)
        {
            DrawRounded(r, hover ? new Color(0.26f, 0.86f, 0.80f, 1f) : Teal, new Color(1f, 1f, 1f, 0.18f), 12f * s);
            Label(new Rect(r.x + 16f * s, r.y + 8f * s, r.width - 72f * s, 26f * s), title, MakeStyleOn(_itemTitleOn, TealDeep, 20f));
            Label(new Rect(r.x + 16f * s, r.y + 33f * s, r.width - 72f * s, 18f * s), desc, _itemDescOn);
            LabelColored(new Rect(r.xMax - 58f * s, r.y + 16f * s, 34f * s, 20f * s), index, _itemIndexOn, TealDeep);
        }
        else
        {
            DrawRounded(r, hover ? new Color(1f, 1f, 1f, 0.13f) : new Color(1f, 1f, 1f, 0.055f), new Color(1f, 1f, 1f, 0.12f), 12f * s);
            Label(new Rect(r.x + 16f * s, r.y + 8f * s, r.width - 72f * s, 26f * s), title, _itemTitle);
            Label(new Rect(r.x + 16f * s, r.y + 33f * s, r.width - 72f * s, 18f * s), desc, _itemDesc);
            Label(new Rect(r.xMax - 58f * s, r.y + 16f * s, 34f * s, 20f * s), index, _itemIndex);
        }
        if (HitButton(r) && onClick != null) onClick();
    }

    private static GUIStyle MakeStyleOn(GUIStyle src, Color color, float size)
    {
        GUIStyle st = new GUIStyle(src);
        st.normal.textColor = color;
        if (size > 0f) st.fontSize = Mathf.Max(9, Mathf.RoundToInt(size * Mathf.Clamp(st.fontSize / 20f, 0.72f, 1.85f)));
        return st;
    }

    // ------------------------------------------------------------
    // 子面板（角色与载具 / 设置 / 见闻录与存档码）
    // ------------------------------------------------------------

    private void DrawPanel()
    {
        DrawScrim(0.58f);
        float w = Screen.width, h = Screen.height, s = _scale;
        if (_panel == PanelKind.Loadout) { DrawLoadoutPanel(w, h, s); return; }
        if (_panel == PanelKind.Settings) { DrawSettingsPanel(w, h, s); return; }
        if (_panel == PanelKind.Save) DrawSavePanel(w, h, s);
    }

    private void DrawPanelFrame(Rect panel, string overline, string title, string subtitle, float s)
    {
        DrawGlassPanel(panel, 18f * s);
        LabelColored(new Rect(panel.x + 28f * s, panel.y + 20f * s, 320f * s, 18f * s), overline, _smallMuted, Teal);
        Label(new Rect(panel.x + 28f * s, panel.y + 38f * s, panel.width - 56f * s, 40f * s), title, _panelTitle);
        if (!string.IsNullOrEmpty(subtitle))
            Label(new Rect(panel.x + 28f * s, panel.y + 78f * s, panel.width - 56f * s, 22f * s), subtitle, _panelSub);
    }

    private void DrawLoadoutPanel(float w, float h, float s)
    {
        float pw = Mathf.Min(w - 48f * s, 920f * s);
        float ph = Mathf.Min(h - 44f * s, 600f * s);
        Rect panel = new Rect(w * 0.5f - pw * 0.5f, h * 0.5f - ph * 0.5f, pw, ph);
        DrawPanelFrame(panel, "CHARACTER & RIDE · 角色与载具", "下班换装，挑一辆电鸡",
            "点击即换装并记住选择 · 点「收起看效果」即可看到骑手与车漆 · Esc 返回", s);

        float top = panel.y + 112f * s;
        float bottom = panel.yMax - 62f * s;
        float colW = (pw - 84f * s) * 0.5f;
        Rect left = new Rect(panel.x + 28f * s, top, colW, bottom - top);
        Rect right = new Rect(panel.x + 28f * s + colW + 28f * s, top, colW, bottom - top);
        DrawRounded(left, new Color(1f, 1f, 1f, 0.04f), new Color(1f, 1f, 1f, 0.09f), 12f * s);
        DrawRounded(right, new Color(1f, 1f, 1f, 0.04f), new Color(1f, 1f, 1f, 0.09f), 12f * s);

        LabelColored(new Rect(left.x + 14f * s, left.y + 12f * s, colW - 28f * s, 20f * s), "骑手装扮 · " + RiderLoadout.OutfitCount + " 套", _smallMuted, Teal);
        int oi = RiderLoadout.OutfitIndex;
        float rowH = Mathf.Min(84f * s, (left.height - 48f * s - 12f * s * (RiderLoadout.OutfitCount - 1)) / RiderLoadout.OutfitCount);
        float ry = left.y + 38f * s;
        for (int i = 0; i < RiderLoadout.OutfitCount; i++)
        {
            RiderLoadout.OutfitDef def = RiderLoadout.GetOutfit(i);
            Rect r = new Rect(left.x + 12f * s, ry, left.width - 24f * s, rowH);
            bool sel = i == oi;
            bool hover = r.Contains(Event.current.mousePosition);
            DrawRounded(r, sel ? new Color(0.10f, 0.28f, 0.27f, 0.96f) : (hover ? new Color(1f, 1f, 1f, 0.10f) : new Color(1f, 1f, 1f, 0.035f)),
                sel ? Teal : new Color(1f, 1f, 1f, 0.10f), 10f * s);
            // 衣服色块（上衣 + 裤子）
            DrawRounded(new Rect(r.x + 12f * s, r.y + 12f * s, 34f * s, 34f * s), def.top, new Color(1f, 1f, 1f, 0.24f), 8f * s);
            DrawRounded(new Rect(r.x + 36f * s, r.y + 36f * s, 22f * s, 20f * s), def.bottom, new Color(1f, 1f, 1f, 0.20f), 6f * s);
            float tx = r.x + 70f * s;
            Label(new Rect(tx, r.y + 8f * s, r.width - 130f * s, 24f * s), def.name, _rowTitle);
            LabelColored(new Rect(r.xMax - 64f * s, r.y + 10f * s, 50f * s, 18f * s), sel ? "已选" : def.tag, _rowTag, sel ? Teal : Muted);
            Label(new Rect(tx, r.y + 34f * s, r.width - 84f * s, 40f * s), def.desc, _rowDesc);
            if (HitButton(r)) RiderLoadout.SetOutfit(i);
            ry += rowH + 12f * s;
        }

        LabelColored(new Rect(right.x + 14f * s, right.y + 12f * s, colW - 28f * s, 20f * s), "电鸡车漆 · " + RiderLoadout.PaintCount + " 款", _smallMuted, Teal);
        int pi = RiderLoadout.PaintIndex;
        float pRowH = Mathf.Min(72f * s, (right.height - 48f * s - 10f * s * (RiderLoadout.PaintCount - 1)) / RiderLoadout.PaintCount);
        float py = right.y + 38f * s;
        for (int i = 0; i < RiderLoadout.PaintCount; i++)
        {
            RiderLoadout.PaintDef def = RiderLoadout.GetPaint(i);
            Rect r = new Rect(right.x + 12f * s, py, right.width - 24f * s, pRowH);
            bool sel = i == pi;
            bool hover = r.Contains(Event.current.mousePosition);
            DrawRounded(r, sel ? new Color(0.10f, 0.28f, 0.27f, 0.96f) : (hover ? new Color(1f, 1f, 1f, 0.10f) : new Color(1f, 1f, 1f, 0.035f)),
                sel ? Teal : new Color(1f, 1f, 1f, 0.10f), 10f * s);
            DrawRounded(new Rect(r.x + 12f * s, r.y + pRowH * 0.5f - 15f * s, 44f * s, 30f * s), def.color, new Color(1f, 1f, 1f, 0.22f), 7f * s);
            float tx = r.x + 68f * s;
            Label(new Rect(tx, r.y + 6f * s, r.width - 130f * s, 24f * s), def.name, _rowTitle);
            LabelColored(new Rect(r.xMax - 64f * s, r.y + 8f * s, 50f * s, 18f * s), sel ? "已选" : def.tag, _rowTag, sel ? Teal : Muted);
            Label(new Rect(tx, r.y + 30f * s, r.width - 82f * s, 34f * s), def.desc, _rowDesc);
            if (HitButton(r)) RiderLoadout.SetPaint(i);
            py += pRowH + 10f * s;
        }

        string applied = RiderLoadout.DescribeScene();
        Label(new Rect(panel.x + 158f * s, panel.yMax - 48f * s, pw - 426f * s, 34f * s),
            FitText(_smallMuted, "当前：" + RiderLoadout.GetOutfit(RiderLoadout.OutfitIndex).name + " · " + RiderLoadout.GetPaint(RiderLoadout.PaintIndex).name
            + (applied.StartsWith("outfit=") ? " · 已实时套用" : " · 进入骑行后套用"), pw - 426f * s), _smallMuted);
        if (ActionButton(new Rect(panel.x + 28f * s, panel.yMax - 48f * s, 116f * s, 34f * s), "恢复默认", false))
        {
            RiderLoadout.ResetDefaults();
        }
        if (ActionButton(new Rect(panel.xMax - 258f * s, panel.yMax - 48f * s, 110f * s, 34f * s), "收起看效果", false))
        {
            ClosePanel();
            ShowNotice("已收起面板：在主菜单 / 暂停菜单查看骑手与车漆");
        }
        if (ActionButton(new Rect(panel.xMax - 138f * s, panel.yMax - 48f * s, 110f * s, 34f * s), "完成", true))
        {
            ClosePanel();
        }
    }

    private void DrawSettingsPanel(float w, float h, float s)
    {
        float pw = Mathf.Min(w - 48f * s, 680f * s);
        float ph = Mathf.Min(h - 48f * s, 540f * s);
        Rect panel = new Rect(w * 0.5f - pw * 0.5f, h * 0.5f - ph * 0.5f, pw, ph);
        DrawPanelFrame(panel, "SETTINGS · 设置", "画质、声音与显示", "设置立即生效并记住 · Esc 返回", s);

        float y = panel.y + 120f * s;
        float lx = panel.x + 32f * s;
        float lw = pw - 64f * s;
        float rowH = 58f * s;

        Label(new Rect(lx, y, 180f * s, 22f * s), "画质档位", _body);
        Label(new Rect(lx + 120f * s, y, lw - 120f * s, 22f * s), "当前：" + QualityNames[CurrentQualityChoice()] + " · 自动档会按帧率在 3 秒基准后选档", _smallMuted);
        y += 30f * s;
        int curQ = CurrentQualityChoice();
        float qw = (lw - 3f * 8f * s) / 4f;
        for (int i = 0; i < 4; i++)
        {
            Rect qr = new Rect(lx + i * (qw + 8f * s), y, qw, 40f * s);
            bool sel = i == curQ;
            bool hover = qr.Contains(Event.current.mousePosition);
            DrawRounded(qr, sel ? Teal : (hover ? new Color(1f, 1f, 1f, 0.14f) : new Color(1f, 1f, 1f, 0.06f)),
                sel ? new Color(1f, 1f, 1f, 0.20f) : new Color(1f, 1f, 1f, 0.13f), 10f * s);
            Label(qr, QualityNames[i] + "  " + (i == 0 ? "AUTO" : QualityIds[i].ToUpperInvariant()), sel ? _buttonPrimary : _button);
            if (HitButton(qr) && !sel) ApplyQualityChoice(i);
        }
        y += 40f * s + 18f * s;

        DrawRect(new Rect(lx, y, lw, Mathf.Max(1f, s)), new Color(1f, 1f, 1f, 0.09f));
        y += 16f * s;
        Label(new Rect(lx, y, 180f * s, 22f * s), "声音", _body);
        Label(new Rect(lx + 120f * s, y, lw - 120f * s, 22f * s), "全局静音（M 键同效）：电机声、环境声、事件音一起关", _smallMuted);
        Rect mb = new Rect(panel.xMax - 32f * s - 190f * s, y - 4f * s, 190f * s, 36f * s);
        if (ActionButton(mb, M0Sfx.Muted ? "已静音 · 点击恢复" : "声音开启 · 点击静音", M0Sfx.Muted))
            ToggleMuteSetting();
        y += rowH;

        DrawRect(new Rect(lx, y, lw, Mathf.Max(1f, s)), new Color(1f, 1f, 1f, 0.09f));
        y += 16f * s;
        Label(new Rect(lx, y, 180f * s, 22f * s), "显示", _body);
        Label(new Rect(lx + 120f * s, y, lw - 120f * s, 22f * s),
            "当前：" + (FullscreenDesired ? "全屏" : "窗口") + " · " + Screen.width + "×" + Screen.height, _smallMuted);
        Rect fb = new Rect(panel.xMax - 32f * s - 150f * s, y - 4f * s, 150f * s, 36f * s);
        if (ActionButton(fb, FullscreenDesired ? "切到窗口" : "切到全屏", false))
            ToggleFullscreenSetting();
        y += rowH;

        DrawRect(new Rect(lx, y, lw, Mathf.Max(1f, s)), new Color(1f, 1f, 1f, 0.09f));
        y += 16f * s;
        Label(new Rect(lx, y, 180f * s, 22f * s), "收工记录", _body);
        P9BestFile rec = SaveData;
        Rect rb = new Rect(panel.xMax - 32f * s - 140f * s, y - 4f * s, 140f * s, 36f * s);
        Label(new Rect(lx + 120f * s, y, lw - 120f * s - 146f * s, 22f * s),
            FitText(_smallMuted, MenuSaveStore.SummaryLine(rec), lw - 120f * s - 146f * s), _smallMuted);
        if (ActionButton(rb, "查看存档码", false)) OpenSavePanel();
        y += rowH;

        DrawRect(new Rect(lx, y, lw, Mathf.Max(1f, s)), new Color(1f, 1f, 1f, 0.09f));
        y += 12f * s;
        Label(new Rect(lx, y, lw, 20f * s), "提示：画质、静音与显示设置会保存在本机，下次启动自动沿用。", _smallMuted);

        if (ActionButton(new Rect(panel.xMax - 138f * s, panel.yMax - 48f * s, 110f * s, 34f * s), "返回", true))
            ClosePanel();
    }

    private void DrawSavePanel(float w, float h, float s)
    {
        float pw = Mathf.Min(w - 48f * s, 880f * s);
        float ph = Mathf.Min(h - 44f * s, 600f * s);
        Rect panel = new Rect(w * 0.5f - pw * 0.5f, h * 0.5f - ph * 0.5f, pw, ph);
        DrawPanelFrame(panel, "JOURNAL & SAVE CODE · 见闻录与存档码", "收工路上的七家店",
            "没出发也能整理记录 · SZDQ1 存档码跨设备导入导出 · Esc 返回", s);

        P9BestFile data = SaveData;
        float top = panel.y + 112f * s;
        float bottom = panel.yMax - 62f * s;
        float colW = (pw - 84f * s) * 0.5f;
        Rect left = new Rect(panel.x + 28f * s, top, colW, bottom - top);
        Rect right = new Rect(panel.x + 28f * s + colW + 28f * s, top, colW, bottom - top);
        DrawRounded(left, new Color(1f, 1f, 1f, 0.04f), new Color(1f, 1f, 1f, 0.09f), 12f * s);
        DrawRounded(right, new Color(1f, 1f, 1f, 0.04f), new Color(1f, 1f, 1f, 0.09f), 12f * s);

        float lx = left.x + 16f * s, ly = left.y + 14f * s;
        LabelColored(new Rect(lx, ly, left.width - 32f * s, 20f * s), "收工记录", _smallMuted, Teal);
        ly += 24f * s;
        DrawStat(new Rect(lx, ly, (left.width - 24f * s) * 0.5f, 46f * s), "已收工", data.runs + " 次");
        DrawStat(new Rect(lx + (left.width - 24f * s) * 0.5f + 8f * s, ly, (left.width - 24f * s) * 0.5f, 46f * s), "最佳用时", string.IsNullOrEmpty(data.bestTime) ? "--:--" : data.bestTime);
        ly += 56f * s;
        DrawStat(new Rect(lx, ly, (left.width - 24f * s) * 0.5f, 46f * s), "最佳结局", string.IsNullOrEmpty(data.bestEnding) ? "尚未收工" : data.bestEnding);
        DrawStat(new Rect(lx + (left.width - 24f * s) * 0.5f + 8f * s, ly, (left.width - 24f * s) * 0.5f, 46f * s), "见闻", data.chronicle.Length + " 条");
        ly += 62f * s;
        LabelColored(new Rect(lx, ly, left.width - 32f * s, 20f * s), "见闻条目", _smallMuted, Teal);
        ly += 24f * s;
        if (data.chronicle.Length == 0)
        {
            Label(new Rect(lx, ly, left.width - 32f * s, 60f * s), "还没有见闻。\n开始骑行，骑近街边小店按 E 停下来尝尝。", _bodyMuted);
        }
        else
        {
            int start = Mathf.Max(0, data.chronicle.Length - 9);
            for (int i = start; i < data.chronicle.Length; i++)
            {
                float rowY = ly + (i - start) * 26f * s;
                if (rowY > left.yMax - 24f * s) break;
                DrawRounded(new Rect(lx, rowY + 8f * s, 6f * s, 6f * s), i == data.chronicle.Length - 1 ? Amber : Teal, new Color(0, 0, 0, 0), 3f * s);
                Label(new Rect(lx + 14f * s, rowY, left.width - 30f * s, 22f * s), data.chronicle[i], _small);
            }
        }

        float rx = right.x + 16f * s, ry = right.y + 14f * s;
        LabelColored(new Rect(rx, ry, colW - 32f * s, 20f * s), "存档码 SZDQ1", _smallMuted, Teal);
        ry += 24f * s;
        if (string.IsNullOrEmpty(_codeText)) _codeText = MenuSaveStore.BuildCode(data);
        Rect codeRect = new Rect(rx, ry, right.width - 32f * s, 128f * s);
        DrawRounded(codeRect, new Color(0f, 0f, 0f, 0.32f), new Color(1f, 1f, 1f, 0.10f), 8f * s);
        Label(new Rect(codeRect.x + 10f * s, codeRect.y + 8f * s, codeRect.width - 20f * s, codeRect.height - 14f * s), _codeText, _codeStyle);
        ry += 140f * s;
        Label(new Rect(rx, ry, right.width - 32f * s, 36f * s), "复制这段码发给朋友，或粘贴导入合并见闻、最佳结局与用时。", _bodyMuted);
        ry += 42f * s;
        float bw = (right.width - 44f * s) * 0.5f;
        if (ActionButton(new Rect(rx, ry, bw, 36f * s), "复制存档码", true)) CopySaveCode();
        if (ActionButton(new Rect(rx + bw + 12f * s, ry, bw, 36f * s), _importOpen ? "收起导入" : "导入存档码", false)) ToggleImportOpen();
        ry += 46f * s;
        if (_importOpen)
        {
            Rect inputRect = new Rect(rx, ry, right.width - 32f * s, 38f * s);
            DrawRounded(inputRect, new Color(0f, 0f, 0f, 0.35f), new Color(1f, 1f, 1f, 0.16f), 8f * s);
            if (_inputStyle == null)
            {
                _inputStyle = new GUIStyle(GUI.skin.textField);
                _inputStyle.font = _digits != null ? _digits : GUI.skin.font;
                _inputStyle.fontSize = Mathf.Max(9, Mathf.RoundToInt(12f * s));
                _inputStyle.normal.textColor = Ink;
                _inputStyle.focused.textColor = Ink;
                _inputStyle.hover.textColor = Ink;
                _inputStyle.padding = new RectOffset(Mathf.RoundToInt(8f * s), Mathf.RoundToInt(8f * s), Mathf.RoundToInt(4f * s), Mathf.RoundToInt(4f * s));
            }
            _importText = GUI.TextField(new Rect(inputRect.x + 4f * s, inputRect.y + 2f * s, inputRect.width - 8f * s, inputRect.height - 4f * s), _importText, 4096, _inputStyle);
            ry += 46f * s;
            if (ActionButton(new Rect(rx, ry, 140f * s, 34f * s), "确认导入", true))
            {
                if (ImportSaveCode(_importText))
                {
                    _importText = "";
                    _importOpen = false;
                }
            }
            if (!string.IsNullOrEmpty(_saveMessage))
                Label(new Rect(rx + 152f * s, ry, right.width - 184f * s, 34f * s), _saveMessage, _smallMuted);
        }
        else if (!string.IsNullOrEmpty(_saveMessage))
        {
            Label(new Rect(rx, ry, right.width - 32f * s, 24f * s), _saveMessage, _smallMuted);
        }
        Label(new Rect(rx, right.yMax - 32f * s, right.width - 32f * s, 20f * s), "存档码只包含见闻、结局、最佳用时与次数，不含账号信息。", _smallMuted);

        if (ActionButton(new Rect(panel.xMax - 138f * s, panel.yMax - 48f * s, 110f * s, 34f * s), "返回", true))
            ClosePanel();
    }

    private void DrawNotice()
    {
        if (string.IsNullOrEmpty(_notice)) return;
        if (Time.unscaledTime > _noticeUntil) { _notice = ""; return; }
        float w = Screen.width, h = Screen.height, s = _scale;
        float nw = 300f * s, nh = 40f * s;
        Rect r = new Rect(w * 0.5f - nw * 0.5f, h - 74f * s, nw, nh);
        DrawRounded(r, new Color(0.05f, 0.065f, 0.075f, 0.94f), new Color(Teal.r, Teal.g, Teal.b, 0.5f), nh * 0.5f);
        Label(r, _notice, _noticeStyle);
    }

    // ------------------------------------------------------------
    // 包内巡览（SZDQ_MENU_TOUR=1）：菜单 4 图 + 城市暂停/设置/角色/手机 6 图
    // ------------------------------------------------------------

    private static string TourShotDir()
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args != null)
        {
            for (int i = 0; i < args.Length; i++)
                if (args[i] != null && args[i].StartsWith(TourPrefix, StringComparison.OrdinalIgnoreCase))
                    return Path.GetFullPath(args[i].Substring(TourPrefix.Length));
        }
        string env = Env(TourShotsEnv);
        return !string.IsNullOrEmpty(env) ? Path.GetFullPath(env) : Path.Combine(Application.persistentDataPath, "menu_p10_tour");
    }

    private IEnumerator ShotRoutine(string name)
    {
        if (string.IsNullOrEmpty(_tourDir)) _tourDir = TourShotDir();
        Directory.CreateDirectory(_tourDir);
        string path = Path.Combine(_tourDir, name);
        ScreenCapture.CaptureScreenshot(path);
        yield return new WaitForSecondsRealtime(0.55f);
        long bytes = 0;
        try { if (File.Exists(path)) bytes = new FileInfo(path).Length; } catch { }
        Debug.Log("[MenuP10] shot " + name + " bytes=" + bytes);
    }

    private IEnumerator MenuTourRoutine()
    {
        _tourDir = TourShotDir();
        yield return new WaitForSecondsRealtime(1.5f);
        Debug.Log("[MenuP10] TOUR BEGIN dir=" + _tourDir);
        yield return ShotRoutine("p10-01-主菜单.png");

        OpenLoadoutPanel();
        RiderLoadout.SetOutfit(1);
        RiderLoadout.SetPaint(2);
        yield return new WaitForSecondsRealtime(0.55f);
        yield return ShotRoutine("p10-02-角色与载具.png");
        ClosePanel();
        yield return new WaitForSecondsRealtime(0.25f);

        OpenSettingsPanel();
        yield return new WaitForSecondsRealtime(0.45f);
        yield return ShotRoutine("p10-03-设置.png");
        ClosePanel();
        yield return new WaitForSecondsRealtime(0.25f);

        OpenSavePanel();
        yield return new WaitForSecondsRealtime(0.45f);
        yield return ShotRoutine("p10-04-主菜单-见闻录存档码.png");
        ClosePanel();
        yield return new WaitForSecondsRealtime(0.35f);

        _menuTourStage = 2;
        StartCity();
    }

    private IEnumerator CityTourRoutine()
    {
        _tourDir = TourShotDir();
        float waited = 0f;
        while (waited < 8f && (CityModeDirector.Instance == null || !CityModeDirector.Instance.Active
            || CityInteractionDirector.Instance == null || !CityInteractionDirector.Instance.Initialized))
        {
            yield return new WaitForSecondsRealtime(0.2f);
            waited += 0.2f;
        }
        yield return new WaitForSecondsRealtime(1.1f);
        Debug.Log("[MenuP10] CITY TOUR BEGIN dir=" + _tourDir);

        OpenPause();
        if (_pauseOpen) Time.timeScale = 0f;
        yield return new WaitForSecondsRealtime(0.5f);
        yield return ShotRoutine("p10-05-暂停菜单.png");

        OpenSettingsPanel();
        yield return new WaitForSecondsRealtime(0.45f);
        yield return ShotRoutine("p10-06-暂停-设置.png");
        ClosePanel();
        yield return new WaitForSecondsRealtime(0.2f);

        OpenLoadoutPanel();
        yield return new WaitForSecondsRealtime(0.45f);
        yield return ShotRoutine("p10-07-暂停-角色与载具.png");
        ClosePanel();
        yield return new WaitForSecondsRealtime(0.2f);

        ClosePause();
        yield return new WaitForSecondsRealtime(0.45f);

        CityInteractionDirector it = CityInteractionDirector.Instance;
        CityHud hud = FindObjectOfType<CityHud>();
        if (it != null && hud != null)
        {
            it.SetJournal(true);
            hud.SetPhoneTab(0);
            yield return new WaitForSecondsRealtime(0.5f);
            yield return ShotRoutine("p10-08-手机-导航.png");
            hud.SetPhoneTab(1);
            yield return new WaitForSecondsRealtime(0.45f);
            yield return ShotRoutine("p10-09-手机-消息.png");
            hud.SetPhoneTab(2);
            yield return new WaitForSecondsRealtime(0.45f);
            yield return ShotRoutine("p10-10-手机-见闻存档.png");
            it.SetJournal(false);
        }

        // P11 / W-QA-18：在真实包内触发一次快门，等 ScreenCapture 异步落盘并核对 PNG 文件头与大小。
        if (it != null)
        {
            it.SetPhotoMode(true);
            if (it.PhotoMode)
            {
                it.OrbitPhoto(140f, -24f);
                yield return new WaitForSecondsRealtime(0.55f);
                string photoPath = it.CapturePhoto();
                float waitedPhoto = 0f;
                while (waitedPhoto < 2.0f && it.IsCapturingPhoto)
                {
                    yield return new WaitForSecondsRealtime(0.1f);
                    waitedPhoto += 0.1f;
                }
                bool photoExists = !string.IsNullOrEmpty(photoPath) && File.Exists(photoPath);
                while (!photoExists && waitedPhoto < 3.2f)
                {
                    yield return new WaitForSecondsRealtime(0.1f);
                    waitedPhoto += 0.1f;
                    photoExists = !string.IsNullOrEmpty(photoPath) && File.Exists(photoPath);
                }
                long photoBytes = photoExists ? new FileInfo(photoPath).Length : 0L;
                bool photoPng = false;
                if (photoExists && photoBytes >= 8)
                {
                    try
                    {
                        byte[] head = new byte[8];
                        using (FileStream fs = File.OpenRead(photoPath)) fs.Read(head, 0, 8);
                        photoPng = head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47
                            && head[4] == 0x0D && head[5] == 0x0A && head[6] == 0x1A && head[7] == 0x0A;
                    }
                    catch (Exception e) { Debug.Log("[MenuP10] photo evidence read error=" + e.Message); }
                }
                Debug.Log("[MenuP10] photo evidence path=" + photoPath + " exists=" + photoExists + " bytes=" + photoBytes
                    + " png=" + photoPng + " count=" + it.PhotoCount + " err=" + it.LastPhotoError);
                it.SetPhotoMode(false);
                yield return new WaitForSecondsRealtime(0.25f);
            }
            else
            {
                Debug.Log("[MenuP10] photo evidence path= exists=False bytes=0 png=False count=" + it.PhotoCount + " err=SetPhotoMode_failed");
            }
        }
        Debug.Log("[MenuP10] TOUR FINISH shots=10 dir=" + _tourDir);
        yield return new WaitForSecondsRealtime(1.1f);
        Application.Quit();
    }

    // ------------------------------------------------------------
    // 命令行/环境工具
    // ------------------------------------------------------------

    private static string Env(string name)
    {
        string v = Environment.GetEnvironmentVariable(name);
        return v ?? "";
    }

    private static bool HasArg(string flag)
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args == null) return false;
        for (int i = 0; i < args.Length; i++)
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool AnySzdqProbeEnv()
    {
        try
        {
            System.Collections.IDictionary vars = Environment.GetEnvironmentVariables();
            foreach (DictionaryEntry e in vars)
            {
                string k = e.Key as string;
                if (string.IsNullOrEmpty(k)) continue;
                if (k.StartsWith("SZDQ_", StringComparison.OrdinalIgnoreCase) && k != MenuProbeEnv && k != MenuTourEnv)
                    return true;
            }
        }
        catch { /* ignore */ }
        return false;
    }

    private static bool HasAutomationFlag()
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args == null) return false;
        string[] prefixes =
        {
            "-batchmode", "-nographics", "-m0-", "-city", "-p3-", "-p4-", "-p5-", "-p6-", "-p7-", "-p8-", "-p9-",
            "-winp", "-menu-probe", "-autom", "-tour", "-probe", "-shot", "-soak", "-test", "-benchmark", "-climate",
            "-quality=", "-garage-evidence", "-ebike", "-hero", "-fps", "-aud", "-record"
        };
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (string.IsNullOrEmpty(a)) continue;
            if (string.Equals(a, "-garage-off", StringComparison.OrdinalIgnoreCase)) continue;
            for (int k = 0; k < prefixes.Length; k++)
                if (a.StartsWith(prefixes[k], StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}