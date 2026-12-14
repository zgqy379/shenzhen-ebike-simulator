using System;
using System.Collections.Generic;
using SZDQ.Config;
using SZDQ.Core;

namespace SZDQ.Events
{
    /// <summary>正在处理的事件实例。</summary>
    public sealed class ActiveEvent
    {
        public EventDefinition Def;
        public double StartedAt;
        public double ExpiresAt;
        public EventPhase Phase;
        public string SelectedChoiceId;
        public string SelectedMicroId;
        public readonly List<string> MicroFeedback = new List<string>();
    }

    /// <summary>
    /// 事件调度核心（纯 C#，不依赖 UnityEngine，可离线测试）。
    ///
    /// 职责：触发判定 → 呈现 → （选择 / 微应对）→ 后果 → 冷却 → 日志。
    /// 约束（需求 7.1、13.3、ES-003/005/006）：
    ///   1. 同一时刻只处理一个事件；danger 级事件处理完之前不触发新事件；
    ///   2. 每个事件 ≥2 种应对：有 choices 走选择，无 choices 走微应对；
    ///   3. 微应对不改变结果状态（不罚款、不改数值、不解锁额外见闻录），
    ///      配置里 affectsOutcome=true 会被目录层拒绝；
    ///   4. 事件间隔按配置 densityIntervalSeconds（S3 为 8–12 s）。
    /// </summary>
    public sealed class EventDirectorCore
    {
        private readonly EventCatalog _catalog;
        private readonly SeededRng _rng;
        private readonly int _seed;
        private readonly List<EventDefinition> _ordered = new List<EventDefinition>();
        private readonly List<EventSignal> _signals = new List<EventSignal>();
        private readonly Dictionary<string, double> _cooldownUntil = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly HashSet<string> _chronicle = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<EventLogRecord> _log = new List<EventLogRecord>();

        public EventDirectorCore(EventCatalog catalog, int seed = 20261214)
        {
            if (catalog == null) throw new ArgumentNullException("catalog");
            _catalog = catalog;
            _rng = new SeededRng(seed);
            _seed = seed;

            for (int i = 0; i < catalog.All.Count; i++) _ordered.Add(catalog.All[i]);
            _ordered.Sort(ComparePriority);
        }

        private static int ComparePriority(EventDefinition a, EventDefinition b)
        {
            int byPriority = b.Priority.CompareTo(a.Priority);
            if (byPriority != 0) return byPriority;
            return string.CompareOrdinal(a.Id ?? string.Empty, b.Id ?? string.Empty);
        }

        public int Seed { get { return _seed; } }
        public EventCatalog Catalog { get { return _catalog; } }
        public double Now { get; private set; }
        public double NextAllowedAt { get; private set; }
        public ActiveEvent Active { get; private set; }
        public EventOutcome LastOutcome { get; private set; }
        public int TotalWalletDeltaYuan { get; private set; }
        public int TotalStatusDelta { get; private set; }
        public int PendingSignalCount { get { return _signals.Count; } }

        public IReadOnlyList<EventLogRecord> Log { get { return _log; } }
        public IReadOnlyCollection<string> UnlockedChronicle { get { return _chronicle; } }

        /// <summary>事件被呈现时回调（HUD 横幅、字幕、事件层音频接这里）。</summary>
        public Action<EventDefinition> Presented;
        /// <summary>事件结算时回调（玩法层应用钱包 / 状态 / 见闻录）。</summary>
        public Action<EventOutcome> Resolved;

        public void PushSignal(EventSignalKind kind)
        {
            EventSignal signal = new EventSignal();
            signal.Kind = kind;
            signal.AtSeconds = Now;
            _signals.Add(signal);
        }

        /// <summary>每帧驱动。dt 为秒；state 由玩法层填。</summary>
        public void Update(double deltaSeconds, RideState state)
        {
            if (deltaSeconds < 0) deltaSeconds = 0;
            Now += deltaSeconds;

            if (Active != null)
            {
                if (Now >= Active.ExpiresAt)
                {
                    bool timeout = Active.Def.HasChoices && string.IsNullOrEmpty(Active.SelectedChoiceId);
                    Resolve(timeout);
                }
                return;
            }

            ExpireStaleSignals();
            if (Now < NextAllowedAt) return;

            EvaluateSignals(state);
            if (Active == null) EvaluateStateRules(state, deltaSeconds);
        }

        /// <summary>玩家点了一个选择。只在等待选择阶段有效。</summary>
        public bool OfferChoice(string choiceId)
        {
            if (Active == null || Active.Phase != EventPhase.AwaitingChoice) return false;
            EventChoice choice = FindChoice(Active.Def, choiceId);
            if (choice == null)
            {
                Record(Active.Def.Id, "choice_rejected", choiceId);
                return false;
            }
            Active.SelectedChoiceId = choice.Id;
            Record(Active.Def.Id, "choice", choice.Id + " / " + choice.Label);
            Resolve(false);
            return true;
        }

        /// <summary>玩家做了一个微应对。不结算事件，只记反馈；事件到时长后按原后果结算。</summary>
        public bool OfferMicro(string microId)
        {
            if (Active == null) return false;
            EventMicroResponse micro = FindMicro(Active.Def, microId);
            if (micro == null)
            {
                Record(Active.Def.Id, "micro_rejected", microId);
                return false;
            }
            if (micro.AffectsOutcome)
            {
                Record(Active.Def.Id, "micro_rejected", microId + "（affectsOutcome 必须为 false）");
                return false;
            }
            Active.SelectedMicroId = micro.Id;
            Active.MicroFeedback.Add(micro.Id);
            Record(Active.Def.Id, "micro", micro.Id + " / " + micro.Action);
            return true;
        }

        public bool IsOnCooldown(string eventId)
        {
            double until;
            return eventId != null && _cooldownUntil.TryGetValue(eventId, out until) && Now < until;
        }

        public double CooldownRemainingSeconds(string eventId)
        {
            double until;
            if (eventId == null || !_cooldownUntil.TryGetValue(eventId, out until)) return 0;
            double left = until - Now;
            return left > 0 ? left : 0;
        }

        private void ExpireStaleSignals()
        {
            for (int i = _signals.Count - 1; i >= 0; i--)
            {
                if (Now - _signals[i].AtSeconds > 2.0) _signals.RemoveAt(i);
            }
        }

        private void EvaluateSignals(RideState state)
        {
            for (int s = 0; s < _signals.Count; s++)
            {
                EventSignal signal = _signals[s];
                for (int i = 0; i < _ordered.Count; i++)
                {
                    EventDefinition def = _ordered[i];
                    if (def.Trigger == null || def.Trigger.Kind != TriggerKind.Signal) continue;
                    if (!def.Trigger.SignalMatches(signal.Kind)) continue;
                    if (!def.Trigger.StateMatches(state)) continue;
                    if (IsOnCooldown(def.Id)) continue;
                    _signals.RemoveAt(s);
                    Trigger(def);
                    return;
                }
            }
        }

        private void EvaluateStateRules(RideState state, double deltaSeconds)
        {
            for (int i = 0; i < _ordered.Count; i++)
            {
                EventDefinition def = _ordered[i];
                EventTriggerRule rule = def.Trigger;
                if (rule == null) continue;
                if (rule.Kind != TriggerKind.TimeWindow && rule.Kind != TriggerKind.Violation
                    && rule.Kind != TriggerKind.Random) continue;
                if (!rule.StateMatches(state)) continue;
                if (IsOnCooldown(def.Id)) continue;

                if (rule.Kind == TriggerKind.Random)
                {
                    double chance = rule.RandomChancePerSecond * deltaSeconds;
                    if (chance <= 0 || _rng.NextFloat() >= chance) continue;
                }

                Trigger(def);
                return;
            }
        }

        private void Trigger(EventDefinition def)
        {
            ActiveEvent active = new ActiveEvent();
            active.Def = def;
            active.StartedAt = Now;
            active.ExpiresAt = Now + def.DurationSeconds;
            active.Phase = def.HasChoices ? EventPhase.AwaitingChoice : EventPhase.Presented;
            Active = active;

            Record(def.Id, "trigger", "segment=" + SegmentOf(active) + "，时长 " + def.DurationSeconds + " s");
            if (def.HasChoices)
            {
                Record(def.Id, "awaiting_choice", def.Choices.Count + " 个选择，截止 " + def.DurationSeconds + " s");
            }
            else if (def.MicroResponses.Count > 0)
            {
                Record(def.Id, "micro_available", def.MicroResponses.Count + " 个微应对，不影响事件走向");
            }
            if (Presented != null) Presented(def);
        }

        private static string SegmentOf(ActiveEvent active)
        {
            return active == null || active.Def == null ? string.Empty : active.Def.Id;
        }

        private void Resolve(bool timeout)
        {
            ActiveEvent active = Active;
            if (active == null) return;
            Active = null;

            EventDefinition def = active.Def;
            EventOutcome outcome = BuildOutcome(def, active, timeout);

            TotalWalletDeltaYuan += outcome.WalletDeltaYuan;
            TotalStatusDelta += outcome.StatusDelta;

            double gap = _rng.NextFloat((float)def.DensityMinSeconds, (float)def.DensityMaxSeconds);
            NextAllowedAt = Now + gap;
            _cooldownUntil[def.Id] = Now + def.DensityMaxSeconds;

            if (!string.IsNullOrEmpty(outcome.ChronicleUnlock))
            {
                if (_chronicle.Contains(outcome.ChronicleUnlock)) outcome.ChronicleUnlock = null;
                else _chronicle.Add(outcome.ChronicleUnlock);
            }

            LastOutcome = outcome;
            Record(def.Id, timeout ? "timed_out" : "resolved",
                outcome.BranchId + "；钱包 " + outcome.WalletDeltaYuan + "，状态 " + outcome.StatusDelta
                + "，见闻录 " + (outcome.ChronicleUnlock ?? "无") + "；距下次 ≥" + Math.Round(gap, 2) + " s");
            if (Resolved != null) Resolved(outcome);
        }

        private EventOutcome BuildOutcome(EventDefinition def, ActiveEvent active, bool timeout)
        {
            EventOutcomeSpec spec = _catalog.OutcomeFor(def.Id);
            EventOutcome outcome = new EventOutcome();
            outcome.EventId = def.Id;
            outcome.BranchId = "origin";
            outcome.Text = def.Consequences.Count > 0 ? def.Consequences[0].Text : null;
            outcome.ChronicleUnlock = !string.IsNullOrEmpty(def.ChronicleUnlock)
                ? def.ChronicleUnlock
                : (spec != null ? spec.ChronicleUnlock : null);
            outcome.StatusDelta = spec != null && spec.StatusDelta.HasValue ? spec.StatusDelta.Value : 0;
            outcome.WalletDeltaYuan = spec != null && spec.WalletDeltaYuan.HasValue ? spec.WalletDeltaYuan.Value : 0;
            outcome.TimeCostSeconds = spec != null && spec.TimeCostSeconds.HasValue ? spec.TimeCostSeconds.Value : 0;

            if (timeout)
            {
                // M1 口径：danger 事件超时未处理按「未发生后果」结算（不罚款、不扣状态），
                // 只记一条 timed_out；风险与需求解释见 经验沉淀/2026-12-14-M1事件框架.md。
                outcome.BranchId = "timeout";
                outcome.IsTimeout = true;
                outcome.WalletDeltaYuan = 0;
                outcome.StatusDelta = 0;
                outcome.ChronicleUnlock = null;
                outcome.Text = "超时未处理（M1 口径：不产生罚款与状态变化）";
                return outcome;
            }

            if (active != null && !string.IsNullOrEmpty(active.SelectedChoiceId))
            {
                EventChoice choice = FindChoice(def, active.SelectedChoiceId);
                if (choice != null)
                {
                    outcome.BranchId = choice.Id;
                    outcome.Text = choice.ConsequenceText ?? outcome.Text;
                    EventPenalty penalty = _catalog.PenaltyFor(def.Id, choice.Label);
                    if (penalty != null)
                    {
                        if (penalty.MultiplyBase)
                        {
                            EventPenalty basePenalty = _catalog.BasePenaltyFor(def.Id);
                            int baseValue = basePenalty != null ? basePenalty.WalletDeltaYuan : outcome.WalletDeltaYuan;
                            outcome.WalletDeltaYuan = baseValue * 2;
                        }
                        else
                        {
                            outcome.WalletDeltaYuan = penalty.WalletDeltaYuan;
                        }
                        outcome.StatusDelta = penalty.StatusDelta;
                    }
                }
            }

            if (active != null && active.MicroFeedback.Count > 0)
            {
                outcome.MicroFeedback = string.Join(",", active.MicroFeedback.ToArray());
            }
            return outcome;
        }

        private static EventChoice FindChoice(EventDefinition def, string choiceId)
        {
            if (string.IsNullOrEmpty(choiceId)) return null;
            for (int i = 0; i < def.Choices.Count; i++)
            {
                if (def.Choices[i].Id == choiceId) return def.Choices[i];
            }
            return null;
        }

        private static EventMicroResponse FindMicro(EventDefinition def, string microId)
        {
            if (string.IsNullOrEmpty(microId)) return null;
            for (int i = 0; i < def.MicroResponses.Count; i++)
            {
                if (def.MicroResponses[i].Id == microId) return def.MicroResponses[i];
            }
            return null;
        }

        private void Record(string eventId, string phase, string detail)
        {
            EventLogRecord record = new EventLogRecord();
            record.AtSeconds = Now;
            record.EventId = eventId;
            record.Phase = phase;
            record.Detail = detail;
            _log.Add(record);
        }
    }
}