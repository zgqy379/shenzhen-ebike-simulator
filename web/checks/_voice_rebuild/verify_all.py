#!/usr/bin/env python3
"""全量 63 段静态客观校验：ffmpeg 解码、时长 0.5–25s、单声道、峰值 ≤ -0.3 dBFS、RMS > -50 dBFS。"""
import json, math, os, subprocess, array

OUT = r'E:\深圳电鸡模拟器\web\play\assets\voice'
vm = json.load(open(os.path.join(OUT, 'voice_manifest.json'), encoding='utf-8'))
bad = []
for c in vm['clips']:
    src = os.path.join(OUT, c['file'])
    p = subprocess.run(['ffmpeg', '-v', 'error', '-i', src, '-ac', '1', '-ar', '32000',
                         '-c:a', 'pcm_s16le', '-f', 's16le', '-'], capture_output=True)
    if p.returncode != 0 or not p.stdout:
        bad.append((c['id'], 'decode-error')); continue
    a = array.array('h'); a.frombytes(p.stdout)
    n = len(a)
    peak = max(abs(x) for x in a) / 32768
    rms = math.sqrt(sum(x * x for x in a) / n) / 32768
    dur = n / 32000
    peak_db = 20 * math.log10(peak + 1e-12)
    rms_db = 20 * math.log10(rms + 1e-12)
    if not (0.5 <= dur <= 25 and peak_db <= -0.3 and rms_db > -50):
        bad.append((c['id'], round(dur, 2), round(peak_db, 1), round(rms_db, 1)))
print('total', len(vm['clips']), 'bad', len(bad))
for b in bad: print(b)
print('PASS' if not bad else 'FAIL')
