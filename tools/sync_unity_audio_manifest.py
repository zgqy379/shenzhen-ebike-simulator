#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Unity 五层音频清单 play_audio_manifest.json 实体自洽同步与 CI 校验（W-AUDIO-05 修复）。

背景：P5.1 母带后 Unity 的 48 个 .ogg 已是 Vorbis 实体文件，但 play_audio_manifest.json 仍残留旧 Opus 元数据
（codec="opus"、bytes 与磁盘 48/48 不符）；同时 Web 为浏览器压缩另用 Opus（82 项 comfort_master 清单）。
因此跨端一致性不能要求 JSON 逐字节全等，而应要求：
  - 两侧各自清单与磁盘实体（字节数、SHA-256 / 字节数、格式）自洽；
  - 48 个核心逻辑键在两侧一一映射（evR02Stop ↔ evR02Police），layer 与 OGG 尾页真实时长一致。

用法：
  python tools/sync_unity_audio_manifest.py          # 按磁盘真实 Vorbis 文件更新 Unity 清单元数据
  python tools/sync_unity_audio_manifest.py --check  # 只读 CI 校验，不符退出码 1
"""
import hashlib
import json
import os
import struct
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
GAME_MANIFEST = os.path.join(ROOT, 'game/Assets/Config/Audio/play_audio_manifest.json')
WEB_MANIFEST = os.path.join(ROOT, 'web/play/audio/manifest.json')
PLAY_DIR = os.path.join(ROOT, 'game/Assets/Resources/Audio/Play')
WEB_AUDIO_DIR = os.path.join(ROOT, 'web/play/audio')

EXPECTED_LAYERS = {'music': 4, 'ambience': 11, 'event': 23, 'ui': 4, 'vehicle': 6}
# Unity 键 → Web 键 的显式改名映射（note 与 note/source 字段有记录）
KEY_ALIAS = {'evR02Stop': 'evR02Police'}


def ogg_info(path):
    data = open(path, 'rb').read()
    offs = []
    pos = 0
    while True:
        idx = data.find(b'OggS', pos)
        if idx < 0:
            break
        if idx + 27 <= len(data) and data[idx + 4] == 0:
            offs.append(idx)
        pos = idx + 4
    if not offs:
        raise ValueError('not an Ogg file: ' + path)
    last = offs[-1]
    granule = struct.unpack('<q', data[last + 6:last + 14])[0]
    first = offs[0]
    segs = data[first + 26]
    seg_table = data[first + 27:first + 27 + segs]
    body_start = first + 27 + segs
    first_len = seg_table[0] if seg_table else 32
    pkt0 = data[body_start:body_start + first_len]
    if pkt0.startswith(b'\x01vorbis'):
        codec = 'vorbis'
        sr = struct.unpack('<I', pkt0[12:16])[0] or 48000
        preskip = 0
    elif pkt0.startswith(b'OpusHead'):
        codec = 'opus'
        sr = 48000
        preskip = struct.unpack('<H', pkt0[10:12])[0]
    else:
        raise ValueError('unknown Ogg codec packet: ' + path)
    dur = max(0.0, (granule - preskip) / float(sr))
    return codec, dur


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, 'rb') as f:
        for chunk in iter(lambda: f.read(1 << 20), b''):
            h.update(chunk)
    return h.hexdigest()


def verify_all(gm, wm):
    errors = []
    files = gm.get('files') or {}
    layers = {}
    for v in files.values():
        layers[v.get('layer')] = layers.get(v.get('layer'), 0) + 1
    if len(files) != 48 or layers != EXPECTED_LAYERS:
        errors.append('Unity 清单条目/分层不符：count=%d layers=%s' % (len(files), layers))

    for k, v in files.items():
        p = os.path.join(PLAY_DIR, v.get('file', ''))
        if not os.path.isfile(p):
            errors.append('Unity 缺音频文件：' + v.get('file', ''))
            continue
        codec, dur = ogg_info(p)
        size = os.path.getsize(p)
        if codec != 'vorbis':
            errors.append('Unity 非 Vorbis 文件：' + v['file'])
        if v.get('bytes') != size:
            errors.append('Unity bytes 与磁盘不符：%s manifest=%s real=%s' % (k, v.get('bytes'), size))
        if v.get('codec') != 'vorbis':
            errors.append('Unity codec 声明错误：%s=%s' % (k, v.get('codec')))
        if v.get('sha256') != sha256_file(p):
            errors.append('Unity sha256 与磁盘不符：' + k)
        if abs(float(v.get('duration_s', 0)) - dur) > 0.02:
            errors.append('Unity duration_s 与 OGG 不符：%s' % k)

    # Web 全量清单与实体自洽
    wfiles = wm.get('files') or {}
    for k, v in wfiles.items():
        fn = v.get('file', '')
        p = os.path.join(WEB_AUDIO_DIR, fn)
        if not os.path.isfile(p):
            errors.append('Web 清单文件不存在：' + fn)
            continue
        if v.get('bytes') != os.path.getsize(p):
            errors.append('Web bytes 与磁盘不符：' + k)

    # 48 个核心逻辑键跨端映射：layer 与真实时长一致（±0.02s）
    mapped = 0
    for uk, uv in files.items():
        wk = KEY_ALIAS.get(uk, uk)
        wv = wfiles.get(wk)
        if not wv:
            errors.append('Web 缺对应核心逻辑键：%s (-> %s)' % (uk, wk))
            continue
        if wv.get('layer') != uv.get('layer'):
            errors.append('跨端 layer 不一致：%s (%s vs %s)' % (uk, uv.get('layer'), wv.get('layer')))
        up = os.path.join(PLAY_DIR, uv['file'])
        wp = os.path.join(WEB_AUDIO_DIR, wv['file'])
        if os.path.isfile(up) and os.path.isfile(wp):
            _, ud = ogg_info(up)
            _, wd = ogg_info(wp)
            if abs(ud - wd) > 0.02:
                errors.append('跨端核心素材时长偏差 >0.02s：%s Unity=%.3f Web=%.3f' % (uk, ud, wd))
        mapped += 1

    return errors, mapped


def main():
    gm = json.load(open(GAME_MANIFEST, encoding='utf-8'))
    wm = json.load(open(WEB_MANIFEST, encoding='utf-8'))
    if '--check' not in sys.argv:
        for k, v in gm['files'].items():
            p = os.path.join(PLAY_DIR, v['file'])
            codec, dur = ogg_info(p)
            v['codec'] = codec
            v['bytes'] = os.path.getsize(p)
            v['duration_s'] = round(dur, 3)
            v['sha256'] = sha256_file(p)
        gm['syncedFromDisk'] = '2026-12-23 sync_unity_audio_manifest.py（bytes/duration_s/sha256/codec 均取自磁盘真实 Vorbis 文件；跨端与 Web Opus 按逻辑键 layer+duration 比对）'
        with open(GAME_MANIFEST, 'w', encoding='utf-8', newline='\n') as f:
            json.dump(gm, f, ensure_ascii=False, indent=2)
            f.write('\n')
        print('已同步 Unity 清单 48 项真实元数据。')
        gm = json.load(open(GAME_MANIFEST, encoding='utf-8'))

    errors, mapped = verify_all(gm, wm)
    if errors:
        print('FAIL：Unity/Web 音频清单自洽校验未过（%d 处）：' % len(errors))
        for e in errors[:25]:
            print('  - ' + e)
        return 1
    print('PASS：Unity 48 项 Vorbis（bytes/sha256/duration_s）与 Web 全量 %d 项实体自洽，%d 个核心逻辑键跨端 layer+时长一致' % (len(wm['files']), mapped))
    return 0


if __name__ == '__main__':
    sys.exit(main())
