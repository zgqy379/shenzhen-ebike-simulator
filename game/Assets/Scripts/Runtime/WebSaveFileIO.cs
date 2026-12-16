#if UNITY_WEBGL && !UNITY_EDITOR
using System.Text;
using SZDQ.Save;
using UnityEngine;

namespace SZDQ.Web
{
    /// <summary>
    /// WebGL 存档后端：PlayerPrefs 在浏览器里落到 IndexedDB/localStorage，可用且异步由浏览器处理。
    /// 格式仍由 SaveSystem 负责（magic / schemaVersion / checksum / 迁移），这里只负责「存哪儿」。
    /// key 用归一化路径，避免 Windows 反斜杠与 Web 路径差异。
    /// </summary>
    public sealed class WebSaveFileIO : ISaveFileIO
    {
        private const string KeyPrefix = "SZDQ.Save.";

        private static string Key(string path)
        {
            return KeyPrefix + (path ?? string.Empty).Replace('\\', '/');
        }

        public bool Exists(string path)
        {
            return PlayerPrefs.HasKey(Key(path));
        }

        public string ReadAllText(string path)
        {
            return PlayerPrefs.GetString(Key(path), null);
        }

        public void WriteAtomic(string path, byte[] bytes)
        {
            string key = Key(path);
            if (PlayerPrefs.HasKey(key))
            {
                PlayerPrefs.SetString(key + ".bak", PlayerPrefs.GetString(key, string.Empty));
            }
            PlayerPrefs.SetString(key, bytes == null ? string.Empty : new UTF8Encoding(false).GetString(bytes));
            PlayerPrefs.Save();
        }

        public void Delete(string path)
        {
            PlayerPrefs.DeleteKey(Key(path));
            PlayerPrefs.Save();
        }
    }

    /// <summary>WebGL 启动时替换 SaveSystem 的 IO 后端；不碰存档格式与迁移逻辑。</summary>
    public static class WebPlatformBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Apply()
        {
            SaveSystem.SetIO(new WebSaveFileIO());
        }
    }
}
#endif
