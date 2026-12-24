using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.Config;
using SZDQ.Events;
using UnityEditor;
using UnityEngine;

/// <summary>
/// P3 事件库（与 Web 全量同步）+ 气候上下文 + 7 结局 · 自检探针（纯 EditMode，批处理入口 WinEventProbe.Run，无需 Play）。
///
/// 取证内容（对应路线文档 P3 验收门槛「事件总数 58、上下文命中/回落规则、结局判定自检；与 Web play-smoke 事件断言同口径」）：
///   1. 事件库：Config/Rules/events_library.json 46 条扩展事件 + Config/Events/*.json 12 条 M1 事件 = 58 条；
///      选项/后果形状（选择事件 22 个、自动事件 24 个，每条选择的后果数与选项数一致）；默认选择、轮换表、各段间隔齐备；
///   2. 事件池：S1..S5 每段池内 id 全部有定义，池大小与 Web SECTION_EVENT_POOLS 一致（7/17/33/16/26）；27 条上下文规则键全部有定义；
///   3. 上下文命中：按段 × 季节/时段/天气抽样，命中的每条都真的满足 EVENT_CONTEXT；语义断言（W05 夏不冬、P11 只雨天、W09 只冬、F09 只秋）；
///   4. 上下文回落：池内全部不满足上下文时，第二轮放宽为仅去重（path=relaxed）；池内只剩 lastEventId 时兜底轮换表（path=cycle）；
///   5. 结局：endings.json 7 条规则按 Web computeEnding 顺序，逐条断言触发与优先级（摔车 3 次 > 罚款单 > 推车回家 > 狼狈 > 夜宵局 > 体面 > 平凡），文本占位符 {clock}/{fines} 替换正确。
///
/// 结果写到 验收/Windows/P3-事件库与结局-20261218/win-event-probe.json（可用 SZDQ_EVENT_PROBE_DIR 覆盖），
/// 并逐条打印 "[WinEvent] PASS/FAIL 键 | 细节"。全部通过退出码 0，否则 1。
/// </summary>
public static class WinEventProbe
{
    private const string Marker = "[WinEvent]";
    private static readonly List<string> _order = new List<string>();
    private static readonly Dictionary<string, bool> _pass = new Dictionary<string, bool>();
    private static readonly Dictionary<string, string> _detail = new Dictionary<string, string>();
    private static readonly List<string> _matrix = new List<string>();
    private static readonly List<string> _endingRows = new List<string>();

    private static string OutDir
    {
        get
        {
            string env = Environment.GetEnvironmentVariable("SZDQ_EVENT_PROBE_DIR");
            if (!string.IsNullOrEmpty(env)) return env;
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "Windows", "P3-事件库与结局-20261218"));
        }
    }

    private static void Check(string key, bool ok, string detail)
    {
        _order.Add(key);
        _pass[key] = ok;
        _detail[key] = detail ?? string.Empty;
        Debug.Log(Marker + " " + (ok ? "PASS" : "FAIL") + " " + key + " | " + detail);
    }

    public static void Run()
    {
        try
        {
            RunInner();
        }
        catch (Exception e)
        {
            Debug.LogError(Marker + " 探针异常：" + e);
            EditorApplication.Exit(1);
        }
    }

    private static void RunInner()
    {
        _order.Clear(); _pass.Clear(); _detail.Clear(); _matrix.Clear(); _endingRows.Clear();

        // ---------- 1. 事件库 ----------
        EventLibrary lib;
        string loadStatus;
        bool loaded = EventLibrary.TryLoadDocument(out lib, out loadStatus);
        Check("libraryLoaded", loaded && lib != null && !loadStatus.StartsWith("missing") && !loadStatus.StartsWith("parse-failed"), loadStatus);

        int total = lib != null ? lib.Count : 0;
        int m1 = 0, ext = 0, emptyName = 0;
        if (lib != null)
        {
            for (int i = 0; i < lib.Events.Count; i++)
            {
                if (lib.Events[i].IsM1) m1++; else ext++;
                if (string.IsNullOrEmpty(lib.Events[i].Name)) emptyName++;
            }
        }
        Check("libraryTotalWebSync", lib != null && lib.DeclaredEventCount >= 58 && total == lib.DeclaredEventCount
            && ext == lib.DeclaredExtensionCount && m1 == 12 && total == ext + m1,
            "total=" + total + " declaredTotal=" + (lib != null ? lib.DeclaredEventCount : -1) + " extension=" + ext
            + " declaredExt=" + (lib != null ? lib.DeclaredExtensionCount : -1) + " m1=" + m1);
        Check("uniqueIds", lib != null && lib.ById.Count == lib.Count && emptyName == 0,
            "byId=" + (lib != null ? lib.ById.Count : 0) + " emptyName=" + emptyName);

        bool m1NamesOk = lib != null && lib.ById.ContainsKey("R01") && lib.Get("R01").Name == "无人机空中喊话"
            && lib.ById.ContainsKey("T01") && lib.Get("T01").Name.Length > 0
            && lib.ById.ContainsKey("F02") && lib.ById.ContainsKey("A05");
        // M1 12 条来自 Config/Events/*.json：有一条不在 lib.M1Events 之外也算失败
        bool m1ListOk = lib != null && lib.M1Events.Count == 12;
        string r01Name = lib != null && lib.Get("R01") != null ? lib.Get("R01").Name : "(none)";
        Check("m1EventsMerged", m1NamesOk && m1ListOk, "m1List=" + (lib != null ? lib.M1Events.Count : 0) + " R01=" + r01Name);

        // 事件池：直接对照仓库 web/play/src/events46.js 的 SECTION_EVENT_POOLS 逐项比对（成员与顺序全等，不再写死长度）
        string[] secIds = { "S1", "S2", "S3", "S4", "S5" };
        Dictionary<string, List<string>> webPools = new Dictionary<string, List<string>>();
        HashSet<string> webCtxIds = new HashSet<string>(StringComparer.Ordinal);
        string webParityErr;
        bool webSrcOk = TryParseWebPoolsAndContext(out webPools, out webCtxIds, out webParityErr);
        bool poolsOk = lib != null && lib.Pools.Count == 5;
        StringBuilder poolDetail = new StringBuilder();
        int badPoolRefs = 0, poolMismatch = 0;
        if (lib != null)
        {
            for (int s = 0; s < secIds.Length; s++)
            {
                string[] pool;
                if (!lib.Pools.TryGetValue(secIds[s], out pool)) { poolsOk = false; continue; }
                poolDetail.Append(secIds[s]).Append(':').Append(pool.Length).Append(' ');
                for (int i = 0; i < pool.Length; i++) if (lib.Get(pool[i]) == null) badPoolRefs++;
                List<string> warr;
                if (!webSrcOk || !webPools.TryGetValue(secIds[s], out warr)) { poolMismatch += 1000; poolsOk = false; continue; }
                if (pool.Length != warr.Count) { poolMismatch++; poolsOk = false; }
                else
                {
                    for (int i = 0; i < pool.Length; i++) if (pool[i] != warr[i]) poolMismatch++;
                    if (poolMismatch > 0) poolsOk = false;
                }
            }
        }
        Check("sectionPools", poolsOk && webSrcOk && badPoolRefs == 0 && poolMismatch == 0,
            poolDetail.ToString().Trim() + " badRefs=" + badPoolRefs + " mismatch=" + poolMismatch + " webSrc=" + webParityErr);

        int ctxCount = lib != null ? lib.Context.Count : 0;
        int badCtxRefs = 0, ctxParityDiff = 0;
        if (lib != null)
        {
            foreach (KeyValuePair<string, EventContextRule> kv in lib.Context)
            {
                if (lib.Get(kv.Key) == null) badCtxRefs++;
                if (webSrcOk && !webCtxIds.Contains(kv.Key)) ctxParityDiff++;
            }
            if (webSrcOk) foreach (string wid in webCtxIds) if (!lib.Context.ContainsKey(wid)) ctxParityDiff++;
        }
        Check("contextRules", webSrcOk && ctxCount == webCtxIds.Count && badCtxRefs == 0 && ctxParityDiff == 0,
            "context=" + ctxCount + " webContext=" + webCtxIds.Count + " badRefs=" + badCtxRefs + " parityDiff=" + ctxParityDiff);

        // 选项 / 后果形状
        int shapeErrors = 0, choiceEvents = 0, autoEvents = 0, outcomeRows = 0;
        if (lib != null)
        {
            for (int i = 0; i < lib.Events.Count; i++)
            {
                LibraryEvent e = lib.Events[i];
                if (e.IsM1) continue;
                if (e.HasChoices)
                {
                    choiceEvents++;
                    if (e.Choices.Count < 2 || e.Outcomes.Count != e.Choices.Count) shapeErrors++;
                    for (int c = 0; c < e.Choices.Count; c++)
                    {
                        if (string.IsNullOrEmpty(e.Choices[c].Label)) shapeErrors++;
                        if (c < e.Outcomes.Count && string.IsNullOrEmpty(e.Outcomes[c].Text)) shapeErrors++;
                    }
                }
                else
                {
                    autoEvents++;
                    if (e.Outcomes.Count != 1 || string.IsNullOrEmpty(e.Outcomes[0].Text)) shapeErrors++;
                }
                outcomeRows += e.Outcomes.Count;
            }
        }
        Check("outcomeShape", shapeErrors == 0 && choiceEvents >= 22 && autoEvents >= 24 && choiceEvents + autoEvents == ext && lib != null && outcomeRows == lib.OutcomeRowCount,
            "choice=" + choiceEvents + " auto=" + autoEvents + " outcomeRows=" + outcomeRows + " shapeErrors=" + shapeErrors);

        // 默认选择 / 轮换表 / 间隔
        int defaultBad = 0, defaultMissing = 0;
        if (lib != null)
        {
            for (int i = 0; i < lib.Events.Count; i++)
            {
                LibraryEvent e = lib.Events[i];
                if (!e.HasChoices) continue;
                int dc;
                if (!lib.DefaultChoice.TryGetValue(e.Id, out dc)) defaultMissing++;
                else if (dc < 0 || dc >= e.Choices.Count) defaultBad++;
            }
            foreach (KeyValuePair<string, int> kv in lib.DefaultChoice) if (lib.Get(kv.Key) == null) defaultBad++;
        }
        Check("defaultChoiceCover", defaultBad == 0 && defaultMissing == 0, "defaults=" + (lib != null ? lib.DefaultChoice.Count : 0) + " missing=" + defaultMissing + " outOfRange=" + defaultBad);

        int cycleBad = 0;
        if (lib != null) for (int i = 0; i < lib.EventCycle.Count; i++) if (lib.Get(lib.EventCycle[i]) == null) cycleBad++;
        Check("eventCycle12", lib != null && lib.EventCycle.Count == 12 && cycleBad == 0, "cycle=" + (lib != null ? lib.EventCycle.Count : 0) + " bad=" + cycleBad);

        float[][] expectedRanges = { new[] { 10f, 15f }, new[] { 8f, 12f }, new[] { 6f, 9f }, new[] { 8f, 12f }, new[] { 8f, 12f } };
        int intervalBad = 0;
        if (lib != null)
        {
            for (int s = 0; s < secIds.Length; s++)
            {
                float[] r;
                if (!lib.Intervals.TryGetValue(secIds[s], out r) || r == null || r.Length != 2 || r[0] != expectedRanges[s][0] || r[1] != expectedRanges[s][1]) intervalBad++;
            }
        }
        Check("intervalsCover", intervalBad == 0 && lib != null && lib.Intervals.Count == 5, "bad=" + intervalBad + " intervals=" + (lib != null ? lib.Intervals.Count : 0));

        // ---------- 2. 上下文命中 ----------
        if (lib != null)
        {
            // 抽样扫描：5 段 × 多组气候，每次抽 12 个，统计路径与命中是否真的满足上下文
            string[][] climates =
            {
                new[] { "summer", "day", "clear" },
                new[] { "summer", "day", "storm" },
                new[] { "summer", "golden", "cloudy" },
                new[] { "autumn", "day", "clear" },
                new[] { "autumn", "night", "clear" },
                new[] { "winter", "late", "clear" },
                new[] { "spring", "day", "humid" },
                new[] { "spring", "day", "light-rain" }
            };
            int sampled = 0, ctxPicks = 0, relaxedPicks = 0, cyclePicks = 0, ctxViolation = 0, dupAdjacent = 0, contextSkipsTotal = 0;
            StringBuilder sampleMatrix = new StringBuilder();
            for (int s = 0; s < secIds.Length; s++)
            {
                for (int c = 0; c < climates.Length; c++)
                {
                    RideEventScheduler sched = new RideEventScheduler(lib, 20261218u);
                    string prev = null;
                    StringBuilder seq = new StringBuilder();
                    for (int n = 0; n < 12; n++)
                    {
                        EventPickResult p = sched.PickNext(secIds[s], climates[c][0], climates[c][1], climates[c][2]);
                        if (p == null) { ctxViolation++; continue; }
                        sampled++;
                        if (p.Path == "context")
                        {
                            ctxPicks++;
                            if (!lib.MatchesClimate(p.Id, climates[c][0], climates[c][1], climates[c][2])) ctxViolation++;
                            if (p.Scanned > 1) contextSkipsTotal += (p.Scanned - 1);
                        }
                        else if (p.Path == "relaxed") relaxedPicks++;
                        else if (p.Path == "cycle") cyclePicks++;
                        if (prev != null && prev == p.Id) dupAdjacent++;
                        prev = p.Id;
                        if (n < 4) seq.Append(p.Id).Append(p.Path == "context" ? "" : "(" + p.Path + ")").Append(' ');
                    }
                    sampleMatrix.Append(secIds[s]).Append('/').Append(climates[c][0]).Append('/').Append(climates[c][1]).Append('/').Append(climates[c][2])
                        .Append(" => ").Append(seq.ToString().Trim()).Append('\n');
                }
            }
            _matrix.Add(sampleMatrix.ToString());
            Check("contextSweepNoViolation", sampled == 5 * 8 * 12 && ctxPicks > 200 && ctxViolation == 0 && dupAdjacent == 0,
                "sampled=" + sampled + " context=" + ctxPicks + " relaxed=" + relaxedPicks + " cycle=" + cyclePicks
                + " ctxViolation=" + ctxViolation + " dupAdjacent=" + dupAdjacent + " filteredSkips=" + contextSkipsTotal);
            Check("contextFilterActuallyFilters", contextSkipsTotal >= 5, "filteredSkips=" + contextSkipsTotal);

            // 语义断言：某事件在符合条件的抽样里出现、在不符合的抽样里绝不出现
            Check("ctxW05SummerNotWinter", Seen(lib, "S3", 80, "summer", "day", "clear", "W05", true) && Seen(lib, "S3", 80, "winter", "day", "clear", "W05", false),
                "W05(夏·白天·晴) summer=" + Seen(lib, "S3", 80, "summer", "day", "clear", "W05", true) + " winter=" + Seen(lib, "S3", 80, "winter", "day", "clear", "W05", true));
            Check("ctxP11RainOnly", Seen(lib, "S4", 80, "summer", "day", "storm", "P11", true) && Seen(lib, "S4", 80, "summer", "day", "clear", "P11", false),
                "P11(雨天卖伞·S4池) storm=" + Seen(lib, "S4", 80, "summer", "day", "storm", "P11", true) + " clear=" + Seen(lib, "S4", 80, "summer", "day", "clear", "P11", true));
            Check("ctxW09WinterOnly", Seen(lib, "S3", 80, "winter", "day", "clear", "W09", true) && Seen(lib, "S3", 80, "summer", "day", "clear", "W09", false),
                "W09(冬日湿冷) winter=" + Seen(lib, "S3", 80, "winter", "day", "clear", "W09", true) + " summer=" + Seen(lib, "S3", 80, "summer", "day", "clear", "W09", true));
            Check("ctxF09AutumnOnly", Seen(lib, "S3", 80, "autumn", "day", "clear", "F09", true) && Seen(lib, "S3", 80, "spring", "day", "clear", "F09", false),
                "F09(秋日晴空) autumn=" + Seen(lib, "S3", 80, "autumn", "day", "clear", "F09", true) + " spring=" + Seen(lib, "S3", 80, "spring", "day", "clear", "F09", true));

            RideEventScheduler first = new RideEventScheduler(lib);
            EventPickResult p1 = first.PickNext("S2", "summer", "day", "storm");
            Check("firstPickS2", p1 != null && p1.Id == "T05" && p1.Path == "context" && p1.PoolKey == "S2",
                p1 == null ? "null" : "id=" + p1.Id + " path=" + p1.Path + " pool=" + p1.PoolKey + " scanned=" + p1.Scanned);

            RideEventScheduler r = new RideEventScheduler(lib);
            int rollBad = 0;
            for (int s = 0; s < secIds.Length; s++)
            {
                RideEventScheduler rs = new RideEventScheduler(lib, (uint)(1000 + s));
                for (int i = 0; i < 40; i++)
                {
                    float v = rs.RollIntervalSeconds(secIds[s]);
                    if (v < expectedRanges[s][0] - 0.001f || v > expectedRanges[s][1] + 0.001f) rollBad++;
                }
            }
            Check("intervalRangeRolls", rollBad == 0, "rolls=200 bad=" + rollBad);
        }
        else
        {
            Check("contextSweepNoViolation", false, "lib=null");
            Check("contextFilterActuallyFilters", false, "lib=null");
            Check("ctxW05SummerNotWinter", false, "lib=null");
            Check("ctxP11RainOnly", false, "lib=null");
            Check("ctxW09WinterOnly", false, "lib=null");
            Check("ctxF09AutumnOnly", false, "lib=null");
            Check("firstPickS2", false, "lib=null");
            Check("intervalRangeRolls", false, "lib=null");
        }

        // ---------- 3. 回落规则（迷你事件库，与正式库隔离） ----------
        string miniBothContext = "{\"events\":["
            + "{\"id\":\"X1\",\"name\":\"甲\",\"mode\":\"auto\",\"outcomes\":[{\"text\":\"a\",\"status\":0}]},"
            + "{\"id\":\"X2\",\"name\":\"乙\",\"mode\":\"choice\",\"choices\":[{\"id\":\"X2-C1\",\"label\":\"一\"},{\"id\":\"X2-C2\",\"label\":\"二\"}],\"outcomes\":[{\"text\":\"b\",\"status\":0},{\"text\":\"c\",\"status\":0}]}],"
            + "\"context\":{\"X1\":{\"seasons\":[\"winter\"]},\"X2\":{\"seasons\":[\"winter\"]}},"
            + "\"pools\":{\"S9\":[\"X1\",\"X2\"]},\"defaultChoice\":{\"X2\":1},\"eventCycle\":[\"X1\",\"X2\"],\"intervals\":{\"S9\":[3,5]},\"m1Events\":[]}";
        EventLibrary mini1;
        string miniErr1;
        bool mini1Ok = EventLibrary.TryParse(miniBothContext, out mini1, out miniErr1);
        RideEventScheduler s1 = mini1Ok ? new RideEventScheduler(mini1) : null;
        EventPickResult f1 = s1 != null ? s1.PickNext("S9", "summer", "day", "clear") : null;
        EventPickResult f2 = s1 != null ? s1.PickNext("S9", "summer", "day", "clear") : null;
        EventPickResult f3 = s1 != null ? s1.PickNext("S9", "winter", "day", "clear") : null;
        bool relaxedOk = f1 != null && f1.Id == "X1" && f1.Path == "relaxed" && f1.Scanned == 3
            && f2 != null && f2.Id == "X2" && f2.Path == "relaxed"
            && f3 != null && f3.Id == "X1" && f3.Path == "context";
        Check("fallbackRelaxed", relaxedOk, mini1Ok
            ? ("f1=" + Describe(f1) + " f2=" + Describe(f2) + " f3=" + Describe(f3))
            : ("mini parse failed: " + miniErr1));

        string miniCycle = "{\"events\":[{\"id\":\"X1\",\"name\":\"甲\",\"mode\":\"auto\",\"outcomes\":[{\"text\":\"a\"}]},{\"id\":\"X2\",\"name\":\"乙\",\"mode\":\"auto\",\"outcomes\":[{\"text\":\"b\"}]}],"
            + "\"context\":{},\"pools\":{\"S9\":[\"X1\"]},\"defaultChoice\":{},\"eventCycle\":[\"X2\",\"X1\"],\"intervals\":{},\"m1Events\":[]}";
        EventLibrary mini2;
        string miniErr2;
        bool mini2Ok = EventLibrary.TryParse(miniCycle, out mini2, out miniErr2);
        RideEventScheduler s2 = mini2Ok ? new RideEventScheduler(mini2) : null;
        EventPickResult c1 = s2 != null ? s2.PickNext("S9", "summer", "day", "clear") : null;
        EventPickResult c2 = s2 != null ? s2.PickNext("S9", "summer", "day", "clear") : null;
        bool cycleOk = c1 != null && c1.Id == "X1" && c1.Path == "context" && c2 != null && c2.Path == "cycle" && c2.Id == "X2";
        Check("fallbackCycle", cycleOk, mini2Ok ? ("c1=" + Describe(c1) + " c2=" + Describe(c2)) : ("mini parse failed: " + miniErr2));

        if (lib != null)
        {
            RideEventScheduler s3 = new RideEventScheduler(lib);
            EventPickResult n1 = s3.PickNext("S2", null, null, null);
            Check("plainPickNoContext", n1 != null && n1.Id == "T05" && n1.Path == "plain", "n1=" + Describe(n1));
        }
        else Check("plainPickNoContext", false, "lib=null");

        // ---------- 4. 7 结局 ----------
        EndingRuleSet rules;
        string endingStatus;
        bool endingsLoaded = EndingRuleSet.TryLoadDocument(out rules, out endingStatus);
        string expectedIds = "no-ride,fines,push-home,rough,midnight-snack,decent,ordinary";
        string gotIds = string.Empty;
        if (rules != null)
        {
            List<string> ids = new List<string>();
            for (int i = 0; i < rules.Endings.Count; i++) ids.Add(rules.Endings[i].Id);
            gotIds = string.Join(",", ids.ToArray());
        }
        Check("endingsLoaded7", endingsLoaded && rules != null && rules.Endings.Count == 7 && gotIds == expectedIds, endingStatus + " ids=" + gotIds);

        if (rules != null)
        {
            int failing = 0;
            // ① 七条结局各命中一次
            failing += ExpectEnding(rules, "no-ride", Make(3, 80, 50, 0, 80, 1125, false), "摔车 3 次");
            failing += ExpectEnding(rules, "push-home", Make(0, 0, 50, 0, 80, 1125, false), "电量 0");
            failing += ExpectEnding(rules, "push-home", Make(0, 80, -1, 0, 80, 1125, false), "钱包 -1");
            failing += ExpectEnding(rules, "fines", Make(0, 80, 100, 2, 80, 1125, false), "罚款 2 次");
            failing += ExpectEnding(rules, "rough", Make(0, 80, 100, 0, 29, 1125, false), "心态 29");
            failing += ExpectEnding(rules, "midnight-snack", Make(0, 80, 100, 0, 60, 1170, true), "心态 60 + 夜宵局 + 19:30");
            failing += ExpectEnding(rules, "decent", Make(0, 80, 100, 0, 70, 1170, false), "心态 70 + 无罚款 + 19:30");
            failing += ExpectEnding(rules, "ordinary", Make(0, 80, 100, 0, 69, 1125, false), "心态 69 无罚款 → 平凡");
            failing += ExpectEnding(rules, "decent", Make(0, 80, 100, 0, 70, 1125, false), "心态 70 无罚款 18:45 → 体面");
            Check("endingCases", failing == 0 && _endingRows.Count == 9, "rows=" + _endingRows.Count + " unexpected=" + failing);

            // ② 优先级与边界
            int pf = 0;
            pf += ExpectEnding(rules, "no-ride", Make(3, 0, -5, 5, 10, 1300, false), "优先级：摔车 > 其余全部");
            // 2026-12-22 对齐 Web sim.js computeEnding：罚款≥2 优先于推车（旧顺序导致两次罚款钱包必负时罚款单不可达）
            pf += ExpectEnding(rules, "fines", Make(0, 50, -50, 2, 50, 1200, false), "优先级：罚款单 > 推车（钱包负且罚款2仍可达）");
            pf += ExpectEnding(rules, "fines", Make(0, 0, -50, 9, 10, 1300, false), "优先级：罚款单 > 推车（零电多罚）");
            pf += ExpectEnding(rules, "push-home", Make(0, 50, -50, 1, 50, 1200, false), "单次罚款欠费钱包<0仍走推车");
            pf += ExpectEnding(rules, "fines", Make(0, 50, 10, 2, 10, 1300, false), "优先级：罚款单 > 狼狈");
            pf += ExpectEnding(rules, "rough", Make(0, 50, 10, 0, 29, 1170, true), "优先级：狼狈 > 夜宵局");
            pf += ExpectEnding(rules, "midnight-snack", Make(0, 50, 10, 0, 70, 1170, true), "优先级：夜宵局 > 体面");
            pf += ExpectEnding(rules, "ordinary", Make(0, 50, 10, 0, 60, 1171, true), "夜宵局超 19:30 → 心态 60 → 平凡");
            pf += ExpectEnding(rules, "ordinary", Make(0, 50, 10, 0, 70, 1171, false), "体面超 19:30 → 平凡");
            pf += ExpectEnding(rules, "ordinary", Make(0, 50, 10, 1, 90, 1100, true), "有 1 次罚款 → 无体面/夜宵局 → 平凡");
            pf += ExpectEnding(rules, "ordinary", Make(0, 50, 10, 0, 59, 1100, true), "心态 59 有夜宵局 → 未到 60 仍平凡");
            Check("endingPriorityAndEdges", pf == 0, "unexpected=" + pf);

            string subDecent;
            EndingDef decent = rules.Get("decent");
            EndingEvaluator.Evaluate(rules, Make(0, 50, 10, 0, 75, 1170, false), out subDecent);
            string subFines;
            EndingEvaluator.Evaluate(rules, Make(0, 50, 10, 3, 75, 1170, false), out subFines);
            Check("endingTextFormat", EndingEvaluator.FormatClock(1170) == "19:30" && EndingEvaluator.FormatClock(1425) == "23:45"
                && EndingEvaluator.FormatClock(1440) == "00:00" && decent != null && subDecent.StartsWith("19:30 到家。没被罚")
                && subFines.Contains("被罚了 3 次"),
                "clock1170=" + EndingEvaluator.FormatClock(1170) + " clock1440=" + EndingEvaluator.FormatClock(1440) + " decent=" + (subDecent ?? "(null)") + " | fines=" + (subFines ?? "(null)"));
        }
        else
        {
            Check("endingCases", false, "rules=null");
            Check("endingPriorityAndEdges", false, "rules=null");
            Check("endingTextFormat", false, "rules=null");
        }

        // ---------- 汇总写出 ----------
        int failed = 0;
        JsonValue checksObj = JsonValue.NewObject();
        JsonValue details = JsonValue.NewArray();
        for (int i = 0; i < _order.Count; i++)
        {
            string k = _order[i];
            bool ok = _pass[k];
            if (!ok) failed++;
            checksObj.Set(k, JsonValue.Bool(ok));
            JsonValue o = JsonValue.NewObject();
            o.Set("key", JsonValue.String(k));
            o.Set("pass", JsonValue.Bool(ok));
            o.Set("detail", JsonValue.String(_detail[k]));
            details.Add(o);
        }

        JsonValue root = JsonValue.NewObject();
        root.Set("probe", JsonValue.String("WinEventProbe"));
        root.Set("generatedAt", JsonValue.String(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")));
        root.Set("pass", JsonValue.Bool(failed == 0));
        root.Set("checks", checksObj);
        root.Set("checkCount", JsonValue.Number(_order.Count));
        root.Set("failed", JsonValue.Number(failed));
        if (lib != null)
        {
            JsonValue lj = JsonValue.NewObject();
            lj.Set("source", JsonValue.String(loadStatus.StartsWith("source=bundle") ? "bundle" : "file"));
            lj.Set("total", JsonValue.Number(lib.Count));
            lj.Set("extension", JsonValue.Number(ext));
            lj.Set("m1", JsonValue.Number(m1));
            lj.Set("choiceEvents", JsonValue.Number(choiceEvents));
            lj.Set("autoEvents", JsonValue.Number(autoEvents));
            lj.Set("outcomeRows", JsonValue.Number(outcomeRows));
            lj.Set("contextRules", JsonValue.Number(ctxCount));
            lj.Set("eventCycle", JsonValue.Number(lib.EventCycle.Count));
            lj.Set("defaultChoice", JsonValue.Number(lib.DefaultChoice.Count));
            JsonValue pools = JsonValue.NewObject();
            for (int s = 0; s < secIds.Length; s++)
            {
                string[] pool;
                pools.Set(secIds[s], JsonValue.Number(lib.Pools.TryGetValue(secIds[s], out pool) ? pool.Length : 0));
            }
            lj.Set("pools", pools);
            root.Set("library", lj);
        }
        JsonValue matrix = JsonValue.NewArray();
        for (int i = 0; i < _matrix.Count; i++) matrix.Add(JsonValue.String(_matrix[i]));
        root.Set("contextSamples", matrix);
        JsonValue endings = JsonValue.NewArray();
        for (int i = 0; i < _endingRows.Count; i++) endings.Add(JsonValue.String(_endingRows[i]));
        root.Set("endings", endings);
        root.Set("checkDetails", details);

        Directory.CreateDirectory(OutDir);
        string outPath = Path.Combine(OutDir, "win-event-probe.json");
        File.WriteAllText(outPath, root.ToJson() + "\n", new UTF8Encoding(false));
        Debug.Log(Marker + " 探针结束：pass=" + (failed == 0) + " checks=" + _order.Count + " failed=" + failed + " → " + outPath);
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }

    private static string Describe(EventPickResult p)
    {
        return p == null ? "null" : (p.Id + "/" + p.Path + "/scanned=" + p.Scanned);
    }

    private static bool TryParseWebPoolsAndContext(out Dictionary<string, List<string>> pools, out HashSet<string> ctxIds, out string detail)
    {
        pools = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        ctxIds = new HashSet<string>(StringComparer.Ordinal);
        string webJs = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "web", "play", "src", "events46.js"));
        if (!File.Exists(webJs)) { detail = "missing " + webJs; return false; }
        string text = File.ReadAllText(webJs);
        int pIdx = text.IndexOf("export const SECTION_EVENT_POOLS", StringComparison.Ordinal);
        int pEnd = pIdx >= 0 ? text.IndexOf("};", pIdx, StringComparison.Ordinal) : -1;
        if (pIdx < 0 || pEnd < 0) { detail = "SECTION_EVENT_POOLS block not found"; return false; }
        string pBlock = text.Substring(pIdx, pEnd - pIdx);
        string[] secIds = { "S1", "S2", "S3", "S4", "S5" };
        for (int s = 0; s < secIds.Length; s++)
        {
            var m = System.Text.RegularExpressions.Regex.Match(pBlock, secIds[s] + @"\s*:\s*\[([^\]]*)\]");
            if (!m.Success) { detail = "pool " + secIds[s] + " not found"; return false; }
            var list = new List<string>();
            foreach (System.Text.RegularExpressions.Match im in System.Text.RegularExpressions.Regex.Matches(m.Groups[1].Value, @"[A-Z]+\d+"))
                list.Add(im.Value);
            pools[secIds[s]] = list;
        }
        int cIdx = text.IndexOf("export const EVENT_CONTEXT", StringComparison.Ordinal);
        int cEnd = cIdx >= 0 ? text.IndexOf("\n};", cIdx, StringComparison.Ordinal) : -1;
        if (cIdx < 0 || cEnd < 0) { detail = "EVENT_CONTEXT block not found"; return false; }
        string cBlock = text.Substring(cIdx, cEnd - cIdx);
        foreach (System.Text.RegularExpressions.Match km in System.Text.RegularExpressions.Regex.Matches(cBlock, @"\b([A-Z]+\d+)\s*:"))
            ctxIds.Add(km.Groups[1].Value);
        detail = "ok pools=" + pools.Count + " ctx=" + ctxIds.Count;
        return pools.Count == 5 && ctxIds.Count > 0;
    }

    private static EndingInput Make(int crashes, int battery, int wallet, int fines, int status, int clockMinutes, bool snack)
    {
        EndingInput i = new EndingInput();
        i.Crashes = crashes; i.Battery = battery; i.Wallet = wallet; i.Fines = fines; i.Status = status; i.ClockMinutes = clockMinutes; i.HasMidnightSnack = snack;
        return i;
    }

    private static int ExpectEnding(EndingRuleSet rules, string expectedId, EndingInput input, string label)
    {
        string sub;
        EndingDef got = EndingEvaluator.Evaluate(rules, input, out sub);
        string gotId = got != null ? got.Id : "(null)";
        bool ok = gotId == expectedId;
        _endingRows.Add((ok ? "PASS " : "FAIL ") + label + " → expect=" + expectedId + " got=" + gotId + " sub=" + (sub ?? string.Empty));
        return ok ? 0 : 1;
    }

    /// <summary>在指定段与气候下连续抽 draws 次，统计某事件是否出现过。</summary>
    private static bool Seen(EventLibrary lib, string section, int draws, string season, string time, string condition, string eventId, bool expectPresent)
    {
        RideEventScheduler sched = new RideEventScheduler(lib, 20261218u);
        bool seen = false;
        for (int i = 0; i < draws; i++)
        {
            EventPickResult p = sched.PickNext(section, season, time, condition);
            if (p == null) continue;
            if (p.Id == eventId)
            {
                // 若通过 relaxed 回落抽到不算「上下文命中」
                if (p.Path == "context") seen = true;
            }
        }
        return expectPresent ? seen : !seen;
    }
}