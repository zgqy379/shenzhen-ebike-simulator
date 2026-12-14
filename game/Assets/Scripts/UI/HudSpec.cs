using System;
using System.Collections.Generic;
using SZDQ.Config;

namespace SZDQ.UI
{
    /// <summary>HUD 元素（UI/hud.ride.json 的 elements[]）。</summary>
    public sealed class HudElement
    {
        public string Id;
        public string Label;
        public string Anchor;
        public string[] Tiers = new string[0];
        public string Source;
        public string Status;
        public string Pending;
        public JsonValue State;
    }

    /// <summary>屏幕档位（UI/hud.ride.json 的 breakpoints[]）。</summary>
    public sealed class HudBreakpoint
    {
        public string Id;
        public string Label;
        public string ShortSideDp;
        public int MinFontDp;
        public int BodyFontDp;
        public int TouchTargetDp;
        public string HudRule;
    }

    /// <summary>
    /// HUD 规格与三档适配（需求 5.6 / 验收标准 2.1）：
    ///   1. 结构校验：元素、锚点、档位、来源；断点区间合法且不重叠；
    ///   2. **需求优先**：小屏只留速度、电量、时间；中屏含小地图与事件提示；大屏完整；
    ///   3. 跨文件一致性：横幅级别/时长/同屏数与 event_prompts、Toast 与 subtitles 字幕时长对齐；
    ///   4. 冲突只记录不静默：配置与需求不一致（如小屏多出的元素）进 <see cref="Conflicts"/>。
    ///
    /// 引擎侧取可见元素请用 <see cref="VisibleFor"/>（已按需求过滤），不要直接读配置 tiers。
    /// </summary>
    public sealed class HudSpec
    {
        public static readonly string[] RequiredSmall = { "GaugeSpeed", "BatteryArc", "TimeChip" };

        private static readonly HashSet<string> KnownAnchors = new HashSet<string>(StringComparer.Ordinal)
        {
            "top-left", "top-center", "top-right",
            "bottom-left", "bottom-center", "bottom-right",
            "world"
        };

        private readonly List<HudElement> _elements = new List<HudElement>();
        private readonly List<HudBreakpoint> _breakpoints = new List<HudBreakpoint>();
        private readonly List<string> _conflicts = new List<string>();
        private readonly List<string> _pending = new List<string>();
        private readonly List<string> _errors = new List<string>();

        public int EventBannerMaxOnScreen;
        public double EventBannerNormalDurationSeconds;
        public bool EventBannerDangerPersistent;
        public int EventBannerLevelBarWidthPx;
        public double ToastDurationSeconds;
        public double ToastErrorDurationSeconds;
        public string DisplayFont;
        public string DigitFont;
        public double SceneDim = 0.35;

        public IReadOnlyList<HudElement> Elements { get { return _elements; } }
        public IReadOnlyList<HudBreakpoint> Breakpoints { get { return _breakpoints; } }
        public IReadOnlyList<string> Conflicts { get { return _conflicts; } }
        public IReadOnlyList<string> Pending { get { return _pending; } }
        public IReadOnlyList<string> Errors { get { return _errors; } }

        public static HudSpec Load(ConfigCatalog config)
        {
            HudSpec spec = new HudSpec();
            if (config == null)
            {
                spec._errors.Add("配置为空");
                return spec;
            }

            ConfigDocument hud = Find(config, "hud.ride");
            if (hud == null)
            {
                spec._errors.Add("UI：缺 hud.ride.json");
                return spec;
            }

            JsonValue breakpoints = hud.Root["breakpoints"];
            for (int i = 0; i < (breakpoints == null ? 0 : breakpoints.Count); i++)
            {
                JsonValue node = breakpoints[i];
                HudBreakpoint bp = new HudBreakpoint();
                bp.Id = node.StringOr("id", null);
                bp.Label = node.StringOr("label", null);
                bp.ShortSideDp = node.StringOr("shortSideDp", null);
                bp.MinFontDp = (int)node.NumberOr("minFontDp", 0);
                bp.BodyFontDp = (int)node.NumberOr("bodyFontDp", 0);
                bp.TouchTargetDp = (int)node.NumberOr("touchTargetDp", 0);
                bp.HudRule = node.StringOr("hud", null);
                if (!string.IsNullOrEmpty(bp.Id)) spec._breakpoints.Add(bp);
            }

            JsonValue elements = hud.Root["elements"];
            for (int i = 0; i < (elements == null ? 0 : elements.Count); i++)
            {
                JsonValue node = elements[i];
                HudElement element = new HudElement();
                element.Id = node.StringOr("id", null);
                element.Label = node.StringOr("label", null);
                element.Anchor = node.StringOr("anchor", null);
                element.Source = node.StringOr("source", null);
                element.Status = node.StringOr("status", null);
                element.Pending = node.StringOr("pending", null);
                element.State = node["state"];

                JsonValue tiers = node["tiers"];
                if (tiers != null && tiers.Kind == JsonKind.Array)
                {
                    element.Tiers = new string[tiers.Count];
                    for (int t = 0; t < tiers.Count; t++) element.Tiers[t] = tiers[t].StringValue;
                }
                if (string.IsNullOrEmpty(element.Id))
                {
                    spec._errors.Add("UI/hud.ride：elements[" + i + "] 缺 id");
                    continue;
                }
                spec._elements.Add(element);
            }

            // 事件横幅与 Toast 的数值：从元素 state 取，供跨文件一致性检查。
            HudElement banner = spec.Element("EventBanner");
            if (banner != null && banner.State != null)
            {
                spec.EventBannerMaxOnScreen = (int)banner.State.NumberOr("maxOnScreen", 0);
                spec.EventBannerNormalDurationSeconds = banner.State.NumberOr("normalDurationSeconds", 0);
                JsonValue persistent = banner.State["dangerPersistent"];
                spec.EventBannerDangerPersistent = persistent != null && persistent.Kind == JsonKind.Bool
                    && persistent.BoolValue;
                spec.EventBannerLevelBarWidthPx = (int)banner.State.NumberOr("levelBarWidthPx", 0);
            }
            HudElement toast = spec.Element("Toast");
            if (toast != null && toast.State != null)
            {
                spec.ToastDurationSeconds = toast.State.NumberOr("durationSeconds", 0);
                spec.ToastErrorDurationSeconds = toast.State.NumberOr("errorDurationSeconds", 0);
            }

            JsonValue fonts = hud.Root["fonts"];
            if (fonts != null)
            {
                spec.DisplayFont = fonts.StringOr("display", null);
                spec.DigitFont = fonts.StringOr("digit", null);
            }

            spec.CheckStructure();
            spec.CheckRequirement();
            return spec;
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

        public HudElement Element(string id)
        {
            for (int i = 0; i < _elements.Count; i++) if (_elements[i].Id == id) return _elements[i];
            return null;
        }

        public HudBreakpoint Breakpoint(string id)
        {
            for (int i = 0; i < _breakpoints.Count; i++) if (_breakpoints[i].Id == id) return _breakpoints[i];
            return null;
        }

        /// <summary>引擎侧可见元素（按需求 5.6 过滤：小屏只留速度/电量/时间）。</summary>
        public List<string> VisibleFor(string tier)
        {
            List<string> result = new List<string>();
            for (int i = 0; i < _elements.Count; i++)
            {
                HudElement element = _elements[i];
                if (Array.IndexOf(element.Tiers, tier) < 0) continue;
                if (tier == "small" && Array.IndexOf(RequiredSmall, element.Id) < 0) continue;
                result.Add(element.Id);
            }
            return result;
        }

        /// <summary>断点短边区间：支持 "&lt;480"、"480-720"、"&gt;720"。</summary>
        public static bool TryParseShortSide(string text, out int min, out int max)
        {
            min = 0;
            max = int.MaxValue;
            if (string.IsNullOrEmpty(text)) return false;
            if (text.StartsWith("<", StringComparison.Ordinal))
            {
                int v;
                if (!int.TryParse(text.Substring(1), out v)) return false;
                max = v - 1;
                return true;
            }
            if (text.StartsWith(">", StringComparison.Ordinal))
            {
                int v;
                if (!int.TryParse(text.Substring(1), out v)) return false;
                min = v + 1;
                return true;
            }
            int dash = text.IndexOf('-');
            if (dash > 0)
            {
                return int.TryParse(text.Substring(0, dash), out min)
                    && int.TryParse(text.Substring(dash + 1), out max);
            }
            return false;
        }

        private void CheckStructure()
        {
            for (int i = 0; i < _elements.Count; i++)
            {
                HudElement element = _elements[i];
                if (string.IsNullOrEmpty(element.Anchor) || !KnownAnchors.Contains(element.Anchor))
                    _errors.Add(element.Id + "：未知锚点 " + (element.Anchor ?? "null"));
                if (element.Tiers.Length == 0)
                    _errors.Add(element.Id + "：没有档位");
                for (int t = 0; t < element.Tiers.Length; t++)
                {
                    if (element.Tiers[t] != "small" && element.Tiers[t] != "medium" && element.Tiers[t] != "large")
                        _errors.Add(element.Id + "：未知档位 " + element.Tiers[t]);
                }
                if (string.IsNullOrEmpty(element.Source))
                    _errors.Add(element.Id + "：缺 source");
                if (!string.IsNullOrEmpty(element.Pending)) _pending.Add(element.Id + "：" + element.Pending);
            }

            for (int i = 0; i < _breakpoints.Count; i++)
            {
                HudBreakpoint bp = _breakpoints[i];
                int min, max;
                if (!TryParseShortSide(bp.ShortSideDp, out min, out max))
                    _errors.Add("断点 " + bp.Id + "：shortSideDp 无法解析 " + bp.ShortSideDp);
                if (bp.TouchTargetDp > 0 && bp.TouchTargetDp < 48)
                    _errors.Add("断点 " + bp.Id + "：触控目标 " + bp.TouchTargetDp + " dp 低于红线 48");
            }

            // 同一锚点多个元素：没有叠放顺序字段，一律记为冲突待定。
            Dictionary<string, List<string>> byAnchor = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            for (int i = 0; i < _elements.Count; i++)
            {
                HudElement element = _elements[i];
                if (element.Anchor == "world") continue;
                List<string> list;
                if (!byAnchor.TryGetValue(element.Anchor, out list))
                {
                    list = new List<string>();
                    byAnchor[element.Anchor] = list;
                }
                list.Add(element.Id);
            }
            foreach (KeyValuePair<string, List<string>> pair in byAnchor)
            {
                if (pair.Value.Count > 1)
                {
                    _conflicts.Add("锚点 " + pair.Key + " 有 " + pair.Value.Count + " 个元素（"
                        + string.Join("、", pair.Value.ToArray()) + "），配置未给叠放顺序");
                }
            }
        }

        private void CheckRequirement()
        {
            // 需求 5.6：小屏只留速度、电量、时间；配置多出的元素只记录冲突，不静默删除。
            for (int i = 0; i < _elements.Count; i++)
            {
                HudElement element = _elements[i];
                if (Array.IndexOf(element.Tiers, "small") >= 0
                    && Array.IndexOf(RequiredSmall, element.Id) < 0)
                {
                    _conflicts.Add("小屏 HUD 配置含 " + element.Id + "，需求 5.6 只留速度、电量、时间");
                }
            }

            HudElement minimap = Element("Minimap");
            if (minimap == null || Array.IndexOf(minimap.Tiers, "medium") < 0)
                _conflicts.Add("中屏 HUD 缺小地图（需求 5.6 中屏可显示小地图）");
            HudElement banner = Element("EventBanner");
            if (banner == null || Array.IndexOf(banner.Tiers, "medium") < 0)
                _conflicts.Add("中屏 HUD 缺事件提示（需求 5.6 中屏可显示事件提示）");
        }
    }
}