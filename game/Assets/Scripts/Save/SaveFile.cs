using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using SZDQ.Config;

namespace SZDQ.Save
{
    /// <summary>
    /// 存档文件 IO 后端。格式/校验/迁移属于 SaveSystem，存哪儿由这个接口决定。
    /// WebGL 没有本地文件系统，可换成 PlayerPrefs / IndexedDB 实现。
    /// </summary>
    public interface ISaveFileIO
    {
        bool Exists(string path);
        string ReadAllText(string path);
        void WriteAtomic(string path, byte[] bytes);
        void Delete(string path);
    }

    /// <summary>桌面/移动端的默认文件后端，保留原子写与 .bak 语义。</summary>
    public sealed class FileSaveFileIO : ISaveFileIO
    {
        public bool Exists(string path) { return File.Exists(path); }

        public string ReadAllText(string path) { return File.ReadAllText(path); }

        public void WriteAtomic(string path, byte[] bytes)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            string tmp = path + ".tmp";
            using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
            if (File.Exists(path)) File.Copy(path, path + ".bak", true);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        public void Delete(string path) { File.Delete(path); }
    }

    /// <summary>
    /// 版本化 JSON 存档（技术架构设计 v0.2 §6.1 / §10.4）。
    ///
    /// 磁盘格式（单文件 JSON）：
    /// <code>
    /// { "magic": "SZDQ", "schemaVersion": 1, "savedAtUnix": 1765600000,
    ///   "payload": { ... }, "checksum": "&lt;sha256(payload)&gt;" }
    /// </code>
    ///
    /// 三条硬规则：
    ///   1. checksum 是 payload 规范化文本的 SHA-256，读回时必须重算比对，损坏即拒；
    ///   2. 写入走「临时文件 → 刷盘 → 原子替换」，写崩不会留下半个存档；
    ///   3. 覆盖前把上一份留成 .bak，主档损坏时能回退（设计要求「损坏保留上一份并提示」）。
    ///
    /// 版本迁移：每个历史 schemaVersion 一个迁移函数（<see cref="SaveMigrations"/>），
    /// 读档时从存档版本逐级迁到当前版本，中间任何一级缺迁移函数就报错，不猜、不丢数据。
    /// </summary>
    public static class SaveSystem
    {
        private static ISaveFileIO _io = new FileSaveFileIO();

        /// <summary>替换底层 IO。传 null 恢复默认文件后端。</summary>
        public static void SetIO(ISaveFileIO io) { _io = io ?? new FileSaveFileIO(); }

        /// <summary>存档魔数：不是 SZDQ 的文件一律不认。</summary>
        public const string Magic = "SZDQ";

        /// <summary>当前存档格式版本。</summary>
        public const int CurrentSchemaVersion = 1;

        /// <summary>写档。</summary>
        /// <param name="path">存档文件路径。</param>
        /// <param name="payload">业务数据（会被规范化成紧凑 JSON 后算校验和）。</param>
        /// <param name="savedAtUnix">保存时刻（Unix 秒）。</param>
        /// <returns>写入是否成功；失败时 error 有原因。</returns>
        public static bool Save(string path, JsonValue payload, long savedAtUnix, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(path)) { error = "存档路径为空"; return false; }
            if (payload == null) { error = "存档内容为空"; return false; }

            string payloadText = payload.ToJson();
            string checksum = ComputeChecksum(payloadText);

            JsonValue envelope = JsonValue.NewObject();
            envelope.Set("magic", JsonValue.String(Magic));
            envelope.Set("schemaVersion", JsonValue.Number(CurrentSchemaVersion));
            envelope.Set("savedAtUnix", JsonValue.Number(savedAtUnix));
            envelope.Set("payload", payload);
            envelope.Set("checksum", JsonValue.String(checksum));

            try
            {
                byte[] bytes = new UTF8Encoding(false).GetBytes(envelope.ToJson());
                // 原子写、备份与临时文件清理由 IO 后端保证（文件后端保留原语义；WebGL 用 PlayerPrefs）。
                _io.WriteAtomic(path, bytes);
            }
            catch (Exception e)
            {
                error = "写存档失败：" + e.Message;
                TryDelete(path + ".tmp");
                return false;
            }

            return true;
        }

        /// <summary>
        /// 读档：校验魔数与校验和，必要时做版本迁移。
        /// </summary>
        /// <param name="path">存档文件路径。</param>
        /// <param name="error">失败原因（成功时为 null）。</param>
        /// <returns>迁移到当前版本后的 payload；失败返回 null。</returns>
        public static JsonValue Load(string path, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(path)) { error = "存档路径为空"; return null; }

            if (!_io.Exists(path))
            {
                // 主档没了但有备份：回退。
                string bak = path + ".bak";
                if (_io.Exists(bak))
                {
                    error = "主存档不存在，已回退到备份";
                    return LoadEnvelope(bak, out error);
                }
                error = "存档不存在：" + path;
                return null;
            }

            JsonValue payload = LoadEnvelope(path, out error);
            if (payload != null) return payload;

            // 主档坏了：尝试备份。
            string backup = path + ".bak";
            if (_io.Exists(backup))
            {
                string backupError;
                JsonValue recovered = LoadEnvelope(backup, out backupError);
                if (recovered != null)
                {
                    error = "主存档损坏（" + error + "），已从备份恢复";
                    return recovered;
                }
            }
            return null;
        }

        private static JsonValue LoadEnvelope(string path, out string error)
        {
            error = null;
            JsonValue envelope;
            string parseError;
            if (!Json.TryParse(_io.ReadAllText(path), out envelope, out parseError))
            {
                error = "存档解析失败：" + parseError;
                return null;
            }

            string magic = envelope.StringOr("magic", string.Empty);
            if (magic != Magic)
            {
                error = "存档魔数不对（期望 " + Magic + "，实际 " + magic + "）";
                return null;
            }

            int version = (int)envelope.NumberOr("schemaVersion", 0);
            // 版本 0 = 最早的「无版本号」手搓存档，走迁移函数升上来。
            if (version < 0 || version > CurrentSchemaVersion)
            {
                error = "存档版本不受支持：" + version + "（当前支持 0.." + CurrentSchemaVersion + "）";
                return null;
            }

            JsonValue payload = envelope["payload"];
            if (payload == null)
            {
                error = "存档缺少 payload";
                return null;
            }

            string expected = ComputeChecksum(payload.ToJson());
            string actual = envelope.StringOr("checksum", string.Empty);
            if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
            {
                error = "存档校验和不符（期望 " + expected + "，实际 " + actual + "）";
                return null;
            }

            // 版本迁移：逐级向上迁，缺任何一级迁移函数就报错。
            while (version < CurrentSchemaVersion)
            {
                Func<JsonValue, JsonValue> migrate;
                if (!SaveMigrations.TryGet(version, out migrate))
                {
                    error = "缺少 schemaVersion " + version + " → " + (version + 1) + " 的迁移函数";
                    return null;
                }
                payload = migrate(payload);
                version++;
            }

            return payload;
        }

        /// <summary>算 payload 的 SHA-256（小写十六进制）。</summary>
        public static string ComputeChecksum(string payloadText)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(new UTF8Encoding(false).GetBytes(payloadText));
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (_io.Exists(path)) _io.Delete(path);
            }
            catch (Exception)
            {
                // 临时文件删不掉不影响主流程，下一次写会覆盖它。
            }
        }
    }

    /// <summary>
    /// 版本迁移表：key 是「来源版本」，value 是把该版本 payload 迁到下一版的函数。
    ///
    /// 约定：
    ///   1. 迁移函数只做「加字段 / 改字段 / 拆字段」，不改玩家可见语义；
    ///   2. 迁移是幂等的纯函数（同一输入永远得到同一输出），便于测试；
    ///   3. 新增版本时，老版本必须还能迁上来——这就是向后兼容的保证方式。
    /// </summary>
    public static class SaveMigrations
    {
        private static readonly Dictionary<int, Func<JsonValue, JsonValue>> _migrations =
            new Dictionary<int, Func<JsonValue, JsonValue>>();

        static SaveMigrations()
        {
            // v0 → v1：v0 是最早的手搓存档，只有玩家坐标与已用时长；
            // v1 补上 rngState（种子 RNG 的内部状态），保证读档后随机序列可复现。
            _migrations[0] = MigrateV0ToV1;
        }

        /// <summary>注册（或覆盖）一个迁移函数。</summary>
        public static void Register(int fromVersion, Func<JsonValue, JsonValue> migrate)
        {
            if (migrate == null) throw new ArgumentNullException(nameof(migrate));
            _migrations[fromVersion] = migrate;
        }

        /// <summary>取迁移函数；没有返回 false。</summary>
        public static bool TryGet(int fromVersion, out Func<JsonValue, JsonValue> migrate)
        {
            return _migrations.TryGetValue(fromVersion, out migrate);
        }

        /// <summary>当前登记的迁移版本号（用于自检打印）。</summary>
        public static int[] RegisteredVersions
        {
            get
            {
                List<int> list = new List<int>(_migrations.Keys);
                list.Sort();
                return list.ToArray();
            }
        }

        private static JsonValue MigrateV0ToV1(JsonValue payload)
        {
            if (payload == null) return null;

            JsonValue result = JsonValue.NewObject();
            for (int i = 0; i < payload.Members.Count; i++)
            {
                result.Set(payload.Members[i].Key, payload.Members[i].Value);
            }

            if (!result.Has("rngState")) result.Set("rngState", JsonValue.Number(0));

            return result;
        }
    }
}
