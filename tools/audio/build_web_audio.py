#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Web 成品线音频资产构建（可复现）

把 音频/M1五层 中已验证的自制素材压缩为 Web 可直接 decodeAudioData 的 Ogg Opus，
并补充 Web 端独有的自适应配乐分轨、五段环境层与 UI 音效（全部程序化合成，原创可商用）。

输出：
  web/play/audio/*.ogg          Web 运行时加载的压缩音频（2026-12-20 起：P5.1 舒适化母带）
  web/play/audio/manifest.json  资产清单（时长/声道/码率/LUFS/峰值/循环/来源/母带记录）
验收证据（2026-12-20 声音补强起写入本轮目录，旧目录 Web音频升级-20261217 保留历史）：
  验收/M0/Web声音补强-20261220/audio-manifest.json
  验收/M0/Web声音补强-20261220/audio-demo-preview.mp3   60s 经典线离线混音样带（−24 LUFS 口径）
  验收/M0/Web声音补强-20261220/city-demo-preview.mp3    36s 城市线离线混音样带（day→dusk→night→rain）

用法：
  python tools/audio/build_web_audio.py
依赖：numpy、ffmpeg(libopus, libmp3lame 可选)
"""
import json
import math
import os
import shutil
import subprocess
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, '..', '..'))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import synth_m1_audio as m1  # 只复用纯函数；主流程有 __main__ 保护
import comfort_master as cm  # P5.1 舒适化母带（W-AUDIO-04 同步，与 Windows 端同源目标）

SR = 44100
TWO_PI = 2.0 * math.pi
OUT = os.path.join(ROOT, 'web', 'play', 'audio')
EVID = os.path.join(ROOT, '验收', 'M0', 'Web声音补强-20261220')
M1_ROOT = os.path.join(ROOT, '音频', 'M1五层')
TMP = os.path.join(ROOT, '.box-agent-scratch', 'web-audio-build')
RAW = os.path.join(TMP, 'raw')

os.makedirs(OUT, exist_ok=True)
os.makedirs(EVID, exist_ok=True)
os.makedirs(TMP, exist_ok=True)
os.makedirs(RAW, exist_ok=True)


# ---------------------------------------------------------------- 基础信号工具

def rng(seed):
    return np.random.default_rng(seed)


def n_samples(dur):
    return int(round(dur * SR))


def fft_band(x, lo=None, hi=None, tilt=0.0):
    """零相位 FFT 带通/高低通（仿 Butterworth 幅度响应），tilt 单位 dB/oct。"""
    n = x.size
    nfft = 1 << int(math.ceil(math.log2(max(n, 16))))
    spec = np.fft.rfft(x, nfft)
    f = np.fft.rfftfreq(nfft, 1.0 / SR)
    fs = np.maximum(f, 1e-3)
    mag = np.ones_like(f)
    if lo:
        mag *= 1.0 / np.sqrt(1.0 + (lo / fs) ** 4)
    if hi:
        mag *= 1.0 / np.sqrt(1.0 + (fs / hi) ** 4)
    if tilt:
        mag *= (fs / 1000.0) ** (tilt / 6.0)
    return np.fft.irfft(spec * mag, nfft)[:n]


def noise(dur, lo, hi, tilt=0.0, seed=0):
    """带通噪声，单位 RMS。"""
    n = n_samples(dur)
    w = rng(seed).normal(0.0, 1.0, n)
    y = fft_band(w, lo, hi, tilt)
    r = math.sqrt(float(np.mean(y * y))) + 1e-12
    return y / r


def stereo_noise(dur, lo, hi, tilt=0.0, seed=0, width=0.55):
    """左右去相关的立体声带通噪声。"""
    m = noise(dur, lo, hi, tilt, seed)
    l = noise(dur, lo, hi, tilt, seed + 101)
    r = noise(dur, lo, hi, tilt, seed + 202)
    return np.stack([m + width * l, m + width * r], axis=1)


def fade_loop(x, fade_dur=1.0):
    """尾部交叉淡入头部：生成 dur+fade 内容后截成 dur，保证接缝连续。"""
    f = n_samples(fade_dur)
    out = x[:-f].copy()
    w = np.linspace(0.0, 1.0, f)
    if x.ndim == 2:
        w = w[:, None]
    out[:f] = x[:f] * w + x[-f:] * (1.0 - w)
    return out


def env_ar(n, attack_s, release_s=None, curve=1.0):
    t = np.arange(n) / SR
    e = np.clip(t / max(attack_s, 1e-4), 0.0, 1.0) ** curve
    if release_s:
        e *= np.clip((n / SR - t) / max(release_s, 1e-4), 0.0, 1.0)
    return e


def env_exp(n, attack_s, decay_s):
    t = np.arange(n) / SR
    e = np.exp(-t / max(decay_s, 1e-4))
    a = min(int(attack_s * SR), n)
    if a > 1:
        e[:a] *= np.linspace(0.0, 1.0, a)
    return e


def add(buf, sig, t, gain=1.0, pan=0.0):
    """把 mono/stereo 信号混入立体声 buf（N,2）。"""
    i0 = int(round(t * SR))
    if sig.ndim == 1:
        ang = (pan + 1.0) * math.pi / 4.0
        left, right = math.cos(ang) * gain, math.sin(ang) * gain
        s = sig
    else:
        left, right = gain, gain
        s = sig
    n = buf.shape[0]
    if i0 >= n:
        return
    start_src = 0
    if i0 < 0:
        start_src = -i0
        i0 = 0
    m = min(s.shape[0] - start_src, n - i0)
    if m <= 0:
        return
    seg = s[start_src:start_src + m]
    if seg.ndim == 1:
        buf[i0:i0 + m, 0] += seg * left
        buf[i0:i0 + m, 1] += seg * right
    else:
        buf[i0:i0 + m, 0] += seg[:, 0] * left
        buf[i0:i0 + m, 1] += seg[:, 1] * right


def reverb(x, mix=0.2, dur=1.4, decay=3.5, seed=7):
    if x.ndim == 1:
        return m1.convolve_reverb(x, dur, decay, seed, mix)
    l = m1.convolve_reverb(x[:, 0].copy(), dur, decay, seed, mix)
    r = m1.convolve_reverb(x[:, 1].copy(), dur, decay, seed + 1, mix)
    return np.stack([l, r], axis=1)


def soft_clip(x, ceiling=0.92):
    return np.tanh(x / ceiling) * ceiling


def to_stereo(mono, width=0.5, seed=1):
    """用去相关侧信号扩展立体声，避免相位抵消。"""
    side = noise(mono.size / SR, 180, 6000, -1.5, seed)[:mono.size] * float(np.sqrt(np.mean(mono ** 2)) + 1e-9)
    side = side * 0.7 + np.roll(mono, int(0.011 * SR)) * 0.3
    return np.stack([mono + width * side, mono - width * side], axis=1)


# ---------------------------------------------------------------- 乐器/声音元素

def bell(freq, dur, amp=0.2, decay=0.5, partials=((1.0, 1.0), (2.0, 0.35), (3.01, 0.14), (4.2, 0.06))):
    n = n_samples(dur)
    t = np.arange(n) / SR
    y = np.zeros(n)
    for k, a in partials:
        y += a * np.sin(TWO_PI * freq * k * t + 0.13 * k) * np.exp(-t / (decay / (0.7 + 0.3 * k)))
    y *= np.minimum(1.0, t / 0.004)
    return amp * y


def bass_pluck(freq, dur, amp=0.25, decay=0.22):
    n = n_samples(dur)
    t = np.arange(n) / SR
    ph = TWO_PI * freq * t
    y = np.sin(ph) + 0.32 * np.sin(2 * ph + 0.4) + 0.12 * np.sin(3 * ph + 0.9)
    e = np.exp(-t / decay)
    a = min(int(0.008 * SR), n)
    if a > 1:
        e[:a] *= np.linspace(0.0, 1.0, a)
    rel = min(int(0.03 * SR), n)
    e[-rel:] *= np.linspace(1.0, 0.0, rel)
    return amp * y * e


def pad_note(freq, dur, amp=0.12, attack=0.5, release=0.8, seed=0):
    """暖 pad 音色：3 路微失谐的正弦/三角泛音，左右微展宽。"""
    n = n_samples(dur)
    t = np.arange(n) / SR
    out = np.zeros((n, 2))
    for k, (det, pan) in enumerate(((-0.004, -0.35), (0.0, 0.0), (0.0045, 0.35))):
        ph = TWO_PI * freq * (1.0 + det) * t + 0.7 * k
        y = np.sin(ph) + 0.18 * np.sin(2 * ph + 0.3) + 0.08 * np.sin(3 * ph + 0.8)
        ang = (pan + 1.0) * math.pi / 4.0
        out[:, 0] += y * math.cos(ang)
        out[:, 1] += y * math.sin(ang)
    e = env_ar(n, attack, release)
    out *= (amp * e)[:, None]
    return out


def mallet(freq, dur, amp=0.14, decay=0.9):
    n = n_samples(dur)
    t = np.arange(n) / SR
    y = (np.sin(TWO_PI * freq * t) + 0.28 * np.sin(TWO_PI * freq * 2.0 * t) * np.exp(-t / (decay * 0.35))
         + 0.1 * np.sin(TWO_PI * freq * 3.0 * t) * np.exp(-t / (decay * 0.2)))
    e = np.exp(-t / decay)
    a = min(int(0.006 * SR), n)
    if a > 1:
        e[:a] *= np.linspace(0.0, 1.0, a)
    return amp * y * e


def kick_soft(amp=0.2, seed=1):
    n = n_samples(0.28)
    t = np.arange(n) / SR
    f = 52.0 + 36.0 * np.exp(-t / 0.028)
    ph = TWO_PI * np.cumsum(f) / SR
    body = np.sin(ph) * np.exp(-t / 0.085)
    click = noise(0.28, 1200, 3500, -1.0, seed)[:n] * np.exp(-t / 0.004) * 0.15
    return amp * (body + click)


def rim_click(amp=0.16, seed=2):
    n = n_samples(0.12)
    t = np.arange(n) / SR
    tone = (np.sin(TWO_PI * 1750.0 * t) + 0.5 * np.sin(TWO_PI * 2900.0 * t)) * np.exp(-t / 0.018)
    nz = noise(0.12, 1800, 6500, 0.5, seed)[:n] * np.exp(-t / 0.012) * 0.55
    return amp * (tone + nz)


def snare_soft(amp=0.13, seed=3):
    n = n_samples(0.22)
    t = np.arange(n) / SR
    nz = noise(0.22, 900, 4800, -0.5, seed)[:n] * np.exp(-t / 0.095) * 0.8
    body = np.sin(TWO_PI * 188.0 * t) * np.exp(-t / 0.06) * 0.5
    return amp * (nz + body)


def shaker(amp=0.05, seed=4, open_hat=False):
    dur = 0.14 if open_hat else 0.055
    n = n_samples(dur)
    t = np.arange(n) / SR
    nz = noise(dur, 4800, 11500, 0.5, seed)[:n]
    e = np.exp(-t / (0.065 if open_hat else 0.018))
    a = min(int(0.003 * SR), n)
    if a > 1:
        e[:a] *= np.linspace(0.0, 1.0, a)
    return amp * nz * e


def metal_clink(dur=0.22, base=2600.0, amp=0.1, seed=0):
    n = n_samples(dur)
    t = np.arange(n) / SR
    y = np.zeros(n)
    for k, f in enumerate((1.0, 1.47, 2.31, 3.08)):
        y += (0.6 ** k) * np.sin(TWO_PI * base * f * t + 0.4 * k) * np.exp(-t / (0.055 / (0.7 + 0.2 * k)))
    y += noise(dur, 2000, 8000, 0.5, seed + 9)[:n] * np.exp(-t / 0.008) * 0.4
    return amp * y


def sizzle(dur=1.2, amp=0.1, seed=10):
    n = n_samples(dur)
    t = np.arange(n) / SR
    base = noise(dur, 2200, 9500, 0.8, seed)[:n]
    crackle = rng(seed + 1).random(n)
    crackle = np.where(crackle > 0.985, 1.0, 0.0)
    crackle = np.convolve(crackle, np.ones(24) / 24.0, mode='same')
    e = np.sin(np.pi * np.clip(t / dur, 0, 1)) ** 1.3
    return amp * base * (0.45 + 2.4 * crackle) * e


def chatter_layer(dur, lo, hi, seed, amp=0.08):
    """不可辨识的人群/电视说话质感：带通噪声 + 共振峰 + 音节包络。"""
    n = n_samples(dur)
    w = rng(seed).normal(0, 1, n)
    # 人工共振峰
    spec = np.fft.rfft(w)
    f = np.fft.rfftfreq(n, 1.0 / SR)
    mag = np.zeros_like(f)
    for fc, bw, g in ((520, 180, 1.0), (1180, 260, 0.7), (2100, 420, 0.4)):
        mag += g * np.exp(-0.5 * ((f - fc) / bw) ** 2)
    mag *= 1.0 / (1.0 + (f / (hi * 1.4)) ** 3)
    mag[f < lo] *= 0.2
    y = np.fft.irfft(spec * mag, n)
    y /= (np.sqrt(np.mean(y ** 2)) + 1e-12)
    # 音节包络：0.8–5 Hz 随机
    syl = fft_band(rng(seed + 5).normal(0, 1, n), 0.6, 5.0, 0.0)
    syl /= (np.sqrt(np.mean(syl ** 2)) + 1e-12)
    env = np.clip(0.48 + 0.36 * syl, 0.08, 1.3)
    return amp * y * env


# ---------------------------------------------------------------- 新 Web 分轨

def lead_note(freq, dur, amp=0.2):
    """主旋律音色：三角波为主 + 0.22 软方波润色 + 5.2 Hz 轻颤音；attack 12 ms / release 0.25 s。"""
    t = np.arange(n_samples(dur)) / SR
    ph = TWO_PI * freq * t + 0.006 * np.sin(TWO_PI * 5.2 * t)
    tri = 2.0 / np.pi * np.arcsin(np.sin(ph))
    sq = np.tanh(2.4 * np.sin(ph))
    y = (0.74 * tri + 0.20 * sq) * amp
    env = np.minimum(1.0, t / 0.012) * np.minimum(1.0, np.maximum(0.0, (dur - t) / 0.25)) ** 1.3
    return y * env


def build_music_lead_stem():
    """主旋律动机轨（2026-12-20 配乐 P0-1 补强）：90 BPM / A 小调五声 / Am7–Fmaj7–Cmaj7–G / 12 小节 32.0 s。
    第 1–4 小节呼（A5→E5→C5→D5），5–8 小节应（G5→E5→C5→A4），9–12 小节呼句抬八度收束回 A5；
    只写中高音线条（440–880 Hz 基频 + 泛音），让安静段/释放段有可辨识的记忆点，不抢低频与节奏层。"""
    bpm = 90.0
    beat = 60.0 / bpm
    bar = beat * 4
    dur = bar * 12
    gen = dur + 1.0
    n = n_samples(gen)
    buf = np.zeros((n, 2))
    A4, C5, D5, E5, G5, A5 = 440.0, 523.25, 587.33, 659.25, 783.99, 880.0
    # (小节 0 起, 拍位, 频率, 时值拍, 音量, 声像)
    motif = [
        # 呼 1–4（Am7 Fmaj7 Cmaj7 G）
        (0, 0.00, A5, 1.40, 0.26, 0.10), (0, 1.50, E5, 0.50, 0.20, -0.08), (0, 2.00, C5, 0.95, 0.22, 0.06), (0, 3.00, D5, 0.90, 0.21, -0.04),
        (1, 0.00, E5, 1.20, 0.25, 0.08), (1, 1.50, C5, 0.50, 0.19, -0.06), (1, 2.00, A4, 1.55, 0.23, 0.04),
        (2, 0.00, D5, 0.75, 0.21, 0.06), (2, 0.75, E5, 0.75, 0.22, -0.06), (2, 1.50, G5, 1.00, 0.25, 0.10), (2, 2.50, E5, 1.30, 0.22, -0.02),
        (3, 0.00, C5, 0.95, 0.22, -0.06), (3, 1.00, D5, 0.50, 0.20, 0.04), (3, 1.50, E5, 0.50, 0.20, 0.08), (3, 2.00, D5, 1.45, 0.21, -0.04),
        # 应 5–8
        (4, 0.00, G5, 1.25, 0.25, 0.10), (4, 1.25, E5, 0.50, 0.20, -0.06), (4, 1.75, D5, 0.60, 0.20, 0.04), (4, 2.50, C5, 1.30, 0.22, -0.08),
        (5, 0.00, E5, 1.00, 0.24, 0.08), (5, 1.00, C5, 0.50, 0.19, -0.06), (5, 1.50, A4, 1.75, 0.23, 0.04),
        (6, 0.00, A4, 0.75, 0.21, -0.06), (6, 0.75, C5, 0.75, 0.22, 0.04), (6, 1.50, D5, 0.50, 0.20, 0.08), (6, 2.00, E5, 1.40, 0.23, -0.04),
        (7, 0.00, G5, 1.00, 0.24, 0.10), (7, 1.00, E5, 0.75, 0.21, -0.06), (7, 1.75, D5, 0.75, 0.20, 0.04), (7, 2.50, C5, 1.20, 0.21, -0.06),
        # 呼句抬音区收束 9–12
        (8, 0.00, A5, 1.50, 0.27, 0.10), (8, 1.50, G5, 0.50, 0.21, 0.04), (8, 2.00, E5, 0.50, 0.20, -0.06), (8, 2.50, C5, 0.90, 0.22, 0.02),
        (9, 0.00, D5, 0.50, 0.21, 0.04), (9, 0.50, E5, 0.50, 0.21, 0.08), (9, 1.00, G5, 0.50, 0.22, 0.10), (9, 1.50, A5, 1.50, 0.27, 0.06), (9, 3.00, G5, 0.75, 0.22, -0.04),
        (10, 0.00, E5, 0.75, 0.22, -0.06), (10, 0.75, G5, 0.75, 0.23, 0.06), (10, 1.50, A5, 0.75, 0.26, 0.10), (10, 2.25, G5, 0.50, 0.21, 0.0), (10, 2.75, E5, 1.10, 0.21, -0.06),
        (11, 0.00, A5, 2.65, 0.28, 0.06), (11, 2.75, E5, 0.50, 0.19, -0.04), (11, 3.25, D5, 0.65, 0.18, 0.0),
    ]
    for bar_i, pos, freq, beats, amp, pan in motif:
        y = lead_note(freq, beats * beat + 0.12, amp)
        add(buf, y, bar_i * bar + pos * beat, 1.0, pan)
        # 轻微低八度衬底（呼句更厚，不喧宾夺主）
        if bar_i in (0, 4, 8, 11) and pos == 0.0:
            add(buf, lead_note(freq * 0.5, beats * beat * 0.85, amp * 0.30), bar_i * bar + pos * beat + 0.02, 1.0, -pan)
    # 附点八分延迟回声（0.5 s）营造街区空间感
    d = int(0.5 * SR)
    echo = np.zeros_like(buf)
    echo[d:] = buf[:-d] * 0.20
    buf = buf + echo
    buf = reverb(buf, mix=0.16, dur=1.6, decay=3.0, seed=911)
    return fade_loop(buf, 1.0)


def seamless_loop_array(x, fade_s=0.22):
    """循环端点零化（保持 32.0 s 长度与 90 BPM 对齐）：两端各做 fade_s 余弦渐变到 0，
    消除源 wav 在 32 s 截断处的波形跳变（main 11.7 / tension 56.4 接缝比）。
    注：不能用「尾叠头」缩短长度，否则该层与其余 4 层每循环漂移 fade_s，破坏同锚点同步。"""
    k = int(fade_s * SR)
    n = x.shape[0]
    y = x.copy()
    ramp = 0.5 * (1.0 - np.cos(np.linspace(0.0, np.pi, k, dtype=np.float64)))
    if y.ndim == 2:
        ramp = ramp[:, None]
    y[:k] *= ramp
    y[n - k:] *= ramp[::-1]
    return y


def build_music_rhythm_stem():
    """拥挤路段节奏层：90 BPM / 12 小节 / Am–F–C–G，与主循环、紧张层同速同调。
    只放主循环没有的：snare/rim（2、4 拍）、16 分 shaker、带切分的短促 bass、黑胶底噪。"""
    bpm = 90.0
    beat = 60.0 / bpm
    bar = beat * 4
    dur = bar * 12  # 32.0 s
    gen = dur + 1.0
    n = n_samples(gen)
    buf = np.zeros((n, 2))
    roots = [55.0, 43.65, 65.41, 49.0]  # A1 F1 C2 G1
    for b in range(12):
        t0 = b * bar
        root = roots[b % 4]
        # bass 切分：根音 / 五度 / 八度 / 经过音
        pattern = [(0.0, 1.0, 0.62, 0.22), (0.75, 1.0, 0.28, 0.13), (1.5, 1.5, 0.3, 0.12),
                   (2.5, 1.0, 0.4, 0.16), (3.0, 1.5, 0.36, 0.14), (3.75, 1.25, 0.24, 0.1)]
        for pos, mul, ln, amp in pattern:
            y = bass_pluck(root * mul, ln, amp)
            add(buf, y, t0 + pos * beat, 1.0, 0.0)
        # 2、4 拍：rim + 轻 snare
        for pos in (1.0, 3.0):
            add(buf, rim_click(0.15, seed=31 + b), t0 + pos * beat, 1.0, 0.18)
            add(buf, snare_soft(0.10, seed=71 + b), t0 + pos * beat, 1.0, -0.12)
        # 第 4 拍前半拍加一个软 kick 补切分（不与主循环 1/3 拍冲突）
        add(buf, kick_soft(0.14, seed=13 + b), t0 + 2.5 * beat, 1.0, 0.0)
        # 16 分 shaker，反拍重音
        for s in range(16):
            acc = 1.0 if s % 4 == 2 else (0.7 if s % 2 == 0 else 0.42)
            add(buf, shaker(0.048 * acc, seed=100 + b * 16 + s), t0 + s * beat / 4.0, 1.0, 0.25 if s % 2 else -0.2)
        # 2、4 拍后的开镲
        add(buf, shaker(0.045, seed=500 + b, open_hat=True), t0 + 1.5 * beat, 1.0, -0.3)
        add(buf, shaker(0.04, seed=520 + b, open_hat=True), t0 + 3.5 * beat, 1.0, 0.3)
    # 黑胶底噪 / 磁带嘶声
    hiss = stereo_noise(gen, 500, 6000, -2.0, 701, 0.5) * 0.006
    buf += hiss
    crackle = np.zeros((n, 2))
    r = rng(702)
    for _ in range(int(gen * 11)):
        i = int(r.integers(0, n - 80))
        amp = 0.012 + 0.02 * r.random()
        s = np.hanning(80) * r.normal(0, 1, 80) * amp
        crackle[i:i + 80, 0] += s
        crackle[i:i + 80, 1] += s * (0.6 + 0.4 * r.random())
    buf += crackle
    x = fade_loop(buf, 1.0)
    return x


def build_music_release_stem():
    """释放/到家层：无鼓暖 pad + 五声铃音 + 空气感 shimmer，90 BPM / 12 小节 / Am–F–C–G。"""
    bpm = 90.0
    beat = 60.0 / bpm
    bar = beat * 4
    dur = bar * 12
    gen = dur + 1.0
    n = n_samples(gen)
    buf = np.zeros((n, 2))
    chords = [
        [220.0, 261.63, 329.63, 392.0],     # Am7
        [174.61, 220.0, 261.63, 349.23],    # Fmaj7
        [130.81, 196.0, 246.94, 329.63],    # Cmaj7
        [196.0, 246.94, 293.66, 392.0],     # G
    ]
    for b in range(13):  # 13 小节为了尾部交叉淡入
        t0 = b * bar
        ch = chords[b % 4]
        # 暖 pad：每和弦 4 音，跨小节叠 0.35 s 保证连接
        for i, f in enumerate(ch):
            note = pad_note(f, bar + 0.55, amp=0.075 if i else 0.085, attack=0.55, release=0.85, seed=b * 7 + i)
            add(buf, note, t0 - 0.18, 1.0, 0.0)
        # 低八度软垫
        low = pad_note(ch[0] * 0.5, bar + 0.5, amp=0.06, attack=0.6, release=0.8, seed=b + 100)
        add(buf, low, t0 - 0.1, 1.0, 0.0)
        # 五声铃音：稀疏落点
        penta = [440.0, 523.25, 587.33, 659.25, 783.99, 880.0]
        for j, pos in enumerate((0.5, 1.5, 2.75)):
            f = penta[(b * 3 + j * 2) % len(penta)]
            note = mallet(f, 2.0, amp=0.075 if j else 0.09, decay=0.9)
            add(buf, note, t0 + pos * beat, 1.0, (-0.35, 0.35, 0.1)[j])
    # 空气感 shimmer
    air = stereo_noise(gen, 1400, 5200, 0.5, 801, 0.7) * 0.009
    t = np.arange(n) / SR
    air *= (0.65 + 0.35 * np.sin(TWO_PI * t / 4.0))[:, None]
    buf += air
    x = reverb(buf, mix=0.20, dur=1.8, decay=3.0, seed=803)
    x = fade_loop(x, 1.0)
    return x


# ---------------------------------------------------------------- 新环境层

def build_amb_office_park():
    """S1 写字楼园区：空调/机房低鸣、远处城市、偶发门禁滴声与电梯到达提示音。"""
    dur = 30.0
    gen = dur + 1.0
    n = n_samples(gen)
    buf = np.zeros((n, 2))
    # 低频机组嗡鸣
    t = np.arange(n) / SR
    hum = 0.05 * np.sin(TWO_PI * 50.0 * t) + 0.03 * np.sin(TWO_PI * 100.0 * t + 0.4) + 0.015 * np.sin(TWO_PI * 150.0 * t)
    hum *= 0.75 + 0.25 * np.sin(TWO_PI * t / 7.5)
    buf += to_stereo(hum, 0.35, 11)
    # 通风噪声
    hvac = stereo_noise(gen, 120, 1100, -2.0, 21, 0.6) * 0.06
    hvac *= (0.8 + 0.2 * np.sin(TWO_PI * np.arange(n) / SR / 9.0))[:, None]
    buf += hvac
    # 远处车流
    buf += stereo_noise(gen, 80, 700, -2.5, 22, 0.5) * 0.035
    # 偶发门禁滴声与电梯到达提示
    for tt, freq, pan in ((4.6, 1175.0, -0.35), (4.86, 1175.0, -0.35), (12.2, 988.0, 0.4), (19.4, 1318.5, -0.2)):
        y = bell(freq, 0.25, amp=0.035, decay=0.1)
        add(buf, y, tt, 1.0, pan)
    for tt, pan in ((8.8, 0.15), (23.5, -0.15)):
        for j, f in enumerate((783.99, 1046.5, 1318.5)):
            add(buf, bell(f, 0.8, amp=0.045, decay=0.45), tt + j * 0.16, 1.0, pan)
    x = fade_loop(buf, 1.0)
    return x


def build_amb_market_street():
    """S4 电子市场步行街：人群嘈杂、炒锅/铁板、金属碰撞与街面底噪。"""
    dur = 30.0
    gen = dur + 1.0
    n = n_samples(gen)
    buf = np.zeros((n, 2))
    # 三路人声底：左右不同人声
    for i, (seed, pan, lo, hi) in enumerate(((31, -0.35, 280, 2300), (32, 0.3, 320, 2600), (33, 0.0, 220, 1900))):
        voice = chatter_layer(gen, lo, hi, seed, 0.055 if i < 2 else 0.04)
        add(buf, voice, 0.0, 1.0, pan)
    # 街面低频
    buf += stereo_noise(gen, 60, 500, -2.0, 34, 0.5) * 0.05
    # 炒锅/铁板油爆
    for tt, pan, seed, ln in ((2.6, -0.45, 41, 1.5), (10.8, 0.4, 42, 1.8), (18.4, -0.2, 43, 1.3), (25.2, 0.3, 44, 1.6)):
        s = sizzle(ln, 0.075, seed)
        add(buf, s, tt, 1.0, pan)
    # 金属碰撞（勺/锅/拖车）
    for tt, pan, base, seed in ((5.4, 0.25, 2400, 51), (5.62, 0.35, 3100, 52), (13.9, -0.4, 2100, 53), (22.1, 0.1, 2800, 54), (28.0, -0.3, 2500, 55)):
        add(buf, metal_clink(0.22, base, 0.05, seed), tt, 1.0, pan)
    # 远处店铺音乐闷响（低频脉冲，很轻）
    beat = 0.6
    for b in range(int(gen / beat)):
        tt = 3.0 + b * beat
        if tt > gen - 1:
            break
        if 3.0 <= tt <= 8.0 or 16.0 <= tt <= 20.0:
            k = fft_band(np.hanning(n_samples(0.2)) * np.sin(TWO_PI * 95.0 * np.arange(n_samples(0.2)) / SR), 50, 300, 0.0)
            add(buf, k, tt, 0.018, 0.3)
    x = fade_loop(buf, 1.0)
    return x


def build_amb_village_alley():
    """S5 白石洲深巷：空调外机、麻将牌、远处电视、炒菜与夜巷底噪。"""
    dur = 30.0
    gen = dur + 1.0
    n = n_samples(gen)
    buf = np.zeros((n, 2))
    t = np.arange(n) / SR
    # 三台空调外机（不同基频、不同循环周期）
    for f0, pan, period, on, phase, seed in ((98.0, -0.45, 10.0, 7.0, 0.0, 61),
                                            (121.0, 0.4, 15.0, 10.0, 2.0, 62),
                                            (147.0, 0.05, 6.0, 4.0, 1.0, 63)):
        y = np.zeros(n)
        for k, a in ((1, 1.0), (2, 0.35), (3, 0.15), (0.5, 0.2)):
            fm = np.where(np.abs(np.sin(TWO_PI * t / period + phase)) < 0.5, 0.35, 1.0)  # 半频拍/转速起伏
            y += a * np.sin(TWO_PI * f0 * k * t * (1 + 0.002 * k)) * fm
        cyc = np.sin(TWO_PI * (t / period + phase / TWO_PI))
        gate = np.clip((cyc - 0.15) * 6.0, 0.0, 1.0)  # 运转段 on/period
        gate = np.clip(gate * on / (period * 0.5), 0.0, 1.0)
        env = 0.1 + 0.9 * gate
        y *= env
        nz = noise(gen, 180, 1200, -1.5, seed)[:n] * env * 0.25
        add(buf, y * 0.02 + nz * 0.075, 0.0, 1.0, pan)
    # 夜巷底噪 / 远处车流
    buf += stereo_noise(gen, 45, 420, -2.5, 64, 0.45) * 0.048
    # 远处电视 / 人声
    tv = chatter_layer(gen, 300, 1900, 65, 0.032)
    add(buf, tv, 0.0, 1.0, 0.5)
    # 麻将牌碰撞（成簇）
    for cluster_t, pan in ((6.4, -0.3), (17.2, 0.3), (25.8, -0.1)):
        for j in range(6):
            tt = cluster_t + j * 0.09 + (0.03 if j % 2 else 0.0)
            add(buf, metal_clink(0.09, 1700 + 500 * (j % 3), 0.04, 70 + j), tt, 1.0, pan + 0.05 * j)
    # 炒菜声
    for tt, pan, seed in ((12.8, -0.35, 81), (21.4, 0.25, 82)):
        add(buf, sizzle(1.6, 0.06, seed), tt, 1.0, pan)
    # 滴水 / 充电器滋滋（低频小细节）
    for tt, pan in ((3.2, 0.2), (9.9, -0.25), (20.3, 0.1)):
        add(buf, bell(1900.0, 0.14, 0.025, 0.04), tt, 1.0, pan)
    x = fade_loop(buf, 1.0)
    return x


def build_thunder(seed=901, dur=4.5, crack=0.35, amp=1.0):
    n = n_samples(dur)
    t = np.arange(n) / SR
    # 初始炸裂
    c = noise(0.5, 700, 4500, -0.5, seed)[:n_samples(0.5)] * np.exp(-np.arange(n_samples(0.5)) / SR / 0.06) * crack
    # 滚动低频
    low = noise(dur, 22, 150, -1.0, seed + 1) * (0.55 + 0.45 * np.clip(np.sin(TWO_PI * t * 0.8 + 0.5), 0, 1))
    low2 = noise(dur, 60, 320, -1.5, seed + 2) * np.exp(-t / 1.9) * 0.5
    env = np.minimum(1.0, t / 0.08) * np.exp(-t / 1.8)
    mono = low * env + low2 * env
    mono[:c.size] += c
    st = to_stereo(mono, 0.7, seed + 3)
    st = reverb(st, mix=0.25, dur=2.0, decay=2.0, seed=seed + 4)
    return amp * st


def build_ui_click():
    n = n_samples(0.085)
    t = np.arange(n) / SR
    y = np.sin(TWO_PI * 760.0 * t) * np.exp(-t / 0.014) * 0.5 + np.sin(TWO_PI * 380.0 * t) * np.exp(-t / 0.02) * 0.2
    y += noise(0.085, 2400, 7000, 0.5, 901)[:n] * np.exp(-t / 0.005) * 0.25
    y[:int(0.003 * SR)] *= np.linspace(0, 1, int(0.003 * SR))
    return y


def build_ui_confirm():
    n = n_samples(0.6)
    buf = np.zeros((n, 2))
    add(buf, bell(880.0, 0.45, amp=0.23, decay=0.22), 0.0, 1.0, 0.0)
    add(buf, bell(1318.5, 0.5, amp=0.2, decay=0.3), 0.095, 1.0, 0.15)
    add(buf, bell(1760.0, 0.45, amp=0.07, decay=0.24), 0.095, 1.0, -0.15)
    x = reverb(buf, mix=0.16, dur=0.9, decay=4.0, seed=902)
    return x


def build_ui_back():
    n = n_samples(0.34)
    buf = np.zeros((n, 2))
    add(buf, mallet(659.25, 0.25, amp=0.23, decay=0.12), 0.0, 1.0, 0.0)
    add(buf, mallet(440.0, 0.28, amp=0.21, decay=0.16), 0.085, 1.0, 0.0)
    return buf


def build_photo_shutter():
    n = n_samples(0.42)
    buf = np.zeros((n, 2))
    t1 = np.arange(n_samples(0.08)) / SR
    click1 = noise(0.08, 1800, 7500, 0.5, 903)[:t1.size] * np.exp(-t1 / 0.008) * 0.85
    add(buf, click1, 0.0, 1.0, 0.0)
    t2 = np.arange(n_samples(0.12)) / SR
    clack = (np.sin(TWO_PI * 420.0 * t2) * np.exp(-t2 / 0.03) * 0.4
             + noise(0.12, 500, 2800, -0.3, 904)[:t2.size] * np.exp(-t2 / 0.016) * 0.5)
    add(buf, clack, 0.085, 1.0, 0.0)
    t3 = np.arange(n_samples(0.2)) / SR
    whir = noise(0.2, 2800, 6500, 0.2, 905)[:t3.size] * np.exp(-t3 / 0.07) * (0.5 + 0.5 * np.sin(TWO_PI * 96.0 * t3)) * 0.12
    add(buf, whir, 0.17, 1.0, 0.0)
    return buf


# ---------------------------------------------------------------- 2026-12-20 声音补强：80 事件缺口 + 城市线交互音效
# 设计依据：验收/M0/Web声音补强-20261220/专家/04-交互音效-覆盖审查与cue表.md 第 5、6 节。
# 全部为项目自有程序化合成（numpy，无第三方采样）；单个构建器返回 mono 或 stereo 浮点数组。

def _sweep(f0, f1, dur, curve=1.0):
    t = np.arange(n_samples(dur)) / SR
    return f0 * (f1 / max(f0, 1e-6)) ** (np.clip(t / max(dur, 1e-6), 0, 1) ** curve)


def _wood_knock(freq=200.0, dur=0.22, amp=1.0, seed=1):
    t = np.arange(n_samples(dur)) / SR
    n = t.size
    y = (np.sin(TWO_PI * freq * t) * np.exp(-t / 0.045) + 0.5 * np.sin(TWO_PI * freq * 2.07 * t) * np.exp(-t / 0.028)
         + 0.25 * np.sin(TWO_PI * freq * 3.4 * t) * np.exp(-t / 0.016))
    y += noise(dur, 900, 5200, 0.2, seed)[:n] * np.exp(-t / 0.006) * 0.55
    a = min(int(0.002 * SR), n)
    y[:a] *= np.linspace(0, 1, a)
    return amp * y


def _clack(dur=0.1, lo=1200, hi=6000, decay=0.012, amp=1.0, seed=1):
    n = n_samples(dur); t = np.arange(n) / SR
    y = noise(dur, lo, hi, 0.0, seed)[:n] * np.exp(-t / decay)
    a = min(int(0.0015 * SR), n)
    y[:a] *= np.linspace(0, 1, a)
    return amp * y


def _stereo_or_mono(buf, width=0.35, seed=1):
    return to_stereo(buf, width, seed) if buf.ndim == 1 else buf


def build_ev_w04_humid_fog():
    dur = 1.6; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    hum = 0.10 * np.sin(TWO_PI * 120.0 * t) * (0.55 + 0.45 * np.sin(TWO_PI * t / 1.6)) * env_ar(n, 0.25, 0.45)
    add(buf, hum, 0.0, 1.0, 0.0)
    add(buf, stereo_noise(dur, 90, 600, -2.5, 4101, 0.5) * 0.05 * env_ar(n, 0.3, 0.5)[:, None], 0.0, 1.0, 0.0)
    for i, (tt, pan) in enumerate(((0.18, -0.4), (0.46, 0.35), (0.74, -0.1), (1.02, 0.45), (1.28, -0.3))):
        t0 = np.arange(n_samples(0.14)) / SR
        drop = np.sin(TWO_PI * np.cumsum(_sweep(2100.0, 2500.0, 0.14)) / SR) * np.exp(-t0 / 0.03) * 0.12
        add(buf, drop, tt, 1.0, pan)
    return buf


def build_ev_w05_heat_haze():
    dur = 1.6; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    hum = 0.09 * np.sin(TWO_PI * 90.0 * t) * (0.7 + 0.3 * np.sin(TWO_PI * t / 0.8)) * env_ar(n, 0.3, 0.5)
    add(buf, hum, 0.0, 1.0, 0.0)
    for i, (fq, pan) in enumerate(((5200.0, -0.35), (5450.0, 0.3))):
        trem = 0.5 + 0.5 * np.sin(TWO_PI * (36.0 + 4 * i) * t)
        y = np.sin(TWO_PI * fq * t) * trem * env_ar(n, 0.35, 0.55) * 0.045
        add(buf, y, 0.0, 1.0, pan)
    return buf


def build_ev_w08_typhoon_alert():
    dur = 1.8; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    k = np.clip(t / dur, 0, 1)
    lo_band = noise(dur, 220, 450, -1.0, 4111)[:n]
    hi_band = noise(dur, 420, 950, -1.2, 4112)[:n]
    wind = (lo_band * (1 - k) + hi_band * k) * (0.55 + 0.45 * np.sin(TWO_PI * t * 0.9 + 0.3)) * env_ar(n, 0.3, 0.6)
    add(buf, wind * 0.16, 0.0, 1.0, -0.15)
    for tt, pan, seed in ((0.34, 0.4, 4113), (0.62, -0.35, 4114), (0.98, 0.25, 4115), (1.3, -0.2, 4116)):
        flap = noise(0.16, 350, 2600, -0.6, seed)[:n_samples(0.16)] * env_exp(n_samples(0.16), 0.012, 0.05)
        add(buf, flap, tt, 0.12, pan)
    return buf


def build_ev_w09_cold_wind():
    dur = 1.6; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    gust = noise(dur, 150, 320, -1.2, 4121)[:n] * (0.45 + 0.55 * np.sin(TWO_PI * t / 1.1 + 0.4) ** 2) * env_ar(n, 0.3, 0.5)
    add(buf, gust * 0.16, 0.0, 1.0, 0.0)
    wh = noise(dur, 1500, 2200, 0.6, 4122)[:n] * (0.4 + 0.6 * np.sin(TWO_PI * t * 1.7) ** 2) * env_ar(n, 0.45, 0.6)
    add(buf, wh * 0.07, 0.0, 1.0, 0.3)
    return buf


def build_ev_a07_skid_line():
    dur = 1.0; n = n_samples(dur); t = np.arange(n) / SR
    k = np.clip(t / dur, 0, 1)
    skid = (noise(dur, 300, 900, -0.6, 4131)[:n] * (1 - k) + noise(dur, 700, 1400, -0.4, 4132)[:n] * k)
    skid *= (0.7 + 0.3 * np.sin(TWO_PI * 28.0 * t)) * env_ar(n, 0.02, 0.25)
    buf = np.zeros((n, 2))
    add(buf, skid * 0.17, 0.0, 1.0, -0.1)
    for tt in (0.08, 0.42):
        th = np.sin(TWO_PI * 82.0 * t[:n_samples(0.26)]) * env_exp(n_samples(0.26), 0.006, 0.07) * 0.14
        add(buf, th, tt, 1.0, 0.05)
    return buf


def build_ev_a08_soft_brake():
    dur = 0.9; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    fric = noise(dur, 1800, 5200, 0.3, 4141)[:n] * (0.25 + 0.75 * np.sin(np.pi * np.clip(t / 0.55, 0, 1)) ** 2) * env_ar(n, 0.03, 0.3)
    add(buf, fric * 0.09, 0.0, 1.0, 0.0)
    add(buf, _clack(0.12, 600, 2400, 0.02, 0.2, 4142), 0.58, 1.0, 0.15)
    return buf


def build_ev_p11_umbrella():
    dur = 0.8; n = n_samples(dur)
    buf = np.zeros((n, 2))
    shake = noise(0.25, 2400, 7500, 0.5, 4151)[:n_samples(0.25)] * env_exp(n_samples(0.25), 0.01, 0.07) * (0.6 + 0.4 * np.sign(np.sin(TWO_PI * 42.0 * np.arange(n_samples(0.25)) / SR)))
    add(buf, shake * 0.2, 0.02, 1.0, 0.0)
    add(buf, bell(659.25, 0.22, 0.12, 0.12), 0.34, 1.0, -0.1)
    add(buf, bell(880.0, 0.3, 0.10, 0.16), 0.46, 1.0, 0.1)
    return buf


def build_ev_p12_chestnut():
    dur = 1.2; n = n_samples(dur)
    buf = np.zeros((n, 2))
    for tt, pan, seed in ((0.04, -0.2, 4161), (0.16, 0.25, 4162), (0.32, -0.1, 4163), (0.46, 0.15, 4164), (0.66, 0.0, 4165)):
        g = noise(0.07, 1400, 4200, -0.4, seed)[:n_samples(0.07)] * env_exp(n_samples(0.07), 0.003, 0.018)
        add(buf, g * 0.28, tt, 1.0, pan)
    bag = noise(dur, 3200, 7800, 0.6, 4166)[:n] * (0.5 + 0.5 * np.sin(TWO_PI * 5.5 * np.arange(n) / SR) ** 2) * env_ar(n, 0.15, 0.35)
    add(buf, bag * 0.06, 0.0, 1.0, 0.1)
    return buf


def build_ev_f08_cicada():
    dur = 2.0; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    e = env_ar(n, 0.25, 0.7)
    for fq, rate, pan, amp in ((5000.0, 118.0, -0.3, 0.07), (5320.0, 122.0, 0.25, 0.055), (5620.0, 114.0, 0.05, 0.045)):
        trem = (0.5 + 0.5 * np.sin(TWO_PI * rate * t)) ** 2
        y = (np.sin(TWO_PI * fq * t) + 0.3 * np.sin(TWO_PI * fq * 2.0 * t)) * trem * e * amp
        add(buf, y, 0.0, 1.0, pan)
    return buf


def build_ev_f11_hotpot():
    dur = 1.8; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    add(buf, metal_clink(0.25, 1700.0, 0.14, 4171), 0.03, 1.0, -0.25)
    add(buf, metal_clink(0.25, 2050.0, 0.12, 4172), 0.24, 1.0, 0.25)
    steam = noise(dur, 2800, 9000, 0.5, 4173)[:n] * env_ar(n, 0.2, 0.55) * (0.6 + 0.4 * np.sin(TWO_PI * 3.2 * t) ** 2)
    add(buf, steam * 0.10, 0.2, 1.0, 0.0)
    add(buf, chatter_layer(dur, 180, 1500, 4174, 0.045), 0.0, 1.0, 0.0)
    return buf


def build_ev_t11_water_mist():
    dur = 0.9; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    k = np.clip(t / dur, 0, 1)
    mist = noise(dur, 1800, 5200, 0.2, 4181)[:n] * (1 - k) + noise(dur, 3200, 7800, 0.5, 4182)[:n] * k
    mist *= np.sin(np.pi * np.clip(t / dur, 0, 1)) ** 1.4
    add(buf, mist * 0.16, 0.0, 1.0, -0.3)
    for j, fq in enumerate((659.25, 880.0)):
        n2 = n_samples(0.2); t2 = np.arange(n2) / SR
        sq = np.sign(np.sin(TWO_PI * fq * t2)) * env_exp(n2, 0.01, 0.07) * 0.05
        add(buf, sq, 0.12 + j * 0.24, 1.0, 0.35)
    return buf


def build_ev_t12_reverse_beep():
    dur = 0.8; n = n_samples(dur)
    buf = np.zeros((n, 2))
    for j, tt in enumerate((0.02, 0.28, 0.54)):
        n2 = n_samples(0.16); t2 = np.arange(n2) / SR
        fq = 880.0 if j % 2 == 0 else 1040.0
        sq = np.sign(np.sin(TWO_PI * fq * t2)) * env_ar(n2, 0.008, 0.03) * 0.085
        add(buf, sq, tt, 1.0, 0.12)
    return buf


def build_ev_t13_bus_pass():
    dur = 1.6; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    e = np.exp(-0.5 * ((t - 0.72) / 0.34) ** 2)
    low = noise(dur, 55, 130, -1.0, 4191)[:n] * e * 0.34
    mid = noise(dur, 140, 520, -1.4, 4192)[:n] * e * 0.14
    pan = np.clip((t - 0.72) / 0.6, -1, 1) * 0.55
    ang = (pan + 1.0) * np.pi / 4.0
    sig = low + mid
    buf[:, 0] += sig * np.cos(ang)
    buf[:, 1] += sig * np.sin(ang)
    return buf


def build_ev_t14_tunnel_echo():
    dur = 1.4; n = n_samples(dur); t = np.arange(n) / SR
    mono = np.zeros(n)
    f = _sweep(420.0, 240.0, 0.45, 0.8)
    src = np.sin(TWO_PI * np.cumsum(f) / SR) * env_exp(n_samples(0.45), 0.02, 0.16) * 0.16
    mono[:src.size] += src
    mono[:n_samples(0.3)] += noise(0.3, 600, 2600, -0.5, 4201)[:n_samples(0.3)] * env_exp(n_samples(0.3), 0.01, 0.05) * 0.09
    wet = reverb(mono, mix=0.55, dur=1.2, decay=2.6, seed=4202)
    return np.stack([wet, wet], axis=1) if wet.ndim == 1 else wet


def build_ev_t15_hard_brake():
    dur = 1.2; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    f = _sweep(2350.0, 1750.0, 0.65, 0.7)
    sq = (np.sin(TWO_PI * np.cumsum(f) / SR) * 0.6 + 0.25 * np.sign(np.sin(TWO_PI * np.cumsum(f) / SR))) * env_exp(n_samples(0.65), 0.015, 0.28) * 0.10
    add(buf, sq, 0.0, 1.0, 0.0)
    add(buf, _wood_knock(150.0, 0.3, 0.22, 4211), 0.62, 1.0, -0.25)
    add(buf, _wood_knock(120.0, 0.3, 0.18, 4212), 0.8, 1.0, 0.25)
    return buf


def build_ev_r09_flag_knock():
    dur = 0.7; buf = np.zeros((n_samples(dur), 2))
    add(buf, _wood_knock(205.0, 0.24, 0.30, 4221), 0.02, 1.0, -0.15)
    add(buf, _wood_knock(190.0, 0.24, 0.24, 4222), 0.2, 1.0, 0.15)
    return buf


def build_ev_r10_headlight_on():
    dur = 0.6; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    add(buf, _clack(0.06, 1500, 6500, 0.008, 0.45, 4231), 0.02, 1.0, 0.0)
    add(buf, _clack(0.05, 1100, 4800, 0.007, 0.30, 4232), 0.085, 1.0, 0.0)
    hum = np.sin(TWO_PI * 120.0 * t) * env_ar(n, 0.04, 0.25) * 0.065
    add(buf, hum, 0.1, 1.0, 0.0)
    return buf


def build_ev_r11_bag_jiggle():
    dur = 0.9; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    rub = noise(dur, 180, 760, -1.5, 4241)[:n] * (0.5 + 0.5 * np.sin(TWO_PI * 5.0 * t) ** 2) * env_ar(n, 0.08, 0.3)
    add(buf, rub * 0.14, 0.0, 1.0, 0.0)
    for tt in (0.06, 0.3, 0.56):
        add(buf, _wood_knock(112.0, 0.16, 0.14, 4242), tt, 1.0, 0.1)
    return buf


def build_ev_w10_heatwave():
    dur = 1.4; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    hum = (0.07 * np.sin(TWO_PI * 84.0 * t) + 0.04 * np.sin(TWO_PI * 168.0 * t)) * env_ar(n, 0.3, 0.45)
    add(buf, hum, 0.0, 1.0, 0.0)
    add(buf, stereo_noise(dur, 120, 700, -2.0, 4251, 0.5) * 0.04 * env_ar(n, 0.3, 0.45)[:, None], 0.0, 1.0, 0.0)
    for fq, rate, pan in ((5200.0, 120.0, -0.3), (5480.0, 126.0, 0.3)):
        y = np.sin(TWO_PI * fq * t) * (0.5 + 0.5 * np.sin(TWO_PI * rate * t)) ** 2 * env_ar(n, 0.4, 0.55) * 0.032
        add(buf, y, 0.0, 1.0, pan)
    return buf


def build_ev_w11_crosswind():
    dur = 1.4; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    e = np.exp(-0.5 * ((t - 0.32) / 0.16) ** 2)
    gust = noise(dur, 240, 1500, -1.0, 4261)[:n] * e
    add(buf, gust * 0.19, 0.0, 1.0, 0.15)
    add(buf, _wood_knock(170.0, 0.3, 0.22, 4262), 0.66, 1.0, -0.3)
    add(buf, metal_clink(0.2, 1900.0, 0.06, 4263), 0.74, 1.0, -0.3)
    return buf


def build_ev_w12_cold_rain():
    dur = 1.6; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    r = rng(4271); imp = (r.random(n) > 0.9975).astype(float) * r.uniform(0.3, 1.0, n)
    imp = np.convolve(imp, np.exp(-np.arange(48) / 10.0), mode='same')
    rain = noise(dur, 2600, 8200, 0.5, 4272)[:n] * (0.35 + 2.2 * imp) * env_ar(n, 0.2, 0.45)
    add(buf, rain * 0.13, 0.0, 1.0, 0.0)
    wind = noise(dur, 140, 420, -1.4, 4273)[:n] * (0.4 + 0.6 * np.sin(TWO_PI * t / 1.2) ** 2) * env_ar(n, 0.3, 0.5)
    add(buf, wind * 0.09, 0.0, 1.0, -0.2)
    return buf


def build_ev_p13_square_dance():
    dur = 1.6; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    for tt in (0.06, 0.5, 0.94, 1.38):
        k = kick_soft(0.17, seed=int(tt * 100) + 4281)
        add(buf, k, tt, 0.75, -0.25)
    add(buf, chatter_layer(dur, 200, 1500, 4282, 0.055), 0.0, 0.8, -0.2)
    dance = noise(dur, 250, 2200, -1.2, 4283)[:n] * (0.6 + 0.4 * np.sin(TWO_PI * 4.3 * t) ** 2) * env_ar(n, 0.25, 0.45)
    add(buf, dance * 0.045, 0.0, 0.7, -0.2)
    return reverb(buf, mix=0.14, dur=0.9, decay=3.2, seed=4284) * 0.85


def build_ev_p14_chess():
    dur = 1.0; n = n_samples(dur)
    buf = np.zeros((n, 2))
    add(buf, _wood_knock(260.0, 0.18, 0.34, 4291), 0.03, 1.0, -0.1)
    add(buf, chatter_layer(dur, 180, 1800, 4292, 0.035), 0.0, 1.0, 0.0)
    return buf


def build_ev_p15_sign_lamp():
    dur = 0.9; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    add(buf, metal_clink(0.16, 3100.0, 0.12, 4301), 0.02, 1.0, 0.2)
    hum = (np.sin(TWO_PI * 150.0 * t) + 0.3 * np.sin(TWO_PI * 300.0 * t)) * env_ar(n, 0.08, 0.35) * 0.07
    add(buf, hum, 0.12, 1.0, 0.0)
    return buf


def build_ev_p17_roller_shutter():
    dur = 1.4; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    n1 = n_samples(0.62); t1 = np.arange(n1) / SR
    rattle = noise(0.62, 500, 4200, 0.0, 4311)[:n1] * (0.55 + 0.45 * np.sign(np.sin(TWO_PI * 16.0 * t1))) * env_ar(n1, 0.04, 0.12)
    add(buf, rattle * 0.2, 0.04, 1.0, 0.0)
    add(buf, _clack(0.14, 450, 3000, 0.02, 0.5, 4312), 0.78, 1.0, 0.0)
    add(buf, metal_clink(0.26, 2400.0, 0.10, 4313), 0.8, 1.0, 0.1)
    return buf


def build_ev_a09_nav_freeze():
    dur = 1.2; buf = np.zeros((n_samples(dur), 2))
    for j, tt in enumerate((0.04, 0.30, 0.62)):
        n2 = n_samples(0.11); t2 = np.arange(n2) / SR
        y = np.sign(np.sin(TWO_PI * (760.0 if j != 2 else 520.0) * t2)) * env_ar(n2, 0.006, 0.025) * 0.075
        add(buf, y, tt, 1.0, 0.0)
    add(buf, _clack(0.08, 900, 3600, 0.012, 0.26, 4321), 0.92, 1.0, 0.0)
    return buf


def build_ev_a10_raincoat_jammed():
    dur = 1.2; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    k = np.clip(t / 0.62, 0, 1)
    fab = noise(dur, 700, 2600, -0.4, 4331)[:n] * (0.15 + 0.85 * k ** 1.5) * (0.65 + 0.35 * np.sin(TWO_PI * 23.0 * t)) * env_ar(n, 0.05, 0.25)
    add(buf, fab * 0.16, 0.0, 1.0, 0.0)
    add(buf, _wood_knock(135.0, 0.26, 0.30, 4332), 0.66, 1.0, 0.0)
    return buf


def build_ev_f13_neon_rain():
    dur = 1.8; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    r = rng(4341)
    for i in range(16):
        tt = 0.04 + i * 0.105 + r.uniform(-0.03, 0.03)
        if tt > dur - 0.12:
            break
        n2 = n_samples(0.1); t2 = np.arange(n2) / SR
        fq = r.uniform(1500, 2800)
        y = np.sin(TWO_PI * np.cumsum(_sweep(fq, fq * 1.5, 0.1)) / SR) * env_exp(n2, 0.002, 0.018) * r.uniform(0.06, 0.13)
        add(buf, y, max(0, tt), 1.0, r.uniform(-0.5, 0.5))
    hum = (np.sin(TWO_PI * 180.0 * t) * (0.7 + 0.3 * np.sin(TWO_PI * 47.0 * t)) + 0.25 * np.sin(TWO_PI * 360.0 * t)) * env_ar(n, 0.2, 0.4) * 0.055
    add(buf, hum, 0.0, 1.0, 0.2)
    return buf


def build_ev_f14_rooftop():
    dur = 1.8; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    wind = stereo_noise(dur, 160, 900, -1.4, 4351, 0.5) * 0.075 * env_ar(n, 0.35, 0.5)[:, None]
    buf += wind
    add(buf, chatter_layer(dur, 260, 1500, 4352, 0.045), 0.1, 1.0, 0.3)
    for tt, pan in ((0.3, -0.4), (1.08, -0.35)):
        n2 = n_samples(0.12); t2 = np.arange(n2) / SR
        y = np.sin(TWO_PI * np.cumsum(_sweep(1500.0, 2050.0, 0.12)) / SR) * np.exp(-t2 / 0.025) * 0.11
        add(buf, y, tt, 1.0, pan)
    return buf


def build_ev_f15_beam_pole():
    dur = 1.4; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    hum = (np.sin(TWO_PI * 100.0 * t) + 0.4 * np.sin(TWO_PI * 200.0 * t) + 0.15 * np.sin(TWO_PI * 300.0 * t)) * env_ar(n, 0.3, 0.45) * 0.075
    add(buf, hum, 0.0, 1.0, 0.0)
    buf += stereo_noise(dur, 90, 900, -1.6, 4361, 0.5) * 0.06 * env_ar(n, 0.25, 0.45)[:, None]
    return buf


def build_ev_city_stamp():
    dur = 0.8; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    thump = (np.sin(TWO_PI * np.cumsum(_sweep(150.0, 68.0, 0.14)) / SR) * env_exp(n_samples(0.14), 0.003, 0.045) * 0.4)
    add(buf, thump, 0.02, 1.0, 0.0)
    add(buf, _clack(0.09, 380, 3200, 0.012, 0.42, 4371), 0.02, 1.0, 0.0)
    add(buf, _wood_knock(240.0, 0.16, 0.1, 4372), 0.2, 1.0, 0.1)
    return buf


def build_ev_city_rest():
    dur = 1.2; n = n_samples(dur); t = np.arange(n) / SR
    buf = np.zeros((n, 2))
    creak = noise(0.3, 140, 700, -1.6, 4381)[:n_samples(0.3)] * env_ar(n_samples(0.3), 0.08, 0.16) * 0.12
    add(buf, creak, 0.02, 1.0, -0.1)
    add(buf, metal_clink(0.2, 2350.0, 0.11, 4382), 0.36, 1.0, 0.25)
    add(buf, metal_clink(0.18, 2700.0, 0.08, 4383), 0.52, 1.0, 0.15)
    add(buf, pad_note(261.63, 0.6, amp=0.05, attack=0.12, release=0.3, seed=4384).mean(axis=1), 0.4, 1.0, 0.0)
    return buf


def build_ev_sting_s():
    dur = 1.4; buf = np.zeros((n_samples(dur), 2))
    for j, (fq, tt) in enumerate(((523.25, 0.0), (659.25, 0.14), (783.99, 0.28), (1046.5, 0.44))):
        y = bell(fq, 0.85 if j == 3 else 0.6, 0.16 if j == 3 else 0.12, 0.34 if j == 3 else 0.24,
                 partials=((1.0, 1.0), (2.0, 0.3), (3.0, 0.12), (4.0, 0.05)))
        add(buf, y, tt, 1.0, (-0.25, 0.2, -0.1, 0.0)[j])
    return reverb(buf, mix=0.18, dur=1.0, decay=3.0, seed=4391)


NEW_EVENT_JOBS = [
    ('evW04HumidFog', 'ev_w04_humid_fog.ogg', build_ev_w04_humid_fog, -22.0, '56k', 2, 'W04 回南天雨雾：低鸣 + 滴水'),
    ('evW05HeatHaze', 'ev_w05_heat_haze.ogg', build_ev_w05_heat_haze, -20.0, '56k', 2, 'W05 热浪蒸腾：稀疏蝉鸣 + 热气低鸣'),
    ('evW08TyphoonAlert', 'ev_w08_typhoon_alert.ogg', build_ev_w08_typhoon_alert, -19.0, '56k', 2, 'W08 台风预警：阵风 + 棚布抖动'),
    ('evW09ColdWind', 'ev_w09_cold_wind.ogg', build_ev_w09_cold_wind, -21.0, '56k', 2, 'W09 冷风钻隙'),
    ('evA07SkidLine', 'ev_a07_skid_line.ogg', build_ev_a07_skid_line, -18.0, '64k', 2, 'A07 白线打滑：胎擦滑音 + 车身晃'),
    ('evA08SoftBrake', 'ev_a08_soft_brake.ogg', build_ev_a08_soft_brake, -21.0, '56k', 2, 'A08 刹车发软：空行程摩擦 + 回弹'),
    ('evP11Umbrella', 'ev_p11_umbrella.ogg', build_ev_p11_umbrella, -18.0, '56k', 2, 'P11 买伞：伞面撑开 + 支付两音'),
    ('evP12Chestnut', 'ev_p12_chestnut.ogg', build_ev_p12_chestnut, -20.0, '56k', 2, 'P12 买糖炒栗子：翻炒颗粒 + 纸袋'),
    ('evF08Cicada', 'ev_f08_cicada.ogg', build_ev_f08_cicada, -20.0, '56k', 2, 'F08 夏夜蝉鸣'),
    ('evF11Hotpot', 'ev_f11_hotpot.ogg', build_ev_f11_hotpot, -21.0, '56k', 2, 'F11 打边炉：锅勺 + 蒸汽 + 暖人声底'),
    ('evT11WaterMist', 'ev_t11_water_mist.ogg', build_ev_t11_water_mist, -19.0, '56k', 2, 'T11 洒水车水雾 + 提示两音'),
    ('evT12ReverseBeep', 'ev_t12_reverse_beep.ogg', build_ev_t12_reverse_beep, -18.0, '56k', 2, 'T12 倒车提示三短音'),
    ('evT13BusPass', 'ev_t13_bus_pass.ogg', build_ev_t13_bus_pass, -18.0, '64k', 2, 'T13 公交贴身掠过（低频声像扫过）'),
    ('evT14TunnelEcho', 'ev_t14_tunnel_echo.ogg', build_ev_t14_tunnel_echo, -20.0, '56k', 2, 'T14 隧道回声'),
    ('evT15HardBrake', 'ev_t15_hard_brake.ogg', build_ev_t15_hard_brake, -18.0, '64k', 2, 'T15 急刹尖叫 + 货箱晃撞'),
    ('evR09FlagKnock', 'ev_r09_flag_knock.ogg', build_ev_r09_flag_knock, -20.0, '56k', 2, 'R09 小红旗轻敲车把两响'),
    ('evR10HeadlightOn', 'ev_r10_headlight_on.ogg', build_ev_r10_headlight_on, -20.0, '56k', 2, 'R10 车灯开关 + 通电'),
    ('evR11BagJiggle', 'ev_r11_bag_jiggle.ogg', build_ev_r11_bag_jiggle, -21.0, '56k', 2, 'R11 挂袋晃动三短响'),
    ('evW10Heatwave', 'ev_w10_heatwave.ogg', build_ev_w10_heatwave, -21.0, '56k', 2, 'W10 高温蒸腾'),
    ('evW11Crosswind', 'ev_w11_crosswind.ogg', build_ev_w11_crosswind, -19.0, '56k', 2, 'W11 穿堂横风 + 单车倒地'),
    ('evW12ColdRain', 'ev_w12_cold_rain.ogg', build_ev_w12_cold_rain, -22.0, '56k', 2, 'W12 冷雨细粒 + 夜风'),
    ('evP13SquareDance', 'ev_p13_square_dance.ogg', build_ev_p13_square_dance, -23.0, '56k', 2, 'P13 远景广场舞'),
    ('evP14Chess', 'ev_p14_chess.ogg', build_ev_p14_chess, -21.0, '56k', 2, 'P14 拍棋子 + 围观轻语'),
    ('evP15SignLamp', 'ev_p15_sign_lamp.ogg', build_ev_p15_sign_lamp, -21.0, '56k', 2, 'P15 灯牌通电暖嗡'),
    ('evP17RollerShutter', 'ev_p17_roller_shutter.ogg', build_ev_p17_roller_shutter, -19.0, '56k', 2, 'P17 卷闸门哗啦 + 落锁'),
    ('evA09NavFreeze', 'ev_a09_nav_freeze.ogg', build_ev_a09_nav_freeze, -21.0, '56k', 2, 'A09 导航卡死嘀嗒 + 点按无效'),
    ('evA10RaincoatJammed', 'ev_a10_raincoat_jammed.ogg', build_ev_a10_raincoat_jammed, -19.0, '56k', 2, 'A10 雨衣绞紧 + 后轮咯噔'),
    ('evF13NeonRain', 'ev_f13_neon_rain.ogg', build_ev_f13_neon_rain, -21.0, '56k', 2, 'F13 霓虹雨：水滴脉冲 + 电流轻哼'),
    ('evF14Rooftop', 'ev_f14_rooftop.ogg', build_ev_f14_rooftop, -22.0, '56k', 2, 'F14 天台：夜风 + 远电视 + 空调滴水'),
    ('evF15BeamPole', 'ev_f15_beam_pole.ogg', build_ev_f15_beam_pole, -21.0, '56k', 2, 'F15 路灯低鸣 + 湿路低噪'),
    ('evCityStamp', 'ev_city_stamp.ogg', build_ev_city_stamp, -20.0, '56k', 2, '城市线打卡盖章（橡皮戳砸纸 + 回弹）'),
    ('evCityRest', 'ev_city_rest.ogg', build_ev_city_rest, -21.0, '56k', 2, '城市线补给站歇脚（落座 + 餐具轻碰）'),
    ('evStingS', 'ev_sting_s.ogg', build_ev_sting_s, -18.0, '56k', 2, '城市线路线挑战 S 级评级上行四音'),
]


# ---------------------------------------------------------------- 构建/转码/验证

def write_tmp_and_normalize(name, x, target_lufs, peak_ceiling=-1.0, metric='i'):
    path = os.path.join(TMP, name + '.wav')
    m1.write_wav(path, np.clip(x, -1.0, 1.0))
    if target_lufs is not None:
        m1.normalize_to_lufs(path, target_lufs, max_iter=6, peak_ceiling_dbfs=peak_ceiling, metric=metric)
    return path


def peak_normalize(path, ceiling_dbfs=-1.0):
    x, sr, ch, sw = m1.read_wav(path)
    peak = float(np.max(np.abs(x))) + 1e-12
    target = 10 ** (ceiling_dbfs / 20.0)
    if peak > target:
        m1.write_wav(path, x * (target / peak))


def encode_ogg(wav_path, ogg_name, bitrate='96k', channels=None, out_dir=None):
    out_path = os.path.join(out_dir or OUT, ogg_name)
    cmd = ['ffmpeg', '-y', '-hide_banner', '-loglevel', 'error', '-i', wav_path,
           '-c:a', 'libopus', '-b:a', bitrate, '-vbr', 'on', '-application', 'audio', '-compression_level', '8']
    if channels:
        cmd += ['-ac', str(channels)]
    cmd += [out_path]
    r = subprocess.run(cmd, capture_output=True, text=True, encoding='utf-8', errors='replace')
    if r.returncode != 0:
        raise RuntimeError('ffmpeg 编码失败 %s: %s' % (ogg_name, r.stderr[-400:]))
    return out_path


def measure_file(path):
    x, sr, ch, sw = m1.read_wav(path) if path.endswith('.wav') else (None, None, None, None)
    info = m1.measure_loudness(path)
    return info


def probe_ogg(path):
    r = subprocess.run(['ffprobe', '-v', 'error', '-show_entries',
                        'format=duration,size,bit_rate:stream=codec_name,channels,sample_rate',
                        '-of', 'json', path], capture_output=True, text=True, encoding='utf-8', errors='replace')
    if r.returncode != 0:
        raise RuntimeError('ffprobe 失败 %s' % path)
    j = json.loads(r.stdout)
    st = j['streams'][0]
    return {
        'duration_s': round(float(j['format']['duration']), 3),
        'bytes': int(j['format']['size']),
        'bitrate': int(j['format'].get('bit_rate') or 0),
        'codec': st.get('codec_name'),
        'channels': int(st.get('channels', 0)),
        'sample_rate': int(st.get('sample_rate', 0)),
    }


def seam_ratio_wav(path):
    x, sr, ch, sw = m1.read_wav(path)
    m = x.mean(axis=1) if x.ndim > 1 else x
    d_wrap = abs(float(m[0] - m[-1]))
    step = np.diff(m)
    d_rms = float(np.sqrt(np.mean(step ** 2))) if step.size else 0.0
    return d_wrap / d_rms if d_rms > 0 else 0.0


def _finalize_asset(manifest, key, fname, layer, loop, note, source, raw_path, bit, ch, seam=None):
    """把原始 Ogg 经 P5.1 舒适化母带写到 web/play/audio/fname 并登记到 manifest。"""
    out_path = os.path.join(OUT, fname)
    plan = cm.master(raw_path, out_path, fname, layer, fmt='opus', channels=ch, sample_rate=SR, bitrate=bit)
    info = measure_file(out_path)
    pr = probe_ogg(out_path)
    manifest['files'][key] = {
        'file': fname, 'layer': layer, 'loop': loop, 'note': note, 'source': source,
        **pr,
        'lufs_i': None if info.get('lufs_i') is None else round(info['lufs_i'], 2),
        'lufs_m_max': None if info.get('lufs_m_max') is None else round(info['lufs_m_max'], 2),
        'peak_dbfs': None if info.get('peak_dbfs_ebur128') is None else round(info['peak_dbfs_ebur128'], 2),
        'loop_seam_ratio': round(seam, 2) if (loop and seam is not None) else None,
        **plan,
    }
    e = manifest['files'][key]
    print('[master] %-18s -> %-28s %6.2fs %6d B  I %6.1f LUFS  TPK %5.1f dBFS  gain %+5.1f dB  seam %s' % (
        key, fname, pr['duration_s'], pr['bytes'], e['out_lufs_i'], e['out_peak_dbfs'], e['applied_gain_db'], e['loop_seam_ratio']))
    return e


def build_all():
    manifest = {
        'generator': 'tools/audio/build_web_audio.py',
        'description': 'Web 成品线压缩音频资产；M1五层 自制素材转码 + Web 独有分轨/环境/UI 原创程序化合成 + 2026-12-20 声音补强（80 事件缺口 / 城市线交互音效）',
        'comfort_master': 'P5.1',
        'comfort_master_note': 'W-AUDIO-04 同步：与 Windows tools/audio/master_win_audio.py 同源 TARGETS/HIGH_SHELF，经 tools/audio/comfort_master.py 母带（先压峰值再追响度，只衰减不放大）',
        'prd_loudness_target': 'PRD 10.5（2026-12-19 听感返工）：连续骑行整体 −24 LUFS ±2，事件真峰值 ≤ −1 dBFS',
        'sample_rate_source': SR,
        'codec': 'Ogg Opus (libopus, VBR)',
        'license': '全部自制/原创程序化合成（M1五层 亦为项目自制），可商用；无第三方素材',
        'files': {},
    }
    tmp_files = []

    # 1) 新合成素材（原有 Web 独有分轨/环境/UI + 2026-12-20 新增 33 项：30 事件缺口 + 3 城市线交互）
    synth_jobs = [
        ('musicRhythm', 'music_rhythm_stem.ogg', build_music_rhythm_stem(), -20.0, '96k', 2, True, '拥挤路段节奏层（90 BPM / 12 小节 / Am-F-C-G，与主循环/紧张层同速同调）'),
        ('musicRelease', 'music_release_stem.ogg', build_music_release_stem(), -21.0, '96k', 2, True, '释放/到家层（无鼓暖 pad + 五声铃音）'),
        ('musicLead', 'music_lead_stem.ogg', build_music_lead_stem(), -22.0, '80k', 2, True, '主旋律动机层（2026-12-20 新增：90 BPM / A 小调五声 / Am7-Fmaj7-Cmaj7-G / 12 小节；呼-应-抬八度收束）'),
        ('ambOffice', 'amb_office_park.ogg', build_amb_office_park(), -27.0, '64k', 2, True, 'S1 写字楼园区环境层：通风低鸣、门禁滴声、电梯提示音'),
        ('ambMarket', 'amb_market_street.ogg', build_amb_market_street(), -26.0, '64k', 2, True, 'S4 电子市场步行街环境层：人群嘈杂、炒锅、金属碰撞'),
        ('ambVillage', 'amb_village_alley.ogg', build_amb_village_alley(), -27.5, '64k', 2, True, 'S5 白石洲深巷环境层：空调外机、麻将牌、远处电视、炒菜'),
        ('thunder1', 'thunder_1.ogg', build_thunder(901, 4.5, 0.35), None, '56k', 2, False, '暴雨随机远雷 1'),
        ('thunder2', 'thunder_2.ogg', build_thunder(911, 5.2, 0.22), None, '56k', 2, False, '暴雨随机远雷 2'),
        ('uiClick', 'ui_click.ogg', build_ui_click(), None, '48k', 1, False, 'UI 轻点击'),
        ('uiConfirm', 'ui_confirm.ogg', build_ui_confirm(), -20.0, '64k', 2, False, 'UI 确认 / 好感提示双音铃'),
        ('uiBack', 'ui_back.ogg', build_ui_back(), None, '56k', 2, False, 'UI 取消 / 警示下行双音'),
        ('photoShutter', 'photo_shutter.ogg', build_photo_shutter(), None, '56k', 1, False, '拍照模式机械快门'),
    ]
    synth_jobs += [(key, fname, fn(), target, bit, ch, False, note)
                   for (key, fname, fn, target, bit, ch, note) in NEW_EVENT_JOBS]
    for key, fname, x, target, bit, ch, loop, note in synth_jobs:
        wav_path = write_tmp_and_normalize(key, x, target, peak_ceiling=-1.5)
        if target is None:
            peak_normalize(wav_path, -2.0 if key.startswith(('thunder', 'photo')) else -4.0)
        tmp_files.append(wav_path)
        layer = 'music' if key.startswith('music') else ('ambience' if key.startswith('amb') else ('event' if key.startswith(('thunder', 'ev')) else 'ui'))
        raw_path = encode_ogg(wav_path, fname, bit, ch, out_dir=RAW)
        seam = seam_ratio_wav(wav_path) if loop else None
        _finalize_asset(manifest, key, fname, layer, loop, note, 'web-synth', raw_path, bit, ch, seam)

    # 2) M1五层 转码（自制素材）
    m1_src = {
        'bedCity': ('01_底噪/bed_city_low_30s.wav', 'bed_city_low.ogg', '64k', 2, True, '城市低频底噪'),
        'bedTraffic': ('01_底噪/bed_distant_traffic_30s.wav', 'bed_distant_traffic.ogg', '64k', 2, True, '远处车流底噪'),
        'bedAc': ('01_底噪/bed_ac_outdoor_units_30s.wav', 'bed_ac_units.ogg', '56k', 2, True, '空调外机群'),
        'ambMainRoad': ('02_环境/amb_main_road_day_30s.wav', 'amb_main_road.ogg', '64k', 2, True, '主干道环境'),
        'ambNightStreet': ('02_环境/amb_night_street_30s.wav', 'amb_night_street.ogg', '64k', 2, True, '夜间街区环境'),
        'ambHeavyRain': ('02_环境/amb_heavy_rain_30s.wav', 'amb_heavy_rain.ogg', '64k', 2, True, '暴雨环境（含雨打铁皮棚与远雷）'),
        'ambBridge': ('02_环境/amb_bridge_30s.wav', 'amb_bridge.ogg', '56k', 2, True, '天桥/开阔路段环境'),
        'ambConstruction': ('02_环境/amb_distant_construction_30s.wav', 'amb_distant_construction.ogg', '56k', 2, True, '远处工地'),
        'musicMain': ('05_配乐/music_main_loop_32s.wav', 'music_main_loop.ogg', '96k', 2, True, '基础配乐主循环（90 BPM / 12 小节 / Am-F-C-G）'),
        'musicTension': ('05_配乐/music_tension_loop_32s.wav', 'music_tension_loop.ogg', '80k', 2, True, '紧张层（同速同调，低音脉冲 + 高频 shimmer）'),
        'vehAccel': ('03_载具/veh_accel_1p6s.wav', 'veh_accel.ogg', '64k', 1, False, '电鸡起步加速短音'),
        'vehBrake': ('03_载具/veh_brake_1p5s.wav', 'veh_brake.ogg', '64k', 1, False, '制动短音（刹车尖叫+胎擦）'),
        'vehChain': ('03_载具/veh_chain_1p6s.wav', 'veh_chain.ogg', '56k', 1, False, '链条/齿轮声'),
        'vehHorn': ('03_载具/veh_horn_0p65s.wav', 'veh_horn.ogg', '56k', 1, False, '新国标电鸡尖锐喇叭'),
        'vehTurn': ('03_载具/veh_turn_0p7s.wav', 'veh_turn.ogg', '56k', 1, False, '转向短音'),
        'evT01RiderPass': ('04_事件/ev_t01_rider_pass_1p6s.wav', 'ev_t01_rider_pass.ogg', '56k', 1, False, 'T01 外卖骑手从机动车道飞驰而过'),
        'evT02GroupStart': ('04_事件/ev_t02_group_start_2p6s.wav', 'ev_t02_group_start.ogg', '64k', 1, False, 'T02 路口电动车大军集团冲锋'),
        'evT03Headon': ('04_事件/ev_t03_headon_1p8s.wav', 'ev_t03_headon.ogg', '64k', 1, False, 'T03 逆行电动车迎面而来'),
        'evT04ParkedBlock': ('04_事件/ev_t04_parked_block_2p4s.wav', 'ev_t04_parked_block.ogg', '64k', 1, False, 'T04 机动车违停占道'),
        'evR01Drone': ('04_事件/ev_r01_drone_megaphone_2p6s.wav', 'ev_r01_drone.ogg', '64k', 1, False, 'R01 无人机旋翼与飞行感'),
        'evMegaphone': ('04_事件/ev_megaphone_announce_1p6s.wav', 'ev_megaphone_announce.ogg', '64k', 1, False, '喊话器质感'),
        'evR02Police': ('04_事件/ev_r02_police_stop_2p6s.wav', 'ev_r02_police_stop.ogg', '64k', 1, False, 'R02 铁骑拦停'),
        'evR05WrongLane': ('04_事件/ev_r05_wrong_lane_1s.wav', 'ev_r05_wrong_lane.ogg', '56k', 1, False, 'R05 三分离路段走错道'),
        'evR06Fine': ('04_事件/ev_r06_fine_1p5s.wav', 'ev_r06_fine.ogg', '56k', 1, False, 'R06 逆行被罚'),
        'evW01RainSurge': ('04_事件/ev_w01_rain_surge_4s.wav', 'ev_w01_rain_surge.ogg', '64k', 1, False, 'W01 突降暴雨'),
        'evA05Splash': ('04_事件/ev_a05_splash_1s.wav', 'ev_a05_splash.ogg', '56k', 1, False, 'A05 被溅水'),
        'evF01Sunset': ('04_事件/ev_f01_sunset_4s.wav', 'ev_f01_sunset.ogg', '64k', 1, False, 'F01 晚霞黄金时刻'),
        'evF02LightsShow': ('04_事件/ev_f02_lights_show_3p2s.wav', 'ev_f02_lights_show.ogg', '64k', 1, False, 'F02 大厦亮灯'),
        'evCollision': ('04_事件/ev_collision_1p4s.wav', 'ev_collision.ogg', '64k', 1, False, '碰撞'),
        'evFall': ('04_事件/ev_fall_1p6s.wav', 'ev_fall.ogg', '64k', 1, False, '摔倒'),
        'evPayment': ('04_事件/ev_payment_success_0p9s.wav', 'ev_payment_success.ogg', '56k', 1, False, '支付成功'),
        'evBatterySwap': ('04_事件/ev_battery_swap_2p4s.wav', 'ev_battery_swap.ogg', '64k', 1, False, '换电'),
        'evLostNavigation': ('04_事件/ev_lost_navigation_1p6s.wav', 'ev_lost_navigation.ogg', '56k', 1, False, '迷路/偏航提示'),
        'evMisidentified': ('04_事件/ev_misidentified_2p2s.wav', 'ev_misidentified.ogg', '64k', 1, False, '被认错'),
        'evGuardrail': ('04_事件/ev_guardrail_impact_1p2s.wav', 'ev_guardrail_impact.ogg', '56k', 1, False, '护栏金属碰撞'),
        'evHighBeamHorn': ('04_事件/ev_high_beam_horn_0p9s.wav', 'ev_high_beam_horn.ogg', '56k', 1, False, '对向远光喇叭提醒'),
    }
    for key, (rel, fname, bit, ch, loop, note) in m1_src.items():
        src = os.path.join(M1_ROOT, rel.replace('/', os.sep))
        if not os.path.exists(src):
            raise FileNotFoundError(src)
        layer = ('music' if key.startswith('music') else 'ambience' if key.startswith('amb') or key.startswith('bed') else 'vehicle' if key.startswith('veh') else 'event')
        enc_src = src
        if loop and key in ('musicMain', 'musicTension'):
            # 2026-12-20 配乐专家 P0-2：源 wav 端点跳变（main 11.7 / tension 56.4 接缝比）→ 两端 0.22 s 余弦零化修复（保持 32.0 s 长度）
            lx, lsr, lch, _ = m1.read_wav(src)
            fixed = os.path.join(TMP, 'loopfix_' + fname + '.wav')
            m1.write_wav(fixed, seamless_loop_array(lx, 0.22))
            enc_src = fixed
            print('[loopfix] %s 接缝修复（两端余弦渐变到 0，0.22 s，保持 32.0 s）' % key)
        raw_path = encode_ogg(enc_src, fname, bit, ch, out_dir=RAW)
        seam = seam_ratio_wav(enc_src) if loop else None
        _finalize_asset(manifest, key, fname, layer, loop, note, '音频/M1五层/' + rel, raw_path, bit, ch, seam)

    # 3) 电机样本（40s 循环段）压缩
    motor_src = os.path.join(ROOT, '音频', '电机声', 'ride_40s.wav')
    raw_path = encode_ogg(motor_src, 'motor_ride.ogg', '80k', 1, out_dir=RAW)
    _finalize_asset(manifest, 'motor', 'motor_ride.ogg', 'vehicle', False,
                    '电机声物理模型素材（连续合成之外的质感层；Web 端循环 18.0–21.965s 恒速段）',
                    '音频/电机声/ride_40s.wav', raw_path, '80k', 1, None)

    # 清理旧的未引用 ogg（仅限本脚本输出目录）
    expected = {v['file'] for v in manifest['files'].values()}
    for fn in os.listdir(OUT):
        if fn.endswith('.ogg') and fn not in expected:
            os.remove(os.path.join(OUT, fn))

    manifest['summary'] = {
        'count': len(manifest['files']),
        'total_bytes': sum(v['bytes'] for v in manifest['files'].values()),
        'by_layer': {},
    }
    for k, v in manifest['files'].items():
        lay = v['layer']
        d = manifest['summary']['by_layer'].setdefault(lay, {'count': 0, 'bytes': 0})
        d['count'] += 1
        d['bytes'] += v['bytes']
    manifest['summary']['total_mb'] = round(manifest['summary']['total_bytes'] / 1024.0 / 1024.0, 2)

    with open(os.path.join(OUT, 'manifest.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)
    os.makedirs(EVID, exist_ok=True)
    with open(os.path.join(EVID, 'audio-manifest.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)
    print('\n总计 %d 个文件，%.2f MB → %s' % (len(manifest['files']), manifest['summary']['total_mb'], os.path.relpath(OUT, ROOT)))
    return manifest


def build_preview(manifest):
    """60s 离线试听样带：夜雨场景 → 紧张层 → 拥挤节奏层 → 到家释放；带电机、刹车/喇叭、事件音。
    仅用于人工试听验收，不是实际游戏录音。"""
    try:
        import motor_synth as ms
    except Exception:
        ms = None
    dur = 60.0
    n = n_samples(dur)
    mix = np.zeros((n, 2))

    def load_mono_or_stereo(key):
        p = os.path.join(OUT, manifest['files'][key]['file'])
        tmp = os.path.join(TMP, 'dec_' + key + '.wav')
        subprocess.run(['ffmpeg', '-y', '-hide_banner', '-loglevel', 'error', '-i', p, tmp], check=True)
        x, sr, ch, sw = m1.read_wav(tmp)
        return x

    def loop_into(key, t0, t1, gain, fade=1.5):
        x = load_mono_or_stereo(key)
        buf2 = np.zeros((n, 2))
        tt = t0
        while tt < t1 - 0.01:
            idx = int(round(tt * SR))
            m = min(x.shape[0], n - idx)
            seg = x[:m]
            if seg.ndim == 1:
                mix[idx:idx + m, 0] += seg * gain
                mix[idx:idx + m, 1] += seg * gain
            else:
                mix[idx:idx + m] += seg * gain
            tt += x.shape[0] / SR
        return buf2

    def automation(key, points, loop=True):
        x = load_mono_or_stereo(key)
        if x.ndim == 1:
            x = np.stack([x, x], axis=1)
        out = np.zeros((n, 2))
        tt = 0.0
        while tt < dur:
            idx = int(round(tt * SR))
            m = min(x.shape[0], n - idx)
            out[idx:idx + m] += x[:m]
            tt += x.shape[0] / SR if loop else dur + 1
        t = np.arange(n) / SR
        g = np.interp(t, [p[0] for p in points], [p[1] for p in points])
        mix[:] += out * g[:, None]

    # 底噪/环境自动化（0–18 雨夜 S1/S2；18–36 雨夜 S3 紧张；36–48 S4 拥挤；48–60 释放/到家）
    automation('bedCity', [(0, 0.34), (18, 0.42), (36, 0.4), (48, 0.3), (60, 0.28)])
    automation('bedTraffic', [(0, 0.25), (18, 0.55), (36, 0.25), (48, 0.12), (60, 0.1)])
    automation('ambOffice', [(0, 0.5), (12, 0.35), (18, 0.1), (60, 0)])
    automation('ambNightStreet', [(0, 0.45), (18, 0.35), (36, 0.55), (48, 0.35), (60, 0.3)])
    automation('ambHeavyRain', [(0, 0.5), (30, 0.55), (40, 0.35), (48, 0.12), (52, 0)])
    automation('ambMainRoad', [(0, 0.0), (14, 0.2), (18, 0.45), (36, 0.1), (48, 0), (60, 0)])
    automation('ambBridge', [(0, 0), (18, 0.4), (36, 0.1), (42, 0), (60, 0)])
    automation('ambConstruction', [(0, 0), (18, 0.3), (36, 0.25), (42, 0.1), (48, 0.4), (60, 0)])
    automation('ambMarket', [(0, 0), (36, 0.55), (48, 0.35), (52, 0.1), (60, 0)])
    automation('ambVillage', [(0, 0), (48, 0.55), (60, 0.6)])
    automation('musicMain', [(0, 0.0), (2, 0.72), (18, 0.68), (36, 0.7), (48, 0.28), (60, 0.2)])
    automation('musicTension', [(0, 0.0), (16, 0), (18, 0.55), (36, 0.28), (48, 0.05), (60, 0.0)])
    automation('musicRhythm', [(0, 0.0), (8, 0.2), (18, 0.3), (36, 0.58), (48, 0.08), (60, 0.0)])
    automation('musicRelease', [(0, 0.0), (48, 0.1), (50, 0.85), (60, 0.85)])
    automation('musicLead', [(0, 0.0), (8, 0.22), (18, 0.14), (36, 0.20), (48, 0.30), (60, 0.0)])

    # 连续电机（用与 Web/引擎同一物理模型）：0–6 18km/h，6–18 24km/h，18–30 25km/h，30–36 12km/h，36–48 6km/h 推车，48–60 停
    def speed_fn(t):
        if t < 6: return 18.0
        if t < 18: return 24.0
        if t < 30: return 25.0
        if t < 36: return 12.0
        if t < 48: return 6.0
        return 0.0

    def load_fn(t):
        if t < 18: return 0.75
        if t < 30: return 0.55
        if t < 36: return 0.5
        if t < 48: return 0.3
        return 0.0

    if ms is not None:
        mv = np.asarray(ms.synthesize(lambda t: (speed_fn(t), load_fn(t)), dur, 20261217), dtype=np.float64)
        # 0–48s 有速度，48s 后衰减
        gain_env = np.where(np.arange(n) / SR < 48.0, 0.55, np.exp(-(np.arange(n) / SR - 48.0) / 0.4) * 0.55)
        add(mix, mv * gain_env, 0.0, 1.0, 0.0)

    # 事件/载具 SFX
    def sfx(key, t, gain=0.8, pan=0.0):
        x = load_mono_or_stereo(key)
        add(mix, x, t, gain, pan)

    sfx('vehHorn', 10.4, 0.65, 0.15)
    sfx('vehBrake', 29.5, 0.6, 0.0)
    sfx('evT01RiderPass', 21.0, 0.7, 0.45)
    sfx('evR01Drone', 23.0, 0.75, -0.2)
    sfx('evMegaphone', 24.8, 0.5, -0.1)
    sfx('evW01RainSurge', 27.0, 0.45, 0.0)
    sfx('evT02GroupStart', 31.0, 0.6, 0.1)
    sfx('evPayment', 39.5, 0.6, 0.25)
    sfx('evF01Sunset', 52.0, 0.6, 0.0)
    sfx('uiConfirm', 57.6, 0.55, 0.0)

    # 软限幅 + 归一化 -24 LUFS（PRD 10.5，2026-12-19 听感返工口径），峰值 ≤ -1 dBFS
    mix = soft_clip(mix, 0.94)
    wav_out = os.path.join(TMP, 'web_audio_demo_preview.wav')
    m1.write_wav(wav_out, np.clip(mix, -1.0, 1.0))
    info, _ = m1.normalize_to_lufs(wav_out, -24.0, max_iter=6, peak_ceiling_dbfs=-1.0, metric='i')
    mp3_out = os.path.join(EVID, 'audio-demo-preview.mp3')
    cmd = ['ffmpeg', '-y', '-hide_banner', '-loglevel', 'error', '-i', wav_out,
           '-c:a', 'libmp3lame', '-b:a', '192k', mp3_out]
    r = subprocess.run(cmd, capture_output=True, text=True, encoding='utf-8', errors='replace')
    if r.returncode != 0:
        # 没有 libmp3lame 时退回 Ogg
        mp3_out = os.path.join(EVID, 'audio-demo-preview.ogg')
        encode_ogg(wav_out, os.path.basename(mp3_out), '160k', 2, out_dir=EVID)
    preview = {
        'file': os.path.basename(mp3_out), 'duration_s': dur,
        'lufs_i': info.get('lufs_i'), 'lufs_m_max': info.get('lufs_m_max'), 'peak_dbfs': info.get('peak_dbfs_ebur128'),
        'target_lufs': -24.0, 'peak_ceiling_dbfs': -1.0,
        'note': '60s 经典线离线混音试听样带（脚本用同一批资产混音，并非浏览器实时录音）；段落：0-18 雨夜 S1/S2 → 18-36 S3 紧张+事件 → 36-48 S4 拥挤 → 48-60 到家释放；-24 LUFS 口径',
    }
    with open(os.path.join(EVID, 'preview.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(preview, f, ensure_ascii=False, indent=2)
    print('[preview] %s  LUFS %s  peak %s' % (mp3_out, preview['lufs_i'], preview['peak_dbfs']))
    return preview


def build_city_preview(manifest):
    """36s 城市线离线混音样带：day(S1 园区) → dusk(S2 主干道) → night(S5 村口) → rain(S4 骑楼暴雨)。
    依 city_main.js 的接入映射（见 验收/M0/Web声音补强-20261220/验收报告.md）复现；含打卡/歇脚/鸣笛/路遇/快门/S 级结算音。"""
    try:
        import motor_synth as ms
    except Exception:
        ms = None
    dur = 36.0
    n = n_samples(dur)
    mix = np.zeros((n, 2))

    def load(key):
        p = os.path.join(OUT, manifest['files'][key]['file'])
        tmp = os.path.join(TMP, 'dec_city_' + key + '.wav')
        subprocess.run(['ffmpeg', '-y', '-hide_banner', '-loglevel', 'error', '-i', p, tmp], check=True)
        x, sr, ch, sw = m1.read_wav(tmp)
        return x

    def autoplay(key, points):
        x = load(key)
        if x.ndim == 1:
            x = np.stack([x, x], axis=1)
        out = np.zeros((n, 2))
        tt = 0.0
        while tt < dur:
            idx = int(round(tt * SR)); m = min(x.shape[0], n - idx)
            out[idx:idx + m] += x[:m]
            tt += x.shape[0] / SR
        t = np.arange(n) / SR
        g = np.interp(t, [p[0] for p in points], [p[1] for p in points])
        mix[:] += out * g[:, None]

    MASTER, MUS, AMB, LAY = 0.85, 0.82, 0.90, 0.92
    # day 0–9（S1）→ dusk 9–18（S2）→ night 18–27（S5）→ rain 27–36（S4）
    autoplay('bedCity', [(0, 0.46), (9, 0.46), (18, 0.44), (27, 0.44), (36, 0.44)])
    autoplay('bedTraffic', [(0, 0.20), (9, 0.34), (18, 0.16), (27, 0.18), (36, 0.18)])
    autoplay('bedAc', [(0, 0.42), (9, 0.10), (18, 0.52), (27, 0.12), (36, 0.12)])
    autoplay('ambOffice', [(0, 0.72), (9, 0.12), (27, 0.0), (36, 0.0)])
    autoplay('ambMainRoad', [(0, 0.16), (9, 0.70), (18, 0.0), (27, 0.2), (36, 0.2)])
    autoplay('ambNightStreet', [(0, 0.22), (9, 0.36), (18, 0.22), (27, 0.30), (36, 0.30)])
    autoplay('ambVillage', [(0, 0.0), (17, 0.0), (18, 0.95), (27, 0.2), (36, 0.2)])
    autoplay('ambMarket', [(0, 0.0), (26, 0.0), (27, 0.62), (36, 0.62)])
    autoplay('ambHeavyRain', [(0, 0.0), (26, 0.0), (27, 0.70 * 0.62), (36, 0.70 * 0.62)])
    autoplay('musicMain', [(0, 0.72), (9, 0.72), (18, 0.50), (27, 0.58), (36, 0.58)])
    autoplay('musicTension', [(0, 0.03), (9, 0.06), (18, 0.03), (27, 0.04), (36, 0.04)])
    autoplay('musicRhythm', [(0, 0.10), (9, 0.22), (18, 0.09), (27, 0.55), (36, 0.55)])
    autoplay('musicRelease', [(0, 0.04), (9, 0.02), (18, 0.58), (27, 0.08), (36, 0.08)])
    autoplay('musicLead', [(0, 0.24), (9, 0.16), (18, 0.22), (27, 0.14), (36, 0.14)])
    # 把每层再乘总线/主控增益（与 build_preview 不同：这里 autoplay 没乘增益，所以整体缩放）
    mix *= MASTER
    # 简化：环境与配乐按总线系数分别缩放（近似：环境 ×AMB、配乐 ×MUS×LAY；对样带演示足够）
    mix *= 0.93

    if ms is not None:
        mv = np.asarray(ms.synthesize(lambda t: (25.0 if t < 27 else 14.0, 0.55 if t < 27 else 0.4), dur, 20261220), dtype=np.float64)
        add(mix, mv * 0.30, 0.0, 1.0, 0.0)

    def sfx(key, t, gain=0.8, pan=0.0, rate=1.0):
        x = load(key)
        if x.ndim == 1 and rate != 1.0:
            idx = np.clip((np.arange(int(x.size / rate)) * rate).astype(int), 0, x.size - 1)
            x = x[idx]
        add(mix, x, t, gain, pan)

    sfx('uiConfirm', 0.15, 0.6)
    sfx('evCityStamp', 3.2, 0.55, 0.15)
    sfx('vehHorn', 5.4, 0.55, 0.1)
    sfx('evCityRest', 10.2, 0.5, -0.2)
    sfx('evT14TunnelEcho', 13.3, 0.5)
    sfx('evCityStamp', 20.4, 0.55, 0.1)
    sfx('photoShutter', 22.3, 0.7)
    sfx('evW01RainSurge', 27.2, 0.55)
    sfx('evA07SkidLine', 30.2, 0.5)
    sfx('thunder1', 31.0, 0.35, -0.2)
    sfx('evStingS', 34.0, 0.6)

    mix = soft_clip(mix, 0.94)
    wav_out = os.path.join(TMP, 'city_audio_demo_preview.wav')
    m1.write_wav(wav_out, np.clip(mix, -1.0, 1.0))
    info, _ = m1.normalize_to_lufs(wav_out, -24.0, max_iter=6, peak_ceiling_dbfs=-1.0, metric='i')
    mp3_out = os.path.join(EVID, 'city-demo-preview.mp3')
    cmd = ['ffmpeg', '-y', '-hide_banner', '-loglevel', 'error', '-i', wav_out,
           '-c:a', 'libmp3lame', '-b:a', '192k', mp3_out]
    r = subprocess.run(cmd, capture_output=True, text=True, encoding='utf-8', errors='replace')
    if r.returncode != 0:
        mp3_out = os.path.join(EVID, 'city-demo-preview.ogg')
        encode_ogg(wav_out, os.path.basename(mp3_out), '160k', 2, out_dir=EVID)
    preview = {
        'file': os.path.basename(mp3_out), 'duration_s': dur,
        'lufs_i': info.get('lufs_i'), 'lufs_m_max': info.get('lufs_m_max'), 'peak_dbfs': info.get('peak_dbfs_ebur128'),
        'target_lufs': -24.0, 'peak_ceiling_dbfs': -1.0,
        'note': '36s 城市线离线混音试听样带（非浏览器实时录音）：0-9 day S1 园区 → 9-18 dusk S2 主干道 → 18-27 night S5 村口 → 27-36 rain S4 骑楼暴雨；含打卡/歇脚/鸣笛/快门/打滑/雷/S 级结算音',
    }
    with open(os.path.join(EVID, 'city-preview.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(preview, f, ensure_ascii=False, indent=2)
    print('[city-preview] %s  LUFS %s  peak %s' % (mp3_out, preview['lufs_i'], preview['peak_dbfs']))
    return preview


def main():
    manifest = build_all()
    build_preview(manifest)
    build_city_preview(manifest)


if __name__ == '__main__':
    main()