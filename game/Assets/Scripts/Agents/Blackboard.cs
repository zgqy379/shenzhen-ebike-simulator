using System;
using System.Collections.Generic;
using SZDQ.Config;

namespace SZDQ.Agents
{
    public enum BbKind
    {
        None = 0,
        Number = 1,
        Bool = 2,
        Text = 3
    }

    /// <summary>黑board 里的一种值（不做装箱，避免每帧分配）。</summary>
    public struct BbValue
    {
        public BbKind Kind;
        public double Number;
        public bool Bool;
        public string Text;

        public static BbValue Num(double value)
        {
            BbValue v = new BbValue();
            v.Kind = BbKind.Number;
            v.Number = value;
            return v;
        }

        public static BbValue Flag(bool value)
        {
            BbValue v = new BbValue();
            v.Kind = BbKind.Bool;
            v.Bool = value;
            return v;
        }

        public static BbValue Str(string value)
        {
            BbValue v = new BbValue();
            v.Kind = BbKind.Text;
            v.Text = value;
            return v;
        }

        public static BbValue FromJson(JsonValue node)
        {
            if (node == null) return new BbValue();
            if (node.Kind == JsonKind.Number) return Num(node.NumberValue);
            if (node.Kind == JsonKind.Bool) return Flag(node.BoolValue);
            if (node.Kind == JsonKind.String) return Str(node.StringValue);
            return new BbValue();
        }

        public string Describe()
        {
            switch (Kind)
            {
                case BbKind.Number: return Number.ToString("0.###");
                case BbKind.Bool: return Bool ? "true" : "false";
                case BbKind.Text: return Text ?? string.Empty;
                default: return "(none)";
            }
        }
    }

    /// <summary>
    /// Agent 的黑board：行为树的参数入口（AI 配置的 blackboard 列表逐项落在这里）。
    /// 只做「按 key 取值 / 设值 / 比较」，不含业务语义。
    /// </summary>
    public sealed class Blackboard
    {
        private readonly Dictionary<string, BbValue> _values =
            new Dictionary<string, BbValue>(StringComparer.Ordinal);

        public void Set(string key, BbValue value)
        {
            if (string.IsNullOrEmpty(key)) return;
            _values[key] = value;
        }

        public void SetNumber(string key, double value) { Set(key, BbValue.Num(value)); }
        public void SetBool(string key, bool value) { Set(key, BbValue.Flag(value)); }
        public void SetText(string key, string value) { Set(key, BbValue.Str(value)); }

        public bool Has(string key)
        {
            return !string.IsNullOrEmpty(key) && _values.ContainsKey(key);
        }

        public bool TryGet(string key, out BbValue value)
        {
            value = new BbValue();
            return !string.IsNullOrEmpty(key) && _values.TryGetValue(key, out value);
        }

        public double GetNumber(string key, double fallback)
        {
            BbValue v;
            return TryGet(key, out v) && v.Kind == BbKind.Number ? v.Number : fallback;
        }

        public bool GetBool(string key, bool fallback)
        {
            BbValue v;
            return TryGet(key, out v) && v.Kind == BbKind.Bool ? v.Bool : fallback;
        }

        public string GetText(string key, string fallback)
        {
            BbValue v;
            return TryGet(key, out v) && v.Kind == BbKind.Text ? v.Text : fallback;
        }

        /// <summary>按 ops（&lt; &lt;= &gt; &gt;= == !=）比较黑board 值与右值；缺 key 返回 false。</summary>
        public bool Compare(string key, string op, BbValue rhs)
        {
            BbValue lhs;
            if (!TryGet(key, out lhs)) return false;

            if (lhs.Kind != rhs.Kind)
            {
                // 数字与文本不隐式互转：配置写错时宁可不触发，也不猜。
                return false;
            }

            switch (lhs.Kind)
            {
                case BbKind.Number:
                {
                    double a = lhs.Number;
                    double b = rhs.Number;
                    switch (op)
                    {
                        case "<": return a < b;
                        case "<=": return a <= b;
                        case ">": return a > b;
                        case ">=": return a >= b;
                        case "==": return Math.Abs(a - b) < 1e-9;
                        case "!=": return Math.Abs(a - b) >= 1e-9;
                        default: return false;
                    }
                }
                case BbKind.Bool:
                    if (op == "==") return lhs.Bool == rhs.Bool;
                    if (op == "!=") return lhs.Bool != rhs.Bool;
                    return false;
                case BbKind.Text:
                    if (op == "==") return string.Equals(lhs.Text, rhs.Text, StringComparison.Ordinal);
                    if (op == "!=") return !string.Equals(lhs.Text, rhs.Text, StringComparison.Ordinal);
                    return false;
                default:
                    return false;
            }
        }

        public IReadOnlyDictionary<string, BbValue> Values
        {
            get { return _values; }
        }
    }
}