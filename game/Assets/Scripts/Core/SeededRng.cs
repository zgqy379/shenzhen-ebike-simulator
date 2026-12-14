using System;

namespace SZDQ.Core
{
    /// <summary>
    /// 种子随机数发生器（技术架构设计 v0.2 §6.2「事件与 RNG 用种子，便于复现与自动化测试」）。
    ///
    /// 用 xorshift32 而不是 <see cref="System.Random"/>：后者在不同运行时版本上
    /// 算法不一致（.NET 6 改过默认播种），跨引擎/跨测试对不上。
    /// 这里是纯整数运算，任何平台结果一致。
    /// </summary>
    public sealed class SeededRng
    {
        private uint _state;

        /// <summary>用种子初始化。种子为 0 时换成黄金比例常数，避免恒为零状态。</summary>
        public SeededRng(int seed)
        {
            _state = unchecked((uint)seed);
            if (_state == 0u) _state = 0x9E3779B9u;
        }

        /// <summary>当前内部状态（用于存档与调试）。</summary>
        public uint State
        {
            get { return _state; }
            set
            {
                _state = value;
                if (_state == 0u) _state = 0x9E3779B9u;
            }
        }

        /// <summary>下一个 32 位随机数。</summary>
        public uint NextUInt()
        {
            uint x = _state;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _state = x;
            return x;
        }

        /// <summary>下一个 [0,1) 区间的随机数。</summary>
        public float NextFloat()
        {
            return (NextUInt() >> 8) * (1.0f / 16777216.0f);
        }

        /// <summary>[minInclusive, maxExclusive) 区间的整数。</summary>
        public int NextInt(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive) return minInclusive;
            uint range = (uint)(maxExclusive - minInclusive);
            return minInclusive + (int)(NextUInt() % range);
        }

        /// <summary>[min, max) 区间的浮点数。</summary>
        public float NextFloat(float min, float max)
        {
            return min + NextFloat() * (max - min);
        }

        /// <summary>按权重挑一个下标（权重为 0 的项不会被选中）。</summary>
        public int NextWeighted(int[] weights)
        {
            if (weights == null || weights.Length == 0) return -1;

            int total = 0;
            for (int i = 0; i < weights.Length; i++) total += weights[i] < 0 ? 0 : weights[i];
            if (total <= 0) return -1;

            int roll = NextInt(0, total);
            for (int i = 0; i < weights.Length; i++)
            {
                int w = weights[i] < 0 ? 0 : weights[i];
                if (roll < w) return i;
                roll -= w;
            }
            return weights.Length - 1;
        }
    }
}
