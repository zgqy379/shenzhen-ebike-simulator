using System;
using System.Collections.Generic;
using System.Globalization;

namespace SZDQ.RulesCore
{
    /// <summary>
    /// Windows City 主线规则会话（纯 C#，不持有 Unity 对象、不重复存钱包/心态/电量——每次计算接收即时快照并返回结果）。
    /// 职责：
    ///   - 按 RouteS 切换 city_sections 区间（超速进严管推行区触发 R04）；
    ///   - 真实驾驶行为触发：走机动车道持续超时 → R01 无人机，逆行持续超时 → R06 逆行被罚，持续走错道 → R05；
    ///   - 池调度：RideEventScheduler 同口径的 context → relaxed → cycle 轮询（跳过当前气候不适配事件），按区间节奏计时；
    ///   - 主动选择弹窗超时按 defaultChoice（最稳妥项）结算——不像旧 M0 桥超时免罚；
    ///   - 结果中的 TimeDeltaSec 与 Web 一致累加 ClockSec，另附 StunSeconds 供运行时短暂刹停硬直。
    /// </summary>
    public sealed class CityMainlineSession
    {
        private readonly MainlineContent _content;
        private readonly Dictionary<string, float> _cooldownUntil = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _poolCursor = new Dictionary<string, int>(StringComparer.Ordinal);
        private uint _rngState;

        private float _poolTimer;
        private float _violationSec;
        private float _repeatLaneSec;
        private float _reverseSec;
        private float _weatherLeftSec;
        private float _autoBannerLeftSec;
        private bool _batteryLowWarned;
        private bool _pendingPushR04;
        private string _lastPoolEventId = string.Empty;
        private readonly HashSet<string> _bannerMicroUsedIds = new HashSet<string>(StringComparer.Ordinal);
        private string _bannerMicroFeedbackText = string.Empty;

        public ZoneDef CurrentZone { get; private set; }
        public SessionEventDef ActiveEvent { get; private set; }
        public string ActiveSourceTag { get; private set; } = string.Empty;
        public string CurrentWeatherId { get; private set; } = "clear";
        public string Season { get; set; } = "summer";
        public bool WeatherDirty { get; private set; }
        public float ChoicesLeftSec { get; private set; }
        public float ChoiceDurationSec { get; private set; }
        public float SimTimeSec { get; private set; }

        public int EventsPresented { get; private set; }
        public int EventsFromPool { get; private set; }
        public int EventsFromViolation { get; private set; }
        public int EventsResolved { get; private set; }
        public int Timeouts { get; private set; }
        public string LastResolvedText { get; private set; } = string.Empty;
        public string LastResolvedEventId { get; private set; } = string.Empty;
        public readonly HashSet<string> PresentedIds = new HashSet<string>(StringComparer.Ordinal);
        public readonly List<string> PresentedLog = new List<string>();
        public readonly List<string> ZoneEntries = new List<string>();
        public readonly List<MainlineOutcomeResult> ResolvedLog = new List<MainlineOutcomeResult>();

        public int DistinctPresentedCount { get { return PresentedIds.Count; } }

        public bool HasActiveCard { get { return ActiveEvent != null; } }
        public bool ChoiceModalOpen { get { return ActiveEvent != null && ActiveEvent.HasChoices; } }
        public bool AutoBannerOpen { get { return ActiveEvent != null && !ActiveEvent.HasChoices; } }
        public int ActiveChoiceCount { get { return ActiveEvent != null ? ActiveEvent.Choices.Count : 0; } }
        public int ActiveMicroResponseCount { get { return AutoBannerOpen && ActiveEvent != null ? ActiveEvent.MicroResponses.Count : 0; } }
        public string CurrentBannerMicroFeedback { get { return AutoBannerOpen ? _bannerMicroFeedbackText : string.Empty; } }
        public int MicroResponsesUsed { get; private set; }
        public string LastMicroResponseText { get; private set; } = string.Empty;
        public string LastMicroResponseEventId { get; private set; } = string.Empty;
        public readonly List<string> MicroResponseLog = new List<string>();
        public readonly List<MicroResponseResult> MicroResponseResultLog = new List<MicroResponseResult>();
        public string ActiveTitle { get { return ActiveEvent != null ? ActiveEvent.Name : string.Empty; } }
        public string ActiveSubtitle
        {
            get
            {
                if (ActiveEvent == null) return string.Empty;
                // 严管推行段触发的 R04 文案跟随真实路名/区名，避免在深南大道说“电子市场步行街”地名穿帮
                if (ActiveSourceTag == "zone-push-entry" && CurrentZone != null)
                    return "前面进入" + CurrentZone.Name + "，本路段电动车禁行。请掉头绕路，或关掉电门下车推行。";
                return ActiveEvent.Subtitle;
            }
        }
        public string ActiveCategoryLabel { get { return ActiveEvent != null ? ActiveEvent.CategoryLabel : string.Empty; } }
        public string ActiveEventId { get { return ActiveEvent != null ? ActiveEvent.Id : string.Empty; } }

        public CityMainlineSession(MainlineContent content, uint seed = 20261222u)
        {
            if (content == null) throw new ArgumentNullException("content");
            _content = content;
            _rngState = seed == 0 ? 1u : seed;
            CurrentZone = content.Zones.Count > 0 ? content.Zones[0] : null;
            if (CurrentZone != null) ZoneEntries.Add(CurrentZone.Id);
            _poolTimer = content.Tuning.FirstEventDelaySec;
        }

        public string TimeKeyForClock(float clockSec)
        {
            float hour = (clockSec % 86400f) / 3600f;
            // 与 ClimateCatalog.TimeClockHours {15.5, 17.333, 18.083, 19.5, 22.5} 最近锚点一致
            float[] anchors = { 15.5f, 17f + 20f / 60f, 18f + 5f / 60f, 19.5f, 22.5f };
            string[] ids = { "day", "golden", "blue", "night", "late" };
            int best = 0;
            float bestD = Math.Abs(hour - anchors[0]);
            for (int i = 1; i < anchors.Length; i++)
            {
                float d = Math.Abs(hour - anchors[i]);
                if (d < bestD) { bestD = d; best = i; }
            }
            return ids[best];
        }

        public float ComputeRiderSpeedLimitKmh(float battery, bool walletNegative)
        {
            float hard = Math.Min(25f, _content.Tuning.HardMaxSpeedKmh);
            float lim = CurrentZone != null && CurrentZone.LimitKmh > 0f
                ? Math.Min(hard, CurrentZone.LimitKmh) : hard;
            if (walletNegative || battery <= 0.001f || (CurrentZone != null && CurrentZone.Push))
                lim = Math.Min(lim, _content.Tuning.PushWalkSpeedKmh);
            else if (battery < _content.Tuning.BatteryEcoThreshold)
                lim = Math.Min(lim, _content.Tuning.BatteryEcoSpeedLimitKmh);
            return Math.Min(hard, lim);
        }

        public bool IsBatteryEco(float battery) { return battery < _content.Tuning.BatteryEcoThreshold && battery > 0.001f; }
        public bool IsBatteryDepleted(float battery) { return battery <= 0.001f; }

        public void GetCorridorLateralBounds(out float minLat, out float maxLat)
        {
            MainlineTuning t = _content.Tuning;
            if (CurrentZone != null && CurrentZone.Narrow) { minLat = t.NarrowMinLateral; maxLat = t.NarrowMaxLateral; }
            else { minLat = t.CorridorMinLateral; maxLat = t.CorridorMaxLateral; }
        }

        public string GetChoiceLabel(int i)
        {
            return ActiveEvent != null && i >= 0 && i < ActiveEvent.Choices.Count ? ActiveEvent.Choices[i].Label : string.Empty;
        }

        public string GetChoiceConsequence(int i)
        {
            if (ActiveEvent == null || i < 0 || i >= ActiveEvent.Choices.Count) return string.Empty;
            if (ActiveSourceTag == "zone-push-entry" && CurrentZone != null && ActiveEventId == "R04")
                return i == 0 ? "掉头绕出禁行路段，多花一些时间" : "关掉电门，下车推着车通过严管区";
            return ActiveEvent.Choices[i].Consequence;
        }

        /// <summary>推进会话；返回值为本 tick 内立即生效的后果（自动事件呈现即结算、选择超时按默认项结算）。</summary>
        public List<MainlineOutcomeResult> Tick(float dt, SessionSnapshot snap)
        {
            var results = new List<MainlineOutcomeResult>();
            if (snap == null || dt <= 0f) return results;
            if (dt > 0.5f) dt = 0.5f; // 单步上限，防异常大步长跳过计时
            SimTimeSec += dt;

            ZoneDef z = _content.FindZone(snap.RouteS);
            if (z != null && (CurrentZone == null || z.Id != CurrentZone.Id))
            {
                bool wasPush = CurrentZone != null && CurrentZone.Push;
                CurrentZone = z;
                ZoneEntries.Add(z.Id);
                // 进入严管推行段挂起 R04 通知：若此刻恰有普通横幅或选择弹窗，排队到空闲帧再弹，绝不在跨界帧被吞掉
                if (!wasPush && z.Push && snap.SpeedKmh > 0.5f) _pendingPushR04 = true;
                else if (!z.Push) _pendingPushR04 = false;
            }
            if (CurrentZone != null && !CurrentZone.Push) _pendingPushR04 = false;

            if (_weatherLeftSec > 0f)
            {
                _weatherLeftSec -= dt;
                if (_weatherLeftSec <= 0f && CurrentWeatherId != "clear")
                    SetWeather("clear");
            }

            if (ChoiceModalOpen)
            {
                ChoicesLeftSec -= dt;
                if (ChoicesLeftSec <= 0f)
                {
                    int pick = 0;
                    if (_content.DefaultChoice.TryGetValue(ActiveEvent.Id, out int dft) && dft >= 0 && dft < ActiveEvent.Choices.Count)
                        pick = dft;
                    MainlineOutcomeResult r;
                    if (ChooseActiveOption(pick, snap, out r, true)) results.Add(r);
                }
                return results;
            }

            if (AutoBannerOpen)
            {
                _autoBannerLeftSec -= dt;
                if (_autoBannerLeftSec <= 0f) ActiveEvent = null;
            }

            if (_pendingPushR04 && !snap.ModalBlockedExternal && ActiveEvent == null
                && CurrentZone != null && CurrentZone.Push && _content.ById.ContainsKey("R04"))
            {
                _pendingPushR04 = false;
                TriggerByIdInternal("R04", "zone-push-entry", snap, results, true);
                return results;
            }

            // 真实驾驶行为累计（只有移动才算走机动车道/逆行）
            bool onMotorLane = snap.Lateral < _content.Tuning.MotorLaneLateralThreshold && snap.SpeedKmh > 1f;
            bool reversing = snap.ForwardDotTangent < -0.55f && snap.SpeedKmh > 2f;
            _violationSec = onMotorLane ? _violationSec + dt : Math.Max(0f, _violationSec - dt * 2f);
            _repeatLaneSec = onMotorLane ? _repeatLaneSec + dt : Math.Max(0f, _repeatLaneSec - dt * 2f);
            _reverseSec = reversing ? _reverseSec + dt : Math.Max(0f, _reverseSec - dt * 2f);

            if (snap.ModalBlockedExternal || ActiveEvent != null) return results;

            MainlineTuning t = _content.Tuning;
            if (_reverseSec >= t.ReverseTriggerSec && !IsCooling("R06"))
            {
                _reverseSec = 0f;
                _cooldownUntil["R06"] = SimTimeSec + t.ReverseCooldownSec;
                TriggerByIdInternal("R06", "violation-reverse", snap, results, true);
            }
            else if (_violationSec >= t.ViolationTriggerSec && !IsCooling("R01"))
            {
                _violationSec = 0f;
                _cooldownUntil["R01"] = SimTimeSec + t.ViolationCooldownSec;
                TriggerByIdInternal("R01", "violation-motor", snap, results, true);
            }
            else if (_repeatLaneSec > t.ViolationTriggerSec + 3f && !IsCooling("R05") && IsCooling("R01"))
            {
                _repeatLaneSec = 0f;
                _cooldownUntil["R05"] = SimTimeSec + t.RepeatLaneCooldownSec;
                TriggerByIdInternal("R05", "violation-repeat-lane", snap, results, true);
            }
            if (ActiveEvent != null) return results;

            if (snap.Battery < 12f && !_batteryLowWarned && _content.ById.ContainsKey("A02"))
            {
                _batteryLowWarned = true;
                TriggerByIdInternal("A02", "battery-low", snap, results, false);
            }
            else if (snap.Battery > 25f)
            {
                _batteryLowWarned = false;
            }
            if (ActiveEvent != null) return results;

            if (snap.AutoEventsEnabled && snap.RouteS > 20f)
            {
                _poolTimer -= dt;
                if (_poolTimer <= 0f)
                {
                    ZoneDef cz = CurrentZone;
                    _poolTimer = RollInterval(cz);
                    string id = PickFromPool(cz != null ? cz.Pool : "S3", snap.ClockSec);
                    if (!string.IsNullOrEmpty(id))
                    {
                        EventsFromPool++;
                        TriggerByIdInternal(id, "pool-" + (cz != null ? cz.Pool : "S3"), snap, results, true);
                    }
                }
            }
            return results;
        }

        public bool TriggerEventById(string eventId, string sourceTag, SessionSnapshot snap)
        {
            var dummy = new List<MainlineOutcomeResult>();
            bool ok = TriggerByIdInternal(eventId, sourceTag, snap, dummy, true);
            // 供显式测试/外部触发调用时立即拿走自动事件的即时后果
            PendingManualImmediate.Clear();
            PendingManualImmediate.AddRange(dummy);
            return ok;
        }

        public readonly List<MainlineOutcomeResult> PendingManualImmediate = new List<MainlineOutcomeResult>();

        public bool TriggerEventByIdWithOutcomes(string eventId, string sourceTag, SessionSnapshot snap, out List<MainlineOutcomeResult> immediate)
        {
            immediate = new List<MainlineOutcomeResult>();
            bool ok = TriggerByIdInternal(eventId, sourceTag, snap, immediate, true);
            return ok;
        }

        private bool TriggerByIdInternal(string eventId, string sourceTag, SessionSnapshot snap,
            List<MainlineOutcomeResult> immediate, bool countSource)
        {
            if (string.IsNullOrEmpty(eventId)) return false;
            if (ActiveEvent != null && ActiveEvent.HasChoices) return false; // 不抢占进行中的选择弹窗
            SessionEventDef ev;
            if (!_content.ById.TryGetValue(eventId, out ev) || ev == null) return false;

            ActiveEvent = ev;
            _bannerMicroUsedIds.Clear();
            _bannerMicroFeedbackText = string.Empty;
            ActiveSourceTag = sourceTag ?? "manual";
            EventsPresented++;
            PresentedIds.Add(ev.Id);
            if (countSource && ActiveSourceTag.StartsWith("violation-", StringComparison.Ordinal)) EventsFromViolation++;

            if (PresentedLog.Count < 500)
                PresentedLog.Add(string.Format(CultureInfo.InvariantCulture, "{0}@{1}@routeS={2:F0}@t={3:F1}s", ev.Id, ActiveSourceTag, snap != null ? snap.RouteS : 0f, SimTimeSec));

            if (ev.HasChoices)
            {
                ChoiceDurationSec = Math.Max(10f, ev.DurationSec);
                ChoicesLeftSec = ChoiceDurationSec;
                return true;
            }

            _autoBannerLeftSec = Math.Max(3.6f, ev.DurationSec);
            ChoicesLeftSec = _autoBannerLeftSec;
            ChoiceDurationSec = _autoBannerLeftSec;
            OutcomeDef od = ev.Outcomes[0];
            MainlineOutcomeResult r = BuildOutcome(ev, od, null, snap, false, false);
            ApplyInternalSideEffects(r, SimTimeSec + Math.Max(35f, ev.DurationSec * 4f));
            EventsResolved++;
            immediate.Add(r);
            if (ResolvedLog.Count < 500) ResolvedLog.Add(r);
            LastResolvedText = r.Text;
            LastResolvedEventId = r.EventId;
            return true;
        }

        public bool ChooseActiveOption(int optionIndex, SessionSnapshot snap, out MainlineOutcomeResult result, bool isTimeout = false)
        {
            result = null;
            if (!ChoiceModalOpen || optionIndex < 0 || optionIndex >= ActiveEvent.Choices.Count) return false;
            SessionEventDef ev = ActiveEvent;
            ChoiceDef ch = ev.Choices[optionIndex];
            OutcomeDef od = ev.Outcomes[optionIndex];
            result = BuildOutcome(ev, od, ch, snap, isTimeout, false);
            ActiveEvent = null;
            ChoicesLeftSec = 0f;
            _violationSec = 0f;
            _repeatLaneSec = 0f;
            _reverseSec = 0f;
            _cooldownUntil[ev.Id] = SimTimeSec + Math.Max(35f, _content.Tuning.ViolationCooldownSec * 0.6f);
            ApplyInternalSideEffects(result, null);
            EventsResolved++;
            if (isTimeout) Timeouts++;
            LastResolvedText = result.Text;
            LastResolvedEventId = result.EventId;
            ResolvedLog.Add(result);
            return true;
        }

        public string GetMicroResponseAction(int i)
        {
            return ActiveMicroResponseCount > 0 && i >= 0 && i < ActiveEvent.MicroResponses.Count ? ActiveEvent.MicroResponses[i].Action : string.Empty;
        }

        public bool IsMicroResponseUsed(int i)
        {
            if (ActiveMicroResponseCount <= 0 || i < 0 || i >= ActiveEvent.MicroResponses.Count) return false;
            string id = ActiveEvent.MicroResponses[i].Id;
            return !string.IsNullOrEmpty(id) && _bannerMicroUsedIds.Contains(id);
        }

        /// <summary>玩家对当前非模态自动横幅执行一次微应对（W4 / ES-003 / ES-005）。
        /// 只产出即时字幕/音效/镜头反馈并记独立日志：不改钱包/心态/时钟/电量/天气/见闻录/罚款/摔车，
        /// 不结算或关闭事件、不改横幅计时/ChoiceModalOpen/AutoBannerOpen、不消耗 RNG。</summary>
        public bool OfferActiveMicroResponse(int microIndex, out MicroResponseResult result)
        {
            result = null;
            if (!AutoBannerOpen || ActiveEvent == null) return false;
            if (microIndex < 0 || microIndex >= ActiveEvent.MicroResponses.Count) return false;
            MicroResponseDef m = ActiveEvent.MicroResponses[microIndex];
            if (m == null || m.AffectsOutcome || string.IsNullOrEmpty(m.Action)) return false;

            string fb = !string.IsNullOrEmpty(m.SubtitleMonologue) ? m.SubtitleMonologue
                : (!string.IsNullOrEmpty(m.Text) ? m.Text : m.Action);
            result = new MicroResponseResult
            {
                EventId = ActiveEvent.Id,
                EventName = ActiveEvent.Name,
                MicroId = m.Id,
                MicroIndex = microIndex,
                Action = m.Action,
                FeedbackText = fb,
                SfxFeedback = m.SfxFeedback ?? string.Empty,
                CameraFeedback = m.CameraFeedback ?? string.Empty,
                SimTimeSec = SimTimeSec,
                WalletDelta = 0,
                StatusDelta = 0,
                TimeDeltaSec = 0
            };
            _bannerMicroUsedIds.Add(m.Id);
            _bannerMicroFeedbackText = fb;
            MicroResponsesUsed++;
            LastMicroResponseText = fb;
            LastMicroResponseEventId = result.EventId;
            if (MicroResponseLog.Count < 500)
                MicroResponseLog.Add(string.Format(CultureInfo.InvariantCulture, "{0}@{1}@{2}@t={3:F1}s", result.EventId, m.Id, m.Action, SimTimeSec));
            if (MicroResponseResultLog.Count < 500) MicroResponseResultLog.Add(result);
            return true;
        }

        public bool DismissAutoBanner()
        {
            if (!AutoBannerOpen) return false;
            ActiveEvent = null;
            return true;
        }

        public EndingDefCore ComputeEnding(SessionSnapshot snap, int fines, int crashes, out string subText)
        {
            int clockMinutes = snap != null ? (int)Math.Round(snap.ClockSec / 60f, MidpointRounding.AwayFromZero) : 19 * 60;
            var input = new EndingInputCore
            {
                Crashes = crashes,
                Battery = snap != null ? (int)Math.Round(snap.Battery, MidpointRounding.AwayFromZero) : 100,
                Wallet = snap != null ? snap.Wallet : 50,
                Fines = fines,
                Status = snap != null ? snap.Mood : 70,
                ClockMinutes = clockMinutes,
                Chronicle = snap != null && snap.Chronicle != null ? snap.Chronicle : new List<string>()
            };
            EndingDefCore def = EndingEvaluatorCore.Evaluate(_content.Endings, input, out subText);
            if (def != null && def.Id == "push-home")
            {
                string reason = input.Battery <= 0 && input.Wallet < 0 ? "电量和钱包都见底了"
                    : (input.Battery <= 0 ? "电动车电量耗尽" : "钱包欠费见底");
                subText = subText.Replace("电量和钱包都见底了", reason + (input.Wallet < 0 && input.Fines > 0 ? "（含违章罚款欠款）" : string.Empty));
            }
            return def;
        }

        public void ForceSetWeatherForTest(string condition)
        {
            if (string.IsNullOrEmpty(condition)) condition = "clear";
            SetWeather(condition);
        }

        public void ClearWeatherDirty() { WeatherDirty = false; }

        private void SetWeather(string condition)
        {
            CurrentWeatherId = condition;
            WeatherDirty = true;
            _weatherLeftSec = condition == "clear" ? 0f : _content.Tuning.WeatherDurationSec;
        }

        private void ApplyInternalSideEffects(MainlineOutcomeResult r, float? cooldownUntil)
        {
            if (!string.IsNullOrEmpty(r.WeatherAfter))
                SetWeather(r.WeatherAfter);
            if (cooldownUntil.HasValue)
                _cooldownUntil[r.EventId] = cooldownUntil.Value;
        }

        private MainlineOutcomeResult BuildOutcome(SessionEventDef ev, OutcomeDef od, ChoiceDef choice,
            SessionSnapshot s, bool isTimeout, bool isAuto)
        {
            int wallet = od.WalletDelta;
            if (od.HasWalletRange)
            {
                int lo = od.WalletRangeMin, hi = od.WalletRangeMax;
                wallet = hi == lo ? lo : NextInt(lo, hi + 1);
            }
            int status = od.StatusDelta;
            int timeSec = od.TimeSeconds;
            string kind = string.IsNullOrEmpty(od.Kind) ? "info" : od.Kind;
            string text = string.IsNullOrEmpty(od.Text)
                ? (choice != null && !string.IsNullOrEmpty(choice.Consequence) ? choice.Consequence : ev.Subtitle)
                : od.Text;

            // 非罚款消费/赔付不透支（起步价 ¥50 在数十次日常遭遇下必被扣成负资产导致永久推车）：
            // 现金不足按余额结清、明确告知，不产生欠费；只有交通违章罚款（IsFine）能造成钱包 <0 欠款。
            int baseFineDelta = od.IsFine ? 1 : 0;
            if (baseFineDelta == 0 && s != null && wallet < 0)
            {
                int floor = _content.Tuning.NonFineWalletFloorYuan;
                int minAllowedDelta = Math.Min(0, floor - s.Wallet);
                if (wallet < minAllowedDelta)
                {
                    wallet = minAllowedDelta;
                    text += "（身上现金不够，非罚款支出按实际余额结清，未产生欠账）";
                }
            }

            int fineDelta = baseFineDelta;
            int crashDelta = od.IsCrash ? 1 : 0;

            if (od.FineRisk > 0f && NextFloat() < od.FineRisk)
            {
                int fw = od.FineWalletFallback != 0 ? od.FineWalletFallback : -50;
                wallet += fw;
                fineDelta += 1;
                text += "（结果：绕入机动车道被电子警察拍下，罚款 ¥" + Math.Abs(fw) + "）";
                if (kind == "info") kind = "bad";
            }
            if (od.CrashRisk > 0f && NextFloat() < od.CrashRisk)
            {
                crashDelta += 1;
                status -= 10;
                timeSec += 12;
                kind = "bad";
                text += "（结果：避让不及连人带车摔倒，摔车 +1，额外心态 -10）";
            }

            float battery = s != null ? s.Battery : 100f;
            bool hasBat = false;
            if (od.BatteryDelta != 0)
            {
                battery = Math.Max(0f, Math.Min(100f, battery + od.BatteryDelta));
                hasBat = true;
            }
            if (od.HasBatterySet)
            {
                battery = Math.Max(0f, Math.Min(100f, od.BatterySet));
                hasBat = true;
            }

            float stun = Math.Min(1.6f, timeSec / 8f);
            if (crashDelta > 0) stun = Math.Max(stun, 1.2f);

            if (isTimeout)
                text = "（超时未选，按稳妥默认项处理）" + text;

            string chron = CleanChronicle(od.Chronicle);
            return new MainlineOutcomeResult
            {
                EventId = ev.Id,
                EventName = ev.Name,
                ChoiceId = choice != null ? choice.Id : "auto",
                ChoiceLabel = isTimeout ? (choice != null ? choice.Label : "自动") : (choice != null ? choice.Label : "自动触发"),
                Kind = kind,
                Visual = od.Visual ?? string.Empty,
                Text = text,
                WalletDelta = wallet,
                StatusDelta = status,
                TimeDeltaSec = timeSec,
                StunSeconds = stun,
                HasBatteryChange = hasBat,
                BatteryAfter = battery,
                FineDelta = fineDelta,
                CrashDelta = crashDelta,
                ChronicleUnlock = chron,
                WeatherAfter = od.WeatherAfter,
                IsTimeout = isTimeout,
                IsAuto = !ev.HasChoices
            };
        }

        private string CleanChronicle(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            int p = raw.IndexOf('（');
            if (p > 0) raw = raw.Substring(0, p).Trim();
            return raw;
        }

        private string PickFromPool(string poolKey, float clockSec)
        {
            string[] pool;
            if (!_content.Pools.TryGetValue(poolKey ?? string.Empty, out pool) || pool == null || pool.Length == 0)
                pool = _content.EventCycle.ToArray();
            string poolKeySafe = _content.Pools.ContainsKey(poolKey ?? string.Empty) ? poolKey : "cycle";
            if (pool.Length == 0) return string.Empty;

            string season = Season ?? "summer";
            string time = TimeKeyForClock(clockSec);
            string cond = CurrentWeatherId ?? "clear";

            int cursor;
            _poolCursor.TryGetValue(poolKeySafe, out cursor);
            int c0 = cursor;

            for (int pass = 0; pass < 2; pass++)
            {
                for (int k = 0; k < pool.Length; k++)
                {
                    int idx = (c0 + k) % pool.Length;
                    string id = pool[idx];
                    if (string.IsNullOrEmpty(id) || id == _lastPoolEventId) continue;
                    SessionEventDef ev;
                    if (!_content.ById.TryGetValue(id, out ev) || ev == null) continue;
                    if (_content.Tuning.PoolSkipIds.Contains(id)) continue; // Web POOL_SKIP：违规专属罚款不进随机池
                    if (pass == 0 && !MatchesPoolContext(id, season, time, cond)) continue;
                    if (!AllowedByCurrentWeather(id)) continue;
                    if (pass == 0 && IsCooling(id)) continue;
                    _poolCursor[poolKeySafe] = (idx + 1) % pool.Length;
                    _lastPoolEventId = id;
                    return id;
                }
            }
            return string.Empty;
        }

        private bool MatchesPoolContext(string id, string season, string time, string cond)
        {
            // W01「突降暴雨」是天气转变事件（city_m1_outcomes auto.weatherAfter=storm）：events_library context.W01.conditions
            // 写的是转变后的雨天（storm/thunder/light-rain/typhoon），而下方 AllowedByCurrentWeather 要求触发时 CurrentWeatherId==clear，
            // 两者交集为空，叠加 S3 池 pass 0 恒有 25+ 候选（pass 1 兜底永远走不到），导致 W01 自然池触发恒 0（需求 13.3「12 事件全部可触发」受损）。
            // 此处只在纯规则层对齐前置天气口径：W01 在转变前的晴天（clear，与 AllowedByCurrentWeather 完全一致）按非雨天前置条件匹配池上下文，
            // 不改 events_library.json / events46.js / ConfigBundle（保证跨端 context parity 门禁与既有快照不受影响）。
            if (id == "W01")
            {
                ContextRuleCore wr;
                if (_content.Context.TryGetValue("W01", out wr) && wr != null)
                {
                    var pre = new ContextRuleCore { Seasons = wr.Seasons, Times = wr.Times, Conditions = new[] { "clear" } };
                    return pre.Matches(season, time, cond);
                }
            }
            return _content.MatchesClimate(id, season, time, cond);
        }

        private bool AllowedByCurrentWeather(string id)
        {
            bool rainyNow = CurrentWeatherId != "clear" && CurrentWeatherId != "cloudy";
            if (_content.Tuning.RainOnlyIds.Contains(id) && !rainyNow) return false;
            if (_content.Tuning.ClearOnlyIds.Contains(id) && CurrentWeatherId != "clear") return false;
            if (id == "W01" && CurrentWeatherId != "clear") return false; // 已在雨中不重复「突降暴雨」
            return true;
        }

        private float RollInterval(ZoneDef z)
        {
            float min = z != null ? z.IntervalMinSec : 30f;
            float max = z != null ? z.IntervalMaxSec : 42f;
            return min + NextFloat() * Math.Max(0f, max - min);
        }

        private bool IsCooling(string id)
        {
            float until;
            return _cooldownUntil.TryGetValue(id, out until) && SimTimeSec < until;
        }

        private float NextFloat()
        {
            uint x = _rngState;
            x ^= x << 13; x ^= x >> 17; x ^= x << 5;
            _rngState = x;
            return (x & 0xFFFFFF) / (float)0x1000000;
        }

        private int NextInt(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive) return minInclusive;
            int span = maxExclusive - minInclusive;
            return minInclusive + ((int)(NextFloat() * span) % span);
        }
    }
}
