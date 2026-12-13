#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
电机声参考合成（深圳电鸡模拟器 · M0 必做项，需求文档 10.2 / 13.7）

纯标准库，无第三方依赖。逐采样合成，不是循环录音。

参数映射
    v    速度，km/h，0–25（需求 5.3：任何情况下不超过 25）
    L    负载，0–1（油门 / 加速需求；滑行时为 0）
    f_e  电气频率 = 极对数 × 轮速 = P × v / (3.6 × π × D)
    f_w  啸叫主频 = 6 × f_e，随速度线性连续变化
    负载只改音色与响度，不改音高，所以主频与速度一一对应。

用法
    python motor_synth.py [--out 目录]

输出（默认写到脚本所在目录）
    sweep_0_25_30s.wav / .csv    验收用：0→25 km/h 匀速扫描 30 s，恒定负载 0.6
    ride_40s.wav / .csv          听感用：起步、巡航、滑行、轻刹、再加速、停车
    load_compare_12s.wav / .csv  同一速度 15 km/h，三档负载
    同名 csv 是控制轨：每 10 ms 一行 time_s, speed_kmh, load

引擎内实现时把 render() 的逐采样逻辑原样移植到 C#（OnAudioFilterRead），
参数 v 与 L 由车辆物理每帧给出。
"""

import math
import os
import random
import sys
import wave
from array import array

SR = 44100
V_MAX = 25.0
WHEEL_DIAMETER_M = 0.40      # 小型电鸡轮径
POLE_PAIRS = 23              # 轮毂电机极对数
GEAR_TEETH = 27              # 减速齿轮齿数
K_E = POLE_PAIRS / (3.6 * math.pi * WHEEL_DIAMETER_M)   # 电气频率，Hz 每 km/h
WHINE_ORDER = 6              # 啸叫主频 = 6 × f_e
K_W = K_E * WHINE_ORDER      # 啸叫主频，Hz 每 km/h
K_G = GEAR_TEETH / (3.6 * math.pi * WHEEL_DIAMETER_M)   # 齿轮啮合频率，Hz 每 km/h
MASTER_GAIN = 0.55
BLOCK = 32
TWO_PI = 2.0 * math.pi
PHASE_WRAP = TWO_PI * 36     # 1、2、4、6、12、18 次谐波的公共周期

SCENARIOS = {
    'sweep_0_25_30s': {
        'duration': 30.0,
        'linear': True,
        'keys': [(0.0, 0.0, 0.6), (30.0, 25.0, 0.6)],
    },
    'ride_40s': {
        'duration': 40.0,
        'linear': False,
        'keys': [
            (0.0, 0.0, 0.0), (1.0, 0.0, 0.9), (6.0, 18.0, 0.9), (7.0, 18.0, 0.45),
            (12.0, 18.0, 0.45), (17.0, 25.0, 0.85), (18.0, 25.0, 0.5), (22.0, 25.0, 0.5),
            (27.0, 14.0, 0.0), (31.0, 8.0, 0.0), (32.0, 8.0, 0.8), (36.0, 20.0, 0.8),
            (37.0, 20.0, 0.2), (40.0, 0.0, 0.1),
        ],
    },
    'load_compare_12s': {
        'duration': 12.0,
        'linear': False,
        'keys': [
            (0.0, 15.0, 0.2), (4.0, 15.0, 0.2), (4.3, 15.0, 0.9),
            (8.0, 15.0, 0.9), (8.3, 15.0, 0.5), (12.0, 15.0, 0.5),
        ],
    },
}


def make_profile(keys, linear):
    """关键帧 (t, v, L) → 任意时刻的 (v, L)。linear=False 时用余弦缓动。"""
    def at(t):
        if t <= keys[0][0]:
            return keys[0][1], keys[0][2]
        for (t0, v0, l0), (t1, v1, l1) in zip(keys, keys[1:]):
            if t <= t1:
                u = (t - t0) / (t1 - t0) if t1 > t0 else 1.0
                if not linear:
                    u = 0.5 - 0.5 * math.cos(math.pi * u)
                return v0 + (v1 - v0) * u, l0 + (l1 - l0) * u
        return keys[-1][1], keys[-1][2]
    return at


def smooth01(x):
    if x <= 0.0:
        return 0.0
    if x >= 1.0:
        return 1.0
    return x * x * (3.0 - 2.0 * x)


def render(keys, duration, linear=False, seed=20261213):
    """逐采样合成，返回 float 数组（单声道，-1 到 1）。"""
    prof = make_profile(keys, linear)
    n = int(round(duration * SR))
    rng = random.Random(seed)
    out = array('f', [0.0]) * n
    phi_e = 0.0      # 电气相位
    phi_g = 0.0      # 齿轮相位
    tick = 0.0       # 齿轮啮合的脉冲包络
    lp1 = 0.0        # 胎噪两级低通
    lp2 = 0.0
    hp = 0.0         # 胎噪高通
    jit = 0.0        # 音高微抖（慢随机游走，约 ±0.4%）
    for b in range(0, n, BLOCK):
        va, la = prof(b / SR)
        vb, lb = prof(min(b + BLOCK, n) / SR)
        m = min(BLOCK, n - b)
        dv = (vb - va) / m
        dl = (lb - la) / m
        v = va
        load = la
        for k in range(m):
            g = smooth01(v / 1.0)                      # 1 km/h 以下淡出：静止时电机无声
            jit = jit * 0.9995 + 4.4e-5 * (rng.random() - 0.5)
            phi_e += TWO_PI * K_E * v * (1.0 + jit) / SR
            if phi_e >= PHASE_WRAP:
                phi_e -= PHASE_WRAP
            amp = g * (0.12 + 0.88 * load)             # 负载 → 响度
            am = 1.0 - (0.10 + 0.18 * load) * (0.5 + 0.5 * math.sin(2.0 * phi_e))
            motor = amp * (
                0.55 * am * math.sin(6.0 * phi_e)                              # 啸叫主频 6 f_e
                + (0.10 + 0.25 * load) * math.sin(12.0 * phi_e + 0.7)          # 负载 → 音色亮度
                + (0.03 + 0.10 * load) * math.sin(18.0 * phi_e + 1.9)
                + 0.10 * math.sin(phi_e)                                       # 电气基频与低次谐波
                + 0.12 * math.sin(2.0 * phi_e + 0.4)
                + 0.10 * math.sin(4.0 * phi_e + 1.1)
            )
            phi_g += TWO_PI * K_G * v / SR
            if phi_g >= TWO_PI:
                phi_g -= TWO_PI
                tick = 1.0
            tick *= 0.985
            gear = 0.07 * g * tick * (rng.random() * 2.0 - 1.0)                # 齿轮啮合的细碎脉冲
            w = rng.random() * 2.0 - 1.0
            lp1 += 0.11 * (w - lp1)
            lp2 += 0.11 * (lp1 - lp2)
            hp += 0.017 * (lp2 - hp)
            tire = 0.35 * (v / V_MAX) ** 1.6 * (lp2 - hp)                     # 胎噪，随速度增长
            out[b + k] = MASTER_GAIN * (motor + gear + tire)
            v += dv
            load += dl
    fade = int(0.005 * SR)                          # 首尾 5 ms 淡入淡出，避免文件边界爆音
    for i in range(fade):
        out[i] *= i / fade
        out[n - 1 - i] *= i / fade
    return out


def write_wav(path, samples):
    pcm = array('h', (int(max(-1.0, min(1.0, s)) * 32767.0) for s in samples))
    if sys.byteorder != 'little':
        pcm.byteswap()
    with wave.open(path, 'wb') as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())


def write_csv(path, keys, duration, linear):
    prof = make_profile(keys, linear)
    step = SR // 100
    n = int(round(duration * SR))
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        f.write('time_s,speed_kmh,load\n')
        for i in range(0, n + 1, step):
            v, load = prof(i / SR)
            f.write('%.3f,%.4f,%.4f\n' % (i / SR, v, load))


def level_db(samples):
    peak = max(abs(s) for s in samples) or 1e-12
    rms = math.sqrt(sum(s * s for s in samples) / len(samples)) or 1e-12
    return 20.0 * math.log10(peak), 20.0 * math.log10(rms)


def main(argv):
    out_dir = os.path.dirname(os.path.abspath(__file__))
    if '--out' in argv:
        out_dir = argv[argv.index('--out') + 1]
    os.makedirs(out_dir, exist_ok=True)
    for name, sc in SCENARIOS.items():
        top = max(k[1] for k in sc['keys'])
        if top > V_MAX:
            raise SystemExit('%s 的速度 %.1f 超过上限 %.1f km/h' % (name, top, V_MAX))
        samples = render(sc['keys'], sc['duration'], sc['linear'])
        wav = os.path.join(out_dir, name + '.wav')
        write_wav(wav, samples)
        write_csv(os.path.join(out_dir, name + '.csv'), sc['keys'], sc['duration'], sc['linear'])
        peak_db, rms_db = level_db(samples)
        print('%s  %.1f s  峰值 %.1f dBFS  RMS %.1f dBFS' % (name, len(samples) / SR, peak_db, rms_db))
    print('啸叫主频 = %.3f Hz × 速度(km/h)；25 km/h 时 %.1f Hz' % (K_W, K_W * V_MAX))


if __name__ == '__main__':
    main(sys.argv[1:])
