using System;
using UnityEngine;

/// <summary>
/// 电机声实时合成（M0 必做项，需求 10.2 / 13.7；验收标准 2.6）。
///
/// 核心口径（与 音频/电机声/analysis.json 的实测结论一致）：
///   1. 啸叫主频 = 30.5047 Hz × 车速(km/h)，即 f_w = 6 × f_e，f_e = 极对数 × 轮速。
///      实测拟合斜率 30.504 Hz/(km/h)、皮尔逊 r = 0.999995，所以音高只跟速度走，与负载无关。
///   2. 负载只改音色与响度，不改音高：负载越高，12 次与 18 次谐波权重上升、响度上升。
///      离线对照：15 km/h 下负载 0.2/0.9/0.5 的 RMS 约 −23.65/−13.21/−17.96 dBFS，
///      频谱质心约 469.5/597.0/517.4 Hz。
///   3. 逐采样合成，不是循环录音。相位连续累加，速度突变也不会爆音。
///
/// 实现方式：OnAudioFilterRead 在音频线程逐帧写缓冲，主线程每帧只更新目标速度与负载，
/// 音频线程在 32 帧块内做线性插值（与离线脚本的块内线性斜坡完全一致，便于频谱对标）。
///
/// 移植说明：本文件的合成公式与 motor_synth.py 的 synthesize() 同口径（引擎内无法共享代码，
/// 为必要的副本）。共享参数以 音频/电机声/motor_params.json 为单一事实源；
/// 修改任何系数后必须跑 tools/audio/verify_motor_parity.py，通过后才可提交。
/// </summary>
[RequireComponent(typeof(AudioSource))]
public class MotorSound : MonoBehaviour
{
    // ---------------- 与 motor_synth.py 对齐的物理与音频常量 ----------------

    /// <summary>小型电鸡轮径，米。</summary>
    public const float WheelDiameterM = 0.40f;
    /// <summary>轮毂电机极对数。</summary>
    public const float PolePairs = 23f;
    /// <summary>减速齿轮齿数。</summary>
    public const float GearTeeth = 27f;
    /// <summary>啸叫主频是电气频率的 6 倍。</summary>
    public const float WhineOrder = 6f;
    /// <summary>需求 5.3 硬门槛：任何情况下不超过 25 km/h。</summary>
    public const float MaxSpeedKmh = 25f;
    /// <summary>离线脚本的主增益，用于保持引擎内与离线样例同一响度量级。</summary>
    public const double MasterGain = 0.55;
    /// <summary>离线脚本的随机种子，保证噪声序列与 wav 样例同源。</summary>
    public const int NoiseSeed = 20261213;

    private const double TwoPi = 6.283185307179586;
    /// <summary>1、2、4、6、12、18 次谐波的公共周期：2π × 36，相位回绕用，避免长跑精度漂移。</summary>
    private const double PhaseWrap = 226.19467105846509;

    /// <summary>电气频率，Hz 每 km/h：23 / (3.6π×0.40) ≈ 5.0841。</summary>
    public static readonly float KElectrical = PolePairs / (3.6f * Mathf.PI * WheelDiameterM);

    /// <summary>啸叫主频，Hz 每 km/h：6 × 5.0841 ≈ 30.5047，等于 analysis.json 的 model_hz_per_kmh。</summary>
    public static readonly float KWhine = KElectrical * WhineOrder;

    /// <summary>齿轮啮合频率，Hz 每 km/h：27 / (3.6π×0.40) ≈ 5.9683。</summary>
    public static readonly float KGear = GearTeeth / (3.6f * Mathf.PI * WheelDiameterM);

    // ---------------- 对外可调参数（混音响度与手感调优用） ----------------

    [Header("驱动源")]
    [Tooltip("车辆控制器。留空则自动在父物体上查找 RiderController；也可完全由外部脚本调用 SetSpeedAndLoad 驱动。")]
    public RiderController rider;

    [Header("响度")]
    [Tooltip("总音量倍率。验收 2.6 要求整体 −16±1 LUFS，需要在 M0 真机上实测后回写，这里先给 1.0。")]
    [Range(0f, 2f)]
    public float volumeGain = 1f;

    [Tooltip("静止时是否彻底静音。1 km/h 以下按 smoothstep 淡出是离线脚本的默认行为。")]
    public bool silentWhenIdle = true;

    // ---------------- 音频线程状态 ----------------

    private AudioSource _source;
    private int _sampleRate = 44100;

    // 主线程写、音频线程读：float 的 32 位读写在 .NET 上是原子的，这里用 volatile 保证可见性。
    private volatile float _targetSpeedKmh;
    private volatile float _targetLoad;
    private volatile float _gain = 1f;

    private double _curV;
    private double _curL;
    private double _dv;
    private double _dl;
    private int _blockPos = int.MaxValue;

    private double _phiE;
    private double _phiG;
    private double _tick;
    private double _lp1;
    private double _lp2;
    private double _hp;
    private double _jit;

    private System.Random _rng;

    // 胎噪滤波器系数：离线脚本按 44.1 kHz 定的 0.11 / 0.017，设备采样率不同时要折算，否则截止频率会偏。
    private double _lpCoef = 0.11;
    private double _hpCoef = 0.017;

    // ---------------- 只读诊断（验收 2.6 的相关系数检查、HUD 显示都从这里取） ----------------

    /// <summary>当前输入合成的车速，km/h。</summary>
    public float CurrentSpeedKmh
    {
        get { return _targetSpeedKmh; }
    }

    /// <summary>当前负载，0–1。</summary>
    public float CurrentLoad
    {
        get { return _targetLoad; }
    }

    /// <summary>当前啸叫主频，Hz。理论值 = 30.5047 × 车速。</summary>
    public float CurrentWhineHz
    {
        get { return KWhine * Mathf.Abs(_targetSpeedKmh); }
    }

    /// <summary>当前是否在发声（1 km/h 以下视为静止无声）。</summary>
    public bool IsAudible
    {
        get { return !silentWhenIdle || Mathf.Abs(_targetSpeedKmh) >= 1f; }
    }

    private void Awake()
    {
        _source = GetComponent<AudioSource>();
        if (rider == null) rider = GetComponentInParent<RiderController>();

        _rng = new System.Random(NoiseSeed);
        _sampleRate = AudioSettings.outputSampleRate;
        if (_sampleRate <= 0) _sampleRate = 44100;
        RecalcFilterCoef();

        // 音频回调只有在 AudioSource 播放时才触发。这里挂一个纯静音短片做"载体"，
        // 实际输出全部由 OnAudioFilterRead 覆盖，不是循环播放采样。
        if (_source != null)
        {
            int len = Mathf.Max(1024, _sampleRate);
            AudioClip silence = AudioClip.Create("M0MotorCarrier", len, 1, _sampleRate, false);
            silence.SetData(new float[len], 0);
            _source.clip = silence;
            _source.loop = true;
            _source.playOnAwake = false;
            // M0 只有一个发声主体（主角），用 2D 声源；3D 衰减与遮挡在 M1 接混音时再做。
            _source.spatialBlend = 0f;
            _source.volume = 1f;
            _source.mute = false;
        }
    }

    private void OnEnable()
    {
        if (_source != null && _source.clip != null && !_source.isPlaying) _source.Play();
    }

    private void OnDisable()
    {
        if (_source != null && _source.isPlaying) _source.Stop();
    }

    private void Update()
    {
        _gain = volumeGain;
        if (rider != null)
        {
            _targetSpeedKmh = rider.SpeedKmh;
            _targetLoad = rider.DriveLoad01;
        }
    }

    /// <summary>
    /// 外部直接驱动（自动化验收脚本、AI 车辆、无 RiderController 的纯音频验证场景都用这个）。
    /// </summary>
    /// <param name="speedKmh">车速，km/h。</param>
    /// <param name="load01">负载，0–1；滑行给 0，满油门给 1。</param>
    public void SetSpeedAndLoad(float speedKmh, float load01)
    {
        _targetSpeedKmh = speedKmh;
        _targetLoad = Mathf.Clamp01(load01);
    }

    private void RecalcFilterCoef()
    {
        if (_sampleRate == 44100) return;
        // 一阶低通按"同一截止频率"折算：1−(1−a)^(44100/SR)。
        double ratio = 44100.0 / _sampleRate;
        _lpCoef = 1.0 - Math.Pow(1.0 - 0.11, ratio);
        _hpCoef = 1.0 - Math.Pow(1.0 - 0.017, ratio);
    }

    // OnAudioFilterRead 在音频线程执行，不能碰任何 UnityEngine API（Mathf 除外的手写常量这里一律用 double 常量）。
    private void OnAudioFilterRead(float[] data, int channels)
    {
        if (data == null || data.Length == 0 || channels <= 0) return;

        int frames = data.Length / channels;
        const int block = 32;
        double kE = KElectrical;
        double kG = KGear;
        double sr = _sampleRate;
        double gain = _gain;

        for (int i = 0; i < frames; i++)
        {
            // 块首重新取目标并均分增量，块内线性推进：与离线脚本逐块线性斜坡一致。
            if (_blockPos >= block)
            {
                _blockPos = 0;
                double tv = _targetSpeedKmh;
                double tl = _targetLoad;
                _dv = (tv - _curV) / block;
                _dl = (tl - _curL) / block;
            }

            double v = _curV;
            double load = _curL;

            // 1 km/h 以下 smoothstep 淡出：静止时电机无声。
            double g = silentWhenIdle ? Smooth01(v) : 1.0;

            // 音高微抖：慢随机游走，约 ±0.4%，离线脚本用同一递推式与同一随机源。
            _jit = _jit * 0.9995 + 4.4e-5 * (_rng.NextDouble() - 0.5);

            _phiE += TwoPi * kE * v * (1.0 + _jit) / sr;
            if (_phiE >= PhaseWrap) _phiE -= PhaseWrap;

            double amp = g * (0.12 + 0.88 * load);
            // 负载越高，2 次谐波处的幅度调制越强，听感更"闷中带噪"。
            double am = 1.0 - (0.10 + 0.18 * load) * (0.5 + 0.5 * Math.Sin(2.0 * _phiE));

            double motor = amp * (
                0.55 * am * Math.Sin(6.0 * _phiE)                                  // 啸叫主频 6f_e
                + (0.10 + 0.25 * load) * Math.Sin(12.0 * _phiE + 0.7)              // 负载 → 音色亮度
                + (0.03 + 0.10 * load) * Math.Sin(18.0 * _phiE + 1.9)              // 负载 → 更高次亮度
                + 0.10 * Math.Sin(_phiE)                                           // 电气基频
                + 0.12 * Math.Sin(2.0 * _phiE + 0.4)                               // 低次谐波
                + 0.10 * Math.Sin(4.0 * _phiE + 1.1));

            // 齿轮啮合：每转一圈给一个脉冲包络，产生细碎的机械感。
            _phiG += TwoPi * kG * v / sr;
            if (_phiG >= TwoPi)
            {
                _phiG -= TwoPi;
                _tick = 1.0;
            }

            _tick *= 0.985;
            double gear = 0.07 * g * _tick * (_rng.NextDouble() * 2.0 - 1.0);

            // 胎噪：两级低通差出带通噪声，随速度按 ^1.6 增长。
            double w = _rng.NextDouble() * 2.0 - 1.0;
            _lp1 += _lpCoef * (w - _lp1);
            _lp2 += _lpCoef * (_lp1 - _lp2);
            _hp += _hpCoef * (_lp2 - _hp);
            double tire = 0.35 * Math.Pow(Math.Max(0.0, v) / MaxSpeedKmh, 1.6) * (_lp2 - _hp);

            double s = MasterGain * (motor + gear + tire) * gain;
            if (s > 1.0) s = 1.0;
            else if (s < -1.0) s = -1.0;
            float sample = (float)s;

            int baseIndex = i * channels;
            for (int c = 0; c < channels; c++) data[baseIndex + c] = sample;

            _curV += _dv;
            _curL += _dl;
            _blockPos++;
        }
    }

    private static double Smooth01(double x)
    {
        if (x <= 0.0) return 0.0;
        if (x >= 1.0) return 1.0;
        return x * x * (3.0 - 2.0 * x);
    }
}
