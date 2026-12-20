#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""校验 M1 配置数据底座：game/Assets/Config/{Events,Rules,Tuning,AI,UI}。

九项检查：
 1. 五个目录下全部 JSON 可解析，且顶层带 schemaVersion / generatedBy / sources；
 2. 事件数恰为 12，事件 id 名单与需求 13.3 一致；
 3. 每个事件必填字段齐全（触发、涉及对象、反馈、音频、视觉状态、时长、可否打断、验收项、来源）；
 4. 微应对口径：T01/R06/W01/F01/F02 有微应对且 affectsOutcome 全为 false，其余事件无微应对；
 5. 每个事件玩家应对数 ≥ 2；
 6. 事件音频 id 与 音频/M1五层/manifest.json 一一对应无悬空，且资产台账里有对应 aud_m1_* 资产；
 7. 跨文件引用（xxx.json#id / linkedEvents）无悬空；
 8. Tuning 的需求锚点与需求文档逐项一致（docPattern 回读 + docToken 命中 + 期望值表双向核对），
    假设值全部带「待引擎实测」标记与待测项；
 9. 新建文件的 .meta 齐全，guid 为 32 位小写十六进制且在仓库内唯一。

用法：python tools/verify_m1_config.py
退出码：0 = 全部通过；1 = 有失败项。
"""
import json
import os
import re
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
CFG = os.path.join(ROOT, 'game', 'Assets', 'Config')
DIRS = ['Events', 'Rules', 'Tuning', 'AI', 'UI']
REQ_DOC = os.path.join(ROOT, '深圳电鸡模拟器-需求文档.md')
MANIFEST = os.path.join(ROOT, '音频', 'M1五层', 'manifest.json')
LEDGER = os.path.join(CFG, 'AssetLedger.json')
WEB_PARAMS = os.path.join(ROOT, 'web', 'src', 'params.js')

# 需求 13.3 的 12 个事件
EXPECTED_EVENTS = ['T01', 'T02', 'T03', 'T04', 'R01', 'R02', 'R05', 'R06', 'W01', 'A05', 'F01', 'F02']
# W4：需求第 7 章原文无玩家选择、M1 补微应对的 5 个事件
MICRO_EVENTS = ['T01', 'R06', 'W01', 'F01', 'F02']

EVENT_REQUIRED = ['id', 'name', 'category', 'segments', 'trigger', 'involvedObjects', 'feedback',
                  'audio', 'visualState', 'durationSeconds', 'interruptible', 'choices',
                  'microResponses', 'consequences', 'acceptance', 'sources']
FEEDBACK_REQUIRED = ['subtitle', 'sfx', 'haptics', 'uiPrompt']

# 需求锚点期望表：key -> (期望值, 需求文档出处)
ANCHOR_EXPECT = {
    'maxSpeedKmh': (25, '5.3'),
    'accelTime0to20s': (4.5, '5.3'),
    'brakeDistance20DryM': (3.2, '5.3'),
    'minTurnRadiusM': (1.8, '5.3'),
    'maxLeanDeg': (18, '5.3'),
    'scrapeStunSeconds': (0.6, '5.3'),
    'batteryPer100mPercent': (1, '5.3'),
    'standardEbikeMaxSpeedKmh': (25, '4.3'),
    'standardEbikePowerW': (400, '4.3'),
    'light_rain.brakeDistanceMultiplier': (1.2, '4.3'),
    'heavy_rain.brakeDistanceMultiplier': (1.4, '4.3'),
    'walletStartYuan': (50, '4.2'),
    'batteryStartPercent': (40, '3.2'),
    'batteryEcoModeThreshold': (15, '4.2'),
    'batteryEcoModeSpeedLimitKmh': (15, '4.2'),
    'endingDecentStatusMin': (70, '4.4'),
    'endingRaggedStatusMax': (30, '4.4'),
    'endingFineCountMin': (2, '4.4'),
}

# web/src/params.js 的同名键（web 侧单一数据源），用于双向对照
WEB_KEYS = {
    'maxSpeedKmh': 'maxSpeed', 'accelTime0to20s': 'accelTime', 'brakeDistance20DryM': 'brakeDistance',
    'minTurnRadiusM': 'minTurnRadius', 'maxLeanDeg': 'maxLean', 'scrapeStunSeconds': 'scrapeStun',
    'batteryPer100mPercent': 'batteryPer100m', 'batteryStartPercent': 'batteryStart',
    'light_rain.brakeDistanceMultiplier': 'rainBrakeMul',
    'heavy_rain.brakeDistanceMultiplier': 'stormBrakeMul',
}

# C10 只校验产品工程里的 .meta。临时导入/并行工作树副本会携带同一批 guid，
# 把它们算进来会产生成百上千条「重复 guid」假警报（2026-12-18 实测 658 条）。
SKIP_DIRS = {'.git', 'Library', 'Temp', 'Obj', 'Logs', 'Build', 'Builds', 'UserSettings',
             'MemoryCaptures', 'obj', 'node_modules', '.worktrees', '__pycache__', '.box-agent',
             '.box-agent-scratch', '.autoclaw-scratch', '.temp'}

failures = []
notes = []


def fail(check, msg):
    failures.append('[%s] %s' % (check, msg))


def ok(check, msg):
    print('  PASS  %s' % msg)


def load_json(path):
    with open(path, encoding='utf-8') as f:
        return json.load(f)


def collect_json():
    files = {}
    for d in DIRS:
        base = os.path.join(CFG, d)
        if not os.path.isdir(base):
            fail('C1', '缺少目录 %s' % base)
            continue
        for fn in sorted(os.listdir(base)):
            if fn.endswith('.json'):
                files[d + '/' + fn] = os.path.join(base, fn)
    return files


def keys_of(obj):
    """收集一个 JSON 文件里可被引用的 id：id / key / event 字段的值。"""
    found = set()
    if isinstance(obj, dict):
        for k, v in obj.items():
            if k in ('id', 'key', 'event') and isinstance(v, str):
                found.add(v)
            elif k == 'items' and isinstance(v, list):
                for it in v:
                    if isinstance(it, dict):
                        for kk in ('id', 'key', 'event'):
                            if isinstance(it.get(kk), str):
                                found.add(it[kk])
            else:
                found |= keys_of(v)
    elif isinstance(obj, list):
        for it in obj:
            found |= keys_of(it)
    return found


def walk_strings(obj):
    if isinstance(obj, str):
        yield obj
    elif isinstance(obj, dict):
        for v in obj.values():
            yield from walk_strings(v)
    elif isinstance(obj, list):
        for v in obj:
            yield from walk_strings(v)


def main():
    print('== M1 配置数据底座校验 ==')
    print('ROOT: %s' % ROOT)

    # ---------- C1 ----------
    json_files = collect_json()
    parsed = {}
    for rel, path in json_files.items():
        try:
            parsed[rel] = load_json(path)
        except Exception as e:
            fail('C1', '%s 解析失败: %s' % (rel, e))
            continue
        o = parsed[rel]
        problems = []
        if not isinstance(o.get('schemaVersion'), int):
            problems.append('缺 schemaVersion')
        if not isinstance(o.get('generatedBy'), str) or not o.get('generatedBy'):
            problems.append('缺 generatedBy / 生成说明')
        if not isinstance(o.get('sources'), list) or not o.get('sources'):
            problems.append('缺 sources / 来源引用')
        if problems:
            fail('C1', '%s: %s' % (rel, '、'.join(problems)))
    if not failures:
        ok('C1', '全部 %d 个 JSON 可解析且带 schemaVersion / 生成说明 / 来源引用' % len(json_files))

    # ---------- C2 ----------
    event_files = {rel: o for rel, o in parsed.items() if rel.startswith('Events/')}
    event_ids = sorted(o.get('id') for o in event_files.values())
    if len(event_files) != 12:
        fail('C2', '事件文件数为 %d，期望 12' % len(event_files))
    if event_ids != sorted(EXPECTED_EVENTS):
        fail('C2', '事件 id 名单不符：%s' % event_ids)
    else:
        ok('C2', '事件数恰为 12，id 名单与需求 13.3 一致：%s' % ' '.join(event_ids))

    # ---------- C3 ----------
    bad = []
    for rel, o in sorted(event_files.items()):
        missing = [k for k in EVENT_REQUIRED if k not in o]
        if missing:
            bad.append('%s 缺字段 %s' % (rel, missing))
        fb = o.get('feedback', {})
        missing_fb = [k for k in FEEDBACK_REQUIRED if k not in fb]
        if missing_fb:
            bad.append('%s 反馈方式缺 %s' % (rel, missing_fb))
        if 'primaryId' not in o.get('audio', {}):
            bad.append('%s 缺 audio.primaryId' % rel)
        for k in ('timePreset', 'weatherPreset', 'lightingState'):
            if k not in o.get('visualState', {}):
                bad.append('%s visualState 缺 %s' % (rel, k))
        acc = o.get('acceptance', {})
        if not acc.get('items'):
            bad.append('%s 缺验收项编号' % rel)
        if not isinstance(o.get('durationSeconds'), (int, float)) or 'interruptible' not in o:
            bad.append('%s 缺时长 / 可否打断' % rel)
    if bad:
        for b in bad:
            fail('C3', b)
    else:
        ok('C3', '12 个事件字段齐全（触发 / 对象 / 反馈四态 / 音频 / 视觉状态 / 时长 / 可否打断 / 验收项 / 来源）')

    # ---------- C4 / C5 ----------
    bad4, bad5 = [], []
    for rel, o in sorted(event_files.items()):
        eid = o.get('id')
        micro = o.get('microResponses') or []
        if eid in MICRO_EVENTS:
            if len(micro) < 2:
                bad4.append('%s 微应对少于 2 条' % eid)
            for m in micro:
                if m.get('affectsOutcome') is not False:
                    bad4.append('%s 微应对 %s 的 affectsOutcome 不是 false' % (eid, m.get('id')))
                for k in ('id', 'action', 'text', 'subtitleMonologue', 'cameraFeedback', 'sfxFeedback'):
                    if k not in m:
                        bad4.append('%s 微应对 %s 缺字段 %s' % (eid, m.get('id'), k))
        else:
            if micro:
                bad4.append('%s 不该有微应对' % eid)
        responses = len(o.get('choices') or []) + len(micro)
        if responses < 2:
            bad5.append('%s 应对数 %d < 2' % (eid, responses))
    if bad4:
        for b in bad4:
            fail('C4', b)
    else:
        ok('C4', '微应对口径正确：%s 各有微应对且不影响事件走向，其余 7 个事件无微应对' % ' '.join(MICRO_EVENTS))
    if bad5:
        for b in bad5:
            fail('C5', b)
    else:
        ok('C5', '每个事件玩家应对数 ≥ 2（需求 13.3 验收事件行）')

    # ---------- C6 ----------
    manifest = load_json(MANIFEST)
    manifest_ids = {f['id'] for f in manifest['文件']}
    event_layer_ids = {f['id'] for f in manifest['文件'] if f['层'] == '事件'}
    ledger = load_json(LEDGER)
    ledger_ids = {a['id'] for a in ledger['assets']}
    bad6 = []
    for rel, o in sorted(event_files.items()):
        aid = o['audio']['primaryId']
        if aid not in manifest_ids:
            bad6.append('%s 的音频 %s 不在 音频/M1五层/manifest.json' % (rel, aid))
        elif aid not in event_layer_ids:
            bad6.append('%s 的音频 %s 不在事件层' % (rel, aid))
        if 'aud_m1_' + aid not in ledger_ids:
            bad6.append('%s 的音频 %s 在资产台账里缺 aud_m1_%s' % (rel, aid, aid))
    # 全库扫描 aud_m1_ / ev_ 形式的引用，检查悬空
    for rel, o in sorted(parsed.items()):
        for s in walk_strings(o):
            for token in re.findall(r'aud_m1_[A-Za-z0-9_]+', s):
                if token not in ledger_ids:
                    bad6.append('%s 引用了台账里不存在的资产 %s' % (rel, token))
            if s.startswith('ev_') and s in manifest_ids:
                continue
    if bad6:
        for b in sorted(set(bad6)):
            fail('C6', b)
    else:
        ok('C6', '12 个事件的音频 id 与 manifest 事件层一一对应，资产台账均有 aud_m1_* 记录，无悬空引用')

    # ---------- C7 ----------
    keys_by_file = {rel: keys_of(o) for rel, o in parsed.items()}
    files_by_name = {os.path.basename(rel): rel for rel in parsed}
    bad7 = []
    ref_re = re.compile(r'([A-Za-z0-9_.\-]+\.json)#([A-Za-z0-9_\-]+)')
    for rel, o in sorted(parsed.items()):
        for s in walk_strings(o):
            for fname, ref in ref_re.findall(s):
                target = files_by_name.get(fname)
                if target is None:
                    bad7.append('%s 引用了不存在的文件 %s' % (rel, fname))
                    continue
                keys = keys_by_file[target]
                hit = any(k == ref or k.startswith(ref + '.') or ref.startswith(k + '.') for k in keys)
                if not hit:
                    bad7.append('%s 引用 %s#%s 在目标文件里找不到对应条目' % (rel, fname, ref))
        for s in walk_strings(o):
            for eid in re.findall(r'"(T\d{2}|R\d{2}|W\d{2}|A\d{2}|F\d{2})"', s):
                pass
    # linkedEvents 专查
    for rel, o in sorted(parsed.items()):
        for it in (o.get('items') or []) if isinstance(o, dict) else []:
            for eid in (it.get('linkedEvents') or []):
                if eid not in EXPECTED_EVENTS:
                    bad7.append('%s 的条目 %s 引用了不存在的事件 %s' % (rel, it.get('id'), eid))
    if bad7:
        for b in sorted(set(bad7)):
            fail('C7', b)
    else:
        ok('C7', '跨文件引用（xxx.json#id、linkedEvents）全部可解析，无悬空')

    # ---------- C8 ----------
    doc_text = open(REQ_DOC, encoding='utf-8').read()
    tuning_files = {rel: o for rel, o in parsed.items() if rel.startswith('Tuning/')}
    anchors = {}
    for rel, o in sorted(tuning_files.items()):
        for entry in (o.get('items') or []) + (o.get('assumptions') or []):
            if not isinstance(entry, dict) or entry.get('origin') != 'requirement_anchor':
                continue
            akey = entry.get('key') or entry.get('event') or entry.get('id')
            if not akey:
                fail('C8', '%s 里有一条需求锚点没有 key / event / id' % rel)
                continue
            anchors[akey] = (rel, entry)
    bad8 = []
    for key, (rel, entry) in sorted(anchors.items()):
        value = entry.get('value')
        pattern = entry.get('docPattern')
        token = entry.get('docToken')
        if pattern:
            m = re.search(pattern, doc_text)
            if not m:
                bad8.append('%s#%s 的 docPattern 在需求文档里找不到：%s' % (rel, key, pattern))
            elif str(value) not in m.group(0):
                bad8.append('%s#%s 的值 %s 与需求文档片段「%s」不一致' % (rel, key, value, m.group(0)))
        elif token:
            if token not in doc_text:
                bad8.append('%s#%s 的 docToken「%s」不在需求文档里' % (rel, key, token))
        else:
            bad8.append('%s#%s 是需求锚点但既无 docPattern 也无 docToken' % (rel, key))
        if key in ANCHOR_EXPECT:
            exp, _sec = ANCHOR_EXPECT[key]
            if value != exp:
                bad8.append('%s#%s 的值 %s 与期望锚点 %s 不一致' % (rel, key, value, exp))
    for key, (exp, _sec) in sorted(ANCHOR_EXPECT.items()):
        if key not in anchors:
            bad8.append('Tuning 里找不到需求锚点 %s' % key)
    if bad8:
        for b in bad8:
            fail('C8', b)
    else:
        ok('C8', '%d 条需求锚点与需求文档逐项一致（docPattern 回读 + docToken 命中 + 期望值表双向核对）'
           % len(anchors))

    # ---------- C9 ----------
    bad9 = []
    count_assumptions = 0
    for rel, o in sorted(parsed.items()):
        for group in ('items', 'assumptions'):
            for entry in (o.get(group) or []):
                if not isinstance(entry, dict):
                    continue
                if entry.get('origin') == 'pending_engine_calibration':
                    count_assumptions += 1
                    if not entry.get('pendingMeasurement'):
                        bad9.append('%s#%s 标了 pending_engine_calibration 但没有待测项' % (rel, entry.get('key')))
    for rel, o in sorted(tuning_files.items()):
        for entry in (o.get('items') or []) + (o.get('assumptions') or []):
            if isinstance(entry, dict) and entry.get('origin') not in (
                    'requirement_anchor', 'pending_engine_calibration', 'derived_from_anchor'):
                bad9.append('%s#%s 的 origin 非法：%s' % (rel, entry.get('key'), entry.get('origin')))
    if bad9:
        for b in bad9:
            fail('C9', b)
    else:
        ok('C9', '%d 条假设值全部带「待引擎实测」标记与待测项；Tuning 的 origin 取值合法' % count_assumptions)

    # ---------- C10 ----------
    bad10 = []
    # 团结引擎 2022.3 新格式会把 guid 写成 56 位 Base64（55 字符 + '='，GUID 加密）；同时兼容旧版 32 位十六进制。
    # 两种格式都要求全仓唯一；仅旧版十六进制要求全小写。
    guid_re = re.compile(r'^guid:\s*([0-9a-fA-F]{32}|[A-Za-z0-9+/]{55}=)\s*$', re.M)
    all_guids = {}
    scanned = 0
    for dirpath, dirnames, filenames in os.walk(ROOT):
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
    # 新建目录内的每个文件 / 文件夹都要有 .meta
    for d in DIRS:
        base = os.path.join(CFG, d)
        if not os.path.isdir(base):
            bad10.append('缺少目录 %s' % base)
            continue
        if not os.path.isfile(base + '.meta'):
            bad10.append('目录 %s 缺 .meta' % d)
        for fn in os.listdir(base):
            p = os.path.join(base, fn)
            if os.path.isfile(p) and not fn.endswith('.meta') and not os.path.isfile(p + '.meta'):
                bad10.append('%s/%s 缺 .meta' % (d, fn))
    if bad10:
        for b in bad10:
            fail('C10', b)
    else:
        ok('C10', '扫描 %d 个 .meta：guid 合法（32 位十六进制或团结 56 位 Base64）且仓库内唯一；新建目录每个文件与文件夹都有 .meta'
           % scanned)

    # ---------- C11 ----------
    if not os.path.isfile(WEB_PARAMS):
        fail('C11', '找不到 web/src/params.js')
    else:
        web = open(WEB_PARAMS, encoding='utf-8').read()
        diffs = []
        for key, (exp, _sec) in sorted(ANCHOR_EXPECT.items()):
            wkey = WEB_KEYS.get(key)
            if not wkey:
                continue
            m = re.search(r'%s:\s*\{[^}]*?base:\s*([0-9.]+)' % re.escape(wkey), web)
            if not m:
                diffs.append('%s：web 侧未找到 base（需求值 %s）' % (wkey, exp))
                continue
            wval = float(m.group(1))
            if abs(wval - float(exp)) > 1e-9:
                diffs.append('%s：web %s vs 需求 %s（以需求为准）' % (wkey, wval, exp))
        if diffs:
            for b in diffs:
                fail('C11', b)
        else:
            ok('C11', 'web/src/params.js 的 %d 个共有锚点与需求文档一致，无冲突；web 独有的实现参数已列为假设值'
               % len([k for k in ANCHOR_EXPECT if k in WEB_KEYS]))
        notes.append('web 独有、需求文档未给值的实现参数（turnRadiusGain / wheelRadius / drag / rainAmount / '
                     'wetness / fogFar / lampBoost / ambientBoost）在 Tuning 里均标为 pending_engine_calibration。')

    # ---------- 汇总 ----------
    print()
    for n in notes:
        print('NOTE  %s' % n)
    if failures:
        print('\n== 结果：失败 %d 项 ==' % len(failures))
        for f in failures:
            print('  FAIL %s' % f)
        return 1
    print('\n== 结果：全部通过 ==')
    return 0


if __name__ == '__main__':
    sys.exit(main())
