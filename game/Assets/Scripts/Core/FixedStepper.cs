using System;

namespace SZDQ.Core
{
    /// <summary>
    /// 固定步长模拟循环（技术架构设计 v0.2 §6.2）。
    ///
    /// 物理与 AI 走固定步长（默认 1/60 s），渲染用插值。
    /// 单帧最多补 <see cref="MaxSubSteps"/> 步，多出来的余量直接丢弃，
    /// 避免卡顿后「死亡螺旋」把帧率越拖越低。
    /// </summary>
    public sealed class FixedStepper
    {
        /// <summary>默认步长：1/60 秒。</summary>
        public const double DefaultStepSeconds = 1.0 / 60.0;

        /// <summary>固定步长（秒）。</summary>
        public double StepSeconds = DefaultStepSeconds;

        /// <summary>单帧允许的最大补步数。</summary>
        public int MaxSubSteps = 5;

        /// <summary>累计余量（秒）。</summary>
        public double Accumulator { get; private set; }

        /// <summary>已执行的步数累计。</summary>
        public long StepCount { get; private set; }

        /// <summary>渲染插值系数：0 = 刚好在一步起点，1 = 即将进入下一步。</summary>
        public double Alpha
        {
            get { return Accumulator / StepSeconds; }
        }

        /// <summary>
        /// 推进一帧：按固定步长回调 <paramref name="onStep"/>。
        /// </summary>
        /// <param name="deltaSeconds">本帧真实耗时（秒）。</param>
        /// <param name="onStep">每个固定步长执行一次，参数为该步的序号（从 1 开始）。</param>
        /// <returns>本帧实际执行的步数。</returns>
        public int Advance(double deltaSeconds, Action<long> onStep)
        {
            if (deltaSeconds < 0.0) deltaSeconds = 0.0;

            Accumulator += deltaSeconds;

            int steps = 0;
            while (Accumulator >= StepSeconds && steps < MaxSubSteps)
            {
                Accumulator -= StepSeconds;
                StepCount++;
                steps++;
                if (onStep != null) onStep(StepCount);
            }

            // 补步用尽仍有富余：丢掉，避免下一帧继续欠账。
            if (steps == MaxSubSteps && Accumulator > StepSeconds) Accumulator = 0.0;

            return steps;
        }

        /// <summary>清零累计量与步数（场景重开时用）。</summary>
        public void Reset()
        {
            Accumulator = 0.0;
            StepCount = 0;
        }
    }
}
