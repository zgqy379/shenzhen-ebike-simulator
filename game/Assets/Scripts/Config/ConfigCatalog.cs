using System;
using System.Collections.Generic;
using System.IO;

namespace SZDQ.Config
{
    /// <summary>五类配置的类别（对应配置根目录下的五个子目录）。</summary>
    public enum ConfigCategory
    {
        Events,
        Rules,
        Tuning,
        AI,
        UI
    }

    /// <summary>
    /// 配置条目：配置里的一条可被引擎消费的数据。
    ///
    /// 真实 schema（见 主目录 game/Assets/Config/）里「条目」的形状并不统一：
    ///   - Rules / Tuning / AI / UI 用 <c>items[]</c> / <c>types[]</c> / <c>elements[]</c> …
    ///     且条目 id 字段有 <c>id</c>（SL-001）与 <c>key</c>（clockStart）两种；
    ///   - Events 是「一个文件一个事件」，子条目在 <c>microResponses[]</c> / <c>consequences[]</c>。
    /// 所以这里用**统一形状**收敛：条目 id 统一放 <see cref="Id"/>，
    /// 原始 JSON 放 <see cref="Raw"/>，引擎侧既能按统一字段读，也能拿到原文。
    /// </summary>
    public sealed class ConfigEntry
    {
        /// <summary>条目 id（来自条目的 id 或 key 字段）。</summary>
        public string Id;
        /// <summary>id 取自哪个字段（"id" 或 "key"）。</summary>
        public string IdField;
        /// <summary>所属类别。</summary>
        public ConfigCategory Category;
        /// <summary>来源文件（相对配置根，如 <c>Tuning/core_values.json</c>）。</summary>
        public string FileName;
        /// <summary>条目所属的数组名（items / types / elements …）。</summary>
        public string Collection;
        /// <summary>显示名。</summary>
        public string Label;
        /// <summary>取值来源分类（requirement_anchor / pending_engine_calibration / derived_from_anchor / m1_derived）。</summary>
        public string Origin;
        /// <summary>来源说明（条目级 source）。</summary>
        public string Source;
        /// <summary>单位。</summary>
        public string Unit;
        /// <summary>数值型取值（<c>value</c> 是数字时有值）。</summary>
        public bool HasNumber;
        /// <summary>数值型取值。</summary>
        public double Number;
        /// <summary>文本型取值（<c>value</c> 是字符串时有值）。</summary>
        public string Text;
        /// <summary>条目里的跨文件引用（形如 <c>speed_limits.json#SL-002</c>）。</summary>
        public string LinkedRef;
        /// <summary>跨文件引用是否解析得到（悬空时为 false，且加载器会记一条错误）。</summary>
        public bool LinkedRefResolved;
        /// <summary>原始条目 JSON。</summary>
        public JsonValue Raw;

        public override string ToString()
        {
            return Category + "/" + FileName + "#" + Id;
        }
    }

    /// <summary>
    /// 配置文件（一个 JSON 文件 = 一个文档）。
    ///
    /// 真实 schema 的共同顶层：<c>schemaVersion</c> / <c>generatedBy</c> / <c>generatorNote</c> /
    /// <c>id</c> / <c>title</c>（Events 用 name）/ <c>description</c> / <c>sources[]</c>。
    /// </summary>
    public sealed class ConfigDocument
    {
        /// <summary>相对配置根的路径（形如 <c>Rules/speed_limits.json</c>）。</summary>
        public string FileName;
        /// <summary>所属类别。</summary>
        public ConfigCategory Category;
        /// <summary>文档 id。</summary>
        public string Id;
        /// <summary>标题（Events 用 name）。</summary>
        public string Title;
        /// <summary>说明。</summary>
        public string Description;
        /// <summary>生成来源说明。</summary>
        public string GeneratedBy;
        /// <summary>schema 版本。</summary>
        public int SchemaVersion;
        /// <summary>文档级来源清单。</summary>
        public IReadOnlyList<string> Sources;
        /// <summary>原始文档 JSON。</summary>
        public JsonValue Root;
        /// <summary>从文档里抽出的条目（含文档自身作为条目的情况）。</summary>
        public IReadOnlyList<ConfigEntry> Entries;

        public override string ToString()
        {
            return FileName + "#" + Id;
        }
    }

    /// <summary>
    /// 配置目录的加载结果：文档、条目与问题清单。
    ///
    /// 只读访问：上层通过 <see cref="TryGetEntry"/> / <see cref="TryGetNumber"/> 等方法取数据，
    /// 拿不到时返回 false 而不是抛异常——缺配置不该让游戏崩。
    /// </summary>
    public sealed class ConfigCatalog
    {
        private readonly List<ConfigDocument> _documents = new List<ConfigDocument>();
        private readonly List<ConfigEntry> _entries = new List<ConfigEntry>();
        private readonly List<string> _errors = new List<string>();
        private readonly Dictionary<string, ConfigEntry> _entryIndex =
            new Dictionary<string, ConfigEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, ConfigDocument> _documentIndex =
            new Dictionary<string, ConfigDocument>(StringComparer.OrdinalIgnoreCase);

        /// <summary>加载到的文档（只读）。</summary>
        public IReadOnlyList<ConfigDocument> Documents
        {
            get { return _documents; }
        }

        /// <summary>加载到的条目（只读）。</summary>
        public IReadOnlyList<ConfigEntry> Entries
        {
            get { return _entries; }
        }

        /// <summary>问题清单（文件级 / 条目级 / 引用级）。</summary>
        public IReadOnlyList<string> Errors
        {
            get { return _errors; }
        }

        /// <summary>是否有问题。</summary>
        public bool HasErrors
        {
            get { return _errors.Count > 0; }
        }

        internal void AddDocument(ConfigDocument doc)
        {
            _documents.Add(doc);
            _documentIndex[doc.FileName] = doc;
        }

        internal void AddEntry(ConfigEntry entry)
        {
            _entries.Add(entry);
            string key = entry.Category + "/" + entry.Id;
            if (!_entryIndex.ContainsKey(key)) _entryIndex[key] = entry;
        }

        public void AddError(string message)
        {
            _errors.Add(message);
        }

        /// <summary>按类别取条目。</summary>
        public IReadOnlyList<ConfigEntry> EntriesOf(ConfigCategory category)
        {
            List<ConfigEntry> list = new List<ConfigEntry>();
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Category == category) list.Add(_entries[i]);
            }
            return list;
        }

        /// <summary>按类别取文档。</summary>
        public IReadOnlyList<ConfigDocument> DocumentsOf(ConfigCategory category)
        {
            List<ConfigDocument> list = new List<ConfigDocument>();
            for (int i = 0; i < _documents.Count; i++)
            {
                if (_documents[i].Category == category) list.Add(_documents[i]);
            }
            return list;
        }

        /// <summary>按类别与 id 取条目。</summary>
        public bool TryGetEntry(ConfigCategory category, string id, out ConfigEntry entry)
        {
            entry = null;
            if (string.IsNullOrEmpty(id)) return false;
            return _entryIndex.TryGetValue(category + "/" + id, out entry);
        }

        /// <summary>取一个数值型条目。</summary>
        public bool TryGetNumber(ConfigCategory category, string id, out double value)
        {
            value = 0.0;
            ConfigEntry entry;
            if (!TryGetEntry(category, id, out entry) || !entry.HasNumber) return false;
            value = entry.Number;
            return true;
        }

        /// <summary>取一个文本型条目。</summary>
        public bool TryGetText(ConfigCategory category, string id, out string text)
        {
            text = null;
            ConfigEntry entry;
            if (!TryGetEntry(category, id, out entry)) return false;
            text = entry.Text;
            return text != null;
        }

        /// <summary>按相对路径取文档（大小写不敏感）。</summary>
        public bool TryGetDocument(string relativePath, out ConfigDocument doc)
        {
            doc = null;
            if (string.IsNullOrEmpty(relativePath)) return false;
            return _documentIndex.TryGetValue(relativePath, out doc);
        }
    }

    /// <summary>
    /// 配置加载器：按真实 schema 读 <c>Assets/Config/</c> 下的五个类别目录。
    ///
    /// 目录与文件约定（与 主目录 game/Assets/Config/ 一致）：
    ///   <code>
    ///   Assets/Config/
    ///     Events/*.json    事件（一个文件一个事件，id 如 F01）
    ///     Rules/*.json     规则（items[]，id 如 SL-001）
    ///     Tuning/*.json    调参（items[] / assumptions[] / derived[]，key 如 clockStart）
    ///     AI/*.json        Agent 参数与行为树（types[] / nodeTypes / parameters）
    ///     UI/*.json        界面（elements[] / breakpoints[] / actions[] …）
    ///   </code>
    ///
    /// 容错策略（**任何情况都不抛异常**）：
    ///   1. 文件级：JSON 非法 / 根不是对象 / schema 版本不符 / 缺 id
    ///      → 跳过该文件，记一条错误，其余文件照常加载；
    ///   2. 条目级：条目缺 id 或 key → 跳过该条目，记一条错误，文件其余条目照常；
    ///   3. 引用级：跨文件引用（<c>xxx.json#id</c>）悬空
    ///      → 保留条目、标记 <see cref="ConfigEntry.LinkedRefResolved"/> 为 false，记一条错误；
    ///   4. 类别目录缺失 → 该类别为空，记一条错误。
    /// </summary>
    public static class ConfigLoader
    {
        /// <summary>当前支持的 schema 版本。</summary>
        public const int SupportedSchemaVersion = 1;

        /// <summary>五个类别目录名。</summary>
        public static readonly string[] CategoryNames = { "Events", "Rules", "Tuning", "AI", "UI" };

        /// <summary>
        /// 会被当成「条目数组」的键。
        ///
        /// 真实 schema 里条目数组的名字不统一（items / types / elements / breakpoints / actions …），
        /// 这里用白名单收敛；新增条目数组时往这里加一个即可。
        /// </summary>
        private static readonly string[] EntryCollections =
        {
            "items", "types", "elements", "breakpoints", "actions", "groups", "blocks", "levels",
            "microResponses", "consequences", "assumptions", "derived", "choices", "sharedBehaviors"
        };

        /// <summary>允许的 origin 取值（与真实 schema 一致；出现别的值记一条错误但保留条目）。</summary>
        private static readonly string[] AllowedOrigins =
        {
            "requirement_anchor", "pending_engine_calibration", "derived_from_anchor", "m1_derived"
        };

        /// <summary>
        /// 加载配置目录。
        /// </summary>
        /// <param name="configRoot">配置根目录（通常是 <c>game/Assets/Config</c>）。</param>
        /// <param name="subFolder">
        /// 可选的子目录。传 <c>"Sample"</c> 时加载 <c>configRoot/Sample/&lt;类别&gt;/</c>，
        /// 用于加载样例配置集；不传则直接加载 <c>configRoot/&lt;类别&gt;/</c>。
        /// </param>
        /// <summary>
        /// 从「相对配置根的路径 → JSON 文本」字典加载，供 WebGL 的 Resources bundle 使用。
        /// 路径形如 <c>Events/t01.json</c> 或 <c>Sample/Events/t01.json</c>；与目录版同名同规则。
        /// </summary>
        public static ConfigCatalog LoadFromTexts(IDictionary<string, string> texts, string subFolder = null)
        {
            ConfigCatalog catalog = new ConfigCatalog();
            string prefix = string.IsNullOrEmpty(subFolder) ? string.Empty : subFolder.Replace('\\', '/').Trim('/') + "/";

            for (int i = 0; i < CategoryNames.Length; i++)
            {
                ConfigCategory category = ParseCategory(CategoryNames[i]);
                string categoryPrefix = prefix + CategoryNames[i] + "/";
                List<string> keys = new List<string>();
                if (texts != null)
                {
                    foreach (KeyValuePair<string, string> kv in texts)
                    {
                        string key = kv.Key == null ? string.Empty : kv.Key.Replace('\\', '/');
                        if (key.StartsWith(categoryPrefix, StringComparison.Ordinal) &&
                            key.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                        {
                            keys.Add(key);
                        }
                    }
                }

                if (keys.Count == 0)
                {
                    catalog.AddError(category + "：缺少配置目录 " + categoryPrefix);
                    continue;
                }

                keys.Sort(StringComparer.Ordinal);
                for (int k = 0; k < keys.Count; k++)
                {
                    string fileName = CategoryNames[i] + "/" + Path.GetFileName(keys[k]);
                    LoadDocumentText(catalog, category, fileName, texts[keys[k]]);
                }
            }

            ResolveLinks(catalog);
            return catalog;
        }

        public static ConfigCatalog Load(string configRoot, string subFolder = null)
        {
            ConfigCatalog catalog = new ConfigCatalog();

            for (int i = 0; i < CategoryNames.Length; i++)
            {
                ConfigCategory category = ParseCategory(CategoryNames[i]);
                string dir = string.IsNullOrEmpty(subFolder)
                    ? Path.Combine(configRoot ?? string.Empty, CategoryNames[i])
                    : Path.Combine(Path.Combine(configRoot ?? string.Empty, subFolder), CategoryNames[i]);

                if (!Directory.Exists(dir))
                {
                    catalog.AddError(category + "：缺少配置目录 " + dir);
                    continue;
                }

                string[] files = Directory.GetFiles(dir, "*.json");
                Array.Sort(files, StringComparer.Ordinal);
                for (int f = 0; f < files.Length; f++)
                {
                    LoadDocument(catalog, category, files[f], dir);
                }
            }

            ResolveLinks(catalog);
            return catalog;
        }

        private static void LoadDocument(ConfigCatalog catalog, ConfigCategory category, string path, string dir)
        {
            string fileName = category + "/" + Path.GetFileName(path);
            string text;
            try
            {
                text = File.ReadAllText(path);
            }
            catch (Exception e)
            {
                catalog.AddError(fileName + "：读取失败（" + e.Message + "），已跳过");
                return;
            }
            LoadDocumentText(catalog, category, fileName, text);
        }

        private static void LoadDocumentText(ConfigCatalog catalog, ConfigCategory category, string fileName, string text)
        {
            if (text == null)
            {
                catalog.AddError(fileName + "：读取失败（bundle 中缺少文本），已跳过");
                return;
            }

            JsonValue root;
            string error;
            if (!Json.TryParse(text, out root, out error) || root == null || root.Kind != JsonKind.Object)
            {
                catalog.AddError(fileName + "：JSON 解析失败（" + (error ?? "根节点不是对象") + "），已跳过");
                return;
            }

            // schema 版本：必须与支持版本一致，否则整个文件不可信。
            JsonValue versionValue = root["schemaVersion"];
            if (versionValue == null || versionValue.Kind != JsonKind.Number)
            {
                catalog.AddError(fileName + "：缺 schemaVersion，已跳过");
                return;
            }
            int version = (int)versionValue.NumberValue;
            if (version != SupportedSchemaVersion)
            {
                catalog.AddError(fileName + "：schema 版本不符（期望 " + SupportedSchemaVersion + "，实际 " + version + "），已跳过");
                return;
            }

            // 文档 id：真实 schema 每个文件都有（Events 用 F01 这种事件号）。
            string id = root["id"] != null && root["id"].Kind == JsonKind.String ? root["id"].StringValue : null;
            if (string.IsNullOrEmpty(id))
            {
                catalog.AddError(fileName + "：缺 id，已跳过");
                return;
            }

            ConfigDocument doc = new ConfigDocument();
            doc.FileName = fileName;
            doc.Category = category;
            doc.Id = id;
            doc.Title = ReadString(root, category == ConfigCategory.Events ? "name" : "title");
            doc.Description = ReadString(root, "description");
            doc.GeneratedBy = ReadString(root, "generatedBy");
            doc.SchemaVersion = version;
            doc.Sources = ReadStringArray(root, "sources");
            doc.Root = root;

            List<ConfigEntry> entries = new List<ConfigEntry>();

            // 文档本身也算一条条目（Events 就是这种形状：一个文件一个事件）。
            ConfigEntry self = new ConfigEntry();
            self.Id = id;
            self.IdField = "id";
            self.Category = category;
            self.FileName = fileName;
            self.Collection = null;
            self.Label = doc.Title;
            self.Text = ReadString(root, "value");
            self.Raw = root;
            CollectLinks(self, root);
            entries.Add(self);

            for (int c = 0; c < EntryCollections.Length; c++)
            {
                JsonValue arr = root[EntryCollections[c]];
                if (arr == null || arr.Kind != JsonKind.Array) continue;
                for (int i = 0; i < arr.Items.Count; i++)
                {
                    JsonValue item = arr.Items[i];
                    if (item == null || item.Kind != JsonKind.Object)
                    {
                        catalog.AddError(fileName + "：" + EntryCollections[c] + "[" + i + "] 不是对象，已跳过该条目");
                        continue;
                    }

                    string entryId = null;
                    string idField = null;
                    if (item["id"] != null && item["id"].Kind == JsonKind.String && !string.IsNullOrEmpty(item["id"].StringValue))
                    {
                        entryId = item["id"].StringValue;
                        idField = "id";
                    }
                    else if (item["key"] != null && item["key"].Kind == JsonKind.String && !string.IsNullOrEmpty(item["key"].StringValue))
                    {
                        entryId = item["key"].StringValue;
                        idField = "key";
                    }
                    else
                    {
                        catalog.AddError(fileName + "：" + EntryCollections[c] + "[" + i + "] 缺 id 或 key，已跳过该条目");
                        continue;
                    }

                    ConfigEntry entry = new ConfigEntry();
                    entry.Id = entryId;
                    entry.IdField = idField;
                    entry.Category = category;
                    entry.FileName = fileName;
                    entry.Collection = EntryCollections[c];
                    entry.Label = ReadString(item, "label");
                    entry.Origin = ReadString(item, "origin");
                    entry.Source = ReadString(item, "source");
                    entry.Unit = ReadString(item, "unit");
                    entry.Raw = item;

                    JsonValue value = item["value"];
                    if (value != null && value.Kind == JsonKind.Number)
                    {
                        entry.HasNumber = true;
                        entry.Number = value.NumberValue;
                    }
                    else if (value != null && value.Kind == JsonKind.String)
                    {
                        entry.Text = value.StringValue;
                    }

                    if (!string.IsNullOrEmpty(entry.Origin) && !Contains(AllowedOrigins, entry.Origin))
                    {
                        catalog.AddError(fileName + "：" + entryId + " 的 origin 取值 \"" + entry.Origin + "\" 不在约定集合内");
                    }

                    CollectLinks(entry, item);
                    entries.Add(entry);
                }
            }

            doc.Entries = entries;
            catalog.AddDocument(doc);
            for (int i = 0; i < entries.Count; i++) catalog.AddEntry(entries[i]);
        }

        /// <summary>
        /// 解析跨文件引用（形如 <c>speed_limits.json#SL-002</c>）。
        ///
        /// 悬空引用不丢弃条目，只标记 <see cref="ConfigEntry.LinkedRefResolved"/> = false 并记错误：
        /// 数据本身可能仍然有用，引擎侧可以决定用不用。
        /// </summary>
        private static void ResolveLinks(ConfigCatalog catalog)
        {
            for (int i = 0; i < catalog.Entries.Count; i++)
            {
                ConfigEntry entry = catalog.Entries[i];
                if (string.IsNullOrEmpty(entry.LinkedRef)) continue;

                string filePart = entry.LinkedRef;
                string idPart = null;
                int hash = filePart.IndexOf('#');
                if (hash > 0)
                {
                    idPart = filePart.Substring(hash + 1);
                    filePart = filePart.Substring(0, hash);
                }

                ConfigDocument target = FindDocumentByFileName(catalog, filePart);
                if (target == null)
                {
                    catalog.AddError(entry.FileName + "#" + entry.Id + "：跨文件引用 " + entry.LinkedRef + " 指向的文件不存在");
                    entry.LinkedRefResolved = false;
                    continue;
                }

                bool found = target.Id == idPart;
                if (!found)
                {
                    for (int e = 0; e < target.Entries.Count; e++)
                    {
                        if (target.Entries[e].Id == idPart)
                        {
                            found = true;
                            break;
                        }
                    }
                }

                entry.LinkedRefResolved = found;
                if (!found)
                {
                    catalog.AddError(entry.FileName + "#" + entry.Id + "：跨文件引用 " + entry.LinkedRef + " 悬空（目标里没有该 id）");
                }
            }
        }

        private static ConfigDocument FindDocumentByFileName(ConfigCatalog catalog, string fileName)
        {
            for (int i = 0; i < catalog.Documents.Count; i++)
            {
                ConfigDocument doc = catalog.Documents[i];
                string name = doc.FileName;
                int slash = name.LastIndexOf('/');
                if (slash >= 0) name = name.Substring(slash + 1);
                if (string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase)) return doc;
            }
            return null;
        }

        /// <summary>在任意 JSON 结构里找出第一个 <c>xxx.json#id</c> 形式的引用。</summary>
        private static void CollectLinks(ConfigEntry entry, JsonValue node)
        {
            entry.LinkedRef = FindLink(node);
        }

        private static string FindLink(JsonValue node)
        {
            if (node == null) return null;
            if (node.Kind == JsonKind.String)
            {
                string s = node.StringValue;
                if (s != null && s.IndexOf(".json#", StringComparison.Ordinal) >= 0) return s;
                return null;
            }
            if (node.Kind == JsonKind.Array)
            {
                for (int i = 0; i < node.Items.Count; i++)
                {
                    string found = FindLink(node.Items[i]);
                    if (found != null) return found;
                }
                return null;
            }
            if (node.Kind == JsonKind.Object)
            {
                foreach (KeyValuePair<string, JsonValue> pair in node.Members)
                {
                    string found = FindLink(pair.Value);
                    if (found != null) return found;
                }
            }
            return null;
        }

        private static string ReadString(JsonValue node, string key)
        {
            if (node == null) return null;
            JsonValue v = node[key];
            if (v == null || v.Kind != JsonKind.String) return null;
            return v.StringValue;
        }

        private static List<string> ReadStringArray(JsonValue node, string key)
        {
            List<string> list = new List<string>();
            if (node == null) return list;
            JsonValue arr = node[key];
            if (arr == null || arr.Kind != JsonKind.Array) return list;
            for (int i = 0; i < arr.Items.Count; i++)
            {
                JsonValue item = arr.Items[i];
                if (item != null && item.Kind == JsonKind.String) list.Add(item.StringValue);
            }
            return list;
        }

        private static bool Contains(string[] set, string value)
        {
            for (int i = 0; i < set.Length; i++)
            {
                if (string.Equals(set[i], value, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static ConfigCategory ParseCategory(string name)
        {
            ConfigCategory category;
            if (Enum.TryParse(name, true, out category)) return category;
            return ConfigCategory.Events;
        }
    }
}
