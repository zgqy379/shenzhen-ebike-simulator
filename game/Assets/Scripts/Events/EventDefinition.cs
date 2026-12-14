using System;
using System.Collections.Generic;
using SZDQ.Config;

namespace SZDQ.Events
{
    /// <summary>
    /// 一个 M1 事件的运行时定义。字段逐项来自 Config/Events/&lt;id&gt;.json，
    /// 数值后果来自 Tuning/event_outcomes.json 与 Rules/penalties.json，不在此复制。
    /// </summary>
    public sealed class EventDefinition
    {
        public string Id;
        public string Name;
        public string Category;
        public string[] Segments = new string[0];
        public double DurationSeconds;
        public bool Interruptible;
        public string AudioId;
        public string AudioPath;
        public string FeedbackSubtitle;
        public string FeedbackUiPrompt;
        public string FeedbackHaptics;
        public string FeedbackSfx;
        public string FeedbackVoiceTrack;
        public string AcceptanceCaseId;
        public string[] Assertions = new string[0];
        public string ChronicleUnlock;
        public double DensityMinSeconds = 8.0;
        public double DensityMaxSeconds = 12.0;
        public TriggerRuleRef TriggerSource = TriggerRuleRef.None;

        public List<EventChoice> Choices = new List<EventChoice>();
        public List<EventMicroResponse> MicroResponses = new List<EventMicroResponse>();
        public List<EventConsequence> Consequences = new List<EventConsequence>();

        public EventTriggerRule Trigger;

        /// <summary>玩家应对总数（选择 + 微应对）；13.3 要求 ≥2。</summary>
        public int ResponseCount
        {
            get { return Choices.Count + MicroResponses.Count; }
        }

        /// <summary>事件优先级：执法 &gt; 天气/事故 &gt; 交通 &gt; 风景。同刻只处理一个。</summary>
        public int Priority
        {
            get
            {
                if (Id != null && Id.StartsWith("R", StringComparison.Ordinal)) return 3;
                if (Id != null && (Id.StartsWith("W", StringComparison.Ordinal) || Id.StartsWith("A", StringComparison.Ordinal))) return 2;
                if (Id != null && Id.StartsWith("T", StringComparison.Ordinal)) return 1;
                return 0;
            }
        }

        public bool HasChoices
        {
            get { return Choices.Count > 0; }
        }

        /// <summary>从配置文档解析；错误累积到 errors，不抛异常（配置问题由启动流程统一呈现）。</summary>
        public static EventDefinition Parse(ConfigDocument doc, out List<string> errors, out TriggerRuleRef source)
        {
            errors = new List<string>();
            source = TriggerRuleRef.None;
            if (doc == null || doc.Root == null)
            {
                errors.Add("事件文档为空");
                return null;
            }

            JsonValue root = doc.Root;
            EventDefinition def = new EventDefinition();
            def.Id = root.StringOr("id", doc.Id);
            def.Name = root.StringOr("name", doc.Title);
            def.Category = root.StringOr("category", null);
            def.DurationSeconds = root.NumberOr("durationSeconds", 3.6);
            def.Interruptible = root["interruptible"] != null
                && root["interruptible"].Kind == JsonKind.Bool
                && root["interruptible"].BoolValue;
            def.Segments = ReadStrings(root["segments"]);
            def.ChronicleUnlock = root["chronicleUnlock"] != null && root["chronicleUnlock"].Kind == JsonKind.String
                ? root["chronicleUnlock"].StringValue
                : null;

            JsonValue feedback = root["feedback"];
            if (feedback != null)
            {
                def.FeedbackSubtitle = feedback.StringOr("subtitle", null);
                def.FeedbackUiPrompt = feedback.StringOr("uiPrompt", null);
                def.FeedbackHaptics = feedback.StringOr("haptics", null);
                def.FeedbackSfx = feedback.StringOr("sfx", null);
                def.FeedbackVoiceTrack = feedback.StringOr("voiceTrack", null);
            }

            JsonValue audio = root["audio"];
            if (audio != null)
            {
                def.AudioId = audio.StringOr("primaryId", null);
                def.AudioPath = audio.StringOr("path", null);
            }

            JsonValue acceptance = root["acceptance"];
            if (acceptance != null)
            {
                def.AcceptanceCaseId = acceptance.StringOr("automationCaseId", null);
                def.Assertions = ReadStrings(acceptance["assertions"]);
            }

            JsonValue trigger = root["trigger"];
            if (trigger != null)
            {
                JsonValue density = trigger["densityIntervalSeconds"];
                if (density != null)
                {
                    def.DensityMinSeconds = density.NumberOr("min", def.DensityMinSeconds);
                    def.DensityMaxSeconds = density.NumberOr("max", def.DensityMaxSeconds);
                }
            }

            // 触发规则：配置的 trigger.rule 优先，缺失回落到内置适配表。
            string ruleError;
            EventTriggerRule parsed = EventTriggerRule.FromJson(trigger == null ? null : trigger["rule"], out ruleError);
            if (parsed != null)
            {
                def.Trigger = parsed;
                source = TriggerRuleRef.Config;
            }
            else
            {
                EventTriggerRule fallback = M1TriggerTable.Get(def.Id);
                if (fallback != null)
                {
                    def.Trigger = fallback;
                    source = TriggerRuleRef.BuiltInTable;
                }
                else
                {
                    errors.Add(def.Id + "：没有可用触发规则（trigger.rule 缺失，内置表也没有）");
                }
            }

            // 玩家选择
            JsonValue choices = root["choices"];
            if (choices != null && choices.Kind == JsonKind.Array)
            {
                for (int i = 0; i < choices.Count; i++)
                {
                    JsonValue c = choices[i];
                    EventChoice choice = new EventChoice();
                    choice.Id = c.StringOr("id", def.Id + "-C" + i);
                    choice.Label = c.StringOr("label", null);
                    choice.ConsequenceText = c.StringOr("consequence", null);
                    if (string.IsNullOrEmpty(choice.Label))
                    {
                        errors.Add(def.Id + "：选择 " + choice.Id + " 缺 label");
                        continue;
                    }
                    def.Choices.Add(choice);
                }
            }

            // 微应对
            JsonValue micros = root["microResponses"];
            if (micros != null && micros.Kind == JsonKind.Array)
            {
                for (int i = 0; i < micros.Count; i++)
                {
                    JsonValue m = micros[i];
                    EventMicroResponse micro = new EventMicroResponse();
                    micro.Id = m.StringOr("id", def.Id + "-MR" + i);
                    micro.Action = m.StringOr("action", null);
                    micro.Text = m.StringOr("text", null);
                    micro.SubtitleMonologue = m.StringOr("subtitleMonologue", null);
                    micro.CameraFeedback = m.StringOr("cameraFeedback", null);
                    micro.SfxFeedback = m.StringOr("sfxFeedback", null);
                    micro.AffectsOutcome = m["affectsOutcome"] != null
                        && m["affectsOutcome"].Kind == JsonKind.Bool
                        && m["affectsOutcome"].BoolValue;
                    if (string.IsNullOrEmpty(micro.Action))
                    {
                        errors.Add(def.Id + "：微应对 " + micro.Id + " 缺 action");
                        continue;
                    }
                    if (micro.AffectsOutcome)
                    {
                        errors.Add(def.Id + "：微应对 " + micro.Id + " 的 affectsOutcome 必须为 false（W4 口径）");
                        continue;
                    }
                    def.MicroResponses.Add(micro);
                }
            }

            // 后果分支
            JsonValue consequences = root["consequences"];
            if (consequences != null && consequences.Kind == JsonKind.Array)
            {
                for (int i = 0; i < consequences.Count; i++)
                {
                    JsonValue c = consequences[i];
                    EventConsequence consequence = new EventConsequence();
                    consequence.Id = c.StringOr("id", def.Id + "-ORIGIN");
                    consequence.Text = c.StringOr("text", null);
                    consequence.Origin = c.StringOr("origin", null);
                    def.Consequences.Add(consequence);
                }
            }

            if (def.ResponseCount < 2)
            {
                errors.Add(def.Id + "：玩家应对数 " + def.ResponseCount + "（选择 + 微应对），13.3 要求 ≥2");
            }
            return def;
        }

        private static string[] ReadStrings(JsonValue array)
        {
            if (array == null || array.Kind != JsonKind.Array) return new string[0];
            string[] result = new string[array.Count];
            for (int i = 0; i < array.Count; i++) result[i] = array[i].StringValue;
            return result;
        }
    }

    /// <summary>触发规则来自哪里：配置自带 / 内置适配表 / 无。</summary>
    public enum TriggerRuleRef
    {
        None = 0,
        Config = 1,
        BuiltInTable = 2
    }
}