using System.IO;
using NUnit.Framework;
using SZDQ.Tests.Shared;

namespace SZDQ.Tests.EditMode
{
    /// <summary>
    /// M1 Phase 1 数据底座的 EditMode 入口。
    ///
    /// 断言本体在 <see cref="DataFoundationChecks"/>（不依赖 NUnit、不依赖 UnityEngine），
    /// 这里只是把它挂到 Unity 的测试运行器上，
    /// 保证「命令行自检」与「引擎内单测」跑的是同一套口径。
    ///
    /// 刻意不引用 UnityEngine：这样这段文件既能在引擎里编，
    /// 也能被离线编译检查（game/Tools/compile-check.ps1）单独编一遍。
    /// </summary>
    public class DataFoundationTests
    {
        /// <summary>定位 game/ 目录：Unity 的当前工作目录就是工程根（game/）。</summary>
        private static string GameDir
        {
            get
            {
                string cwd = Directory.GetCurrentDirectory();
                if (IsGameDir(cwd)) return Path.GetFullPath(cwd);

                DirectoryInfo dir = new DirectoryInfo(cwd);
                while (dir != null)
                {
                    if (IsGameDir(dir.FullName)) return Path.GetFullPath(dir.FullName);
                    dir = dir.Parent;
                }
                throw new DirectoryNotFoundException("找不到 game 目录（当前目录：" + cwd + "）");
            }
        }

        private static bool IsGameDir(string path)
        {
            return Directory.Exists(Path.Combine(path, "Assets", "Scripts"))
                && Directory.Exists(Path.Combine(path, "Config", "Schema"));
        }

        private static CheckReport RunChecks()
        {
            return DataFoundationChecks.RunAll(GameDir);
        }

        [Test]
        public void 数据底座自检全过()
        {
            CheckReport report = RunChecks();
            Assert.IsEmpty(report.Failures, report.FailureText());
            Assert.Greater(report.PassedCount, 30, "断言数量偏少，检查是不是没跑到");
        }

        [Test]
        public void 存档旧版本能迁移()
        {
            // 迁移路径单独再跑一遍，避免上面那条失败时看不到细节。
            CheckReport report = RunChecks();
            Assert.IsTrue(report.HasPassed("Save/旧版本存档能迁移读出"),
                "没有跑存档迁移断言：" + report.FailureText());
        }
    }
}
