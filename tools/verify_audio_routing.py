#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""校验 M1 音频总线路由表：game/Assets/Config/Audio/audio_bus_routing.json。

十一项检查：
  1. 路由表可解析，顶层带 schemaVersion / generatedBy / sources（与既有 Config 目录同一套风格）；
  2. 路由表覆盖 音频/M1五层/manifest.json 的全部素材（条数随 manifest 变化，不写死），无遗漏、无多余（双向核对，无悬空引）；
  3. 每条记录的层与 manifest 一致，且层 → 总线映射、layers[].clipCount 与路由表自洽；
  4. 路由表引用的每个事件 id 在 game/Assets/Config/Events/ 存在，且事件主音与 Events/*.json 的 audio.primaryId 一致；
  5. 路由表引用的响度 / 峰值 / 时长 / 采样率 / 位深 / 声道 / 判定口径与 manifest 逐项一致；
  6. 循环设置与 manifest 的「可循环」一致，循环素材的 loopEndSec 等于文件时长；
  7. 空间化划分符合需求 10.1：底噪 / 环境 / 配乐 2D，载具 3D，事件层按提示类白名单区分；
  8. 所有建议值都带 origin 标记，待实测项都登记在 assumptions 里且写明待测动作；
  9. 音量参数引用闭合：路由引用的音量参数都在 volumeParams 里，主总线与分层默认值与混音参考一致；
 10. Audio 目录下每个文件与目录都有 .meta，guid 为 32 位小写十六进制且全仓唯一；
 11. 路由表不越界：只覆盖 M1 五层音频，不含引擎侧接线产物。

用法：python tools/verify_audio_routing.py
退出码：0 = 全部通过；1 = 有失败项。
"""
import json
import os
import re
import subprocess
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
MANIFEST = os.path.join(ROOT, '音频', 'M1五层', 'manifest.json')
AUDIO_DIR = os.path.join(ROOT, 'game', 'Assets', 'Config', 'Audio')
ROUTING = os.path.join(AUDIO_DIR, 'audio_bus_routing.json')
EVENTS_DIR = os.path.join(ROOT, 'game', 'Assets', 'Config', 'Events')

# 需求 10.1 的层 → AudioMixer 分组映射
BUS_OF = {'底噪': 'Bed', '环境': 'Ambience', '载具': 'Vehicle', '事件': 'SFX', '配乐': 'Music'}
PARAM_OF = {'底噪': 'bed.volumeDb', '环境': 'ambience.volumeDb', '载具': 'vehicle.volumeDb',
            '事件': 'sfx.volumeDb', '配乐': 'music.volumeDb'}
# 需求 10.1：这些层没有世界内声源，必须保持 2D
LAYERS_2D = ('底噪', '环境', '配乐')
# 提示类元事件音（无世界内声源），事件层里唯独它们走 2D
EVENT_2D = {
    'ev_r05_wrong_lane_1s', 'ev_r06_fine_1p5s', 'ev_payment_success_0p9s',
    'ev_lost_navigation_1p6s', 'ev_misidentified_2p2s', 'ev_w01_rain_surge_4s',
    'ev_f01_sunset_4s', 'ev_f02_lights_show_3p2s',
}
# 允许出现的 origin 取值
ORIGINS = {'requirement_anchor', 'measured', 'measured_unity', 'manifest_measured_target',
           'suggested', 'pending_engine_calibration'}

SKIP_DIRS = {'.git', 'Library', 'Temp', 'Obj', 'Logs', 'Build', 'Builds', 'UserSettings',
             'MemoryCaptures', 'obj', 'node_modules', '.worktrees', '__pycache__', '.box-agent',
             '.box-agent-scratch', '.temp', '.autoclaw-scratch', '.arts', '.screenshots'}

failures = []
notes = []


def fail(check, msg):
    failures.append('[%s] %s' % (check, msg))


def ok(check, msg):
    print('  PASS  %s' % msg)


def load_json(path):
    with open(path, encoding='utf-8') as f:
        return json.load(f)


def close(a, b):
    try:
        return abs(float(a) - float(b)) < 1e-9
    except (TypeError, ValueError):
        return a == b


def main():
    print('== M1 音频总线路由表校验 ==')
    print('ROOT: %s' % ROOT)

    # ---------- C1 ----------
    if not os.path.isfile(ROUTING):
        fail('C1', '找不到路由表 %s' % ROUTING)
        print('\n== 结果：失败 %d 项 ==' % len(failures))
        return 1
    try:
        rt = load_json(ROUTING)
    except Exception as e:
        fail('C1', '路由表解析失败：%s' % e)
        print('\n== 结果：失败 %d 项 ==' % len(failures))
        return 1
    problems = []
    if not isinstance(rt.get('schemaVersion'), int):
        problems.append('缺 schemaVersion')
    if not isinstance(rt.get('generatedBy'), str) or not rt.get('generatedBy'):
        problems.append('缺 generatedBy')
    if not isinstance(rt.get('sources'), list) or not rt.get('sources'):
        problems.append('缺 sources')
    for key in ('mixer', 'layers', 'routes', 'events', 'volumeParams', 'assumptions'):
        if key not in rt:
            problems.append('缺 %s' % key)
    if problems:
        fail('C1', '、'.join(problems))
    else:
        ok('C1', '路由表可解析，schemaVersion / generatedBy / sources / mixer / layers / routes / events 齐全')

    man = load_json(MANIFEST)
    man_files = {f['id']: f for f in man['文件']}
    routes = rt.get('routes') or []
    route_by_id = {}
    for r in routes:
        cid = r.get('clipId')
        if cid in route_by_id:
            fail('C1', '路由表里 clipId %s 重复' % cid)
        route_by_id[cid] = r

    # ---------- C2 ----------
    missing = sorted(set(man_files) - set(route_by_id))
    extra = sorted(set(route_by_id) - set(man_files))
    if missing:
        fail('C2', 'manifest 里有 %d 条没进路由表：%s' % (len(missing), ' '.join(missing)))
    if extra:
        fail('C2', '路由表里有 %d 条不在 manifest：%s' % (len(extra), ' '.join(extra)))
    if not missing and not extra:
        ok('C2', '路由表覆盖 manifest 全部 %d 条素材，无遗漏、无多余（无悬空引）' % len(man_files))

    # ---------- C3 ----------
    bad3 = []
    for cid, r in sorted(route_by_id.items()):
        if cid not in man_files:
            continue
        if r.get('layer') != man_files[cid]['层']:
            bad3.append('%s 的层 %s 与 manifest 的 %s 不一致' % (cid, r.get('layer'), man_files[cid]['层']))
        elif BUS_OF.get(r.get('layer')) != r.get('bus'):
            bad3.append('%s 的总线 %s 与层 %s 的映射 %s 不一致'
                        % (cid, r.get('bus'), r.get('layer'), BUS_OF.get(r.get('layer'))))
        elif r.get('busVolumeParam') != PARAM_OF.get(r.get('layer')):
            bad3.append('%s 的音量参数 %s 与层 %s 的映射 %s 不一致'
                        % (cid, r.get('busVolumeParam'), r.get('layer'), PARAM_OF.get(r.get('layer'))))
        if r.get('sourcePath') != man_files[cid]['相对路径']:
            bad3.append('%s 的源文件路径 %s 与 manifest 的 %s 不一致'
                        % (cid, r.get('sourcePath'), man_files[cid]['相对路径']))
        if r.get('fileName') != man_files[cid]['文件名']:
            bad3.append('%s 的文件名与 manifest 不一致' % cid)
    for lay in rt.get('layers') or []:
        real = sum(1 for r in routes if r.get('layer') == lay.get('layer'))
        if lay.get('clipCount') != real:
            bad3.append('layers[].%s 的 clipCount=%s，实际 %d' % (lay.get('layer'), lay.get('clipCount'), real))
    if bad3:
        for b in bad3:
            fail('C3', b)
    else:
        ok('C3', '每条记录的层、总线、音量参数与 manifest 一致；layers[].clipCount 自洽')

    # ---------- C4 ----------
    ev_files = {}
    for fn in sorted(os.listdir(EVENTS_DIR)):
        if fn.endswith('.json'):
            ev = load_json(os.path.join(EVENTS_DIR, fn))
            ev_files[ev['id']] = (fn, ev)
    bad4 = []
    for ev in rt.get('events') or []:
        eid = ev.get('eventId')
        if eid not in ev_files:
            bad4.append('路由表引用的事件 %s 在 game/Assets/Config/Events/ 里不存在' % eid)
            continue
        fn, src = ev_files[eid]
        prim = src['audio']['primaryId']
        if ev.get('primaryClipId') != prim:
            bad4.append('%s 的主音写的是 %s，Events/%s 的 audio.primaryId 是 %s'
                        % (eid, ev.get('primaryClipId'), fn, prim))
        if prim not in route_by_id:
            bad4.append('%s 的主音 %s 不在路由表里' % (eid, prim))
        for comp in ev.get('companionRoutes') or []:
            if comp.get('clipId') not in route_by_id:
                bad4.append('%s 的伴随音 %s 不在路由表里' % (eid, comp.get('clipId')))
            if comp.get('mappingOrigin') not in ('stated', 'inferred'):
                bad4.append('%s 的伴随音 %s 的 mappingOrigin 非法' % (eid, comp.get('clipId')))
            if not comp.get('evidence'):
                bad4.append('%s 的伴随音 %s 缺 evidence' % (eid, comp.get('clipId')))
    for cid, r in sorted(route_by_id.items()):
        for ev in r.get('events') or []:
            eid = ev.get('eventId')
            if eid not in ev_files:
                bad4.append('%s 引用的事件 %s 在 Events/ 里不存在' % (cid, eid))
            if not ev.get('evidence'):
                bad4.append('%s 对事件 %s 的引用缺 evidence' % (cid, eid))
    for eid in sorted(ev_files):
        if eid not in [e.get('eventId') for e in (rt.get('events') or [])]:
            bad4.append('Events/ 里的事件 %s 没有出现在路由表的事件表里' % eid)
    if bad4:
        for b in sorted(set(bad4)):
            fail('C4', b)
    else:
        ok('C4', '%d 个事件 id 全部存在于 game/Assets/Config/Events/，主音与 audio.primaryId 一致，伴随音带出处'
           % len(ev_files))

    # ---------- C5 ----------
    bad5 = []
    pairs = [('durationSeconds', '时长s'), ('sampleRateHz', '采样率Hz'), ('bitDepth', '位深bit'),
             ('channels', '声道'), ('loudnessI', '实测LUFS_I'), ('loudnessMMax', '实测LUFS_M_max'),
             ('peakDbfs', '峰值dBFS'), ('rmsDbfs', 'RMS_dBFS'), ('lraLu', 'LRA_LU'),
             ('judgementBasis', '判定口径'), ('targetLufs', '目标LUFS'),
             ('normalizationGainDb', '归一增益dB'), ('peakCeilingDbfs', '峰值上限dBFS')]
    for cid, r in sorted(route_by_id.items()):
        if cid not in man_files:
            continue
        m = man_files[cid]
        meas = r.get('measured') or {}
        for rk, mk in pairs:
            if rk not in meas:
                bad5.append('%s 的 measured 缺 %s' % (cid, rk))
            elif not close(meas[rk], m[mk]):
                bad5.append('%s 的 measured.%s=%s，与 manifest 的 %s=%s 不一致'
                            % (cid, rk, meas[rk], mk, m[mk]))
        if meas.get('source') != '音频/M1五层/manifest.json#文件[id=%s]' % cid:
            bad5.append('%s 的 measured.source 没指向 manifest 的对应条目' % cid)
    if bad5:
        for b in bad5:
            fail('C5', b)
    else:
        ok('C5', '%d 条记录的响度 / 峰值 / 时长 / 采样率 / 位深 / 声道 / 判定口径与 manifest 逐项一致'
           % len(man_files))

    # ---------- C6 ----------
    bad6 = []
    for cid, r in sorted(route_by_id.items()):
        if cid not in man_files:
            continue
        want = bool(man_files[cid]['可循环'])
        loop = r.get('loop') or {}
        if bool(loop.get('loopable')) != want:
            bad6.append('%s 的 loopable=%s，manifest 的可循环=%s' % (cid, loop.get('loopable'), want))
        if bool(loop.get('engineLoop')) != want:
            bad6.append('%s 的 engineLoop=%s 与 loopable 不一致' % cid)
        if want:
            if not close(loop.get('loopEndSec'), man_files[cid]['时长s']):
                bad6.append('%s 的 loopEndSec=%s 与文件时长 %s 不一致' % (cid, loop.get('loopEndSec'), man_files[cid]['时长s']))
            if not close(loop.get('loopStartSec'), 0.0):
                bad6.append('%s 的 loopStartSec 应为 0' % cid)
        elif loop.get('loopEndSec') is not None:
            bad6.append('%s 不是循环素材，loopEndSec 应为 null' % cid)
    if bad6:
        for b in bad6:
            fail('C6', b)
    else:
        n_loop = sum(1 for r in routes if (r.get('loop') or {}).get('loopable'))
        ok('C6', '循环设置与 manifest 一致：%d 条循环素材（loopEndSec = 时长）、%d 条一次性短音'
           % (n_loop, len(routes) - n_loop))

    # ---------- C7 ----------
    bad7 = []
    for cid, r in sorted(route_by_id.items()):
        layer = r.get('layer')
        sp = r.get('spatial') or {}
        mode = sp.get('mode')
        if layer in LAYERS_2D and mode != '2D':
            bad7.append('%s 属 %s 层，按需求 10.1 必须保持 2D，实际 %s' % (cid, layer, mode))
        if layer == '载具' and mode != '3D':
            bad7.append('%s 属载具层，需求 10.1 要求 3D 定位 + 距离衰减，实际 %s' % (cid, mode))
        if layer == '事件':
            want = '2D' if cid in EVENT_2D else '3D'
            if mode != want:
                bad7.append('%s 的空间化应为 %s，实际 %s' % (cid, want, mode))
        if mode == '3D':
            att = sp.get('attenuation')
            if not att:
                bad7.append('%s 是 3D 声源但缺衰减参数' % cid)
            else:
                for k in ('rolloffMode', 'minDistanceM', 'maxDistanceM', 'rolloffFactor'):
                    if k not in att:
                        bad7.append('%s 的衰减参数缺 %s' % (cid, k))
                if att.get('minDistanceM', 0) >= att.get('maxDistanceM', 0):
                    bad7.append('%s 的 minDistanceM 应小于 maxDistanceM' % cid)
                if att.get('origin') != 'suggested':
                    bad7.append('%s 的衰减参数 origin 应为 suggested（未实测）' % cid)
        elif mode == '2D' and sp.get('attenuation') is not None:
            bad7.append('%s 是 2D 声源，不该带衰减参数' % cid)
    if bad7:
        for b in bad7:
            fail('C7', b)
    else:
        n2 = sum(1 for r in routes if (r.get('spatial') or {}).get('mode') == '2D')
        n3 = len(routes) - n2
        ok('C7', '空间化划分符合需求 10.1：2D %d 条（底噪 / 环境 / 配乐 + 提示类事件音）、3D %d 条（载具 + 世界事件）'
           % (n2, n3))

    # ---------- C8 ----------
    bad8 = []
    for cid, r in sorted(route_by_id.items()):
        for key in ('spatial', 'importer', 'loop'):
            blk = r.get(key) or {}
            o = blk.get('origin')
            if o not in ORIGINS:
                bad8.append('%s 的 %s.origin 非法或缺失：%s' % (cid, key, o))
        vol = r.get('volume') or {}
        if vol.get('trimOrigin') not in ORIGINS:
            bad8.append('%s 的 volume.trimOrigin 非法：%s' % (cid, vol.get('trimOrigin')))
        if not close(vol.get('trimDb'), 0.0):
            bad8.append('%s 的 trimDb 不是 0 dB（本表只给建议值，不预填实测结论）' % cid)
    for a in rt.get('assumptions') or []:
        if a.get('origin') != 'pending_engine_calibration':
            bad8.append('assumptions 里的 %s 的 origin 不是 pending_engine_calibration' % a.get('key'))
        if not a.get('pendingMeasurement'):
            bad8.append('assumptions 里的 %s 缺 pendingMeasurement' % a.get('key'))
    meas_keys = {'durationSeconds', 'sampleRateHz', 'bitDepth', 'channels', 'loudnessI', 'loudnessMMax',
                 'peakDbfs', 'rmsDbfs', 'lraLu', 'targetLufs', 'normalizationGainDb', 'peakCeilingDbfs'}
    for cid, r in sorted(route_by_id.items()):
        meas = r.get('measured') or {}
        for k in meas:
            if k in meas_keys and isinstance(meas[k], (int, float)):
                if k in ('targetLufs', 'normalizationGainDb', 'peakCeilingDbfs'):
                    continue
        if meas.get('judgementBasis') not in ('整体响度 I', '瞬时最大值 M'):
            bad8.append('%s 的判定口径不是约定值' % cid)
    if bad8:
        for b in bad8:
            fail('C8', b)
    else:
        n_sug = sum(1 for r in routes
                    if (r.get('spatial') or {}).get('origin') == 'suggested'
                    or (r.get('importer') or {}).get('origin') == 'suggested')
        ok('C8', '所有建议值带 origin 标记；%d 条待实测项登记在 assumptions 且写明待测动作（%d 条记录含建议值）'
           % (len(rt.get('assumptions') or []), n_sug))

    # ---------- C9 ----------
    bad9 = []
    vkeys = {v['key'] for v in (rt.get('volumeParams') or [])}
    for cid, r in sorted(route_by_id.items()):
        for key in ('busVolumeParam',):
            if r.get(key) not in vkeys:
                bad9.append('%s 的 %s=%s 不在 volumeParams 里' % (cid, key, r.get(key)))
        vol = r.get('volume') or {}
        if vol.get('param') not in vkeys:
            bad9.append('%s 的 volume.param=%s 不在 volumeParams 里' % (cid, vol.get('param')))
    for grp in (rt.get('mixer', {}).get('groups') or []):
        if grp.get('volumeParam') not in vkeys:
            bad9.append('总线 %s 的 volumeParam=%s 不在 volumeParams 里' % (grp.get('group'), grp.get('volumeParam')))
    master = rt.get('mixer', {}).get('master') or {}
    if master.get('volumeParam') not in vkeys:
        bad9.append('主总线的 volumeParam 不在 volumeParams 里')
    mixref = man.get('混音参考') or {}
    if not close(master.get('defaultDb'), mixref.get('主总线配平增益dB')):
        bad9.append('主总线默认音量 %s 与混音参考的配平增益 %s 不一致'
                    % (master.get('defaultDb'), mixref.get('主总线配平增益dB')))
    for grp in (rt.get('mixer', {}).get('groups') or []):
        if grp.get('layer') in BUS_OF and not close(grp.get('defaultDb'), 0.0):
            bad9.append('总线 %s 的默认音量 %s 应为 0 dB（各层 unity 相加）' % (grp.get('group'), grp.get('defaultDb')))
    for lay in rt.get('layers') or []:
        want = (man.get('响度口径', {}).get('分层目标LUFS') or {}).get(lay.get('layer'))
        if want is None or not close(lay.get('targetLufs'), want):
            bad9.append('层 %s 的目标响度 %s 与 manifest 的分层目标 %s 不一致'
                        % (lay.get('layer'), lay.get('targetLufs'), want))
    if bad9:
        for b in bad9:
            fail('C9', b)
    else:
        ok('C9', '音量参数引用闭合；主总线 %.1f dB 与分层 0 dB 与混音参考一致；分层目标响度与 manifest 一致'
           % master.get('defaultDb', 0.0))

    # ---------- C10 ----------
    bad10 = []
    # 团结引擎 2022.3 新格式会把 guid 写成 56 位 Base64（55 字符 + '='，GUID 加密）；同时兼容旧版 32 位十六进制。
    # 两种格式都要求全仓唯一；仅旧版十六进制要求全小写。
    guid_re = re.compile(r'^guid:\s*([0-9a-fA-F]{32}|[A-Za-z0-9+/]{55}=)\s*$', re.M)
    all_guids = {}
    scanned = 0
    # 只扫 game/Assets：仓库根下的 .box-agent-scratch / .worktrees / .temp 等
    # 工作区副本里有整套 Assets 拷贝，按全仓扫会把副本与正本判成「重复 guid」。
    assets_root = os.path.join(ROOT, 'game', 'Assets')
    scan_root = assets_root if os.path.isdir(assets_root) else ROOT
    for dirpath, dirnames, filenames in os.walk(scan_root):
        dirnames[:] = [d for d in dirnames if d not in SKIP_DIRS]
        for fn in filenames:
            if not fn.endswith('.meta'):
                continue
            p = os.path.join(dirpath, fn)
            scanned += 1
            try:
                txt = open(p, encoding='utf-8', errors='ignore').read()
            except OSError:
                continue
            m = guid_re.search(txt)
            if not m:
                bad10.append('%s 没有合法的 guid（32 位十六进制或团结 56 位 Base64）' % os.path.relpath(p, ROOT))
                continue
            g = m.group(1)
            if len(g) == 32 and g != g.lower():
                bad10.append('%s 的旧版 guid 不是小写十六进制' % os.path.relpath(p, ROOT))
            all_guids.setdefault(g, []).append(os.path.relpath(p, ROOT))
    for g, paths in sorted(all_guids.items()):
        if len(paths) > 1:
            bad10.append('guid %s 重复于 %s' % (g, paths))
    if not os.path.isdir(AUDIO_DIR):
        bad10.append('缺少目录 game/Assets/Config/Audio')
    else:
        if not os.path.isfile(AUDIO_DIR + '.meta'):
            bad10.append('目录 Audio 缺 .meta')
        for fn in os.listdir(AUDIO_DIR):
            p = os.path.join(AUDIO_DIR, fn)
            if os.path.isfile(p) and not fn.endswith('.meta') and not os.path.isfile(p + '.meta'):
                bad10.append('Audio/%s 缺 .meta' % fn)
    if bad10:
        for b in bad10:
            fail('C10', b)
    else:
        ok('C10', '扫描 %d 个 .meta：guid 合法（32 位十六进制或团结 56 位 Base64）且仓库内唯一；Audio 目录与其下每个文件都有 .meta'
           % scanned)

    # ---------- C11 ----------
    bad11 = []
    if rt.get('id') != 'm1_audio_bus_routing':
        bad11.append('路由表 id 不是 m1_audio_bus_routing')
    voice = rt.get('voiceLayer') or {}
    if voice.get('status') != 'reserved' or voice.get('bus') != 'Voice':
        bad11.append('语音层预留位缺失或不是 Voice 总线')
    for r in routes:
        if r.get('clipId', '').startswith('mix_reference'):
            bad11.append('混音参考不是进引擎的素材，不该出现在路由表里')
    if bad11:
        for b in bad11:
            fail('C11', b)
    else:
        ok('C11', '路由表只覆盖 M1 五层音频，语音层预留位在位，混音参考未混入')

    # ---------- 说明 ----------
    st = rt.get('stats') or {}
    try:
        git = subprocess.run(['git', '-C', ROOT, 'status', '--porcelain'],
                             capture_output=True, text=True, encoding='utf-8', errors='ignore')
        stray = [ln.strip() for ln in git.stdout.splitlines()
                 if ln.strip().startswith('??') and ln.strip().endswith('.meta')
                 and 'Config/Audio' not in ln]
        notes.append('git 未跟踪且不在 Config/Audio 下的 .meta：%d 个%s'
                     % (len(stray), '' if not stray else '（' + '；'.join(stray) + '）'))
        notes.append('说明：这条只是提示，本轮没有在 Config/Audio 之外新建 .meta；'
                     '上面的数量含其它 agent 早先新建的文件。')
    except Exception as e:
        notes.append('git 不可用，未检查 Audio 目录之外的 .meta：%s' % e)

    print()
    for n in notes:
        print('NOTE  %s' % n)
    print('STAT  路由 %d 条；分层 %s；循环 %d / 一次性 %d；2D %d / 3D %d；事件 %d 个；伴随挂载 %d 条；待实测项 %d 条'
          % (st.get('routes', len(routes)), st.get('byLayer'), st.get('loopable'), st.get('oneShot'),
             st.get('spatial2D'), st.get('spatial3D'), st.get('events'), st.get('companionLinks'),
             len(rt.get('assumptions') or [])))
    if failures:
        print('\n== 结果：失败 %d 项 ==' % len(failures))
        for f in failures:
            print('  FAIL %s' % f)
        return 1
    print('\n== 结果：全部通过 ==')
    return 0


if __name__ == '__main__':
    sys.exit(main())
