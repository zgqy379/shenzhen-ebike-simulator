using System;
using UnityEngine;

/// <summary>
/// 电机声实时合成（M0 必做项，需求 10.2 / 13.7；验收标准 2.6）。
///
/// 核心口径（与 音频/电机声/analysis.json 的实测结论一致）：
///   1. 啸叫主频 = 30.5047 Hz × 车速(km/h)，即 f_w = 6 × f_e，f_e = 极对数 × 轮速。
///      拟合斜率、皮尔逊 r 见 analysis.json（阈值 r ≥ 0.9）；音高只跟速度走，与负载无关。
///   2. 负载只改音色与响度，不改音高：负载越高，高次谐波（12/18 次）权重上升、响度上升。
///   3. 逐采样合成，不是循环录音。相位连续累加，速度突变也不会爆音。
///
/// 2026-12-16 听感返工（第 2 轮，对应 motor_params.json 同日改动）：
///   - 谐波按轮毂电机实测电磁阶次族（2/6/12/18 次为主）稀疏重排，去掉 1/3/4/5/7 连续堆叠；
///   - 新增电机底噪（跟随负载的带通"毛边"）与幅值微抖；胎噪改成 80–400 Hz 低频路噪打底；
///   - 听感目标：低频路噪/风噪打底 + 加速"嗡嗡" + 轻啸叫，而不是 763 Hz 纯音蜂鸣器。
///
/// 2026-12-19 听感返工（第 3 轮 / P5.1，对应 motor_params.json 同日改动）：
///   - 用户反馈"太吵"：原版 25 km/h 匀速 −17.0 LUFS / 峰值 −3.9 dBFS，持续压过配乐与环境；
///   - 依据真实直驱轮毂电机基准（35–45 dB 近静音、风噪/胎噪随速度主导、音调性比响度更烦人）
///     主增益 0.52→0.32，6 次×0.30、2 次×0.12，12/18 次与电机底噪/胎噪/风噪收敛；
///   - 目标：25 km/h 匀速约 −25.5 LUFS、峰值 ≤ −12 dBFS；6 次啸叫仍为最强谱峰，r≥0.9999。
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
    public const double MasterGain = 0.32;
    /// <summary>离线脚本的随机种子，保证噪声序列与 wav 样例同源。</summary>
    public const int NoiseSeed = 20261213;

    // ---- 负载映射（motor_params.json「负载映射」） ----
    public const double AmpBase = 0.10;
    public const double AmpLoad = 0.90;
    public const double AmBase = 0.0;      // 2026-12-16 返工：调幅关掉（原 0.1 / 0.18）
    public const double AmLoad = 0.0;

    // ---- 齿轮啮合（「齿轮啮合」；返工后权重 0，轮毂电机直驱无减速齿噪声） ----
    public const double GearAmp = 0.0;
    public const double GearDecay = 0.985;

    // ---- 胎噪 / 风噪 / 电机底噪（「胎噪」「风噪」「电机底噪」） ----
    public const double TireAmp = 1.2;
    public const double TireSpeedExp = 1.3;
    public const double TireLp = 0.06;
    public const double TireHp = 0.004;
    public const double WindAmp = 0.35;
    public const double WindSpeedExp = 2.0;
    public const double WindLp = 0.16;
    public const double WindHp = 0.02;
    public const double MotorNoiseAmp = 0.22;
    public const double MotorNoiseLp = 0.10;
    public const double MotorNoiseHp = 0.02;
    public const double WobFeedback = 0.998;
    public const double WobStep = 0.0015;

    /// <summary>谐波表（阶次、基础权重、负载权重、相位偏移、是否带调幅），与 motor_params.json「谐波」逐项一致。</summary>
    private struct Harmonic
    {
        public readonly double Order, Weight, LoadWeight, Phase;
        public readonly bool UseAm;
        public Harmonic(double order, double weight, double loadWeight, double phase, bool useAm)
        { Order = order; Weight = weight; LoadWeight = loadWeight; Phase = phase; UseAm = useAm; }
    }

    private static readonly Harmonic[] Harmonics =
    {
        new Harmonic(1,  0.03,  0.02, 0.0, false),
        new Harmonic(2,  0.12,  0.08, 0.4, false),
        new Harmonic(4,  0.04,  0.04, 2.0, false),
        new Harmonic(6,  0.30,  0.03, 0.0, false),
        new Harmonic(12, 0.015, 0.012, 0.7, false),
        new Harmonic(18, 0.004, 0.004, 1.9, false),
    };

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
    private double _wlp1;
    private double _wlp2;
    private double _whp;
    private double _nlp1;
    private double _nlp2;
    private double _nhp;
    private double _jit;
    private double _wob;

    private System.Random _rng;

    // 胎噪/风噪滤波器系数：离线脚本按 44.1 kHz 定的递推系数，设备采样率不同时要折算，否则截止频率会偏。
    private double _lpCoef = TireLp;
    private double _hpCoef = TireHp;
    private double _windLpCoef = WindLp;
    private double _windHpCoef = WindHp;
    private double _motorNoiseLpCoef = MotorNoiseLp;
    private double _motorNoiseHpCoef = MotorNoiseHp;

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
        _lpCoef = 1.0 - Math.Pow(1.0 - TireLp, ratio);
        _hpCoef = 1.0 - Math.Pow(1.0 - TireHp, ratio);
        _windLpCoef = 1.0 - Math.Pow(1.0 - WindLp, ratio);
        _windHpCoef = 1.0 - Math.Pow(1.0 - WindHp, ratio);
        _motorNoiseLpCoef = 1.0 - Math.Pow(1.0 - MotorNoiseLp, ratio);
        _motorNoiseHpCoef = 1.0 - Math.Pow(1.0 - MotorNoiseHp, ratio);
    }

    /// <summary>包内自动化音频探针只读 PCM 钩子（默认 null，零额外开销；不修改任何合成参数与随机状态）。参数为交错样本与声道数。</summary>
    public static System.Action<float[], int> ProbePcmTap;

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
            // 幅值微抖：与离线脚本同顺序消耗随机数（紧跟音高微抖之后）。
            _wob = _wob * WobFeedback + WobStep * (_rng.NextDouble() - 0.5);

            _phiE += TwoPi * kE * v * (1.0 + _jit) / sr;
            if (_phiE >= PhaseWrap) _phiE -= PhaseWrap;

            double amp = g * (AmpBase + AmpLoad * load);
            // 负载越高，2 次谐波处的幅度调制越强；2026-12-16 返工后系数为 0（保留公式位）。
            double am = 1.0 - (AmBase + AmLoad * load) * (0.5 + 0.5 * Math.Sin(2.0 * _phiE));

            double motorSum = 0.0;
            for (int h = 0; h < Harmonics.Length; h++)
            {
                double order = Harmonics[h].Order;
                if (Harmonics[h].UseAm)
                    motorSum += Harmonics[h].Weight * am * Math.Sin(order * _phiE + Harmonics[h].Phase);
                else
                    motorSum += (Harmonics[h].Weight + Harmonics[h].LoadWeight * load) * Math.Sin(order * _phiE + Harmonics[h].Phase);
            }
            double motor = amp * (1.0 + _wob) * motorSum;

            // 齿轮啮合：每转一圈给一个脉冲包络（返工后权重 0，随机数照常消耗以与离线脚本同源）。
            _phiG += TwoPi * kG * v / sr;
            if (_phiG >= TwoPi)
            {
                _phiG -= TwoPi;
                _tick = 1.0;
            }

            _tick *= GearDecay;
            double gear = GearAmp * g * _tick * (_rng.NextDouble() * 2.0 - 1.0);

            // 胎噪：两级低通差出带通噪声，随速度按 ^1.5 增长。
            double w = _rng.NextDouble() * 2.0 - 1.0;
            _lp1 += _lpCoef * (w - _lp1);
            _lp2 += _lpCoef * (_lp1 - _lp2);
            _hp += _hpCoef * (_lp2 - _hp);
            double tire = TireAmp * Math.Pow(Math.Max(0.0, v) / MaxSpeedKmh, TireSpeedExp) * (_lp2 - _hp);

            // 风噪：更宽的带通噪声，随速度平方增长（25 km/h 下是一层"嘶——"的轻风噪）。
            double ww = _rng.NextDouble() * 2.0 - 1.0;
            _wlp1 += _windLpCoef * (ww - _wlp1);
            _wlp2 += _windLpCoef * (_wlp1 - _wlp2);
            _whp += _windHpCoef * (_wlp2 - _whp);
            double wind = WindAmp * Math.Pow(Math.Max(0.0, v) / MaxSpeedKmh, WindSpeedExp) * (_wlp2 - _whp);

            // 电机底噪：贴着负载的带通"毛边"，随机数顺序与离线脚本一致（wind 之后）。
            double wm = _rng.NextDouble() * 2.0 - 1.0;
            _nlp1 += _motorNoiseLpCoef * (wm - _nlp1);
            _nlp2 += _motorNoiseLpCoef * (_nlp1 - _nlp2);
            _nhp += _motorNoiseHpCoef * (_nlp2 - _nhp);
            double motorNoise = MotorNoiseAmp * amp * (_nlp2 - _nhp);

            double s = MasterGain * (motor + motorNoise + gear + tire + wind) * gain;
            if (s > 1.0) s = 1.0;
            else if (s < -1.0) s = -1.0;
            float sample = (float)s;

            int baseIndex = i * channels;
            for (int c = 0; c < channels; c++) data[baseIndex + c] = sample;

            _curV += _dv;
            _curL += _dl;
            _blockPos++;
        }

        System.Action<float[], int> pcmTap = ProbePcmTap;
        if (pcmTap != null) pcmTap(data, channels);
    }

    private static double Smooth01(double x)
    {
        if (x <= 0.0) return 0.0;
        if (x >= 1.0) return 1.0;
        return x * x * (3.0 - 2.0 * x);
    }
}
