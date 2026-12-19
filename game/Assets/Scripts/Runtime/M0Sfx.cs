using UnityEngine;

/// <summary>
/// M0 运行时事件音效与全局静音（需求 10.1 / 10.4：事件层有质感音，语音/音效可关闭）。
/// 当前只接 R01：先无人机旋翼，0.45 s 后叠喊话器质感；素材来自台账登记的 M1 事件层合成 wav。
/// 静音用 AudioListener.volume 全局开关（M 键），电机声与事件音同时静音，HUD 有提示。
/// 不挂 MonoBehaviour 宿主：两个常驻 2D AudioSource 足以做一次性事件音调度。
/// </summary>
public static class M0Sfx
{
    public static bool Muted { get; private set; }

    private const string DroneClip = "Audio/Events/ev_r01_drone_megaphone_2p6s";
    private const string MegaphoneClip = "Audio/Events/ev_megaphone_announce_1p6s";
    private const double MegaphoneDelaySeconds = 0.45;

    private static AudioSource _droneSource;
    private static AudioSource _megaphoneSource;

    public static void ToggleMute()
    {
        SetMuted(!Muted);
    }

    /// <summary>P10 设置页：显式设置静音（与 M 键共用一个全局 AudioListener.volume 开关）。</summary>
    public static void SetMuted(bool on)
    {
        if (Muted == on) return;
        Muted = on;
        AudioListener.volume = Muted ? 0f : 1f;
        Debug.Log("[M0Audio] 静音=" + Muted);
    }

    /// <summary>事件呈现时调用：P5 起由 AudioDirector 查 EVENT_CUES 表（43 个 id）播放；未安装 AudioDirector 时回退旧的 R01 wav。</summary>
    public static void PlayEvent(string eventId)
    {
        if (Muted) return;
        if (AudioDirector.Instance != null)
        {
            AudioDirector.Instance.PlayEventCue(eventId);
            return;
        }
        if (eventId != "R01") return;
        EnsureSources();

        AudioClip drone = Resources.Load<AudioClip>(DroneClip);
        AudioClip megaphone = Resources.Load<AudioClip>(MegaphoneClip);
        if (drone == null && megaphone == null)
        {
            Debug.LogWarning("[M0Audio] 事件音素材缺失：" + DroneClip + " / " + MegaphoneClip);
            return;
        }

        double now = AudioSettings.dspTime;
        if (drone != null)
        {
            _droneSource.clip = drone;
            _droneSource.volume = 0.85f;
            _droneSource.PlayScheduled(now);
        }
        if (megaphone != null)
        {
            _megaphoneSource.clip = megaphone;
            _megaphoneSource.volume = 0.80f;
            _megaphoneSource.PlayScheduled(now + MegaphoneDelaySeconds);
        }
        Debug.Log("[M0Audio] 播放 R01 事件音 drone=" + (drone != null) + " megaphone=" + (megaphone != null));
    }

    private static void EnsureSources()
    {
        if (_droneSource != null && _megaphoneSource != null) return;
        GameObject go = new GameObject("M0Sfx");
        Object.DontDestroyOnLoad(go);
        _droneSource = go.AddComponent<AudioSource>();
        _droneSource.playOnAwake = false;
        _droneSource.spatialBlend = 0f;
        _droneSource.mute = Muted;
        _megaphoneSource = go.AddComponent<AudioSource>();
        _megaphoneSource.playOnAwake = false;
        _megaphoneSource.spatialBlend = 0f;
        _megaphoneSource.mute = Muted;
    }
}