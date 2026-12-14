using System;
using System.IO;

namespace SZDQ.Platform
{
    /// <summary>
    /// 存储后端接口：平台无关的存档读写。
    ///
    /// 与 Save 模块的分工：
    ///   - <c>SZDQ.Save</c> 管的是**存档格式**（magic、版本、迁移、SHA-256、原子写，纯 C#）；
    ///   - 这一层管的是**存在哪儿**（桌面目录 / 手机沙盒 / 云盘）以及平台的差异。
    /// 换平台（鸿蒙、Web）时换实现即可，存档格式与迁移逻辑不动。
    /// </summary>
    public interface IStorageBackend
    {
        /// <summary>存储根目录。</summary>
        string RootPath { get; }

        /// <summary>相对路径下的文件是否存在。</summary>
        bool Exists(string relativePath);

        /// <summary>读文本；不存在或读失败抛异常（由调用方决定是否兜底）。</summary>
        string ReadAllText(string relativePath);

        /// <summary>写文本（覆盖）。</summary>
        void WriteAllText(string relativePath, string content);

        /// <summary>删除文件；文件不存在返回 false。</summary>
        bool Delete(string relativePath);
    }

    /// <summary>
    /// 本地文件存储后端（默认实现）。
    ///
    /// 根目录由调用方给（引擎侧通常给 <c>Application.persistentDataPath</c>）。
    /// 相对路径里的目录会自动创建。
    /// </summary>
    public sealed class FileStorageBackend : IStorageBackend
    {
        public FileStorageBackend(string rootPath)
        {
            RootPath = string.IsNullOrEmpty(rootPath) ? "." : rootPath;
        }

        public string RootPath { get; private set; }

        /// <summary>把相对路径拼成绝对路径。</summary>
        public string Resolve(string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath)) return RootPath;
            return Path.Combine(RootPath, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        public bool Exists(string relativePath)
        {
            try
            {
                return File.Exists(Resolve(relativePath));
            }
            catch (Exception)
            {
                return false;
            }
        }

        public string ReadAllText(string relativePath)
        {
            return File.ReadAllText(Resolve(relativePath));
        }

        public void WriteAllText(string relativePath, string content)
        {
            string full = Resolve(relativePath);
            string dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(full, content ?? string.Empty);
        }

        public bool Delete(string relativePath)
        {
            string full = Resolve(relativePath);
            if (!File.Exists(full)) return false;
            File.Delete(full);
            return true;
        }
    }
}
