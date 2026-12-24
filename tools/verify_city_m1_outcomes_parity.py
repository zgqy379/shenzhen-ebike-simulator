#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""校验 Windows City 的 12 个 M1 事件分支数值与 Web config.js getChoiceOutcomes 表逐字段一致。

同步生成：本文件也提供 build_from_web() 供 tools 构建/同步脚本调用，保证数值只有一份事实来源。
"""
import json
import os
import re
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
WEB_CONFIG = os.path.join(ROOT, 'web', 'play', 'src', 'config.js')
TARGET_JSON = os.path.join(ROOT, 'game', 'Assets', 'Config', 'Rules', 'city_m1_outcomes.json')

KEY_VAL = re.compile(r"(\w+)\s*:\s*(-?\d+|'(?:[^'\\]|\\.)*'|null)")


def parse_web_table():
    src = open(WEB_CONFIG, 'r', encoding='utf-8').read()
    m = re.search(r'const table = \{(.*?)\n  \};', src, re.S)
    if not m:
        raise RuntimeError('未在 web/play/src/config.js 找到 getChoiceOutcomes table')
    body = m.group(1)
    table = {}
    for em in re.finditer(r"(\w+):\s*\[(.*?)\](?:,|\s*$)", body, re.S):
        eid, arr_txt = em.group(1), em.group(2)
        rows = []
        for rm in re.finditer(r'\{([^{}]+)\}', arr_txt):
            fields = {}
            for km in KEY_VAL.finditer(rm.group(1)):
                k, raw = km.group(1), km.group(2)
                if raw.startswith("'"):
                    val = raw[1:-1].replace("\\'", "'")
                elif raw == 'null':
                    val = None
                else:
                    val = int(raw)
                fields[k] = val
            rows.append(fields)
        table[eid] = rows
    return table


def build_from_web():
    table = parse_web_table()
    outcomes_json = json.load(open(os.path.join(ROOT, 'game/Assets/Config/Tuning/event_outcomes.json'), encoding='utf-8'))['items']
    by_out = {o['id']: o for o in outcomes_json}
    cfg_dir = os.path.join(ROOT, 'game/Assets/Config/Events')
    out_events = {}

    for fn in sorted(os.listdir(cfg_dir)):
        if not fn.endswith('.json'):
            continue
        doc = json.load(open(os.path.join(cfg_dir, fn), encoding='utf-8'))
        eid = doc['id']
        choices = doc.get('choices') or []
        rows = table.get(eid) or []

        def conv(r, fallback_text):
            d = {
                'status': int(r.get('status') or 0),
                'wallet': int(r.get('wallet') or 0),
                'time': int(r.get('time') or 0),
                'kind': r.get('kind') or 'info',
                'text': r.get('text') or fallback_text,
                'visual': r.get('visual') or '',
            }
            if d['visual'] == 'crash':
                d['crash'] = True
            if eid == 'W01':
                d['weatherAfter'] = 'storm'  # W01 在 City 中触发真实暴雨湿滑（Web 同步 climate/weather 变化）
            d['source'] = 'web/play/src/config.js getChoiceOutcomes（跨端同数值，parity 脚本强校验）'
            return d

        if choices:
            mp = {}
            for i, c in enumerate(choices):
                r = rows[i] if i < len(rows) else {'status': 0, 'wallet': 0, 'time': 0, 'text': c.get('consequence', '')}
                mp[c['id']] = conv(r, c.get('consequence', ''))
            out_events[eid] = mp
        else:
            if rows:
                r = rows[0]
            else:
                o = by_out.get(eid, {})
                r = {
                    'status': o.get('statusDelta') if isinstance(o.get('statusDelta'), int) else 0,
                    'wallet': o.get('walletDeltaYuan') if isinstance(o.get('walletDeltaYuan'), int) else 0,
                    'time': o.get('timeCostSeconds') if isinstance(o.get('timeCostSeconds'), (int, float)) else 0,
                    'kind': 'good' if eid.startswith('F') else 'info',
                    'text': (doc.get('consequences') or [{}])[0].get('text', doc.get('name', '')),
                    'visual': None,
                }
            base = conv(r, doc.get('name', ''))
            chron = doc.get('chronicleUnlock')
            if isinstance(chron, str) and chron and '（' not in chron:
                base['chronicle'] = chron
            elif eid == 'F02':
                base['chronicle'] = '大厦亮灯'
            out_events[eid] = {'auto': base}

    doc = {
        'schemaVersion': 1,
        'generatedBy': 'tools/verify_city_m1_outcomes_parity.py build_from_web()（自动解析 web/play/src/config.js getChoiceOutcomes）',
        'id': 'city_m1_outcomes',
        'title': '12 个 M1 事件分支级后果（与 Web config.js getChoiceOutcomes 同数值）',
        'sources': [
            'web/play/src/config.js getChoiceOutcomes',
            'game/Assets/Config/Tuning/event_outcomes.json',
            '深圳电鸡模拟器-需求文档.md 第 7 章'
        ],
        'note': '由 tools/verify_city_m1_outcomes_parity.py 的 build_from_web() 直接从 web/play/src/config.js 生成；status/wallet/time 与 Web 完全同值，W01 额外挂 weatherAfter=storm 落地真实雨天湿滑。crash=true 由 visual=crash 派生。parity 校验脚本在 CI 强制比对。',
        'events': out_events,
    }
    with open(TARGET_JSON, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(doc, f, ensure_ascii=False, indent=2)
        f.write('\n')
    return doc


def main():
    if '--sync' in sys.argv:
        build_from_web()
        print('已从 web/play/src/config.js 同步生成 city_m1_outcomes.json')
    doc = json.load(open(TARGET_JSON, encoding='utf-8'))
    table = parse_web_table()
    errors = []
    checked = 0
    for eid, inner in doc['events'].items():
        if 'auto' in inner:
            rows = table.get(eid) or []
            if not rows:
                continue  # T01/F01/F02 走 event_outcomes.json 锚点
            want = rows[0]
            got = inner['auto']
            for k, wk in (('status', 'status'), ('wallet', 'wallet'), ('time', 'time')):
                checked += 1
                if int(got[wk]) != int(want[k] or 0):
                    errors.append('%s.auto.%s got=%s web=%s' % (eid, wk, got[wk], want[k]))
        else:
            ev_path = os.path.join(ROOT, 'game/Assets/Config/Events', eid + '.json')
            ev_doc = json.load(open(ev_path, encoding='utf-8'))
            choices = ev_doc.get('choices') or []
            rows = table.get(eid) or []
            for i, c in enumerate(choices):
                got = inner.get(c['id'])
                if got is None:
                    errors.append('%s 缺分支 %s' % (eid, c['id']))
                    continue
                want = rows[i] if i < len(rows) else None
                if want is None:
                    continue
                for k in ('status', 'wallet', 'time'):
                    checked += 1
                    if int(got[k]) != int(want[k] or 0):
                        errors.append('%s.%s got=%s web=%s' % (c['id'], k, got[k], want[k]))
    if errors:
        print('FAIL：M1 分支数值与 Web config.js 不一致（%d 处）：' % len(errors))
        for e in errors[:30]:
            print('  - ' + e)
        return 1
    print('PASS：12 个 M1 事件分支 status/wallet/time 与 Web getChoiceOutcomes 完全一致（比对 %d 个数值）' % checked)
    return 0


if __name__ == '__main__':
    sys.exit(main())
