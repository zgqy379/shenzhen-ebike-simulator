#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Windows 端画质基线审计（离线只读，零依赖）。

读取团结工程 URP / Quality / Renderer / manifest / LookDev / 构建产物的关键字段，
对照需求文档 9.3 / 9.6 / 11.6 的高档口径给出 gap 标记，输出机器可读 JSON。

用法（仓库根目录）：
    python tools/win_graphics_audit.py
产物：
    验收/Windows/画质基线审计-20261217/win-graphics-audit.json
退出码：0 = 审计完成（gap 是结论不是失败）；2 = 关键文件缺失无法审计。
"""
import json
import os
import re
import sys
import datetime

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
GAME = os.path.join(ROOT, "game")
OUT_DIR = os.path.join(ROOT, "验收", "Windows", "画质基线审计-20261217")


def read_text(rel):
    p = os.path.join(GAME, rel)
    if not os.path.isfile(p):
        return None
    with open(p, "r", encoding="utf-8", errors="replace") as f:
        return f.read()


def field(text, key):
    """取 YAML 标量字段（首个匹配）。"""
    if text is None:
        return None
    m = re.search(r"^\s*" + re.escape(key) + r":\s*(.+)$", text, re.M)
    return m.group(1).strip() if m else None


def main():
    findings = []
    gaps = []

    def add(item, value, expect=None, note=""):
        ok = None if expect is None else (value == expect)
        findings.append({"item": item, "value": value, "expect": expect,
                         "match": ok, "note": note})
        if ok is False:
            gaps.append({"item": item, "value": value, "expect": expect, "note": note})

    urp = read_text("Assets/Settings/UniversalRP.asset")
    renderer = read_text("Assets/Settings/UniversalRenderer.asset")
    quality = read_text("ProjectSettings/QualitySettings.asset")
    graphics = read_text("ProjectSettings/GraphicsSettings.asset")
    manifest = read_text("Packages/manifest.json")
    if urp is None or renderer is None or quality is None:
        print("关键设置文件缺失，无法审计", file=sys.stderr)
        return 2

    # ---- Windows 生效档位管线解析（Standalone 默认档 → customRenderPipeline → renderer）----
    tier_guids = re.findall(r"customRenderPipeline: \{fileID: \d+, guid: ([0-9a-f]+)", quality)
    m_standalone = re.search(r"^\s*Standalone:\s*(\d+)", quality, re.M)
    standalone_tier = int(m_standalone.group(1)) if m_standalone else None
    add("quality.standaloneDefaultTier", standalone_tier, note="Windows 运行时默认质量档")

    settings_dir = os.path.join(GAME, "Assets", "Settings")
    guid_map = {}
    if os.path.isdir(settings_dir):
        for fn in os.listdir(settings_dir):
            if fn.endswith(".meta"):
                with open(os.path.join(settings_dir, fn), "r", encoding="utf-8", errors="replace") as f:
                    mm = re.search(r"^guid: ([0-9a-f]{32})", f.read(), re.M)
                if mm:
                    guid_map[mm.group(1)] = "Assets/Settings/" + fn[:-5]

    active_urp_rel = None
    active_renderer_rel = None
    if standalone_tier is not None and standalone_tier < len(tier_guids):
        active_urp_rel = guid_map.get(tier_guids[standalone_tier])
    if active_urp_rel:
        active_urp_text = read_text(active_urp_rel)
        mm = re.search(r"m_RendererDataList:\s*\n\s*- \{fileID: \d+, guid: ([0-9a-f]+)", active_urp_text or "")
        if mm:
            active_renderer_rel = guid_map.get(mm.group(1))
    add("windows.activeUrpAsset", active_urp_rel, note="Windows 生效档位的 URP 管线资产")
    add("windows.activeRendererAsset", active_renderer_rel, note="生效 renderer 资产")

    # 审计目标 = Windows 生效管线（未解析到时回退基础资产）
    urp_active = read_text(active_urp_rel) if active_urp_rel else urp
    renderer_active = read_text(active_renderer_rel) if active_renderer_rel else renderer
    urp_label = active_urp_rel or "Assets/Settings/UniversalRP.asset"

    # ---- URP 管线资产（需求 9.3 高档：级联阴影；9.6 高档：全后期）----
    add("urp.msaa", field(urp_active, "m_MSAA"), note="1=关 2=2x 4=4x 8=8x；高档建议≥2x 或后处理 AA（" + urp_label + "）")
    add("urp.renderScale", field(urp_active, "m_RenderScale"), note="渲染分辨率缩放（11.6 高档 1.0–1.5）")
    add("urp.hdrColorBufferPrecision", field(urp_active, "m_HDRColorBufferPrecision"), note="0=32bit 1=64bit")
    add("urp.mainLightShadows", field(urp_active, "m_MainLightShadowsSupported"))
    add("urp.mainLightShadowmapResolution", field(urp_active, "m_MainLightShadowmapResolution"))
    add("urp.shadowCascadeCount", field(urp_active, "m_ShadowCascadeCount"), expect="2",
        note="需求 9.3 主干道级联阴影（CSM 2–4 均可）；4 级+SSAO 法线预pass 时三角形超 11.6 高档 2.5M 预算，取 2 级")
    add("urp.softShadows", field(urp_active, "m_SoftShadowsSupported"), expect="1",
        note="软阴影（GTA6 对标：阴影柔和度）")
    add("urp.shadowDistance", field(urp_active, "m_ShadowDistance"), note="米；800m 路段需配合 CSM 距离")
    add("urp.colorGradingMode", field(urp_active, "m_ColorGradingMode"), expect="1",
        note="0=LDR 1=HDR；电影级调色（9.1/9.6）应 HDR")
    add("urp.colorGradingLutSize", field(urp_active, "m_ColorGradingLutSize"))
    add("urp.additionalLightShadows", field(urp_active, "m_AdditionalLightShadowsSupported"),
        note="需求 11.6 实时点光=0（烘焙/fake），此项保持 0 符合纪律")
    # 团结定制超分字段（存在性记录，供 W6 性能档调研）
    for k in ("DLSSPerfQualitySetting", "ArmNSSQualityMode", "tjsrQuality"):
        add("urp." + k, field(urp_active, k), note="团结引擎超分/画质字段，可用性待引擎侧核实")

    # ---- Renderer Features（9.6 高档 SSAO；玻璃模糊；湿地反射）----
    # YAML 两种形态：空/内联 `m_RendererFeatures: [...]`；非空时 Unity 写块状列表 `- {fileID: ...}`
    feat_block = ""
    mm = re.search(r"m_RendererFeatures:\s*\[(.*?)\]", renderer_active or "", re.S)
    if mm:
        feat_block = mm.group(1)
    else:
        mm = re.search(r"m_RendererFeatures:\s*\n((?:[ \t]*-.*(?:\n|$))+)", renderer_active or "")
        if mm:
            feat_block = mm.group(1)
    feat_refs = re.findall(r"fileID:\s*(-?\d+)", feat_block)
    add("renderer.features.count", len(feat_refs), note="0=未挂任何 RendererFeature（" + (active_renderer_rel or "基础 renderer") + "）")
    add("renderer.renderingMode", field(renderer_active, "m_RenderingMode"), note="0=Forward 1=Deferred")
    add("renderer.intermediateTextureMode", field(renderer_active, "m_IntermediateTextureMode"),
        note="1=Always；SSAO/后处理需要中间纹理")
    ssao = len(feat_refs) > 0 and "Downsample:" in (renderer_active or "")
    add("renderer.ssaoInAsset", ssao, expect=True, note="URP 内置 SSAO 挂到生效 renderer（9.6 高档需要；以 m_Settings.Downsample 设置块为证）")
    glass = "GlassBlur" in (renderer_active or "")
    add("renderer.glassBlurInAsset", glass, note="GlassBlurFeature 代码存在；是否常驻由运行时针决定")

    # ---- 质量档位（11.6 自动档位检测的基础）----
    tiers = re.findall(r"^\s*name:\s*(.+)$", quality, re.M)
    add("quality.tiers", tiers, note="六档质量；Windows 三档映射见规划文档")
    aa = re.findall(r"antiAliasing:\s*(\d+)", quality)
    add("quality.antiAliasingPerTier", aa, note="0=关；Very High=2 其余 0，档位间 AA 不一致")
    pl = re.findall(r"pixelLightCount:\s*(\d+)", quality)
    add("quality.pixelLightCountPerTier", pl, note="逐对象像素光上限；路灯店招走 fake light 不受此驱动")
    rrp = re.findall(r"realtimeReflectionProbes:\s*(\d+)", quality)
    add("quality.realtimeReflectionProbesPerTier", rrp, note="反射探针每帧实时重渲开关")
    if standalone_tier is not None and standalone_tier < len(rrp):
        add("quality.activeTierRealtimeReflectionProbes", rrp[standalone_tier],
            note="Windows 生效档反射探针实时重渲开关；实测关闭未降 dc（非主因），保持基线 1，dc 超标根因留 W3")

    # ---- TuanjieGI 与包 ----
    add("manifest.tuanjiegi", ("com.unity.modules.tuanjiegi" in (manifest or "")),
        note="TuanjieGI 模块已声明；其 GI 能力与 100 条 HDRP include 噪声待专项调研")
    add("graphics.enableTuanjieGI", field(graphics, "m_EnableTuanjieGI"))
    m = re.search(r'"com\.unity\.render-pipelines\.universal":\s*"([^"]+)"', manifest or "")
    add("manifest.urpVersion", m.group(1) if m else None)

    # ---- LookDev 层（showcase 迁移的既有落点）----
    lookdev_dir = os.path.join(GAME, "Assets", "Resources", "LookDev")
    lookdev_files = sorted(os.listdir(lookdev_dir)) if os.path.isdir(lookdev_dir) else []
    add("lookdev.resourceFiles", [f for f in lookdev_files if not f.endswith(".meta")],
        note="CinematicLook 运行时 + LookDev 资产（ACES/Bloom/青橙/暗角/颗粒）")
    add("lookdev.cinematicLookScript",
        os.path.isfile(os.path.join(GAME, "Assets", "Scripts", "Runtime", "LookDev", "CinematicLook.cs")))

    # ---- 场景与构建产物 ----
    scenes_dir = os.path.join(GAME, "Assets", "Scenes")
    scenes = sorted(f for f in os.listdir(scenes_dir) if f.endswith(".unity")) if os.path.isdir(scenes_dir) else []
    add("scenes", scenes)
    exe = os.path.join(GAME, "Build", "Windows", "ShenzhenEbikeSim.exe")
    if os.path.isfile(exe):
        st = os.stat(exe)
        add("build.windows.exeMB", round(st.st_size / 1048576, 2),
            note="mtime " + datetime.datetime.fromtimestamp(st.st_mtime).strftime("%Y-%m-%d %H:%M"))
    else:
        add("build.windows.exeMB", None, note="Windows 包不存在")

    result = {
        "ranAt": datetime.datetime.now().isoformat(timespec="seconds"),
        "scope": "Windows 端画质基线（离线只读审计，未启动引擎）",
        "requirementRefs": ["需求 9.3 光照与时段", "需求 9.6 后期处理清单", "需求 11.6 性能预算", "需求 1.3 八维度"],
        "findings": findings,
        "gaps": gaps,
        "gapCount": len(gaps),
        "notVerified": [
            "TuanjieGI 实际 GI 能力（需引擎侧调研与实跑）",
            "SSR/平面反射在 URP 14.2.0-t1 的可用实现路径（需探针）",
            "超分字段（DLSS/ArmNSS/tjsr）在团结 1.11.3 的实际可用性",
            "运行期 CinematicLook 实际挂载的 Volume 内容（需编辑器探针）",
            "真机/独显表现（本机 AMD 核显，只作参考）",
        ],
    }
    os.makedirs(OUT_DIR, exist_ok=True)
    out = os.path.join(OUT_DIR, "win-graphics-audit.json")
    with open(out, "w", encoding="utf-8", newline="\n") as f:
        json.dump(result, f, ensure_ascii=False, indent=2)
    print("审计完成：%d 项发现，%d 项与高档口径存在差距" % (len(findings), len(gaps)))
    for g in gaps:
        print("  GAP %s: 现值 %s / 期望 %s — %s" % (g["item"], g["value"], g["expect"], g["note"]))
    print("结果写入", out)
    return 0


if __name__ == "__main__":
    sys.exit(main())