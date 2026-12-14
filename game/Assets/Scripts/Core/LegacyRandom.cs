using System;

namespace SZDQ.Core
{
    /// <summary>
    /// 复刻 Unity Mono / .NET Framework 经典 <see cref="System.Random"/>（Knuth 减法算法）的随机数发生器。
    ///
    /// 为什么需要它：
    ///   M0 的街景（建筑体块位置与尺寸）是用 <c>new System.Random(20261213)</c> 生成的，
    ///   而 .NET 6 起 System.Random 换了算法——同一种子在 .NET 6 与 Unity Mono 上序列不同。
    ///   直接把生成逻辑迁到 JSON 时若改用 <see cref="SeededRng"/>（xorshift32）或直接调 System.Random，
    ///   街景布局就会变。
    ///
    /// 本类只做一件事：给出与 Unity Mono 的 System.Random **逐位相同**的序列，
    /// 这样「JSON 驱动 == 既有街景」在离线（.NET 6）与引擎（Unity）两边都成立。
    ///
    /// 参数与 Mono 的 <c>Random(int)</c> 一致：MBIG = int.MaxValue，MSEED = 161803398。
    /// 一致性由 SZDQ.Tests.EditMode 里的「LegacyRandom 与 System.Random 同序列」用例在引擎内实测保证。
    /// </summary>
    public sealed class LegacyRandom
    {
        private const int Big = int.MaxValue;
        private const int MSeed = 161803398;

        private readonly int[] _seedArray = new int[56];
        private int _inext;
        private int _inextp;

        public LegacyRandom(int seed)
        {
            Seed(seed);
        }

        private void Seed(int seed)
        {
            int[] a = _seedArray;
            int subtraction = (seed == int.MinValue) ? int.MaxValue : Math.Abs(seed);
            int mj = MSeed - subtraction;
            a[55] = mj;
            int mk = 1;
            for (int i = 1; i < 55; i++)
            {
                int ii = (21 * i) % 55;
                a[ii] = mk;
                mk = mj - mk;
                if (mk < 0) mk += Big;
                mj = a[ii];
            }
            for (int k = 1; k < 5; k++)
            {
                for (int i = 1; i < 56; i++)
                {
                    int n = i + 30;
                    if (n >= 55) n -= 55;
                    a[i] -= a[1 + n];
                    if (a[i] < 0) a[i] += Big;
                }
            }
            _inext = 0;
            _inextp = 21;
        }

        /// <summary>取下一个样本（0 ≤ 值 &lt; 1），与 Mono / .NET Framework 的 <c>Sample()</c> 同序。</summary>
        public double Sample()
        {
            // .NET Framework / Unity Mono 的写法是「先加后取」：索引先 +1 再用，越界回到 1。
            // （另一种写法是「先取后加」，两者的序列差一轮，别混用。）
            int locNext = _inext + 1;
            if (locNext >= 56) locNext = 1;
            int locNextp = _inextp + 1;
            if (locNextp >= 56) locNextp = 1;

            int ret = _seedArray[locNext] - _seedArray[locNextp];
            if (ret == Big) ret--;
            if (ret < 0) ret += Big;
            _seedArray[locNext] = ret;

            _inext = locNext;
            _inextp = locNextp;

            return ret;
        }

        /// <summary>[0,1) 区间的双精度随机数，与 System.Random.NextDouble() 同序列。</summary>
        public double NextDouble()
        {
            return Sample() * (1.0 / Big);
        }

        /// <summary>[0,maxValue) 区间的整数，与 System.Random.Next(maxValue) 同序列。</summary>
        public int Next(int maxValue)
        {
            return (int)(NextDouble() * maxValue);
        }
    }
}
