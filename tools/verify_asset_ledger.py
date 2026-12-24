#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""校验资产台账 game/Assets/Config/AssetLedger.json。

两件事（需求 12.8 / 验收标准 7「台账缺项的资产不进包」）：
1. 台账每条记录的源路径真实存在，且 SHA-256 与磁盘实测一致（流式计算，大文件不占内存）；
2. 仓库中应当登记的资产没有漏项——按 SCOPE 目录扫描比对，双向核对。

用法：python tools/verify_asset_ledger.py
退出码：0 = 全部通过；1 = 有缺项 / 哈希不符 / 漏登记。
"""
import hashlib
import json
import os
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
LEDGER = os.path.join(ROOT, 'game', 'Assets', 'Config', 'AssetLedger.json')

# 台账登记范围：目录 + 扩展名白名单。
# 预览图（资产/程序化/preview）、来源证据（资产/来源证据）、响度测量文本（音频/**/测量）、
# Unity .meta 与 manifest.json 不进范围：它们不是可打包资产本体。
SCOPE = [
    ('资产/程序化/models', {'.glb'}),
    ('资产/材质', {'.jpg'}),
    ('资产/HDRI', {'.hdr'}),
    ('音频', {'.wav'}),
    ('game/Assets/Models', {'.obj', '.prefab'}),
    # 2026-12-22 P0 台账补齐：此前 .glb / Resources 字体与城市图集不在 SCOPE 内，
    # 导致 Antony（CC BY 4.0，必进包）与 9 个 Gobkit 行人、3 款 OFL 字体、OSM 地图数据全部漏登。
    # 新增范围与 tools/ledger_packaged_external.py::ADDED_SCOPE 保持一致。
    ('game/Assets/Models/Characters', {'.glb'}),
    ('game/Assets/Resources/Fonts', {'.ttf', '.otf'}),
    ('game/Assets/Resources/City', {'.json', '.png'}),
    ('game/Assets/Materials', {'.mat'}),
    ('game/Assets/Meshes', {'.asset'}),
    ('game/Assets/Textures/EbikeDetail', {'.png'}),
]

REQUIRED_FIELDS = [
    'id', 'name', 'category', 'sourcePath', 'sha256', 'bytes',
    'source', 'sourceTool', 'generatedAt', 'license', 'commercialUse',
    'attributionRequired', 'originalFilePath', 'enginePath', 'packageStatus',
    'notPackagedReason', 'notes',
]


def sha256_file(path):
    """流式算 SHA-256：HDRI 单张 ~8 MB、wav 数十 MB 都不需要整块读进内存。"""
    h = hashlib.sha256()
    with open(path, 'rb') as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b''):
            h.update(chunk)
    return h.hexdigest()


def scan_scope():
    """扫描登记范围，返回仓库相对路径集合（正斜杠）。"""
    found = set()
    for rel_dir, exts in SCOPE:
        base = os.path.join(ROOT, rel_dir.replace('/', os.sep))
        if not os.path.isdir(base):
            continue
        for dirpath, _dirs, files in os.walk(base):
            for name in files:
                if os.path.splitext(name)[1].lower() in exts:
                    p = os.path.join(dirpath, name)
                    found.add(os.path.relpath(p, ROOT).replace(os.sep, '/'))
    return found


def main():
    if not os.path.isfile(LEDGER):
        print('FAIL 台账文件不存在：%s' % LEDGER)
        return 1
    with open(LEDGER, 'r', encoding='utf-8') as f:
        ledger = json.load(f)
    records = ledger.get('assets', [])
    errors = []

    seen_ids = {}
    seen_paths = {}
    cat_count = {}
    status_count = {}
    checked = 0

    for r in records:
        rid = r.get('id', '<无 id>')
        for f in REQUIRED_FIELDS:
            if f not in r:
                errors.append('%s 缺字段 %s' % (rid, f))
        if rid in seen_ids:
            errors.append('id 重复：%s' % rid)
        seen_ids[rid] = True
        cat_count[r.get('category', '<无>')] = cat_count.get(r.get('category', '<无>'), 0) + 1
        st = r.get('packageStatus', '<无>')
        status_count[st] = status_count.get(st, 0) + 1

        if st == '暂不进包' and not str(r.get('notPackagedReason', '')).strip():
            errors.append('%s 标为暂不进包但没写原因' % rid)
        if st == '可进包' and not r.get('enginePath'):
            errors.append('%s 标为可进包但没有目标引擎路径' % rid)

        sp = r.get('sourcePath', '')
        if not sp:
            errors.append('%s 没有源路径' % rid)
            continue
        if sp in seen_paths:
            errors.append('源路径重复登记：%s（%s 与 %s）' % (sp, seen_paths[sp], rid))
        seen_paths[sp] = rid

        abs_p = os.path.join(ROOT, sp.replace('/', os.sep))
        if not os.path.isfile(abs_p):
            errors.append('%s 源文件不存在：%s' % (rid, sp))
            continue
        real = sha256_file(abs_p)
        if real != r.get('sha256'):
            errors.append('%s SHA-256 不符：台账 %s ≠ 磁盘 %s' % (rid, r.get('sha256'), real))
            continue
        if r.get('bytes') != os.path.getsize(abs_p):
            errors.append('%s 字节数不符：台账 %s ≠ 磁盘 %s'
                          % (rid, r.get('bytes'), os.path.getsize(abs_p)))
            continue
        checked += 1

    scope = scan_scope()
    missing = sorted(scope - set(seen_paths))
    for m in missing:
        errors.append('漏登记：%s' % m)
    extra = sorted(set(seen_paths) - scope)
    for e in extra:
        errors.append('台账登记了范围外的文件：%s（%s）' % (e, seen_paths[e]))

    print('台账：%s' % os.path.relpath(LEDGER, ROOT).replace(os.sep, '/'))
    print('条目总数：%d' % len(records))
    print('分类计数：')
    for k in sorted(cat_count):
        print('  %-24s %d' % (k, cat_count[k]))
    print('进包状态计数：')
    for k in sorted(status_count):
        print('  %-24s %d' % (k, status_count[k]))
    print('登记范围扫描到的资产文件：%d' % len(scope))
    print('SHA-256 逐条实测一致：%d 条' % checked)

    if errors:
        print('FAIL：%d 项问题' % len(errors))
        for e in errors:
            print('  - %s' % e)
        return 1
    print('PASS：源路径全部存在、SHA-256 全部一致、无漏登记、无范围外登记')
    return 0


if __name__ == '__main__':
    sys.exit(main())
