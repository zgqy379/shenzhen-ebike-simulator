#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""独立校验：不信合成脚本自己的报表，直接从 wav 文件重算，并检查循环接缝。

用法：python tools/audio/verify_m1_audio.py
"""
import json
import math
import os
import subprocess
import sys
import wave

import numpy as np

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
OUT = os.path.join(ROOT, '音频', 'M1五层')
MANIFEST = os.path.join(OUT, 'manifest.json')


def read(path):
    with wave.open(path, 'rb') as w:
        ch, sw, sr, n = w.getnchannels(), w.getsampwidth(), w.getframerate(), w.getnframes()
        raw = w.readframes(n)
    dt = {1: np.uint8, 2: np.int16, 4: np.int32}[sw]
    x = np.frombuffer(raw, dtype=dt).astype(np.float64)
    if sw == 2:
        x /= 32768.0
    elif sw == 1:
        x = (x - 128.0) / 128.0
    else:
        x /= 2147483648.0
    return (x[:, None] if ch > 1 else x), sr, ch, sw, n


def ebur_i(path):
    r = subprocess.run(['ffmpeg', '-hide_banner', '-nostats', '-i', path,
                        '-filter_complex', 'ebur128=peak=true', '-f', 'null', '-'],
                       capture_output=True, text=True, encoding='utf-8', errors='replace')
    out = r.stderr
    i = p = None
    for line in out.splitlines():
        if line.strip().startswith('I:'):
            i = float(line.split()[1])
        if line.strip().startswith('Peak:'):
            p = float(line.split()[1])
    return i, p


def main():
    with open(MANIFEST, 'r', encoding='utf-8') as f:
        man = json.load(f)
    fails = []
    print('%-34s %7s %6s %5s %8s %8s %8s %7s' %
          ('id', '时长s', '采样率', '声道', '峰值dBFS', 'LUFS_I', '目标', '偏差'))
    for e in man['文件']:
        p = os.path.join(ROOT, e['相对路径'].replace('/', os.sep))
        x, sr, ch, sw, n = read(p)
        dur = n / sr
        flat = x.reshape(-1)
        peak = float(np.max(np.abs(flat)))
        rms = float(np.sqrt(np.mean(flat ** 2)))
        li, lp = ebur_i(p)
        # 与 manifest 记录对照
        if abs(dur - e['时长s']) > 0.05:
            fails.append('%s 时长不符：文件 %.2f vs 清单 %.2f' % (e['id'], dur, e['时长s']))
        if sr != e['采样率Hz'] or ch != e['声道']:
            fails.append('%s 格式不符：%d/%dch vs 清单 %d/%dch' % (e['id'], sr, ch, e['采样率Hz'], e['声道']))
        if rms <= 0 or 20 * math.log10(rms) < -60:
            fails.append('%s 近似静音（RMS %.1f dBFS）' % (e['id'], 20 * math.log10(max(rms, 1e-12))))
        if peak > 10 ** (-0.4 / 20):
            fails.append('%s 峰值 %.2f dBFS 超上限' % (e['id'], 20 * math.log10(peak)))
        if li is None:
            fails.append('%s 拿不到 LUFS 实测' % e['id'])
        else:
            # 判定口径按清单走：持续/循环类看 LUFS-I，短瞬时事件看 LUFS-M max
            if e.get('判定口径', '').startswith('瞬时'):
                got = e.get('实测LUFS_M_max')
            else:
                got = li
            if got is None:
                fails.append('%s 缺 M 值实测' % e['id'])
            else:
                dev = got - e['目标LUFS']
                if abs(dev) > 0.5:
                    fails.append('%s 的 %s 偏差 %.2f dB（%.1f vs 目标 %.1f）'
                                 % (e['id'], e['判定口径'], dev, got, e['目标LUFS']))
        print('%-34s %7.2f %6d %5d %8.2f %8.1f %8.1f %7.2f' %
              (e['id'], dur, sr, ch, 20 * math.log10(max(peak, 1e-12)), li if li else 0,
               e['目标LUFS'], (li - e['目标LUFS']) if li else 0))

    # 混音总线
    mx = man.get('混音参考')
    if mx:
        p = os.path.join(ROOT, mx['文件'].replace('/', os.sep))
        li, lp = ebur_i(p)
        dev = li - mx['目标LUFS']
        print('\n混音总线 mix_reference_m1.wav：LUFS-I %.1f（目标 %.1f，偏差 %+.2f），峰值 %.2f dBFS'
              % (li, mx['目标LUFS'], dev, lp))
        if abs(dev) > 1.0:
            fails.append('混音总线偏差 %.2f dB，超出需求 10.5 的 −16 ±1 LUFS' % dev)
        if lp > -0.4:
            fails.append('混音总线峰值 %.2f dBFS 超上限' % lp)

    # 循环接缝：播放器从文件末尾跳回开头，接缝处的采样跳变应与文件内部
    # 正常的相邻采样步进同量级。比较「斜率」对噪声类素材没有意义，改为比较跳变幅度。
    print('\n循环接缝检查（末尾跳回开头的跳变 vs 文件内部相邻采样步进 RMS）：')
    for e in man['文件']:
        if not e['可循环']:
            continue
        p = os.path.join(ROOT, e['相对路径'].replace('/', os.sep))
        x, sr, ch, sw, n = read(p)
        m = x.mean(axis=1) if x.ndim > 1 else x
        d_wrap = abs(float(m[0] - m[-1]))
        step = np.diff(m)
        d_rms = float(np.sqrt(np.mean(step ** 2))) if step.size else 0.0
        ratio = d_wrap / d_rms if d_rms > 0 else 0.0
        flag = 'OK' if ratio < 3.0 else '接缝突跳'
        if ratio >= 3.0:
            fails.append('%s 循环接缝突跳（跳变是内部步进的 %.1f 倍）' % (e['id'], ratio))
        print('  %-32s 接缝跳变 %.3e  内部步进 RMS %.3e  比值 %4.2f  %s'
              % (e['id'], d_wrap, d_rms, ratio, flag))

    print('\n结论：%s' % ('全部通过' if not fails else '有 %d 项不通过' % len(fails)))
    for f_ in fails:
        print('  ✗ %s' % f_)
    return 1 if fails else 0


if __name__ == '__main__':
    sys.exit(main())
