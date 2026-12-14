using System;
using System.Collections.Generic;

namespace SZDQ.Platform
{
    /// <summary>一次性能采样的快照（平台无关）。</summary>
    public struct PerformanceSnapshot
    {
        /// <summary>帧率（帧/秒）。</summary>
        public float Fps;
        /// <summary>帧时（毫秒）。</summary>
        public float FrameMs;
        /// <summary>draw call 数；取不到时为 -1。</summary>
        public int DrawCalls;
        /// <summary>三角形数；取不到时为 -1。</summary>
        public int Triangles;
    }

    /// <summary>
    /// 性能采样源接口。
    ///
    /// 落点说明：这一轮引擎侧已有独立组件 <c>M1PerfStats</c>（用 ProfilerRecorder 取
    /// draw call / 三角形，并自行按帧计 FPS）。把它换掉时，
    /// 只要新实现也满足这个接口并注册进 <see cref="PerformanceHub"/>，
    /// 上层（HUD、采样脚本）一行都不用改。
    /// </summary>
    public interface IPerformanceSource
    {
        /// <summary>取最近一次采样；没有采样时返回 false。</summary>
        bool TryGetSnapshot(out PerformanceSnapshot snapshot);
    }

    /// <summary>
    /// 性能采样注册表：平台无关的「当前性能数据来源」。
    ///
    /// 为什么要注册表而不是单例实现：
    ///   - 同一台机器上可能同时存在多个采样源（编辑器 + 运行时包），
    ///     注册表能明确「谁在报」；
    ///   - 上层只依赖接口，换实现（自研采样、厂商 SDK、真机测试）不用改上层。
    /// </summary>
    public static class PerformanceHub
    {
        private static IPerformanceSource _source;

        /// <summary>采样结果变化时触发（参数是最新快照）。</summary>
        public static event Action<PerformanceSnapshot> Sampled;

        /// <summary>当前注册的采样源；没有则返回 null。</summary>
        public static IPerformanceSource Current
        {
            get { return _source; }
        }

        /// <summary>注册采样源（覆盖前一个）。</summary>
        public static void Register(IPerformanceSource source)
        {
            _source = source;
        }

        /// <summary>注销采样源（只有当前注册的那个才会被清掉）。</summary>
        public static void Unregister(IPerformanceSource source)
        {
            if (ReferenceEquals(_source, source)) _source = null;
        }

        /// <summary>取当前快照；没有采样源或还没有采样时返回 false。</summary>
        public static bool TryGetSnapshot(out PerformanceSnapshot snapshot)
        {
            snapshot = default(PerformanceSnapshot);
            if (_source == null) return false;
            return _source.TryGetSnapshot(out snapshot);
        }

        /// <summary>广播一次采样（采样源自己调用；也可由测试直接调用）。</summary>
        public static void Publish(PerformanceSnapshot snapshot)
        {
            Action<PerformanceSnapshot> handler = Sampled;
            if (handler != null) handler(snapshot);
        }
    }
}
