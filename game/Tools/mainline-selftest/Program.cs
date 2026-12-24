using System;
using System.Collections.Generic;
using System.IO;
using SZDQ.RulesCore;

namespace SZDQ.MainlineSelfTest
{
    public static class Program
    {
        private static int _passed;
        private static readonly List<string> _failures = new List<string>();
        private static readonly List<string> _details = new List<string>();

        public static int Main(string[] args)
        {
            string configDir = FindConfigDir(args);
            if (configDir == null)
            {
                Console.Error.WriteLine("[mainline-selftest] 找不到 game/Assets/Config，用 --config <dir> 指定");
                return 2;
            }
            var texts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string f in Directory.GetFiles(configDir, "*.json", SearchOption.AllDirectories))
            {
                string key = f.Substring(configDir.Length).TrimStart('\\', '/').Replace('\\', '/');
                texts[key] = File.ReadAllText(f);
            }

            const float routeTotal = 7773.7f;
            MainlineContent content = null;
            Run("content.load", () => { content = MainlineContent.Load(texts, routeTotal); });

            if (content != null)
            {
                Check("content.uniqueEventsDeclared", content.Events.Count == content.DeclaredEventCount && content.ById.Count == content.Events.Count && content.DeclaredEventCount >= 58, content.LoadStatus + " declared=" + content.DeclaredEventCount);
                Check("content.12M1Merged", CountM1(content) == 12, "m1=" + CountM1(content));
                Check("content.everyPoolIdExists", AllPoolIdsExist(content), "pools=" + content.Pools.Count);
                Check("content.everyChoiceHasDistinctOutcomeRow", AllChoiceOutcomesComplete(content), "choiceEvents=" + content.ChoiceEventCount);
                Check("content.zonesContinuousAndLegal", ZonesValid(content), ZonesSummary(content));
                Check("content.endings7OrderAlignedWithWeb", EndingsOrderOk(content), string.Join(",", content.Endings.Endings.ConvertAll(e => e.Id)));

                Check("speed.hardCap25Everywhere", HardCapAlways25(content), "");
                Check("speed.eco15AndZeroBatteryWalkAndWalletDebt", SpeedRuleMathOk(content), "");

                Check("outcomes.m1ChoiceSpecificValues", M1ValuesOk(content), "");
                Check("economy.nonFineStopsAtZeroButFineCanDebt", NonFineFloorVsFineDebtOk(content), "");
                Check("endings.all7ReachableAndNoGhostTitle", SevenEndingsOk(content), "");
                Check("endings.finesReachableWhenWalletNegativeAndPushWhenSingleDebt", FineOrderRegressionOk(content), "");
                Check("endings.clockPlaceholderAndChronicleExactMatch", EndingFormattingOk(content), "");

                SimLawfulAutoEvents(content);
                SimMotorLaneViolation(content);
                SimReverseViolation(content);
                SimPushEntryR04(content);
                SimChoiceTimeoutRealConsequence(content);
                SimWeatherSurgeAndClear(content);
            }

            Console.WriteLine("========================================");
            Console.WriteLine("[mainline-selftest] 通过 " + _passed + " / " + (_passed + _failures.Count) + "，失败 " + _failures.Count);
            foreach (string d in _details) Console.WriteLine("  " + d);
            foreach (string f in _failures) Console.WriteLine("  [FAIL] " + f);
            return _failures.Count == 0 && _passed > 0 ? 0 : 1;
        }

        private static void SimLawfulAutoEvents(MainlineContent content)
        {
            var s = new CityMainlineSession(content, 20261222u);
            var snap = new SessionSnapshot { RouteS = 30f, Lateral = 5.05f, SpeedKmh = 12f, ForwardDotTangent = 1f, Wallet = 50, Mood = 74, Battery = 40f, ClockSec = 18f * 3600 + 20 * 60, AutoEventsEnabled = true, Chronicle = new List<string>() };
            int modalAnswered = 0;
            double rideWallSec = 0;
            bool violationR01WhileLawful = false;
            Run("sim.lawfulLongRunAutoPoolFires", () =>
            {
                for (int step = 0; step < 36000; step++) // 上限 3600 s
                {
                    float limit = s.ComputeRiderSpeedLimitKmh(snap.Battery, snap.Wallet < 0);
                    // 需求 5.3 基准加速 0→20 km/h 4.5s；区间降速/推行用常规减速逼近段限速
                    float accelKmhPerSec = (20f / 4.5f);
                    float nextKmh = snap.SpeedKmh < limit
                        ? Math.Min(limit, snap.SpeedKmh + accelKmhPerSec * 0.1f)
                        : Math.Max(limit, snap.SpeedKmh - 12f * 0.1f);
                    snap.SpeedKmh = nextKmh;
                    float move = snap.SpeedKmh / 3.6f * 0.1f;
                    snap.RouteS = Math.Min(7773.7f, snap.RouteS + move);
                    rideWallSec += 0.1;
                    // 4%/km 模拟电耗（开始 40%，途中测试纯物理与池，资源规则单独测）
                    snap.Battery = Math.Max(18f, snap.Battery - move / 100f * 1.5f);
                    snap.Lateral = 5.05f;
                    snap.ForwardDotTangent = 1f;

                    var imm = s.Tick(0.1f, snap);
                    foreach (var r in imm) ApplyToSnap(snap, r);
                    if (s.ChoiceModalOpen)
                    {
                        if (s.ActiveSourceTag.StartsWith("violation-", StringComparison.Ordinal)) violationR01WhileLawful = true;
                        // 正常通勤者策略：默认选库内 defaultChoice（稳妥项），钱紧时避开扣钱选项
                        int pick = 0;
                        SessionEventDef aev = content.ById[s.ActiveEventId];
                        if (content.DefaultChoice.TryGetValue(s.ActiveEventId, out int dft) && dft >= 0 && dft < aev.Choices.Count) pick = dft;
                        if (snap.Wallet < 80)
                        {
                            for (int ci = 0; ci < aev.Outcomes.Count; ci++)
                                if (aev.Outcomes[ci].WalletDelta >= 0 && !aev.Outcomes[ci].IsFine) { pick = ci; break; }
                        }
                        MainlineOutcomeResult r;
                        if (s.ChooseActiveOption(pick, snap, out r)) { ApplyToSnap(snap, r); modalAnswered++; }
                    }
                    if (s.AutoBannerOpen) s.DismissAutoBanner();
                    if (snap.Mood < 20) snap.Mood = 30;
                    if (snap.RouteS >= 7773.69f) break;
                }
            });

            int r01Viol = 0;
            for (int i = 0; i < s.PresentedLog.Count; i++) if (s.PresentedLog[i].Contains("violation-")) r01Viol++;
            Check("sim.lawful.autoPoolTriggersMany", s.EventsFromPool >= 10, "poolTriggers=" + s.EventsFromPool + " presentedTotal=" + s.EventsPresented + " resolved=" + s.EventsResolved + " answered=" + modalAnswered + " endWallet=" + snap.Wallet + " endBattery=" + snap.Battery.ToString("0.0"));
            Check("sim.lawful.distinctEvents", s.DistinctPresentedCount >= 8, "distinct=" + s.DistinctPresentedCount + " log0=" + (s.PresentedLog.Count > 0 ? s.PresentedLog[0] : "none"));
            Check("sim.lawful.noFalseViolationsInBikeLane", r01Viol == 0 && !violationR01WhileLawful, "violationLogCount=" + r01Viol);
            Check("sim.lawful.zoneTransitionsAlongRoute", s.ZoneEntries.Count == 6, "zonesEntered=" + string.Join("→", s.ZoneEntries.ToArray()));
            Check("sim.lawful.fullRouteDuration20to35Min", rideWallSec >= 1200.0 && rideWallSec <= 2100.0, "simulatedRideMin=" + (rideWallSec / 60.0).ToString("0.00"));
        }

        private static void SimMotorLaneViolation(MainlineContent content)
        {
            var s = new CityMainlineSession(content, 42u);
            var snap = BaseSnap();
            snap.Lateral = 2.0f; // 非机动车道横向中心约 +5.05 m，2.0 m 已进机动车道
            snap.SpeedKmh = 20f;
            bool gotR01 = false;
            Run("sim.violation.motorLaneTriggersR01Modal", () =>
            {
                for (int i = 0; i < 50; i++)
                {
                    s.Tick(0.1f, snap);
                    if (s.ChoiceModalOpen && s.ActiveEventId == "R01") { gotR01 = true; break; }
                }
            });
            Check("sim.violation.R01Presented", gotR01 && s.ChoiceModalOpen && s.ActiveChoiceCount >= 2, "active=" + s.ActiveEventId + " choices=" + s.ActiveChoiceCount);
            MainlineOutcomeResult r = null;
            Run("sim.violation.R01ChoiceAppliesRealFine", () => { s.ChooseActiveOption(0, snap, out r); });
            Check("sim.violation.R01FineValues", r != null && r.FineDelta == 1 && r.WalletDelta == -50 && !s.ChoiceModalOpen && s.ActiveEvent == null, r != null ? ("wallet=" + r.WalletDelta + " fine=" + r.FineDelta) : "null");
        }

        private static void SimReverseViolation(MainlineContent content)
        {
            var s = new CityMainlineSession(content, 77u);
            var snap = BaseSnap();
            snap.ForwardDotTangent = -1f;
            snap.SpeedKmh = 12f;
            bool gotFine = false;
            Run("sim.violation.reverseTriggersR06ImmediateFine", () =>
            {
                for (int i = 0; i < 40; i++)
                {
                    var imm = s.Tick(0.1f, snap);
                    for (int j = 0; j < imm.Count; j++)
                        if (imm[j].EventId == "R06" && imm[j].WalletDelta == -50 && imm[j].FineDelta == 1) gotFine = true;
                    if (gotFine) break;
                }
            });
            Check("sim.violation.R06FineFired", gotFine, "presented=" + s.PresentedIds.Count);
        }

        private static void SimPushEntryR04(MainlineContent content)
        {
            var s = new CityMainlineSession(content, 99u);
            var snap = BaseSnap();
            snap.RouteS = 3799f;
            snap.SpeedKmh = 20f;
            s.Tick(0.1f, snap);
            bool ok = false;
            Run("sim.zone.highSpeedEnterPushTriggersR04", () =>
            {
                snap.RouteS = 3810f;
                var imm = s.Tick(0.1f, snap);
                ok = s.ChoiceModalOpen && s.ActiveEventId == "R04" && s.CurrentZone.Push;
            });
            Check("sim.zone.R04ModalShownAndPushZone", ok && Math.Abs(s.ComputeRiderSpeedLimitKmh(40f, false) - content.Tuning.PushWalkSpeedKmh) < 0.01f, "zone=" + (s.CurrentZone != null ? s.CurrentZone.Id : "null") + " active=" + s.ActiveEventId);
        }

        private static void SimChoiceTimeoutRealConsequence(MainlineContent content)
        {
            var s = new CityMainlineSession(content, 123u);
            var snap = BaseSnap();
            s.TriggerEventByIdWithOutcomes("R01", "test-timeout", snap, out var dummy);
            List<MainlineOutcomeResult> produced = new List<MainlineOutcomeResult>();
            Run("sim.timeout.defaultChoiceAppliesOutcomeNotFreePass", () =>
            {
                for (int i = 0; i < 60; i++) // 30 s > 10 s 超时
                {
                    produced.AddRange(s.Tick(0.5f, snap));
                    if (!s.ChoiceModalOpen && produced.Count > 0) break;
                }
            });
            bool ok = produced.Count > 0 && produced[0].IsTimeout && produced[0].WalletDelta < 0 && produced[0].FineDelta == 1 && !s.ChoiceModalOpen;
            Check("sim.timeout.penaltyStillApplied", ok, produced.Count > 0 ? ("timeout=" + produced[0].IsTimeout + " wallet=" + produced[0].WalletDelta + " fine=" + produced[0].FineDelta) : "no outcome");
        }

        private static void SimWeatherSurgeAndClear(MainlineContent content)
        {
            var s = new CityMainlineSession(content, 5u);
            var snap = BaseSnap();
            bool dirtyStorm = false, dirtyClear = false;
            Run("sim.weather.W01SetsStormAndWetnessAndLaterClears", () =>
            {
                var s2 = new CityMainlineSession(content, 5u);
                List<MainlineOutcomeResult> imm2;
                s2.TriggerEventByIdWithOutcomes("W01", "test-weather", snap, out imm2);
                dirtyStorm = s2.CurrentWeatherId == "storm" && s2.WeatherDirty && imm2.Count == 1 && !imm2[0].HasBatteryChange;

                // 验证 batterySet 后果（如修车铺/换电类把电量回满）：找一个带 HasBatterySet 的事件分支
                foreach (var e in content.Events)
                {
                    bool testedSet = false;
                    for (int k = 0; k < e.Outcomes.Count; k++)
                    {
                        if (!e.Outcomes[k].HasBatterySet) continue;
                        var sb = new CityMainlineSession(content, 8u);
                        var snapB = BaseSnap();
                        snapB.Battery = 22f;
                        List<MainlineOutcomeResult> imB;
                        sb.TriggerEventByIdWithOutcomes(e.Id, "test-batset", snapB, out imB);
                        if (sb.ChoiceModalOpen)
                        {
                            MainlineOutcomeResult rb;
                            if (sb.ChooseActiveOption(k, snapB, out rb) && rb.HasBatteryChange && Math.Abs(rb.BatteryAfter - e.Outcomes[k].BatterySet) < 0.01f)
                                dirtyStorm = dirtyStorm && true;
                            else dirtyStorm = false;
                        }
                        else if (imB.Count > 0 && imB[0].HasBatteryChange && Math.Abs(imB[0].BatteryAfter - e.Outcomes[k].BatterySet) < 0.01f)
                            dirtyStorm = dirtyStorm && true;
                        else dirtyStorm = false;
                        testedSet = true;
                        break;
                    }
                    if (testedSet) break;
                }
                s2.ClearWeatherDirty();
                for (int i = 0; i < 500; i++) s2.Tick(0.5f, snap); // 250 s > weatherDurationSec=240
                dirtyClear = s2.CurrentWeatherId == "clear" && s2.WeatherDirty;
            });
            Check("sim.weather.dirtyFlagsAndBatteryDelta", dirtyStorm && dirtyClear, "");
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

        private static SessionSnapshot BaseSnap()
        {
            return new SessionSnapshot { RouteS = 2000f, Lateral = 5.05f, SpeedKmh = 12f, ForwardDotTangent = 1f, Wallet = 50, Mood = 74, Battery = 40f, ClockSec = 18f * 3600 + 20 * 60, AutoEventsEnabled = false, Chronicle = new List<string>() };
        }

        private static bool NonFineFloorVsFineDebtOk(MainlineContent c)
        {
            SessionEventDef spendEv = null;
            int spendIdx = -1;
            foreach (var e in c.Events)
            {
                if (!e.HasChoices || e.IsM1) continue;
                for (int i = 0; i < e.Outcomes.Count; i++)
                {
                    OutcomeDef o = e.Outcomes[i];
                    if (o.WalletDelta <= -15 && !o.IsFine && o.CrashRisk <= 0f && o.FineRisk <= 0f && !o.IsCrash)
                    {
                        spendEv = e;
                        spendIdx = i;
                        break;
                    }
                }
                if (spendEv != null) break;
            }
            if (spendEv == null) return false;

            var s1 = new CityMainlineSession(c, 11u);
            var snap1 = BaseSnap();
            snap1.Wallet = 12;
            s1.TriggerEventByIdWithOutcomes(spendEv.Id, "test-econ", snap1, out List<MainlineOutcomeResult> dummy1);
            MainlineOutcomeResult r1 = null;
            bool chose1 = s1.ChooseActiveOption(spendIdx, snap1, out r1);
            bool nonFineCapped = chose1 && r1 != null && r1.FineDelta == 0 && r1.WalletDelta == -12 && (snap1.Wallet + r1.WalletDelta) == 0;

            var s2 = new CityMainlineSession(c, 11u);
            var snap2 = BaseSnap();
            snap2.Wallet = 12;
            s2.TriggerEventByIdWithOutcomes("R01", "test-econ-fine", snap2, out List<MainlineOutcomeResult> dummy2);
            MainlineOutcomeResult r2 = null;
            bool chose2 = s2.ChooseActiveOption(0, snap2, out r2);
            bool fineDebts = chose2 && r2 != null && r2.FineDelta == 1 && r2.WalletDelta == -50 && (snap2.Wallet + r2.WalletDelta) < 0;
            return nonFineCapped && fineDebts;
        }

        private static bool M1ValuesOk(MainlineContent c)
        {
            SessionEventDef r01 = c.ById["R01"], r05 = c.ById["R05"], t03 = c.ById["T03"], r02 = c.ById["R02"];
            bool r01BothFine = r01.Outcomes[0].IsFine && r01.Outcomes[1].IsFine && r01.Outcomes[0].WalletDelta == -50;
            bool r05Diff = r05.Outcomes[0].WalletDelta == 0 && r05.Outcomes[1].WalletDelta < 0;
            bool t03Crash = t03.Outcomes[2].IsCrash && !t03.Outcomes[0].IsCrash;
            // 与 Web config.js 对齐：R02 配合 -50、解释免罚 0（非罚款）、争执 -100
            bool r02Web = r02.Outcomes[0].WalletDelta == -50 && r02.Outcomes[0].IsFine
                && r02.Outcomes[1].WalletDelta == 0 && !r02.Outcomes[1].IsFine
                && r02.Outcomes[2].WalletDelta == -100 && r02.Outcomes[2].IsFine;
            return r01BothFine && r05Diff && t03Crash && r02Web;
        }

        private static bool SevenEndingsOk(MainlineContent c)
        {
            var cases = new List<KeyValuePair<string, EndingInputCore>>
            {
                Pair("no-ride", In(crashes: 3, battery: 80, wallet: 50, fines: 0, status: 80, clock: 1120)),
                Pair("fines", In(crashes: 0, battery: 50, wallet: -50, fines: 2, status: 50, clock: 1120)),
                Pair("push-home", In(crashes: 0, battery: 0, wallet: 50, fines: 0, status: 60, clock: 1120)),
                Pair("push-home", In(crashes: 0, battery: 50, wallet: -20, fines: 1, status: 60, clock: 1120)),
                Pair("rough", In(crashes: 0, battery: 80, wallet: 50, fines: 0, status: 20, clock: 1120)),
                Pair("midnight-snack", InSnack()),
                Pair("decent", In(crashes: 0, battery: 80, wallet: 40, fines: 0, status: 75, clock: 1160)),
                Pair("ordinary", In(crashes: 0, battery: 80, wallet: 40, fines: 0, status: 55, clock: 1160))
            };
            var seen = new HashSet<string>();
            for (int i = 0; i < cases.Count; i++)
            {
                string sub;
                EndingDefCore got = EndingEvaluatorCore.Evaluate(c.Endings, cases[i].Value, out sub);
                if (got == null || got.Id != cases[i].Key || string.IsNullOrEmpty(sub) || got.Title == "普通的一天") return false;
                seen.Add(got.Id);
            }
            return seen.Count == 7;
        }

        private static bool FineOrderRegressionOk(MainlineContent c)
        {
            string s1, s2, s3;
            EndingDefCore a = EndingEvaluatorCore.Evaluate(c.Endings, In(0, 50, -50, 2, 60, 1180), out s1);
            EndingDefCore b = EndingEvaluatorCore.Evaluate(c.Endings, In(0, 50, -50, 1, 60, 1180), out s2);
            EndingDefCore d = EndingEvaluatorCore.Evaluate(c.Endings, In(0, 0, 50, 0, 80, 1180), out s3);
            return a != null && a.Id == "fines" && b != null && b.Id == "push-home" && d != null && d.Id == "push-home";
        }

        private static bool EndingFormattingOk(MainlineContent c)
        {
            string sub;
            EndingDefCore d = EndingEvaluatorCore.Evaluate(c.Endings, In(0, 80, 40, 0, 75, 1160), out sub);
            string sub2;
            EndingDefCore noSnack = EndingEvaluatorCore.Evaluate(c.Endings, In(0, 80, 40, 0, 75, 1160, false), out sub2);
            return d != null && d.Id == "decent" && sub.StartsWith("19:20 到家") && sub.IndexOf('{') < 0
                && noSnack != null && noSnack.Id == "decent"; // 无「夜宵局」见闻不能进夜宵局，即便心态≥60无罚款在19:30前也只进体面
        }

        private static EndingInputCore In(int crashes, int battery, int wallet, int fines, int status, int clock, bool snack = false)
        {
            var chron = new List<string>();
            if (snack) chron.Add("夜宵局");
            return new EndingInputCore { Crashes = crashes, Battery = battery, Wallet = wallet, Fines = fines, Status = status, ClockMinutes = clock, Chronicle = chron };
        }

        private static EndingInputCore InSnack()
        {
            return In(0, 80, 40, 0, 75, 1155, true);
        }

        private static KeyValuePair<string, EndingInputCore> Pair(string k, EndingInputCore v) { return new KeyValuePair<string, EndingInputCore>(k, v); }

        private static bool HardCapAlways25(MainlineContent c)
        {
            var s = new CityMainlineSession(c);
            for (int m = 0; m <= 7800; m += 250)
            {
                s.CurrentZoneSetForTest(c.FindZone(m));
                for (int b = 0; b <= 100; b += 10)
                    for (int w = -100; w <= 50; w += 50)
                    {
                        float lim = s.ComputeRiderSpeedLimitKmh(b, w < 0);
                        if (lim > 25f || lim <= 0f) return false;
                    }
            }
            return true;
        }

        private static bool SpeedRuleMathOk(MainlineContent c)
        {
            var s = new CityMainlineSession(c);
            s.CurrentZoneSetForTest(c.FindZone(2000f)); // 25 zone
            bool ok = Math.Abs(s.ComputeRiderSpeedLimitKmh(100f, false) - 25f) < 0.01f
                && Math.Abs(s.ComputeRiderSpeedLimitKmh(10f, false) - 15f) < 0.01f
                && Math.Abs(s.ComputeRiderSpeedLimitKmh(0f, false) - c.Tuning.PushWalkSpeedKmh) < 0.01f
                && Math.Abs(s.ComputeRiderSpeedLimitKmh(80f, true) - c.Tuning.PushWalkSpeedKmh) < 0.01f;
            s.CurrentZoneSetForTest(c.FindZone(200f)); // 15 zone
            ok = ok && Math.Abs(s.ComputeRiderSpeedLimitKmh(100f, false) - 15f) < 0.01f;
            ZoneDef pushZone = null;
            foreach (var z in c.Zones) if (z.Push) { pushZone = z; break; }
            s.CurrentZoneSetForTest(pushZone);
            ok = ok && pushZone != null && Math.Abs(s.ComputeRiderSpeedLimitKmh(100f, false) - c.Tuning.PushWalkSpeedKmh) < 0.01f;
            return ok;
        }

        private static bool ZonesValid(MainlineContent c)
        {
            bool hasPush = false, hasNarrow = false, has15 = false, has20 = false;
            foreach (var z in c.Zones)
            {
                if (z.Push) hasPush = true;
                if (z.Narrow) hasNarrow = true;
                if (Math.Abs(z.LimitKmh - 15f) < 0.01f && !z.Push) has15 = true;
                if (Math.Abs(z.LimitKmh - 20f) < 0.01f) has20 = true;
            }
            return c.Zones.Count == 6 && hasPush && hasNarrow && has15 && has20;
        }

        private static string ZonesSummary(MainlineContent c)
        {
            var parts = new List<string>();
            foreach (var z in c.Zones) parts.Add(z.Id + ":" + z.StartM.ToString("0") + "-" + z.EndM.ToString("0") + "@limit" + z.LimitKmh + (z.Push ? "P" : "") + (z.Narrow ? "N" : ""));
            return string.Join(" | ", parts.ToArray());
        }

        private static bool EndingsOrderOk(MainlineContent c)
        {
            var ids = new List<string>();
            foreach (var e in c.Endings.Endings) ids.Add(e.Id);
            return string.Join(",", ids.ToArray()) == "no-ride,fines,push-home,rough,midnight-snack,decent,ordinary";
        }

        private static bool AllPoolIdsExist(MainlineContent c)
        {
            foreach (var kv in c.Pools)
                foreach (string id in kv.Value)
                    if (!c.ById.ContainsKey(id)) return false;
            return true;
        }

        private static bool AllChoiceOutcomesComplete(MainlineContent c)
        {
            foreach (var e in c.Events)
            {
                if (e.HasChoices)
                {
                    if (e.Choices.Count < 2 || e.Outcomes.Count != e.Choices.Count) return false;
                    for (int i = 0; i < e.Choices.Count; i++)
                        if (string.IsNullOrEmpty(e.Choices[i].Label) || string.IsNullOrEmpty(e.Outcomes[i].Text)) return false;
                }
            }
            return true;
        }

        private static int CountM1(MainlineContent c)
        {
            int n = 0;
            foreach (var e in c.Events) if (e.IsM1) n++;
            return n;
        }

        private static string FindConfigDir(string[] args)
        {
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "--config" && Directory.Exists(args[i + 1])) return Path.GetFullPath(args[i + 1]);
            string dir = Directory.GetCurrentDirectory();
            while (!string.IsNullOrEmpty(dir))
            {
                string cand = Path.Combine(dir, "game", "Assets", "Config");
                if (Directory.Exists(cand)) return cand;
                string parent = Directory.GetParent(dir) != null ? Directory.GetParent(dir).FullName : null;
                if (parent == dir) break;
                dir = parent;
            }
            return null;
        }

        private static void Run(string name, Action fn)
        {
            try { fn(); }
            catch (Exception e) { _failures.Add(name + " threw " + e.GetType().Name + ": " + e.Message); }
        }

        private static void Check(string name, bool ok, string detail)
        {
            if (ok) { _passed++; _details.Add("[PASS] " + name + (string.IsNullOrEmpty(detail) ? "" : " — " + detail)); }
            else _failures.Add(name + (string.IsNullOrEmpty(detail) ? "" : " — " + detail));
        }
    }

    internal static class SessionTestExt
    {
        public static void CurrentZoneSetForTest(this CityMainlineSession s, ZoneDef z)
        {
            var pi = typeof(CityMainlineSession).GetProperty("CurrentZone");
            pi.SetValue(s, z, null);
        }
    }
}
