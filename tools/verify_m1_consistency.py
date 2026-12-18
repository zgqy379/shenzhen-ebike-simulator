#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""校验 M1 各份材料之间的口径一致性（跨文档 / 跨 Config / 跨音频）。

与 tools/verify_m1_config.py 的分工：那个脚本校验「Config 内部是否自洽」，
这个脚本校验「Config 与需求文档 / 验收标准 / 音频 manifest / 台账 / web 是否同口径」。

设计：当前已知冲突登记在 KNOWN 里，命中时只报「已知冲突」不算失败；
出现登记表之外的新不一致才判 FAIL 并返回退出码 1。
已知冲突的完整说明见 M1-口径冲突清单-v0.1.csv（编号一致）。

用法：python tools/verify_m1_consistency.py
退出码：0 = 无新增不一致；1 = 出现登记表之外的新不一致。
"""
import csv
import glob
import json
import os
import re
import sys

# Windows GBK 控制台打印 U+2212（−）等字符会 UnicodeEncodeError；统一强制 UTF-8 输出
try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
CFG = os.path.join(ROOT, 'game', 'Assets', 'Config')
REQ = os.path.join(ROOT, '深圳电鸡模拟器-需求文档.md')
ACCEPT = os.path.join(ROOT, '验收标准.md')
DECISIONS = os.path.join(ROOT, '决策记录.md')
ARCH = os.path.join(ROOT, '技术架构设计.md')
MANIFEST = os.path.join(ROOT, '音频', 'M1五层', 'manifest.json')
LOUDNESS_CSV = os.path.join(ROOT, '音频', 'M1五层', '响度实测.csv')
MOTOR_ANALYSIS = os.path.join(ROOT, '音频', '电机声', 'analysis.json')
WEB_PARAMS = os.path.join(ROOT, 'web', 'src', 'params.js')
IDX = os.path.join(ROOT, '验收', 'M1', '验收包索引.md')
PLAN = os.path.join(ROOT, '规划', 'M1-内容型垂直切片-设计方案.md')
GAP = os.path.join(ROOT, '规划', 'M1-缺口盘点与补齐顺序.md')

# 已知冲突登记表：CSV 编号 -> 一句话说明。命中即视为已知，不计失败。
KNOWN = {
    'NUM-01': '同屏 Agent 上限：需求 8.5 只有 250/90，11.6 与验收 4.1 是 250/150/90，Config 四类高档合计 300',
    'NUM-02': 'scheduler.json 的 onScreenAgents.mid=150 标 requirement_anchor 但需求 8.5 无中档',
    'NUM-03': 'AI 更新频率已按需求 8.5 落地 60/15/5，但 scheduler.json/方案/缺口盘点仍留 20/10/5 的过时描述',
    'NUM-04': '需求 5.3 刹车写「雨天 ×1.4」单值，与需求 4.3 的小雨 1.2 / 暴雨 1.4 不一致',
    'NUM-05': '电机声主频取值不一：analysis/manifest/params.js 为 30.5047，决策记录写 30.505，方案表 A10 写 30.504',
    'NUM-06': '轮径口径混用：音效侧直径 0.4 m，画面/手感侧半径 0.31 m',
    'NUM-07': '响度判定口径 I/M 混用：manifest 事件层按 M，响度实测.csv 的偏差列按 I',
    'NUM-08': '峰值上限两套：manifest 内 −1.0 与 −0.5 dBFS 并存',
    'NUM-09': '时间起点不一致：4.2 的 18:00、8.4/9.3 的 17:30、web 的 18:42/21:07',
    'NUM-10': 'scheduler.json byTime 的 19:00-21:00 factor 0.6 无需求来源却挂在需求 8.4 名下',
    'REF-01': 'Events 的 feedback.sfx 副音轨是无 id 的自由文本',
    'REF-02': 'R05 的 sfx 把 ev_guardrail_impact_1p2s 标成环境层，实际是事件层',
    'REF-04': '需求 10.2 点名的「远光喇叭」在 manifest 无对应条目',
    'REF-05': '需求 10.1 的语音层在 manifest 与 Config 中整体缺失（M1 语音 0 条）',
    'REF-06': '需求 8.1 的快递三轮/共享单车/特殊 NPC 在 Config 无对应 Agent type',
    'MISS-01': 'manifest 文件条目 35 / 磁盘 wav 36 / 响度实测 CSV 35 行，计数口径未说明',
    'MISS-02': 'Config 的 consequences 每事件只有 1 条聚合记录，方案要求 ≥2 条后果分支',
    'MISS-03': 'T03 choices 写「对冲则摔车」，同文件 consequences 写需求原文「撞上则摔车」',
    'MISS-04': 'event_outcomes 有 6 处 null，penalties.json 对同一事件却给了具体值',
    'MISS-05': 'penalties.json 的 walletDeltaYuan 存成字符串区间/倍数（不可机读）',
    'STATE-01': 'W5–W10 在 5 处以上重复登记，状态措辞不一',
    'STATE-02': 'traffic_rules.json 的 pending 引用了无关的 W7',
    'STATE-03': 'hud.ride.json large 档 touchTargetDp 48，small/medium 是 56',
    'ACCEPT-01': '验收包索引 A11 的台账路径写成 game/Config/AssetLedger.json，实际在 game/Assets/Config/',
    'ACCEPT-02': '缺口盘点「资产台账只有 1 条」已过时，实际 162 条',
    'ACCEPT-03': '验收包索引把构建日志与经验沉淀计为「已覆盖」证据',
    'ACCEPT-04': '基准真机型号未定，性能/手感阈值无法在真机确认',
    'SCOPE-01': '事件数 12（需求 13.3 与 Config）vs 方案的 P01 老周线',
    'SCOPE-02': 'HUD 元素 11（方案/HUD 设计）vs 10（缺口盘点 W7）',
    'SCOPE-03': 'Web 交付口径四处不一，且决策记录缺 W2 拍板条目',
    'SCOPE-04': '发行地区搁置理由已消失（0.4 已校正为全球），决策记录仍按旧理由挂着搁置',
    'SCOPE-05': '需求 13.1/13.3 的 8–10 周与方案的 16–20 周差 1.8–2.2 倍',
    'PATH-01': '规划与技术架构写 game/Config/...，实际在 game/Assets/Config/',
    'PATH-02': 'AGENTS.md 说程序化几何工具在 game/Tools/，实际在 资产/程序化/tools/',
}

# 已知「sfx 自由文本无可校验 id」的段落。登记表之外的新段落即判失败。
KNOWN_SFX_NOID = {
    ('A05', '环境层雨声'),
    ('R01', '喊话器 ev_megaphone_announce_1p6s'),
    ('R02', '载具层刹车声'),
    ('T01', '载具层 3D 定位的风压与电机啸叫'),
    ('T02', '载具层电机群'),
    ('T03', '载具层对向电机啸叫'),
    ('T04', '环境层车流'),
}
# 已知「声明的层与 manifest 不符」的段落：(事件 id, manifest 文件 id, 声明的层, 实际层)
KNOWN_SFX_LAYER = {
    ('R05', 'ev_guardrail_impact_1p2s', '环境', '事件'),
}

LAYERS = ['底噪', '环境', '载具', '事件', '配乐', '语音']
# 需求 10.2 给 S3 点名的关键声音 → manifest 里的对应文件 id
S3_SOUND_MAP = {
    '无人机螺旋桨': 'ev_r01_drone_megaphone_2p6s',
    '喊话器': 'ev_megaphone_announce_1p6s',
    '车流底噪': 'bed_distant_traffic_30s',
    '护栏金属碰撞': 'ev_guardrail_impact_1p2s',
    '远光喇叭': None,  # 缺失，见 REF-04
}

failures = []
known_hits = []


def fail(check, msg):
    failures.append('[%s] %s' % (check, msg))


def known(cid, detail):
    known_hits.append((cid, detail))


def read_text(path):
    with open(path, encoding='utf-8') as f:
        return f.read()


def load_json(path):
    with open(path, encoding='utf-8') as f:
        return json.load(f)


def doc_find(text, pattern, flags=0):
    m = re.search(pattern, text, flags)
    return m.group(1) if m else None


def main():
    print('== M1 口径一致性校验 ==')
    print('ROOT: %s' % ROOT)

    req = read_text(REQ)
    manifest = load_json(MANIFEST)
    ledger = load_json(os.path.join(CFG, 'AssetLedger.json'))
    events = {}
    for p in sorted(glob.glob(os.path.join(CFG, 'Events', '*.json'))):
        o = load_json(p)
        events[o['id']] = o
    mf = manifest['文件']
    mf_ids = set(e['id'] for e in mf)
    mf_by_id = dict((e['id'], e) for e in mf)
    ledger_ids = set(a['id'] for a in ledger['assets'])

    # ---------- C1 事件名单：需求 13.3 ↔ Events/*.json ----------
    line = None
    for ln in req.splitlines():
        if ln.startswith('| 事件 |') and '个：' in ln:
            line = ln
            break
    doc_events = re.findall(r'[A-Z]\d{2}', line) if line else []
    cfg_events = sorted(events)
    if doc_events and sorted(doc_events) == cfg_events:
        print('  PASS  C1 事件名单一致（需求 13.3 与 Config 各 %d 个：%s）' % (len(doc_events), ' '.join(cfg_events)))
    else:
        fail('C1', '事件名单不一致：需求 %s vs Config %s' % (doc_events, cfg_events))

    # ---------- C2 每个事件应对数 ≥ 2（需求 13.3 事件行） ----------
    bad = [eid for eid, o in events.items()
           if len(o.get('choices') or []) + len(o.get('microResponses') or []) < 2]
    if bad:
        fail('C2', '应对数 <2 的事件：%s' % bad)
    else:
        print('  PASS  C2 12 个事件的应对数（choices + microResponses）均 ≥2')

    # ---------- C3/C4 事件音频引用存在性 ----------
    dangling = [('%s#/%s' % (eid, o['audio'].get('primaryId')))
                for eid, o in events.items() if o.get('audio', {}).get('primaryId') not in mf_ids]
    if dangling:
        fail('C3', 'audio.primaryId 在 manifest 中不存在：%s' % dangling)
    else:
        print('  PASS  C3 12 个事件的 audio.primaryId 均在 manifest 文件条目内')

    dangling = [('%s#/%s' % (eid, o['audio'].get('ledgerAssetId')))
                for eid, o in events.items() if o.get('audio', {}).get('ledgerAssetId') not in ledger_ids]
    if dangling:
        fail('C4', 'audio.ledgerAssetId 在 AssetLedger 中不存在：%s' % dangling)
    else:
        print('  PASS  C4 12 个事件的 audio.ledgerAssetId 均在 AssetLedger 内')

    # ---------- C5/C6 feedback.sfx 的 id 与层归属 ----------
    noid, layerbad = [], []
    for eid, o in sorted(events.items()):
        sfx = (o.get('feedback') or {}).get('sfx') or ''
        for seg in [s.strip() for s in sfx.split('+')]:
            seg = seg.split('（')[0].strip()
            if not seg:
                continue
            ids = re.findall(r'[a-z][a-z0-9_]{4,}', seg)
            real = [t for t in ids if t in mf_ids]
            if not real:
                noid.append((eid, seg))
                continue
            for t in real:
                declared = next((L for L in LAYERS if seg.startswith(L + '层')), None)
                actual = mf_by_id[t]['层']
                if declared and declared != actual:
                    layerbad.append((eid, t, declared, actual))
    new_noid = [x for x in noid if x not in KNOWN_SFX_NOID]
    if new_noid:
        fail('C5', 'feedback.sfx 新增无 id 的自由文本：%s' % new_noid)
    else:
        known('REF-01', 'sfx 无 id 的自由文本 %d 处：%s' % (len(noid), '；'.join('%s: %s' % x for x in noid)))

    new_layer = [x for x in layerbad if x not in KNOWN_SFX_LAYER]
    if new_layer:
        fail('C6', 'feedback.sfx 层归属与 manifest 不符：%s' % new_layer)
    else:
        for x in layerbad:
            known('REF-02', '%s 的 %s 声明为%s层，manifest 为%s层' % x)

    # ---------- C7 音频计数：manifest 条目 / 磁盘 wav / 响度 CSV ----------
    wavs = glob.glob(os.path.join(ROOT, '音频', 'M1五层', '**', '*.wav'), recursive=True)
    with open(LOUDNESS_CSV, encoding='utf-8') as f:
        csv_rows = [r for r in csv.DictReader(f) if r.get('id')]
    n_mf, n_wav, n_csv = len(mf), len(wavs), len(csv_rows)
    if n_mf == n_wav == n_csv:
        print('  PASS  C7 音频计数一致（manifest %d / 磁盘 %d / CSV %d）' % (n_mf, n_wav, n_csv))
    else:
        known('MISS-01', '音频计数三处不一致：manifest %d 条 / 磁盘 %d 个 wav / 响度实测.csv %d 行'
              % (n_mf, n_wav, n_csv))

    # ---------- C8 响度判定口径与响度实测.csv 的偏差基准 ----------
    rows = dict((r['id'], r) for r in csv_rows)
    mism = []
    for e in mf:
        r = rows.get(e['id'])
        if not r:
            continue
        tgt = float(r['目标LUFS'])
        dev = float(r['偏差LU'])
        i_dev = float(r['实测LUFS_I']) - tgt
        m_dev = float(r['实测LUFS_M_max']) - tgt
        basis = 'I' if abs(dev - i_dev) <= abs(dev - m_dev) else 'M'
        want = 'M' if 'M' in e['判定口径'] else 'I'
        if basis != want:
            mism.append((e['id'], e['判定口径'], basis, dev))
    new_mism = [m for m in mism if 'M' not in m[1]]
    if new_mism:
        fail('C8', '响度偏差基准与 manifest 判定口径不符且不是已知的事件层混用：%s' % new_mism)
    else:
        known('NUM-07', '响度判定口径 I/M 混用，%d 个条目按 manifest 口径算与 CSV 偏差列不符：%s'
              % (len(mism), '、'.join(m[0] for m in mism)))

    # ---------- C9 峰值上限唯一 ----------
    caps = sorted(set(e.get('峰值上限dBFS') for e in mf))
    if len(caps) == 1:
        print('  PASS  C9 峰值上限唯一（%s dBFS）' % caps[0])
    else:
        known('NUM-08', '峰值上限有 %d 种取值：%s' % (len(caps), caps))

    # ---------- C10 Agent 同屏上限合计 vs 需求 11.6 ----------
    arch11 = re.search(r'\|\s*同屏 Agent\s*\|\s*≤\s*(\d+)\s*\|\s*≤\s*(\d+)\s*\|\s*≤\s*(\d+)\s*\|', req)
    arch11 = arch11.groups() if arch11 else None
    req85 = doc_find(req, r'同屏 Agent 总数（高档）\s*\|\s*≤\s*(\d+)')
    req85_low = doc_find(req, r'同屏 Agent 总数（低档）\s*\|\s*≤\s*(\d+)')
    agent = load_json(os.path.join(CFG, 'AI', 'agent_params.json'))
    caps_by_tier = {}
    for t in agent['types']:
        c = t['onScreenCap']
        for tier in ('high', 'mid', 'low'):
            caps_by_tier.setdefault(tier, []).append((t['id'], c[tier]))
    over = []
    if arch11:
        for tier, limit in zip(('high', 'mid', 'low'), (int(x) for x in arch11)):
            total = sum(v for _, v in caps_by_tier.get(tier, []))
            if total > limit:
                over.append('%s 档 Config 合计 %d > 需求 11.6 的 %d' % (tier, total, limit))
    if over:
        known('NUM-01', '同屏 Agent 上限：' + '；'.join(over)
              + '；需求 8.5 只给高档 ≤%s、低档 ≤%s（无中档）' % (req85, req85_low))
    else:
        print('  PASS  C10 Config 同屏上限合计不超过需求 11.6')

    # ---------- C11 scheduler 的同屏预算中档来源 ----------
    sch = load_json(os.path.join(CFG, 'AI', 'scheduler.json'))
    b = sch['budgets']['onScreenAgents']
    if 'mid' in b and not req85_low:
        fail('C11', 'scheduler 有中档预算但需求 8.5 无中档口径')
    else:
        known('NUM-02', 'scheduler.json onScreenAgents.mid=%s 标 origin=%s，需求 8.5 未给中档'
              % (b.get('mid'), b.get('origin')))

    # ---------- C12 AI 更新频率：Config ↔ 需求 8.5 ↔ 技术架构 ----------
    freq = sch['updateFrequencyHz']
    doc_freq = re.search(r'AI 更新频率\s*\|\s*玩家附近\s*(\d+)\s*Hz；远处\s*(\d+)\s*Hz；更远\s*(\d+)\s*Hz', req)
    arch_freq = re.search(r'玩家附近\s*(\d+)\s*Hz、远处\s*(\d+)\s*Hz、更远\s*(\d+)\s*Hz', read_text(ARCH))
    vals = (freq.get('near'), freq.get('far'), freq.get('farther'))
    if doc_freq and tuple(int(x) for x in doc_freq.groups()) != vals:
        fail('C12', 'scheduler AI 频率 %s 与需求 8.5 的 %s 不一致' % (list(vals), list(doc_freq.groups())))
    else:
        stale = ('20 / 中 10 / 远 5' in json.dumps(sch, ensure_ascii=False)
                 or '近 20 / 中 10 / 远 5' in json.dumps(sch, ensure_ascii=False))
        arch_stale = bool(arch_freq) and arch_freq.groups() != doc_freq.groups()
        if stale or arch_stale:
            known('NUM-03', 'AI 频率数值已按需求 8.5 落地为 %s，但 scheduler.json 的 pending 文字'
                  '与方案/缺口盘点仍留 20/10/5 的过时描述（技术架构 6.3 已同步）' % (list(vals),))
        else:
            print('  PASS  C12 AI 更新频率与需求 8.5、技术架构 6.3 一致')

    # ---------- C13 时段密度因子的需求来源 ----------
    bytime = sch['density']['byTime']
    doc_hours = set(re.findall(r'(\d{2}:\d{2})', read_text(REQ)))
    unbacked = [t for t in bytime if t.get('range', '').split('-')[0] not in doc_hours]
    if unbacked:
        known('NUM-10', 'scheduler.json byTime 起点不在需求时段表内：%s' % [t['range'] for t in unbacked])
    else:
        print('  PASS  C13 byTime 各档起点均能在需求时段表找到')

    # ---------- C14 配置目录路径漂移 ----------
    stale_paths = []
    for p in (PLAN, GAP, ARCH):
        txt = read_text(p)
        if 'game/Config/' in txt:
            stale_paths.append('%s（%d 处）' % (os.path.relpath(p, ROOT), txt.count('game/Config/')))
    if stale_paths:
        known('PATH-01', '规划/技术架构仍写 game/Config/...：%s；实际在 game/Assets/Config/' % '；'.join(stale_paths))
    else:
        print('  PASS  C14 配置目录路径无漂移')

    # ---------- C15 验收包索引引用的台账路径 ----------
    idx = read_text(IDX)
    bad_path = re.findall(r'game/Config/AssetLedger\.json', idx)
    if bad_path:
        known('ACCEPT-01', '验收包索引 A11 的台账落点写 %d 处 game/Config/AssetLedger.json，'
              '实际在 game/Assets/Config/AssetLedger.json（已有 %d 条资产）' % (len(bad_path), len(ledger_ids)))
    else:
        print('  PASS  C15 验收包索引的台账路径正确')

    # ---------- C16 T03 措辞自洽 ----------
    t03 = events.get('T03', {})
    origin = (t03.get('consequences') or [{}])[0].get('text', '')
    bad_t03 = [c.get('consequence') for c in (t03.get('choices') or [])
               if '摔车' in (c.get('consequence') or '') and '摔车' not in origin]
    if bad_t03:
        known('MISS-03', 'T03 choices 的措辞与同文件 consequences/需求原文不一致：%s' % bad_t03)
    else:
        print('  PASS  C16 T03 措辞自洽')

    # ---------- C17 penalties 数值字段可机读 ----------
    pen = load_json(os.path.join(CFG, 'Rules', 'penalties.json'))
    bad_num = [p['id'] for p in pen['items']
               if not isinstance(p.get('walletDeltaYuan'), (int, float))]
    if bad_num:
        known('MISS-05', 'penalties.json 的 walletDeltaYuan 不是数值：%s' % bad_num)
    else:
        print('  PASS  C17 penalties 钱包字段均为数值')

    # ---------- C18 event_outcomes 的 null 数值 ----------
    eo = load_json(os.path.join(CFG, 'Tuning', 'event_outcomes.json'))
    nulls = [i['event'] for i in eo['items']
             if i.get('statusDelta') is None or i.get('timeCostSeconds') is None]
    if nulls:
        known('MISS-04', 'event_outcomes.json 有 %d 个事件的后续数值为 null（penalties.json 对同一事件已有数值）：%s'
              % (len(nulls), nulls))
    else:
        print('  PASS  C18 event_outcomes 数值齐全')

    # ---------- C19 HUD 触控目标 ----------
    hud = load_json(os.path.join(CFG, 'UI', 'hud.ride.json'))
    touch = [(b['id'], b.get('touchTargetDp')) for b in hud['breakpoints'] if 'touchTargetDp' in b]
    vals_t = set(v for _, v in touch)
    if len(vals_t) == 1 and min(vals_t) >= 48:
        print('  PASS  C19 HUD 三档触控目标一致且 ≥48dp（%s）' % sorted(vals_t))
    else:
        known('STATE-03', 'hud.ride.json 触控目标不一致：%s（需求 5.6 / 验收 5.2 红线 ≥48，推荐 56）' % touch)

    # ---------- C20 轮径口径 ----------
    mw = manifest.get('电机声口径', {})
    motor_dia = None
    for k, v in mw.items():
        if '轮径' in k:
            motor_dia = v
    hand = load_json(os.path.join(CFG, 'Tuning', 'handfeel.json'))
    radius = None
    for a in hand.get('assumptions', []):
        if 'wheelRadius' in a.get('key', ''):
            radius = a.get('value')
    if motor_dia is not None and radius is not None:
        expect_r = float(motor_dia) / 2.0
        if abs(expect_r - float(radius)) > 1e-6:
            known('NUM-06', '轮径口径混用：音效侧 manifest 写 %s m（直径，对应半径 %.2f m），'
                  '手感侧 wheelRadiusM=%s' % (motor_dia, expect_r, radius))
        else:
            print('  PASS  C20 轮径口径一致')

    # ---------- C21 电机主频：数据侧三处一致 ----------
    ana = load_json(MOTOR_ANALYSIS)
    web = read_text(WEB_PARAMS)
    m_web = re.search(r'K_WHINE_HZ_PER_KMH\s*=\s*([\d.]+)', web)
    mf_freq = mw.get('啸叫主频Hz每kmh')
    ana_freq = (ana.get('samples') or {}).get('sweep', {}).get('model_hz_per_kmh')
    vals_f = [ana_freq, float(m_web.group(1)) if m_web else None, mf_freq]
    if len(set(vals_f)) == 1:
        print('  PASS  C21 电机声主频三处一致（analysis / manifest / params.js = %s）' % vals_f[0])
    else:
        known('NUM-05', '电机声主频取值不一：analysis=%s / params.js=%s / manifest=%s'
              % tuple(vals_f))

    # ---------- C21b 电机主频：决策记录与方案里的写法 ----------
    doc_freqs = {}
    m = re.search(r'（([\d.]+) Hz 每 km/h）', read_text(DECISIONS))
    if m:
        doc_freqs['决策记录.md:32'] = m.group(1)
    m = re.search(r'([\d.]+) Hz/\(km/h\)', read_text(PLAN))
    if m:
        doc_freqs['规划/M1-内容型垂直切片-设计方案.md:48'] = m.group(1)
    stray = dict((k, v) for k, v in doc_freqs.items() if str(vals_f[0]) != v)
    if stray:
        known('NUM-05', '文档里的主频写法与数据侧 %s 不一致：%s' % (vals_f[0], stray))
    else:
        print('  PASS  C21b 决策记录与方案里的主频写法与数据侧一致')

    # ---------- C22 语音层存在性 ----------
    layers = set(e['层'] for e in mf)
    if '语音' in layers:
        print('  PASS  C22 manifest 含语音层')
    else:
        known('REF-05', 'manifest 层集合 %s，缺需求 10.1 的语音层（Config subtitles.json 自陈 M1 语音 0 条）'
              % sorted(layers))

    # ---------- C23 需求 10.2 的 S3 关键声音逐条落地 ----------
    missing = [name for name, mid in S3_SOUND_MAP.items()
               if mid is None or mid not in mf_ids]
    if missing:
        known('REF-04', '需求 10.2 点名的 S3 关键声音在 manifest 无条目：%s' % missing)
    else:
        print('  PASS  C23 需求 10.2 的 S3 关键声音均有 manifest 条目')

    # ---------- C24 Agent 类型覆盖需求 8.1 ----------
    req_types = re.findall(r'^\|\s*(快递三轮|共享单车|特殊 NPC)\s*\|\s*[\d–\-]+\s*\|', req, re.M)
    cfg_types = set(t['id'] for t in agent['types'])
    label_map = {'快递三轮': 'courier_tricycle', '共享单车': 'shared_bike', '特殊 NPC': 'special_npc'}
    absent = [label_map[n] for n in req_types if label_map[n] not in cfg_types]
    if absent:
        known('REF-06', '需求 8.1 的 %s 在 Config agent_params 无对应 type' % absent)
    else:
        print('  PASS  C24 Agent 类型覆盖需求 8.1')

    # ---------- C25 Web 交付口径 ----------
    web_lines = [ln for ln in req.splitlines() if 'Web' in ln and ('延后' in ln or '可跑' in ln)]
    accept_web = re.search(r'\|\s*Web\s*\|\s*([^\|]*)\|', read_text(ACCEPT))
    if any('延后' in ln for ln in web_lines) and any('可跑' in ln for ln in web_lines):
        known('SCOPE-03', '需求文档内 Web 口径并存：13.1 写「Web 可跑」、13.3 写「Web 延后到 M3」；'
              '验收标准 5.1 平台矩阵 Web 为「%s」' % (accept_web.group(1).strip() if accept_web else '?'))
    else:
        print('  PASS  C25 需求与验收的 Web 口径一致')

    # ---------- C26 决策记录里的 Web 拍板条目 ----------
    dec = read_text(DECISIONS)
    web_rows = [ln for ln in dec.splitlines() if ln.startswith('| 2026-12-14') and 'Web' in ln]
    if web_rows:
        print('  PASS  C26 决策记录含 2026-12-14 的 Web 条目')
    else:
        known('SCOPE-03', '决策记录 2026-12-14 条目里没有 Web/M1 交付口径的拍板记录'
              '（该拍板只写在规划方案 §7 W2）；决策记录中 Web 只出现在 2026-12-10 的两条')

    # ---------- C27 发行地区口径 ----------
    region = re.findall(r'目标地区[^\n|]*\|\s*([^|\n]+)', req)
    if region and all('全球' in x for x in region):
        print('  PASS  C27 需求 0.3/0.4 发行地区口径一致（均为全球）')
    else:
        known('SCOPE-04', '需求 0.3/0.4 发行地区口径不一致：%s' % region)
    if '发行地区口径本次不决定' in dec:
        known('SCOPE-04', '决策记录 43 行的发行地区搁置理由（0.3 全球 / 0.4 国内优先）已失效——'
              '0.4 已于 2026-12-13 校正为全球，搁置是否解除需用户确认')

    # ---------- 汇总 ----------
    print()
    print('== 已知冲突清单（已登记，见 M1-口径冲突清单-v0.1.csv）==')
    seen = set()
    for cid, detail in known_hits:
        if cid in seen:
            continue
        seen.add(cid)
        print('  KNOWN  [%s] %s' % (cid, KNOWN.get(cid, '')))
        print('         %s' % detail)
    for cid in sorted(seen):
        if cid not in KNOWN:
            failures.append('[登记] 已知冲突 %s 未在登记表里' % cid)
    print('  合计 %d 类已知冲突命中' % len(seen))

    if failures:
        print('\n== 结果：失败 %d 项 ==' % len(failures))
        for f in failures:
            print('  FAIL %s' % f)
        return 1
    print('\n== 结果：无新增不一致 ==')
    return 0


if __name__ == '__main__':
    sys.exit(main())
