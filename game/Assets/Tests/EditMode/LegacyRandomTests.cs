using NUnit.Framework;
using SZDQ.Core;

namespace SZDQ.Tests.EditMode
{
    /// <summary>
    /// LegacyRandom 与引擎自带 <see cref="System.Random"/> 的同序列验证。
    ///
    /// 这条只能在引擎里跑：Unity 用 Mono 的 <see cref="System.Random"/>（经典 Knuth 减法算法），
    /// 而 .NET 6 起 System.Random 换了算法（官方列为 .NET 6 破坏性变更），
    /// 所以离线自检里不能拿 System.Random 当基准，只能拿引擎导出的黄金序列当基准。
    ///
    /// 这条断言成立，就说明「用 LegacyRandom 复刻 M0 的街景随机」在引擎内是逐位一致的，
    /// 也说明离线（.NET 6）跑出的街景与引擎跑出的街景是同一套。
    /// </summary>
    public class LegacyRandomTests
    {
        [Test]
        public void LegacyRandom与SystemRandom同序列()
        {
            LegacyRandom legacy = new LegacyRandom(20261213);
            System.Random reference = new System.Random(20261213);

            for (int i = 0; i < 1000; i++)
            {
                double a = legacy.NextDouble();
                double b = reference.NextDouble();
                if (a != b)
                {
                    Assert.Fail("第 " + i + " 个样本不一致：LegacyRandom=" + a.ToString("R") +
                                "，System.Random=" + b.ToString("R"));
                }
            }
        }

        [Test]
        public void LegacyRandom与SystemRandom整数序列同序列()
        {
            LegacyRandom legacy = new LegacyRandom(7);
            System.Random reference = new System.Random(7);

            for (int i = 0; i < 500; i++)
            {
                int a = legacy.Next(1000);
                int b = reference.Next(1000);
                if (a != b)
                {
                    Assert.Fail("第 " + i + " 个样本不一致：" + a + " vs " + b);
                }
            }
        }
    }
}
