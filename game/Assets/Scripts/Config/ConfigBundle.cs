using System;
using System.Collections.Generic;
using SZDQ.Config;

namespace SZDQ.Config
{
    /// <summary>
    /// WebGL 用的配置 bundle：把 Assets/Config 下所有 JSON 打进一个 Resources/TextAsset。
    /// key 是相对 Assets/Config 的路径（Events/t01.json、Sample/Events/t01.json …），value 是文件原文。
    /// 这样 WebGL 不需要目录列举与同步文件 IO，也和桌面版走同一套 ConfigCatalog 规则。
    /// </summary>
    public static class ConfigBundle
    {
        public static bool TryParse(string bundleText, out Dictionary<string, string> texts, out string error)
        {
            texts = new Dictionary<string, string>(StringComparer.Ordinal);
            error = null;
            if (string.IsNullOrEmpty(bundleText))
            {
                error = "配置 bundle 为空";
                return false;
            }

            JsonValue root;
            string parseError;
            if (!Json.TryParse(bundleText, out root, out parseError) || root == null || root.Kind != JsonKind.Object)
            {
                error = "配置 bundle JSON 解析失败：" + (parseError ?? "根节点不是对象");
                return false;
            }

            for (int i = 0; i < root.Members.Count; i++)
            {
                KeyValuePair<string, JsonValue> kv = root.Members[i];
                if (kv.Value == null || kv.Value.Kind != JsonKind.String)
                {
                    error = "配置 bundle 条目不是字符串：" + kv.Key;
                    texts.Clear();
                    return false;
                }
                texts[kv.Key.Replace('\\', '/')] = kv.Value.StringValue;
            }
            return true;
        }

        public static string BuildJson(IDictionary<string, string> texts)
        {
            JsonValue root = JsonValue.NewObject();
            if (texts != null)
            {
                List<string> keys = new List<string>(texts.Keys);
                keys.Sort(StringComparer.Ordinal);
                for (int i = 0; i < keys.Count; i++)
                {
                    root.Set(keys[i], JsonValue.String(texts[keys[i]]));
                }
            }
            return root.ToJson();
        }
    }
}
