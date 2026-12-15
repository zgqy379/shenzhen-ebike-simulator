"""M1 程序化场景几何生成器（道路套件 / 道具 / 建筑）。

一条命令可复跑并改参数：
    python 资产/程序化/tools/generate.py
    python 资产/程序化/tools/generate.py --set bike_lane_width=1.85 --set seed=7
    python 资产/程序化/tools/generate.py --params 资产/程序化/tools/params.json

输出（默认落在 资产/程序化/ 下）：
    models/<类别>/<名称>.glb      几何本体（glTF 2.0，1 单位 = 1 米，Y 向上）
    preview/<类别>/<名称>.png      正交预览图
    metadata.json                 参数 ↔ 产物对应关系 + 三角面数 + 包围盒 + 尺度核对

许可：全部几何由本脚本程序化生成，自制。
材质：只给占位灰（manifest 列出待替换的 CC0 材质槽），几何任务不引入外部贴图。
"""

import argparse
import json
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import geomlib as G  # noqa: E402

# ------------------------------------------------------------------ 默认参数

DEFAULTS = {
    # 通用
    "seed": 20261214,
    # S3 主干道横断面（单位 m）
    "lane_width": 3.5,           # 机动车道宽（双向六车道＝每向 3 条）
    "lanes_per_direction": 3,
    "median_width": 2.0,         # 中央分隔带
    "separator_width": 0.6,      # 硬隔离（护栏/花箱）占位宽
    "bike_lane_width": 1.9,      # 非机动车道净宽（需求口径 1.8–2.0）
    "curb_width": 0.2,
    "curb_height": 0.15,
    "sidewalk_width": 3.0,
    # 路面件
    "segment_length": 10.0,      # 沥青路面段/非机动车道段长度
    "guardrail_length": 3.0,     # 护栏单节长
    "planter_length": 1.2,
    "planter_width": 0.6,
    "planter_height": 0.5,
    "manhole_diameter": 0.7,
    "crosswalk_depth": 4.0,      # 斑马线进深（沿车行方向）
    "crosswalk_stripe": 0.45,
    "crosswalk_gap": 0.6,
    "stop_line_width": 0.4,
    "stop_line_length": 3.5,
    "lamp_height": 9.0,
    "sign_height": 2.4,
    # S3 段位（m），来自 M1 方案 §2.1
    "seg_straight": 300.0,
    "seg_intersection": 120.0,
    "seg_bridge": 200.0,
    "seg_exit": 180.0,
    # 建筑
    "tower_floors": 15,
    "tower_floor_height": 3.0,
    "tower_bay": 12.0,           # 写字楼标准开间（可横纵拼接）
    "handshake_floors": 6,
    "handshake_floor_height": 3.0,
    "handshake_front": 6.0,
    "handshake_depth": 8.0,
    "shop_bay": 4.0,             # 沿街商铺开间（可横向拼接）
    "shop_depth": 10.0,
    # 道具
    "bike_pile_count": 6,
}

# 材质占位（灰度为主，只为预览可读；真材质由 CC0 材质任务替换）
MATS = {
    "asphalt": {"color": [0.17, 0.17, 0.18]},
    "concrete": {"color": [0.55, 0.55, 0.54]},
    "paint_white": {"color": [0.86, 0.86, 0.84]},
    "paint_yellow": {"color": [0.80, 0.70, 0.16]},
    "paint_blue": {"color": [0.16, 0.34, 0.68]},
    "metal": {"color": [0.45, 0.46, 0.48]},
    "glass": {"color": [0.32, 0.40, 0.46]},
    "wall": {"color": [0.62, 0.60, 0.56]},
    "dark": {"color": [0.18, 0.18, 0.19]},
    "green": {"color": [0.24, 0.42, 0.22]},
}


def mat(name):
    return {name: MATS[name]}


# ------------------------------------------------------------------ 道路横断面

def cross_section(p):
    """返回 S3 主干道横断面偏移（X 轴，0 = 路中线）。"""
    half_lanes = p["lane_width"] * p["lanes_per_direction"]
    half_median = p["median_width"] / 2
    x = half_median
    seg = []
    seg.append(("median", half_median, x + half_median))
    x += half_lanes
    seg.append(("carriageway", x - half_lanes, x))
    x += p["separator_width"]
    seg.append(("separator", x - p["separator_width"], x))
    x += p["bike_lane_width"]
    seg.append(("bike_lane", x - p["bike_lane_width"], x))
    x += p["curb_width"]
    seg.append(("curb", x - p["curb_width"], x))
    x += p["sidewalk_width"]
    seg.append(("sidewalk", x - p["sidewalk_width"], x))
    return {
        "segments": seg,
        "half_width": x,
        "bike_lane_outer_x": x - p["sidewalk_width"] - p["curb_width"],
        "bike_lane_inner_x": x - p["sidewalk_width"] - p["curb_width"] - p["bike_lane_width"],
    }


# ------------------------------------------------------------------ 道路套件

def build_road_asphalt(p):
    m = G.Mesh("road_asphalt_tile")
    L, W = p["segment_length"], p["lane_width"]
    m.add_box(-W / 2, -0.02, 0, W / 2, 0, L, "asphalt")
    return m, mat("asphalt"), {"tile_length_m": L, "tile_width_m": W}


def build_road_bike_lane(p):
    """非机动车道面片：净宽即 bike_lane_width，尺度核对的关键件。"""
    m = G.Mesh("road_bike_lane")
    L, W = p["segment_length"], p["bike_lane_width"]
    m.add_box(-W / 2, -0.02, 0, W / 2, 0, L, "asphalt")
    # 两侧白色边线（各 0.1 m，不占净宽）
    for s in (-1, 1):
        m.add_box(s * (W / 2 - 0.05), 0, 0, s * (W / 2), 0.012, L, "paint_white")
    return m, mat("asphalt") | mat("paint_white"), {"clear_width_m": W, "tile_length_m": L}


def build_road_separator(p):
    """非机动车道与机动车道之间的硬隔离：基座 + 双横杆护栏。"""
    m = G.Mesh("road_separator")
    L = p["segment_length"]
    w = p["separator_width"]
    m.add_box(-w / 2, 0, 0, w / 2, 0.18, L, "concrete")
    for z in (0.0, L / 2, L):
        m.add_box(-0.06, 0.18, z - 0.06, 0.06, 1.05, z + 0.06, "metal")
    for y in (0.62, 0.98):
        m.add_box(-0.04, y - 0.035, 0, 0.04, y + 0.035, L, "metal")
    return m, mat("concrete") | mat("metal"), {
        "length_m": L, "base_width_m": w, "rail_top_height_m": 1.02,
    }


def build_road_curb(p):
    m = G.Mesh("road_curb")
    L, w, h = p["segment_length"], p["curb_width"], p["curb_height"]
    m.add_box(-w / 2, 0, 0, w / 2, h, L, "concrete")
    return m, mat("concrete"), {"length_m": L, "width_m": w, "height_m": h}


def build_road_guardrail(p):
    """独立护栏节：立柱 + 三横梁（波形梁简化）。"""
    m = G.Mesh("road_guardrail")
    L, h = p["guardrail_length"], 1.05
    for z in (0.08, L - 0.08):
        m.add_box(-0.05, 0, z - 0.05, 0.05, h, z + 0.05, "metal")
    for y in (0.35, 0.68, 0.98):
        m.add_box(-0.025, y - 0.045, 0, 0.025, y + 0.045, L, "metal")
    return m, mat("metal"), {"length_m": L, "height_m": h}


def build_road_planter(p):
    """花箱：分隔带绿化的替代方案之一。"""
    m = G.Mesh("road_planter")
    L, W, H = p["planter_length"], p["planter_width"], p["planter_height"]
    m.add_box(-W / 2, 0, 0, W / 2, H, L, "concrete")
    m.add_box(-W / 2 + 0.06, H - 0.08, 0.06, W / 2 - 0.06, H, L - 0.06, "dark")
    for i in range(3):
        z = L * (i + 0.5) / 3
        m.add_box(-W / 2 + 0.08, H, z - 0.12, W / 2 - 0.08, H + 0.35, z + 0.12, "green")
    return m, mat("concrete") | mat("dark") | mat("green"), {
        "length_m": L, "width_m": W, "height_m": H,
    }


def build_road_crosswalk(p):
    m = G.Mesh("road_crosswalk")
    depth = p["crosswalk_depth"]
    stripe, gap = p["crosswalk_stripe"], p["crosswalk_gap"]
    width = p["lane_width"] * p["lanes_per_direction"]
    n = max(1, int((width + gap) / (stripe + gap)))
    start = -width / 2
    for i in range(n):
        x0 = start + i * (stripe + gap)
        if x0 + stripe > width / 2:
            break
        m.add_box(x0, 0, 0, x0 + stripe, 0.012, depth, "paint_white")
    return m, mat("paint_white"), {
        "stripe_width_m": stripe, "stripe_gap_m": gap,
        "crossing_width_m": n * stripe + (n - 1) * gap, "depth_m": depth,
    }


def build_road_stop_line(p):
    m = G.Mesh("road_stop_line")
    m.add_box(0, 0, 0, p["stop_line_width"], 0.012, p["stop_line_length"], "paint_white")
    return m, mat("paint_white"), {
        "width_m": p["stop_line_width"], "length_m": p["stop_line_length"],
    }


def build_road_bike_symbol(p):
    """地面自行车标识：轮圈 + 车架简化剪影。"""
    m = G.Mesh("road_bike_symbol")
    t = 0.012
    for cx in (-0.42, 0.42):
        r = 0.30
        for i in range(12):
            a0 = 2 * math.pi * i / 12
            a1 = 2 * math.pi * (i + 1) / 12
            m.add_box(cx + r * math.cos(a0) - 0.05, 0, r * math.sin(a0) - 0.05,
                      cx + r * math.cos(a1) + 0.05, t, r * math.sin(a1) + 0.05, "paint_white")
    for x0, x1, z0, z1 in ((-0.35, 0.30, 0.02, 0.10), (-0.35, -0.05, 0.02, 0.42),
                           (-0.05, 0.35, 0.02, 0.40), (-0.10, 0.25, 0.02, 0.14)):
        m.add_box(x0, 0, z0, x1, t, z1, "paint_white")
    return m, mat("paint_white"), {"overall_length_m": 1.44, "overall_width_m": 0.72}


def build_road_arrow(p):
    """地面方向箭头。"""
    m = G.Mesh("road_arrow")
    t = 0.012
    m.add_box(-0.11, 0, 0, 0.11, t, 2.2, "paint_white")
    profile = [(-0.42, 2.2), (0.42, 2.2), (0.0, 3.0)]
    m.add_prism(profile, 0, t, "paint_white")
    return m, mat("paint_white"), {"overall_length_m": 3.0, "shaft_width_m": 0.22}


def build_road_blue_sign(p):
    """蓝色指路牌（无文字，贴图由材质任务负责）。"""
    m = G.Mesh("road_blue_sign")
    h = p["sign_height"]
    m.add_cylinder(0, 0, 0, 0.05, h, "metal", seg=10)
    m.add_box(-0.45, h - 0.2, -0.03, 0.45, h + 0.4, 0.03, "paint_blue")
    return m, mat("metal") | mat("paint_blue"), {
        "pole_height_m": h, "panel_w_m": 0.9, "panel_h_m": 0.6,
    }


def build_road_manhole(p):
    m = G.Mesh("road_manhole")
    d = p["manhole_diameter"]
    m.add_cylinder(0, 0, 0, d / 2, 0.025, "metal", seg=20)
    return m, mat("metal"), {"diameter_m": d}


def build_road_intersection(p):
    """信号十字路口：路口面 + 四向停止线 + 四向斑马线 + 信号灯杆。"""
    m = G.Mesh("road_intersection")
    half = p["lane_width"] * p["lanes_per_direction"]
    m.add_box(-half, -0.02, -half, half, 0, half, "asphalt")
    stripe = p["crosswalk_stripe"]
    gap = p["crosswalk_gap"]
    depth = p["crosswalk_depth"]
    for sign in (-1, 1):
        # 斑马线（沿 X 方向铺在路口南北两侧）
        for i in range(int((half * 2 + gap) / (stripe + gap))):
            x0 = -half + i * (stripe + gap)
            if x0 + stripe > half:
                break
            m.add_box(x0, 0, sign * half, x0 + stripe, 0.012, sign * (half + depth), "paint_white")
        # 停止线
        m.add_box(-half, 0, sign * (half + depth + 0.4), p["stop_line_width"], 0.012,
                  sign * (half + depth + 0.4 + p["stop_line_length"]), "paint_white")
    # 四角信号灯
    for sx in (-1, 1):
        for sz in (-1, 1):
            cx, cz = sx * (half + 1.2), sz * (half + 1.2)
            m.add_cylinder(cx, 0, cz, 0.09, 5.2, "metal", seg=8)
            m.add_box(cx - 0.16, 4.6, cz - 0.14, cx + 0.16, 5.35, cz + 0.14, "dark")
    return m, mat("asphalt") | mat("paint_white") | mat("metal") | mat("dark"), {
        "junction_size_m": half * 2, "crosswalk_depth_m": depth,
        "signal_pole_height_m": 5.2,
    }


def build_road_bridge(p):
    """跨线桥体块：桥面板 + 两侧防撞墙 + 桥墩 + 桥面标线。"""
    m = G.Mesh("road_bridge")
    span, width = 42.0, 13.0
    deck_y = 5.4
    m.add_box(-width / 2, deck_y, 0, width / 2, deck_y + 0.8, span, "concrete")
    for s in (-1, 1):
        m.add_box(s * (width / 2 - 0.35), deck_y + 0.8, 0, s * (width / 2), deck_y + 1.25, span, "concrete")
    for z in (4.0, span / 2, span - 4.0):
        m.add_box(-1.6, 0, z - 1.6, 1.6, deck_y, z + 1.6, "concrete")
    for z in range(2, int(span) - 2, 6):
        m.add_box(-0.08, deck_y + 0.8, z, 0.08, deck_y + 0.812, z + 3.0, "paint_white")
    return m, mat("concrete") | mat("paint_white"), {
        "span_m": span, "deck_width_m": width,
        "clearance_under_m": deck_y, "deck_top_m": deck_y + 0.8,
    }


ROAD_BUILDERS = [
    ("road_asphalt_tile", "道路套件", build_road_asphalt, "M1 方案 §4.2 道路套件·沥青路面"),
    ("road_bike_lane", "道路套件", build_road_bike_lane, "M1 方案 §2.1/§4.2·非机动车道（1.8–2.0 m）"),
    ("road_separator", "道路套件", build_road_separator, "M1 方案 §4.2·非机动车道硬隔离"),
    ("road_curb", "道路套件", build_road_curb, "M1 方案 §4.2·路缘"),
    ("road_guardrail", "道路套件", build_road_guardrail, "M1 方案 §4.2·护栏"),
    ("road_planter", "道路套件", build_road_planter, "M1 方案 §4.2·花箱"),
    ("road_crosswalk", "道路套件", build_road_crosswalk, "M1 方案 §4.2·斑马线"),
    ("road_stop_line", "道路套件", build_road_stop_line, "M1 方案 §4.2·停止线"),
    ("road_bike_symbol", "道路套件", build_road_bike_symbol, "M1 方案 §4.2·地面自行车标识"),
    ("road_arrow", "道路套件", build_road_arrow, "M1 方案 §4.2·方向箭头"),
    ("road_blue_sign", "道路套件", build_road_blue_sign, "M1 方案 §4.2·蓝色标牌"),
    ("road_manhole", "道路套件", build_road_manhole, "M1 方案 §4.2·井盖"),
    ("road_intersection", "道路套件", build_road_intersection, "M1 方案 §2.1·信号十字路口"),
    ("road_bridge", "道路套件", build_road_bridge, "M1 方案 §2.1·跨线桥体块"),
]


# ------------------------------------------------------------------ 道具（方案 §4.2 的 10 件）

def build_prop_charging_post(p):
    m = G.Mesh("prop_charging_post")
    m.add_box(-0.30, 0, -0.20, 0.30, 0.12, 0.20, "concrete")
    m.add_box(-0.17, 0.12, -0.11, 0.17, 1.40, 0.11, "paint_white")
    m.add_box(-0.12, 0.95, -0.125, 0.12, 1.25, -0.11, "dark")
    m.add_cylinder(0.20, 0.30, 0.0, 0.035, 0.6, "dark", seg=8)
    return m, mat("concrete") | mat("paint_white") | mat("dark"), {
        "body_w_m": 0.34, "body_d_m": 0.22, "body_h_m": 1.28, "total_h_m": 1.40,
    }


def build_prop_swap_cabinet(p):
    m = G.Mesh("prop_swap_cabinet")
    m.add_box(-0.55, 0, -0.32, 0.55, 0.08, 0.32, "concrete")
    m.add_box(-0.50, 0.08, -0.28, 0.50, 1.90, 0.28, "paint_white")
    for x in (-0.16, 0.16):
        m.add_box(x - 0.10, 0.90, -0.295, x + 0.10, 1.30, -0.28, "dark")
    m.add_box(-0.14, 1.42, -0.295, 0.14, 1.68, -0.28, "paint_blue")
    return m, mat("concrete") | mat("paint_white") | mat("dark") | mat("paint_blue"), {
        "w_m": 1.0, "d_m": 0.56, "h_m": 1.82, "total_h_m": 1.90,
    }


def build_prop_clothes_pole(p):
    """晾衣杆：城中村握手楼之间的横杆 + 斜撑。"""
    m = G.Mesh("prop_clothes_pole")
    span, h = 2.4, 3.2
    m.add_cylinder(-span / 2, h, 0, 0.03, span, "metal", seg=8, axis="x")
    for s in (-1, 1):
        m.add_box(s * (span / 2 - 0.04), h - 0.9, -0.03, s * (span / 2), h + 0.05, 0.03, "metal")
    return m, mat("metal"), {"span_m": span, "height_m": h, "pole_diameter_m": 0.06}


def build_prop_ac_unit(p):
    m = G.Mesh("prop_ac_unit")
    m.add_box(-0.42, 0, -0.18, 0.42, 0.70, 0.18, "paint_white")
    m.add_cylinder(0, 0.16, -0.19, 0.24, 0.02, "dark", seg=16, axis="z")
    m.add_box(-0.44, -0.06, 0.10, 0.44, 0, 0.18, "metal")
    return m, mat("paint_white") | mat("dark") | mat("metal"), {
        "w_m": 0.84, "d_m": 0.36, "h_m": 0.70,
    }


def build_prop_shop_sign(p):
    """店招：底板 + 边框 + 挑出支架。"""
    m = G.Mesh("prop_shop_sign")
    m.add_box(-1.5, 0, -0.06, 1.5, 0.90, 0.06, "paint_white")
    m.add_box(-1.5, 0.90, -0.07, 1.5, 0.94, 0.07, "paint_blue")
    m.add_box(-1.5, -0.04, -0.07, 1.5, 0, 0.07, "paint_blue")
    for x in (-1.2, 1.2):
        m.add_box(x - 0.03, -0.35, -0.35, x + 0.03, 0, 0.06, "metal")
    return m, mat("paint_white") | mat("paint_blue") | mat("metal"), {
        "panel_w_m": 3.0, "panel_h_m": 0.90, "thickness_m": 0.12, "projection_m": 0.35,
    }


def build_prop_street_lamp(p):
    m = G.Mesh("prop_street_lamp")
    h = p["lamp_height"]
    m.add_cylinder(0, 0, 0, 0.18, 0.45, "concrete", seg=10)
    m.add_cylinder(0, 0.45, 0, 0.10, h - 0.45, "metal", seg=10)
    m.add_box(0, h - 0.10, 0, 1.9, h, 0.10, "metal")
    m.add_box(1.3, h - 0.22, -0.22, 1.95, h - 0.10, 0.22, "dark")
    return m, mat("concrete") | mat("metal") | mat("dark"), {
        "total_h_m": h, "arm_length_m": 1.9,
    }


def build_prop_trash_bin(p):
    m = G.Mesh("prop_trash_bin")
    m.add_cylinder(0, 0, 0, 0.22, 0.85, "metal", seg=12)
    m.add_cylinder(0, 0.85, 0, 0.24, 0.06, "dark", seg=12)
    m.add_box(-0.14, 0.86, -0.02, 0.14, 0.92, 0.02, "dark")
    return m, mat("metal") | mat("dark"), {"diameter_m": 0.48, "h_m": 0.92}


def build_prop_bike_pile(p):
    """共享单车堆：简化的车架 + 两轮，按 seed 轻微错位堆放。"""
    m = G.Mesh("prop_shared_bike_pile")
    n = p["bike_pile_count"]
    for i in range(n):
        dx = 0.12 * (i % 3)
        dz = 0.34 * i
        tilt = 0.03 * ((i % 2) * 2 - 1)
        for cx in (-0.52, 0.52):
            m.add_cylinder(cx + dx, 0.34 + tilt, dz, 0.33, 0.035, "dark", seg=12, axis="x")
        m.add_box(-0.50 + dx, 0.36, dz - 0.03, 0.50 + dx, 0.40, dz + 0.03, "paint_white")
        m.add_box(-0.05 + dx, 0.40, dz - 0.03, 0.02 + dx, 0.86, dz + 0.03, "paint_white")
        m.add_box(-0.50 + dx, 0.40, dz - 0.03, -0.44 + dx, 0.82, dz + 0.03, "paint_white")
    return m, mat("dark") | mat("paint_white"), {
        "bike_count": n, "bike_length_m": 1.70, "pile_width_m": 1.40,
    }


def build_prop_delivery_box(p):
    """外卖箱：箱体 + 盖 + 后货架。"""
    m = G.Mesh("prop_delivery_box")
    m.add_box(-0.30, 0.0, -0.22, 0.30, 0.45, 0.22, "paint_blue")
    m.add_box(-0.32, 0.45, -0.24, 0.32, 0.50, 0.24, "dark")
    m.add_box(-0.32, -0.05, -0.26, 0.32, 0.0, 0.26, "metal")
    return m, mat("paint_blue") | mat("dark") | mat("metal"), {
        "w_m": 0.64, "d_m": 0.52, "h_m": 0.50,
    }


def build_prop_awning(p):
    """遮阳棚：斜面雨棚 + 两根挑杆。"""
    m = G.Mesh("prop_awning")
    w, proj = 2.5, 1.5
    m.add_prism([(-w / 2, 0), (w / 2, 0), (w / 2, proj), (-w / 2, proj)], 2.45, 2.50, "paint_white")
    for x in (-w / 2 + 0.1, w / 2 - 0.1):
        m.add_box(x - 0.03, 2.20, 0, x + 0.03, 2.50, proj - 0.05, "metal")
    return m, mat("paint_white") | mat("metal"), {
        "width_m": w, "projection_m": proj, "front_height_m": 2.20, "rear_height_m": 2.50,
    }


PROP_BUILDERS = [
    ("prop_charging_post", "道具", build_prop_charging_post, "M1 方案 §4.2 道具·充电桩"),
    ("prop_swap_cabinet", "道具", build_prop_swap_cabinet, "M1 方案 §4.2 道具·换电柜"),
    ("prop_clothes_pole", "道具", build_prop_clothes_pole, "M1 方案 §4.2 道具·晾衣杆"),
    ("prop_ac_unit", "道具", build_prop_ac_unit, "M1 方案 §4.2 道具·空调外机"),
    ("prop_shop_sign", "道具", build_prop_shop_sign, "M1 方案 §4.2 道具·招牌"),
    ("prop_street_lamp", "道具", build_prop_street_lamp, "M1 方案 §4.2 道具·路灯"),
    ("prop_trash_bin", "道具", build_prop_trash_bin, "M1 方案 §4.2 道具·垃圾桶"),
    ("prop_shared_bike_pile", "道具", build_prop_bike_pile, "M1 方案 §4.2 道具·共享单车堆"),
    ("prop_delivery_box", "道具", build_prop_delivery_box, "M1 方案 §4.2 道具·外卖箱"),
    ("prop_awning", "道具", build_prop_awning, "M1 方案 §4.2 道具·遮阳棚"),
]


# ------------------------------------------------------------------ 建筑（3 类可拼接体块）

def build_bldg_office(p):
    """玻璃幕墙写字楼：标准层 × N，可横纵拼接。"""
    floors = p["tower_floors"]
    fh = p["tower_floor_height"]
    bay = p["tower_bay"]
    m = G.Mesh("bldg_office_tower")
    m.add_box(-bay / 2, 0, -bay / 2, bay / 2, floors * fh, bay / 2, "glass")
    for i in range(floors + 1):
        y = i * fh
        m.add_box(-bay / 2 - 0.08, y - 0.09, -bay / 2 - 0.08, bay / 2 + 0.08, y + 0.09, bay / 2 + 0.08, "concrete")
    n = int(bay / 1.5)
    for i in range(n + 1):
        x = -bay / 2 + i * bay / n
        for s in (-1, 1):
            m.add_box(x - 0.06, 0.2, s * (bay / 2) - 0.06, x + 0.06, floors * fh - 0.2, s * (bay / 2) + 0.06, "concrete")
            m.add_box(s * (bay / 2) - 0.06, 0.2, x - 0.06, s * (bay / 2) + 0.06, floors * fh - 0.2, x + 0.06, "concrete")
    m.add_box(-bay / 2 - 0.2, floors * fh, -bay / 2 - 0.2, bay / 2 + 0.2, floors * fh + 0.9, bay / 2 + 0.2, "concrete")
    return m, mat("glass") | mat("concrete"), {
        "floors": floors, "floor_height_m": fh, "bay_m": bay,
        "w_m": bay, "d_m": bay, "h_m": floors * fh + 0.9,
    }


def build_bldg_handshake(p):
    """城中村握手楼：面宽 6 m、进深 8 m、层高 3 m，带阳台与外挂机位。"""
    floors = p["handshake_floors"]
    fh = p["handshake_floor_height"]
    f, d = p["handshake_front"], p["handshake_depth"]
    m = G.Mesh("bldg_handshake")
    m.add_box(0, 0, 0, f, floors * fh, d, "wall")
    for i in range(1, floors):
        y = i * fh
        m.add_box(-0.9, y, -0.1, 0, y + 0.12, d - 0.1, "concrete")
        m.add_box(-0.95, y + 0.12, -0.15, -0.85, y + 1.0, d - 0.15, "concrete")
        m.add_box(-0.9, y + 0.12, d - 0.15, 0, y + 1.0, d - 0.05, "concrete")
    for i in range(floors):
        y = i * fh + 0.9
        for z in (1.6, d - 2.0):
            m.add_box(-0.05, y, z, 0.02, y + 1.3, z + 1.0, "dark")
        m.add_box(0.02, y - 0.2, d - 1.6, 0.42, y + 0.5, d - 0.9, "paint_white")
    m.add_box(0, floors * fh, 0, f + 0.1, floors * fh + 0.5, d + 0.1, "concrete")
    return m, mat("wall") | mat("concrete") | mat("dark") | mat("paint_white"), {
        "floors": floors, "floor_height_m": fh, "front_m": f, "depth_m": d,
        "h_m": floors * fh + 0.5, "bay_m": f,
    }


def build_bldg_shop(p):
    """沿街商铺：开间 4 m、两层（一层店面 + 二层住人），带雨棚与招牌位。"""
    bay = p["shop_bay"]
    depth = p["shop_depth"]
    m = G.Mesh("bldg_shop_unit")
    m.add_box(0, 0, 0, bay, 4.2, depth, "wall")
    m.add_box(0, 4.2, 0, bay, 7.5, depth, "wall")
    m.add_box(0.35, 0.15, -0.08, bay - 0.35, 3.5, 0.02, "dark")
    m.add_box(0.0, 3.5, -0.6, bay, 3.62, 0.05, "paint_white")
    for x in (0.2, bay - 0.2):
        m.add_box(x - 0.04, 3.5, -0.6, x + 0.04, 4.2, -0.5, "metal")
    m.add_box(0.2, 4.5, -0.05, bay - 0.2, 5.6, 0.02, "dark")
    m.add_box(-0.05, 4.2, -0.12, bay + 0.05, 4.35, depth + 0.05, "concrete")
    m.add_box(0, 7.5, 0, bay + 0.05, 7.75, depth, "concrete")
    return m, mat("wall") | mat("dark") | mat("paint_white") | mat("metal") | mat("concrete"), {
        "bay_m": bay, "depth_m": depth, "h_m": 7.75,
        "ground_floor_h_m": 4.2, "second_floor_h_m": 3.3,
    }


BLDG_BUILDERS = [
    ("bldg_office_tower", "建筑", build_bldg_office, "M1 方案 §4.2 建筑·玻璃幕墙写字楼"),
    ("bldg_handshake", "建筑", build_bldg_handshake, "M1 方案 §4.2 建筑·城中村握手楼"),
    ("bldg_shop_unit", "建筑", build_bldg_shop, "M1 方案 §4.2 建筑·沿街商铺（底商）"),
]


# ------------------------------------------------------------------ 尺度核对

def scale_checks(name, dims, p):
    """对关键件做量化核对，返回 (通过?, 说明)。"""
    out = []
    if name == "road_bike_lane":
        w = dims["clear_width_m"]
        ok = 1.8 <= w <= 2.0
        out.append((ok, "非机动车道净宽 %.2f m，需求口径 1.8–2.0 m" % w))
    if name == "road_separator":
        out.append((True, "硬隔离顶高 %.2f m（高于车把，起到物理阻挡）" % dims["rail_top_height_m"]))
    if name == "road_bridge":
        out.append((dims["clearance_under_m"] >= 5.0,
                    "桥下净空 %.1f m（跨线桥需容小客车与公交）" % dims["clearance_under_m"]))
    if name == "bldg_office_tower":
        out.append((dims["floor_height_m"] >= 3.0, "写字楼层高 %.1f m" % dims["floor_height_m"]))
    if name == "bldg_handshake":
        out.append((dims["floor_height_m"] >= 2.8, "握手楼层高 %.1f m（城中村常见 2.8–3.0）" % dims["floor_height_m"]))
    if name == "prop_street_lamp":
        out.append((dims["total_h_m"] >= 8.0, "路灯总高 %.1f m（主干道照明标准 ≥8 m）" % dims["total_h_m"]))
    return out


# ------------------------------------------------------------------ 主流程

def main():
    ap = argparse.ArgumentParser(description="M1 程序化场景几何生成器")
    ap.add_argument("--out", default=os.path.join("资产", "程序化"), help="输出根目录")
    ap.add_argument("--params", help="参数 JSON（覆盖默认值）")
    ap.add_argument("--set", action="append", default=[], metavar="KEY=VALUE",
                    help="覆盖单个参数，可重复")
    args = ap.parse_args()

    p = dict(DEFAULTS)
    if args.params:
        with open(args.params, "r", encoding="utf-8") as f:
            p.update(json.load(f))
    for kv in args.set:
        k, v = kv.split("=", 1)
        if k not in p:
            raise SystemExit("未知参数：%s" % k)
        try:
            p[k] = json.loads(v)
        except json.JSONDecodeError:
            p[k] = v

    out = os.path.abspath(args.out)
    for sub in ("models/道路套件", "models/道具", "models/建筑", "preview/道路套件",
                "preview/道具", "preview/建筑"):
        os.makedirs(os.path.join(out, sub), exist_ok=True)

    builders = ROAD_BUILDERS + PROP_BUILDERS + BLDG_BUILDERS
    entries = []
    total_tris = 0
    total_bytes = 0
    aabb_volume = 0.0

    for name, category, builder, spec_ref in builders:
        mesh, materials, dims = builder(p)
        lo, hi = mesh.bbox()
        size = [round(hi[i] - lo[i], 4) for i in range(3)]
        model_path = os.path.join(out, "models", category, name + ".glb")
        nbytes = G.write_glb(mesh, model_path, materials)
        preview_path = os.path.join(out, "preview", category, name + ".png")
        G.render_preview(mesh, preview_path, materials, mode="iso")
        checks = scale_checks(name, dims, p)
        total_tris += mesh.triangles()
        total_bytes += nbytes
        aabb_volume += size[0] * size[1] * size[2]
        entries.append({
            "name": name,
            "category": category,
            "spec_ref": spec_ref,
            "model": os.path.relpath(model_path, out).replace("\\", "/"),
            "preview": os.path.relpath(preview_path, out).replace("\\", "/"),
            "triangles": mesh.triangles(),
            "bbox_min": [round(v, 4) for v in lo],
            "bbox_max": [round(v, 4) for v in hi],
            "bbox_size_m": size,
            "aabb_volume_m3": round(size[0] * size[1] * size[2], 4),
            "dimensions": dims,
            "material_slots_placeholder": sorted(materials.keys()),
            "scale_checks": [{"pass": bool(ok), "note": note} for ok, note in checks],
        })

    profile = cross_section(p)
    meta = {
        "generator": "资产/程序化/tools/generate.py",
        "library": "资产/程序化/tools/geomlib.py",
        "format": "glTF 2.0 binary (.glb)",
        "units": "1 unit = 1 meter",
        "up_axis": "Y",
        "forward_axis": "Z",
        "license": "程序化生成，自制；无第三方模型",
        "material_policy": "仅占位灰材质，CC0 材质由材质任务替换（材质引用留空）",
        "parameters": p,
        "road_profile_s3": {
            "lane_width_m": p["lane_width"],
            "lanes_per_direction": p["lanes_per_direction"],
            "median_width_m": p["median_width"],
            "separator_width_m": p["separator_width"],
            "bike_lane_width_m": p["bike_lane_width"],
            "curb_width_m": p["curb_width"],
            "sidewalk_width_m": p["sidewalk_width"],
            "half_road_width_m": round(profile["half_width"], 4),
            "segments_x": {name: [round(a, 4), round(b, 4)] for name, a, b in profile["segments"]},
        },
        "s3_segment_layout_m": {
            "straight_three_separation": p["seg_straight"],
            "signal_intersection": p["seg_intersection"],
            "overpass": p["seg_bridge"],
            "exit": p["seg_exit"],
            "total": p["seg_straight"] + p["seg_intersection"] + p["seg_bridge"] + p["seg_exit"],
        },
        "totals": {
            "models": len(entries),
            "triangles": total_tris,
            "glb_bytes": total_bytes,
            "sum_aabb_volume_m3": round(aabb_volume, 2),
        },
        "models": entries,
    }
    meta_path = os.path.join(out, "metadata.json")
    with open(meta_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(meta, f, ensure_ascii=False, indent=2)

    failed = [c for e in entries for c in e["scale_checks"] if not c["pass"]]
    print("生成 %d 个模型，合计 %d 三角面，GLB 合计 %.1f KB" %
          (len(entries), total_tris, total_bytes / 1024.0))
    print("尺度核对失败 %d 项" % len(failed))
    for c in failed:
        print("  FAIL:", c["note"])
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
