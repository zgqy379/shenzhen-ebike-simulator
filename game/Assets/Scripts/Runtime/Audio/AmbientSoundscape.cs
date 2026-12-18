using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// 引擎内环境声层：需求 10.1 五层声音里除「载具（MotorSound 合成）」「事件（M0Sfx）」之外的常驻三层。
/// 素材与目标响度直接对齐 音频/M1五层/manifest.json 与 Config/Audio/audio_bus_routing.json：
///   底噪 Bed     bed_city_low_30s        目标 -33 LUFS（城市低频底噪，常驻）
///   环境 Ambience amb_main_road_day_30s  目标 -26 LUFS（S3 主干道白天/黄昏环境）
///   配乐 Music   music_main_loop_32s     目标 -21 LUFS（M1 基础配乐层）
/// 三份素材在合成时已按分层目标归一，播放音量 1.0 即对齐分层目标；主总线配平与全局静音由
/// AudioListener.volume（M0Sfx 的 M 键）统一控制。
///
/// 与 CinematicLook 同款约定：不挂场景、运行时自动安装（DontDestroyOnLoad），可用启动参数关闭：
///   -m0-ambient-off       关掉整个环境声层（A/B 对照用）
///   -m0-ambient-nomusic   只关配乐，保留底噪 + 环境
/// </summary>
[DefaultExecutionOrder(-45)]
public sealed class AmbientSoundscape : MonoBehaviour
{
    public const string OffArg = "-m0-ambient-off";
    public const string NoMusicArg = "-m0-ambient-nomusic";
    public const string ResourceDir = "Audio/Ambient/";
    public const float FadeSeconds = 2.0f;

    /// <summary>关闭后不再自动安装/应用（探针与 A/B 对照用）。</summary>
    public static bool Enabled = true;

    /// <summary>探针可设为 true 抑制自动安装。</summary>
    public static bool AutoInstallSuppressed = false;

    public static AmbientSoundscape Instance { get; private set; }

    public sealed class Layer
    {
        public string id;
        public string clipName;
        public string resourcePath;
        public float targetVolume;
        public float targetLufs;
        public AudioSource source;
        public AudioClip clip;
        public bool present;
        public bool IsPlaying { get { return source != null && source.isPlaying; } }
    }

    private readonly List<Layer> _layers = new List<Layer>();
    private bool _started;
    private float _elapsed;
    private bool _fadeLogged;

    public bool Started { get { return _started; } }
    public string LastStatus { get; private set; } = "not-started";
    public int LayerCount { get { return _layers.Count; } }
    public int PresentCount { get; private set; }
    public float FadeProgress { get { return FadeSeconds > 0.0001f ? Mathf.Clamp01(_elapsed / FadeSeconds) : 1f; } }

    public Layer GetLayer(int index)
    {
        return index >= 0 && index < _layers.Count ? _layers[index] : null;
    }

    public int PlayingCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < _layers.Count; i++) if (_layers[i].IsPlaying) n++;
            return n;
        }
    }

    // ---------------- 自动安装 ----------------

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (!Enabled || AutoInstallSuppressed) return;
        if (HasCommandLineArg(OffArg)) return;
        // P5 起打包版由 AudioDirector 接管五层音频（含旧 bed/env/music 三层），这里不再先行起播；
        // 带 -p5-audio-off 时 AudioDirector 不安装，旧环境声仍可独立工作。编辑器探针不装 AudioDirector，保持原行为。
        if (!Application.isEditor && AudioDirector.Enabled && !AudioDirector.AutoInstallSuppressed
            && !AudioDirector.HasCommandLineArg(AudioDirector.OptOutFlag)) return;
        EnsureInScene();
    }

    private static void EnsureInScene()
    {
        if (Instance != null || FindObjectOfType<AmbientSoundscape>() != null) return;
        GameObject go = new GameObject("M0_AmbientSoundscape");
        DontDestroyOnLoad(go);
        go.AddComponent<AmbientSoundscape>();
    }

    /// <summary>找到现有实例，没有就建一个并起播。</summary>
    public static AmbientSoundscape Ensure()
    {
        AmbientSoundscape existing = Instance != null ? Instance : FindObjectOfType<AmbientSoundscape>();
        if (existing == null)
        {
            GameObject go = new GameObject("M0_AmbientSoundscape");
            DontDestroyOnLoad(go);
            existing = go.AddComponent<AmbientSoundscape>();
        }
        if (!existing.Started) existing.StartLayers();
        return existing;
    }

    public static bool HasCommandLineArg(string arg)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], arg, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private void Awake()
    {
        Instance = this;
        if (Enabled) StartLayers();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ---------------- 起播与淡入 ----------------

    public bool StartLayers()
    {
        if (_started) return true;

        _layers.Clear();
        bool musicOff = HasCommandLineArg(NoMusicArg);
        AddDefinition("bed", "bed_city_low_30s", 1.0f, -33.0f);
        AddDefinition("env", "amb_main_road_day_30s", 1.0f, -26.0f);
        if (!musicOff) AddDefinition("music", "music_main_loop_32s", 1.0f, -21.0f);

        int present = 0;
        double startAt = AudioSettings.dspTime + 0.1;
        for (int i = 0; i < _layers.Count; i++)
        {
            Layer layer = _layers[i];
            layer.clip = Resources.Load<AudioClip>(layer.resourcePath);
            if (layer.clip == null)
            {
                Debug.LogWarning("[M0Ambient] 素材缺失：" + layer.resourcePath);
                continue;
            }
            layer.present = true;
            present++;

            GameObject go = new GameObject("Ambient_" + layer.id);
            go.transform.SetParent(transform, false);
            AudioSource source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = true;
            source.spatialBlend = 0f;
            source.volume = 0f;
            source.priority = 128;
            source.clip = layer.clip;
            source.PlayScheduled(startAt);
            layer.source = source;
        }

        PresentCount = present;
        _started = present > 0;
        _elapsed = 0f;
        _fadeLogged = false;
        LastStatus = string.Format("started(layers={0}, present={1}, music={2}, fade={3:F1}s)",
            _layers.Count, present, musicOff ? "off" : "on", FadeSeconds);
        Debug.Log("[M0Ambient] " + LastStatus + "; " + DescribeLayers());
        return _started;
    }

    private void AddDefinition(string id, string clipName, float targetVolume, float targetLufs)
    {
        Layer layer = new Layer();
        layer.id = id;
        layer.clipName = clipName;
        layer.resourcePath = ResourceDir + clipName;
        layer.targetVolume = targetVolume;
        layer.targetLufs = targetLufs;
        _layers.Add(layer);
    }

    private void Update()
    {
        if (!_started) return;

        float dt = Time.unscaledDeltaTime;
        _elapsed += dt;
        float k = FadeProgress;
        for (int i = 0; i < _layers.Count; i++)
        {
            Layer layer = _layers[i];
            if (layer.source != null) layer.source.volume = layer.targetVolume * k;
        }

        if (!_fadeLogged && k >= 1f)
        {
            _fadeLogged = true;
            Debug.Log("[M0Ambient] fade complete; playing=" + PlayingCount + "/" + _layers.Count + "; " + DescribeLayers());
        }
    }

    public string DescribeLayers()
    {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < _layers.Count; i++)
        {
            Layer l = _layers[i];
            if (i > 0) sb.Append(" | ");
            sb.Append(l.id).Append("=").Append(l.clipName);
            if (l.clip != null)
            {
                sb.Append("(").Append(l.clip.length.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append("s");
                if (l.source != null)
                {
                    sb.Append(",playing=").Append(l.source.isPlaying)
                      .Append(",t=").Append(l.source.time.ToString("F2", System.Globalization.CultureInfo.InvariantCulture))
                      .Append(",vol=").Append(l.source.volume.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                }
                sb.Append(")");
            }
            else
            {
                sb.Append("(missing)");
            }
        }
        return sb.ToString();
    }
}
