using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.Config;
using UnityEngine;

// ============================================================================
// P3 · 事件库 58（Windows 同步 Web 成品线）
//   - EventLibrary：读 Config/Rules/events_library.json（46 条扩展事件 + 事件池 + 气候上下文 +
//     默认选择 + 轮换表 + 各段间隔），并合并 Config/Events/*.json 的 12 条 M1 事件 → 58 条。
//   - RideEventScheduler：按「段 × 季节/时段/天气上下文」从该段事件池取下一个事件；
//     上下文无命中时回落为仅去重；再兜底 12 条轮换表。口径逐行对应 web/play/src/sim.js pickAutoEvent。
//   - EndingRuleSet / EndingEvaluator：读 Config/Rules/endings.json 的 7 条结局规则并判定。
// 数据值全部来自 Web（events46.js / sim.js），本文件不硬编码事件名、数值或门槛。
// ============================================================================

/// <summary>一条事件选项的后果（键名与 events46.js 的 EXTRA_OUTCOMES / EXTRA_AUTO 一致）。</summary>
public sealed class EventOutcomeDef
{
    public int StatusDelta;
    public int WalletDelta;
    public int TimeSeconds;
    public int BatteryDelta;
    public bool HasBatterySet;
    public int BatterySet;
    public bool Spend;
    public string Text = string.Empty;
    public string Kind = "info";
    public string Visual;
    public string Chronicle;
    public string ClimateCondition;
    public string ClimateTime;
}

/// <summary>一条事件选项（Web 的 choices[i]：id / label / consequence）。</summary>
public sealed class EventChoiceDef
{
    public string Id = string.Empty;
    public string Label = string.Empty;
    public string Consequence = string.Empty;
}

/// <summary>事件库中的一条事件（46 条扩展事件字段全；12 条 M1 事件只有定义摘要，后果数值在 Tuning/event_outcomes.json）。</summary>
public sealed class LibraryEvent
{
    public string Id = string.Empty;
    public string Name = string.Empty;
    public string Category = string.Empty;
    public string CategoryLabel = string.Empty;
    public string Trigger = string.Empty;
    public string Subtitle = string.Empty;
    public float DurationSeconds = 3.6f;
    public bool HasChoices;
    public bool IsM1;
    public readonly List<EventChoiceDef> Choices = new List<EventChoiceDef>();
    public readonly List<EventOutcomeDef> Outcomes = new List<EventOutcomeDef>();
}

/// <summary>事件 × 季节/时段/天气适配（Web EVENT_CONTEXT 的一条）。空数组 = 不约束。</summary>
public sealed class EventContextRule
{
    public string[] Seasons = new string[0];
    public string[] Times = new string[0];
    public string[] Conditions = new string[0];

    public bool Matches(string season, string time, string condition)
    {
        if (!EmptyOrIn(Seasons, season)) return false;
        if (!EmptyOrIn(Times, time)) return false;
        if (!EmptyOrIn(Conditions, condition)) return false;
        return true;
    }

    private static bool EmptyOrIn(string[] list, string value)
    {
        if (list == null || list.Length == 0) return true;
        if (string.IsNullOrEmpty(value)) return true; // 调用方没给该维度 = 不约束
        for (int i = 0; i < list.Length; i++) if (list[i] == value) return true;
        return false;
    }
}

/// <summary>事件库（58 条 + 池 + 上下文 + 默认选择 + 轮换表 + 间隔）。</summary>
public sealed class EventLibrary
{
    public const string BundleKey = "Rules/events_library.json";
    public const string DiskRelativePath = "Config/Rules/events_library.json";

    public readonly List<LibraryEvent> Events = new List<LibraryEvent>();
    public readonly Dictionary<string, LibraryEvent> ById = new Dictionary<string, LibraryEvent>(StringComparer.Ordinal);
    public readonly Dictionary<string, EventContextRule> Context = new Dictionary<string, EventContextRule>(StringComparer.Ordinal);
    public readonly Dictionary<string, string[]> Pools = new Dictionary<string, string[]>(StringComparer.Ordinal);
    public readonly Dictionary<string, int> DefaultChoice = new Dictionary<string, int>(StringComparer.Ordinal);
    public readonly Dictionary<string, float[]> Intervals = new Dictionary<string, float[]>(StringComparer.Ordinal);
    public readonly List<string> EventCycle = new List<string>();
    public readonly List<string> M1Events = new List<string>();
    public string Source = "unknown";
    /// <summary>源 JSON 声明的 eventCount / extensionCount（用于与合并后的运行时条数自洽核对）。</summary>
    public int DeclaredEventCount;
    public int DeclaredExtensionCount;

    public int Count { get { return Events.Count; } }
    public int ChoiceEventCount { get; private set; }
    public int AutoEventCount { get; private set; }
    public int OutcomeRowCount { get; private set; }

    public LibraryEvent Get(string id)
    {
        LibraryEvent e;
        return id != null && ById.TryGetValue(id, out e) ? e : null;
    }

    /// <summary>事件是否适配当前气候上下文；没有规则的事件恒为 true（与 Web eventMatchesClimate 一致）。</summary>
    public bool MatchesClimate(string id, string season, string time, string condition)
    {
        EventContextRule rule;
        if (id == null || !Context.TryGetValue(id, out rule) || rule == null) return true;
        return rule.Matches(season, time, condition);
    }

    /// <summary>读取顺序：Resources/ConfigBundle → 编辑器下回退磁盘。M1 事件从同一来源的 Events/*.json 合并。</summary>
    public static bool TryLoadDocument(out EventLibrary library, out string status)
    {
        library = null;
        Dictionary<string, string> texts = null;
        string source = null;

        TextAsset ta = Resources.Load<TextAsset>("ConfigBundle");
        if (ta != null)
        {
            Dictionary<string, string> parsed;
            string bundleError;
            if (ConfigBundle.TryParse(ta.text, out parsed, out bundleError)) { texts = parsed; source = "bundle"; }
            else Debug.LogWarning("[EventLib] ConfigBundle 解析失败：" + bundleError);
            // 编辑器下 bundle 还是旧版本（未含 events_library.json）时回退磁盘，避免改完 JSON 必须先打包才生效。
            if (texts != null && !texts.ContainsKey(BundleKey) && Application.isEditor) texts = null;
        }
        if (texts == null && Application.isEditor)
        {
            string root = Application.dataPath;
            string path = Path.Combine(root, DiskRelativePath);
            if (File.Exists(path))
            {
                texts = new Dictionary<string, string>(StringComparer.Ordinal);
                texts[BundleKey] = File.ReadAllText(path);
                string eventsDir = Path.Combine(root, "Config", "Events");
                if (Directory.Exists(eventsDir))
                {
                    string[] files = Directory.GetFiles(eventsDir, "*.json");
                    for (int i = 0; i < files.Length; i++)
                    {
                        texts["Events/" + Path.GetFileName(files[i])] = File.ReadAllText(files[i]);
                    }
                }
                source = "file";
            }
        }

        string libText;
        if (texts == null || !texts.TryGetValue(BundleKey, out libText))
        {
            status = "missing:" + BundleKey;
            return false;
        }

        string error;
        if (!TryParse(libText, out library, out error))
        {
            status = "parse-failed:" + error;
            return false;
        }

        // 合并 12 条 M1 事件（定义来自 Events/*.json；缺哪个记进 M1Missing 列表由探针断言）。
        int m1Merged = 0;
        for (int i = 0; i < library.M1Events.Count; i++)
        {
            string id = library.M1Events[i];
            if (library.ById.ContainsKey(id)) { m1Merged++; continue; }
            string text;
            if (texts.TryGetValue("Events/" + id + ".json", out text))
            {
                LibraryEvent m1 = ParseM1Event(text, id);
                if (m1 != null)
                {
                    m1.IsM1 = true;
                    m1.HasChoices = m1.Choices.Count > 0;
                    library.Events.Add(m1);
                    library.ById[id] = m1;
                    m1Merged++;
                }
            }
        }
        library.Recount();

        status = "source=" + source + ",events=" + library.Count + ",extension=" + (library.Events.Count - m1Merged)
            + ",m1=" + m1Merged + ",choice=" + library.ChoiceEventCount + ",auto=" + library.AutoEventCount
            + ",outcomeRows=" + library.OutcomeRowCount + ",pools=" + library.Pools.Count + ",context=" + library.Context.Count;
        return library.Count > 0;
    }

    private void Recount()
    {
        ChoiceEventCount = 0;
        AutoEventCount = 0;
        OutcomeRowCount = 0;
        for (int i = 0; i < Events.Count; i++)
        {
            LibraryEvent e = Events[i];
            if (e.HasChoices) ChoiceEventCount++; else AutoEventCount++;
            OutcomeRowCount += e.Outcomes.Count;
        }
    }

    private static LibraryEvent ParseM1Event(string json, string expectedId)
    {
        JsonValue root;
        string error;
        if (!Json.TryParse(json, out root, out error) || root == null || root.Kind != JsonKind.Object) return null;
        LibraryEvent e = new LibraryEvent();
        e.Id = root.StringOr("id", expectedId);
        e.Name = root.StringOr("name", e.Id);
        e.Category = root.StringOr("category", string.Empty);
        e.CategoryLabel = root.StringOr("categoryLabel", string.Empty);
        e.DurationSeconds = (float)root.NumberOr("durationSeconds", 6.0);
        JsonValue feedback = root["feedback"];
        e.Subtitle = feedback != null ? feedback.StringOr("subtitle", string.Empty) : string.Empty;
        JsonValue trigger = root["trigger"];
        if (trigger != null)
        {
            JsonValue cond = trigger["conditions"];
            if (cond != null && cond.Kind == JsonKind.Array && cond.Count > 0) e.Trigger = cond[0].StringValue ?? string.Empty;
        }
        JsonValue choices = root["choices"];
        if (choices != null && choices.Kind == JsonKind.Array)
        {
            for (int i = 0; i < choices.Count; i++)
            {
                JsonValue c = choices[i];
                EventChoiceDef ch = new EventChoiceDef();
                ch.Id = c.StringOr("id", e.Id + "-C" + (i + 1));
                ch.Label = c.StringOr("label", string.Empty);
                ch.Consequence = c.StringOr("consequence", string.Empty);
                e.Choices.Add(ch);
            }
        }
        return e;
    }

    public static bool TryParse(string json, out EventLibrary library, out string error)
    {
        library = null;
        error = null;
        JsonValue root;
        string parseError;
        if (!Json.TryParse(json, out root, out parseError) || root == null || root.Kind != JsonKind.Object)
        {
            error = "JSON 解析失败：" + (parseError ?? "根节点不是对象");
            return false;
        }

        EventLibrary lib = new EventLibrary();
        lib.Source = root.StringOr("source", string.Empty);
        lib.DeclaredEventCount = (int)root.NumberOr("eventCount", 0);
        lib.DeclaredExtensionCount = (int)root.NumberOr("extensionCount", 0);

        JsonValue events = root["events"];
        if (events != null && events.Kind == JsonKind.Array)
        {
            for (int i = 0; i < events.Count; i++)
            {
                JsonValue item = events[i];
                LibraryEvent e = new LibraryEvent();
                e.Id = item.StringOr("id", string.Empty);
                if (string.IsNullOrEmpty(e.Id)) { error = "events[" + i + "] 缺 id"; return false; }
                e.Name = item.StringOr("name", e.Id);
                e.Category = item.StringOr("category", string.Empty);
                e.CategoryLabel = item.StringOr("categoryLabel", string.Empty);
                e.Trigger = item.StringOr("trigger", string.Empty);
                e.Subtitle = item.StringOr("subtitle", string.Empty);
                e.DurationSeconds = (float)item.NumberOr("durationSeconds", 6.0);
                e.HasChoices = item.StringOr("mode", "auto") == "choice";

                JsonValue choices = item["choices"];
                if (choices != null && choices.Kind == JsonKind.Array)
                {
                    for (int c = 0; c < choices.Count; c++)
                    {
                        JsonValue cn = choices[c];
                        EventChoiceDef ch = new EventChoiceDef();
                        ch.Id = cn.StringOr("id", e.Id + "-C" + (c + 1));
                        ch.Label = cn.StringOr("label", string.Empty);
                        ch.Consequence = cn.StringOr("consequence", string.Empty);
                        e.Choices.Add(ch);
                    }
                }
                JsonValue outcomes = item["outcomes"];
                if (outcomes != null && outcomes.Kind == JsonKind.Array)
                {
                    for (int o = 0; o < outcomes.Count; o++) e.Outcomes.Add(ParseOutcome(outcomes[o]));
                }
                if (lib.ById.ContainsKey(e.Id)) { error = e.Id + "：事件 id 重复"; return false; }
                lib.ById[e.Id] = e;
                lib.Events.Add(e);
            }
        }

        JsonValue context = root["context"];
        if (context != null && context.Kind == JsonKind.Object)
        {
            for (int i = 0; i < context.Members.Count; i++)
            {
                KeyValuePair<string, JsonValue> kv = context.Members[i];
                EventContextRule rule = new EventContextRule();
                rule.Seasons = ReadStrings(kv.Value["seasons"]);
                rule.Times = ReadStrings(kv.Value["times"]);
                rule.Conditions = ReadStrings(kv.Value["conditions"]);
                lib.Context[kv.Key] = rule;
            }
        }

        JsonValue pools = root["pools"];
        if (pools != null && pools.Kind == JsonKind.Object)
        {
            for (int i = 0; i < pools.Members.Count; i++)
            {
                KeyValuePair<string, JsonValue> kv = pools.Members[i];
                lib.Pools[kv.Key] = ReadStrings(kv.Value);
            }
        }

        JsonValue defaults = root["defaultChoice"];
        if (defaults != null && defaults.Kind == JsonKind.Object)
        {
            for (int i = 0; i < defaults.Members.Count; i++)
            {
                KeyValuePair<string, JsonValue> kv = defaults.Members[i];
                if (kv.Value.Kind == JsonKind.Number) lib.DefaultChoice[kv.Key] = (int)kv.Value.NumberValue;
            }
        }

        JsonValue cycle = root["eventCycle"];
        if (cycle != null && cycle.Kind == JsonKind.Array)
        {
            for (int i = 0; i < cycle.Count; i++) lib.EventCycle.Add(cycle[i].StringValue);
        }

        JsonValue m1 = root["m1Events"];
        if (m1 != null && m1.Kind == JsonKind.Array)
        {
            for (int i = 0; i < m1.Count; i++) lib.M1Events.Add(m1[i].StringValue);
        }

        JsonValue intervals = root["intervals"];
        if (intervals != null && intervals.Kind == JsonKind.Object)
        {
            for (int i = 0; i < intervals.Members.Count; i++)
            {
                KeyValuePair<string, JsonValue> kv = intervals.Members[i];
                if (kv.Value.Kind == JsonKind.Array && kv.Value.Count == 2)
                {
                    lib.Intervals[kv.Key] = new[] { (float)kv.Value[0].NumberValue, (float)kv.Value[1].NumberValue };
                }
            }
        }

        lib.Recount();
        library = lib;
        return true;
    }

    private static EventOutcomeDef ParseOutcome(JsonValue o)
    {
        EventOutcomeDef d = new EventOutcomeDef();
        d.StatusDelta = (int)o.NumberOr("status", 0);
        d.WalletDelta = (int)o.NumberOr("wallet", 0);
        d.TimeSeconds = (int)o.NumberOr("time", 0);
        d.BatteryDelta = (int)o.NumberOr("battery", 0);
        JsonValue bs = o["batterySet"];
        if (bs != null && bs.Kind == JsonKind.Number) { d.HasBatterySet = true; d.BatterySet = (int)bs.NumberValue; }
        JsonValue spend = o["spend"];
        d.Spend = spend != null && spend.Kind == JsonKind.Bool && spend.BoolValue;
        d.Text = o.StringOr("text", string.Empty);
        d.Kind = o.StringOr("kind", "info");
        d.Visual = o.StringOr("visual", null);
        d.Chronicle = o.StringOr("chronicle", null);
        JsonValue climate = o["climate"];
        if (climate != null && climate.Kind == JsonKind.Object)
        {
            d.ClimateCondition = climate.StringOr("condition", null);
            d.ClimateTime = climate.StringOr("time", null);
        }
        return d;
    }

    private static string[] ReadStrings(JsonValue array)
    {
        if (array == null || array.Kind != JsonKind.Array) return new string[0];
        string[] result = new string[array.Count];
        for (int i = 0; i < array.Count; i++) result[i] = array[i].StringValue;
        return result;
    }
}

/// <summary>一次取事件的结果：选了谁、来自哪条路径（context / relaxed / plain / cycle）、扫了几个候选。</summary>
public sealed class EventPickResult
{
    public string Id = string.Empty;
    public string Name = string.Empty;
    public string Section = string.Empty;
    public string PoolKey = string.Empty;
    public string Path = string.Empty;
    public string Context = string.Empty;
    public int Scanned;
}

/// <summary>
/// 事件池调度：逐行对应 web/play/src/sim.js pickAutoEvent + scheduleNext。
/// 第一轮：该段事件池里按游标轮询，取「不与上一个重复 + 有定义 + 满足气候上下文」的第一条；
/// 第二轮（上下文无命中时放宽）：只要求不重复 + 有定义；
/// 兜底：12 条轮换表 EVENT_CYCLE。
/// </summary>
public sealed class RideEventScheduler
{
    private readonly EventLibrary _lib;
    private readonly Dictionary<string, int> _cursor = new Dictionary<string, int>(StringComparer.Ordinal);
    private uint _rngState;

    public string LastEventId { get; private set; }
    public int PickCount { get; private set; }

    public RideEventScheduler(EventLibrary library, uint seed = 20261218u)
    {
        if (library == null) throw new ArgumentNullException("library");
        _lib = library;
        _rngState = seed == 0 ? 1u : seed;
    }

    public void Reset()
    {
        _cursor.Clear();
        LastEventId = null;
        PickCount = 0;
    }

    public EventPickResult PickNext(string sectionId, string season, string time, string condition)
    {
        string poolKey = sectionId ?? string.Empty;
        string[] pool;
        if (!_lib.Pools.TryGetValue(poolKey, out pool) || pool == null || pool.Length == 0)
        {
            pool = _lib.EventCycle.ToArray();
            poolKey = "cycle";
        }

        bool hasContext = !string.IsNullOrEmpty(season) || !string.IsNullOrEmpty(time) || !string.IsNullOrEmpty(condition);
        string ctxText = string.Format(CultureInfo.InvariantCulture, "season={0},time={1},condition={2}",
            season ?? "-", time ?? "-", condition ?? "-");

        int start;
        _cursor.TryGetValue(poolKey, out start);
        int cursor = start;

        EventPickResult result = null;
        int scanned = 0;
        if (hasContext)
        {
            for (int k = 0; k < pool.Length; k++)
            {
                int idx = (cursor + k) % pool.Length;
                string id = pool[idx];
                scanned++;
                if (string.IsNullOrEmpty(id) || id == LastEventId) continue;
                if (_lib.Get(id) == null) continue;
                if (!_lib.MatchesClimate(id, season, time, condition)) continue;
                cursor = (idx + 1) % pool.Length;
                result = Build(id, poolKey, "context", ctxText, scanned);
                break;
            }
        }

        if (result == null)
        {
            int scanned2 = 0;
            for (int k = 0; k < pool.Length; k++)
            {
                int idx = (cursor + k) % pool.Length;
                string id = pool[idx];
                scanned2++;
                if (string.IsNullOrEmpty(id) || id == LastEventId) continue;
                if (_lib.Get(id) == null) continue;
                cursor = (idx + 1) % pool.Length;
                result = Build(id, poolKey, hasContext ? "relaxed" : "plain", ctxText, scanned + scanned2);
                break;
            }
            if (result == null && _lib.EventCycle.Count > 0)
            {
                string id = _lib.EventCycle[cursor % _lib.EventCycle.Count];
                cursor++;
                result = Build(id, "cycle", "cycle", ctxText, scanned + 1);
            }
        }

        _cursor[poolKey] = cursor;
        if (result == null) return null;
        LastEventId = result.Id;
        PickCount++;
        return result;
    }

    private EventPickResult Build(string id, string poolKey, string path, string contextText, int scanned)
    {
        LibraryEvent e = _lib.Get(id);
        EventPickResult r = new EventPickResult();
        r.Id = id;
        r.Name = e != null ? e.Name : id;
        r.PoolKey = poolKey;
        r.Path = path;
        r.Context = contextText;
        r.Scanned = scanned;
        return r;
    }

    /// <summary>该段下一次事件的间隔秒数（Web scheduleNext：S1 10–15、S2 8–12、S3 6–9、S4 8–12、S5 8–12）。</summary>
    public float RollIntervalSeconds(string sectionId)
    {
        float[] range;
        if (sectionId == null || !_lib.Intervals.TryGetValue(sectionId, out range) || range == null || range.Length != 2) range = new[] { 8f, 12f };
        float r = NextFloat();
        return range[0] + r * (range[1] - range[0]);
    }

    private float NextFloat()
    {
        // xorshift32：确定性，同种子同序列（探针复现用）
        uint x = _rngState;
        x ^= x << 13; x ^= x >> 17; x ^= x << 5;
        _rngState = x;
        return (x & 0xFFFFFF) / (float)0x1000000;
    }
}

// ----------------------------------------------------------------------------
// 7 结局判定（Config/Rules/endings.json，口径对应 web/play/src/sim.js computeEnding）
// ----------------------------------------------------------------------------

/// <summary>一条结局规则的条件；全部标量条件都满足且（有 anyOf 时）任一子条件满足才算命中。</summary>
public sealed class EndingCondition
{
    public int? CrashesMin;
    public int? BatteryMax;
    public int? WalletBelow;
    public int? FinesMin;
    public int? FinesEq;
    public int? StatusBelow;
    public int? StatusMin;
    public int? ClockMaxMinutes;
    public string ChronicleIncludes;
    public bool Default;
    public readonly List<EndingCondition> AnyOf = new List<EndingCondition>();

    public bool Matches(EndingInput input)
    {
        if (Default) return true;
        if (CrashesMin.HasValue && input.Crashes < CrashesMin.Value) return false;
        if (BatteryMax.HasValue && input.Battery > BatteryMax.Value) return false;
        if (WalletBelow.HasValue && input.Wallet >= WalletBelow.Value) return false;
        if (FinesMin.HasValue && input.Fines < FinesMin.Value) return false;
        if (FinesEq.HasValue && input.Fines != FinesEq.Value) return false;
        if (StatusBelow.HasValue && input.Status >= StatusBelow.Value) return false;
        if (StatusMin.HasValue && input.Status < StatusMin.Value) return false;
        if (ClockMaxMinutes.HasValue && input.ClockMinutes > ClockMaxMinutes.Value) return false;
        if (!string.IsNullOrEmpty(ChronicleIncludes) && !input.HasMidnightSnack) return false;
        if (AnyOf.Count > 0)
        {
            bool any = false;
            for (int i = 0; i < AnyOf.Count; i++) if (AnyOf[i].Matches(input)) { any = true; break; }
            if (!any) return false;
        }
        return true;
    }
}

public sealed class EndingDef
{
    public int Order;
    public string Id = string.Empty;
    public string Title = string.Empty;
    public string Sub = string.Empty;
    public EndingCondition Rule = new EndingCondition();
}

public sealed class EndingInput
{
    public int Crashes;
    public int Battery = 100;
    public int Wallet;
    public int Fines;
    public int Status = 70;
    public int ClockMinutes = 19 * 60;
    public bool HasMidnightSnack;
}

public sealed class EndingRuleSet
{
    public const string BundleKey = "Rules/endings.json";
    public const string DiskRelativePath = "Config/Rules/endings.json";

    public readonly List<EndingDef> Endings = new List<EndingDef>();
    public string Source = string.Empty;

    public EndingDef Get(string id)
    {
        for (int i = 0; i < Endings.Count; i++) if (Endings[i].Id == id) return Endings[i];
        return null;
    }

    public static bool TryLoadDocument(out EndingRuleSet rules, out string status)
    {
        rules = null;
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
                if (texts.TryGetValue(BundleKey, out t)) { text = t; source = "bundle"; }
            }
        }
        if (text == null && Application.isEditor)
        {
            string path = Path.Combine(Application.dataPath, DiskRelativePath);
            if (File.Exists(path)) { text = File.ReadAllText(path); source = "file"; }
        }
        if (text == null) { status = "missing:" + BundleKey; return false; }

        string error;
        if (!TryParse(text, out rules, out error)) { status = "parse-failed:" + error; return false; }
        status = "source=" + source + ",endings=" + rules.Endings.Count;
        return true;
    }

    public static bool TryParse(string json, out EndingRuleSet rules, out string error)
    {
        rules = null;
        error = null;
        JsonValue root;
        string parseError;
        if (!Json.TryParse(json, out root, out parseError) || root == null || root.Kind != JsonKind.Object)
        {
            error = "JSON 解析失败：" + (parseError ?? "根节点不是对象");
            return false;
        }
        EndingRuleSet set = new EndingRuleSet();
        set.Source = root.StringOr("source", string.Empty);
        JsonValue arr = root["endings"];
        if (arr == null || arr.Kind != JsonKind.Array) { error = "缺 endings 数组"; return false; }
        for (int i = 0; i < arr.Count; i++)
        {
            JsonValue item = arr[i];
            EndingDef def = new EndingDef();
            def.Order = (int)item.NumberOr("order", i + 1);
            def.Id = item.StringOr("id", string.Empty);
            def.Title = item.StringOr("title", string.Empty);
            def.Sub = item.StringOr("sub", string.Empty);
            def.Rule = ParseCondition(item["rule"]);
            if (string.IsNullOrEmpty(def.Id)) { error = "endings[" + i + "] 缺 id"; return false; }
            set.Endings.Add(def);
        }
        set.Endings.Sort(delegate (EndingDef a, EndingDef b) { return a.Order.CompareTo(b.Order); });
        rules = set;
        return true;
    }

    private static EndingCondition ParseCondition(JsonValue node)
    {
        EndingCondition c = new EndingCondition();
        if (node == null || node.Kind != JsonKind.Object) return c;
        c.CrashesMin = NullableInt(node, "crashesMin");
        c.BatteryMax = NullableInt(node, "batteryMax");
        c.WalletBelow = NullableInt(node, "walletBelow");
        c.FinesMin = NullableInt(node, "finesMin");
        c.FinesEq = NullableInt(node, "finesEq");
        c.StatusBelow = NullableInt(node, "statusBelow");
        c.StatusMin = NullableInt(node, "statusMin");
        c.ClockMaxMinutes = NullableInt(node, "clockMaxMinutes");
        c.ChronicleIncludes = node.StringOr("chronicleIncludes", null);
        JsonValue def = node["default"];
        c.Default = def != null && def.Kind == JsonKind.Bool && def.BoolValue;
        JsonValue any = node["anyOf"];
        if (any != null && any.Kind == JsonKind.Array)
        {
            for (int i = 0; i < any.Count; i++) c.AnyOf.Add(ParseCondition(any[i]));
        }
        return c;
    }

    private static int? NullableInt(JsonValue node, string name)
    {
        JsonValue v = node[name];
        if (v == null || v.Kind != JsonKind.Number) return null;
        return (int)v.NumberValue;
    }
}

public static class EndingEvaluator
{
    /// <summary>按 order 首条命中的规则给出结局；subText 为替换 {clock} / {fines} 后的正文。没有命中返回 null。</summary>
    public static EndingDef Evaluate(EndingRuleSet rules, EndingInput input, out string subText)
    {
        subText = string.Empty;
        if (rules == null || input == null) return null;
        for (int i = 0; i < rules.Endings.Count; i++)
        {
            EndingDef def = rules.Endings[i];
            if (def.Rule == null || !def.Rule.Matches(input)) continue;
            subText = FormatSub(def.Sub, input);
            return def;
        }
        return null;
    }

    private static string FormatSub(string template, EndingInput input)
    {
        string text = template ?? string.Empty;
        text = text.Replace("{clock}", FormatClock(input.ClockMinutes));
        text = text.Replace("{fines}", input.Fines.ToString(CultureInfo.InvariantCulture));
        return text;
    }

    /// <summary>与 Web formatClock 同口径：一天内分钟数 → HH:MM。</summary>
    public static string FormatClock(int minutes)
    {
        int m = ((minutes % 1440) + 1440) % 1440;
        int h = m / 60;
        int mm = m % 60;
        return h.ToString("00", CultureInfo.InvariantCulture) + ":" + mm.ToString("00", CultureInfo.InvariantCulture);
    }
}