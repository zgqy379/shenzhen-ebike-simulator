#!/usr/bin/env python3
"""4 段新 WAV → OGG（mono / 32 kHz / Vorbis q4，loudnorm + limiter，与 build_voice_assets.py 文档口径一致）。"""
import os
import subprocess

RAW = r'E:\深圳电鸡模拟器\web\checks\_voice_rebuild\raw'
OUT = r'E:\深圳电鸡模拟器\web\play\assets\voice'
CLIPS = ['story-d5-yue', 'shop-ball-yue', 'shop-rice-yue', 'shop-conv-yue']
AF = 'loudnorm=I=-18:TP=-1.5:LRA=9,alimiter=limit=0.55:level=false:attack=5:release=80'

for cid in CLIPS:
    src = os.path.join(RAW, cid + '.wav')
    dst = os.path.join(OUT, cid + '.ogg')
    subprocess.run(['ffmpeg', '-v', 'error', '-y', '-i', src, '-af', AF,
                    '-ar', '32000', '-ac', '1', '-c:a', 'libvorbis', '-q:a', '4', dst], check=True)
    print('encoded', cid)
print('done')
