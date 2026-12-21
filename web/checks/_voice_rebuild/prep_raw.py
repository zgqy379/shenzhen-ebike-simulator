#!/usr/bin/env python3
"""把 63 段现有 OGG 解码为 16-bit PCM WAV，作为未改动句的口型包络重建输入；
4 段新 WAV 已手工放入 raw 目录，不覆盖。"""
import json
import os
import subprocess
import sys

ROOT = r'E:\深圳电鸡模拟器\web\play\assets\voice'
RAW = r'E:\深圳电鸡模拟器\web\checks\_voice_rebuild\raw'
os.makedirs(RAW, exist_ok=True)

vm = json.load(open(os.path.join(ROOT, 'voice_manifest.json'), encoding='utf-8'))
new_wavs = {'story-d5-yue', 'shop-ball-yue', 'shop-rice-yue', 'shop-conv-yue'}

for c in vm['clips']:
    cid = c['id']
    if cid in new_wavs:
        continue
    out = os.path.join(RAW, cid + '.wav')
    if os.path.exists(out):
        continue
    src = os.path.join(ROOT, c['file'])
    subprocess.run(['ffmpeg', '-v', 'error', '-y', '-i', src, '-ac', '1', '-ar', '32000',
                    '-c:a', 'pcm_s16le', '-f', 'wav', out], check=True)
    print('decoded', cid)
print('done')
