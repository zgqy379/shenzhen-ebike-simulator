#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
电机声参考合成（深圳电鸡模拟器 · M0 必做项，需求文档 10.2 / 13.7）

纯标准库，无第三方依赖。逐采样合成，不是循环录音。

本文件是电机声合成的权威实现（有实测证据链：analyze_motor.py 拟合 r=0.999995、
ebur128 响度链路）：
  - tools/audio/synth_m1_audio.py 直接复用 synthesize()，不再维护第二套算法；
  - C# 运行时 MotorSound.cs 与本文件同口径（引擎内无法共享代码，为必要的副本）；
  - 全部共享参数集中在同目录 motor_params.json（单一事实源）；
  - 三处一致性由 tools/audio/verify_motor_parity.py 机器校验（2026-12-14 起）。

参数映射
    v    速度，km/h，0–25（需求 5.3：任何情况下不超过 25）
    L    负载，0–1（油门 / 加速需求；滑行时为 0）
    f_e  电气频率 = 极对数 × 轮速 = P × v / (3.6 × π × D)
    f_w  啸叫主频 = 6 × f_e，随速度线性连续变化
    负载只改音色与响度，不改音高，所以主频与速度一一对应。

2026-12-16 听感返工（第 2 轮，对照轮毂电机 NVH 论文 + 真实 CC0 录音频谱）：
    - 谐波按实测轮毂电机电磁阶次族重排：只保留 1/2/4/6/12/18 次稀疏阶次，去掉
      1/3/4/5/7 连续堆叠造成的 127 Hz 锯齿嗡鸣；6 次仍为可跟踪的啸叫主峰，但不再
      压过其它成分；
    - 新增电机底噪（带通噪声随负载/速度门起伏）与幅值微抖，让啸叫有"毛边"不再像纯音；
    - 胎噪改为 80–400 Hz 低频路噪打底（速度指数 1.3），风噪收窄到 180–1100 Hz；
    - 负载幅值基础由 0.12 降到 0.05：滑行时电机几乎只剩底噪，加速时才有"嗡嗡"声；
    - 主增益 0.70 → 0.62，整体响度仍靠 M1 混音参考配平到 −16 LUFS。

用法
    python motor_synth.py [--out 目录]

输出（默认写到脚本所在目录）
    sweep_0_25_30s.wav / .csv    验收用：0→25 km/h 匀速扫描 30 s，恒定负载 0.6
    ride_40s.wav / .csv          听感用：起步、巡航、滑行、轻刹、再加速、停车
    load_compare_12s.wav / .csv  同一速度 15 km/h，三档负载
    同名 csv 是控制轨：每 10 ms 一行 time_s, speed_kmh, load

其它实现要跟进时：改 motor_params.json 后跑 verify_motor_parity.py，
通过后才可提交；不要在别处复制常量。
"""

import json
import math
import os
import random
import sys
import wave
from array import array

HERE = os.path.dirname(os.path.abspath(__file__))


def load_params(path=None):
    """读取 motor_params.json（与本文件同目录）。派生量不入库，按公式现算。"""
    with open(path or os.path.join(HERE, 'motor_params.json'), encoding='utf-8') as f:
        return json.load(f)


P = load_params()

SR = P['采样率Hz']
V_MAX = P['速度上限kmh']
WHEEL_DIAMETER_M = P['物理口径']['轮径m']       # 小型电鸡轮径
POLE_PAIRS = P['物理口径']['极对数']            # 轮毂电机极对数
GEAR_TEETH = P['物理口径']['齿轮齿数']          # 减速齿轮齿数
WHINE_ORDER = P['物理口径']['啸叫阶次']         # 啸叫主频 = WHINE_ORDER × f_e
K_E = POLE_PAIRS / (3.6 * math.pi * WHEEL_DIAMETER_M)   # 电气频率，Hz 每 km/h
K_W = K_E * WHINE_ORDER                         # 啸叫主频，Hz 每 km/h
K_G = GEAR_TEETH / (3.6 * math.pi * WHEEL_DIAMETER_M)   # 齿轮啮合频率，Hz 每 km/h
MASTER_GAIN = P['增益与随机']['主增益']
NOISE_SEED = P['增益与随机']['随机种子']
BLOCK = P['分块样本数']
FADE = int(P['首尾淡入淡出ms'] / 1000.0 * SR)   # 首尾淡入淡出样本数
TWO_PI = 2.0 * math.pi
PHASE_WRAP = TWO_PI * P['物理口径']['相位回绕周期数']   # 各次谐波的公共周期，防长跑精度漂移
GATE_KMH = P['速度门']['阈值kmh']               # 低于该速度电机淡出（静止无声）

AMP_BASE = P['负载映射']['幅值基础']            # amp = g * (AMP_BASE + AMP_LOAD * load)
AMP_LOAD = P['负载映射']['幅值负载权重']
AM_BASE = P['负载映射']['调幅基础']             # am = 1 - (AM_BASE + AM_LOAD*load) * (0.5+0.5 sin 2φe)
AM_LOAD = P['负载映射']['调幅负载权重']
JIT_FEEDBACK = P['音高微抖']['递推系数']        # jit = jit*JIT_FEEDBACK + JIT_STEP*(rand-0.5)
JIT_STEP = P['音高微抖']['随机步长']
GEAR_AMP = P['齿轮啮合']['权重']
GEAR_DECAY = P['齿轮啮合']['包络衰减']
TIRE_AMP = P['胎噪']['权重']
TIRE_SPEED_EXP = P['胎噪']['速度指数']
TIRE_LP = P['胎噪']['低通递推系数']
TIRE_HP = P['胎噪']['高通递推系数']
WIND_AMP = P['风噪']['权重']
WIND_SPEED_EXP = P['风噪']['速度指数']
WIND_LP = P['风噪']['低通递推系数']
WIND_HP = P['风噪']['高通递推系数']
MOTOR_NOISE_AMP = P['电机底噪']['权重']
MOTOR_NOISE_LP = P['电机底噪']['低通递推系数']
MOTOR_NOISE_HP = P['电机底噪']['高通递推系数']
WOB_FEEDBACK = P['幅值微抖']['递推系数']
WOB_STEP = P['幅值微抖']['随机步长']

# (阶次, 基础权重, 负载权重, 相位偏移, 是否带 am 调幅)——顺序即浮点累加顺序，勿随意调整。
HARMONICS = [
    (h['阶次'], h['权重'], h.get('负载权重', 0.0), h['相位'], bool(h.get('带调幅')))
    for h in P['谐波']
]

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


def synthesize(profile, duration, seed=NOISE_SEED):
    """核心逐采样合成：profile(t) -> (v km/h, load 0..1)。返回 float array（单声道，-1..1）。

    这是电机声的唯一权威采样循环：关键帧 profile 与外部函数 profile 共用，
    保证离线样例与 M1 素材的口径、随机源、浮点累加顺序完全一致。
    """
    n = int(round(duration * SR))
    rng = random.Random(seed)
    out = array('f', [0.0]) * n
    phi_e = 0.0      # 电气相位
    phi_g = 0.0      # 齿轮相位
    tick = 0.0       # 齿轮啮合的脉冲包络
    lp1 = 0.0        # 胎噪两级低通
    lp2 = 0.0
    hp = 0.0         # 胎噪高通
    wlp1 = 0.0       # 风噪两级低通
    wlp2 = 0.0
    whp = 0.0        # 风噪高通
    nlp1 = 0.0       # 电机底噪两级低通
    nlp2 = 0.0
    nhp = 0.0        # 电机底噪高通
    jit = 0.0        # 音高微抖（慢随机游走，约 ±0.4%）
    wob = 0.0        # 幅值微抖（慢随机游走，约 ±2%）
    for b in range(0, n, BLOCK):
        va, la = profile(b / SR)
        vb, lb = profile(min(b + BLOCK, n) / SR)
        m = min(BLOCK, n - b)
        dv = (vb - va) / m
        dl = (lb - la) / m
        v = va
        load = la
        for k in range(m):
            g = smooth01(v / GATE_KMH)                # 1 km/h 以下淡出：静止时电机无声
            jit = jit * JIT_FEEDBACK + JIT_STEP * (rng.random() - 0.5)
            wob = wob * WOB_FEEDBACK + WOB_STEP * (rng.random() - 0.5)
            phi_e += TWO_PI * K_E * v * (1.0 + jit) / SR
            if phi_e >= PHASE_WRAP:
                phi_e -= PHASE_WRAP
            amp = g * (AMP_BASE + AMP_LOAD * load)    # 负载 → 响度
            am = 1.0 - (AM_BASE + AM_LOAD * load) * (0.5 + 0.5 * math.sin(2.0 * phi_e))
            motor_sum = 0.0
            for order, w_base, w_load, phase_off, use_am in HARMONICS:
                if use_am:
                    # whine 项无负载权重；保持与原始表达式一致的乘法顺序 (w_base*am)*sin。
                    term = w_base * am * math.sin(order * phi_e + phase_off)
                else:
                    term = (w_base + w_load * load) * math.sin(order * phi_e + phase_off)
                motor_sum += term
            motor = amp * (1.0 + wob) * motor_sum
            phi_g += TWO_PI * K_G * v / SR
            if phi_g >= TWO_PI:
                phi_g -= TWO_PI
                tick = 1.0
            tick *= GEAR_DECAY
            gear = GEAR_AMP * g * tick * (rng.random() * 2.0 - 1.0)   # 齿轮啮合的细碎脉冲
            w = rng.random() * 2.0 - 1.0
            lp1 += TIRE_LP * (w - lp1)
            lp2 += TIRE_LP * (lp1 - lp2)
            hp += TIRE_HP * (lp2 - hp)
            tire = TIRE_AMP * (v / V_MAX) ** TIRE_SPEED_EXP * (lp2 - hp)   # 胎噪，随速度增长
            ww = rng.random() * 2.0 - 1.0
            wlp1 += WIND_LP * (ww - wlp1)
            wlp2 += WIND_LP * (wlp1 - wlp2)
            whp += WIND_HP * (wlp2 - whp)
            wind = WIND_AMP * (v / V_MAX) ** WIND_SPEED_EXP * (wlp2 - whp)  # 风噪（宽带嘶声），随速度平方增长
            wm = rng.random() * 2.0 - 1.0
            nlp1 += MOTOR_NOISE_LP * (wm - nlp1)
            nlp2 += MOTOR_NOISE_LP * (nlp1 - nlp2)
            nhp += MOTOR_NOISE_HP * (nlp2 - nhp)
            motor_noise = MOTOR_NOISE_AMP * amp * (nlp2 - nhp)  # 电机底噪：贴着负载的带通"毛边"
            out[b + k] = MASTER_GAIN * (motor + motor_noise + gear + tire + wind)
            v += dv
            load += dl
    fade = FADE                                    # 首尾淡入淡出，避免文件边界爆音
    for i in range(fade):
        out[i] *= i / fade
        out[n - 1 - i] *= i / fade
    return out


def render(keys, duration, linear=False, seed=NOISE_SEED):
    """关键帧接口的薄封装（保持既有调用方式）。"""
    return synthesize(make_profile(keys, linear), duration, seed)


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
    out_dir = HERE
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
