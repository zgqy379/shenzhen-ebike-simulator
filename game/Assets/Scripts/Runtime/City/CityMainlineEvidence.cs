// P0 主线货不对板修复 · Windows 包内实跑取证驱动（2026-12-22）
// 启动方式：打包出的 exe 不带 -city（模拟真实双击用户进主菜单），设环境变量 SZDQ_MAINLINE_EVIDENCE=<输出目录> 或参数 -mainline-evidence=<目录>。
// 流程严格走玩家真实路径：主菜单 → GameMenuController.StartCity()（按钮 MenuSelect(0) 的同一方法）→ City 主线规则、
// 碰撞防穿墙、推行段零输入不自走、骑行 4km/h、R04 物理进段触发、事件选择/罚款/超时/欠费、W01 雨天湿滑与雨粒、
// 店铺换电、自然池调度（非手动注入）真实触发、7 结局逐一走生产 MarkFinished 结算与结算卡实拍。
// 所有收工测试写到独立临时 best 文件，不动用户真实存档；结束后清理临时文件并恢复 timeScale。
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.RulesCore;
using UnityEngine;

[Serializable]
public class CityMainlineEvidenceCheck
{
    public string name;
    public bool ok;
    public string detail;
}

[Serializable]
public class CityMainlineEvidenceFile
{
    public bool pass;
    public string generatedAt;
    public string unityVersion;
    public string configSource;
    public string configStatus;
    public string weatherAudio;
    public int staticBoxColliders;
    public float wallDriveTowardM;
    public float pushIdleSpeedKmh;
    public float pushThrottleSpeedKmh;
    public int organicPoolEvents;
    public int organicDistinctEvents;
    public List<string> organicEventIds = new List<string>();
    public List<CityMainlineEvidenceCheck> checks = new List<CityMainlineEvidenceCheck>();
    public List<string> shots = new List<string>();
    public List<string> endingResults = new List<string>();
}

public sealed class CityMainlineEvidence : MonoBehaviour
{
    private string _dir;
    private readonly CityMainlineEvidenceFile _ev = new CityMainlineEvidenceFile();
    private bool _pass = true;
    private bool _done;
    private float _startWall;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        string dir = Environment.GetEnvironmentVariable("SZDQ_MAINLINE_EVIDENCE");
        if (string.IsNullOrEmpty(dir))
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith("-mainline-evidence=", StringComparison.OrdinalIgnoreCase))
                {
                    dir = args[i].Substring("-mainline-evidence=".Length).Trim('"');
                    break;
                }
            }
        }
        if (string.IsNullOrEmpty(dir)) return;

        GameObject go = new GameObject("__CityMainlineEvidence");
        DontDestroyOnLoad(go);
        CityMainlineEvidence ev = go.AddComponent<CityMainlineEvidence>();
        ev._dir = dir;
    }

    private void Start()
    {
        _startWall = Time.realtimeSinceStartup;
        Directory.CreateDirectory(_dir);
        StartCoroutine(RunAll());
    }

    private void Update()
    {
        if (_done) return;
        if (Time.realtimeSinceStartup - _startWall > 300f)
        {
            _pass = false;
            Check("watchdog", false, "300s global timeout");
            FinishAndQuit();
        }
    }

    private void Check(string name, bool ok, string detail)
    {
        _ev.checks.Add(new CityMainlineEvidenceCheck { name = name, ok = ok, detail = detail ?? string.Empty });
        if (!ok) _pass = false;
        Debug.Log("[CityMainlineEv] " + (ok ? "PASS " : "FAIL ") + name + " | " + detail);
    }

    // 纯截图（不新增 Check 项，保持官方 35 项 Check 口径严格不变）：用于其余 5 个结局生产结算卡补充大图取证。
    private IEnumerator ShotPlain(string fileName)
    {
        string path = Path.Combine(_dir, fileName);
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(path);
        float t = 0f;
        while (t < 6f)
        {
            yield return new WaitForSecondsRealtime(0.25f);
            t += 0.25f;
            if (File.Exists(path) && new FileInfo(path).Length > 20000) break;
        }
        Debug.Log("[CityMainlineEvidence] ShotPlain saved " + fileName + " exists=" + File.Exists(path));
    }

    private IEnumerator Shot(string fileName, string label)
    {
        string path = Path.Combine(_dir, fileName);
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(path);
        float t = 0f;
        long len = 0;
        while (t < 6f)
        {
            yield return new WaitForSecondsRealtime(0.25f);
            t += 0.25f;
            if (File.Exists(path))
            {
                len = new FileInfo(path).Length;
                if (len > 20000) break;
            }
        }
        bool headerOk = false;
        try
        {
            byte[] head = new byte[8];
            using (FileStream fs = File.OpenRead(path)) { int n = fs.Read(head, 0, 8); headerOk = n == 8 && head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47; }
        }
        catch { }
        bool ok = len > 40000 && headerOk;
        if (ok) _ev.shots.Add(fileName);
        Check("shot." + fileName, ok, label + " bytes=" + len + " pngHeader=" + headerOk);
    }

    private IEnumerator RunAll()
    {
        _ev.generatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        _ev.unityVersion = Application.unityVersion;

        // ---- 0. 确认从真实主菜单启动（不带 -city） ----
        yield return new WaitForSecondsRealtime(1.0f);
        GameMenuController gm = GameMenuController.Instance;
        Check("entry.mainMenuShownWithoutDashCity", gm != null && gm.MainVisible && CityModeDirector.Instance == null,
            "gm=" + (gm != null) + " mainVisible=" + (gm != null && gm.MainVisible));
        yield return Shot("01-主菜单.png", "默认主菜单");
        if (gm == null) { FinishAndQuit(); yield break; }

        // 打开设置页验证许可署名在游戏内可见，再关闭
        gm.OpenSettingsPanel();
        yield return new WaitForSecondsRealtime(0.5f);
        Check("compliance.settingsPanelOpen", gm.SubPanelOpen && gm.PanelName == "Settings", "panel=" + gm.PanelName + " summary=" + gm.PanelSummary);
        yield return Shot("02-设置页许可与署名.png", "设置页含 Antony/Stability/OSM/字体署名与包内许可路径");
        gm.ClosePanel();
        yield return new WaitForSecondsRealtime(0.3f);

        // ---- 1. 走玩家「开始骑行」同一入口 StartCity() ----
        gm.StartCity();
        float waitT = 0f;
        CityModeDirector city = null;
        RiderController rider = null;
        CityInteractionDirector it = null;
        CityMainlineDirector ml = null;
        while (waitT < 30f)
        {
            yield return new WaitForSecondsRealtime(0.2f);
            waitT += 0.2f;
            city = CityModeDirector.Instance;
            if (city != null && city.Active && city.Mainline != null && city.Mainline.ConfigLoaded)
            {
                rider = FindObjectOfType<RiderController>();
                it = city.Interaction;
                ml = city.Mainline;
                break;
            }
        }
        yield return new WaitForSecondsRealtime(0.8f);
        bool entered = city != null && city.Active && ml != null && ml.ConfigLoaded && it != null && rider != null;
        Check("mainline.StartCityEnteredCityWithRules", entered, "city=" + (city != null) + " mainline=" + (ml != null) + " cfg=" + (ml != null ? ml.ConfigStatus : "null"));
        if (!entered) { FinishAndQuit(); yield break; }

        _ev.configSource = ml.ConfigSourceMode;
        _ev.configStatus = ml.ConfigStatus;
        // 包内非 Editor 运行只读 ConfigBundle（没有磁盘兜底），验证打包包内配置完整
        Check("mainline.configLoadedFromBuildBundleOnly", ml.ConfigSourceMode.StartsWith("bundle", StringComparison.Ordinal)
            && ml.Content.DeclaredEventCount >= 58 && ml.Content.Events.Count == ml.Content.DeclaredEventCount && ml.Content.Zones.Count == 6 && ml.Content.Endings.Endings.Count == 7,
            "src=" + ml.ConfigSourceMode + " " + ml.ConfigStatus);

        // 正常玩家初始无探针屏蔽：由正常 Update 驱动遭遇规则
        Check("mainline.defaultPlayerModeNotSuppressed", !ml.SuppressEncounterTriggers && ml.AutoEventsEnabled, "suppress=" + ml.SuppressEncounterTriggers + " auto=" + ml.AutoEventsEnabled);
        Check("mainline.startOnBikeLaneZone15AndBatteryStart", rider.sectionLimitKmh <= 15.01f && rider.EffectiveMaxSpeedKmh <= 15.1f && Mathf.Abs(rider.BatteryPercent - ml.Content.Tuning.BatteryStartPercent) < 0.5f,
            "zoneLimit=" + rider.sectionLimitKmh + " effMax=" + rider.EffectiveMaxSpeedKmh.ToString("0.0") + " battery=" + rider.BatteryPercent.ToString("0.0"));
        yield return Shot("03-城市主线开局HUD.png", "开局路段限速15/电量起步/钱包50/心态/天气HUD");

        // ---- 2. 防穿楼碰撞体与车道通畅性 ----
        _ev.staticBoxColliders = city.StaticBoxColliders;
        Check("collision.staticWorldBoxesGenerated", city.StaticBoxColliders >= 800, "staticBoxColliders=" + city.StaticBoxColliders);
        Transform colRoot = GameObject.Find("City_Colliders") != null ? GameObject.Find("City_Colliders").transform : null;
        int collidersFound = colRoot != null ? colRoot.GetComponentsInChildren<BoxCollider>(false).Length : 0;
        Check("collision.colliderComponentsActiveInScene", collidersFound == city.StaticBoxColliders && collidersFound >= 800, "activeBoxColliders=" + collidersFound);

        int laneBlocked = 0;
        int samples = 0;
        for (int i = 0; i < 240; i++)
        {
            float s = Mathf.Lerp(30f, city.Data.Total - 30f, i / 239f);
            CitySample sm = city.Data.Sample(s);
            Vector3 pt = new Vector3(sm.pos.x + sm.right.x * 5.05f, 0.55f, sm.pos.y + sm.right.y * 5.05f);
            samples++;
            Collider[] hits = Physics.OverlapSphere(pt, 0.22f);
            for (int j = 0; j < hits.Length; j++)
                if (hits[j] != null && hits[j].gameObject.name.StartsWith("StaticBox_", StringComparison.Ordinal)) { laneBlocked++; break; }
        }
        Check("collision.bikeLaneCenterClearOfStaticBoxes", laneBlocked == 0, "laneSamples=" + samples + " blockedSamples=" + laneBlocked);

        // 实车对准一面街墙冲 3 秒：不能穿过墙面内侧面
        BoxCollider wall = null;
        if (colRoot != null)
        {
            foreach (BoxCollider bc in colRoot.GetComponentsInChildren<BoxCollider>(false))
            {
                Vector3 c = bc.bounds.center;
                float roadDist = city.Data.Query(c.x, c.z).dist;
                Vector3 sz = bc.size;
                if (roadDist > 14f && roadDist < 28f && sz.x >= 4f && sz.x <= 15f && sz.z >= 6f) { wall = bc; break; }
            }
        }
        if (wall != null)
        {
            float keepS = city.RouteS;
            Vector3 wc = wall.transform.TransformPoint(wall.center);
            Vector2 toRoad = new Vector2(city.Data.Sample(city.Data.Query(wc.x, wc.z).s).pos.x - wc.x, city.Data.Sample(city.Data.Query(wc.x, wc.z).s).pos.y - wc.z);
            Vector3 inward = new Vector3(toRoad.x, 0f, toRoad.y).normalized;
            Vector3 localIn = wall.transform.InverseTransformDirection(inward);
            float halfThick = Mathf.Abs(localIn.x) * wall.size.x * 0.5f + Mathf.Abs(localIn.z) * wall.size.z * 0.5f;
            float gapToFace = 2.5f;
            Vector3 spawnPos = new Vector3(wc.x, rider.transform.position.y, wc.z) + inward * (halfThick + gapToFace);
            Quaternion faceWallRot = Quaternion.LookRotation(-inward, Vector3.up);

            ml.CorridorClampEnabled = false;
            ml.SetSuppressForTest(true, false);
            rider.Teleport(spawnPos, faceWallRot);
            yield return new WaitForSecondsRealtime(0.2f);
            rider.SetAutoDrive(true, 1f, 0f, 0f);
            yield return new WaitForSecondsRealtime(3.0f);
            rider.SetAutoDrive(false, 0f, 0f, 0f);
            float movedToward = Vector3.Dot(rider.transform.position - spawnPos, -inward);
            _ev.wallDriveTowardM = movedToward;
            Check("collision.cannotDriveThroughWall", movedToward < gapToFace + 0.75f, "towardWallM=" + movedToward.ToString("0.00") + " allowedMax=" + (gapToFace + 0.75f).ToString("0.00") + " (不穿墙则停在墙前)");
            city.TeleportToS(keepS);
            rider.SetAutoDrive(false, 0f, 0f, 0f);
            ml.CorridorClampEnabled = true;
        }
        else
        {
            Check("collision.foundTestWall", false, "no suitable street wall found");
        }

        // ---- 3. 严管推行段：零输入不自走、按住推车约 4 km/h、高速进段触发 R04 ----
        // 先在 C3 25 km/h 区用 City 循迹 AutoPilot 沿弯道加速冲入 C4 推行段（真实转向循迹，不直撞弯外墙）
        ml.SetSuppressForTest(false, false); // 关闭随机池噪声，但允许进段 R04 与违规触发（循迹在车道内不会违规）
        city.TeleportToS(3775f);
        yield return new WaitForSecondsRealtime(0.2f);
        city.SetAutoPilot(true);
        bool r04Triggered = false;
        float tR04 = 0f;
        var trace = new List<string>();
        while (tR04 < 12f)
        {
            yield return new WaitForSecondsRealtime(0.25f);
            tR04 += 0.25f;
            if (trace.Count < 48 && (trace.Count == 0 || tR04 - float.Parse(trace[trace.Count - 1].Split('s')[0], CultureInfo.InvariantCulture) >= 0.99f))
                trace.Add(tR04.ToString("0.00", CultureInfo.InvariantCulture) + "s:s=" + city.RouteS.ToString("0") + ",v=" + rider.SpeedKmh.ToString("0.0") + ",z=" + (ml.Session.CurrentZone != null ? ml.Session.CurrentZone.Id : "?") + ",act=" + ml.Session.ActiveEventId);
            if (ml.Session.ChoiceModalOpen && ml.Session.ActiveEventId == "R04") { r04Triggered = true; break; }
        }
        city.SetAutoPilot(false);
        rider.SetAutoDrive(false, 0f, 0f, 0f);
        Check("push.highSpeedEntryTriggersR04Modal", r04Triggered && ml.Session.ChoiceModalOpen && ml.Session.ActiveChoiceCount >= 2,
            "triggered=" + r04Triggered + " active=" + ml.Session.ActiveEventId + " choices=" + ml.Session.ActiveChoiceCount + " routeS=" + city.RouteS.ToString("0.0")
            + " trace=[" + string.Join(" ; ", trace.ToArray()) + "]");
        ml.SetSuppressForTest(true, false);
        if (r04Triggered)
        {
            yield return new WaitForSecondsRealtime(0.3f);
            yield return Shot("04-R04禁行推行选择弹窗.png", "物理冲入严管区触发 R04 二选一弹窗");
            ml.ChooseActiveOption(1); // 下车推行
            yield return new WaitForSecondsRealtime(1.8f); // 等 R04-C2 的短暂硬直结束再测推车油门
            Check("push.R04ChoosePushClosesModal", !it.EncounterModalOpen && !M0Input.InputLocked, "modal=" + it.EncounterModalOpen + " locked=" + M0Input.InputLocked);
        }

        city.TeleportToS(3880f); // C4 推行段内
        yield return new WaitForSecondsRealtime(0.4f);
        rider.SetAutoDrive(true, 0f, 0f, 0f);
        yield return new WaitForSecondsRealtime(2.0f);
        _ev.pushIdleSpeedKmh = rider.SpeedKmh;
        Check("push.zoneActiveAndZeroInputDoesNotSelfPropel", ml.Session.CurrentZone != null && ml.Session.CurrentZone.Push && rider.IsWalkPushOnly
            && rider.SpeedKmh <= 0.05f && rider.EffectiveMaxSpeedKmh <= 4.1f,
            "zone=" + (ml.Session.CurrentZone != null ? ml.Session.CurrentZone.Id : "null") + " idleSpeedKmh=" + rider.SpeedKmh.ToString("0.000") + " effMax=" + rider.EffectiveMaxSpeedKmh.ToString("0.0"));

        rider.SetAutoDrive(true, 1f, 0f, 0f);
        yield return new WaitForSecondsRealtime(2.5f);
        _ev.pushThrottleSpeedKmh = rider.SpeedKmh;
        Check("push.holdingThrottleWalksAtPushSpeedNotMotor", rider.SpeedKmh >= 1.5f && rider.SpeedKmh <= 4.15f && rider.DriveLoad01 <= 0.001f,
            "walkSpeedKmh=" + rider.SpeedKmh.ToString("0.00") + " driveLoad=" + rider.DriveLoad01.ToString("0.00") + " effMax=" + rider.EffectiveMaxSpeedKmh.ToString("0.0"));
        rider.SetAutoDrive(false, 0f, 0f, 0f);
        yield return Shot("05-严管推行段HUD与徽标.png", "严管区下车推行徽标与限速/电机负载0");

        // ---- 4. 事件规则在 City 主线的完整闭环（R01 罚款/输入锁/解锁、欠费推车、W01 暴雨湿滑） ----
        city.TeleportToS(2000f);
        ml.SetSuppressForTest(true, false); // 接下来逐项定点测分支，防随机事件干扰断言
        yield return new WaitForSecondsRealtime(0.3f);
        ml.TriggerEvent("R01");
        yield return new WaitForSecondsRealtime(0.25f);
        Check("event.R01ModalLocksInputAndHasChoices", it.EncounterModalOpen && ml.Session.ChoiceModalOpen && ml.Session.ActiveChoiceCount == 2 && M0Input.InputLocked,
            "modal=" + it.EncounterModalOpen + " choices=" + ml.Session.ActiveChoiceCount + " inputLocked=" + M0Input.InputLocked);
        yield return Shot("06-R01无人机喊话事件弹窗.png", "R01 事件卡片、选项后果提示与超时进度条");

        int walletBefore = it.Wallet, finesBefore = it.Fines, moodBefore = it.Mood;
        ml.ChooseActiveOption(0);
        yield return new WaitForSecondsRealtime(0.25f);
        bool immediateOk = !it.EncounterModalOpen && it.Wallet == walletBefore - 50 && it.Fines == finesBefore + 1 && it.Mood == moodBefore;
        bool lockDuringStun = M0Input.InputLocked;
        // 罚款处理带约 1.5s 硬直，硬直期间锁输入与车，硬直结束后必须完全解锁
        yield return new WaitForSecondsRealtime(1.9f);
        bool unlockedAfterStun = !M0Input.InputLocked;
        Check("event.R01ChoiceAppliesFineWalletAndUnlocks", immediateOk && unlockedAfterStun,
            "wallet " + walletBefore + "→" + it.Wallet + " fines " + finesBefore + "→" + it.Fines + " mood " + moodBefore + "→" + it.Mood
            + " stunLock=" + lockDuringStun + " unlockedAfterStun=" + unlockedAfterStun);

        // 欠费推车：钱包设为 20 后触发 R01 罚 50 → 钱包 -30 <0 → 物理只能推车
        it.SetRunStatsForTest(20, 70, 80f, 0, 0);
        ml.TriggerEvent("R01");
        ml.ChooseActiveOption(1); // 加速逃离也是 -50 罚款
        yield return new WaitForSecondsRealtime(0.25f);
        rider.SetAutoDrive(true, 1f, 0f, 0f);
        yield return new WaitForSecondsRealtime(2.5f);
        float debtSpeed = rider.SpeedKmh;
        rider.SetAutoDrive(false, 0f, 0f, 0f);
        Check("event.walletNegativeForcesPushAndClearsFinesForLaterCases", it.Wallet < 0 && rider.walletDebtPush && debtSpeed <= 4.2f,
            "wallet=" + it.Wallet + " debtPush=" + rider.walletDebtPush + " throttleSpeedKmh=" + debtSpeed.ToString("0.00"));

        // 天气 W01 → 真实暴雨湿滑 ×1.4 + 雨粒子
        it.SetRunStatsForTest(50, 74, 60f, 0, 0);
        ml.TriggerEvent("W01");
        yield return new WaitForSecondsRealtime(1.6f);
        string rainInfo = ml.RainDebugInfo();
        int rainCount = 0;
        int ci = rainInfo.IndexOf("count=");
        if (ci >= 0) int.TryParse(rainInfo.Substring(ci + 6).Split(',')[0], out rainCount);
        _ev.weatherAudio = rainInfo;
        Check("event.W01StormWetness14AndRainParticles", ml.Session.CurrentWeatherId == "storm" && Mathf.Abs(rider.EffectiveWetnessFactor - 1.4f) < 0.01f
            && it.HudWeather.Contains("暴雨") && rainCount > 50 && rider.BrakeDecelMps2Dry / rider.EffectiveWetnessFactor > 0f
            && Mathf.Abs(rider.maxSpeedKmh - 25f) < 0.01f,
            "weather=" + ml.Session.CurrentWeatherId + " effectiveWetness=" + rider.EffectiveWetnessFactor.ToString("0.00")
            + " baseVehicleWetnessPreserved=" + rider.wetnessFactor.ToString("0.00") + " baseVehicleMaxKmh=" + rider.maxSpeedKmh.ToString("0.00")
            + " hudWeather=" + it.HudWeather + " rainInfo=" + rainInfo);
        yield return Shot("07-W01暴雨湿滑雨粒与HUD天气.png", "W01 突降暴雨后的雨粒、雾效与雨天 HUD");
        ml.SetWeatherForTest("clear");
        yield return new WaitForSecondsRealtime(0.5f);
        Check("event.weatherClearsBackToDry", ml.Session.CurrentWeatherId == "clear" && Mathf.Abs(rider.EffectiveWetnessFactor - 1f) < 0.01f,
            "weather=" + ml.Session.CurrentWeatherId + " effectiveWetness=" + rider.EffectiveWetnessFactor.ToString("0.00"));

        // ---- 5. 店铺换电（付费回满）与弹窗 ----
        city.TeleportToS(it.Shops[0].S - 1f);
        yield return new WaitForSecondsRealtime(0.3f);
        bool shopOpened = it.OpenShopById(it.Shops[0].id);
        rider.SetBatteryPercent(30f);
        int wBeforeSwap = it.Wallet;
        bool swapOk = it.ChooseBatterySwap();
        yield return new WaitForSecondsRealtime(0.3f);
        Check("shop.paidBatterySwapRestores100AndDeductsWallet", shopOpened && swapOk && Mathf.Abs(rider.BatteryPercent - 100f) < 0.1f
            && it.Wallet == wBeforeSwap - ml.SwapCostYuan && it.BatterySwaps == 1,
            "opened=" + shopOpened + " wallet " + wBeforeSwap + "→" + it.Wallet + " battery=" + rider.BatteryPercent.ToString("0") + " swaps=" + it.BatterySwaps);
        yield return Shot("08-店铺弹窗含换电行.png", "店铺弹窗中的换电柜（B 键 / 点击）商品与离开");
        it.CancelShop();
        yield return new WaitForSecondsRealtime(0.2f);

        // ---- 6. 自然池调度在真实帧循环 + AutoPilot 行驶下自发触发（非手动 TriggerEvent） ----
        city.TeleportToS(1700f);
        ml.SetSuppressForTest(false, true);
        it.SetRunStatsForTest(50, 75, 100f, 0, 0);
        int poolBefore = ml.Session.EventsFromPool;
        city.SetAutoPilot(true);
        Time.timeScale = 4f;
        float orgStartWall = Time.realtimeSinceStartup;
        HashSet<string> orgIds = new HashSet<string>();
        while (Time.realtimeSinceStartup - orgStartWall < 45f)
        {
            yield return new WaitForSecondsRealtime(0.12f);
            if (ml.Session.ChoiceModalOpen)
            {
                string eid = ml.Session.ActiveEventId;
                int pick = 0;
                if (ml.Content.DefaultChoice.TryGetValue(eid, out int d) && d >= 0 && d < ml.Session.ActiveChoiceCount) pick = d;
                ml.ChooseActiveOption(pick);
            }
            if (ml.Session.EventsFromPool - poolBefore >= 4) break;
            // 自动作答选择后若没有立刻回答，让它多跑
        }
        // 额外记录 PresentedLog 中 pool- 来源事件 ID
        orgIds.Clear();
        foreach (string line in ml.Session.PresentedLog)
        {
            int at = line.IndexOf("@pool-", StringComparison.Ordinal);
            if (at > 0) orgIds.Add(line.Substring(0, at));
        }
        Time.timeScale = 1f;
        city.SetAutoPilot(false);
        _ev.organicPoolEvents = ml.Session.EventsFromPool;
        _ev.organicDistinctEvents = orgIds.Count;
        _ev.organicEventIds.AddRange(orgIds);
        Check("organic.schedulerPresentsEventsDuringRealRiding", _ev.organicPoolEvents >= 4 && orgIds.Count >= 3,
            "poolTotal=" + _ev.organicPoolEvents + " distinctPoolIds=" + orgIds.Count + " autoOffRoute=" + city.OffRouteSamples + "/" + city.RouteSamples);
        ml.SetSuppressForTest(true, false);

        // 6b. 生态碰撞真实性：先验证循迹走非机动车道段未误撞车流/行人，再实车贴近活动车辆证明碰撞会被检出并拦停
        int carCount0 = ml.TrafficCollisions;
        int pedCount0 = ml.PedestrianCollisions;
        Vector3 carPos;
        bool hasCar = ml.TryGetFirstActiveVehiclePosition(out carPos);
        Check("ecology.noFalseCarCollisionDuringBikeLaneCruise", carCount0 == 0 && pedCount0 == 0 && hasCar,
            "bike-lane cruise trafficHits=" + carCount0 + " pedHits=" + pedCount0 + " activeCarsFound=" + hasCar);
        if (hasCar)
        {
            ml.ResetDynamicCollisionCooldownForTest();
            ml.SetSuppressForTest(true, false);
            rider.Teleport(new Vector3(carPos.x + 0.4f, rider.transform.position.y, carPos.z + 0.4f), Quaternion.identity);
            rider.SetAutoDrive(false, 0f, 0f, 0f);
            yield return new WaitForSecondsRealtime(0.5f);
            Check("ecology.physicalOverlapWithVisibleCarDetected", ml.TrafficCollisions > carCount0,
                "trafficCollisions " + carCount0 + "→" + ml.TrafficCollisions + " crashes=" + it.Crashes);
            it.SetRunStatsForTest(50, 74, 100f, 0, 0);
        }

        // ---- 7. 七个结局逐一走生产 MarkFinished 结算 ----
        string tmpSave = Path.Combine(_dir, "tmp_case_best.json");
        var endingCases = new List<string[]> // id, wallet, mood, batteryStr, finesStr, crashesStr
        {
            new[] { "no-ride", "50", "70", "80", "0", "3" },
            new[] { "fines", "50", "60", "80", "2", "0" },
            new[] { "push-home", "50", "60", "0", "0", "0" },
            new[] { "rough", "50", "20", "80", "0", "0" },
            new[] { "midnight-snack", "50", "75", "80", "0", "0" }, // 先加「夜宵局」见闻
            new[] { "decent", "50", "75", "80", "0", "0" },
            new[] { "ordinary", "50", "55", "80", "0", "0" }
        };

        bool allEndingsOk = true;
        for (int i = 0; i < endingCases.Count; i++)
        {
            string[] ec = endingCases[i];
            it.ResetForTest(tmpSave);
            // 对夜宵局单独注入合法见闻（与 P02 分支的 chronicle 字符串完全一致）
            if (ec[0] == "midnight-snack") it.AddChronicle("夜宵局");
            it.SetRunStatsForTest(int.Parse(ec[1]), int.Parse(ec[2]), float.Parse(ec[3], CultureInfo.InvariantCulture), int.Parse(ec[4]), int.Parse(ec[5]));
            // 让时钟停在默认 18:20（满足 ≤19:30 准点条件）
            city.TeleportToS(120f);
            yield return new WaitForSecondsRealtime(0.12f); // 让 CityModeDirector 同步 RouteS/ClockSec 后再结算，保证卡片里程与进度一致
            it.SetRunStatsForTest(int.Parse(ec[1]), int.Parse(ec[2]), float.Parse(ec[3], CultureInfo.InvariantCulture), int.Parse(ec[4]), int.Parse(ec[5]));
            it.MarkFinished();
            yield return new WaitForSecondsRealtime(0.05f);

            EndingRuleSetCore rules = ml.Content.Endings;
            string expectedTitle = rules.Get(ec[0]) != null ? rules.Get(ec[0]).Title : "";
            bool ok = it.RideComplete && it.FinishEndingId == ec[0] && it.FinishEndingTitle == expectedTitle
                && !string.IsNullOrEmpty(it.FinishEndingSub) && it.FinishEndingSub.IndexOf('{') < 0 && it.FinishEndingTitle != "普通的一天";
            _ev.endingResults.Add(ec[0] + "=>" + it.FinishEndingId + "/" + it.FinishEndingTitle + " sub=" + it.FinishEndingSub);
            if (!ok) allEndingsOk = false;

            // r8 取证增强：为其余 5 个结局各补拍 1 张真实生产 MarkFinished 结算卡（原有 09/10 截图与全部 Check 判据一字不动）。
            if (ec[0] != "fines" && ec[0] != "decent")
            {
                yield return ShotPlain("ending-" + ec[0] + "-结算卡.png");
            }
            if (ec[0] == "fines")
            {
                // 负钱包 + 罚款2 的真实 MarkFinished 回归：钱包必须先被两次罚款打成 -50
                it.ResetForTest(tmpSave);
                it.SetRunStatsForTest(50, 60, 80f, 0, 0);
                ml.TriggerEvent("R01"); ml.ChooseActiveOption(0);
                ml.TriggerEvent("R01"); ml.ChooseActiveOption(0);
                it.MarkFinished();
                yield return new WaitForSecondsRealtime(0.05f);
                bool negOk = it.Wallet < 0 && it.Fines == 2 && it.FinishEndingId == "fines";
                _ev.endingResults.Add("fines-neg-wallet=>wallet=" + it.Wallet + " id=" + it.FinishEndingId);
                if (!negOk) allEndingsOk = false;
                if (ec[0] == "fines") yield return Shot("09-结局罚款单结算卡.png", "罚款≥2（含钱包负）真实 MarkFinished 结算卡");
            }
            if (ec[0] == "decent")
            {
                yield return Shot("10-结局体面的一天结算卡.png", "准点无罚心态达标真实结局结算卡");
            }
        }
        Check("endings.allSevenThroughProductionMarkFinished", allEndingsOk, string.Join(" | ", _ev.endingResults.ToArray()));
        Check("endings.saveCodeRoundTripWithRealEnding", CheckSaveCodeRoundTrip(it, tmpSave), "codePrefix=" + it.SaveCode.Substring(0, Mathf.Min(12, it.SaveCode.Length)));

        if (File.Exists(tmpSave)) { try { File.Delete(tmpSave); } catch { } }
        FinishAndQuit();
    }

    private bool CheckSaveCodeRoundTrip(CityInteractionDirector it, string tmpSave)
    {
        it.ResetForTest(tmpSave);
        it.AddChronicle("测试见闻X");
        it.MarkFinished();
        string code = it.SaveCode;
        it.ResetForTest(tmpSave);
        string err;
        bool ok = it.ImportSaveCode(code, out err) && it.Chronicle.Count >= 1;
        // 重置干净收工卡展示体面结局
        it.ResetForTest(tmpSave);
        it.SetRunStatsForTest(50, 75, 80f, 0, 0);
        it.MarkFinished();
        return ok;
    }

    private void FinishAndQuit()
    {
        if (_done) return;
        _done = true;
        Time.timeScale = 1f;
        _ev.pass = _pass && _ev.checks.Count > 0;
        string json = JsonUtility.ToJson(_ev, true).Replace("\r\n", "\n").Replace("\r", "\n");
        File.WriteAllText(Path.Combine(_dir, "mainline-evidence.json"), json, new UTF8Encoding(false));
        Debug.Log("[CityMainlineEv] DONE pass=" + _ev.pass + " checks=" + _ev.checks.Count + " shots=" + _ev.shots.Count);
        Application.Quit(_ev.pass ? 0 : 1);
    }
}
