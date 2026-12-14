using NUnit.Framework;
using SZDQ.Tests.Shared;

namespace SZDQ.Tests.EditMode
{
    /// <summary>
    /// 五类 JSON 配置（Events / Rules / Tuning / AI / UI）的加载与解析用例。
    ///
    /// 断言本体在 <see cref="DataFoundationChecks"/>（与命令行自检共用同一套口径），
    /// 这里只把四类场景挂到 Unity 的测试运行器上：
    ///   1. 合法配置；
    ///   2. 缺必填字段；
    ///   3. schema 版本不符；
    ///   4. 非法 JSON。
    /// 外加一条：工作树自带的样例配置集能完整加载（验证引擎侧消费链路的真实入口）。
    ///
    /// 期望行为统一是「**报错 + 回退默认值，不崩溃**」：
    /// 一段配置坏了不该拖垮整个游戏。
    /// </summary>
    public class GameConfigTests
    {
        private static CheckReport Run(System.Action<CheckReport> scenario)
        {
            CheckReport report = new CheckReport();
            scenario(report);
            return report;
        }

        [Test]
        public void 合法配置能加载()
        {
            CheckReport report = Run(DataFoundationChecks.CheckConfigValid);
            Assert.IsEmpty(report.Failures, report.FailureText());
        }

        [Test]
        public void 缺必填字段报错并回退默认()
        {
            CheckReport report = Run(DataFoundationChecks.CheckConfigMissingField);
            Assert.IsEmpty(report.Failures, report.FailureText());
        }

        [Test]
        public void schema版本不符报错并回退默认()
        {
            CheckReport report = Run(DataFoundationChecks.CheckConfigSchemaVersionMismatch);
            Assert.IsEmpty(report.Failures, report.FailureText());
        }

        [Test]
        public void 非法JSON报错并回退默认()
        {
            CheckReport report = Run(DataFoundationChecks.CheckConfigInvalidJson);
            Assert.IsEmpty(report.Failures, report.FailureText());
        }

        [Test]
        public void 跨文件引用悬空报错但保留条目()
        {
            CheckReport report = Run(DataFoundationChecks.CheckConfigDanglingLink);
            Assert.IsEmpty(report.Failures, report.FailureText());
        }

        [Test]
        public void 样例配置集能加载()
        {
            CheckReport report = Run(r => DataFoundationChecks.CheckConfigSampleSet(r, DataFoundationTests.GameDir));
            Assert.IsEmpty(report.Failures, report.FailureText());
        }
    }
}
