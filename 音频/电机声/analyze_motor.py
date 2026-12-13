#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
电机声频谱验证（深圳电鸡模拟器 · 验收标准 2.6）

纯标准库；有 Pillow 时额外输出频谱图。测量对象是渲染出来的 wav，不是合成脚本里的参数：
逐帧在频带内找最强谱峰，再和 csv 控制轨里的速度做相关。

用法
    python analyze_motor.py [--dir 目录]

输出
    analysis.json              三个样例的测量结果
    sweep_spectrogram.png      三个样例各一张频谱图（有 Pillow 时）

退出码
    扫描样例的主频与速度相关系数低于 0.9 时为 1
"""

import json
import math
import os
import sys
import wave
from array import array

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.dont_write_bytecode = True     # 不在交付目录里留 __pycache__
from motor_synth import K_W  # noqa: E402

WINDOW = 4096
HOP = 2048
BAND = (20.0, 2000.0)
SILENT_DB = -40.0     # 谱峰比全文件最强谱峰低 40 dB 以上的帧视为无声，不计入
R_THRESHOLD = 0.9
V_STATS_MIN = 3.0     # 低于 3 km/h 时主频不到 92 Hz，各次谐波挤在几个频点里，偏差受分辨率限制
LOAD_SEGMENTS = [(0.5, 3.8), (4.6, 7.8), (8.6, 11.8)]   # load_compare_12s 的三段，避开过渡
SAMPLES = (
    ('sweep', 'sweep_0_25_30s', 'Motor sweep 0-25 km/h, 30 s, load 0.6'),
    ('ride', 'ride_40s', 'Ride cycle: start, cruise, coast, brake, re-accelerate, stop'),
    ('load_compare', 'load_compare_12s', 'Constant 15 km/h, load 0.2 / 0.9 / 0.5'),
)


class FFT:
    """迭代基 2 FFT，只算实输入的幅度谱。"""

    def __init__(self, n):
        self.n = n
        bits = n.bit_length() - 1
        self.rev = [0] * n
        for i in range(n):
            r = 0
            for b in range(bits):
                if i >> b & 1:
                    r |= 1 << (bits - 1 - b)
            self.rev[i] = r
        self.cos = [math.cos(2.0 * math.pi * k / n) for k in range(n // 2)]
        self.sin = [math.sin(2.0 * math.pi * k / n) for k in range(n // 2)]

    def mag(self, x):
        n = self.n
        re = x[:]
        im = [0.0] * n
        rev = self.rev
        for i in range(n):
            j = rev[i]
            if i < j:
                re[i], re[j] = re[j], re[i]
        size = 2
        while size <= n:
            step = n // size
            h = size >> 1
            cos = self.cos
            sin = self.sin
            for start in range(0, n, size):
                for k in range(h):
                    wr = cos[k * step]
                    wi = -sin[k * step]
                    a = start + k
                    b = a + h
                    xr = re[b] * wr - im[b] * wi
                    xi = re[b] * wi + im[b] * wr
                    re[b] = re[a] - xr
                    im[b] = im[a] - xi
                    re[a] += xr
                    im[a] += xi
            size <<= 1
        half = n // 2
        return [math.hypot(re[i], im[i]) for i in range(half + 1)]


def read_wav(path):
    with wave.open(path, 'rb') as w:
        if w.getnchannels() != 1 or w.getsampwidth() != 2:
            raise SystemExit('只支持 16-bit 单声道 wav：' + path)
        sr = w.getframerate()
        pcm = array('h')
        pcm.frombytes(w.readframes(w.getnframes()))
    if sys.byteorder != 'little':
        pcm.byteswap()
    return sr, [s / 32768.0 for s in pcm]


def read_csv(path):
    rows = []
    with open(path, encoding='utf-8') as f:
        next(f)
        for line in f:
            t, v, load = line.strip().split(',')
            rows.append((float(t), float(v), float(load)))
    return rows


def control_at(rows, t):
    if t <= rows[0][0]:
        return rows[0][1], rows[0][2]
    for (t0, v0, l0), (t1, v1, l1) in zip(rows, rows[1:]):
        if t <= t1:
            u = (t - t0) / (t1 - t0) if t1 > t0 else 0.0
            return v0 + (v1 - v0) * u, l0 + (l1 - l0) * u
    return rows[-1][1], rows[-1][2]


def pearson(xs, ys):
    n = len(xs)
    mx = sum(xs) / n
    my = sum(ys) / n
    sxy = sum((x - mx) * (y - my) for x, y in zip(xs, ys))
    sxx = sum((x - mx) ** 2 for x in xs)
    syy = sum((y - my) ** 2 for y in ys)
    if sxx <= 0.0 or syy <= 0.0:
        return None          # 速度恒定或主频恒定，相关系数无定义
    return sxy / math.sqrt(sxx * syy)


def quantile(values, q):
    s = sorted(values)
    return s[min(len(s) - 1, int(q * len(s)))]


def dev_stats(values):
    return {
        'median': round(quantile(values, 0.5), 5),
        'p95': round(quantile(values, 0.95), 5),
        'max': round(max(values), 5),
    }


def level_db(samples):
    peak = max(abs(s) for s in samples) or 1e-12
    rms = math.sqrt(sum(s * s for s in samples) / len(samples)) or 1e-12
    return round(20.0 * math.log10(peak), 2), round(20.0 * math.log10(rms), 2)


def measure(wav_path, csv_path):
    sr, samples = read_wav(wav_path)
    if sr != 44100:
        raise SystemExit('采样率应为 44100，实际 %d：%s' % (sr, wav_path))
    rows = read_csv(csv_path)
    win = [0.5 - 0.5 * math.cos(2.0 * math.pi * i / (WINDOW - 1)) for i in range(WINDOW)]
    wsum = sum(win) / 2.0
    fft = FFT(WINDOW)
    b0 = max(1, int(BAND[0] * WINDOW / sr))
    b1 = min(WINDOW // 2 - 1, int(BAND[1] * WINDOW / sr))
    recs = []
    bins = []
    for start in range(0, len(samples) - WINDOW + 1, HOP):
        mag = fft.mag([samples[start + i] * win[i] for i in range(WINDOW)])
        k = max(range(b0, b1 + 1), key=lambda i: mag[i])
        d = 0.0
        if 0 < k < WINDOW // 2:
            a = math.log(mag[k - 1] + 1e-20)
            b = math.log(mag[k] + 1e-20)
            c = math.log(mag[k + 1] + 1e-20)
            den = a - 2.0 * b + c
            if den != 0.0:
                d = 0.5 * (a - c) / den
        power = [mag[i] ** 2 for i in range(b0, b1 + 1)]
        centroid = sum((b0 + i) * sr / WINDOW * p for i, p in enumerate(power)) / (sum(power) or 1e-20)
        t = (start + WINDOW / 2.0) / sr
        v, load = control_at(rows, t)
        recs.append({
            't': t, 'v': v, 'load': load,
            'f_peak': (k + d) * sr / WINDOW,
            'peak_db': 20.0 * math.log10(mag[k] / wsum + 1e-20),
            'centroid': centroid,
        })
        bins.append([20.0 * math.log10(mag[i] / wsum + 1e-20) for i in range(0, b1 + 1)])
    top = max(r['peak_db'] for r in recs)
    used = [r for r in recs if r['peak_db'] >= top + SILENT_DB]
    fs = [r['f_peak'] for r in used]
    vs = [r['v'] for r in used]
    n = len(used)
    mv = sum(vs) / n
    mf = sum(fs) / n
    sxx = sum((v - mv) ** 2 for v in vs)
    slope = sum((v - mv) * (f - mf) for v, f in zip(vs, fs)) / sxx if sxx > 0 else 0.0
    rel_all = [abs(r['f_peak'] - K_W * r['v']) / (K_W * r['v']) for r in used if r['v'] > 0.5]
    rel_hi = [abs(r['f_peak'] - K_W * r['v']) / (K_W * r['v']) for r in used if r['v'] >= V_STATS_MIN]
    jumps = [abs(fs[i] - fs[i - 1]) for i in range(1, n)]
    peak_dbfs, rms_dbfs = level_db(samples)
    r = pearson(fs, vs)
    result = {
        'file': os.path.basename(wav_path),
        'sample_rate': sr,
        'duration_s': round(len(samples) / sr, 3),
        'window': WINDOW,
        'hop': HOP,
        'band_hz': list(BAND),
        'bin_hz': round(sr / WINDOW, 3),
        'frames_total': len(recs),
        'frames_used': n,
        'frames_silent': len(recs) - n,
        'pearson_r_freq_vs_speed': round(r, 6) if r is not None else None,
        'fit_hz_per_kmh': round(slope, 4),
        'fit_intercept_hz': round(mf - slope * mv, 4),
        'model_hz_per_kmh': round(K_W, 4),
        'rel_dev_from_model': dict(dev_stats(rel_hi), v_min_kmh=V_STATS_MIN),
        'rel_dev_from_model_all_speeds': dev_stats(rel_all),
        'max_frame_jump_hz': round(max(jumps), 3),
        'peak_dbfs': peak_dbfs,
        'rms_dbfs': rms_dbfs,
    }
    return result, recs, bins, sr, samples


def load_segments(recs, samples, sr):
    out = []
    for t0, t1 in LOAD_SEGMENTS:
        seg = samples[int(t0 * sr):int(t1 * sr)]
        rms = math.sqrt(sum(s * s for s in seg) / len(seg)) or 1e-12
        fr = [r for r in recs if t0 <= r['t'] <= t1]
        out.append({
            'time_s': [t0, t1],
            'load': round(sum(r['load'] for r in fr) / len(fr), 3),
            'speed_kmh': round(sum(r['v'] for r in fr) / len(fr), 3),
            'rms_dbfs': round(20.0 * math.log10(rms), 2),
            'peak_freq_hz': round(sum(r['f_peak'] for r in fr) / len(fr), 2),
            'centroid_hz': round(sum(r['centroid'] for r in fr) / len(fr), 1),
        })
    return out


def color(t):
    stops = [
        (0.00, (11, 15, 20)),
        (0.33, (18, 52, 59)),
        (0.66, (46, 196, 182)),
        (0.90, (255, 176, 32)),
        (1.00, (255, 244, 224)),
    ]
    for (p0, c0), (p1, c1) in zip(stops, stops[1:]):
        if t <= p1:
            u = (t - p0) / (p1 - p0) if p1 > p0 else 0.0
            return tuple(int(round(c0[i] + (c1[i] - c0[i]) * u)) for i in range(3))
    return stops[-1][1]


def draw_spectrogram(path, title, recs, bins, sr, duration):
    try:
        from PIL import Image, ImageDraw, ImageFont
    except ImportError:
        return False
    width, height = 1200, 560
    x0, y0, x1, y1 = 76, 44, width - 24, height - 56
    pw, ph = x1 - x0, y1 - y0
    fmax = BAND[1]
    top = max(max(row) for row in bins)
    span = 72.0
    pixels = []
    for py in range(ph):
        freq = (ph - 1 - py) / (ph - 1) * fmax
        b = min(len(bins[0]) - 1, int(round(freq * WINDOW / sr)))
        for px in range(pw):
            fi = min(len(bins) - 1, int(round(px / (pw - 1) * (len(bins) - 1))))
            t = (bins[fi][b] - (top - span)) / span
            pixels.append(color(min(1.0, max(0.0, t))))
    plot = Image.new('RGB', (pw, ph))
    plot.putdata(pixels)
    img = Image.new('RGB', (width, height), (11, 15, 20))
    img.paste(plot, (x0, y0))
    draw = ImageDraw.Draw(img)
    try:
        font = ImageFont.load_default(size=13)
    except TypeError:
        font = ImageFont.load_default()
    tick = 2 if duration <= 15 else 5
    sec = 0
    while sec <= duration + 1e-6:
        x = x0 + sec / duration * pw
        draw.line([(x, y1), (x, y1 + 5)], fill=(154, 164, 174))
        draw.text((x - 6, y1 + 8), str(sec), fill=(154, 164, 174), font=font)
        sec += tick
    for hz in range(0, int(fmax) + 1, 500):
        y = y1 - hz / fmax * ph
        draw.line([(x0 - 5, y), (x0, y)], fill=(154, 164, 174))
        draw.text((x0 - 48, y - 7), str(hz), fill=(154, 164, 174), font=font)
    model = [(x0 + r['t'] / duration * pw, y1 - K_W * r['v'] / fmax * ph) for r in recs]
    draw.line(model, fill=(255, 138, 61), width=3)
    for r in recs:
        x = x0 + r['t'] / duration * pw
        y = y1 - r['f_peak'] / fmax * ph
        if y0 <= y <= y1:
            draw.ellipse([x - 2, y - 2, x + 2, y + 2], fill=(255, 255, 255))
    draw.text((x0, 14), title + '   white dots: tracked peak   orange line: 6 x f_e model',
              fill=(232, 236, 239), font=font)
    draw.text((x0 + pw // 2 - 30, height - 22), 'time (s)', fill=(154, 164, 174), font=font)
    draw.text((8, y0 - 22), 'Hz', fill=(154, 164, 174), font=font)
    img.save(path)
    return True


def fmt_r(r):
    return 'n/a' if r is None else '%.6f' % r


def main(argv):
    base = HERE
    if '--dir' in argv:
        base = argv[argv.index('--dir') + 1]
    report = {'threshold_r': R_THRESHOLD, 'silent_db': SILENT_DB, 'samples': {}}
    for key, name, title in SAMPLES:
        result, recs, bins, sr, samples = measure(os.path.join(base, name + '.wav'), os.path.join(base, name + '.csv'))
        png = os.path.join(base, key + '_spectrogram.png')
        result['spectrogram_png'] = os.path.basename(png) if draw_spectrogram(png, title, recs, bins, sr, result['duration_s']) else None
        if key == 'load_compare':
            result['segments'] = load_segments(recs, samples, sr)
        report['samples'][key] = result
    with open(os.path.join(base, 'analysis.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(report, f, ensure_ascii=False, indent=2)
        f.write('\n')
    for key, _, _ in SAMPLES:
        r = report['samples'][key]
        print('%-12s r=%s  斜率 %.3f Hz/(km/h)  截距 %.2f Hz  相对偏差(≥%.0f km/h) 中位 %.3f%% / P95 %.3f%% / 最大 %.3f%%  帧 %d/%d  峰值 %.1f dBFS  RMS %.1f dBFS'
              % (key, fmt_r(r['pearson_r_freq_vs_speed']), r['fit_hz_per_kmh'], r['fit_intercept_hz'], V_STATS_MIN,
                 r['rel_dev_from_model']['median'] * 100, r['rel_dev_from_model']['p95'] * 100,
                 r['rel_dev_from_model']['max'] * 100, r['frames_used'], r['frames_total'],
                 r['peak_dbfs'], r['rms_dbfs']))
    for s in report['samples']['load_compare']['segments']:
        print('  负载 %.2f  速度 %.1f km/h  RMS %.2f dBFS  主频 %.2f Hz  质心 %.1f Hz'
              % (s['load'], s['speed_kmh'], s['rms_dbfs'], s['peak_freq_hz'], s['centroid_hz']))
    sweep_r = report['samples']['sweep']['pearson_r_freq_vs_speed']
    ok = sweep_r is not None and sweep_r >= R_THRESHOLD
    print('扫描样例相关系数 %s，阈值 %.1f：%s' % (fmt_r(sweep_r), R_THRESHOLD, '通过' if ok else '不通过'))
    return 0 if ok else 1


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
