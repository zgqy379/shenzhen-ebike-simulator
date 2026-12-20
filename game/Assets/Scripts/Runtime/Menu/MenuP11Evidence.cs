// P11 联合验收驱动：仅 -p11-evidence=<目录> 时启用（不打进探针默认流程）。
// 覆盖：主菜单不再叠出全屏车库 → 角色与载具内嵌 10 款载具 + 3D 预览 → 点击即应用并持久化 →
// 开始骑行后在新场景重新套用 → 城市内 G 完整车库 → 暂停/暂停内角色与载具 → 快门户内落盘 → 返回主菜单持久化。
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace SZDQ.Vehicles
{
    [Serializable]
    public class P11CheckItem
    {
        public string name;
        public bool ok;
        public string detail;
    }

    [Serializable]
    public class P11EvidenceFile
    {
        public bool pass;
        public string generatedAt;
        public string unityVersion;
        public string screen;
        public int catalogCount;
        public string savedPref;
        public int previewWidth;
        public int previewHeight;
        public List<P11CheckItem> checks = new List<P11CheckItem>();
        public List<string> shots = new List<string>();
        public List<string> errors = new List<string>();
    }

    public class MenuP11Evidence : MonoBehaviour
    {
        private string _dir;
        private readonly P11EvidenceFile _ev = new P11EvidenceFile();
        private readonly List<string> _checks = new List<string>();
        private int _checkTotal;
        private bool _pass = true;

        private string _bakOutfit, _bakPaint, _bakVehicle, _bakMuted, _bakQuality, _bakFullscreen, _bakFsW, _bakFsH;
        private string _bakSaveFile;
        private bool _hadSaveFile;
        private bool _restored;
        private string _savedPrefDuringTest = "";
        private int _catalogCountAtEnd;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            string dir = Environment.GetEnvironmentVariable("SZDQ_P11_EVIDENCE");
            if (string.IsNullOrEmpty(dir)) dir = ArgValue("-p11-evidence=");
            if (string.IsNullOrEmpty(dir))
            {
                string[] args = Args;
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i].IndexOf("p11-evidence", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        int eq = args[i].IndexOf('=');
                        if (eq > 0) dir = args[i].Substring(eq + 1).Trim('"');
                        break;
                    }
                }
            }
            Debug.Log("[MenuP11] bootstrap dir=" + (dir ?? "") + " argc=" + Args.Length + " env=" + (Environment.GetEnvironmentVariable("SZDQ_P11_EVIDENCE") ?? ""));
            if (string.IsNullOrEmpty(dir)) return;
            GameObject go = new GameObject("__MenuP11Evidence");
            DontDestroyOnLoad(go);
            MenuP11Evidence e = go.AddComponent<MenuP11Evidence>();
            e._dir = dir;
        }

        private static string[] Args { get { return Environment.GetCommandLineArgs(); } }

        private static bool HasArg(string name)
        {
            string[] args = Args;
            for (int i = 0; i < args.Length; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string ArgValue(string prefix)
        {
            string[] args = Args;
            for (int i = 0; i < args.Length; i++)
                if (args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return args[i].Substring(prefix.Length).Trim('"');
            return "";
        }

        private IEnumerator Start()
        {
            Application.runInBackground = true;
            try { Directory.CreateDirectory(_dir); } catch { }
            try
            {
                string[] old = Directory.GetFiles(_dir, "*.png");
                for (int i = 0; i < old.Length; i++) File.Delete(old[i]);
                string oldJson = Path.Combine(_dir, "menu-p11-evidence.json");
                if (File.Exists(oldJson)) File.Delete(oldJson);
            }
            catch { }
            _ev.generatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            _ev.unityVersion = Application.unityVersion;
            _ev.screen = Screen.width + "x" + Screen.height;
            BackupState();
            yield return Run();
        }

        private void BackupState()
        {
            _bakOutfit = PlayerPrefs.GetString("szdq_menu_outfit_v1", "");
            _bakPaint = PlayerPrefs.GetString("szdq_menu_paint_v1", "");
            _bakVehicle = PlayerPrefs.GetString("sv_vehicle_id_v1", "");
            _bakMuted = PlayerPrefs.GetString("szdq_audio_muted_v1", "");
            _bakQuality = PlayerPrefs.GetString("szdq_quality_choice_v1", "");
            _bakFullscreen = PlayerPrefs.GetString("szdq_display_fullscreen_v1", "");
            _bakFsW = PlayerPrefs.GetString("szdq_display_width_v1", "");
            _bakFsH = PlayerPrefs.GetString("szdq_display_height_v1", "");
            string sp = MenuSaveStore.SavePath;
            _hadSaveFile = File.Exists(sp);
            if (_hadSaveFile)
            {
                _bakSaveFile = sp + ".p11bak";
                try { File.Copy(sp, _bakSaveFile, true); } catch { _hadSaveFile = false; _bakSaveFile = null; }
            }
        }

        private void RestoreState()
        {
            if (_restored) return;
            _restored = true;
            RestorePref("szdq_menu_outfit_v1", _bakOutfit);
            RestorePref("szdq_menu_paint_v1", _bakPaint);
            RestorePref("sv_vehicle_id_v1", _bakVehicle);
            RestorePref("szdq_audio_muted_v1", _bakMuted);
            RestorePref("szdq_quality_choice_v1", _bakQuality);
            RestorePref("szdq_display_fullscreen_v1", _bakFullscreen);
            RestorePref("szdq_display_width_v1", _bakFsW);
            RestorePref("szdq_display_height_v1", _bakFsH);
            PlayerPrefs.Save();
            string sp = MenuSaveStore.SavePath;
            try
            {
                if (_hadSaveFile && _bakSaveFile != null && File.Exists(_bakSaveFile))
                {
                    File.Copy(_bakSaveFile, sp, true);
                    File.Delete(_bakSaveFile);
                }
                else if (!_hadSaveFile && File.Exists(sp))
                {
                    File.Delete(sp);
                }
            }
            catch { }
        }

        private static void RestorePref(string key, string val)
        {
            if (string.IsNullOrEmpty(val)) PlayerPrefs.DeleteKey(key);
            else PlayerPrefs.SetString(key, val);
        }

        private void Check(string name, bool ok, string detail = "")
        {
            _checkTotal++;
            if (!ok)
            {
                _pass = false;
                _ev.errors.Add(name + (string.IsNullOrEmpty(detail) ? "" : " | " + detail));
            }
            _ev.checks.Add(new P11CheckItem { name = name, ok = ok, detail = detail });
            Debug.Log("[MenuP11] " + (ok ? "PASS " : "FAIL ") + name + (string.IsNullOrEmpty(detail) ? "" : " | " + detail));
        }

        private IEnumerator WaitFor(Func<bool> cond, float timeout, string label)
        {
            float t = 0f;
            while (t < timeout && !cond())
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }
            if (!cond()) Check("wait." + label, false, "timeout=" + timeout.ToString("0.0", CultureInfo.InvariantCulture));
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            string file = name + ".png";
            string path = Path.Combine(_dir, file);
            ScreenCapture.CaptureScreenshot(path);
            _ev.shots.Add(file);
            yield return new WaitForSecondsRealtime(0.38f);
            Debug.Log("[MenuP11] shot " + file);
        }

        private static bool BodyMaterialClean(out string report)
        {
            report = "no-rider";
            RiderController rider = FindObjectOfType<RiderController>();
            if (rider == null || rider.visualRoot == null) return false;
            Renderer[] rs = rider.visualRoot.GetComponentsInChildren<Renderer>(true);
            bool foundBody = false;
            bool cloned = false;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < rs.Length; i++)
            {
                if (rs[i] == null) continue;
                Material[] mats = rs[i].sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    string n = mats[m] != null ? mats[m].name : "";
                    if (n.Contains("EBDetail_Body") || n.StartsWith("M0Art_Paint_"))
                    {
                        foundBody = true;
                        if (n.EndsWith("_Loadout", StringComparison.Ordinal)) cloned = true;
                        if (sb.Length < 220) sb.Append(n).Append(' ');
                    }
                }
            }
            report = "foundBody=" + foundBody + " cloned=" + cloned + " mats=" + sb.ToString().Trim();
            return foundBody && !cloned;
        }

        private IEnumerator Run()
        {
            try
            {
                _ev.pass = false;
                Debug.Log("[MenuP11] boot screen=" + Screen.width + "x" + Screen.height + " argsHasGarageOff=" + HasArg("-garage-off"));

                // ---------- 1. 主菜单：锁定车库，不自动叠出全屏车库 ----------
                yield return WaitFor(() =>
                {
                    GameMenuController g = GameMenuController.Instance;
                    return g != null && g.MainVisible && !VehicleGarage.FlagDisabled;
                }, 12f, "main-ready");
                GameMenuController gm = GameMenuController.Instance;
                VehicleGarage garage = VehicleGarage.EnsureInstance();
                yield return new WaitForSecondsRealtime(1.0f);

                Check("main.menu.visible", gm != null && gm.MainVisible);
                Check("main.garage.enabled", garage != null && !VehicleGarage.FlagDisabled);
                if (garage == null || gm == null) yield break;
                Check("main.garage.catalog10", garage.CatalogCount == 10, "count=" + garage.CatalogCount);
                Check("main.garage.locked", garage.UiLocked, "uiLocked=" + garage.UiLocked);
                Check("main.garage.noAutoOverlay", !garage.Visible, "garageVisible=" + garage.Visible);
                Check("main.garage.noInlinePreview", !garage.InlinePreviewActive, "inline=" + garage.InlinePreviewActive);
                yield return Shot("p11-01-主菜单");

                // 归一化初始状态，避免历史存档影响断言
                RiderLoadout.SetOutfit(0);
                gm.ResetLoadoutAndVehicle();
                yield return new WaitForSecondsRealtime(0.25f);
                Check("reset.outfit0", RiderLoadout.OutfitIndex == 0, "outfit=" + RiderLoadout.OutfitIndex);
                Check("reset.vehicleStandard", garage.AppliedIndex == 0 && PlayerPrefs.GetString("sv_vehicle_id_v1", "standard") == "standard",
                    "applied=" + garage.AppliedIndex + " pref=" + PlayerPrefs.GetString("sv_vehicle_id_v1", "standard"));

                // ---------- 2. 打开「角色与载具」：内嵌 10 款载具 + 3D 预览 ----------
                gm.OpenLoadoutPanel();
                yield return new WaitForSecondsRealtime(0.8f);
                Check("panel.loadout.open", gm.SubPanelOpen && gm.PanelName == "Loadout", "panel=" + gm.PanelName);
                Check("panel.summary.10vehicles", gm.PanelSummary.Contains("10 款载具"), "summary=" + gm.PanelSummary);
                Check("panel.garage.locked", garage.UiLocked);
                Check("panel.inlinePreview.active", garage.InlinePreviewActive, "inline=" + garage.InlinePreviewActive);
                RenderTexture rt = garage.PreviewTexture;
                Check("panel.previewTexture", rt != null && rt.width == 1200 && rt.height == 660,
                    rt != null ? rt.width + "x" + rt.height : "null");
                _ev.previewWidth = rt != null ? rt.width : 0;
                _ev.previewHeight = rt != null ? rt.height : 0;
                yield return Shot("p11-02-角色与载具-标准");

                // ---------- 3. 点击载具卡（公共 API 等价）：装扮 + 外卖远航版，实时预览/实车/存档 ----------
                RiderLoadout.SetOutfit(1);
                bool ok1 = garage.ApplySelection(4, true, false);
                yield return new WaitForSecondsRealtime(0.7f);
                string err1 = garage.VerifyAppliedState(4);
                Check("select.deliveryLong.apply", ok1 && err1 == "", "ok=" + ok1 + " err=" + err1);
                Check("select.deliveryLong.pref", PlayerPrefs.GetString("sv_vehicle_id_v1", "") == "delivery_long",
                    "pref=" + PlayerPrefs.GetString("sv_vehicle_id_v1", ""));
                Check("select.deliveryLong.preview", garage.InlinePreviewActive && garage.SelectedIndex == 4 && garage.AppliedIndex == 4,
                    "sel=" + garage.SelectedIndex + " app=" + garage.AppliedIndex);
                Check("select.deliveryLong.outfit", RiderLoadout.OutfitIndex == 1 && RiderLoadout.DescribeScene().StartsWith("outfit="),
                    RiderLoadout.DescribeScene());
                string bm1;
                Check("select.deliveryLong.bodyMaterialClean", BodyMaterialClean(out bm1), bm1);
                yield return Shot("p11-03-角色与载具-外卖远航");

                // ---------- 4. 换成越野探险版 + 第 4 套装扮，作为进城市后的持久化验证对象 ----------
                RiderLoadout.SetOutfit(3);
                bool ok2 = garage.ApplySelection(9, true, false);
                yield return new WaitForSecondsRealtime(0.7f);
                string err2 = garage.VerifyAppliedState(9);
                Check("select.offroad.apply", ok2 && err2 == "", "ok=" + ok2 + " err=" + err2);
                Check("select.offroad.pref", PlayerPrefs.GetString("sv_vehicle_id_v1", "") == "offroad",
                    "pref=" + PlayerPrefs.GetString("sv_vehicle_id_v1", ""));
                Check("select.offroad.preview", garage.InlinePreviewActive && garage.SelectedIndex == 9);
                yield return Shot("p11-04-角色与载具-越野探险");

                // 恢复默认后再设回越野版（保存给城市）
                gm.ResetLoadoutAndVehicle();
                yield return new WaitForSecondsRealtime(0.25f);
                Check("restoreDefaults.ok", RiderLoadout.OutfitIndex == 0 && garage.AppliedIndex == 0
                    && PlayerPrefs.GetString("sv_vehicle_id_v1", "") == "standard" && garage.VerifyAppliedState(0) == "",
                    "outfit=" + RiderLoadout.OutfitIndex + " applied=" + garage.AppliedIndex);
                RiderLoadout.SetOutfit(2);
                garage.ApplySelection(9, true, false);
                yield return new WaitForSecondsRealtime(0.35f);
                gm.ClosePanel();
                yield return new WaitForSecondsRealtime(0.25f);
                Check("panel.closed.previewOff", !gm.SubPanelOpen && !garage.InlinePreviewActive,
                    "sub=" + gm.SubPanelOpen + " inline=" + garage.InlinePreviewActive);
                Check("panel.closed.stillLockedInMenu", garage.UiLocked);

                // ---------- 5. 设置 / 存档码小面板（P2 1024 布局走查） ----------
                gm.OpenSettingsPanel();
                yield return new WaitForSecondsRealtime(0.4f);
                Check("panel.settings.open", gm.SubPanelOpen && gm.PanelName == "Settings", "panel=" + gm.PanelName);
                yield return Shot("p11-05-设置");
                gm.ClosePanel();
                gm.OpenSavePanel();
                yield return new WaitForSecondsRealtime(0.4f);
                Check("panel.save.open", gm.SubPanelOpen && gm.PanelName == "Save", "panel=" + gm.PanelName);
                yield return Shot("p11-06-存档码");
                gm.ClosePanel();
                yield return new WaitForSecondsRealtime(0.25f);

                // ---------- 6. 开始骑行：新场景重绑骑手后自动重新套用越野版 + 装扮 ----------
                gm.StartCity();
                yield return WaitFor(() =>
                {
                    CityModeDirector c = CityModeDirector.Instance;
                    RiderController r = FindObjectOfType<RiderController>();
                    return c != null && c.Active && r != null && garage.VerifyAppliedState(9) == "" && Mathf.Abs(r.maxLeanDeg - 20f) < 0.6f;
                }, 25f, "city-offroad-applied");
                yield return new WaitForSecondsRealtime(1.2f);
                CityModeDirector city = CityModeDirector.Instance;
                RiderController rider = FindObjectOfType<RiderController>();
                gm = GameMenuController.Instance;
                Check("city.active", city != null && city.Active);
                Check("city.menuHidden", gm != null && !gm.MainVisible && !gm.PauseOpen, gm != null ? ("main=" + gm.MainVisible + " pause=" + gm.PauseOpen) : "null");
                Check("city.garage.unlockedHidden", !garage.UiLocked && !garage.Visible, "locked=" + garage.UiLocked + " visible=" + garage.Visible);
                Check("city.offroad.reappliedOnNewRider", garage.VerifyAppliedState(9) == "", garage.VerifyAppliedState(9));
                Check("city.offroad.leanLimit20", rider != null && Mathf.Abs(rider.maxLeanDeg - 20f) < 0.6f, rider != null ? rider.maxLeanDeg.ToString("0.0", CultureInfo.InvariantCulture) : "null");
                Check("city.prefOffroad", PlayerPrefs.GetString("sv_vehicle_id_v1", "") == "offroad");
                Check("city.outfitReapplied", RiderLoadout.DescribeScene().StartsWith("outfit="), RiderLoadout.DescribeScene());
                string bm2;
                Check("city.bodyMaterialClean", BodyMaterialClean(out bm2), bm2);
                yield return Shot("p11-07-城市实机-越野版");

                // ---------- 7. 城市内 G 键完整车库（ShowGarage 等价） ----------
                garage.ShowGarage();
                yield return new WaitForSecondsRealtime(0.8f);
                Check("garageOverlay.open", garage.Visible && !garage.UiLocked && garage.InlinePreviewActive == false && garage.PreviewTexture != null,
                    "visible=" + garage.Visible + " inline=" + garage.InlinePreviewActive);
                yield return Shot("p11-08-完整车库浮层");
                garage.CancelGarage();
                yield return new WaitForSecondsRealtime(0.4f);
                Check("garageOverlay.cancelKeep", !garage.Visible && garage.VerifyAppliedState(9) == "", garage.VerifyAppliedState(9));
                Check("garageOverlay.previewOff", !garage.InlinePreviewActive);

                // ---------- 8. 暂停 → 暂停内「角色与载具」→ 换雨棚版并持久化 ----------
                gm.OpenPause();
                yield return new WaitForSecondsRealtime(0.5f);
                Check("pause.open", gm.PauseOpen && garage.UiLocked && !garage.Visible, "pause=" + gm.PauseOpen + " locked=" + garage.UiLocked);
                yield return Shot("p11-09-暂停");
                gm.OpenLoadoutPanel();
                yield return new WaitForSecondsRealtime(0.8f);
                Check("pause.loadout.inlinePreview", gm.PanelName == "Loadout" && garage.UiLocked && garage.InlinePreviewActive
                    && garage.SelectedIndex == 9, "panel=" + gm.PanelName + " inline=" + garage.InlinePreviewActive + " sel=" + garage.SelectedIndex);
                bool ok3 = garage.ApplySelection(5, true, false);
                yield return new WaitForSecondsRealtime(0.6f);
                string err3 = garage.VerifyAppliedState(5);
                Check("pause.selectRain.apply", ok3 && err3 == "", "ok=" + ok3 + " err=" + err3);
                Check("pause.selectRain.pref", PlayerPrefs.GetString("sv_vehicle_id_v1", "") == "rain");
                yield return Shot("p11-10-暂停-角色与载具-雨棚");
                gm.ClosePanel();
                yield return new WaitForSecondsRealtime(0.25f);
                gm.ClosePause();
                yield return new WaitForSecondsRealtime(0.5f);
                RiderController rider2 = FindObjectOfType<RiderController>();
                Check("pause.close.unlocked", !gm.PauseOpen && !garage.UiLocked && !garage.Visible);
                Check("pause.close.rainStillApplied", garage.VerifyAppliedState(5) == "" && rider2 != null && Mathf.Abs(rider2.maxLeanDeg - 13f) < 0.8f,
                    "err=" + garage.VerifyAppliedState(5) + " lean=" + (rider2 != null ? rider2.maxLeanDeg.ToString("0.0", CultureInfo.InvariantCulture) : "null"));

                // ---------- 9. W-QA-18：包内快门拍照并确认 PNG 落盘 ----------
                CityInteractionDirector it = city.Interaction;
                Check("shutter.director", it != null);
                if (it != null)
                {
                    bool photoOn = it.SetPhotoMode(true);
                    yield return new WaitForSecondsRealtime(0.55f);
                    string photoPath = it.CapturePhoto();
                    Check("shutter.captureRequested", photoOn && !string.IsNullOrEmpty(photoPath), "on=" + photoOn + " path=" + photoPath);
                    string bakPhoto = null;
                    bool hadPhoto = false;
                    if (!string.IsNullOrEmpty(photoPath) && File.Exists(photoPath))
                    {
                        hadPhoto = true;
                        bakPhoto = photoPath + ".p11bak";
                        try { File.Copy(photoPath, bakPhoto, true); } catch { bakPhoto = null; }
                    }
                    float t = 0f;
                    while (t < 4f && (it.IsCapturingPhoto || string.IsNullOrEmpty(photoPath) || !File.Exists(photoPath)))
                    {
                        t += 0.1f;
                        yield return new WaitForSecondsRealtime(0.1f);
                    }
                    yield return new WaitForSecondsRealtime(0.5f);
                    long bytes = 0;
                    bool pngOk = false;
                    bool exists = !string.IsNullOrEmpty(photoPath) && File.Exists(photoPath);
                    if (exists)
                    {
                        try
                        {
                            bytes = new FileInfo(photoPath).Length;
                            byte[] head = new byte[8];
                            using (FileStream fs = File.OpenRead(photoPath))
                            {
                                int n = fs.Read(head, 0, 8);
                                pngOk = n == 8 && head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47;
                            }
                        }
                        catch (Exception e) { Debug.Log("[MenuP11] shutter read error " + e.Message); }
                    }
                    Debug.Log("[MenuP11] shutter path=" + photoPath + " exists=" + exists + " bytes=" + bytes + " pngOk=" + pngOk
                        + " captured=" + it.PhotoCount + " error=" + (it.LastPhotoError ?? ""));
                    Check("shutter.fileWritten", exists && bytes > 20000, "exists=" + exists + " bytes=" + bytes);
                    Check("shutter.pngHeader", pngOk);
                    Check("shutter.noError", string.IsNullOrEmpty(it.LastPhotoError), it.LastPhotoError ?? "");
                    yield return Shot("p11-11-拍照模式");
                    it.SetPhotoMode(false);
                    yield return new WaitForSecondsRealtime(0.4f);
                    // 还原用户原有照片目录状态
                    try
                    {
                        if (!string.IsNullOrEmpty(photoPath))
                        {
                            if (hadPhoto && bakPhoto != null && File.Exists(bakPhoto))
                            {
                                File.Copy(bakPhoto, photoPath, true);
                                File.Delete(bakPhoto);
                            }
                            else if (!hadPhoto && File.Exists(photoPath))
                            {
                                File.Delete(photoPath);
                            }
                        }
                    }
                    catch { }
                }

                // ---------- 10. 返回主菜单：雨棚版在新主菜单场景自动重新套用 + 不自动叠出车库 ----------
                GameMenuController.ReturnToMainMenu();
                yield return WaitFor(() =>
                {
                    GameMenuController g = GameMenuController.Instance;
                    return g != null && g.MainVisible && FindObjectOfType<RiderController>() != null
                        && garage.UiLocked && garage.VerifyAppliedState(5) == "";
                }, 20f, "menu-return-rain-applied");
                yield return new WaitForSecondsRealtime(1.0f);
                gm = GameMenuController.Instance;
                Check("return.mainVisible", gm != null && gm.MainVisible && !gm.PauseOpen);
                Check("return.garage.lockedNoOverlay", garage.UiLocked && !garage.Visible, "locked=" + garage.UiLocked + " visible=" + garage.Visible);
                Check("return.rainReapplied", garage.VerifyAppliedState(5) == "" && PlayerPrefs.GetString("sv_vehicle_id_v1", "") == "rain",
                    "err=" + garage.VerifyAppliedState(5) + " pref=" + PlayerPrefs.GetString("sv_vehicle_id_v1", ""));
                yield return Shot("p11-12-返回主菜单");

                gm.OpenLoadoutPanel();
                yield return new WaitForSecondsRealtime(0.8f);
                Check("return.loadout.savedSelected", gm.PanelName == "Loadout" && garage.SelectedIndex == 5 && garage.AppliedIndex == 5
                    && garage.InlinePreviewActive && garage.PreviewTexture != null,
                    "sel=" + garage.SelectedIndex + " app=" + garage.AppliedIndex + " inline=" + garage.InlinePreviewActive);
                yield return Shot("p11-13-角色与载具-持久化雨棚");
                gm.ClosePanel();
                yield return new WaitForSecondsRealtime(0.25f);
            }
            finally
            {
                _savedPrefDuringTest = PlayerPrefs.GetString("sv_vehicle_id_v1", "standard");
                VehicleGarage gg = VehicleGarage.Instance;
                _catalogCountAtEnd = gg != null ? gg.CatalogCount : _ev.catalogCount;
                RestoreState();
            }

            yield return new WaitForSecondsRealtime(0.6f);
            _ev.pass = _pass;
            _ev.savedPref = _savedPrefDuringTest;
            _ev.catalogCount = _catalogCountAtEnd;
            Debug.Log("[MenuP11] restored user prefs; checks=" + _checkTotal + " errors=" + _ev.errors.Count + " shots=" + _ev.shots.Count);
            Finish();
        }

        private void Finish()
        {
            // 复核截图是否真的落盘
            for (int i = 0; i < _ev.shots.Count; i++)
            {
                string p = Path.Combine(_dir, _ev.shots[i]);
                if (!File.Exists(p))
                {
                    _pass = false;
                    _ev.errors.Add("shot missing: " + _ev.shots[i]);
                }
            }
            _ev.pass = _pass && _ev.errors.Count == 0;
            string json = JsonUtility.ToJson(_ev, true);
            string outPath = Path.Combine(_dir, "menu-p11-evidence.json");
            try
            {
                File.WriteAllText(outPath, json, new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                Debug.Log("[MenuP11] write json failed " + e.Message);
            }
            Debug.Log("[MenuP11] DONE pass=" + _ev.pass + " checks=" + _ev.checks.Count + " errors=" + _ev.errors.Count
                + " shots=" + _ev.shots.Count + " dir=" + _dir);
            foreach (string s in _ev.errors) Debug.Log("[MenuP11] ERROR " + s);
            Application.Quit(_ev.pass ? 0 : 3);
        }
    }
}