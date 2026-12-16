#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""电机声三实现常量一致性校验（2026-12-14 起）。

校验对象（同一口径的三个实现）：
    1. 音频/电机声/motor_params.json      —— 单一事实源（参数）
    2. 音频/电机声/motor_synth.py         —— 权威逐采样核心（Python，离线）
    3. tools/audio/synth_m1_audio.py      —— M1 素材合成（复用 2 的 synthesize()）
    4. game/Assets/Scripts/Runtime/MotorSound.cs —— 运行时实时合成（C#，引擎）

纯标准库，无第三方依赖。退出码 0 = 全部一致；1 = 有 MISMATCH。
结果同时写到 音频/电机声/parity_result.json。

用法：python tools/audio/verify_motor_parity.py
"""

import json
import math
import os
import re
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
PARAM_PATH = os.path.join(ROOT, '音频', '电机声', 'motor_params.json')
SYNTH_PATH = os.path.join(ROOT, '音频', '电机声', 'motor_synth.py')
M1_PATH = os.path.join(ROOT, 'tools', 'audio', 'synth_m1_audio.py')
CS_PATH = os.path.join(ROOT, 'game', 'Assets', 'Scripts', 'Runtime', 'MotorSound.cs')
RESULT_PATH = os.path.join(ROOT, '音频', '电机声', 'parity_result.json')

REL_TOL = 1e-6      # C# 侧 K 系列是 float32，留足精度余量
results = []


def check(name, ok, detail=''):
    results.append({'项': name, '结果': 'OK' if ok else 'FAIL', '明细': detail})
    print('[%s] %s%s' % ('OK' if ok else 'FAIL', name, ('  ' + detail) if detail else ''))


def close(a, b, tol=REL_TOL):
    return abs(a - b) <= tol * max(1.0, abs(a), abs(b))


def f32(x):
    """按 IEEE-754 单精度舍入，用于比对 C# float 表达式。"""
    return struct.unpack('f', struct.pack('f', x))[0]


def main():
    with open(PARAM_PATH, encoding='utf-8') as f:
        p = json.load(f)
    phys = p['物理口径']
    D, P_POLES, GEAR, ORDER = phys['轮径m'], phys['极对数'], phys['齿轮齿数'], phys['啸叫阶次']
    k_e = P_POLES / (3.6 * math.pi * D)
    k_w = k_e * ORDER
    k_g = GEAR / (3.6 * math.pi * D)
    wrap = 2.0 * math.pi * phys['相位回绕周期数']

    # ---- 2) motor_synth.py：直接 import（纯标准库） ----
    sys.path.insert(0, os.path.join(ROOT, '音频', '电机声'))
    import motor_synth as ms

    check('motor_synth: 轮径', ms.WHEEL_DIAMETER_M == D, '%r vs %r' % (ms.WHEEL_DIAMETER_M, D))
    check('motor_synth: 极对数', ms.POLE_PAIRS == P_POLES)
    check('motor_synth: 齿轮齿数', ms.GEAR_TEETH == GEAR)
    check('motor_synth: 啸叫阶次', ms.WHINE_ORDER == ORDER)
    check('motor_synth: 主增益', ms.MASTER_GAIN == p['增益与随机']['主增益'])
    check('motor_synth: 随机种子', ms.NOISE_SEED == p['增益与随机']['随机种子'])
    check('motor_synth: 速度上限', ms.V_MAX == p['速度上限kmh'])
    check('motor_synth: 分块样本数', ms.BLOCK == p['分块样本数'])
    check('motor_synth: 速度门', ms.GATE_KMH == p['速度门']['阈值kmh'])
    check('motor_synth: 幅值基础/负载权重',
          ms.AMP_BASE == p['负载映射']['幅值基础'] and ms.AMP_LOAD == p['负载映射']['幅值负载权重'])
    check('motor_synth: 调幅基础/负载权重',
          ms.AM_BASE == p['负载映射']['调幅基础'] and ms.AM_LOAD == p['负载映射']['调幅负载权重'])
    check('motor_synth: 音高微抖',
          ms.JIT_FEEDBACK == p['音高微抖']['递推系数'] and ms.JIT_STEP == p['音高微抖']['随机步长'])
    check('motor_synth: 齿轮啮合',
          ms.GEAR_AMP == p['齿轮啮合']['权重'] and ms.GEAR_DECAY == p['齿轮啮合']['包络衰减'])
    check('motor_synth: 胎噪',
          ms.TIRE_AMP == p['胎噪']['权重'] and ms.TIRE_SPEED_EXP == p['胎噪']['速度指数']
          and ms.TIRE_LP == p['胎噪']['低通递推系数'] and ms.TIRE_HP == p['胎噪']['高通递推系数'])
    check('motor_synth: 风噪（2026-12-16 新增）',
          ms.WIND_AMP == p['风噪']['权重'] and ms.WIND_SPEED_EXP == p['风噪']['速度指数']
          and ms.WIND_LP == p['风噪']['低通递推系数'] and ms.WIND_HP == p['风噪']['高通递推系数'])
    check('motor_synth: 电机底噪（2026-12-16 第 2 轮新增）',
          ms.MOTOR_NOISE_AMP == p['电机底噪']['权重']
          and ms.MOTOR_NOISE_LP == p['电机底噪']['低通递推系数']
          and ms.MOTOR_NOISE_HP == p['电机底噪']['高通递推系数'])
    check('motor_synth: 幅值微抖（2026-12-16 第 2 轮新增）',
          ms.WOB_FEEDBACK == p['幅值微抖']['递推系数'] and ms.WOB_STEP == p['幅值微抖']['随机步长'])
    check('motor_synth: K_E', close(ms.K_E, k_e, 1e-12), '%.12f vs %.12f' % (ms.K_E, k_e))
    check('motor_synth: K_W', close(ms.K_W, k_w, 1e-12), '%.12f vs %.12f' % (ms.K_W, k_w))
    check('motor_synth: K_G', close(ms.K_G, k_g, 1e-12), '%.12f vs %.12f' % (ms.K_G, k_g))
    check('motor_synth: PHASE_WRAP', close(ms.PHASE_WRAP, wrap, 1e-12))
    check('motor_synth: FADE 样本数',
          ms.FADE == int(p['首尾淡入淡出ms'] / 1000.0 * ms.SR), str(ms.FADE))

    harm_ok = len(ms.HARMONICS) == len(p['谐波'])
    if harm_ok:
        for got, want in zip(ms.HARMONICS, p['谐波']):
            harm_ok &= (got[0] == want['阶次'] and close(got[1], want['权重'], 1e-12)
                        and close(got[2], want.get('负载权重', 0.0), 1e-12)
                        and close(got[3], want['相位'], 1e-12)
                        and got[4] == bool(want.get('带调幅')))
    check('motor_synth: 谐波表', harm_ok, '%d 项' % len(ms.HARMONICS))

    # ---- 3) synth_m1_audio.py：确认不再本地定义常量，且复用核心 ----
    with open(M1_PATH, encoding='utf-8') as f:
        m1_src = f.read()
    check('synth_m1_audio: 引用 _ms.K_E', '_ms.K_E' in m1_src)
    check('synth_m1_audio: 复用 _ms.synthesize', '_ms.synthesize' in m1_src)
    check('synth_m1_audio: 无本地 K_E 数值定义',
          re.search(r'^K_E\s*=\s*[0-9]', m1_src, re.M) is None)
    check('synth_m1_audio: 无本地 WHEEL_DIAMETER_M 数值定义',
          re.search(r'^WHEEL_DIAMETER_M\s*=\s*[0-9]', m1_src, re.M) is None)

    # ---- 4) MotorSound.cs：正则提取显式常量（运行时副本） ----
    with open(CS_PATH, encoding='utf-8') as f:
        cs = f.read()

    def cs_num(pattern, cast=float):
        m = re.search(pattern, cs)
        return cast(m.group(1)) if m else None

    csd = {
        '轮径': cs_num(r'WheelDiameterM\s*=\s*([0-9.]+)f'),
        '极对数': cs_num(r'PolePairs\s*=\s*([0-9.]+)f'),
        '齿轮齿数': cs_num(r'GearTeeth\s*=\s*([0-9.]+)f'),
        '啸叫阶次': cs_num(r'WhineOrder\s*=\s*([0-9.]+)f'),
        '速度上限': cs_num(r'MaxSpeedKmh\s*=\s*([0-9.]+)f'),
        '主增益': cs_num(r'MasterGain\s*=\s*([0-9.]+)'),
        '随机种子': cs_num(r'NoiseSeed\s*=\s*(\d+)', int),
        '相位回绕': cs_num(r'PhaseWrap\s*=\s*([0-9.]+)'),
    }
    check('MotorSound.cs: 轮径', csd['轮径'] == D, '%r' % csd['轮径'])
    check('MotorSound.cs: 极对数', csd['极对数'] == P_POLES)
    check('MotorSound.cs: 齿轮齿数', csd['齿轮齿数'] == GEAR)
    check('MotorSound.cs: 啸叫阶次', csd['啸叫阶次'] == ORDER)
    check('MotorSound.cs: 速度上限', csd['速度上限'] == p['速度上限kmh'])
    check('MotorSound.cs: 主增益', csd['主增益'] == p['增益与随机']['主增益'])
    check('MotorSound.cs: 随机种子', csd['随机种子'] == p['增益与随机']['随机种子'])
    check('MotorSound.cs: 相位回绕', close(csd['相位回绕'], wrap, 1e-12),
          '%.11f vs %.11f' % (csd['相位回绕'], wrap))
    check('MotorSound.cs: K 系列(float32 复算)',
          close(f32(csd['极对数'] / (3.6 * f32(math.pi) * csd['轮径'])), f32(k_e), 1e-6),
          'float32(K_E)=%.7f vs %.7f' % (f32(csd['极对数'] / (3.6 * f32(math.pi) * csd['轮径'])), f32(k_e)))
    check('MotorSound.cs: 分块=32', re.search(r'const\s+int\s+block\s*=\s*32\s*;', cs) is not None)
    check('MotorSound.cs: 采样率 44100 字面量存在', '44100' in cs)

    # ---- 2026-12-16 听感返工新增校验：负载映射 / 齿轮 / 胎噪 / 风噪 / 谐波表 ----
    csd2 = {
        '幅值基础': cs_num(r'AmpBase\s*=\s*([0-9.]+)'),
        '幅值负载权重': cs_num(r'AmpLoad\s*=\s*([0-9.]+)'),
        '调幅基础': cs_num(r'AmBase\s*=\s*([0-9.]+)'),
        '调幅负载权重': cs_num(r'AmLoad\s*=\s*([0-9.]+)'),
        '齿轮权重': cs_num(r'GearAmp\s*=\s*([0-9.]+)'),
        '齿轮包络衰减': cs_num(r'GearDecay\s*=\s*([0-9.]+)'),
        '胎噪权重': cs_num(r'TireAmp\s*=\s*([0-9.]+)'),
        '胎噪速度指数': cs_num(r'TireSpeedExp\s*=\s*([0-9.]+)'),
        '胎噪低通': cs_num(r'TireLp\s*=\s*([0-9.]+)'),
        '胎噪高通': cs_num(r'TireHp\s*=\s*([0-9.]+)'),
        '风噪权重': cs_num(r'WindAmp\s*=\s*([0-9.]+)'),
        '风噪速度指数': cs_num(r'WindSpeedExp\s*=\s*([0-9.]+)'),
        '风噪低通': cs_num(r'WindLp\s*=\s*([0-9.]+)'),
        '风噪高通': cs_num(r'WindHp\s*=\s*([0-9.]+)'),
        '电机底噪权重': cs_num(r'MotorNoiseAmp\s*=\s*([0-9.]+)'),
        '电机底噪低通': cs_num(r'MotorNoiseLp\s*=\s*([0-9.]+)'),
        '电机底噪高通': cs_num(r'MotorNoiseHp\s*=\s*([0-9.]+)'),
        '幅值微抖递推': cs_num(r'WobFeedback\s*=\s*([0-9.]+)'),
        '幅值微抖步长': cs_num(r'WobStep\s*=\s*([0-9.]+)'),
    }
    want2 = {
        '幅值基础': p['负载映射']['幅值基础'], '幅值负载权重': p['负载映射']['幅值负载权重'],
        '调幅基础': p['负载映射']['调幅基础'], '调幅负载权重': p['负载映射']['调幅负载权重'],
        '齿轮权重': p['齿轮啮合']['权重'], '齿轮包络衰减': p['齿轮啮合']['包络衰减'],
        '胎噪权重': p['胎噪']['权重'], '胎噪速度指数': p['胎噪']['速度指数'],
        '胎噪低通': p['胎噪']['低通递推系数'], '胎噪高通': p['胎噪']['高通递推系数'],
        '风噪权重': p['风噪']['权重'], '风噪速度指数': p['风噪']['速度指数'],
        '风噪低通': p['风噪']['低通递推系数'], '风噪高通': p['风噪']['高通递推系数'],
        '电机底噪权重': p['电机底噪']['权重'], '电机底噪低通': p['电机底噪']['低通递推系数'],
        '电机底噪高通': p['电机底噪']['高通递推系数'],
        '幅值微抖递推': p['幅值微抖']['递推系数'], '幅值微抖步长': p['幅值微抖']['随机步长'],
    }
    for k, want in want2.items():
        check('MotorSound.cs: ' + k, csd2[k] is not None and close(csd2[k], want),
              '%r vs %r' % (csd2[k], want))
    cs_harm = re.findall(
        r'new Harmonic\(\s*([0-9.]+)\s*,\s*([0-9.]+)\s*,\s*([0-9.]+)\s*,\s*([0-9.]+)\s*,\s*(true|false)\s*\)', cs)
    want_harm = [(float(h['阶次']), float(h['权重']), float(h.get('负载权重', 0.0)),
                  float(h['相位']), bool(h.get('带调幅'))) for h in p['谐波']]
    got_harm = [(float(a), float(b), float(c), float(d), e == 'true') for a, b, c, d, e in cs_harm]
    harm_cs_ok = len(got_harm) == len(want_harm) and all(
        g[0] == w[0] and close(g[1], w[1]) and close(g[2], w[2]) and close(g[3], w[3]) and g[4] == w[4]
        for g, w in zip(got_harm, want_harm))
    check('MotorSound.cs: 谐波表', harm_cs_ok, '%d 项' % len(got_harm))

    n_fail = sum(1 for r in results if r['结果'] == 'FAIL')
    summary = {'时间': __import__('datetime').datetime.now().isoformat(timespec='seconds'),
               '结论': 'PASS' if n_fail == 0 else 'FAIL(%d)' % n_fail,
               '通过': len(results) - n_fail, '失败': n_fail, '总数': len(results),
               '明细': results}
    with open(RESULT_PATH, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(summary, f, ensure_ascii=False, indent=2)
        f.write('\n')
    print('---')
    print('%d / %d 通过；结果已写入 %s' % (len(results) - n_fail, len(results), RESULT_PATH))
    return 0 if n_fail == 0 else 1


if __name__ == '__main__':
    sys.exit(main())
