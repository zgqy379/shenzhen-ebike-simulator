using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SZDQ.Config;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 单个章节（五段路线 S1–S5）的规则定义。数据来自公共 JSON：Assets/Config/Rules/sections.json。
/// 字段口径与 web/play/src/sim.js 的 SECTIONS 一一对应：
///   startM/endM 路线距离（米，0–800，从路线起点 z=42 起算）；
///   zNear/zFar  Web 原始世界坐标（出处留档）；
///   xMinWeb/xMaxWeb  Web 的 S5 收窄范围（出处留档，Windows 端按 worlds 绑定换算）。
/// </summary>
public sealed class SectionDef
{
    public string Id;
    public int Index;
    public string Name;
    public float StartM;
    public float EndM;
    public float LimitKmh;
    public bool Push;
    public bool Narrow;
    public string Hint;
    public float ZNear;
    public float ZFar;
    public bool HasLateralWeb;
    public float XMinWeb;
    public float XMaxWeb;

    public override string ToString()
    {
        return Id + " " + Name;
    }
}

/// <summary>章节规则的「世界绑定」：把 800 m 路线映射到某个场景的实际路段（sections.json 的 worlds.&lt;key&gt;）。</summary>
public sealed class SectionWorldBinding
{
    public string Key;
    public string Scene;
    public float RouteStartZ;
    public float RouteEndZ;
    public float BikeLaneCenterX;
    public float BikeLaneWidthM;
}

/// <summary>sections.json 的解析结果（路线长度、推行/收窄规则、世界绑定、五段章节）。</summary>
public sealed class SectionDocument
{
    public float RouteLengthM = 800f;
    public float HardMaxSpeedKmh = 25f;
    public float PushAutoAccelMps2 = 0.9f;
    public float PushOverLimitDecelMps2 = 4.5f;
    public float NarrowInsetM = 0.1f;
    public float NarrowEdgeSpeedCapMps = 1.5f;
    public readonly List<SectionDef> Sections = new List<SectionDef>();
    public readonly Dictionary<string, SectionWorldBinding> Worlds =
        new Dictionary<string, SectionWorldBinding>(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// sections.json 的读取与校验（纯数据，不依赖场景）。
/// 读取顺序：Resources/ConfigBundle（打包后的 exe / WebGL 唯一可用通道）→ 编辑器下回退到磁盘 Assets/Config/Rules/sections.json。
/// </summary>
public static class SectionCatalog
{
    public const string BundleKey = "Rules/sections.json";
    public const string DiskRelativePath = "Config/Rules/sections.json";

    public static bool TryLoadDocument(out SectionDocument doc, out string status)
    {
        doc = null;
        string text = null;
        string source = null;

        TextAsset ta = Resources.Load<TextAsset>("ConfigBundle");
        if (ta != null)
        {
            Dictionary<string, string> texts;
            string bundleError;
            if (ConfigBundle.TryParse(ta.text, out texts, out bundleError))
            {
                string t;
                if (texts.TryGetValue(BundleKey, out t))
                {
                    text = t;
                    source = "bundle";
                }
            }
            else
            {
                Debug.LogWarning("[Section] ConfigBundle 解析失败：" + bundleError);
            }
        }

        // 编辑器兜底：bundle 还没重建时直接读磁盘上的源文件，避免改完 JSON 必须等打包才生效。
        if (text == null && Application.isEditor)
        {
            string path = Path.Combine(Application.dataPath, DiskRelativePath);
            if (File.Exists(path))
            {
                text = File.ReadAllText(path);
                source = "file";
            }
        }

        if (text == null)
        {
            status = "missing:" + BundleKey;
            return false;
        }

        string error;
        if (!TryParse(text, out doc, out error))
        {
            status = "parse-failed:" + error;
            return false;
        }

        status = "source=" + source + ",sections=" + doc.Sections.Count;
        return true;
    }

    public static bool TryParse(string json, out SectionDocument doc, out string error)
    {
        doc = null;
        error = null;
        JsonValue root;
        string parseError;
        if (!Json.TryParse(json, out root, out parseError) || root == null || root.Kind != JsonKind.Object)
        {
            error = "JSON 解析失败：" + (parseError ?? "根节点不是对象");
            return false;
        }

        SectionDocument d = new SectionDocument();

        JsonValue route = root["route"];
        if (route != null && route.Kind == JsonKind.Object)
        {
            d.RouteLengthM = (float)route.NumberOr("lengthM", d.RouteLengthM);
            d.HardMaxSpeedKmh = (float)route.NumberOr("hardMaxSpeedKmh", d.HardMaxSpeedKmh);
        }

        JsonValue push = root["pushRule"];
        if (push != null && push.Kind == JsonKind.Object)
        {
            d.PushAutoAccelMps2 = (float)push.NumberOr("autoAccelMps2", d.PushAutoAccelMps2);
            d.PushOverLimitDecelMps2 = (float)push.NumberOr("overLimitDecelMps2", d.PushOverLimitDecelMps2);
        }

        JsonValue narrow = root["narrowRule"];
        if (narrow != null && narrow.Kind == JsonKind.Object)
        {
            d.NarrowInsetM = (float)narrow.NumberOr("insetM", d.NarrowInsetM);
            d.NarrowEdgeSpeedCapMps = (float)narrow.NumberOr("edgeSpeedCapMps", d.NarrowEdgeSpeedCapMps);
        }

        JsonValue worlds = root["worlds"];
        if (worlds != null && worlds.Kind == JsonKind.Object)
        {
            for (int i = 0; i < worlds.Members.Count; i++)
            {
                KeyValuePair<string, JsonValue> kv = worlds.Members[i];
                if (kv.Value == null || kv.Value.Kind != JsonKind.Object) continue;
                SectionWorldBinding b = new SectionWorldBinding();
                b.Key = kv.Key;
                b.Scene = kv.Value.StringOr("scene", string.Empty);
                b.RouteStartZ = (float)kv.Value.NumberOr("routeStartZ", 0.0);
                b.RouteEndZ = (float)kv.Value.NumberOr("routeEndZ", 0.0);
                b.BikeLaneCenterX = (float)kv.Value.NumberOr("bikeLaneCenterX", 0.0);
                b.BikeLaneWidthM = (float)kv.Value.NumberOr("bikeLaneWidthM", 1.8);
                if (b.RouteEndZ - b.RouteStartZ < 1f)
                {
                    error = "worlds." + kv.Key + " 的 routeEndZ 必须大于 routeStartZ";
                    return false;
                }
                d.Worlds[kv.Key] = b;
            }
        }

        JsonValue items = root["items"];
        if (items == null || items.Kind != JsonKind.Array || items.Items.Count == 0)
        {
            error = "items 缺失或为空";
            return false;
        }

        float cursor = 0f;
        for (int i = 0; i < items.Items.Count; i++)
        {
            JsonValue it = items.Items[i];
            if (it == null || it.Kind != JsonKind.Object)
            {
                error = "items[" + i + "] 不是对象";
                return false;
            }
            SectionDef s = new SectionDef();
            s.Id = it.StringOr("id", string.Empty);
            s.Index = (int)it.NumberOr("index", i + 1);
            s.Name = it.StringOr("name", string.Empty);
            s.StartM = (float)it.NumberOr("startM", -1.0);
            s.EndM = (float)it.NumberOr("endM", -1.0);
            s.LimitKmh = (float)it.NumberOr("limitKmh", 0.0);
            s.Hint = it.StringOr("hint", string.Empty);
            s.ZNear = (float)it.NumberOr("zNear", 0.0);
            s.ZFar = (float)it.NumberOr("zFar", 0.0);
            JsonValue pushValue = it["push"];
            s.Push = pushValue != null && pushValue.Kind == JsonKind.Bool && pushValue.BoolValue;
            JsonValue narrowValue = it["narrow"];
            s.Narrow = narrowValue != null && narrowValue.Kind == JsonKind.Bool && narrowValue.BoolValue;
            if (it.Has("xMinWeb") && it.Has("xMaxWeb"))
            {
                s.HasLateralWeb = true;
                s.XMinWeb = (float)it.NumberOr("xMinWeb", 0.0);
                s.XMaxWeb = (float)it.NumberOr("xMaxWeb", 0.0);
            }

            if (string.IsNullOrEmpty(s.Id)) { error = "items[" + i + "] 缺 id"; return false; }
            if (s.EndM <= s.StartM) { error = s.Id + " 的 endM 必须大于 startM"; return false; }
            if (s.LimitKmh <= 0f) { error = s.Id + " 的 limitKmh 必须大于 0"; return false; }
            if (Mathf.Abs(s.StartM - cursor) > 0.01f)
            {
                error = string.Format(CultureInfo.InvariantCulture, "{0} 的 startM={1} 与上一段末尾 {2} 不连续", s.Id, s.StartM, cursor);
                return false;
            }
            cursor = s.EndM;
            d.Sections.Add(s);
        }

        if (Mathf.Abs(cursor - d.RouteLengthM) > 0.01f)
        {
            error = string.Format(CultureInfo.InvariantCulture, "五段合计 {0} m 与 route.lengthM {1} m 不一致", cursor, d.RouteLengthM);
            return false;
        }

        doc = d;
        return true;
    }
}

/// <summary>
/// 五段章节驱动器（P2 · Windows 同步 Web：S1 园区出口 → S2 商务区辅道 → S3 主干道三分离 → S4 步行街推行 → S5 城中村深巷）。
///
/// 职责：
///   1. 读 sections.json（公共数据源），按场景的 worlds 绑定把骑手世界 z 换算成路线距离（M0Demo：800 m 路线等比映射到 200 m 路段）；
///   2. 维护当前章节（sectionAt 口径与 Web sim.js 一致）与已访问章节；
///   3. 章节切换时把规则注入 RiderController：
///        - 段限速 limitKmh（与 25 km/h 新国标硬上限取小）；
///        - S4 推行：电门无效（0.9 m/s² 自动推行到 6 km/h、超限 4.5 m/s² 回落）且不耗电；
///        - S5 收窄：横向钳制到非机动车道内缩 0.1 m，碰边限速 1.5 m/s（5.4 km/h）；
///   4. 日志：启动一条 <c>[Section] loaded(...)</c>，每次切段一条 <c>[Section] enter S2 ...</c>（打包实跑日志可判）。
///
/// 关闭方式：启动参数 -sections-off（手感标定探针等需要 25 km/h 全速的场景用）。
/// 当前不做的（记 P3）：进 S4 超速触发 R04 事件、事件池按段过滤、HUD 正式段标（现为 M0Hud 临时行）。
///
/// 执行顺序 -50：每帧先于 RiderController（默认 0）的 Update 判定当前段并注入规则，
/// 这样传送/过界后的第一帧就不会被上一段的横向钳制或限速误伤（探针 S5→S3 对照用例抓到过 +320 的坑）。
/// </summary>
[DefaultExecutionOrder(-50)]
public sealed class SectionDirector : MonoBehaviour
{
    public const string OptOutFlag = "-sections-off";

    /// <summary>
    /// 段边界滞回（路线米）：往前跨段要多骑 1 m 才生效，往回退要多退 1 m 才切回。
    /// 2026-12-18 打包实跑抓到：骑手被 AI 车流顶在 S3/S4 边界（z≈140.34）来回 ±2 cm 时，
    /// 纯边界判定会每帧切段并反复注入 S3 限速 25 / S4 推行 6，HUD、日志与分段截图疯狂抖动。
    /// M0Demo 上 1 m 路线 ≈ 0.25 m 世界 z；Web 侧 sectionAt 仍是纯函数，滞回只作用于 Unity 的规则切换。
    /// </summary>
    public const float SwitchHysteresisM = 1.0f;

    public static SectionDirector Instance { get; private set; }

    // ---------------- 对外只读状态（HUD / 探针 / 后续 P3 事件读取） ----------------

    public bool Active { get; private set; }
    public string LastStatus { get; private set; } = "not-loaded";
    public SectionDef Current { get; private set; }
    public string CurrentId { get { return Current != null ? Current.Id : string.Empty; } }
    public int CurrentIndex { get { return Current != null ? Current.Index : 0; } }
    public float RouteDistanceM { get; private set; }
    public float LimitKmh { get { return Current != null ? Current.LimitKmh : 0f; } }
    public bool Pushing { get { return Current != null && Current.Push; } }
    public bool Narrowed { get { return Current != null && Current.Narrow; } }
    public float EffectiveLimitKmh { get { return Current != null ? Mathf.Min(_hardMaxSpeedKmh, Current.LimitKmh) : 0f; } }
    public float HardMaxSpeedKmh { get { return _hardMaxSpeedKmh; } }
    public float LateralMinX { get; private set; }
    public float LateralMaxX { get; private set; }
    public float LastEntrySpeedKmh { get; private set; }
    public string WorldKey { get { return _worldKey; } }
    public float RouteScale { get; private set; }
    public float PushAutoAccelMps2 { get { return _doc != null ? _doc.PushAutoAccelMps2 : 0f; } }
    public float PushOverLimitDecelMps2 { get { return _doc != null ? _doc.PushOverLimitDecelMps2 : 0f; } }
    public int SectionCount { get { return _sections.Count; } }
    public IReadOnlyList<SectionDef> Sections { get { return _sections; } }
    public IReadOnlyList<string> VisitedSections { get { return _visited; } }

    /// <summary>章节切换事件：参数为（上一段, 新段, 进段瞬间车速 km/h）。初次挂载时 prev 为 null。</summary>
    public event Action<SectionDef, SectionDef, float> SectionChanged;

    private readonly List<SectionDef> _sections = new List<SectionDef>();
    private readonly List<string> _visited = new List<string>();
    private SectionDocument _doc;
    private SectionWorldBinding _bind;
    private RiderController _rider;
    private float _hardMaxSpeedKmh = 25f;
    private string _worldKey = string.Empty;

    // ---------------- 自动安装（骑行场景默认启用；-sections-off 关闭） ----------------

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (HasFlag(OptOutFlag)) return;
        if (CityModeDirector.IsCityRequested) return;
        if (FindObjectOfType<SectionDirector>() != null) return;
        if (FindObjectOfType<RiderController>() == null) return;
        Ensure();
    }

    private static bool HasFlag(string flag)
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args == null) return false;
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>显式安装并初始化（探针 / 运行时集成用）。重复调用会按当前骑手重载规则。</summary>
    public static SectionDirector Ensure(RiderController rider = null)
    {
        SectionDirector d = Instance != null ? Instance : FindObjectOfType<SectionDirector>();
        if (d == null)
        {
            GameObject go = new GameObject("Sections_Director");
            d = go.AddComponent<SectionDirector>();
        }
        RiderController r = rider != null ? rider : FindObjectOfType<RiderController>();
        d.Init(r);
        return d;
    }

    private void Awake()
    {
        if (Instance == null) Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Init(RiderController rider)
    {
        Active = false;
        Current = null;
        _sections.Clear();
        _visited.Clear();

        _rider = rider != null ? rider : FindObjectOfType<RiderController>();
        if (_rider == null)
        {
            LastStatus = "no-rider";
            Debug.LogWarning("[Section] 场景里没有 RiderController，章节规则未启用");
            return;
        }

        SectionDocument doc;
        string loadStatus;
        if (!SectionCatalog.TryLoadDocument(out doc, out loadStatus))
        {
            LastStatus = loadStatus;
            Debug.LogWarning("[Section] sections.json 未就绪：" + loadStatus);
            return;
        }

        _doc = doc;
        _hardMaxSpeedKmh = doc.HardMaxSpeedKmh > 0f ? doc.HardMaxSpeedKmh : 25f;

        string sceneKey = (SceneManager.GetActiveScene().name ?? string.Empty).ToLowerInvariant();
        SectionWorldBinding bind;
        if (!doc.Worlds.TryGetValue(sceneKey, out bind))
        {
            LastStatus = "no-world-binding:" + sceneKey;
            Debug.LogWarning("[Section] sections.json 没有场景 " + sceneKey + " 的 worlds 绑定，章节规则未启用");
            return;
        }

        _bind = bind;
        _worldKey = sceneKey;
        RouteScale = doc.RouteLengthM / Mathf.Max(0.001f, bind.RouteEndZ - bind.RouteStartZ);
        _sections.AddRange(doc.Sections);

        Active = true;
        Current = null;
        RouteDistanceM = (_rider.transform.position.z - bind.RouteStartZ) * RouteScale;
        UpdateSection(true);

        LastStatus = string.Format(
            CultureInfo.InvariantCulture,
            "loaded(sections={0}, routeLengthM={1:F0}, hardMaxSpeedKmh={2:F0}, world={3}, routeScale={4:F3}, pushAccel={5:F2}, pushDecel={6:F2}, narrowInset={7:F2}, narrowCapMps={8:F2}, hysteresisRouteM={9:F1})",
            _sections.Count, doc.RouteLengthM, _hardMaxSpeedKmh, sceneKey, RouteScale,
            doc.PushAutoAccelMps2, doc.PushOverLimitDecelMps2, doc.NarrowInsetM, doc.NarrowEdgeSpeedCapMps, SwitchHysteresisM);
        Debug.Log("[Section] " + LastStatus + "; " + loadStatus);
    }

    private void Update()
    {
        if (!Active || _rider == null || _bind == null) return;
        float z = _rider.transform.position.z;
        RouteDistanceM = (z - _bind.RouteStartZ) * RouteScale;
        UpdateSection(false);
    }

    private SectionDef FindSection(float routeM)
    {
        for (int i = 0; i < _sections.Count; i++)
        {
            SectionDef s = _sections[i];
            if (routeM >= s.StartM && routeM < s.EndM) return s;
        }
        if (routeM < _sections[0].StartM) return _sections[0];
        return _sections[_sections.Count - 1];
    }

    private void UpdateSection(bool initial)
    {
        if (_sections.Count == 0) return;
        SectionDef next = FindSection(RouteDistanceM);
        if (Current != null && Current.Id == next.Id) return;

        if (!initial && Current != null)
        {
            // 边界滞回（首次挂载不设滞回，按当前位置直接定段）。
            if (next.Index > Current.Index && RouteDistanceM < next.StartM + SwitchHysteresisM) return;
            if (next.Index < Current.Index && RouteDistanceM > Current.StartM - SwitchHysteresisM) return;
        }

        SectionDef prev = Current;
        float entrySpeed = _rider != null ? _rider.SpeedKmh : 0f;
        Current = next;
        LastEntrySpeedKmh = entrySpeed;
        ApplyRule(next);
        if (!_visited.Contains(next.Id)) _visited.Add(next.Id);

        Debug.Log("[Section] enter " + Describe(next, prev, entrySpeed));
        if (prev != null)
        {
            Action<SectionDef, SectionDef, float> handler = SectionChanged;
            if (handler != null) handler(prev, next, entrySpeed);
        }
    }

    private void ApplyRule(SectionDef sec)
    {
        if (_rider == null) return;
        _rider.SetSectionRule(sec.LimitKmh, sec.Push, !sec.Push);
        if (sec.Narrow)
        {
            float inset = _doc != null ? _doc.NarrowInsetM : 0.1f;
            float half = _bind.BikeLaneWidthM * 0.5f;
            LateralMinX = _bind.BikeLaneCenterX - half + inset;
            LateralMaxX = _bind.BikeLaneCenterX + half - inset;
            float cap = _doc != null ? _doc.NarrowEdgeSpeedCapMps : 1.5f;
            _rider.SetLateralClamp(true, LateralMinX, LateralMaxX, cap);
        }
        else
        {
            LateralMinX = 0f;
            LateralMaxX = 0f;
            _rider.SetLateralClamp(false, 0f, 0f, 0f);
        }
    }

    private string Describe(SectionDef sec, SectionDef prev, float entrySpeedKmh)
    {
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0} {1} prev={2} limitKmh={3:F0} effectiveLimitKmh={4:F0} push={5} narrow={6} routeM={7:F1}..{8:F1} worldZ={9:F2} entrySpeedKmh={10:F1}",
            sec.Id, sec.Name, prev != null ? prev.Id : "-", sec.LimitKmh, Mathf.Min(_hardMaxSpeedKmh, sec.LimitKmh),
            sec.Push, sec.Narrow, sec.StartM, sec.EndM, _rider != null ? _rider.transform.position.z : 0f, entrySpeedKmh);
    }
}