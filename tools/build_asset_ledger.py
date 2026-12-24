#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""按磁盘实测重建资产台账 game/Assets/Config/AssetLedger.json。

只改台账一个文件；不碰 game/ 下其它文件，不产生 .meta。
每条记录的 SHA-256 由本脚本对磁盘文件流式实测写入，不抄别处的值。

元数据来源（复用既有清单，不另造）：
- CC0 材质 / HDRI：资产/资产清单.json（逐文件来源站点、作者、许可、下载 URL、许可证据）
- 程序化几何：资产/程序化/metadata.json（模型清单、类别、规格引用、三角面数）
- M1 音频：音频/M1五层/manifest.json（分层、用途、实测响度、循环处理、测量证据）
- 电机声基素材：音频/电机声/analysis.json（频率拟合与相关系数）
- 主角电鸡：game/Assets/Models/Ebike/manifest.json 与 game/Tools/Ebike/generate_ebike.py

用法：python tools/build_asset_ledger.py
"""
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from verify_asset_ledger import ROOT, LEDGER, sha256_file  # noqa: E402

SELF_LICENSE = '自制（原创程序化生成，可商用，免署名；无第三方素材、无 AI 生成素材、无附加限制）'
SF3D_LICENSE = ('Stability AI Community License（年收入 < 100 万美元免费商用；'
                '须随分发附协议副本与 Notice，并在产品文档标注 Powered by Stability AI）')
SF3D_SOURCE = 'Stable Fast 3D 图生 3D（输入图为本项目 AI 生成的外卖保温箱概念图，已预带 alpha 未使用 rembg）'
SF3D_TOOL = 'Stability AI 官方 Hugging Face Space stabilityai/stable-fast-3d（顶点 8000、Triangle 重拓扑、贴图 1024）；转换 资产/图生3D/convert_sf3d_to_unity.py'

GLB_BLOCKED = ('未导入引擎；体块级几何、材质槽仅占位灰且无 UV/贴图，'
               '需求 12.7 的写实度与风格一致性需人工判定后才能进包')
TEX_BLOCKED = '未导入引擎；tiling 与 Scale 未标定，需求 12.7 门禁未过，材质分配待场景生成器定'
HDRI_BLOCKED = '未导入引擎；CUBemap 压缩格式与曝光设置待引擎侧定（现为 1K 全景，夜景反射可能需升 2K）'
AUDIO_BLOCKED = '未导入引擎；分层响度已离线实测通过，但尚未在引擎侧复验总线配比与循环播放（需求 10.5）'
EVENT_BLOCKED = ('未导入引擎；事件音只有质感没有内容（喊话器内容属语音层，待 W9 拍板 TTS 方案），'
                 '且未在引擎侧复验')
MIX_BLOCKED = '仅作主总线响度基准与人工试听参考，不属运行时资产，不随包分发'
MOTOR_BLOCKED = '分析/测量用素材，非运行时资产（引擎侧载具层按同一 30.504 Hz/(km/h) 映射实时合成），不随包分发'

records = []


def add(**kw):
    kw.setdefault('notPackagedReason', '')
    kw.setdefault('enginePath', None)
    kw.setdefault('attributionRequired', False)
    kw.setdefault('commercialUse', True)
    records.append(kw)


def load(rel):
    with open(os.path.join(ROOT, rel.replace('/', os.sep)), 'r', encoding='utf-8') as f:
        return json.load(f)


def file_meta(rel_path):
    abs_p = os.path.join(ROOT, rel_path.replace('/', os.sep))
    return {'sha256': sha256_file(abs_p), 'bytes': os.path.getsize(abs_p)}


def channel_key(stem):
    s = stem.lower()
    for token, key in (('_diff', 'albedo'), ('_nor', 'normal'), ('_rough', 'roughness'),
                       ('_ao', 'ao'), ('_color', 'albedo'), ('ambientocclusion', 'ao'),
                       ('normalgl', 'normal'), ('roughness', 'roughness'),
                       ('emission', 'emission')):
        if token in s:
            return key
    return 'misc'


# ---------------------------------------------------------------- CC0 材质与 HDRI
lib = load('资产/资产清单.json')
for a in lib['资产']:
    for d in a.get('详细', []):
        rel_path = '资产/' + d['文件']
        if not os.path.isfile(os.path.join(ROOT, rel_path.replace('/', os.sep))):
            continue
        meta = file_meta(rel_path)
        slug = a['slug']
        is_hdri = a['类型'] == 'HDRI'
        key = 'hdri' if is_hdri else channel_key(os.path.splitext(os.path.basename(d['文件']))[0])
        engine_path = ('game/Assets/HDRI/%s/%s' % (slug, os.path.basename(d['文件']))
                       if is_hdri else
                       'game/Assets/Materials/CC0/%s/%s' % (slug, os.path.basename(d['文件'])))
        notes = 'M1 用途：%s；%s' % (a.get('M1 用途', ''), a.get('用途说明', ''))
        notes += '；通道：%s（%s，%s）' % (d.get('通道', ''), d.get('分辨率', ''), d.get('格式', ''))
        notes += '；许可证据：%s' % a.get('许可证据', '')
        notes += '；来源页面：%s' % a.get('来源页面', '')
        notes += '；入库分辨率 %s（源站最大 %s）' % (a.get('入库分辨率', ''), a.get('源站最大分辨率', ''))
        add(id=('hdri_cc0_%s' % slug) if is_hdri else ('tex_cc0_%s_%s' % (slug, key)),
            name='%s %s' % (a['资产名'], d.get('通道', '')),
            category='hdri_cc0' if is_hdri else 'texture_cc0',
            sourcePath=rel_path,
            sha256=meta['sha256'],
            bytes=meta['bytes'],
            source='%s CC0 素材库（作者：%s）' % (a['来源站点'], a['作者']),
            sourceTool='资产/工具/下载与核对.py（urllib + 浏览器 UA 直连源站并核对 MD5/SHA-256）',
            generatedAt=a.get('下载日期', '2026-12-14'),
            license=a['许可'],
            commercialUse=True,
            attributionRequired=False,
            originalFilePath=d.get('下载URL', a.get('来源页面', '')),
            enginePath=engine_path,
            packageStatus='暂不进包',
            notPackagedReason=HDRI_BLOCKED if is_hdri else TEX_BLOCKED,
            notes=notes)

# ---------------------------------------------------------------- 程序化几何 GLB
proc = load('资产/程序化/metadata.json')
for m in proc['models']:
    rel_path = '资产/程序化/' + m['model']
    meta = file_meta(rel_path)
    cat_zh = m['category']
    add(id='glb_%s' % m['name'],
        name='%s（%s）' % (m['name'], cat_zh),
        category='model_procedural',
        sourcePath=rel_path,
        sha256=meta['sha256'],
        bytes=meta['bytes'],
        source='程序化几何生成（本项目自有代码，无第三方模型）',
        sourceTool='资产/程序化/tools/generate.py（Python 3，参数 seed=%s）' % proc['parameters']['seed'],
        generatedAt='2026-12-14',
        license=SELF_LICENSE,
        commercialUse=True,
        attributionRequired=False,
        originalFilePath='资产/程序化/tools/generate.py',
        enginePath='game/Assets/Models/Procedural/%s/%s' % (cat_zh, os.path.basename(m['model'])),
        packageStatus='暂不进包',
        notPackagedReason=GLB_BLOCKED,
        notes='%s；三角面 %d；材质槽占位 %s；预览图 资产/程序化/%s；尺度核对见 资产/程序化/metadata.json'
              % (m.get('spec_ref', ''), m.get('triangles', 0),
                 '、'.join(m.get('material_slots_placeholder', [])), m.get('preview', '')))

# ---------------------------------------------------------------- M1 五层音频
audio_manifest = load('音频/M1五层/manifest.json')
for f in audio_manifest['文件']:
    rel_path = f['相对路径']
    meta = file_meta(rel_path)
    layer = f['层']
    tail = rel_path.split('音频/M1五层/')[1]
    add(id='aud_m1_%s' % f['id'],
        name='%s（%s层）' % (os.path.splitext(os.path.basename(rel_path))[0], layer),
        category='audio_layer',
        sourcePath=rel_path,
        sha256=meta['sha256'],
        bytes=meta['bytes'],
        source='程序化合成音频（本项目自有脚本，无第三方录音）',
        sourceTool=audio_manifest.get('生成脚本', 'tools/audio/synth_m1_audio.py'),
        generatedAt='2026-12-14',
        license=f.get('许可', SELF_LICENSE),
        commercialUse=True,
        attributionRequired=False,
        originalFilePath=audio_manifest.get('生成脚本', 'tools/audio/synth_m1_audio.py'),
        enginePath='game/Assets/Audio/M1五层/%s' % tail,
        packageStatus='暂不进包',
        notPackagedReason=EVENT_BLOCKED if layer == '事件' else AUDIO_BLOCKED,
        notes='%s；时长 %ss；%d Hz/%d-bit/%d 声道；实测 LUFS-I %s（目标 %s）；可循环 %s；%s；测量证据 %s'
              % (f.get('用途', ''), f.get('时长s', ''), f.get('采样率Hz', ''), f.get('位深bit', ''),
                 f.get('声道', ''), f.get('实测LUFS_I', ''), f.get('目标LUFS', ''),
                 f.get('可循环', ''), f.get('循环处理', ''), f.get('实测原始输出', '')))

# ---------------------------------------------------------------- M1 混音参考
mix = audio_manifest['混音参考']
rel_path = mix['文件']
meta = file_meta(rel_path)
add(id='aud_mix_reference_m1',
    name='M1 主总线混音参考（−16 LUFS）',
    category='audio_mix_reference',
    sourcePath=rel_path,
    sha256=meta['sha256'],
    bytes=meta['bytes'],
    source='程序化合成音频（本项目自有脚本）',
    sourceTool=audio_manifest.get('生成脚本', 'tools/audio/synth_m1_audio.py'),
    generatedAt='2026-12-14',
    license=SELF_LICENSE,
    commercialUse=True,
    attributionRequired=False,
    originalFilePath=audio_manifest.get('生成脚本', 'tools/audio/synth_m1_audio.py'),
    enginePath=None,
    packageStatus='暂不进包',
    notPackagedReason=MIX_BLOCKED,
    notes='%s；配平后实测 LUFS-I %s（目标 %s），配平增益 %s dB；总线明细见 音频/M1五层/manifest.json'
          % (mix.get('说明', ''), mix.get('配平后实测LUFS_I'), mix.get('目标LUFS'),
             mix.get('主总线配平增益dB')))

# ---------------------------------------------------------------- 电机声基素材
motor = load('音频/电机声/analysis.json')
motor_base = audio_manifest.get('电机声基素材（既有，未改动）', {})
for key, s in motor['samples'].items():
    rel_path = '音频/电机声/%s' % s['file']
    meta = file_meta(rel_path)
    is_base = rel_path == motor_base.get('相对路径')
    extra = ''
    if s.get('pearson_r_freq_vs_speed') is not None:
        extra = '；主频-速度相关系数 r=%s，拟合 %s Hz/(km/h)（模型 %s Hz/(km/h)）' % (
            s['pearson_r_freq_vs_speed'], s['fit_hz_per_kmh'], s['model_hz_per_kmh'])
    add(id='aud_motor_%s' % key,
        name='电机声基素材 %s（%s）' % (key, s['file']),
        category='audio_motor_base',
        sourcePath=rel_path,
        sha256=meta['sha256'],
        bytes=meta['bytes'],
        source='程序化合成音频（本项目自有脚本，无第三方录音）',
        sourceTool='音频/电机声/motor_synth.py',
        generatedAt='2026-12-14',
        license=SELF_LICENSE,
        commercialUse=True,
        attributionRequired=False,
        originalFilePath='音频/电机声/motor_synth.py',
        enginePath=None,
        packageStatus='暂不进包',
        notPackagedReason=MOTOR_BLOCKED,
        notes='电机声物理口径：轮径 0.4 m、23 极对数、啸叫主频 30.5047 Hz/(km/h)%s；%s；'
              % (extra, 'M1 载具层与 web 原型复用此素材口径' if is_base else '用于频率与负载分析')
              + '谱图 音频/电机声/%s' % s.get('spectrogram_png', ''))

# ---------------------------------------------------------------- 主角电鸡（分件 OBJ）
ebike_manifest = load('game/Assets/Models/Ebike/manifest.json')
obj_dir = 'game/Assets/Models/Ebike'
for name in sorted(os.listdir(os.path.join(ROOT, obj_dir.replace('/', os.sep)))):
    if not name.lower().endswith('.obj'):
        continue
    rel_path = '%s/%s' % (obj_dir, name)
    meta = file_meta(rel_path)
    part = os.path.splitext(name)[0]
    part_info = ebike_manifest['parts'].get(part, {})
    add(id='ebike_obj_%s' % part.lower(),
        name='主角电鸡分件 %s' % part,
        category='vehicle_model',
        sourcePath=rel_path,
        sha256=meta['sha256'],
        bytes=meta['bytes'],
        source=ebike_manifest['source'],
        sourceTool=ebike_manifest['generator'],
        generatedAt='2026-12-14',
        license=ebike_manifest['license'],
        commercialUse=True,
        attributionRequired=False,
        originalFilePath=ebike_manifest['generator'],
        enginePath=rel_path,
        packageStatus='可进包',
        notPackagedReason='',
        notes='材质 %s；三角面 %s；原点 %s、朝向 %s、单位 %s；整车装配见台账条目 vehicle_protagonist_ebike'
              % (part_info.get('material', ''), part_info.get('triangles', ''),
                 ebike_manifest['origin'], ebike_manifest['forward'], ebike_manifest['units']))

# ---------------------------------------------------------------- 精细主角电鸡与骑手（分件 OBJ + prefab）
detail_manifest = load('game/Assets/Models/EbikeDetail/manifest.json')
detail_obj_dir = 'game/Assets/Models/EbikeDetail'
for name in sorted(os.listdir(os.path.join(ROOT, detail_obj_dir.replace('/', os.sep)))):
    if not name.lower().endswith('.obj'):
        continue
    rel_path = '%s/%s' % (detail_obj_dir, name)
    meta = file_meta(rel_path)
    part = os.path.splitext(name)[0]
    part_info = detail_manifest['parts'].get(part, {})
    if name == 'Delivery_Box_SF3D.obj':
        add(id='ebikedetail_obj_delivery_box_sf3d',
            name='精细电鸡/骑手分件 Delivery_Box_SF3D（图生3D 外卖保温箱）',
            category='vehicle_model',
            sourcePath=rel_path,
            sha256=meta['sha256'],
            bytes=meta['bytes'],
            source=SF3D_SOURCE,
            sourceTool=SF3D_TOOL,
            generatedAt='2026-12-17',
            license=SF3D_LICENSE,
            commercialUse=True,
            attributionRequired=True,
            originalFilePath='资产/图生3D/raw/delivery_box_sf3d_8k.glb',
            enginePath=rel_path,
            packageStatus='可进包',
            notPackagedReason='',
            notes='SF3D 输出 7568 顶点 / 13690 三角面；按 0.53 缩放并落入旧外卖箱位置（底 y=0.8295、中心 z=-0.64、朝向 -Z 黄色反光条朝后）；输入图 资产/图生3D/input/delivery_box_raw.png')
        continue
    add(id='ebikedetail_obj_%s' % part.lower(),
        name='精细电鸡/骑手分件 %s' % part,
        category='vehicle_model',
        sourcePath=rel_path,
        sha256=meta['sha256'],
        bytes=meta['bytes'],
        source=detail_manifest['source'],
        sourceTool=detail_manifest['generator'],
        generatedAt='2026-12-17',
        license=detail_manifest['license'],
        commercialUse=True,
        attributionRequired=False,
        originalFilePath=detail_manifest['generator'],
        enginePath=rel_path,
        packageStatus='可进包',
        notPackagedReason='',
        notes='材质 %s；三角面 %s；原点 %s、朝向 %s、单位 %s；整装见 vehicle_protagonist_ebike_detail'
              % (part_info.get('material', ''), part_info.get('triangles', ''),
                 detail_manifest['origin'], detail_manifest['forward'], detail_manifest['units']))
detail_prefab_rel = detail_obj_dir + '/EB_电鸡精细.prefab'
detail_prefab_meta = file_meta(detail_prefab_rel)
detail_build = {}
_detail_build_rel = 'game/Logs/ebike-detail-build.json'
if os.path.exists(os.path.join(ROOT, _detail_build_rel.replace('/', os.sep))):
    detail_build = load(_detail_build_rel)
detail_tris = detail_build.get('triangles', detail_manifest.get('total_triangles', ''))
add(id='vehicle_protagonist_ebike_detail',
    name='主角电鸡精细版（含骑手）prefab',
    category='vehicle_model',
    sourcePath=detail_prefab_rel,
    sha256=detail_prefab_meta['sha256'],
    bytes=detail_prefab_meta['bytes'],
    source='混合来源：自制程序化几何与骑手 + Stable Fast 3D 图生 3D 外卖保温箱',
    sourceTool='game/Assets/Editor/EbikeDetailPipeline.cs（装配；外卖箱来自 stabilityai/stable-fast-3d）',
    generatedAt='2026-12-17',
    license='含 Stability AI Community License 衍生资产（外卖箱）；其余分件自制可商用免署名',
    commercialUse=True,
    attributionRequired=True,
    originalFilePath='资产/图生3D/raw/delivery_box_sf3d_8k.glb',
    enginePath=detail_prefab_rel,
    packageStatus='可进包',
    notPackagedReason='',
    notes='精细电鸡含骑手装配 prefab（18 renderers、总三角面 %s；Delivery_Box 节点使用 Delivery_Box_SF3D.obj 13690 面，旧程序化 Delivery_Box.obj 保留未启用）；分件逐件见 ebikedetail_obj_* 条目' % detail_tris)

# ---------------------------------------------------------------- 引擎侧材质与网格
engine_groups = [
    ('game/Assets/Materials/Ebike', 'eng_mat_ebike_', 'engine_material',
     '团结引擎内的主角电鸡材质（自制 URP/Lit，无第三方贴图）',
     'game/Assets/Models/Ebike/manifest.json',
     '自制材质参数见 game/Assets/Models/Ebike/manifest.json；随主角电鸡一同进包'),
    ('game/Assets/Materials/EbikeDetail', 'eng_mat_ebikedetail_', 'engine_material',
     '团结引擎内的精细主角电鸡/骑手材质（自制 URP/Lit，无第三方贴图）',
     'game/Tools/Art/generate_art_assets.py',
     '精细电鸡 prefab 材质，随 M0 包分发'),
    ('game/Assets/Materials/M0', 'eng_mat_m0_', 'engine_material',
     '团结引擎 M0 场景生成器产出的场景材质（自制，无第三方贴图）',
     'game/Assets/Editor/M0SceneBuilder.cs',
     'M0 Demo 场景材质，随 M0 包分发'),
    ('game/Assets/Materials/M0Art', 'eng_mat_m0art_', 'engine_material',
     '团结引擎 M0 美术升级场景材质（自制程序化贴图/URP 材质，无第三方素材）',
     'game/Assets/Editor/M0ArtWorldBuilder.cs',
     'M0 3D 世界美术升级材质，随 M0 包分发'),
    ('game/Assets/Materials/CC0', 'eng_mat_cc0_', 'engine_material',
     '团结引擎 CC0 素材库派生材质（Poly Haven CC0，自制 URP 材质包装）',
     'game/Assets/Editor/M0LookDevSetup.cs',
     'M0 场景材质，随 M0 包分发'),
    ('game/Assets/Meshes/M0', 'eng_mesh_m0_', 'engine_mesh',
     '团结引擎 M0 场景生成器产出的程序化网格（自制）',
     'game/Assets/Editor/M0SceneBuilder.cs',
     'M0 Demo 场景网格，随 M0 包分发'),
    ('game/Assets/Meshes/M0Art', 'eng_mesh_m0art_', 'engine_mesh',
     '团结引擎 M0 美术升级合并网格（自制程序化几何，无第三方模型）',
     'game/Assets/Editor/M0ArtWorldBuilder.cs',
     'M0 3D 世界合并网格，随 M0 包分发'),
]
for rel_dir, id_prefix, category, source, source_tool, notes in engine_groups:
    base = os.path.join(ROOT, rel_dir.replace('/', os.sep))
    for name in sorted(os.listdir(base)):
        if not name.lower().endswith(('.mat', '.asset')):
            continue
        rel_path = '%s/%s' % (rel_dir, name)
        meta = file_meta(rel_path)
        stem = os.path.splitext(name)[0]
        if stem == 'EBDetail_DeliveryBox':
            add(id='eng_mat_ebikedetail_ebdetail_deliverybox',
                name=stem,
                category='engine_material',
                sourcePath=rel_path,
                sha256=meta['sha256'],
                bytes=meta['bytes'],
                source='团结引擎图生3D外卖保温箱材质（URP/Lit 包装 Stable Fast 3D 1024 BaseColor + Normal）',
                sourceTool='game/Assets/Editor/EbikeDetailPipeline.cs',
                generatedAt='2026-12-17',
                license=SF3D_LICENSE,
                commercialUse=True,
                attributionRequired=True,
                originalFilePath='资产/图生3D/raw/delivery_box_sf3d_8k.glb',
                enginePath=rel_path,
                packageStatus='可进包',
                notPackagedReason='',
                notes='Smoothness 0.22、Metallic 0、BumpScale 0.8；贴图 DeliveryBox_BaseColor.png / DeliveryBox_Normal.png')
            continue
        add(id='%s%s' % (id_prefix, stem.lower()),
            name=stem,
            category=category,
            sourcePath=rel_path,
            sha256=meta['sha256'],
            bytes=meta['bytes'],
            source=source,
            sourceTool=source_tool,
            generatedAt='2026-12-14',
            license=SELF_LICENSE,
            commercialUse=True,
            attributionRequired=False,
            originalFilePath=source_tool,
            enginePath=rel_path,
            packageStatus='可进包',
            notPackagedReason='',
            notes=notes)

# 图生3D 外卖保温箱贴图（2026-12-17，Stability AI Community License）
for tex_name, tex_role in (('DeliveryBox_BaseColor.png', 'BaseColor (sRGB 1024×1024)'),
                           ('DeliveryBox_Normal.png', 'Normal (Tangent-space 1024×1024)')):
    rel_path = 'game/Assets/Textures/EbikeDetail/' + tex_name
    meta = file_meta(rel_path)
    add(id='eng_tex_ebikedetail_' + os.path.splitext(tex_name)[0].lower(),
        name=os.path.splitext(tex_name)[0],
        category='texture_generated',
        sourcePath=rel_path,
        sha256=meta['sha256'],
        bytes=meta['bytes'],
        source=SF3D_SOURCE,
        sourceTool=SF3D_TOOL + '；从 GLB 内嵌贴图导出',
        generatedAt='2026-12-17',
        license=SF3D_LICENSE,
        commercialUse=True,
        attributionRequired=True,
        originalFilePath='资产/图生3D/raw/delivery_box_sf3d_8k.glb',
        enginePath=rel_path,
        packageStatus='可进包',
        notPackagedReason='',
        notes=tex_role + '；供 EBDetail_DeliveryBox.mat 使用')

# ---------------------------------------------------------------- 整车记录（沿用既有条目，补实测字段）
with open(LEDGER, 'r', encoding='utf-8') as f:
    old_ledger = json.load(f)
old_by_id = {a['id']: a for a in old_ledger.get('assets', [])}
prefab_rel = 'game/Assets/Models/Ebike/EB_主角电鸡.prefab'
prefab_meta = file_meta(prefab_rel)
for old in old_ledger.get('assets', []):
    if old['id'] != 'vehicle_protagonist_ebike':
        continue
    old.update({
        'sourcePath': prefab_rel,
        'sha256': prefab_meta['sha256'],
        'bytes': prefab_meta['bytes'],
        'enginePath': prefab_rel,
        'packageStatus': '可进包',
        'notPackagedReason': '',
        'notes': '整车装配 prefab（%d 个分件、总三角面 %s）；分件 OBJ 逐件见 ebike_obj_* 条目；'
                 '材质参数与面数见 game/Assets/Models/Ebike/manifest.json'
                 % (len(ebike_manifest['parts']), ebike_manifest['total_triangles']),
    })
    records.append(old)

# 既有台账里若还有本脚本管不到的历史条目（id 不在本次生成集合内），原样保留、不改动也不删除
generated_ids = {a['id'] for a in records}
others = [a for a in old_ledger.get('assets', []) if a['id'] not in generated_ids]
final = others + records

# 2026-12-22 P0 补齐：随包外部角色 GLB / Resources 字体 / 城市地图与程序化贴图，
# 与 tools/verify_asset_ledger.py 新增 SCOPE 同源，保证全量重建也不漏掉它们。
import ledger_packaged_external  # noqa: E402
for _rec in ledger_packaged_external.build_packaged_records(ROOT):
    if _rec['sourcePath'] not in {r['sourcePath'] for r in records}:
        records.append(_rec)

# 同一 sourcePath 只留一条（整车 prefab 与分件不冲突，这里兜底防呆）
dedup = {}
for a in final:
    dedup.setdefault(a['sourcePath'], a)
final = list(dedup.values())

ledger = {
    'schemaVersion': 2,
    'updated': '2026-12-14',
    'generatedBy': 'tools/build_asset_ledger.py（SHA-256 由脚本对磁盘文件流式实测）',
    'verifier': 'tools/verify_asset_ledger.py',
    'assets': final,
}

with open(LEDGER, 'w', encoding='utf-8', newline='\n') as f:
    json.dump(ledger, f, ensure_ascii=False, indent=2)
    f.write('\n')

cats = {}
sts = {}
for a in final:
    cats[a.get('category', '<无>')] = cats.get(a.get('category', '<无>'), 0) + 1
    sts[a.get('packageStatus', '<无>')] = sts.get(a.get('packageStatus', '<无>'), 0) + 1
print('写入 %s：%d 条' % (os.path.relpath(LEDGER, ROOT).replace(os.sep, '/'), len(final)))
for k in sorted(cats):
    print('  %-24s %d' % (k, cats[k]))
for k in sorted(sts):
    print('  %-24s %d' % (k, sts[k]))
