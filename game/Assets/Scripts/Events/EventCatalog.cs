using System;
using System.Collections.Generic;
using SZDQ.Config;

namespace SZDQ.Events
{
    /// <summary>Rules/penalties.json 的一条罚款/状态后果。</summary>
    public sealed class EventPenalty
    {
        public string Id;
        public string EventId;
        public string ChoiceLabel;
        public int WalletDeltaYuan;
        public int StatusDelta;
        public bool MultiplyBase;
    }

    /// <summary>Tuning/event_outcomes.json 的一条事件后果数值（可能与需求未给出的字段为 null）。</summary>
    public sealed class EventOutcomeSpec
    {
        public string EventId;
        public int? StatusDelta;
        public int? WalletDeltaYuan;
        public double? TimeCostSeconds;
        public string ChronicleUnlock;
        public string Source;
    }

    /// <summary>
    /// 事件目录：从 ConfigCatalog 解析 12 个事件定义、罚款规则与后果数值。
    /// 解析错误不抛异常，逐条进 <see cref="Errors"/>，由 Game 统一报告。
    /// </summary>
    public sealed class EventCatalog
    {
        private readonly Dictionary<string, EventDefinition> _byId = new Dictionary<string, EventDefinition>(StringComparer.Ordinal);
        private readonly List<EventDefinition> _all = new List<EventDefinition>();
        private readonly Dictionary<string, EventOutcomeSpec> _outcomes = new Dictionary<string, EventOutcomeSpec>(StringComparer.Ordinal);
        private readonly List<EventPenalty> _penalties = new List<EventPenalty>();
        private readonly List<string> _errors = new List<string>();

        public IReadOnlyList<EventDefinition> All { get { return _all; } }
        public IReadOnlyList<string> Errors { get { return _errors; } }
        public IReadOnlyDictionary<string, EventDefinition> ById { get { return _byId; } }

        public EventDefinition Get(string id)
        {
            EventDefinition def;
            return id != null && _byId.TryGetValue(id, out def) ? def : null;
        }

        public EventOutcomeSpec OutcomeFor(string id)
        {
            EventOutcomeSpec spec;
            return id != null && _outcomes.TryGetValue(id, out spec) ? spec : null;
        }

        /// <summary>按事件 + 选择标签找罚款；先找标签精确匹配，找不到返回该事件不带标签的那条。</summary>
        public EventPenalty PenaltyFor(string eventId, string choiceLabel)
        {
            EventPenalty fallback = null;
            for (int i = 0; i < _penalties.Count; i++)
            {
                EventPenalty p = _penalties[i];
                if (p.EventId != eventId) continue;
                if (!string.IsNullOrEmpty(choiceLabel) && p.ChoiceLabel == choiceLabel) return p;
                if (string.IsNullOrEmpty(p.ChoiceLabel) && fallback == null) fallback = p;
            }
            return fallback;
        }

        /// <summary>按事件找「基准罚款」（R02 争执分支 ×2 用它的基数）。</summary>
        public EventPenalty BasePenaltyFor(string eventId)
        {
            for (int i = 0; i < _penalties.Count; i++)
            {
                EventPenalty p = _penalties[i];
                if (p.EventId == eventId && !p.MultiplyBase) return p;
            }
            return null;
        }

        /// <summary>只含指定事件的子目录（自检用：隔离其它事件，断言可重复）。</summary>
        public EventCatalog Subset(params string[] ids)
        {
            EventCatalog subset = new EventCatalog();
            if (ids == null) return subset;
            for (int i = 0; i < ids.Length; i++)
            {
                EventDefinition def;
                if (ids[i] != null && _byId.TryGetValue(ids[i], out def))
                {
                    subset._byId[def.Id] = def;
                    subset._all.Add(def);
                }
            }
            foreach (KeyValuePair<string, EventOutcomeSpec> pair in _outcomes)
            {
                subset._outcomes[pair.Key] = pair.Value;
            }
            subset._penalties.AddRange(_penalties);
            return subset;
        }

        public static EventCatalog Build(ConfigCatalog config)
        {
            EventCatalog catalog = new EventCatalog();
            if (config == null)
            {
                catalog._errors.Add("配置为空");
                return catalog;
            }

            IReadOnlyList<ConfigDocument> docs = config.DocumentsOf(ConfigCategory.Events);
            for (int i = 0; i < docs.Count; i++)
            {
                List<string> parseErrors;
                TriggerRuleRef source;
                EventDefinition def = EventDefinition.Parse(docs[i], out parseErrors, out source);
                for (int e = 0; e < parseErrors.Count; e++) catalog._errors.Add(parseErrors[e]);
                if (def == null || string.IsNullOrEmpty(def.Id)) continue;
                def.TriggerSource = source;
                if (catalog._byId.ContainsKey(def.Id))
                {
                    catalog._errors.Add(def.Id + "：事件 id 重复");
                    continue;
                }
                catalog._byId[def.Id] = def;
                catalog._all.Add(def);
            }

            catalog.LoadOutcomes(config);
            catalog.LoadPenalties(config);
            return catalog;
        }

        private void LoadOutcomes(ConfigCatalog config)
        {
            ConfigDocument doc = FindDocument(config, "event_outcomes");
            if (doc == null)
            {
                _errors.Add("Tuning：缺 event_outcomes.json");
                return;
            }
            JsonValue items = doc.Root["items"];
            if (items == null || items.Kind != JsonKind.Array) return;

            for (int i = 0; i < items.Count; i++)
            {
                JsonValue item = items[i];
                string eventId = item.StringOr("event", null);
                if (string.IsNullOrEmpty(eventId)) continue;

                EventOutcomeSpec spec = new EventOutcomeSpec();
                spec.EventId = eventId;
                spec.StatusDelta = ReadNullableInt(item, "statusDelta");
                spec.WalletDeltaYuan = ReadNullableInt(item, "walletDeltaYuan");
                spec.TimeCostSeconds = ReadNullableNumber(item, "timeCostSeconds");
                spec.ChronicleUnlock = item.StringOr("chronicleUnlock", null);
                spec.Source = item.StringOr("source", null);
                _outcomes[eventId] = spec;
            }
        }

        private void LoadPenalties(ConfigCatalog config)
        {
            ConfigDocument doc = FindDocument(config, "penalties");
            if (doc == null)
            {
                _errors.Add("Rules：缺 penalties.json");
                return;
            }
            JsonValue items = doc.Root["items"];
            if (items == null || items.Kind != JsonKind.Array) return;

            for (int i = 0; i < items.Count; i++)
            {
                JsonValue item = items[i];
                EventPenalty penalty = new EventPenalty();
                penalty.Id = item.StringOr("id", null);
                penalty.EventId = item.StringOr("event", null);
                penalty.ChoiceLabel = item.StringOr("choice", null);
                penalty.StatusDelta = ReadInt(item, "statusDelta");
                JsonValue walletNode = item["walletDeltaYuan"];
                if (walletNode != null && walletNode.Kind == JsonKind.String)
                {
                    string text = walletNode.StringValue;
                    if (text.StartsWith("×", StringComparison.Ordinal) || text.StartsWith("x", StringComparison.OrdinalIgnoreCase))
                    {
                        penalty.MultiplyBase = true;
                        penalty.WalletDeltaYuan = 0;
                    }
                    else
                    {
                        int lower;
                        int upper;
                        if (TryParseRange(text, out lower, out upper))
                        {
                            // 区间取下沿（金额绝对值最小的一端）；M1 呈现口径，待引擎实测复核。
                            penalty.WalletDeltaYuan = Math.Max(lower, upper);
                        }
                        else
                        {
                            _errors.Add("penalties/" + penalty.Id + "：walletDeltaYuan 无法解析：" + text);
                        }
                    }
                }
                else if (walletNode != null && walletNode.Kind == JsonKind.Number)
                {
                    penalty.WalletDeltaYuan = (int)walletNode.NumberValue;
                }
                if (!string.IsNullOrEmpty(penalty.EventId)) _penalties.Add(penalty);
            }
        }

        private static ConfigDocument FindDocument(ConfigCatalog config, string idOrFileName)
        {
            IReadOnlyList<ConfigDocument> docs = config.Documents;
            for (int i = 0; i < docs.Count; i++)
            {
                ConfigDocument doc = docs[i];
                if (doc.Id == idOrFileName) return doc;
                if (!string.IsNullOrEmpty(doc.FileName)
                    && doc.FileName.EndsWith("/" + idOrFileName + ".json", StringComparison.Ordinal)) return doc;
            }
            return null;
        }

        private static int? ReadNullableInt(JsonValue item, string name)
        {
            JsonValue v = item[name];
            if (v == null) return null;
            if (v.Kind == JsonKind.Number) return (int)v.NumberValue;
            return null;
        }

        private static double? ReadNullableNumber(JsonValue item, string name)
        {
            JsonValue v = item[name];
            if (v == null) return null;
            if (v.Kind == JsonKind.Number) return v.NumberValue;
            return null;
        }

        private static int ReadInt(JsonValue item, string name)
        {
            JsonValue v = item[name];
            return v != null && v.Kind == JsonKind.Number ? (int)v.NumberValue : 0;
        }

        private static bool TryParseRange(string text, out int a, out int b)
        {
            a = 0;
            b = 0;
            int dots = text.IndexOf("..", StringComparison.Ordinal);
            if (dots <= 0) return false;
            string left = text.Substring(0, dots);
            string right = text.Substring(dots + 2);
            return int.TryParse(left, out a) && int.TryParse(right, out b);
        }
    }
}