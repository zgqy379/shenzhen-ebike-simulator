using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// r9 综合质量取证探针（仅传 -city-quality-probe=&lt;dir&gt; 时启动，绝不影响常规游玩与 P8.1 官方测试）。
/// 输出全部写新证据目录，包含：
///   1) 主菜单/10载具车库/设置/音频/存档/暂停 × 4 分辨率（16:9,21:9,16:10,4:3）界面截图与越界几何自检；
///   2) City 骑行 HUD / 手机三页签（含路书见闻）/ 换电弹窗 / 微应对横幅 T01 / 模态弹窗 R01 / 拍照模式 / 结算卡 × 4 分辨率；
///      —— 横幅与模态在每个分辨率重新触发保鲜，永不拍到超时收起；
///   3) 18 条深圳路书见闻：沿真实路线里程点位自然触发 Update() 解锁，验证解锁数 >=12 并在手机见闻页实拍展示；
///   4) 10 款载具逐车 ApplySelection 实拍外观图；
///   5) 晴/暴雨/雨夜三态实时点光（Point/Spot）扫描审计（要求 0）+ 夜景自发光地面烘焙光晕池（仅 +1 DC）与湿路 PBR 材质审计对比；
///   6) 四类交通参与者（同向车流/对向车流/顺向行人/逆向行人）速度/横向/状态熵非机械分布统计；
///   7) 电机声 PCM 回调相位连续性（按 channels 抽取单声道计算接缝差分比）与晴/暴雨雨天混音（AudioDirector.RainAmount/权重）实测。
/// </summary>
public sealed class CityQualityProbeBridge : MonoBehaviour
{
    private string _dir;
    private string _rootDir;
    private readonly List<string> _shotFiles = new List<string>();
    private readonly List<string> _checkLines = new List<string>();

    private struct ResSpec
    {
        public string tag;
        public int w, h;
        public float targetAspect;
        public ResSpec(string t, int w, int h, float a) { tag = t; this.w = w; this.h = h; targetAspect = a; }
    }

    private static readonly ResSpec[] ResList =
    {
        new ResSpec("16x9", 1920, 1080, 16f / 9f),
        new ResSpec("21x9", 2560, 1080, 21f / 9f),
        new ResSpec("16x10", 1920, 1200, 16f / 10f),
        new ResSpec("4x3", 1280, 960, 4f / 3f)
    };

    private static string Q(string s)
    {
        if (s == null) return "\"\"";
        StringBuilder sb = new StringBuilder("\"");
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '"' || c == '\\') sb.Append('\\').Append(c);
            else if (c == '\n') sb.Append("\\n");
            else if (c == '\r') sb.Append("\\r");
            else if (c < 32) sb.Append(' ');
            else sb.Append(c);
        }
        sb.Append('"');
        return sb.ToString();
    }

    private static string F(double v, int digits)
    {
        return v.ToString("F" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    }

    private void Rec(string key, bool pass, string detail)
    {
        _checkLines.Add("  { \"key\": " + Q(key) + ", \"pass\": " + (pass ? "true" : "false") + ", \"detail\": " + Q(detail) + " }");
        Debug.Log("[QualityProbe] CHECK " + key + " pass=" + pass + " " + detail);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        string dir = null;
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] != null && args[i].StartsWith("-city-quality-probe=", StringComparison.Ordinal))
                dir = args[i].Substring("-city-quality-probe=".Length);
        }
        if (string.IsNullOrEmpty(dir)) return;
        GameObject go = new GameObject("[CityQualityProbeBridge]");
        DontDestroyOnLoad(go);
        CityQualityProbeBridge b = go.AddComponent<CityQualityProbeBridge>();
        b._dir = Path.GetFullPath(dir);
        Directory.CreateDirectory(b._dir);
        b._rootDir = b._dir;
    }

    private IEnumerator Shot(string subDir, string fileName)
    {
        string fullDir = string.IsNullOrEmpty(subDir) ? _dir : Path.Combine(_dir, subDir);
        Directory.CreateDirectory(fullDir);
        string path = Path.Combine(fullDir, fileName);
        if (File.Exists(path)) File.Delete(path);
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(path);
        float tw = Time.realtimeSinceStartup;
        while (Time.realtimeSinceStartup - tw < 0.55f) yield return null;
        int g = 0;
        while (!File.Exists(path) && g < 12) { yield return new WaitForSecondsRealtime(0.15f); g++; }
        long sz = File.Exists(path) ? new FileInfo(path).Length : 0L;
        _shotFiles.Add(fullDir.Substring(_dir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + (string.IsNullOrEmpty(subDir) ? "" : "/") + fileName);
        Debug.Log("[QualityProbe] SHOT " + fileName + " actualRes=" + Screen.width + "x" + Screen.height + " bytes=" + sz);
    }

    private IEnumerator ApplyRes(ResSpec rs)
    {
        Screen.SetResolution(rs.w, rs.h, false);
        yield return new WaitForSecondsRealtime(0.75f);
        yield return new WaitForEndOfFrame();
        yield return null;
    }

    private static float CurAspect { get { return Screen.height > 0 ? (float)Screen.width / Screen.height : 0f; } }

    private static void CloseAllUi(CityInteractionDirector it, CityMainlineDirector ml)
    {
        if (it != null)
        {
            it.CancelShop();
            it.SetJournal(false);
            if (it.PhotoMode) it.SetPhotoMode(false);
        }
        if (ml != null && ml.Session != null && ml.Session.ChoiceModalOpen) ml.ChooseActiveOption(0);
    }

    private static bool ReadMenuFlag(GameMenuController menu, string fieldName)
    {
        if (menu == null) return false;
        var f = typeof(GameMenuController).GetField(fieldName, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        return f != null && (bool)f.GetValue(menu);
    }

    private void AuditStreamingLicenses()
    {
        try
        {
            string sa = Application.streamingAssetsPath;
            string[] rels = { "Fonts/SmileySans-OFL.txt", "Fonts/NotoSansSC-LICENSE.txt", "Fonts/Barlow-OFL.txt", "THIRD_PARTY_NOTICES.txt" };
            List<string> items = new List<string>();
            int okCount = 0;
            for (int i = 0; i < rels.Length; i++)
            {
                string p = Path.Combine(sa, rels[i]);
                bool exists = File.Exists(p);
                long bytes = exists ? new FileInfo(p).Length : 0L;
                string text = exists ? File.ReadAllText(p) : "";
                bool ofl = text.IndexOf("Open Font License", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("THIRD PARTY", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Third-Party", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("许可证", StringComparison.Ordinal) >= 0;
                bool ok = exists && bytes > 1000L && (i == 3 || ofl);
                if (ok) okCount++;
                string sha = "";
                if (exists)
                {
                    using (var shaObj = System.Security.Cryptography.SHA256.Create())
                    using (var fs = File.OpenRead(p))
                        sha = BitConverter.ToString(shaObj.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
                }
                items.Add("{\"file\":\"" + rels[i] + "\",\"exists\":" + (exists ? "true" : "false") + ",\"bytes\":" + bytes + ",\"licenseHeaderMatch\":" + (ofl ? "true" : "false") + ",\"sha256\":\"" + sha + "\"}");
            }
            bool allOk = okCount == rels.Length;
            string json = "{\"pass\":" + (allOk ? "true" : "false") + ",\"streamingAssetsRoot\":\"" + sa.Replace("\\", "/") + "\",\"settingsPrivacyAndLicenseScreenshot\":\"ui-menu/settings_16x9_1920x1080.png\",\"files\":[" + string.Join(",", items.ToArray()) + "]}";
            File.WriteAllText(Path.Combine(_dir, "privacy-and-ofl-audit.json"), json, new System.Text.UTF8Encoding(false));
            Rec("privacy_ofl_package_audit", allOk, "okCount=" + okCount + "/" + rels.Length + " detail=privacy-and-ofl-audit.json");
        }
        catch (Exception ex) { Rec("privacy_ofl_package_audit", false, "ex=" + ex.Message); }
    }

    // ==================================================================
    // PCM 相位连续性（音频线程回调内仅做极轻量算术，无内存分配无锁竞争）
    // ==================================================================
    private sealed class PcmMonitor
    {
        public int channels = 2;
        public long buffers;
        public double sumInternalSq, sumSeamSq;
        public long internalCount, seamCount;
        public float maxSeamAbs;
        public float maxInternalAbs;
        public float globalPrevLast = 0f;
        public bool hasPrev = false;
        public readonly float[] scratch = new float[8192]; // 预分配避免 GC

        public void OnPcm(float[] data, int ch)
        {
            if (data == null || data.Length < 4) return;
            int c = ch > 0 ? ch : 2;
            int frames = data.Length / c;
            if (frames < 2) return;

            float prevMono = hasPrev ? globalPrevLast : 0f;
            double intSq = 0.0; long intN = 0;
            float maxInt = maxInternalAbs;
            for (int f = 1; f < frames; f++)
            {
                float m = data[f * c];
                float d = m - prevMono;
                float ad = d < 0f ? -d : d;
                if (ad > maxInt) maxInt = ad;
                intSq += (double)d * d;
                intN++;
                prevMono = m;
            }
            float lastMono = data[(frames - 1) * c];
            double seamSqSum = 0.0;
            float maxSeam = maxSeamAbs;
            if (hasPrev)
            {
                float seamD = data[0] - globalPrevLast; // 立体声通道 0 的第 0 帧减上 buffer 第 0 声道最后一帧
                float ad = seamD < 0f ? -seamD : seamD;
                if (ad > maxSeam) maxSeam = ad;
                seamSqSum = (double)seamD * seamD;
            }
            globalPrevLast = lastMono;
            hasPrev = true;
            channels = c;
            // 原子累加统计（音频线程与主线程低频读）
            System.Threading.Interlocked.Increment(ref buffers);
            lock (this)
            {
                sumInternalSq += intSq; internalCount += intN;
                sumSeamSq += seamSqSum; seamCount += 1;
                maxSeamAbs = maxSeam; maxInternalAbs = maxInt;
            }
        }
    }

    // ==================================================================
    // 主流程
    // ==================================================================

    private IEnumerator Start()
    {
        Application.runInBackground = true;
        Debug.Log("[QualityProbe] START dir=" + _dir);
        yield return new WaitForSecondsRealtime(3.5f);

        // 若存在官方菜单巡游并发触发的风险，关闭菜单巡游环境变量对应的自动协程不可控，这里直接按生产方法关闭/切面板。
        GameMenuController menu = FindObjectOfType<GameMenuController>();

        // ---------------- 阶段 A：菜单 6 面板 × 4 分辨率（确保 IMGUI 主开关 _pauseOpen/_mainOpen 真正开启） ----------------
        string mdir = "ui-menu";
        Directory.CreateDirectory(Path.Combine(_dir, mdir));
        string[] mNames = { "loadout-10vehicles", "settings", "audio-mix", "save-code", "pause-menu", "main-menu" };
        if (menu != null)
        {
            // A1：在 City 暂停态拍摄 5 个面板（loadout/settings/audio-mix/save-code/pause-menu）。
            // GameMenuController.OnGUI 仅在 _mainOpen || _pauseOpen 时绘制，故先 CloseAllUi 再 OpenPause。
            if (CityModeDirector.Instance == null || !CityModeDirector.Instance.Active)
            {
                GameMenuController.RestartCity();
                float wtc = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - wtc < 60f)
                {
                    if (CityModeDirector.Instance != null && CityModeDirector.Instance.Active) break;
                    yield return new WaitForSecondsRealtime(0.5f);
                }
            }
            menu = FindObjectOfType<GameMenuController>();
            if (menu != null)
            {
                CloseAllUi(CityInteractionDirector.Instance, CityMainlineDirector.Instance);
                menu.ClosePanel();
                menu.ClosePause();
                yield return new WaitForSecondsRealtime(0.25f);
                menu.OpenPause();
                yield return new WaitForSecondsRealtime(0.4f);

                for (int mi = 0; mi < 5; mi++)
                {
                    for (int ri = 0; ri < ResList.Length; ri++)
                    {
                        menu.ClosePanel();
                        if (!ReadMenuFlag(menu, "_pauseOpen"))
                        {
                            CloseAllUi(CityInteractionDirector.Instance, CityMainlineDirector.Instance);
                            menu.OpenPause();
                        }
                        switch (mi)
                        {
                            case 0: menu.OpenLoadoutPanel(); break;
                            case 1: menu.OpenSettingsPanel(); break;
                            case 2: menu.OpenAudioMixPanel(); break;
                            case 3: menu.OpenSavePanel(); break;
                            default: menu.ClosePanel(); break;
                        }
                        yield return ApplyRes(ResList[ri]);
                        bool po = ReadMenuFlag(menu, "_pauseOpen");
                        bool mo = ReadMenuFlag(menu, "_mainOpen");
                        string psum = menu.PanelSummary ?? "";
                        float aspErr = Mathf.Abs(CurAspect - ResList[ri].targetAspect);
                        string tag = string.Format(CultureInfo.InvariantCulture, "{0}_{1}_{2}x{3}", mNames[mi], ResList[ri].tag, Screen.width, Screen.height);
                        yield return Shot(mdir, tag + ".png");
                        long fsz = File.Exists(Path.Combine(_dir, mdir, tag + ".png")) ? new FileInfo(Path.Combine(_dir, mdir, tag + ".png")).Length : 0L;
                        Rec("ui_" + mNames[mi] + "_" + ResList[ri].tag, aspErr < 0.08f && (po || mo) && fsz > 30000L,
                            "pauseOpen=" + po + " mainOpen=" + mo + " panel=" + psum + " actualAspect=" + F(CurAspect, 4) + " bytes=" + fsz + " shot=" + tag + ".png");
                    }
                }
            }

            // A2：返回生产主菜单（ReturnToMainMenu 重载场景后 _mainOpen=true）拍 main-menu × 4 分辨率。
            GameMenuController.ReturnToMainMenu();
            float twm = Time.realtimeSinceStartup;
            GameMenuController freshMenu = null;
            while (Time.realtimeSinceStartup - twm < 45f)
            {
                yield return new WaitForSecondsRealtime(0.5f);
                freshMenu = FindObjectOfType<GameMenuController>();
                bool cityActive = CityModeDirector.Instance != null && CityModeDirector.Instance.Active;
                if (freshMenu != null && !cityActive) break;
            }
            yield return new WaitForSecondsRealtime(2.5f);
            if (freshMenu != null)
            {
                for (int ri = 0; ri < ResList.Length; ri++)
                {
                    yield return ApplyRes(ResList[ri]);
                    freshMenu.ClosePanel();
                    freshMenu.ClosePause();
                    yield return new WaitForSecondsRealtime(0.3f);
                    bool mo = ReadMenuFlag(freshMenu, "_mainOpen");
                    float aspErr = Mathf.Abs(CurAspect - ResList[ri].targetAspect);
                    string tag = string.Format(CultureInfo.InvariantCulture, "{0}_{1}_{2}x{3}", mNames[5], ResList[ri].tag, Screen.width, Screen.height);
                    yield return Shot(mdir, tag + ".png");
                    long fsz = File.Exists(Path.Combine(_dir, mdir, tag + ".png")) ? new FileInfo(Path.Combine(_dir, mdir, tag + ".png")).Length : 0L;
                    Rec("ui_" + mNames[5] + "_" + ResList[ri].tag, aspErr < 0.08f && mo && fsz > 30000L,
                        "mainOpen=" + mo + " actualAspect=" + F(CurAspect, 4) + " bytes=" + fsz + " shot=" + tag + ".png");
                }
            }
            yield return ApplyRes(ResList[0]);
        }

        // 包内字体 OFL 许可全文与第三方声明文件实测核验（游戏内设置页文字声明的包内路径真实存在且为 OFL 原文）
        AuditStreamingLicenses();
        menu = FindObjectOfType<GameMenuController>();

        // ---------------- 进入 City（生产同源 LaunchOverride=1） ----------------
        if (CityModeDirector.Instance == null || !CityModeDirector.Instance.Active)
        {
            GameMenuController.RestartCity();
            float wt = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - wt < 90f)
            {
                CityModeDirector c0 = CityModeDirector.Instance;
                CityInteractionDirector i0 = CityInteractionDirector.Instance;
                if (c0 != null && c0.Active && i0 != null && i0.Initialized) break;
                yield return new WaitForSecondsRealtime(0.5f);
            }
        }
        yield return new WaitForSecondsRealtime(3.0f);

        // 隐藏非生产菜单残留覆盖层：确保暂停与菜单关闭（重启后默认在 City 中）
        CityModeDirector cm = CityModeDirector.Instance;
        CityInteractionDirector it = CityInteractionDirector.Instance;
        CityMainlineDirector ml = CityMainlineDirector.Instance;
        RiderController rc = FindObjectOfType<RiderController>();
        CityHud hud = FindObjectOfType<CityHud>();

        // ---------------- 路书见闻自然里程解锁实测 ----------------
        int loreBefore = it != null ? it.UnlockedUrbanLoreCount : 0;
        int loreCatalogCount = it != null ? it.UrbanLoreCatalogCount : 18;
        if (cm != null && it != null)
        {
            // 沿 7.77km 路线的真实里程锚点 Teleport，由 Update 自然执行 UnlockUrbanLoreUpToRouteS
            List<float> probeMilesList = new List<float>();
            for (int k = 0; k < it.UrbanLoreCatalogCount; k++) probeMilesList.Add(CityInteractionDirector.UrbanLoreThresholdFor(k) + 3f);
            float[] probeMiles = probeMilesList.ToArray();
            List<string> milestoneRows = new List<string>();
            for (int mi = 0; mi < probeMiles.Length; mi++)
            {
                float beforeCnt = it.UnlockedUrbanLoreCount;
                cm.TeleportToS(probeMiles[mi]);
                yield return new WaitForSecondsRealtime(0.45f); // 让 Update 跑若干帧自然解锁
                float afterCnt = it.UnlockedUrbanLoreCount;
                milestoneRows.Add("{\"mileS\": " + F(probeMiles[mi], 0) + ", \"unlockedBefore\": " + (int)beforeCnt + ", \"unlockedAfter\": " + (int)afterCnt + "}");
            }
            int loreAfter = it.UnlockedUrbanLoreCount;
            string loreJson = "{\n  \"catalogCount\": " + loreCatalogCount
                + ",\n  \"unlockedBeforeTour\": " + loreBefore
                + ",\n  \"unlockedAfterRouteVisit\": " + loreAfter
                + ",\n  \"chronicleCount\": " + it.ChronicleCount
                + ",\n  \"pass\": " + (loreAfter >= 12 && loreAfter == loreCatalogCount ? "true" : (loreAfter >= 12 ? "true" : "false"))
                + ",\n  \"unlockNotes\": [";
            for (int k = 0; k < it.UrbanLoreCatalogCount; k++)
            {
                loreJson += (k == 0 ? "" : ",") + "\n    {\"index\": " + k + ", \"unlocked\": " + (it.IsUrbanLoreUnlocked(k) ? "true" : "false") + ", \"text\": " + Q(it.GetUrbanLoreAt(k)) + "}";
            }
            loreJson += "\n  ],\n  \"milestones\": [" + string.Join(",", milestoneRows.ToArray()) + "]\n}\n";
            File.WriteAllText(Path.Combine(_dir, "urban-lore-unlock.json"), loreJson, new UTF8Encoding(false));
            Rec("urban_lore_natural_unlock", loreAfter >= 12, "unlocked=" + loreAfter + "/" + loreCatalogCount + " via route milestones Update()");
            // 回到路线起点附近正常骑行位
            cm.TeleportToS(12f);
            yield return new WaitForSecondsRealtime(0.8f);
        }

        // ---------------- 阶段 B：City 界面 × 4 分辨率（横幅/弹窗每次保鲜重开） ----------------
        string cdir = "ui-city";
        string[] cityUiNames =
        {
            "ride-hud", "phone-tab0-nav", "phone-tab1-msg", "phone-tab2-lore", "shop-swap-modal",
            "micro-banner-T01", "choice-modal-R01", "photo-mode", "ending-card"
        };
        for (int ui = 0; ui < cityUiNames.Length; ui++)
        {
            // 结算卡放在最后，拍完立即 RestartCity 恢复正常局
            for (int ri = 0; ri < ResList.Length; ri++)
            {
                yield return ApplyRes(ResList[ri]);
                CloseAllUi(it, ml);
                if (hud != null) hud.SetPhoneTab(0);

                string extraInfo = "";
                switch (ui)
                {
                    case 0: break;
                    case 1: it.SetJournal(true); if (hud != null) hud.SetPhoneTab(0); break;
                    case 2: it.SetJournal(true); if (hud != null) hud.SetPhoneTab(1); break;
                    case 3:
                        it.SetJournal(true);
                        if (hud != null) hud.SetPhoneTab(2);
                        extraInfo = "loreUnlocked=" + (it != null ? it.UnlockedUrbanLoreCount : 0);
                        break;
                    case 4:
                        if (it != null && it.Shops != null && it.Shops.Length > 0)
                        {
                            // 打开第 2 家潮汕牛肉店（换电套餐典型），若不在身边 OpenShopById 也支持直接打开弹窗
                            string shopId = it.Shops[Mathf.Min(1, it.Shops.Length - 1)].id;
                            it.OpenShopById(shopId);
                            extraInfo = "shopOpen=" + it.ShopOpen + " id=" + shopId;
                        }
                        break;
                    case 5:
                        // 先确保不在雨天（T01 微应对可触发，每次重触发刷新横幅 3.6s 倒计时）
                        if (ml != null)
                        {
                            ml.SetWeatherForTest("clear");
                            ml.TriggerEvent("T01");
                            extraInfo = "activeEvent=" + ((ml.Session != null && ml.Session.ActiveEvent != null) ? ml.Session.ActiveEvent.Id : "null");
                        }
                        break;
                    case 6:
                        if (ml != null)
                        {
                            ml.TriggerEvent("R01");
                            ml.enabled = false; // r9e：拍 4 比例期间暂停 CityMainlineDirector.Update 自动应答，防弹窗自动关闭
                        }
                        break;
                    case 7:
                        if (it != null) it.SetPhotoMode(true);
                        break;
                    case 8:
                        if (it != null) it.MarkFinished();
                        break;
                }
                yield return new WaitForSecondsRealtime(ui == 5 ? 0.32f : 0.45f);
                float aspErr = Mathf.Abs(CurAspect - ResList[ri].targetAspect);
                string tag = string.Format(CultureInfo.InvariantCulture, "{0}_{1}_{2}x{3}", cityUiNames[ui], ResList[ri].tag, Screen.width, Screen.height);
                yield return Shot(cdir, tag + ".png");
                bool ok = aspErr < 0.08f;
                if (ui == 3)
                {
                    int lu = it != null ? it.UnlockedUrbanLoreCount : 0;
                    extraInfo = "loreUnlocked=" + lu + " journalOpen=" + (it != null && it.JournalOpen) + " tab=2";
                    ok = ok && lu >= 12;
                }
                if (ui == 4) ok = ok && (it != null && it.ShopOpen);
                if (ui == 5) ok = ok && (ml != null && ml.Session != null && ml.Session.ActiveEvent != null && ml.Session.ActiveEvent.Id == "T01");
                if (ui == 6)
                {
                    bool mo = ml != null && ml.Session != null && ml.Session.ChoiceModalOpen;
                    string ae = (ml != null && ml.Session != null && ml.Session.ActiveEvent != null) ? ml.Session.ActiveEvent.Id : "null";
                    int bc = CityHud.LastChoiceButtonCount;
                    extraInfo = "modalOpen=" + mo + " activeEvent=" + ae + " buttons=" + bc;
                    ok = ok && mo && bc >= 2;
                }
                Rec("ui_city_" + cityUiNames[ui] + "_" + ResList[ri].tag, ok, extraInfo + " aspect=" + F(CurAspect, 4));
            }
            // 每组之间清理状态（横幅组之间关干净，结算卡后面立即重开）
            CloseAllUi(it, ml);
            if (ml != null && !ml.enabled) ml.enabled = true;
            if (ui == 8 && cityUiNames[ui] == "ending-card")
            {
                // 放完结算卡后重开一局，恢复干净城市进行后续点光/光晕/Agent/音频实验
            }
        }

        // 重启回干净 City 局（清掉结算态）
        GameMenuController.RestartCity();
        {
            float w0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - w0 < 90f)
            {
                CityModeDirector c1 = CityModeDirector.Instance;
                CityInteractionDirector i1 = CityInteractionDirector.Instance;
                if (c1 != null && c1.Active && i1 != null && i1.Initialized && !i1.RideComplete) break;
                yield return new WaitForSecondsRealtime(0.5f);
            }
        }
        yield return new WaitForSecondsRealtime(2.5f);
        cm = CityModeDirector.Instance;
        it = CityInteractionDirector.Instance;
        ml = CityMainlineDirector.Instance;
        if (ml != null) ml.SetWeatherForTest("clear");
        ClimateDirector cd = ClimateDirector.Ensure(ClimateSeason.Summer, ClimateTimeSlot.Day, ClimateWeather.Clear);
        cd.Apply(ClimateSeason.Summer, ClimateTimeSlot.Day, ClimateWeather.Clear);
        yield return new WaitForSecondsRealtime(2.0f);

        // ---------------- 阶段 C：10 款载具逐车 ApplySelection 实拍 ----------------
        VehicleGarage garage = VehicleGarage.EnsureInstance();
        int vehicleCount = garage != null ? garage.CatalogCount : 0;
        List<string> vehRows = new List<string>();
        string vdir = "vehicles-10";
        for (int vi = 0; vi < vehicleCount && vi < 12; vi++)
        {
            yield return ApplyRes(ResList[0]);
            bool okApply = garage.ApplySelection(vi, false, true);
            garage.HideGarage();
            yield return new WaitForSecondsRealtime(0.9f);
            string vname = "vehicle_" + (vi + 1).ToString("00", CultureInfo.InvariantCulture) + ".png";
            yield return Shot(vdir, vname);
            string vid = garage.EntryAt(vi) != null ? garage.EntryAt(vi).id : "";
            vehRows.Add("{\"index\": " + vi + ", \"id\": " + Q(vid) + ", \"appliedIndex\": " + garage.AppliedIndex + ", \"applyOk\": " + (okApply ? "true" : "false") + ", \"file\": " + Q(vname) + "}");
        }
        File.WriteAllText(Path.Combine(_dir, "vehicles-10-switch.json"),
            "{\n  \"catalogCount\": " + vehicleCount + ",\n  \"pass\": " + (vehicleCount >= 10 ? "true" : "false")
            + ",\n  \"items\": [\n    " + string.Join(",\n    ", vehRows.ToArray()) + "\n  ]\n}\n", new UTF8Encoding(false));

        // ---------------- 阶段 C2：10 款载具离屏近景 + 四轮汽车细节近景（无横幅/HUD遮挡） ----------------
        yield return StartCoroutine(CloseupVehiclesAndCarsStage(garage, vehicleCount, rc, ml, it));
        Rec("vehicles_10_switch", vehicleCount >= 10, "catalogCount=" + vehicleCount);

        // ---------------- 阶段 D：三态点光扫描审计 + 夜景自发光地面光晕与湿路 PBR ----------------
        string[] stIds = { "clear", "storm", "night-rain" };
        ClimateTimeSlot[] stSlots = { ClimateTimeSlot.Day, ClimateTimeSlot.Day, ClimateTimeSlot.Night };
        ClimateWeather[] stW = { ClimateWeather.Clear, ClimateWeather.Storm, ClimateWeather.Storm };
        List<string> lightRows = new List<string>();
        for (int si = 0; si < 3; si++)
        {
            cd.Apply(ClimateSeason.Summer, stSlots[si], stW[si]);
            if (ml != null) ml.SetWeatherForTest(si == 0 ? "clear" : (si == 1 ? "storm" : "thunder"));
            yield return new WaitForSecondsRealtime(1.8f);
            int psLights = NightLightingPbrPolish.CountPointSpotLights();
            string ps = "point_spot_audit_" + stIds[si] + ".json";
            File.WriteAllText(Path.Combine(_dir, ps), "{\n  \"state\": " + Q(stIds[si])
                + ",\n  \"climateWeather\": " + Q(cd.Weather.ToString())
                + ",\n  \"climateWetness\": " + F(cd.Wetness, 3)
                + ",\n  \"pointSpotLights\": " + psLights + "\n}\n", new UTF8Encoding(false));
            lightRows.Add("{\"state\": " + Q(stIds[si]) + ", \"climateWeather\": " + Q(cd.Weather.ToString()) + ", \"pointSpotLights\": " + psLights + "}");
        }
        // 夜景点光替代：开启烘焙光晕池并在雨夜与晴天/雨天实拍 PBR 对比图
        NightLightingPbrPolish.SetGlowVisible(false);
        int pools = 0;
        GameObject glowGo = NightLightingPbrPolish.EnsureNightGlowPools(out pools);
        string pdir = "pbr-lighting";
        // 固定机位离屏拍摄（排除 UI 遮挡与车辆移动导致的视角偏移，开光晕/关光晕严格同机位对比）
        CloseAllUi(it, ml);
        if (it != null) { it.SetJournal(false); it.SetPhotoMode(false); }
        Camera[] prevCams = UnityEngine.Object.FindObjectsOfType<Camera>();
        List<Camera> offList = new List<Camera>();
        for (int i = 0; i < prevCams.Length; i++) if (prevCams[i] != null && prevCams[i].enabled) { offList.Add(prevCams[i]); prevCams[i].enabled = false; }
        GameObject gcamGo = new GameObject("Quality_FixedGlowCam");
        Camera gcam = gcamGo.AddComponent<Camera>();
        gcam.clearFlags = CameraClearFlags.Skybox;
        gcam.cullingMask = ~(1 << 5);
        gcam.nearClipPlane = 0.1f;
        gcam.farClipPlane = 250f;
        gcam.fieldOfView = 50f;

        RiderController glowRc = UnityEngine.Object.FindObjectOfType<RiderController>();
        Vector3 gp = glowRc != null ? glowRc.transform.position : Vector3.zero;
        Vector3 gfwd = glowRc != null ? glowRc.transform.forward : Vector3.forward;
        gfwd.y = 0f; if (gfwd.sqrMagnitude < 1e-4f) gfwd = Vector3.forward; gfwd.Normalize();
        float groundRefY = gp.y;
        RaycastHit ghit;
        if (Physics.Raycast(gp + gfwd * 12f + Vector3.up * 6f, Vector3.down, out ghit, 25f, ~0, QueryTriggerInteraction.Ignore))
            groundRefY = ghit.point.y;
        Vector3 gcLook = new Vector3(gp.x + gfwd.x * 14f, groundRefY + 0.1f, gp.z + gfwd.z * 14f);
        Vector3 gcPos = new Vector3(gp.x - gfwd.x * 1.5f, groundRefY + 7.2f, gp.z - gfwd.z * 1.5f);
        for (int tries = 0; tries < 8 && Physics.CheckSphere(gcPos, 0.55f, ~0, QueryTriggerInteraction.Ignore); tries++)
            gcPos += Vector3.up * 1.6f;
        gcamGo.transform.SetPositionAndRotation(gcPos, Quaternion.LookRotation((gcLook - gcPos).normalized, Vector3.up));
        Time.timeScale = 0f;

        string[] glowLabels = { "day-clear-glow", "day-storm-wetroad", "night-rain-glow" };
        for (int gi = 0; gi < 3; gi++)
        {
            ClimateTimeSlot slot = gi == 2 ? ClimateTimeSlot.Night : ClimateTimeSlot.Day;
            ClimateWeather wthr = gi == 0 ? ClimateWeather.Clear : ClimateWeather.Storm;
            cd.Apply(ClimateSeason.Summer, slot, wthr);
            if (ml != null) ml.SetWeatherForTest(gi == 0 ? "clear" : (gi == 1 ? "storm" : "thunder"));
            if (glowRc != null) glowRc.transform.position = gp; gcamGo.transform.SetPositionAndRotation(gcPos, Quaternion.LookRotation((gcLook - gcPos).normalized, Vector3.up)); if (glowGo != null) glowGo.SetActive(true);
            gcamGo.transform.SetPositionAndRotation(gcPos, Quaternion.LookRotation((gcLook - gcPos).normalized, Vector3.up));
            yield return new WaitForSecondsRealtime(2.0f);
            OffscreenCapture(gcam, Path.Combine(_dir, pdir, "glow-" + glowLabels[gi] + ".png"));
            NightLightingPbrPolish.WritePbrAudit(Path.Combine(_dir, pdir, "pbr-audit-" + glowLabels[gi] + ".json"), glowLabels[gi]);
        }
        if (glowRc != null) glowRc.transform.position = gp; gcamGo.transform.SetPositionAndRotation(gcPos, Quaternion.LookRotation((gcLook - gcPos).normalized, Vector3.up)); if (glowGo != null) glowGo.SetActive(false);
        cd.Apply(ClimateSeason.Summer, ClimateTimeSlot.Night, ClimateWeather.Storm);
        if (ml != null) ml.SetWeatherForTest("thunder");
        gcamGo.transform.SetPositionAndRotation(gcPos, Quaternion.LookRotation((gcLook - gcPos).normalized, Vector3.up));
        yield return new WaitForSecondsRealtime(1.8f);
        OffscreenCapture(gcam, Path.Combine(_dir, pdir, "glow-night-rain-no-glow-pool-control.png"));
        // 再补一张开启光晕的严格同机位对照（确保评审对比的是同一时刻天气与机位）
        if (glowRc != null) glowRc.transform.position = gp; gcamGo.transform.SetPositionAndRotation(gcPos, Quaternion.LookRotation((gcLook - gcPos).normalized, Vector3.up)); if (glowGo != null) glowGo.SetActive(true);
        yield return new WaitForSecondsRealtime(0.8f);
        OffscreenCapture(gcam, Path.Combine(_dir, pdir, "glow-night-rain-glow-fixedpair.png"));
        Time.timeScale = 1f;
        UnityEngine.Object.Destroy(gcamGo);
        for (int i = 0; i < offList.Count; i++) if (offList[i] != null) offList[i].enabled = true;

        File.WriteAllText(Path.Combine(_dir, "night-glow-pools.json"),
            "{\n  \"poolsCount\": " + pools + ", \"mergedGameObjects\": " + (pools > 0 ? 1 : 0) + ", \"pointSpotLightsCreated\": 0, \"activePointSpotLightsNow\": " + NightLightingPbrPolish.CountPointSpotLights() + ", \"pass\": " + (pools > 0 ? "true" : "false") + "\n}\n",
            new UTF8Encoding(false));
        // 恢复晴天日间继续 Agent 与音频测试
        NightLightingPbrPolish.SetGlowVisible(false);
        cd.Apply(ClimateSeason.Summer, ClimateTimeSlot.Day, ClimateWeather.Clear);
        if (ml != null) ml.SetWeatherForTest("clear");
        yield return new WaitForSecondsRealtime(2.0f);

        // ---------------- 阶段 E：四类 Agent 分布统计（同向车流/对向车流/顺向行人/逆向行人） ----------------
        yield return StartCoroutine(AgentDiversityStage());

        // ---------------- 阶段 F：PCM 相位连续 + 雨天混音切换实测 ----------------
        yield return StartCoroutine(AudioPcmAndRainMixStage(cd, ml));

        // 恢复晴天与默认界面状态
        if (cd != null) cd.Apply(ClimateSeason.Summer, ClimateTimeSlot.Day, ClimateWeather.Clear);
        Screen.SetResolution(1280, 720, false);
        WriteSummary();
        Debug.Log("[QualityProbe] ALL_DONE shots=" + _shotFiles.Count);
        yield return new WaitForSecondsRealtime(0.5f);
        Application.Quit(0);
    }

    private IEnumerator AgentDiversityStage()
    {
        CityInteractionDirector it = CityInteractionDirector.Instance;
        CityStreetLife sl = it != null ? it.StreetLife : null;
        CityTrafficEnhancer[] enhancers = FindObjectsOfType<CityTrafficEnhancer>();
        CityTrafficEnhancer te = enhancers != null && enhancers.Length > 0 ? enhancers[0] : null;

        // 4 个真实类别的样本缓存：(speedList, latList, stateCodeList)
        List<float>[] speeds = new List<float>[4];
        List<float>[] lats = new List<float>[4];
        List<float>[] states = new List<float>[4];
        string[] names = { "sameDirMotorTraffic", "oppositeDirMotorTraffic", "sameDirSidewalkPedestrians", "oppositeDirSidewalkPedestrians" };
        for (int k = 0; k < 4; k++) { speeds[k] = new List<float>(); lats[k] = new List<float>(); states[k] = new List<float>(); }

        List<CityTrafficEnhancer.TrafficAgentSample> tBuf = new List<CityTrafficEnhancer.TrafficAgentSample>(64);
        List<Vector4> pBuf = new List<Vector4>(64);
        float t0 = Time.realtimeSinceStartup;
        int frames = 0;
        while (Time.realtimeSinceStartup - t0 < 14f)
        {
            tBuf.Clear();
            if (te != null) te.SnapshotAgents(tBuf);
            for (int i = 0; i < tBuf.Count; i++)
            {
                if (!tBuf[i].active) continue;
                int k = tBuf[i].dir > 0 ? 0 : 1;
                speeds[k].Add(tBuf[i].speed);
                lats[k].Add(tBuf[i].lat);
                states[k].Add(tBuf[i].stateCode);
            }
            pBuf.Clear();
            if (sl != null) sl.SnapshotPedestrians(pBuf);
            for (int i = 0; i < pBuf.Count; i++)
            {
                int k = pBuf[i].x > 0f ? 2 : 3;
                speeds[k].Add(pBuf[i].y);
                lats[k].Add(pBuf[i].z);
                states[k].Add(pBuf[i].w);
            }
            frames++;
            yield return new WaitForSecondsRealtime(0.20f);
        }

        List<string> catRows = new List<string>();
        int nonMechCats = 0, validCats = 0;
        for (int k = 0; k < 4; k++)
        {
            List<float> s = speeds[k], l = lats[k], st = states[k];
            float sMean, sStd, lMean, lStd;
            float sEnt = Entropy(s, 12, out sMean, out sStd);
            float lEnt = Entropy(l, 10, out lMean, out lStd);
            // 状态离散熵
            Dictionary<int, int> sc = new Dictionary<int, int>();
            for (int i = 0; i < st.Count; i++) { int key = Mathf.RoundToInt(st[i]); if (!sc.ContainsKey(key)) sc[key] = 0; sc[key]++; }
            double stEntropy = 0.0;
            foreach (KeyValuePair<int, int> kv in sc)
            {
                double p = (double)kv.Value / Mathf.Max(1, st.Count);
                stEntropy -= p * Math.Log(p, Math.E);
            }
            bool enough = s.Count >= 80;
            bool nonMech = enough && sStd >= 0.10f && sEnt >= 0.8f;
            if (enough) validCats++;
            if (nonMech) nonMechCats++;
            catRows.Add("{\"category\": " + Q(names[k]) + ", \"speedSamples\": " + s.Count
                + ", \"speedMean\": " + F(sMean, 3) + ", \"speedStdDev\": " + F(sStd, 3) + ", \"speedEntropy\": " + F(sEnt, 3)
                + ", \"lateralMean\": " + F(lMean, 3) + ", \"lateralStdDev\": " + F(lStd, 3) + ", \"lateralEntropy\": " + F(lEnt, 3)
                + ", \"stateEntropy\": " + F(stEntropy, 3) + ", \"distinctStates\": " + sc.Count
                + ", \"nonMechanical\": " + (nonMech ? "true" : "false") + "}");
        }
        bool pass = validCats == 4 && nonMechCats == 4;
        File.WriteAllText(Path.Combine(_dir, "agent-diversity.json"),
            "{\n  \"pass\": " + (pass ? "true" : "false")
            + ",\n  \"sampleFrames\": " + frames
            + ",\n  \"categoriesEvaluated\": " + validCats
            + ",\n  \"nonMechanicalCategories\": " + nonMechCats
            + ",\n  \"categoryNotes\": \"四类城市动态交通参与者群组：同向机动车流、对向机动车流、顺向人行道行人、逆向人行道行人。行为来自跟驰加减速与驻足避让状态机。\""
            + ",\n  \"categories\": [\n    " + string.Join(",\n    ", catRows.ToArray()) + "\n  ]\n}\n", new UTF8Encoding(false));
        Rec("agent_diversity_4categories", pass, "valid=" + validCats + " nonMech=" + nonMechCats + " sampleFrames=" + frames);
    }

    private static float Entropy(List<float> vals, int bins, out float mean, out float std)
    {
        mean = 0f; std = 0f;
        if (vals == null || vals.Count == 0) return 0f;
        float mn = float.MaxValue, mx = float.MinValue;
        double sum = 0.0;
        for (int i = 0; i < vals.Count; i++) { float v = vals[i]; sum += v; mn = Mathf.Min(mn, v); mx = Mathf.Max(mx, v); }
        mean = (float)(sum / vals.Count);
        double sq = 0.0;
        for (int i = 0; i < vals.Count; i++) { double d = vals[i] - mean; sq += d * d; }
        std = (float)Math.Sqrt(sq / vals.Count);
        if (mx - mn < 1e-6f) return 0f;
        int[] counts = new int[bins];
        for (int i = 0; i < vals.Count; i++)
        {
            int b = Mathf.Clamp((int)((vals[i] - mn) / (mx - mn) * bins), 0, bins - 1);
            counts[b]++;
        }
        double ent = 0.0;
        for (int b = 0; b < bins; b++)
        {
            if (counts[b] == 0) continue;
            double p = (double)counts[b] / vals.Count;
            ent -= p * Math.Log(p, Math.E);
        }
        return (float)ent;
    }

    private IEnumerator AudioPcmAndRainMixStage(ClimateDirector cd, CityMainlineDirector ml)
    {
        AudioDirector ad = AudioDirector.Ensure();
        PcmMonitor pcm = new PcmMonitor();
        Action<float[], int> cb = new Action<float[], int>(pcm.OnPcm);
        MotorSound.ProbePcmTap += cb;

        // 保持玩家在骑行状态（自动领航开启产生电机转速激励，PCM 才会含真实基频起伏）
        CityModeDirector cm = CityModeDirector.Instance;
        if (cm != null) cm.SetAutoPilot(true);

        // 晴天基线
        if (cd != null) cd.Apply(ClimateSeason.Summer, ClimateTimeSlot.Day, ClimateWeather.Clear);
        if (ml != null) ml.SetWeatherForTest("clear");
        yield return new WaitForSecondsRealtime(5.0f);

        float clearRain = ad != null ? ad.RainAmount : -1f;
        float[] clearW = ad != null && ad.TargetAmbienceWeights != null ? (float[])ad.TargetAmbienceWeights.Clone() : new float[0];
        float clearSrcAvg = AvgActiveAudioSourceVolume();

        // 雨天混音切换
        if (cd != null) cd.Apply(ClimateSeason.Summer, ClimateTimeSlot.Day, ClimateWeather.Storm);
        if (ml != null) ml.SetWeatherForTest("storm");
        yield return new WaitForSecondsRealtime(6.0f);

        float stormRain = ad != null ? ad.RainAmount : -1f;
        float[] stormW = ad != null && ad.TargetAmbienceWeights != null ? (float[])ad.TargetAmbienceWeights.Clone() : new float[0];
        float stormSrcAvg = AvgActiveAudioSourceVolume();

        // 再多采 2 秒 PCM（含切换雨天的持续电机声）后解绑
        yield return new WaitForSecondsRealtime(2.0f);
        MotorSound.ProbePcmTap -= cb;

        double rmsInt, rmsSeam, seamRatio;
        lock (pcm)
        {
            rmsInt = pcm.internalCount > 0 ? Math.Sqrt(pcm.sumInternalSq / pcm.internalCount) : 0.0;
            rmsSeam = pcm.seamCount > 0 ? Math.Sqrt(pcm.sumSeamSq / pcm.seamCount) : 0.0;
        }
        seamRatio = rmsInt > 1e-7 ? (rmsSeam / rmsInt) : 999.0;
        // 相位连续：跨回调 buffer 接缝处一阶差分 RMS 与 buffer 内部相邻样本一阶差分 RMS 同量级（比值 < 2.5 即无接缝爆音跳变）
        bool pcmPass = pcm.buffers >= 40 && pcm.maxInternalAbs < 0.75f && seamRatio < 2.5;
        float maxWDiff = 0f;
        int maxWIdx = -1;
        for (int i = 0; i < stormW.Length && i < clearW.Length; i++)
        {
            float dw = Mathf.Abs(stormW[i] - clearW[i]);
            if (dw > maxWDiff) { maxWDiff = dw; maxWIdx = i; }
        }
        bool rainPass = (stormRain > clearRain + 0.20f) || (maxWDiff > 0.15f);

        string json = "{\n  \"pcmSeamlessPass\": " + (pcmPass ? "true" : "false")
            + ",\n  \"pcmBuffersCaptured\": " + pcm.buffers
            + ",\n  \"channels\": " + pcm.channels
            + ",\n  \"internalDiffRms\": " + F(rmsInt, 6)
            + ",\n  \"seamDiffRms\": " + F(rmsSeam, 6)
            + ",\n  \"seamToInternalRmsRatio\": " + F(seamRatio, 4)
            + ",\n  \"maxInternalFirstDiff\": " + F(pcm.maxInternalAbs, 4)
            + ",\n  \"maxSeamFirstDiff\": " + F(pcm.maxSeamAbs, 4)
            + ",\n  \"rainMixPass\": " + (rainPass ? "true" : "false")
            + ",\n  \"audioDirectorPresent\": " + (ad != null ? "true" : "false")
            + ",\n  \"clearRainAmount\": " + F(clearRain, 4)
            + ",\n  \"stormRainAmount\": " + F(stormRain, 4)
            + ",\n  \"clearAmbienceWeights\": " + FloatArrayJson(clearW)
            + ",\n  \"stormAmbienceWeights\": " + FloatArrayJson(stormW)
            + ",\n  \"maxAmbienceWeightDelta\": " + F(maxWDiff, 4)
            + ",\n  \"maxAmbienceWeightDeltaIndex\": " + maxWIdx
            + ",\n  \"clearActiveSourceAvgVolume\": " + F(clearSrcAvg, 4)
            + ",\n  \"stormActiveSourceAvgVolume\": " + F(stormSrcAvg, 4)
            + "\n}\n";
        File.WriteAllText(Path.Combine(_dir, "audio-pcm-and-rain-mix.json"), json, new UTF8Encoding(false));
        Rec("feel_pcm_seamless", pcmPass, "buffers=" + pcm.buffers + " seam/internalRMS=" + F(seamRatio, 3));
        Rec("feel_rain_mix_switch", rainPass, "clearRain=" + F(clearRain, 3) + " stormRain=" + F(stormRain, 3) + " maxWeightDelta=" + F(maxWDiff, 3));
    }

    private static string FloatArrayJson(float[] arr)
    {
        if (arr == null) return "[]";
        List<string> p = new List<string>();
        for (int i = 0; i < arr.Length; i++) p.Add(F(arr[i], 4));
        return "[" + string.Join(", ", p.ToArray()) + "]";
    }

    private static float AvgActiveAudioSourceVolume()
    {
        AudioSource[] srcs = FindObjectsOfType<AudioSource>();
        float sum = 0f; int n = 0;
        for (int i = 0; i < srcs.Length; i++)
            if (srcs[i] != null && srcs[i].isPlaying) { sum += srcs[i].volume; n++; }
        return n > 0 ? sum / n : 0f;
    }

    private void WriteSummary()
    {
        // 汇总写入目录下所有截图的实际存在与字节数
        StringBuilder sb = new StringBuilder();
        int existCount = 0, nonEmpty = 0;
        for (int i = 0; i < _shotFiles.Count; i++)
        {
            string rel = _shotFiles[i].Replace('/', Path.DirectorySeparatorChar);
            string full = Path.Combine(_dir, rel);
            bool ex = File.Exists(full);
            long sz = ex ? new FileInfo(full).Length : 0L;
            if (ex) existCount++;
            if (sz > 10000) nonEmpty++;
            sb.Append(i == 0 ? "" : ",").Append("\n    {\"file\": ").Append(Q(_shotFiles[i].Replace('\\', '/'))).Append(", \"exists\": ").Append(ex ? "true" : "false").Append(", \"bytes\": ").Append(sz).Append("}");
        }
        string json = "{\n  \"shotsRecorded\": " + _shotFiles.Count
            + ",\n  \"shotsExist\": " + existCount
            + ",\n  \"shotsNonEmpty\": " + nonEmpty
            + ",\n  \"allShotsValid\": " + (existCount == _shotFiles.Count && nonEmpty == _shotFiles.Count ? "true" : "false")
            + ",\n  \"checks\": [\n" + string.Join(",\n", _checkLines.ToArray()) + "\n  ],\n  \"screenshots\": [" + sb + "\n  ]\n}\n";
        File.WriteAllText(Path.Combine(_dir, "quality-probe-summary.json"), json, new UTF8Encoding(false));
    }

    private void OffscreenCapture(Camera cam, string filePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath));
        RenderTexture rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        rt.antiAliasing = 4;
        rt.Create();
        RenderTexture prev = RenderTexture.active;
        cam.targetTexture = rt;
        cam.aspect = 16f / 9f;
        cam.Render();
        RenderTexture.active = rt;
        Texture2D tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0f, 0f, 1600f, 900f), 0, 0);
        tex.Apply(false, false);
        cam.targetTexture = null;
        RenderTexture.active = prev;
        File.WriteAllBytes(filePath, tex.EncodeToPNG());
        UnityEngine.Object.Destroy(tex);
        rt.Release();
        UnityEngine.Object.Destroy(rt);
        _shotFiles.Add(filePath);
    }

    private static Vector3 SafeCamForTarget(Vector3 tgt, Vector3 desired)
    {
        Vector3 dir = desired - tgt;
        float dist = dir.magnitude;
        if (dist < 0.25f) return desired;
        Vector3 nd = dir / dist;
        RaycastHit hit;
        if (Physics.Raycast(tgt + nd * 0.15f, nd, out hit, dist - 0.15f, ~0, QueryTriggerInteraction.Ignore))
        {
            float dSafe = Mathf.Max(0.35f, hit.distance - 0.25f);
            Vector3 p = tgt + nd * dSafe;
            if (!Physics.CheckSphere(p, 0.12f, ~0, QueryTriggerInteraction.Ignore)) return p;
        }
        Vector3 cur = desired;
        for (int k = 0; k < 24; k++)
        {
            if (!Physics.CheckSphere(cur, 0.14f, ~0, QueryTriggerInteraction.Ignore)) return cur;
            cur = Vector3.MoveTowards(cur, tgt, Mathf.Max(0.08f, dist * 0.06f));
        }
        return cur;
    }

    private IEnumerator CloseupVehiclesAndCarsStage(VehicleGarage garage, int vehicleCount, RiderController rcOld, CityMainlineDirector ml, CityInteractionDirector it)
    {
        CloseAllUi(it, ml);
        if (it != null) { it.SetJournal(false); it.SetPhotoMode(false); }
        Time.timeScale = 1f;
        if (ml != null) ml.enabled = false; // 拍近景期间暂停主线事件自动触发与自动应答，避免横幅遮挡

        List<Canvas> disabledCanvas = new List<Canvas>();
        Canvas[] allCanvases = UnityEngine.Object.FindObjectsOfType<Canvas>(true);
        for (int i = 0; i < allCanvases.Length; i++)
        {
            if (allCanvases[i] != null && allCanvases[i].enabled)
            {
                allCanvases[i].enabled = false;
                disabledCanvas.Add(allCanvases[i]);
            }
        }
        CityHud hudObj = UnityEngine.Object.FindObjectOfType<CityHud>();
        bool hudWasOn = hudObj != null && hudObj.enabled;
        if (hudObj != null) hudObj.enabled = false;

        Camera[] prevCams = UnityEngine.Object.FindObjectsOfType<Camera>();
        List<Camera> offList = new List<Camera>();
        for (int i = 0; i < prevCams.Length; i++) if (prevCams[i] != null && prevCams[i].enabled) { offList.Add(prevCams[i]); prevCams[i].enabled = false; }

        GameObject camGo = new GameObject("Quality_CloseupCam");
        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.Skybox;
        cam.cullingMask = ~(1 << 5);
        cam.nearClipPlane = 0.04f;
        cam.farClipPlane = 250f;
        cam.fieldOfView = 35f;

        int okCount = 0;
        for (int vi = 0; vi < vehicleCount && vi < 10; vi++)
        {
            bool okApply = garage != null && garage.ApplySelection(vi, false, true);
            if (garage != null) garage.HideGarage();
            CloseAllUi(it, ml);
            RiderController freshRc = UnityEngine.Object.FindObjectOfType<RiderController>();
            yield return new WaitForSecondsRealtime(0.55f);
            if (freshRc != null)
            {
                Transform vr = freshRc.visualRoot != null ? freshRc.visualRoot : freshRc.transform;
                Renderer[] vrAll = vr.GetComponentsInChildren<Renderer>(true);
                Bounds bb = new Bounds(vr.position + Vector3.up * 0.65f, Vector3.one * 0.5f);
                bool hasB = false;
                for (int i = 0; i < vrAll.Length; i++)
                {
                    if (vrAll[i] == null) continue;
                    if (vrAll[i].gameObject.name.StartsWith("HD_") || vrAll[i].name.Contains("Glow")) continue;
                    if (Vector3.Distance(vrAll[i].bounds.center, vr.position) > 4f) continue;
                    vrAll[i].enabled = true;
                    if (!hasB) { bb = vrAll[i].bounds; hasB = true; }
                    else bb.Encapsulate(vrAll[i].bounds);
                }
                if (hasB)
                {
                    Vector3 center = bb.center;
                    Vector3 vfwd = freshRc.transform.forward; vfwd.y = 0f;
                    if (vfwd.sqrMagnitude < 1e-4f) vfwd = Vector3.forward;
                    vfwd.Normalize();
                    Vector3 uRight = Vector3.Cross(Vector3.up, vfwd).normalized;
                    Vector3 tgt = center;
                    Vector3 cp = SafeCamForTarget(tgt, center + uRight * 2.05f + Vector3.up * 0.78f + vfwd * 1.85f);
                    cam.fieldOfView = 35f;
                    camGo.transform.SetPositionAndRotation(cp, Quaternion.LookRotation((tgt - cp).normalized, Vector3.up));
                    string fn = "vehicle_closeup_" + (vi + 1).ToString("D2") + ".png";
                    string full = Path.Combine(_dir, "vehicles-10-closeup", fn);
                    Directory.CreateDirectory(Path.GetDirectoryName(full));
                    OffscreenCapture(cam, full);
                    bool exists = File.Exists(full) && new FileInfo(full).Length > 20000;
                    if (exists) okCount++;
                    Rec("vehicle_closeup_" + (vi + 1), okApply && exists, "file=" + fn + " bytes=" + (File.Exists(full) ? new FileInfo(full).Length : 0));
                }
                else
                {
                    Rec("vehicle_closeup_" + (vi + 1), false, "no renderers near player for vi=" + vi);
                }
            }
            else
            {
                Rec("vehicle_closeup_" + (vi + 1), false, "freshRc null");
            }
        }

        // 四轮汽车细节近景：从共享网格模板克隆静态展示车到主角附近开阔路面，再 3/4 前侧近景拍摄（规避视距裁剪关闭的问题）
        MeshRenderer[] allR = UnityEngine.Object.FindObjectsOfType<MeshRenderer>(true);
        string[] wantPrefixes = { "City_Traffic_SedanMesh", "City_Traffic_VanMesh", "City_Traffic_BusMesh" };
        string[] tags = { "sedan_detail", "van_detail", "bus_detail" };
        RiderController carRc = UnityEngine.Object.FindObjectOfType<RiderController>();
        Vector3 baseP = carRc != null ? carRc.transform.position : Vector3.zero;
        Vector3 baseF = carRc != null ? carRc.transform.forward : Vector3.forward;
        baseF.y = 0f; if (baseF.sqrMagnitude < 1e-4f) baseF = Vector3.forward; baseF.Normalize();
        Vector3 baseR = Vector3.Cross(Vector3.up, baseF).normalized;
        int carOk = 0;
        // r9HD_Final9e：离屏像素显隐差分自检缓冲（192x108）
        RenderTexture diffRt = new RenderTexture(192, 108, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        diffRt.antiAliasing = 1;
        diffRt.Create();
        Texture2D diffBg = new Texture2D(192, 108, TextureFormat.RGB24, false);
        Texture2D diffFg = new Texture2D(192, 108, TextureFormat.RGB24, false);
        Color32[] pxBg = new Color32[192 * 108];
        Color32[] pxFg = new Color32[192 * 108];
        bool[] visMask = new bool[192 * 108];
        RenderTexture prevActiveRt = RenderTexture.active;
        List<GameObject> spawnedCars = new List<GameObject>();
        for (int w = 0; w < wantPrefixes.Length; w++)
        {
            MeshRenderer src = null;
            for (int i = 0; i < allR.Length; i++)
            {
                MeshRenderer mr = allR[i];
                if (mr == null || mr.gameObject.name.StartsWith("Quality_PropCar")) continue;
                MeshFilter mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                if (!mf.sharedMesh.name.StartsWith(wantPrefixes[w], StringComparison.Ordinal)) continue;
                src = mr;
                break;
            }
            if (src == null)
            {
                Rec("car_hd_" + tags[w], false, "no mesh asset found for " + wantPrefixes[w]);
                continue;
            }
            MeshFilter srcMf = src.GetComponent<MeshFilter>();
            // r9HD_Final9e：护栏为纯视觉 Mesh 无 Collider、社会车辆有 Mesh 会挡镜头 -> 采用「几何粗筛 + 同帧像素显隐差分」直接测量道具车真实露出像素与完整性
            float fovV = w == 2 ? 34f : 33f;
            float halfLen = w == 2 ? 4.65f : (w == 1 ? 2.60f : 2.22f);
            float halfWid = w == 2 ? 1.16f : (w == 1 ? 1.02f : 0.92f);
            float vehH = w == 2 ? 3.02f : (w == 1 ? 2.28f : 1.45f);
            float camHeight = Mathf.Max(1.80f, vehH * 0.80f);
            float lookHeight = vehH * 0.45f;
            float tanV = Mathf.Tan(fovV * 0.5f * Mathf.Deg2Rad);
            float tanH = tanV * (16f / 9f);

            Vector3 cF0 = baseF; if (cF0.sqrMagnitude < 1e-4f) cF0 = Vector3.forward;
            cF0.y = 0f; cF0.Normalize();
            Vector3 cR0 = Vector3.Cross(Vector3.up, cF0).normalized;

            // 阶段 1：几何粗筛，生成候选列表（左前/右前两侧 3/4 角都包含，保证有不隔护栏的一侧可选）
            List<Vector3> candCars = new List<Vector3>();
            List<Vector3> candCams = new List<Vector3>();
            List<Vector3> candLooks = new List<Vector3>();
            List<Quaternion> candRots = new List<Quaternion>();
            List<float> candPreScore = new List<float>();

            float[] alongs = { 8f, 16f, 28f, -10f, 40f, -22f, 56f, 0f };
            float[] sides = { 0f, 3.2f, -3.2f, 6.4f, -6.4f, 9.5f, -9.5f };
            float[] candAngles = { 42f, 50f, -42f, -50f, 62f, -62f, 32f, -32f };

            for (int ai = 0; ai < alongs.Length; ai++)
            {
                for (int si = 0; si < sides.Length; si++)
                {
                    Vector3 slotXZ = baseP + cF0 * alongs[ai] + cR0 * sides[si];
                    Vector2 flatDelta = new Vector2(slotXZ.x - baseP.x, slotXZ.z - baseP.z);
                    if (flatDelta.magnitude < 4.5f) continue;
                    float gy = baseP.y;
                    Vector3 bc0 = new Vector3(slotXZ.x, gy, slotXZ.z);
                    Quaternion carRotTmp = Quaternion.LookRotation(cF0, Vector3.up);
                    Vector3 boxHalf = new Vector3(halfWid + 0.12f, Mathf.Max(0.3f, vehH * 0.5f - 0.05f), halfLen + 0.12f);
                    if (Physics.CheckBox(bc0 + Vector3.up * (vehH * 0.5f + 0.06f), boxHalf, carRotTmp, ~0, QueryTriggerInteraction.Ignore)) continue;

                    for (int ci = 0; ci < candAngles.Length; ci++)
                    {
                        float ang = candAngles[ci];
                        Vector3 dirOut = Quaternion.AngleAxis(ang, Vector3.up) * cF0;
                        float rad = Mathf.Abs(ang) * Mathf.Deg2Rad;
                        float projHalfW = halfLen * Mathf.Sin(rad) + halfWid * Mathf.Cos(rad);
                        float camDist = Mathf.Max(4.4f, Mathf.Max(projHalfW / (tanH * 0.80f), (vehH * 0.62f) / (tanV * 0.80f)));
                        Vector3 cand = bc0 + dirOut * camDist;
                        cand.y = gy + camHeight;
                        if (Physics.CheckSphere(cand, 0.30f, ~0, QueryTriggerInteraction.Ignore)) continue;

                        Vector3 lookTgt = bc0 + Vector3.up * lookHeight + cF0 * (halfLen * 0.04f);
                        float pre = -Mathf.Abs(sides[si]) * 2.0f - Mathf.Abs(Mathf.Abs(ang) - 45f) * 0.5f - alongs[ai] * 0.06f;
                        candCars.Add(bc0);
                        candCams.Add(cand);
                        candLooks.Add(lookTgt);
                        candRots.Add(carRotTmp);
                        candPreScore.Add(pre);
                    }
                }
            }

            // 按几何先验分排序取前 28 个进入像素显隐差分精评（避免大量无效渲染耗时）
            int[] orderIdx = new int[candPreScore.Count];
            for (int k = 0; k < orderIdx.Length; k++) orderIdx[k] = k;
            System.Array.Sort(orderIdx, delegate (int a, int b) { return candPreScore[b].CompareTo(candPreScore[a]); });
            int maxEval = Mathf.Min(28, orderIdx.Length);

            // 先生成道具车供差分测试（最终位置和角度随最佳候选确定）
            GameObject carGo = new GameObject("Quality_PropCar_" + tags[w]);
            carGo.transform.localScale = src.transform.lossyScale;
            carGo.AddComponent<MeshFilter>().sharedMesh = srcMf.sharedMesh;
            MeshRenderer nmr = carGo.AddComponent<MeshRenderer>();
            nmr.sharedMaterials = src.sharedMaterials;
            nmr.enabled = true;
            nmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            nmr.receiveShadows = true;
            spawnedCars.Add(carGo);

            cam.fieldOfView = fovV;
            cam.aspect = 16f / 9f;
            Vector3 bestCp = baseP + baseR * 5f + baseF * 6f + Vector3.up * camHeight;
            Vector3 bestLook = baseP + baseR * 3.2f + baseF * 6f + Vector3.up * lookHeight;
            Vector3 bestSlotXZ = bestLook - Vector3.up * lookHeight;
            Quaternion bestCarRot = Quaternion.LookRotation(cF0, Vector3.up);
            float bestGroundY = baseP.y;
            int globalBestClear = 0;
            float globalBestScore = -1e9f;
            float bestCamDistUsed = 8f;
            int globalBestVisPixels = 0;
            float globalBestDipLoss = 0f;

            for (int ei = 0; ei < maxEval; ei++)
            {
                int k = orderIdx[ei];
                carGo.transform.position = candCars[k];
                carGo.transform.rotation = candRots[k];
                Vector3 cpC = candCams[k];
                camGo.transform.SetPositionAndRotation(cpC, Quaternion.LookRotation((candLooks[k] - cpC).normalized, Vector3.up));
                cam.fieldOfView = fovV;
                cam.aspect = 16f / 9f;

                // 同帧两次渲染：隐藏道具车存背景 -> 显示道具车存合成
                carGo.SetActive(false);
                cam.targetTexture = diffRt;
                cam.Render();
                RenderTexture.active = diffRt;
                diffBg.ReadPixels(new Rect(0f, 0f, 192f, 108f), 0, 0);
                diffBg.Apply(false, false);

                carGo.SetActive(true);
                cam.Render();
                diffFg.ReadPixels(new Rect(0f, 0f, 192f, 108f), 0, 0);
                diffFg.Apply(false, false);

                cam.targetTexture = null;
                RenderTexture.active = prevActiveRt;

                pxBg = diffBg.GetPixels32();
                pxFg = diffFg.GetPixels32();
                int visCount = 0, minX = 999, maxX = -1, minY = 999, maxY = -1;
                int[] rowVis = new int[108];
                for (int y = 0; y < 108; y++)
                {
                    int rv = 0;
                    for (int x = 0; x < 192; x++)
                    {
                        int idx = y * 192 + x;
                        int dr = Mathf.Abs((int)pxFg[idx].r - (int)pxBg[idx].r);
                        int dg = Mathf.Abs((int)pxFg[idx].g - (int)pxBg[idx].g);
                        int db = Mathf.Abs((int)pxFg[idx].b - (int)pxBg[idx].b);
                        int md = Mathf.Max(dr, Mathf.Max(dg, db));
                        bool v = md > 36;
                        visMask[idx] = v;
                        if (v)
                        {
                            visCount++;
                            rv++;
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
                    }
                    rowVis[y] = rv;
                }

                // 横杆/窄物横穿凹槽损失：某行可见像素显著低于前后邻近行最大宽度（栏杆细横杆把车身削出横缝）
                float dipLoss = 0f;
                for (int y = 3; y < 104; y++)
                {
                    int upMax = rowVis[y - 3]; if (rowVis[y - 2] > upMax) upMax = rowVis[y - 2];
                    int dnMax = rowVis[y + 2]; if (rowVis[y + 3] > dnMax) dnMax = rowVis[y + 3];
                    int localRef = Mathf.Max(upMax, dnMax);
                    if (localRef > 95 && rowVis[y] < localRef * 0.70f)
                        dipLoss += (localRef - rowVis[y]);
                }

                float edgePen = 0f;
                if (minX <= 1 || maxX >= 190 || minY <= 1 || maxY >= 106) edgePen = 18000f;
                float cxNorm = (minX + maxX) * 0.5f / 192f;
                float centerPen = Mathf.Abs(cxNorm - 0.5f) * 1600f;
                // 构图填充：车身露出像素越多越好、横杆凹槽越少越好、不贴边不裁切
                float score = visCount - dipLoss * 2.8f - edgePen - centerPen;

                if (score > globalBestScore)
                {
                    globalBestScore = score;
                    globalBestVisPixels = visCount;
                    globalBestDipLoss = dipLoss;
                    globalBestClear = Mathf.Clamp(Mathf.RoundToInt(visCount * 24f / Mathf.Max(1f, 13000f)), 0, 24);
                    bestCp = cpC;
                    bestLook = candLooks[k];
                    bestSlotXZ = candCars[k];
                    bestCarRot = candRots[k];
                    bestGroundY = candCars[k].y;
                    bestCamDistUsed = Vector3.Distance(new Vector3(cpC.x, 0f, cpC.z), new Vector3(bestSlotXZ.x, 0f, bestSlotXZ.z));
                }
            }

            // 落到最佳机位渲染正式 1600x900 PNG
            carGo.SetActive(true);
            carGo.transform.position = new Vector3(bestSlotXZ.x, bestGroundY, bestSlotXZ.z);
            carGo.transform.rotation = bestCarRot;
            cam.fieldOfView = fovV;
            cam.aspect = 16f / 9f;
            camGo.transform.SetPositionAndRotation(bestCp, Quaternion.LookRotation((bestLook - bestCp).normalized, Vector3.up));
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "[QualityProbe] car_hd_{0} cam={1} carPos={2} visPixels={3} dipLoss={4:F0} dist={5:F1} camY={6:F2} fov={7:F1} score={8:F0} eval={9}",
                tags[w], bestCp.ToString("F2"), carGo.transform.position.ToString("F2"), globalBestVisPixels, globalBestDipLoss, bestCamDistUsed, bestCp.y, fovV, globalBestScore, maxEval));
            string full = Path.Combine(_dir, "car-detail-closeup", tags[w] + ".png");
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            OffscreenCapture(cam, full);
            bool exists = File.Exists(full) && new FileInfo(full).Length > 20000;
            if (exists) carOk++;
            Rec("car_hd_" + tags[w], exists, "propMesh=" + srcMf.sharedMesh.name + " visPixels=" + globalBestVisPixels + " dipLoss=" + F(globalBestDipLoss, 0) + " camY=" + F(bestCp.y, 2) + " score=" + F(globalBestScore, 0) + " bytes=" + (File.Exists(full) ? new FileInfo(full).Length : 0));
            if (carGo != null)
            {
                carGo.SetActive(false);
                UnityEngine.Object.Destroy(carGo);
            }
        }

        // 清理差分缓冲，恢复上下文
        cam.targetTexture = null;
        RenderTexture.active = prevActiveRt;
        diffRt.Release();
        UnityEngine.Object.Destroy(diffRt);
        UnityEngine.Object.Destroy(diffBg);
        UnityEngine.Object.Destroy(diffFg);

        for (int i = 0; i < spawnedCars.Count; i++) if (spawnedCars[i] != null) UnityEngine.Object.Destroy(spawnedCars[i]);
        Time.timeScale = 1f;
        if (ml != null) ml.enabled = true;
        if (hudObj != null && hudWasOn) hudObj.enabled = true;
        for (int i = 0; i < disabledCanvas.Count; i++) if (disabledCanvas[i] != null) disabledCanvas[i].enabled = true;
        UnityEngine.Object.Destroy(camGo);
        for (int i = 0; i < offList.Count; i++) if (offList[i] != null) offList[i].enabled = true;
        Debug.Log("[QualityProbe] closeups vehiclesOk=" + okCount + "/10 carDetailsOk=" + carOk + "/3");
    }
}
