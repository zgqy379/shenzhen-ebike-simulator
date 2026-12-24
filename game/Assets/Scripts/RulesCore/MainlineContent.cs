using System;
using System.Collections.Generic;
using SZDQ.Config;

namespace SZDQ.RulesCore
{
    /// <summary>
    /// 从 ConfigBundle 文本字典加载全量同步事件库（Web 扩展事件 + 12 M1 逐分支数值表）、路段规则、池、上下文与 7 结局。
    /// 强校验：所有池内 ID 必须在 ById 中；每个 choice 事件的选项数与后果数严格相等，缺一个直接抛错，
    /// 杜绝过去「池里 12 个 M1 ID 在目录里查不到被静默跳过」或「M1 Outcomes 为空按 0 结算」的问题。
    /// </summary>
    public sealed class MainlineContent
    {
        public MainlineTuning Tuning = new MainlineTuning();
        public readonly List<ZoneDef> Zones = new List<ZoneDef>();
        public readonly List<SessionEventDef> Events = new List<SessionEventDef>();
        public readonly Dictionary<string, SessionEventDef> ById = new Dictionary<string, SessionEventDef>(StringComparer.Ordinal);
        public readonly Dictionary<string, string[]> Pools = new Dictionary<string, string[]>(StringComparer.Ordinal);
        public readonly Dictionary<string, int> DefaultChoice = new Dictionary<string, int>(StringComparer.Ordinal);
        public readonly Dictionary<string, ContextRuleCore> Context = new Dictionary<string, ContextRuleCore>(StringComparer.Ordinal);
        public readonly List<string> EventCycle = new List<string>();
        public EndingRuleSetCore Endings;
        public string LoadStatus = string.Empty;
        /// <summary>events_library.json 声明的 eventCount（包内探针据此核对合并后总数自洽，不再写死条数）。</summary>
        public int DeclaredEventCount;
        /// <summary>events_library.json 声明的 extensionCount。</summary>
        public int DeclaredExtensionCount;

        public const string SectionsKey = "Rules/city_sections.json";
        public const string M1OutcomesKey = "Rules/city_m1_outcomes.json";
        public const string LibraryKey = "Rules/events_library.json";

        public int ChoiceEventCount
        {
            get { int n = 0; for (int i = 0; i < Events.Count; i++) if (Events[i].HasChoices) n++; return n; }
        }

        public int AutoEventCount { get { return Events.Count - ChoiceEventCount; } }

        public static MainlineContent Load(IDictionary<string, string> texts, float routeTotalM)
        {
            if (texts == null) throw new Exception("MainlineContent.Load: texts 为空");
            var c = new MainlineContent();
            float total = routeTotalM > 1f ? routeTotalM : 7773.7f;

            JsonValue secRoot = ParseObj(texts, SectionsKey);
            c.Tuning = ParseTuning(secRoot);
            JsonValue zones = secRoot["zones"];
            if (zones == null || zones.Kind != JsonKind.Array || zones.Count == 0)
                throw new Exception(SectionsKey + " zones 为空");
            for (int i = 0; i < zones.Count; i++)
            {
                JsonValue z = zones[i];
                var zd = new ZoneDef
                {
                    Id = z.StringOr("id", "Z" + i),
                    Name = z.StringOr("name", z.StringOr("id", "路段")),
                    RoadScope = z.StringOr("roadScope", string.Empty),
                    Hint = z.StringOr("hint", string.Empty),
                    Pool = z.StringOr("pool", "S3"),
                    StartM = (float)z.NumberOr("startM", 0),
                    EndM = (float)z.NumberOr("endM", 0),
                    LimitKmh = (float)z.NumberOr("limitKmh", 25),
                    Push = GetBool(z, "push", false),
                    Narrow = GetBool(z, "narrow", false),
                    IntervalMinSec = (float)z.NumberOr("intervalMinSec", 30),
                    IntervalMaxSec = (float)z.NumberOr("intervalMaxSec", 42)
                };
                if (zd.EndM <= zd.StartM) zd.EndM = total;
                if (zd.LimitKmh <= 0f || zd.LimitKmh > c.Tuning.HardMaxSpeedKmh + 0.01f)
                    throw new Exception(zd.Id + " limitKmh 非法或超 25 km/h 硬上限：" + zd.LimitKmh);
                c.Zones.Add(zd);
            }
            for (int i = 0; i < c.Zones.Count; i++)
            {
                ZoneDef z = c.Zones[i];
                if (i == 0 && Math.Abs(z.StartM) > 0.05f) throw new Exception("首个 city zone startM 必须为 0");
                if (i > 0 && Math.Abs(z.StartM - c.Zones[i - 1].EndM) > 0.5f)
                    throw new Exception("city zone 区间不连续：" + z.Id + " startM=" + z.StartM);
                if (z.IntervalMaxSec < z.IntervalMinSec || z.IntervalMinSec <= 0f)
                    throw new Exception(z.Id + " interval 区间非法");
            }
            if (Math.Abs(c.Zones[c.Zones.Count - 1].EndM - total) > 1f)
                throw new Exception("最后一个 city zone 未覆盖路线终点 total=" + total);

            JsonValue libRoot = ParseObj(texts, LibraryKey);
            c.DeclaredEventCount = (int)libRoot.NumberOr("eventCount", 0);
            c.DeclaredExtensionCount = (int)libRoot.NumberOr("extensionCount", 0);
            JsonValue pools = libRoot["pools"];
            if (pools != null && pools.Kind == JsonKind.Object)
                for (int i = 0; i < pools.Members.Count; i++)
                    c.Pools[pools.Members[i].Key] = Strings(pools.Members[i].Value);

            JsonValue defs = libRoot["defaultChoice"];
            if (defs != null && defs.Kind == JsonKind.Object)
                for (int i = 0; i < defs.Members.Count; i++)
                    if (defs.Members[i].Value != null && defs.Members[i].Value.Kind == JsonKind.Number)
                        c.DefaultChoice[defs.Members[i].Key] = (int)defs.Members[i].Value.NumberValue;

            JsonValue ctx = libRoot["context"];
            if (ctx != null && ctx.Kind == JsonKind.Object)
            {
                for (int i = 0; i < ctx.Members.Count; i++)
                {
                    JsonValue v = ctx.Members[i].Value;
                    c.Context[ctx.Members[i].Key] = new ContextRuleCore
                    {
                        Seasons = Strings(v["seasons"]),
                        Times = Strings(v["times"]),
                        Conditions = Strings(v["conditions"])
                    };
                }
            }
            JsonValue cyc = libRoot["eventCycle"];
            if (cyc != null && cyc.Kind == JsonKind.Array)
                for (int i = 0; i < cyc.Count; i++) c.EventCycle.Add(cyc[i].StringValue);

            JsonValue eventsArr = libRoot["events"];
            if (eventsArr == null || eventsArr.Kind != JsonKind.Array)
                throw new Exception(LibraryKey + " events 缺失");
            for (int i = 0; i < eventsArr.Count; i++)
            {
                JsonValue item = eventsArr[i];
                var ev = new SessionEventDef
                {
                    Id = item.StringOr("id", string.Empty),
                    Name = item.StringOr("name", string.Empty),
                    Category = item.StringOr("category", string.Empty),
                    CategoryLabel = item.StringOr("categoryLabel", string.Empty),
                    Subtitle = item.StringOr("subtitle", string.Empty),
                    DurationSec = (float)item.NumberOr("durationSeconds", 6.0),
                    HasChoices = item.StringOr("mode", "auto") == "choice"
                };
                JsonValue choices = item["choices"];
                if (choices != null && choices.Kind == JsonKind.Array)
                    for (int j = 0; j < choices.Count; j++)
                    {
                        JsonValue cn = choices[j];
                        ev.Choices.Add(new ChoiceDef
                        {
                            Id = cn.StringOr("id", ev.Id + "-C" + (j + 1)),
                            Label = cn.StringOr("label", string.Empty),
                            Consequence = cn.StringOr("consequence", string.Empty)
                        });
                    }
                JsonValue outs = item["outcomes"];
                if (outs != null && outs.Kind == JsonKind.Array)
                    for (int j = 0; j < outs.Count; j++) ev.Outcomes.Add(ParseExtensionOutcome(outs[j]));
                c.Events.Add(ev);
            }

            // 合并 12 个 M1 事件，后果严格取 city_m1_outcomes.json 逐分支表
            Dictionary<string, Dictionary<string, OutcomeDef>> m1Out = ParseM1Outcomes(ParseObj(texts, M1OutcomesKey));
            JsonValue m1Arr = libRoot["m1Events"];
            if (m1Arr == null || m1Arr.Kind != JsonKind.Array) throw new Exception(LibraryKey + " 缺 m1Events");
            int m1Merged = 0;
            for (int i = 0; i < m1Arr.Count; i++)
            {
                string id = m1Arr[i].StringValue;
                if (c.ById.ContainsKey(id)) { m1Merged++; continue; }
                string evKey = "Events/" + id + ".json";
                JsonValue doc = ParseObj(texts, evKey);
                var ev = new SessionEventDef
                {
                    Id = doc.StringOr("id", id),
                    Name = doc.StringOr("name", id),
                    Category = doc.StringOr("category", string.Empty),
                    CategoryLabel = doc.StringOr("categoryLabel", string.Empty),
                    DurationSec = (float)doc.NumberOr("durationSeconds", 6.0),
                    IsM1 = true
                };
                JsonValue fb = doc["feedback"];
                ev.Subtitle = fb != null ? fb.StringOr("subtitle", string.Empty) : string.Empty;
                if (string.IsNullOrEmpty(ev.Subtitle) && doc["consequences"] != null && doc["consequences"].Count > 0)
                    ev.Subtitle = doc["consequences"][0].StringOr("text", string.Empty);

                JsonValue choices = doc["choices"];
                if (choices != null && choices.Kind == JsonKind.Array)
                    for (int j = 0; j < choices.Count; j++)
                    {
                        JsonValue cn = choices[j];
                        ev.Choices.Add(new ChoiceDef
                        {
                            Id = cn.StringOr("id", id + "-C" + (j + 1)),
                            Label = cn.StringOr("label", string.Empty),
                            Consequence = cn.StringOr("consequence", string.Empty)
                        });
                    }
                ev.HasChoices = ev.Choices.Count > 0;

                JsonValue micros = doc["microResponses"];
                if (micros != null && micros.Kind == JsonKind.Array)
                    for (int j = 0; j < micros.Count; j++)
                    {
                        JsonValue mn = micros[j];
                        if (mn == null || mn.Kind != JsonKind.Object)
                            throw new Exception(id + " microResponses 含非对象项");
                        if (GetBool(mn, "affectsOutcome", false))
                            throw new Exception(id + " 微应对 affectsOutcome 必须为 false（W4 / ES-005）：" + mn.StringOr("id", "?"));
                        ev.MicroResponses.Add(new MicroResponseDef
                        {
                            Id = mn.StringOr("id", id + "-MR" + (j + 1)),
                            Action = mn.StringOr("action", string.Empty),
                            Text = mn.StringOr("text", string.Empty),
                            SubtitleMonologue = mn.StringOr("subtitleMonologue", string.Empty),
                            CameraFeedback = mn.StringOr("cameraFeedback", string.Empty),
                            SfxFeedback = mn.StringOr("sfxFeedback", string.Empty),
                            AffectsOutcome = false
                        });
                    }

                if (!m1Out.TryGetValue(id, out Dictionary<string, OutcomeDef> om))
                    throw new Exception("city_m1_outcomes.json 缺事件 " + id);
                if (ev.HasChoices)
                {
                    for (int j = 0; j < ev.Choices.Count; j++)
                    {
                        ChoiceDef ch = ev.Choices[j];
                        if (!om.TryGetValue(ch.Id, out OutcomeDef od))
                            throw new Exception("city_m1_outcomes.json 缺分支 " + ch.Id);
                        if (string.IsNullOrEmpty(od.Text)) od.Text = ch.Consequence;
                        ev.Outcomes.Add(od);
                    }
                }
                else
                {
                    OutcomeDef od;
                    if (!om.TryGetValue("auto", out od))
                        foreach (var kv in om) { od = kv.Value; break; }
                    if (od == null) throw new Exception("city_m1_outcomes.json 缺自动后果 " + id);
                    if (string.IsNullOrEmpty(od.Text)) od.Text = ev.Subtitle;
                    ev.Outcomes.Add(od);
                }
                c.Events.Add(ev);
                m1Merged++;
            }

            for (int i = 0; i < c.Events.Count; i++)
            {
                SessionEventDef ev = c.Events[i];
                if (string.IsNullOrEmpty(ev.Id) || c.ById.ContainsKey(ev.Id))
                    throw new Exception("事件 id 为空或重复：" + ev.Id);
                if (ev.HasChoices)
                {
                    if (ev.Choices.Count < 2 || ev.Outcomes.Count != ev.Choices.Count)
                        throw new Exception(ev.Id + " 选项与后果数不一致 choices=" + ev.Choices.Count + " outcomes=" + ev.Outcomes.Count);
                }
                else if (ev.Outcomes.Count < 1)
                {
                    throw new Exception(ev.Id + " 自动事件缺后果数值");
                }
                for (int j = 0; j < ev.MicroResponses.Count; j++)
                    if (ev.MicroResponses[j] == null || ev.MicroResponses[j].AffectsOutcome || string.IsNullOrEmpty(ev.MicroResponses[j].Action))
                        throw new Exception(ev.Id + " 微应对定义非法（action 必填且 affectsOutcome 必须为 false）");
                if (ev.IsM1 && ev.Choices.Count + ev.MicroResponses.Count < 2)
                    throw new Exception(ev.Id + " M1 事件应对数不足 2（choices=" + ev.Choices.Count + " microResponses=" + ev.MicroResponses.Count + "，违反 ES-003 / 需求 13.3 W4 口径）");
                c.ById[ev.Id] = ev;
            }

            foreach (var kv in c.Pools)
            {
                string[] arr = kv.Value ?? new string[0];
                for (int i = 0; i < arr.Length; i++)
                    if (!c.ById.ContainsKey(arr[i]))
                        throw new Exception("事件池 " + kv.Key + " 引用了不存在的 id：" + arr[i]);
            }

            c.Endings = EndingRuleSetCore.Parse(Req(texts, EndingRuleSetCore.BundleKey));
            if (c.Endings.Endings.Count != 7) throw new Exception("endings.json 结局数不是 7：" + c.Endings.Endings.Count);

            c.LoadStatus = "events=" + c.Events.Count + ",extension=" + (c.Events.Count - m1Merged)
                + ",m1=" + m1Merged + ",choice=" + c.ChoiceEventCount + ",auto=" + c.AutoEventCount
                + ",zones=" + c.Zones.Count + ",pools=" + c.Pools.Count;
            return c;
        }

        public ZoneDef FindZone(float routeS)
        {
            for (int i = 0; i < Zones.Count; i++)
                if (routeS >= Zones[i].StartM && routeS < Zones[i].EndM) return Zones[i];
            if (Zones.Count == 0) return null;
            return routeS < Zones[0].StartM ? Zones[0] : Zones[Zones.Count - 1];
        }

        public bool MatchesClimate(string id, string season, string time, string condition)
        {
            ContextRuleCore rule;
            return id != null && Context.TryGetValue(id, out rule) && rule != null
                ? rule.Matches(season, time, condition)
                : true;
        }

        private static MainlineTuning ParseTuning(JsonValue root)
        {
            var t = new MainlineTuning
            {
                HardMaxSpeedKmh = (float)root.NumberOr("hardMaxSpeedKmh", 25),
                PushWalkSpeedKmh = (float)root.NumberOr("pushWalkSpeedKmh", 4),
                BatteryStartPercent = (float)root.NumberOr("batteryStartPercent", 40),
                BatteryEcoThreshold = (float)root.NumberOr("batteryEcoThreshold", 15),
                BatteryEcoSpeedLimitKmh = (float)root.NumberOr("batteryEcoSpeedLimitKmh", 15),
                SwapCostYuan = (int)root.NumberOr("swapCostYuan", 8),
                NonFineWalletFloorYuan = (int)root.NumberOr("nonFineWalletFloorYuan", 0),
                CorridorMinLateral = (float)root.NumberOr("corridorMinLateral", -3.5),
                CorridorMaxLateral = (float)root.NumberOr("corridorMaxLateral", 11),
                NarrowMinLateral = (float)root.NumberOr("narrowMinLateral", 4.2),
                NarrowMaxLateral = (float)root.NumberOr("narrowMaxLateral", 5.9),
                WeatherDurationSec = (float)root.NumberOr("weatherDurationSec", 240),
                MotorLaneLateralThreshold = (float)root.NumberOr("motorLaneLateralThreshold", 3.8),
                ViolationTriggerSec = (float)root.NumberOr("violationTriggerSec", 2),
                ViolationCooldownSec = (float)root.NumberOr("violationCooldownSec", 70),
                RepeatLaneCooldownSec = (float)root.NumberOr("repeatLaneCooldownSec", 55),
                ReverseTriggerSec = (float)root.NumberOr("reverseTriggerSec", 2),
                ReverseCooldownSec = (float)root.NumberOr("reverseCooldownSec", 80),
                FirstEventDelaySec = (float)root.NumberOr("firstEventDelaySec", 20)
            };
            string[] rain = Strings(root["rainOnlyIds"]);
            for (int i = 0; i < rain.Length; i++) t.RainOnlyIds.Add(rain[i]);
            string[] clear = Strings(root["clearOnlyIds"]);
            for (int i = 0; i < clear.Length; i++) t.ClearOnlyIds.Add(clear[i]);
            string[] skip = Strings(root["poolSkipIds"]);
            if (skip.Length == 0) skip = new[] { "R01", "R03", "R04", "R06" };
            for (int i = 0; i < skip.Length; i++) t.PoolSkipIds.Add(skip[i]);
            return t;
        }

        private static OutcomeDef ParseExtensionOutcome(JsonValue o)
        {
            var d = BaseOutcome(o);
            JsonValue climate = o["climate"];
            if (climate != null && climate.Kind == JsonKind.Object)
            {
                string cond = climate.StringOr("condition", string.Empty);
                if (!string.IsNullOrEmpty(cond)) d.WeatherAfter = cond;
            }
            return d;
        }

        private static OutcomeDef BaseOutcome(JsonValue o)
        {
            var d = new OutcomeDef
            {
                StatusDelta = (int)o.NumberOr("status", 0),
                WalletDelta = (int)o.NumberOr("wallet", 0),
                TimeSeconds = (int)o.NumberOr("time", 0),
                BatteryDelta = (int)o.NumberOr("battery", 0),
                Spend = GetBool(o, "spend", false),
                Kind = o.StringOr("kind", "info"),
                Text = o.StringOr("text", string.Empty),
                Chronicle = o.StringOr("chronicle", string.Empty),
                Visual = o.StringOr("visual", string.Empty),
                WeatherAfter = o.StringOr("weatherAfter", string.Empty),
                Source = o.StringOr("source", string.Empty),
                CrashRisk = (float)o.NumberOr("crashRisk", 0.0),
                FineRisk = (float)o.NumberOr("fineRisk", 0.0),
                FineWalletFallback = (int)o.NumberOr("fineWallet", -50)
            };
            JsonValue bs = o["batterySet"];
            if (bs != null && bs.Kind == JsonKind.Number) { d.HasBatterySet = true; d.BatterySet = (float)bs.NumberValue; }
            JsonValue fine = o["fine"];
            if (fine != null && fine.Kind == JsonKind.Bool) { d.HasFineExplicit = true; d.FineExplicit = fine.BoolValue; }
            JsonValue crash = o["crash"];
            if (crash != null && crash.Kind == JsonKind.Bool) { d.HasCrashExplicit = true; d.CrashExplicit = crash.BoolValue; }
            JsonValue wr = o["walletRange"];
            if (wr != null && wr.Kind == JsonKind.Array && wr.Count >= 2)
            {
                int a = (int)wr[0].NumberValue, b = (int)wr[1].NumberValue;
                d.HasWalletRange = true;
                d.WalletRangeMin = Math.Min(a, b);
                d.WalletRangeMax = Math.Max(a, b);
            }
            return d;
        }

        private static Dictionary<string, Dictionary<string, OutcomeDef>> ParseM1Outcomes(JsonValue root)
        {
            var result = new Dictionary<string, Dictionary<string, OutcomeDef>>(StringComparer.Ordinal);
            JsonValue evs = root["events"];
            if (evs == null || evs.Kind != JsonKind.Object) throw new Exception("city_m1_outcomes.json 缺 events 对象");
            for (int i = 0; i < evs.Members.Count; i++)
            {
                string id = evs.Members[i].Key;
                JsonValue inner = evs.Members[i].Value;
                var map = new Dictionary<string, OutcomeDef>(StringComparer.Ordinal);
                for (int j = 0; j < inner.Members.Count; j++)
                    map[inner.Members[j].Key] = BaseOutcome(inner.Members[j].Value);
                result[id] = map;
            }
            return result;
        }

        private static string Req(IDictionary<string, string> texts, string key)
        {
            string raw;
            if (texts.TryGetValue(key, out raw) && !string.IsNullOrEmpty(raw)) return raw;
            throw new Exception("ConfigBundle 缺少配置键：" + key);
        }

        private static JsonValue ParseObj(IDictionary<string, string> texts, string key)
        {
            JsonValue root;
            string err;
            string raw = Req(texts, key);
            if (!Json.TryParse(raw, out root, out err) || root == null || root.Kind != JsonKind.Object)
                throw new Exception("JSON 解析失败 " + key + "：" + err);
            return root;
        }

        private static bool GetBool(JsonValue obj, string key, bool fallback)
        {
            JsonValue v = obj[key];
            return v != null && v.Kind == JsonKind.Bool ? v.BoolValue : fallback;
        }

        private static string[] Strings(JsonValue arr)
        {
            if (arr == null || arr.Kind != JsonKind.Array) return new string[0];
            var list = new List<string>();
            for (int i = 0; i < arr.Count; i++) list.Add(arr[i].StringValue);
            return list.ToArray();
        }
    }
}
