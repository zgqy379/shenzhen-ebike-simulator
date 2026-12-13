using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SZDQ.Config
{
    /// <summary>
    /// 轻量 JSON Schema 校验（只覆盖工程用到的 draft-07 子集）。
    ///
    /// 为什么自己写而不是引 Newtonsoft.Json.Schema：
    ///   团结 2022.3 可用的 com.unity.nuget.newtonsoft-json 只带 Newtonsoft.Json 本体，
    ///   不含 Schema 校验 API；引入第三方包还要改 Packages/manifest.json（与并行任务抢文件），
    ///   而本模块要求零依赖、能离线编译与离线跑测试。
    ///
    /// 支持的关键字：type / enum / required / properties / additionalProperties /
    /// items / minimum / maximum / minItems / maxItems / minLength / maxLength / pattern。
    /// 不支持的关键字一律忽略（不报错），够用即可；等真需要 full draft-07 时再换实现。
    /// </summary>
    public static class JsonSchema
    {
        /// <summary>
        /// 校验实例。
        /// </summary>
        /// <param name="instance">待校验的 JSON 值。</param>
        /// <param name="schema">schema 文档（JSON 对象）。</param>
        /// <param name="path">错误路径前缀，根用空串。</param>
        /// <returns>错误列表，空列表表示通过。</returns>
        public static List<string> Validate(JsonValue instance, JsonValue schema, string path = "")
        {
            List<string> errors = new List<string>();
            ValidateNode(instance, schema, path.Length == 0 ? "$" : path, errors);
            return errors;
        }

        private static void ValidateNode(JsonValue value, JsonValue schema, string path, List<string> errors)
        {
            if (schema == null || schema.Kind != JsonKind.Object) return;

            // ---- type ----
            JsonValue typeValue = schema["type"];
            if (typeValue != null)
            {
                if (!MatchesType(value, typeValue))
                {
                    errors.Add(path + "：类型应为 " + DescribeType(typeValue) + "，实际 " + KindName(value));
                    return; // 类型都不对，后面的关键字没有意义
                }
            }

            // ---- enum ----
            JsonValue enumValue = schema["enum"];
            if (enumValue != null && enumValue.Kind == JsonKind.Array)
            {
                bool hit = false;
                for (int i = 0; i < enumValue.Items.Count; i++)
                {
                    if (SameValue(enumValue.Items[i], value)) { hit = true; break; }
                }
                if (!hit) errors.Add(path + "：取值不在 enum 允许范围内");
            }

            // ---- 数字边界 ----
            if (value.Kind == JsonKind.Number)
            {
                double? min = HasNumber(schema, "minimum");
                if (min.HasValue && value.NumberValue < min.Value)
                    errors.Add(path + "：不得小于 " + Format(min.Value));
                double? max = HasNumber(schema, "maximum");
                if (max.HasValue && value.NumberValue > max.Value)
                    errors.Add(path + "：不得大于 " + Format(max.Value));
            }

            // ---- 字符串 ----
            if (value.Kind == JsonKind.String)
            {
                int minLen = HasInt(schema, "minLength");
                if (minLen >= 0 && value.StringValue.Length < minLen)
                    errors.Add(path + "：长度不得小于 " + minLen);
                int maxLen = HasInt(schema, "maxLength");
                if (maxLen >= 0 && value.StringValue.Length > maxLen)
                    errors.Add(path + "：长度不得大于 " + maxLen);

                string pattern = schema.StringOr("pattern", null);
                if (!string.IsNullOrEmpty(pattern) && !Regex.IsMatch(value.StringValue, pattern))
                    errors.Add(path + "：不匹配 pattern " + pattern);
            }

            // ---- 对象 ----
            if (value.Kind == JsonKind.Object)
            {
                JsonValue required = schema["required"];
                if (required != null && required.Kind == JsonKind.Array)
                {
                    for (int i = 0; i < required.Items.Count; i++)
                    {
                        string key = required.Items[i].StringValue;
                        if (!value.Has(key)) errors.Add(path + "：缺少必填字段 \"" + key + "\"");
                    }
                }

                JsonValue properties = schema["properties"];
                if (properties != null && properties.Kind == JsonKind.Object)
                {
                    for (int i = 0; i < properties.Members.Count; i++)
                    {
                        string key = properties.Members[i].Key;
                        JsonValue child = value[key];
                        if (child == null) continue; // required 由上面管
                        ValidateNode(child, properties.Members[i].Value, path + "." + key, errors);
                    }
                }

                JsonValue additional = schema["additionalProperties"];
                if (additional != null && additional.Kind == JsonKind.Bool && !additional.BoolValue)
                {
                    for (int i = 0; i < value.Members.Count; i++)
                    {
                        string key = value.Members[i].Key;
                        bool known = properties != null && properties.Kind == JsonKind.Object && properties.Has(key);
                        if (!known) errors.Add(path + "：出现未定义字段 \"" + key + "\"");
                    }
                }
            }

            // ---- 数组 ----
            if (value.Kind == JsonKind.Array)
            {
                int minItems = HasInt(schema, "minItems");
                if (minItems >= 0 && value.Items.Count < minItems)
                    errors.Add(path + "：元素数不得少于 " + minItems);
                int maxItems = HasInt(schema, "maxItems");
                if (maxItems >= 0 && value.Items.Count > maxItems)
                    errors.Add(path + "：元素数不得多于 " + maxItems);

                JsonValue items = schema["items"];
                if (items != null)
                {
                    for (int i = 0; i < value.Items.Count; i++)
                        ValidateNode(value.Items[i], items, path + "[" + i + "]", errors);
                }
            }
        }

        private static bool MatchesType(JsonValue value, JsonValue typeValue)
        {
            if (typeValue.Kind == JsonKind.String)
                return MatchesTypeName(value, typeValue.StringValue);
            if (typeValue.Kind == JsonKind.Array)
            {
                for (int i = 0; i < typeValue.Items.Count; i++)
                {
                    if (typeValue.Items[i].Kind == JsonKind.String && MatchesTypeName(value, typeValue.Items[i].StringValue))
                        return true;
                }
            }
            return false;
        }

        private static bool MatchesTypeName(JsonValue value, string typeName)
        {
            switch (typeName)
            {
                case "object": return value.Kind == JsonKind.Object;
                case "array": return value.Kind == JsonKind.Array;
                case "string": return value.Kind == JsonKind.String;
                case "boolean": return value.Kind == JsonKind.Bool;
                case "null": return value.Kind == JsonKind.Null;
                case "number": return value.Kind == JsonKind.Number;
                case "integer":
                    return value.Kind == JsonKind.Number && Math.Abs(value.NumberValue % 1.0) < 1e-9;
                default: return true; // 未知类型名不拦
            }
        }

        private static string DescribeType(JsonValue typeValue)
        {
            if (typeValue.Kind == JsonKind.String) return typeValue.StringValue;
            if (typeValue.Kind == JsonKind.Array)
            {
                List<string> names = new List<string>();
                for (int i = 0; i < typeValue.Items.Count; i++) names.Add(typeValue.Items[i].StringValue);
                return string.Join("|", names.ToArray());
            }
            return "unknown";
        }

        private static string KindName(JsonValue value)
        {
            switch (value.Kind)
            {
                case JsonKind.Object: return "object";
                case JsonKind.Array: return "array";
                case JsonKind.String: return "string";
                case JsonKind.Bool: return "boolean";
                case JsonKind.Null: return "null";
                default: return "number";
            }
        }

        private static bool SameValue(JsonValue a, JsonValue b)
        {
            if (a == null || b == null) return a == b;
            if (a.Kind != b.Kind) return false;
            switch (a.Kind)
            {
                case JsonKind.Number: return Math.Abs(a.NumberValue - b.NumberValue) < 1e-9;
                case JsonKind.String: return a.StringValue == b.StringValue;
                case JsonKind.Bool: return a.BoolValue == b.BoolValue;
                case JsonKind.Null: return true;
                default: return false;
            }
        }

        private static double? HasNumber(JsonValue obj, string key)
        {
            JsonValue v = obj[key];
            return v != null && v.Kind == JsonKind.Number ? v.NumberValue : (double?)null;
        }

        private static int HasInt(JsonValue obj, string key)
        {
            JsonValue v = obj[key];
            if (v == null || v.Kind != JsonKind.Number) return -1;
            return (int)Math.Round(v.NumberValue);
        }

        private static string Format(double d)
        {
            return d.ToString("R", CultureInfo.InvariantCulture);
        }
    }
}
