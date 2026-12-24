using System;
using System.Collections.Generic;
using System.Globalization;
using SZDQ.Config;

namespace SZDQ.RulesCore
{
    public sealed class EndingConditionCore
    {
        public int? CrashesMin;
        public int? BatteryMax;
        public int? WalletBelow;
        public int? FinesMin;
        public int? FinesEq;
        public int? StatusBelow;
        public int? StatusMin;
        public int? ClockMaxMinutes;
        public string ChronicleIncludes = string.Empty;
        public bool Default;
        public readonly List<EndingConditionCore> AnyOf = new List<EndingConditionCore>();

        public bool Matches(EndingInputCore input)
        {
            if (input == null) return false;
            if (Default) return true;
            if (CrashesMin.HasValue && input.Crashes < CrashesMin.Value) return false;
            if (BatteryMax.HasValue && input.Battery > BatteryMax.Value) return false;
            if (WalletBelow.HasValue && input.Wallet >= WalletBelow.Value) return false;
            if (FinesMin.HasValue && input.Fines < FinesMin.Value) return false;
            if (FinesEq.HasValue && input.Fines != FinesEq.Value) return false;
            if (StatusBelow.HasValue && input.Status >= StatusBelow.Value) return false;
            if (StatusMin.HasValue && input.Status < StatusMin.Value) return false;
            if (ClockMaxMinutes.HasValue && input.ClockMinutes > ClockMaxMinutes.Value) return false;
            if (!string.IsNullOrEmpty(ChronicleIncludes))
            {
                bool found = false;
                if (input.Chronicle != null)
                {
                    for (int i = 0; i < input.Chronicle.Count; i++)
                    {
                        string c = input.Chronicle[i] ?? string.Empty;
                        if (string.Equals(c, ChronicleIncludes, StringComparison.Ordinal)
                            || c.StartsWith(ChronicleIncludes, StringComparison.Ordinal))
                        {
                            found = true;
                            break;
                        }
                    }
                }
                if (!found) return false;
            }
            if (AnyOf.Count > 0)
            {
                bool any = false;
                for (int i = 0; i < AnyOf.Count; i++) if (AnyOf[i].Matches(input)) { any = true; break; }
                if (!any) return false;
            }
            return true;
        }
    }

    public sealed class EndingInputCore
    {
        public int Crashes;
        public int Battery = 100;
        public int Wallet = 50;
        public int Fines;
        public int Status = 70;
        public int ClockMinutes = 19 * 60;
        public IList<string> Chronicle = new List<string>();
    }

    public sealed class EndingDefCore
    {
        public int Order;
        public string Id = string.Empty;
        public string Title = string.Empty;
        public string Sub = string.Empty;
        public EndingConditionCore Rule = new EndingConditionCore();
    }

    public sealed class EndingRuleSetCore
    {
        public const string BundleKey = "Rules/endings.json";
        public readonly List<EndingDefCore> Endings = new List<EndingDefCore>();

        public EndingDefCore Get(string id)
        {
            for (int i = 0; i < Endings.Count; i++) if (Endings[i].Id == id) return Endings[i];
            return null;
        }

        public static EndingRuleSetCore Parse(string json)
        {
            JsonValue root;
            string err;
            if (!Json.TryParse(json, out root, out err) || root == null || root.Kind != JsonKind.Object)
                throw new Exception("endings.json 解析失败：" + err);

            var set = new EndingRuleSetCore();
            JsonValue arr = root["endings"];
            if (arr == null || arr.Kind != JsonKind.Array)
                throw new Exception("endings.json 缺 endings 数组");

            for (int i = 0; i < arr.Count; i++)
            {
                JsonValue item = arr[i];
                var def = new EndingDefCore
                {
                    Order = (int)item.NumberOr("order", i + 1),
                    Id = item.StringOr("id", string.Empty),
                    Title = item.StringOr("title", string.Empty),
                    Sub = item.StringOr("sub", string.Empty),
                    Rule = ParseCondition(item["rule"])
                };
                if (string.IsNullOrEmpty(def.Id)) throw new Exception("endings[" + i + "] 缺 id");
                set.Endings.Add(def);
            }
            set.Endings.Sort(delegate (EndingDefCore a, EndingDefCore b) { return a.Order.CompareTo(b.Order); });
            return set;
        }

        private static EndingConditionCore ParseCondition(JsonValue node)
        {
            var c = new EndingConditionCore();
            if (node == null || node.Kind != JsonKind.Object) return c;
            c.CrashesMin = NInt(node, "crashesMin");
            c.BatteryMax = NInt(node, "batteryMax");
            c.WalletBelow = NInt(node, "walletBelow");
            c.FinesMin = NInt(node, "finesMin");
            c.FinesEq = NInt(node, "finesEq");
            c.StatusBelow = NInt(node, "statusBelow");
            c.StatusMin = NInt(node, "statusMin");
            c.ClockMaxMinutes = NInt(node, "clockMaxMinutes");
            c.ChronicleIncludes = node.StringOr("chronicleIncludes", string.Empty);
            JsonValue d = node["default"];
            c.Default = d != null && d.Kind == JsonKind.Bool && d.BoolValue;
            JsonValue any = node["anyOf"];
            if (any != null && any.Kind == JsonKind.Array)
                for (int i = 0; i < any.Count; i++) c.AnyOf.Add(ParseCondition(any[i]));
            return c;
        }

        private static int? NInt(JsonValue node, string name)
        {
            JsonValue v = node[name];
            if (v == null || v.Kind != JsonKind.Number) return null;
            return (int)v.NumberValue;
        }
    }

    public static class EndingEvaluatorCore
    {
        public static EndingDefCore Evaluate(EndingRuleSetCore rules, EndingInputCore input, out string subText)
        {
            subText = string.Empty;
            if (rules == null || input == null) return null;
            for (int i = 0; i < rules.Endings.Count; i++)
            {
                EndingDefCore def = rules.Endings[i];
                if (def.Rule == null || !def.Rule.Matches(input)) continue;
                subText = FormatSub(def.Sub, input);
                return def;
            }
            return null;
        }

        private static string FormatSub(string template, EndingInputCore input)
        {
            return (template ?? string.Empty)
                .Replace("{clock}", FormatClock(input.ClockMinutes))
                .Replace("{fines}", input.Fines.ToString(CultureInfo.InvariantCulture));
        }

        public static string FormatClock(int minutes)
        {
            int m = ((minutes % 1440) + 1440) % 1440;
            int h = m / 60;
            int mm = m % 60;
            return h.ToString("00", CultureInfo.InvariantCulture) + ":" + mm.ToString("00", CultureInfo.InvariantCulture);
        }
    }
}
