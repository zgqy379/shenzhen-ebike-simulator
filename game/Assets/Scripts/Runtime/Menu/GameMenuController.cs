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

    private enum PanelKind { None, Loadout, Settings, Save, AudioMix }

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
                    {
                        string veh = "未启用";
                        if (!VehicleGarage.FlagDisabled)
                        {
                            VehicleGarage g = VehicleGarage.EnsureInstance();
                            VehicleEntry e = g != null ? g.EntryAt(g.AppliedIndex) : null;
                            veh = e != null ? e.name : "未选择";
                        }
                        return "角色与载具 | 骑手装扮 | 10 款载具 | " + RiderLoadout.GetOutfit(RiderLoadout.OutfitIndex).name
                            + " | " + veh;
                    }
                case PanelKind.Settings:
                    return "设置 | 画质 " + QualityNames[CurrentQualityChoice()] + " | 声音 " + (M0Sfx.Muted ? "静音" : "开启")
                        + " | 显示 " + (FullscreenDesired ? "全屏" : "窗口");
                case PanelKind.AudioMix:
                    return "五总线调音 | 音乐 " + GetBusVolumePercent("music") + "% · 环境 " + GetBusVolumePercent("amb") + "% · 电机 " + GetBusVolumePercent("veh")
                        + "% · 音效 " + GetBusVolumePercent("sfx") + "% · 界面 " + GetBusVolumePercent("ui") + "%";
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
    private Texture2D _menuBgTex;
    private Font _display;
    private Font _digits;

    private GUIStyle _title, _subtitle, _overline, _tagline, _body, _bodyMuted, _small, _smallMuted, _smallRight;
    private GUIStyle _itemTitle, _itemTitleOn, _itemDesc, _itemDescOn, _itemIndex, _itemIndexOn;
    private GUIStyle _panelTitle, _panelSub, _rowTitle, _rowDesc, _rowTag, _button, _buttonPrimary;
    private GUIStyle _codeStyle, _inputStyle, _statValue, _statLabel, _centerTitle, _centerMuted, _centerAccent, _noticeStyle;
    private GUIStyle _tabOn, _tabOff, _miniLabel, _miniValue, _wrapSmall;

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
        if (_menuBgTex != null) Destroy(_menuBgTex);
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
            SyncGarageUi();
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
        // 统一入口：主菜单阶段锁住独立车库（不自动弹、不响应 G、不画全屏界面），由「角色与载具」内嵌 10 款载具。
        SyncGarageUi();
    }

    /// <summary>把「10 款载具」统一挂到菜单面板：菜单/暂停/子面板期间锁住独立车库；角色与载具面板打开时启用内嵌 3D 预览。</summary>
    private void SyncGarageUi()
    {
        if (VehicleGarage.FlagDisabled) return;
        VehicleGarage g = VehicleGarage.EnsureInstance();
        if (g == null) return;
        bool menuOwns = _mainOpen || _pauseOpen || _panel != PanelKind.None;
        g.SetUiLocked(menuOwns);
        g.SetInlinePreviewActive(menuOwns && _panel == PanelKind.Loadout);
    }

    /// <summary>面板内「恢复默认」：骑手回白衬衫 + 载具回石墨灰标准版并写存档。</summary>
    public void ResetLoadoutAndVehicle()
    {
        RiderLoadout.ResetDefaults();
        VehicleGarage g = VehicleGarage.FlagDisabled ? null : VehicleGarage.EnsureInstance();
        if (g != null)
        {
            g.ApplySelection(0, true, false);
            g.PreviewSelect(0);
        }
        Debug.Log("[MenuP11] reset defaults outfit=0 vehicle=standard");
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
        if (!VehicleGarage.FlagDisabled)
        {
            VehicleGarage g = VehicleGarage.EnsureInstance();
            if (g != null)
            {
                g.SetUiLocked(true);
                g.PreviewSelect(g.AppliedIndex);
                g.SetInlinePreviewActive(true);
            }
        }
        Debug.Log("[MenuP11] panel=Loadout outfit=" + RiderLoadout.OutfitIndex + " vehicle=" + CurrentVehicleLabel());
    }

    private string CurrentVehicleLabel()
    {
        if (VehicleGarage.FlagDisabled) return "disabled";
        VehicleGarage g = VehicleGarage.EnsureInstance();
        VehicleEntry e = g != null ? g.EntryAt(g.AppliedIndex) : null;
        return e != null ? e.id : "none";
    }

    public void OpenSettingsPanel()
    {
        _panel = PanelKind.Settings;
        Debug.Log("[MenuP10] panel=Settings quality=" + QualityNames[CurrentQualityChoice()] + " muted=" + M0Sfx.Muted);
    }

    /// <summary>五总线独立调音二级面板（从设置页「五总线调音」按钮或代码入口打开）。</summary>
    public void OpenAudioMixPanel()
    {
        _panel = PanelKind.AudioMix;
        Debug.Log("[MenuP10] panel=AudioMix summary=" + PanelSummary);
    }

    public int GetBusVolumePercent(string bus)
    {
        return Mathf.RoundToInt(AudioDirector.GetBusUserGain(bus) * 100f);
    }

    public void SetBusVolumePercent(string bus, int percent)
    {
        int p = Mathf.Clamp(Mathf.RoundToInt(percent), 0, 100);
        AudioDirector.SetBusUserGain(bus, p / 100f);
        ShowNotice(AudioDirector.BusLabel(bus) + " 音量调至 " + p + "%");
        Debug.Log("[MenuP10] busVol bus=" + bus + " percent=" + p + " busLevel=" + AudioDirector.BusLevel(bus).ToString("0.000"));
    }

    public void AdjustBusVolumePercent(string bus, int deltaPercent)
    {
        SetBusVolumePercent(bus, GetBusVolumePercent(bus) + deltaPercent);
    }

    /// <summary>试听指定总线：有 AudioDirector 走生产音效池（含总线电平），主菜单尚未创建时回退直接按当前总线倍率播放本地片段。</summary>
    public bool PreviewBusAudio(string bus)
    {
        AudioDirector ad = AudioDirector.Instance != null ? AudioDirector.Instance : FindObjectOfType<AudioDirector>();
        if (ad != null) return ad.PlayBusPreviewCue(bus);
        string stem;
        switch (bus)
        {
            case "music": stem = "music_main_loop"; break;
            case "amb": stem = "amb_heavy_rain"; break;
            case "veh": stem = "veh_accel"; break;
            case "ui": stem = "ui_confirm"; break;
            default: stem = "ev_payment_success"; break;
        }
        AudioClip clip = Resources.Load<AudioClip>("Audio/Play/" + stem);
        if (clip == null) return false;
        if (_previewSource == null)
        {
            GameObject go = new GameObject("MenuAudioMixPreview");
            go.transform.SetParent(transform, false);
            _previewSource = go.AddComponent<AudioSource>();
            _previewSource.playOnAwake = false;
            _previewSource.spatialBlend = 0f;
            _previewSource.loop = false;
        }
        _previewSource.Stop();
        _previewSource.clip = clip;
        _previewSource.volume = Mathf.Clamp01(AudioDirector.MasterLevel * AudioDirector.BusLevel(bus) * 0.85f);
        _previewSource.Play();
        Debug.Log("[MenuP10] busPreview bus=" + bus + " volume=" + _previewSource.volume.ToString("0.000") + " via=menu-local-source");
        return true;
    }

    private AudioSource _previewSource;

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
        SyncGarageUi();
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
        SyncGarageUi();
        Debug.Log("[MenuP10] pause open s=" + (city.RouteS).ToString("0.0", CultureInfo.InvariantCulture));
    }

    public void ClosePause()
    {
        if (!_pauseOpen) return;
        _pauseOpen = false;
        _panel = PanelKind.None;
        UnfreezeTime();
        M0Input.InputLocked = false;
        SyncGarageUi();
        Debug.Log("[MenuP10] pause close");
    }

    public void StartCity()
    {
        Debug.Log("[MenuP10] start city");
        CityModeDirector.LaunchOverride = 1;
        Time.timeScale = 1f;
        _timeFrozen = false;
        _panel = PanelKind.None;
        M0Input.InputLocked = false;
        if (!VehicleGarage.FlagDisabled)
        {
            VehicleGarage g = VehicleGarage.EnsureInstance();
            if (g != null) g.SetInlinePreviewActive(false);
        }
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
        SyncGarageUi();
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
        _miniLabel = MakeStyle(_display, 11f * d, Muted, TextAnchor.MiddleLeft);
        _miniValue = MakeStyle(_digits, 12f * n, Ink, TextAnchor.MiddleRight);
        _wrapSmall = MakeStyle(_display, 12f * d, Muted, TextAnchor.UpperLeft);
        _wrapSmall.wordWrap = true;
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

    private static void PxBlend(Color32[] px, int w, int h, int x, int y, Color c)
    {
        if (x < 0 || y < 0 || x >= w || y >= h) return;
        Color dst = px[y * w + x];
        Color o = Color.Lerp(dst, new Color(c.r, c.g, c.b, 1f), Mathf.Clamp01(c.a));
        o.a = 1f;
        px[y * w + x] = o;
    }

    private static void PxRect(Color32[] px, int w, int h, float x0, float y0, float rw, float rh, Color c)
    {
        int ix0 = Mathf.RoundToInt(x0), iy0 = Mathf.RoundToInt(y0);
        int ix1 = Mathf.RoundToInt(x0 + rw), iy1 = Mathf.RoundToInt(y0 + rh);
        for (int y = Mathf.Max(0, iy0); y < Mathf.Min(h, iy1); y++)
            for (int x = Mathf.Max(0, ix0); x < Mathf.Min(w, ix1); x++)
                PxBlend(px, w, h, x, y, c);
    }

    private static void PxGlow(Color32[] px, int w, int h, float cx, float cy, float r, Color c)
    {
        int x0 = Mathf.Max(0, (int)(cx - r)), x1 = Mathf.Min(w - 1, (int)(cx + r));
        int y0 = Mathf.Max(0, (int)(cy - r)), y1 = Mathf.Min(h - 1, (int)(cy + r));
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float dx = (x - cx) / Mathf.Max(1f, r), dy = (y - cy) / Mathf.Max(1f, r);
                float d2 = dx * dx + dy * dy;
                if (d2 > 1f) continue;
                Color cc = c; cc.a = c.a * Mathf.Pow(1f - d2, 2f);
                PxBlend(px, w, h, x, y, cc);
            }
    }

    private static Texture2D MakeMenuBgTex()
    {
        const int W = 640, H = 360;
        Color32[] px = new Color32[W * H];
        int horizon = Mathf.RoundToInt(H * 0.36f); // y=0 底部，地平线位于从下往上 36%
        // 1) 深圳黄昏湿热天空：底部暖橙落霞 -> 中段粉金雾霭 -> 顶部深青蓝（青橙基准）
        for (int y = 0; y < H; y++)
        {
            float skyT = Mathf.Clamp01((y - horizon * 0.6f) / Mathf.Max(1f, (H - horizon * 0.6f)));
            Color c = skyT < 0.35f ? Color.Lerp(new Color(0.88f, 0.49f, 0.25f), new Color(0.62f, 0.36f, 0.34f), skyT / 0.35f)
                : Color.Lerp(new Color(0.62f, 0.36f, 0.34f), new Color(0.075f, 0.15f, 0.22f), (skyT - 0.35f) / 0.65f);
            for (int x = 0; x < W; x++)
            {
                float vign = 1f - 0.22f * Mathf.Abs(x / (float)W - 0.44f);
                Color cc = c * vign; cc.a = 1f;
                px[y * W + x] = cc;
            }
        }
        float vx = W * 0.43f; // 灭点略偏左，左侧留给标题、右侧菜单外露出街道
        // 2) 远景天际线楼群剪影（非真实地标通用轮廓，窗灯稀疏克制）
        for (int i = 0; i < 34; i++)
        {
            float bx = i * (W / 33f) - 8f;
            float bw = 15f + (i * 17 % 14);
            float bh = 22f + Mathf.Abs(Mathf.Sin(i * 1.71f)) * 62f + Mathf.Abs(Mathf.Cos(i * 0.63f)) * 18f;
            Color bc = new Color(0.16f, 0.19f, 0.26f, 0.86f);
            PxRect(px, W, H, bx, horizon - 1, bw, bh, bc);
            if (i % 6 == 3) PxRect(px, W, H, bx + bw * 0.45f, horizon + bh, 2f, 10f, new Color(0.16f, 0.19f, 0.26f, 0.8f));
            for (int wy = (int)(horizon + 5); wy < horizon + (int)bh - 5; wy += 8)
                for (int wx = (int)(bx + 3); wx < bx + bw - 3; wx += 6)
                    if (((wx * 13 + wy * 7 + i * 11) % 19) < 3)
                        PxRect(px, W, H, wx, wy, 2f, 3f, new Color(1.0f, 0.74f, 0.42f, 0.36f));
        }

        // 3) 湿沥青路面与非机动车道透视（先画路，再画路外侧街墙，从几何上杜绝街墙压到路中心）
        for (int y = 0; y < horizon; y++)
        {
            float depth = (horizon - y) / (float)horizon;
            float halfRoad = 22f + depth * depth * 390f;
            for (int x = 0; x < W; x++)
            {
                float dx = x - vx;
                float adx = Mathf.Abs(dx);
                if (adx <= halfRoad)
                {
                    bool bikeSide = dx > halfRoad * 0.48f && dx < halfRoad * 0.86f;
                    Color baseAsp = bikeSide ? new Color(0.22f, 0.14f, 0.12f) : new Color(0.12f, 0.13f, 0.16f);
                    float grain = (((x * 73 + y * 151) % 19) - 9) * 0.0022f;
                    Color c = baseAsp + new Color(grain, grain, grain, 0f);
                    float refl = Mathf.Max(0f, 1f - Mathf.Abs(dx - halfRoad * 0.62f) / 18f) * (1f - depth * 0.4f);
                    c = Color.Lerp(c, new Color(0.68f, 0.44f, 0.22f), refl * 0.22f);
                    c.a = 1f;
                    px[y * W + x] = c;
                }
                else if (adx < halfRoad + 5f + depth * 22f)
                {
                    px[y * W + x] = new Color(0.26f, 0.26f, 0.27f, 1f); // 路缘与人行道窄带
                }
            }
            PxBlend(px, W, H, Mathf.RoundToInt(vx + halfRoad * 0.48f), y, new Color(0.85f, 0.82f, 0.74f, 0.55f));
            PxBlend(px, W, H, Mathf.RoundToInt(vx + halfRoad * 0.86f), y, new Color(0.85f, 0.82f, 0.74f, 0.45f));
        }

        // 4) 两侧中景街墙：梯形立面底边严格落在路缘外侧（innerOff 恒大于 halfRoad），不越界到路面中心
        for (int side = -1; side <= 1; side += 2)
        {
            for (int k = 0; k < 10; k++)
            {
                float t0 = k / 10f, t1 = (k + 1) / 10f;
                float off0 = 32f + t0 * t0 * 405f, off1 = 32f + t1 * t1 * 405f; // road half=22+390t² -> 恒在路外 ≥10px
                float x0 = Mathf.Min(vx + side * off0, vx + side * off1);
                float x1 = Mathf.Max(vx + side * off0, vx + side * off1);
                float g0 = horizon - t0 * t0 * (horizon - 8f), g1 = horizon - t1 * t1 * (horizon - 8f);
                float r0 = g0 + 24f + t0 * t0 * 130f, r1 = g1 + 24f + t1 * t1 * 130f;
                Color wall = (k % 2 == 0) ? new Color(0.11f, 0.12f, 0.145f, 1f) : new Color(0.15f, 0.13f, 0.125f, 1f);
                int ix0 = Mathf.Max(0, (int)x0), ix1 = Mathf.Min(W - 1, (int)Mathf.Ceil(x1));
                for (int x = ix0; x <= ix1; x++)
                {
                    float f = (x1 - x0) > 0.5f ? Mathf.Clamp01((x - x0) / (x1 - x0)) : 0f;
                    int yb = Mathf.RoundToInt(Mathf.Lerp(g0, g1, f));
                    int yt = Mathf.RoundToInt(Mathf.Lerp(r0, r1, f));
                    if (yt <= yb + 2) continue;
                    int yShopTop = Mathf.Min(yt - 2, yb + Mathf.Max(5, Mathf.RoundToInt((yt - yb) * 0.20f)));
                    // 店招/橱窗玻璃：带深色窗棂分格，不是一整块橙色实心板
                    for (int y = Mathf.Max(0, yb + 1); y <= yShopTop && y < H; y++)
                    {
                        bool mullion = ((x - ix0) % 7 == 0) || (y == yShopTop);
                        PxBlend(px, W, H, x, y, mullion ? new Color(0.08f, 0.08f, 0.09f, 1f) : new Color(0.86f, 0.58f, 0.30f, 0.76f));
                    }
                    // 上部住宅窗格
                    for (int y = Mathf.Max(0, yShopTop + 4); y <= Mathf.Min(H - 1, yt - 3); y++)
                    {
                        bool winY = ((y - yShopTop) % 9) < 4;
                        bool winX = ((x - ix0) % 6) < 3;
                        if (winY && winX)
                        {
                            float lit = ((x * 5 + y * 3 + k * 7) % 5 == 0) ? 0.42f : 0.10f;
                            PxBlend(px, W, H, x, y, new Color(1f, 0.76f, 0.44f, lit));
                        }
                    }
                    // 墙面其余区域
                    for (int y = Mathf.Max(0, yb); y <= Mathf.Min(H - 1, yt); y++)
                    {
                        if (y <= yShopTop) continue;
                        bool winY = ((y - yShopTop) % 9) < 4 && ((x - ix0) % 6) < 3 && y >= yShopTop + 4;
                        if (!winY) PxBlend(px, W, H, x, y, wall);
                    }
                }
            }
        }
        // 极克制的地平线暖雾（单遍衰减，不做上百次 alpha 叠加）
        for (int y = Mathf.Max(0, horizon - 18); y < Mathf.Min(H, horizon + 24); y++)
        {
            float wgt = 1f - Mathf.Abs(y - (horizon + 3f)) / 24f;
            if (wgt <= 0f) continue;
            for (int x = 0; x < W; x += 2)
                PxBlend(px, W, H, x, y, new Color(1f, 0.64f, 0.32f, wgt * 0.08f));
        }

        // 5) 过街天桥剪影（跨越街道中上部，增强深圳深南大道识别感）
        int bridgeY = horizon + 42;
        PxRect(px, W, H, vx - 190, bridgeY, 380, 9, new Color(0.09f, 0.11f, 0.14f, 0.96f));
        PxRect(px, W, H, vx - 190, bridgeY + 9, 380, 2, new Color(0.22f, 0.26f, 0.30f, 0.8f));
        PxRect(px, W, H, vx - 122, horizon - 6, 6, bridgeY - horizon + 8, new Color(0.09f, 0.11f, 0.14f, 0.96f));
        PxRect(px, W, H, vx + 116, horizon - 6, 6, bridgeY - horizon + 8, new Color(0.09f, 0.11f, 0.14f, 0.96f));
        for (int bx = (int)vx - 178; bx < vx + 180; bx += 18)
            PxRect(px, W, H, bx, bridgeY + 3, 5, 3, new Color(1f, 0.74f, 0.38f, 0.42f));

        // 6) 路灯暖光池与灯杆
        for (int k = 0; k < 6; k++)
        {
            float t = (k + 1) / 7f;
            for (int side = -1; side <= 1; side += 2)
            {
                float lx = vx + side * (26f + t * t * 250f);
                float ly = horizon - t * t * 118f;
                float poleH = 22f + t * 44f;
                PxRect(px, W, H, lx, ly, Mathf.Max(1.5f, 3f * t + 1f), poleH, new Color(0.09f, 0.10f, 0.12f, 0.95f));
                PxGlow(px, W, H, lx, ly + poleH, 16f + t * 18f, new Color(1f, 0.72f, 0.32f, 0.62f));
                PxGlow(px, W, H, lx - side * 12f, ly - 2f, 20f + t * 20f, new Color(1f, 0.62f, 0.26f, 0.22f));
            }
        }

        // 7) 白领主角小车剪影（白衬衫、浅灰头盔、哑光灰电鸡、红尾灯）在灭点右侧车道往家骑
        float hx = vx + 22f, hy = horizon - 34f;
        PxGlow(px, W, H, hx, hy + 7f, 22f, new Color(0.95f, 0.18f, 0.12f, 0.32f)); // 尾灯红光晕
        PxRect(px, W, H, hx - 6, hy + 2, 12, 11, new Color(0.26f, 0.28f, 0.31f, 1f)); // 电鸡车身
        PxRect(px, W, H, hx - 5, hy - 5, 10, 7, new Color(0.07f, 0.075f, 0.085f, 1f)); // 后轮
        PxRect(px, W, H, hx - 7, hy + 3, 14, 3, new Color(0.90f, 0.18f, 0.12f, 0.98f)); // 红色尾灯条
        PxRect(px, W, H, hx - 6, hy + 12, 12, 14, new Color(0.90f, 0.89f, 0.85f, 1f)); // 白衬衫后背
        PxRect(px, W, H, hx - 5, hy + 26, 10, 4, new Color(0.76f, 0.78f, 0.80f, 1f)); // 浅灰头盔下沿
        PxRect(px, W, H, hx - 4, hy + 29, 8, 7, new Color(0.80f, 0.82f, 0.84f, 1f)); // 浅灰头盔顶

        Texture2D texOut = new Texture2D(W, H, TextureFormat.RGBA32, false, false);
        texOut.name = "MenuDuskCommuteKeyVisual";
        texOut.filterMode = FilterMode.Bilinear;
        texOut.wrapMode = TextureWrapMode.Clamp;
        texOut.SetPixels32(px);
        texOut.Apply(false, false);
        texOut.hideFlags = HideFlags.HideAndDontSave;
        return texOut;
    }

    /// <summary>主菜单专用主视觉：黄昏天光渐变 + 深圳天际线/店招/天桥/湿路灯光 + 白衬衫骑手下班剪影。</summary>
    private void DrawMenuKeyVisual()
    {
        float w = Screen.width, h = Screen.height, s = _scale;
        if (_menuBgTex == null) _menuBgTex = MakeMenuBgTex();
        GUI.DrawTexture(new Rect(0f, 0f, w, h), _menuBgTex, ScaleMode.StretchToFill, false);

        // 顶部与底部轻微压暗，让左侧文字与右侧菜单卡有干净阅读场，同时保留黄昏与街灯氛围。
        DrawRect(new Rect(0f, 0f, w, 52f * s), new Color(0f, 0f, 0f, 0.22f));
        DrawRect(new Rect(0f, h - 118f * s, w, 118f * s), new Color(0.02f, 0.03f, 0.04f, 0.48f));

        // 下班路线小路线尺（放在底部信息上方，文字提亮，不压在暗处）
        float ry = h - 128f * s;
        float x0 = 68f * s, x1 = Mathf.Min(w * 0.44f, 430f * s);
        DrawRect(new Rect(x0, ry, x1 - x0, 2f * s), new Color(0.30f, 0.86f, 0.76f, 0.45f));
        DrawRect(new Rect(x0, ry, (x1 - x0) * 0.62f, 2f * s), new Color(0.96f, 0.71f, 0.12f, 0.88f));
        float[] xs = { x0, (x0 + x1) * 0.5f, x1 };
        string[] names = { "车公庙", "深南大道", "白石洲" };
        for (int i = 0; i < xs.Length; i++)
        {
            float dx = xs[i];
            Color dot = i == 0 ? Teal : (i == 1 ? new Color(0.18f, 0.77f, 0.71f, 0.95f) : Amber);
            DrawRounded(new Rect(dx - 4f * s, ry - 3f * s, 8f * s, 8f * s), dot, new Color(0f, 0f, 0f, 0.5f), 4f * s);
            Label(new Rect(dx - 8f * s, ry - 25f * s, 100f * s, 20f * s), names[i], _small);
        }
    }

    // ------------------------------------------------------------
    // 主菜单
    // ------------------------------------------------------------

    private void DrawMainMenu()
    {
        float w = Screen.width, h = Screen.height, s = _scale;
        DrawMenuKeyVisual();
        // 左侧品牌区深色渐变块（近似实色 + 细线分隔）
        Rect left = new Rect(0f, 0f, Mathf.Min(w * 0.56f, 760f * s), h);
        DrawRect(left, new Color(0.018f, 0.028f, 0.034f, 0.48f));
        DrawRect(new Rect(left.xMax - Mathf.Max(1f, s), 0f, Mathf.Max(1f, s), h), new Color(1f, 1f, 1f, 0.08f));

        float lx = 68f * s;
        float top = Mathf.Max(58f * s, h * 0.11f);
        Label(new Rect(lx, top, 520f * s, 24f * s), "SHENZHEN · 18:20 · 下班路", _overline);
        Label(new Rect(lx, top + 26f * s, 640f * s, 86f * s), "深圳电鸡模拟器", _title);
        Label(new Rect(lx + 4f * s, top + 112f * s, 560f * s, 22f * s), "SHENZHEN E-BIKE SIMULATOR", _subtitle);
        DrawRect(new Rect(lx, top + 146f * s, 64f * s, 4f * s), Teal);
        Label(new Rect(lx, top + 168f * s, 560f * s, 34f * s), "从车公庙骑回白石洲，7.8 公里下班路。", _tagline);
        Label(new Rect(lx, top + 214f * s, 560f * s, 24f * s), "7 家店与换电 · " + CurrentEventCountLabel() + " 事件库遭遇 · 7 个结局 · 10 款电鸡", _bodyMuted);

        // 左下角：存档摘要 + 操作提示
        P9BestFile save = SaveData;
        Label(new Rect(lx, h - 96f * s, 560f * s, 22f * s), "收工记录：" + MenuSaveStore.SummaryLine(save), _smallMuted);
        Label(new Rect(lx, h - 66f * s, 560f * s, 22f * s), Application.isMobilePlatform ? "点按右侧条目进入 · 直接点选卡片与按钮" : "鼠标点击 或 数字键 1–5 选择 · Enter 确认 · Esc 返回", _smallMuted);
        Label(new Rect(lx, h - 40f * s, 560f * s, 20f * s), (Application.isMobilePlatform ? "深圳电鸡模拟器 · 触控操作" : "深圳电鸡模拟器 · Windows · 键鼠操作"), _smallMuted);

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
            Label(new Rect(r.x + 16f * s, r.y + 12f * s, r.width - 60f * s, 30f * s), title, _itemTitleOn);
            Label(new Rect(r.x + 16f * s, r.y + 44f * s, r.width - 60f * s, 20f * s), desc, _itemDescOn);
            LabelColored(new Rect(r.xMax - 52f * s, r.y + 18f * s, 36f * s, 22f * s), index, _itemIndexOn, TealDeep);
        }
        else
        {
            DrawRounded(r, hover ? new Color(1f, 1f, 1f, 0.13f) : new Color(1f, 1f, 1f, 0.055f), new Color(1f, 1f, 1f, 0.12f), 14f * s);
            Label(new Rect(r.x + 16f * s, r.y + 12f * s, r.width - 60f * s, 30f * s), title, _itemTitle);
            Label(new Rect(r.x + 16f * s, r.y + 44f * s, r.width - 60f * s, 20f * s), desc, _itemDesc);
            Label(new Rect(r.xMax - 52f * s, r.y + 18f * s, 36f * s, 22f * s), index, _itemIndex);
        }
        if (HitButton(r) && onClick != null) onClick();
    }

    // ------------------------------------------------------------
    // 暂停菜单
    // ------------------------------------------------------------

    private void DrawPause()
    {
        float w = Screen.width, h = Screen.height, s = _scale;
        DrawScrim(0.82f);
        float pw = 560f * s;
        float ph = 548f * s;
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
        DrawPauseItem(new Rect(bx, iy, bw, ih), "01", "继续骑行", Application.isMobilePlatform ? "继续下班通勤" : "回到路上（Esc）", true, ClosePause);
        iy += ih + gap;
        DrawPauseItem(new Rect(bx, iy, bw, ih), "02", "角色与载具", "4 套装扮 + 10 款载具（内嵌 3D 预览）", false, OpenLoadoutPanel);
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
        float textW = r.width - 86f * s;
        if (primary)
        {
            DrawRounded(r, hover ? new Color(0.26f, 0.86f, 0.80f, 1f) : Teal, new Color(1f, 1f, 1f, 0.18f), 12f * s);
            Label(new Rect(r.x + 16f * s, r.y + 8f * s, textW, 26f * s), title, MakeStyleOn(_itemTitleOn, TealDeep, 20f));
            Label(new Rect(r.x + 16f * s, r.y + 33f * s, textW, 18f * s), FitText(_itemDescOn, desc, textW), _itemDescOn);
            LabelColored(new Rect(r.xMax - 66f * s, r.y + 16f * s, 46f * s, 20f * s), index, _itemIndexOn, TealDeep);
        }
        else
        {
            DrawRounded(r, hover ? new Color(1f, 1f, 1f, 0.13f) : new Color(1f, 1f, 1f, 0.055f), new Color(1f, 1f, 1f, 0.12f), 12f * s);
            Label(new Rect(r.x + 16f * s, r.y + 8f * s, textW, 26f * s), FitText(_itemTitle, title, textW), _itemTitle);
            Label(new Rect(r.x + 16f * s, r.y + 33f * s, textW, 18f * s), FitText(_itemDesc, desc, textW), _itemDesc);
            LabelColored(new Rect(r.xMax - 66f * s, r.y + 16f * s, 46f * s, 20f * s), index, _itemIndex, Muted);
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
        DrawScrim(0.84f);
        float w = Screen.width, h = Screen.height, s = _scale;
        if (_panel == PanelKind.Loadout) { DrawLoadoutPanel(w, h, s); return; }
        if (_panel == PanelKind.Settings) { DrawSettingsPanel(w, h, s); return; }
        if (_panel == PanelKind.AudioMix) { DrawAudioMixPanel(w, h, s); return; }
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
        float pw = Mathf.Min(w - 36f * s, 1060f * s);
        float ph = Mathf.Min(h - 24f * s, 672f * s);
        Rect panel = new Rect(w * 0.5f - pw * 0.5f, h * 0.5f - ph * 0.5f, pw, ph);
        DrawPanelFrame(panel, "CHARACTER & RIDE · 角色与载具", "下班换装，挑一辆电鸡",
            "骑手 4 套装扮 + 10 款合规载具（全部 ≤25 km/h）· 点击即应用并记住 · 内嵌 3D 预览 · Esc 返回", s);

        VehicleGarage garage = VehicleGarage.FlagDisabled ? null : VehicleGarage.EnsureInstance();
        VehicleEntry selE = garage != null ? garage.EntryAt(garage.SelectedIndex) : null;
        int selIdx = garage != null ? garage.SelectedIndex : 0;

        float top = panel.y + 112f * s;
        float bottom = panel.yMax - 58f * s;
        float colH = bottom - top;
        float leftW = 278f * s;
        float midW = 352f * s;
        float rightW = pw - 48f * s - leftW - midW - 32f * s;
        Rect left = new Rect(panel.x + 24f * s, top, leftW, colH);
        Rect mid = new Rect(left.xMax + 16f * s, top, midW, colH);
        Rect right = new Rect(mid.xMax + 16f * s, top, rightW, colH);
        DrawRounded(left, new Color(1f, 1f, 1f, 0.035f), new Color(1f, 1f, 1f, 0.09f), 12f * s);
        DrawRounded(mid, new Color(1f, 1f, 1f, 0.035f), new Color(1f, 1f, 1f, 0.09f), 12f * s);
        DrawRounded(right, new Color(1f, 1f, 1f, 0.035f), new Color(1f, 1f, 1f, 0.09f), 12f * s);

        // -------- 左列：骑手装扮 4 套 --------
        LabelColored(new Rect(left.x + 12f * s, left.y + 10f * s, leftW - 24f * s, 20f * s),
            "骑手装扮 · " + RiderLoadout.OutfitCount + " 套", _smallMuted, Teal);
        int oi = RiderLoadout.OutfitIndex;
        float oGap = 8f * s;
        float rowH = Mathf.Min(94f * s, (left.height - 42f * s - oGap * (RiderLoadout.OutfitCount - 1)) / RiderLoadout.OutfitCount);
        float ry = left.y + 34f * s;
        for (int i = 0; i < RiderLoadout.OutfitCount; i++)
        {
            RiderLoadout.OutfitDef def = RiderLoadout.GetOutfit(i);
            Rect r = new Rect(left.x + 10f * s, ry, left.width - 20f * s, rowH);
            bool sel = i == oi;
            bool hover = r.Contains(Event.current.mousePosition);
            DrawRounded(r, sel ? new Color(0.10f, 0.28f, 0.27f, 0.96f) : (hover ? new Color(1f, 1f, 1f, 0.10f) : new Color(1f, 1f, 1f, 0.035f)),
                sel ? Teal : new Color(1f, 1f, 1f, 0.10f), 10f * s);
            DrawRounded(new Rect(r.x + 12f * s, r.y + 9f * s, 32f * s, 20f * s), def.top, new Color(1f, 1f, 1f, 0.28f), 4f * s);
            DrawRounded(new Rect(r.x + 12f * s, r.y + 31f * s, 32f * s, 13f * s), def.bottom, new Color(1f, 1f, 1f, 0.22f), 3f * s);
            float tx = r.x + 58f * s;
            Label(new Rect(tx, r.y + 6f * s, r.width - 112f * s, 22f * s), FitText(_rowTitle, def.name, r.width - 112f * s), _rowTitle);
            LabelColored(new Rect(r.xMax - 54f * s, r.y + 8f * s, 44f * s, 18f * s), sel ? "已选" : def.tag, _rowTag, sel ? Teal : Muted);
            Label(new Rect(tx, r.y + 30f * s, r.width - 68f * s, 38f * s), def.desc, _rowDesc);
            if (HitButton(r)) RiderLoadout.SetOutfit(i);
            ry += rowH + oGap;
        }

        // -------- 中列：10 款载具（统一数据源 vehicle_catalog.json） --------
        int count = garage != null ? garage.CatalogCount : 0;
        LabelColored(new Rect(mid.x + 12f * s, mid.y + 10f * s, midW - 24f * s, 20f * s),
            garage == null ? "电鸡载具 · 车库未启用（-garage-off）" : ("电鸡载具 · " + count + " 款（统一车库）"), _smallMuted, Teal);
        if (garage != null && count > 0)
        {
            float mPad = 10f * s;
            float mGapX = 8f * s, mGapY = 7f * s;
            float cardW = (midW - mPad * 2f - mGapX) * 0.5f;
            float cardTop = mid.y + 34f * s;
            float cardH = Mathf.Min(84f * s, (mid.height - 42f * s - mGapY * 4f) / 5f);
            for (int i = 0; i < count && i < 10; i++)
            {
                VehicleEntry e = garage.EntryAt(i);
                if (e == null) continue;
                int col = i % 2;
                int row = i / 2;
                Rect r = new Rect(mid.x + mPad + col * (cardW + mGapX), cardTop + row * (cardH + mGapY), cardW, cardH);
                bool sel = i == selIdx;
                bool hover = r.Contains(Event.current.mousePosition);
                DrawRounded(r, sel ? new Color(0.075f, 0.215f, 0.205f, 0.98f) : (hover ? new Color(1f, 1f, 1f, 0.10f) : new Color(1f, 1f, 1f, 0.04f)),
                    sel ? Teal : new Color(1f, 1f, 1f, 0.10f), 9f * s);
                DrawRounded(new Rect(r.x + 8f * s, r.y + 8f * s, 6f * s, cardH - 16f * s), e.PaintColor, new Color(1f, 1f, 1f, 0.24f), 3f * s);
                LabelColored(new Rect(r.x + 19f * s, r.y + 4f * s, 28f * s, 20f * s), (i + 1).ToString("00"), _rowTag, sel ? Teal : Muted);
                Label(new Rect(r.x + 46f * s, r.y + 4f * s, cardW - 52f * s, 24f * s), FitText(_rowTitle, e.shortName, cardW - 52f * s), _rowTitle);
                Label(new Rect(r.x + 19f * s, r.y + 29f * s, cardW - 26f * s, 18f * s), FitText(_rowTag, e.tag, cardW - 26f * s), _rowTag);
                Label(new Rect(r.x + 19f * s, r.y + 49f * s, cardW - 26f * s, 18f * s),
                    string.Format(CultureInfo.InvariantCulture, "{0:0} km/h · {1:0} kg", e.maxSpeedKmh, e.massKg), _smallMuted);
                if (HitButton(r))
                {
                    if (garage.ApplySelection(i, true, false))
                        Debug.Log("[MenuP11] select vehicle id=" + e.id + " outfit=" + RiderLoadout.OutfitIndex);
                }
            }
        }
        else
        {
            Label(new Rect(mid.x + 14f * s, mid.y + 46f * s, midW - 28f * s, 60f * s),
                "当前命令行关闭了载具车库。", _bodyMuted);
        }

        // -------- 右列：内嵌 3D 预览 + 名称/描述 + 六项参数 --------
        float rx = right.x + 12f * s;
        float rw = right.width - 24f * s;
        float py0 = right.y + 10f * s;
        float previewH = rw * (660f / 1200f);
        Rect pv = new Rect(rx, py0, rw, previewH);
        DrawRounded(pv, new Color(0.015f, 0.022f, 0.032f, 1f), new Color(1f, 1f, 1f, 0.12f), 8f * s);
        RenderTexture rt = garage != null ? garage.PreviewTexture : null;
        if (rt != null)
            GUI.DrawTexture(new Rect(pv.x + 2f * s, pv.y + 2f * s, pv.width - 4f * s, pv.height - 4f * s), rt, ScaleMode.ScaleToFit, false);
        else
            Label(new Rect(pv.x, pv.y, pv.width, pv.height), garage == null ? "载具车库未启用" : "正在准备 3D 预览…", _centerMuted);

        float ty = pv.yMax + 6f * s;
        if (selE != null)
        {
            Label(new Rect(rx, ty, rw, 26f * s), FitText(_rowTitle, selE.name, rw), _rowTitle);
            ty += 25f * s;
            LabelColored(new Rect(rx, ty, rw, 18f * s), FitText(_rowTag, selE.category + " · " + selE.tag, rw), _rowTag, Teal);
            ty += 19f * s;
            Label(new Rect(rx, ty, rw, 34f * s), selE.description, _wrapSmall);
            ty += 36f * s;

            float cw = (rw - 10f * s) * 0.5f;
            float ch = 33f * s;
            DrawMiniStat(new Rect(rx, ty, cw, ch), "极速", string.Format(CultureInfo.InvariantCulture, "{0:0} km/h", selE.maxSpeedKmh),
                selE.maxSpeedKmh / 25f, AccentColor());
            DrawMiniStat(new Rect(rx + cw + 10f * s, ty, cw, ch), "0–20 加速", string.Format(CultureInfo.InvariantCulture, "{0:0.00} s", selE.zeroTo20Seconds),
                (5.8f - selE.zeroTo20Seconds) / 2.0f, AccentColor());
            ty += ch;
            DrawMiniStat(new Rect(rx, ty, cw, ch), "满电续航", string.Format(CultureInfo.InvariantCulture, "{0:0} km", selE.RangeKm),
                selE.RangeKm / 30f, Amber);
            DrawMiniStat(new Rect(rx + cw + 10f * s, ty, cw, ch), "整车质量", string.Format(CultureInfo.InvariantCulture, "{0:0} kg", selE.massKg),
                selE.massKg / 130f, new Color(0.55f, 0.72f, 0.95f, 1f));
            ty += ch;
            DrawMiniStat(new Rect(rx, ty, cw, ch), "干地制动", string.Format(CultureInfo.InvariantCulture, "{0:0.00} m", selE.brakeDistance20DryM),
                (5.0f - selE.brakeDistance20DryM) / 2.0f, AccentColor());
            DrawMiniStat(new Rect(rx + cw + 10f * s, ty, cw, ch), "雨天适应", string.Format(CultureInfo.InvariantCulture, "{0:0}%", 100f / Mathf.Max(0.5f, selE.wetnessFactor)),
                (1.35f - selE.wetnessFactor) / 0.55f, new Color(0.55f, 0.85f, 0.98f, 1f));
        }
        else
        {
            Label(new Rect(rx, ty, rw, 24f * s), "载具数据未载入", _bodyMuted);
        }
        float tipY = right.yMax - 44f * s;
        DrawRect(new Rect(rx, tipY, rw, Mathf.Max(1f, s)), new Color(1f, 1f, 1f, 0.08f));
        Label(new Rect(rx, tipY + 8f * s, rw, 18f * s), "全部合规不改限速 · 骑行中按 G 打开完整车库", _smallMuted);
        Label(new Rect(rx, tipY + 24f * s, rw, 18f * s), "预览与实车同步 · 选择写入本机存档", _smallMuted);

        // -------- 底栏 --------
        float by = panel.yMax - 46f * s;
        if (ActionButton(new Rect(panel.x + 24f * s, by, 118f * s, 32f * s), "恢复默认", false))
            ResetLoadoutAndVehicle();
        if (ActionButton(new Rect(panel.xMax - 122f * s, by, 98f * s, 32f * s), "完成", true))
            ClosePanel();
        string applied = RiderLoadout.DescribeScene();
        string status = "当前：" + RiderLoadout.GetOutfit(RiderLoadout.OutfitIndex).name + " · "
            + (selE != null ? selE.name : "未启用载具")
            + (applied.StartsWith("outfit=") ? " · 已实时套用" : " · 进入骑行后套用");
        float sx = panel.x + 156f * s, sw = pw - 156f * s - 134f * s;
        Label(new Rect(sx, by, sw, 32f * s), FitText(_smallMuted, status, sw), _smallMuted);
    }

    private static Color AccentColor() { return new Color(0.28f, 0.86f, 0.76f, 1f); }

    private void DrawMiniStat(Rect r, string label, string value, float fill01, Color barColor)
    {
        float s = _scale;
        Label(new Rect(r.x, r.y, r.width * 0.46f, 16f * s), label, _miniLabel);
        Label(new Rect(r.x + r.width * 0.40f, r.y, r.width * 0.60f, 16f * s), value, _miniValue);
        DrawRect(new Rect(r.x, r.y + 20f * s, r.width, 4f * s), new Color(0.15f, 0.18f, 0.23f, 1f));
        DrawRect(new Rect(r.x, r.y + 20f * s, r.width * Mathf.Clamp01(fill01), 4f * s), barColor);
    }

    private void DrawSettingsPanel(float w, float h, float s)
    {
        float pw = Mathf.Min(w - 48f * s, 680f * s);
        float ph = Mathf.Min(h - 32f * s, 556f * s);
        Rect panel = new Rect(w * 0.5f - pw * 0.5f, h * 0.5f - ph * 0.5f, pw, ph);
        DrawPanelFrame(panel, "SETTINGS · 设置", "画质、声音与显示", "设置立即生效并记住 · Esc 返回", s);

        float y = panel.y + 120f * s;
        float lx = panel.x + 32f * s;
        float lw = pw - 64f * s;
        float rowH = 62f * s;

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
        Rect mixBtn = new Rect(panel.xMax - 32f * s - 320f * s, y - 4f * s, 116f * s, 36f * s);
        float soundTxtW = Mathf.Max(80f * s, mixBtn.x - (lx + 120f * s) - 14f * s);
        string soundDesc = Application.isMobilePlatform ? "点右侧按钮调音与静音" : "按 M 静音 · 右侧调五条总线";
        Label(new Rect(lx + 120f * s, y, soundTxtW, 22f * s), FitText(_smallMuted, soundDesc, soundTxtW), _smallMuted);
        if (ActionButton(mixBtn, "五总线调音", false))
            OpenAudioMixPanel();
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
        y += 14f * s;
        Label(new Rect(lx, y, 180f * s, 22f * s), "本机存档与版本", _body);
        Label(new Rect(lx + 120f * s, y, lw - 120f * s, 22f * s), FitText(_smallMuted, (Application.isMobilePlatform ? "Android 移动端 · 触控操作 · 装扮 / 载具 / 画质偏好沿用" : "Windows 桌面版 0.1.0 · 装扮 / 载具 / 画质 / 显示偏好沿用"), lw - 120f * s), _smallMuted);
        y += 28f * s;
        Label(new Rect(lx, y, 120f * s, 20f * s), "存档文件", _smallMuted);
        Label(new Rect(lx + 120f * s, y, lw - 120f * s, 20f * s), FitText(_smallMuted, MenuSaveStore.SavePath, lw - 120f * s), _smallMuted);
        y += 24f * s;
        Label(new Rect(lx, y, lw, 20f * s), FitText(_smallMuted, "隐私说明：纯单机运行，不收集或上传个人身份信息、通讯录或精确位置；存档仅保存在本机。", lw), _smallMuted);
        y += 24f * s;

        // CC BY 4.0 / Stability AI / ODbL 随包内游戏内可见署名（不能只躺在仓库文档里）
        Label(new Rect(lx, y, lw, 16f * s), FitText(_smallMuted, "署名：Antony - LOD Man by Egunoff (CC BY 4.0, 修改简化) · Powered by Stability AI", lw), _smallMuted);
        Label(new Rect(lx, y + 18f * s, lw, 16f * s), FitText(_smallMuted, "地图 © OpenStreetMap contributors (ODbL) · 字体 得意黑/Barlow/Noto Sans SC (OFL 1.1)", lw), _smallMuted);
        Label(new Rect(lx, y + 36f * s, lw, 16f * s), FitText(_smallMuted, "许可全文：包内 StreamingAssets/（THIRD_PARTY_NOTICES / SF3D 协议 / OFL 全文）", lw), _smallMuted);

        if (ActionButton(new Rect(panel.xMax - 138f * s, panel.yMax - 48f * s, 110f * s, 34f * s), "返回", true))
            ClosePanel();
    }

    private string CurrentEventCountLabel()
    {
        EventLibrary lib;
        string st;
        if (EventLibrary.TryLoadDocument(out lib, out st) && lib != null && lib.Count > 0)
            return lib.Count.ToString();
        return "100";
    }

    private void DrawAudioMixPanel(float w, float h, float s)
    {
        float pw = Mathf.Min(w - 32f * s, 860f * s);
        float ph = Mathf.Min(h - 24f * s, 580f * s);
        Rect panel = new Rect(w * 0.5f - pw * 0.5f, h * 0.5f - ph * 0.5f, pw, ph);
        DrawPanelFrame(panel, "AUDIO MIX · 五总线调音", "五条总线，各自音量随手调",
            "调节实时作用于正在播放的音乐、雨声与电机链条声并自动保存 · 试听音量随当前档位变化", s);

        float lx = panel.x + 32f * s;
        float lw = pw - 64f * s;
        float y = panel.y + 114f * s;
        string[] labels = { "背景音乐", "环境天气", "电机载具", "事件音效", "界面提示" };
        string[] descs = { "配乐与情绪氛围层", "雨声·雷声·街道环境层", "电机链条与加速制动声", "碰撞·扫码·遭遇提示", "点击·确认·快门提示音" };
        for (int i = 0; i < AudioDirector.BusIds.Length; i++)
        {
            string bus = AudioDirector.BusIds[i];
            int pct = GetBusVolumePercent(bus);
            float gain = AudioDirector.GetBusUserGain(bus);

            Label(new Rect(lx, y + 8f * s, 122f * s, 26f * s), labels[i], _rowTitle);
            Label(new Rect(lx, y + 34f * s, 176f * s, 18f * s), descs[i], _rowDesc);

            float barX = lx + 188f * s, barY = y + 20f * s, barW = 142f * s, barH = 12f * s;
            DrawRounded(new Rect(barX, barY, barW, barH), new Color(1f, 1f, 1f, 0.10f), new Color(1f, 1f, 1f, 0.20f), 6f * s);
            if (gain > 0.001f)
                DrawRounded(new Rect(barX, barY, barW * gain, barH), Teal, new Color(1f, 1f, 1f, 0.25f), 6f * s);

            if (ActionButton(new Rect(lx + 344f * s, y + 6f * s, 46f * s, 38f * s), "-", false))
                AdjustBusVolumePercent(bus, -5);
            Label(new Rect(lx + 394f * s, y + 6f * s, 70f * s, 38f * s), pct + "%", _body);
            if (ActionButton(new Rect(lx + 468f * s, y + 6f * s, 46f * s, 38f * s), "+", false))
                AdjustBusVolumePercent(bus, 5);
            if (ActionButton(new Rect(lx + 528f * s, y + 6f * s, 92f * s, 38f * s), "试听", true))
            {
                bool ok = PreviewBusAudio(bus);
                ShowNotice(ok ? ("正在试听：" + labels[i] + "（当前 " + GetBusVolumePercent(bus) + "%）") : ("试听素材未加载：" + labels[i]));
            }

            y += 72f * s;
        }

        DrawRect(new Rect(lx, y + 4f * s, lw, Mathf.Max(1f, s)), new Color(1f, 1f, 1f, 0.09f));
        Label(new Rect(lx, y + 12f * s, lw, 20f * s), FitText(_smallMuted, "有效总线电平 = 设计基准 × 滑块倍率（上限 1.0，不会顶破混音余量）；M 键全局静音仍然优先生效。", lw), _smallMuted);

        float by = panel.yMax - 60f * s;
        if (ActionButton(new Rect(lx, by, 168f * s, 40f * s), "恢复全部默认", false))
        {
            AudioDirector.ResetBusUserGains();
            ShowNotice("五条总线已恢复默认电平");
        }
        if (ActionButton(new Rect(lx + 180f * s, by, 168f * s, 40f * s), M0Sfx.Muted ? "取消全局静音" : "开启全局静音", false))
            ToggleMuteSetting();
        if (ActionButton(new Rect(panel.xMax - 32f * s - 330f * s, by, 156f * s, 40f * s), "返回设置", false))
            OpenSettingsPanel();
        if (ActionButton(new Rect(panel.xMax - 32f * s - 160f * s, by, 160f * s, 40f * s), "完成关闭", true))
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
        // 巡览测完换装即还原默认 0（白衬衫/石墨灰），避免 PlayerPrefs 残留污染后续 City/P9 巡览与新玩家观感。
        RiderLoadout.SetOutfit(0);
        RiderLoadout.SetPaint(0);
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
                if (k.StartsWith("SZDQ_", StringComparison.OrdinalIgnoreCase) && k != MenuProbeEnv && k != MenuTourEnv
                        && !string.Equals(k, "SZDQ_EXP_EVIDENCE", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(k, "SZDQ_MAINLINE_EVIDENCE", StringComparison.OrdinalIgnoreCase))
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