using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using SZDQ.RulesCore;

[Serializable]
public sealed class ShopGoods
{
    public string tier;
    public string item;
    public int cost;
    public int status;
    public int clock;
}

[Serializable]
public sealed class ShopDef
{
    public string id;
    public string name;
    public string side;
    public float frac;
    public float S;
    public ShopGoods[] goods;
}

public sealed class ShopChoiceResult
{
    public bool Ok;
    public bool Bought;
    public string Id = "";
    public string Item = "";
    public string Reason = "";
    public int Cost;
    public int StatusGain;
    public int ClockGain;
    public string Toast = "";
}

[Serializable]
public sealed class P9BestFile
{
    public string[] chronicle;
    public string bestEnding;
    public string bestTime;
    public int bestTimeSec;
    public int runs;
}

[Serializable]
public sealed class P9SavePayload
{
    public int v;
    public string[] c;
    public string e;
    public string t;
    public int ts;
    public int r;
}

/// <summary>
/// P9 城市交互总控（Windows 同步 Web `sim.js` `SHOP_SPOTS` + `city_main.js` + `main.js` 存档码）：
///   - 7 家店铺外摆与购买（2–3 档商品，钱包 50 / 心态 74 / 耽误分钟数）；E 进店、1–4 选择、Esc 离开；
///   - 拍照模式（P 开关，冻结驾驶，鼠标拖动 / A D 环绕、W S 缩放、Enter 快门，输出到 persistentDataPath/CityPhotos）；
///   - 见闻录（Tab/J）与 SZDQ1 存档码导入导出（校验算法与 Web 逐位一致）；
///   - 到达终点自动收工结算并写入本地最佳记录；同时挂 3D 仪表、7 个店铺外摆、街景行人和 HUD。
/// 探针通过公开方法与只读状态核对，不绕过交互逻辑。
/// </summary>
[DefaultExecutionOrder(175)]
public sealed class CityInteractionDirector : MonoBehaviour
{
    public const string ProbeEnv = "SZDQ_P9_PROBE";
    public const string TourEnv = "SZDQ_CITY_P9_TOUR";
    public const string DefaultSaveName = "city_best_p9.json";

    public static CityInteractionDirector Instance { get; private set; }
    public static bool IsP9TourActive { get; private set; }

    public bool Initialized { get; private set; }
    public ShopDef[] Shops { get; private set; }
    public ShopDef PromptShop { get; private set; }
    public ShopDef ActiveShop { get; private set; }
    public bool ShopOpen { get; private set; }
    public bool JournalOpen { get; private set; }
    public bool PhotoMode { get; private set; }
    public bool RideComplete { get; private set; }
    public bool IsCapturingPhoto { get; private set; }

    public int Wallet { get; private set; } = 50;
    public int Mood { get; private set; } = 74;
    public int Purchased { get; private set; }
    public int PurchasedMinutes { get; private set; }
    public int PhotoCount { get; private set; }
    public float ClockSec { get; private set; } = 18 * 3600 + 20 * 60;
    public float LastToastAt { get; private set; } = -99f;
    public int LastToastKind { get; private set; }
    public string LastToast { get; private set; } = "";
    public string LastPhotoPath { get; private set; } = "";
    public string LastPhotoError { get; private set; } = "";
    public string LastImportMessage { get; private set; } = "";
    public string SavePath { get; private set; } = "";
    public string HudWeather
    {
        get { return CityMainlineDirector.Instance != null ? CityMainlineDirector.Instance.HudWeatherLabel : "晴 · 24°C"; }
    }
    public string FinishEndingTitle { get; private set; } = "";
    public string FinishEndingId { get; private set; } = "";
    public string FinishEndingSub { get; private set; } = "";
    public int Fines { get; private set; }
    public int Crashes { get; private set; }
    public int BatterySwaps { get; private set; }
    public bool EncounterModalOpen { get; private set; }
    public string FinishSummary
    {
        get
        {
            if (!RideComplete) return "";
            return string.Format(CultureInfo.InvariantCulture,
                "里程 {0} km · 心态 {1} · 花费 ¥{2} · 见闻 {3} · 照片 {4}",
                _city != null ? (Mathf.Clamp(_city.RouteS, 0f, _city.Data.Total) / 1000f).ToString("0.0", CultureInfo.InvariantCulture) : "7.8",
                Mood, 50 - Wallet, _chronicle.Count, PhotoCount);
        }
    }

    public int ChronicleCount { get { return _chronicle.Count; } }
    public IList<string> Chronicle { get { return _chronicle; } }

    // r9 深圳城中村/通勤地道见闻路书：18 条原创生活观察词条（每条 ≤45 字），按路线里程自然解锁。
    private static readonly string[] UrbanLoreCatalog = new string[]
    {
        "白石洲东坊的肠粉摊凌晨五点生火，米浆抽屉一拉开整条巷子都是白汽。",
        "车公庙天桥下换乘的人流像涨潮，穿西装的人把电动车钥匙挂在工牌绳上。",
        "华强北档口下午三点开始理货，纸箱堆成墙，拖车喇叭按得比导航还急。",
        "隆江猪脚饭的卤汁要滚够一下午，司机进店只喊一句‘肥瘦拼，加酸菜’。",
        "城中村握手楼之间的电线像五线谱，晾衣绳上的衬衫总比天气预报晚半天干。",
        "深南大道辅路的蓝牌限速牌被树荫切得斑驳，非机动车道窄得只够一辆电鸡侧身。",
        "电动车换电柜绿灯一亮，两块电池‘咔哒’一声就把晚高峰的焦虑续上了。",
        "大冲的榕树气根垂到一楼招牌上，凉茶铺老板说下火要喝癍痧不能加糖。",
        "白石洲旧改围挡上的喷绘换了一茬又一茬，猪脚饭的味道倒是从没变过。",
        "暴雨前的城中村先闻到的是下水道返上来的潮气，阿叔收衣服比雷达还准。",
        "砂锅粥摊的炭炉在骑楼底下排开，虾蟹一下锅，白粥咕嘟声盖过了车流声。",
        "科技园写字楼的玻璃幕墙把夕阳折进巷子，外卖箱反光条一闪一闪像信号灯。",
        "潮汕粿条汤要配芹菜粒和南姜麸，老食客进门不用开口老板就端上来了。",
        "深圳湾的晚风翻过红树林吹进白石洲，骑到这段路骑行服后背终于凉下来。",
        "士多店冰柜门上贴着‘扫码自取’，门口两台旧电风扇摇头吹了一整个夏天。",
        "电动车新国标绿牌在雨里洗得发亮，车牌上的水珠顺着防盗螺丝往下滚。",
        "糖水铺的杨枝甘露装在透明塑料碗里，西米露在路灯底下晃得像碎金子。",
        "导航终点跳到‘家’那一秒，楼下的卷闸门哗啦一声，今晚终于收工了。"
    };

    private readonly bool[] _urbanLoreUnlocked = new bool[18];
    public int UrbanLoreCatalogCount { get { return UrbanLoreCatalog.Length; } }
    public int UnlockedUrbanLoreCount
    {
        get { int n = 0; for (int i = 0; i < _urbanLoreUnlocked.Length; i++) if (_urbanLoreUnlocked[i]) n++; return n; }
    }
    public int UrbanLoreTargetCount { get { return UrbanLoreCatalog.Length; } }

    public static int UrbanLoreThresholdFor(int idx)
    {
        // 180m 起约每 420m 一条，第 17 条落在 ~6900m，最晚 ~7480m 内全部可解锁（7.77km 全长内）
        return 180 + idx * 420;
    }

    public string GetUrbanLoreAt(int idx)
    {
        if (idx < 0 || idx >= UrbanLoreCatalog.Length) return "";
        return UrbanLoreCatalog[idx];
    }

    public bool IsUrbanLoreUnlocked(int idx)
    {
        if (idx < 0 || idx >= _urbanLoreUnlocked.Length) return false;
        return _urbanLoreUnlocked[idx];
    }

    /// <summary>按当前路线里程解锁对应见闻词条（去重，同步进 Chronicle 与 SZDQ1 存档码）。返回本次新增数。</summary>
    public int UnlockUrbanLoreUpToRouteS(float routeS)
    {
        int added = 0;
        for (int i = 0; i < UrbanLoreCatalog.Length; i++)
        {
            if (_urbanLoreUnlocked[i]) continue;
            if (routeS + 0.01f < UrbanLoreThresholdFor(i)) continue;
            _urbanLoreUnlocked[i] = true;
            string txt = UrbanLoreCatalog[i];
            if (!_chronicle.Contains(txt))
            {
                _chronicle.Add(txt);
                if (_chronicle.Count > 200) _chronicle.RemoveAt(0);
            }
            added++;
        }
        if (added > 0)
        {
            Debug.Log("[UrbanLore] 路线里程自然解锁见闻 +" + added + " 当前累计=" + UnlockedUrbanLoreCount + "/" + UrbanLoreCatalog.Length
                + " routeS=" + routeS.ToString("0.0"));
        }
        return added;
    }

    public void ClearUrbanLoreFlags()
    {
        for (int i = 0; i < _urbanLoreUnlocked.Length; i++) _urbanLoreUnlocked[i] = false;
    }
    public int VisitedCount { get { return _visited.Count; } }
    public int StallCount { get; private set; }
    public CityDashboard Dashboard { get; private set; }
    public CityStreetLife StreetLife { get; private set; }
    public ChaseCamera CameraRig { get { return _chase; } }
    public bool IsModalOpen { get { return ShopOpen || JournalOpen || PhotoMode || EncounterModalOpen; } }
    public float PhotoAz { get; private set; }
    public float PhotoEl { get; private set; } = 0.30f;
    public float PhotoDist { get; private set; } = 5.2f;
    public float PhotoFlashUntil { get; private set; } = -99f;

    public string SaveCode
    {
        get
        {
            if (_saveCodeDirty) RefreshSaveCode();
            return _saveCode;
        }
    }
    public string LastPayloadJson { get; private set; } = "";

    private CityModeDirector _city;
    private RiderController _rider;
    private Camera _camera;
    private ChaseCamera _chase;
    private CityHud _hud;
    private readonly List<string> _chronicle = new List<string>();
    private readonly HashSet<string> _visited = new HashSet<string>();
    private string _saveCode = "";
    private bool _saveCodeDirty = true;
    private string _bestEnding = "";
    private string _bestTime = "";
    private int _bestTimeSec;
    private int _bestRuns;
    private string _photoPrevView = ChaseCamera.ModeChase;
    private float _eventClockExtraSec;
    private float _stunUntil;
    private string _tourDir = "";
    private string _photoCapturePath = "";
    private bool _tourStarted;

    public void Init(CityModeDirector city, RiderController rider)
    {
        _city = city;
        _rider = rider;
        Instance = this;
        _camera = Camera.main;
        if (_camera != null) _chase = _camera.GetComponent<ChaseCamera>();
        if (_chase == null) _chase = FindObjectOfType<ChaseCamera>();

        Shops = BuildShops(city);
        bool tour = Environment.GetEnvironmentVariable(TourEnv) == "1";
        IsP9TourActive = tour;
        bool probe = Environment.GetEnvironmentVariable(ProbeEnv) == "1";
        if (probe)
            SavePath = Path.Combine(Path.GetTempPath(), "szdq_p9_probe_best.json");
        else if (tour)
            SavePath = Path.Combine(Application.persistentDataPath, "city_p9_tour_save.json");
        else
            SavePath = Path.Combine(Application.persistentDataPath, DefaultSaveName);

        BuildShopStalls();
        Dashboard = CityDashboard.Create(rider != null ? rider.transform : null);
        StreetLife = gameObject.AddComponent<CityStreetLife>();
        StreetLife.Init(city, rider);
        _hud = gameObject.AddComponent<CityHud>();
        LoadBest();
        UpdateClock();
        Initialized = true;
        Debug.Log("[CityP9] interaction ready shops=" + Shops.Length + " stalls=" + StallCount
            + " dashboard=" + (Dashboard != null && Dashboard.RendererVisible) + " save=" + SavePath + " tour=" + tour);
        if (tour && !_tourStarted)
        {
            _tourStarted = true;
            StartCoroutine(TourRoutine());
        }
    }

    public void ResetForTest(string savePath)
    {
        SavePath = savePath ?? Path.Combine(Path.GetTempPath(), "szdq_p9_probe_best.json");
        if (!string.IsNullOrEmpty(SavePath) && File.Exists(SavePath))
        {
            try { File.Delete(SavePath); } catch { /* ignore */ }
        }
        Wallet = 50; Mood = 74; Purchased = 0; PurchasedMinutes = 0; PhotoCount = 0;
        _visited.Clear(); _chronicle.Clear(); ClearUrbanLoreFlags();
        _bestEnding = ""; _bestTime = ""; _bestTimeSec = 0; _bestRuns = 0;
        RideComplete = false; FinishEndingTitle = "";
        FinishEndingId = ""; FinishEndingSub = "";
        Fines = 0; Crashes = 0; BatterySwaps = 0; _eventClockExtraSec = 0f; _stunUntil = 0f;
        EncounterModalOpen = false;
        PhotoMode = false; ShopOpen = false; JournalOpen = false; IsCapturingPhoto = false;
        ActiveShop = null; PromptShop = null; LastPhotoPath = ""; LastPhotoError = "";
        LastImportMessage = ""; LastToast = ""; LastToastAt = -99f; PhotoFlashUntil = -99f;
        _saveCode = ""; _saveCodeDirty = true;
        if (_rider != null) _rider.SetBatteryPercent(100f);
        if (_rider != null && _rider.visualRoot != null) _rider.visualRoot.gameObject.SetActive(true);
        if (_chase != null) { _chase.enabled = true; _chase.SetCameraMode(ChaseCamera.ModeChase, 0f); }
        M0Input.InputLocked = false;
        UpdateClock();
        Debug.Log("[CityP9] reset for test save=" + SavePath);
    }

    private static ShopDef[] BuildShops(CityModeDirector city)
    {
        // 位置与 Web sim.js SHOP_SPOTS 同口径：Web 800 m 路线 z 映射到 (42 - z)/800 的全程比例。
        ShopDef[] list =
        {
            MakeShop("sugar", "老街糖水铺", "L", 0.0800f, new[]
            {
                G("小吃", "芝麻糊", 5, 6, 4), G("饮料", "杨枝甘露", 8, 8, 5)
            }),
            MakeShop("tea", "手打柠檬茶", "L", 0.2175f, new[]
            {
                G("饮料", "手打柠檬茶", 6, 6, 4), G("小吃", "鸡蛋仔", 7, 7, 5)
            }),
            MakeShop("ball", "潮汕牛肉丸", "R", 0.3625f, new[]
            {
                G("小吃", "牛肉丸汤", 10, 8, 6), G("主食", "湿炒牛河", 16, 12, 10)
            }),
            MakeShop("rice", "隆江猪脚饭", "L", 0.5050f, new[]
            {
                G("主食", "隆江猪脚饭", 15, 12, 10), G("小吃", "卤蛋", 3, 3, 2)
            }),
            MakeShop("noodle", "肠粉王", "L", 0.6500f, new[]
            {
                G("小吃", "鸡蛋肠粉", 8, 7, 5), G("主食", "牛肉肠粉", 12, 10, 7), G("饮料", "豆浆", 3, 4, 2)
            }),
            MakeShop("conv", "24H 便利店", "R", 0.7975f, new[]
            {
                G("饮料", "热豆浆", 4, 5, 3), G("小吃", "茶叶蛋", 3, 4, 2)
            }),
            MakeShop("bbq", "不夜城烧烤", "L", 0.9325f, new[]
            {
                G("小吃", "烤肠", 6, 6, 4), G("主食", "炒粉", 12, 10, 8), G("饮料", "冰可乐", 4, 4, 2)
            }),
        };
        float start = CityModeDirector.StartS;
        float span = city != null && city.Data != null ? Mathf.Max(1f, city.Data.Total - start) : 7733.7f;
        for (int i = 0; i < list.Length; i++)
            list[i].S = start + list[i].frac * span;
        return list;
    }

    private static ShopGoods G(string tier, string item, int cost, int status, int clock)
    {
        return new ShopGoods { tier = tier, item = item, cost = cost, status = status, clock = clock };
    }

    private static ShopDef MakeShop(string id, string name, string side, float frac, ShopGoods[] goods)
    {
        return new ShopDef { id = id, name = name, side = side, frac = frac, goods = goods };
    }

    public static string FormatClock(float sec)
    {
        int total = ((Mathf.RoundToInt(sec) % 86400) + 86400) % 86400;
        return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", total / 3600, (total % 3600) / 60);
    }

    public string CalloutText
    {
        get
        {
            if (PromptShop != null) return "按 E 进店 · " + PromptShop.name;
            return "";
        }
    }

    public string ShopSideLabel(ShopDef s)
    {
        return s != null && s.side == "L" ? "路左侧 · 街边小店" : "路右侧 · 街边小店";
    }

    private void UpdateClock()
    {
        float progress = _city != null ? Mathf.Clamp01(_city.Progress01) : 0f;
        ClockSec = 18 * 3600 + 20 * 60 + progress * 55 * 60 + PurchasedMinutes * 60 + _eventClockExtraSec;
        ClockSec = Mathf.Clamp(ClockSec, 0f, 86399f);
    }

    // ------------------------------------------------------------
    // 主循环
    // ------------------------------------------------------------

    private void Update()
    {
        if (!Initialized) return;
        if (_city != null && _city.Data != null && !RideComplete)
            UnlockUrbanLoreUpToRouteS(_city.RouteS);
        float dt = Time.deltaTime;
        float udt = Time.unscaledDeltaTime;
        UpdateClock();

        // 任何界面（含遭遇选择弹窗与摔车硬直）打开都冻结驾驶输入；关闭后恢复。
        bool paused = GameMenuController.IsCityPaused;
        bool inStun = Time.time < _stunUntil;
        M0Input.InputLocked = paused || PhotoMode || ShopOpen || JournalOpen || EncounterModalOpen || inStun;
        if (paused) return;

        if (EncounterModalOpen)
        {
            // 阅读遭遇选项时把车停稳，绝不让车一边盲滑一边让玩家限时答题
            if (_rider != null) _rider.FreezeMotion();
        }

        if (!IsModalOpen)
        {
            UpdatePrompt();
            if (PromptShop != null && M0Input.InteractPressed)
            {
                OpenNearbyShop();
            }
            else if (M0Input.InteractPressed == false && M0Input.PhotoTogglePressed)
            {
                SetPhotoMode(true);
            }
            else if (M0Input.JournalPressed)
            {
                SetJournal(true);
            }
        }
        else if (ShopOpen)
        {
            int n = ActiveShop != null ? ActiveShop.goods.Length + 1 : 1;
            for (int i = 1; i <= n && i <= 4; i++)
            {
                if (M0Input.NumberPressed(i)) { ChooseShop(i - 1); break; }
            }
            if (ShopOpen && M0Input.BatterySwapPressed) ChooseBatterySwap();
            if (ShopOpen && M0Input.CancelPressed) CancelShop();
        }
        else if (JournalOpen)
        {
            if (M0Input.JournalPressed || M0Input.CancelPressed) SetJournal(false);
        }
        else if (PhotoMode)
        {
            UpdatePhotoInput(dt, udt);
        }

        // 到达终点自动收工（自动巡航或手动骑到终点都算）。
        if (!RideComplete && _city != null && _city.Data != null
            && (_city.FinishedReached || _city.RouteS >= _city.Data.Total - 6f))
        {
            MarkFinished();
        }

        if (Dashboard != null && _rider != null)
        {
            float battery = _rider.BatteryPercent;
            bool fp = _chase != null && _chase.ViewMode == ChaseCamera.ModeFirst && !PhotoMode && !itModalsBlockDash();
            Dashboard.SetVisible3D(fp);
            Dashboard.DrawDisplay(_rider.SpeedKmh, battery, Mathf.RoundToInt(ClockSec), battery <= 20f);
        }
    }

    private bool itModalsBlockDash()
    {
        return ShopOpen || EncounterModalOpen || JournalOpen || RideComplete;
    }

    private void LateUpdate()
    {
        if (!PhotoMode) return;
        ApplyPhotoCamera(false, Time.unscaledDeltaTime);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        M0Input.InputLocked = false;
        IsP9TourActive = false;
    }

    private void UpdatePrompt()
    {
        if (RideComplete || _rider == null || _city == null || _city.Data == null)
        {
            PromptShop = null;
            return;
        }
        if (_rider.SpeedKmh > 14f)
        {
            PromptShop = null;
            return;
        }
        PromptShop = FindNearbyShop();
    }

    public ShopDef FindNearbyShop(bool ignoreVisited = false)
    {
        if (Shops == null || _city == null) return null;
        ShopDef best = null;
        float bestD = 16f;
        for (int i = 0; i < Shops.Length; i++)
        {
            ShopDef s = Shops[i];
            if (!ignoreVisited && _visited.Contains(s.id)) continue;
            float d = Mathf.Abs(_city.RouteS - s.S);
            if (d <= bestD) { bestD = d; best = s; }
        }
        return best;
    }

    public bool IsVisited(string id)
    {
        return !string.IsNullOrEmpty(id) && _visited.Contains(id);
    }

    public int CheapestOptionIndex(ShopDef shop)
    {
        if (shop == null || shop.goods == null || shop.goods.Length == 0) return -1;
        int idx = 0;
        for (int i = 1; i < shop.goods.Length; i++)
            if (shop.goods[i].cost < shop.goods[idx].cost) idx = i;
        return idx;
    }

    // ------------------------------------------------------------
    // 店铺互动
    // ------------------------------------------------------------

    public bool OpenNearbyShop()
    {
        if (RideComplete || ShopOpen || JournalOpen || PhotoMode || EncounterModalOpen) return false;
        if (PromptShop == null) PromptShop = FindNearbyShop();
        ShopDef s = PromptShop;
        if (s == null || _visited.Contains(s.id)) return false;
        ActiveShop = s;
        ShopOpen = true;
        PromptShop = s;
        if (_rider != null) _rider.FreezeMotion();
        M0Input.InputLocked = true;
        return true;
    }

    public bool OpenShopById(string id)
    {
        if (Shops == null) return false;
        for (int i = 0; i < Shops.Length; i++)
        {
            if (Shops[i].id == id)
            {
                PromptShop = Shops[i];
                return OpenNearbyShop();
            }
        }
        return false;
    }

    public void CancelShop()
    {
        if (!ShopOpen) return;
        ShopOpen = false;
        ActiveShop = null;
        PromptShop = FindNearbyShop();
        M0Input.InputLocked = false;
    }

    public ShopChoiceResult ChooseShop(int optionIndex)
    {
        ShopChoiceResult res = new ShopChoiceResult();
        if (!ShopOpen || ActiveShop == null)
        {
            res.Reason = "not-open";
            return res;
        }
        ShopDef s = ActiveShop;
        ShopGoods[] goods = s.goods ?? new ShopGoods[0];
        res.Id = s.id;
        ShopOpen = false;
        ActiveShop = null;

        if (optionIndex < 0 || optionIndex >= goods.Length)
        {
            res.Ok = true; res.Bought = false; res.Reason = "leave";
            res.Toast = "在「" + s.name + "」看了看，没买。";
            ShowToast(res.Toast, 0);
            PromptShop = FindNearbyShop();
            M0Input.InputLocked = false;
            return res;
        }

        ShopGoods g = goods[optionIndex];
        if (Wallet < g.cost)
        {
            res.Ok = false; res.Bought = false; res.Reason = "no-money";
            res.Item = g.item; res.Cost = g.cost;
            res.Toast = "钱包只剩 " + Wallet + " 元，买不起" + g.item + "。";
            ShowToast(res.Toast, 2);
            PromptShop = FindNearbyShop();
            M0Input.InputLocked = false;
            return res;
        }

        Wallet -= g.cost;
        Mood = Mathf.Min(100, Mood + g.status);
        PurchasedMinutes += g.clock;
        Purchased++;
        _visited.Add(s.id);
        AddChronicle("在「" + s.name + "」买了" + g.item + "（¥" + g.cost + "）");
        res.Ok = true; res.Bought = true; res.Item = g.item; res.Cost = g.cost;
        res.StatusGain = g.status; res.ClockGain = g.clock;
        res.Toast = "在「" + s.name + "」买了一份" + g.item + "（¥" + g.cost + "）。心态 +" + g.status + "，耽误 " + g.clock + " 分钟。";
        ShowToast(res.Toast, 1);
        PersistBest();
        UpdateClock();
        PromptShop = FindNearbyShop();
        M0Input.InputLocked = false;
        return res;
    }

    public void ShowToast(string text, int kind = 0)
    {
        LastToast = text ?? "";
        LastToastKind = kind;
        LastToastAt = Time.unscaledTime;
    }

    // ------------------------------------------------------------
    // 拍照模式
    // ------------------------------------------------------------

    public bool SetPhotoMode(bool on)
    {
        if (on)
        {
            if (PhotoMode || ShopOpen || JournalOpen || RideComplete || EncounterModalOpen) return false;
            PromptShop = null;
            _photoPrevView = _chase != null ? _chase.ViewMode : ChaseCamera.ModeChase;
            PhotoMode = true;
            PhotoEl = 0.30f;
            PhotoDist = 5.2f;
            float yawRad = _rider != null ? _rider.transform.eulerAngles.y * Mathf.Deg2Rad : 0f;
            PhotoAz = yawRad + Mathf.PI - 0.65f;
            if (_rider != null) _rider.FreezeMotion();
            if (_chase != null) _chase.enabled = false;
            M0Input.InputLocked = true;
            ApplyPhotoCamera(true, 0.016f);
            ShowToast("拍照模式 · 冻结骑行", 0);
            return true;
        }
        if (!PhotoMode) return false;
        PhotoMode = false;
        IsCapturingPhoto = false;
        M0Input.InputLocked = ShopOpen || JournalOpen;
        if (_chase != null)
        {
            _chase.enabled = true;
            _chase.SetCameraMode(string.IsNullOrEmpty(_photoPrevView) ? ChaseCamera.ModeChase : _photoPrevView, 0f);
        }
        return true;
    }

    public void OrbitPhoto(float dx, float dy)
    {
        PhotoAz -= dx * 0.006f;
        PhotoEl = Mathf.Clamp(PhotoEl + dy * 0.004f, 0.06f, 1.15f);
    }

    public void ZoomPhoto(float delta)
    {
        PhotoDist = Mathf.Clamp(PhotoDist + delta, 2.2f, 11f);
    }

    private void UpdatePhotoInput(float dt, float udt)
    {
        if (M0Input.PhotoTogglePressed || M0Input.CancelPressed)
        {
            SetPhotoMode(false);
            return;
        }
        if (M0Input.ConfirmPressed) CapturePhoto();
        float orbit = M0Input.RawPhotoOrbit;
        if (Mathf.Abs(orbit) > 0.01f) OrbitPhoto(orbit * 260f * udt, 0f);
        float zoom = M0Input.RawPhotoZoom;
        if (Mathf.Abs(zoom) > 0.01f) ZoomPhoto(-zoom * 3.2f * udt);
        Vector2 md;
        if (M0Input.RawMouseDrag(out md)) OrbitPhoto(md.x * 9f, -md.y * 6f);
    }

    private void ApplyPhotoCamera(bool snap, float dt)
    {
        if (_rider == null) return;
        Camera cam = _camera != null ? _camera : Camera.main;
        if (cam == null) return;
        Vector3 center = _rider.transform.position + Vector3.up * 1.12f;
        float ce = Mathf.Cos(PhotoEl), se = Mathf.Sin(PhotoEl);
        Vector3 desired = center + new Vector3(Mathf.Sin(PhotoAz) * ce * PhotoDist, se * PhotoDist, Mathf.Cos(PhotoAz) * ce * PhotoDist);
        if (desired.y < 0.38f) desired.y = 0.38f;
        if (snap)
        {
            cam.transform.position = desired;
            cam.transform.rotation = Quaternion.LookRotation(center - desired, Vector3.up);
            cam.fieldOfView = 48f;
        }
        else
        {
            float d = Mathf.Max(0.001f, dt);
            cam.transform.position = Vector3.Lerp(cam.transform.position, desired, 1f - Mathf.Exp(-12f * d));
            cam.transform.rotation = Quaternion.Slerp(cam.transform.rotation, Quaternion.LookRotation(center - cam.transform.position, Vector3.up), 1f - Mathf.Exp(-14f * d));
            cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, 48f, 1f - Mathf.Exp(-6f * d));
        }
    }

    public string CapturePhoto()
    {
        if (!PhotoMode || IsCapturingPhoto) return "";
        string dir = Path.Combine(Application.persistentDataPath, "CityPhotos");
        try { Directory.CreateDirectory(dir); }
        catch (Exception e) { LastPhotoError = e.Message; return ""; }
        PhotoCount++;
        string path = Path.Combine(dir, string.Format(CultureInfo.InvariantCulture, "szdq-city-photo-{0:00}.png", PhotoCount));
        LastPhotoPath = path;
        LastPhotoError = "";
        onPhotoCountChanged();
        StartCoroutine(CapturePhotoRoutine(path));
        return path;
    }

    private void onPhotoCountChanged()
    {
        if (PhotoCount == 1) AddChronicle("在回家路上拍了第一张照片");
        ShowToast("已拍照 · 第 " + PhotoCount + " 张", 1);
        PhotoFlashUntil = Time.unscaledTime + 0.16f;
    }

    private IEnumerator CapturePhotoRoutine(string path)
    {
        IsCapturingPhoto = true;
        _photoCapturePath = path;
        yield return new WaitForEndOfFrame();
        bool requested = false;
        try
        {
            ScreenCapture.CaptureScreenshot(path);
            requested = true;
        }
        catch (Exception e)
        {
            LastPhotoError = e.Message;
        }
        // 隐藏 HUD 的几帧里等截图落盘（ScreenCapture 是异步写文件）。
        yield return new WaitForSecondsRealtime(0.28f);
        IsCapturingPhoto = false;
        if (requested && !File.Exists(path)) LastPhotoError = "screenshot not written yet";
    }

    // ------------------------------------------------------------
    // 见闻录 / 存档码
    // ------------------------------------------------------------

    public void SetJournal(bool on)
    {
        if (on)
        {
            if (JournalOpen || ShopOpen || EncounterModalOpen) return;
            if (PhotoMode) SetPhotoMode(false);
            JournalOpen = true;
            PromptShop = null;
            M0Input.InputLocked = true;
        }
        else
        {
            JournalOpen = false;
            M0Input.InputLocked = ShopOpen || PhotoMode;
            PromptShop = FindNearbyShop();
        }
    }

    public void AddChronicle(string item)
    {
        if (string.IsNullOrEmpty(item)) return;
        if (_chronicle.Count >= 200) return;
        if (item.Length > 60) item = item.Substring(0, 60);
        if (!_chronicle.Contains(item)) _chronicle.Add(item);
        _saveCodeDirty = true;
    }

    public void CopySaveCodeToClipboard()
    {
        string code = SaveCode;
        GUIUtility.systemCopyBuffer = code;
        ShowToast("存档码已复制", 1);
    }

    public bool ImportSaveCodeFromUi(string raw)
    {
        string err;
        bool ok = ImportSaveCode(raw, out err);
        LastImportMessage = ok ? "存档码已导入" : err;
        if (ok) ShowToast("存档码已导入", 1);
        else ShowToast(err, 2);
        return ok;
    }

    public string ExportSaveCode()
    {
        if (_saveCodeDirty) RefreshSaveCode();
        return _saveCode;
    }

    private void RefreshSaveCode()
    {
        P9SavePayload p = new P9SavePayload
        {
            v = 1,
            c = _chronicle.ToArray(),
            e = _bestEnding ?? "",
            t = _bestTime ?? "",
            ts = _bestTimeSec,
            r = _bestRuns,
        };
        string json = JsonUtility.ToJson(p);
        LastPayloadJson = json;
        string body = Base64UrlEncode(Encoding.UTF8.GetBytes(json));
        _saveCode = "SZDQ1-" + body + "." + Checksum(body);
        _saveCodeDirty = false;
    }

    public static string Checksum(string body)
    {
        uint h = 7u;
        for (int i = 0; i < body.Length; i++)
            h = unchecked(h * 31u + body[i]);
        return ToBase36(h);
    }

    private static string ToBase36(uint value)
    {
        const string digits = "0123456789abcdefghijklmnopqrstuvwxyz";
        if (value == 0u) return "0";
        StringBuilder sb = new StringBuilder();
        while (value > 0u)
        {
            sb.Insert(0, digits[(int)(value % 36u)]);
            value /= 36u;
        }
        return sb.ToString();
    }

    public static string Base64UrlEncode(byte[] bytes)
    {
        return Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    public static byte[] Base64UrlDecode(string code, out bool ok)
    {
        ok = false;
        if (code == null) return null;
        for (int i = 0; i < code.Length; i++)
        {
            char c = code[i];
            bool valid = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_';
            if (!valid) return null;
        }
        string s = code.Replace('-', '+').Replace('_', '/');
        int pad = (4 - (s.Length % 4)) % 4;
        if (pad > 0) s = s + new string('=', pad);
        try
        {
            byte[] bytes = Convert.FromBase64String(s);
            ok = true;
            return bytes;
        }
        catch
        {
            return null;
        }
    }

    public bool ImportSaveCode(string code, out string error)
    {
        error = "";
        try
        {
            string raw = (code ?? "").Trim();
            if (raw.Length > 4096) { error = "存档码过长（上限 4096 字符）"; return false; }
            if (!raw.StartsWith("SZDQ1-", StringComparison.Ordinal)) { error = "存档码格式不正确（应以 SZDQ1- 开头）"; return false; }
            int dot = raw.LastIndexOf('.');
            if (dot <= 6 || dot >= raw.Length - 1) { error = "存档码格式不正确（应以 SZDQ1- 开头）"; return false; }
            string body = raw.Substring(6, dot - 6);
            string sum = raw.Substring(dot + 1);
            if (body.Length == 0 || !string.Equals(Checksum(body), sum, StringComparison.Ordinal))
            {
                error = "存档码校验失败（可能复制不完整）";
                return false;
            }
            bool ok;
            byte[] bytes = Base64UrlDecode(body, out ok);
            if (!ok || bytes == null) { error = "存档码解析失败"; return false; }
            string json = Encoding.UTF8.GetString(bytes);
            P9SavePayload p = JsonUtility.FromJson<P9SavePayload>(json);
            if (p == null || p.v != 1 || p.c == null) { error = "存档码版本不支持"; return false; }
            if (p.c != null)
            {
                for (int i = 0; i < p.c.Length && i < 200; i++)
                {
                    string item = p.c[i];
                    if (item == null) continue;
                    item = item.Trim();
                    if (item.Length > 60) item = item.Substring(0, 60);
                    if (item.Length > 0 && !_chronicle.Contains(item) && _chronicle.Count < 200) _chronicle.Add(item);
                }
            }
            _bestRuns = Mathf.Max(_bestRuns, p.r);
            if (!string.IsNullOrEmpty(p.e) && (string.IsNullOrEmpty(_bestEnding) || p.e == "体面的一天"))
                _bestEnding = p.e.Length > 40 ? p.e.Substring(0, 40) : p.e;
            if (p.ts > 0 && (_bestTimeSec <= 0 || p.ts < _bestTimeSec))
            {
                _bestTimeSec = p.ts;
                _bestTime = string.IsNullOrEmpty(p.t) ? FormatClock(p.ts) : (p.t.Length > 8 ? p.t.Substring(0, 8) : p.t);
            }
            _saveCodeDirty = true;
            PersistBest();
            UpdateClock();
            return true;
        }
        catch (Exception)
        {
            error = "存档码解析失败";
            return false;
        }
    }

    private void LoadBest()
    {
        try
        {
            if (string.IsNullOrEmpty(SavePath) || !File.Exists(SavePath)) return;
            string json = File.ReadAllText(SavePath, Encoding.UTF8);
            P9BestFile b = JsonUtility.FromJson<P9BestFile>(json);
            if (b == null) return;
            if (b.chronicle != null)
            {
                for (int i = 0; i < b.chronicle.Length && i < 200; i++)
                {
                    string c = b.chronicle[i];
                    if (!string.IsNullOrEmpty(c) && !_chronicle.Contains(c)) _chronicle.Add(c);
                }
            }
            _bestEnding = b.bestEnding ?? "";
            _bestTime = b.bestTime ?? "";
            _bestTimeSec = b.bestTimeSec;
            _bestRuns = b.runs;
            _saveCodeDirty = true;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[CityP9] load best failed: " + e.Message);
        }
    }

    private void PersistBest()
    {
        try
        {
            if (string.IsNullOrEmpty(SavePath)) return;
            string dir = Path.GetDirectoryName(SavePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            P9BestFile b = new P9BestFile
            {
                chronicle = _chronicle.ToArray(),
                bestEnding = _bestEnding ?? "",
                bestTime = _bestTime ?? "",
                bestTimeSec = _bestTimeSec,
                runs = _bestRuns,
            };
            File.WriteAllText(SavePath, JsonUtility.ToJson(b, true), new UTF8Encoding(false));
            _saveCodeDirty = true;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[CityP9] persist best failed: " + e.Message);
        }
    }

    public void MarkFinished()
    {
        if (RideComplete) return;
        RideComplete = true;
        PromptShop = null;
        ShopOpen = false;
        ActiveShop = null;
        JournalOpen = false;
        if (PhotoMode) SetPhotoMode(false);
        UpdateClock();
        string clockLabel = FormatClock(ClockSec);
        if (_bestTimeSec <= 0 || Mathf.RoundToInt(ClockSec) < _bestTimeSec)
        {
            _bestTimeSec = Mathf.RoundToInt(ClockSec);
            _bestTime = clockLabel;
        }
        string sub;
        EndingDefCore endingDef = CityMainlineDirector.EvaluateEndingFor(this, _rider, out sub);
        FinishEndingTitle = endingDef != null ? endingDef.Title : "平凡的一天";
        FinishEndingId = endingDef != null ? endingDef.Id : "ordinary";
        FinishEndingSub = sub ?? string.Empty;
        if (string.IsNullOrEmpty(_bestEnding) || FinishEndingId == "decent") _bestEnding = FinishEndingTitle;
        _bestRuns++;
        AddChronicle("收工 · 到家了（白石洲）");
        PersistBest();
        ShowToast("到家了 · 今天收工（结局：" + FinishEndingTitle + "）", 1);
        EncounterModalOpen = false;
        M0Input.InputLocked = false;
    }

    // ------------------------------------------------------------
    // P0 主线规则接线（CityMainlineDirector 调用；CityInteractionDirector 仍是数值唯一持有者）
    // ------------------------------------------------------------

    public void SetEncounterModalOpen(bool open)
    {
        EncounterModalOpen = open;
        M0Input.InputLocked = open || ShopOpen || JournalOpen || PhotoMode || GameMenuController.IsCityPaused;
    }

    public void ApplyMainlineOutcome(MainlineOutcomeResult r)
    {
        if (r == null) return;
        Wallet += r.WalletDelta;
        Mood = Mathf.Clamp(Mood + r.StatusDelta, 0, 100);
        _eventClockExtraSec += r.TimeDeltaSec;
        Fines += r.FineDelta;
        Crashes += r.CrashDelta;
        if (r.HasBatteryChange && _rider != null) _rider.SetBatteryPercent(r.BatteryAfter);
        if (!string.IsNullOrEmpty(r.ChronicleUnlock)) AddChronicle(r.ChronicleUnlock);
        if (r.StunSeconds > 0.01f)
        {
            _stunUntil = Mathf.Max(_stunUntil, Time.time + r.StunSeconds);
            if (_rider != null) _rider.FreezeMotion();
        }
        _saveCodeDirty = true;
        // 自动事件由 CityHud.DrawAutoBanner 出一张完整两行结果卡，不再重复发 Toast 造成双条叠字；选择事件结案发 Toast 反馈
        if (!r.IsAuto)
        {
            int toastKind = r.Kind == "good" ? 1 : (r.Kind == "bad" ? 2 : 0);
            ShowToast(r.Text, toastKind);
        }
        UpdateClock();
    }

    /// <summary>物理刚体硬碰撞造成的摔车（由 RiderController.HardImpact 触发）：与事件分支摔车统一计入 Crashes。</summary>
    public void RecordPhysicalCrash(string sourceLabel)
    {
        if (!Initialized || RideComplete || EncounterModalOpen || ShopOpen || PhotoMode || JournalOpen || GameMenuController.IsCityPaused) return;
        if (Time.time < _stunUntil) return;
        Crashes++;
        Mood = Mathf.Clamp(Mood - 15, 0, 100);
        _eventClockExtraSec += 10f;
        _stunUntil = Time.time + 1.2f;
        if (_rider != null) _rider.FreezeMotion();
        _saveCodeDirty = true;
        AudioDirector ad = AudioDirector.Instance;
        if (ad != null) ad.PlayCrash();
        ShowToast("硬碰撞摔车！摔车 " + Crashes + " 次，心态 -15，耽误时间（连续 3 次摔车会影响结局）", 2);
        UpdateClock();
        Debug.Log("[CityMainline] physical crash source=" + (sourceLabel ?? "") + " crashes=" + Crashes + " mood=" + Mood);
    }

    public void ApplyStunOnly(float seconds)
    {
        if (seconds <= 0f) return;
        _stunUntil = Mathf.Max(_stunUntil, Time.time + seconds);
        if (_rider != null) _rider.FreezeMotion();
    }

    /// <summary>验收探针专用：设置确定性初始数值场景（不走分支结算副作用），随后仍调用生产 MarkFinished/骑行逻辑验收。</summary>
    public void SetRunStatsForTest(int wallet, int mood, float battery, int fines, int crashes)
    {
        Wallet = wallet;
        Mood = Mathf.Clamp(mood, 0, 100);
        Fines = fines;
        Crashes = crashes;
        _stunUntil = 0f;
        if (_rider != null) _rider.SetBatteryPercent(battery);
        _saveCodeDirty = true;
        UpdateClock();
    }

    /// <summary>店内换电柜换电：付费回满 100% 电量（需求 4.2 付费换电）。价格由 city_sections.json 下发。</summary>
    public bool ChooseBatterySwap()
    {
        if (RideComplete || !ShopOpen || ActiveShop == null) return false;
        int cost = CityMainlineDirector.Instance != null ? CityMainlineDirector.Instance.SwapCostYuan : 8;
        if (Wallet < cost)
        {
            ShowToast("换电柜换电要 ¥" + cost + "，当前钱包 ¥" + Wallet + " 不够。", 2);
            return false;
        }
        Wallet -= cost;
        BatterySwaps++;
        if (_rider != null) _rider.SetBatteryPercent(100f);
        _saveCodeDirty = true;
        AudioDirector ad = AudioDirector.Instance;
        if (ad != null) ad.Sting("good");
        ShowToast("换电完成（¥" + cost + "）· 电量回满 100%，剩余钱包 ¥" + Wallet, 1);
        UpdateClock();
        return true;
    }

    // ------------------------------------------------------------
    // 店铺外摆（3D 街边摊位 + 店招）
    // ------------------------------------------------------------

    private void BuildShopStalls()
    {
        if (_city == null || _city.Data == null || Shops == null) return;
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null) lit = Shader.Find("Standard");
        if (lit == null) return;
        Material wood = MakeStallMat(lit, "CityP9_StallWood", new Color(0.30f, 0.20f, 0.12f), 0.22f, 0f, null);
        Material dark = MakeStallMat(lit, "CityP9_StallDark", new Color(0.09f, 0.11f, 0.14f), 0.25f, 0.15f, null);
        Material metal = MakeStallMat(lit, "CityP9_StallMetal", new Color(0.34f, 0.37f, 0.41f), 0.5f, 0.4f, null);
        Material glow = MakeStallMat(lit, "CityP9_StallWarmGlow", new Color(1.0f, 0.70f, 0.32f), 0.2f, 0f, new Color(1.9f, 1.1f, 0.45f));
        Material[] awnings =
        {
            MakeStallMat(lit, "CityP9_Awning_Cream", new Color(0.86f, 0.72f, 0.44f), 0.18f, 0f, null),
            MakeStallMat(lit, "CityP9_Awning_Teal", new Color(0.12f, 0.48f, 0.46f), 0.18f, 0f, null),
            MakeStallMat(lit, "CityP9_Awning_Red", new Color(0.62f, 0.15f, 0.11f), 0.18f, 0f, null),
        };
        Font display = RuntimeFont.GetDisplay();
        for (int i = 0; i < Shops.Length; i++)
        {
            ShopDef s = Shops[i];
            float side = s.side == "R" ? 1f : -1f;
            CitySample sm = _city.Data.Sample(Mathf.Clamp(s.S, 12f, _city.Data.Total - 12f));
            Vector2 p2 = sm.pos + sm.right * (side * 11.35f);
            GameObject root = new GameObject("ShopSpot_" + s.id);
            root.transform.SetParent(transform, false);
            root.transform.position = new Vector3(p2.x, 0f, p2.y);
            // 文字面朝路线中心（TextMesh 正面为局部 -z）。
            root.transform.rotation = Quaternion.Euler(0f, sm.headingDeg + (side > 0f ? 90f : -90f), 0f);

            Material awn = awnings[i % awnings.Length];
            AddStallBox(root.transform, new Vector3(0f, 0.55f, -0.12f), new Vector3(2.65f, 1.05f, 0.72f), wood);
            AddStallBox(root.transform, new Vector3(0f, 1.10f, -0.16f), new Vector3(2.75f, 0.06f, 0.82f), dark);
            AddStallBox(root.transform, new Vector3(0f, 1.16f, -0.45f), new Vector3(2.35f, 0.08f, 0.10f), glow);
            AddStallBox(root.transform, new Vector3(0f, 2.42f, -0.40f), new Vector3(3.0f, 0.11f, 1.55f), awn);
            AddStallBox(root.transform, new Vector3(-1.36f, 1.22f, -0.98f), new Vector3(0.07f, 2.44f, 0.07f), metal);
            AddStallBox(root.transform, new Vector3(1.36f, 1.22f, -0.98f), new Vector3(0.07f, 2.44f, 0.07f), metal);
            AddStallBox(root.transform, new Vector3(0f, 2.82f, -1.05f), new Vector3(2.85f, 0.60f, 0.08f), dark);
            // 招牌暖色描边
            AddStallBox(root.transform, new Vector3(0f, 2.54f, -1.07f), new Vector3(2.85f, 0.05f, 0.04f), glow);

            GameObject textGo = new GameObject("StallSignText");
            textGo.transform.SetParent(root.transform, false);
            textGo.transform.localPosition = new Vector3(0f, 2.82f, -1.10f);
            textGo.transform.localRotation = Quaternion.identity;
            TextMesh tm = textGo.AddComponent<TextMesh>();
            if (display != null) tm.font = display;
            tm.fontSize = 64;
            tm.characterSize = 0.088f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = new Color(1.0f, 0.88f, 0.58f);
            tm.text = s.name;
            MeshRenderer tr = textGo.GetComponent<MeshRenderer>();
            if (tr != null)
            {
                if (display != null && display.material != null) tr.sharedMaterial = display.material;
                tr.shadowCastingMode = ShadowCastingMode.Off;
            }
            // 摊前两个小凳/货箱，增加外摆生活感
            AddStallBox(root.transform, new Vector3(-1.55f, 0.23f, -0.55f), new Vector3(0.42f, 0.46f, 0.42f), wood);
            AddStallBox(root.transform, new Vector3(1.52f, 0.23f, -0.62f), new Vector3(0.42f, 0.46f, 0.42f), awn);
            StallCount++;
        }
        Debug.Log("[CityP9] shop stalls built=" + StallCount);
    }

    private static Material MakeStallMat(Shader sh, string name, Color color, float smoothness, float metallic, Color? emission)
    {
        Material m = new Material(sh);
        m.name = name;
        m.color = color;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
        if (emission.HasValue)
        {
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission.Value);
            m.EnableKeyword("_EMISSION");
        }
        return m;
    }

    private static void AddStallBox(Transform parent, Vector3 localPos, Vector3 localScale, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Collider col = go.GetComponent<Collider>();
        if (col != null) Destroy(col);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = localScale;
        MeshRenderer mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.On;
    }

    // ------------------------------------------------------------
    // 包内 P9 巡览（截图取证）：环境变量 SZDQ_CITY_P9_TOUR=1
    // ------------------------------------------------------------

    private static string TourShotDirArg()
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args != null)
        {
            for (int i = 0; i < args.Length; i++)
                if (args[i] != null && args[i].StartsWith("-cityshot-dir=", StringComparison.OrdinalIgnoreCase))
                    return args[i].Substring("-cityshot-dir=".Length);
        }
        return Environment.GetEnvironmentVariable("SZDQ_CITY_SHOTS");
    }

    private void TeleportAndSnap(float s)
    {
        if (_city == null) return;
        _city.TeleportToS(Mathf.Clamp(s, 5f, _city.Data.Total - 3f));
        if (_rider != null) _rider.FreezeMotion();
        if (_chase != null) _chase.SnapToTarget();
    }

    private IEnumerator ShotRoutine(string name)
    {
        string path = Path.Combine(_tourDir, name);
        ScreenCapture.CaptureScreenshot(path);
        yield return new WaitForSecondsRealtime(0.55f);
        long bytes = 0;
        try { if (File.Exists(path)) bytes = new FileInfo(path).Length; } catch { }
        Debug.Log("[CityP9] shot " + name + " bytes=" + bytes);
    }

    private IEnumerator TourRoutine()
    {
        yield return new WaitForSecondsRealtime(2.0f);
        Time.timeScale = 1f;
        string dir = TourShotDirArg();
        _tourDir = !string.IsNullOrEmpty(dir) ? Path.GetFullPath(dir) : Path.Combine(Application.persistentDataPath, "city_p9_tour");
        Directory.CreateDirectory(_tourDir);
        ResetForTest(Path.Combine(Application.persistentDataPath, "city_p9_tour_save.json"));
        if (_city != null) _city.SetAutoPilot(false);
        Debug.Log("[CityP9] TOUR BEGIN dir=" + _tourDir);

        // 1 正式 HUD · 追尾
        TeleportAndSnap(CityModeDirector.StartS + 25f);
        if (_chase != null) _chase.SetCameraMode(ChaseCamera.ModeChase, 0f);
        yield return new WaitForSecondsRealtime(0.9f);
        yield return ShotRoutine("city-p9-01-正式HUD-追尾.png");

        // 2 第一人称 3D 仪表
        TeleportAndSnap(360f);
        if (_chase != null) _chase.SetCameraMode(ChaseCamera.ModeFirst, 999f);
        yield return new WaitForSecondsRealtime(0.9f);
        yield return ShotRoutine("city-p9-02-第一人称-3D仪表.png");

        // 3 电影镜头 · 侧移
        if (_chase != null) _chase.SetCameraMode(ChaseCamera.ModeCineSide, 999f);
        yield return new WaitForSecondsRealtime(0.9f);
        yield return ShotRoutine("city-p9-03-电影镜头-侧移.png");

        // 4 店铺外摆 + 提示
        if (_chase != null) _chase.SetCameraMode(ChaseCamera.ModeChase, 0f);
        // 停在店前 15 m（仍在 16 m 提示半径内）：主车在右侧非机动车道，左侧店距 16.4 m，再近就会出追尾镜头左缘。
        TeleportAndSnap(Shops[0].S - 15f);
        yield return new WaitForSecondsRealtime(0.9f);
        yield return ShotRoutine("city-p9-04-店铺外摆与提示.png");

        // 5 店铺互动菜单
        OpenNearbyShop();
        yield return new WaitForSecondsRealtime(0.55f);
        yield return ShotRoutine("city-p9-05-店铺互动菜单.png");
        ChooseShop(0);
        yield return new WaitForSecondsRealtime(0.45f);

        // 6 拍照模式
        if (_chase != null) _chase.SetCameraMode(ChaseCamera.ModeChase, 0f);
        TeleportAndSnap(3000f);
        SetPhotoMode(true);
        OrbitPhoto(26f, 10f);
        yield return new WaitForSecondsRealtime(0.9f);
        yield return ShotRoutine("city-p9-06-拍照模式.png");
        SetPhotoMode(false);
        yield return new WaitForSecondsRealtime(0.4f);

        // 7 见闻录与存档码
        SetJournal(true);
        yield return new WaitForSecondsRealtime(0.65f);
        yield return ShotRoutine("city-p9-07-见闻录与存档码.png");
        SetJournal(false);
        yield return new WaitForSecondsRealtime(0.4f);

        // 8 收工结算
        if (_chase != null) _chase.SetCameraMode(ChaseCamera.ModeChase, 0f);
        // 必须落在 Total-6 以内，Update 才会触发 MarkFinished 并画出收工结算卡。
        TeleportAndSnap(_city.Data.Total - 4f);
        yield return new WaitForSecondsRealtime(0.9f);
        yield return ShotRoutine("city-p9-08-收工结算.png");

        Debug.Log("[CityP9] TOUR FINISH shots=8 dir=" + _tourDir);
        yield return new WaitForSecondsRealtime(1.2f);
        Application.Quit();
    }
}