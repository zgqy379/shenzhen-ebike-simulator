using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using SZDQ.RulesCore;

namespace SZDQ.MicroResponseSelfTest
{
    /// <summary>
    /// W4 / ES-003 / ES-004 / ES-005 微应对与 M1 12 事件可触发独立离线自测。
    /// 不改动 mainline-selftest（24 项基线保持原样），不改任何判据阈值与数值。
    /// </summary>
    public static class Program
    {
        private static readonly string[] M1Ids = { "T01", "T02", "T03", "T04", "R01", "R02", "R05", "R06", "W01", "A05", "F01", "F02" };
        private static readonly string[] MicroIds = { "T01", "R06", "W01", "F01", "F02" };
        private static readonly string[] PoolM1Ids = { "T01", "T02", "T03", "T04", "R02", "R05", "W01", "A05", "F01", "F02" };

        private static int _passed;
        private static readonly List<string> _failures = new List<string>();
        private static readonly List<Dictionary<string, object>> _checkRows = new List<Dictionary<string, object>>();
        private static readonly Dictionary<string, object> _metrics = new Dictionary<string, object>();

        public static int Main(string[] args)
        {
            string configDir = null, outDir = null;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "--config") configDir = args[i + 1];
                if (args[i] == "--out") outDir = args[i + 1];
            }
            if (configDir == null) configDir = FindConfigDir();
            if (configDir == null)
            {
                Console.Error.WriteLine("[micro-selftest] 找不到 game/Assets/Config，用 --config 指定");
                return 2;
            }

            var texts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string f in Directory.GetFiles(configDir, "*.json", SearchOption.AllDirectories))
            {
                string key = f.Substring(configDir.Length).TrimStart('\\', '/').Replace('\\', '/');
                texts[key] = File.ReadAllText(f, Encoding.UTF8);
            }

            const float routeTotal = 7773.7f;
            MainlineContent content = null;
            RunGuard("content.load", () => { content = MainlineContent.Load(texts, routeTotal); });

            if (content != null)
            {
                CheckContentRules(content);
                CheckPerMicroZeroSideEffects(content);
                CheckControlParityLongRun(content);
                CheckNegativeGuards(content);
                CheckTamperRejection(texts, routeTotal);
                CheckOrganicTriggers(content);
            }

            string reportDir = outDir ?? Path.Combine(Directory.GetCurrentDirectory(), "micro-selftest-out");
            Directory.CreateDirectory(reportDir);
            var report = new Dictionary<string, object>
            {
                ["pass"] = _failures.Count == 0 && _passed > 0,
                ["passedCount"] = _passed,
                ["totalCount"] = _passed + _failures.Count,
                ["failedCount"] = _failures.Count,
                ["failures"] = _failures.ToArray(),
                ["metrics"] = _metrics,
                ["checks"] = _checkRows.ToArray(),
                ["note"] = "W4 微应对只改即时字幕/音效/镜头反馈，不改数值/结算/横幅计时/ChoiceModalOpen/RNG；12 事件自然触发用例零手动 TriggerEvent。"
            };
            File.WriteAllText(Path.Combine(reportDir, "micro-response-selftest.json"),
                ToJson(report, 0) + "\n", new UTF8Encoding(false));

            Console.WriteLine("========================================");
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "[micro-selftest] 通过 {0} / {1}，失败 {2}", _passed, _passed + _failures.Count, _failures.Count));
            foreach (string f in _failures) Console.WriteLine("  [FAIL] " + f);
            return _failures.Count == 0 && _passed > 0 ? 0 : 1;
        }

        private static void CheckContentRules(MainlineContent content)
        {
            var breakdown = new List<string>();
            bool allIdsPresent = true, m1Count12 = true, allTwo = true, microShapeOk = true, nonMicroOk = true;
            int m1Count = 0;
            var microSet = new HashSet<string>(MicroIds, StringComparer.Ordinal);
            for (int i = 0; i < M1Ids.Length; i++)
                if (!content.ById.TryGetValue(M1Ids[i], out SessionEventDef e0) || !e0.IsM1) allIdsPresent = false;
            for (int i = 0; i < content.Events.Count; i++) if (content.Events[i].IsM1) m1Count++;
            m1Count12 = m1Count == 12;

            for (int i = 0; i < M1Ids.Length; i++)
            {
                SessionEventDef e;
                if (!content.ById.TryGetValue(M1Ids[i], out e) || e == null) { allTwo = false; continue; }
                int total = e.Choices.Count + e.MicroResponses.Count;
                breakdown.Add(e.Id + ":" + e.Choices.Count + "+" + e.MicroResponses.Count + "=" + total);
                if (total < 2) allTwo = false;
                if (microSet.Contains(e.Id))
                {
                    if (e.HasChoices || e.MicroResponses.Count < 2) microShapeOk = false;
                }
                else if (!e.HasChoices || e.Choices.Count < 2 || e.MicroResponses.Count != 0)
                {
                    nonMicroOk = false;
                }
                for (int j = 0; j < e.MicroResponses.Count; j++)
                {
                    MicroResponseDef m = e.MicroResponses[j];
                    if (m == null || m.AffectsOutcome || string.IsNullOrEmpty(m.Action)
                        || (string.IsNullOrEmpty(m.SubtitleMonologue) && string.IsNullOrEmpty(m.Text)))
                        microShapeOk = false;
                }
            }
            _metrics["m1ResponseBreakdown"] = string.Join(", ", breakdown.ToArray());
            Check("content.all12M1IdsMergedWithIsM1Flag", allIdsPresent && m1Count12, "isM1Count=" + m1Count + " allPresent=" + allIdsPresent);
            Check("content.ES003_everyM1HasAtLeast2Responses", allTwo, string.Join(", ", breakdown.ToArray()));
            Check("content.W4_fiveAutoEventsHaveMicroAndOthersKeepChoices", microShapeOk && nonMicroOk,
                "fiveAutoMicroShapeOk=" + microShapeOk + " otherSevenChoicesOnlyOk=" + nonMicroOk);
        }

        private static void CheckPerMicroZeroSideEffects(MainlineContent content)
        {
            var failures = new List<string>();
            var detail = new List<string>();
            foreach (string id in MicroIds)
            {
                SessionEventDef ev = content.ById[id];
                for (int mi = 0; mi < ev.MicroResponses.Count; mi++)
                {
                    string tag = id + "#" + mi;
                    var s = new CityMainlineSession(content, 777u);
                    var snap = BaseSnap(2000f, 50, 74, 80f, 18f * 3600f + 20f * 60f);
                    List<MainlineOutcomeResult> imm;
                    if (!s.TriggerEventByIdWithOutcomes(id, "selftest-isolated", snap, out imm) || !s.AutoBannerOpen || s.ChoiceModalOpen)
                    {
                        failures.Add(tag + " trigger auto banner failed");
                        continue;
                    }
                    ApplyAll(snap, imm);
                    int wBefore = snap.Wallet, moodBefore = snap.Mood, finesBefore = 0, resolvedBefore = s.EventsResolved;
                    float batBefore = snap.Battery, clockBefore = snap.ClockSec, leftBefore = s.ChoicesLeftSec, durBefore = s.ChoiceDurationSec;
                    string lastText = s.LastResolvedText, lastId = s.LastResolvedEventId, evId = s.ActiveEventId;
                    string weatherBefore = s.CurrentWeatherId;
                    int chronCount = snap.Chronicle.Count, resolvedLogCount = s.ResolvedLog.Count;

                    // 同一微应对连续调用两次（M0 OfferMicro 口径：可重复给即时反馈，无副作用叠加）
                    for (int rep = 0; rep < 2; rep++)
                    {
                        MicroResponseResult mr;
                        bool ok = s.OfferActiveMicroResponse(mi, out mr);
                        if (!ok || mr == null) { failures.Add(tag + " OfferActiveMicroResponse returned false at rep " + rep); break; }
                        if (string.IsNullOrEmpty(mr.FeedbackText) || string.IsNullOrEmpty(mr.Action)
                            || mr.WalletDelta != 0 || mr.StatusDelta != 0 || mr.TimeDeltaSec != 0)
                            failures.Add(tag + " micro result fields/deltas invalid");
                    }
                    if (snap.Wallet != wBefore || snap.Mood != moodBefore || Math.Abs(snap.Battery - batBefore) > 1e-4f
                        || Math.Abs(snap.ClockSec - clockBefore) > 1e-3f || snap.Chronicle.Count != chronCount
                        || s.CurrentWeatherId != weatherBefore) failures.Add(tag + " snapshot numeric/weather/chronicle mutated");
                    if (s.EventsResolved != resolvedBefore || s.ResolvedLog.Count != resolvedLogCount
                        || s.LastResolvedText != lastText || s.LastResolvedEventId != lastId
                        || s.ActiveEventId != evId || !s.AutoBannerOpen || s.ChoiceModalOpen
                        || Math.Abs(s.ChoicesLeftSec - leftBefore) > 1e-4f || Math.Abs(s.ChoiceDurationSec - durBefore) > 1e-4f)
                        failures.Add(tag + " event lifecycle/modal/timer/resolution state mutated");
                    if (!s.IsMicroResponseUsed(mi) || s.CurrentBannerMicroFeedback != s.LastMicroResponseText)
                        failures.Add(tag + " micro UI state not tracked");
                    if (finesBefore != 0) failures.Add(tag + " unreachable fine guard");
                    detail.Add(tag + " ok");
                }
            }
            int expectedTotal = 0;
            foreach (string mid in MicroIds) expectedTotal += content.ById[mid].MicroResponses.Count;
            _metrics["isolatedMicroCasesExpected"] = expectedTotal;
            _metrics["isolatedMicroCasesExecuted"] = detail.Count;
            Check("micro.eachOfAllMicroIndicesRepeatableAndZeroSideEffect", failures.Count == 0 && detail.Count == expectedTotal && expectedTotal >= 12,
                "cases=" + detail.Count + " failures=" + (failures.Count > 0 ? string.Join(" | ", failures.ToArray()) : "0"));
        }

        private static void CheckControlParityLongRun(MainlineContent content)
        {
            var sA = new CityMainlineSession(content, 20261224u);
            var sB = new CityMainlineSession(content, 20261224u);
            var snapA = BaseSnap(30f, 50, 74, 90f, 17f * 3600f + 25f * 60f);
            var snapB = BaseSnap(30f, 50, 74, 90f, 17f * 3600f + 25f * 60f);
            snapA.AutoEventsEnabled = true; snapB.AutoEventsEnabled = true;
            int microOfferedB = 0, microAcceptedB = 0;
            SessionEventDef lastBannerEvB = null;
            float bannerAgeB = 0f;

            for (int step = 0; step < 108000; step++) // 10800 s（3 小时）自然模拟骑行（City 池间隔 30–70 s/次），同种子
            {
                float dt = 0.1f;
                // 让车速与里程沿真实限速平稳推进（同种子、同一公式喂给 A/B）
                float limitA = sA.ComputeRiderSpeedLimitKmh(snapA.Battery, snapA.Wallet < 0);
                float nextKmhA = snapA.SpeedKmh < limitA ? Math.Min(limitA, snapA.SpeedKmh + 0.45f) : Math.Max(limitA, snapA.SpeedKmh - 1.2f);
                snapA.SpeedKmh = nextKmhA;
                snapB.SpeedKmh = nextKmhA;
                float move = nextKmhA / 3.6f * dt;
                snapA.RouteS = 30f + ((snapA.RouteS - 30f + move) % 7680f);
                snapB.RouteS = snapA.RouteS;
                snapA.Battery = Math.Max(18f, snapA.Battery - move / 100f * 0.6f);
                snapB.Battery = snapA.Battery;
                // 时钟以 20 倍速推进，使 golden/blue/night/day 等时段窗口在自然模拟内循环覆盖
                snapA.ClockSec += dt * 20f;
                snapB.ClockSec = snapA.ClockSec;

                ApplyAll(snapA, sA.Tick(dt, snapA));
                ApplyAll(snapB, sB.Tick(dt, snapB));

                // 两个会话以完全相同的确定策略回答选择弹窗（绝不读微应对字段）
                AnswerModalIdentical(sA, snapA);
                AnswerModalIdentical(sB, snapB);

                // 只有 B 在自动横幅窗口内做微应对：每次横幅周期的固定偏移做 2 次
                if (!sB.AutoBannerOpen) { lastBannerEvB = null; bannerAgeB = 0f; }
                else
                {
                    if (!ReferenceEquals(lastBannerEvB, sB.ActiveEvent))
                    {
                        lastBannerEvB = sB.ActiveEvent; bannerAgeB = 0f;
                    }
                    bannerAgeB += dt;
                    int mc = sB.ActiveMicroResponseCount;
                    int microIdx = -1;
                    for (int k = 0; k < mc; k++)
                        if (!sB.IsMicroResponseUsed(k) && bannerAgeB >= 0.4f + k * 0.6f) { microIdx = k; break; }
                    if (microIdx >= 0 && mc > 0)
                    {
                        MicroResponseResult mr;
                        microOfferedB++;
                        if (sB.OfferActiveMicroResponse(microIdx, out mr)) microAcceptedB++;
                    }
                }
            }

            bool sameResolved = sA.ResolvedLog.Count == sB.ResolvedLog.Count;
            int firstDiff = -1;
            if (sameResolved)
            {
                for (int i = 0; i < sA.ResolvedLog.Count; i++)
                {
                    var a = sA.ResolvedLog[i];
                    var b = sB.ResolvedLog[i];
                    if (a.EventId != b.EventId || a.ChoiceId != b.ChoiceId || a.WalletDelta != b.WalletDelta
                        || a.StatusDelta != b.StatusDelta || a.TimeDeltaSec != b.TimeDeltaSec || a.BatteryAfter != b.BatteryAfter
                        || a.ChronicleUnlock != b.ChronicleUnlock || a.WeatherAfter != b.WeatherAfter
                        || a.FineDelta != b.FineDelta || a.CrashDelta != b.CrashDelta || a.IsTimeout != b.IsTimeout)
                    { sameResolved = false; firstDiff = i; break; }
                }
            }
            bool sameFinalSnap = snapA.Wallet == snapB.Wallet && snapA.Mood == snapB.Mood
                && Math.Abs(snapA.Battery - snapB.Battery) < 1e-3f && Math.Abs(snapA.ClockSec - snapB.ClockSec) < 1e-3f
                && snapA.Chronicle.Count == snapB.Chronicle.Count && sA.CurrentWeatherId == sB.CurrentWeatherId;

            _metrics["controlParityResolvedCountA"] = sA.ResolvedLog.Count;
            _metrics["controlParityResolvedCountB"] = sB.ResolvedLog.Count;
            _metrics["controlParityMicroAttemptsB"] = microOfferedB;
            _metrics["controlParityMicroAcceptedB"] = microAcceptedB;
            Check("parity.AntiVacuous_microActuallyOfferedManyTimes", microAcceptedB >= 50,
                "microAcceptedB=" + microAcceptedB + " attempts=" + microOfferedB);
            Check("parity.ES005_controlVsHeavyMicro_ResolvedLogIdentical", sameResolved && sB.ResolvedLog.Count > 20,
                "resolvedA=" + sA.ResolvedLog.Count + " resolvedB=" + sB.ResolvedLog.Count + " firstDiff=" + firstDiff);
            Check("parity.ES005_finalWalletMoodBatteryClockWeatherChronicleIdentical", sameFinalSnap,
                "A wallet/mood/bat/chron=" + snapA.Wallet + "/" + snapA.Mood + "/" + snapA.Battery.ToString("0.0") + "/" + snapA.Chronicle.Count
                + " B=" + snapB.Wallet + "/" + snapB.Mood + "/" + snapB.Battery.ToString("0.0") + "/" + snapB.Chronicle.Count);
        }

        private static void CheckNegativeGuards(MainlineContent content)
        {
            var s = new CityMainlineSession(content, 99u);
            var snap = BaseSnap(2000f, 50, 74, 80f, 18f * 3600f + 20f * 60f);
            MicroResponseResult r0;
            bool idleFalse = !s.OfferActiveMicroResponse(0, out r0) && r0 == null;

            s.TriggerEventById("R01", "selftest-choice-modal", snap);
            int modalChoices = s.ActiveChoiceCount;
            bool modalBlocked = s.ChoiceModalOpen && !s.OfferActiveMicroResponse(0, out r0) && !s.OfferActiveMicroResponse(-1, out r0)
                && s.ChoiceModalOpen && s.ActiveChoiceCount == modalChoices;
            MainlineOutcomeResult cr;
            bool choiceStillWorks = s.ChooseActiveOption(0, snap, out cr, false) && cr != null && !s.ChoiceModalOpen;

            s.TriggerEventById("T01", "selftest-auto", snap);
            int usedBefore = s.MicroResponsesUsed;
            bool oobFalse = !s.OfferActiveMicroResponse(-1, out r0) && !s.OfferActiveMicroResponse(99, out r0)
                && s.MicroResponsesUsed == usedBefore;
            s.DismissAutoBanner();
            bool dismissedFalse = !s.AutoBannerOpen && !s.OfferActiveMicroResponse(0, out r0);

            Check("guard.idleOutOfRangeChoiceModalAndDismissedAllRejected",
                idleFalse && modalBlocked && choiceStillWorks && oobFalse && dismissedFalse,
                "idle=" + idleFalse + " modal=" + modalBlocked + " choiceAfter=" + choiceStillWorks + " oob=" + oobFalse + " dismissed=" + dismissedFalse);
        }

        private static void CheckTamperRejection(Dictionary<string, string> baseTexts, float routeTotal)
        {
            var t1 = new Dictionary<string, string>(baseTexts, StringComparer.Ordinal);
            string t01raw = t1["Events/T01.json"];
            if (!t01raw.Contains("\"affectsOutcome\": false")) { Check("tamper.T01_fixtureHasAffectsOutcomeFalse", false, "anchor missing"); return; }
            t1["Events/T01.json"] = t01raw.Replace("\"affectsOutcome\": false", "\"affectsOutcome\": true");
            bool threw1 = false;
            string msg1 = "";
            try { MainlineContent.Load(t1, routeTotal); }
            catch (Exception ex) { threw1 = true; msg1 = ex.Message; }
            Check("tamper.affectsOutcomeTrueRejectedAtLoad", threw1 && msg1.IndexOf("affectsOutcome", StringComparison.Ordinal) >= 0, msg1);

            var t2 = new Dictionary<string, string>(baseTexts, StringComparer.Ordinal);
            string f02raw = t2["Events/F02.json"];
            string patched = Regex.Replace(f02raw, "\"microResponses\"\\s*:\\s*\\[[\\s\\S]*?\\]", "\"microResponses\": []", RegexOptions.None);
            // 确保只替换了 microResponses 块且长度变小
            bool replacedOk = patched.Length < f02raw.Length && patched.Contains("\"microResponses\": []");
            t2["Events/F02.json"] = patched;
            bool threw2 = false;
            string msg2 = "";
            try { MainlineContent.Load(t2, routeTotal); }
            catch (Exception ex) { threw2 = true; msg2 = ex.Message; }
            Check("tamper.ES003_emptyMicroResponsesRejectedAtLoad", replacedOk && threw2 && msg2.IndexOf("应对数不足", StringComparison.Ordinal) >= 0, msg2);
        }

        private static void CheckOrganicTriggers(MainlineContent content)
        {
            // A. 守法自然池：骑手全程走非机动车道中心、不逆行、不手动触发任何事件、不改天气；时钟 20 倍自然推进覆盖 golden/blue/night/day
            var s = new CityMainlineSession(content, 20261225u);
            var snap = BaseSnap(50f, 50, 74, 90f, 17f * 3600f + 10f * 60f);
            snap.AutoEventsEnabled = true;
            var poolSourceByM1 = CountOrganicPoolSourcesByFreshRuns(content, 40);

            var missingPool = new List<string>();
            var sources = new List<string>();
            foreach (string id in PoolM1Ids)
            {
                string src;
                if (!poolSourceByM1.TryGetValue(id, out src)) { missingPool.Add(id); continue; }
                sources.Add(id + "<-" + src);
            }
            _metrics["organicPoolSourcesLawful"] = string.Join(", ", sources.ToArray());
            Check("organic.ES004_10PoolM1EventsAllTriggeredByNaturalPoolZeroManual", missingPool.Count == 0 && sources.Count == 10,
                "poolHitCount=" + sources.Count + "/10 missing=" + (missingPool.Count > 0 ? string.Join(",", missingPool.ToArray()) : "none"));

            // B. 违规自然触发：R01 由真实驶入机动车道快照触发，R06 由真实逆行快照触发（不手动指定事件 ID）
            var sV1 = new CityMainlineSession(content, 55u);
            var snapV = BaseSnap(2000f, 50, 74, 80f, 18f * 3600f + 20f * 60f);
            snapV.AutoEventsEnabled = false; // 关掉池调度，隔离证明违规检测本身触发
            snapV.Lateral = 3.0f; snapV.SpeedKmh = 12f; snapV.ForwardDotTangent = 1f;
            bool r01ViolHit = false; string r01Tag = "";
            for (int i = 0; i < 80; i++)
            {
                ApplyAll(snapV, sV1.Tick(0.1f, snapV));
                if (sV1.ActiveEventId == "R01" && sV1.ActiveSourceTag == "violation-motor") { r01ViolHit = true; r01Tag = sV1.ActiveSourceTag; break; }
            }
            var sV2 = new CityMainlineSession(content, 56u);
            var snapV2 = BaseSnap(2000f, 50, 74, 80f, 18f * 3600f + 20f * 60f);
            snapV2.AutoEventsEnabled = false;
            snapV2.Lateral = 5.05f; snapV2.SpeedKmh = 12f; snapV2.ForwardDotTangent = -1f;
            bool r06ViolHit = false; string r06Tag = "";
            for (int i = 0; i < 80; i++)
            {
                ApplyAll(snapV2, sV2.Tick(0.1f, snapV2));
                if (sV2.ActiveEventId == "R06" && sV2.ActiveSourceTag == "violation-reverse") { r06ViolHit = true; r06Tag = sV2.ActiveSourceTag; break; }
            }
            Check("organic.R01TriggeredByMotorLaneDrivingViolationSnapshot", r01ViolHit, "tag=" + r01Tag);
            Check("organic.R06TriggeredByReverseDrivingViolationSnapshot", r06ViolHit, "tag=" + r06Tag);
            _metrics["all12OrganicTriggerSourcesComplete"] = missingPool.Count == 0 && r01ViolHit && r06ViolHit;
            Check("organic.ES004_All12M1OrganicallyTriggerableZeroManualTrigger",
                missingPool.Count == 0 && r01ViolHit && r06ViolHit,
                "10 pool events + R01(motor) + R06(reverse) = " + (missingPool.Count == 0 && r01ViolHit && r06ViolHit ? "12/12" : "incomplete"));
        }

        private static Dictionary<string, string> CountOrganicPoolSourcesByFreshRuns(MainlineContent content, int freshRuns)
        {
            // 分段独立新会话运行（避免 PresentedLog 500 条上限截断），合并每个 M1 ID 首次出现的自然来源
            var found = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int run = 0; run < freshRuns; run++)
            {
                var s = new CityMainlineSession(content, (uint)(9000 + run * 137));
                // 起始时钟按 run 分散到不同小时，覆盖 golden/blue/night/day 的 F01/F02
                float clock0 = (6f + (run * 7 % 24)) * 3600f;
                var snap = BaseSnap(50f, 50, 74, 95f, clock0);
                snap.AutoEventsEnabled = true;
                // 每个独立会话模拟最多 900s，并在横幅出现时立即记录来源
                for (int step = 0; step < 9000; step++)
                {
                    const float dt = 0.1f;
                    float limit = s.ComputeRiderSpeedLimitKmh(snap.Battery, snap.Wallet < 0);
                    snap.SpeedKmh = snap.SpeedKmh < limit ? Math.Min(limit, snap.SpeedKmh + 0.45f) : Math.Max(limit, snap.SpeedKmh - 1.2f);
                    float move = snap.SpeedKmh / 3.6f * dt;
                    float nextS = snap.RouteS + move;
                    if (nextS >= 3780f) nextS = 40f;
                    snap.RouteS = nextS;
                    snap.Battery = Math.Max(30f, snap.Battery - move / 100f * 0.2f);
                    snap.Lateral = 5.05f; snap.ForwardDotTangent = 1f;
                    // 每 60 模拟秒推进 2 小时时钟，使不同时段 context 在多轮中反复覆盖
                    snap.ClockSec += dt * (step % 600 == 0 ? 7200f : 60f);
                    int presBefore = s.EventsPresented;
                    ApplyAll(snap, s.Tick(dt, snap));
                    if (s.EventsPresented != presBefore && s.ActiveEvent != null)
                    {
                        string eid = s.ActiveEvent.Id;
                        if (Array.IndexOf(PoolM1Ids, eid) >= 0 && s.ActiveSourceTag.StartsWith("pool-", StringComparison.Ordinal) && !found.ContainsKey(eid))
                            found[eid] = s.ActiveSourceTag + " (freshRun=" + run + ")";
                    }
                    AnswerModalIdentical(s, snap);
                    // 自动横幅自然到期（不 Dismiss，验证完整生命周期）；若所有 10 个都找到则提前结束本 run 节省 CPU
                    if (found.Count == PoolM1Ids.Length) return found;
                }
            }
            return found;
        }

        private static void AnswerModalIdentical(CityMainlineSession s, SessionSnapshot snap)
        {
            if (!s.ChoiceModalOpen) return;
            int n = s.ActiveChoiceCount;
            int pick = 0;
            // 固定确定性规则：取第一个不罚款且不扣钱选项，没有则取 defaultChoice/0（对 A/B 或跨阶段完全一致，不读微应对字段）
            bool found = false;
            SessionEventDef ev = s.ActiveEvent;
            for (int i = 0; i < ev.Outcomes.Count && i < n; i++)
            {
                OutcomeDef o = ev.Outcomes[i];
                if (o != null && o.WalletDelta >= 0 && !o.IsFine) { pick = i; found = true; break; }
            }
            if (!found) pick = 0;
            MainlineOutcomeResult r;
            if (s.ChooseActiveOption(pick, snap, out r, false)) ApplyToSnap(snap, r);
        }

        private static void ApplyAll(SessionSnapshot s, List<MainlineOutcomeResult> list)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++) ApplyToSnap(s, list[i]);
        }

        private static void ApplyToSnap(SessionSnapshot s, MainlineOutcomeResult r)
        {
            if (r == null) return;
            s.Wallet += r.WalletDelta;
            s.Mood = Math.Max(0, Math.Min(100, s.Mood + r.StatusDelta));
            s.ClockSec += r.TimeDeltaSec;
            if (r.HasBatteryChange) s.Battery = r.BatteryAfter;
            if (!string.IsNullOrEmpty(r.ChronicleUnlock) && !((List<string>)s.Chronicle).Contains(r.ChronicleUnlock))
                ((List<string>)s.Chronicle).Add(r.ChronicleUnlock);
        }

        private static SessionSnapshot BaseSnap(float routeS, int wallet, int mood, float battery, float clockSec)
        {
            return new SessionSnapshot
            {
                RouteS = routeS, Lateral = 5.05f, SpeedKmh = 12f, ForwardDotTangent = 1f,
                Wallet = wallet, Mood = mood, Battery = battery, ClockSec = clockSec,
                Chronicle = new List<string>(), ModalBlockedExternal = false, AutoEventsEnabled = true
            };
        }

        private static string FindConfigDir()
        {
            string dir = Directory.GetCurrentDirectory();
            for (int i = 0; i < 8 && dir != null; i++)
            {
                string c1 = Path.Combine(dir, "game", "Assets", "Config");
                if (Directory.Exists(c1)) return c1;
                string c2 = Path.Combine(dir, "Assets", "Config");
                if (Directory.Exists(c2)) return c2;
                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }

        private static void Check(string name, bool ok, string detail)
        {
            var row = new Dictionary<string, object> { ["name"] = name, ["ok"] = ok, ["detail"] = detail ?? "" };
            _checkRows.Add(row);
            if (ok) { _passed++; Console.WriteLine("[PASS] " + name + (string.IsNullOrEmpty(detail) ? "" : " — " + detail)); }
            else { _failures.Add(name + " — " + detail); Console.WriteLine("[FAIL] " + name + " — " + detail); }
        }

        private static void RunGuard(string name, Action a)
        {
            try { a(); Check(name, true, ""); }
            catch (Exception ex) { Check(name, false, ex.Message); }
        }

        // 轻量 JSON 序列化（仅自测报告用，支持字典/列表/字符串/数字/布尔/数组）
        private static string ToJson(object o, int indent)
        {
            string pad = new string(' ', indent), pad2 = new string(' ', indent + 2);
            if (o == null) return "null";
            if (o is bool) return (bool)o ? "true" : "false";
            if (o is int || o is long || o is float || o is double) return Convert.ToString(o, CultureInfo.InvariantCulture);
            if (o is string) return "\"" + Escape((string)o) + "\"";
            if (o is Dictionary<string, object>)
            {
                var d = (Dictionary<string, object>)o;
                var parts = new List<string>();
                foreach (var kv in d) parts.Add(pad2 + "\"" + Escape(kv.Key) + "\": " + ToJson(kv.Value, indent + 2));
                return "{\n" + string.Join(",\n", parts.ToArray()) + "\n" + pad + "}";
            }
            var arr = new List<string>();
            if (o is System.Collections.IEnumerable en)
            {
                foreach (var item in en) arr.Add(pad2 + ToJson(item, indent + 2));
            }
            return arr.Count == 0 ? "[]" : "[\n" + string.Join(",\n", arr.ToArray()) + "\n" + pad + "]";
        }

        private static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length + 8);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
