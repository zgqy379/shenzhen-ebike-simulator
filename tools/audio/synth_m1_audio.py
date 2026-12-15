#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
M1 五层音频离线合成（深圳电鸡模拟器）

范围：规划/M1-内容型垂直切片-设计方案.md §4.3 五层（底噪 / 环境 / 载具 / 事件 / 基础配乐）
     + 深圳电鸡模拟器-需求文档.md 10.1 声音分层、10.2 关键声音清单、10.5 混音与移动端限制。

零预算：全部程序化合成，无下载素材、无付费音源、无 TTS。
电机声不重写：直接复用 音频/电机声/motor_synth.py 的 synthesize()（唯一权威逐采样核心，
    与 C# MotorSound.cs 同口径）；共享参数集中在 音频/电机声/motor_params.json（单一事实源），
    三处一致性由 tools/audio/verify_motor_parity.py 机器校验（2026-12-14 收敛）。

用法
    python tools/audio/synth_m1_audio.py                 # 合成全部 + 实测 + 写元数据
    python tools/audio/synth_m1_audio.py --only ambience # 只重跑某一层
    python tools/audio/synth_m1_audio.py --measure-only  # 不重新合成，只对现有文件重新实测

依赖
    numpy          合成
    ffmpeg/ffprobe 实测 LUFS（ebur128）；缺失时脚本报错，不给假数据

输出
    音频/M1五层/01_底噪|02_环境|03_载具|04_事件|05_配乐|06_混音参考/*.wav
    音频/M1五层/manifest.json      每个文件的规格、实测响度、合成参数、许可
    音频/M1五层/响度实测.csv       汇总表
    音频/M1五层/测量/ebur128_*.txt 每个文件的 ffmpeg ebur128 原始输出（留档）
"""

import argparse
import csv
import json
import math
import os
import re
import shutil
import subprocess
import sys
import time

import numpy as np

# 电机声权威实现（音频/电机声/motor_synth.py，参数同源 motor_params.json）
_MOTOR_DIR = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', '音频', '电机声'))
if _MOTOR_DIR not in sys.path:
    sys.path.insert(0, _MOTOR_DIR)
import motor_synth as _ms

# ---------------------------------------------------------------- 基本常量

SR = 44100                 # 需求 10.5：采样率 44.1 kHz（高档 48 kHz 后续统一转码时再处理）
BIT_DEPTH = 16
TWO_PI = 2.0 * math.pi

# 电机声物理口径：直接取 音频/电机声/motor_synth.py（参数同源 motor_params.json，勿在此复制）
WHEEL_DIAMETER_M = _ms.WHEEL_DIAMETER_M
POLE_PAIRS = _ms.POLE_PAIRS
K_E = _ms.K_E        # 电气频率 Hz 每 km/h ≈ 5.0841
K_W = _ms.K_W        # 啸叫主频 Hz 每 km/h ≈ 30.5047
K_G = _ms.K_G        # 齿轮啮合 Hz 每 km/h ≈ 5.9683

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))

OUT_ROOT = os.path.join(ROOT, '音频', 'M1五层')
MEASURE_DIR = os.path.join(OUT_ROOT, '测量')
MOTOR_REF = os.path.join(ROOT, '音频', '电机声', 'ride_40s.wav')   # 只读引用，不覆盖

# 总线响度口径（需求 10.5：整体 −16 LUFS；通道分档 32/16/8）
# 分层目标是「引擎里各层总线 0 dB（unity）时的实测响度」：
#   四个常驻层（底噪 −32 / 环境 −26 / 载具 −20 / 配乐 −22.5）能量相加 ≈ −16 LUFS，
#   事件层是瞬时的，允许短暂超出（需求 10.5「事件音效可短暂超出」）。
LAYER_TARGET_LUFS = {
    '底噪': -33.0,
    '环境': -26.0,
    '载具': -20.0,
    '事件': -16.0,
    '配乐': -21.0,
}
# 每层的判定口径：循环/持续类用整体响度 I，短瞬时事件用瞬时最大值 M；
# 峰值上限：事件层允许更接近满刻度（需求 10.5「事件音效可短暂超出」）。
LAYER_METRIC = {'底噪': 'i', '环境': 'i', '载具': 'i', '事件': 'm', '配乐': 'i'}
LAYER_PEAK_CEILING = {'底噪': -1.0, '环境': -1.0, '载具': -1.0, '事件': -0.5, '配乐': -1.0}
# 个别素材的判定口径覆盖：稀疏敲击类（链条）用整体 I 会低估，用瞬时 M 更合理
ASSET_METRIC = {'veh_chain_1p6s': 'm'}
MASTER_TARGET_LUFS = -16.0        # 混音总线（= 四层常驻层 unity 相加后的实测目标）
PEAK_CEILING_DBFS = -1.0          # 不削顶的安全上限
VOICE_BUDGET = {'高档': 32, '中档': 16, '低档': 8}   # 需求 10.5 同时发声通道

# 层 → 目录名
LAYER_DIR = {
    '底噪': '01_底噪',
    '环境': '02_环境',
    '载具': '03_载具',
    '事件': '04_事件',
    '配乐': '05_配乐',
    '混音参考': '06_混音参考',
}

# ---------------------------------------------------------------- 基础 DSP


def rng(seed):
    return np.random.default_rng(seed)


def n_samples(dur):
    return int(round(dur * SR))


def db(x):
    return 20.0 * math.log10(max(float(x), 1e-12))


def to_dbfs(x):
    return db(abs(x))


def shaped_noise(dur, lo, hi, tilt=0.0, seed=0, n_fft=None):
    """频域整形白噪声：带通 [lo,hi]，tilt 为谱斜率（dB/oct，+ 为高频更强）。"""
    r = rng(seed)
    n = n_samples(dur)
    n_fft = n_fft or (1 << int(math.ceil(math.log2(max(n, 16)))))
    spec = r.normal(0.0, 1.0, n_fft // 2 + 1) + 1j * r.normal(0.0, 1.0, n_fft // 2 + 1)
    freqs = np.fft.rfftfreq(n_fft, 1.0 / SR)
    mag = np.zeros_like(freqs)
    inband = (freqs >= lo) & (freqs <= hi)
    mag[inband] = 1.0
    # 边缘用半余弦过渡，避免硬边听感
    for edge, width in ((lo, max(lo * 0.6, 20.0)), (hi, max(hi * 0.35, 40.0))):
        sel = (freqs > edge - width) & (freqs < edge + width) & (freqs > 0)
        mag[sel] *= 0.5 + 0.5 * np.cos(np.pi * (freqs[sel] - edge) / width)
    if tilt:
        mid = math.sqrt(lo * hi)
        mag *= np.power(np.maximum(freqs, 1.0) / mid, tilt / 6.0)
    spec *= mag
    sig = np.fft.irfft(spec, n_fft)[:n]
    peak = np.max(np.abs(sig))
    return sig / peak if peak > 0 else sig


def lowpass(x, fc):
    """一阶低通（numpy 递推，够用且便宜）。"""
    a = math.exp(-TWO_PI * fc / SR)
    out = np.empty_like(x)
    y = 0.0
    for i in range(x.size):
        y = a * y + (1.0 - a) * x[i]
        out[i] = y
    return out


def highpass(x, fc):
    return x - lowpass(x, fc)


def band_filter(x, lo, hi):
    """FFT 带通（零相位），保留 lo–hi Hz。"""
    n = x.size
    nfft = 1 << int(math.ceil(math.log2(max(n, 16))))
    spec = np.fft.rfft(x, nfft)
    freqs = np.fft.rfftfreq(nfft, 1.0 / SR)
    spec[(freqs < lo) | (freqs > hi)] = 0.0
    return np.fft.irfft(spec, nfft)[:n]


def env_exp(dur, tau, attack=0.005):
    t = np.arange(n_samples(dur)) / SR
    e = np.exp(-t / max(tau, 1e-4))
    a = min(int(attack * SR), e.size)
    if a > 1:
        e[:a] *= np.linspace(0.0, 1.0, a)
    return e


def env_bell(dur, peak=0.35):
    """中间凸的钟形包络。"""
    t = np.arange(n_samples(dur)) / SR
    return np.sin(np.pi * np.clip(t / dur, 0.0, 1.0)) ** 2 * peak


def sweep(dur, f0, f1, kind='sin', curve=1.0):
    """线性（或幂律）扫频。"""
    t = np.arange(n_samples(dur)) / SR
    tt = t ** curve
    phase = TWO_PI * (f0 * t + (f1 - f0) * tt / max(dur, 1e-6))
    if kind == 'sin':
        return np.sin(phase)
    if kind == 'sq':
        return np.sign(np.sin(phase))
    if kind == 'tri':
        return 2.0 / math.pi * np.arcsin(np.sin(phase))
    raise ValueError(kind)


def tone(dur, freq, amp=0.5, decay=None, kind='sin', detune=0.0):
    t = np.arange(n_samples(dur)) / SR
    x = np.sin(TWO_PI * freq * t)
    if detune:
        x += np.sin(TWO_PI * freq * (1.0 + detune) * t)
        x *= 0.5
    e = env_exp(dur, decay if decay else dur * 0.35) if decay else np.ones_like(t)
    return amp * x * e


def convolve_reverb(x, dur=1.2, decay=3.0, seed=7, mix=0.25):
    """合成脉冲响应做卷积混响（指数衰减噪声）。

    IR 归一化（2026-12-14 修）：原先噪声尾巴未归一，卷积增益实测约 +38 dB，
    湿声把干声完全淹没——素材听起来只剩一片混响噪声。改成噪声尾巴单位能量
    （sqrt(Σh²)=1）后，湿干电平比由 mix 参数控制。
    """
    r = rng(seed)
    n_ir = n_samples(dur)
    tail = r.normal(0.0, 1.0, n_ir) * np.exp(-np.arange(n_ir) / SR * decay)
    tail /= np.sqrt(np.sum(tail ** 2))
    ir = tail.copy()
    ir[0] = 1.0                                    # 直达声
    n = x.size + n_ir
    y = np.fft.irfft(np.fft.rfft(x, n) * np.fft.rfft(ir, n), n)[:x.size]
    return (1.0 - mix) * x + mix * y


def motor_sound(dur, speed_fn, load_fn, seed=_ms.NOISE_SEED):
    """电机声：复用 音频/电机声/motor_synth.py 的 synthesize()（唯一权威逐采样核心）。

    speed_fn(t)->km/h, load_fn(t)->0..1，t 为秒（标量即可）。
    口径、参数与随机源统一由 motor_params.json 管理，见 tools/audio/verify_motor_parity.py。
    """
    def profile(t):
        return float(speed_fn(t)), float(load_fn(t))

    return np.asarray(_ms.synthesize(profile, dur, seed), dtype=np.float64)


LOOP_FADE = 1.0   # 循环素材交叉淡入淡出长度（秒）


def fade_loop(x, fade_dur=LOOP_FADE):
    """无缝循环：x 长度为 成品时长 + fade_dur，返回成品时长。

    做法：把 x[N:]（正好接在成品末尾之后的续写）交叉淡入到成品头部，
    这样播放器从成品末尾回到开头时波形连续（out[0] 接的是 x[N]）。
    """
    f = n_samples(fade_dur)
    if f * 2 >= x.size:
        return x
    out = x[:-f].copy()
    w = np.linspace(0.0, 1.0, f)
    out[:f] = x[:f] * w + x[-f:] * (1.0 - w)
    return out


def stereo(mono, width=0.6, seed=3):
    """单声道 → 立体声：M 保持，S 略延迟且不相关。"""
    r = rng(seed)
    d = int(0.012 * SR)
    side = np.roll(mono, d) * 0.9 + 0.1 * r.normal(0.0, 1.0, mono.size)
    side = highpass(side, 200.0)
    return np.stack([mono + side * width, mono - side * width], axis=1)


# ---------------------------------------------------------------- 文件读写


def write_wav(path, data):
    """data: (n,) 单声道 或 (n,2) 立体声，float -1..1 → 16-bit PCM WAV。"""
    os.makedirs(os.path.dirname(path), exist_ok=True)
    if data.ndim == 1:
        data = data[:, None]
    pcm = np.clip(data, -1.0, 1.0)
    pcm = (pcm * 32767.0).astype('<i2')
    # 偶发 Errno 22（Windows 上偶发的文件占用/句柄问题），重试几次
    last = None
    for attempt in range(5):
        try:
            with open(path, 'wb') as f:
                import wave
                with wave.open(f, 'wb') as w:
                    w.setnchannels(pcm.shape[1])
                    w.setsampwidth(BIT_DEPTH // 8)
                    w.setframerate(SR)
                    w.writeframes(pcm.tobytes())
            return
        except OSError as exc:
            last = exc
            time.sleep(0.2 * (attempt + 1))
    raise last


def read_wav(path):
    import wave
    with wave.open(path, 'rb') as w:
        ch = w.getnchannels()
        sw = w.getsampwidth()
        sr = w.getframerate()
        raw = w.readframes(w.getnframes())
    dt = {1: np.uint8, 2: np.int16, 4: np.int32}[sw]
    x = np.frombuffer(raw, dtype=dt).astype(np.float64)
    if sw == 2:
        x /= 32768.0
    elif sw == 1:
        x = (x - 128.0) / 128.0
    else:
        x /= 2147483648.0
    if ch > 1:
        x = x.reshape(-1, ch)
    return x, sr, ch, sw


# ---------------------------------------------------------------- 实测


def have_ffmpeg():
    return shutil.which('ffmpeg') is not None and shutil.which('ffprobe') is not None


def _ffprobe_momentary(path):
    """用 ffprobe 读 ebur128 逐帧元数据，取瞬时(M)响度最大值。

    本机 ffmpeg 9.0.2 的 ebur128 不打印 framelog，只能走 ffprobe 的 lavfi 元数据。
    两个坑：
      1) lavfi 的 amovie 解析不了 Windows 绝对路径里的盘符冒号（会截成 'E'），
         所以用相对仓库根目录的路径并以 cwd 指定工作目录（实测：绝对路径 rc=1，相对路径 rc=0）；
      2) csv 输出是「时间戳,响度」两列，只取响度那一列。踩过：把时间戳一起取 max，
         得到 29.9（秒）这种值，被当成 LUFS 后一路加增益把文件削成静音。
    """
    res = {'m_max': None}
    rel = os.path.relpath(os.path.abspath(path), ROOT).replace('\\', '/')
    cmd = ['ffprobe', '-v', 'error', '-f', 'lavfi',
           '-i', 'amovie=%s,ebur128=metadata=1' % rel,
           '-show_entries', 'frame_tags=lavfi.r128.M', '-of', 'json']
    try:
        proc = subprocess.run(cmd, capture_output=True, text=True, encoding='utf-8',
                              errors='replace', cwd=ROOT)
    except OSError:
        return res
    try:
        data = json.loads(proc.stdout or '{}')
    except ValueError:
        return res
    vals = []
    for fr in data.get('frames', []):
        raw = (fr.get('tags') or {}).get('lavfi.r128.M')
        if raw is None:
            continue
        try:
            v = float(raw)
        except ValueError:
            continue
        # 只保留合理范围内的响度：-120.691 是初始静音占位，-163 之类是 ebur128 的
        # 静音帧下限值，都不是真实瞬时响度。
        if -70.0 <= v <= 20.0:
            vals.append(v)
    if vals:
        res['m_max'] = max(vals)
    return res


def measure_loudness(path, log_path=None):
    """ffmpeg ebur128 实测。

    返回：I（整体 LUFS）、M max（最大瞬时 LUFS）、LRA、True Peak。
    M 由 ffprobe 逐帧元数据取最大值；短瞬时音效按 M 判定比按 I 更贴近听感。
    """
    cmd = ['ffmpeg', '-hide_banner', '-nostats', '-i', path,
           '-filter_complex', 'ebur128=peak=true', '-f', 'null', '-']
    proc = subprocess.run(cmd, capture_output=True, text=True, encoding='utf-8', errors='replace')
    out = proc.stderr
    if log_path:
        os.makedirs(os.path.dirname(log_path), exist_ok=True)
        with open(log_path, 'w', encoding='utf-8', newline='\n') as f:
            f.write(out)
    res = {'lufs_i': None, 'lufs_m_max': None, 'lra': None,
           'peak_dbfs_ebur128': None, 'ebur128_ok': False}
    for line in out.splitlines():
        m = re.search(r'^\s*I:\s*(-?[\d.]+|-inf)\s*LUFS', line)
        if m:
            res['lufs_i'] = None if m.group(1) == '-inf' else float(m.group(1))
        m = re.search(r'^\s*LRA:\s*(-?[\d.]+)\s*LU', line)
        if m:
            res['lra'] = float(m.group(1))
        m = re.search(r'^\s*Peak:\s*(-?[\d.]+|-inf)\s*dBFS', line)
        if m:
            res['peak_dbfs_ebur128'] = None if m.group(1) == '-inf' else float(m.group(1))
    res['ebur128_ok'] = res['lufs_i'] is not None
    mm = _ffprobe_momentary(path)
    res['lufs_m_max'] = mm['m_max']
    return res


def soft_limit(x, ceiling_dbfs, knee=0.7):
    """软限幅：拐点以下严格线性，拐点以上才压。

    原实现是整条曲线都过 tanh(x/ceiling)，即使信号远低于上限也会被压低约 0.5 dB/次
    （峰值 0.47 → 0.437）。归一循环每轮都调用它，等于每轮自损电平，6 轮迭代常常
    收敛不到目标（R01 卡在 −16.49）。现在拐点以下原样通过，只在接近上限时压缩。
    """
    c = 10.0 ** (ceiling_dbfs / 20.0)
    k = c * knee
    a = np.abs(x)
    over = a > k
    y = x.copy()
    if np.any(over):
        y[over] = np.sign(x[over]) * (k + (c - k) * np.tanh((a[over] - k) / (c - k)))
    return y


def measure_rms_peak(path):
    x, sr, ch, sw = read_wav(path)
    frames = x.shape[0] if x.ndim > 1 else x.size
    flat = x.reshape(-1)
    peak = float(np.max(np.abs(flat))) if flat.size else 0.0
    rms = float(np.sqrt(np.mean(flat ** 2))) if flat.size else 0.0
    return {'sample_rate': sr, 'bit_depth': sw * 8, 'channels': (1 if x.ndim == 1 else x.shape[1]),
            'duration_s': round(frames / sr, 3),
            'peak_dbfs': round(to_dbfs(peak), 2), 'rms_dbfs': round(db(rms), 2),
            'rms_linear': rms, 'peak_linear': peak}


def normalize_to_lufs(path, target_lufs, max_iter=6, peak_ceiling_dbfs=None, metric='i', log_path=None):
    """按实测响度反推增益，迭代到目标，并守住峰值上限。

    三个要点，都是踩出来的：
      1) 每次迭代只施加「本轮的增量增益」。若把累计增益反复乘到已处理过的文件上，
         增益会被平方，实测会把总线压到目标以下（踩过：−19.0 LUFS 而不是 −16.0）。
      2) 单轮增益可以很大（首轮从原始合成电平到目标可能差 −15 dB，这是正常的），
         所以不能拿「偏差大小」当异常判据；要判的是**测量值本身是否可信**：
         LUFS 落在 [−70, +6] 之外就是测量坏了，必须中止而不是继续加增益。
      3) 每次写回后检查 RMS 没被压成静音（踩过：把时间戳当成响度，一路加到 −129 dB，
         文件全零）。任何一步发现异常就抛错，不留半坏的文件。

    metric='i' 用整体响度 I（持续/循环类），metric='m' 用瞬时最大值 M（短瞬时事件）。
    """
    ceiling = PEAK_CEILING_DBFS if peak_ceiling_dbfs is None else peak_ceiling_dbfs
    key = 'lufs_i' if metric == 'i' else 'lufs_m_max'
    total_gain_db = 0.0
    info = {}
    for i in range(max_iter):
        info = measure_loudness(path, log_path if i == max_iter - 1 else None)
        cur = info.get(key)
        if cur is None:
            cur = info.get('lufs_i') if info.get('lufs_i') is not None else info.get('lufs_m_max')
        if cur is None:
            raise RuntimeError('%s：拿不到任何响度实测值，中止归一' % os.path.basename(path))
        if not (-70.0 <= cur <= 6.0):
            raise RuntimeError('%s 的响度实测值异常（%s=%.2f，不在 [−70, +6] 内），'
                               '已中止归一以免损坏文件' % (os.path.basename(path), key, cur))
        delta = target_lufs - cur
        if abs(delta) <= 0.25:
            break
        x, sr, ch, sw = read_wav(path)
        x = x * (10.0 ** (delta / 20.0))          # 只施加增量
        x = soft_limit(x, ceiling)
        rms = float(np.sqrt(np.mean(x ** 2)))
        if rms <= 0.0 or db(rms) < -80.0:
            raise RuntimeError('%s：施加 %+.2f dB 后 RMS 降到 %.1f dBFS（疑似静音），中止归一'
                               % (os.path.basename(path), delta, db(rms)))
        write_wav(path, x)
        total_gain_db += delta
    # 收尾再测一次，留档。
    # 测量有帧边界抖动（同一文件两次 ffprobe 可能差 ±0.3 dB），偏差 >0.2 LU 时补一次增量，
    # 否则清单里记的值可能落到校验容差 0.5 LU 之外（踩过：R01 记成 −16.56，目标 −16.0）。
    info = measure_loudness(path, log_path)
    cur = info.get(key)
    if cur is not None and abs(cur - target_lufs) > 0.2:
        delta = target_lufs - cur
        x, sr, ch, sw = read_wav(path)
        x = soft_limit(x * (10.0 ** (delta / 20.0)), ceiling)
        write_wav(path, x)
        total_gain_db += delta
        info = measure_loudness(path, log_path)
    return info, round(total_gain_db, 2)


# ---------------------------------------------------------------- 素材定义

ASSETS = []


def asset(asset_id, layer, filename, dur, channels, builder, params, note=''):
    ASSETS.append({
        'id': asset_id, 'layer': layer, 'filename': filename, 'duration_s': dur,
        'channels': channels, 'builder': builder, 'params': params, 'note': note,
    })


# ---- 底噪层

def build_bed_city_low():
    """城市低频底噪：低频轰鸣 + 远处车流带通噪声 + 偶发远喇叭。"""
    dur = 30.0
    gen = dur + LOOP_FADE
    rumble = shaped_noise(gen, 35.0, 160.0, tilt=-3.0, seed=101)
    rumble = lowpass(rumble, 120.0) * 0.9
    traffic = shaped_noise(gen, 180.0, 900.0, tilt=-1.5, seed=102) * 0.35
    # 缓慢起伏
    t = np.arange(n_samples(gen)) / SR
    lfo = 0.75 + 0.25 * np.sin(TWO_PI * t / 11.0) * np.sin(TWO_PI * t / 4.3)
    x = (rumble * lfo + traffic * lfo) * 0.55
    # 远喇叭（3 次，衰减）
    for i, (t0, f0) in enumerate([(4.5, 320.0), (16.2, 285.0), (25.0, 350.0)]):
        d = 0.9
        seg = tone(d, f0, amp=0.09, decay=0.35) * env_exp(d, 0.3, attack=0.08)
        start = n_samples(t0)
        x[start:start + seg.size] += seg
    x = fade_loop(x, LOOP_FADE)
    return stereo(x, 0.5, seed=11)


def build_bed_distant_traffic():
    """远处车流底噪：宽带车流 + 更慢的涌动。"""
    dur = 30.0
    gen = dur + LOOP_FADE
    body = shaped_noise(gen, 120.0, 1400.0, tilt=-2.5, seed=103) * 0.5
    t = np.arange(n_samples(gen)) / SR
    surge = 0.6 + 0.4 * np.sin(TWO_PI * t / 17.0 + 1.1) * np.sin(TWO_PI * t / 6.7)
    x = body * surge * 0.5
    x = fade_loop(x, LOOP_FADE)
    return stereo(x, 0.45, seed=12)


def _cycle_env(t, period, on, phase=0.0, ramp=1.0):
    """压缩机启停包络：周期内前 on 秒运转、其余停机，边缘用余弦斜坡（避免阶跃咔哒）。"""
    tt = (t + phase) % period
    e = np.zeros_like(t)
    run = tt < on
    up = tt < ramp
    down = (tt >= on - ramp) & (tt < on)
    e[run] = 1.0
    e[up] = 0.5 - 0.5 * np.cos(np.pi * tt[up] / ramp)
    e[down] = 0.5 + 0.5 * np.cos(np.pi * (tt[down] - (on - ramp)) / ramp)
    return e


def build_bed_ac_outdoor_units():
    """空调外机群（需求 10.1 底噪层、10.2 S5）：多台外机低频嗡鸣叠加 + 压缩机启停间歇。"""
    dur = 30.0
    gen = dur + LOOP_FADE
    t = np.arange(n_samples(gen)) / SR
    x = np.zeros(n_samples(gen))
    # 三台外机：压缩机基频 / 风扇拍频 / 运转段 / 周期（整除 30 s，循环点状态一致）
    units = [
        # 基频Hz, 拍频Hz, 运转段s, 周期s, 相位s, 强度
        (98.0, 49.0, 7.0, 10.0, 0.0, 1.00),
        (121.0, 60.5, 10.0, 15.0, 4.0, 0.85),
        (147.0, 73.5, 4.0, 6.0, 1.5, 0.70),
    ]
    for i, (f, beat, on, period, phase, amp) in enumerate(units):
        env = _cycle_env(t, period, on, phase, ramp=1.2)
        hum = (np.sin(TWO_PI * f * t) * 0.50
               + np.sin(TWO_PI * 2.0 * f * t + 0.4) * 0.22
               + np.sin(TWO_PI * 3.0 * f * t + 1.1) * 0.10
               + np.sin(TWO_PI * beat * t) * 0.18)      # 风扇拍频
        mech = shaped_noise(gen, 220.0, 700.0, tilt=-1.0, seed=601 + i) * 0.25
        fan = shaped_noise(gen, 600.0, 1600.0, tilt=-0.5, seed=611 + i) * 0.30
        wob = 0.85 + 0.15 * np.sin(TWO_PI * t / (3.0 + i))
        x += (hum + mech + fan) * env * wob * 0.22 * amp
    x = fade_loop(x, LOOP_FADE)
    return stereo(x, 0.40, seed=13)


# ---- 环境层

def build_amb_main_road_day():
    """主干道环境（晴/黄昏）：车流、胎噪高通、零星喇叭、轻微风。"""
    dur = 30.0
    gen = dur + LOOP_FADE
    traffic = shaped_noise(gen, 100.0, 2200.0, tilt=-1.8, seed=201) * 0.42
    hiss = shaped_noise(gen, 2500.0, 8000.0, tilt=0.5, seed=202) * 0.10
    wind = shaped_noise(gen, 300.0, 900.0, tilt=-1.0, seed=203) * 0.14
    t = np.arange(n_samples(gen)) / SR
    lfo = 0.8 + 0.2 * np.sin(TWO_PI * t / 13.0)
    x = traffic * lfo + hiss + wind
    for t0, f0, dur_s in [(6.0, 430.0, 0.55), (19.5, 392.0, 0.42), (27.2, 465.0, 0.7)]:
        seg = tone(dur_s, f0, amp=0.10, decay=0.22) + tone(dur_s, f0 * 1.5, amp=0.05, decay=0.22)
        seg *= env_exp(dur_s, 0.2, attack=0.02)
        s = n_samples(t0)
        x[s:s + seg.size] += seg
    x = fade_loop(x, LOOP_FADE)
    return stereo(x, 0.55, seed=21)


def build_amb_night_street():
    """夜间街区环境：安静底、远处电视、人声碎片、偶发电动车驶过。"""
    dur = 30.0
    gen = dur + LOOP_FADE
    base = shaped_noise(gen, 60.0, 700.0, tilt=-2.5, seed=211) * 0.22
    night = shaped_noise(gen, 2500.0, 9000.0, tilt=-1.0, seed=212) * 0.035
    x = base + night
    # 远处电视/说话：带通噪声脉冲
    for t0, lo, hi, d in [(8.0, 400.0, 1400.0, 1.8), (22.0, 300.0, 900.0, 2.4), (14.5, 700.0, 2000.0, 0.9)]:
        seg = shaped_noise(d, lo, hi, seed=int(t0 * 10)) * 0.09
        seg *= env_bell(d, 1.0)
        s = n_samples(t0)
        x[s:s + seg.size] += seg
    # 电动车驶过（远处，带 doppler 下滑）
    d = 1.6
    t = np.arange(n_samples(d)) / SR
    f = 620.0 * np.exp(-1.1 * t / d)
    seg = np.sin(TWO_PI * np.cumsum(f) / SR) * 0.07 * env_bell(d, 1.0)
    s = n_samples(18.0)
    x[s:s + seg.size] += seg
    x = fade_loop(x, LOOP_FADE)
    return stereo(x, 0.5, seed=22)


def build_amb_heavy_rain():
    """暴雨环境层（雨夜版可复用）：大雨、雨打金属棚、远处闷雷。"""
    dur = 30.0
    gen = dur + LOOP_FADE
    rain = shaped_noise(gen, 1200.0, 12000.0, tilt=1.0, seed=221) * 0.42
    patter = shaped_noise(gen, 300.0, 2500.0, tilt=-0.5, seed=222) * 0.18
    low = shaped_noise(gen, 40.0, 180.0, tilt=-2.0, seed=223) * 0.10
    x = rain + patter + low
    # 雨打铁皮棚：随机金属敲击
    r = rng(224)
    for _ in range(28):
        t0 = float(r.uniform(0, dur - 0.2))
        d = 0.16
        f = float(r.uniform(700, 2400))
        seg = tone(d, f, amp=0.035, decay=0.05, kind='tri')
        s = n_samples(t0)
        x[s:s + seg.size] += seg
    # 远处闷雷
    for t0, amp in [(11.0, 0.16), (26.0, 0.12)]:
        d = 2.4
        seg = shaped_noise(d, 30.0, 220.0, tilt=-3.0, seed=int(t0)) * amp
        seg *= np.minimum(1.0, np.arange(seg.size) / (0.4 * SR)) * np.exp(-np.arange(seg.size) / SR * 1.1)
        s = n_samples(t0)
        x[s:s + seg.size] += seg
    x = fade_loop(x, LOOP_FADE)
    return stereo(x, 0.55, seed=23)


def build_amb_bridge():
    """跨线桥段：开阔、风大、城市远景闷响、稀疏车流。"""
    dur = 30.0
    gen = dur + LOOP_FADE
    wind = shaped_noise(gen, 200.0, 2000.0, tilt=-0.5, seed=231) * 0.30
    city = shaped_noise(gen, 50.0, 300.0, tilt=-2.5, seed=232) * 0.16
    t = np.arange(n_samples(gen)) / SR
    gust = 0.6 + 0.4 * np.sin(TWO_PI * t / 6.5) * np.sin(TWO_PI * t / 2.9)
    x = wind * gust + city
    for t0, f0 in [(9.0, 350.0), (21.0, 300.0)]:
        seg = tone(0.7, f0, amp=0.055, decay=0.3)
        s = n_samples(t0)
        x[s:s + seg.size] += seg
    x = fade_loop(x, LOOP_FADE)
    return stereo(x, 0.55, seed=24)


def build_amb_distant_construction():
    """远处工地（需求 10.1 环境层、10.2 S3）：打桩周期脉冲 + 电钻嗡鸣 + 远处施工底噪。"""
    dur = 30.0
    gen = dur + LOOP_FADE
    t = np.arange(n_samples(gen)) / SR
    # 远处施工底噪：闷、窄
    x = shaped_noise(gen, 70.0, 260.0, tilt=-2.0, seed=241) * 0.20
    x += shaped_noise(gen, 200.0, 700.0, tilt=-1.5, seed=242) * 0.10
    # 电钻：持续高频带通 + 慢起伏 + 每 0.75 s 的钻头咬合脉冲
    drill = shaped_noise(gen, 1100.0, 3200.0, tilt=0.3, seed=243) * 0.09
    drill *= 0.55 + 0.45 * np.sin(TWO_PI * t / 7.3)
    x += drill
    for k in range(int(dur / 0.75) + 1):
        s = n_samples(k * 0.75)
        seg = shaped_noise(0.12, 1500.0, 4000.0, tilt=0.5, seed=int(k) + 260) * 0.045
        seg *= np.exp(-np.arange(seg.size) / SR * 12.0)
        if s + seg.size <= x.size:
            x[s:s + seg.size] += seg
    # 打桩脉冲：每 1.5 s 一次（1.5 整除 30 s）
    for k in range(int(dur / 1.5) + 1):
        t0 = k * 1.5
        s = n_samples(t0)
        thud = shaped_noise(0.30, 45.0, 160.0, tilt=-3.0, seed=int(t0 * 10) + 250) * 0.30
        thud *= np.exp(-np.arange(thud.size) / SR * 7.0)
        clank = (tone(0.30, 240.0, amp=0.10, decay=0.12)
                 + tone(0.30, 358.0, amp=0.07, decay=0.10))
        seg = thud + clank
        if s + seg.size <= x.size:
            x[s:s + seg.size] += seg
    x = lowpass(x, 6000.0)          # 远处感：削掉高频
    x = convolve_reverb(x, 1.0, 2.6, seed=31, mix=0.22)
    x = fade_loop(x, LOOP_FADE)
    return stereo(x, 0.55, seed=25)


# ---- 载具层短音

def build_veh_accel():
    """加速：电机拉高（30.504 Hz 每 km/h 口径）+ 胎噪。"""
    dur = 1.6
    v = lambda t: 2.0 + 20.0 * np.clip(t / 1.2, 0, 1) ** 1.3
    load = lambda t: 0.55 + 0.4 * np.clip(t / 0.8, 0, 1)
    x = motor_sound(dur, v, load, seed=301)
    x = x * env_exp(dur, 3.0, attack=0.01)
    return x


def build_veh_brake():
    """制动：电机降速 + 刹车尖叫 + 胎擦。"""
    dur = 1.5
    v = lambda t: 18.0 * np.clip(1.0 - t / 0.7, 0, 1)
    load = lambda t: np.full_like(t, 0.05)
    motor = motor_sound(dur, v, load, seed=302) * 0.7
    squeal = shaped_noise(dur, 2800.0, 6500.0, tilt=1.5, seed=303) * 0.10
    t_s = np.arange(squeal.size) / SR
    squeal *= np.exp(-t_s * 1.6) * np.clip(t_s / 0.25, 0.0, 1.0)
    skid = shaped_noise(dur, 900.0, 2600.0, tilt=0.0, seed=304) * 0.09
    skid *= np.exp(-np.arange(skid.size) / SR * 2.4)
    x = motor + squeal + skid
    return x * env_exp(dur, 2.2, attack=0.005)


def build_veh_turn():
    """转向：轮胎横向摩擦短音。"""
    dur = 0.7
    x = shaped_noise(dur, 700.0, 2600.0, tilt=0.5, seed=305) * 0.16
    x *= env_bell(dur, 1.0)
    x += sweep(dur, 900.0, 1500.0, 'tri') * 0.03 * env_bell(dur, 1.0)
    return x


def build_veh_horn():
    """新国标电鸡喇叭：尖锐双音。"""
    dur = 0.65
    t = np.arange(n_samples(dur)) / SR
    a = np.sign(np.sin(TWO_PI * 1420.0 * t)) * 0.16
    a += np.sign(np.sin(TWO_PI * 2130.0 * t)) * 0.09
    a += np.sin(TWO_PI * 1420.0 * t) * 0.10
    e = np.minimum(1.0, t / 0.01) * np.minimum(1.0, np.maximum(0.0, (dur - t) / 0.03))
    return a * e


def build_veh_chain():
    """链条/齿轮：15 km/h 时齿轮啮合 89.5 Hz（K_G 口径）。"""
    dur = 1.6
    r = rng(306)
    n = n_samples(dur)
    x = np.zeros(n)
    rate = K_G * 15.0
    period = SR / rate
    t = 0.0
    while t < dur:
        idx = int(t * SR)
        if idx >= n:
            break
        click = tone(0.035, 2600.0, amp=0.05, decay=0.012, kind='tri')
        seg = min(click.size, n - idx)
        x[idx:idx + seg] += click[:seg] * (0.7 + 0.6 * r.random())
        t += period * (0.92 + 0.16 * r.random())
    x += shaped_noise(dur, 900.0, 3000.0, seed=307) * 0.012
    return x * env_exp(dur, 1.2, attack=0.02)


# ---- 事件层（12 个 M1 事件各一条 + 通用事件补充）

def build_ev_t01_rider_pass():
    """T01 外卖骑手从机动车道飞驰而过：风压 + 电机由近及远。"""
    dur = 1.6
    t = np.arange(n_samples(dur)) / SR
    f = 900.0 * np.exp(-1.6 * t / dur)
    wh = np.sin(TWO_PI * np.cumsum(f) / SR) * 0.14
    wh *= env_bell(dur, 1.0)
    wind = shaped_noise(dur, 200.0, 2000.0, tilt=0.5, seed=401) * 0.22
    wind *= env_bell(dur, 1.0)
    x = wh + wind
    return convolve_reverb(x, 0.9, 3.5, seed=8, mix=0.18)


def build_ev_t02_group_start():
    """T02 路口电动车大军集团冲锋：十几台电机同时起步。"""
    dur = 2.6
    t = np.arange(n_samples(dur)) / SR
    r = rng(402)
    x = np.zeros(n_samples(dur))
    for _ in range(14):
        f0 = float(r.uniform(380.0, 860.0))
        v = lambda tt, f0=f0: 3.0 + 16.0 * np.clip(tt / 1.1, 0, 1)
        load = lambda tt: 0.5 + 0.4 * np.clip(tt / 0.7, 0, 1)
        s = motor_sound(dur, v, load, seed=int(r.integers(1, 10 ** 6)))
        x += s * float(r.uniform(0.5, 1.0))
    tyre = shaped_noise(dur, 400.0, 3000.0, tilt=0.5, seed=403) * 0.10
    tyre *= env_exp(dur, 1.2, attack=0.15)
    x = (x / (np.max(np.abs(x)) + 1e-9)) * 0.9 + tyre
    return convolve_reverb(x, 1.0, 3.0, seed=9, mix=0.2)


def build_ev_t03_headon():
    """T03 逆行电动车迎面而来：电机由低到高逼近 + 一声鸣笛。"""
    dur = 1.8
    t = np.arange(n_samples(dur)) / SR
    f = 520.0 + 900.0 * np.clip(t / 1.0, 0, 1) ** 1.4
    wh = np.sin(TWO_PI * np.cumsum(f) / SR) * 0.18 * env_exp(dur, 1.6, attack=0.05)
    horn = tone(0.35, 1180.0, amp=0.14, decay=0.14) + tone(0.35, 1760.0, amp=0.07, decay=0.14)
    hs = n_samples(1.05)
    x = wh.copy()
    x[hs:hs + horn.size] += horn
    return x * env_exp(dur, 2.0, attack=0.01)


def build_ev_t04_parked_block():
    """T04 机动车违停占道：汽车双声喇叭 + 怠速。"""
    dur = 2.4
    x = shaped_noise(dur, 55.0, 320.0, tilt=-2.0, seed=404) * 0.12
    x *= 0.6 + 0.4 * np.sin(TWO_PI * np.arange(n_samples(dur)) / SR / 0.16)
    for t0 in (0.35, 1.35):
        horn = (tone(0.45, 430.0, amp=0.16, decay=0.2) + tone(0.45, 540.0, amp=0.10, decay=0.2))
        s = n_samples(t0)
        x[s:s + horn.size] += horn
    return x * env_exp(dur, 2.4, attack=0.02)


def build_ev_r01_drone_megaphone():
    """R01 无人机空中喊话：旋翼拍频 + 飞行风噪（喊话质感已拆成 ev_megaphone_announce_1p6s）。"""
    dur = 2.6
    t = np.arange(n_samples(dur)) / SR
    rotor = np.sign(np.sin(TWO_PI * 17.0 * t)) * 0.07
    rotor += np.sin(TWO_PI * 102.0 * t) * 0.05
    rotor += shaped_noise(dur, 900.0, 2600.0, seed=405) * 0.05
    rotor *= 0.8 + 0.2 * np.sin(TWO_PI * 6.0 * t)
    air = shaped_noise(dur, 300.0, 1500.0, tilt=-1.0, seed=418) * 0.035
    air *= 0.6 + 0.4 * np.sin(TWO_PI * 2.2 * t + 0.7)
    x = rotor + air
    return convolve_reverb(x, 1.0, 2.5, seed=10, mix=0.25)


def build_ev_megaphone_announce():
    """喊话器（需求 10.1 事件层）：扩音喇叭质感，无具体内容、无 TTS。"""
    dur = 1.6
    t = np.arange(n_samples(dur)) / SR
    # 声门脉冲串：两句，带基频轮廓（只做质感，不含内容）
    f0 = np.where(t < 0.8,
                  115.0 + 13.0 * np.sin(TWO_PI * 1.6 * t),
                  112.0 + 9.0 * np.sin(TWO_PI * 1.9 * (t - 0.8)))
    glottal = np.sign(np.sin(TWO_PI * np.cumsum(f0) / SR))
    body = band_filter(glottal, 450.0, 2600.0)
    body += 0.45 * band_filter(glottal, 1200.0, 3200.0)   # 唇齿层
    # 句读：0.05–0.75 / 0.85–1.55 s
    env = np.zeros_like(t)
    for a, b in ((0.05, 0.75), (0.85, 1.55)):
        s = (t >= a) & (t < b)
        env[s] = np.minimum(1.0, (t[s] - a) / 0.04) * np.minimum(1.0, (b - t[s]) / 0.05)
    body *= env
    pk = float(np.max(np.abs(body)))
    if pk > 0:
        body /= pk                                # 固定驱动量，tanh 只削峰不整段压扁
    body = np.tanh(body * 1.8) / math.tanh(1.8)  # 喇叭过载
    body = lowpass(body, 3500.0)                 # 指向性
    return convolve_reverb(body, 0.8, 2.8, seed=15, mix=0.20)


def build_ev_r02_police_stop():
    """R02 铁骑拦停：警笛双音 + 轮胎摩擦。"""
    dur = 2.6
    t = np.arange(n_samples(dur)) / SR
    f = np.where((t % 0.8) < 0.4, 720.0, 960.0)
    phase = TWO_PI * np.cumsum(f) / SR
    siren = np.sign(np.sin(phase)) * 0.10
    skid = shaped_noise(dur, 900.0, 3200.0, tilt=0.5, seed=407) * 0.13
    skid *= env_exp(dur, 0.5, attack=0.02) * np.clip(t / 0.05, 0, 1)
    x = siren * env_exp(dur, 3.0, attack=0.05) + skid
    return convolve_reverb(x, 1.0, 3.0, seed=11, mix=0.2)


def build_ev_r05_wrong_lane():
    """R05 三分离路段走错道：导航错误提示双音。"""
    dur = 1.0
    a = sweep(0.35, 880.0, 880.0, 'sq')
    b = sweep(0.35, 620.0, 620.0, 'sq')
    x = np.zeros(n_samples(dur))
    x[:n_samples(0.35)] = a * 0.16
    x[n_samples(0.45):n_samples(0.8)] = b * 0.16
    return x


def build_ev_r06_fine():
    """R06 逆行被罚：抓拍照门 + 罚单提示音。"""
    dur = 1.5
    x = np.zeros(n_samples(dur))
    for t0 in (0.0, 0.13):
        click = shaped_noise(0.05, 1500.0, 6000.0, tilt=1.0, seed=int(t0 * 100 + 408)) * 0.22
        s = n_samples(t0)
        x[s:s + click.size] += click * env_exp(0.05, 0.015)
    chime = tone(0.4, 1245.0, amp=0.12, decay=0.18) + tone(0.4, 1661.0, amp=0.07, decay=0.18)
    s = n_samples(0.45)
    x[s:s + chime.size] += chime
    return x


def build_ev_w01_rain_surge():
    """W01 突降暴雨：雨声骤起 + 一记闷雷。"""
    dur = 4.0
    t = np.arange(n_samples(dur)) / SR
    rain = shaped_noise(dur, 1000.0, 11000.0, tilt=1.0, seed=409) * 0.5
    rise = np.clip(t / 1.6, 0, 1) ** 1.5
    rain *= rise
    thunder = shaped_noise(dur, 35.0, 260.0, tilt=-3.0, seed=410) * 0.30
    thunder *= np.clip((t - 2.0) / 0.25, 0, 1) * np.exp(-np.maximum(0.0, t - 2.0) / 1.0)
    x = rain + thunder
    return convolve_reverb(x, 1.2, 2.5, seed=12, mix=0.22)


def build_ev_a05_splash():
    """A05 被溅水：水花一溅。"""
    dur = 1.0
    x = shaped_noise(dur, 600.0, 7000.0, tilt=1.2, seed=411) * 0.30
    x *= np.clip(np.arange(x.size) / (0.01 * SR), 0, 1) * np.exp(-np.arange(x.size) / SR * 4.0)
    x += shaped_noise(dur, 200.0, 900.0, seed=412) * 0.08 * np.exp(-np.arange(n_samples(dur)) / SR * 6.0)
    return x


def build_ev_f01_sunset():
    """F01 晚霞黄金时刻：温暖铺底和弦 + 远处车流。"""
    dur = 4.0
    t = np.arange(n_samples(dur)) / SR
    x = np.zeros(n_samples(dur))
    for f, a in ((220.0, 0.10), (277.2, 0.07), (329.6, 0.06), (440.0, 0.04)):
        x += a * np.sin(TWO_PI * f * t + 0.3 * np.sin(TWO_PI * 0.2 * t))
    env = np.minimum(1.0, t / 1.2) * np.minimum(1.0, np.maximum(0.0, (dur - t) / 1.2))
    x = x * env
    x += shaped_noise(dur, 200.0, 1200.0, tilt=-2.0, seed=413) * 0.05 * env
    return convolve_reverb(x, 1.8, 2.0, seed=13, mix=0.3)


def build_ev_f02_lights_show():
    """F02 大厦亮灯 / 灯光秀：电子上行琶音 + 闪光噪声。"""
    dur = 3.2
    x = np.zeros(n_samples(dur))
    scale = [523.3, 659.3, 784.0, 1046.5, 1318.5]
    for i, f in enumerate(scale):
        seg = tone(0.5, f, amp=0.11, decay=0.28, kind='tri')
        s = n_samples(i * 0.42)
        x[s:s + seg.size] += seg
    shimmer = shaped_noise(dur, 3000.0, 11000.0, tilt=1.0, seed=414) * 0.05
    shimmer *= np.clip(np.arange(shimmer.size) / (1.2 * SR), 0, 1)
    x = x + shimmer
    return convolve_reverb(x, 1.6, 2.5, seed=14, mix=0.28)


def build_ev_collision():
    """碰撞：金属撞击 + 碎裂余响（需求 10.2 事件层「碰撞」）。"""
    dur = 1.4
    hit = shaped_noise(0.25, 1200.0, 7000.0, tilt=1.0, seed=415) * 0.4
    hit *= np.clip(np.arange(hit.size) / (0.003 * SR), 0, 1) * np.exp(-np.arange(hit.size) / SR * 12.0)
    x = np.zeros(n_samples(dur))
    x[:hit.size] += hit
    for f, a, tau in ((1470.0, 0.10, 0.45), (2310.0, 0.07, 0.35), (3550.0, 0.05, 0.25), (880.0, 0.06, 0.6)):
        seg = tone(dur, f, amp=1.0, decay=tau)
        x += a * seg
    return convolve_reverb(x, 1.2, 4.0, seed=15, mix=0.3)


def build_ev_fall():
    """摔倒：撞击 + 车身滚动摩擦。"""
    dur = 1.6
    hit = shaped_noise(0.3, 200.0, 4000.0, tilt=0.2, seed=416) * 0.35
    hit *= np.clip(np.arange(hit.size) / (0.004 * SR), 0, 1) * np.exp(-np.arange(hit.size) / SR * 9.0)
    roll = shaped_noise(dur, 200.0, 1800.0, tilt=-0.5, seed=417) * 0.12
    roll *= np.clip((np.arange(roll.size) / SR - 0.15) / 0.15, 0, 1) * np.exp(-np.arange(roll.size) / SR * 2.2)
    x = roll.copy()
    x[:hit.size] += hit
    return convolve_reverb(x, 1.0, 3.0, seed=16, mix=0.25)


def build_ev_payment_success():
    """支付成功：两音确认（需求 10.2 事件层「支付成功」）。"""
    dur = 0.9
    a = tone(0.3, 1046.5, amp=0.16, decay=0.16)
    b = tone(0.45, 1568.0, amp=0.16, decay=0.22)
    x = np.zeros(n_samples(dur))
    x[:a.size] += a
    x[n_samples(0.22):n_samples(0.22) + b.size] += b
    return x


def build_ev_battery_swap():
    """换电：柜门与电流充入（需求 10.2 事件层「换电」）。"""
    dur = 2.4
    click = shaped_noise(0.12, 900.0, 4000.0, tilt=1.0, seed=418) * 0.22
    click *= np.clip(np.arange(click.size) / (0.003 * SR), 0, 1) * np.exp(-np.arange(click.size) / SR * 15.0)
    x = np.zeros(n_samples(dur))
    x[:click.size] += click
    t = np.arange(n_samples(dur)) / SR
    hum = np.sin(TWO_PI * (220.0 + 90.0 * np.clip(t / 1.6, 0, 1)) * t) * 0.07
    hum *= np.clip((t - 0.2) / 0.3, 0, 1) * env_exp(dur, 3.0)
    x += hum
    return x


def build_ev_lost_navigation():
    """迷路提示：导航偏航三连轻提示。"""
    dur = 1.6
    x = np.zeros(n_samples(dur))
    for i in range(3):
        seg = tone(0.16, 740.0, amp=0.13, decay=0.07)
        s = n_samples(0.25 + i * 0.38)
        x[s:s + seg.size] += seg
    return x


def build_ev_misidentified():
    """被认错：人群嗡声 + 困惑两音。"""
    dur = 2.2
    crowd = shaped_noise(dur, 250.0, 1400.0, tilt=0.4, seed=419) * 0.12
    crowd *= 0.6 + 0.4 * np.sin(TWO_PI * np.arange(n_samples(dur)) / SR / 0.7)
    x = crowd
    for i, f in enumerate((660.0, 495.0)):
        seg = tone(0.22, f, amp=0.11, decay=0.11)
        s = n_samples(0.35 + i * 0.3)
        x[s:s + seg.size] += seg
    return convolve_reverb(x, 1.0, 3.0, seed=17, mix=0.28)


# ---- 配乐层

def sine_track(freq, phase0=0.0):
    """按频率序列连续相位正弦。

    分段生成（每小节换和弦/换根音）如果每段都从相位 0 起算，段边界会有相位跳变，
    在波形上表现为咔哒声（实测：紧张层循环接缝跳变是内部步进的 5 倍）。
    连续累加相位就没有这个跳变。
    """
    phase = phase0 + TWO_PI * np.cumsum(freq) / SR
    return np.sin(phase)


def build_music_main_loop():
    """基础配乐循环：90 BPM、12 小节、Am-F-C-G 循环，lo-fi pad + 三角波琶音 + 轻鼓。"""
    bpm = 90.0
    beat = 60.0 / bpm
    bar = beat * 4
    bars = 12
    dur = bar * bars
    gen = dur + LOOP_FADE
    n = n_samples(gen)
    n_bars = int(np.ceil(gen / bar))
    chords = [[220.0, 261.6, 329.6], [174.6, 220.0, 261.6],
              [196.0, 246.9, 293.7], [196.0, 246.9, 392.0]]   # Am F C G
    x = np.zeros(n)
    # 每小节的频率与包络数组（连续相位）
    freq = [np.zeros(n) for _ in range(6)]     # 3 音 + 失谐 + 亚音
    env = np.zeros(n)
    for b in range(n_bars):
        ch = chords[b % 4]
        s0 = int(b * bar * SR)
        end = min(n, s0 + int(bar * SR))
        if s0 >= n:
            break
        for i, f in enumerate(ch):
            freq[i][s0:end] = f
        freq[3][s0:end] = ch[0] * 1.005
        freq[4][s0:end] = ch[0] * 0.5
        freq[5][s0:end] = ch[1] * 0.5
        st = np.arange(end - s0) / SR
        env[s0:end] = 0.16 * np.minimum(1.0, st / 0.6) * np.minimum(1.0, np.maximum(0.0, (bar - st) / 0.6))
    pad = np.zeros(n)
    for i, w in ((0, 1.0), (1, 1.0), (2, 1.0), (3, 0.6), (4, 0.35), (5, 0.25)):
        pad += w * sine_track(freq[i])
    x += pad * env
    # 琶音：A 小调五声，八分音符，连续相位
    scale = [220.0, 261.6, 329.6, 392.0, 523.3, 392.0, 329.6, 261.6]
    step = beat / 2
    arp_f = np.zeros(n)
    arp_env = np.zeros(n)
    k = 0
    tt = 0.0
    while tt < gen:
        f = scale[k % len(scale)]
        s = int(tt * SR)
        end = min(n, s + int(0.42 * SR))
        if s < n:
            arp_f[s:end] = f
            st = np.arange(end - s) / SR
            e = np.exp(-st / 0.16)
            e[:min(int(0.005 * SR), e.size)] *= np.linspace(0.0, 1.0, min(int(0.005 * SR), e.size))
            arp_env[s:end] = 0.085 * e
        tt += step
        k += 1
    x += sine_track(arp_f) * arp_env
    # 轻鼓：kick（低频衰减）+ hat（高通噪声）
    for b in range(n_bars):
        for beat_idx in range(4):
            tb = b * bar + beat_idx * beat
            if beat_idx in (0, 2):
                s = int(tb * SR)
                kk = shaped_noise(0.22, 40.0, 160.0, seed=int(tb * 10)) * 0.30
                kk *= np.exp(-np.arange(kk.size) / SR * 16.0)
                end = min(n, s + kk.size)
                x[s:end] += kk[:end - s]
            s = int((tb + beat / 2) * SR)
            hh = shaped_noise(0.08, 5000.0, 12000.0, seed=int(tb * 17)) * 0.05
            hh *= np.exp(-np.arange(hh.size) / SR * 40.0)
            end = min(n, s + hh.size)
            x[s:end] += hh[:end - s]
    x = fade_loop(x, LOOP_FADE)
    return stereo(x, 0.4, seed=501)


def build_music_tension_loop():
    """紧张段铺底：与主循环同速同调（90 BPM、Am），低音脉冲 + 高频 shimmer。"""
    bpm = 90.0
    beat = 60.0 / bpm
    bar = beat * 4
    bars = 12
    dur = bar * bars
    gen = dur + LOOP_FADE
    n = n_samples(gen)
    n_bars = int(np.ceil(gen / bar))
    roots = [55.0, 43.65, 49.0, 49.0]
    # 低音根音：连续相位，每小节换根音不产生跳变
    bass_f = np.zeros(n)
    bass_env = np.zeros(n)
    for b in range(n_bars):
        f = roots[b % 4]
        s0 = int(b * bar * SR)
        end = min(n, s0 + int(bar * SR))
        if s0 >= n:
            break
        bass_f[s0:end] = f
        st = np.arange(end - s0) / SR
        bass_env[s0:end] = 0.20 * np.minimum(1.0, st / 0.3)
    x = sine_track(bass_f) * bass_env
    # 脉冲：每拍一次，用连续载波 + 包络（不用每拍重起相位的正弦）
    pulse_f = np.full(n, 110.0)
    pulse_env = np.zeros(n)
    for b in range(n_bars):
        for beat_idx in range(4):
            tb = b * bar + beat_idx * beat
            s = int(tb * SR)
            end = min(n, s + int(0.3 * SR))
            if s >= n:
                break
            seg = np.exp(-np.arange(end - s) / SR * 10.0)
            pulse_env[s:end] += 0.10 * seg
    x += sine_track(pulse_f) * pulse_env
    # 高频 shimmer（2.0 s 调制，32 s 处相位整周期 → 循环点连续）
    shimmer = shaped_noise(gen, 3000.0, 9000.0, tilt=0.6, seed=502) * 0.03
    t = np.arange(n) / SR
    shimmer *= 0.6 + 0.4 * np.sin(TWO_PI * t / 2.0)
    x = x + shimmer
    x = fade_loop(x, LOOP_FADE)
    return stereo(x, 0.35, seed=503)


def build_ev_guardrail_impact():
    """护栏金属碰撞（需求 10.2 S3）：车 / 电鸡刮到护栏 → 撞击 → 金属余响。"""
    dur = 1.2
    x = np.zeros(n_samples(dur))
    # 刮擦：0.00–0.18 s 高频带通噪声 + 粗糙调制
    scr = shaped_noise(0.18, 1800.0, 6500.0, tilt=0.8, seed=431) * 0.16
    ts = np.arange(scr.size) / SR
    scr *= np.clip(ts / 0.02, 0, 1) * (0.6 + 0.4 * np.sign(np.sin(TWO_PI * 38.0 * ts)))
    x[:scr.size] += scr
    s = n_samples(0.18)
    # 撞击：宽带噪声爆 + 非谐金属分音 + 低频体感
    hit = shaped_noise(0.30, 900.0, 7000.0, tilt=1.0, seed=432) * 0.34
    hit *= np.clip(np.arange(hit.size) / (0.002 * SR), 0, 1) * np.exp(-np.arange(hit.size) / SR * 14.0)
    x[s:s + hit.size] += hit
    for f, dec, a in ((623.0, 0.55, 0.16), (981.0, 0.42, 0.12), (1470.0, 0.34, 0.10),
                      (2310.0, 0.26, 0.08), (3550.0, 0.20, 0.05)):
        seg = tone(0.8, f, amp=a, decay=dec)
        x[s:s + seg.size] += seg
    thud = tone(0.35, 95.0, amp=0.14, decay=0.09)
    x[s:s + thud.size] += thud
    return x * env_exp(dur, 1.6, attack=0.002)


def build_ev_high_beam_horn():
    """远光喇叭（需求 10.2 的 S3）：对向大车打远光时的喇叭提醒。

    口径：S3 主干道的「远光喇叭」是对向来车的提醒音（双向六车道、对向车打远光并鸣笛），
    不是主角自己的喇叭——自车喇叭是载具层的 veh_horn_0p65s（新国标电鸡，尖锐）。
    音色取大车高音喇叭：非谐双音 ＋ 气动噪声 ＋ 低频体感，短促、带压迫感。
    """
    dur = 0.9
    t = np.arange(n_samples(dur)) / SR
    # 喇叭双音：560 Hz ＋ 843 Hz（非谐对位，粗粝的大车高音喇叭），叠一层同频正弦让方波不刺耳
    horn = (np.sign(np.sin(TWO_PI * 560.0 * t)) * 0.16
            + np.sign(np.sin(TWO_PI * 843.0 * t)) * 0.11
            + np.sin(TWO_PI * 560.0 * t) * 0.08
            + np.sin(TWO_PI * 841.0 * t) * 0.05)
    # 气动噪声：喇叭的气流声，给一点粗糙感
    air = shaped_noise(dur, 700.0, 3200.0, tilt=0.3, seed=433) * 0.09
    body = (horn + air) * env_exp(dur, 0.13, attack=0.004)
    # 低频体感：大车的车身 / 引擎共振，随喇叭一起压过来
    low = (np.sin(TWO_PI * 72.0 * t) * 0.12 + np.sin(TWO_PI * 108.0 * t) * 0.07)
    low *= np.exp(-t / 0.18)
    # 远处感：1.1 s 合成 IR，湿量 0.25
    return convolve_reverb(body + low, 1.1, 3.0, seed=19, mix=0.25)


# ---------------------------------------------------------------- 素材清单

asset('bed_city_low_30s', '底噪', 'bed_city_low_30s.wav', 30.0, 2, build_bed_city_low,
      {'低频轰鸣': '频域整形噪声 35–160 Hz，低通 120 Hz',
       '远处车流': '整形噪声 180–900 Hz，倾斜 −1.5 dB/oct',
       '远喇叭': '3 处，320/285/350 Hz，衰减 0.35 s',
       '循环处理': '尾部 1.0 s 交叉淡入头部，无缝循环'},
      '需求 10.1 底噪层：城市低频底噪、远处车流')

asset('bed_distant_traffic_30s', '底噪', 'bed_distant_traffic_30s.wav', 30.0, 2, build_bed_distant_traffic,
      {'车流带': '整形噪声 120–1400 Hz，倾斜 −2.5 dB/oct',
       '涌动': '17.0 s 与 6.7 s 双正弦调制',
       '循环处理': '尾部 1.0 s 交叉淡入头部'},
      '底噪层的车流分量，可单独与场景音量联动')

asset('bed_ac_outdoor_units_30s', '底噪', 'bed_ac_outdoor_units_30s.wav', 30.0, 2, build_bed_ac_outdoor_units,
      {'外机台数': '3 台，压缩机基频 98 / 121 / 147 Hz，各带半频风扇拍频',
       '机械噪声': '整形噪声 220–700 Hz；风扇风声 600–1600 Hz',
       '启停间歇': '运转段 7 / 10 / 4 s，周期 10 / 15 / 6 s（整除 30 s，循环点状态一致），边缘 1.2 s 余弦斜坡',
       '循环处理': '尾部 1.0 s 交叉淡入头部，无缝循环'},
      '需求 10.1 底噪层：空调外机群（需求 10.2 的 S5 空调外机）')

asset('amb_main_road_day_30s', '环境', 'amb_main_road_day_30s.wav', 30.0, 2, build_amb_main_road_day,
      {'车流': '整形噪声 100–2200 Hz，倾斜 −1.8 dB/oct',
       '胎噪嘶声': '整形噪声 2.5–8 kHz',
       '风': '整形噪声 300–900 Hz',
       '喇叭': '3 处 430/392/465 Hz 双音',
       '循环处理': '尾部 1.0 s 交叉淡入头部'},
      'S3 主干道白天/黄昏环境（需求 10.1 环境层）')

asset('amb_night_street_30s', '环境', 'amb_night_street_30s.wav', 30.0, 2, build_amb_night_street,
      {'夜间底噪': '整形噪声 60–700 Hz',
       '远处电视/说话': '3 段带通噪声脉冲（400–1400 / 300–900 / 700–2000 Hz）',
       '电动车驶过': '620 Hz 指数下滑，18.0 s 处',
       '循环处理': '尾部 1.0 s 交叉淡入头部'},
      '夜间街区环境层')

asset('amb_heavy_rain_30s', '环境', 'amb_heavy_rain_30s.wav', 30.0, 2, build_amb_heavy_rain,
      {'大雨': '整形噪声 1.2–12 kHz，倾斜 +1 dB/oct',
       '中频雨幕': '整形噪声 300–2500 Hz',
       '雨打铁皮棚': '28 处随机 700–2400 Hz 三角波敲击',
       '远处闷雷': '11.0 s / 26.0 s，低频整形噪声',
       '循环处理': '尾部 1.0 s 交叉淡入头部'},
      '暴雨环境层；雨夜版本可复用作夜间暴雨场景环境层')

asset('amb_bridge_30s', '环境', 'amb_bridge_30s.wav', 30.0, 2, build_amb_bridge,
      {'开阔风': '整形噪声 200–2000 Hz，6.5 s / 2.9 s 双阵风',
       '城市远景': '整形噪声 50–300 Hz',
       '远喇叭': '2 处 350/300 Hz',
       '循环处理': '尾部 1.0 s 交叉淡入头部'},
      '跨线桥段环境（开阔、风大、视野高）')

asset('amb_distant_construction_30s', '环境', 'amb_distant_construction_30s.wav', 30.0, 2, build_amb_distant_construction,
      {'施工底噪': '整形噪声 70–260 Hz ＋ 200–700 Hz',
       '电钻': '整形噪声 1.1–3.2 kHz，7.3 s 周期起伏；每 0.75 s 一次钻头咬合脉冲',
       '打桩脉冲': '每 1.5 s 一次（整除 30 s），低频冲击 45–160 Hz ＋ 240 / 358 Hz 金属敲击',
       '远处感': '整体 6 kHz 低通 ＋ 1.0 s 合成 IR，湿量 0.22',
       '循环处理': '尾部 1.0 s 交叉淡入头部'},
      'S3 路段的远处工地（需求 10.1 环境层、需求 10.2 的 S3 远处工地）')

asset('veh_accel_1p6s', '载具', 'veh_accel_1p6s.wav', 1.6, 1, build_veh_accel,
      {'速度曲线': '2 → 22 km/h，t^1.3，1.2 s 到位',
       '负载曲线': '0.55 → 0.95，0.8 s 到位',
       '音高口径': '啸叫主频 30.504 Hz × 速度(km/h)，与 motor_synth.py 同参数',
       '胎噪': '按 (v/25)^1.6 缩放'},
      '载具层：加速短音（与电机声基素材同一物理口径）')

asset('veh_brake_1p5s', '载具', 'veh_brake_1p5s.wav', 1.5, 1, build_veh_brake,
      {'速度曲线': '18 → 0 km/h，0.7 s',
       '刹车尖叫': '整形噪声 2.8–6.5 kHz，衰减 1.6 /s',
       '胎擦': '整形噪声 900–2600 Hz，衰减 2.4 /s'},
      '载具层：制动短音')

asset('veh_turn_0p7s', '载具', 'veh_turn_0p7s.wav', 0.7, 1, build_veh_turn,
      {'轮胎横擦': '整形噪声 700–2600 Hz，钟形包络',
       '附加': '900 → 1500 Hz 三角波扫频'},
      '载具层：转向短音')

asset('veh_horn_0p65s', '载具', 'veh_horn_0p65s.wav', 0.65, 1, build_veh_horn,
      {'基音': '1420 Hz 方波 + 正弦',
       '泛音': '2130 Hz 方波',
       '包络': '10 ms 起音，30 ms 释放'},
      '载具层：新国标电鸡尖锐喇叭')

asset('veh_chain_1p6s', '载具', 'veh_chain_1p6s.wav', 1.6, 1, build_veh_chain,
      {'齿轮啮合率': 'K_G × 15 km/h ≈ 89.5 Hz，间隔抖动 ±8%',
       '单次敲击': '2600 Hz 三角波，衰减 12 ms'},
      '载具层：链条/齿轮声')

asset('ev_t01_rider_pass_1p6s', '事件', 'ev_t01_rider_pass_1p6s.wav', 1.6, 1, build_ev_t01_rider_pass,
      {'电机由近及远': '900 Hz 指数下滑（doppler）',
       '风压': '整形噪声 200–2000 Hz，钟形包络',
       '混响': '0.9 s 合成 IR，湿量 0.18'},
      '事件 T01 外卖骑手从机动车道飞驰而过')

asset('ev_t02_group_start_2p6s', '事件', 'ev_t02_group_start_2p6s.wav', 2.6, 1, build_ev_t02_group_start,
      {'车群': '14 台电机叠加，起始频率 380–860 Hz 随机',
       '胎噪合唱': '整形噪声 400–3000 Hz',
       '混响': '1.0 s 合成 IR，湿量 0.20'},
      '事件 T02 路口电动车大军集团冲锋')

asset('ev_t03_headon_1p8s', '事件', 'ev_t03_headon_1p8s.wav', 1.8, 1, build_ev_t03_headon,
      {'迎面电机': '520 → 1420 Hz，t^1.4',
       '鸣笛': '1180 Hz + 1760 Hz，1.05 s 处 0.35 s'},
      '事件 T03 逆行电动车迎面而来')

asset('ev_t04_parked_block_2p4s', '事件', 'ev_t04_parked_block_2p4s.wav', 2.4, 1, build_ev_t04_parked_block,
      {'怠速': '整形噪声 55–320 Hz，6.25 Hz 抖动',
       '双声喇叭': '0.35 s / 1.35 s 处，430 Hz + 540 Hz'},
      '事件 T04 机动车违停占道')

asset('ev_r01_drone_megaphone_2p6s', '事件', 'ev_r01_drone_megaphone_2p6s.wav', 2.6, 1, build_ev_r01_drone_megaphone,
      {'旋翼': '17 Hz 拍频 + 102 Hz 音高 + 带通噪声',
       '飞行风噪': '整形噪声 300–1500 Hz，2.2 s 调制',
       '混响': '1.0 s 合成 IR，湿量 0.25'},
      '事件 R01 无人机空中喊话（只留旋翼与飞行感；喊话质感见 ev_megaphone_announce_1p6s）')

asset('ev_megaphone_announce_1p6s', '事件', 'ev_megaphone_announce_1p6s.wav', 1.6, 1, build_ev_megaphone_announce,
      {'声源': '115→128→118 Hz 声门脉冲串（只做质感，不含具体内容、无 TTS）',
       '共鸣': '450–2600 Hz 带通 ＋ 1200–3200 Hz 唇齿层',
       '喇叭过载': '归一驱动后 tanh 削波（系数 1.8），限带 3.5 kHz 模拟指向性',
       '句读': '0.05–0.75 / 0.85–1.55 s 两段，边缘 40 / 50 ms 斜坡',
       '混响': '0.8 s 合成 IR，湿量 0.20'},
      '需求 10.1 事件层的「喊话器」独立素材（从 R01 拆出）')

asset('ev_guardrail_impact_1p2s', '事件', 'ev_guardrail_impact_1p2s.wav', 1.2, 1, build_ev_guardrail_impact,
      {'刮擦': '0.00–0.18 s，整形噪声 1.8–6.5 kHz ＋ 38 Hz 粗糙调制',
       '撞击': '0.18 s 处 900–7000 Hz 噪声爆，2 ms 起音 / 衰减 14 /s',
       '金属余响': '623 / 981 / 1470 / 2310 / 3550 Hz 非谐分音',
       '体感': '95 Hz 低频撞击'},
      '需求 10.2 的 S3：车 / 电鸡刮到护栏的金属碰撞声')

asset('ev_high_beam_horn_0p9s', '事件', 'ev_high_beam_horn_0p9s.wav', 0.9, 1, build_ev_high_beam_horn,
      {'喇叭双音': '560 Hz 方波 ＋ 843 Hz 方波（非谐对位）＋ 560/841 Hz 正弦层',
       '气动噪声': '整形噪声 700–3200 Hz，倾斜 +0.3 dB/oct',
       '包络': '4 ms 起音，指数衰减 τ 0.13 s（短促）',
       '低频体感': '72 Hz ＋ 108 Hz 正弦，衰减 0.18 /s',
       '混响': '1.1 s 合成 IR，湿量 0.25（对向数十米外的空间感）'},
      '需求 10.2 的 S3：对向大车打远光时的喇叭提醒（自车喇叭是载具层 veh_horn_0p65s）')


asset('ev_r02_police_stop_2p6s', '事件', 'ev_r02_police_stop_2p6s.wav', 2.6, 1, build_ev_r02_police_stop,
      {'警笛': '720/960 Hz 交替，周期 0.8 s',
       '轮胎摩擦': '整形噪声 900–3200 Hz',
       '混响': '1.0 s 合成 IR，湿量 0.20'},
      '事件 R02 铁骑拦停')

asset('ev_r05_wrong_lane_1s', '事件', 'ev_r05_wrong_lane_1s.wav', 1.0, 1, build_ev_r05_wrong_lane,
      {'提示双音': '880 Hz → 620 Hz 方波，各 0.35 s'},
      '事件 R05 三分离路段走错道')

asset('ev_r06_fine_1p5s', '事件', 'ev_r06_fine_1p5s.wav', 1.5, 1, build_ev_r06_fine,
      {'抓拍照门': '0.0 s / 0.13 s 两声，1.5–6 kHz',
       '罚单提示': '1245 Hz + 1661 Hz 双音，0.45 s 处'},
      '事件 R06 逆行被罚（罚款提示）')

asset('ev_w01_rain_surge_4s', '事件', 'ev_w01_rain_surge_4s.wav', 4.0, 1, build_ev_w01_rain_surge,
      {'雨势骤起': '整形噪声 1–11 kHz，1.6 s 内 ramp 到满',
       '闷雷': '35–260 Hz 噪声，2.0 s 起，衰减 1.0 s',
       '混响': '1.2 s 合成 IR，湿量 0.22'},
      '事件 W01 突降暴雨')

asset('ev_a05_splash_1s', '事件', 'ev_a05_splash_1s.wav', 1.0, 1, build_ev_a05_splash,
      {'水花': '整形噪声 600–7000 Hz，10 ms 起音，衰减 4.0 /s',
       '溅落底噪': '200–900 Hz，衰减 6.0 /s'},
      '事件 A05 被溅水')

asset('ev_f01_sunset_4s', '事件', 'ev_f01_sunset_4s.wav', 4.0, 1, build_ev_f01_sunset,
      {'暖和弦': '220/277.2/329.6/440 Hz，1.2 s 淡入淡出',
       '街道底': '整形噪声 200–1200 Hz',
       '混响': '1.8 s 合成 IR，湿量 0.30'},
      '事件 F01 晚霞黄金时刻')

asset('ev_f02_lights_show_3p2s', '事件', 'ev_f02_lights_show_3p2s.wav', 3.2, 1, build_ev_f02_lights_show,
      {'上行琶音': '523.3/659.3/784/1046.5/1318.5 Hz，间隔 0.42 s',
       '灯光闪烁': '整形噪声 3–11 kHz',
       '混响': '1.6 s 合成 IR，湿量 0.28'},
      '事件 F02 大厦亮灯 / 灯光秀')

asset('ev_collision_1p4s', '事件', 'ev_collision_1p4s.wav', 1.4, 1, build_ev_collision,
      {'撞击': '1.2–7 kHz 噪声，3 ms 起音，衰减 12 /s',
       '金属余响': '1470/2310/3550/880 Hz，衰减 0.25–0.6 s',
       '混响': '1.2 s 合成 IR，湿量 0.30'},
      '事件层通用：碰撞（需求 10.2）')

asset('ev_fall_1p6s', '事件', 'ev_fall_1p6s.wav', 1.6, 1, build_ev_fall,
      {'落地撞击': '200–4000 Hz 噪声，4 ms 起音，衰减 9 /s',
       '车身滚动': '200–1800 Hz，0.15 s 后起，衰减 2.2 /s',
       '混响': '1.0 s 合成 IR，湿量 0.25'},
      '事件层通用：摔倒')

asset('ev_payment_success_0p9s', '事件', 'ev_payment_success_0p9s.wav', 0.9, 1, build_ev_payment_success,
      {'确认双音': '1046.5 Hz → 1568.0 Hz，间隔 0.22 s'},
      '事件层通用：支付成功（需求 10.2）')

asset('ev_battery_swap_2p4s', '事件', 'ev_battery_swap_2p4s.wav', 2.4, 1, build_ev_battery_swap,
      {'柜门': '900–4000 Hz 噪声，3 ms 起音',
       '电流充入': '220 → 310 Hz 正弦，0.2 s 起'},
      '事件层通用：换电（需求 10.2）')

asset('ev_lost_navigation_1p6s', '事件', 'ev_lost_navigation_1p6s.wav', 1.6, 1, build_ev_lost_navigation,
      {'提示': '740 Hz 三连，间隔 0.38 s'},
      '事件层补充：迷路 / 偏航提示')

asset('ev_misidentified_2p2s', '事件', 'ev_misidentified_2p2s.wav', 2.2, 1, build_ev_misidentified,
      {'人群嗡声': '250–1400 Hz 噪声，0.7 s 调制',
       '困惑两音': '660 Hz → 495 Hz',
       '混响': '1.0 s 合成 IR，湿量 0.28'},
      '事件层补充：被认错')

asset('music_main_loop_32s', '配乐', 'music_main_loop_32s.wav', 32.0, 2, build_music_main_loop,
      {'速度': '90 BPM，4/4，12 小节 = 32.0 s',
       '和声': 'Am–F–C–G 循环，每小节一和弦',
       'pad': '每和弦 3 音，含 0.5× 与 1.005× 叠加',
       '琶音': 'A 小调五声，八分音符，三角波',
       '鼓': 'kick（beat 0/2）+ hat（反拍）',
       '循环处理': '尾部 1.0 s 交叉淡入头部'},
      'M1 基础配乐（非动态分层，需求 10.3 的 M1 落地形态）')

asset('music_tension_loop_32s', '配乐', 'music_tension_loop_32s.wav', 32.0, 2, build_music_tension_loop,
      {'速度': '90 BPM，与主循环同速同调（可垂直叠加）',
       '低音根音': 'A2/F2/C2/C2',
       '脉冲': '每拍 2× 根音，衰减 10 /s',
       '高频 shimmer': '3–9 kHz 整形噪声，2.0 s 调制',
       '循环处理': '尾部 1.0 s 交叉淡入头部'},
      '基础配乐的紧张层素材，与主循环同速同调')


# ---------------------------------------------------------------- 混音参考


def build_mix_reference(paths, out_path, master_target=MASTER_TARGET_LUFS):
    """混音总线核对：四层常驻层按分层目标响度 unity 相加 → 实测 → 加主总线配平。

    证据链：
      1) 每个常驻层文件本身已被归一到该层目标 LUFS（unity 总线增益下就是那个响度）；
      2) 四层直接相加（unity，无任何额外增益）→ 实测得「unity 总线响度」；
      3) 再加一个记录在案的主总线配平增益 → 实测应落在 −16 LUFS 附近。
    事件层是瞬时的（12.0 s 处插一条），按需求 10.5 允许短暂超出。
    """
    resident = [
        ('底噪', paths.get('bed_city_low_30s'), LAYER_TARGET_LUFS['底噪'], 'i'),
        ('环境', paths.get('amb_main_road_day_30s'), LAYER_TARGET_LUFS['环境'], 'i'),
        ('载具', MOTOR_REF, LAYER_TARGET_LUFS['载具'], 'i'),      # 电机声基素材（既有，未改动）
        ('配乐', paths.get('music_main_loop_32s'), LAYER_TARGET_LUFS['配乐'], 'i'),
    ]
    dur = 30.0
    n = n_samples(dur)
    mix = np.zeros((n, 2))                       # 立体声总线（不做 downmix，避免掉能量）
    detail = []
    for layer, src, target, metric in resident:
        if not src or not os.path.exists(src):
            continue
        x, sr, ch, sw = read_wav(src)
        x = x[:, None] if x.ndim == 1 else x
        # 该层文件若不是本轮产出的（电机声基素材），先测它的响度再对齐到该层目标
        mi = measure_loudness(src)
        cur = mi.get('lufs_i') if metric == 'i' else mi.get('lufs_m_max')
        if cur is None:
            cur = mi.get('lufs_i') if mi.get('lufs_i') is not None else mi.get('lufs_m_max')
        gain_db = 0.0 if cur is None else (target - cur)
        x = x * (10.0 ** (gain_db / 20.0))
        end = min(n, x.shape[0])
        mix[:end] += x[:end]
        detail.append({'层': layer, '源文件': os.path.basename(src),
                       '判定口径': 'LUFS-I' if metric == 'i' else 'LUFS-M max',
                       '层目标LUFS': target, '源文件实测LUFS': cur,
                       '对齐增益dB': round(gain_db, 2),
                       '对齐后RMS_dBFS': round(db(float(np.sqrt(np.mean(x ** 2)))), 2),
                       '入总线时长s': round(end / SR, 3)})
    # 事件层瞬时插入 12.0 s 处
    ev = paths.get('ev_t02_group_start_2p6s')
    if ev and os.path.exists(ev):
        x, sr, ch, sw = read_wav(ev)
        x = x[:, None] if x.ndim == 1 else x
        mi = measure_loudness(ev)
        cur = mi.get('lufs_m_max')
        if cur is None:
            cur = mi.get('lufs_i')
        gain_db = 0.0 if cur is None else (LAYER_TARGET_LUFS['事件'] - cur)
        x = x * (10.0 ** (gain_db / 20.0))
        s = n_samples(12.0)
        end = min(n, s + x.shape[0])
        mix[s:end] += x[:end - s]
        detail.append({'层': '事件（瞬时）', '源文件': os.path.basename(ev),
                       '判定口径': 'LUFS-M max',
                       '层目标LUFS': LAYER_TARGET_LUFS['事件'], '源文件实测LUFS': cur,
                       '对齐增益dB': round(gain_db, 2), '插入点s': 12.0,
                       '对齐后RMS_dBFS': round(db(float(np.sqrt(np.mean(x ** 2)))), 2),
                       '入总线时长s': round(x.shape[0] / SR, 3)})
    # 步骤 2：unity 相加实测
    tmp = os.path.join(MEASURE_DIR, '_mix_unity.wav')
    write_wav(tmp, mix)
    unity = measure_loudness(tmp, os.path.join(MEASURE_DIR, 'ebur128_mix_unity.txt'))
    # 步骤 3：主总线配平到 −16 LUFS
    info, trim = normalize_to_lufs(tmp, master_target, metric='i',
                                    log_path=os.path.join(MEASURE_DIR, 'ebur128_mix_reference.txt'))
    x, sr, ch, sw = read_wav(tmp)
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    write_wav(out_path, x)
    for p in (tmp,):
        try:
            os.remove(p)
        except OSError:
            pass
    return detail, info, trim, unity


# ---------------------------------------------------------------- 主流程


def asset_path(a):
    return os.path.join(OUT_ROOT, LAYER_DIR[a['layer']], a['filename'])


def main():
    ap = argparse.ArgumentParser(description='M1 五层音频离线合成')
    ap.add_argument('--only', choices=list(LAYER_DIR.keys()), help='只重跑某一层')
    ap.add_argument('--measure-only', action='store_true', help='不合成，只对现有文件重新实测')
    args = ap.parse_args()

    if not have_ffmpeg():
        raise SystemExit('缺少 ffmpeg/ffprobe：LUFS 实测依赖 ffmpeg ebur128，不给假数据。请先安装 ffmpeg。')

    os.makedirs(MEASURE_DIR, exist_ok=True)
    manifest_path = os.path.join(OUT_ROOT, 'manifest.json')
    manifest = {'生成脚本': 'tools/audio/synth_m1_audio.py',
                '采样率Hz': SR, '位深bit': BIT_DEPTH,
                '响度口径': {'整体目标LUFS': MASTER_TARGET_LUFS,
                            '分层目标LUFS': LAYER_TARGET_LUFS,
                            '通道分档': VOICE_BUDGET,
                            '峰值上限dBFS': PEAK_CEILING_DBFS,
                            '测量工具': 'ffmpeg ebur128（I 整体 / M 瞬时 / LRA / Peak）'},
                '电机声口径': {'轮径m': WHEEL_DIAMETER_M, '极对数': POLE_PAIRS,
                            '啸叫主频Hz每kmh': round(K_W, 4),
                            '来源': '音频/电机声/motor_params.json（单一事实源）＋ motor_synth.py::synthesize（核心）'},
                '许可': '全部自制（原创程序化合成），可商用；不含第三方素材',
                '文件': []}
    if os.path.exists(manifest_path):
        # 合并已有条目：--only 单层重跑不能把其它层的记录冲掉（踩过：跑一次 --only 配乐，
        # manifest 里只剩 2 个文件）
        try:
            with open(manifest_path, 'r', encoding='utf-8') as f:
                old = json.load(f)
            manifest['文件'] = old.get('文件', [])
            for k in ('混音参考', '电机声基素材（既有，未改动）'):
                if k in old:
                    manifest[k] = old[k]
        except (ValueError, OSError):
            pass

    paths = {}
    for a in ASSETS:
        paths[a['id']] = asset_path(a)      # 全部登记，供混音参考使用
    for a in ASSETS:
        if args.only and a['layer'] != args.only:
            continue
        p = paths[a['id']]
        if args.measure_only:
            if not os.path.exists(p):
                print('跳过（文件不存在）：%s' % p)
                continue
        else:
            print('合成 %s ...' % a['id'])
            data = a['builder']()
            if data.ndim == 1 and a['channels'] == 2:
                data = stereo(data, 0.5, seed=abs(hash(a['id'])) % 1000)
            data = np.asarray(data, dtype=np.float64)
            peak = float(np.max(np.abs(data))) if data.size else 0.0
            if peak > 0.999:
                data *= 0.999 / peak
            if peak <= 0.0:
                raise RuntimeError('%s 合成结果为全零，先修合成函数' % a['id'])
            write_wav(p, data)
        # 实测 + 归一到该层目标响度
        target = LAYER_TARGET_LUFS[a['layer']]
        metric = ASSET_METRIC.get(a['id'], LAYER_METRIC[a['layer']])
        ceiling = LAYER_PEAK_CEILING[a['layer']]
        log_path = os.path.join(MEASURE_DIR, 'ebur128_%s.txt' % a['id'])
        if args.measure_only:
            # 只测不改：绝不写回文件；归一增益沿用上次合成时的记录
            info = measure_loudness(p, log_path)
            gain = 0.0
            for old_e in manifest['文件']:
                if old_e.get('id') == a['id']:
                    gain = old_e.get('归一增益dB', 0.0)
                    break
        else:
            info, gain = normalize_to_lufs(p, target, peak_ceiling_dbfs=ceiling,
                                            metric=metric, log_path=log_path)
        base = measure_rms_peak(p)
        entry = {
            'id': a['id'],
            '文件名': a['filename'],
            '相对路径': os.path.relpath(p, ROOT).replace('\\', '/'),
            '层': a['layer'],
            '用途': a['note'],
            '时长s': base['duration_s'],
            '采样率Hz': base['sample_rate'],
            '位深bit': base['bit_depth'],
            '声道': base['channels'],
            '峰值dBFS': base['peak_dbfs'],
            'RMS_dBFS': base['rms_dbfs'],
            '实测LUFS_I': info.get('lufs_i'),
            '实测LUFS_M_max': info.get('lufs_m_max'),
            'LRA_LU': info.get('lra'),
            'ebur128_Peak_dBFS': info.get('peak_dbfs_ebur128'),
            '判定口径': '整体响度 I' if metric == 'i' else '瞬时最大值 M',
            '目标LUFS': target,
            '归一增益dB': gain,
            '峰值上限dBFS': ceiling,
            '可循环': a['id'].startswith(('bed_', 'amb_', 'music_')),
            '循环处理': a['params'].get('循环处理', '一次性短音，首尾淡入淡出'),
            '合成参数': a['params'],
            '许可': '自制（原创程序化合成，可商用，免署名）',
            '实测原始输出': os.path.relpath(log_path, ROOT).replace('\\', '/'),
        }
        manifest['文件'] = [e for e in manifest['文件'] if e.get('id') != a['id']]
        manifest['文件'].append(entry)
        print('  %-34s %6.2fs  峰值 %6.2f dBFS  RMS %6.2f dBFS  I=%s M=%s  目标 %.1f(%s)  增益 %+.2f dB'
              % (a['id'], base['duration_s'], base['peak_dbfs'], base['rms_dbfs'],
                 entry['实测LUFS_I'], entry['实测LUFS_M_max'], target, metric, gain))

    # 混音参考（只要它依赖的文件都在，就重建；--only 单层重跑时也能更新总线）
    mix_srcs = [paths.get(k) for k in ('bed_city_low_30s', 'amb_main_road_day_30s',
                                       'music_main_loop_32s', 'ev_t02_group_start_2p6s')]
    if not args.measure_only and all(p and os.path.exists(p) for p in mix_srcs):
        print('合成混音参考 ...')
        mix_path = os.path.join(OUT_ROOT, LAYER_DIR['混音参考'], 'mix_reference_m1.wav')
        detail, info, trim, unity = build_mix_reference(paths, mix_path)
        base = measure_rms_peak(mix_path)
        manifest['混音参考'] = {
            '文件': os.path.relpath(mix_path, ROOT).replace('\\', '/'),
            '说明': '四层常驻层按分层目标响度 unity 相加（含一次瞬时事件层），'
                    '实测得到 unity 总线响度，再加主总线配平落到 −16 LUFS（需求 10.5）',
            '时长s': base['duration_s'],
            '声道': base['channels'],
            '峰值dBFS': base['peak_dbfs'],
            'RMS_dBFS': base['rms_dbfs'],
            'unity总线实测LUFS_I': unity.get('lufs_i'),
            'unity总线实测LUFS_M_max': unity.get('lufs_m_max'),
            '配平后实测LUFS_I': info.get('lufs_i'),
            '配平后实测LUFS_M_max': info.get('lufs_m_max'),
            'LRA_LU': info.get('lra'),
            '目标LUFS': MASTER_TARGET_LUFS,
            '主总线配平增益dB': trim,
            '总线明细': detail,
        }
        print('  mix_reference_m1.wav  %6.2fs  峰值 %6.2f dBFS  unity %s LUFS → 配平 %+.2f dB → %s LUFS'
              % (base['duration_s'], base['peak_dbfs'], unity.get('lufs_i'), trim, info.get('lufs_i')))

    # 现有电机声基素材（只读引用，写进清单供引擎侧对照）
    if os.path.exists(MOTOR_REF):
        base = measure_rms_peak(MOTOR_REF)
        info = measure_loudness(MOTOR_REF, os.path.join(MEASURE_DIR, 'ebur128_ride_40s_电机声基素材.txt'))
        manifest['电机声基素材（既有，未改动）'] = {
            '相对路径': os.path.relpath(MOTOR_REF, ROOT).replace('\\', '/'),
            '时长s': base['duration_s'], '声道': base['channels'],
            '峰值dBFS': base['peak_dbfs'], 'RMS_dBFS': base['rms_dbfs'],
            '实测LUFS_I': info.get('lufs_i'), '实测LUFS_M_max': info.get('lufs_m_max'),
            '说明': '已验证的电机声素材，web/src/audio.js 复用；本次只测不改，'
                    '引擎侧载具层按同一 30.504 Hz/(km/h) 映射实时合成',
        }

    manifest['文件'].sort(key=lambda e: (list(LAYER_DIR.keys()).index(e['层']), e['id']))
    with open(manifest_path, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)

    # 汇总 CSV
    csv_path = os.path.join(OUT_ROOT, '响度实测.csv')
    with open(csv_path, 'w', encoding='utf-8', newline='') as f:
        w = csv.writer(f, lineterminator='\n')      # 保持 LF 换行
        w.writerow(['层', 'id', '文件名', '时长s', '采样率Hz', '位深bit', '声道',
                    '峰值dBFS', 'RMS_dBFS', '实测LUFS_I', '实测LUFS_M_max', 'LRA_LU',
                    '目标LUFS', '偏差LU', '可循环', '相对路径'])
        for e in manifest['文件']:
            dev = ''
            if e.get('实测LUFS_I') is not None:
                dev = round(e['实测LUFS_I'] - e['目标LUFS'], 2)
            w.writerow([e['层'], e['id'], e['文件名'], e['时长s'], e['采样率Hz'], e['位深bit'],
                        e['声道'], e['峰值dBFS'], e['RMS_dBFS'], e['实测LUFS_I'],
                        e['实测LUFS_M_max'], e['LRA_LU'], e['目标LUFS'], dev,
                        '是' if e['可循环'] else '否', e['相对路径']])
    print('写出 %s' % os.path.relpath(manifest_path, ROOT))
    print('写出 %s' % os.path.relpath(csv_path, ROOT))


if __name__ == '__main__':
    main()
