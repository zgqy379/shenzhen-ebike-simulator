using System;
using UnityEngine;

/// <summary>
/// Windows 端 P5.1 主总线保护（挂在带 AudioListener 的物体上，Unity 会把 OnAudioFilterRead 接在最终混音末端）。
///
/// 背景：Web 成品线有 DynamicsCompressor（threshold −16 / knee 20 / ratio 3 / attack 5 ms / release 240 ms），
/// P5 移植到 Windows 时没有等价物，导致事件/雷声/多轨叠加没有总线余量；实测 thunder_1/2 源文件真峰值
/// 已达 +1.4/+1.6 dBFS（削波），R01 等事件峰值接近 0 dBFS。P5.1 除在母带层重定标外，再在运行时加一级
/// 透明总线压缩 + 真峰值保护：−6 dBFS 以上 2.5:1、起控 8 ms、释放 220 ms、硬上限 −1 dBFS。
///
/// 约束：OnAudioFilterRead 在音频线程执行，不调用任何 UnityEngine API；主线程只读 volatile 诊断字段。
/// </summary>
[DefaultExecutionOrder(-46)]
public class AudioMasterGuard : MonoBehaviour
{
    public const float ThresholdDb = -6.0f;
    public const float Ratio = 2.5f;
    public const float AttackSeconds = 0.008f;
    public const float ReleaseSeconds = 0.220f;
    public const float CeilingDb = -1.0f;
    public static readonly float CeilingLinear = (float)Math.Pow(10.0, CeilingDb / 20.0);

    private static AudioMasterGuard _instance;

    private int _sampleRate = 48000;
    private volatile float _reductionDb;
    private volatile float _peakReductionDb;
    private volatile int _processedFrames;
    private volatile bool _enabled = true;

    public static AudioMasterGuard Instance { get { return _instance; } }
    public float CurrentReductionDb { get { return _reductionDb; } }
    public float PeakReductionDb { get { return _peakReductionDb; } }
    public int ProcessedFrames { get { return _processedFrames; } }
    public bool IsProcessing { get { return _processedFrames > 0; } }
    public bool GuardEnabled { get { return _enabled; } }

    public static AudioMasterGuard EnsureAttached()
    {
        if (_instance != null) return _instance;
        AudioListener listener = FindObjectOfType<AudioListener>();
        if (listener == null) return null;
        AudioMasterGuard g = listener.GetComponent<AudioMasterGuard>();
        if (g == null) g = listener.gameObject.AddComponent<AudioMasterGuard>();
        return g;
    }

    /// <summary>目标衰减量（dB，≥0）：−6 dBFS 以上按 2.5:1 压缩，并保证输出不超过 −1 dBFS。纯函数，探针直接核对。</summary>
    public static float ComputeReductionDb(float peakLinear)
    {
        if (peakLinear <= 0.000001f) return 0f;
        float peakDb = (float)(20.0 * Math.Log10(peakLinear));
        if (peakDb <= ThresholdDb) return 0f;
        float comp = (peakDb - ThresholdDb) * (1f - 1f / Ratio);
        float ceilingNeed = peakDb - CeilingDb;
        return comp > ceilingNeed ? comp : ceilingNeed;
    }

    private void Awake()
    {
        _instance = this;
        int sr = AudioSettings.outputSampleRate;
        _sampleRate = sr > 0 ? sr : 48000;
    }

    private void OnEnable()
    {
        _instance = this;
        _enabled = true;
    }

    private void OnDisable()
    {
        if (_processedFrames > 0)
            Debug.Log("[Audio] master guard(" + name + ", frames=" + _processedFrames + ", peakReductionDb=" + _peakReductionDb.ToString("0.00") + ")");
        _enabled = false;
    }

    private void OnAudioFilterRead(float[] data, int channels)
    {
        if (data == null || data.Length == 0 || channels <= 0) return;
        float sr = _sampleRate;
        float attack = 1f - (float)Math.Exp(-1.0 / (AttackSeconds * sr));
        float release = 1f - (float)Math.Exp(-1.0 / (ReleaseSeconds * sr));
        float ceiling = CeilingLinear;
        float red = _reductionDb;
        float peakRed = _peakReductionDb;
        int frames = data.Length / channels;
        for (int i = 0; i < frames; i++)
        {
            int baseIndex = i * channels;
            float peak = 0f;
            for (int c = 0; c < channels; c++)
            {
                float v = data[baseIndex + c];
                if (v < 0f) v = -v;
                if (v > peak) peak = v;
            }
            float target = ComputeReductionDb(peak);
            red += (target - red) * (target > red ? attack : release);
            float gain = (float)Math.Pow(10.0, -red / 20.0);
            for (int c = 0; c < channels; c++)
            {
                float v = data[baseIndex + c] * gain;
                if (v > ceiling) v = ceiling;
                else if (v < -ceiling) v = -ceiling;
                data[baseIndex + c] = v;
            }
        }
        _reductionDb = red;
        if (red > peakRed) _peakReductionDb = red;
        _processedFrames += frames;
    }
}