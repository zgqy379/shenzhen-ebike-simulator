#!/usr/bin/env python3
"""校验 4 段新 OGG：可解码、单声道、时长 0.5–25s、峰值 ≤ -0.3 dBFS、RMS > -50 dBFS。"""
import json
import math
import os
import subprocess
import array

OUT = r'E:\深圳电鸡模拟器\web\play\assets\voice'
CHANGED = ['story-d5-yue', 'shop-ball-yue', 'shop-rice-yue', 'shop-conv-yue']

vm = json.load(open(os.path.join(OUT, 'voice_manifest.json'), encoding='utf-8'))
by_id = {c['id']: c for c in vm['clips']}

ok = True
for cid in CHANGED:
    src = os.path.join(OUT, by_id[cid]['file'])
    p = subprocess.run(['ffmpeg', '-v', 'error', '-i', src, '-ac', '1', '-ar', '32000',
                        '-c:a', 'pcm_s16le', '-f', 's16le', '-'], capture_output=True, check=True)
    a = array.array('h'); a.frombytes(p.stdout)
    n = len(a)
    peak = max(abs(x) for x in a) / 32768
    rms = math.sqrt(sum(x * x for x in a) / n) / 32768
    dur = n / 32000
    peak_db = 20 * math.log10(peak + 1e-12)
    rms_db = 20 * math.log10(rms + 1e-12)
    checks = {
        'decode': n > 0,
        'duration': 0.5 <= dur <= 25,
        'peak': peak_db <= -0.3,
        'rms': rms_db > -50,
    }
    status = 'PASS' if all(checks.values()) else 'FAIL'
    if not all(checks.values()):
        ok = False
    print(f"{status} {cid} dur={dur:.2f}s peak={peak_db:.1f}dB rms={rms_db:.1f}dB {checks}")

# 全量静态断言：计数 / 语种 / 说话人 / 总时长
st = vm['stats']
assert st['clipCount'] == 63, st
assert st['storyClips'] == 18 and st['shopClips'] == 21 and st['monoClips'] == 18 and st['passerClips'] == 6, st
assert st['distinctSpeakers'] == 14, st
assert st['totalDuration'] > 450, st
langs = {l: 0 for l in ['zh', 'yue', 'en']}
for c in vm['clips']:
    langs[c['lang']] += 1
print('langs', langs, 'totalDuration', st['totalDuration'])
assert langs == {'zh': 21, 'yue': 21, 'en': 21}, langs
print('ALL STATIC CHECKS', 'PASS' if ok else 'FAIL')
