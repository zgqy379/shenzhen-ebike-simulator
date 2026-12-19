// P10 全界面入口补齐探针（Windows / 编辑器 PlayMode）：
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod WinP10Probe.Run -garage-off -logFile <log>
//   需要图形设备（不要 -nographics / -quit）；探针通过环境变量 SZDQ_MENU_PROBE=1 触发主菜单。
//
// 验证内容（全部走公开 API/状态，成图由包内 SZDQ_MENU_TOUR=1 实跑另取）：
//   A 主菜单：挂载/冻结时间/锁定输入/5 项入口/收工摘要；
//   B 角色与载具：面板摘要、实时换装换漆、材质槽位与颜色、PlayerPrefs 持久化、恢复默认；
//   C 设置：画质四选一（固定档）、静音/恢复（AudioListener）、全屏/窗口切换与恢复、偏好落盘；
//   D 见闻与存档码：主菜单未进城市可读、SZDQ1 格式/校验、非法码拒绝、外来码合并写盘；
//   E 开始骑行：场景重载后城市激活、主菜单隐藏、LaunchOverride=1、所选装扮/车漆自动套用；
//   F 手机浮层：三 Tab 切换、导航/消息/见闻·存档、HUD 自检；
//   G 暂停与设置/角色载具：暂停冻结时间/锁输入、暂停内开设置与换装实时生效、恢复后时间继续；
//   H 返回主菜单与再次开始：重载回主菜单（LaunchOverride=-1）、偏好保留、再次进入城市正常；
//   I 结束还原：还原存档文件与原偏好，输出 win-p10-probe.json。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.Config;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class WinP10Probe
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string Marker = "[WinP10]";
    private const double TimeoutSeconds = 300.0;

    private const string KeyActive = "WinP10Probe.Active";
    private const string KeyStage = "WinP10Probe.Stage";
    private const string KeyStartTicks = "WinP10Probe.StartTicks";
    private const string KeyOk = "WinP10Probe.Ok";
    private const string KeyStopTicks = "WinP10Probe.StopTicks";

    private static string _stage = "preparing";
    private static string _fail = "";
    private static int _stepFrame;
    private static float _stageWallStart;
    private static float _subWall;
    private static int _subStartFrame;

    private static string _savePath = "";
    private static bool _saveBackupExists;
    private static string _saveBackupText = "";

    // A 主菜单
    private static bool _menuMounted, _menuVisible, _menuFrozen, _menuInputLocked, _menuItemsOk, _menuSaveSummaryOk;
    private static string _menuItems = "", _menuSummary = "", _menuSaveSummary = "";
    // B 角色与载具
    private static bool _loadoutPanelOk, _loadoutAppliedOk, _loadoutColorsOk, _loadoutPrefsOk, _loadoutResetOk, _loadoutSummaryOk;
    private static string _loadoutDetail = "", _loadoutPanelSummary = "", _loadoutAfterReset = "";
    private static int _paintSlots, _topSlots, _bottomSlots;
    // C 设置
    private static bool _settingsPanelOk, _settingsSummaryOk, _qualityPinnedOk, _qualityCinemaOk, _qualityPrefOk, _muteOk, _unmuteOk, _fullscreenOk, _fullscreenRestoreOk;
    private static string _settingsDetail = "", _settingsSummary = "";
    private static bool _fullscreenBefore;
    // D 存档码
    private static bool _savePanelOk, _codeFormatOk, _codeImportOk, _codeInvalidRejectOk, _codeDiskOk, _codeMsgOk;
    private static string _codePrefix = "", _saveCodeErr = "", _importErr = "", _saveMsg = "";
    private static int _codeLen, _mergedRuns, _mergedChronicle;
    private static string _mergedTime = "", _mergedEnding = "";
    // E 开始骑行
    private static bool _startCityOk, _cityActiveOk, _cityMenuHiddenOk, _cityOverrideOk, _cityLoadoutOk, _cityLoadoutColorsOk;
    private static string _startDetail = "", _cityDescribe = "";
    // F 手机
    private static bool _hudExists, _phoneCountOk, _phoneTabsOk, _hudSelfCheckOk, _journalCloseOk;
    private static string _hudDetail = "", _phoneSummary = "";
    // G 暂停
    private static bool _pauseOpenOk, _pauseFrozenOk, _pauseTimeStopOk, _pauseSummaryOk, _pauseSettingsOk, _pausePanelCloseOk;
    private static bool _pauseLoadoutOk, _pauseLiveApplyOk, _pauseCloseOk, _pauseResumeTimeOk, _pauseInputOk;
    private static float _pauseDt;
    private static string _pauseSummary = "", _pauseLiveDetail = "", _pauseResumeDetail = "";
    // H 返回主菜单与再次开始
    private static bool _returnMenuOk, _returnCityGoneOk, _returnOverrideOk, _returnFrozenOk, _returnSaveKeptOk, _returnLoadoutKeptOk, _restartCityOk, _restartLoadoutOk;
    private static string _returnDetail = "", _restartDetail = "";

    private static string OutDir
    {
        get
        {
            string o = Environment.GetEnvironmentVariable("SZDQ_P10_PROBE_DIR");
            if (!string.IsNullOrEmpty(o)) return Path.GetFullPath(o);
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "Windows", "P10-全界面入口补齐-20261219"));
        }
    }

    static WinP10Probe()
    {
        EditorApplication.update -= OnUpdate;
        EditorApplication.update += OnUpdate;
    }

    public static void Run()
    {
        Debug.Log(Marker + " Run() begin; batchMode=" + Application.isBatchMode + "; graphics=" + SystemInfo.graphicsDeviceType
            + "; gpu=" + SystemInfo.graphicsDeviceName + "; unity=" + Application.unityVersion);
        Environment.SetEnvironmentVariable(GameMenuController.MenuProbeEnv, "1");
        Environment.SetEnvironmentVariable(GameMenuController.MenuTourEnv, null);
        Environment.SetEnvironmentVariable(CityModeDirector.ProbeEnv, null);
        Environment.SetEnvironmentVariable(CityModeDirector.AutoEnv, null);
        Environment.SetEnvironmentVariable(CityModeDirector.TimescaleEnv, null);
        Environment.SetEnvironmentVariable(CityModeDirector.ShotsEnv, null);
        Environment.SetEnvironmentVariable(CityInteractionDirector.ProbeEnv, null);
        Environment.SetEnvironmentVariable(CityInteractionDirector.TourEnv, null);
        Environment.SetEnvironmentVariable(GameMenuController.TourShotsEnv, null);
        CityModeDirector.LaunchOverride = 0;

        // 测试前清掉 P10 偏好，保证默认态可复现
        PlayerPrefs.DeleteKey(RiderLoadout.OutfitPrefKey);
        PlayerPrefs.DeleteKey(RiderLoadout.PaintPrefKey);
        PlayerPrefs.DeleteKey(GameMenuController.QualityPrefKey);
        PlayerPrefs.DeleteKey(GameMenuController.MutedPrefKey);
        PlayerPrefs.DeleteKey(GameMenuController.FullscreenPrefKey);
        PlayerPrefs.Save();

        _savePath = MenuSaveStore.SavePath;
        _saveBackupExists = File.Exists(_savePath);
        _saveBackupText = _saveBackupExists ? File.ReadAllText(_savePath, Encoding.UTF8) : "";
        SessionState.SetBool("WinP10Probe.SaveBackupExists", _saveBackupExists);
        SessionState.SetString("WinP10Probe.SaveBackupText", _saveBackupText);

        SessionState.SetBool(KeyActive, true);
        SessionState.SetBool(KeyOk, false);
        SessionState.SetString(KeyStage, "request-play");
        SessionState.SetString(KeyStartTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
        try
        {
            Directory.CreateDirectory(OutDir);
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log(Marker + " scene opened: " + scene.name + "; saveBackup=" + _saveBackupExists);
        }
        catch (Exception e)
        {
            Finish(false, "scene-open-failed: " + e.Message);
            return;
        }
        EditorApplication.isPlaying = true;
    }

    private static void OnUpdate()
    {
        if (!SessionState.GetBool(KeyActive, false)) return;
        long ticks;
        double elapsed = 0.0;
        if (long.TryParse(SessionState.GetString(KeyStartTicks, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks) && ticks > 0)
            elapsed = (DateTime.UtcNow.Ticks - ticks) / (double)TimeSpan.TicksPerSecond;
        if (elapsed > TimeoutSeconds) { Finish(false, "timeout at stage " + _stage); return; }

        string stage = SessionState.GetString(KeyStage, "");
        if (stage == "request-play")
        {
            if (Application.isPlaying)
            {
                SessionState.SetString(KeyStage, "play");
                _stage = "menu_wait";
                _stepFrame = 0;
                _stageWallStart = Time.realtimeSinceStartup;
            }
            return;
        }
        if (stage == "stopping-play")
        {
            long stopTicks;
            double stopElapsed = 0.0;
            if (long.TryParse(SessionState.GetString(KeyStopTicks, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out stopTicks) && stopTicks > 0)
                stopElapsed = (DateTime.UtcNow.Ticks - stopTicks) / (double)TimeSpan.TicksPerSecond;
            if (EditorApplication.isPlaying && stopElapsed < 5.0) return;
            Finish(SessionState.GetBool(KeyOk, false), null);
            return;
        }
        if (stage != "play" || !Application.isPlaying) return;

        switch (_stage)
        {
            case "menu_wait":
                _stepFrame++;
                if (_stepFrame < 20) return;
                if (Time.realtimeSinceStartup - _stageWallStart < 1.2f) return;
                CheckMainMenu();
                if (GameMenuController.Instance == null || !GameMenuController.Instance.MainVisible) { Finish(false, "main menu not visible at boot; " + _menuSummary); return; }
                GameMenuController.Instance.OpenLoadoutPanel();
                EnterStage("loadout_check");
                return;

            case "loadout_check":
                _stepFrame++;
                if (_stepFrame == 1)
                {
                    GameMenuController lcC = GameMenuController.Instance;
                    _loadoutPanelOk = lcC != null && lcC.SubPanelOpen && lcC.PanelName == "Loadout";
                    _loadoutPanelSummary = lcC != null ? lcC.PanelSummary : "";
                    _loadoutSummaryOk = _loadoutPanelSummary.Contains("骑手装扮") && _loadoutPanelSummary.Contains("电鸡车漆");
                    RiderLoadout.SetOutfit(1);
                    RiderLoadout.SetPaint(2);
                    return;
                }
                if (_stepFrame < 8) return;
                CheckLoadoutApplied();
                // 恢复默认 → 再选 1/2 进入城市
                RiderLoadout.ResetDefaults();
                _subStartFrame = Time.frameCount;
                _subWall = Time.realtimeSinceStartup;
                EnterStage("loadout_reset_check");
                return;

            case "loadout_reset_check":
                _stepFrame++;
                if (Time.frameCount - _subStartFrame < 4 || Time.realtimeSinceStartup - _subWall < 0.12f) return;
                _loadoutAfterReset = RiderLoadout.OutfitIndex + ":" + RiderLoadout.PaintIndex;
                _loadoutResetOk = RiderLoadout.OutfitIndex == 0 && RiderLoadout.PaintIndex == 0
                    && PlayerPrefs.GetInt(RiderLoadout.OutfitPrefKey, -1) == 0 && PlayerPrefs.GetInt(RiderLoadout.PaintPrefKey, -1) == 0;
                RiderLoadout.SetOutfit(1);
                RiderLoadout.SetPaint(2);
                EnterStage("loadout_reapply_wait");
                return;

            case "loadout_reapply_wait":
                _stepFrame++;
                if (_stepFrame < 5) return;
                GameMenuController c = GameMenuController.Instance;
                if (c != null) { c.ClosePanel(); c.OpenSettingsPanel(); }
                EnterStage("settings_check");
                return;

            case "settings_check":
                _stepFrame++;
                if (_stepFrame == 1)
                {
                    GameMenuController scC = GameMenuController.Instance;
                    _settingsPanelOk = scC != null && scC.SubPanelOpen && scC.PanelName == "Settings";
                    _settingsSummary = scC != null ? scC.PanelSummary : "";
                    _settingsSummaryOk = _settingsSummary.Contains("画质") && _settingsSummary.Contains("声音") && _settingsSummary.Contains("显示");
                    if (scC != null) scC.ApplyQualityChoice(2);
                    return;
                }
                if (_stepFrame == 3)
                {
                    GraphicsQualityDirector q = GraphicsQualityDirector.Instance;
                    _qualityPinnedOk = q != null && q.CurrentMode == GraphicsQualityDirector.Mode.Pinned && q.CurrentTier == GraphicsQualityDirector.QualityTier.Balanced;
                    GameMenuController.Instance.ApplyQualityChoice(3);
                    return;
                }
                if (_stepFrame == 5)
                {
                    GraphicsQualityDirector q = GraphicsQualityDirector.Instance;
                    _qualityCinemaOk = q != null && q.CurrentMode == GraphicsQualityDirector.Mode.Pinned && q.CurrentTier == GraphicsQualityDirector.QualityTier.Cinema;
                    GameMenuController.Instance.ApplyQualityChoice(2);
                    return;
                }
                if (_stepFrame == 7)
                {
                    GraphicsQualityDirector q = GraphicsQualityDirector.Instance;
                    _qualityPrefOk = q != null && q.CurrentTier == GraphicsQualityDirector.QualityTier.Balanced
                        && PlayerPrefs.GetInt(GameMenuController.QualityPrefKey, -1) == 2
                        && GameMenuController.Instance != null && GameMenuController.Instance.CurrentQualityChoice() == 2;
                    bool m0 = M0Sfx.Muted;
                    float v0 = AudioListener.volume;
                    GameMenuController.Instance.ToggleMuteSetting();
                    _subWall = Time.realtimeSinceStartup;
                    _subStartFrame = Time.frameCount;
                    _muteProbe0 = m0; _vol0 = v0;
                    EnterStage("settings_mute1");
                    return;
                }
                return;

            case "settings_mute1":
                _stepFrame++;
                if (_stepFrame < 3) return;
                _muteOk = !_muteProbe0 && M0Sfx.Muted && AudioListener.volume <= 0.0001f
                    && PlayerPrefs.GetInt(GameMenuController.MutedPrefKey, -1) == 1;
                GameMenuController.Instance.ToggleMuteSetting();
                EnterStage("settings_mute2");
                return;

            case "settings_mute2":
                _stepFrame++;
                if (_stepFrame < 3) return;
                _unmuteOk = !M0Sfx.Muted && AudioListener.volume >= 0.99f
                    && PlayerPrefs.GetInt(GameMenuController.MutedPrefKey, -1) == 0;
                _fullscreenBefore = GameMenuController.Instance.FullscreenDesired;
                GameMenuController.Instance.ToggleFullscreenSetting();
                EnterStage("settings_fullscreen1");
                return;

            case "settings_fullscreen1":
                _stepFrame++;
                if (_stepFrame < 3) return;
                bool want = GameMenuController.Instance.FullscreenDesired;
                bool flipped = want != _fullscreenBefore && PlayerPrefs.GetInt(GameMenuController.FullscreenPrefKey, -1) == (want ? 1 : 0);
                _fullscreenOk = flipped;
                GameMenuController.Instance.ToggleFullscreenSetting();
                EnterStage("settings_fullscreen2");
                return;

            case "settings_fullscreen2":
                _stepFrame++;
                if (_stepFrame < 3) return;
                _fullscreenRestoreOk = GameMenuController.Instance.FullscreenDesired == _fullscreenBefore
                    && PlayerPrefs.GetInt(GameMenuController.FullscreenPrefKey, -1) == (_fullscreenBefore ? 1 : 0);
                _settingsDetail = "pinned=" + _qualityPinnedOk + " cinema=" + _qualityCinemaOk + " pref=" + _qualityPrefOk + " mute=" + _muteOk
                    + " unmute=" + _unmuteOk + " fullscreen=" + _fullscreenOk + " restore=" + _fullscreenRestoreOk;
                GameMenuController.Instance.ClosePanel();
                GameMenuController.Instance.OpenSavePanel();
                EnterStage("save_check");
                return;

            case "save_check":
                _stepFrame++;
                if (_stepFrame == 1)
                {
                    GameMenuController svC = GameMenuController.Instance;
                    _savePanelOk = svC != null && svC.SubPanelOpen && svC.PanelName == "Save";
                    string code = svC != null ? svC.SaveCodeText : "";
                    _codeLen = code.Length;
                    _codePrefix = code.Length >= 5 ? code.Substring(0, 5) : code;
                    string err = "";
                    _codeFormatOk = ValidateCodeLocal(code, out err);
                    _saveCodeErr = err ?? "";
                    return;
                }
                if (_stepFrame == 3)
                {
                    // 外来存档码：合并见闻/结局/用时/次数
                    P9SavePayload foreign = new P9SavePayload();
                    foreign.v = 1;
                    foreign.c = new string[] { "测试见闻·导入" };
                    foreign.e = "体面的一天";
                    foreign.t = "18:42";
                    foreign.ts = 1122;
                    foreign.r = 2;
                    string body = CityInteractionDirector.Base64UrlEncode(Encoding.UTF8.GetBytes(JsonUtility.ToJson(foreign)));
                    string foreignCode = "SZDQ1-" + body + "." + CityInteractionDirector.Checksum(body);
                    bool ok = GameMenuController.Instance.ImportSaveCode(foreignCode);
                    P9BestFile sdImp = GameMenuController.Instance.SaveData;
                    _codeImportOk = ok && sdImp != null && sdImp.chronicle != null && Array.IndexOf(sdImp.chronicle, "测试见闻·导入") >= 0
                        && sdImp.bestEnding == "体面的一天" && sdImp.bestTime == "18:42" && sdImp.bestTimeSec == 1122 && sdImp.runs >= 2;
                    _mergedRuns = sdImp != null ? sdImp.runs : 0;
                    _mergedTime = sdImp != null ? sdImp.bestTime : "";
                    _mergedEnding = sdImp != null ? sdImp.bestEnding : "";
                    _mergedChronicle = sdImp != null && sdImp.chronicle != null ? sdImp.chronicle.Length : 0;
                    return;
                }
                if (_stepFrame == 5)
                {
                    int beforeRuns = GameMenuController.Instance.SaveData != null ? GameMenuController.Instance.SaveData.runs : 0;
                    bool bad = GameMenuController.Instance.ImportSaveCode("SZDQ1-bad.bad");
                    P9BestFile sd2 = GameMenuController.Instance.SaveData;
                    _codeInvalidRejectOk = !bad && sd2 != null && sd2.runs == beforeRuns;
                    _importErr = GameMenuController.Instance.LastSaveMessage;
                    _codeDiskOk = File.Exists(MenuSaveStore.SavePath) && File.ReadAllText(MenuSaveStore.SavePath, Encoding.UTF8).Contains("测试见闻·导入");
                    return;
                }
                if (_stepFrame == 7)
                {
                    _saveMsg = GameMenuController.Instance.LastSaveMessage;
                    _codeMsgOk = !string.IsNullOrEmpty(_saveMsg) && !string.IsNullOrEmpty(_importErr);
                    GameMenuController.Instance.ClosePanel();
                    GameMenuController.Instance.StartCity();
                    _subWall = Time.realtimeSinceStartup;
                    EnterStage("wait_city");
                    return;
                }
                return;

            case "wait_city":
                _stepFrame++;
                if (Time.realtimeSinceStartup - _subWall > 25f) { Finish(false, "timeout waiting city after StartCity: " + _startDetail); return; }
                CityModeDirector wCity = CityModeDirector.Instance;
                CityInteractionDirector wIt = CityInteractionDirector.Instance;
                GameMenuController wCtl = GameMenuController.Instance;
                if (wCity == null || !wCity.Active || wIt == null || !wIt.Initialized || wCtl == null) return;
                if (Time.realtimeSinceStartup - _subWall < 1.0f || _stepFrame < 25) return;
                _startCityOk = true;
                _cityActiveOk = wCity.Active && CityModeDirector.IsCityRequested;
                _cityMenuHiddenOk = !wCtl.MainVisible && !wCtl.PauseOpen && !wCtl.SubPanelOpen;
                _cityOverrideOk = CityModeDirector.LaunchOverride == 1;
                _cityDescribe = RiderLoadout.DescribeScene();
                RiderLoadoutView wRv = UnityEngine.Object.FindObjectOfType<RiderLoadoutView>();
                _cityLoadoutOk = _cityDescribe.Contains("outfit=浅蓝衬衫 · 清爽") && _cityDescribe.Contains("paint=碧波蓝")
                    && wRv != null && wRv.HasPaint && wRv.HasTop && wRv.HasBottom;
                _cityLoadoutColorsOk = wRv != null && ColorClose(wRv.AppliedPaintColor, RiderLoadout.GetPaint(2).color)
                    && ColorClose(wRv.AppliedTopColor, RiderLoadout.GetOutfit(1).top)
                    && ColorClose(wRv.AppliedBottomColor, RiderLoadout.GetOutfit(1).bottom);
                CheckCityAndPhone(wIt);
                wCtl.OpenPause();
                EnterStage("pause_check");
                return;

            case "pause_check":
                _stepFrame++;
                if (_stepFrame == 1)
                {
                    GameMenuController pcC = GameMenuController.Instance;
                    CityInteractionDirector pcIt = CityInteractionDirector.Instance;
                    _pauseOpenOk = pcC != null && pcC.PauseOpen && GameMenuController.IsCityPaused && pcIt != null;
                    _pauseSummary = pcC != null ? pcC.PauseItemsSummary : "";
                    _pauseSummaryOk = _pauseSummary.Contains("继续骑行") && _pauseSummary.Contains("角色与载具") && _pauseSummary.Contains("设置")
                        && _pauseSummary.Contains("重新开始本程") && _pauseSummary.Contains("返回主菜单");
                    _pauseTime0 = Time.time;
                    return;
                }
                if (_stepFrame < 35) return;
                _pauseDt = Time.time - _pauseTime0;
                _pauseFrozenOk = Time.timeScale <= 0.0001f && M0Input.InputLocked;
                _pauseTimeStopOk = _pauseDt < 0.05f;
                GameMenuController.Instance.OpenSettingsPanel();
                EnterStage("pause_settings");
                return;

            case "pause_settings":
                _stepFrame++;
                if (_stepFrame == 1)
                {
                    GameMenuController psC = GameMenuController.Instance;
                    _pauseSettingsOk = psC != null && psC.SubPanelOpen && psC.PanelName == "Settings" && psC.PauseOpen;
                    return;
                }
                if (_stepFrame < 4) return;
                GameMenuController.Instance.ClosePanel();
                EnterStage("pause_panel_close");
                return;

            case "pause_panel_close":
                _stepFrame++;
                if (_stepFrame < 3) return;
                GameMenuController ppcC = GameMenuController.Instance;
                _pausePanelCloseOk = ppcC != null && !ppcC.SubPanelOpen && ppcC.PauseOpen && Time.timeScale <= 0.0001f;
                ppcC.OpenLoadoutPanel();
                EnterStage("pause_loadout");
                return;

            case "pause_loadout":
                _stepFrame++;
                if (_stepFrame == 1)
                {
                    GameMenuController plC = GameMenuController.Instance;
                    _pauseLoadoutOk = plC != null && plC.SubPanelOpen && plC.PanelName == "Loadout" && plC.PauseOpen;
                    RiderLoadout.SetOutfit(2);
                    RiderLoadout.SetPaint(4);
                    return;
                }
                if (_stepFrame < 8) return;
                CheckLiveApply();
                GameMenuController.Instance.ClosePanel();
                EnterStage("pause_loadout_close");
                return;

            case "pause_loadout_close":
                _stepFrame++;
                if (_stepFrame < 3) return;
                GameMenuController plcC = GameMenuController.Instance;
                if (plcC != null) plcC.ClosePause();
                _resumeTime1 = Time.time;
                _subWall = Time.realtimeSinceStartup;
                EnterStage("pause_resume");
                return;

            case "pause_resume":
                _stepFrame++;
                if (Time.realtimeSinceStartup - _subWall < 0.3f) return;
                _resumeTimeDelta = Time.time - _resumeTime1;
                GameMenuController c2 = GameMenuController.Instance;
                _pauseCloseOk = c2 != null && !c2.PauseOpen && !GameMenuController.IsCityPaused && Time.timeScale > 0.99f;
                _pauseInputOk = !M0Input.InputLocked;
                _pauseResumeTimeOk = _resumeTimeDelta > 0.05f;
                _pauseResumeDetail = "dt=" + _resumeTimeDelta.ToString("F3", CultureInfo.InvariantCulture) + " scale=" + Time.timeScale.ToString("F2", CultureInfo.InvariantCulture);
                GameMenuController.ReturnToMainMenu();
                _subWall = Time.realtimeSinceStartup;
                EnterStage("wait_menu");
                return;

            case "wait_menu":
                _stepFrame++;
                if (Time.realtimeSinceStartup - _subWall > 25f) { Finish(false, "timeout waiting main menu after ReturnToMainMenu: " + _returnDetail); return; }
                GameMenuController cm = GameMenuController.Instance;
                CityModeDirector cmCity = CityModeDirector.Instance;
                if (cm == null || !cm.MainVisible || cmCity != null) return;
                if (Time.realtimeSinceStartup - _subWall < 1.0f || _stepFrame < 20) return;
                _returnMenuOk = cm.MainVisible && !cm.PauseOpen && !cm.SubPanelOpen;
                _returnCityGoneOk = cmCity == null && !CityModeDirector.IsCityRequested;
                _returnOverrideOk = CityModeDirector.LaunchOverride == -1;
                _returnFrozenOk = Time.timeScale <= 0.0001f && M0Input.InputLocked;
                _returnLoadoutKeptOk = RiderLoadout.OutfitIndex == 2 && RiderLoadout.PaintIndex == 4
                    && RiderLoadout.DescribeScene().Contains("outfit=炭灰外套 · 夜行") && RiderLoadout.DescribeScene().Contains("paint=暗夜黑");
                cm.OpenSavePanel();
                P9BestFile sd = cm.SaveData;
                _returnSaveKeptOk = sd != null && sd.chronicle != null && Array.IndexOf(sd.chronicle, "测试见闻·导入") >= 0 && sd.bestTime == "18:42";
                cm.ClosePanel();
                _returnDetail = "menu=" + cm.MainVisible + " cityGone=" + (cmCity == null) + " override=" + CityModeDirector.LaunchOverride
                    + " frozen=" + _returnFrozenOk + " loadout=" + RiderLoadout.DescribeScene();
                cm.StartCity();
                _subWall = Time.realtimeSinceStartup;
                EnterStage("wait_city2");
                return;

            case "wait_city2":
                _stepFrame++;
                if (Time.realtimeSinceStartup - _subWall > 25f) { Finish(false, "timeout waiting city after restart: " + _restartDetail); return; }
                CityModeDirector city2 = CityModeDirector.Instance;
                CityInteractionDirector it2 = CityInteractionDirector.Instance;
                GameMenuController ctl2 = GameMenuController.Instance;
                if (city2 == null || !city2.Active || it2 == null || !it2.Initialized || ctl2 == null) return;
                if (Time.realtimeSinceStartup - _subWall < 1.0f || _stepFrame < 25) return;
                _restartCityOk = city2.Active && !ctl2.MainVisible && CityModeDirector.LaunchOverride == 1;
                string d2 = RiderLoadout.DescribeScene();
                RiderLoadoutView rv2 = UnityEngine.Object.FindObjectOfType<RiderLoadoutView>();
                _restartLoadoutOk = d2.Contains("outfit=炭灰外套 · 夜行") && d2.Contains("paint=暗夜黑")
                    && rv2 != null && rv2.HasPaint && rv2.HasTop && rv2.HasBottom;
                _restartDetail = "city=" + city2.Active + " menuHidden=" + !ctl2.MainVisible + " override=" + CityModeDirector.LaunchOverride + " " + d2;
                CityModeDirector.LaunchOverride = 0;
                WriteJsonAndFinish();
                return;
        }
    }

    private static bool _muteProbe0;
    private static float _vol0;
    private static float _pauseTime0;
    private static float _resumeTime1;
    private static float _resumeTimeDelta;

    private static void EnterStage(string stage)
    {
        _stage = stage;
        _stepFrame = 0;
        _stageWallStart = Time.realtimeSinceStartup;
    }

    private static void CheckMainMenu()
    {
        GameMenuController c = GameMenuController.Instance;
        _menuMounted = c != null;
        if (c == null) return;
        _menuVisible = c.MainVisible && !c.PauseOpen && !c.SubPanelOpen;
        _menuFrozen = Time.timeScale <= 0.0001f;
        _menuInputLocked = M0Input.InputLocked;
        _menuItems = c.MenuItemsSummary ?? "";
        _menuItemsOk = _menuItems.Contains("开始骑行") && _menuItems.Contains("角色与载具") && _menuItems.Contains("见闻录与存档码")
            && _menuItems.Contains("设置") && _menuItems.Contains("退出游戏");
        _menuSummary = "visible=" + _menuVisible + " frozen=" + _menuFrozen + " locked=" + _menuInputLocked + " items=" + _menuItems;
        _menuSaveSummary = MenuSaveStore.SummaryLine(MenuSaveStore.Load());
        _menuSaveSummaryOk = !string.IsNullOrEmpty(_menuSaveSummary) && _menuSaveSummary.Contains("已收工");
    }

    private static void CheckLoadoutApplied()
    {
        GameMenuController c = GameMenuController.Instance;
        string desc = RiderLoadout.DescribeScene();
        RiderLoadoutView rv = UnityEngine.Object.FindObjectOfType<RiderLoadoutView>();
        if (rv != null) { _paintSlots = rv.PaintSlots; _topSlots = rv.TopSlots; _bottomSlots = rv.BottomSlots; }
        _loadoutAppliedOk = desc.Contains("outfit=浅蓝衬衫 · 清爽") && desc.Contains("paint=碧波蓝") && rv != null && rv.HasPaint && rv.HasTop && rv.HasBottom;
        _loadoutColorsOk = rv != null && ColorClose(rv.AppliedPaintColor, RiderLoadout.GetPaint(2).color)
            && ColorClose(rv.AppliedTopColor, RiderLoadout.GetOutfit(1).top)
            && ColorClose(rv.AppliedBottomColor, RiderLoadout.GetOutfit(1).bottom);
        _loadoutPrefsOk = PlayerPrefs.GetInt(RiderLoadout.OutfitPrefKey, -1) == 1 && PlayerPrefs.GetInt(RiderLoadout.PaintPrefKey, -1) == 2;
        _loadoutDetail = desc + "; slots paint=" + _paintSlots + " top=" + _topSlots + " bottom=" + _bottomSlots + " colors=" + _loadoutColorsOk
            + " view=" + (rv != null ? rv.LastStatus : "null");
    }

    private static void CheckCityAndPhone(CityInteractionDirector it)
    {
        CityHud hud = UnityEngine.Object.FindObjectOfType<CityHud>();
        _hudExists = hud != null;
        if (hud == null) return;
        _phoneCountOk = CityHud.PhoneTabCount == 3;
        string detail = "";
        _hudSelfCheckOk = hud.SelfCheck(out detail);
        _hudDetail = detail ?? "";
        bool tabs = true;
        string[] names = { "导航", "消息", "见闻" };
        for (int i = 0; i < 3; i++)
        {
            it.SetJournal(true);
            hud.SetPhoneTab(i);
            tabs = tabs && it.JournalOpen && hud.PhoneTab == i && (hud.SummaryText ?? "").Contains("手机");
            it.SetJournal(false);
        }
        _phoneTabsOk = tabs;
        _phoneSummary = hud.SummaryText ?? "";
        it.SetJournal(false);
        _journalCloseOk = !it.JournalOpen;
        _hudDetail = _hudDetail + "; phoneTabs=" + tabs + " count=" + CityHud.PhoneTabCount;
    }

    private static void CheckLiveApply()
    {
        string desc = RiderLoadout.DescribeScene();
        RiderLoadoutView rv = UnityEngine.Object.FindObjectOfType<RiderLoadoutView>();
        bool has = rv != null && rv.HasPaint && rv.HasTop && rv.HasBottom;
        bool col = has && ColorClose(rv.AppliedPaintColor, RiderLoadout.GetPaint(4).color)
            && ColorClose(rv.AppliedTopColor, RiderLoadout.GetOutfit(2).top)
            && ColorClose(rv.AppliedBottomColor, RiderLoadout.GetOutfit(2).bottom);
        _pauseLiveApplyOk = has && col && desc.Contains("outfit=炭灰外套 · 夜行") && desc.Contains("paint=暗夜黑");
        _pauseLiveDetail = desc + "; colors=" + col + " view=" + (rv != null ? rv.LastStatus : "null");
    }

    private static bool ValidateCodeLocal(string code, out string error)
    {
        error = "";
        if (string.IsNullOrEmpty(code) || !code.StartsWith("SZDQ1-")) { error = "prefix"; return false; }
        int dot = code.IndexOf('.');
        if (dot <= 6 || dot >= code.Length - 2) { error = "dot"; return false; }
        string body = code.Substring(6, dot - 6);
        string sum = code.Substring(dot + 1);
        if (sum != CityInteractionDirector.Checksum(body)) { error = "checksum"; return false; }
        try
        {
            bool decodedOk = false;
            string json = Encoding.UTF8.GetString(CityInteractionDirector.Base64UrlDecode(body, out decodedOk));
            if (!decodedOk) { error = "base64"; return false; }
            P9SavePayload p = JsonUtility.FromJson<P9SavePayload>(json);
            if (p == null || p.v != 1) { error = "payload"; return false; }
            return true;
        }
        catch (Exception e) { error = "decode:" + e.Message; return false; }
    }

    private static bool ColorClose(Color a, Color b)
    {
        return Mathf.Abs(a.r - b.r) < 0.015f && Mathf.Abs(a.g - b.g) < 0.015f && Mathf.Abs(a.b - b.b) < 0.015f;
    }

    private static void WriteJsonAndFinish()
    {
        bool menuOk = _menuMounted && _menuVisible && _menuFrozen && _menuInputLocked && _menuItemsOk && _menuSaveSummaryOk;
        bool loadoutOk = _loadoutPanelOk && _loadoutSummaryOk && _loadoutAppliedOk && _loadoutColorsOk && _loadoutPrefsOk && _loadoutResetOk;
        bool settingsOk = _settingsPanelOk && _settingsSummaryOk && _qualityPinnedOk && _qualityCinemaOk && _qualityPrefOk
            && _muteOk && _unmuteOk && _fullscreenOk && _fullscreenRestoreOk;
        bool saveOk = _savePanelOk && _codeFormatOk && _codeImportOk && _codeInvalidRejectOk && _codeDiskOk && _codeMsgOk;
        bool startOk = _startCityOk && _cityActiveOk && _cityMenuHiddenOk && _cityOverrideOk && _cityLoadoutOk && _cityLoadoutColorsOk;
        bool phoneOk = _hudExists && _phoneCountOk && _phoneTabsOk && _hudSelfCheckOk && _journalCloseOk;
        bool pauseOk = _pauseOpenOk && _pauseFrozenOk && _pauseTimeStopOk && _pauseSummaryOk && _pauseSettingsOk && _pausePanelCloseOk
            && _pauseLoadoutOk && _pauseLiveApplyOk && _pauseCloseOk && _pauseResumeTimeOk && _pauseInputOk;
        bool returnOk = _returnMenuOk && _returnCityGoneOk && _returnOverrideOk && _returnFrozenOk && _returnSaveKeptOk
            && _returnLoadoutKeptOk && _restartCityOk && _restartLoadoutOk;
        bool pass = menuOk && loadoutOk && settingsOk && saveOk && startOk && phoneOk && pauseOk && returnOk;

        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("WinP10Probe"));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("graphicsDevice", JsonValue.String(SystemInfo.graphicsDeviceName));
        root.Set("graphicsApi", JsonValue.String(SystemInfo.graphicsDeviceType.ToString()));
        root.Set("probeRealtimeSeconds", JsonValue.Number(Math.Round((double)Time.realtimeSinceStartup, 1)));

        JsonValue mj = JsonValue.NewObject();
        mj.Set("mounted", JsonValue.Bool(_menuMounted));
        mj.Set("visible", JsonValue.Bool(_menuVisible));
        mj.Set("frozen", JsonValue.Bool(_menuFrozen));
        mj.Set("inputLocked", JsonValue.Bool(_menuInputLocked));
        mj.Set("items", JsonValue.String(_menuItems));
        mj.Set("itemsOk", JsonValue.Bool(_menuItemsOk));
        mj.Set("saveSummary", JsonValue.String(_menuSaveSummary));
        mj.Set("saveSummaryOk", JsonValue.Bool(_menuSaveSummaryOk));
        mj.Set("summary", JsonValue.String(_menuSummary));
        mj.Set("ok", JsonValue.Bool(menuOk));
        root.Set("mainMenu", mj);

        JsonValue lj = JsonValue.NewObject();
        lj.Set("panelOk", JsonValue.Bool(_loadoutPanelOk));
        lj.Set("panelSummary", JsonValue.String(_loadoutPanelSummary));
        lj.Set("summaryOk", JsonValue.Bool(_loadoutSummaryOk));
        lj.Set("appliedOk", JsonValue.Bool(_loadoutAppliedOk));
        lj.Set("colorsOk", JsonValue.Bool(_loadoutColorsOk));
        lj.Set("prefsOk", JsonValue.Bool(_loadoutPrefsOk));
        lj.Set("resetOk", JsonValue.Bool(_loadoutResetOk));
        lj.Set("afterReset", JsonValue.String(_loadoutAfterReset));
        lj.Set("paintSlots", JsonValue.Number(_paintSlots));
        lj.Set("topSlots", JsonValue.Number(_topSlots));
        lj.Set("bottomSlots", JsonValue.Number(_bottomSlots));
        lj.Set("detail", JsonValue.String(_loadoutDetail));
        lj.Set("ok", JsonValue.Bool(loadoutOk));
        root.Set("loadout", lj);

        JsonValue sj = JsonValue.NewObject();
        sj.Set("panelOk", JsonValue.Bool(_settingsPanelOk));
        sj.Set("panelSummary", JsonValue.String(_settingsSummary));
        sj.Set("summaryOk", JsonValue.Bool(_settingsSummaryOk));
        sj.Set("pinnedBalancedOk", JsonValue.Bool(_qualityPinnedOk));
        sj.Set("pinnedCinemaOk", JsonValue.Bool(_qualityCinemaOk));
        sj.Set("qualityPrefOk", JsonValue.Bool(_qualityPrefOk));
        sj.Set("muteOk", JsonValue.Bool(_muteOk));
        sj.Set("unmuteOk", JsonValue.Bool(_unmuteOk));
        sj.Set("fullscreenToggleOk", JsonValue.Bool(_fullscreenOk));
        sj.Set("fullscreenRestoreOk", JsonValue.Bool(_fullscreenRestoreOk));
        sj.Set("fullscreenBefore", JsonValue.Bool(_fullscreenBefore));
        sj.Set("detail", JsonValue.String(_settingsDetail));
        sj.Set("ok", JsonValue.Bool(settingsOk));
        root.Set("settings", sj);

        JsonValue sv = JsonValue.NewObject();
        sv.Set("panelOk", JsonValue.Bool(_savePanelOk));
        sv.Set("codeLen", JsonValue.Number(_codeLen));
        sv.Set("codePrefix", JsonValue.String(_codePrefix));
        sv.Set("codeFormatOk", JsonValue.Bool(_codeFormatOk));
        sv.Set("codeErr", JsonValue.String(_saveCodeErr));
        sv.Set("importOk", JsonValue.Bool(_codeImportOk));
        sv.Set("invalidRejectOk", JsonValue.Bool(_codeInvalidRejectOk));
        sv.Set("diskOk", JsonValue.Bool(_codeDiskOk));
        sv.Set("mergedRuns", JsonValue.Number(_mergedRuns));
        sv.Set("mergedTime", JsonValue.String(_mergedTime));
        sv.Set("mergedEnding", JsonValue.String(_mergedEnding));
        sv.Set("mergedChronicle", JsonValue.Number(_mergedChronicle));
        sv.Set("saveMsg", JsonValue.String(_saveMsg));
        sv.Set("importErr", JsonValue.String(_importErr));
        sv.Set("ok", JsonValue.Bool(saveOk));
        root.Set("saveCode", sv);

        JsonValue cj = JsonValue.NewObject();
        cj.Set("startCityOk", JsonValue.Bool(_startCityOk));
        cj.Set("cityActiveOk", JsonValue.Bool(_cityActiveOk));
        cj.Set("menuHiddenOk", JsonValue.Bool(_cityMenuHiddenOk));
        cj.Set("launchOverrideOk", JsonValue.Bool(_cityOverrideOk));
        cj.Set("loadoutOk", JsonValue.Bool(_cityLoadoutOk));
        cj.Set("loadoutColorsOk", JsonValue.Bool(_cityLoadoutColorsOk));
        cj.Set("detail", JsonValue.String(_startDetail + " " + _cityDescribe));
        cj.Set("ok", JsonValue.Bool(startOk));
        root.Set("startCity", cj);

        JsonValue pj = JsonValue.NewObject();
        pj.Set("hudExists", JsonValue.Bool(_hudExists));
        pj.Set("phoneCountOk", JsonValue.Bool(_phoneCountOk));
        pj.Set("tabsOk", JsonValue.Bool(_phoneTabsOk));
        pj.Set("hudSelfCheckOk", JsonValue.Bool(_hudSelfCheckOk));
        pj.Set("journalCloseOk", JsonValue.Bool(_journalCloseOk));
        pj.Set("summary", JsonValue.String(_phoneSummary));
        pj.Set("detail", JsonValue.String(_hudDetail));
        pj.Set("ok", JsonValue.Bool(phoneOk));
        root.Set("phoneOverlay", pj);

        JsonValue pzj = JsonValue.NewObject();
        pzj.Set("openOk", JsonValue.Bool(_pauseOpenOk));
        pzj.Set("frozenOk", JsonValue.Bool(_pauseFrozenOk));
        pzj.Set("timeStopOk", JsonValue.Bool(_pauseTimeStopOk));
        pzj.Set("pauseDeltaTime", JsonValue.Number(Math.Round(_pauseDt, 4)));
        pzj.Set("summary", JsonValue.String(_pauseSummary));
        pzj.Set("summaryOk", JsonValue.Bool(_pauseSummaryOk));
        pzj.Set("settingsInPauseOk", JsonValue.Bool(_pauseSettingsOk));
        pzj.Set("panelCloseKeepsPauseOk", JsonValue.Bool(_pausePanelCloseOk));
        pzj.Set("loadoutInPauseOk", JsonValue.Bool(_pauseLoadoutOk));
        pzj.Set("liveApplyOk", JsonValue.Bool(_pauseLiveApplyOk));
        pzj.Set("liveDetail", JsonValue.String(_pauseLiveDetail));
        pzj.Set("closeOk", JsonValue.Bool(_pauseCloseOk));
        pzj.Set("resumeTimeOk", JsonValue.Bool(_pauseResumeTimeOk));
        pzj.Set("resumeDetail", JsonValue.String(_pauseResumeDetail));
        pzj.Set("inputUnlockOk", JsonValue.Bool(_pauseInputOk));
        pzj.Set("ok", JsonValue.Bool(pauseOk));
        root.Set("pause", pzj);

        JsonValue rj = JsonValue.NewObject();
        rj.Set("menuOk", JsonValue.Bool(_returnMenuOk));
        rj.Set("cityGoneOk", JsonValue.Bool(_returnCityGoneOk));
        rj.Set("overrideOk", JsonValue.Bool(_returnOverrideOk));
        rj.Set("frozenOk", JsonValue.Bool(_returnFrozenOk));
        rj.Set("saveKeptOk", JsonValue.Bool(_returnSaveKeptOk));
        rj.Set("loadoutKeptOk", JsonValue.Bool(_returnLoadoutKeptOk));
        rj.Set("restartCityOk", JsonValue.Bool(_restartCityOk));
        rj.Set("restartLoadoutOk", JsonValue.Bool(_restartLoadoutOk));
        rj.Set("returnDetail", JsonValue.String(_returnDetail));
        rj.Set("restartDetail", JsonValue.String(_restartDetail));
        rj.Set("ok", JsonValue.Bool(returnOk));
        root.Set("returnAndRestart", rj);

        JsonValue checks = JsonValue.NewObject();
        checks.Set("mainMenuEntry", JsonValue.Bool(menuOk));
        checks.Set("loadoutPanelAndApply", JsonValue.Bool(loadoutOk));
        checks.Set("settingsPanelAndApply", JsonValue.Bool(settingsOk));
        checks.Set("saveCodeImport", JsonValue.Bool(saveOk));
        checks.Set("startCityReload", JsonValue.Bool(startOk));
        checks.Set("phoneOverlay", JsonValue.Bool(phoneOk));
        checks.Set("pauseFreezeAndResume", JsonValue.Bool(pauseOk));
        checks.Set("returnMenuAndRestart", JsonValue.Bool(returnOk));
        root.Set("checks", checks);
        root.Set("pass", JsonValue.Bool(pass));

        string jsonPath = Path.Combine(OutDir, "win-p10-probe.json");
        File.WriteAllText(jsonPath, root.ToJson(), new UTF8Encoding(false));
        Debug.Log(Marker + " json written: " + jsonPath + "; pass=" + pass + " menu=" + menuOk + " loadout=" + loadoutOk + " settings=" + settingsOk
            + " save=" + saveOk + " start=" + startOk + " phone=" + phoneOk + " pause=" + pauseOk + " return=" + returnOk);
        SessionState.SetBool(KeyOk, pass);
        SessionState.SetString(KeyStopTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
        SessionState.SetString(KeyStage, "stopping-play");
        EditorApplication.isPlaying = false;
    }

    private static void Finish(bool ok, string reason)
    {
        // 还原存档与测试偏好
        try
        {
            string sp = MenuSaveStore.SavePath;
            if (!string.IsNullOrEmpty(sp))
            {
                bool bakExists = SessionState.GetBool("WinP10Probe.SaveBackupExists", false);
                string bakText = SessionState.GetString("WinP10Probe.SaveBackupText", "");
                if (bakExists) File.WriteAllText(sp, bakText, new UTF8Encoding(false));
                else if (File.Exists(sp)) File.Delete(sp);
            }
        }
        catch (Exception e) { Debug.LogWarning(Marker + " restore save failed: " + e.Message); }
        PlayerPrefs.DeleteKey(RiderLoadout.OutfitPrefKey);
        PlayerPrefs.DeleteKey(RiderLoadout.PaintPrefKey);
        PlayerPrefs.DeleteKey(GameMenuController.QualityPrefKey);
        PlayerPrefs.DeleteKey(GameMenuController.MutedPrefKey);
        PlayerPrefs.DeleteKey(GameMenuController.FullscreenPrefKey);
        PlayerPrefs.Save();
        CityModeDirector.LaunchOverride = 0;
        Environment.SetEnvironmentVariable(GameMenuController.MenuProbeEnv, null);
        SessionState.SetBool(KeyActive, false);
        SessionState.SetString(KeyStage, "done");
        int exitCode = ok ? 0 : 2;
        Debug.Log(Marker + " FINISH exitCode=" + exitCode + "; reason=" + (reason ?? "none"));
        if (Application.isBatchMode)
            EditorApplication.delayCall += delegate { EditorApplication.Exit(exitCode); };
    }
}