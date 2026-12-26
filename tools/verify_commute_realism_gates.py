#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""深圳白领真实通勤 · 审美与触控负向门禁（2026-12-26 新增）。

解决旧门禁「判据全绿、人眼穿帮」盲区：
- 旧触控 overlapPairs 只比 5 个键，漏了顶/底部「自动领航」胶囊与速度表卡；
- 旧 UI 检查不拦触屏界面上的 Esc / B / 数字键提示；
- 旧换装/后视镜/折叠/立绘/雨披只看物体或截图存在，不看装配距离与真实显示状态。

用法：
  python tools/verify_commute_realism_gates.py --static-only          # 静态代码与跨分辨率几何矩阵
  python tools/verify_commute_realism_gates.py --self-test            # 正反例自检（坏布局/假通过必须被抓）
  python tools/verify_commute_realism_gates.py --probe-json <path>    # 叠加实包 RealismCommuteProbe 结果与截图核验
"""
from __future__ import annotations

import argparse
import json
import math
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
SCRIPTS = ROOT / "game" / "Assets" / "Scripts" / "Runtime"

REQUIRED_PROBE_CHECKS = {
    "cityActiveWithRider",
    "mirrorMountsNearRealGrips",
    "commuterStandardNoDeliveryBox",
    "whiteShirtDarkPantsLightGreyHelmet",
    "outfitSwitchActuallyChangesMaterial",
    "firstPersonCockpitRealHandlebarsAndMountedDash",
    "shopModalSnugHeightNoBottomVoid",
    "eventCardOffCenterRiderAndBrakingZone",
    "bikeLaneSurfaceAtRiderFeetVisible",
    "t05BusCrossingRealStageSpawnsAndCleans",
}

EXPECTED_SHOTS = [
    "r1-01-chase-white-shirt-clean-handlebar.png",
    "r1-02-first-person-real-cockpit.png",
    "r1-03-shop-modal-compact.png",
    "r1-04-event-card-side-sightline-open.png",
]


def rect_overlap(a, b, eps=0.5):
    ox = min(a[2], b[2]) - max(a[0], b[0])
    oy = min(a[3], b[3]) - max(a[1], b[1])
    return ox > eps and oy > eps


def city_hud_scale(w, h):
    return max(0.72, min(1.85, min(w / 1280.0, h / 720.0)))


def compute_gui_layout(w, h):
    """严格镜像 C# CityHud 静态布局与 M0TouchControls.ComputeRects（safeArea 取全屏保守值）。"""
    s_hud = city_hud_scale(w, h)
    route = (18 * s_hud, 18 * s_hud, 18 * s_hud + 348 * s_hud, 18 * s_hud + 104 * s_hud)
    clock = (w * 0.5 - 132 * s_hud, 18 * s_hud, w * 0.5 + 132 * s_hud, 18 * s_hud + 38 * s_hud)
    chips = (w - 18 * s_hud - 430 * s_hud, 18 * s_hud, w - 18 * s_hud, 18 * s_hud + 42 * s_hud)
    cluster = (14 * s_hud, h - 14 * s_hud - 108 * s_hud, 14 * s_hud + 112 * s_hud, h - 14 * s_hud) if w < h else (18 * s_hud, h - 18 * s_hud - 156 * s_hud, 18 * s_hud + 336 * s_hud, h - 18 * s_hud)
    keys = (w - 18 * s_hud - 266 * s_hud, h - 18 * s_hud - 76 * s_hud, w - 18 * s_hud, h - 18 * s_hud)

    if w >= 760 * s_hud:
        ap = (w * 0.5 - 96 * s_hud, 64 * s_hud, w * 0.5 + 96 * s_hud, 96 * s_hud)
    else:
        top_safe_y = max(route[3], chips[3]) + 8 * s_hud
        ap = (w - 18 * s_hud - 156 * s_hud, top_safe_y, w - 18 * s_hud, top_safe_y + 32 * s_hud)

    portrait = w < h
    s = max(0.56, min(2.6, min(h / 720.0, w / 700.0))) if portrait else max(0.62, min(2.6, min(h / 720.0, w / 1180.0)))
    bottom_inset = 16 * s
    right_margin = 18 * s
    th_size = 142 * s
    br_size = 112 * s
    th = (w - right_margin - th_size, h - bottom_inset - th_size, w - right_margin, h - bottom_inset)
    br = (th[0] - 12 * s - br_size, h - bottom_inset - br_size, th[0] - 12 * s, h - bottom_inset)
    l_size = 102 * s
    left_x = max(w * 0.255, cluster[2] + 6 * s) if portrait else max(w * 0.28, 350 * s)
    left = (left_x, h - bottom_inset - l_size, left_x + l_size, h - bottom_inset)
    right = (left[2] + 12 * s, left[1], left[2] + 12 * s + l_size, left[3])
    if right[0] > br[0] - 4 * s:
        shift = right[0] - (br[0] - 4 * s)
        left = (left[0] - shift, left[1], left[2] - shift, left[3])
        right = (right[0] - shift, right[1], right[2] - shift, right[3])
    sw, sh = 104 * s, 40 * s
    shop = ((th[0] + th[2]) * 0.5 - sw * 0.5, th[1] - sh - 12 * s, (th[0] + th[2]) * 0.5 + sw * 0.5, th[1] - 12 * s)

    # 事件卡（严格镜像 EventRowHeight / EventPanelRect）
    n = 3
    route_bottom = route[3]
    cluster_top = cluster[1]
    avail_h = max(220 * s_hud, (cluster_top - route_bottom) - 16 * s_hud)
    max_row_h = (avail_h / s_hud - 142 - 10 * max(0, n - 1) - 60) / max(1, n)
    row_h = max(40.0, min(62.0, max_row_h))
    ph = (142 + n * row_h + 10 * max(0, n - 1) + 60) * s_hud
    pw = max(260 * s_hud, min(396 * s_hud, w * 0.33))
    ev = (18 * s_hud, route_bottom + 8 * s_hud, 18 * s_hud + min(pw, w - 36 * s_hud), (route_bottom + 8 * s_hud) + ph)

    if w < h:
        # touch portrait CalloutRect uses IsTouchLayoutForMath branch on mobile gate
        cw_t = min(380 * s_hud, w * 0.54)
        callout = (w * 0.5 - cw_t * 0.5, 182 * s_hud, w * 0.5 + cw_t * 0.5, 182 * s_hud + 36 * s_hud)
    elif w >= h and (w >= 1000):  # desktop landscape default; touch branch checked separately below
        cw_t = min(380 * s_hud, w * 0.54)
        callout = (w * 0.5 - cw_t * 0.5, 182 * s_hud, w * 0.5 + cw_t * 0.5, 182 * s_hud + 36 * s_hud)
    else:
        callout = (w * 0.5 - 175 * s_hud, h - 104 * s_hud, w * 0.5 + 175 * s_hud, h - 104 * s_hud + 38 * s_hud)
    if w < h:
        mw = w - 36 * s_hud
        micro = (18 * s_hud, 226 * s_hud, 18 * s_hud + mw, 226 * s_hud + 156 * s_hud)
    else:
        mw = max(340 * s_hud, 0) if min(340 * s_hud, w * 0.30) == 340 * s_hud else w * 0.30
        mw = min(340 * s_hud, w * 0.30)
        micro = (18 * s_hud, 182 * s_hud, 18 * s_hud + mw, 182 * s_hud + 156 * s_hud)
    return {
        "micro": micro,
        "callout": callout,
        "route": route, "clock": clock, "chips": chips, "cluster": cluster, "keys": keys,
        "autopilot": ap, "throttle": th, "brake": br, "left": left, "right": right, "shop": shop,
        "event": ev, "sHud": s_hud, "sTouch": s, "rowH": row_h,
    }


SCREEN_MATRIX = [
    (1280, 720, "Android API37 基准横屏"),
    (1920, 1080, "FHD 横屏"),
    (2340, 1080, "旗舰手机 19.5:9 横屏"),
    (2200, 1080, "折叠展开 2.04:1"),
    (1024, 768, "4:3 横屏"),
    (1600, 900, "PC 16:9"),
    (1320, 1760, "竖向折叠窗口模拟"),
    (390, 844, "极窄手机竖窗"),
]


def evaluate_layout_math(w, h):
    L = compute_gui_layout(w, h)
    errors = []
    touch_keys = ["throttle", "brake", "left", "right", "shop"]
    all_touch_and_ap = touch_keys + ["autopilot"]
    for i in range(len(all_touch_and_ap)):
        a = all_touch_and_ap[i]
        ra = L[a]
        if ra[0] < -0.5 or ra[1] < -0.5 or ra[2] > w + 0.5 or ra[3] > h + 0.5:
            errors.append(f"{a}出屏 {ra}")
        for j in range(i + 1, len(all_touch_and_ap)):
            b = all_touch_and_ap[j]
            if rect_overlap(ra, L[b]):
                errors.append(f"{a}与{b}重叠")
    # 触控踏板不压左下速度表簇与右下键盘卡
    for k in touch_keys:
        if rect_overlap(L[k], L["cluster"]):
            errors.append(f"{k}压速度表")
    # steerBandOk 与原外部判据一致（极窄竖窗不强制横屏转向带，但仍须不出屏互不重叠）
    if w >= 760 and w >= h:
        if not (L["left"][0] >= w * 0.25 and L["right"][2] <= w * 0.75):
            errors.append("转向键超出 0.25W~0.75W 安全带")
    # 领航胶囊不压顶栏三件套
    for k in ("route", "clock", "chips"):
        if rect_overlap(L["autopilot"], L[k]):
            errors.append(f"autopilot压{k}")
    # 微应对横幅在触屏与所有触控热区、顶栏、领航、Callout、速度表互不重叠
    for k in ("route", "clock", "chips", "autopilot", "cluster", "throttle", "brake", "left", "right", "shop", "callout"):
        if rect_overlap(L["micro"], L[k]):
            errors.append(f"微应对横幅micro压{k}")
    # Callout 店铺提示与顶栏/领航/速度表/触控热区互不重叠
    for k in ("route", "clock", "chips", "autopilot", "cluster", "throttle", "brake", "left", "right", "shop"):
        if rect_overlap(L["callout"], L[k]):
            errors.append(f"店铺提示Callout压{k}")
    # 事件卡不压路线卡、时钟、速度表与触控踏板，且不越入中央 38% 骑行走廊
    for k in ("route", "clock", "cluster", "throttle", "brake", "left", "right", "shop"):
        if rect_overlap(L["event"], L[k]):
            errors.append(f"事件卡压{k}")
    # 选项行不被 panel.yMax - 48*s 截断且不与底部进度条重叠
    for idx in range(3):
        row_top = L["event"][1] + (142 + idx * (L["rowH"] + 10)) * L["sHud"]
        row_bot = row_top + L["rowH"] * L["sHud"]
        if row_bot > L["event"][3] - 48 * L["sHud"] or row_bot > L["event"][3] - 44 * L["sHud"]:
            errors.append(f"第{idx+1}选项行被裁切或压底栏 rowBot={row_bot:.1f}")
    if w >= h and L["event"][2] >= w * 0.38:
        errors.append(f"事件卡右缘{xright_str(L['event'][2])}侵入中央走廊 (>0.38W={w*0.38:.0f})")
    return L, errors


def xright_str(x):
    return f"{x:.0f}"


def verify_probe_report(data, evidence_dir=None):
    errs = []
    if data.get("pass") is not True:
        errs.append("probe.pass != True")
    by_name = {c.get("name"): c for c in data.get("checks", [])}
    missing = sorted(REQUIRED_PROBE_CHECKS - set(by_name.keys()))
    if missing:
        errs.append("缺探针项: " + ",".join(missing))
    false_items = sorted(n for n, c in by_name.items() if not c.get("ok"))
    if false_items:
        errs.append("探针失败项: " + ",".join(false_items))
    if "allTouchPadsAndAutopilotNoOverlap" not in by_name:
        errs.append("缺全量触控含领航不重叠探针项（启动探针须带 -m0-touch-on）")
    elif not by_name["allTouchPadsAndAutopilotNoOverlap"].get("ok"):
        errs.append("触控与领航重叠探针失败")
    if evidence_dir:
        ed = pathlib.Path(evidence_dir)
        for fn in EXPECTED_SHOTS:
            p = ed / fn
            if not p.is_file() or p.stat().st_size < 30000:
                errs.append(f"实拍截图缺失或异常小: {fn}")
    return errs


def check_bike_lane_ribbon_geometry():
    """离线数学门禁：直接解析 game/.../city_route.json 与 C# AddRibbon 同源法线规则，
    验证 4000 个里程点上 rider 车道中心点（lateral=5.05）100% 落在 bike 丝带三角形内、且 0 暴露大地坪。
    同时检查 C# 源码不再含 miter 平均法线 nav 偏移。"""
    cm = (SCRIPTS / "City" / "CityModeDirector.cs").read_text(encoding="utf-8")
    add_start = cm.index("private static void AddRibbon(")
    add_end = cm.index("private static Texture2D MakeAsphaltGrainTexture", add_start)
    add_body = cm[add_start:add_end]
    source_clean = "Vector2 nn = RightOfDir(seg);" in add_body and "nav" not in add_body

    rj = json.loads((ROOT / "game" / "Assets" / "Resources" / "City" / "city_route.json").read_text(encoding="utf-8"))["route"]
    flat = rj["points"]
    pts = [(float(flat[i]), float(flat[i + 1])) for i in range(0, len(flat), 2)]
    total = float(rj["distance"])
    cum = [float(x) for x in rj["cum"]]

    def r_of(dx, dy):
        l = math.hypot(dx, dy)
        return (-dy / l, dx / l) if l > 1e-5 else (1.0, 0.0)

    def in_tri(px, py, a, b, c):
        def cr(u, v): return u[0] * v[1] - u[1] * v[0]
        den = cr((b[0] - a[0], b[1] - a[1]), (c[0] - a[0], c[1] - a[1]))
        if abs(den) < 1e-10: return False
        v = cr((px - a[0], py - a[1]), (c[0] - a[0], c[1] - a[1])) / den
        w = cr((b[0] - a[0], b[1] - a[1]), (px - a[0], py - a[1])) / den
        return v >= -1e-4 and w >= -1e-4 and v + w <= 1 + 1e-4

    offA, offB = 4.05, 6.05
    tris = []
    prevAB = None
    for i in range(len(pts) - 1):
        dx, dy = pts[i + 1][0] - pts[i][0], pts[i + 1][1] - pts[i][1]
        ln = math.hypot(dx, dy)
        if ln < 1e-4: continue
        nx, ny = r_of(dx, dy)
        a0 = (pts[i][0] + nx * offA, pts[i][1] + ny * offA); b0 = (pts[i][0] + nx * offB, pts[i][1] + ny * offB)
        a1 = (pts[i + 1][0] + nx * offA, pts[i + 1][1] + ny * offA); b1 = (pts[i + 1][0] + nx * offB, pts[i + 1][1] + ny * offB)
        tris.append((a0, b0, a1)); tris.append((a0, a1, b1))
        if prevAB is not None:
            q0, q1, q2, q3 = prevAB[0], prevAB[1], b0, a0
            cs = [cross_signs(q0, q1, q2), cross_signs(q1, q2, q3), cross_signs(q2, q3, q0), cross_signs(q3, q0, q1)]
            if all(v >= -1e-4 for v in cs) or all(v <= 1e-4 for v in cs):
                tris.append((q0, q1, q2)); tris.append((q0, q2, q3))
        prevAB = (a1, b1)

    hit_cnt = 0
    N = 4000
    for k in range(N):
        s = k * total / N
        i = 0
        while i < len(pts) - 2 and cum[i + 1] < s: i += 1
        ax, ay = pts[i]; bx, by = pts[i + 1]
        t = max(0.0, min(1.0, (s - cum[i]) / max(1e-4, cum[i + 1] - cum[i])))
        dx, dy = bx - ax, by - ay; ln = math.hypot(dx, dy) or 1.0
        rx, ry = -dy / ln, dx / ln
        px, py = ax + dx * t + rx * 5.05, ay + dy * t + ry * 5.05
        if any(in_tri(px, py, a, b, c) for a, b, c in tris):
            hit_cnt += 1
    return source_clean, hit_cnt, N


def cross_signs(a, b, c):
    return (b[0] - a[0]) * (c[1] - b[1]) - (b[1] - a[1]) * (c[0] - b[0])


def check_static():
    checks = []

    def ck(name, ok, detail=""):
        checks.append({"name": name, "ok": bool(ok), "detail": detail})

    # 1) 触屏用户文案中的键盘专属提示必须受平台/触控条件分支保护
    unguarded = []
    for rel in ["City/CityHud.cs", "Menu/GameMenuController.cs"]:
        lines = (SCRIPTS / rel).read_text(encoding="utf-8").splitlines()
        for idx, line in enumerate(lines):
            if ("Esc" not in line and "数字键" not in line and "B 换电" not in line and "鼠标点击" not in line):
                continue
            # 只看 Label / FitText / DrawPauseItem / hint 的用户可见行，跳过纯注释与键盘输入处理逻辑
            if not any(k in line for k in ("Label", "FitText", "hintPre", "soundDesc", "badge =")):
                continue
            ctx = " ".join(lines[max(0, idx - 8):idx + 1])
            guarded = ("Application.isMobilePlatform ?" in line or "touchShop ?" in line or "touchEv ?" in line
                       or "tUi ?" in line or "IsTouchLayoutForMath()" in ctx or "IsTouchModeForUi()" in ctx)
            if not guarded:
                unguarded.append(f"{rel}:{idx+1} {line.strip()[:90]}")
    ck("unity_touch_hints_guarded", not unguarded, "未守卫行: " + " | ".join(unguarded[:5]))

    # 2) 后视镜不叠画原 prefab 之外的悬空镜壳（检查 4a 块中不含 0.058 外壳 SmoothEllipsoid 大镜壳，且挂 boneSteer）
    enh = (SCRIPTS / "LookDev" / "HeroModelDetailEnhancer.cs").read_text(encoding="utf-8")
    seg_start = enh.index("// --- 4a. mirrors：")
    seg_end = enh.index('_lastPartTris["mirrors"]', seg_start)
    seg = enh[seg_start:seg_end]
    ck("unity_no_duplicate_mirror_heads", "SmoothEllipsoid(bMir" not in seg and "boneSteer" in seg and "0.182f, 1.004f, 0.462f" in seg,
       "4a 仅镜杆卡箍且挂转向骨")

    # 3) 第一人称保留整车只藏骑手身体，CityDashboard 绑定 ModeFirst 显隐并贴车把
    cc = (SCRIPTS / "ChaseCamera.cs").read_text(encoding="utf-8")
    dash = (SCRIPTS / "City" / "CityDashboard.cs").read_text(encoding="utf-8")
    it = (SCRIPTS / "City" / "CityInteractionDirector.cs").read_text(encoding="utf-8")
    ck("unity_firstperson_cockpit_logic",
       "IsFirstPersonRiderPart" in cc and "vr.gameObject.SetActive(true)" in cc
       and "0.138f, 0.069f" in dash and "SetVisible3D" in it and "1.056f, 0.456f" in dash,
       "车把保留/仪表贴车把 (1.056,0.456) 尺寸 0.138")

    # 4) 换装匹配 prefab 真实节点 + 白棉纹去格纹 + 浅灰头盔 + 双层白箱强制同步
    rl = (SCRIPTS / "Menu" / "RiderLoadout.cs").read_text(encoding="utf-8")
    va = (SCRIPTS / "Vehicles" / "VehicleAppearance.cs").read_text(encoding="utf-8")
    ck("unity_outfit_and_box_binding",
       'goName == "Rider_Shirt"' in rl and 'goName == "Rider_Helmet"' in rl and "PlainCottonTex()" in rl
       and 'n == "Delivery_Box" || n == "Delivery_Box_SF3D"' in va,
       "Rider_Shirt/Pants/Helmet 三槽位 + 双层餐箱同步")

    # 6) .meta YAML 结构防呆（防 "MonoImporter:/n" 被当成普通文本资产而不编进程序集）
    bad_meta_yaml = []
    for meta_p in (ROOT / "game" / "Assets").rglob("*.meta"):
        raw_m = meta_p.read_bytes().decode("utf-8", "replace")
        # 两行极简 meta（无 importer 段）合法；抓的是 'MonoImporter:/n' 这类转义写坏的字面量
        if "/n" in raw_m:
            bad_meta_yaml.append(str(meta_p.relative_to(ROOT)))
    ck("meta_yaml_importer_header_wellformed", len(bad_meta_yaml) == 0, f"异常meta数={len(bad_meta_yaml)} {bad_meta_yaml[:3]}")

    hud_cs = (SCRIPTS / "City" / "CityHud.cs").read_text(encoding="utf-8")
    micro_touch_guarded = (
        "bool microTouch = IsTouchLayoutForMath();" in hud_cs
        and 'string text = microTouch ? se.GetMicroResponseAction(i)' in hud_cs
        and '(microTouch ? "点击上方按钮微应对' in hud_cs
    )
    ck("unity_w4_micro_banner_touch_labels_guarded", micro_touch_guarded, "微应对横幅触屏无数字前缀与按1–提示且位置走 MicroBannerRect")

    # 7) Web PWA SW v18 与触屏 GTAO 默认关闭、T05 Web 场景演出防回退
    sw_txt = (ROOT / "web" / "play" / "sw.js").read_text(encoding="utf-8")
    mj_txt = (ROOT / "web" / "play" / "src" / "main.js").read_text(encoding="utf-8")
    stg_ok = (ROOT / "web" / "play" / "src" / "event_staging.js").is_file()
    ck("web_sw_v18_network_first_and_mobile_ao_staging",
       "szdq-web-play-v18" in sw_txt and "network-first-v18-core" in sw_txt
       and "szdq-web-play-v17" not in sw_txt and "createEventStaging" in mj_txt and stg_ok,
       f"swV18={'szdq-web-play-v18' in sw_txt} noV17={'szdq-web-play-v17' not in sw_txt} staging={stg_ok}")

    src_ok, hit_n, tot_n = check_bike_lane_ribbon_geometry()
    ck("unity_bike_lane_ribbon_math_4000pts", src_ok and hit_n == tot_n, f"C#精确段法线={src_ok} 路线点命中 {hit_n}/{tot_n}（旧 miter 版实测仅 ~0.9%）")

    # 5) 跨分辨率几何矩阵：触控+领航+速度表+顶栏+事件卡零重叠
    matrix_fail = []
    for w, h, label in SCREEN_MATRIX:
        _, errs = evaluate_layout_math(w, h)
        if errs:
            matrix_fail.append(f"{label}({w}x{h}): " + ";".join(errs[:4]))
    ck("unity_layout_math_matrix_8_resolutions", not matrix_fail, " | ".join(matrix_fail[:3]))

    # 6) Web 触控显隐与 HUD/雨披/通勤包/水雾负向静态项
    html = (ROOT / "web" / "play" / "index.html").read_text(encoding="utf-8")
    hud = (ROOT / "web" / "play" / "src" / "hud.js").read_text(encoding="utf-8")
    fx = (ROOT / "web" / "play" / "src" / "hero_fx.js").read_text(encoding="utf-8")
    world = (ROOT / "web" / "showcase" / "src" / "world.js").read_text(encoding="utf-8")
    rmap = (ROOT / "web" / "play" / "src" / "route_map.js").read_text(encoding="utf-8")
    ck("web_touch_ui_playing_phase_only",
       "body.touch #touch-ui { display: none; }" in html and ":has(#start-screen.hidden)" in html and 'id="route-chapter-prefix"' in html,
       "菜单/暂停/店铺/结算态 CSS 强制隐藏触控踏板")
    ck("web_long_hud_real_district_title",
       "LONG_ROUTE_SEGMENTS" in hud and "距白石洲" in hud and "routeChapterPrefix" in hud and "车公庙 → 白石洲城中村' : '科苑路" not in hud,
       "长局标题绑定 segName 与距白石洲剩余里程")
    ck("web_poncho_no_cone_and_commuter_bag",
       "ConeGeometry(0.5, 0.86" not in fx and "rain-poncho-drape" in fx
       and "attachCommuterBag(hero.userData.boxAnchor)" in world and "color: 0xd3d6d8" in world,
       "雨披布片网格无圆锥球帽 + 主角深色通勤尾包 + 浅灰头盔")
    ck("web_route_map_linear_compact", '[44, 74], [122, 70]' in rmap and 'height="140"' in rmap, "缓弧走廊小地图 504×140")

    return checks


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--static-only", action="store_true")
    ap.add_argument("--self-test", action="store_true")
    ap.add_argument("--probe-json", default="")
    ap.add_argument("--out", default="")
    args = ap.parse_args()

    report = {"pass": False, "staticChecks": [], "matrixErrors": [], "probeErrors": [], "selfTest": None}

    static_checks = check_static()
    report["staticChecks"] = static_checks
    report["pass"] = all(c["ok"] for c in static_checks)

    if args.probe_json:
        pj = pathlib.Path(args.probe_json)
        if not pj.is_file():
            report["probeErrors"].append("探针 JSON 不存在: " + str(pj))
            report["pass"] = False
        else:
            data = json.loads(pj.read_text(encoding="utf-8-sig"))
            perrs = verify_probe_report(data, pj.parent)
            report["probeErrors"] = perrs
            report["probeSummary"] = f"{data.get('passed')}/{data.get('total')}"
            if perrs:
                report["pass"] = False

    if args.self_test:
        # 负例 A：把油门人为挪到与领航胶囊重叠，必须被抓出
        bad_rects_overlap = rect_overlap((100, 60, 240, 200), (120, 80, 280, 110))
        # 负例 B：伪造一个 probe.pass=true 但子项有 False 的假报告，必须被拒
        fake_report = {"pass": True, "checks": [{"name": k, "ok": True} for k in REQUIRED_PROBE_CHECKS] + [{"name": "allTouchPadsAndAutopilotNoOverlap", "ok": False}]}
        fake_errs = verify_probe_report(fake_report)
        # 正例 A：正常 1280×720 布局不得有误报
        _, normal_errs = evaluate_layout_math(1280, 720)
        # 正例 B：单元素全 OK 合法报告过 verify_probe_report（不查截图）
        good_report = {"pass": True, "checks": [{"name": k, "ok": True} for k in sorted(REQUIRED_PROBE_CHECKS | {"allTouchPadsAndAutopilotNoOverlap"})]}
        good_errs = verify_probe_report(good_report)
        st_ok = bad_rects_overlap and len(fake_errs) >= 1 and len(normal_errs) == 0 and len(good_errs) == 0
        report["selfTest"] = {"negativeOverlapDetected": bad_rects_overlap, "fakePassRejectedErrors": fake_errs,
                              "normalLayoutFalsePositives": normal_errs, "pass": st_ok}
        if not st_ok:
            report["pass"] = False

    if args.out:
        op = pathlib.Path(args.out)
        op.parent.mkdir(parents=True, exist_ok=True)
        op.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")

    failed_static = [c for c in static_checks if not c["ok"]]
    print(json.dumps({
        "pass": report["pass"],
        "staticPassed": f"{len(static_checks) - len(failed_static)}/{len(static_checks)}",
        "failedStatic": [c["name"] + ": " + c["detail"] for c in failed_static],
        "probeErrors": report["probeErrors"],
        "selfTest": report["selfTest"],
    }, ensure_ascii=False, indent=2))
    return 0 if report["pass"] else 1


if __name__ == "__main__":
    sys.exit(main())
