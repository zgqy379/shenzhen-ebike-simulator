using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SZDQ.Config
{

    /// <summary>
    /// 极简 JSON 读写（Config 模块的底座）。
    ///
    /// 为什么自己写而不是引 Newtonsoft：
    ///   1. 团结 2022.3 里可用的 com.unity.nuget.newtonsoft-json 只带 Newtonsoft.Json 本体，
    ///      **不含** JSON Schema 校验 API（那是独立的 Newtonsoft.Json.Schema），
    ///      所以「Schema 校验」无论如何要自己实现，引入包只省掉一个解析器；
    ///   2. 改 Packages/manifest.json + packages-lock.json 会与并行任务抢同一份清单文件；
    ///   3. 本模块要求零第三方依赖（零预算），且能脱离引擎离线编译与跑测试。
    ///
    /// 只覆盖工程需要的子集：对象 / 数组 / 字符串 / 数字 / 布尔 / null。
    /// 数字统一用 double 存，读写用 R 格式往返，保证「写出来再读回来」一致。
    /// </summary>
    public enum JsonKind
    {
        Null,
        Bool,
        Number,
        String,
        Array,
        Object
    }

    /// <summary>JSON 值（DOM 节点）。</summary>
    public sealed class JsonValue
    {
        private readonly List<KeyValuePair<string, JsonValue>> _members = new List<KeyValuePair<string, JsonValue>>();
        private readonly List<JsonValue> _items = new List<JsonValue>();
        private readonly Dictionary<string, int> _index = new Dictionary<string, int>(StringComparer.Ordinal);

        private JsonValue(JsonKind kind)
        {
            Kind = kind;
        }

        public JsonKind Kind { get; private set; }

        public bool BoolValue { get; private set; }
        public double NumberValue { get; private set; }
        public string StringValue { get; private set; }

        /// <summary>对象成员（保持写入顺序，便于 diff 与回写稳定）。</summary>
        public IReadOnlyList<KeyValuePair<string, JsonValue>> Members
        {
            get { return _members; }
        }

        /// <summary>数组元素。</summary>
        public IReadOnlyList<JsonValue> Items
        {
            get { return _items; }
        }

        public int Count
        {
            get
            {
                if (Kind == JsonKind.Array) return _items.Count;
                if (Kind == JsonKind.Object) return _members.Count;
                return 0;
            }
        }

        public static JsonValue Null()
        {
            return new JsonValue(JsonKind.Null);
        }

        public static JsonValue Bool(bool value)
        {
            JsonValue v = new JsonValue(JsonKind.Bool);
            v.BoolValue = value;
            return v;
        }

        public static JsonValue Number(double value)
        {
            JsonValue v = new JsonValue(JsonKind.Number);
            v.NumberValue = value;
            return v;
        }

        public static JsonValue String(string value)
        {
            JsonValue v = new JsonValue(JsonKind.String);
            v.StringValue = value;
            return v;
        }

        public static JsonValue NewArray()
        {
            return new JsonValue(JsonKind.Array);
        }

        public static JsonValue NewObject()
        {
            return new JsonValue(JsonKind.Object);
        }

        /// <summary>数组追加元素。</summary>
        public void Add(JsonValue item)
        {
            if (Kind != JsonKind.Array) throw new InvalidOperationException("不是数组");
            _items.Add(item);
        }

        /// <summary>对象写入成员（同名覆盖）。</summary>
        public void Set(string name, JsonValue value)
        {
            if (Kind != JsonKind.Object) throw new InvalidOperationException("不是对象");
            int at;
            if (_index.TryGetValue(name, out at))
            {
                _members[at] = new KeyValuePair<string, JsonValue>(name, value);
                return;
            }
            _index.Add(name, _members.Count);
            _members.Add(new KeyValuePair<string, JsonValue>(name, value));
        }

        /// <summary>取成员；不存在返回 null。</summary>
        public JsonValue this[string name]
        {
            get
            {
                int at;
                if (Kind == JsonKind.Object && _index.TryGetValue(name, out at)) return _members[at].Value;
                return null;
            }
        }

        /// <summary>取数组元素；越界返回 null。</summary>
        public JsonValue this[int i]
        {
            get { return (Kind == JsonKind.Array && i >= 0 && i < _items.Count) ? _items[i] : null; }
        }

        /// <summary>成员是否存在。</summary>
        public bool Has(string name)
        {
            return Kind == JsonKind.Object && _index.ContainsKey(name);
        }

        /// <summary>取成员的数值；不存在或不是数字返回 fallback。</summary>
        public double NumberOr(string name, double fallback)
        {
            JsonValue v = this[name];
            return v != null && v.Kind == JsonKind.Number ? v.NumberValue : fallback;
        }

        /// <summary>取成员的字符串；不存在返回 fallback。</summary>
        public string StringOr(string name, string fallback)
        {
            JsonValue v = this[name];
            return v != null && v.Kind == JsonKind.String ? v.StringValue : fallback;
        }

        /// <summary>序列化成 JSON 文本（紧凑格式）。</summary>
        public string ToJson()
        {
            StringBuilder sb = new StringBuilder();
            Write(sb);
            return sb.ToString();
        }

        private void Write(StringBuilder sb)
        {
            switch (Kind)
            {
                case JsonKind.Null:
                    sb.Append("null");
                    break;
                case JsonKind.Bool:
                    sb.Append(BoolValue ? "true" : "false");
                    break;
                case JsonKind.Number:
                    sb.Append(NumberValue.ToString("R", CultureInfo.InvariantCulture));
                    break;
                case JsonKind.String:
                    WriteString(sb, StringValue);
                    break;
                case JsonKind.Array:
                    sb.Append('[');
                    for (int i = 0; i < _items.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        _items[i].Write(sb);
                    }
                    sb.Append(']');
                    break;
                case JsonKind.Object:
                    sb.Append('{');
                    for (int i = 0; i < _members.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        WriteString(sb, _members[i].Key);
                        sb.Append(':');
                        _members[i].Value.Write(sb);
                    }
                    sb.Append('}');
                    break;
            }
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            if (s != null)
            {
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            else sb.Append(c);
                            break;
                    }
                }
            }
            sb.Append('"');
        }
    }

    /// <summary>JSON 文本解析。</summary>
    public static class Json
    {
        /// <summary>解析 JSON 文本；格式错时抛 <see cref="FormatException"/>（消息带位置）。</summary>
        public static JsonValue Parse(string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            int pos = 0;
            JsonValue value = ParseValue(text, ref pos);
            SkipWhitespace(text, ref pos);
            if (pos != text.Length)
                throw new FormatException("JSON 末尾有多余内容，位置 " + pos);
            return value;
        }

        /// <summary>尝试解析，失败返回 false。</summary>
        public static bool TryParse(string text, out JsonValue value, out string error)
        {
            try
            {
                value = Parse(text);
                error = null;
                return true;
            }
            catch (Exception e)
            {
                value = null;
                error = e.Message;
                return false;
            }
        }

        private static void SkipWhitespace(string s, ref int pos)
        {
            while (pos < s.Length && (s[pos] == ' ' || s[pos] == '\t' || s[pos] == '\n' || s[pos] == '\r')) pos++;
        }

        private static JsonValue ParseValue(string s, ref int pos)
        {
            SkipWhitespace(s, ref pos);
            if (pos >= s.Length) throw new FormatException("JSON 意外结束");

            char c = s[pos];
            if (c == '{') return ParseObject(s, ref pos);
            if (c == '[') return ParseArray(s, ref pos);
            if (c == '"') return JsonValue.String(ParseString(s, ref pos));
            if (c == 't')
            {
                Expect(s, ref pos, "true");
                return JsonValue.Bool(true);
            }
            if (c == 'f')
            {
                Expect(s, ref pos, "false");
                return JsonValue.Bool(false);
            }
            if (c == 'n')
            {
                Expect(s, ref pos, "null");
                return JsonValue.Null();
            }
            return ParseNumber(s, ref pos);
        }

        private static void Expect(string s, ref int pos, string literal)
        {
            if (pos + literal.Length > s.Length || string.CompareOrdinal(s, pos, literal, 0, literal.Length) != 0)
                throw new FormatException("JSON 期望 " + literal + "，位置 " + pos);
            pos += literal.Length;
        }

        private static JsonValue ParseObject(string s, ref int pos)
        {
            JsonValue obj = JsonValue.NewObject();
            pos++; // '{'
            SkipWhitespace(s, ref pos);
            if (pos < s.Length && s[pos] == '}') { pos++; return obj; }

            while (true)
            {
                SkipWhitespace(s, ref pos);
                if (pos >= s.Length || s[pos] != '"') throw new FormatException("JSON 对象键必须是字符串，位置 " + pos);
                string key = ParseString(s, ref pos);
                SkipWhitespace(s, ref pos);
                if (pos >= s.Length || s[pos] != ':') throw new FormatException("JSON 对象缺少冒号，位置 " + pos);
                pos++;
                obj.Set(key, ParseValue(s, ref pos));
                SkipWhitespace(s, ref pos);
                if (pos >= s.Length) throw new FormatException("JSON 对象意外结束");
                if (s[pos] == ',') { pos++; continue; }
                if (s[pos] == '}') { pos++; return obj; }
                throw new FormatException("JSON 对象里出现意外字符 '" + s[pos] + "'，位置 " + pos);
            }
        }

        private static JsonValue ParseArray(string s, ref int pos)
        {
            JsonValue arr = JsonValue.NewArray();
            pos++; // '['
            SkipWhitespace(s, ref pos);
            if (pos < s.Length && s[pos] == ']') { pos++; return arr; }

            while (true)
            {
                arr.Add(ParseValue(s, ref pos));
                SkipWhitespace(s, ref pos);
                if (pos >= s.Length) throw new FormatException("JSON 数组意外结束");
                if (s[pos] == ',') { pos++; continue; }
                if (s[pos] == ']') { pos++; return arr; }
                throw new FormatException("JSON 数组里出现意外字符 '" + s[pos] + "'，位置 " + pos);
            }
        }

        private static string ParseString(string s, ref int pos)
        {
            StringBuilder sb = new StringBuilder();
            pos++; // '"'
            while (true)
            {
                if (pos >= s.Length) throw new FormatException("JSON 字符串未闭合");
                char c = s[pos++];
                if (c == '"') return sb.ToString();
                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }
                if (pos >= s.Length) throw new FormatException("JSON 转义未结束");
                char e = s[pos++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (pos + 4 > s.Length) throw new FormatException("JSON \\u 转义不完整");
                        sb.Append((char)int.Parse(s.Substring(pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        pos += 4;
                        break;
                    default:
                        throw new FormatException("JSON 不支持的转义 \\" + e);
                }
            }
        }

        private static JsonValue ParseNumber(string s, ref int pos)
        {
            int start = pos;
            if (pos < s.Length && (s[pos] == '-' || s[pos] == '+')) pos++;
            while (pos < s.Length && (char.IsDigit(s[pos]) || s[pos] == '.' || s[pos] == 'e' || s[pos] == 'E' || s[pos] == '-' || s[pos] == '+')) pos++;
            string text = s.Substring(start, pos - start);
            double d;
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                throw new FormatException("JSON 数字无法解析：" + text);
            return JsonValue.Number(d);
        }
    }
}
