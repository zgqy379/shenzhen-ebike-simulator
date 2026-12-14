using SZDQ.Core;
using SZDQ.Input;
using SZDQ.UI;
using UnityEngine;

/// <summary>
/// M0 的游戏模块（胶水层）：把六模块里与 M0 现状接得上的那几块真正装起来。
///
/// 这个类存在的意义是**证明装配链路是通的**：
///   输入（Input） → 事件总线（Core）→ 状态采集（HUD 快照源）→ 快照发布（UI），
///   外加平台能力（存储 / 性能 / 震动）在 Platform 里注册到 GameContext。
///
/// 它是 <see cref="SZDQ.Game.IGameModule"/> 的一个实现，
/// 由 <c>GameBootstrap</c>（Game 程序集）统一装配与驱动。
/// </summary>
public sealed class M0GameModule : SZDQ.Game.IGameModule
{
    /// <summary>快照采样间隔（秒）。</summary>
    public float sampleInterval = 0.25f;

    private InputRouter _input;
    private IHudSnapshotSource _snapshotSource;
    private HudPresenterRouter _presenter;
    private float _nextSampleTime;
    private bool _running;

    public string ModuleName
    {
        get { return "M0Game"; }
    }

    public bool Initialize(SZDQ.Game.GameContext context)
    {
        if (context == null) return false;

        // 标准装配：输入、世界、界面路由、平台能力都由 Game 模块统一装。
        SZDQ.Game.StandardAssembly.Assemble(context);

        // 界面数据源只能在胶水层做（M0Hud 在 Assembly-CSharp，asmdef 引用不到）。
        _snapshotSource = new M0HudSnapshotSource(UnityEngine.Object.FindObjectOfType<M0Hud>());
        context.Register<IHudSnapshotSource>(_snapshotSource);

        _input = new InputRouter(new KeyboardInputSource());
        _presenter = context.Get<HudPresenterRouter>();

        _running = true;
        return true;
    }

    public void Tick(float deltaTime)
    {
        if (!_running) return;

        if (_input != null) _input.Tick();

        if (Time.unscaledTime >= _nextSampleTime)
        {
            _nextSampleTime = Time.unscaledTime + sampleInterval;
            HudSnapshot snapshot;
            if (_snapshotSource != null && _snapshotSource.TryGetSnapshot(out snapshot))
            {
                if (_presenter != null) _presenter.Dispatch(snapshot);
                EventBus<HudSnapshotEvent>.Publish(new HudSnapshotEvent(snapshot));
            }
        }
    }

    public void Shutdown()
    {
        _running = false;
    }
}
