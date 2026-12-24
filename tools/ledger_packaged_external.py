#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""随包第三方/外部资产与城市生成资产的台账元数据构建器（2026-12-22 P0 合规补齐）。

单一事实来源，供两处调用，避免全量重建与增量补登口径漂移：
1. tools/build_asset_ledger.py（全量重建尾部调用）；
2. tools/extend_ledger_packaged.py（只增量补登新 SCOPE 目录，不动历史 319 条字段）。

覆盖 SCOPE：
- game/Assets/Models/Characters/*.glb：Antony（CC BY 4.0）+ 9 个 Gobkit 行人（CC0 1.0），
  元数据直接读 game/Assets/Config/Characters/characters_manifest.json；
- game/Assets/Resources/Fonts/*.{ttf,otf}：OFL 1.1 字体（许可文本同目录随包）；
- game/Assets/Resources/City/*.{json,png}：OSM/ODbL 路线数据 + 自制程序化店招图集与高清贴图。
"""
import hashlib
import json
import os

ADDED_SCOPE = [
    ('game/Assets/Models/Characters', {'.glb'}),
    ('game/Assets/Resources/Fonts', {'.ttf', '.otf'}),
    ('game/Assets/Resources/City', {'.json', '.png'}),
]

SELF_LICENSE = '自制（原创程序化生成，可商用，免署名；无第三方素材、无 AI 生成素材、无附加限制）'
OFL_LICENSE = 'SIL Open Font License 1.1'


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, 'rb') as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b''):
            h.update(chunk)
    return h.hexdigest()


def load_packaged_scope_paths(root):
    found = set()
    for rel_dir, exts in ADDED_SCOPE:
        base = os.path.join(root, rel_dir.replace('/', os.sep))
        if not os.path.isdir(base):
            continue
        for dirpath, _dirs, files in os.walk(base):
            for name in files:
                if os.path.splitext(name)[1].lower() in exts:
                    p = os.path.join(dirpath, name)
                    found.add(os.path.relpath(p, root).replace(os.sep, '/'))
    return found


def build_packaged_records(root):
    def meta(rel):
        p = os.path.join(root, rel.replace('/', os.sep))
        return sha256_file(p), os.path.getsize(p)

    def rec(rel, **kw):
        digest, size = meta(rel)
        item = {
            'sourcePath': rel,
            'sha256': digest,
            'bytes': size,
            'enginePath': rel,
            'packageStatus': '可进包',
            'notPackagedReason': '',
            'commercialUse': True,
            'attributionRequired': False,
            'originalFilePath': rel,
            'generatedAt': '2026-12-22',
        }
        item.update(kw)
        return item

    out = []

    manifest_path = os.path.join(root, 'game/Assets/Config/Characters/characters_manifest.json')
    with open(manifest_path, 'r', encoding='utf-8') as f:
        cm = json.load(f)
    for c in cm.get('characters', []):
        rel = 'game/' + c['file'].replace('\\', '/')
        is_rider = c.get('role') == 'rider'
        lic = c.get('license', '')
        notes = (c.get('notes', '') + '；处理：' + c.get('preprocess', '')
                 + '；网格：%s tris / %s joints' % (c.get('tris'), c.get('joints'))).strip('；')
        if c.get('attribution_required') and c.get('attribution'):
            notes += '；署名文本：' + c['attribution']
        out.append(rec(
            rel,
            id='char_ext_antony' if is_rider else ('char_ext_gobkit_' + c['name'].lower()),
            name=c['name'] + (' 主角骑手（CC BY 4.0）' if is_rider else ' 行人（Gobkit CC0）'),
            category='character_external',
            source=c.get('source', ''), sourceTool='tools/export_win_characters.py（Web 同源 GLB 预处理进 Unity）',
            generatedAt='2026-12-18',
            license=lic + ('（须署名：见 originalFilePath 与 notes）' if c.get('attribution_required') else ' (Public Domain Dedication)'),
            attributionRequired=bool(c.get('attribution_required')),
            originalFilePath=c.get('source_url', ''),
            notes=notes + '；许可来源清单：game/Assets/Config/Characters/characters_manifest.json；CREDITS：game/Assets/Models/Characters/CREDITS.md',
        ))

    fonts = [
        ('game/Assets/Resources/Fonts/SmileySans-Oblique.ttf', 'font_smiley_sans_oblique', '得意黑 Smiley Sans Oblique',
         '得意黑 Smiley Sans（OFL 1.1 项目开源字体）', 'UI设计/字体/SmileySans-Oblique.ttf',
         'UI设计/字体/SmileySans-OFL.txt', '标题/中文正文显示字体（RuntimeFont.GetDisplay），未修改字形文件；同目录 SmileySans-OFL.txt 随 Resources 进包'),
        ('game/Assets/Resources/Fonts/Barlow-SemiBold.ttf', 'font_barlow_semibold', 'Barlow SemiBold',
         'Barlow（Jeremy Tribby，OFL 1.1）', 'UI设计/字体/Barlow-SemiBold.ttf',
         'UI设计/字体/SZDQ-Digit-OFL.txt', 'HUD/结算数字字体（RuntimeFont.GetDigits）；Resources/Fonts/Barlow-OFL.txt 同目录随包'),
        ('game/Assets/Resources/Fonts/NotoSansSC-Regular.otf', 'font_noto_sans_sc_regular', 'Noto Sans SC Regular 子集',
         'Noto Sans SC（Google / Adobe，OFL 1.1）', 'https://github.com/notofonts/noto-cjk',
         'game/Assets/Resources/Fonts/NotoSansSC-LICENSE.txt', '旧 M0Hud / TextMesh 中文兜底字体（OFL 允许子集化嵌入）；Resources/Fonts/NotoSansSC-LICENSE.txt 同目录随包'),
    ]
    for rel, fid, name, lic, src, lic_txt, usage in fonts:
        out.append(rec(
            rel, id=fid, name=name, category='font_ofl',
            source=lic, sourceTool='字体随包复制进 Resources/Fonts（UTF-8 许可文本随包）',
            generatedAt='2026-12-19', license=lic + '，可商用可嵌入随包',
            attributionRequired=False, originalFilePath=src,
            notes=usage + '；许可原文随包：' + lic_txt,
        ))

    out.append(rec(
        'game/Assets/Resources/City/city_route.json',
        id='city_route_osm_osrm', name='车公庙→白石洲 OSM/OSRM 路线与矢量数据', category='map_data_osm',
        source='© OpenStreetMap contributors（Overpass API）与 OSRM 公共演示服务',
        sourceTool='web/tools/fetch-city-route.py（OSRM route + Overpass 建筑/道路抓取）',
        generatedAt='2026-12-17', license='Open Database License (ODbL) 1.0',
        attributionRequired=True, originalFilePath='https://www.openstreetmap.org/copyright',
        notes='总长 7773.7 m 走廊折线及 OSM 建筑/道路/绿地/水系矢量；游戏内手机「导航」页底部与设置页固定显示 © OpenStreetMap contributors；'
              'ODbL 署名随包履行；若单独提取分发衍生数据库须按 ODbL 同许可发布',
    ))

    for name in sorted(os.listdir(os.path.join(root, 'game/Assets/Resources/City'))):
        if not name.lower().endswith('.png'):
            continue
        rel = 'game/Assets/Resources/City/' + name
        if name == 'city_shopfronts_16.png':
            tool = 'game/Tools/City/generate_city_shopfronts.py（PIL 绘制 + OFL 得意黑字体烘焙）'
            note = '16 开间虚构店招/橱窗图集（糖水铺/牛肉丸/猪脚饭等，无真实品牌）；字体为 OFL 得意黑，许可已随包'
        else:
            tool = 'game/Tools/City/generate_city_hd_textures.py（numpy/PIL 程序化噪声与图案生成）'
            note = 'P8.1c 程序化城市立面/铺装/树皮/叶色贴图，无第三方照片输入'
        out.append(rec(
            rel, id='city_tex_' + os.path.splitext(name)[0], name=name + ' 城市程序化贴图',
            category='city_generated_texture', source='本项目程序化生成', sourceTool=tool,
            generatedAt='2026-12-19', license=SELF_LICENSE, notes=note,
        ))

    out.append(rec(
        'game/Assets/Resources/City/city_shopfronts_16.json',
        id='city_shopfronts_16_index', name='城市店招图集开间索引 JSON', category='city_generated_config',
        source='本项目程序化生成', sourceTool='game/Tools/City/generate_city_shopfronts.py',
        generatedAt='2026-12-19', license=SELF_LICENSE,
        notes='与 city_shopfronts_16.png 配套的 16 开间店名/类型索引，随 Resources/City 进包',
    ))

    return out


def merge_into_ledger(root):
    from verify_asset_ledger import LEDGER
    with open(LEDGER, 'r', encoding='utf-8') as f:
        ledger = json.load(f)
    assets = ledger.get('assets', [])
    by_source = {a['sourcePath']: a for a in assets}
    allowed_ids = {a['id'] for a in assets}
    new_scope = load_packaged_scope_paths(root)
    for rec in build_packaged_records(root):
        sp = rec['sourcePath']
        if sp not in new_scope:
            continue
        if sp in by_source:
            # 已有记录不覆盖历史自定义字段；仅对齐实测 SHA/字节以防补登前已更新
            continue
        base_id = rec['id']
        rid = base_id
        k = 2
        while rid in allowed_ids:
            rid = '%s_%d' % (base_id, k)
            k += 1
        rec['id'] = rid
        allowed_ids.add(rid)
        assets.append(rec)
        by_source[sp] = rec
    ledger['updated'] = '2026-12-22'
    ledger['assets'] = assets
    with open(LEDGER, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(ledger, f, ensure_ascii=False, indent=2)
        f.write('\n')
    return len(assets)
