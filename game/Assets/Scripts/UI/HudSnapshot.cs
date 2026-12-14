using SZDQ.Config;

namespace SZDQ.UI
{
    /// <summary>
    /// HUD 数据快照：界面要显示的东西，一次采集、一处传递。
    ///
    /// 为什么要「快照」而不是让界面直接去读主角：
    ///   1. 界面不该知道主角电鸡怎么实现（M0 的 RiderController 只是其中一种）；
    ///   2. 一次采集、一次传递，界面刷新与数据采集解耦；
    ///   3. 快照是纯数据，能直接进单测。
    /// </summary>
    public sealed class HudSnapshot
    {
        /// <summary>速度（km/h）。</summary>
        public float SpeedKmh;
        /// <summary>限速（km/h）。</summary>
        public float MaxSpeedKmh;
        /// <summary>倾角（度）。</summary>
        public float LeanAngleDeg;
        /// <summary>倾角上限（度）。</summary>
        public float MaxLeanDeg;
        /// <summary>电量（0~100）。</summary>
        public float BatteryPercent;
        /// <summary>里程（米）。</summary>
        public float DistanceMeters;
        /// <summary>活跃 AI 数。</summary>
        public int AiActive;
        /// <summary>AI 对象池容量。</summary>
        public int AiPoolCapacity;
        /// <summary>帧率；没有性能采样时为 -1。</summary>
        public float Fps;
        /// <summary>是否有性能采样数据。</summary>
        public bool HasPerformance;
    }

    /// <summary>
    /// HUD 数据源接口：谁能产出一份快照。
    ///
    /// 现有实现（M0Hud / 主角 / AI 车流那一套）在 Assembly-CSharp 胶水层：
    /// <c>game/Assets/Scripts/Runtime/M0HudSnapshotSource.cs</c>。
    /// 本程序集不引用预定义程序集，所以这里只立接口。
    /// </summary>
    public interface IHudSnapshotSource
    {
        /// <summary>取一份快照；数据还没准备好时返回 false。</summary>
        bool TryGetSnapshot(out HudSnapshot snapshot);
    }

    /// <summary>
    /// HUD 快照事件：界面数据的变化通知。
    ///
    /// 放在 UI 程序集里，因为它属于「界面数据」这条线；
    /// 订阅者可以是 HUD 呈现器、自动化测试或遥测上报。
    /// </summary>
    public struct HudSnapshotEvent
    {
        /// <summary>这一帧的快照。</summary>
        public HudSnapshot Snapshot;

        public HudSnapshotEvent(HudSnapshot snapshot)
        {
            Snapshot = snapshot;
        }
    }
}
