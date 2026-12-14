using SZDQ.Platform;
using SZDQ.UI;

/// <summary>
/// HUD 快照源（胶水层）：从 M0 现有的主角 / 车流状态里取一份 <see cref="HudSnapshot"/>。
///
/// 为什么要放在 Assembly-CSharp 而不是 UI 程序集：
///   <c>SZDQ.UI</c> 是 asmdef 程序集，**不能引用预定义程序集**（Assembly-CSharp），
///   而 M0Hud / RiderController / M0TrafficPool 都在 Assembly-CSharp 里。
///   所以「接口在 UI 程序集、实现在这里」是 asmdef 边界下的正常做法。
///
/// 这一轮**不改 M0Hud**：它自己用 OnGUI 画 HUD；这里只是把同样的数据整理成快照，
/// 供将来的 HUD 框架、自动化测试或遥测使用。
/// </summary>
public sealed class M0HudSnapshotSource : IHudSnapshotSource
{
    private readonly M0Hud _hud;

    public M0HudSnapshotSource(M0Hud hud)
    {
        _hud = hud;
    }

    public bool TryGetSnapshot(out HudSnapshot snapshot)
    {
        snapshot = new HudSnapshot();
        if (_hud == null || _hud.rider == null) return false;

        RiderController rider = _hud.rider;
        snapshot.SpeedKmh = rider.SpeedKmh;
        snapshot.MaxSpeedKmh = rider.maxSpeedKmh;
        snapshot.LeanAngleDeg = rider.LeanAngleDeg;
        snapshot.MaxLeanDeg = rider.maxLeanDeg;
        snapshot.BatteryPercent = rider.BatteryPercent;
        snapshot.DistanceMeters = rider.DistanceMeters;

        if (_hud.traffic != null)
        {
            snapshot.AiActive = _hud.traffic.ActiveCount;
            snapshot.AiPoolCapacity = _hud.traffic.Capacity;
        }

        snapshot.Fps = -1f;
        PerformanceSnapshot perf;
        if (PerformanceHub.TryGetSnapshot(out perf))
        {
            snapshot.Fps = perf.Fps;
            snapshot.HasPerformance = true;
        }

        return true;
    }
}
