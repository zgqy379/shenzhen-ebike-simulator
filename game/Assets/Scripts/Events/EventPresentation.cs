using System;
using System.Collections.Generic;
using SZDQ.Config;

namespace SZDQ.Events
{
    public enum HudTier
    {
        Small = 0,
        Medium = 1,
        Large = 2
    }

    public enum BannerLevel
    {
        None = 0,
        Info = 1,
        Warn = 2,
        Danger = 3,
        Story = 4
    }

    /// <summary>
    /// 一个事件的可呈现描述（横幅 / 字幕 / 音效 / 触感 / 可用应对）。
    /// 数据全部来自 Config/UI（event_prompts / subtitles / hud.ride）与事件本体，不在代码里写死文案。
    /// </summary>
    public sealed class EventCue
    {
        public string EventId;
        public string Name;
        public BannerLevel Level;
        public string Anchor = "bottom-center";
        public double DurationSeconds;
        public bool Persistent;
        public string Subtitle;
        public string SubtitleAnchor = "bottom-center";
        public int SubtitleMaxLines = 2;
        public int SubtitleFontDp;
        public string AudioId;
        public string AudioPath;
        public string Haptics;
        public string UiPrompt;
        public string AccessibilityRole = "status";
        public int HudElementCount;
        public List<string> Choices = new List<string>();
        public List<string> MicroActions = new List<string>();
    }

    /// <summary>
    /// 事件呈现解析器：把事件定义 + UI 配置解析成 <see cref="EventCue"/>。
    ///
    /// 口径（需求 5.6 / 10.1、`UI/event_prompts.json`、`UI/subtitles.json`）：
    ///   1. 横幅四级（info / warn / danger / story），danger 常驻至处理；
    ///   2. 字幕硬门槛：所有语音必配字幕且可单独关闭；位置底部居中、最多 2 行、字号按三档；
    ///   3. 微应对不进横幅选项区：Toast 2.8 s + 字幕独白 + 镜头/音效反馈；
    ///   4. 小屏 HUD 精简：只留速度、电量、时间（`hud.ride.json` 的 tiers）。
    /// </summary>
    public sealed class EventCueResolver
    {
        private readonly Dictionary<string, double?> _levelDuration = new Dictionary<string, double?>(StringComparer.Ordinal);
        private readonly HashSet<string> _persistentLevels = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _fontDp = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<KeyValuePair<string, string[]>> _elements = new List<KeyValuePair<string, string[]>>();
        private readonly List<string> _errors = new List<string>();

        public int MaxOnScreen = 2;
        public string SubtitleAnchor = "bottom-center";
        public int SubtitleMaxLines = 2;
        public bool VoiceCanDisable;
        public double ToastSeconds = 2.8;

        public IReadOnlyList<string> Errors { get { return _errors; } }

        public static EventCueResolver Build(ConfigCatalog config, out List<string> errors)
        {
            EventCueResolver resolver = new EventCueResolver();
            errors = new List<string>();
            if (config == null)
            {
                errors.Add("配置为空");
                return resolver;
            }

            ConfigDocument prompts = Find(config, "event_prompts");
            if (prompts == null) resolver._errors.Add("UI：缺 event_prompts.json");
            else
            {
                JsonValue levels = prompts.Root["levels"];
                for (int i = 0; i < (levels == null ? 0 : levels.Count); i++)
                {
                    JsonValue level = levels[i];
                    string id = level.StringOr("id", null);
                    if (string.IsNullOrEmpty(id)) continue;
                    JsonValue duration = level["durationSeconds"];
                    resolver._levelDuration[id] = duration != null && duration.Kind == JsonKind.Number
                        ? (double?)duration.NumberValue : null;
                    if (level["persistent"] != null && level["persistent"].Kind == JsonKind.Bool
                        && level["persistent"].BoolValue) resolver._persistentLevels.Add(id);
                }

                JsonValue queue = prompts.Root["queueing"];
                if (queue != null) resolver.MaxOnScreen = (int)queue.NumberOr("maxOnScreen", resolver.MaxOnScreen);
                JsonValue micro = prompts.Root["microResponsePresentation"];
                if (micro != null && micro["presentation"] != null && micro["presentation"].Kind == JsonKind.Array
                    && micro["presentation"].Count > 0)
                {
                    string first = micro["presentation"][0].StringValue;
                    int s = first.IndexOf("（", StringComparison.Ordinal);
                    int e = first.IndexOf(" s", StringComparison.Ordinal);
                    if (s > 0 && e > s)
                    {
                        double parsed;
                        string number = first.Substring(s + 1, e - s - 1);
                        if (double.TryParse(number, out parsed)) resolver.ToastSeconds = parsed;
                    }
                }
            }

            ConfigDocument subtitles = Find(config, "subtitles");
            if (subtitles == null) resolver._errors.Add("UI：缺 subtitles.json");
            else
            {
                JsonValue style = subtitles.Root["style"];
                if (style != null)
                {
                    resolver.SubtitleAnchor = style.StringOr("anchor", resolver.SubtitleAnchor);
                    resolver.SubtitleMaxLines = (int)style.NumberOr("maxLines", resolver.SubtitleMaxLines);
                    JsonValue fonts = style["fontDpByTier"];
                    if (fonts != null)
                    {
                        resolver._fontDp["small"] = (int)fonts.NumberOr("small", 14);
                        resolver._fontDp["medium"] = (int)fonts.NumberOr("medium", 16);
                        resolver._fontDp["large"] = (int)fonts.NumberOr("large", 18);
                    }
                }
                JsonValue voice = subtitles.Root["voice"];
                if (voice != null && voice["canDisable"] != null && voice["canDisable"].Kind == JsonKind.Bool)
                {
                    resolver.VoiceCanDisable = voice["canDisable"].BoolValue;
                }
            }

            ConfigDocument hud = Find(config, "hud.ride");
            if (hud != null)
            {
                JsonValue elements = hud.Root["elements"];
                for (int i = 0; i < (elements == null ? 0 : elements.Count); i++)
                {
                    JsonValue element = elements[i];
                    string id = element.StringOr("id", null);
                    JsonValue tiers = element["tiers"];
                    if (string.IsNullOrEmpty(id) || tiers == null || tiers.Kind != JsonKind.Array) continue;
                    string[] names = new string[tiers.Count];
                    for (int t = 0; t < tiers.Count; t++) names[t] = tiers[t].StringValue;
                    resolver._elements.Add(new KeyValuePair<string, string[]>(id, names));
                }
            }

            errors.AddRange(resolver._errors);
            return resolver;
        }

        private static ConfigDocument Find(ConfigCatalog config, string id)
        {
            IReadOnlyList<ConfigDocument> docs = config.Documents;
            for (int i = 0; i < docs.Count; i++)
            {
                if (docs[i].Id == id) return docs[i];
            }
            return null;
        }

        public EventCue Resolve(EventDefinition def, HudTier tier)
        {
            if (def == null) return null;
            EventCue cue = new EventCue();
            cue.EventId = def.Id;
            cue.Name = def.Name;
            cue.Level = ParseLevel(def.FeedbackUiPrompt);
            cue.Anchor = AnchorOf(def.FeedbackUiPrompt);

            string levelId = LevelId(cue.Level);
            double? levelDuration;
            if (_levelDuration.TryGetValue(levelId, out levelDuration) && levelDuration.HasValue && levelDuration.Value > 0)
            {
                cue.DurationSeconds = levelDuration.Value;
            }
            else
            {
                cue.DurationSeconds = def.DurationSeconds;
            }
            cue.Persistent = _persistentLevels.Contains(levelId) || cue.Level == BannerLevel.Danger;

            cue.Subtitle = def.FeedbackSubtitle;
            cue.SubtitleAnchor = SubtitleAnchor;
            cue.SubtitleMaxLines = SubtitleMaxLines;
            string tierName = TierName(tier);
            int font;
            cue.SubtitleFontDp = _fontDp.TryGetValue(tierName, out font) ? font : 14;
            cue.AudioId = def.AudioId;
            cue.AudioPath = def.AudioPath;
            cue.Haptics = def.FeedbackHaptics;
            cue.UiPrompt = def.FeedbackUiPrompt;
            cue.AccessibilityRole = cue.Level == BannerLevel.Danger ? "assertive" : "status";
            cue.HudElementCount = HudElementsFor(tier).Count;

            for (int i = 0; i < def.Choices.Count; i++) cue.Choices.Add(def.Choices[i].Label);
            for (int i = 0; i < def.MicroResponses.Count; i++) cue.MicroActions.Add(def.MicroResponses[i].Action);
            return cue;
        }

        public List<string> HudElementsFor(HudTier tier)
        {
            string name = TierName(tier);
            List<string> result = new List<string>();
            for (int i = 0; i < _elements.Count; i++)
            {
                string[] tiers = _elements[i].Value;
                for (int t = 0; t < tiers.Length; t++)
                {
                    if (tiers[t] == name)
                    {
                        // 需求 5.6：小屏只留速度、电量、时间（与 SZDQ.UI.HudSpec.VisibleFor 一致）。
                        if (tier == HudTier.Small && !IsRequiredSmall(_elements[i].Key)) break;
                        result.Add(_elements[i].Key);
                        break;
                    }
                }
            }
            return result;
        }

        private static bool IsRequiredSmall(string id)
        {
            return id == "GaugeSpeed" || id == "BatteryArc" || id == "TimeChip";
        }

        public static string TierName(HudTier tier)
        {
            if (tier == HudTier.Small) return "small";
            if (tier == HudTier.Medium) return "medium";
            return "large";
        }

        private static string LevelId(BannerLevel level)
        {
            if (level == BannerLevel.Danger) return "danger";
            if (level == BannerLevel.Warn) return "warn";
            if (level == BannerLevel.Story) return "story";
            return "info";
        }

        /// <summary>从 feedback.uiPrompt 的散文里取级别词；无匹配按 info。</summary>
        public static BannerLevel ParseLevel(string uiPrompt)
        {
            if (string.IsNullOrEmpty(uiPrompt)) return BannerLevel.Info;
            if (uiPrompt.IndexOf("danger", StringComparison.OrdinalIgnoreCase) >= 0) return BannerLevel.Danger;
            if (uiPrompt.IndexOf("warn", StringComparison.OrdinalIgnoreCase) >= 0) return BannerLevel.Warn;
            if (uiPrompt.IndexOf("story", StringComparison.OrdinalIgnoreCase) >= 0) return BannerLevel.Story;
            return BannerLevel.Info;
        }

        private static string AnchorOf(string uiPrompt)
        {
            if (string.IsNullOrEmpty(uiPrompt)) return "bottom-center";
            return uiPrompt.IndexOf("底部居中", StringComparison.Ordinal) >= 0 ? "bottom-center" : "bottom-center";
        }
    }

    /// <summary>
    /// 事件横幅队列：同屏最多 maxOnScreen 条；danger 优先，满时挤掉级别最低的非 danger。
    /// 口径来自 `UI/event_prompts.json` 的 queueing（maxOnScreen 2、dangerPriority）。
    /// </summary>
    public sealed class EventCueQueue
    {
        private readonly List<EventCue> _active = new List<EventCue>();
        public int MaxOnScreen;

        public EventCueQueue(int maxOnScreen)
        {
            MaxOnScreen = maxOnScreen < 1 ? 1 : maxOnScreen;
        }

        public IReadOnlyList<EventCue> Active { get { return _active; } }

        /// <summary>入队；被挤掉/拒收的 cue 通过 dropped 返回（null 表示直接入队）。</summary>
        public bool Push(EventCue cue, out EventCue dropped)
        {
            dropped = null;
            if (cue == null) return false;
            if (_active.Count < MaxOnScreen)
            {
                _active.Add(cue);
                return true;
            }

            int victim = -1;
            if (cue.Level == BannerLevel.Danger)
            {
                victim = LowestNonDanger();
                if (victim < 0) return false;
            }
            else
            {
                // 有 danger 常驻时不挤掉它；真满了就拒收新事件（由上层排队）。
                if (ContainsDanger() && cue.Level != BannerLevel.Danger) return false;
                victim = LowestIndex();
                if (victim < 0) return false;
            }

            dropped = _active[victim];
            _active[victim] = cue;
            return true;
        }

        public bool Remove(string eventId)
        {
            for (int i = 0; i < _active.Count; i++)
            {
                if (_active[i].EventId == eventId)
                {
                    _active.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        private bool ContainsDanger()
        {
            for (int i = 0; i < _active.Count; i++) if (_active[i].Level == BannerLevel.Danger) return true;
            return false;
        }

        private int LowestNonDanger()
        {
            int index = -1;
            for (int i = 0; i < _active.Count; i++)
            {
                if (_active[i].Level == BannerLevel.Danger) continue;
                if (index < 0 || _active[i].Level < _active[index].Level) index = i;
            }
            return index;
        }

        private int LowestIndex()
        {
            int index = -1;
            for (int i = 0; i < _active.Count; i++)
            {
                if (_active[i].Level == BannerLevel.Danger) continue;
                if (index < 0 || _active[i].Level < _active[index].Level) index = i;
            }
            return index;
        }
    }
}